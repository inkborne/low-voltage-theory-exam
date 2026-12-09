[CmdletBinding()]
param(
    [string]$RuntimeDirectory,
    [string]$OutputDirectory,
    [switch]$SkipTests
)

$ErrorActionPreference = "Stop"
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot ".."))
. (Join-Path $root "scripts\python-utils.ps1")
if ([string]::IsNullOrWhiteSpace($RuntimeDirectory)) {
    $RuntimeDirectory = Join-Path $root "build\portable_runtime"
}
if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $OutputDirectory = Join-Path $root "dist"
}
$source = Join-Path $root "src"
$buildRoot = [IO.Path]::GetFullPath((Join-Path $root "build"))
$RuntimeDirectory = [IO.Path]::GetFullPath($RuntimeDirectory)
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
$outputName = "LvdgExam-win-x64-single.exe"

function Assert-FileHash {
    param([string]$Path, [string]$Expected)
    if (-not (Test-Path -LiteralPath $Path)) {
        throw "缺少构建文件：$Path"
    }
    $actual = (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash
    if ($actual -ne $Expected) {
        throw "文件校验失败：$Path`n期望：$Expected`n实际：$actual"
    }
}

if (-not (Test-Path -LiteralPath $RuntimeDirectory)) {
    throw "缺少便携运行时。请先运行 scripts\prepare-monitor-runtime.ps1"
}

$modelDirectory = Join-Path $root "models"
$yunet = Join-Path $modelDirectory "face_detection_yunet_2023mar.onnx"
$sface = Join-Path $modelDirectory "face_recognition_sface_2021dec.onnx"
Assert-FileHash $yunet "8F2383E4DD3CFBB4553EA8718107FC0423210DC964F9F4280604804ED2552FA4"
Assert-FileHash $sface "0BA9FBFA01B5270C96627C4EF784DA859931E02F04419C829E83484087C34E79"

if (-not (Test-Path -LiteralPath (Join-Path $source "explanations.json"))) {
    throw "缺少题库解析文件 src\explanations.json。请运行 python scripts\explanations.py merge。"
}
if (-not (Test-Path -LiteralPath (Join-Path $source "error-prone.json"))) {
    throw "缺少易错题专项库 src\error-prone.json。请运行 python scripts\select-error-prone.py。"
}
Invoke-PythonScript @((Join-Path $root "scripts\explanations.py"), "validate")
if ($LASTEXITCODE -ne 0) {
    throw "题库解析校验失败，已停止构建。"
}
# 专项库必须与筛选规则、原题及答案、已复核解析完全一致，避免带错卷进 EXE。
Invoke-PythonScript @((Join-Path $root "scripts\select-error-prone.py"), "--check")
if ($LASTEXITCODE -ne 0) {
    throw "易错题专项库校验失败，请运行 python scripts\select-error-prone.py 重新生成。"
}

if (-not $SkipTests) {
    & (Join-Path $root "tests\run-tests.ps1")
    if ($LASTEXITCODE -ne 0) {
        throw "自动测试失败，已停止构建。"
    }
}

New-Item -ItemType Directory -Path $buildRoot -Force | Out-Null
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
$runtimeZipTemporary = Join-Path $buildRoot ("monitor_runtime-" + [Guid]::NewGuid().ToString("N") + ".zip")
$runtimeArchive = Join-Path $buildRoot "monitor_runtime.zip"
    # 使用稳定文件名编译，使 PE 文件属性中的 OriginalFilename 不会暴露随机临时名。
    $compiledTemporary = Join-Path $buildRoot "LvdgExam.exe"
$manifestTemporary = Join-Path $buildRoot "runtime-manifest.json"

try {
    $sourceHelper = Join-Path $root "monitor\monitor_helper.py"
    if (-not (Select-String -LiteralPath $sourceHelper `
            -Pattern "LVDG_MONITOR_PROTOCOL_V2" -Quiet)) {
        throw "监控助手缺少 LVDG_MONITOR_PROTOCOL_V2 协议标记，请先同步 monitor\monitor_helper.py。"
    }

    # 结构校验：prepare-monitor-runtime.ps1 产出 embed 布局（含 _pth 与
    # Lib\site-packages\cv2）；也允许复用依赖位于根目录的完整 Python 安装。
    $layout = "python-full-install"
    $embedPth = Join-Path $RuntimeDirectory "python312._pth"
    if (Test-Path -LiteralPath $embedPth) {
        $layout = "python-3.12.10-embed-amd64"
        if (-not (Test-Path -LiteralPath (Join-Path $RuntimeDirectory "python312.zip"))) {
            throw "嵌入式运行时缺少 python312.zip。"
        }
        $pthText = Get-Content -Raw -LiteralPath $embedPth
        if ($pthText -notmatch "Lib\\site-packages" -or $pthText -notmatch "import site") {
            throw "python312._pth 未启用 site 或未包含 Lib\site-packages，cv2 可能无法导入。"
        }
    }
    $cv2InSite = Test-Path -LiteralPath (Join-Path $RuntimeDirectory "Lib\site-packages\cv2")
    $cv2AtRoot = Test-Path -LiteralPath (Join-Path $RuntimeDirectory "cv2")
    if (-not (Test-Path -LiteralPath (Join-Path $RuntimeDirectory "python.exe"))) {
        throw "便携运行时缺少 python.exe。"
    }
    if (-not $cv2InSite -and -not $cv2AtRoot) {
        throw "便携运行时缺少 cv2：应位于 Lib\site-packages 或旧版运行时根目录。"
    }
    if ($layout -eq "python-3.12.10-embed-amd64" -and -not $cv2InSite) {
        throw "嵌入式运行时必须把依赖安装到 Lib\site-packages，请重新执行 prepare-monitor-runtime.ps1 -Force。"
    }
    $runtimePython = Join-Path $RuntimeDirectory "python.exe"
    & $runtimePython -c "import sys,struct; raise SystemExit(0 if sys.version_info[:2] == (3, 12) and struct.calcsize('P') == 8 else 1)"
    if ($LASTEXITCODE -ne 0) {
        throw "便携运行时必须是 Python 3.12 x64。"
    }
    & $runtimePython -c "import cv2,numpy; assert cv2.FaceDetectorYN and cv2.FaceRecognizerSF"
    if ($LASTEXITCODE -ne 0) {
        throw "便携运行时无法导入 cv2 人脸检测/识别 API。"
    }
    $cv2Location = "runtime-root"
    if ($cv2InSite) { $cv2Location = "Lib/site-packages" }

    $runtimeManifest = Join-Path $RuntimeDirectory "runtime-manifest.json"
    if (Test-Path -LiteralPath $runtimeManifest) {
        $declared = (Get-Content -Raw -LiteralPath $runtimeManifest | ConvertFrom-Json).layout
        if ($declared -eq "python-3.12.10-embed-amd64" -and $layout -ne $declared) {
            throw "runtime-manifest.json 声明的布局与实际运行时不一致。"
        }
        Copy-Item -LiteralPath $runtimeManifest -Destination $manifestTemporary -Force
    }
    else {
        $manifest = [ordered]@{
            schema = 1
            layout = $layout
            cv2Location = $cv2Location
            protocol = "LVDG_MONITOR_PROTOCOL_V2"
            source = "build.ps1"
        }
        [IO.File]::WriteAllText($manifestTemporary,
            ($manifest | ConvertTo-Json -Depth 4),
            (New-Object Text.UTF8Encoding($false)))
    }

    # 直接从运行时目录生成 zip，再在压缩包内增删条目。
    # 不再复制出上千个文件的 staging 目录，构建过程可复现且不留下临时副本。
    Write-Host "生成内置监控运行时（布局：$layout）"
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $level = [IO.Compression.CompressionLevel]::Optimal
    [IO.Compression.ZipFile]::CreateFromDirectory(
        $RuntimeDirectory, $runtimeZipTemporary, $level, $false)

    $zip = [IO.Compression.ZipFile]::Open(
        $runtimeZipTemporary, [IO.Compression.ZipArchiveMode]::Update)
    try {
        # 剥掉完整 Python 安装自带的测试集、缓存与准备被替换的文件。
        foreach ($entry in @($zip.Entries)) {
            $name = $entry.FullName.Replace('\', '/')
            $drop =
                $name -eq "NEWS.txt" -or $name -eq "selftest.txt" -or
                $name -eq "Lib/test" -or $name.StartsWith("Lib/test/") -or
                $name.StartsWith("Lib/idlelib/") -or
                $name.StartsWith("Lib/ensurepip/") -or
                $name -like "*/__pycache__/*" -or $name.EndsWith(".pyc") -or
                $name -eq "monitor_helper.py" -or
                $name -eq "runtime-manifest.json" -or
                $name -eq "DISCLAIMER.md" -or
                $name -eq "LICENSE" -or
                $name -eq "QUESTION_BANK_LICENSE.md" -or
                $name -eq "THIRD_PARTY_NOTICES.md" -or
                $name.StartsWith("models/") -or $name.StartsWith("LICENSES/")
            if ($drop) { $entry.Delete() }
        }

        # 新增条目的时间戳固定，避免每次构建都产生不同的 zip 字节。
        $fixedTime = [DateTimeOffset]::Parse("1980-01-01T00:00:00+00:00")
        function Add-ZipFile {
            param($Archive, $FilePath, $EntryName)
            $newEntry = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                $Archive, $FilePath, $EntryName, $level)
            $newEntry.LastWriteTime = $fixedTime
        }

        Add-ZipFile $zip $sourceHelper "monitor_helper.py" | Out-Null
        Add-ZipFile $zip $yunet "models/face_detection_yunet_2023mar.onnx" | Out-Null
        Add-ZipFile $zip $sface "models/face_recognition_sface_2021dec.onnx" | Out-Null
        Add-ZipFile $zip (Join-Path $root "LICENSE") "LICENSE" | Out-Null
        Add-ZipFile $zip (Join-Path $root "DISCLAIMER.md") "DISCLAIMER.md" | Out-Null
        Add-ZipFile $zip (Join-Path $root "QUESTION_BANK_LICENSE.md") `
            "QUESTION_BANK_LICENSE.md" | Out-Null
        Add-ZipFile $zip (Join-Path $root "THIRD_PARTY_NOTICES.md") "THIRD_PARTY_NOTICES.md" | Out-Null
        Add-ZipFile $zip $manifestTemporary "runtime-manifest.json" | Out-Null
        foreach ($license in Get-ChildItem -LiteralPath (Join-Path $root "LICENSES") -File) {
            Add-ZipFile $zip $license.FullName ("LICENSES/" + $license.Name) | Out-Null
        }
    }
    finally {
        $zip.Dispose()
    }

    $zipCheck = [IO.Compression.ZipFile]::OpenRead($runtimeZipTemporary)
    try {
        $entryNames = @($zipCheck.Entries | ForEach-Object { $_.FullName.Replace('\', '/') })
        foreach ($required in @("python.exe", "monitor_helper.py", "runtime-manifest.json", "models\face_detection_yunet_2023mar.onnx", "models\face_recognition_sface_2021dec.onnx")) {
            if ($entryNames -notcontains $required.Replace('\', '/')) {
                throw "运行时压缩包缺少：$required"
            }
        }
        if (@($entryNames | Where-Object { $_ -eq "Lib/test" -or $_.StartsWith("Lib/test/") }).Count -gt 0) {
            throw "运行时压缩包仍包含冗余的 Lib/test。"
        }
        Write-Host "运行时条目数：$($entryNames.Count)"
    }
    finally {
        $zipCheck.Dispose()
    }
    Move-Item -LiteralPath $runtimeZipTemporary -Destination $runtimeArchive -Force

    $compilerCandidates = @(
        "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe",
        "C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe"
    )
    $compiler = $compilerCandidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
    if (-not $compiler) {
        throw "未找到 .NET Framework 4.x 编译器 csc.exe。"
    }

    Write-Host "编译单文件程序"
    $compilerArgs = @(
        "/nologo",
        "/target:winexe",
        "/platform:x64",
        "/codepage:65001",
        "/optimize+",
        ("/win32manifest:" + (Join-Path $source "app.manifest")),
        ("/out:" + $compiledTemporary),
        ("/win32icon:" + (Join-Path $source "app.ico")),
        ("/resource:" + (Join-Path $source "bank.json") + ",bank.json"),
        ("/resource:" + (Join-Path $source "explanations.json") + ",explanations.json"),
        ("/resource:" + (Join-Path $source "error-prone.json") + ",error-prone.json"),
        ("/resource:" + (Join-Path $source "app.ico") + ",app.ico"),
        ("/resource:" + $runtimeArchive + ",monitor_runtime.zip"),
        ("/resource:" + (Join-Path $root "LICENSE") + ",LICENSE.txt"),
        ("/resource:" + (Join-Path $root "DISCLAIMER.md") + ",DISCLAIMER.md"),
        ("/resource:" + (Join-Path $root "QUESTION_BANK_LICENSE.md") + ",QUESTION_BANK_LICENSE.md"),
        ("/resource:" + (Join-Path $root "THIRD_PARTY_NOTICES.md") + ",THIRD_PARTY_NOTICES.md"),
        "/reference:System.dll",
        "/reference:System.Drawing.dll",
        "/reference:System.Windows.Forms.dll",
        "/reference:System.Core.dll",
        "/reference:System.Web.Extensions.dll",
        "/reference:System.IO.Compression.dll",
        "/reference:System.IO.Compression.FileSystem.dll",
        (Join-Path $source "Base.cs"),
        (Join-Path $source "AssemblyInfo.cs"),
        (Join-Path $source "ExamLogic.cs"),
        (Join-Path $source "ExamHistoryStore.cs"),
        (Join-Path $source "ErrorProneStore.cs"),
        (Join-Path $source "PracticeProgressStore.cs"),
        (Join-Path $source "HistoryForm.cs"),
        (Join-Path $source "EmbeddedMonitorRuntime.cs"),
        (Join-Path $source "MonitorClient.cs"),
        (Join-Path $source "MainForm.cs")
    )
    & $compiler $compilerArgs
    if ($LASTEXITCODE -ne 0) {
        throw "C# 编译失败。"
    }

    # 可选 Authenticode 签名：维护者提供 PFX 时才执行，缺失证书不阻断本地构建。
    $pfx = $env:LVDG_SIGN_PFX
    if (-not [string]::IsNullOrWhiteSpace($pfx)) {
        $signTool = Get-Command signtool.exe -ErrorAction SilentlyContinue
        if (-not $signTool) { throw "已配置 LVDG_SIGN_PFX，但找不到 signtool.exe。" }
        $signArgs = @("sign", "/fd", "SHA256", "/f", $pfx)
        if (-not [string]::IsNullOrWhiteSpace($env:LVDG_SIGN_PASSWORD)) {
            $signArgs += @("/p", $env:LVDG_SIGN_PASSWORD)
        }
        if (-not [string]::IsNullOrWhiteSpace($env:LVDG_SIGN_TIMESTAMP)) {
            $signArgs += @("/tr", $env:LVDG_SIGN_TIMESTAMP, "/td", "SHA256")
        }
        $signArgs += $compiledTemporary
        & $signTool.Source @signArgs
        if ($LASTEXITCODE -ne 0) { throw "Authenticode 签名失败。" }
        Write-Host "已对 EXE 进行 Authenticode 签名。"
    }

    $output = Join-Path $OutputDirectory $outputName
    Move-Item -LiteralPath $compiledTemporary -Destination $output -Force

    $hash = (Get-FileHash -LiteralPath $output -Algorithm SHA256).Hash
    $hashFile = "$output.sha256"
    [IO.File]::WriteAllText($hashFile, "$hash  $outputName`r`n", (New-Object Text.UTF8Encoding($false)))

    $item = Get-Item -LiteralPath $output
    Write-Host ""
    Write-Host "构建完成"
    Write-Host "运行时：$runtimeArchive"
    Write-Host "文件：$($item.FullName)"
    Write-Host "大小：$($item.Length) bytes"
    Write-Host "SHA-256：$hash"
}
finally {
    # 正常路径下临时 EXE / zip 都会被 Move-Item 消耗掉。
    # 构建中断时保留临时文件在 build\ 便于排查，不做任何删除操作。
    foreach ($temporary in @($compiledTemporary, $runtimeZipTemporary)) {
        if (Test-Path -LiteralPath $temporary) {
            Write-Host "构建中断，临时文件保留：$temporary"
        }
    }
}
