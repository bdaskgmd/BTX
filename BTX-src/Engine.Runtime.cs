using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace BTX
{
    // =========================================================================
    // Core runtime engine (partial Engine): real CLI streaming, snapshot queues,
    // permission callbacks, locks/sharing/Fork, Host-isolated persistence & clock.
    // Thread contract: ALL Session/AppState mutations happen on UI thread inside Tick().
    // Background threads ONLY enqueue raw text into CliRuntime's ConcurrentQueue.
    // =========================================================================
    public partial class Engine
    {
        public readonly CliRuntime Cli = new CliRuntime();
        public string LastBlockMessage = "";
        public event Action<string> ToastRequested;
        public Func<string> FocusedSessionIdProvider; // registered by MainForm: returns currently visible focused session id
        public event Action<Session> SessionFocusRequested;

        private readonly JavaScriptSerializer jsonSer = new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024 };
        private readonly Dictionary<string, int> claudeExitGraceTicks = new Dictionary<string, int>();
        private double clockAccumSec = 0;
        private double autoSaveAccumSec = 0;
        private double automationCheckAccumSec = 0;

        // ---- Real AI brain plumbing: HandToBot -> Task.Run(AiBrain.AskBot) -> ConcurrentQueue -> Tick() on UI thread ----
        public sealed class BotBrainJob
        {
            public string ChannelId = "";
            public string Prompt = "";
            public AiBrainResult Result;
        }
        private readonly ConcurrentQueue<BotBrainJob> botBrainDone = new ConcurrentQueue<BotBrainJob>();
        private readonly Dictionary<string, Queue<string>> botPendingPrompts = new Dictionary<string, Queue<string>>();

        // Label of the brain that will answer the next BTX Bot message (for headers / thinking bubble).
        public string AiBrainLabel() { return AiBrain.StatusLabel(State.Ai); }

        // ---------------------------------------------------------------------
        // Persistence with schema migration & per-Host schedules/settings
        // ---------------------------------------------------------------------
        private string HostDir(string spaceId) => Path.Combine(DataDir, "hosts", spaceId ?? "local");

        private AppState LoadStateFileWithMigration(string jsonPath)
        {
            if (!File.Exists(jsonPath)) return SeedData.Create();
            try
            {
                AppState st = jsonSer.Deserialize<AppState>(File.ReadAllText(jsonPath, Encoding.UTF8));
                if (st == null || st.SchemaVersion != 3 || st.Spaces == null || st.Spaces.Count == 0)
                {
                    string bak = Path.Combine(DataDir, "state.pre-v3.backup.json");
                    try { if (!File.Exists(bak)) File.Copy(jsonPath, bak, true); } catch { }
                    return SeedData.Create();
                }
                st = NormalizeLoadedState(st);
                return st;
            }
            catch
            {
                string bad = Path.Combine(DataDir, "state.corrupt.backup.json");
                try { File.Copy(jsonPath, bad, true); } catch { }
                return SeedData.Create();
            }
        }

        private AppState NormalizeLoadedState(AppState st)
        {
            if (st.MembersRoster == null || st.MembersRoster.Count == 0)
                st.MembersRoster = new List<MemberInfo> { new MemberInfo { Name = "你", Role = "Owner" } };
            if (string.IsNullOrEmpty(st.ActiveMemberName)) st.ActiveMemberName = "你";
            if (st.GlobalAccountBindings == null) st.GlobalAccountBindings = new Dictionary<string, string>();
            if (!st.GlobalAccountBindings.ContainsKey("Claude Code")) st.GlobalAccountBindings["Claude Code"] = "默认登录（本机 Claude 账号）";
            if (!st.GlobalAccountBindings.ContainsKey("Codex")) st.GlobalAccountBindings["Codex"] = "默认登录（本机 ChatGPT / Codex 账号）";
            if (st.WorkspacePaths == null) st.WorkspacePaths = new List<string>();
            if (string.IsNullOrEmpty(st.InterfaceMode)) st.InterfaceMode = "New";
            if (st.MaxBudgetPerTurnUsd <= 0) st.MaxBudgetPerTurnUsd = 1.0;

            // Real AI brain config (older state files predate it)
            if (st.Ai == null) st.Ai = new AiConfig();
            st.Ai.Mode = AiBrain.NormalizeMode(st.Ai.Mode);
            if (string.IsNullOrEmpty(st.Ai.CliEngine)) st.Ai.CliEngine = "Claude Code";
            if (st.Ai.CliModel == null) st.Ai.CliModel = "haiku";
            if (string.IsNullOrEmpty(st.Ai.ApiBaseUrl)) st.Ai.ApiBaseUrl = "https://api.openai.com/v1";
            if (st.Ai.ApiKey == null) st.Ai.ApiKey = "";
            if (st.Ai.ApiModel == null) st.Ai.ApiModel = "";
            if (st.Ai.LastStatus == null) st.Ai.LastStatus = "";
            if (st.Ai.LastModel == null) st.Ai.LastModel = "";
            if (st.Ai.LastError == null) st.Ai.LastError = "";
            // App restart recovery: a pending Bot "thinking" state cannot survive relaunch (no background task exists anymore).
            if (st.Channels != null)
            {
                foreach (Channel c in st.Channels)
                {
                    if (c.BotThinking || c.BotThinkingSinceTicks > 0)
                    {
                        c.BotThinking = false; c.BotThinkingSinceTicks = 0; c.BotThinkingPrompt = "";
                    }
                }
            }

            foreach (SpaceInfo sp in st.Spaces)
            {
                if (sp.OpenSessionIds == null) sp.OpenSessionIds = new List<string>();
                // Load Host-level settings if present
                string hset = Path.Combine(HostDir(sp.Id), "settings.json");
                if (File.Exists(hset))
                {
                    try
                    {
                        Dictionary<string, object> hs = jsonSer.Deserialize<Dictionary<string, object>>(File.ReadAllText(hset, Encoding.UTF8));
                        if (hs != null)
                        {
                            if (hs.ContainsKey("DefaultCreditSource")) sp.DefaultCreditSource = Convert.ToString(hs["DefaultCreditSource"]);
                            if (hs.ContainsKey("IsCollab")) sp.IsCollab = Convert.ToBoolean(hs["IsCollab"]);
                            if (hs.ContainsKey("HasChat") && sp.Kind == "本机") sp.HasChat = Convert.ToBoolean(hs["HasChat"]);
                        }
                    }
                    catch { }
                }
                // Load per-Host schedules (切空间不迁移定时计划)
                string hsch = Path.Combine(HostDir(sp.Id), "schedules.json");
                if (File.Exists(hsch))
                {
                    try
                    {
                        List<Automation> hostAus = jsonSer.Deserialize<List<Automation>>(File.ReadAllText(hsch, Encoding.UTF8));
                        if (hostAus != null)
                        {
                            st.Automations.RemoveAll(a => (a.SpaceId ?? "local") == sp.Id);
                            foreach (Automation a in hostAus) { a.SpaceId = sp.Id; st.Automations.Add(a); }
                        }
                    }
                    catch { }
                }
            }

            foreach (Session s in st.Sessions)
            {
                if (string.IsNullOrEmpty(s.SpaceId)) s.SpaceId = "local";
                if (s.Turns == null) s.Turns = new List<TurnItem>();
                if (s.QueueItems == null)
                {
                    s.QueueItems = new List<QueuedPromptItem>();
                    if (s.QueuedPrompts != null)
                        foreach (string q in s.QueuedPrompts) s.QueueItems.Add(new QueuedPromptItem { Text = q, Agent = s.Agent, Model = s.Model, Effort = s.Effort, CreditSource = s.CreditSource });
                }
                if (s.AutoAllowTools == null) s.AutoAllowTools = new List<string>();
                if (string.IsNullOrEmpty(s.CreatedBy)) s.CreatedBy = "你";
                if (string.IsNullOrEmpty(s.RequestedBy)) s.RequestedBy = s.CreatedBy;
                if (string.IsNullOrEmpty(s.CreditSource) || s.CreditSource == "本机账号") s.CreditSource = "Agent/Model 账号";
                if (string.IsNullOrEmpty(s.PermissionMode)) s.PermissionMode = "default";
                if (string.IsNullOrEmpty(s.SandboxPolicy)) s.SandboxPolicy = "workspace-write";

                // App restart recovery: never pretend a process is still alive when the app relaunches.
                if (s.LocalTurnActive || s.State == "Running" || s.State == "NeedsYou" || s.State == "Queued")
                {
                    if (!s.RemoteDriverActive)
                    {
                        s.LocalTurnActive = false;
                        s.ActiveDriver = "";
                        s.PendingPermRequestId = ""; s.PendingPermTimeText = string.IsNullOrEmpty(s.PendingPermRequestId) ? "" : System.DateTime.Now.ToString("HH:mm");
                        s.State = s.QueueItems.Count > 0 ? "Queued" : "Idle";
                        s.CurrentActivity = "应用重启：上轮进程已随退出清理；发送消息将通过 --resume / exec resume 恢复会话上下文";
                    }
                }
                s.SyncQueueAliases();
            }
            return st;
        }

        public void Save() { SaveAllWithHostFiles(); }

        public void SaveAllWithHostFiles()
        {
            try
            {
                foreach (Session s in State.Sessions) s.SyncQueueAliases();
                string json = jsonSer.Serialize(State);
                string tmp = Path.Combine(DataDir, "state.json.tmp");
                File.WriteAllText(tmp, json, new UTF8Encoding(false));
                if (File.Exists(Path.Combine(DataDir, "state.json")))
                {
                    try { File.Copy(tmp, Path.Combine(DataDir, "state.json"), true); } catch { }
                    File.Delete(tmp);
                }
                else File.Move(tmp, Path.Combine(DataDir, "state.json"));

                // Per-Host schedules and settings on disk
                foreach (SpaceInfo sp in State.Spaces)
                {
                    string hd = HostDir(sp.Id);
                    try { Directory.CreateDirectory(hd); } catch { }
                    List<Automation> au = State.Automations.Where(a => (a.SpaceId ?? "local") == sp.Id).ToList();
                    File.WriteAllText(Path.Combine(hd, "schedules.json"), jsonSer.Serialize(au), Encoding.UTF8);
                    var settings = new
                    {
                        spaceId = sp.Id,
                        hostName = sp.HostName,
                        kind = sp.Kind,
                        defaultCreditSource = sp.DefaultCreditSource,
                        isCollab = sp.IsCollab,
                        hasChat = sp.HasChat,
                        creditMode = sp.DefaultCreditSource,
                        openSessionIds = sp.OpenSessionIds
                    };
                    File.WriteAllText(Path.Combine(hd, "settings.json"), jsonSer.Serialize(settings), Encoding.UTF8);
                }
            }
            catch { }
        }

        // ---------------------------------------------------------------------
        // Spaces, current user role, visibility filtering
        // ---------------------------------------------------------------------
        public SpaceInfo GetCurrentSpace()
        {
            if (State.Spaces == null || State.Spaces.Count == 0) State.Spaces = SeedData.Create().Spaces;
            SpaceInfo sp = State.Spaces.FirstOrDefault(x => x.Id == State.CurrentSpaceId) ?? State.Spaces[0];
            State.CurrentSpaceId = sp.Id;
            return sp;
        }

        public string CurrentMemberRole()
        {
            MemberInfo m = State.MembersRoster.FirstOrDefault(x => x.Name == State.ActiveMemberName);
            return m != null ? m.Role : "Owner";
        }

        public bool IsCurrentSpaceCollab => GetCurrentSpace().IsCollab;

        public bool SwitchSpace(string spaceId)
        {
            SpaceInfo sp = State.Spaces.FirstOrDefault(x => x.Id == spaceId);
            if (sp == null) return false;
            State.CurrentSpaceId = sp.Id;
            // Switching Host does NOT migrate schedules, phone pairing or sessions.
            // Page falls back: if Classic and space has no chat, Classic opens on Sessions.
            Save();
            NotifyChanged();
            return true;
        }

        public bool SwitchInterfaceMode(string mode)
        {
            string m = mode == "Classic" ? "Classic" : "New";
            State.InterfaceMode = m; // Lossless: groups, sessions, queues and processes untouched
            Save();
            NotifyChanged();
            return true;
        }

        public bool SwitchMemberIdentity(string name)
        {
            MemberInfo m = State.MembersRoster.FirstOrDefault(x => x.Name == name);
            if (m == null) return false;
            State.ActiveMemberName = m.Name;
            Save();
            NotifyChanged();
            return true;
        }

        public List<Session> VisibleSessions(string spaceId = null)
        {
            string sid = spaceId ?? State.CurrentSpaceId;
            return State.Sessions.Where(s => !s.Archived && s.Kind != "document" && (s.SpaceId ?? "local") == sid).ToList();
        }

        public List<Channel> VisibleChannels()
        {
            SpaceInfo sp = GetCurrentSpace();
            if (!sp.HasChat) return new List<Channel>();
            return State.Channels.Where(c => (c.SpaceId ?? "local") == sp.Id).ToList();
        }

        public List<WorkItem> VisibleWorkItems()
        {
            string sid = State.CurrentSpaceId;
            return State.WorkItems.Where(w => (w.SpaceId ?? "local") == sid).ToList();
        }

        public bool IsSessionVisibleInGroupContext(string sessionId)
        {
            if (FocusedSessionIdProvider == null) return false;
            try { return FocusedSessionIdProvider() == sessionId; } catch { return false; }
        }

        public void RaiseToast(string text)
        {
            LastBlockMessage = text;
            try { ToastRequested?.Invoke(text); } catch { }
        }

        // ---------------------------------------------------------------------
        // Session creation & workspace registry
        // ---------------------------------------------------------------------
        public static string DefaultModelForAgent(string agent)
        {
            if (agent == "Codex") return ""; // empty = Codex 默认模型（不传 -m）
            return "sonnet";
        }

        public Session CreateSession(string title, string agent, string model, string workspace, string prompt, bool fromBot = false, string assistantId = "", string workItemId = "", string originChannelId = "", bool startImmediately = false)
        {
            string spaceId = State.CurrentSpaceId;
            SpaceInfo sp = GetCurrentSpace();

            string resolvedWs = workspace;
            string wsName = workspace;
            if (!string.IsNullOrEmpty(workspace) && Directory.Exists(workspace))
            {
                resolvedWs = Path.GetFullPath(workspace);
                wsName = Path.GetFileName(resolvedWs.TrimEnd('\\'));
                if (string.IsNullOrEmpty(wsName)) wsName = resolvedWs;
            }
            else
            {
                resolvedWs = SeedData.DefaultWorkspacePath();
                wsName = string.IsNullOrEmpty(workspace) || workspace == "Default-Workspace" ? "Default-Workspace" : workspace;
            }
            EnsureWorkspaceRegistered(resolvedWs);

            string resolvedAgent = string.IsNullOrEmpty(agent) ? "Claude Code" : agent;
            if (resolvedAgent == "Claude") resolvedAgent = "Claude Code";
            string resolvedModel = model ?? "";
            // Legacy mock label clean-up
            if (resolvedModel.Contains(" ") || resolvedModel == "默认模型") resolvedModel = DefaultModelForAgent(resolvedAgent);

            Session s = new Session
            {
                Id = "s-" + Guid.NewGuid().ToString("N").Substring(0, 8),
                Title = string.IsNullOrWhiteSpace(title) ? "New session" : title.Trim(),
                SpaceId = spaceId,
                WorkspaceName = wsName,
                WorkspacePath = resolvedWs,
                UseWorktree = false,
                Agent = resolvedAgent,
                Model = resolvedModel,
                Effort = resolvedAgent == "Codex" ? "high" : "high",
                CreditSource = sp.DefaultCreditSource ?? "Agent/Model 账号",
                RuntimeMode = "本机 CLI",
                State = "Idle",
                CurrentActivity = resolvedAgent == "Codex" ? "就绪 · 本机 Codex CLI（按沙箱策略执行）" : "就绪 · 本机 Claude Code CLI（逐工具权限可确认）",
                IsAssistantWork = !string.IsNullOrEmpty(assistantId),
                WorkItemId = workItemId ?? "",
                AssistantId = assistantId ?? "",
                OriginChannelId = originChannelId ?? "",
                TaskBrief = prompt ?? "",
                CreatedBy = State.ActiveMemberName,
                RequestedBy = State.ActiveMemberName,
                SharedWithMembers = !sp.IsCollab, // 协作空间默认私有，点「共享给成员」后成员才可驾驶（符合官方安全规则）
                ContextPercent = 0,
                TotalSteps = 0
            };

            State.Sessions.Insert(0, s);
            if (!sp.OpenSessionIds.Contains(s.Id)) sp.OpenSessionIds.Add(s.Id);

            if (!string.IsNullOrEmpty(prompt))
            {
                // Store prompt for execution after caller finishes setting Effort/CreditSource if needed;
                // if caller requests immediate start or fromBot, start right now.
                s.InitialPrompt = prompt;
                if (startImmediately || fromBot)
                {
                    string p = s.InitialPrompt; s.InitialPrompt = "";
                    SendToSession(s, p);
                }
            }
            return s;
        }

        public void EnsureWorkspaceRegistered(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) return;
            string full;
            try { full = Path.GetFullPath(path); } catch { return; }
            if (!State.WorkspacePaths.Contains(full)) State.WorkspacePaths.Add(full);
        }

        public bool AddWorkspaceFolder(string path, out string reason)
        {
            if (!CoreLogic.CanAddWorkspaceFolder(path, out reason)) return false;
            EnsureWorkspaceRegistered(path);
            Save();
            NotifyChanged();
            return true;
        }

        // Import a real on-disk Claude/Codex history session into a Space (deduplicated by native session/thread id)
        public Session ImportCliHistory(ImportedCliSession imp, string spaceId = null)
        {
            if (imp == null || string.IsNullOrEmpty(imp.CliSessionId)) return null;
            string sid = spaceId ?? State.CurrentSpaceId;
            Session existing = State.Sessions.FirstOrDefault(s => s.CliSessionId == imp.CliSessionId && !s.Archived);
            if (existing != null)
            {
                SessionFocusRequested?.Invoke(existing);
                return existing;
            }

            string wp = Directory.Exists(imp.WorkspacePath) ? imp.WorkspacePath : SeedData.DefaultWorkspacePath();
            EnsureWorkspaceRegistered(wp);
            string wname = Path.GetFileName(wp.TrimEnd('\\'));
            if (string.IsNullOrEmpty(wname)) wname = wp;

            Session s = new Session
            {
                Id = "s-" + Guid.NewGuid().ToString("N").Substring(0, 8),
                Title = imp.Title.Length > 40 ? imp.Title.Substring(0, 40) + "…" : imp.Title,
                SpaceId = sid,
                WorkspaceName = wname,
                WorkspacePath = wp,
                UseWorktree = false,
                Agent = imp.Agent,
                Model = DefaultModelForAgent(imp.Agent),
                Effort = "high",
                CreditSource = GetCurrentSpace().DefaultCreditSource ?? "Agent/Model 账号",
                RuntimeMode = "本机 CLI",
                State = "Idle",
                CliSessionId = imp.CliSessionId,
                CurrentModelEffective = imp.LastModel,
                CurrentActivity = "已导入本机 CLI 历史 · 发送消息即原生 resume 续聊",
                CreatedBy = State.ActiveMemberName,
                RequestedBy = State.ActiveMemberName,
                SharedWithMembers = true,
                ContextPercent = 12
            };
            s.Turns.Add(TurnItem.Of("system", "已导入本机 CLI 历史", "来源：" + imp.SourceFile + "\n原生会话 ID：" + imp.CliSessionId + "\n继续发消息将使用原生 resume 恢复上下文，不重复伪造历史。", "只读导入"));
            foreach (TurnItem t in imp.Turns)
            {
                s.Turns.Add(new TurnItem { Kind = t.Kind, Title = t.Title, Content = t.Content, Meta = t.Meta, TimeText = t.TimeText, Expanded = t.Expanded, Tag = t.Tag ?? "" });
            }
            State.Sessions.Insert(0, s);
            SpaceInfo sp = GetCurrentSpace();
            if (!sp.OpenSessionIds.Contains(s.Id)) sp.OpenSessionIds.Add(s.Id);
            Save();
            SessionFocusRequested?.Invoke(s);
            NotifyChanged();
            return s;
        }

        // ---------------------------------------------------------------------
        // Lazy Fork & Agent switching
        // ---------------------------------------------------------------------
        public Session ForkSession(Session src, string spaceId = null)
        {
            if (src == null) return null;
            SpaceInfo sp = GetCurrentSpace();
            string sid = spaceId ?? src.SpaceId ?? State.CurrentSpaceId;
            Session f = new Session
            {
                Id = "s-" + Guid.NewGuid().ToString("N").Substring(0, 8),
                Title = src.Title + "（分叉）",
                SpaceId = sid,
                WorkspaceName = src.WorkspaceName,
                WorkspacePath = src.WorkspacePath,
                Branch = src.Branch,
                UseWorktree = src.UseWorktree,
                Agent = src.Agent,
                Model = src.Model,
                Effort = src.Effort,
                CreditSource = src.CreditSource,
                RuntimeMode = src.RuntimeMode == "演示沙盒" ? "演示沙盒" : "本机 CLI",
                State = "Idle",
                SandboxPolicy = src.SandboxPolicy,
                PermissionMode = src.PermissionMode,
                ForkFromSessionId = src.Id,
                ForkFromCliSessionId = src.CliSessionId, // native fork happens on FIRST message send
                CliSessionId = "",
                CreatedBy = State.ActiveMemberName,
                RequestedBy = State.ActiveMemberName,
                SharedWithMembers = !sp.IsCollab,
                CurrentActivity = "分叉已就绪 · 首次发消息时才原生 Fork（此前零 API 开销）",
                TaskBrief = src.TaskBrief
            };
            foreach (TurnItem t in src.Turns)
            {
                f.Turns.Add(new TurnItem { Kind = t.Kind, Title = t.Title, Content = t.Content, Meta = t.Meta, TimeText = t.TimeText, Expanded = t.Expanded, Tag = t.Tag ?? "", ToolName = t.ToolName, ToolState = t.ToolState });
            }
            string nativeHint = string.IsNullOrEmpty(src.CliSessionId)
                ? "源会话尚无原生会话 ID（尚未运行过一轮 CLI）。你可以直接发送新消息开启分叉后的第一条对话，或先让源会话跑一轮以获得原生上下文。"
                : (src.Agent.Contains("Codex")
                    ? "发出第一条消息时将调用 `codex exec fork " + src.CliSessionId + "` 原生分叉线程。"
                    : "发出第一条消息时将携带 `--resume " + src.CliSessionId + " --fork-session` 原生分叉 Claude 会话（继承完整上下文，生成全新 session_id）。");
            f.Turns.Insert(0, TurnItem.Of("system", "已从「" + src.Title + "」Lazy Fork", nativeHint, "Lazy Fork · 分叉操作本身零 API 消耗"));

            State.Sessions.Insert(0, f);
            SpaceInfo targetSp = State.Spaces.FirstOrDefault(x => x.Id == sid) ?? sp;
            if (!targetSp.OpenSessionIds.Contains(f.Id)) targetSp.OpenSessionIds.Add(f.Id);
            Save();
            SessionFocusRequested?.Invoke(f);
            NotifyChanged();
            return f;
        }

        public void SwitchSessionAgent(Session s, string newAgent)
        {
            if (s == null || string.IsNullOrEmpty(newAgent) || s.Agent == newAgent) return;
            if (s.LocalTurnActive) StopGeneration(s);

            Cli.StopSessionProcess(s.Id, s.Agent, true);
            string oldAgent = s.Agent;
            s.Agent = newAgent == "Claude" ? "Claude Code" : newAgent;
            s.Model = DefaultModelForAgent(s.Agent);
            s.CliSessionId = "";
            s.ForkFromCliSessionId = "";
            s.NeedsAgentHandoff = true;
            s.State = "Idle";
            s.CurrentActivity = "已切换 Agent 为 " + s.Agent + " · 下次发送自动携带最近对话摘要交接";
            s.Turns.Add(TurnItem.Of("system", "切换 Agent：" + oldAgent + " → " + s.Agent, "会话历史全部保留。下一条消息会附上最近对话摘要作为上下文交接，由 " + s.Agent + " 开启全新的原生会话继续工作。", "跨 Agent 上下文交接"));
            Save();
            NotifyChanged();
        }

        private string BuildHandoffPrefix(Session s)
        {
            if (!s.NeedsAgentHandoff) return "";
            s.NeedsAgentHandoff = false;
            List<string> lines = new List<string>();
            foreach (TurnItem t in s.Turns)
            {
                if (t.Kind != "user" && t.Kind != "assistant") continue;
                string tag = t.Kind == "user" ? "用户" : "助手";
                string txt = t.Content ?? "";
                if (txt.Length > 600) txt = txt.Substring(0, 600) + "…";
                lines.Add(tag + "：" + txt.Replace("\r", " ").Replace("\n", " "));
            }
            if (lines.Count > 8) lines = lines.Skip(lines.Count - 8).ToList();
            if (lines.Count == 0) return "";
            return "[BTX 上下文交接 · 本会话由其他 Agent 切换而来，以下是你接手前最近的对话记录，请基于其继续工作]\n"
                + string.Join("\n", lines) + "\n[交接结束]\n\n";
        }

        // ---------------------------------------------------------------------
        // Sending, Queue snapshots, Steer, Stop
        // ---------------------------------------------------------------------
        public bool SendToSession(Session s, string text)
        {
            return SendToSessionMode(s, text, "auto");
        }

        // mode: "auto" (running -> enqueue snapshot), "queue" (force enqueue), "steer" (interrupt current turn and run this next)
        public bool SendToSessionMode(Session s, string text, string mode)
        {
            if (s == null || string.IsNullOrWhiteSpace(text)) return false;
            LastBlockMessage = "";
            text = text.Trim();

            if (s.Kind == "terminal")
            {
                SendTerminalCommand(s, text);
                return true;
            }

            // Locked / sharing / Observer checks
            SendGateResult gate = CoreLogic.EvaluateSendPermission(s, State.ActiveMemberName, CurrentMemberRole(), GetCurrentSpace().IsCollab);
            if (!gate.Allowed)
            {
                RaiseToast(gate.Message);
                NotifyChanged();
                return false;
            }

            s.UnreadResult = false;
            s.Paused = false;

            // Answer a real pending AskUserQuestion / permission via text reply
            if (s.State == "NeedsYou" && !string.IsNullOrEmpty(s.PendingPermRequestId) && mode == "auto")
            {
                SendGateResult pg = CoreLogic.EvaluatePermissionAnswer(s, State.ActiveMemberName, CurrentMemberRole(), GetCurrentSpace().IsCollab);
                if (!pg.Allowed) { RaiseToast(pg.Message); NotifyChanged(); return false; }
                // If user types text into composer while a permission dialog is pending:
                // - For AskUserQuestion or description prompts: treat as answer to the model via deny-message answer channel (reliable across CLI versions)
                // - Also provide explicit Allow buttons; typing text sends message back to model.
                string reqId = s.PendingPermRequestId;
                s.PendingPermRequestId = ""; s.PendingPermTimeText = string.IsNullOrEmpty(s.PendingPermRequestId) ? "" : System.DateTime.Now.ToString("HH:mm");
                string msg = "用户对你刚才的工具请求给出文字答复（未直接授权原工具执行）：" + text;
                if (s.PendingPermTool == "AskUserQuestion") msg = "用户的回答是：" + text;
                s.PendingPermTool = "";
                s.PendingPermInputJson = "";
                s.PendingPermDesc = "";
                bool sent = Cli.AnswerClaudePermissionText(s.Id, reqId, msg);
                s.Turns.Add(TurnItem.Of("system", "已以文字答复回应权限提问", text, "deny-with-message · 模型将据此继续"));
                if (!sent)
                {
                    // process might be dead -> enqueue prompt as fresh turn instead
                    RaiseToast("原权限等待进程已退出，已作为新消息发送");
                    return StartTurnInternal(s, text, s.Model, s.Effort, s.CreditSource);
                }
                s.State = "Running";
                s.CurrentActivity = "已将你的文字答复传回 Agent，等待模型响应…";
                Save();
                NotifyChanged();
                return true;
            }

            bool busy = s.LocalTurnActive || s.State == "Running";

            if (mode == "steer" && busy)
            {
                QueuedPromptItem snap = CoreLogic.MakeSnapshot(s, text, State.ActiveMemberName, AccountLabelFor(s));
                s.QueueItems.Insert(0, snap);
                s.SyncQueueAliases();
                s.StoppedManually = false;
                s.Paused = false;
                InterruptCurrentTurnInternal(s, false);
                RaiseToast("Steer：已打断当前轮，排在首位的新指令将在本轮中断确认后立即执行");
                Save();
                NotifyChanged();
                return true;
            }

            if (busy || mode == "queue" || s.QueueItems.Count > 0)
            {
                QueuedPromptItem snap = CoreLogic.MakeSnapshot(s, text, State.ActiveMemberName, AccountLabelFor(s));
                CoreLogic.EnqueuePrompt(s, snap);
                if (!s.LocalTurnActive && mode != "queue")
                {
                    TryPumpQueue(s);
                }
                else
                {
                    s.CurrentActivity = s.LocalTurnActive ? ("本轮运行中 · " + s.QueueItems.Count + " 条消息排队") : "队列已保留 · 点击「继续队列」恢复执行";
                    if (!s.LocalTurnActive && s.State == "Idle") s.State = "Queued";
                }
                Save();
                NotifyChanged();
                return true;
            }

            // Idle -> run immediately (or slot queue if parallel limit reached)
            QueuedPromptItem immediate = CoreLogic.MakeSnapshot(s, text, State.ActiveMemberName, AccountLabelFor(s));
            CoreLogic.EnqueuePrompt(s, immediate);
            bool started = TryPumpQueue(s);
            if (!started && s.QueueItems.Count > 0)
            {
                s.State = "Queued";
                s.CurrentActivity = "等待并发槽位（当前并行上限 " + State.SessionsLimit + "，前面会话结束后自动启动）";
            }
            Save();
            NotifyChanged();
            return true;
        }

        private string AccountLabelFor(Session s)
        {
            return CoreLogic.ResolveCreditAccountLabel(s.CreditSource, s.Agent, State.GlobalAccountBindings);
        }

        public int LocalRunningSessionCount()
        {
            return State.Sessions.Count(s => s.Kind == "session" && s.LocalTurnActive && !s.RemoteDriverActive && !s.Archived);
        }

        public bool TryPumpQueue(Session s)
        {
            if (s == null || s.Paused || s.LocalTurnActive || s.QueueItems == null || s.QueueItems.Count == 0) return false;
            int limit = Math.Max(1, State.SessionsLimit);
            if (s.RuntimeMode == "本机 CLI" && LocalRunningSessionCount() >= limit)
            {
                if (s.State != "Running" && s.State != "NeedsYou") s.State = "Queued";
                s.CurrentActivity = "队列等待并发槽位（已用 " + LocalRunningSessionCount() + "/" + limit + "）";
                return false;
            }

            QueuedPromptItem snap = CoreLogic.DequeueNextPrompt(s);
            if (snap == null) return false;
            if (s.RuntimeMode == "演示沙盒" || TestDisableRealCli)
            {
                StartMockTurn(s, snap);
                return true;
            }
            return StartTurnInternal(s, snap.Text, snap.Model, snap.Effort, snap.CreditSource, snap.AccountLabel);
        }

        public bool TestDisableRealCli = false; // self-test only; never persisted, default false

        public bool PumpAllWaitingQueues()
        {
            bool any = false;
            foreach (Session s in State.Sessions.ToList())
            {
                if (s.Kind != "session" || s.Archived || s.Paused || s.LocalTurnActive) continue;
                if (s.QueueItems == null || s.QueueItems.Count == 0) continue;
                if (TryPumpQueue(s)) any = true;
            }
            return any;
        }

        public bool StartTurn(Session s, string prompt, bool fromQueue)
        {
            return SendToSessionMode(s, prompt, fromQueue ? "queue" : "auto");
        }

        private bool StartTurnInternal(Session s, string text, string model, string effort, string creditSource, string accountLabel = null)
        {
            string acc = string.IsNullOrEmpty(accountLabel) ? CoreLogic.ResolveCreditAccountLabel(creditSource, s.Agent, State.GlobalAccountBindings) : accountLabel;

            // Ensure workspace is valid and registered (official: starting a session in an unregistered folder adds it)
            string ws = (!string.IsNullOrEmpty(s.WorkspacePath) && Directory.Exists(s.WorkspacePath)) ? s.WorkspacePath : SeedData.DefaultWorkspacePath();
            s.WorkspacePath = ws;
            EnsureWorkspaceRegistered(ws);

            s.TaskBrief = text;
            s.ActiveTurnModel = model ?? "";
            s.ActiveTurnEffort = effort ?? "";
            s.ActiveTurnCreditSource = creditSource ?? "Agent/Model 账号";
            s.ActiveTurnAccount = acc;
            s.ActiveTurnStartTicks = DateTime.Now.Ticks;
            s.PendingInterruptAtTicks = 0;
            s.CodexTurnCompleted = false;
            s.StoppedManually = false;
            s.Paused = false;
            s.LocalTurnActive = true;
            s.ActiveDriver = State.ActiveMemberName;
            s.PendingPermRequestId = ""; s.PendingPermTimeText = string.IsNullOrEmpty(s.PendingPermRequestId) ? "" : System.DateTime.Now.ToString("HH:mm");
            s.PendingPermTool = "";
            s.State = "Running";
            s.ContextPercent = Math.Max(5, s.ContextPercent);

            // Record real user message with model snapshot tag
            s.Turns.Add(TurnItem.Of("user", State.ActiveMemberName, text, s.Agent + " · " + (string.IsNullOrEmpty(model) ? "默认模型" : model) + " · " + effort + " · " + acc));
            TrimTurnsSafe(s);

            string promptForCli = BuildHandoffPrefix(s) + text;

            if (s.Agent.Contains("Codex"))
            {
                CliToolInfo tool = CliDiscovery.GetCodex();
                if (!tool.Found)
                {
                    s.LocalTurnActive = false; s.ActiveDriver = "";
                    s.State = "Failed";
                    s.CurrentActivity = "未检测到本机 Codex CLI（可前往 Plugins / Get started 安装）";
                    s.Turns.Add(TurnItem.Of("system", "启动失败：未找到 Codex", "BTX 已在 PATH 与标准 npm 目录中查找 codex.exe / codex.cmd，均未找到。你可以：\n1. 运行 npm i -g @openai/codex 安装；\n2. 或切换到已安装的 Claude Code 继续对话。\n（BTX 不会用模拟输出冒充真实结果。）", "CLI 未安装"));
                    FinishWorkItemFailure(s, "Codex CLI 未安装");
                    NotifyChanged();
                    return false;
                }
                s.CurrentModelEffective = string.IsNullOrEmpty(s.ActiveTurnModel) ? "Codex 默认模型" : s.ActiveTurnModel;
                s.CurrentActivity = "Codex CLI 运行中 · 沙箱=" + s.SandboxPolicy + " · 0s";
                bool ok = Cli.StartCodexTurn(s, promptForCli, ws);
                if (!ok) HandleLaunchFailure(s, "Codex 子进程启动失败，请检查 Plugins 页 Codex 安装状态。");
                return ok;
            }
            else
            {
                // Default to Claude Code
                CliToolInfo tool = CliDiscovery.GetClaude();
                if (!tool.Found)
                {
                    s.LocalTurnActive = false; s.ActiveDriver = "";
                    s.State = "Failed";
                    s.CurrentActivity = "未检测到本机 Claude Code CLI";
                    s.Turns.Add(TurnItem.Of("system", "启动失败：未找到 Claude Code", "BTX 未找到 claude.exe。请先安装 Claude Code（npm i -g @anthropic-ai/claude-code），或在 Plugins 页检查 PATH。\n（BTX 不会伪造 AI 回复。）", "CLI 未安装"));
                    FinishWorkItemFailure(s, "Claude CLI 未安装");
                    NotifyChanged();
                    return false;
                }
                s.CurrentModelEffective = string.IsNullOrEmpty(s.ActiveTurnModel) ? "Claude 默认模型" : s.ActiveTurnModel;
                s.CurrentActivity = "Claude Code 运行中 · 请求模型 " + s.ActiveTurnModel + " · 0s";
                bool ok = Cli.SendClaudeUser(s, promptForCli, ws, State.MaxBudgetPerTurnUsd);
                if (!ok) HandleLaunchFailure(s, "Claude 子进程启动失败，请检查 Plugins 页 Claude 安装状态。");
                return ok;
            }
        }

        private void HandleLaunchFailure(Session s, string msg)
        {
            s.LocalTurnActive = false;
            s.ActiveDriver = "";
            s.State = "Failed";
            s.CurrentActivity = msg;
            s.Turns.Add(TurnItem.Of("system", "CLI 启动失败", msg + "\n最近 stderr：\n" + string.Join("\n", Cli.GetRecentStderr(5)), "启动错误"));
            FinishWorkItemFailure(s, msg);
        }

        private void TrimTurnsSafe(Session s)
        {
            if (s.Turns.Count > 800) s.Turns.RemoveRange(0, s.Turns.Count - 800);
        }

        private void StartMockTurn(Session s, QueuedPromptItem snap)
        {
            // Explicit demo-sandbox fallback (only used for sessions explicitly marked RuntimeMode == "演示沙盒")
            s.TaskBrief = snap.Text;
            s.Turns.Add(TurnItem.Of("user", snap.Sender, snap.Text, "演示沙盒 · 非真实 CLI 输出"));
            s.State = "Running";
            s.LocalTurnActive = false;
            s.TickCounter = 0;
            s.StepIndex = 0;
            s.CurrentActivity = "演示沙盒会话（无真实模型调用）：" + snap.SnapshotLabel();
            if (s.Plan == null || s.Plan.Count == 0)
                s.Plan = new List<PlanStep> { new PlanStep { Text = "理解任务上下文", Active = true }, new PlanStep { Text = "整理方案说明", Active = false }, new PlanStep { Text = "汇总输出", Active = false } };
        }

        public void SteerSession(Session s, string text)
        {
            SendToSessionMode(s, text, "steer");
        }

        public void StopGeneration(Session s)
        {
            if (s == null) return;
            s.StoppedManually = true;
            s.Paused = true; // Stop 后保留队列不自动继续；用户点「继续队列」恢复
            if (s.LocalTurnActive)
            {
                InterruptCurrentTurnInternal(s, true);
            }
            else
            {
                s.State = "Idle";
                s.CurrentActivity = "已停止 · 队列保留 " + s.QueueItems.Count + " 条消息，点击「继续队列」恢复";
            }
            Save();
            NotifyChanged();
        }

        private void InterruptCurrentTurnInternal(Session s, bool byUserStop)
        {
            if (s.Agent.Contains("Codex") || s.RuntimeMode == "演示沙盒")
            {
                Cli.KillCodex(s.Id);
                if (!s.LocalTurnActive) return;
                s.PendingPermRequestId = ""; s.PendingPermTimeText = string.IsNullOrEmpty(s.PendingPermRequestId) ? "" : System.DateTime.Now.ToString("HH:mm");
                CompleteLocalTurn(s, byUserStop ? false : false, true, byUserStop ? "已由用户停止（Codex 本轮进程已终止，上下文保存在 thread_id 中可 resume）" : "已被 Steer 新指令打断");
            }
            else
            {
                // Claude: graceful protocol interrupt via control_request
                bool sent = Cli.InterruptClaude(s.Id);
                s.PendingPermRequestId = ""; s.PendingPermTimeText = string.IsNullOrEmpty(s.PendingPermRequestId) ? "" : System.DateTime.Now.ToString("HH:mm");
                s.PendingPermTool = "";
                if (sent)
                {
                    s.PendingInterruptAtTicks = DateTime.Now.AddSeconds(4).Ticks;
                    s.CurrentActivity = byUserStop ? "正在发送 interrupt 控制帧停止本轮…" : "正在中断当前轮以执行 Steer 新指令…";
                }
                else
                {
                    Cli.KillClaude(s.Id);
                    if (s.LocalTurnActive) CompleteLocalTurn(s, false, true, byUserStop ? "已停止（进程已终止，下次发送自动 --resume 恢复）" : "进程已重启以执行 Steer 指令");
                }
            }
        }

        public void PauseQueue(Session s)
        {
            if (s == null) return;
            s.Paused = true;
            if (!s.LocalTurnActive && s.QueueItems.Count > 0) s.State = "Queued";
            s.CurrentActivity = s.QueueItems.Count > 0 ? "队列已暂停（" + s.QueueItems.Count + " 条保留）" : s.CurrentActivity;
            Save(); NotifyChanged();
        }

        public void ResumeQueue(Session s)
        {
            if (s == null) return;
            s.Paused = false;
            s.StoppedManually = false;
            TryPumpQueue(s);
            if (!s.LocalTurnActive && s.QueueItems.Count == 0 && s.State == "Queued") s.State = "Idle";
            Save(); NotifyChanged();
        }

        public bool RemoveQueuedAt(Session s, int idx) { bool ok = CoreLogic.RemoveQueuedItem(s, idx); if (ok && s.QueueItems.Count == 0 && !s.LocalTurnActive) s.State = "Idle"; Save(); NotifyChanged(); return ok; }
        public bool MoveQueued(Session s, int idx, int delta) { bool ok = CoreLogic.MoveQueuedItem(s, idx, delta); if (ok) NotifyChanged(); return ok; }

        // ---------------------------------------------------------------------
        // Permission answering (allow / always / deny, RequestedBy gating)
        // ---------------------------------------------------------------------
        public void AnswerPermission(Session s, string answer)
        {
            if (string.IsNullOrEmpty(answer)) return;
            if (answer.StartsWith("allow", StringComparison.OrdinalIgnoreCase)) AnswerPermissionEx(s, "allow", "");
            else if (answer.StartsWith("always", StringComparison.OrdinalIgnoreCase)) AnswerPermissionEx(s, "always", "");
            else if (answer.StartsWith("deny", StringComparison.OrdinalIgnoreCase)) AnswerPermissionEx(s, "deny", "");
            else if (answer.Contains("2") || answer.Contains("本会话") || answer.Contains("持续允许")) AnswerPermissionEx(s, "always", "");
            else if (answer.Contains("3") || answer.Contains("拒绝") || answer.Contains("暂不")) AnswerPermissionEx(s, "deny", s.PermissionDenyNote);
            else AnswerPermissionEx(s, "allow", "");
        }

        public bool AnswerPermissionEx(Session s, string action, string customNote)
        {
            if (s == null) return false;

            // Demo sandbox non-CLI question card handling
            if (string.IsNullOrEmpty(s.PendingPermRequestId) && s.RuntimeMode == "演示沙盒" && s.State == "NeedsYou")
            {
                s.Turns.Add(TurnItem.Of("user", State.ActiveMemberName + " 的决定", customNote.Length > 0 ? customNote : action));
                s.PendingQuestion = "";
                s.PendingPermRequestId = ""; s.PendingPermTimeText = string.IsNullOrEmpty(s.PendingPermRequestId) ? "" : System.DateTime.Now.ToString("HH:mm");
                s.State = "Done";
                s.CurrentActivity = "已记录决定（演示沙盒会话）";
                NotifyChanged();
                return true;
            }

            SendGateResult gate = CoreLogic.EvaluatePermissionAnswer(s, State.ActiveMemberName, CurrentMemberRole(), GetCurrentSpace().IsCollab);
            if (!gate.Allowed)
            {
                RaiseToast(gate.Message);
                NotifyChanged();
                return false;
            }

            string reqId = s.PendingPermRequestId;
            string tool = s.PendingPermTool;
            if (string.IsNullOrEmpty(reqId))
            {
                RaiseToast("当前没有等待中的权限请求");
                return false;
            }

            if (action == "always" && !s.AutoAllowTools.Contains(tool)) s.AutoAllowTools.Add(tool);
            bool ok = Cli.AnswerClaudePermissionWithJson(s.Id, reqId, action, s.PendingPermInputJson, action == "always" ? s.PendingPermSuggestionsJson : null, customNote);

            string label = action == "allow" ? "已允许一次" : (action == "always" ? "本会话始终允许「" + tool + "」" : "已拒绝");
            string detail = action == "deny"
                ? (string.IsNullOrWhiteSpace(customNote) ? "用户拒绝了 " + tool + " 工具调用。" : "拒绝原因/给 Agent 的留言：" + customNote)
                : (action == "always" ? "已写入会话级放行列表，并在 CLI 支持时同步更新权限规则（permission_suggestions）。" : "已回写 control_response（behavior=allow），保留原始参数 updatedInput。");
            s.Turns.Add(TurnItem.Of("system", label + " · " + tool, detail, action == "deny" ? "deny" : "allow"));

            s.PendingPermRequestId = ""; s.PendingPermTimeText = string.IsNullOrEmpty(s.PendingPermRequestId) ? "" : System.DateTime.Now.ToString("HH:mm");
            s.PendingPermTool = "";
            s.PendingPermInputJson = "";
            s.PendingPermDesc = "";
            s.PendingPermSuggestionsJson = "";
            if (s.LocalTurnActive)
            {
                s.State = "Running";
                s.CurrentActivity = action == "deny" ? "已回传拒绝原因，等待 Agent 调整方案…" : "权限已放行，Agent 正在执行 " + tool + "…";
            }
            WorkItem wi = GetWorkItem(s.WorkItemId);
            if (wi != null && wi.State == "NeedsYou") wi.State = s.LocalTurnActive ? "Running" : wi.State;
            Save();
            NotifyChanged();
            return ok;
        }

        // ---------------------------------------------------------------------
        // Main per-tick pump (runs ONLY on UI thread from MainForm timer)
        // ---------------------------------------------------------------------
        public void Tick()
        {
            double dt = 1.0; // MainForm timer interval is 1s (see MainForm.cs)
            DrainCliInbox();

            bool dirty = false;
            if (DrainBotBrain()) dirty = true; // apply finished AI brain results / animate thinking dots / watchdog
            foreach (Session s in State.Sessions.ToList())
            {
                if (s.Kind != "session") continue;

                // Demo-sandbox minimal progression (never touches CLI sessions)
                if (s.RuntimeMode == "演示沙盒" && s.State == "Running" && !s.RemoteDriverActive && !s.LocalTurnActive)
                {
                    s.TickCounter++;
                    s.ElapsedSec++;
                    if (s.TickCounter % 4 == 0)
                    {
                        int idx = Math.Min(s.Plan.Count - 1, s.TickCounter / 4);
                        if (idx >= 0 && idx < s.Plan.Count) { s.Plan[idx].Active = true; if (idx > 0) s.Plan[idx - 1].Done = true; }
                        s.CurrentActivity = "演示沙盒进度（未调用真实模型）";
                        dirty = true;
                        if (s.TickCounter >= 12) CompleteMockSession(s);
                    }
                    continue;
                }

                if (!s.LocalTurnActive) continue;

                double sec = s.ActiveTurnStartTicks > 0 ? (DateTime.Now - new DateTime(s.ActiveTurnStartTicks)).TotalSeconds : s.LastTurnDurationSec;
                s.LastTurnDurationSec = sec;
                s.ElapsedSec = (int)sec;
                if (sec % 2 < 1.05) dirty = true;
                if (s.State == "Running" && s.PendingPermRequestId == "")
                {
                    string tail = s.CurrentActivity ?? "";
                    int barIdx = tail.LastIndexOf("·");
                    string prefix = barIdx > 0 ? tail.Substring(0, barIdx).TrimEnd() : "CLI 运行中";
                    s.CurrentActivity = prefix + " · " + Math.Max(0, (int)sec) + "s";
                }

                // Permission request -> reflect NeedsYou state and work item state
                if (s.PendingPermRequestId != "" && s.State != "NeedsYou")
                {
                    s.State = "NeedsYou";
                    s.CurrentActivity = "等待权限确认：" + s.PendingPermTool + "（已等待 " + (int)Math.Max(0, sec) + "s）";
                    WorkItem wi0 = GetWorkItem(s.WorkItemId);
                    if (wi0 != null) wi0.State = "NeedsYou";
                    dirty = true;
                }

                // Interrupt timeout watchdog (4s after interrupt request, hard kill if CLI ignored it)
                if (s.PendingInterruptAtTicks > 0 && DateTime.Now.Ticks > s.PendingInterruptAtTicks)
                {
                    s.PendingInterruptAtTicks = 0;
                    Cli.KillClaude(s.Id);
                    if (s.LocalTurnActive) CompleteLocalTurn(s, true, true, s.StoppedManually ? "已强制停止本轮进程" : "中断超时，已重启进程继续执行队列");
                    dirty = true;
                }
            }

            // Promotion of global slot-queued sessions
            foreach (Session s in State.Sessions.Where(x => x.Kind == "session" && x.State == "Queued" && !x.LocalTurnActive && !x.Paused && !x.Archived && x.QueueItems.Count > 0).ToList())
            {
                if (TryPumpQueue(s)) dirty = true;
            }

            // Host-clock automation evaluation (online tick; missed triggers skipped)
            automationCheckAccumSec += dt;
            if (automationCheckAccumSec >= 5.0)
            {
                automationCheckAccumSec = 0;
                if (TickAutomations(DateTime.Now)) dirty = true;
            }

            autoSaveAccumSec += dt;
            if (autoSaveAccumSec >= 15.0)
            {
                autoSaveAccumSec = 0;
                if (dirty || LocalRunningSessionCount() > 0) Save();
            }

            RefreshAssistantLoad();
            if (dirty) NotifyChanged();
        }

        // ---------------------------------------------------------------------
        // Stream-JSON parsing for Claude & JSONL parsing for Codex (UI thread only)
        // ---------------------------------------------------------------------
        private void DrainCliInbox()
        {
            List<CliEvent> events = Cli.DrainInbox();
            if (events == null || events.Count == 0) return;
            bool anyChange = false;

            foreach (CliEvent ev in events)
            {
                Session s = State.Sessions.FirstOrDefault(x => x.Id == ev.SessionId);
                if (s == null) continue;

                try
                {
                    if (ev.Kind == "launch_error")
                    {
                        HandleLaunchFailure(s, ev.Text);
                        anyChange = true;
                        continue;
                    }

                    if (ev.Kind == "exit")
                    {
                        // Process exited. Could be old killed process from model-change restart -> only handle if session thinks it has no active replacement or event is recent
                        if (s.LocalTurnActive)
                        {
                            if (s.StoppedManually)
                            {
                                CompleteLocalTurn(s, false, true, "已手动停止当前轮（Claude 会话保留，发送新消息即可继续）");
                            }
                            else
                            {
                                string err = string.Join("\n", Cli.GetRecentStderr(4));
                                CompleteLocalTurn(s, true, true, "Claude 进程意外退出。上下文已保存在 session_id=" + ShortId(s.CliSessionId) + "，直接再发消息会自动通过 --resume 恢复继续。" + (string.IsNullOrWhiteSpace(err) ? "" : "\nstderr 摘要：" + err));
                            }
                            anyChange = true;
                        }
                        continue;
                    }

                    if (ev.Kind == "codex_exit")
                    {
                        // Codex turn completed event usually fires just before exit. If still active, close it now.
                        if (s.LocalTurnActive && !s.CodexTurnCompleted)
                        {
                            bool err = ev.ExitCode != 0 && !s.StoppedManually;
                            string msg = s.StoppedManually ? "已手动停止 Codex 本轮执行" : (err ? "Codex 进程退出码 " + ev.ExitCode + "（详细 stderr 见 Plugins 日志）" : "本轮已完成");
                            CompleteLocalTurn(s, err, s.StoppedManually, msg);
                            anyChange = true;
                        }
                        continue;
                    }

                    if (ev.Kind != "stdout") continue;
                    string line = ev.Text;
                    if (string.IsNullOrWhiteSpace(line) || line[0] != '{') continue;

                    if (s.Agent.Contains("Codex")) HandleCodexJsonLine(s, line, ref anyChange);
                    else HandleClaudeJsonLine(s, line, ref anyChange);
                }
                catch (Exception ex)
                {
                    s.Turns.Add(TurnItem.Of("system", "事件解析警告（已忽略异常行，不影响会话）", ex.Message, "容错保护"));
                }
            }

            // Global slot promotion after completions
            if (PumpAllWaitingQueues()) anyChange = true;

            if (anyChange)
            {
                NotifyChanged();
            }
        }

        private void HandleClaudeJsonLine(Session s, string line, ref bool dirty)
        {
            Dictionary<string, object> root = jsonSer.Deserialize<Dictionary<string, object>>(line);
            if (root == null) return;
            string type = GetStr(root, "type");

            if (type == "control_response")
            {
                return;
            }

            if (type == "system")
            {
                string subtype = GetStr(root, "subtype");
                if (subtype == "init")
                {
                    string sid = GetStr(root, "session_id");
                    if (sid.Length > 0)
                    {
                        if (!string.IsNullOrEmpty(s.ForkFromCliSessionId) || s.CliSessionId != sid)
                        {
                            // New native session id (e.g. lazy fork first turn produced fresh session id)
                            s.CliSessionId = sid;
                            s.ForkFromCliSessionId = "";
                        }
                    }
                    string mdl = GetStr(root, "model");
                    if (mdl.Length > 0)
                    {
                        s.CurrentModelEffective = mdl;
                        s.CurrentActivity = "模型已就绪：" + mdl + " · 正在处理…";
                    }
                    dirty = true;
                }
                else if (subtype == "permission_denied" || subtype == "error")
                {
                    string msg = GetStr(root, "message");
                    if (msg.Length > 0)
                    {
                        s.Turns.Add(TurnItem.Of("system", "系统提示 · " + subtype, msg, subtype));
                        dirty = true;
                    }
                }
                return;
            }

            if (type == "stream_event")
            {
                Dictionary<string, object> ev = GetObj(root, "event");
                if (ev == null) return;
                string evType = GetStr(ev, "type");
                int blkIdx = 0;
                if (ev.ContainsKey("index") && ev["index"] != null)
                {
                    try { blkIdx = Convert.ToInt32(ev["index"]); } catch { blkIdx = 0; }
                }
                string tagKey = "stream:" + blkIdx.ToString(CultureInfo.InvariantCulture);

                if (evType == "content_block_start")
                {
                    Dictionary<string, object> cb = GetObj(ev, "content_block");
                    if (cb != null && GetStr(cb, "type") == "text")
                    {
                        if (!s.Turns.Any(x => x.Kind == "assistant" && x.Tag == tagKey))
                        {
                            s.Turns.Add(new TurnItem
                            {
                                Kind = "assistant",
                                Title = "助手回复（正在生成…）",
                                Content = GetStr(cb, "text"),
                                Meta = s.CurrentModelEffective,
                                Tag = tagKey,
                                Expanded = true,
                                TimeText = DateTime.Now.ToString("HH:mm")
                            });
                            TrimTurnsSafe(s);
                        }
                        dirty = true;
                    }
                }
                else if (evType == "content_block_delta")
                {
                    Dictionary<string, object> delta = GetObj(ev, "delta");
                    if (delta != null && GetStr(delta, "type") == "text_delta")
                    {
                        string piece = GetStr(delta, "text");
                        if (piece.Length > 0)
                        {
                            TurnItem live = s.Turns.LastOrDefault(x => x.Kind == "assistant" && x.Tag == tagKey);
                            if (live == null)
                            {
                                live = new TurnItem
                                {
                                    Kind = "assistant",
                                    Title = "助手回复（正在生成…）",
                                    Content = "",
                                    Meta = s.CurrentModelEffective,
                                    Tag = tagKey,
                                    Expanded = true,
                                    TimeText = DateTime.Now.ToString("HH:mm")
                                };
                                s.Turns.Add(live);
                            }
                            live.Content = (live.Content ?? "") + piece;
                            s.CurrentActivity = "正在流式输出（已接收 " + live.Content.Length.ToString(CultureInfo.InvariantCulture) + " 字）";
                            dirty = true;
                        }
                    }
                }
                return;
            }

            if (type == "assistant")
            {
                Dictionary<string, object> msg = GetObj(root, "message");
                if (msg == null) return;
                string msgId = GetStr(msg, "id");
                string mdl = GetStr(msg, "model");
                if (mdl.Length > 0) s.CurrentModelEffective = mdl;

                object[] blocks = msg.ContainsKey("content") ? JsonSafe.AsObjArray(msg["content"]) : null;
                if (blocks == null) return;

                StringBuilder textBuf = new StringBuilder();
                List<Dictionary<string, object>> toolBlocks = new List<Dictionary<string, object>>();
                StringBuilder thinkBuf = new StringBuilder();

                foreach (object bObj in blocks)
                {
                    Dictionary<string, object> b = bObj as Dictionary<string, object>;
                    if (b == null) continue;
                    string bt = GetStr(b, "type");
                    if (bt == "thinking")
                    {
                        string th = GetStr(b, "thinking");
                        if (th.Length > 0) thinkBuf.AppendLine(th);
                    }
                    else if (bt == "text")
                    {
                        string tx = GetStr(b, "text");
                        if (tx.Length > 0) textBuf.Append(tx);
                    }
                    else if (bt == "tool_use")
                    {
                        toolBlocks.Add(b);
                    }
                }

                // Collect trailing live-stream bubbles (Tag = "stream:<idx>") so partial chunks and final message converge into ONE bubble.
                List<TurnItem> liveTexts = new List<TurnItem>();
                for (int li = s.Turns.Count - 1; li >= 0; li--)
                {
                    TurnItem lt = s.Turns[li];
                    if (lt.Kind == "assistant" && (lt.Tag ?? "").StartsWith("stream:")) liveTexts.Insert(0, lt);
                    else break;
                }
                // Stop collecting if there is a non-stream bubble BEFORE tool cards? No: tool cards come AFTER live text,
                // so when converging we run BEFORE adding tool cards; trailing stream bubbles belong to this assistant message.

                if (thinkBuf.Length > 0)
                {
                    string th = thinkBuf.ToString().Trim();
                    TurnItem tk = new TurnItem { Kind = "thinking", Title = "思考过程（点击展开）", Content = th.Length > 6000 ? th.Substring(0, 6000) + "…" : th, Meta = mdl, Expanded = false, TimeText = DateTime.Now.ToString("HH:mm") };
                    if (liveTexts.Count > 0) s.Turns.Insert(s.Turns.IndexOf(liveTexts[0]), tk);
                    else s.Turns.Add(tk);
                    dirty = true;
                }

                if (textBuf.Length > 0)
                {
                    if (liveTexts.Count > 0)
                    {
                        TurnItem first = liveTexts[0];
                        first.Content = textBuf.ToString();
                        first.Title = "助手回复";
                        first.Meta = mdl;
                        first.Tag = "";
                        first.TimeText = DateTime.Now.ToString("HH:mm");
                        for (int li = 1; li < liveTexts.Count; li++) s.Turns.Remove(liveTexts[li]);
                    }
                    else
                    {
                        s.Turns.Add(new TurnItem { Kind = "assistant", Title = "助手回复", Content = textBuf.ToString(), Meta = mdl, TimeText = DateTime.Now.ToString("HH:mm"), Expanded = true });
                    }
                    dirty = true;
                }

                // Drop any empty leftover live-stream bubbles and strip internal tags on remaining ones
                s.Turns.RemoveAll(x => x.Kind == "assistant" && (x.Tag ?? "").StartsWith("stream:") && string.IsNullOrWhiteSpace(x.Content));
                foreach (TurnItem rt in s.Turns) if ((rt.Tag ?? "").StartsWith("stream:")) rt.Tag = "";

                foreach (Dictionary<string, object> tb in toolBlocks)
                {
                    string tName = GetStr(tb, "name");
                    string tUseId = GetStr(tb, "id");
                    Dictionary<string, object> inp = GetObj(tb, "input");
                    string summary = FormatToolInput(tName, inp);
                    TurnItem card = new TurnItem
                    {
                        Kind = "tool",
                        Title = tName + " · 等待执行/执行中",
                        Content = summary,
                        ToolName = tName,
                        Meta = tUseId,
                        ToolUseId = tUseId,
                        ToolState = "running",
                        Expanded = false,
                        TimeText = DateTime.Now.ToString("HH:mm")
                    };
                    s.Turns.Add(card);
                    s.CurrentActivity = "正在执行工具：" + tName + " · " + summary.Replace("\n", " ").Substring(0, Math.Min(36, summary.Length));
                    bumpWorkItemProgress(s, 10);
                    dirty = true;
                }
                TrimTurnsSafe(s);
                return;
            }

            if (type == "user")
            {
                Dictionary<string, object> msg = GetObj(root, "message");
                if (msg == null) return;
                object contentObj = msg.ContainsKey("content") ? msg["content"] : null;
                object[] arr = JsonSafe.AsObjArray(contentObj);
                if (arr == null) return;

                foreach (object el in arr)
                {
                    Dictionary<string, object> b = el as Dictionary<string, object>;
                    if (b == null) continue;
                    if (GetStr(b, "type") != "tool_result") continue;
                    string toolUseId = GetStr(b, "tool_use_id");
                    bool isError = b.ContainsKey("is_error") && b["is_error"] != null && Convert.ToBoolean(b["is_error"]);
                    string resultText = ExtractContentText(b.ContainsKey("content") ? b["content"] : null);
                    if (resultText.Length > 4000) resultText = resultText.Substring(0, 4000) + "\n…（输出已截断，完整内容保留在会话记录中）";

                    TurnItem card = s.Turns.LastOrDefault(t => t.Kind == "tool" && (t.ToolUseId == toolUseId || (t.ToolUseId == "" && t.Meta == toolUseId)));
                    if (card != null)
                    {
                        string tn = string.IsNullOrEmpty(card.ToolName) ? "Tool" : card.ToolName;
                        card.Title = tn + (isError ? " · 返回错误（Agent 已收到）" : " · 执行完成");
                        card.Content = card.Content + "\n──── 执行结果 ────\n" + resultText;
                        card.ToolState = isError ? "error" : "done";
                    }
                    else
                    {
                        s.Turns.Add(new TurnItem { Kind = "tool", Title = isError ? "工具结果（错误）" : "工具结果", Content = resultText, Meta = toolUseId, ToolState = isError ? "error" : "done", Expanded = false, TimeText = DateTime.Now.ToString("HH:mm") });
                    }
                    dirty = true;
                }
                return;
            }

            if (type == "control_request")
            {
                Dictionary<string, object> req = GetObj(root, "request");
                if (req == null) return;
                string sub = GetStr(req, "subtype");
                string rid = GetStr(root, "request_id");

                if (sub == "can_use_tool" && rid.Length > 0)
                {
                    string toolName = GetStr(req, "tool_name");
                    string desc = GetStr(req, "description");
                    object inputObj = req.ContainsKey("input") ? req["input"] : new object();
                    string inputJson = jsonSer.Serialize(inputObj);

                    // Session-level Auto-Allow (用户点过「本会话始终允许此工具」)
                    if (s.AutoAllowTools.Contains(toolName))
                    {
                        Cli.AnswerClaudePermissionWithJson(s.Id, rid, "allow", inputJson, null, "");
                        s.Turns.Add(TurnItem.Of("system", "已自动放行（本会话始终允许 " + toolName + "）", FormatToolInput(toolName, inputObj as Dictionary<string, object>), "auto-allow"));
                        dirty = true;
                        return;
                    }

                    s.PendingPermRequestId = rid; s.PendingPermTimeText = string.IsNullOrEmpty(s.PendingPermRequestId) ? "" : System.DateTime.Now.ToString("HH:mm");
                    s.PendingPermTool = toolName;
                    s.PendingPermInputJson = inputJson;
                    s.PendingPermDesc = desc;
                    s.PendingPermSuggestionsJson = req.ContainsKey("permission_suggestions") && req["permission_suggestions"] != null ? jsonSer.Serialize(req["permission_suggestions"]) : "";

                    s.State = "NeedsYou";
                    s.CurrentActivity = "等待权限确认：" + toolName;
                    string preview = FormatToolInput(toolName, inputObj as Dictionary<string, object>);
                    AddNotice("「" + s.Title + "」请求使用工具 " + toolName, s.Id, "NeedsYou");
                    RaiseToast("权限请求：" + toolName + "（" + preview.Substring(0, Math.Min(40, preview.Length)) + "）");
                    dirty = true;
                }
                else if (sub == "hook_callback")
                {
                    // No hooks configured; ignore safely
                }
                return;
            }

            if (type == "result")
            {
                string sid = GetStr(root, "session_id");
                if (sid.Length > 0) { s.CliSessionId = sid; s.ForkFromCliSessionId = ""; }
                bool isErr = root.ContainsKey("is_error") && root["is_error"] != null && Convert.ToBoolean(root["is_error"]);
                string subtype = GetStr(root, "subtype");
                double cost = 0;
                if (root.ContainsKey("total_cost_usd") && root["total_cost_usd"] != null)
                    double.TryParse(root["total_cost_usd"].ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out cost);
                s.RealCostUsd += cost;

                if (root.ContainsKey("usage") && root["usage"] is Dictionary<string, object>)
                {
                    Dictionary<string, object> u = (Dictionary<string, object>)root["usage"];
                    long it = 0, ot = 0;
                    long.TryParse(GetStr(u, "input_tokens"), out it);
                    long.TryParse(GetStr(u, "output_tokens"), out ot);
                    s.RealInputTokens += it;
                    s.RealOutputTokens += ot;
                    s.TokensUsed = (int)Math.Min(int.MaxValue, s.RealInputTokens + s.RealOutputTokens);
                }

                string resultText = GetStr(root, "result");
                string lastAssistant = s.Turns.LastOrDefault(t => t.Kind == "assistant")?.Content ?? "";
                if (!string.IsNullOrWhiteSpace(resultText) && isErr && !resultText.Trim().Equals(lastAssistant.Trim()))
                {
                    s.Turns.Add(TurnItem.Of("system", "轮次结束原因（" + subtype + "）", resultText, "result"));
                }

                string detail = string.Format(CultureInfo.InvariantCulture, "耗时 {0:0.0}s · 本轮 API 费用 ${1:0.0000} · 会话累计 ${2:0.0000} · 模型 {3}",
                    s.ActiveTurnStartTicks > 0 ? (DateTime.Now - new DateTime(s.ActiveTurnStartTicks)).TotalSeconds : 0,
                    cost, s.RealCostUsd, s.CurrentModelEffective);
                if (!isErr || cost > 0)
                    s.Turns.Add(TurnItem.Of("system", isErr && subtype != "error_during_execution" ? "本轮结束（未完成：" + subtype + "）" : "本轮完成", detail, "result"));

                s.Turns.RemoveAll(x => x.Kind == "assistant" && (x.Tag ?? "").StartsWith("stream:") && string.IsNullOrWhiteSpace(x.Content));
                foreach (TurnItem rt in s.Turns) if ((rt.Tag ?? "").StartsWith("stream:")) rt.Tag = "";

                CompleteLocalTurn(s, isErr && !s.StoppedManually && subtype != "error_during_execution", s.StoppedManually || subtype == "error_during_execution", detail);
                dirty = true;
            }
        }

        private void HandleCodexJsonLine(Session s, string line, ref bool dirty)
        {
            Dictionary<string, object> root = jsonSer.Deserialize<Dictionary<string, object>>(line);
            if (root == null) return;
            string type = GetStr(root, "type");

            if (type == "thread.started")
            {
                string tid = GetStr(root, "thread_id");
                if (tid.Length > 0)
                {
                    s.CliSessionId = tid;
                    s.ForkFromCliSessionId = "";
                }
                s.CurrentActivity = "Codex 线程已建立（" + ShortId(tid) + "）· 执行中";
                dirty = true;
                return;
            }

            if (type == "turn.started")
            {
                s.State = "Running";
                dirty = true;
                return;
            }

            if (type == "item.started" || type == "item.completed")
            {
                Dictionary<string, object> item = GetObj(root, "item");
                if (item == null) return;
                string iid = GetStr(item, "id");
                string itype = GetStr(item, "type");

                if (itype == "agent_message" || (itype == "message" && GetStr(item, "role") == "assistant"))
                {
                    if (type == "item.completed")
                    {
                        string txt = GetStr(item, "text");
                        if (txt.Length > 0) s.Turns.Add(new TurnItem { Kind = "assistant", Title = "Codex 回复", Content = txt, Meta = "Codex", TimeText = DateTime.Now.ToString("HH:mm") });
                        dirty = true;
                    }
                }
                else if (itype == "reasoning")
                {
                    if (type == "item.completed")
                    {
                        string txt = GetStr(item, "text");
                        if (txt.Length > 0) s.Turns.Add(new TurnItem { Kind = "thinking", Title = "Codex 推理摘要（点击展开）", Content = txt, Expanded = false, TimeText = DateTime.Now.ToString("HH:mm") });
                        dirty = true;
                    }
                }
                else if (itype == "command_execution")
                {
                    string cmd = GetStr(item, "command");
                    string cardKey = "cx:" + iid;
                    TurnItem card = s.Turns.LastOrDefault(t => t.Kind == "tool" && t.ToolUseId == cardKey);
                    if (card == null)
                    {
                        card = new TurnItem { Kind = "tool", Title = "Shell 命令", ToolName = "Bash", Content = cmd, Meta = cmd, ToolUseId = cardKey, ToolState = "running", Expanded = false, TimeText = DateTime.Now.ToString("HH:mm") };
                        s.Turns.Add(card);
                        s.CurrentActivity = "Codex 执行命令：" + (cmd.Length > 50 ? cmd.Substring(0, 50) + "…" : cmd);
                    }
                    if (type == "item.completed")
                    {
                        string outp = GetStr(item, "aggregated_output");
                        string ec = item.ContainsKey("exit_code") && item["exit_code"] != null ? item["exit_code"].ToString() : "";
                        card.Content = "$ " + cmd + "\n" + (outp.Length > 3500 ? outp.Substring(0, 3500) + "\n…（已截断）" : outp);
                        card.Tag = "退出码 " + ec;
                        card.ToolState = ec == "0" ? "done" : "error";
                        card.Title = "Shell 命令 · 退出码 " + ec;
                    }
                    bumpWorkItemProgress(s, 8);
                    dirty = true;
                }
                else if (itype == "file_change")
                {
                    if (type == "item.completed")
                    {
                        object[] changes = item.ContainsKey("changes") ? JsonSafe.AsObjArray(item["changes"]) : null;
                        StringBuilder sb = new StringBuilder();
                        if (changes != null)
                            foreach (object co in changes)
                            {
                                Dictionary<string, object> c = co as Dictionary<string, object>;
                                if (c != null) sb.AppendLine(GetStr(c, "kind") + "  " + GetStr(c, "path"));
                            }
                        s.Turns.Add(new TurnItem { Kind = "tool", Title = "文件变更（workspace 沙箱内）", Content = sb.ToString().Trim(), ToolState = "done", Expanded = false, TimeText = DateTime.Now.ToString("HH:mm") });
                        bumpWorkItemProgress(s, 10);
                        dirty = true;
                    }
                }
                else if (type == "item.completed")
                {
                    string txt = GetStr(item, "text");
                    if (txt.Length > 0)
                    {
                        s.Turns.Add(new TurnItem { Kind = "system", Title = "Codex " + itype, Content = txt.Length > 1500 ? txt.Substring(0, 1500) + "…" : txt, TimeText = DateTime.Now.ToString("HH:mm") });
                        dirty = true;
                    }
                }
                return;
            }

            if (type == "turn.completed")
            {
                Dictionary<string, object> u = GetObj(root, "usage");
                if (u != null)
                {
                    long it = 0, ot = 0;
                    long.TryParse(GetStr(u, "input_tokens"), out it);
                    long.TryParse(GetStr(u, "output_tokens"), out ot);
                    s.RealInputTokens += it;
                    s.RealOutputTokens += ot;
                    s.TokensUsed = (int)Math.Min(int.MaxValue, s.RealInputTokens + s.RealOutputTokens);
                }
                s.CodexTurnCompleted = true;
                string detail = string.Format(CultureInfo.InvariantCulture, "Codex 本轮完成 · 累计输入 {0} / 输出 {1} tokens · 沙箱 {2}（Codex exec 非交互模式无单轮美元计费回报）", s.RealInputTokens, s.RealOutputTokens, s.SandboxPolicy);
                CompleteLocalTurn(s, false, false, detail);
                dirty = true;
                return;
            }

            if (type == "turn.failed" || type == "error")
            {
                Dictionary<string, object> err = GetObj(root, "error");
                string msg = err != null ? GetStr(err, "message") : GetStr(root, "message");
                if (msg == "") msg = line;
                s.Turns.Add(TurnItem.Of("system", "Codex 报错", msg, "codex_error"));
                s.CodexTurnCompleted = true;
                CompleteLocalTurn(s, true, false, msg.Length > 180 ? msg.Substring(0, 180) + "…" : msg);
                dirty = true;
            }
        }

        private void CompleteLocalTurn(Session s, bool isError, bool interrupted, string note)
        {
            s.LocalTurnActive = false;
            s.PendingInterruptAtTicks = 0;
            s.PendingPermRequestId = ""; s.PendingPermTimeText = string.IsNullOrEmpty(s.PendingPermRequestId) ? "" : System.DateTime.Now.ToString("HH:mm");
            s.PendingPermTool = "";
            s.PendingPermInputJson = "";
            s.PendingPermDesc = "";
            s.PendingPermSuggestionsJson = "";
            if (!s.RemoteDriverActive) s.ActiveDriver = "";

            string finalAssistant = s.Turns.LastOrDefault(t => t.Kind == "assistant")?.Content ?? "";
            if (s.StoppedManually || interrupted)
            {
                s.State = s.StoppedManually ? "Idle" : "Idle";
                if (s.StoppedManually)
                {
                    s.CurrentActivity = "已手动停止 · 队列保留 " + s.QueueItems.Count + " 条（点「继续队列」恢复，或直接输入新消息）";
                    if (string.IsNullOrWhiteSpace(finalAssistant) || s.Turns.Count == 0 || s.Turns.Last().Kind != "system")
                        s.Turns.Add(TurnItem.Of("system", "本轮已手动停止", "Claude 会话上下文已保存（session_id=" + ShortId(s.CliSessionId) + "），Codex 则保存 thread_id=" + ShortId(s.CliSessionId) + "。可继续发消息，或点击「继续队列」。", "interrupted"));
                }
                else
                {
                    // Interrupted by Steer -> queue pump below picks up new command
                    s.CurrentActivity = "已中断以执行 Steer 新指令…";
                }
            }
            else if (isError)
            {
                s.State = "Failed";
                s.CurrentActivity = "本轮未成功：" + (note.Length > 120 ? note.Substring(0, 120) : note);
            }
            else
            {
                s.State = "Done";
                s.CurrentActivity = "本轮完成 · " + note;
            }

            // Work item completion / failure & result write-back to originating chat
            WorkItem wi = GetWorkItem(s.WorkItemId);
            if (wi != null)
            {
                if (s.StoppedManually || isError)
                {
                    if (s.StoppedManually) { /* user-stopped: keep non-done or mark paused */ if (wi.State != "Done") wi.State = "Paused"; }
                    else wi.State = "Failed";
                }
                else
                {
                    wi.State = "Done";
                    wi.Progress = 100;
                    wi.Unread = true;
                }
                wi.Notes.Add(TurnItem.Of("assistant", s.Agent + " 执行结果", string.IsNullOrWhiteSpace(finalAssistant) ? note : (finalAssistant.Length > 1200 ? finalAssistant.Substring(0, 1200) + "…" : finalAssistant), s.State));
            }

            if (!string.IsNullOrEmpty(s.OriginChannelId) && (s.State == "Done" || s.State == "Failed"))
            {
                Channel ch = State.Channels.FirstOrDefault(c => c.Id == s.OriginChannelId);
                if (ch != null)
                {
                    Assistant a = GetAssistant(s.AssistantId);
                    string who = a != null ? a.Name : s.Agent;
                    string body = s.State == "Done"
                        ? (string.IsNullOrWhiteSpace(finalAssistant) ? "已完成交办任务。" : finalAssistant)
                        : "执行未完成（" + s.State + "）：" + note;
                    if (body.Length > 800) body = body.Substring(0, 800) + "\n…（完整过程请点开下方会话卡片查看）";
                    body += "\n\n[会话「" + s.Title + "」· 耗时 " + (int)s.LastTurnDurationSec + "s · 累计 " + (s.Agent.Contains("Codex") ? s.RealOutputTokens + " tokens" : "$" + s.RealCostUsd.ToString("0.0000")) + "]";
                    ch.Messages.Add(new ChatMessage { Sender = who, Kind = "assistant", Text = body, TimeText = DateTime.Now.ToString("HH:mm"), SessionIds = new List<string> { s.Id }, WorkItemIds = string.IsNullOrEmpty(s.WorkItemId) ? new List<string>() : new List<string> { s.WorkItemId } });
                    ch.LastPreview = who + "：" + (body.Length > 24 ? body.Substring(0, 24) + "…" : body);
                }
            }

            // Unread marking when not focused
            if (s.State == "Done" && !IsSessionVisibleInGroupContext(s.Id))
            {
                s.UnreadResult = true;
                AddNotice("「" + s.Title + "」有未读结果", s.Id, "Done");
            }
            if (s.State == "Failed") AddNotice("「" + s.Title + "」本轮未完成：" + s.CurrentActivity, s.Id, "Failed");

            // Auto pump next snapshot in queue (unless user pressed Stop -> s.Paused == true)
            if (!s.Paused && s.QueueItems.Count > 0)
            {
                TryPumpQueue(s);
            }
            PumpAllWaitingQueues();
            Save();
        }

        private void CompleteMockSession(Session s)
        {
            s.State = "Done";
            s.Turns.Add(TurnItem.Of("assistant", "演示沙盒回复（未调用真实模型）", "这是演示沙盒会话的模拟总结。若要使用本机真实 Claude Code / Codex 执行，请把运行模式切到「本机 CLI」或在新建会话中选择「本机 CLI」。"));
            s.CurrentActivity = "演示沙盒已完成（未消耗 API 额度）";
            CompleteLocalTurn(s, false, false, "演示沙盒完成");
        }

        private void FinishWorkItemFailure(Session s, string why)
        {
            WorkItem wi = GetWorkItem(s.WorkItemId);
            if (wi != null) { wi.State = "Failed"; wi.Notes.Add(TurnItem.Of("system", "执行失败", why)); }
        }

        private void bumpWorkItemProgress(Session s, int delta)
        {
            WorkItem wi = GetWorkItem(s.WorkItemId);
            if (wi != null && wi.State != "Done") wi.Progress = Math.Min(92, Math.Max(8, wi.Progress + Math.Max(1, delta / 4)));
        }

        // ---------------------------------------------------------------------
        // Compact session (real summary + context control via new session / note)
        // ---------------------------------------------------------------------
        public void CompactSession(Session s)
        {
            if (s == null || s.Turns.Count == 0) { RaiseToast("当前会话还没有可压缩的内容"); return; }
            List<TurnItem> userTurns = s.Turns.Where(t => t.Kind == "user").Take(6).ToList();
            List<TurnItem> assistantTurns = s.Turns.Where(t => t.Kind == "assistant").Take(4).ToList();
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("会话目标：" + (string.IsNullOrEmpty(s.TaskBrief) ? s.Title : s.TaskBrief));
            sb.AppendLine("关键用户指令摘录：");
            foreach (TurnItem u in userTurns) sb.AppendLine("- " + (u.Content.Length > 120 ? u.Content.Substring(0, 120) + "…" : u.Content).Replace("\n", " "));
            sb.AppendLine("已完成要点摘录：");
            foreach (TurnItem a in assistantTurns) sb.AppendLine("- " + (a.Content.Length > 120 ? a.Content.Substring(0, 120) + "…" : a.Content).Replace("\n", " "));

            string summary = sb.ToString();
            LibraryItem lib = new LibraryItem
            {
                Id = "lib-" + Guid.NewGuid().ToString("N").Substring(0, 6),
                Title = "上下文摘要 · " + s.Title + ".md",
                Kind = "摘要", Author = "BTX Compact", UpdatedAt = DateTime.Now.ToString("HH:mm"), SizeText = (summary.Length / 1024.0 + 0.4).ToString("0.0") + " KB", ColorArgb = Theme.MetroTeal.ToArgb(), Content = summary
            };
            State.Library.Insert(0, lib);
            s.ContextPercent = Math.Max(8, s.ContextPercent / 3);
            s.Turns.Add(TurnItem.Of("system", "上下文已整理摘要", "摘要已归档到资料库《"
                + lib.Title + "》。底层 Claude / Codex 原生历史仍完整保留，你也可以点「分叉一份给我」在干净分支中携带关键摘要继续。", "Compact"));
            Save();
            NotifyChanged();
            RaiseToast("已生成上下文摘要并归档到资料库");
        }

        // ---------------------------------------------------------------------
        // Bot handoff, chat, work items
        // ---------------------------------------------------------------------
        public List<WorkItem> HandToBot(string prompt, string channelId)
        {
            SpaceInfo sp = GetCurrentSpace();
            List<WorkItem> created = new List<WorkItem>();
            if (string.IsNullOrWhiteSpace(prompt)) return created;
            prompt = prompt.Trim();

            if (!sp.HasChat)
            {
                RaiseToast("当前空间（" + sp.Name + "）是远端/非协作空间，没有 Bot 聊天。请直接在 Sessions 创建会话。");
                return created;
            }
            if (CurrentMemberRole() == "Observer")
            {
                RaiseToast("观察成员（Observer）不能 @ 助手或派单，可查看会话和文件。");
                return created;
            }

            Channel ch = State.Channels.FirstOrDefault(c => c.Id == channelId) ?? VisibleChannels().FirstOrDefault();
            if (ch == null)
            {
                ch = new Channel { Id = "c-bot-" + sp.Id, Name = "BTX Bot", Kind = "bot", SpaceId = sp.Id, Desc = "空间协调器" };
                State.Channels.Add(ch);
            }

            // Record the user's message on the UI thread first; the reply is produced asynchronously by the REAL AI brain.
            ch.Messages.Add(new ChatMessage { Sender = State.ActiveMemberName, Kind = "user", Text = prompt, TimeText = DateTime.Now.ToString("HH:mm") });
            ch.Unread = 0;

            if (ch.BotThinking)
            {
                // One prompt in flight per channel; later messages queue and run in order once the brain answers.
                Queue<string> q;
                if (!botPendingPrompts.TryGetValue(ch.Id, out q)) { q = new Queue<string>(); botPendingPrompts[ch.Id] = q; }
                q.Enqueue(prompt);
                ch.LastPreview = "排队中（AI 正在思考上一条）：" + (prompt.Length > 18 ? prompt.Substring(0, 18) + "…" : prompt);
            }
            else
            {
                StartBotBrain(ch, prompt, sp);
            }
            Save();
            NotifyChanged();
            return created;
        }

        // Kick off the real AI brain off the UI thread. The background task ONLY reads an immutable config snapshot + prompt strings
        // and enqueues the typed result; Tick() applies it on the UI thread (same thread contract as CLI streaming).
        private void StartBotBrain(Channel ch, string prompt, SpaceInfo sp)
        {
            if (ch == null) return;
            if (State.Ai == null) State.Ai = new AiConfig();
            ch.BotThinking = true;
            ch.BotThinkingSinceTicks = DateTime.Now.Ticks;
            ch.BotThinkingPrompt = prompt;
            ch.LastPreview = "BTX Bot 正在思考…";
            AiConfig snap = AiBrain.Clone(State.Ai);
            string sysPrompt, userPrompt;
            AiBrain.BuildBotPrompt(snap, State, sp ?? GetCurrentSpace(), ch, prompt, out sysPrompt, out userPrompt);
            string chId = ch.Id;
            Task.Run(() =>
            {
                AiBrainResult res;
                try { res = AiBrain.AskBot(snap, sysPrompt, userPrompt); }
                catch (Exception ex) { res = AiBrain.Fail("调度大脑异常：" + ex.Message); }
                if (res == null) res = AiBrain.Fail("调度大脑返回空结果");
                botBrainDone.Enqueue(new BotBrainJob { ChannelId = chId, Prompt = prompt, Result = res });
            });
        }

        // UI thread only (called at the top of Tick): drain finished brain jobs, apply them, run the thinking watchdog,
        // and keep the frame dirty while any channel is still thinking (so the dots animate).
        private bool DrainBotBrain()
        {
            bool changed = false;
            BotBrainJob job;
            while (botBrainDone.TryDequeue(out job))
            {
                try { ApplyBotBrainJob(job); }
                catch (Exception ex)
                {
                    try { ApplyBotBrainFailure(job, "应用调度结果异常：" + ex.Message); } catch { }
                }
                changed = true;
            }
            int watchdogSec = AiBrain.BrainWatchdogSec;
            foreach (Channel c in State.Channels)
            {
                if (!c.BotThinking) continue;
                changed = true; // animate the thinking dots while waiting
                if (c.BotThinkingSinceTicks > 0 && (DateTime.Now.Ticks - c.BotThinkingSinceTicks) > TimeSpan.TicksPerSecond * watchdogSec)
                {
                    string msg = "AI 调度超时（超过 " + watchdogSec + " 秒未返回）";
                    ApplyBotBrainFailure(new BotBrainJob { ChannelId = c.Id, Prompt = c.BotThinkingPrompt ?? "", Result = AiBrain.Fail(msg) }, msg);
                }
            }
            return changed;
        }

        private void ApplyBotBrainJob(BotBrainJob job)
        {
            if (job == null) return;
            Channel ch = State.Channels.FirstOrDefault(c => c.Id == job.ChannelId);
            AiBrainResult r = job.Result ?? AiBrain.Fail("无返回");
            if (State.Ai == null) State.Ai = new AiConfig();
            AiConfig ai = State.Ai;
            ai.Calls++;
            ai.LastLatencyMs = r.LatencyMs;
            if (!string.IsNullOrEmpty(r.Engine)) ai.LastModel = r.Engine;

            if (!r.Ok)
            {
                ApplyBotBrainFailure(job, r.Error);
                return;
            }

            ai.LastError = "";
            ai.LastStatus = DateTime.Now.ToString("HH:mm:ss") + " · " + (r.Engine ?? "") + " · " + Math.Max(0, r.LatencyMs) + " ms" + (r.CostUsd > 0 ? " · $" + r.CostUsd.ToString("0.0000", System.Globalization.CultureInfo.InvariantCulture) : "");
            if (ch == null) return;
            ch.BotThinking = false; ch.BotThinkingSinceTicks = 0; ch.BotThinkingPrompt = "";

            string intent = (r.Intent ?? "chat").ToLowerInvariant();
            if (intent == "schedule" && r.ScheduleIntervalMinutes > 0) ApplyBotSchedule(ch, job.Prompt, r);
            else if (intent == "dispatch" && r.Tasks != null && r.Tasks.Count > 0) ApplyBotDispatch(ch, job.Prompt, r);
            else ApplyBotChat(ch, r);

            ContinueBotPending(ch);
        }

        private void ApplyBotChat(Channel ch, AiBrainResult r)
        {
            string reply = string.IsNullOrWhiteSpace(r.Reply) ? "（模型未返回文字回复）" : r.Reply.Trim();
            ch.Messages.Add(new ChatMessage { Sender = "BTX Bot", Kind = "bot", TimeText = DateTime.Now.ToString("HH:mm"), Text = reply, Brain = r.Engine ?? "" });
            ch.LastPreview = "BTX Bot：" + (reply.Length > 24 ? reply.Substring(0, 24) + "…" : reply);
        }

        private void ApplyBotSchedule(Channel ch, string originalPrompt, AiBrainResult r)
        {
            SpaceInfo spc = State.Spaces.FirstOrDefault(x => x.Id == (ch.SpaceId ?? "local")) ?? GetCurrentSpace();
            int interval = CoreLogic.ClampInterval(r.ScheduleIntervalMinutes);
            string taskText = string.IsNullOrWhiteSpace(r.SchedulePrompt) ? originalPrompt : r.SchedulePrompt.Trim();
            string name = string.IsNullOrWhiteSpace(r.ScheduleName) ? (taskText.Length > 14 ? taskText.Substring(0, 14) + "…" : taskText) : r.ScheduleName.Trim();
            if (name.Length > 18) name = name.Substring(0, 18) + "…";
            Automation au = new Automation
            {
                Id = "au-" + Guid.NewGuid().ToString("N").Substring(0, 6),
                Name = name,
                Prompt = taskText,
                Schedule = "每 " + interval + " 分钟",
                IntervalMinutes = interval,
                Enabled = true,
                SpaceId = spc.Id,
                Kind = "prompt",
                NextDueTicks = DateTime.Now.AddMinutes(interval).Ticks,
                NextRun = DateTime.Now.AddMinutes(interval).ToString("MM-dd HH:mm"),
                LastRun = "尚未触发（Host 在线时钟驱动）",
                RunCount = 0,
                Agent = "Claude Code",
                RunHistory = new List<string>()
            };
            State.Automations.Insert(0, au);
            string reply = string.IsNullOrWhiteSpace(r.Reply) ? ("已识别为周期性任务，将在「" + spc.Name + "」创建自动化「" + au.Name + "」。") : r.Reply.Trim();
            ch.Messages.Add(new ChatMessage
            {
                Sender = "BTX Bot", Kind = "bot", TimeText = DateTime.Now.ToString("HH:mm"),
                Text = reply + "\n\n已由 AI 调度真实创建自动化「" + au.Name + "」（" + au.Schedule + "，最小间隔 10 分钟，作用于「" + spc.Name + "」）。\n规则：按 Host 时钟在线触发，应用关闭时错过的周期直接跳过、不补跑；可在 Automations 页点「立即运行」验证。",
                Brain = r.Engine ?? ""
            });
            ch.LastPreview = "已创建自动化：" + au.Name;
        }

        private void ApplyBotDispatch(Channel ch, string originalPrompt, AiBrainResult r)
        {
            SpaceInfo sp = State.Spaces.FirstOrDefault(x => x.Id == (ch.SpaceId ?? "local")) ?? GetCurrentSpace();
            List<Assistant> pool = State.Assistants.Where(a => !a.IsBot).ToList();
            List<WorkItem> created = new List<WorkItem>();
            List<string> picked = new List<string>();
            int tcount = Math.Min(3, r.Tasks.Count);
            for (int ti = 0; ti < tcount; ti++)
            {
                BotTaskSpec task = r.Tasks[ti] ?? new BotTaskSpec();
                string rawText = ((task.Title ?? "") + " " + (task.Prompt ?? "")).Trim();
                if (rawText.Length == 0) rawText = originalPrompt;
                Assistant ag = MatchAssistant(task.Assistant, rawText, pool);
                if (ag == null) continue;
                string title = string.IsNullOrWhiteSpace(task.Title) ? (ag.Name + " · " + ShortTitle(originalPrompt)) : task.Title.Trim();
                if (title.Length > 44) title = title.Substring(0, 44) + "…";
                WorkItem wi = new WorkItem
                {
                    Id = "w-" + Guid.NewGuid().ToString("N").Substring(0, 8),
                    Title = title,
                    Goal = originalPrompt.Length > 24 ? originalPrompt.Substring(0, 24) + "…" : originalPrompt,
                    State = "Running",
                    Assignees = new List<string> { ag.Name },
                    CreatedBy = State.ActiveMemberName + "（AI 调度 · BTX Bot）",
                    RequestedBy = State.ActiveMemberName,
                    SpaceId = sp.Id,
                    TimeText = DateTime.Now.ToString("HH:mm"),
                    Progress = 5,
                    GoalOrder = State.WorkItems.Count + 1
                };
                string taskPrompt = string.IsNullOrWhiteSpace(task.Prompt) ? originalPrompt : task.Prompt.Trim();
                if (!string.IsNullOrEmpty(ag.Job) && taskPrompt.IndexOf("你的职责", StringComparison.Ordinal) < 0)
                    taskPrompt = "你的职责（Job）：" + ag.Job + "\n\n本次交办任务：\n" + taskPrompt;
                Session s = CreateSession(title, ag.Agent, ag.Model, SeedData.DefaultWorkspacePath(), "", true, ag.Id, wi.Id, ch.Id);
                s.Effort = string.IsNullOrEmpty(ag.Effort) ? "high" : ag.Effort;
                s.CreditSource = sp.DefaultCreditSource ?? "Agent/Model 账号";
                if (sp.IsCollab) s.SharedWithMembers = false; // assistant sessions owned by RequestedBy; members can view, only RequestedBy drives
                bool started = SendToSession(s, taskPrompt);
                if (!started) wi.State = "Failed";
                wi.SessionIds.Add(s.Id);
                State.WorkItems.Insert(0, wi);
                created.Add(wi);
                picked.Add(ag.Name);
            }

            if (created.Count == 0)
            {
                // Model asked to dispatch but none of the suggested assistants exist in this workspace -> answer honestly as chat.
                string reply0 = string.IsNullOrWhiteSpace(r.Reply) ? "没有在当前工作台找到匹配的助手，请确认助手名称后重试。" : r.Reply.Trim();
                ch.Messages.Add(new ChatMessage { Sender = "BTX Bot", Kind = "bot", TimeText = DateTime.Now.ToString("HH:mm"), Text = reply0 + "\n（AI 建议的助手不在当前工作台列表中，未创建任何会话。）", Brain = r.Engine ?? "" });
                ch.LastPreview = "BTX Bot：" + (reply0.Length > 24 ? reply0.Substring(0, 24) + "…" : reply0);
                return;
            }

            string names = string.Join("、", picked.ToArray());
            string reply = string.IsNullOrWhiteSpace(r.Reply) ? ("已安排 " + created.Count + " 项任务，派给 " + names + "，在独立会话中真实执行，完成后结果回到这里。") : r.Reply.Trim();
            ch.Messages.Add(new ChatMessage
            {
                Sender = "BTX Bot", Kind = "bot", TimeText = DateTime.Now.ToString("HH:mm"),
                Text = reply + "\n\nAI 实际派单：" + created.Count + " 项 → " + names + "。每个助手都在独立会话中真实调用本机 CLI 执行，进度与状态实时同步到右侧「助手工作项」，完成后结果自动写回这里。\n注意：使用 Agent 账号运行时，只有派单人（" + State.ActiveMemberName + "）能回答权限提问。",
                WorkItemIds = created.Select(w => w.Id).ToList(),
                SessionIds = created.SelectMany(w => w.SessionIds).ToList(),
                Brain = r.Engine ?? ""
            });
            ch.LastPreview = "BTX Bot：已派给 " + names;
        }

        private void ApplyBotBrainFailure(BotBrainJob job, string error)
        {
            Channel ch = State.Channels.FirstOrDefault(c => c.Id == (job != null ? job.ChannelId : ""));
            if (State.Ai == null) State.Ai = new AiConfig();
            AiConfig ai = State.Ai;
            ai.Failures++;
            ai.LastError = error ?? "未知错误";
            ai.LastStatus = DateTime.Now.ToString("HH:mm:ss") + " · 失败：" + AiBrain.Head(error, 120);
            if (ch == null) return;
            ch.BotThinking = false; ch.BotThinkingSinceTicks = 0; ch.BotThinkingPrompt = "";
            ch.Messages.Add(new ChatMessage
            {
                Sender = "BTX Bot · 系统", Kind = "bot", TimeText = DateTime.Now.ToString("HH:mm"),
                Text = "⚠ AI 调度大脑本次调用失败：" + (error ?? "未知错误") + "\n已自动退回本地关键词规则路由（不产生模型费用）。可在 Agents Hub →「AI 大脑」查看配置并点「真实测试连接」排查。"
            });
            // Old deterministic router as transparent fallback (the user message was already recorded by HandToBot).
            RouteBotHeuristic(job != null ? (job.Prompt ?? "") : "", ch, true);
            ContinueBotPending(ch);
        }

        private void ContinueBotPending(Channel ch)
        {
            if (ch == null) return;
            Queue<string> q;
            if (botPendingPrompts.TryGetValue(ch.Id, out q) && q.Count > 0)
            {
                string next = q.Dequeue();
                SpaceInfo sp = State.Spaces.FirstOrDefault(x => x.Id == (ch.SpaceId ?? "local")) ?? GetCurrentSpace();
                StartBotBrain(ch, next, sp);
            }
            else
            {
                botPendingPrompts.Remove(ch.Id);
            }
        }

        private Assistant MatchAssistant(string hint, string text, List<Assistant> pool)
        {
            if (pool == null || pool.Count == 0) return null;
            string h = (hint ?? "").Trim();
            if (h.Length > 0)
            {
                string hNoAt = h.TrimStart('@');
                Assistant a = pool.FirstOrDefault(x => string.Equals(x.Name, h, StringComparison.OrdinalIgnoreCase))
                    ?? pool.FirstOrDefault(x => string.Equals((x.Handle ?? "").TrimStart('@'), hNoAt, StringComparison.OrdinalIgnoreCase))
                    ?? pool.FirstOrDefault(x => !string.IsNullOrEmpty(x.Name) && (x.Name.IndexOf(h, StringComparison.OrdinalIgnoreCase) >= 0 || h.IndexOf(x.Name, StringComparison.OrdinalIgnoreCase) >= 0) && h.Length >= 3);
                if (a != null) return a;
                // handle mentioned inside text e.g. hint "doc" or "@doc" -> match handle core word
                a = pool.FirstOrDefault(x => !string.IsNullOrEmpty(x.Handle) && x.Handle.TrimStart('@').Length >= 3 && h.IndexOf(x.Handle.TrimStart('@'), StringComparison.OrdinalIgnoreCase) >= 0);
                if (a != null) return a;
            }
            return PickAssistantHeuristic(text, pool);
        }

        private Assistant PickAssistantHeuristic(string prompt, List<Assistant> pool)
        {
            prompt = prompt ?? "";
            if (pool == null || pool.Count == 0) return null;
            if ((prompt.Contains("测试") || prompt.Contains("报错") || prompt.Contains("bug") || prompt.Contains("审查") || prompt.Contains("修")) && pool.Any(a => a.Name.Contains("Codex")))
                return pool.First(a => a.Name.Contains("Codex"));
            if ((prompt.Contains("文档") || prompt.Contains("说明") || prompt.Contains("总结") || prompt.Contains("整理")) && pool.Any(a => a.Name.Contains("文档")))
                return pool.First(a => a.Name.Contains("文档"));
            if (pool.Any(a => a.Name.Contains("架构"))) return pool.First(a => a.Name.Contains("架构"));
            return pool[0];
        }

        // Deterministic local keyword router. Used ONLY as transparent fallback when the real AI brain fails or is switched off.
        // Contract: the user's message is already in ch.Messages (caller added it). Returns created work items.
        private List<WorkItem> RouteBotHeuristic(string prompt, Channel ch, bool fallbackUsed)
        {
            List<WorkItem> created = new List<WorkItem>();
            if (ch == null) return created;
            SpaceInfo sp = State.Spaces.FirstOrDefault(x => x.Id == (ch.SpaceId ?? "local")) ?? GetCurrentSpace();
            prompt = (prompt ?? "").Trim();
            if (prompt.Length == 0) return created;
            string tag = fallbackUsed ? "【本地规则兜底】" : "";

            // Scheduled intent -> real Automation (Host-isolated, min 10 min interval)
            if (prompt.Contains("每天") || prompt.Contains("定时") || prompt.Contains("每周") || prompt.Contains("每小时") || prompt.Contains("分钟"))
            {
                int interval = 1440;
                string sched = "每天 09:00";
                if (prompt.Contains("每周")) { interval = 10080; sched = "每周一 09:00"; }
                else if (prompt.Contains("每小时")) { interval = 60; sched = "每小时整点"; }
                else if (prompt.Contains("分钟"))
                {
                    System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(prompt, @"(\d+)\s*分钟");
                    if (m.Success && int.TryParse(m.Groups[1].Value, out int mins)) interval = CoreLogic.ClampInterval(mins);
                    else interval = 10;
                    sched = "每 " + interval + " 分钟";
                }
                string taskText = prompt;
                Automation au = new Automation
                {
                    Id = "au-" + Guid.NewGuid().ToString("N").Substring(0, 6),
                    Name = taskText.Length > 14 ? taskText.Substring(0, 14) + "…" : taskText,
                    Prompt = taskText,
                    Schedule = sched,
                    IntervalMinutes = CoreLogic.ClampInterval(interval),
                    Enabled = true,
                    SpaceId = sp.Id,
                    Kind = "prompt",
                    NextDueTicks = DateTime.Now.AddMinutes(CoreLogic.ClampInterval(interval)).Ticks,
                    NextRun = DateTime.Now.AddMinutes(CoreLogic.ClampInterval(interval)).ToString("MM-dd HH:mm"),
                    LastRun = "尚未触发（Host 在线时钟驱动）",
                    RunCount = 0,
                    Agent = "Claude Code",
                    RunHistory = new List<string>()
                };
                State.Automations.Insert(0, au);
                ch.Messages.Add(new ChatMessage { Sender = "BTX Bot", Kind = "bot", TimeText = DateTime.Now.ToString("HH:mm"), Text = tag + "已识别周期性需求，在「" + sp.Name + "」创建了自动化「" + au.Name + "」（每 " + au.IntervalMinutes + " 分钟，最小间隔 10 分钟）。\n规则：按 Host 时钟在线触发，应用关闭时错过的周期会直接跳过、绝不补跑。可在 Automations 页点「立即运行」或「运行记录」验证。" });
                ch.LastPreview = "已创建自动化：" + au.Name;
                return created;
            }

            // Assistant routing: mention takes precedence; avoid splitting trivial prompts into 3 parallel runs (saves user quota!)
            Assistant mentioned = State.Assistants.FirstOrDefault(a => !a.IsBot && (prompt.Contains(a.Handle) || (!string.IsNullOrEmpty(a.Name) && prompt.Contains(a.Name))));
            bool explicitParallel = prompt.Contains("并行") || prompt.Contains("分工") || prompt.Contains("同时派") || prompt.Contains("拆解多路");
            List<Assistant> pool = State.Assistants.Where(a => !a.IsBot).ToList();

            List<Tuple<string, Assistant>> parts = new List<Tuple<string, Assistant>>();
            if (mentioned != null)
            {
                parts.Add(Tuple.Create("定向执行", mentioned));
            }
            else if (explicitParallel && pool.Count >= 2)
            {
                int take = Math.Min(3, pool.Count);
                for (int i = 0; i < take; i++) parts.Add(Tuple.Create("子任务 " + (i + 1), pool[i]));
            }
            else
            {
                Assistant best = PickAssistantHeuristic(prompt, pool) ?? new Assistant { Name = "默认助手", Agent = "Claude Code", Model = "sonnet", Effort = "high", Id = "" };
                parts.Add(Tuple.Create("执行", best));
            }

            string goal = prompt.Length > 24 ? prompt.Substring(0, 24) + "…" : prompt;
            foreach (Tuple<string, Assistant> part in parts)
            {
                Assistant ag = part.Item2;
                string title = ag.Name + " · " + ShortTitle(prompt);
                WorkItem wi = new WorkItem
                {
                    Id = "w-" + Guid.NewGuid().ToString("N").Substring(0, 8),
                    Title = title,
                    Goal = goal,
                    State = "Running",
                    Assignees = new List<string> { ag.Name },
                    CreatedBy = State.ActiveMemberName + "（经 BTX Bot 派单）",
                    RequestedBy = State.ActiveMemberName,
                    SpaceId = sp.Id,
                    TimeText = DateTime.Now.ToString("HH:mm"),
                    Progress = 5,
                    GoalOrder = State.WorkItems.Count + 1
                };
                string taskPrompt = string.IsNullOrEmpty(ag.Job) ? prompt : ("你的职责（Job）：" + ag.Job + "\n\n本次交办任务：\n" + prompt);
                Session s = CreateSession(title, ag.Agent, ag.Model, SeedData.DefaultWorkspacePath(), "", true, ag.Id, wi.Id, ch.Id);
                s.Effort = string.IsNullOrEmpty(ag.Effort) ? "high" : ag.Effort;
                s.CreditSource = sp.DefaultCreditSource ?? "Agent/Model 账号";
                if (sp.IsCollab) s.SharedWithMembers = false; // assistant sessions owned by RequestedBy; members can view, only RequestedBy drives

                // Work items run in background; link first session to stage without stealing user's focused pane unnecessarily
                bool started = SendToSession(s, taskPrompt);
                if (!started) wi.State = "Failed";
                wi.SessionIds.Add(s.Id);
                State.WorkItems.Insert(0, wi);
                created.Add(wi);
            }

            string names = string.Join("、", parts.Select(p => p.Item2.Name));
            string routeNote = mentioned != null ? "按你的 @ 点名派给 " + names
                : (explicitParallel ? "按你要求的并行拆解派给 " + names
                : "为避免把简单任务拆成多路浪费额度，本次先派给最匹配的 1 位助手 " + names + "（如需多路并行，在指令里说明「并行拆解」即可）");
            ch.Messages.Add(new ChatMessage
            {
                Sender = "BTX Bot",
                Kind = "bot",
                TimeText = DateTime.Now.ToString("HH:mm"),
                Text = tag + routeNote + "。\n每个助手会在独立会话中真实调用本机 CLI 执行，进度与状态实时同步到右侧「助手工作项」，完成后结果会自动写回这里。\n注意：使用 Agent 账号运行时，只有派单人（" + State.ActiveMemberName + "）能回答权限提问。",
                WorkItemIds = created.Select(w => w.Id).ToList(),
                SessionIds = created.SelectMany(w => w.SessionIds).ToList()
            });
            ch.LastPreview = "BTX Bot：已派给 " + names;
            return created;
        }

        public void HandToWorkItemNote(WorkItem wi, string text, bool assignToAssistant)
        {
            if (wi == null || string.IsNullOrWhiteSpace(text)) return;
            wi.Notes.Add(TurnItem.Of("user", State.ActiveMemberName, text, assignToAssistant ? "交办给助手" : "仅留言"));
            if (assignToAssistant)
            {
                if (CurrentMemberRole() == "Observer") { RaiseToast("观察成员不能交办任务给助手"); return; }
                Session s = SessionForWorkItem(wi);
                if (s == null || s.Agent == "CMD")
                {
                    Assistant target = GetAssistantByName(wi.Assignees.FirstOrDefault()) ?? State.Assistants.First(a => !a.IsBot);
                    s = CreateSession(wi.Title, target.Agent, target.Model, SeedData.DefaultWorkspacePath(), "", true, target.Id, wi.Id, "");
                    wi.SessionIds.Add(s.Id);
                }
                wi.State = "Running";
                wi.Unread = false;
                SendToSession(s, text);
            }
            Save();
            NotifyChanged();
        }

        public void ArchiveWorkItemEx(WorkItem wi, bool archive)
        {
            if (wi == null) return;
            wi.Archived = archive;
            // 官方：Archive 连同它自己的会话一起收起（不杀后台运行中的进程，只是从列表收起）
            foreach (string sid in wi.SessionIds)
            {
                Session s = GetSession(sid);
                if (s != null) s.Archived = archive;
            }
            Save(); NotifyChanged();
        }

        public int ArchiveReadWorkItemsNow()
        {
            List<WorkItem> toArchive = VisibleWorkItems().Where(w => w.State == "Done" && !w.Unread && !w.Archived).ToList();
            foreach (WorkItem w in toArchive) ArchiveWorkItemEx(w, true);
            return toArchive.Count;
        }

        public WorkItem AssignToTeammate(string text)
        {
            // Topic ⋯ menu can also assign directly to a teammate
            if (string.IsNullOrWhiteSpace(text)) return null;
            WorkItem wi = new WorkItem
            {
                Id = "w-" + Guid.NewGuid().ToString("N").Substring(0, 8),
                Title = ShortTitle(text),
                Goal = "团队协作交办",
                State = "Queued",
                Assignees = new List<string> { "队友待定" },
                CreatedBy = State.ActiveMemberName,
                RequestedBy = State.ActiveMemberName,
                SpaceId = State.CurrentSpaceId,
                TimeText = DateTime.Now.ToString("HH:mm"),
                AssignToTeammate = State.ActiveMemberName
            };
            State.WorkItems.Insert(0, wi);
            Save(); NotifyChanged();
            return wi;
        }

        private Session SessionForWorkItem(WorkItem wi)
        {
            if (wi == null || wi.SessionIds == null) return null;
            foreach (string id in wi.SessionIds)
            {
                Session s = GetSession(id);
                if (s != null) return s;
            }
            return null;
        }

        private Assistant GetAssistantByName(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            return State.Assistants.FirstOrDefault(a => a.Name == name);
        }

        private string ShortTitle(string prompt)
        {
            string t = (prompt ?? "").Trim();
            if (t.Length <= 10) return t;
            return t.Substring(0, 10) + "…";
        }

        public void SendChat(Channel ch, string text)
        {
            if (ch == null || string.IsNullOrWhiteSpace(text)) return;
            text = text.Trim();
            SpaceInfo sp = GetCurrentSpace();

            if (ch.Kind == "bot") { HandToBot(text, ch.Id); return; }

            ch.Messages.Add(new ChatMessage { Sender = State.ActiveMemberName, Kind = "user", Text = text, TimeText = DateTime.Now.ToString("HH:mm") });
            ch.Unread = 0;

            if (CurrentMemberRole() == "Observer")
            {
                ch.Messages.Add(new ChatMessage { Sender = "系统提示", Kind = "bot", TimeText = DateTime.Now.ToString("HH:mm"), Text = "当前身份是观察成员（Observer），消息可作为留言保留，但不能触发助手执行任务。" });
                ch.LastPreview = "观察成员留言已记录";
                Save(); NotifyChanged();
                return;
            }

            if (ch.Kind == "dm")
            {
                Assistant target = State.Assistants.FirstOrDefault(a => a.Name == ch.Name) ?? State.Assistants.FirstOrDefault(a => !a.IsBot);
                if (target != null)
                {
                    WorkItem wi = new WorkItem
                    {
                        Id = "w-" + Guid.NewGuid().ToString("N").Substring(0, 8),
                        Title = "私信交办 · " + ShortTitle(text),
                        Goal = ch.Name + " 的交办",
                        State = "Running",
                        Assignees = new List<string> { target.Name },
                        CreatedBy = State.ActiveMemberName,
                        RequestedBy = State.ActiveMemberName,
                        SpaceId = sp.Id,
                        TimeText = DateTime.Now.ToString("HH:mm"),
                        Progress = 5
                    };
                    Session s = CreateSession(wi.Title, target.Agent, target.Model, SeedData.DefaultWorkspacePath(), "", true, target.Id, wi.Id, ch.Id);
                    s.Effort = target.Effort;
                    bool started = SendToSession(s, text);
                    if (!started) wi.State = "Failed";
                    wi.SessionIds.Add(s.Id);
                    State.WorkItems.Insert(0, wi);
                    ch.Messages.Add(new ChatMessage { Sender = target.Name, Kind = "assistant", TimeText = DateTime.Now.ToString("HH:mm"), Text = "收到，已在独立会话中开始处理（" + target.Agent + (string.IsNullOrEmpty(target.Model) ? "" : " · " + target.Model) + "），结果完成后回到这里。", WorkItemIds = new List<string> { wi.Id }, SessionIds = new List<string> { s.Id } });
                    ch.LastPreview = target.Name + "：已接下并开始执行";
                }
            }
            else
            {
                if (text.Contains("@btx") || text.Contains("BTX Bot") || text.Contains("@BTX"))
                {
                    HandToBot(text, ch.Id);
                    return;
                }
                Assistant target = State.Assistants.FirstOrDefault(a => !a.IsBot && (text.Contains(a.Handle) || text.Contains(a.Name)));
                if (target != null)
                {
                    HandToBot(text, ch.Id);
                    return;
                }
                ch.Messages.Add(new ChatMessage { Sender = "BTX Bot 提示", Kind = "bot", TimeText = DateTime.Now.ToString("HH:mm"), Text = "这条已留在频道里（普通消息不会自动触发助手扣费）。需要派活时输入 @btx 加上目标，或 @ 某位助手的名字（如 @codex-ops）。" });
                ch.LastPreview = "你：" + (text.Length > 24 ? text.Substring(0, 24) + "…" : text);
            }
            Save(); NotifyChanged();
        }

        public void RefreshAssistantsPublic() { RefreshAssistantLoad(); }

        private void RefreshAssistantLoad()
        {
            foreach (Assistant a in State.Assistants)
            {
                if (a.IsBot) { a.ActiveCount = ActiveWorkItemCount; a.StatusText = "空间协调器 · " + ActiveWorkItemCount + " 个进行中工作项"; continue; }
                var active = State.Sessions.Where(s => s.AssistantId == a.Id && !s.Archived && (s.State == "Running" || s.State == "NeedsYou" || s.State == "Queued")).ToList();
                a.ActiveCount = active.Count;
                var need = active.FirstOrDefault(s => s.State == "NeedsYou");
                var run = active.FirstOrDefault(s => s.State == "Running");
                if (need != null) a.StatusText = "等待派单人确认：" + need.PendingPermTool;
                else if (run != null) a.StatusText = "运行中 · " + run.CurrentActivity;
                else if (active.Count > 0) a.StatusText = "排队等待并发槽位";
                else a.StatusText = "待命 · 可随时派单";
            }
        }

        // ---------------------------------------------------------------------
        // Host-clock Automations: online trigger, min 10 min interval, skip missed
        // ---------------------------------------------------------------------
        public bool TickAutomations(DateTime now)
        {
            bool changed = false;
            foreach (Automation au in State.Automations.ToList())
            {
                DateTime nextDue;
                string act = CoreLogic.EvaluateAutomationSchedule(au, now, out nextDue);
                if (act == "trigger")
                {
                    RunAutomationById(au.Id, false, out string msg);
                    changed = true;
                }
                else if (act == "skip_missed")
                {
                    string entry = now.ToString("MM-dd HH:mm") + " · 已跳过错过的触发（Host 当时未在线运行，按规则不补跑）";
                    if (au.RunHistory == null) au.RunHistory = new List<string>();
                    au.RunHistory.Insert(0, entry);
                    if (au.RunHistory.Count > 30) au.RunHistory.RemoveAt(au.RunHistory.Count - 1);
                    au.LastRun = entry;
                    changed = true;
                }
                if (act != "wait" || DateTime.Now.Minute != au.IntervalMinutes)
                {
                    au.NextRun = nextDue.ToString("MM-dd HH:mm:ss");
                }
            }
            if (changed) Save();
            return changed;
        }

        public bool RunAutomationById(string id, bool manual, out string message)
        {
            Automation au = State.Automations.FirstOrDefault(x => x.Id == id);
            message = "";
            if (au == null) return false;
            if (au.RunHistory == null) au.RunHistory = new List<string>();
            string stamp = DateTime.Now.ToString("MM-dd HH:mm:ss");

            if (au.Kind == "command")
            {
                string cmd = string.IsNullOrWhiteSpace(au.Command) ? "echo (empty command)" : au.Command;
                string cwd = Directory.Exists(ActiveFolder) ? ActiveFolder : SeedData.DefaultWorkspacePath();
                // Run async on a background thread using Process (does NOT touch UI collections except completion callback into Notices via BeginInvoke on caller if needed;
                // to strictly obey UI-only model mutation, run synchronously with 30s timeout on command type - local commands like git status take <0.2s)
                string output = "";
                int exitCode = -1;
                bool timedOut = false;
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo
                    {
                        FileName = Environment.GetEnvironmentVariable("COMSPEC") ?? "cmd.exe",
                        Arguments = "/c " + cmd,
                        WorkingDirectory = cwd,
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        StandardOutputEncoding = Encoding.UTF8,
                        StandardErrorEncoding = Encoding.UTF8,
                        CreateNoWindow = true
                    };
                    using (Process p = Process.Start(psi))
                    {
                        ProcessJobObject job = new ProcessJobObject();
                        job.Assign(p);
                        Task<string> tout = Task.Run(() => p.StandardOutput.ReadToEnd());
                        Task<string> terr = Task.Run(() => p.StandardError.ReadToEnd());
                        if (p.WaitForExit(25000))
                        {
                            exitCode = p.ExitCode;
                            output = tout.Result + (terr.Result.Length > 0 ? "\n" + terr.Result : "");
                        }
                        else
                        {
                            timedOut = true;
                            CliDiscovery.KillTreeSafe(p, job);
                            output = "命令执行超过 25 秒，已终止进程树。";
                        }
                        job.Dispose();
                    }
                }
                catch (Exception ex)
                {
                    output = "命令启动失败：" + ex.Message;
                }
                string rec = stamp + (manual ? " · 手动运行" : " · 定时触发") + " · 本机命令 `" + cmd + "` → 退出码 " + exitCode + (timedOut ? "（超时终止）" : "");
                au.RunHistory.Insert(0, rec);
                au.RunCount++;
                au.LastRun = stamp + " · 退出码 " + exitCode;
                au.NextDueTicks = DateTime.Now.AddMinutes(CoreLogic.ClampInterval(au.IntervalMinutes)).Ticks;
                au.NextRun = new DateTime(au.NextDueTicks).ToString("MM-dd HH:mm");

                LibraryItem lib = new LibraryItem
                {
                    Id = "lib-" + Guid.NewGuid().ToString("N").Substring(0, 6),
                    Title = "运行记录 · " + au.Name + " " + stamp.Replace(":", "-") + ".txt",
                    Kind = "运行记录", Author = "Automation", UpdatedAt = DateTime.Now.ToString("HH:mm"), SizeText = (output.Length / 1024.0 + 0.2).ToString("0.0") + " KB", ColorArgb = Theme.MetroGreen.ToArgb(),
                    Content = "命令: " + cmd + "\n目录: " + cwd + "\n退出码: " + exitCode + "\n\n" + (output.Length > 30000 ? output.Substring(0, 30000) : output)
                };
                State.Library.Insert(0, lib);
                if (au.RunHistory.Count > 30) au.RunHistory.RemoveAt(au.RunHistory.Count - 1);
                AddNotice("自动化「" + au.Name + "」命令执行完成，退出码 " + exitCode, "", "Done");
                message = "命令已在本机真实执行，退出码 " + exitCode + "，完整输出已归档到资料库。";
                Save();
                NotifyChanged();
                return exitCode == 0;
            }
            else
            {
                string agName = string.IsNullOrEmpty(au.Agent) ? "Claude Code" : au.Agent;
                Session s = CreateSession("自动化 · " + au.Name, agName, DefaultModelForAgent(agName), SeedData.DefaultWorkspacePath(), "", false, "", "", "");
                s.Effort = "high";
                au.LastRun = stamp + " · 已启动会话「" + s.Title + "」";
                au.RunCount++;
                au.NextDueTicks = DateTime.Now.AddMinutes(CoreLogic.ClampInterval(au.IntervalMinutes)).Ticks;
                au.NextRun = new DateTime(au.NextDueTicks).ToString("MM-dd HH:mm");
                au.RunHistory.Insert(0, stamp + (manual ? " · 手动立即运行" : " · 定时触发") + " → 启动会话 " + s.Id);
                bool ok = SendToSession(s, string.IsNullOrWhiteSpace(au.Prompt) ? au.Name : au.Prompt);
                message = ok ? "已创建会话「" + s.Title + "」并真实调用 " + agName + " 执行。" : LastBlockMessage;
                AddNotice("自动化「" + au.Name + "」" + message, s.Id, "Running");
                Save();
                NotifyChanged();
                return ok;
            }
        }

        // ---------------------------------------------------------------------
        // Helpers
        // ---------------------------------------------------------------------
        private static string ShortId(string id) => string.IsNullOrEmpty(id) ? "(未生成)" : id.Substring(0, Math.Min(8, id.Length));

        private static string GetStr(Dictionary<string, object> d, string k)
        {
            if (d == null || !d.ContainsKey(k) || d[k] == null) return "";
            return Convert.ToString(d[k]) ?? "";
        }

        private static Dictionary<string, object> GetObj(Dictionary<string, object> d, string k)
        {
            if (d == null || !d.ContainsKey(k)) return null;
            return d[k] as Dictionary<string, object>;
        }

        private static string ExtractContentText(object content)
        {
            if (content == null) return "";
            if (content is string) return (string)content;
            StringBuilder sb = new StringBuilder();
            if (content is object[] arr)
            {
                foreach (object o in arr)
                {
                    Dictionary<string, object> d = o as Dictionary<string, object>;
                    if (d != null && d.ContainsKey("text")) sb.Append(Convert.ToString(d["text"]));
                    else sb.Append(Convert.ToString(o));
                }
            }
            return sb.ToString();
        }

        private static string FormatToolInput(string toolName, Dictionary<string, object> input)
        {
            if (input == null) return "";
            try
            {
                if (toolName == "Bash" && input.ContainsKey("command")) return Convert.ToString(input["command"]) ?? "";
                if ((toolName == "Write" || toolName == "Edit" || toolName == "MultiEdit" || toolName == "Read") && input.ContainsKey("file_path"))
                {
                    string fp = Convert.ToString(input["file_path"]) ?? "";
                    if (toolName == "Write" && input.ContainsKey("content"))
                    {
                        string c = Convert.ToString(input["content"]) ?? "";
                        return fp + "\n── 写入内容预览 ──\n" + (c.Length > 700 ? c.Substring(0, 700) + "\n…（共 " + c.Length + " 字符）" : c);
                    }
                    if (toolName == "Edit" && input.ContainsKey("old_string"))
                    {
                        string os = Convert.ToString(input["old_string"]) ?? "";
                        string ns = input.ContainsKey("new_string") ? Convert.ToString(input["new_string"]) ?? "" : "";
                        return fp + "\n替换前: " + os.Substring(0, Math.Min(200, os.Length)) + "\n替换后: " + ns.Substring(0, Math.Min(200, ns.Length));
                    }
                    return fp;
                }
                if (toolName == "AskUserQuestion" && input.ContainsKey("questions"))
                {
                    string qj = new JavaScriptSerializer().Serialize(input["questions"]);
                    return "Agent 向你提问：\n" + PrettyJsonCompact(qj, 1200);
                }
                string j = new JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024 }.Serialize(input);
                return PrettyJsonCompact(j, 1000);
            }
            catch { return input.ToString(); }
        }

        private static string PrettyJsonCompact(string json, int maxLen)
        {
            if (string.IsNullOrEmpty(json)) return "";
            string r = json.Length > maxLen ? json.Substring(0, maxLen) + "…" : json;
            return r.Replace("\\n", "\n").Replace("\\\"", "\"");
        }

        public string GetGlobalAccountBinding(string agent)
        {
            if (State.GlobalAccountBindings == null) State.GlobalAccountBindings = new Dictionary<string, string>();
            string v;
            return State.GlobalAccountBindings.TryGetValue(agent, out v) && !string.IsNullOrEmpty(v) ? v : (agent.Contains("Codex") ? "默认登录（本机 Codex / ChatGPT 账号）" : "默认登录（本机 Claude 账号）");
        }

        public void SetGlobalAccountBinding(string agent, string label)
        {
            if (State.GlobalAccountBindings == null) State.GlobalAccountBindings = new Dictionary<string, string>();
            State.GlobalAccountBindings[agent] = string.IsNullOrWhiteSpace(label) ? "默认登录" : label.Trim();
        }

        public static string FormatPermDetailStatic(string inputJson, string fallback)
        {
            if (string.IsNullOrWhiteSpace(inputJson)) return fallback ?? "";
            try
            {
                var ser = new System.Web.Script.Serialization.JavaScriptSerializer();
                var dict = ser.Deserialize<Dictionary<string, object>>(inputJson);
                if (dict != null)
                {
                    if (dict.ContainsKey("command") && dict["command"] != null)
                        return "命令: " + dict["command"].ToString();
                    if (dict.ContainsKey("file_path") && dict["file_path"] != null)
                    {
                        string fp = dict["file_path"].ToString();
                        string content = "";
                        if (dict.ContainsKey("new_string") && dict["new_string"] != null) content = dict["new_string"].ToString();
                        else if (dict.ContainsKey("content") && dict["content"] != null) content = dict["content"].ToString();
                        content = content.Replace("\r", " ").Replace("\n", " ");
                        if (content.Length > 110) content = content.Substring(0, 110) + "…";
                        return "文件: " + fp + (string.IsNullOrEmpty(content) ? "" : "  修改内容: " + content);
                    }
                    if (dict.ContainsKey("pattern") && dict["pattern"] != null)
                        return "检索模式: " + dict["pattern"].ToString();
                    if (dict.ContainsKey("url") && dict["url"] != null)
                        return "URL: " + dict["url"].ToString();
                    if (dict.ContainsKey("questions") && dict["questions"] != null)
                    {
                        string rawQ = ser.Serialize(dict["questions"]);
                        return "提问内容: " + (rawQ.Length > 140 ? rawQ.Substring(0, 140) + "…" : rawQ);
                    }
                    if (dict.Count > 0)
                    {
                        var first = dict.First();
                        string val = first.Value == null ? "" : first.Value.ToString();
                        if (val.Length > 120) val = val.Substring(0, 120) + "…";
                        return first.Key + ": " + val;
                    }
                }
            }
            catch { }
            string fb = (fallback ?? "") + "  " + inputJson;
            fb = fb.Trim();
            return fb.Length > 160 ? fb.Substring(0, 160) + "…" : fb;
        }

        public bool RunGitCommand(string folder, string args, out string output)
        {
            output = "";
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) { output = "目录不存在：" + folder; return false; }
            ProcessJobObject job = new ProcessJobObject();
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("git.exe", args)
                {
                    WorkingDirectory = folder,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    StandardOutputEncoding = System.Text.Encoding.UTF8,
                    StandardErrorEncoding = System.Text.Encoding.UTF8
                };
                using (Process p = Process.Start(psi))
                {
                    job.Assign(p);
                    System.Threading.Tasks.Task<string> tOut = System.Threading.Tasks.Task.Run(() => p.StandardOutput.ReadToEnd());
                    System.Threading.Tasks.Task<string> tErr = System.Threading.Tasks.Task.Run(() => p.StandardError.ReadToEnd());
                    bool exited = p.WaitForExit(15000);
                    if (!exited)
                    {
                        try { p.Kill(); } catch { }
                        output = "git 执行超时（15 秒），已终止子进程。";
                        return false;
                    }
                    System.Threading.Tasks.Task.WaitAll(new System.Threading.Tasks.Task[] { tOut, tErr }, 3000);
                    string so = tOut.Status == System.Threading.Tasks.TaskStatus.RanToCompletion ? tOut.Result : "";
                    string se = tErr.Status == System.Threading.Tasks.TaskStatus.RanToCompletion ? tErr.Result : "";
                    output = (so + (string.IsNullOrEmpty(se) ? "" : "\n" + se)).Trim();
                    return p.ExitCode == 0;
                }
            }
            catch (Exception ex) { output = ex.Message; return false; }
            finally { job.Dispose(); }
        }

        private void ResetBotBrainQueues()
        {
            BotBrainJob junk;
            while (botBrainDone.TryDequeue(out junk)) { }
            botPendingPrompts.Clear();
        }

        public void ResetDemo()
        {
            KillAllTerminals();
            ResetBotBrainQueues();
            string keepInterface = State.InterfaceMode;
            State = SeedData.Create();
            State.InterfaceMode = keepInterface;
            Notices.Clear();
            Notices.Add(new NoticeItem { Text = "已重置为初始出厂数据（你的本机历史与 CLI 二进制不受影响）", TimeText = DateTime.Now.ToString("HH:mm"), SessionId = "", Kind = "Done" });
            Save();
            NotifyChanged();
        }    }
}
