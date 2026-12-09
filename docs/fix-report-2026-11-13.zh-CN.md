# 缺陷修复报告（2026-11-13）

对应 `docs/archive/review-report-2026-11-11.zh-CN.md` 与 2026-11-13 的二次审查结论。
本次修复**同时更新了源码、监控助手、构建脚本、自动测试、全部用户文档，并重新生成了
单文件 EXE**。以下按审查清单逐条说明。

## 一、必修项

| # | 问题 | 状态 | 修复方式 |
|---|---|---|---|
| 1 | 最后一题「交　卷」点击无效 | 已修复 | `MainForm.btnNext.Click` 在 `_cur == 最后一题` 时调用 `ConfirmSubmit()`；键盘 → / Enter 走同一路径 |
| 2 | 关闭摄像头跳过身份校验、证件号可能明文落盘 | 已修复 | 抽出 `IdentityInfo`（`ExamLogic.cs`）；`btnEnter.Click` 与 `RunVerify()` 都先校验姓名/证件号；`MaskId` 对**任意长度**输入只保留前 4 后 4，中间全掩码；成绩单、顶栏、记录 JSON 统一调用 |
| 3 | 监控运行时缓存只增不减、公共目录可被伪造、并发解压 | 已修复 | `EmbeddedMonitorRuntime` 改用 `%LOCALAPPDATA%\LvdgExam\MonitorRuntime`；命名 Mutex 跨进程互斥；先解压到 `.staging-*` 再原子改名；校验 `.ready` + 助手协议标记；自动清理无标记残留、staging 目录与 14 天未用的旧版本 |
| 4 | 构建不可复现、脚本与真实运行时结构不一致 | 已修复 | `prepare-monitor-runtime.ps1` 固定写入 `python312._pth`（`import site` + `Lib\site-packages`）、依赖装到该目录并实测导入 cv2；`build.ps1` 兼容 embed 与旧版完整 Python 两种布局、写入 `runtime-manifest.json`、剔除 `Lib/test` 等冗余、不再复制暂存目录；连续两次构建 `monitor_runtime.zip` 字节一致 |

## 二、监控链路

| # | 问题 | 状态 | 修复方式 |
|---|---|---|---|
| 5 | `monitor_loop` 静默丢弃命令；`camera_reopened` 未处理 | 已修复 | Python 侧显式分派 stop / shutdown / check / start / suspend / resume / ping，未知命令发 `unsupported_command`；C# `HandleMonitorMessage` 处理 `camera_reopened` 并重置 `_lastMonitorEvent` / `_facePresent` / `_faceMissingSince`，watchdog 不再误判；新增 `camera_suspended`、`camera_released`、`pong` 分支 |
| 6 | `MonitorEngine.start()` 未置 `camera_active` | 已修复 | `start()` 设置 `camera_active=True`；`cmd start` 仅在未激活时 `reopen_camera()` |
| 7 | 交卷后未释放摄像头 | 已修复 | 新增 `release_camera()`；`monitor_loop` 收到 stop/shutdown、`main()` 收到 stop、程序退出时均释放 |
| 8 | stderr 丢弃、`IsReady` 把故障当就绪、`Send` 无锁 | 已修复 | `ErrorLogged` 事件把 stderr 写入本场 `monitor.log`；`IsReady` 只认 `RanToCompletion`；`Send` 在 `_sync` 锁内写 stdin；`Dispose` 观察故障 Task 避免未观察异常；启动时捕获运行时准备异常 |
| 9 | 倒计时逐秒递减，休眠会延长考试 | 已修复 | 新增 `ExamClock` 纯函数，按 `DateTime.Now` 墙钟差计算；`PauseExamForMonitor` 冻结、`Resume` 重置锚点；`_usedSec` 同源计算 |
| 10 | 刷题/错题练习持续抓拍、中途退出留下无记录图片 | 已修复 | 考中监控只在「考试模式 + 摄像头开启」启动；练习模式隐藏预览、不建监控目录；`OnFormClosing` 写 `ABORT` 日志并删除本场抓拍 |

## 三、交互、健壮性与发布

