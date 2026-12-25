# BTX 第一代 — 多智能体协作工作台（原生 Windows EXE）

原生 Windows 桌面程序（C# / WinForms 全自绘 GDI+，目标框架 .NET Framework 4.6.1）。
产品结构参照 Mira 官方文档与工作台逻辑（https://mira.pro），视觉融合 **Win7 Aero 玻璃质感**（玻璃顶栏/边框、暖白高光渐变、Aero 开始菜单与任务栏）与 **Win8 Metro**（钴蓝 `#2557C7` 色块、0 圆角动态磁贴、Charms 超级按钮栏、全屏磁贴开始屏）。

## 一、直接运行
双击上级目录的 `BTX.exe` 即可运行（无需安装，单文件 EXE）。
- 系统要求：Windows 7 SP1（安装 .NET Framework 4.6.1+）/ Windows 10 / Windows 11（系统自带）。
- **真实 AI 大脑**：BTX Bot 的意图理解 / 拆单派单 / 定时识别 / 对话回复由真实大模型完成（默认本机 Claude Code CLI 一次性结构化调用，实测约 9~20 秒 / 约 $0.002 一次；可切 Codex CLI、任意 OpenAI 兼容 API 或 Anthropic 原生 API）。配置入口：`Agents Hub → AI 大脑 · 真实调度`（四 Tab 之一）——切换运行模式（自动 / OpenAI 兼容 API / 本机 CLI / 关闭）、填写 Base URL / API Key（遮罩）/ API 模型 / CLI 模型、查看最近调用状态与累计统计，并可点「真实测试连接」做一次真实往返验证。API Key 仅保存在本机 `~/.btx/state.json`（明文，请勿分享）。
- **运行真实性**：新建会话默认 `RuntimeMode = "本机 CLI"`，直接启动本机已安装的原生 `claude` / `codex` 子进程进行真实模型对话，**会消耗当前本机登录账号的真实额度**。会话输入框上方/模型选择中可切换为「演示沙盒」；演示沙盒输出会明确标注「演示沙盒 · 非真实 CLI 输出」，不伪装真实模型结果。
- 本机数据目录：`%USERPROFILE%\.btx\`（`state.json` 工作台状态、`ui.cfg` 外观与 New/Classic 偏好、`exports\` 导出的 Markdown）。

## 二、真实 CLI 集成能力（Claude Code / Codex）
- **原生进程直启**：解析真实可执行文件路径（如 `claude.exe` 原生二进制，拒绝 `.ps1` 包装脚本），`ProcessJobObject` 绑定防止孤儿进程，子进程随退出全部回收。
- **Claude Code 流式协议**：`--input-format stream-json --output-format stream-json --include-partial-messages`；实时解析 `stream_event` 逐 token 显示正文与思考过程，`assistant` / `result` 完整帧到达后自动收敛去重为单条气泡；`--resume <session_id>` 原生恢复上下文。
- **真实权限门控 `can_use_tool`**：遇到写文件、执行命令等工具调用时弹出权限确认卡（显示工具名与命令参数）：
  - `允许一次` → 回传原生 `control_response: allow`；
  - `始终允许` → 回传 `allow` 并写入本会话工具白名单（后续同工具自动放行）；
  - `拒绝并说明` → 支持在输入框填写自定义拒绝理由，通过 `deny` 消息真实传给模型（模型会收到拒绝原因并调整方案）。
- **中断与恢复（Stop / Interrupt）**：运行中点击停止发送原生 `control_request: interrupt`，中断当前轮次但保留原 `session_id`，可立即继续发消息续聊。
- **Lazy Fork 惰性分叉**：「分一份给我 / Fork 会话」创建新会话时**不立即启动子进程**（首次发送前 `CliSessionId` 为空、原会话继续运行互不干扰）；首次发送时才携带 `--resume <源session_id> --fork-session` 启动并生成全新独立 `session_id`。
- **Codex 协议**：启动 `codex exec --json` 子进程，从 stdin 写入 prompt，解析 JSONL 事件流（`thread.started` 回填 `thread_id`，后续轮次用 `resume` 续聊）。
- **会话锁 / 共享 / 全局账号绑定**：
  - 队列参数快照：消息排队时冻结当时的模型、推理强度、额度来源、账号标签与发送人，切模型后执行队列仍按快照参数下发。
  - Agent 账号全局绑定：Claude Code 与 Codex 的账号配置按 Agent 全局生效（对该 Agent 所有现有及新建会话统一生效）；只读检测 `~/.claude` 与 `~/.codex/auth.json` 凭据存在性（不读取、不上传密钥内容），可一键打开真实 CLI 登录终端。
  - Bot 派单（真实 AI 大脑）：BTX Bot 的每条消息都带工作台实时快照交给真实大模型（默认本机 Claude Code CLI `-p --output-format json --json-schema <严格 Schema>`；可切 Codex `exec --output-schema`、OpenAI 兼容 API 或 Anthropic 原生 `/v1/messages`），模型输出严格 Schema 的 `intent / reply / tasks[] / schedule` JSON：`chat` 直接回复；`dispatch` 按模型选定的助手建工作项 + 独立会话并启动真实 CLI；`schedule` 创建 Host 隔离自动化（间隔 ≥10 分钟）。思考中显示「正在思考…」气泡（同频道新消息排队），调用失败如实提示并自动退回本地规则路由。右侧 `All assistant work items` 跟踪进度并回流结果。详见上级目录 README「真实 AI 大脑」章节。

## 三、骨架与界面切换规则（New / Classic）
- **左轨**：顶部为空间图标（本机绿 / 协作青 / SSH 紫外缘圆点徽章）与空间切换菜单（Host 信息、Space settings、版本号、各空间切换、`Make it a collab space`、打开 Host 数据目录）；中部主导航；底部为圆形用户头像菜单。
- **右轨底部固定 4 个沉底入口**（New 与 Classic 完全一致）：Credit（额度/账号账单）、Notifications（通知中心）、Appearance（外观与 New/Classic 切换）、Feedback（反馈）。
- **New（新版并行舞台）**：Group（场景分组，各空间独立，关闭分组不杀后台会话）→ 分屏窗格（`1×1`、`1×2`、`2×1`、`2×2`）→ 会话 Tab 栈；右侧常驻 Bot 助手栏（对话 / 助手工作项 Tab）。
- **Classic（经典界面）**：
  - **仅协作空间有 chat 与 BTX Bot**：左栏显示协作聊天频道列表（BTX Bot + 成员频道），切换频道实时联动右侧消息流。
  - **本机个人（非协作）空间进入 Classic 后点 Chat**：直接落在 Sessions 并弹出规则说明层 `classicChatRule`，提供两个真实可执行按钮：「切到新版界面 (New) 并进入 Chats」与「将本机空间开启为协作空间」。
  - **SSH 空间无聊天**：切到 Classic 落 Sessions，不提供聊天入口（空间菜单明确标注 `SSH · 无聊天`）。
  - **无损切换**：New ↔ Classic 随时切换，会话、窗格 Slots、文档栈与运行状态均不丢失。
- **文档 Tile 栈（DocumentStack）**：
  - 文档**只进 DocumentStack、不进会话窗格的 `Slot.Items`**（不会把会话 Tab 挤掉或替换会话）；
  - 舞台已有文档列时，再次打开文档（包括其他窗格点开的文档）**复用同一文档列并切换/新增其内部 Tab**，不再向右无限扩张新列，会话列与文档列共享分宽；
  - 关闭文档列后，会话窗格自动回满全宽。
- **工作区与 Git 真实性**：
  - 非 Git 目录：分支处明确显示「非 Git 仓库」、不伪造 `main` 分支名与改动数；提供「初始化 Git（git init）」真实按钮。
  - 真实 Git 仓库：分支下拉、`git status` 更改列表（M / A / ?? 状态与真实 `+N -M` 行统计）、真实 `git diff` 红绿 unified diff 渲染、真实 `git log` 提交历史、「提交到 <分支>」执行真实 `git add -A` + `git commit`（失败如实提示 stderr，绝不伪造 commit hash）。
  - 会话内「终端」窗格连接真实本机 `cmd.exe`（请注意命令安全）。
- **外观体系**：Aero 暖白（默认）/ Aero 暗夜 / Metro 纯色三套皮肤；Win7 开始菜单（开始按钮四色旗）、Win8 Metro 全屏开始屏（`F12` 或左下任务栏磁贴图标）、Win8 Charms 设置面板（可直接切 New/Classic 皮肤与外观）。
- **格点视觉层（Lattice，v1.2）**：`Lattice.cs` 提供整窗 24px 格点阵底（`Kit.Paper`）——Lissajous 游走焦点的行波高亮；斜向波带内 48px 网格骨架「0–110px 生长 / 110–250px 完整 / 250–430px 收缩解构并沉淀亮节点」；页面切换 760ms 入场解构（骨架向中线收缩 → 交点格点接管 → 扫描线推进，`debugDeconstructOverride` 可固定进度复现）；弹窗 640ms 入场；Hero 卡 / 建议卡 / 思考气泡的格点洗底 `CardWash` + 取景括号 `Brackets` + 边缘刻度 `EdgeTicks`；左右轨 `RailDeco` 点纹与滑行节点；三皮肤自动换色。
- **组件清晰表现 · 浮动介绍（`MainForm.Intro.cs`）**：悬停关键组件（标题栏空间芯片 / Turn Island、返回 / 前进 / 地址栏 / 刷新 / 搜索 / Charms、左轨空间头像与 7 个导航项、右轨 Robot / Overview / Running pages / Get started 及底部 4 入口、任务栏开始 / Metro / 主任务 / 数据在本机 / 额度 / 网络 / 时钟、Hero「换一批」与 3 张建议卡、AI 大脑运行模式与 CLI 引擎胶囊、Bot Dock 两个 Tab、弹窗关闭按钮）时，组件获得柔光描边 + 四角取景括号 + 右上脉冲格点的高亮，旁边浮出 328px 介绍卡：图标块、标题、副标题、快捷键 pill、点线分隔、说明正文、真实数据驱动的实时状态行与操作提示，160ms easeOutCubic 入场并自动避让屏幕边缘。

## 四、编译与自动化验收
重新编译（自动生成多尺寸图标并调用 MSBuild 编译）：
```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1 -CopyToRoot
```
编译输出位于 `bin\Release\BTX.exe`，`-CopyToRoot` 同时复制到上级目录 `BTX.exe`。

### 三个内置命令行验收模式（完全隔离测试数据）
测试模式启动时自动设置环境变量 `BTX_DATA_DIR` 指向独立临时目录 `%TEMP%\btx-test-data-<pid>`，**不读取、不覆盖、不删除**你日常使用的 `%USERPROFILE%\.btx` 真实数据；测试结束后自动清理该临时目录。

1. **核心状态机与绘制自检**（离线，不消耗模型额度）：
   ```powershell
   .\BTX.exe --selftest selftest-result.txt
   ```
   覆盖：New/Classic 无损切换、Classic 非协作拦截与协作开放、SSH 无聊天、文档栈不进 Slot.Items、文档列复用与关闭回满、队列参数快照不可变、Fork 继承与账号全局绑定、锁与共享权限矩阵、JSON 反序列化 `ArrayList` 兼容与逐 token 流式拼接收敛、全部页面/弹窗/三套皮肤全量 GDI+ 绘制零异常，以及 AI 大脑确定性链路（模型意图 dispatch/chat/schedule 真实落地、失败透明兜底并退回规则路由、思考期间消息排队、严格 Schema 与解析容错、本机回环 `TcpListener` 模拟 OpenAI 兼容 API 的 200/401 真实 HTTP 往返）。
   当前结果见随附 `SELFTEST_REPORT.txt`（v1.2 重新运行，含新增三张格点 / 浮卡截图的绘制用例）：`RESULT: ALL PASS (failures=0)`。

2. **真实 CLI 端到端集成测试**（调用本机真实 `claude` 与 `codex`，消耗极小额模型额度，实测每轮约 $0.002–0.01）：
   ```powershell
   .\BTX.exe --clitest clitest-result.txt
   ```
   验证铁证：原生 `claude.exe` 流式输出预期标记、`can_use_tool` 收到 `Write` 权限回调后 `deny` 时磁盘上**确实未生成目标文件**、`allow` 后磁盘上**真实写入正确内容**、`interrupt` 中断后同 `session_id` 恢复对话成功、Lazy Fork 首次发送前零子进程且首发后 `--fork-session` 生成**全新 session_id** 并回复预期标记、Codex 回填真实 `thread_id`；并新增 AI 大脑真实调用 Test G/H：Claude（`--json-schema`）与 Codex（`exec --output-schema`）一次性结构化调用，校验返回合法调度 JSON 并把「写 README」路由到文档助手。测试产生的临时 CLI 会话 JSONL 与临时工作目录自动清理。
   本机最近一次真实运行报告见随附 `CLITEST_REPORT.txt`（Claude Code 2.1.332 / Codex CLI 0.174.0，全部 `PASS`）；v1.2 只改动绘制层（`Lattice.cs` / `MainForm.Intro.cs` 与绘制接线），未改动 CLI 运行时与 AI 大脑代码，故沿用 v1.1.0 的真实运行记录，未重复消耗模型额度。

3. **界面自动抓图**（`PrintWindow` 抓取窗口客户区，无需抢占前台焦点、无物理鼠标干扰）：
   ```powershell
   .\BTX.exe --capture .\screenshots
   ```
   生成 32 张 PNG 覆盖全部核心场景与边界弹层（对应源码 `SelfTestHarness.CaptureScreenshots`，其中 27 为「正在思考…」气泡、28 为 AI 大脑真实回复、29 为 AI 大脑配置面板、30 为建议卡悬停浮动介绍卡（Aero 暖白）、31 为左轨「会话」悬停实时状态浮卡（Aero 暗夜）、32 为页面入场网格骨架解构（固定进度 0.44））。

## 五、快捷键
- `Ctrl+K`：全局命令面板（NeedsYou 置顶）
- `Ctrl+Shift+N`：新建并行会话
- `Ctrl+B`：折叠左侧列表列
- `Ctrl+Tab`：切换场景 Group
- `Alt+1~4`：聚焦第 1~4 窗格
- `F12`：Win8 全屏 Metro 动态磁贴开始屏
- `Ctrl+C`（或地址栏最右齿轮）：Win8 Charms 超级按钮栏
- `Ctrl+,`：外观与系统设置
- `F1`：逻辑与快捷键指南
- `Esc`：关闭当前弹层 / 返回桌面
