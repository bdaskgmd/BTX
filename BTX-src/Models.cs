using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;

namespace BTX
{
    public class PlanStep
    {
        public string Text { get; set; } = "";
        public bool Done { get; set; }
        public bool Active { get; set; }
    }

    public class TurnItem
    {
        public string Kind { get; set; } = "assistant"; // user, assistant, thinking, tool, subagent, system
        public string Title { get; set; } = "";
        public string Content { get; set; } = "";
        public string ToolName { get; set; } = "";
        public string Meta { get; set; } = "";
        public bool Expanded { get; set; }
        public string TimeText { get; set; } = "";
        public string Tag { get; set; } = "";
        public string ToolUseId { get; set; } = "";
        public string ToolState { get; set; } = "";

        public static TurnItem Of(string kind, string title, string content, string meta = "", bool expanded = false)
        {
            bool exp = (kind == "tool" && meta.Contains("\n")) ? true : expanded;
            return new TurnItem { Kind = kind, Title = title, Content = content, Meta = meta, Expanded = exp, TimeText = DateTime.Now.ToString("HH:mm") };
        }

        public static TurnItem Of(string kind, string title, string content, string meta, string tag, bool? expanded = null)
        {
            bool exp = expanded.HasValue ? expanded.Value : (kind == "tool" && (meta.Contains("\n") || (tag != null && tag.Contains("退出码"))));
            return new TurnItem { Kind = kind, Title = title, Content = content, Meta = meta, Tag = tag ?? "", Expanded = exp, ToolState = (kind == "tool" ? "running" : ""), TimeText = DateTime.Now.ToString("HH:mm") };
        }
    }

    public class Session
    {
        public string Id { get; set; } = "";
        public string Title { get; set; } = "";
        public string WorkspaceName { get; set; } = "Default-Workspace";
        public string WorkspacePath { get; set; } = @"C:\Users\Public\BTX\Default-Workspace";
        public string Branch { get; set; } = "main";
        public bool UseWorktree { get; set; } = true;
        public string Agent { get; set; } = "Claude Code";
        public string Model { get; set; } = "Claude Opus 4.8";
        public string Effort { get; set; } = "xhigh";
        public string CreditSource { get; set; } = "本机账号";
        public string RuntimeMode { get; set; } = "演示沙盒"; // 演示沙盒 / 本机 CLI
        public string State { get; set; } = "Running";
        public int QueueCount { get; set; }
        public List<string> QueuedPrompts { get; set; } = new List<string>();
        public int ContextPercent { get; set; } = 24;
        public int TokensUsed { get; set; } = 48200;
        public int ElapsedSec { get; set; }
        public int StepIndex { get; set; }
        public int TickCounter { get; set; }
        public int TotalSteps { get; set; } = 5;
        public string CurrentActivity { get; set; } = "";
        public bool IsAssistantWork { get; set; }
        public string WorkItemId { get; set; } = "";
        public string AssistantId { get; set; } = "";
        public bool IsPinned { get; set; }
        public bool Archived { get; set; }
        public string Kind { get; set; } = "session"; // session, terminal, document
        public string DocumentId { get; set; } = "";
        public string PendingQuestion { get; set; } = "";
        public List<PlanStep> Plan { get; set; } = new List<PlanStep>();
        public List<TurnItem> Turns { get; set; } = new List<TurnItem>();
        public string LastNotifyState { get; set; } = "";
        public bool AskedPermission { get; set; }
        public string TaskBrief { get; set; } = "";
        public string OriginChannelId { get; set; } = "";
        public string SpaceId { get; set; } = "local";
        public string CliSessionId { get; set; } = "";
        public string ForkFromCliSessionId { get; set; } = "";
        public string CreatedBy { get; set; } = "你";
        public string RequestedBy { get; set; } = "你";
        public string ActiveDriver { get; set; } = "";
        public bool RemoteDriverActive { get; set; } = false;
        public bool SharedWithMembers { get; set; } = true;
        public bool UnreadResult { get; set; } = false;
        public List<QueuedPromptItem> QueueItems { get; set; } = new List<QueuedPromptItem>();
        public string CurrentModelEffective { get; set; } = "";
        public string ActiveTurnModel { get; set; } = "";
        public string ActiveTurnEffort { get; set; } = "";
        public string ActiveTurnCreditSource { get; set; } = "";
        public string ActiveTurnAccount { get; set; } = "";
        public double RealCostUsd { get; set; } = 0.0;
        public long RealInputTokens { get; set; } = 0;
        public long RealOutputTokens { get; set; } = 0;
        public long ActiveTurnStartTicks { get; set; } = 0;
        public long PendingInterruptAtTicks { get; set; } = 0;
        public bool NeedsAgentHandoff { get; set; } = false;
        public bool CodexTurnCompleted { get; set; } = false;
        public double LastTurnDurationSec { get; set; } = 0;
        public bool LocalTurnActive { get; set; } = false;
        public bool StoppedManually { get; set; } = false;
        public bool Paused { get; set; } = false;
        public string SandboxPolicy { get; set; } = "workspace-write";
        public string PermissionMode { get; set; } = "default";
        public string InitialPrompt { get; set; } = "";
        public string PermissionDenyNote { get; set; } = "";
        public string ForkFromSessionId { get; set; } = "";
        public string PendingPermRequestId { get; set; } = "";
        public string PendingPermTool { get; set; } = "";
        public string PendingPermInputJson { get; set; } = "";
        public string PendingPermDesc { get; set; } = "";
        public string PendingPermTimeText { get; set; } = "";
        public string PendingPermSuggestionsJson { get; set; } = "";
        public List<string> AutoAllowTools { get; set; } = new List<string>();

