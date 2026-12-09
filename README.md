# 低压电工作业理论模拟考试

<div align="center">

<a href="https://github.com/inkborne/low-voltage-theory-exam/tags"><img alt="Release" src="https://img.shields.io/github/v/tag/inkborne/low-voltage-theory-exam?label=release&style=flat-square&color=f28b18"></a>
<a href="https://github.com/inkborne/low-voltage-theory-exam/actions/workflows/ci.yml"><img alt="Windows CI" src="https://github.com/inkborne/low-voltage-theory-exam/actions/workflows/ci.yml/badge.svg?branch=main"></a>
<a href="LICENSE"><img alt="Code license: MIT" src="https://img.shields.io/badge/code_license-MIT-2ea44f?style=flat-square"></a>
<a href="QUESTION_BANK_LICENSE.md"><img alt="Question data: restricted" src="https://img.shields.io/badge/data_license-restricted-d73a49?style=flat-square"></a>
<br>
<img alt="Windows 10/11 x64" src="https://img.shields.io/badge/Windows-10%2F11_x64-0078D4?style=flat-square&logo=windows11&logoColor=white">
<img alt="C# .NET Framework WinForms" src="https://img.shields.io/badge/C%23-.NET_Framework_4.x-512BD4?style=flat-square&logo=dotnet&logoColor=white">
<img alt="Python 3.12 and OpenCV 5" src="https://img.shields.io/badge/runtime-Python_3.12_%2B_OpenCV_5-3776AB?style=flat-square&logo=python&logoColor=white">
<img alt="Question bank: 1218 questions" src="https://img.shields.io/badge/question_bank-1%2C218_questions-2563EB?style=flat-square">
<img alt="Error-prone question bank: 500 questions" src="https://img.shields.io/badge/error--prone-500_questions-7C3AED?style=flat-square">
<br>
<img alt="Offline first" src="https://img.shields.io/badge/offline-first-4B5563?style=flat-square">
<img alt="Privacy first" src="https://img.shields.io/badge/privacy-first-0F766E?style=flat-square&logo=shieldsdotio&logoColor=white">
<img alt="Community health: 100%" src="https://img.shields.io/badge/community_health-100%25-16A34A?style=flat-square">
<img alt="Last commit" src="https://img.shields.io/github/last-commit/inkborne/low-voltage-theory-exam?style=flat-square&color=475569">

</div>

一个面向 Windows 10/11 的本地、非官方低压电工理论练习工具。程序提供考试模式、
刷题模式、错题练习、**易错题精练（500 道专项题库）**、**逐题解析**、自由切题、
提前交卷和本地摄像头一致性监测，可将监控运行时内置为单个 EXE。

> [!WARNING]
> 本项目不是官方考试系统，不连接官方题库或监考平台，也不构成真实考试成绩、
> 特种作业操作证或任何官方认证。人脸比对仅用于本地流程演练，不能替代人工核验。
>
> 使用前必须阅读 [完整免责声明、使用条款与风险提示](DISCLAIMER.md)。该声明适用于
> 本项目的历史版本、当前版本、后续版本、分支、发行包和派生版本，并覆盖
> 非官方性质、题库与解析误差、模拟成绩、人脸与隐私、监控与防作弊限制、数据丢失、
> 第三方组件、未签名 EXE、兼容性、责任限制和禁止用途。不同意该声明请停止使用。

## 界面预览

> 截图由自动化 UI 测试生成，使用模拟数据；姓名、证件号和准考证号已脱敏。

<p align="center">
  <a href="docs/images/entry.png"><img src="docs/images/entry.png" width="49%" alt="模式选择与入场核验"></a>
  <a href="docs/images/exam.png"><img src="docs/images/exam.png" width="49%" alt="正式模拟考试与分页答题卡"></a>
</p>

<p align="center">
  <a href="docs/images/practice.png"><img src="docs/images/practice.png" width="100%" alt="刷题即时反馈与逐题解析"></a>
</p>

<p align="center"><sub>模式选择 · 本地核验 · 90 分钟考试 · 分页答题卡 · 即时判题 · 逐题解析</sub></p>

## 功能

- **全部 1218 道题带解析**：512 道单选逐项说明「为什么选它、其它选项错在哪」；
  706 道判断说明成立依据，错误陈述另附「正确说法」。解析可随题目滚动查看。
- 刷题 / 错题练习答题后立即展开解析，未作答时也可点「看解析」主动查看；
  考试模式提交后不显示对错、正确答案或解析，交卷后才在成绩页回顾。
