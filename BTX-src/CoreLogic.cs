using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace BTX
{
    public sealed class SendGateResult
    {
        public bool Allowed = true;
        public string Code = "ok";
        public string Message = "";
        public bool SuggestFork = false;
        public bool SuggestShareRequest = false;

        public static SendGateResult Ok() => new SendGateResult { Allowed = true, Code = "ok" };
        public static SendGateResult Block(string code, string msg, bool fork = false, bool shareReq = false)
            => new SendGateResult { Allowed = false, Code = code, Message = msg, SuggestFork = fork, SuggestShareRequest = shareReq };
    }

    public static class CoreLogic
    {
        // ---------------- Document Tile Stack rules (Mira Ch.04) ----------------
        // A document stacks ONLY into the document tile's Tabs, never mixing with session tabs.
        // Open rule: reuse existing document tile on stage if present; otherwise open one new column on the right.
        public static bool OpenDocumentInGroup(GroupModel gr, string libId, out bool createdNewColumn)
        {
            createdNewColumn = false;
            if (gr == null || string.IsNullOrEmpty(libId)) return false;

            // Defensive cleanup: never allow document ids inside any Session Tile's Tab list
            foreach (TileSlot slot in gr.Slots)
            {
                slot.Items.RemoveAll(x => x == libId || x == "doc:" + libId);
                if (slot.Active >= slot.Items.Count) slot.Active = Math.Max(0, slot.Items.Count - 1);
            }

            if (gr.DocumentStack == null)
            {
                gr.DocumentStack = new TileSlot { TileKind = "document", Active = 0 };
                createdNewColumn = true;
            }
            gr.DocumentStack.TileKind = "document";
            gr.DocumentStack.Current = libId; // TileSlot.Current deduplicates and selects existing tab if present
            return createdNewColumn;
        }

        // 席位规则：Owner / Admin / Member 占席位；Observer 观察成员免费不占席位。
        public static bool OccupiesSeat(MemberInfo m) { return m != null && m.Role != "Observer"; }

        public static void CloseDocTabInGroup(GroupModel gr, int index)
        {
            if (gr == null || gr.DocumentStack == null) return;
            if (index < 0 || index >= gr.DocumentStack.Items.Count) return;
            string removedId = gr.DocumentStack.Items[index];
            gr.DocumentStack.Items.RemoveAt(index);
            if (gr.DocumentStack.Items.Count == 0)
            {
                gr.DocumentStack = null; // empty doc tile closes -> session tiles regain full stage width
                return;
            }
            int remPos = gr.DocumentStack.Items.IndexOf(removedId);
            gr.DocumentStack.Active = Math.Max(0, Math.Min(gr.DocumentStack.Items.Count - 1, index >= gr.DocumentStack.Items.Count ? gr.DocumentStack.Items.Count - 1 : index));
        }

        public static bool SessionTileContainsOnlySessionOrTerminal(GroupModel gr, Func<string, Session> lookup)
        {
            if (gr == null) return true;
            foreach (TileSlot slot in gr.Slots)
            {
                foreach (string id in slot.Items)
                {
                    if (id.StartsWith("doc:", StringComparison.Ordinal)) return false;
                    Session s = lookup(id);
                    if (s != null && s.Kind == "document") return false;
                }
            }
            return true;
        }

        // ---------------- Queue parameter snapshots (Mira Ch.04) ----------------
        public static QueuedPromptItem MakeSnapshot(Session s, string text, string sender, string accountLabel)
        {
            return new QueuedPromptItem
            {
                Text = text,
                Agent = s.Agent,
                Model = s.Model,
                Effort = s.Effort,
                CreditSource = s.CreditSource,
                AccountLabel = string.IsNullOrEmpty(accountLabel) ? s.CreditSource : accountLabel,
                Sender = sender,
                EnqueuedAt = DateTime.Now.ToString("HH:mm:ss")
            };
        }

        public static void EnqueuePrompt(Session s, QueuedPromptItem item)
        {
            if (s == null || item == null) return;
            if (s.QueueItems == null) s.QueueItems = new List<QueuedPromptItem>();
            s.QueueItems.Add(item);
            s.SyncQueueAliases();
        }

        public static bool RemoveQueuedItem(Session s, int index)
        {
            if (s == null || s.QueueItems == null || index < 0 || index >= s.QueueItems.Count) return false;
            s.QueueItems.RemoveAt(index);
            s.SyncQueueAliases();
            return true;
        }

        public static bool MoveQueuedItem(Session s, int index, int delta)
        {
            if (s == null || s.QueueItems == null) return false;
            int target = index + delta;
            if (index < 0 || index >= s.QueueItems.Count || target < 0 || target >= s.QueueItems.Count) return false;
            QueuedPromptItem tmp = s.QueueItems[index];
            s.QueueItems[index] = s.QueueItems[target];
            s.QueueItems[target] = tmp;
            s.SyncQueueAliases();
            return true;
        }

        public static QueuedPromptItem DequeueNextPrompt(Session s)
        {
            if (s == null || s.QueueItems == null || s.QueueItems.Count == 0) return null;
            QueuedPromptItem next = s.QueueItems[0];
            s.QueueItems.RemoveAt(0);
            s.SyncQueueAliases();
            return next;
        }

        // Apply snapshot to ActiveTurn* fields WITHOUT clobbering user's current composer selections (s.Model, s.Effort, s.CreditSource)
        public static void ApplySnapshotForExecution(Session s, QueuedPromptItem item)
        {
            if (s == null || item == null) return;
            s.TaskBrief = item.Text;
            s.ActiveTurnModel = item.Model;
            s.ActiveTurnEffort = item.Effort;
            s.ActiveTurnCreditSource = item.CreditSource;
            s.ActiveTurnAccount = item.AccountLabel;
            s.RequestedBy = string.IsNullOrEmpty(item.Sender) ? s.RequestedBy : item.Sender;
        }

        // ---------------- Session lock, sharing, roles & ownership ----------------
        public static SendGateResult EvaluateSendPermission(Session s, string userName, string userRole, bool spaceIsCollab)
        {
            if (s == null) return SendGateResult.Block("missing", "会话不存在。");
            if (userRole == "Observer")
                return SendGateResult.Block("observer", "观察成员（Observer）可以查看会话和文件，但不能启动或驾驶会话。");

            if (!string.IsNullOrEmpty(s.ActiveDriver) && s.ActiveDriver != userName)
                return SendGateResult.Block("locked", s.ActiveDriver + " 正在使用这个会话，请等对方这一轮结束再发，或「分叉一份给我」。", fork: true);

            if (!s.SharedWithMembers && s.CreatedBy != userName)
                return SendGateResult.Block("not_shared", "这是 " + s.CreatedBy + " 的未共享会话：只有创建者能发消息。你可以「分叉一份给我」或请创建者共享。", fork: true, shareReq: true);

            return SendGateResult.Ok();
        }

        public static SendGateResult EvaluatePermissionAnswer(Session s, string userName, string userRole, bool spaceIsCollab)
        {
            if (s == null) return SendGateResult.Block("missing", "会话不存在。");
            if (userRole == "Observer")
                return SendGateResult.Block("observer", "观察成员不能回答权限请求。");

            bool isOwnerOnPersonalHost = (!spaceIsCollab && userRole == "Owner" && userName == "你");
            string owner = string.IsNullOrEmpty(s.RequestedBy) ? s.CreatedBy : s.RequestedBy;
            if (!string.IsNullOrEmpty(owner) && owner != userName && !isOwnerOnPersonalHost)
                return SendGateResult.Block("only_owner", "Only " + owner + " can answer（只有派单人 " + owner + " 能回答这次提问）");
            return SendGateResult.Ok();
        }

        // ---------------- Automation clock rules (Mira FAQ #12) ----------------
        public const int MinAutomationIntervalMinutes = 10;

        public static int ClampInterval(int minutes) => Math.Max(MinAutomationIntervalMinutes, minutes);

        // Returns action: init, disabled, wait, trigger, skip_missed
        // Mira rules: minimum 10 min interval; runs on Host clock while app is running; missed triggers are skipped, never caught up.
        public static string EvaluateAutomationSchedule(Automation au, DateTime now, out DateTime nextDue)
        {
            int interval = ClampInterval(au.IntervalMinutes);
            au.IntervalMinutes = interval;
            nextDue = au.NextDueTicks > 0 ? new DateTime(au.NextDueTicks) : now.AddMinutes(interval);

            if (au.NextDueTicks <= 0)
            {
                nextDue = now.AddMinutes(interval);
                au.NextDueTicks = nextDue.Ticks;
                return "init";
            }

            if (!au.Enabled)
            {
                // While disabled, missed schedules do not accumulate; next due stays in the future
                if (nextDue <= now)
                {
                    nextDue = AdvanceToFuture(nextDue, interval, now);
                    au.NextDueTicks = nextDue.Ticks;
                }
                return "disabled";
            }

            if (now < nextDue) return "wait";

            TimeSpan overdue = now - nextDue;
            DateTime advanced = AdvanceToFuture(nextDue, interval, now);
            au.NextDueTicks = advanced.Ticks;
            nextDue = advanced;

            if (overdue < TimeSpan.FromMinutes(interval)) return "trigger";
            return "skip_missed";
        }

        private static DateTime AdvanceToFuture(DateTime fromDue, int intervalMinutes, DateTime now)
        {
            DateTime cur = fromDue;
            int guard = 0;
            while (cur <= now && guard < 100000) { cur = cur.AddMinutes(intervalMinutes); guard++; }
            return cur > now ? cur : now.AddMinutes(intervalMinutes);
        }

        // ---------------- Workspace folder rules (Mira Ch.04) ----------------
        public static bool CanAddWorkspaceFolder(string path, out string reason)
        {
            reason = "";
            if (string.IsNullOrWhiteSpace(path)) { reason = "路径不能为空。"; return false; }
            string full;
            try { full = Path.GetFullPath(path).TrimEnd('\\', '/'); }
            catch { reason = "路径格式无效。"; return false; }

            if (!Directory.Exists(full)) { reason = "目录不存在：" + full; return false; }

            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).TrimEnd('\\');
            if (string.Equals(full, home, StringComparison.OrdinalIgnoreCase))
            { reason = "主目录（用户根目录）不能添加为工作区（官方安全规则）。"; return false; }

            string root = Path.GetPathRoot(full).TrimEnd('\\');
            if (string.Equals(full, root, StringComparison.OrdinalIgnoreCase))
            { reason = "不能将整个磁盘根目录添加为工作区。"; return false; }

            string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\');
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles).TrimEnd('\\');
            string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86).TrimEnd('\\');
            foreach (string sys in new[] { winDir, pf, pf86 })
            {
                if (!string.IsNullOrEmpty(sys) && (full.Equals(sys, StringComparison.OrdinalIgnoreCase) || full.StartsWith(sys + "\\", StringComparison.OrdinalIgnoreCase)))
                { reason = "系统目录不能添加为工作区：" + full; return false; }
            }
            return true;
        }

        // ---------------- Work item ordering (Mira Ch.03) ----------------
        // Priority: 0 Needs you -> 1 Running/Queued -> 2 Unread results -> 3 Finished and read
        public static int WorkItemPriority(WorkItem w)
        {
            if (w == null) return 4;
            if (w.State == "NeedsYou") return 0;
            if (w.State == "Running" || w.State == "Queued") return 1;
            if (w.State == "Done" && w.Unread) return 2;
            if (w.State == "Done") return 3;
            return w.Unread ? 2 : 1;
        }

        public static List<WorkItem> SortWorkItems(IEnumerable<WorkItem> items)
        {
            return items.Where(x => x != null && !x.Archived)
                .OrderBy(w => WorkItemPriority(w))
                .ThenBy(w => w.Pinned ? 0 : 1)
                .ThenBy(w => w.GoalOrder)
                .ToList();
        }

        public static bool IsBotSharedChatAvailable(SpaceInfo sp, string interfaceMode)
        {
            if (sp == null) return false;
            if (!sp.HasChat) return false; // SSH / paired remote host: no chat at all
            if (interfaceMode == "Classic") return sp.IsCollab; // Classic only has chat in collab spaces
            return true; // New interface on local computer has Bot chat
        }

        // Default workspace and budget helpers
        public static string ResolveCreditAccountLabel(string creditSource, string agent, Dictionary<string, string> bindings)
        {
            if (creditSource == "个人额度") return "个人额度";
            if (creditSource == "空间额度") return "空间额度";
            if (bindings != null && bindings.ContainsKey(agent) && !string.IsNullOrEmpty(bindings[agent])) return bindings[agent];
            return "默认登录（本机账号）";
        }
    }

    // -------------------------------------------------------------------------
    // Single source of truth for keyboard shortcuts.
    // Both ProcessCmdKey and the help dialog read THIS list -> never out of sync.
    // -------------------------------------------------------------------------
    public sealed class ShortcutEntry
    {
        public Keys Key;
        public string KeyText = "";
        public string Scope = "全局";
        public string ActionId = "";
        public string Description = "";
        public string AliasNote = "";

        public ShortcutEntry(Keys key, string keyText, string actionId, string desc, string scope = "全局", string aliasNote = "")
        {
            Key = key; KeyText = keyText; ActionId = actionId; Description = desc; Scope = scope; AliasNote = aliasNote;
        }
    }

    public static class ShortcutCatalog
    {
        public static List<ShortcutEntry> Entries { get; private set; }

        static ShortcutCatalog()
        {
            Entries = new List<ShortcutEntry>
            {
                new ShortcutEntry(Keys.Control | Keys.K, "Ctrl+K", "palette", "搜索与跳转：页面、工作区、聊天、会话正文、命令"),
                new ShortcutEntry(Keys.Control | Keys.B, "Ctrl+B", "toggleList", "折叠或展开左侧列表列"),
                new ShortcutEntry(Keys.Control | Keys.Oemcomma, "Ctrl+,", "settings", "打开设置"),
                new ShortcutEntry(Keys.Control | Keys.OemQuestion, "Ctrl+/", "shortcuts", "查看快捷键与当前页逻辑说明", "全局", ""),
                new ShortcutEntry(Keys.F1, "F1", "shortcuts", "查看快捷键与当前页逻辑说明", "全局", "与 Ctrl+/ 相同"),
                new ShortcutEntry(Keys.Control | Keys.T, "Ctrl+T", "newSessionTab", "新建会话标签（在当前窗格 Tab 栈打开）"),
                new ShortcutEntry(Keys.Control | Keys.Shift | Keys.E, "Ctrl+Shift+E", "openWorkspacePanel", "在会话旁打开工作区文件与 Git 面板"),
                new ShortcutEntry(Keys.Control | Keys.Shift | Keys.N, "Ctrl+Shift+N", "newSessionModal", "打开新建会话向导"),
                new ShortcutEntry(Keys.Control | Keys.Tab, "Ctrl+Tab", "nextGroup", "切换到下一个 Group 分组", "Sessions 舞台"),
                new ShortcutEntry(Keys.Control | Keys.D1, "Ctrl+1", "gotoChats", "跳转到 Chats 对话页"),
                new ShortcutEntry(Keys.Control | Keys.D2, "Ctrl+2", "gotoSessions", "跳转到 Sessions 会话页"),
                new ShortcutEntry(Keys.Control | Keys.D3, "Ctrl+3", "gotoItems", "跳转到 Work items 工作项页"),
                new ShortcutEntry(Keys.Alt | Keys.D1, "Alt+1", "focusSlot0", "聚焦第 1 个窗格", "Sessions 舞台"),
                new ShortcutEntry(Keys.Alt | Keys.D2, "Alt+2", "focusSlot1", "聚焦第 2 个窗格", "Sessions 舞台"),
                new ShortcutEntry(Keys.Alt | Keys.D3, "Alt+3", "focusSlot2", "聚焦第 3 个窗格", "Sessions 舞台"),
                new ShortcutEntry(Keys.Alt | Keys.D4, "Alt+4", "focusSlot3", "聚焦第 4 个窗格", "Sessions 舞台"),
                new ShortcutEntry(Keys.Control | Keys.Shift | Keys.I, "Ctrl+Shift+I", "toggleInterface", "切换 新版 New / 经典 Classic 界面"),
                new ShortcutEntry(Keys.F8, "F8", "charms", "打开 / 关闭 Win8 Charms 快捷栏", "全局", "或键盘菜单键 Apps"),
                new ShortcutEntry(Keys.F12, "F12", "metroStart", "打开 / 关闭 Win8 Metro 磁贴开始屏"),
                new ShortcutEntry(Keys.Escape, "Esc", "closeTransient", "关闭当前弹层 / 菜单 / 对话框")
            };
        }

        // Keys that must ALWAYS pass through to native TextBox editing / Windows conventions
        public static bool IsReservedEditingChord(Keys keyData)
        {
            Keys mods = keyData & Keys.Modifiers;
            Keys code = keyData & Keys.KeyCode;
            if (mods != Keys.Control) return false;
            return code == Keys.C || code == Keys.V || code == Keys.X || code == Keys.A || code == Keys.Z || code == Keys.Y || code == Keys.Insert;
        }

        public static ShortcutEntry Match(Keys keyData)
        {
            if (IsReservedEditingChord(keyData)) return null;
            // Treat Ctrl+/ whether US layout reports OemQuestion with shift-like codes or not
            foreach (ShortcutEntry e in Entries)
            {
                if (e.Key == Keys.Escape) continue;
                if (keyData == e.Key) return e;
            }
            // fallback for Ctrl+/ when Shift flag sneaks in
            if ((keyData == (Keys.Control | Keys.Shift | Keys.OemQuestion)) || (keyData == (Keys.Control | Keys.OemQuestion)))
                return Entries.FirstOrDefault(x => x.ActionId == "shortcuts");
            return null;
        }
    }

    public static class JsonSafe
    {
        // JavaScriptSerializer deserializes untyped JSON arrays as ArrayList (NOT object[]).
        // Never cast untyped JSON arrays with `as object[]` — use this helper.
        public static object[] AsObjArray(object o)
        {
            if (o == null) return null;
            if (o is object[]) return (object[])o;
            if (o is string) return null;
            System.Collections.IEnumerable en = o as System.Collections.IEnumerable;
            if (en == null) return null;
            List<object> list = new List<object>();
            foreach (object item in en) list.Add(item);
            return list.ToArray();
        }
    }
}