        public void SyncQueueAliases()
        {
            if (QueueItems == null) QueueItems = new List<QueuedPromptItem>();
            QueueCount = QueueItems.Count;
            QueuedPrompts = QueueItems.Select(q => q.Text).ToList();
        }

        [System.Web.Script.Serialization.ScriptIgnore]
        public Color AgentColor
        {
            get
            {
                if (Agent.Contains("Claude")) return Color.FromArgb(196, 112, 62);
                if (Agent.Contains("Codex")) return Color.FromArgb(20, 150, 125);
                if (Agent.Contains("Gemini") || Agent.Contains("Antigravity")) return Color.FromArgb(66, 118, 228);
                if (Agent.Contains("DeepSeek") || Agent.Contains("DSH")) return Color.FromArgb(78, 98, 220);
                if (Agent.Contains("Kimi")) return Color.FromArgb(34, 34, 40);
                return Color.FromArgb(120, 90, 200);
            }
        }
    }

    public class WorkItem
    {
        public string Id { get; set; } = "";
        public string Title { get; set; } = "";
        public string Goal { get; set; } = "";
        public string State { get; set; } = "Running";
        public List<string> Assignees { get; set; } = new List<string>();
        public List<string> SessionIds { get; set; } = new List<string>();
        public int Progress { get; set; }
        public string CreatedBy { get; set; } = "你";
        public string TimeText { get; set; } = "";
        public string Tag { get; set; } = "";
        public bool Archived { get; set; }
        public List<TurnItem> Notes { get; set; } = new List<TurnItem>();
        public string SpaceId { get; set; } = "local";
        public string RequestedBy { get; set; } = "你";
        public bool Unread { get; set; } = false;
        public bool Pinned { get; set; } = false;
        public int GoalOrder { get; set; } = 0;
        public string AssignToTeammate { get; set; } = "";
    }

    public class ChatMessage
    {
        public string Sender { get; set; } = "";
        public string Kind { get; set; } = "bot"; // user, bot, assistant
        public string Text { get; set; } = "";
        public string TimeText { get; set; } = "";
        public string Tag { get; set; } = "";
        public List<string> WorkItemIds { get; set; } = new List<string>();
        public List<string> SessionIds { get; set; } = new List<string>();
        public string Brain { get; set; } = ""; // 生成这条消息的真实 AI 大脑标签（引擎 / 模型）；空 = 非 AI 生成或旧数据
    }