- 成绩页错题回顾、错题本、TXT / CSV 错题导出均附带解析。
- **500 道易错题专项库**：从 1218 道原题中按可复现的易错度评分精选（290 判断 +
  210 单选、14 类知识点），题目与解析原样沿用已复核内容，不新编题、不改动判分口径。
  筛选口径见 [易错题筛选说明](docs/error-prone-selection.zh-CN.md)。
- **易错题精练模式**：首次完整覆盖 500 道专项题；最近一次答对的题下一轮不再出现，
  错题继续保留。逐题落盘、可断点续刷，解析框置顶显示考点、易错等级与易错原因。
- 考试模式：90 分钟、100 题；可通过左右按钮或右侧题号自由切题，交卷前可反复改选，
  交卷后答案锁定。过程中不显示分数，只有交卷或时间到后才显示成绩。
- 答题卡每页显示 100 题，长练习卷可用翻页按钮或鼠标滚轮查看全部题号；
  判断题和单选题分区按整卷真实题数计算。
- 考试模式单击选项即提交；刷题、错题练习和易错精练仍保留两次点击确认，降低误触风险。
- 支持提前交卷；最后一题的「交　卷」按钮与顶栏交卷按钮均可使用。
- 所有答题/刷题页面底部均有放大的“返回主页”按钮；考试模式返回会放弃本场，
  刷题模式返回会保留已自动保存的练习进度。
- 计时基于 `Stopwatch` 单调时钟：改系统时间、NTP 校时、系统休眠都不会改变考试时长；
  人脸复检期间计时冻结且不会重复累计。
- 刷题模式：不计时、即时反馈、手动进入下一题。
- 题库保留 1218 条原始记录；普通刷题会按 NFKC、空白和标点归一化题干去重，
  首次完整覆盖 1215 道不同题目；答对题移出后续范围，答错题继续保留。
- 错题刷题模式：自动汇总历史错题（最多载入 500 条），逐题即时反馈。
- **刷题 / 错题练习不需要人脸核验，也不强制填写姓名和身份证号**；考试模式无论
  摄像头开关都校验姓名与 18 位证件号，证件号一律脱敏后落盘。
- 入场页每次启动自动生成模拟姓名和带校验位的 18 位模拟身份证号，可手动修改。
- 刷题与错题练习不启动考中抓拍、不生成监控目录；只有「考试模式 + 摄像头开启」才会监测。
- 摄像头故障（约 7 秒无心跳）或人脸离开画面（约 15 秒）都会暂停计时并冻结答题，
  复检通过后恢复；两种原因分别提示，不会把摄像头断连误报成「人脸离开」。
- 每次考试、普通刷题、错题练习和易错精练都会保存本地记录；支持「返回首页」重新选择模式，
  考试模式点「再练一套」会重新走考生须知与人脸核验，不沿用上一位考生的人脸基准。
- 键盘：A–D / 1–4 作答、M 标记、→ / Enter 等同「下一题」、←/→ 自由切题；
  鼠标滚轮可查看长题目与长解析。
- 交卷、返回首页、中途退出都会关闭监控助手进程并释放摄像头；中途退出写入 `ABORT`
  日志并清理本场抓拍。
- 单文件发布：目标电脑不需要另装 Python、OpenCV 或模型文件夹。

## 用户快速开始

从 GitHub Releases 下载 `低压电工理论模拟考试_单文件版.exe`，复制到任意可写目录后
运行（约 106 MB）。首次启用摄像头时，程序会在界面上提示正在解压内置监控运行时，
目标目录为当前用户私有目录：

```text
%LOCALAPPDATA%\LvdgExam\MonitorRuntime\<运行时内容哈希>\
```

成绩、抓拍和日志全部放在当前用户私有目录，**不再写入「文档」**，避免 OneDrive /
企业漫游把人脸照片同步到云端：

```text
%LOCALAPPDATA%\LvdgExam\Data\考试记录\       成绩 JSON、易错精练进度 error-prone-progress.json
%LOCALAPPDATA%\LvdgExam\Data\监控记录\       本场抓拍与 monitor.log
%LOCALAPPDATA%\LvdgExam\Data\日志\           monitor.log（全局）、error.log
```