| # | 问题 | 状态 | 修复方式 |
|---|---|---|---|
| 11 | 文档承诺的快捷键/滚轮未实现、刷题页仍显示考试提示 | 已修复 | 方向键与 Enter 切题；`QuestionView` 可获焦点 + `ApplyWheel`，窗体统一转发滚轮；`KeysHint` 按模式切换文案；须知文案改为真实行为 |
| 12 | 成绩页无「返回首页」 | 已修复 | 成绩页按钮重排，新增「返回首页」：释放摄像头、重置核验状态、刷新准考证号后回入场页 |
| 13 | 高 DPI / 全局异常 / CSV 注入 / 非原子写入 | 部分修复 | 全局异常写入 `文档\低压电工模拟考试\error.log` 并只提示一次；`Csv()` 给 `= + - @` 开头内容加 `'` 前缀；`Save()` 改用 `File.Replace` / `File.Move` 原子替换；`Shown` 改用窗口所在屏幕工作区。**高 DPI 完全自适应未做**：布局仍是 `AutoScaleMode.None` + 硬编码像素，已改为使用当前显示器工作区并在文档明确「建议 100%–125% 单显示器」，彻底修复需重写布局 |
| 14 | 死测试、题库授权、签名与校验值同目录 | 已处理 | `MonitorClientTests.cs` 重写为无摄像头协议/隐私回归测试并纳入 `run-tests.ps1`；新增 `test_monitor_protocol.py` 并进入 CI；真实摄像头测试拆为 `MonitorClientCameraTests.cs`（手动编译）；`UiSmokeTests.cs` 新增最后一题交卷、返回首页、练习不抓拍用例；`build.ps1` 支持可选 Authenticode 签名和稳定版本资源。题库现适用作者提供的 `QUESTION_BANK_LICENSE.md`；正式发布仍建议配置代码签名并通过独立渠道公布 SHA-256 |

另补充：`ExamHistoryStore` 记录写入不再残留 `.tmp`；`MonitorClient` 新增 `ResumeCamera()`；
`Base.cs` 的 `QuestionView` 支持焦点与滚轮；`app.manifest` 保持 `system` DPI 声明
（改动它会让硬编码布局在 per-monitor DPI 下更不可控）。

## 四、验证结果

- `tests\run-tests.ps1`：**12 项逻辑 + 7 组 UI 冒烟 + 22 项协议/隐私全部 PASS**，
  三次 `csc.exe` 编译均零警告。
- `python tests\test_monitor_protocol.py`：`MONITOR_PROTOCOL_TEST_PASS`（CI 亦执行）。
- `scripts\build.ps1`：退出码 0；连续两次构建的 `build\monitor_runtime.zip`
  SHA-256 均为 `8F3D393EE52FAC10BB521C139C10C9FE62D42411F260E620C8AF21F8C52042FE`。
- 产物 `dist\低压电工理论模拟考试_单文件版.exe`：105,397,248 bytes，
  SHA-256 `DA6DDF6542520450B8E3B1713BCCD146916240B1A398AD6224067967278F7B06`，
  与 `.sha256` 文件一致。
- EXE 内嵌的 `monitor_runtime.zip` 与 `build\monitor_runtime.zip` 字节完全一致；
  1662 个条目，包含 `python.exe`、`monitor_helper.py`（含 `LVDG_MONITOR_PROTOCOL_V2`）、
  `runtime-manifest.json` 与两个 ONNX 模型；不含 `Lib/test`、`NEWS.txt`、
  `selftest.txt`、`__pycache__` 或 `.pyc`。

EXE 本身因 .NET Framework `csc.exe` 每次生成不同 MVID，**不承诺字节级可复现**；
可复现的核对锚点是内置运行时 zip 的内容与哈希。

## 五、仍需人工处理的事项

1. **题库授权**：已由作者确认所有权，并以 `QUESTION_BANK_LICENSE.md` 明确为
   仅限本项目使用、禁止未经许可外传和再分发。
2. **代码签名证书**：签名能力已具备，但本地无证书，本次 EXE 仍未签名。
3. **历史缓存清理**：旧版本在 `公共文档\LvdgExam\MonitorRuntime` 遗留约 3.2 GB
   （13 份运行时，含 2 份半解压残留）。新版本不再使用该目录，出于数据安全未自动删除，
   需使用者确认后自行清理；命令见 `docs/usage.zh-CN.md`。
