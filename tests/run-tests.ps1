$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$source = Join-Path $root "src"
. (Join-Path $root "scripts\python-utils.ps1")

$bank = Get-Content -Raw -Encoding UTF8 (Join-Path $source "bank.json") | ConvertFrom-Json
if ($bank.singles.Count -ne 512) { throw "单选题数量不是 512" }
if ($bank.judges.Count -ne 706) { throw "判断题数量不是 706" }
if (@($bank.singles.q | Group-Object | Where-Object Count -gt 1).Count -ne 0) { throw "存在重复单选题" }
if (@($bank.judges.q | Group-Object | Where-Object Count -gt 1).Count -ne 0) { throw "存在重复判断题" }

foreach ($item in $bank.singles) {
    if ([string]::IsNullOrWhiteSpace($item.q)) { throw "存在空单选题干" }
    if ($item.o.Count -lt 2) { throw "单选题选项不足" }
    if (@($item.o | Where-Object { [string]::IsNullOrWhiteSpace($_) }).Count -gt 0) { throw "存在空单选题选项" }
    if ($item.a -lt 0 -or $item.a -ge $item.o.Count) { throw "单选题答案索引越界" }
}

foreach ($item in $bank.judges) {
    if ([string]::IsNullOrWhiteSpace($item.q)) { throw "存在空判断题干" }
    if ($item.a -ne 0 -and $item.a -ne 1) { throw "判断题答案值无效" }
}

# 全部 1218 题的解析覆盖率、选项对齐与占位内容校验。
Invoke-PythonScript @((Join-Path $root "scripts\explanations.py"), "validate")
if ($LASTEXITCODE -ne 0) { throw "题库解析校验失败" }
# 易错题专项库：题数、题型配额、答案索引、解析与筛选规则一致性。
Invoke-PythonScript @((Join-Path $root "scripts\select-error-prone.py"), "--check")
if ($LASTEXITCODE -ne 0) { throw "易错题专项库校验失败" }
$errorProne = Get-Content -Raw -Encoding UTF8 (Join-Path $source "error-prone.json") | ConvertFrom-Json
if ($errorProne.count -ne 500 -or @($errorProne.questions).Count -ne 500) {
    throw "易错题专项库不是 500 题"
}
# Python 助手的协议状态机（命令白名单、挂起/恢复、退出释放摄像头）。
Invoke-PythonScript @((Join-Path $PSScriptRoot "test_monitor_protocol.py"))
if ($LASTEXITCODE -ne 0) { throw "监控协议状态机测试失败" }
Write-Host "题库解析、易错专项库与监控协议状态机测试通过。"

$compiler = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$tempExe = Join-Path ([IO.Path]::GetTempPath()) ("lvdg-logic-tests-" + [guid]::NewGuid().ToString("N") + ".exe")
$compilerArgs = @(
    "/nologo",
    "/target:exe",
    "/codepage:65001",
    "/main:LvdgExam.ExamLogicTests",
    ("/out:" + $tempExe),
    ("/resource:" + (Join-Path $source "bank.json") + ",bank.json"),
    ("/resource:" + (Join-Path $source "explanations.json") + ",explanations.json"),
    ("/resource:" + (Join-Path $source "error-prone.json") + ",error-prone.json"),
    "/reference:System.dll",
    "/reference:System.Drawing.dll",
    "/reference:System.Windows.Forms.dll",
    "/reference:System.Core.dll",
    "/reference:System.Web.Extensions.dll",
    "/reference:System.IO.Compression.dll",
    "/reference:System.IO.Compression.FileSystem.dll",
    (Join-Path $source "Base.cs"),
    (Join-Path $source "ExamLogic.cs"),
    (Join-Path $source "ExamHistoryStore.cs"),
    (Join-Path $source "ErrorProneStore.cs"),
    (Join-Path $source "PracticeProgressStore.cs"),
    (Join-Path $source "HistoryForm.cs"),
    (Join-Path $source "EmbeddedMonitorRuntime.cs"),
    (Join-Path $source "MonitorClient.cs"),
    (Join-Path $source "MainForm.cs"),
    (Join-Path $PSScriptRoot "ExamLogicTests.cs")
)

try {
    & $compiler $compilerArgs
    if ($LASTEXITCODE -ne 0) { throw "测试程序编译失败" }
    & $tempExe
    if ($LASTEXITCODE -ne 0) { throw "考试规则测试失败" }
    Write-Host "题库结构和考试规则测试全部通过。"
}
finally {
    if (Test-Path -LiteralPath $tempExe) {
        Remove-Item -LiteralPath $tempExe -Force
    }
}

$uiTempExe = Join-Path ([IO.Path]::GetTempPath()) ("lvdg-ui-tests-" + [guid]::NewGuid().ToString("N") + ".exe")
$uiHistoryDir = Join-Path ([IO.Path]::GetTempPath()) ("lvdg-ui-history-" + [guid]::NewGuid().ToString("N"))
$previousHistoryDir = $env:LVDG_HISTORY_DIR
$uiCompilerArgs = @(
    "/nologo",
    "/target:exe",
    "/codepage:65001",
    ("/win32manifest:" + (Join-Path $source "app.manifest")),
    "/main:LvdgExam.UiSmokeTests",
    ("/out:" + $uiTempExe),
    ("/resource:" + (Join-Path $source "bank.json") + ",bank.json"),
    ("/resource:" + (Join-Path $source "explanations.json") + ",explanations.json"),
    ("/resource:" + (Join-Path $source "error-prone.json") + ",error-prone.json"),
    "/reference:System.dll",
    "/reference:System.Drawing.dll",
    "/reference:System.Windows.Forms.dll",
    "/reference:System.Core.dll",
    "/reference:System.Web.Extensions.dll",
    "/reference:System.IO.Compression.dll",
    "/reference:System.IO.Compression.FileSystem.dll",
    (Join-Path $source "Base.cs"),
    (Join-Path $source "ExamLogic.cs"),
    (Join-Path $source "ExamHistoryStore.cs"),
    (Join-Path $source "ErrorProneStore.cs"),
    (Join-Path $source "PracticeProgressStore.cs"),
    (Join-Path $source "HistoryForm.cs"),
    (Join-Path $source "EmbeddedMonitorRuntime.cs"),
    (Join-Path $source "MonitorClient.cs"),
    (Join-Path $source "MainForm.cs"),
    (Join-Path $PSScriptRoot "UiSmokeTests.cs")
)