旧版本写在 `文档\低压电工模拟考试\` 的记录仍会**自动读取**（只读，不再写入），
因此升级不会丢历史成绩与错题。

> 更完整的操作说明见 [docs/usage.zh-CN.md](docs/usage.zh-CN.md)，纯文本版本见
> [docs/quick-start.zh-CN.txt](docs/quick-start.zh-CN.txt)。
> 两轮缺陷修复清单见 [docs/fix-report-2026-11-13.zh-CN.md](docs/fix-report-2026-11-13.zh-CN.md)，
> 本次易错题专项库变更见 [docs/error-prone-feature-2026-11-15.zh-CN.md](docs/error-prone-feature-2026-11-15.zh-CN.md)，
> 题库口径存疑条目见 [docs/question-bank-notes.zh-CN.md](docs/question-bank-notes.zh-CN.md)，
> 500 道易错题的筛选口径见 [docs/error-prone-selection.zh-CN.md](docs/error-prone-selection.zh-CN.md)。

## 题库解析

`src/explanations.json` 是随程序内嵌的解析库，与 `src/bank.json` 按题干一一对应：

- **单选题**：`opts` 数组与选项数完全一致，正确项以「正确：」说明依据，其余以
  「错误：」具体指出概念错在哪（张冠李戴、适用范围不符、方向相反、违反安全原则等）。
- **判断题**：`why` 说明陈述成立 / 不成立的依据；`a=0`（错误陈述）另给 `fix`，
  即改正后的正确说法。
- 解析依据低压电工作业安全技术培训考核通用教材与现行国家标准的**通用表述**编写，
  不杜撰标准号、条款号或题目外的数值。
- 少数题目的既定答案与通用教材口径存在分歧或数值疑似录入误差，解析中会**如实标注
  差异**，不给错误说法编造理由；详见 [题库口径说明](docs/question-bank-notes.zh-CN.md)。

解析的工程源文件保存在 `data/explain/`（分片任务、撰写规范、分片产物、人工复核修订），
可复核、可重新生成：

```bash
python scripts/explanations.py split      # 从 bank.json 生成分片任务
python scripts/explanations.py merge      # 合并分片 + 人工复核修订 -> src/explanations.json
python scripts/explanations.py validate   # 覆盖率、选项对齐、占位内容、结论一致性
python scripts/explanations.py verify     # 确认合并结果与分片完全一致
python scripts/explanations.py sample 20 # 随机抽检 20 题
```

`build.ps1` 与 `run-tests.ps1` 都会先执行 `validate`；CI 还会执行 `verify`。

## 易错题专项库与「易错题精练」

`src/error-prone.json` 是从原题库 1218 道题中**精选**的 500 道易错题（290 判断 +
210 单选），题干、选项、答案和逐项解析全部原样沿用已复核的原题与解析，只额外附上
知识点、易错等级和「为什么容易错」。因此它不改变判分口径，也不引入新的解析正确性
风险。评分维度包括数值参数、否定/禁止表述、反向选择题、易混概念、错误陈述判断、
法规长条文、口径分歧等，规则可复现：

```bash
python scripts/select-error-prone.py            # 生成专项库 + data/error-prone/selection-report.json
python scripts/select-error-prone.py --check    # 校验产物与规则、原题、解析完全一致
```

`build.ps1`、`run-tests.ps1` 与 CI 都会执行 `--check`，不一致就拒绝出包。
入场页选择「易错题精练」后，本轮自动使用**全部尚未掌握的专项题**：

- 首次完整覆盖 500 题；最近一次答对的题不再抽到，答错题继续保留；
- 按易错等级与个人错题记录加权排序，越常错的题越优先出现；
- 每答一题立即写盘，下次进入可「接着上轮」断点续刷；
- 解析框置顶显示考点、易错等级与「为什么容易错」，错题导出同样带上；
- 与刷题 / 错题练习一样无需人脸核验、不计时、不抓拍。

进度保存在 `%LOCALAPPDATA%\LvdgExam\Data\考试记录\error-prone-progress.json`，
只含题号与对错统计，不含身份信息或人脸图像。完整筛选口径、特征分值表、知识点
分布与模式说明见 [docs/error-prone-selection.zh-CN.md](docs/error-prone-selection.zh-CN.md)。

普通刷题进度单独保存到
`%LOCALAPPDATA%\LvdgExam\Data\考试记录\practice-progress.json`。入场页
「重置练习进度」会同时清除普通刷题和易错精练的已答状态、断点与统计；考试记录和
错题本不会被删除。

## 项目结构

```text
.github/workflows/   GitHub Actions 持续集成
CHANGELOG.md         版本变更记录
CODE_OF_CONDUCT.md   社区行为准则
DISCLAIMER.md        完整免责声明、隐私、监控、责任限制和禁止用途
build/               本地构建缓存和便携运行时（不提交）
data/error-prone/    500 道易错题的筛选报告（选题分布、特征覆盖、高分样例）
data/explain/        题库解析的分片任务、撰写规范、产物与人工复核修订
dist/                单文件 EXE、校验文件（不提交）
docs/                用户文档、易错题筛选说明、修复报告与历史评审归档
docs/images/         README 使用的脱敏界面预览图
models/              模型下载说明和本地 ONNX 文件（不提交）
monitor/             摄像头助手和 JSON 行协议
SECURITY.md          安全问题报告与本机隐私说明
SUPPORT.md           支持范围、问题分流和敏感信息要求
scripts/             模型下载、运行时准备、解析与易错题筛选工具、发布构建脚本
src/                 C# WinForms 主程序、bank.json、explanations.json、error-prone.json
tests/               规则、界面、监控协议、解析、易错专项与隐私回归测试
QUESTION_BANK_LICENSE.md  题库及其派生数据的独立使用许可
```

## 开发与构建

先准备两个不进入 Git 的大体积依赖：

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\fetch-models.ps1
powershell -ExecutionPolicy Bypass -File .\scripts\prepare-monitor-runtime.ps1
```

