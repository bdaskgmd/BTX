# BTX · 第一代 — 多智能体协作工作台

原生 Windows 桌面程序（C# / WinForms 全自绘 GDI+，.NET Framework 4.6.1 单文件 `BTX.exe`，无需安装）。
产品结构参照 [Mira](https://mira.pro)（Space / Host 空间模型、BTX Bot 派单、Sessions 并行舞台、共享文档列、协作 Chats），视觉融合 **Win7 Aero** 玻璃质感与 **Win8 Metro** 磁贴 / 开始屏 / Charms 超级按钮栏。

> 深度对接本机真实 CLI：直接驱动原生 `claude`（Claude Code）与 `codex`（Codex CLI）子进程，真实流式输出、真实 `can_use_tool` 权限门控、真实中断恢复、真实 Git 操作——没有假按钮、假 Toast、假进度、假提交。

![Sessions · Aero](screenshots/01-sessions-aero.png)

## 目录结构

```
BTX-src/            C# 源码（12 个 .cs + BTX.csproj + build.ps1 + 测试报告）
screenshots/        26 张由程序自身 --capture 模式抓取的真实界面截图
README.md
```

## 快速开始（直接运行）

1. 在 [Releases](https://github.com/bdaskgmd/BTX/releases) 下载 `BTX.exe` 双击运行（Windows 7 SP1 需 .NET Framework 4.6.1+；Windows 10/11 系统自带）。
2. 新建会话默认 `RuntimeMode = 本机 CLI`，直接启动本机已安装并登录的 Claude Code / Codex CLI，**会消耗当前本机账号的真实模型额度**（单轮通常约 $0.002–0.01）。
3. 会话内可切换为「演示沙盒」体验纯本地状态机，沙盒输出明确标注「演示沙盒 · 非真实 CLI 输出」，绝不伪装真实模型结果。
4. 本地数据保存在 `%USERPROFILE%\.btx\`（`state.json`、`ui.cfg`、`exports\`）。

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

## 界面预览

| | |
| --- | --- |
| ![](screenshots/01-sessions-aero.png) 并行 Sessions（Aero 暖白） | ![](screenshots/13-sessions-grid-aerodark.png) 2×2 四宫格（Aero 暗夜） |
| ![](screenshots/03-chats-bot-messages.png) BTX Bot 对话与派单工作项 | ![](screenshots/05-library-metro-tiles.png) 资料库 Metro 磁贴 |
| ![](screenshots/07-workspaces-git-diff.png) Workspaces · 真实 `git diff` 红绿行 | ![](screenshots/22-doc-panel-open.png) 权限确认卡 + 队列快照 + 共享文档列复用 |
| ![](screenshots/23-classic-collab-chat.png) Classic 协作频道联动 | ![](screenshots/24-classic-local-chat-blocked.png) Classic 非协作规则说明层 |
| ![](screenshots/26-agents-hub-global-binding.png) Agents / Models / Plugins 全局账号绑定 | ![](screenshots/15-win7-start-menu.png) Win7 开始菜单 |

全部 26 张截图见 [`screenshots/`](screenshots)。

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

# 3) 自动抓取 26 张真实界面截图（PrintWindow，不抢前台焦点）
.\BTX.exe --capture .\screenshots
```

`--clitest` 的文件系统铁证：`deny` 后磁盘上目标文件确实**未生成**；`allow` 后文件真实写入且内容正确；`interrupt` 后原 `session_id` 继续对话回复预期标记；Lazy Fork 首次发送后生成与源会话不同的新 `session_id`；Codex 成功回填 `thread_id`。测试产生的临时 CLI 会话记录自动清理。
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