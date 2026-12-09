# README 界面截图

这些截图由 `tests/run-tests.ps1` 的自动化 UI 测试生成：

```powershell
$env:LVDG_CAPTURE_DIR = ".\build\readme-capture"
powershell -NoProfile -ExecutionPolicy Bypass -File .\tests\run-tests.ps1
```

截图只使用自动化测试生成的模拟姓名、模拟证件号和测试抓拍占位图。
发布前已覆盖姓名、证件号和准考证号等动态内容，不包含真实个人信息。

- `entry.png`：模式选择与本地身份核验入口。
- `exam.png`：正式模拟考试、分页答题卡与切题界面。
- `practice.png`：刷题即时反馈与逐题解析。
