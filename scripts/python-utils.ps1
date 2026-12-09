# 共享的 Python 解释器探测。
# Windows 上 `python` 常先解析到 Microsoft Store 的应用执行别名（会直接报错），
# 因此逐个验证 Get-Command 给出的候选，再回退到 py -3。
function Invoke-PythonScript {
    param([Parameter(Mandatory = $true)][string[]]$Arguments)

    foreach ($commandName in @("python", "python3")) {
        foreach ($candidate in (Get-Command $commandName -All -ErrorAction SilentlyContinue)) {
            if (-not $candidate.Source) { continue }
            try {
                & $candidate.Source -c "import sys" 2>$null | Out-Null
                if ($LASTEXITCODE -ne 0) { continue }
                & $candidate.Source @Arguments
                return
            }
            catch {
                # 应用执行别名会抛 NativeCommandError，继续尝试下一个候选。
            }
        }
    }

    $launcher = Get-Command py -ErrorAction SilentlyContinue
    if ($launcher) {
        try {
            & $launcher.Source -3 -c "import sys" 2>$null | Out-Null
            if ($LASTEXITCODE -eq 0) {
                & $launcher.Source -3 @Arguments
                return
            }
        }
        catch { }
    }

    throw "未找到可用的 Python 3 解释器。请安装 Python 并确认 PATH 配置。"
}