然后运行测试并生成单文件：

```powershell
powershell -ExecutionPolicy Bypass -File .\tests\run-tests.ps1
powershell -ExecutionPolicy Bypass -File .\scripts\build.ps1
```

产物位于：

```text
dist\低压电工理论模拟考试_单文件版.exe
dist\低压电工理论模拟考试_单文件版.exe.sha256
build\monitor_runtime.zip
```

`prepare-monitor-runtime.ps1` 使用官方 Python 3.12.10 嵌入式包，解压后固定写入
`python312._pth`（启用 `import site`、加入 `Lib\site-packages`），并把
`requirements.txt` 中的固定依赖安装到该目录，最后实际导入 `cv2` / `numpy` 验证。
`build.ps1` 同时支持这一标准布局与依赖位于根目录的旧版完整 Python 目录，会：

- 校验 `python.exe`、`cv2`、模型哈希、监控助手协议标记、题库解析与易错专项库校验结果；
- 从运行时目录直接生成 zip，剔除 `Lib/test`、`__pycache__`、`*.pyc` 等冗余；
- 写入 `runtime-manifest.json`（记录布局、cv2 位置、协议版本），供 EXE 解压时核对；
- 不复制上千个文件的暂存目录，连续两次构建得到的内置运行时 zip 字节一致；
- 把 `bank.json`、`explanations.json` 与 `error-prone.json` 一起作为资源嵌入 EXE。

EXE 由 .NET Framework 4.x 的 `csc.exe` 编译，其 MVID 每次编译都不同，因此
**不承诺 EXE 字节级可复现**；可复现的锚点是 `build\monitor_runtime.zip` 的内容与哈希。

### 可选 Authenticode 签名

维护者如有代码签名证书，可在构建前设置环境变量，构建脚本会在计算 SHA-256 之前签名：

```powershell
$env:LVDG_SIGN_PFX = "C:\path\to\cert.pfx"
$env:LVDG_SIGN_PASSWORD = "证书密码"       # 可选
$env:LVDG_SIGN_TIMESTAMP = "http://timestamp.digicert.com"  # 可选
powershell -ExecutionPolicy Bypass -File .\scripts\build.ps1
```

未配置证书时构建照常进行，产物仍为未签名 EXE。

### 构建环境

- Windows 10/11 x64、PowerShell 5.1+、.NET Framework 4.x 的 `csc.exe`
- Python 3.12 x64（准备便携运行时）；任意可用 Python 3（解析校验与协议测试）
- 发布构建需要网络以下载 Python、依赖和模型

Windows 上 `python` 常被 Microsoft Store 应用执行别名抢占，构建与测试脚本通过
`scripts/python-utils.ps1` 逐个验证解释器候选后调用，避免误用别名。

## 测试策略

```powershell
# 解析校验 + 易错专项库校验 + Python 协议 + 逻辑(12) + 页面与交卷(7 组)
# + 协议/隐私/解析/时钟(36) + 完整覆盖/掌握状态/断点续刷/重置
powershell -ExecutionPolicy Bypass -File .\tests\run-tests.ps1
```

`run-tests.ps1` 现在也负责运行 `scripts/explanations.py validate`、
`scripts/select-error-prone.py --check` 与 `tests/test_monitor_protocol.py`，
无需再单独执行。`tests/MonitorClientCameraTests.cs`
是 C# 侧真实摄像头端到端测试，需与 `src\*.cs` 一起单独编译运行，不进入 CI。
GitHub Actions 会运行全部无需摄像头的自动测试、题库解析校验与分片一致性检查。

## 摄像头与隐私

- 摄像头开关关闭或练习模式时，不启动监控助手、不做人脸核验、不保存抓拍；
  仅考试模式校验姓名与证件号格式。