try {
    & $compiler $uiCompilerArgs
    if ($LASTEXITCODE -ne 0) { throw "UI 冒烟测试编译失败" }
    $env:LVDG_HISTORY_DIR = $uiHistoryDir
    & $uiTempExe
    if ($LASTEXITCODE -ne 0) { throw "UI 冒烟测试失败" }
    Write-Host "四个主要页面渲染和交卷流程测试通过。"
}
finally {
    $env:LVDG_HISTORY_DIR = $previousHistoryDir
    if (Test-Path -LiteralPath $uiTempExe) {
        Remove-Item -LiteralPath $uiTempExe -Force
    }
}

# 协议、隐私、脱敏、CSV 注入、墙钟计时与缓存目录回归测试（无需摄像头）。
$protocolExe = Join-Path ([IO.Path]::GetTempPath()) ("lvdg-protocol-tests-" + [guid]::NewGuid().ToString("N") + ".exe")
$protocolArgs = @(
    "/nologo",
    "/target:exe",
    "/codepage:65001",
    "/main:LvdgExam.MonitorClientTests",
    ("/out:" + $protocolExe),
    ("/resource:" + (Join-Path $source "bank.json") + ",bank.json"),
    ("/resource:" + (Join-Path $source "explanations.json") + ",explanations.json"),
    ("/resource:" + (Join-Path $source "error-prone.json") + ",error-prone.json"),
    "/reference:System.dll",
    "/reference:System.Drawing.dll",
    "/reference:System.Windows.Forms.dll",
    "/reference:System.Core.dll",
    "/reference:System.Web.Extensions.dll",
    "/reference:System.IO.Compression.dll",
    "/reference:System.IO.Compression.FileSystem.dll",
    (Join-Path $source "Base.cs"),
    (Join-Path $source "ExamLogic.cs"),
    (Join-Path $source "ExamHistoryStore.cs"),
    (Join-Path $source "ErrorProneStore.cs"),
    (Join-Path $source "PracticeProgressStore.cs"),
    (Join-Path $source "HistoryForm.cs"),
    (Join-Path $source "EmbeddedMonitorRuntime.cs"),
    (Join-Path $source "MonitorClient.cs"),
    (Join-Path $source "MainForm.cs"),
    (Join-Path $PSScriptRoot "MonitorClientTests.cs")
)

try {
    & $compiler $protocolArgs
    if ($LASTEXITCODE -ne 0) { throw "协议与隐私测试编译失败" }
    & $protocolExe
    if ($LASTEXITCODE -ne 0) { throw "协议与隐私测试失败" }
    Write-Host "协议、隐私、CSV 注入与墙钟计时测试全部通过。"
}
finally {
    if (Test-Path -LiteralPath $protocolExe) {
        Remove-Item -LiteralPath $protocolExe -Force
    }
}

# 易错题专项库、加权抽题、断点续刷与新模式 UI 回归测试（同样不依赖摄像头）。
$errorProneExe = Join-Path ([IO.Path]::GetTempPath()) ("lvdg-error-prone-tests-" + [guid]::NewGuid().ToString("N") + ".exe")
$errorProneArgs = @(
    "/nologo",
    "/target:exe",
    "/codepage:65001",
    ("/win32manifest:" + (Join-Path $source "app.manifest")),
    "/main:LvdgExam.ErrorProneTests",
    ("/out:" + $errorProneExe),
    ("/resource:" + (Join-Path $source "bank.json") + ",bank.json"),
    ("/resource:" + (Join-Path $source "explanations.json") + ",explanations.json"),
    ("/resource:" + (Join-Path $source "error-prone.json") + ",error-prone.json"),
    "/reference:System.dll",
    "/reference:System.Drawing.dll",
    "/reference:System.Windows.Forms.dll",
    "/reference:System.Core.dll",
    "/reference:System.Web.Extensions.dll",
    "/reference:System.IO.Compression.dll",
    "/reference:System.IO.Compression.FileSystem.dll",
    (Join-Path $source "Base.cs"),
    (Join-Path $source "ExamLogic.cs"),
    (Join-Path $source "ExamHistoryStore.cs"),
    (Join-Path $source "ErrorProneStore.cs"),
    (Join-Path $source "PracticeProgressStore.cs"),
    (Join-Path $source "HistoryForm.cs"),
    (Join-Path $source "EmbeddedMonitorRuntime.cs"),
    (Join-Path $source "MonitorClient.cs"),
    (Join-Path $source "MainForm.cs"),
    (Join-Path $PSScriptRoot "ErrorProneTests.cs")
)

try {
    & $compiler $errorProneArgs
    if ($LASTEXITCODE -ne 0) { throw "易错题专项测试编译失败" }
    & $errorProneExe
    if ($LASTEXITCODE -ne 0) { throw "易错题专项测试失败" }
    Write-Host "易错题专项库、加权抽题与断点续刷测试全部通过。"
}
finally {
    if (Test-Path -LiteralPath $errorProneExe) {
        Remove-Item -LiteralPath $errorProneExe -Force
    }
}

