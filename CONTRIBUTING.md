# 参与贡献

感谢你改进这个非官方模拟练习工具。提交改动前，请先确认改动不涉及真实考试系统、
监考认证或任何身份核验结论。

参与项目即表示同意遵守 [社区行为准则](CODE_OF_CONDUCT.md)。提交 Issue 或 PR 前，
也请阅读 [支持说明](SUPPORT.md) 和 [完整免责声明](DISCLAIMER.md)。

## 开发环境

- Windows 10/11 x64
- PowerShell 5.1+
- .NET Framework 4.x 编译器
- Python 3.12 x64（准备便携运行时、运行协议测试）
- 可选：本机摄像头，用于完整监控链路测试

## 本地验证

```powershell
# 解析校验 + 易错专项库校验 + Python 协议 + 逻辑(12) + UI/交卷(7 组)
# + 协议/隐私/解析/时钟(36) + 易错专项/完整覆盖/掌握状态/断点续刷
powershell -ExecutionPolicy Bypass -File .\tests\run-tests.ps1

# 解析单独校验与抽检
python .\scripts\explanations.py validate
python .\scripts\explanations.py verify
python .\scripts\explanations.py sample 20

# 易错题专项库与筛选规则、原题库、解析一致性
python .\scripts\select-error-prone.py --check
python .\scripts\select-error-prone.py    # 改了筛选规则后重新生成
```

有摄像头时再运行（C# 端到端测试的编译命令见 docs/usage.zh-CN.md）：

```powershell
py -3.12 .\tests\test_monitor_helper.py
```

最终发布构建：

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\fetch-models.ps1
powershell -ExecutionPolicy Bypass -File .\scripts\prepare-monitor-runtime.ps1
powershell -ExecutionPolicy Bypass -File .\scripts\build.ps1
```

`build.ps1` 默认会先跑 `run-tests.ps1`，用 `-SkipTests` 可跳过（不建议用于发布）。
构建直接从便携运行时目录生成 zip，不产生暂存目录副本；可用
`Get-FileHash build\monitor_runtime.zip` 核对两次构建是否一致。

## 提交要求

- 不要提交 `build/`、`dist/`、`*.exe`、便携 Python 或 ONNX 模型。
- 新增考试规则时，同时补充 `tests/ExamLogicTests.cs` 或 UI 冒烟测试。
- **改动题库或解析**：分片产物在 `data/explain/out/`，人工复核修订在
  `data/explain/overrides.json`；改完必须运行 `python scripts/explanations.py merge`
  重新生成 `src/explanations.json`，并通过 `validate` 与 `verify`。
  解析不得杜撰标准号、条款号或题目外的数值；题库答案与通用教材口径冲突时，
  在解析里如实标注差异，不要编造错误理由。
- **改动易错题专项库**：`src/error-prone.json` 只能由
  `python scripts/select-error-prone.py` 生成，**不要手工编辑**；筛选规则在
  `scripts/select-error-prone.py`，报告在 `data/error-prone/selection-report.json`。
  改动原题、解析或筛选规则后，必须重新生成并通过 `--check`（它会核对题目、答案、
  解析与原题库逐字一致）。7 道人工复核的口径分歧题必须始终入选，最低易错分与
  题型配额（290 判断 + 210 单选）不得随意放宽。
- **改动抽题 / 进度 / 新模式**：同步更新 `tests/ErrorProneTests.cs`，覆盖加权抽题、
  原子写入、损坏文件回退、断点续刷与新模式 UI；`src/ErrorProneStore.cs` 与
  `src/MainForm.cs` 的编译列表要一起维护（含 `build.ps1`、`run-tests.ps1`、CI）。
- 修改摄像头协议时，同步更新 `monitor/monitor_helper.py` 的
  `LVDG_MONITOR_PROTOCOL_V2` 标记、C# 客户端 `MonitorClient.cs` 的解析与
  `MainForm.HandleMonitorMessage` 的事件分支，并补充
  `tests/test_monitor_protocol.py` 用例。
- 新增或修改监控命令时，必须同时在 `main()` 主循环与 `monitor_loop()` 内分派；
  未知命令要发出 `unsupported_command`，不得静默丢弃。
- 涉及身份信息、抓拍、日志、缓存路径、题目模式或解析展示的改动，必须同步更新
  `README.md`、`docs/usage.zh-CN.md`、`docs/quick-start.zh-CN.txt`；涉及易错题筛选
  口径时还要更新 `docs/error-prone-selection.zh-CN.md`。
- 成绩、抓拍、日志一律写入当前用户私有目录（`AppPaths`），不得改回「文档」或
  「公共文档」；改动路径时要保持旧目录只读兼容。
- 摄像头记录、真实姓名、身份证号和抓拍图片不得进入提交或 Issue。
- 保持“非官方练习”标识，不得宣称具备官方监考或防作弊认证。

## 发布前检查

- 通过 `tests\run-tests.ps1`（含解析校验、易错专项库校验与 Python 协议测试）；摄像头改动在真实设备上验证。
- 遵守 [QUESTION_BANK_LICENSE.md](QUESTION_BANK_LICENSE.md)：题库及派生数据仅限本项目使用，
  未经作者书面许可不得外传或再分发。
- 尽可能使用 `LVDG_SIGN_PFX` 进行 Authenticode 签名，并通过独立渠道公布 SHA-256。
- 确认 `dist\*.sha256` 与 EXE 一致，且没有把大体积依赖加入 Git 历史。

## Pull Request

PR 请说明改动目的、影响范围、执行过的测试，以及是否在真实摄像头上验证。只做
界面调整时，优先附上不含个人信息的截图。