    public class Channel
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Kind { get; set; } = "channel"; // bot, dm, channel
        public string Desc { get; set; } = "";
        public int Unread { get; set; }
        public List<ChatMessage> Messages { get; set; } = new List<ChatMessage>();
        public string LastPreview { get; set; } = "";
        public string SpaceId { get; set; } = "local";
        // BTX Bot 真实 AI 调度状态（仅 UI 线程读写；重启恢复时在 NormalizeLoadedState 中重置）
        public bool BotThinking { get; set; }
        public long BotThinkingSinceTicks { get; set; }
        public string BotThinkingPrompt { get; set; } = "";
    }

    public class LibraryItem
    {
        public string Id { get; set; } = "";
        public string Title { get; set; } = "";
        public string Kind { get; set; } = "文档";
        public string Content { get; set; } = "";
        public string Author { get; set; } = "";
        public string UpdatedAt { get; set; } = "";
        public string SizeText { get; set; } = "12 KB";
        public int ColorArgb { get; set; }

        [System.Web.Script.Serialization.ScriptIgnore]
        public Color AccentColor => Color.FromArgb(ColorArgb == 0 ? Theme.MetroCobalt.ToArgb() : ColorArgb);
    }

    public class Automation
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Prompt { get; set; } = "";
        public string Schedule { get; set; } = "每天 09:00";
        public bool Enabled { get; set; } = true;
        public string LastRun { get; set; } = "今天 09:00 · 成功";
        public string NextRun { get; set; } = "明天 09:00";
        public int RunCount { get; set; } = 18;
        public string Agent { get; set; } = "Claude Code";
        public string SpaceId { get; set; } = "local";
        public string Kind { get; set; } = "prompt";
        public string Command { get; set; } = "";
        public int IntervalMinutes { get; set; } = 120;
        public long NextDueTicks { get; set; } = 0;
        public List<string> RunHistory { get; set; } = new List<string>();
    }

    public class Assistant
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Handle { get; set; } = "";
        public string Job { get; set; } = "";
        public string Agent { get; set; } = "Claude Code";
        public string Model { get; set; } = "Claude Opus 4.8";
        public string Effort { get; set; } = "xhigh";
        public string CreditSource { get; set; } = "自动 (Auto)";
        public int ColorArgb { get; set; }
        public bool IsBot { get; set; }
        public string StatusText { get; set; } = "待命";
        public int ActiveCount { get; set; }
        public List<string> Skills { get; set; } = new List<string>();
        public List<string> CanCall { get; set; } = new List<string>();
        public string ForWhom { get; set; } = "Everyone";

        [System.Web.Script.Serialization.ScriptIgnore]
        public Color AccentColor => IsBot ? Theme.MetroCobalt : Color.FromArgb(ColorArgb == 0 ? Theme.MetroTeal.ToArgb() : ColorArgb);
    }

    public class GitChange
    {
        public string Path { get; set; } = "";
        public string Status { get; set; } = "M";
        public int Added { get; set; }
        public int Removed { get; set; }
        public string Diff { get; set; } = "";
    }

    public class SpaceInfo
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Subtitle { get; set; } = "";
        public string Kind { get; set; } = "本机";
        public string Credit { get; set; } = "Agent/Model 账号";
        public int ColorArgb { get; set; }
        public string HostName { get; set; } = "";
        public bool IsCollab { get; set; } = false;
        public bool HasChat { get; set; } = true;
        public string Role { get; set; } = "Owner";
        public int MemberCount { get; set; } = 1;
        public int SeatLimit { get; set; } = 3;
        public int ObserverCount { get; set; } = 0;
        public double SpaceCreditBalance { get; set; } = 25.0;
        public string DefaultCreditSource { get; set; } = "Agent/Model 账号";
        public string Layout { get; set; } = "splitH";
        public List<string> OpenSessionIds { get; set; } = new List<string>();
    }

    public class AppState
    {
        public AiConfig Ai { get; set; } = new AiConfig(); // BTX Bot 的真实 AI 调度大脑配置与最近一次调用统计
        public string Version { get; set; } = "1.0.0";
        public List<SpaceInfo> Spaces { get; set; } = new List<SpaceInfo>();
        public string CurrentSpaceId { get; set; } = "local";
        public List<Assistant> Assistants { get; set; } = new List<Assistant>();
        public List<Session> Sessions { get; set; } = new List<Session>();
        public List<WorkItem> WorkItems { get; set; } = new List<WorkItem>();
        public List<Channel> Channels { get; set; } = new List<Channel>();
        public List<LibraryItem> Library { get; set; } = new List<LibraryItem>();
        public List<Automation> Automations { get; set; } = new List<Automation>();
        public List<GitChange> GitChanges { get; set; } = new List<GitChange>();
        public List<string> CommitHistory { get; set; } = new List<string>();
        public string CurrentBranch { get; set; } = "main";
        public string CreditMode { get; set; } = "本机账号";
        public int CreditBalance { get; set; } = 680;
        public double DailyThroughput { get; set; } = 14.6;
        public int SessionsLimit { get; set; } = 2;
        public bool TurnIslandVisible { get; set; } = true;
        public int GetStartedStep { get; set; } = 2; // 0,1,2; 3 = done
        public bool InstalledClaude { get; set; } = true;
        public bool InstalledCodex { get; set; } = true;
        public bool InstalledDSH { get; set; } = false;
        public bool InstalledOthers { get; set; } = false;
        public List<string> ScenarioTags { get; set; } = new List<string> { "编写代码", "方案与文档" };
        public int SchemaVersion { get; set; } = 3;
        public string InterfaceMode { get; set; } = "New";
        public string ActiveMemberName { get; set; } = "你";
        public List<MemberInfo> MembersRoster { get; set; } = new List<MemberInfo>();
        public Dictionary<string, string> GlobalAccountBindings { get; set; } = new Dictionary<string, string>();
        public double MaxBudgetPerTurnUsd { get; set; } = 1.0;
        public double PersonalCreditBalance { get; set; } = 12.40;
        public double PersonalCreditUsed { get; set; } = 0.0;
        public bool GetStartedDismissed { get; set; } = false;
        public List<string> WorkspacePaths { get; set; } = new List<string>();
    }

    public class MemberInfo
    {
        public string Name { get; set; } = "";
        public string Role { get; set; } = "Member"; // Owner, Admin, Member, Observer
        public string Source { get; set; } = "本机";
    }

    public class QueuedPromptItem
    {
        public string Text { get; set; } = "";
        public string Agent { get; set; } = "Claude Code";
        public string Model { get; set; } = "";
        public string Effort { get; set; } = "high";
        public string CreditSource { get; set; } = "Agent/Model 账号";
        public string AccountLabel { get; set; } = "";
        public string Sender { get; set; } = "你";
        public string EnqueuedAt { get; set; } = "";

        public string SnapshotLabel()
        {
            string m = string.IsNullOrEmpty(Model) ? "默认模型" : Model;
            string acc = string.IsNullOrEmpty(AccountLabel) ? CreditSource : AccountLabel;
            return m + " · " + Effort + " · " + acc;
        }
    }

    public static class SeedData
    {
        public static string DefaultWorkspacePath()
        {
            string p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Default-Workspace");
            try { if (!Directory.Exists(p)) Directory.CreateDirectory(p); } catch { }
            return p;
        }

        public static AppState Create()
        {
            AppState s = new AppState();
            string defWs = DefaultWorkspacePath();
            string machine = Environment.MachineName;

            s.Spaces.Add(new SpaceInfo { Id = "local", Name = "Local", Subtitle = machine, HostName = machine, Kind = "本机", IsCollab = false, HasChat = true, Role = "Owner", MemberCount = 1, SeatLimit = 3, Credit = "Agent/Model 账号", DefaultCreditSource = "Agent/Model 账号", ColorArgb = Theme.MetroCobalt.ToArgb(), Layout = "splitH" });
            s.Spaces.Add(new SpaceInfo { Id = "team", Name = "BTX 协作空间", Subtitle = "本机协作主机 · 免费 3 席", HostName = machine, Kind = "协作", IsCollab = true, HasChat = true, Role = "Owner", MemberCount = 3, SeatLimit = 3, ObserverCount = 2, Credit = "空间额度 / Agent 账号", DefaultCreditSource = "Agent/Model 账号", ColorArgb = Theme.MetroTeal.ToArgb(), Layout = "splitH" });
            s.Spaces.Add(new SpaceInfo { Id = "ssh-remote", Name = "远端配对工作机", Subtitle = "SSH · 远端主机（无 chat）", HostName = "remote-linux-node", Kind = "SSH", IsCollab = false, HasChat = false, Role = "Owner", MemberCount = 1, Credit = "Agent/Model 账号", ColorArgb = Theme.MetroPurple.ToArgb(), Layout = "single" });

            s.MembersRoster.Add(new MemberInfo { Name = "你", Role = "Owner", Source = "本机所有者" });
            s.MembersRoster.Add(new MemberInfo { Name = "Lin", Role = "Member", Source = "协作成员（占席位）" });
            s.MembersRoster.Add(new MemberInfo { Name = "Wei", Role = "Member", Source = "协作成员（占席位）" });
            s.MembersRoster.Add(new MemberInfo { Name = "观察员访客", Role = "Observer", Source = "观察成员（不占席位）" });

            s.GlobalAccountBindings["Claude Code"] = "默认登录（本机 Claude 账号）";
            s.GlobalAccountBindings["Codex"] = "默认登录（本机 ChatGPT / Codex 账号）";
            s.WorkspacePaths.Add(defWs);

            s.Assistants.Add(new Assistant { Id = "bot", Name = "BTX Bot", Handle = "@btx", Job = "空间协调器：理解目标、按职责分派给合适的助手，完成后带回结果。", Agent = "Claude Code", Model = "sonnet", Effort = "high", IsBot = true, StatusText = "待命 · 随时派单", Skills = { "任务拆解", "按职责路由", "进度汇总" } });
            s.Assistants.Add(new Assistant { Id = "a1", Name = "架构师·林", Handle = "@arch-lin", Job = "负责代码架构重构、核心模块改造与单元测试验证。", Agent = "Claude Code", Model = "sonnet", Effort = "high", ColorArgb = Color.FromArgb(196, 112, 62).ToArgb(), StatusText = "待命", Skills = { "代码重构", "架构设计", "单元测试" }, CanCall = { "a2" } });
            s.Assistants.Add(new Assistant { Id = "a2", Name = "测试与审查·Codex", Handle = "@codex-ops", Job = "负责边界条件修复、回归测试、代码审查与错误排查。", Agent = "Codex", Model = "", Effort = "high", ColorArgb = Color.FromArgb(20, 150, 125).ToArgb(), StatusText = "待命", Skills = { "缺陷修复", "代码审查", "回归测试" }, CanCall = new List<string>() });
            s.Assistants.Add(new Assistant { Id = "a3", Name = "文档与交付·Claude", Handle = "@doc-claude", Job = "负责撰写项目说明、变更文档、方案总结并整理到资料库。", Agent = "Claude Code", Model = "haiku", Effort = "medium", ColorArgb = Theme.MetroCobalt.ToArgb(), StatusText = "待命", Skills = { "技术写作", "文档整理", "总结归纳" }, CanCall = new List<string>() });

            Session sn = new Session
            {
                Id = "s-new", Title = "New session", SpaceId = "local",
                WorkspaceName = "Default-Workspace", WorkspacePath = defWs,
                Branch = "", UseWorktree = false, Agent = "Claude Code", Model = "sonnet", Effort = "high",
                CreditSource = "Agent/Model 账号", RuntimeMode = "本机 CLI", State = "Idle",
                CurrentActivity = "就绪 · 发送第一条消息即调用本机 Claude Code",
                CreatedBy = "你", RequestedBy = "你", SharedWithMembers = true, ContextPercent = 0, TotalSteps = 0
            };
            s.Sessions.Add(sn);
            s.Spaces[0].OpenSessionIds.Add("s-new");

            try
            {
                List<ImportedCliSession> realImports = new List<ImportedCliSession>();
                realImports.AddRange(CliHistoryScanner.ScanClaude(2));
                realImports.AddRange(CliHistoryScanner.ScanCodex(1));
                for (int i = 0; i < realImports.Count && i < 3; i++)
                {
                    ImportedCliSession imp = realImports[i];
                    string wp = Directory.Exists(imp.WorkspacePath) ? imp.WorkspacePath : defWs;
                    string wname = Path.GetFileName(wp.TrimEnd('\\'));
                    if (string.IsNullOrEmpty(wname)) wname = "Workspace";
                    Session rs = new Session
                    {
                        Id = "s-imp-" + i,
                        Title = string.IsNullOrEmpty(imp.Title) ? ("历史会话 " + imp.CliSessionId.Substring(0, Math.Min(8, imp.CliSessionId.Length))) : imp.Title,
                        SpaceId = "local", WorkspaceName = wname, WorkspacePath = wp,
                        UseWorktree = false, Agent = imp.Agent, Model = imp.Agent == "Codex" ? "" : "sonnet", Effort = "high",
                        CreditSource = "Agent/Model 账号", RuntimeMode = "本机 CLI", State = "Done",
                        CliSessionId = imp.CliSessionId, CurrentModelEffective = imp.LastModel,
                        CurrentActivity = "已导入本机历史 · 可直接发消息续聊（原生 resume）",
                        CreatedBy = "你", RequestedBy = "你", SharedWithMembers = true, ContextPercent = 18, TotalSteps = 0
                    };
                    rs.Turns.Add(TurnItem.Of("system", "已导入本机 CLI 历史", "来源：" + imp.SourceFile + "\n继续对话将原生恢复该会话上下文（不复制粘贴假历史）。", "只读导入 · 未修改原文件"));
                    foreach (TurnItem t in imp.Turns) rs.Turns.Add(t);
                    s.Sessions.Add(rs);
                    if (!s.WorkspacePaths.Contains(wp)) s.WorkspacePaths.Add(wp);
                    s.Spaces[0].OpenSessionIds.Add(rs.Id);
                }
            }
            catch { }

            Session tm = new Session { Id = "t-mine", Title = "共享功能验证（我的会话）", SpaceId = "team", WorkspaceName = "Default-Workspace", WorkspacePath = defWs, UseWorktree = false, Agent = "Claude Code", Model = "haiku", Effort = "low", CreditSource = "Agent/Model 账号", RuntimeMode = "本机 CLI", State = "Idle", CreatedBy = "你", RequestedBy = "你", SharedWithMembers = true, CurrentActivity = "就绪 · 已共享给成员" };
            tm.Turns.Add(TurnItem.Of("system", "协作空间共享规则", "本会话由「你」创建并已共享给成员。切换到其他成员身份可以共同发消息；权限确认仍只有派单人能回答。", "Host: 本机协作空间"));
            Session tp = new Session { Id = "t-lin-private", Title = "Lin 的私有接口排查", SpaceId = "team", WorkspaceName = "Default-Workspace", WorkspacePath = defWs, UseWorktree = false, Agent = "Claude Code", Model = "sonnet", Effort = "high", CreditSource = "Agent/Model 账号", RuntimeMode = "演示沙盒", State = "Idle", CreatedBy = "Lin", RequestedBy = "Lin", SharedWithMembers = false, CurrentActivity = "未共享给成员 · 仅创建者可发消息" };
            tp.Turns.Add(TurnItem.Of("user", "Lin", "排查一下缓存键命名冲突问题。", "13:02"));
            tp.Turns.Add(TurnItem.Of("assistant", "Claude Code", "已定位到 cache key 缺少环境前缀。该会话尚未共享给成员，其他人可点击「分叉一份给我」在独立副本中继续。", "示例历史"));
            Session td = new Session { Id = "t-lin-driving", Title = "Wei 正在处理的构建脚本修复", SpaceId = "team", WorkspaceName = "Default-Workspace", WorkspacePath = defWs, UseWorktree = false, Agent = "Codex", Model = "", Effort = "high", CreditSource = "Agent/Model 账号", RuntimeMode = "演示沙盒", State = "Running", CreatedBy = "Wei", RequestedBy = "Wei", SharedWithMembers = true, ActiveDriver = "Wei", RemoteDriverActive = true, CurrentActivity = "Wei 正在使用这个会话（等待对方本轮结束，或分叉一份给我）", CurrentModelEffective = "gpt-5-codex" };
            td.Turns.Add(TurnItem.Of("user", "Wei", "修复 release.ps1 的参数转义并跑一遍验证。", "13:20"));
            td.Turns.Add(TurnItem.Of("system", "驱动锁生效中", "成员 Wei 正在此空间主机上驾驶本轮会话。为防止多人同时写同一轮，其他人暂不能发送或回答权限。", "会话锁：ActiveDriver = Wei"));
            s.Sessions.Add(tm); s.Sessions.Add(tp); s.Sessions.Add(td);
            s.Spaces[1].OpenSessionIds.Add("t-mine"); s.Spaces[1].OpenSessionIds.Add("t-lin-private");

            s.WorkItems.Add(new WorkItem { Id = "w1", Title = "定位并修复缓存键冲突", Goal = "稳定性治理", State = "Queued", Assignees = { "架构师·林" }, SessionIds = new List<string>(), Progress = 0, CreatedBy = "你", RequestedBy = "你", SpaceId = "local", TimeText = "13:20", GoalOrder = 1 });
            s.WorkItems.Add(new WorkItem { Id = "w4", Title = "Win78 视觉令牌整理", Goal = "BTX 视觉规范", State = "Done", Assignees = { "文档与交付·Claude" }, Progress = 100, CreatedBy = "你", RequestedBy = "你", SpaceId = "local", Unread = true, TimeText = "11:40", GoalOrder = 0 });
            s.WorkItems[1].Notes.Add(TurnItem.Of("assistant", "文档与交付·Claude", "已完成令牌整理并生成《Win7 Aero × Win8 Metro 视觉令牌.json》，请在资料库查看。"));
            s.WorkItems.Add(new WorkItem { Id = "tw1", Title = "协作空间基础设施整理", Goal = "团队协作", State = "Running", Assignees = { "测试与审查·Codex" }, Progress = 35, CreatedBy = "Lin", RequestedBy = "Lin", SpaceId = "team", TimeText = "13:15" });

            Channel c0 = new Channel { Id = "c0", Name = "BTX Bot", Kind = "bot", SpaceId = "local", Desc = "空间协调器 · 拆解目标、派给合适的助手、带回结果" };
            c0.LastPreview = "把要做的事交给我，也可以点名某位助手";
            c0.Messages.Add(new ChatMessage { Sender = "BTX Bot", Kind = "bot", TimeText = "09:00", Text = "我是 BTX Bot。把要做的事用一句话告诉我，我会按助手的职责（Job）拆解并分派，每一项都开独立会话真实执行，进度在工作项里跟踪，完成后结果回到这里。" });
            Channel dm1 = new Channel { Id = "dm-a1", Name = "架构师·林", Kind = "dm", SpaceId = "local", Desc = "助手私信 · Claude Code · sonnet", LastPreview = "只聊方案或直接派给我做都可以" };
            dm1.Messages.Add(new ChatMessage { Sender = "架构师·林", Kind = "assistant", TimeText = "09:10", Text = "直接和我聊思路不会自动开工；你说「帮我做…」，我会开独立会话执行，并在工作项里记录。" });
            Channel dm2 = new Channel { Id = "dm-a2", Name = "测试与审查·Codex", Kind = "dm", SpaceId = "local", Desc = "助手私信 · Codex", LastPreview = "可以帮你跑回归测试和审查 diff" };
            s.Channels.Add(c0); s.Channels.Add(dm1); s.Channels.Add(dm2);

            Channel tc0 = new Channel { Id = "tc0", Name = "BTX Bot", Kind = "bot", SpaceId = "team", Desc = "空间协调器 · 支持频道 @ 点名" };
            tc0.Messages.Add(new ChatMessage { Sender = "BTX Bot", Kind = "bot", TimeText = "09:00", Text = "欢迎回到协作空间。你可以在 #产品构建大厅 里 @ 我或任何助手派活。" });
            Channel tc1 = new Channel
            {
                Id = "tc1", Name = "产品构建大厅", Kind = "channel", SpaceId = "team", Desc = "3 位成员 · 共享上下文 · 成员 Lin 与 Wei 在线", Unread = 1, LastPreview = "Lin：经典与新版界面随时可在外观里切换",
                Messages =
                {
                    new ChatMessage { Sender = "Lin", Kind = "assistant", TimeText = "13:05", Text = "外观 › 界面 里可以随时切 Classic，不丢会话和布局。" },
                    new ChatMessage { Sender = "Wei", Kind = "assistant", TimeText = "13:08", Text = "我在「构建脚本修复」里跑一轮，你们如果要改同一处可以先「分叉一份给我」。" }
                }
            };
            s.Channels.Add(tc0); s.Channels.Add(tc1);

            AddSeedLibrary(s);

            DateTime now = DateTime.Now;
            s.Automations.Add(new Automation { Id = "au1", Name = "每日 9 点改动晨报", Prompt = "汇总工作区昨天的 Git 改动并写成 5 行中文晨报。", Schedule = "每天 09:00", IntervalMinutes = 1440, Enabled = true, SpaceId = "local", NextDueTicks = NextDaily(now, 9, 0).Ticks, LastRun = "尚未触发（按 Host 时钟在线触发）", NextRun = "下一个 09:00", RunCount = 0, Agent = "Claude Code" });
            s.Automations.Add(new Automation { Id = "au2", Name = "本机目录状态巡检命令", Prompt = "", Kind = "command", Command = "git status --short", Schedule = "每 2 小时", IntervalMinutes = 120, Enabled = false, SpaceId = "local", NextDueTicks = now.AddMinutes(120).Ticks, LastRun = "未运行（可直接点「立即运行」验证）", NextRun = "启用后按周期执行", RunCount = 0, Agent = "Codex" });
            s.Automations.Add(new Automation { Id = "tau1", Name = "协作空间周报汇总", Prompt = "汇总协作空间本周完成的工作项并列出风险。", Schedule = "每周一 10:00", IntervalMinutes = 10080, Enabled = true, SpaceId = "team", NextDueTicks = now.AddDays(7).Ticks, LastRun = "尚未触发", NextRun = "下周一 10:00", RunCount = 0, Agent = "Claude Code" });

            s.CurrentBranch = "main";
            s.SessionsLimit = 4;
            s.InstalledClaude = true;
            s.InstalledCodex = true;
            s.GetStartedStep = 2;
            s.GetStartedDismissed = false;
            s.Version = "1.0.0";
            return s;
        }

        public static DateTime NextDaily(DateTime from, int hour, int minute)
        {
            DateTime d = new DateTime(from.Year, from.Month, from.Day, hour, minute, 0);
            if (d <= from) d = d.AddDays(1);
            return d;
        }

        private static void AddSeedLibrary(AppState s)
        {
            s.Library.Add(new LibraryItem
            {
                Id = "lib1", Title = "BTX 第一代 · 核心逻辑与状态机规范.md", Kind = "文档", Author = "BTX 架构组", UpdatedAt = "今天 12:00", SizeText = "5.2 KB", ColorArgb = Theme.MetroCobalt.ToArgb(),
                Content = "# BTX 第一代核心逻辑与状态机规范\r\n\r\n## 1. Space (Host) / Workspace / Session\r\n- Space 即 Host：本机 Local、本机协作空间、远端 SSH 空间各自独立持有会话、频道、文件与额度设置。\r\n- 切换 Space 不是迁移数据：定时计划留在原 Host 触发，远端 SSH 空间没有聊天入口。\r\n- Workspace 是你添加的项目文件夹（默认 ~/Default-Workspace）；主目录与系统目录禁止添加。\r\n\r\n## 2. Group → Tile → Tabs 与文档栈\r\n- Group：保存独立窗格布局，关闭 Group 只关视图，后台会话继续运行。\r\n- Session Tile：Tab 只允许会话和终端。\r\n- Document Tile：Tab 只允许文档，永不与 Agent 会话混排；打开文件优先堆进舞台已有的文档 Tile，没有再向右新开一列。\r\n\r\n## 3. 队列参数快照\r\n- 每条排队消息记录发送当时选定的模型、推理强度与额度来源；出队时按该快照执行。\r\n- Agent 账号绑定按 Agent 全局生效于该 Agent 的所有会话。\r\n\r\n## 4. 会话锁、共享与 Fork\r\n- 未共享会话仅创建者可发消息；他人可 Fork 一份给自己。\r\n- 同一时刻同一轮只有一个驱动者（ActiveDriver）。\r\n- 只有派单人能回答权限（他人显示 Only X can answer）。\r\n- Claude 通过原生 --fork-session 惰性分叉；Codex 通过原生 exec fork 分叉。"
            });
            s.Library.Add(new LibraryItem
            {
                Id = "lib2", Title = "Win7 Aero × Win8 Metro 视觉令牌.json", Kind = "配置", Author = "视觉规范", UpdatedAt = "今天 11:30", SizeText = "1.9 KB", ColorArgb = Theme.MetroTeal.ToArgb(),
                Content = "{\r\n  \"brand\": { \"btxCobalt\": \"#2557C7\", \"warmPaper\": \"#F7F5F0\" },\r\n  \"win7Aero\": { \"glassTop\": \"#EAF5FE\", \"glassMid\": \"#B7DCF7\", \"selectionBorder\": \"#7DA2CE\" },\r\n  \"win8Metro\": { \"cobalt\": \"#2557C7\", \"teal\": \"#008B94\", \"tileRadius\": 0 }\r\n}"
            });
            s.Library.Add(new LibraryItem
            {
                Id = "lib3", Title = "真实 CLI 协议对接手册.md", Kind = "文档", Author = "运行时引擎", UpdatedAt = "今天 10:40", SizeText = "4.1 KB", ColorArgb = Theme.MetroGreen.ToArgb(),
                Content = "# 真实 CLI 协议对接（本机实测验证）\r\n\r\n## Claude Code（双向 stream-json 长驻进程）\r\n- 参数：-p --output-format stream-json --input-format stream-json --verbose --permission-prompt-tool stdio\r\n- 启动握手：发送 control_request subtype=initialize\r\n- 权限回调：CLI 发送 can_use_tool 控制请求；BTX 回写 control_response（allow / deny / updatedPermissions）\r\n- 中断：发送 subtype=interrupt 控制请求，进程与 session_id 保持，可继续对话\r\n- Fork：--resume <id> --fork-session 原生创建新 session_id\r\n\r\n## Codex（exec / resume / fork 单轮进程 + JSONL）\r\n- 首轮：codex exec --json -C <dir> -s <sandbox> -c approval_policy=\"never\" -\r\n- 续聊：codex exec resume <thread_id> ... -c sandbox_mode=\"...\" -\r\n- Fork：codex exec fork <thread_id> ... -\r\n- 注意：prompt 从 stdin 读入后立即关闭 stdin；非交互 exec 不支持逐工具交互审批，权限通过沙箱策略真实约束。"
            });
            s.Library.Add(new LibraryItem
            {
                Id = "lib4", Title = "角色与席位权限说明.md", Kind = "文档", Author = "协作规范", UpdatedAt = "昨天 18:20", SizeText = "2.6 KB", ColorArgb = Theme.MetroPurple.ToArgb(),
                Content = "# 角色与席位权限\r\n\r\n- Owner / Admin：管理空间、增删助手、修改空间设置，可查看与使用助手。\r\n- Member：占协作席位；可使用共享助手、在共享会话发消息（同时只有一人驱动当前轮）。\r\n- Observer（观察成员）：不占席位；可看会话和文件，但不能 @ 助手、不能启动或驾驶会话。\r\n- 只有派单人能回答助手的权限提问（其他成员看到 Only <name> can answer）。\r\n- Claude / ChatGPT 个人订阅只能本人使用；共享会话应使用共享 API key 或空间额度。"
            });
        }
    }
}
