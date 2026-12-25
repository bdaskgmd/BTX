# BTX · 第一代 — 多智能体协作工作台

原生 Windows 桌面程序（C# / WinForms 全自绘 GDI+，.NET Framework 4.6.1 单文件 `BTX.exe`，无需安装）。
产品结构参照 [Mira](https://mira.pro)（Space / Host 空间模型、BTX Bot 派单、Sessions 并行舞台、共享文档列、协作 Chats），视觉融合 **Win7 Aero** 玻璃质感与 **Win8 Metro** 磁贴 / 开始屏 / Charms 超级按钮栏。

> 深度对接本机真实 CLI：直接驱动原生 `claude`（Claude Code）与 `codex`（Codex CLI）子进程，真实流式输出、真实 `can_use_tool` 权限门控、真实中断恢复、真实 Git 操作——没有假按钮、假 Toast、假进度、假提交。
>
> **真实 AI 大脑**：BTX Bot 不再是关键词规则——意图理解、拆单派单、定时识别与对话回复全部由真实大模型完成（默认本机 Claude Code CLI 一次性结构化调用，实测约 9~20 秒 / 约 $0.002 一次；也可切换任意 OpenAI 兼容 API、Anthropic 原生 API 或 Codex CLI）。
>
> **格点（Lattice）动态视觉层（v1.2）**：整窗叠加 24px 点阵 + 行波高亮 + 斜向波带内「网格骨架生长 → 完整 → 收缩解构沉淀为格点」的连续动画；每次切换页面播放 760ms「网格骨架向中线收缩」入场解构；关键组件悬停时清晰高亮并浮出带实时状态的介绍卡。

![Sessions · Aero](screenshots/01-sessions-aero.png)

## 目录结构

```
BTX-src/            C# 源码（18 个 .cs + BTX.csproj + build.ps1 + 测试报告）
screenshots/        32 张由程序自身 --capture 模式抓取的真实界面截图
README.md
```

## 快速开始（直接运行）

1. 在 [Releases](https://github.com/bdaskgmd/BTX/releases) 下载 `BTX.exe` 双击运行（Windows 7 SP1 需 .NET Framework 4.6.1+；Windows 10/11 系统自带）。
2. 新建会话默认 `RuntimeMode = 本机 CLI`，直接启动本机已安装并登录的 Claude Code / Codex CLI，**会消耗当前本机账号的真实模型额度**（单轮通常约 $0.002–0.01）。
3. 会话内可切换为「演示沙盒」体验纯本地状态机，沙盒输出明确标注「演示沙盒 · 非真实 CLI 输出」，绝不伪装真实模型结果。
4. BTX Bot 调度由**真实 AI 大脑**驱动：默认走本机已登录的 Claude Code CLI（每次约 9~20 秒、约 $0.002）；可在 `Agents Hub → AI 大脑` 切换为 OpenAI 兼容 API / Codex CLI / 关闭（退回本地规则路由），并点「真实测试连接」做一次真实往返验证。
5. 本地数据保存在 `%USERPROFILE%\.btx\`（`state.json`、`ui.cfg`、`exports\`）。

## 真实 CLI 集成（Claude Code / Codex）

| 能力 | 实现 |
| --- | --- |
| 原生子进程 | 解析真实 `claude.exe` 原生二进制（拒绝 `.ps1` 包装脚本），绑定 Windows `JobObject` 防止孤儿进程 |
| 流式协议 | Claude `--input-format stream-json --output-format stream-json --include-partial-messages`，`stream_event` 逐 token 实时上屏，`assistant` / `result` 完整帧到达后自动去重收敛 |
| 真实权限门控 | `can_use_tool` 回调弹权限卡：「允许一次」（`allow`）/「始终允许」（本会话工具白名单）/「拒绝并说明」（自定义理由通过 `deny` 回传给模型） |
| 中断与恢复 | 运行中 `interrupt` 结束当前轮，原 `session_id` 保留，可立即继续对话 |
| Lazy Fork 惰性分叉 | 分叉创建时不启动进程；首次发送才携带 `--resume <源> --fork-session` 启动并生成全新独立 `session_id` |
| Codex | `codex exec --json` 子进程，stdin 写入 prompt，解析 JSONL 回填 `thread_id` 并 `resume` 续聊 |
| 队列参数快照 | 消息排队时冻结当时模型 / 推理强度 / 额度来源 / 账号标签 / 发送人，切模型后队列仍按快照执行 |
| 全局账号绑定 | Claude / Codex 账号配置按 Agent 全局生效；只读检测 `~/.claude`、`~/.codex/auth.json` 存在性（不读取、不上传密钥） |

## 真实 AI 大脑（BTX Bot 调度）

BTX Bot 的每一条消息都会连同工作台实时快照（助手名册与职责、进行中的工作项、已有自动化、最近对话）交给真实大模型；模型输出受**严格 JSON Schema** 约束（顶层 `intent` / `reply` / `tasks[]` / `schedule` 全部必填），引擎再据此真实执行：

| 模型意图 | 引擎真实动作 |
| --- | --- |
| `chat` | 直接把模型生成的中文回复写回频道（带 `AI · 引擎/模型` 标签），不创建任何工作项、不启动助手 |
| `dispatch` | 按模型给出的 1~3 个任务与**模型选定的助手**（按 Name / Handle 匹配名册，匹配不到才回退启发式）各建 1 个工作项 + 独立会话并启动真实 CLI；派单消息挂 `WorkItemIds` / `SessionIds`，标「AI 实际派单」 |
| `schedule` | 按模型给出的名称 / 指令 / 间隔创建 Host 隔离的真实 Automation（间隔强制钳制 ≥ 10 分钟） |

| 运行模式（Agents Hub → AI 大脑） | 行为 |
| --- | --- |
| 自动（默认） | 填了 API Key 就走 OpenAI 兼容 API，否则走本机 CLI（Claude Code / Codex） |
| OpenAI 兼容 API | `POST {Base URL}/chat/completions`（Bearer 鉴权，解析 `choices[0].message.content`）；Base URL 含 `anthropic.com` 时自动改用原生 `/v1/messages` + `x-api-key` |
| 本机 CLI | Claude：`claude -p --output-format json --model <haiku/sonnet/opus> --tools "" --no-session-persistence --effort low --json-schema <严格 Schema>`；Codex：`codex exec --ephemeral --skip-git-repo-check -s read-only --output-schema <file> -o <file> -`（prompt 经 stdin 以 UTF-8 无 BOM 写入） |
| 关闭 | 不发起任何模型调用，退回本地关键词规则路由（消息标注【本地规则兜底】） |

- **异步不卡 UI**：发出消息立即上屏并显示「BTX Bot 正在思考…（真实 AI 调度 · 引擎名）」气泡，后台线程调用模型，`Tick()` 在 UI 线程回收结果；同频道思考期间的后续消息自动排队依次处理；超过 150 秒的调用由看门狗按失败处理。
- **失败透明**：模型调用失败或输出无法解析时，追加一条「⚠ AI 调度大脑本次调用失败：<真实错误>」系统消息并自动退回本地规则路由，同时累计 `Failures` 与 `LastError`，在 AI 大脑面板可查。
- **面板与真实测试**：`Agents Hub → AI 大脑 · 真实调度` 可切换运行模式与 CLI 引擎（Claude Code / Codex），填写 Base URL / API Key（输入框遮罩 + 已填写/未填写胶囊）/ API 模型 / CLI 模型；状态卡显示当前调度大脑、上次调用的引擎 / 实际模型 / 延迟 / 费用，以及累计调用与失败次数；「真实测试连接」按当前面板配置真实调用一次模型并校验返回的调度 JSON。
- **费用与凭据**：API Key 只保存在本机 `%USERPROFILE%\.btx\state.json`（明文，请勿分享该文件）；一次 Bot 调度实测约 $0.0018–0.002（Claude Code · haiku，9~20 秒）。切到「关闭」或使用规则兜底不产生任何模型费用。

## 骨架与规则闭环（New / Classic）

- **左轨**：顶部空间图标（本机绿 / 协作青 / SSH 紫外缘圆点徽章）与空间菜单（Host 信息、空间设置、版本、全部空间、开启为协作空间、Host 数据目录）；底部圆形头像菜单。
- **右轨底部四个固定沉底入口**（New / Classic 一致）：Credit · Notifications · Appearance · Feedback。
- **New 并行舞台**：Group 场景分组（各空间独立、关闭分组不杀后台会话）→ 分屏窗格 `1×1 / 1×2 / 2×1 / 2×2` → 会话 Tab 栈；右侧常驻 Bot 助手栏（对话 / 助手工作项）。
- **Classic 经典界面**：
  - 仅协作空间有 chat 与 BTX Bot：左栏显示协作频道列表，频道切换与右侧消息流实时联动；
  - 本机个人（非协作）空间点 Chat 直接落到 Sessions 并弹规则说明层（提供「切到 New 并进入 Chats」「将本机空间开启为协作空间」两个真实出口）；
  - SSH 空间无聊天，直接落 Sessions；
  - New ↔ Classic 随时无损切换。
- **文档 Tile 栈**：文档只进 `DocumentStack`，不进会话窗格的 `Slot.Items`；舞台已有文档列时跨窗格复用同一列并切/加内部 Tab；关闭文档列后会话自动回满全宽。
- **Git 真实性**：非 Git 目录明确显示「非 Git 仓库」并提供真实 `git init` 引导；真实仓库的分支、`git status` 更改列表、`+N/-M` 统计、红绿 unified diff、`git log` 历史与「提交到分支」全部来自真实 `git` 命令。
- **视觉**：Aero 暖白 / Aero 暗夜 / Metro 纯色三套皮肤；Win7 开始菜单；Win8 Metro 全屏开始屏（`F12`）；Win8 Charms 设置栏（`Ctrl+C`）。

## 格点视觉层（Lattice）与浮动介绍（v1.2）

整窗以 24px 格点阵为底（`Lattice.cs`），由 `Environment.TickCount` 驱动连续全动态，无静态贴图、无外部资源：

| 层 | 行为 |
| --- | --- |
| 行波格点 `Backdrop` | 焦点沿 Lissajous 轨迹游走，衰减正弦波纹扫过点阵并逐级点亮格点（三级亮度 / 尺寸，每 4×4 一个主格点） |
| 斜向波带骨架 `SkeletonBand` | 一条斜向波带持续穿越画布：前 110px 从格点位置生长出 48px 网格骨架线 → 中段 140px 完整骨架 → 后 180px 收缩解构、交点沉淀为发亮格点；远场只留固定哈希十字刻度（不闪烁） |
| 页面入场解构 `Deconstruct` | 每次切换页面（导航 / 返回 / 前进）播放 760ms 入场：整页网格骨架向中线收缩、交点格点长大接管、扫描线与薄光带自上而下推进；弹窗打开同样播放 640ms 入场 |
| 卡片洗底 + 取景括号 | Hero 卡、建议卡、思考气泡叠加格点洗底 `CardWash` + 四角取景括号 `Brackets` + 边缘刻度 `EdgeTicks`；悬停的建议卡加取景括号 |
| 轨道装饰 `RailDeco` | 左右轨 16px 点纹 + 沿内侧边缘往复滑行的发光节点与刻度短线 |
| 点线 / 抓手 / 节点 | 浮卡与弹窗的点线分隔 `DotsRow`、3×2 格点抓手 `Grip`、脉冲节点 `Node` |

三套皮肤自动换色：Aero 暖白（低对比灰蓝点）/ Aero 暗夜（淡蓝点 + 行波高亮）/ Metro 纯色（强调色点）。

**组件清晰表现 · 浮动介绍（`MainForm.Intro.cs`）**：鼠标悬停关键组件时，组件本身获得「柔光描边 + 四角取景括号 + 右上角脉冲格点」的清晰高亮，旁边浮出 328px 介绍卡（easeOutCubic 160ms 入场，位置自动避让：右侧 → 左侧 → 下方），包含渐变图标块（带格点微纹）、标题、副标题、快捷键 pill、点线分隔、说明正文、**实时状态行**（来自真实数据，如「会话 3 个 · 运行中 1 · 待你回答 0」）与操作提示。已接入组件：标题栏空间芯片 / Turn Island、返回 / 前进 / 地址栏 / 刷新 / 搜索 / Charms、左轨空间头像与 7 个导航项、右轨 Robot / Overview / Running pages / Get started 与底部 4 个固定入口、任务栏开始 / Metro / 主任务 / 数据在本机 / 额度 / 网络 / 时钟、Hero「换一批」与 3 张建议卡、AI 大脑 4 个运行模式胶囊、CLI 引擎胶囊、Bot Dock 两个 Tab、弹窗关闭按钮。

## 界面预览

| | |
| --- | --- |
| ![](screenshots/01-sessions-aero.png) 并行 Sessions（Aero 暖白） | ![](screenshots/13-sessions-grid-aerodark.png) 2×2 四宫格（Aero 暗夜） |
| ![](screenshots/03-chats-bot-messages.png) BTX Bot 对话与派单工作项 | ![](screenshots/05-library-metro-tiles.png) 资料库 Metro 磁贴 |
| ![](screenshots/07-workspaces-git-diff.png) Workspaces · 真实 `git diff` 红绿行 | ![](screenshots/22-doc-panel-open.png) 权限确认卡 + 队列快照 + 共享文档列复用 |
| ![](screenshots/23-classic-collab-chat.png) Classic 协作频道联动 | ![](screenshots/24-classic-local-chat-blocked.png) Classic 非协作规则说明层 |
| ![](screenshots/29-ai-brain-config.png) Agents Hub · AI 大脑（真实调度配置与最近调用状态） | ![](screenshots/28-bot-ai-brain-reply.png) BTX Bot 真实 AI 大脑回复（带 `AI · Claude Code` 标签） |
| ![](screenshots/27-bot-ai-thinking.png) 真实调用进行中 · 「正在思考…」气泡 | ![](screenshots/26-agents-hub-global-binding.png) Agents / Models / Plugins / AI 大脑 四 Tab |
| ![](screenshots/32-lattice-deconstruct.png) 页面入场 · 网格骨架解构（固定进度 0.44） | ![](screenshots/02-chats-bot-hero.png) 斜向波带内网格骨架生长 / 解构 + 格点洗底 Hero 卡 |
| ![](screenshots/30-hover-intro-hero-card.png) 建议卡悬停 · 清晰高亮 + 浮动介绍卡（Aero 暖白） | ![](screenshots/31-hover-intro-nav-dark.png) 左轨「会话」悬停 · 实时状态浮动介绍卡（Aero 暗夜） |
| ![](screenshots/15-win7-start-menu.png) Win7 开始菜单 | |

全部 32 张截图见 [`screenshots/`](screenshots)。

## 编译

```powershell
powershell -ExecutionPolicy Bypass -File .\BTX-src\build.ps1 -CopyToRoot
```

需要 Visual Studio 2022 BuildTools 的 MSBuild（或 VS2022）。脚本会自动生成多尺寸图标并通过 MSBuild 编译 `BTX.csproj`（Release / AnyCPU），输出 `BTX-src\bin\Release\BTX.exe`。

## 自动化验收（测试数据物理隔离）

三个命令行模式启动时自动把 `BTX_DATA_DIR` 指向 `%TEMP%\btx-test-data-<pid>`，**不读取、不覆盖、不删除**你的 `%USERPROFILE%\.btx` 真实数据，结束后自动清理。

```powershell
# 1) 核心状态机不变量 + 全页面/弹窗/三皮肤绘制自检（离线，不消耗额度）
.\BTX.exe --selftest selftest-result.txt     # 结果：RESULT: ALL PASS (failures=0)

# 2) 真实 CLI 端到端集成测试（调用本机 claude / codex，消耗极小额额度）
.\BTX.exe --clitest clitest-result.txt       # 结果：RESULT: ALL PASS (failures=0)

# 3) 自动抓取 32 张真实界面截图（PrintWindow，不抢前台焦点）
.\BTX.exe --capture .\screenshots
```

`--selftest` 额外覆盖真实 AI 大脑的确定性链路：`dispatch` 按模型选定助手建工作项/会话、`chat` 直接回复且不建工作项、`schedule` 建自动化并把间隔钳制到 ≥10 分钟、失败提示 + 退回【本地规则兜底】、思考期间消息排队、严格 Schema 与 `ParseBotJson` 容错，以及用本机回环 `TcpListener` 模拟 OpenAI 兼容端点的真实 HTTP 往返（200 解析围栏 JSON / 401 如实报错）。

`--clitest` 的文件系统铁证：`deny` 后磁盘上目标文件确实**未生成**；`allow` 后文件真实写入且内容正确；`interrupt` 后原 `session_id` 继续对话回复预期标记；Lazy Fork 首次发送后生成与源会话不同的新 `session_id`；Codex 成功回填 `thread_id`。并新增 Test G/H：用真实 Claude Code（`--json-schema`）与 Codex（`exec --output-schema`）一次性调用 AI 大脑，校验返回合法调度 JSON 并把「写 README」路由到文档助手。测试产生的临时 CLI 会话记录自动清理。
最近一次真实测试原始记录见 [`BTX-src/SELFTEST_REPORT.txt`](BTX-src/SELFTEST_REPORT.txt) 与 [`BTX-src/CLITEST_REPORT.txt`](BTX-src/CLITEST_REPORT.txt)。

## 快捷键

| 快捷键 | 功能 |
| --- | --- |
| `Ctrl+K` | 全局命令面板（NeedsYou 置顶） |
| `Ctrl+Shift+N` | 新建并行会话 |
| `Ctrl+B` | 折叠左侧列表列 |
| `Ctrl+Tab` | 切换场景 Group |
| `Alt+1~4` | 聚焦第 1~4 窗格 |
| `F12` | Win8 Metro 全屏开始屏 |
| `Ctrl+C` | Win8 Charms 超级按钮栏 |
| `Ctrl+,` | 外观与系统设置 |
| `F1` | 逻辑与快捷键指南 |
| `Esc` | 关闭当前弹层 / 返回桌面 |

## 安全边界

- 「本机 CLI」模式会在你本机真实执行 Agent 发起的命令与文件写入（经权限卡审批）。点「始终允许」前请确认该工具在本会话后续调用中会被自动放行。
- 会话内「终端」窗格连接真实本机 `cmd.exe`，输入命令会直接在本机执行。
- 本软件不收集、不上传任何凭据；对 `~/.claude` 与 `~/.codex/auth.json` 仅做文件存在性检测。
- AI 大脑（BTX Bot 调度）会真实调用模型：API 模式向所填 Base URL 发起 HTTPS 请求，CLI 模式启动本机 `claude` / `codex`，每次约 $0.0018–0.002 模型费用；API Key 以明文保存在本机 `~/.btx/state.json`（界面遮罩显示）。不需要时可切到「关闭」。