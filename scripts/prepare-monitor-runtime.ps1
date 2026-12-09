[CmdletBinding()]
param(
    [string]$Destination,
    [switch]$Force
)

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

if ([string]::IsNullOrWhiteSpace($Destination)) {
    $Destination = Join-Path $PSScriptRoot "..\build\portable_runtime"
}
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot ".."))
$buildRoot = [IO.Path]::GetFullPath((Join-Path $root "build"))
$Destination = [IO.Path]::GetFullPath($Destination)
$buildPrefix = $buildRoot.TrimEnd('\') + '\'
if (-not $Destination.StartsWith($buildPrefix, [StringComparison]::OrdinalIgnoreCase)) {
    throw "运行时目录必须位于仓库 build 目录内：$buildRoot"
}
if ($Destination.TrimEnd('\') -eq $buildRoot.TrimEnd('\')) {
    throw "不能直接覆盖 build 根目录。"
}

New-Item -ItemType Directory -Path $buildRoot -Force | Out-Null
if (Test-Path -LiteralPath $Destination) {
    if (-not $Force) {
        throw "目标已存在。需要重建时请添加 -Force：$Destination"
    }
    Remove-Item -LiteralPath $Destination -Recurse -Force
}

$pythonUrl = "https://www.python.org/ftp/python/3.12.10/python-3.12.10-embed-amd64.zip"
$pythonMd5 = "FE8EF205F2E9C3BA44D0CF9954E1ABD3"
$archive = Join-Path $buildRoot ("python-3.12.10-embed-amd64-" + [Guid]::NewGuid().ToString("N") + ".zip")

try {
    Write-Host "下载 Python 3.12.10 嵌入式运行时"
    Invoke-WebRequest -Uri $pythonUrl -OutFile $archive -TimeoutSec 300
    $actualMd5 = (Get-FileHash -LiteralPath $archive -Algorithm MD5).Hash
    if ($actualMd5 -ne $pythonMd5) {
        throw "Python 嵌入式包校验失败。`n期望：$pythonMd5`n实际：$actualMd5"
    }

    Expand-Archive -LiteralPath $archive -DestinationPath $Destination

    # 嵌入式包默认注释掉 import site，直接把依赖装进根目录会导致 cv2 无法导入。
    # 这里固定写入可复现的模块搜索路径，并与 build.ps1 的结构校验保持一致。
    $pth = Join-Path $Destination "python312._pth"
    $stdlibZip = Join-Path $Destination "python312.zip"
    if (-not (Test-Path -LiteralPath $pth) -or -not (Test-Path -LiteralPath $stdlibZip)) {
        throw "Python 嵌入式包缺少 python312._pth / python312.zip。"
    }
    $sitePackages = Join-Path $Destination "Lib\site-packages"
    New-Item -ItemType Directory -Path $sitePackages -Force | Out-Null
    [IO.File]::WriteAllLines($pth,
        @("python312.zip", ".", "Lib\site-packages", "import site"),
        (New-Object Text.UTF8Encoding($false)))

    $pyLauncher = Get-Command py.exe -ErrorAction SilentlyContinue
    $systemPython = Get-Command python.exe -ErrorAction SilentlyContinue
    if ($pyLauncher) {
        $pythonCommand = $pyLauncher.Source
        $pythonPrefix = @("-3.12")
    }
    elseif ($systemPython) {
        $pythonCommand = $systemPython.Source
        $pythonPrefix = @()
        & $pythonCommand @pythonPrefix -c "import sys; raise SystemExit(0 if sys.version_info[:2] == (3, 12) else 1)"
        if ($LASTEXITCODE -ne 0) {
            throw "需要 Python 3.12 x64 来安装监控依赖。"
        }
    }
    else {
        throw "未找到 Python 3.12。请先安装 Python 3.12 x64 和 pip。"
    }

    & $pythonCommand @pythonPrefix -m pip --version
    if ($LASTEXITCODE -ne 0) {
        throw "Python 3.12 的 pip 不可用。"
    }

    Write-Host "安装固定版本的 OpenCV 和 NumPy"
    $pipArgs = @(
        "-m", "pip", "install",
        "--disable-pip-version-check",
        "--no-warn-script-location",
        "--only-binary=:all:",
        "--target", $sitePackages,
        "-r", (Join-Path $root "requirements.txt")
    )
    & $pythonCommand @pythonPrefix @pipArgs
    if ($LASTEXITCODE -ne 0) {
        throw "安装监控依赖失败。"
    }

    & (Join-Path $PSScriptRoot "fetch-models.ps1")
    if ($LASTEXITCODE -ne 0) {
        throw "下载人脸模型失败。"
    }

    $runtimeHelper = Join-Path $Destination "monitor_helper.py"
    Copy-Item -LiteralPath (Join-Path $root "monitor\monitor_helper.py") `
        -Destination $runtimeHelper -Force
    if (-not (Select-String -LiteralPath $runtimeHelper `
            -Pattern "LVDG_MONITOR_PROTOCOL_V2" -Quiet)) {
        throw "监控助手缺少协议标记，内置运行时与主程序版本不一致。"
    }
    $runtimeModels = Join-Path $Destination "models"
    New-Item -ItemType Directory -Path $runtimeModels -Force | Out-Null
    Copy-Item -Path (Join-Path $root "models\*.onnx") -Destination $runtimeModels -Force
    Copy-Item -LiteralPath (Join-Path $root "LICENSES") -Destination $Destination -Recurse -Force
    Copy-Item -LiteralPath (Join-Path $root "LICENSE") -Destination $Destination -Force
    Copy-Item -LiteralPath (Join-Path $root "DISCLAIMER.md") -Destination $Destination -Force
    Copy-Item -LiteralPath (Join-Path $root "QUESTION_BANK_LICENSE.md") `
        -Destination $Destination -Force
    Copy-Item -LiteralPath (Join-Path $root "THIRD_PARTY_NOTICES.md") -Destination $Destination -Force

    $runtimePython = Join-Path $Destination "python.exe"
    & $runtimePython -c "import cv2, numpy; assert hasattr(cv2, 'FaceDetectorYN'); assert hasattr(cv2, 'FaceRecognizerSF'); print('cv2=' + cv2.__version__); print('numpy=' + numpy.__version__)"
    if ($LASTEXITCODE -ne 0) {
        throw "便携运行时无法导入 cv2 / numpy 或缺少人脸识别 API。"
    }

    # 记录构建来源，build.ps1 会把它一并嵌入 EXE，便于核对发布产物是否可复现。
    $cvVersion = & $runtimePython -c "import cv2; print(cv2.__version__)"
    $npVersion = & $runtimePython -c "import numpy; print(numpy.__version__)"
    $manifest = [ordered]@{
        schema = 1
        layout = "python-3.12.10-embed-amd64"
        cv2Location = "Lib/site-packages"
        pythonEmbedMd5 = $pythonMd5
        python = "3.12.10"
        opencv = "$cvVersion".Trim()
        numpy = "$npVersion".Trim()
        protocol = "LVDG_MONITOR_PROTOCOL_V2"
        requirements = (Get-Content -Raw -LiteralPath (Join-Path $root "requirements.txt"))
    }
    [IO.File]::WriteAllText((Join-Path $Destination "runtime-manifest.json"),
        ($manifest | ConvertTo-Json -Depth 4),
        (New-Object Text.UTF8Encoding($false)))

    Write-Host "监控运行时已准备完成：$Destination"
}
finally {
    if (Test-Path -LiteralPath $archive) {
        Remove-Item -LiteralPath $archive -Force
    }
}