4. **构建临时目录**：修复前的构建流程曾在 `build\monitor_runtime_staging-*` 留下
   约 275 MB 临时副本；新流程已不再产生暂存目录，旧副本需确认后删除。
5. **高 DPI 完全自适应**：需重写全部硬编码布局，未纳入本次修复范围。

---

# 第二轮修复与题库解析（2026-11-14）

对修复后的代码做了第三轮审查，发现 13 项剩余使用缺陷；同批为全部题目补齐解析。
本轮同样更新了源码、脚本、自动测试与全部用户文档，并重新生成单文件 EXE。

## 六、第二轮缺陷修复

| # | 问题 | 状态 | 修复方式 |
|---|---|---|---|
| 1 | 刷题 / 错题练习被强制人脸核验与 18 位证件号 | 已修复 | `StartExam` 的 `monitorActive` 只认「考试模式 + 摄像头开启」；`ValidateIdentityInput(!_practiceMode)` 让练习模式完全免填；`UpdateEntryModeUi` 让练习模式直接进入并禁用核验按钮 |
| 2 | 入场页预填「小明 / 111111111111111111」 | 已修复 | 输入框改为空值 + `EM_SETCUEBANNER` 灰色占位提示；练习模式姓名为空时记录显示「练习者」 |
| 3 | 「再练一套」跳过须知与人脸核验、沿用上一位考生基准 | 已修复 | 新增 `ResetSessionForNewAttempt()`：关闭并重建监控助手、清空 `faceOK` / 人脸基准 / 须知勾选 / 抓拍目录 / 计时；考试模式点「再练一套」回入场页重新核验，练习模式直接重开 |
| 4 | 摄像头故障时考试照常进行、原因误报 | 已修复 | `camera_error` 不再刷新 `_lastMonitorEvent`（否则 7 秒断连判定永不触发）；`camera_reopened` 只恢复心跳、不清空人脸离开计时；watchdog 区分「连接中断」与「人脸离开」并给出对应复检提示 |
| 5 | 首次解压无反馈、保存失败静默、无打印机时打印崩溃 | 已修复 | `MonitorClient.StatusChanged` 分阶段回报解压 / 启动 / 等待摄像头；`Save` 失败在成绩页红色提示并弹窗；`PrintCert` 包 try/catch；全局异常改为每次可见（2 秒节流防刷屏） |
| 6 | 成绩 / 抓拍写在「文档」，可能被云同步 | 已修复 | 新增 `AppPaths`，成绩、抓拍、日志统一写入 `%LOCALAPPDATA%\LvdgExam\Data\`；`LoadAll` 只读兼容旧「文档」记录；隔离测试目录不混入真实数据 |
| 7 | stderr 日志丢失、串场、无节流 | 已修复 | `MonitorClient` 对 stderr 去重 + 每分钟限流；`AppendMonitorLog` 写全局日志（`日志\monitor.log`）并合并重复条数，入场阶段也有落点；换场清空日志状态 |
| 8 | 交卷后 Python 助手进程常驻 | 已修复 | `StopAndReleaseMonitor()` 发 stop 后 `Dispose()` 进程；交卷、返回首页、换场都会调用，摄像头与 ONNX 模型不再占用到关窗 |
| 9 | 旧缓存只在重新解压时才清理 | 已修复 | `EnsureExtracted` 每次启动都执行 `CleanupStaleDirectories`；公共文档旧目录仍不自动删（涉及其他用户数据） |
| 10 | `DateTime.Now` 墙钟受改时间 / NTP 校时影响 | 已修复 | 新增 `MonotonicClock`（`Stopwatch`）并接入计时、暂停、恢复、用时统计；`ExamClock` 保留为可测纯函数 |
| 11 | 低分辨率截断须知按钮 | 已修复 | 须知页 `AutoScroll = true` + `AutoScrollMinSize`，卡片顶部不再强制 40px 留白 |
| 12 | 刷题无「上一题」、答题卡固定 100 格越界 | 已修复 | 「上一题」全模式可用于回看解析（首题禁用），qfoot 自适应布局；`AnswerSheet.CellCount` 按实际题数封顶，绘制 / 命中 / `Done()` 均加边界保护 |
| 13 | 测试缺口 | 已修复 | `run-tests.ps1` 纳入解析校验与 Python 协议测试；CI 增加 `verify`；UI 冒烟补练习免核验、无预填身份、解析展示；协议/隐私测试从 22 项扩到 35 项 |

**测试抓到的真实实现 bug**：`Stopwatch.Stop()` 不清零 `Elapsed`，初版 `MonotonicClock.Pause()`
把暂停前的时间重复累计了一次（`paused=2, afterResume=2`）。已改为「先 Stop → 累加
Elapsed → Reset」，恢复时 Reset + Start；由新增的单调时钟用例覆盖。

## 七、全部题目解析

- `src/explanations.json`：512 道单选（`opts` 逐项对齐选项数）+ 706 道判断
  （`why` 依据 + `fix` 正确说法），共 **2532 条解释**，随 EXE 内嵌。
- 题目视图新增解析区（可滚动）、练习模式「看解析」按钮、考试模式作答后展开；
  成绩页错题回顾、错题本、TXT / CSV 导出全部附带解析。
- `scripts/explanations.py` 提供 `split / merge / validate / verify / sample`；
  分片任务、撰写规范、分片产物保留在 `data/explain/`，人工复核修订在
  `data/explain/overrides.json`。
- **正确性保障**：禁止杜撰标准号、条款号与题外数值；对题库答案与通用教材口径冲突
  或数值疑似录入误差的 7 条（`单选 210/313/485/495`、`判断 439/617/670`），
  解析如实标注差异并给出公认正确知识，不为迁就答案编造错误理由；
  全部存疑条目见 `docs/question-bank-notes.zh-CN.md`。
- `build.ps1` 与 `run-tests.ps1` 都会先跑 `validate`，CI 另跑 `verify` 确保
  `src/explanations.json` 与分片完全一致。

## 八、第二轮验证结果

- `tests\run-tests.ps1`：解析校验 0 错误 + Python 协议 PASS +
  **12 项逻辑 + 7 组 UI 冒烟 + 36 项协议/隐私/解析/单调时钟全部 PASS**，编译零警告。
- `python scripts/explanations.py verify`：合并结果与分片 + 复核修订一致。
- 构建与产物核对见下节「本轮产物」。

## 九、本轮产物

- `dist\低压电工理论模拟考试_单文件版.exe`：**105,883,136 bytes**，
  SHA-256 `107E37441A7C903AE5002DFAA6C5E1913E9285947CE0E379D1BC5B49F3AAECD4`，
  与 `dist\*.sha256` 一致。
- 上述哈希为 2026-11-14 解析逐题复核及“选项两次点击确认”交互上线后的最终产物；内嵌
  `explanations.json` 的 SHA-256 为
  `2B58538F793D38A69522084AC5CAC10DBB500DC2C4F9CA7076799360B4F80790`，
  与 `src\explanations.json` 逐字节一致。
- EXE 内已逐字节核对包含 `src/bank.json`、`src/explanations.json`（version 2，
  512 单选 + 706 判断）与 `build\monitor_runtime.zip`（1662 条目，助手含
  `LVDG_MONITOR_PROTOCOL_V2`）。
- `build\monitor_runtime.zip` SHA-256
  `FF6387898086C7851A24BBCADED4C1B399FCA2EC40F03D0F41B971935A3F205C`；
  连续两次 `-SkipTests` 构建哈希一致（`REPRODUCIBLE=True`）。
  与上一轮不同是因为 `THIRD_PARTY_NOTICES.md`（随运行时打包）新增了解析许可说明。
- EXE 因 `csc.exe` 的 MVID 随机，每次编译哈希不同，**不承诺字节级可复现**；
  可复现锚点是内置运行时 zip。

## 十、仍需人工处理的事项（未变）

Authenticode 证书、公共文档旧缓存（约 3.2 GB）、
`build\monitor_runtime_staging-*` 旧副本（约 275 MB）、高 DPI 完全自适应，
以及题库中存疑条目的本地核对（见 `docs/question-bank-notes.zh-CN.md`）。