- 图像只在本机内存与本机私有目录中使用，没有遥测或上传逻辑。
- 人脸特征只在当前 Python 进程内存中保存，不写入独立特征数据库；交卷 / 返回首页
  会关闭该进程，换场不会沿用上一位考生的人脸基准。
- 抓拍文件包含个人图像，操作者应在使用前取得明确同意，并设置合理的保存期限。
- 中途退出考试会写 `ABORT` 日志并删除本场抓拍；成绩记录里只保存脱敏证件号。
- 监控助手 stderr 会去重限流后写入全局日志（入场核验阶段也有落点），本场另存一份；
  交卷后摄像头立即释放。
- 监控运行时只解压到当前用户私有目录，并校验 `.ready` 标记与助手协议标记；
  每次启动都会清理半解压残留与 14 天未使用的旧版本目录。
- 本程序不提供官方身份核验、监考或防作弊能力。

## 已知限制

- 界面采用 `AutoScaleMode.None` 与硬编码像素布局，系统 DPI 感知声明为 `system`。
  程序使用窗口所在显示器的工作区，须知页在高度不足时可滚动，但**仍建议以
  100%–125% 显示缩放、单显示器使用**；完全自适应需要重写布局。
- EXE 未附带 Authenticode 证书（需维护者自备）。`.sha256` 与 EXE 放在同一目录时防护
  有限，正式发布应通过独立渠道公布校验值。
- 题库中少数题目的既定答案与通用教材口径存在分歧或数值疑似录入误差，已在解析中
  标注，但**判分仍以题库答案为准**；正式备考请以当地指定题库与现行标准原文为准。
- 500 道易错题是**基于题干文本特征的可复现工程评分**选出的，不是官方统计的
  真实错误率榜单；它只影响练习抽题，不影响任何判分口径。
- 题库采用独立限制性使用许可，不允许未经作者许可外传或再分发，详见下节。

## 题库与许可证

项目代码采用 [MIT License](LICENSE)。第三方组件及其许可证见
[THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。

`src/bank.json` 由本项目作者提供，不纳入 MIT 代码许可。题库、
`src/explanations.json`、`src/error-prone.json` 及 `data/explain/`、`data/error-prone/`
中的派生数据仅允许用于构建、运行和以个人学习为目的使用本项目；未经作者书面许可，
严禁外传、转载、镜像、再分发或打包到其他产品。完整条款见
[QUESTION_BANK_LICENSE.md](QUESTION_BANK_LICENSE.md)。

## 完整免责声明

[DISCLAIMER.md](DISCLAIMER.md) 是项目唯一的完整免责声明文本，程序入场页和考生须知页
均可直接打开同一份全文。它明确说明：

- 本项目不是官方平台，不代表真实考试、培训、身份核验、监考或认证；
- 题库答案、解析、易错度、成绩和模拟成绩单均可能存在误差，不应作为现场作业、
  安全决策或官方证明使用；
- 人脸检测和身份相似度不构成活体、防伪、防替考或防作弊保证；
- 人脸、姓名、证件号和抓拍属于敏感数据，使用者必须取得同意并自行管理保存期限；
- 本地数据可能因系统、磁盘、权限、恶意软件或误操作而泄露、损坏或丢失；
- 程序可能不兼容某些系统、硬件、驱动、DPI、虚拟摄像头或远程桌面环境；
- EXE 可能未签名，下载者应从可信来源获取并核对独立公布的 SHA-256；
- 在适用法律允许的最大范围内，作者和贡献者不提供任何明示或默示保证，并限制责任。

## 发布约定

- 不把 EXE、便携运行时和 ONNX 模型提交到 Git 历史。
- GitHub Release 只上传构建产物和 SHA-256 校验文件，并另行公布校验值。
- 发布前至少运行 `tests\run-tests.ps1`（含解析校验）；摄像头相关改动还需在真实设备上测试。
- 发布前确认 `QUESTION_BANK_LICENSE.md` 已随仓库保留，并尽可能使用 Authenticode 证书签名。
- 不要声称这是官方软件、官方题库或官方监考系统。

## 社区与支持

- 参与讨论和贡献前请阅读 [CODE_OF_CONDUCT.md](CODE_OF_CONDUCT.md)。
- 提交问题前请阅读 [SUPPORT.md](SUPPORT.md)，并确认问题不属于私密安全事项。
- Bug 和功能建议请使用仓库 Issue 模板；安全漏洞请使用 GitHub 私密安全报告通道。
- Pull Request 模板包含测试、隐私、许可证和免责声明检查项。
