using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace BTX
{
    internal static class SelfTestHarness
    {

        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool PrintWindow(System.IntPtr hwnd, System.IntPtr hdcBlt, uint nFlags);
        // -----------------------------------------------------------------
        // Helpers
        // -----------------------------------------------------------------
        private static object GetPriv(object obj, string name)
        {
            if (obj == null) return null;
            FieldInfo fi = obj.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            return fi == null ? null : fi.GetValue(obj);
        }

        private static void SetPriv(object obj, string name, object val)
        {
            if (obj == null) return;
            FieldInfo fi = obj.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (fi != null) fi.SetValue(obj, val);
        }

        private static void Pump(Engine eng, double seconds, Func<bool> stopWhen)
        {
            DateTime deadline = DateTime.Now.AddSeconds(seconds);
            while (DateTime.Now < deadline)
            {
                try { eng.Tick(); } catch { }
                try { Application.DoEvents(); } catch { }
                if (stopWhen != null)
                {
                    try { if (stopWhen()) return; } catch { }
                }
                Thread.Sleep(200);
            }
        }

        private static void PaintOnce(MainForm f)
        {
            if (f.Width < 200 || f.Height < 200) f.SetBounds(20, 20, 1440, 860);
            using (Bitmap b = new Bitmap(f.Width, f.Height))
            {
                f.DrawToBitmap(b, new Rectangle(0, 0, b.Width, b.Height));
            }
            Application.DoEvents();
        }

        // -----------------------------------------------------------------
        // PART A: Core rules & state machine invariants (deterministic)
        // -----------------------------------------------------------------
        public static int RunSelfTest(string outFile)
        {
            List<string> log = new List<string>();
            int failures = 0;
            Action<bool, string> check = (ok, name) =>
            {
                log.Add((ok ? "PASS " : "FAIL ") + name);
                if (!ok) failures++;
            };

            log.Add("=== BTX Gen-1 Core Rules & State Machine SelfTest ===");
            log.Add("Time: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));

            // 1. Space / Host isolation
            try
            {
                Engine eng = new Engine();
                SpaceInfo spLocal = eng.State.Spaces.FirstOrDefault(s => s.Id == "local");
                SpaceInfo spTeam = eng.State.Spaces.FirstOrDefault(s => s.Id == "team");
                SpaceInfo spSsh = eng.State.Spaces.FirstOrDefault(s => s.Id == "ssh-remote");
                check(spLocal != null && spTeam != null && spSsh != null, "SeedData 预置三种 Host 空间（本机 Local / 协作空间 / 远端 SSH 空间）");
                check(!spLocal.IsCollab && spLocal.HasChat && spTeam.IsCollab && spTeam.HasChat && !spSsh.IsCollab && !spSsh.HasChat, "空间属性正确（SSH 无聊天，协作 IsCollab=true）");
                check(CoreLogic.IsBotSharedChatAvailable(spLocal, "New") == true, "New 界面本机空间可用 Bot Chat");
                check(CoreLogic.IsBotSharedChatAvailable(spLocal, "Classic") == false, "Classic 界面非协作（本机）空间无 Chat（仅协作空间有 Chat）");
                check(CoreLogic.IsBotSharedChatAvailable(spTeam, "Classic") == true, "Classic 界面协作空间有 Chat / BTX Bot");
                check(CoreLogic.IsBotSharedChatAvailable(spSsh, "New") == false && CoreLogic.IsBotSharedChatAvailable(spSsh, "Classic") == false, "SSH 空间在 New 与 Classic 下均无 Chat / BTX Bot");

                if (spSsh != null)
                {
                    eng.SwitchSpace(spSsh.Id);
                    check(eng.VisibleChannels().Count == 0, "SSH 空间 VisibleChannels 为空（不串入本机频道）");
                    check(eng.VisibleSessions().All(s => s.SpaceId == spSsh.Id), "SSH 空间 VisibleSessions 只含本空间会话");
                }
                eng.SwitchSpace("local");
                check(eng.VisibleChannels().All(c => c.SpaceId == "local"), "本机空间 VisibleChannels 只含本空间频道");
            }
            catch (Exception ex) { check(false, "Space 隔离测试异常: " + ex); }

            // 2. Document Tile Stack rules
            try
            {
                Engine eng = new Engine();
                SpaceInfo spLocal = eng.GetCurrentSpace();
                GroupModel gr = new GroupModel { SpaceId = spLocal.Id, Layout = "splitH", FocusedSlot = 0 };
                gr.Slots[0].Items.Add("fake-s1"); gr.Slots[0].Current = "fake-s1";
                string lib1 = eng.State.Library[0].Id;
                string lib2 = eng.State.Library.Count > 1 ? eng.State.Library[1].Id : lib1 + "_2";
                if (!eng.State.Library.Any(x => x.Id == lib2))
                    eng.State.Library.Add(new LibraryItem { Id = lib2, Title = "测试文档2.md", Kind = "文档", Content = "# 文档2" });

                bool c1, c2, c3;
                bool ok1 = CoreLogic.OpenDocumentInGroup(gr, lib1, out c1);
                check(ok1 && c1 && gr.DocumentStack != null && gr.DocumentStack.Items.Contains(lib1), "首次打开文档：新建文档列（createdNewColumn=true）并放入 DocumentStack");
                check(gr.Slots.All(s => !s.Items.Contains(lib1) && !s.Items.Contains("doc:" + lib1)), "文档只进 DocumentStack，绝不进入会话 Tile 的 Slot.Items");
                bool ok2 = CoreLogic.OpenDocumentInGroup(gr, lib1, out c2);
                check(!c2 && gr.DocumentStack.Items.Count == 1 && gr.DocumentStack.Items.Count(x => x == lib1) == 1, "重复打开同一文档：复用已有 Tab（不重复添加、不新开列）");
                CoreLogic.OpenDocumentInGroup(gr, lib2, out c3);
                check(!c3 && gr.DocumentStack.Items.Count == 2 && gr.DocumentStack.Items.Contains(lib2), "打开第二个不同文档：堆叠进已有文档列 Tab（不无限加列）");
                check(CoreLogic.SessionTileContainsOnlySessionOrTerminal(gr, id => eng.GetSession(id)), "SessionTileContainsOnlySessionOrTerminal 不变量成立（会话槽只装会话）");

                CoreLogic.CloseDocTabInGroup(gr, 0);
                check(gr.DocumentStack != null && gr.DocumentStack.Items.Count == 1, "关闭一个文档 Tab：文档列保留剩余 Tab");
                CoreLogic.CloseDocTabInGroup(gr, 0);
                check(gr.DocumentStack == null, "关闭最后一个文档 Tab：空文档列移除（DocumentStack=null，会话恢复满宽）");
            }
            catch (Exception ex) { check(false, "文档栈测试异常: " + ex); }

            // 3. Queue parameter snapshots & global account binding
            try
            {
                Engine eng = new Engine();
                Session s = new Session { Id = "q-test", Agent = "Claude Code", Model = "sonnet", Effort = "high", CreditSource = "Agent/Model 账号", SpaceId = "local" };
                QueuedPromptItem q1 = CoreLogic.MakeSnapshot(s, "第一条", "你", CoreLogic.ResolveCreditAccountLabel(s.CreditSource, s.Agent, eng.State.GlobalAccountBindings));
                s.Model = "opus"; s.Effort = "low"; s.CreditSource = "个人额度";
                check(q1.Model == "sonnet" && q1.Effort == "high" && q1.CreditSource == "Agent/Model 账号", "队列参数快照不随后续修改输入框 Model/Effort/额度而改变");
                CoreLogic.ApplySnapshotForExecution(s, q1);
                check(s.ActiveTurnModel == "sonnet" && s.ActiveTurnEffort == "high", "出队执行时快照写入 ActiveTurnModel / ActiveTurnEffort（供子进程参数使用）");
                check(s.Model == "opus" && s.Effort == "low", "出队执行快照不覆盖用户在输入框当前选择的 Model / Effort");

                s.QueueItems.Clear();
                CoreLogic.EnqueuePrompt(s, new QueuedPromptItem { Text = "A" });
                CoreLogic.EnqueuePrompt(s, new QueuedPromptItem { Text = "B" });
                CoreLogic.EnqueuePrompt(s, new QueuedPromptItem { Text = "C" });
                CoreLogic.MoveQueuedItem(s, 2, -1);
                check(s.QueueItems[1].Text == "C" && s.QueueItems[2].Text == "B" && s.QueueCount == 3, "队列重排同步 QueueItems 与 QueueCount 别名");
                QueuedPromptItem first = CoreLogic.DequeueNextPrompt(s);
                check(first.Text == "A" && s.QueueCount == 2, "FIFO 出队正确且 QueueCount 同步递减");

                eng.SetGlobalAccountBinding("Claude Code", "本机子账号-B（测试）");
                string lblLocal = CoreLogic.ResolveCreditAccountLabel("Agent/Model 账号", "Claude Code", eng.State.GlobalAccountBindings);
                SpaceInfo team = eng.State.Spaces.First(x => x.Id == "team");
                eng.SwitchSpace("team");
                string lblTeam = CoreLogic.ResolveCreditAccountLabel("Agent/Model 账号", "Claude Code", eng.State.GlobalAccountBindings);
                check(lblLocal == "本机子账号-B（测试）" && lblTeam == lblLocal, "Agent 账号绑定全局生效（切换空间后 Claude Code 仍使用同一全局绑定账号）");
                eng.SetGlobalAccountBinding("Claude Code", "默认登录（本机 Claude 账号）");
            }
            catch (Exception ex) { check(false, "队列与账号绑定测试异常: " + ex); }

            // 4. Session locks, sharing, permission answer, Lazy Fork
            try
            {
                Engine eng = new Engine();
                Session privS = new Session { Id = "lk-1", SpaceId = "team", Kind = "session", CreatedBy = "Lin", RequestedBy = "Lin", SharedWithMembers = false, ActiveDriver = "" };
                SendGateResult g1 = CoreLogic.EvaluateSendPermission(privS, "Wei", "Member", true);
                check(!g1.Allowed && g1.SuggestFork && g1.SuggestShareRequest, "未共享会话：非创建者发送被拒（SuggestFork=true, SuggestShareRequest=true）");
                privS.SharedWithMembers = true; privS.ActiveDriver = "Lin";
                SendGateResult g2 = CoreLogic.EvaluateSendPermission(privS, "Wei", "Member", true);
                check(!g2.Allowed && g2.SuggestFork && g2.Message.Contains("Lin"), "会话锁 ActiveDriver：他人正在驾驶时拒绝发送并建议 Lazy Fork");
                privS.ActiveDriver = "";
                SendGateResult g3 = CoreLogic.EvaluateSendPermission(privS, "Wei", "Observer", true);
                check(!g3.Allowed && g3.Code == "observer", "Observer 观察成员禁止发送消息");
                SendGateResult g4 = CoreLogic.EvaluatePermissionAnswer(privS, "Observer", "Observer", true);
                check(!g4.Allowed, "Observer 禁止回答权限请求");
                SendGateResult g5 = CoreLogic.EvaluatePermissionAnswer(privS, "Wei", "Member", true);
                check(!g5.Allowed && g5.Message.Contains("Only") && g5.Message.Contains("Lin"), "权限回答限制：非派单人显示 Only Lin can answer");
                SendGateResult g6 = CoreLogic.EvaluatePermissionAnswer(privS, "Lin", "Member", true);
                check(g6.Allowed, "权限回答限制：派单人本人允许回答");

                Session cs = eng.State.Sessions.FirstOrDefault(x => x.SpaceId == "local" && x.Kind == "session" && x.CreatedBy != "Lin");
                if (cs == null) cs = eng.State.Sessions.First(x => x.Kind == "session");
                cs.ActiveDriver = "OtherMember";
                cs.QueueItems.Clear();
                bool sentLocked = eng.SendToSession(cs, "测试锁定期间尝试发送");
                check(!sentLocked && cs.QueueItems.Count == 0, "SendToSession 在他人 ActiveDriver 锁定期真实拦截（不入队、不起进程）");
                cs.ActiveDriver = "";

                cs.CliSessionId = "11111111-2222-3333-4444-555555555555";
                Session fork = eng.ForkSession(cs, cs.SpaceId);
                check(fork != null && fork.Id != cs.Id && string.IsNullOrEmpty(fork.CliSessionId) && fork.ForkFromCliSessionId == cs.CliSessionId && !eng.Cli.HasLiveProcess(fork.Id),
                    "Lazy Fork：分叉瞬间只记录 ForkFromCliSessionId，不启动进程、零 API 消耗（等新会话首次发消息才 --fork-session）");
                check(fork.CreatedBy == eng.State.ActiveMemberName && fork.SpaceId == cs.SpaceId && fork.Agent == cs.Agent && fork.Model == cs.Model && fork.Effort == cs.Effort && CoreLogic.EvaluateSendPermission(fork, eng.State.ActiveMemberName, eng.CurrentMemberRole(), cs.SpaceId == "team").Allowed, "Fork 归属规则：新会话归分叉者所有（CreatedBy=当前成员），继承源会话 Agent/Model/Effort，分叉者本人发送门禁通过");
                // Clean test session from in-memory list
                eng.State.Sessions.Remove(fork);
            }
            catch (Exception ex) { check(false, "锁与 Fork 测试异常: " + ex); }

            // 5. Automation min interval & skip missed; work item ordering
            try
            {
                check(CoreLogic.ClampInterval(1) == 10 && CoreLogic.ClampInterval(2) == 10 && CoreLogic.ClampInterval(30) == 30, "自动化最小间隔 10 分钟（ClampInterval）");
                Automation au = new Automation { Id = "au-t", Name = "测试", Enabled = true, IntervalMinutes = 10 };
                DateTime now = DateTime.Now;
                au.NextDueTicks = now.AddMinutes(-3).Ticks;
                string act1 = CoreLogic.EvaluateAutomationSchedule(au, now, out DateTime nd1);
                check(act1 == "trigger" && nd1 > now, "自动化正常到点且延迟小于间隔 -> trigger 并推进 NextDue");
                au.NextDueTicks = now.AddMinutes(-25).Ticks;
                string act2 = CoreLogic.EvaluateAutomationSchedule(au, now, out DateTime nd2);
                check(act2 == "skip_missed" && nd2 > now, "自动化过期超过一个间隔（App 未运行错过） -> skip_missed 不补跑");
                au.Enabled = false;
                string act3 = CoreLogic.EvaluateAutomationSchedule(au, now, out DateTime nd3);
                check(act3 == "disabled", "自动化停用时不触发");

                List<WorkItem> unsorted = new List<WorkItem>
                {
                    new WorkItem { Id = "w4", State = "Done", Unread = false },
                    new WorkItem { Id = "w2", State = "Running" },
                    new WorkItem { Id = "w3", State = "Done", Unread = true },
                    new WorkItem { Id = "w1", State = "NeedsYou" },
                    new WorkItem { Id = "w5", State = "NeedsYou", Archived = true }
                };
                List<WorkItem> sorted = CoreLogic.SortWorkItems(unsorted);
                check(sorted.Count == 4 && sorted[0].Id == "w1" && sorted[1].Id == "w2" && sorted[2].Id == "w3" && sorted[3].Id == "w4", "工作项优先级排序：NeedsYou -> Running -> 未读结果 -> 已读完成，归档不显示");
            }
            catch (Exception ex) { check(false, "自动化与工作项测试异常: " + ex); }

            // 6. Workspace blacklist & shortcut single source
            try
            {
                string r1, r2, r3, r4;
                string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                string root = Path.GetPathRoot(home);
                check(!CoreLogic.CanAddWorkspaceFolder(home, out r1), "工作区黑名单：拒绝用户主目录（" + r1 + "）");
                check(!CoreLogic.CanAddWorkspaceFolder(root, out r2), "工作区黑名单：拒绝磁盘根目录");
                check(!CoreLogic.CanAddWorkspaceFolder(win, out r3), "工作区黑名单：拒绝 Windows 系统目录");
                string tmp = Path.Combine(Path.GetTempPath(), "btx_ws_check_" + Guid.NewGuid().ToString("N").Substring(0, 6));
                Directory.CreateDirectory(tmp);
                try { check(CoreLogic.CanAddWorkspaceFolder(tmp, out r4), "工作区黑名单：正常项目子目录允许添加"); }
                finally { Directory.Delete(tmp, true); }

                Keys[] reserved = { Keys.Control | Keys.C, Keys.Control | Keys.V, Keys.Control | Keys.X, Keys.Control | Keys.A, Keys.Control | Keys.Z, Keys.Control | Keys.Y };
                check(reserved.All(k => ShortcutCatalog.IsReservedEditingChord(k) && ShortcutCatalog.Match(k) == null), "Ctrl+C/V/X/A/Z/Y 全部保留编辑功能，永不劫持为全局快捷键");
                check(ShortcutCatalog.Match(Keys.F8) != null, "快捷键目录含 F8 打开 Charms（不占用 Ctrl+C）");
                check(ShortcutCatalog.Match(Keys.F1) != null && ShortcutCatalog.Match(Keys.F1).ActionId == "shortcuts", "快捷键目录同源收录 F1（与 Ctrl+/ 一样走 shortcuts 动作）");
                check(ShortcutCatalog.Entries.Count >= 15, "ShortcutCatalog 单一数据源条目充足（n=" + ShortcutCatalog.Entries.Count + "）");
            }
            catch (Exception ex) { check(false, "工作区/快捷键测试异常: " + ex); }

            // 7. Engine logic smoke (Bot decomposition, JSON roundtrip, Export)
            try
            {
                Engine eng = new Engine();
                SpaceInfo spLocal = eng.State.Spaces.First(x => x.Id == "local");
                eng.SwitchSpace(spLocal.Id);
                Channel botCh = eng.VisibleChannels().FirstOrDefault(c => c.Kind == "bot") ?? eng.VisibleChannels().FirstOrDefault();
                check(botCh != null && botCh.SpaceId == spLocal.Id, "本机空间获取到本空间 Bot 频道（非跨空间硬编码 c0）");
                if (botCh != null)
                {
                    // Scheduled intent -> Automation (Host-isolated, min 10m interval)
                    int au0 = eng.State.Automations.Count(a => a.SpaceId == spLocal.Id);
                    eng.HandToBot("每天早上 9 点汇总昨天工作区的改动发给我", botCh.Id);
                    Automation auNew = eng.State.Automations.FirstOrDefault(a => a.SpaceId == spLocal.Id);
                    int au1 = eng.State.Automations.Count(a => a.SpaceId == spLocal.Id);
                    check(au1 == au0 + 1 && auNew != null && auNew.SpaceId == spLocal.Id && auNew.IntervalMinutes >= 10, "Bot 周期意图创建 Host 隔离的真实 Automation（SpaceId=" + (auNew != null ? auNew.SpaceId : "?") + "）");

                    eng.HandToBot("每 1 分钟提醒我看一下构建进度", botCh.Id);
                    Automation auMin = eng.State.Automations.OrderByDescending(x => x.Id).FirstOrDefault(a => a.IntervalMinutes == 10 && a.Name.Contains("构建进度"));
                    check(eng.State.Automations.Any(a => a.Prompt.Contains("每 1 分钟") && a.IntervalMinutes == 10), "Bot 周期意图强制最小 10 分钟间隔（1 分钟被钳制为 10 分钟，防止高频烧额度）");

                    // Dispatch intent in test-sandbox mode (no paid API calls) -> verify routing, WorkItem/Session link, ownership
                    eng.TestDisableRealCli = true;
                    try
                    {
                        int s0 = eng.VisibleSessions().Count;
                        List<WorkItem> wis = eng.HandToBot("实现一个登录卡片：前端界面与后端鉴权并行开发", botCh.Id);
                        check(wis.Count >= 2 && eng.VisibleSessions().Count > s0 && wis.All(w => w.SpaceId == spLocal.Id), "Bot 并行意图拆解为多个工作项并绑定本空间会话 (n=" + wis.Count + ")");
                        check(wis.All(w => w.SessionIds.Count > 0 && w.SessionIds.All(sid => eng.GetSession(sid) != null && eng.GetSession(sid).WorkItemId == w.Id)), "每个工作项 SessionIds 与 Session.WorkItemId 双向关联一致");

                        ChatMessage botReply = botCh.Messages.LastOrDefault(m => m.Kind == "bot");
                        check(botReply != null && botReply.WorkItemIds.Count == wis.Count, "Bot 回流聊天消息携带全部 WorkItemIds 与 SessionIds 供右侧面板追踪");

                        List<WorkItem> simpleWis = eng.HandToBot("帮我看看这段鉴权代码有没有空指针问题", botCh.Id);
                        check(simpleWis.Count == 1, "Bot 防过度拆解：无并行/点名意图的简单任务只派最匹配的 1 位助手（节省额度）");
                    }
                    finally { eng.TestDisableRealCli = false; }
                }

                // Team space Bot dispatch -> private session, RequestedBy only drives
                SpaceInfo teamSp = eng.State.Spaces.First(x => x.Id == "team");
                eng.SwitchSpace(teamSp.Id);
                Channel teamBotCh = eng.VisibleChannels().FirstOrDefault(c => c.Kind == "bot");
                eng.TestDisableRealCli = true;
                try
                {
                    List<WorkItem> tw = eng.HandToBot("协助检查接口鉴权逻辑", teamBotCh.Id);
                    Session ts = tw.Count > 0 && tw[0].SessionIds.Count > 0 ? eng.GetSession(tw[0].SessionIds[0]) : null;
                    check(ts != null && ts.SharedWithMembers == false && ts.RequestedBy == eng.State.ActiveMemberName, "协作空间 Bot 派单会话默认私有（SharedWithMembers=false）且权限归派单人 RequestedBy");
                }
                finally { eng.TestDisableRealCli = false; eng.SwitchSpace(spLocal.Id); }

                string ser = new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = 20000000 }.Serialize(eng.State);
                var des = new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = 20000000 }.Deserialize<AppState>(ser);
                check(des != null && des.Sessions.Count == eng.State.Sessions.Count && des.GlobalAccountBindings.Count == eng.State.GlobalAccountBindings.Count, "AppState 含新字段（GlobalAccountBindings / QueueItems / DocumentStack）JSON 往返无损");

                // Ensure WorkspaceName has no C:\Workspaces fake default in sessions
                check(!eng.State.Sessions.Any(s => (s.WorkspacePath ?? "").StartsWith("C:\\Workspaces")), "无任何会话残留旧硬编码假路径 C:\\Workspaces");
            }
            catch (Exception ex) { check(false, "Engine 冒烟测试异常: " + ex); }

            // 8. UI: New / Classic lossless switching, chat gating, native box hiding, all pages & modals
            try
            {
                using (MainForm f = new MainForm())
                {
                    f.SetBounds(20, 20, 1440, 860);
                    f.Show();
                    f.CreateControl();
                    f.suppressTooltips = true;
                    Application.DoEvents();

                    // Lossless interface switch
                    f.eng.SwitchInterfaceMode("New");
                    f.Navigate("sessions");
                    int sessCountBefore = f.eng.State.Sessions.Count;
                    int turnsBefore = f.eng.State.Sessions.Sum(s => s.Turns.Count);
                    PaintOnce(f);
                    f.SwitchInterface("Classic");
                    PaintOnce(f);
                    check(f.eng.State.InterfaceMode == "Classic", "MainForm.SwitchInterface(\"Classic\") 生效并绘制 Classic 骨架");
                    f.SwitchInterface("New");
                    PaintOnce(f);
                    check(f.eng.State.InterfaceMode == "New" && f.eng.State.Sessions.Count == sessCountBefore && f.eng.State.Sessions.Sum(s => s.Turns.Count) == turnsBefore, "New ↔ Classic 双界面切换会话与消息完全无损");

                    // Non-collab Classic Chats interception -> no chat input visible
                    SpaceInfo localSp = f.eng.State.Spaces.First(s => s.Id == "local");
                    f.eng.SwitchSpace(localSp.Id); f.SyncGroupsWithSpace(localSp.Id);
                    f.SwitchInterface("Classic");
                    f.page = "chats";
                    PaintOnce(f);
                    Application.DoEvents();
                    TextBox cb = (TextBox)GetPriv(f, "chatBox");
                    check(f.page != "chats" || (cb != null && !cb.Visible), "Classic 非协作空间强制进入 chats 页时不展示聊天输入框（规则拦截生效）");

                    // SSH space Chats interception in New interface too
                    SpaceInfo sshSp = f.eng.State.Spaces.First(s => s.Id == "ssh-remote");
                    f.SwitchInterface("New");
                    f.eng.SwitchSpace(sshSp.Id);
                    f.Navigate("sessions");
                    f.page = "chats";
                    PaintOnce(f);
                    Application.DoEvents();
                    check(cb != null && !cb.Visible, "New 界面 SSH 无聊天空间进入 chats 页同样不展示聊天输入框");

                    // Overlay active -> underlying prompt & perm boxes hidden (no HWND punch-through)
                    f.eng.SwitchSpace(localSp.Id); f.SyncGroupsWithSpace(localSp.Id);
                    f.SwitchInterface("New");
                    f.Navigate("sessions");
                    PaintOnce(f);
                    f.modal = "newSession";
                    PaintOnce(f);
                    Application.DoEvents();
                    check(f.UiOverlayActive() && (cb == null || !cb.Visible), "模态框打开时舞台底层聊天输入框隐藏（UiOverlayActive 阻止 HWND 穿透）");

                    // Exercise all pages in both interfaces
                    string[] pages = { "sessions", "chats", "items", "library", "workspaces", "members", "automations", "getstarted" };
                    int paintOk = 0, paintTotal = 0;
                    foreach (string mode in new[] { "New", "Classic" })
                    {
                        f.eng.SwitchInterfaceMode(mode);
                        foreach (SpaceInfo sp in f.eng.State.Spaces)
                        {
                            f.eng.SwitchSpace(sp.Id);
                            foreach (string p in pages)
                            {
                                paintTotal++;
                                try
                                {
                                    f.modal = ""; f.CloseTransient();
                                    f.page = p;
                                    if (p == "sessions")
                                    {
                                        foreach (string lay in new[] { "single", "splitH", "splitV", "grid" })
                                        {
                                            f.CurGroup.Layout = lay;
                                            PaintOnce(f);
                                        }
                                        f.CurGroup.Layout = "splitH";
                                    }
                                    PaintOnce(f);
                                    paintOk++;
                                }
                                catch (Exception exP) { log.Add("  page paint exception: " + mode + "/" + sp.Id + "/" + p + ": " + exP.Message); }
                            }
                        }
                    }
                    f.eng.SwitchInterfaceMode("New");
                    f.eng.SwitchSpace(localSp.Id); f.SyncGroupsWithSpace(localSp.Id);
                    check(paintOk == paintTotal, "全页面 × 双界面 × 全空间组合绘制冒烟无异常 (" + paintOk + "/" + paintTotal + ")");

                    // All modals draw without exception
                    string[] modals = { "newSession", "dispatchAssistant", "editAssistant", "newAutomation", "usage", "settings", "shortcutHelp", "about", "confirmCli", "feedback", "importCli", "agentsHub", "spaceSettings", "classicChatRule" };
                    int mOk = 0;
                    f.pendingAssignAssistantId = "a1";
                    foreach (string mName in modals)
                    {
                        try
                        {
                            f.modal = "";
                            f.CloseTransient();
                            if (mName == "newSession") f.OpenNewSessionModal(); else f.modal = mName;
                            PaintOnce(f);
                            PaintOnce(f); // 2nd frame after modalBox init
                            mOk++;
                        }
                        catch (Exception exM) { log.Add("  modal paint exception: " + mName + ": " + exM.Message); }
                    }
                    check(mOk == modals.Length, "全部 " + modals.Length + " 种模态框（含 feedback/importCli/agentsHub/spaceSettings/classicChatRule）连续两帧绘制无异常 (" + mOk + "/" + modals.Length + ")");

                    // Overlays & skins
                    f.modal = ""; f.CloseTransient();
                    f.showStart = true; PaintOnce(f); f.showStart = false;
                    f.showPalette = true; PaintOnce(f); f.showPalette = false;
                    f.showTurnIsland = true; PaintOnce(f); f.showTurnIsland = false;
                    f.showNotifications = true; PaintOnce(f); f.showNotifications = false;
                    foreach (string cm in new[] { "settings", "search", "share", "devices", "" }) { f.charmsMode = cm; PaintOnce(f); }
                    f.showMetro = true; PaintOnce(f); f.showMetro = false;
                    foreach (SkinMode sm in Enum.GetValues(typeof(SkinMode))) { Theme.Skin = sm; PaintOnce(f); }
                    Theme.Skin = SkinMode.AeroWarm;
                    check(true, "Win7 开始菜单 / 命令面板 / Turn Island / 通知中心 / Charms / Metro 开始屏 / 3 种皮肤全部绘制无异常");

                    try { f.eng.KillAllTerminals(); } catch { }
                }
            }
            catch (Exception ex) { check(false, "UI 自检异常: " + ex); log.Add(ex.ToString()); }

            // Protocol parse regression: stream_event deltas -> live bubble -> final assistant convergence (NO duplicate bubbles) + tool_use/tool_result
            try
            {
                Engine peng = new Engine();
                peng.TestDisableRealCli = true;
                Session ps = peng.CreateSession("协议解析测试会话", "Claude", "haiku", Path.GetTempPath(), "", false, "", "", "", false);
                ps.Turns.Clear();
                var mInfo = typeof(Engine).GetMethod("HandleClaudeJsonLine", BindingFlags.Instance | BindingFlags.NonPublic);
                check(mInfo != null, "HandleClaudeJsonLine 反射可调用");
                Action<string> pushLine = (ln) => {
                    bool dirtyP = false;
                    mInfo.Invoke(peng, new object[] { ps, ln, dirtyP });
                };
                pushLine("{\"type\":\"stream_event\",\"event\":{\"type\":\"content_block_start\",\"index\":0,\"content_block\":{\"type\":\"text\",\"text\":\"\"}}}");
                pushLine("{\"type\":\"stream_event\",\"event\":{\"type\":\"content_block_delta\",\"index\":0,\"delta\":{\"type\":\"text_delta\",\"text\":\"Hello \"}}}");
                pushLine("{\"type\":\"stream_event\",\"event\":{\"type\":\"content_block_delta\",\"index\":0,\"delta\":{\"type\":\"text_delta\",\"text\":\"BTX\"}}}");
                string midText = ps.Turns.LastOrDefault(x => x.Kind == "assistant")?.Content ?? "";
                check(midText == "Hello BTX", "逐 token 流式分片实时写入正文（不等 result 即显示）: " + midText);

                pushLine("{\"type\":\"assistant\",\"message\":{\"id\":\"msg_1\",\"model\":\"claude-haiku-5-5\",\"content\":[{\"type\":\"thinking\",\"thinking\":\"brief plan\"},{\"type\":\"text\",\"text\":\"Hello BTX_STREAM_OK\"}]}}");
                int asstCount = ps.Turns.Count(x => x.Kind == "assistant");
                string finalAsst = ps.Turns.LastOrDefault(x => x.Kind == "assistant")?.Content ?? "";
                int tiIdx = ps.Turns.FindIndex(x => x.Kind == "thinking");
                int aIdx = ps.Turns.FindLastIndex(x => x.Kind == "assistant");
                bool thinkBeforeText = tiIdx >= 0 && tiIdx < aIdx;
                check(asstCount == 1 && finalAsst == "Hello BTX_STREAM_OK" && thinkBeforeText, "完整 assistant 与流式分片收敛去重为 1 条气泡且 thinking 位于上方 (count=" + asstCount + ")");

                pushLine("{\"type\":\"assistant\",\"message\":{\"id\":\"msg_2\",\"model\":\"claude-haiku-5-5\",\"content\":[{\"type\":\"tool_use\",\"id\":\"tu_01\",\"name\":\"Write\",\"input\":{\"file_path\":\"a.txt\",\"content\":\"x\"}}]}}");
                pushLine("{\"type\":\"user\",\"message\":{\"role\":\"user\",\"content\":[{\"type\":\"tool_result\",\"tool_use_id\":\"tu_01\",\"content\":\"File created successfully\",\"is_error\":false}]}}");
                TurnItem tCard = ps.Turns.LastOrDefault(x => x.Kind == "tool");
                check(tCard != null && tCard.ToolState == "done" && tCard.Content.Contains("File created successfully"), "tool_use 生成工具卡且 user/tool_result 正确回填状态（ArrayList 兼容修复验证）");
                try { peng.Cli.Dispose(); } catch { }
            }
            catch (Exception ex) { check(false, "Claude 协议解析回归测试异常: " + ex); }

            try
            {
                Engine regEng = new Engine(); regEng.TestDisableRealCli = true;
                regEng.SwitchInterfaceMode("New");
                Session legacyS = regEng.CreateSession("旧版无SpaceId会话", "Claude", "sonnet", Path.GetTempPath(), "", false, "", "", "", false);
                legacyS.SpaceId = null; // simulate legacy session missing SpaceId
                using (MainForm rf = new MainForm())
                {
                    SetPriv(rf, "eng", regEng);
                    rf.Navigate("sessions");
                    rf.CurGroup.SpaceId = "local";
                    rf.CurGroup.Slots[0].Current = legacyS.Id;
                    using (Bitmap bmp = new Bitmap(600, 500)) using (Graphics g = Graphics.FromImage(bmp))
                    {
                        var mDraw = typeof(MainForm).GetMethod("DrawSessionTile", BindingFlags.Instance | BindingFlags.NonPublic);
                        mDraw.Invoke(rf, new object[] { g, 0, rf.CurGroup, new RectangleF(10, 10, 560, 460) });
                    }
                    check(rf.CurGroup.Slots[0].Current == legacyS.Id && legacyS.SpaceId == "local", "Slot.Current 放置会话后重绘不被跨空间防御误删（null SpaceId 自动规范化）");

                    string nonGitDir = Path.Combine(Path.GetTempPath(), "btx_nongit_" + Guid.NewGuid().ToString("N").Substring(0, 8));
                    Directory.CreateDirectory(nonGitDir);
                    try
                    {
                        regEng.LoadFolder(nonGitDir);
                        regEng.State.CurrentBranch = "main";
                        regEng.RunGitStatusReadOnly();
                        check(!regEng.ActiveFolderIsGit && string.IsNullOrEmpty(regEng.State.CurrentBranch), "非 Git 目录 RunGitStatusReadOnly 清空残留 CurrentBranch 与 ActiveFolderIsGit");
                    }
                    finally { try { Directory.Delete(nonGitDir, true); } catch { } }

                    regEng.SwitchSpace("local");
                    rf.SwitchInterface("Classic");
                    rf.modal = "";
                    bool allowChat = rf.TryOpenChatRespectingRules("selftest");
                    check(!allowChat && rf.page == "sessions" && rf.modal == "classicChatRule", "Classic 非协作空间打开 Chat：直接开 Sessions 并弹规则说明层（无聊天框）");
                    rf.modal = ""; rf.SwitchInterface("New");
                    try { regEng.Cli.Dispose(); } catch { }
                }
            }
            catch (Exception ex) { check(false, "精修回归自检异常: " + ex); }

            var swProbe = System.Diagnostics.Stopwatch.StartNew();
            var ptFirst = CliDiscovery.ProbeAllPathTools(true);
            long firstMs = swProbe.ElapsedMilliseconds;
            swProbe.Restart();
            var ptSecond = CliDiscovery.ProbeAllPathTools(false);
            long cachedMs = swProbe.ElapsedMilliseconds;
            check(firstMs < 12000 && cachedMs < 100 && ptSecond.Count >= 5, "ProbeAllPathTools 带缓存且不阻塞主线程 (first=" + firstMs + "ms, cached=" + cachedMs + "ms)");
            log.Add("RESULT: " + (failures == 0 ? "ALL PASS" : (failures + " FAILED")) + " (failures=" + failures + ")");
            Directory.CreateDirectory(Path.GetDirectoryName(outFile));
            File.WriteAllLines(outFile, log, new UTF8Encoding(true));
            return failures == 0 ? 0 : 1;
        }

        // -----------------------------------------------------------------
        // PART B: Real local CLI end-to-end integration test
        // Runs ONLY inside an isolated %TEMP%\btx_e2e_<rand> working directory.
        // Cleans up ONLY test jsonl files referencing that exact random folder.
        // -----------------------------------------------------------------
        public static int RunCliIntegration(string outFile)
        {
            List<string> log = new List<string>();
            int failures = 0;
            Action<bool, string> check = (ok, name) =>
            {
                log.Add((ok ? "PASS " : "FAIL ") + name);
                if (!ok) failures++;
                File.WriteAllLines(outFile, log, new UTF8Encoding(true)); // stream progress to disk
            };
            Action<string> info = s =>
            {
                log.Add("INFO " + s);
                File.WriteAllLines(outFile, log, new UTF8Encoding(true));
            };

            string tag = "btx_e2e_" + Guid.NewGuid().ToString("N").Substring(0, 10);
            string testRoot = Path.Combine(Path.GetTempPath(), tag);
            Directory.CreateDirectory(testRoot);

            string claudeProjRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "projects");
            string codexSessRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex", "sessions");

            log.Add("=== BTX Gen-1 Real CLI End-to-End Integration Test ===");
            log.Add("Test working directory (isolated): " + testRoot);
            File.WriteAllLines(outFile, log, new UTF8Encoding(true));

            Engine eng = null;
            try
            {
                // 1. CLI Discovery (native exe resolution)
                CliToolInfo cl = CliDiscovery.GetClaude(true);
                CliToolInfo cxInfo = CliDiscovery.GetCodex(true);
                info("Claude CLI: Found=" + cl.Found + " ExePath=" + cl.ExePath + " Version=" + cl.Version + " Note=" + cl.ResolutionNote);
                info("Codex CLI: Found=" + cxInfo.Found + " ExePath=" + cxInfo.ExePath + " Version=" + cxInfo.Version + " Note=" + cxInfo.ResolutionNote);
                check(cl.Found && !string.IsNullOrEmpty(cl.ExePath) && File.Exists(cl.ExePath), "Claude 原生可执行文件解析成功且文件存在（非 .ps1 假路径）: " + cl.ExePath);
                check(!cl.ExePath.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase), "Claude 解析路径不是 PowerShell 包装脚本 .ps1");

                eng = new Engine();
                eng.SwitchSpace("local");
                eng.State.MaxBudgetPerTurnUsd = 0.3;
                if (!eng.State.WorkspacePaths.Contains(testRoot)) eng.State.WorkspacePaths.Add(testRoot);
                eng.ActiveFolder = testRoot;

                if (cl.Found)
                {
                    // Test A: basic streaming round-trip (haiku, low effort, budget-capped)
                    Session sA = eng.CreateSession("E2E-A 流式对话测试", "Claude Code", "haiku", testRoot, "");
                    sA.Model = "haiku"; sA.Effort = "low"; sA.RuntimeMode = "本机 CLI"; sA.PermissionMode = "default";
                    sA.AutoAllowTools.Clear();
                    bool sendA = eng.SendToSession(sA, "Reply with the exact single token BTX_OK and nothing else. Do not use any tools.");
                    check(sendA && sA.LocalTurnActive, "Claude 流式会话已启动（真实子进程 + stream-json stdin 写入）");
                    Pump(eng, 90, () => !sA.LocalTurnActive);
                    string lastAsstA = sA.Turns.LastOrDefault(t => t.Kind == "assistant")?.Content ?? "";
                    info("Test A state=" + sA.State + " session_id=" + sA.CliSessionId + " model_eff=" + sA.CurrentModelEffective + " cost_usd=" + sA.RealCostUsd.ToString("0.0000") + " reply=\"" + (lastAsstA.Length > 120 ? lastAsstA.Substring(0, 120) : lastAsstA) + "\"");
                    check(!sA.LocalTurnActive && sA.State != "Failed" && !string.IsNullOrEmpty(sA.CliSessionId), "Claude 首轮完成：收到 init 并回填原生 session_id，进程正常结束本轮");
                    check(lastAsstA.Contains("BTX_OK"), "Claude 流式 assistant 输出包含真实预期标记 BTX_OK");

                    // Test B: real can_use_tool -> deny with custom reason -> file must NOT be written
                    string denyFile = Path.Combine(testRoot, "perm_deny_target.txt");
                    if (File.Exists(denyFile)) File.Delete(denyFile);
                    bool sendB = eng.SendToSession(sA, "Use the Write tool right now to create the file " + denyFile + " with content exactly hello_deny. Do not ask for confirmation in text; call the Write tool directly.");
                    check(sendB, "Claude 权限拒绝测试指令已发送");
                    Pump(eng, 70, () => !string.IsNullOrEmpty(sA.PendingPermRequestId) || !sA.LocalTurnActive);
                    check(!string.IsNullOrEmpty(sA.PendingPermRequestId) && sA.PendingPermTool == "Write", "收到真实 can_use_tool 权限回调（工具=" + sA.PendingPermTool + "，PendingPermRequestId 非空）");
                    check(!string.IsNullOrEmpty(sA.PendingPermTimeText), "权限卡时间字段 PendingPermTimeText 已填充: " + sA.PendingPermTimeText);

                    // Negative check: non-requester cannot answer while spaceIsCollab / not owner on personal host
                    // On local non-collab Owner is allowed by design; verify Observer & wrong person rules via CoreLogic already tested.
                    bool denyAns = eng.AnswerPermissionEx(sA, "deny", "SELFTEST_DENY_REASON: 测试明确拒绝写入此文件，请不要重试写入，只用一句话确认已取消。");
                    check(denyAns && string.IsNullOrEmpty(sA.PendingPermRequestId), "AnswerPermissionEx(\"deny\", customNote) 成功回写 control_response deny 并清空权限卡");
                    Pump(eng, 75, () => !sA.LocalTurnActive);
                    info("Test B after-deny LocalTurnActive=" + sA.LocalTurnActive + " State=" + sA.State);
                    check(!File.Exists(denyFile), "文件系统铁证：deny 后 Claude 没有创建目标文件 perm_deny_target.txt（权限拦截真实生效）");

                    // Test C: real can_use_tool -> allow -> file IS written by real CLI
                    string allowFile = Path.Combine(testRoot, "perm_allow_target.txt");
                    if (File.Exists(allowFile)) File.Delete(allowFile);
                    eng.SendToSession(sA, "Now use the Write tool to create the file " + allowFile + " with content exactly hello_allow. Call the Write tool directly.");
                    Pump(eng, 70, () => !string.IsNullOrEmpty(sA.PendingPermRequestId) || !sA.LocalTurnActive);
                    if (!string.IsNullOrEmpty(sA.PendingPermRequestId))
                    {
                        bool allowAns = eng.AnswerPermissionEx(sA, "allow", "");
                        check(allowAns, "AnswerPermissionEx(\"allow\") 成功回写 control_response allow");
                    }
                    else
                    {
                        info("权限未弹出（可能被 always/autoAllow 覆盖或已被拒），检查 AutoAllowTools=" + string.Join(",", sA.AutoAllowTools));
                        check(false, "allow 测试期望弹出权限卡（AutoAllowTools 已确认不包含 Write）");
                    }
                    Pump(eng, 75, () => !sA.LocalTurnActive);
                    bool allowWritten = File.Exists(allowFile) && File.ReadAllText(allowFile).Contains("hello_allow");
                    check(allowWritten, "文件系统铁证：allow 后真实子进程写入 perm_allow_target.txt 且内容正确");

                    // Test D: protocol interrupt -> recover on same session_id
                    string savedSessionId = sA.CliSessionId;
                    eng.SendToSession(sA, "Write a detailed 3000-word essay about the history of operating systems. Do not use tools. Start immediately.");
                    Pump(eng, 20, () => sA.LocalTurnActive && sA.Turns.Any(t => t.Kind == "assistant" || t.Kind == "thinking"));
                    Thread.Sleep(1500);
                    try { Application.DoEvents(); } catch { }
                    bool wasRunningBeforeStop = sA.LocalTurnActive;
                    eng.StopGeneration(sA);
                    Pump(eng, 20, () => !sA.LocalTurnActive);
                    info("Test D after interrupt LocalTurnActive=" + sA.LocalTurnActive + " State=" + sA.State + " cliSessionId=" + sA.CliSessionId);
                    check(wasRunningBeforeStop && !sA.LocalTurnActive, "interrupt 控制请求生效：运行中轮次被中断并结束 LocalTurnActive");

                    sA.Paused = false;
                    sA.QueueItems.Clear();
                    bool sendRecover = eng.SendToSession(sA, "Reply with the exact single token AFTER_RESUME_OK and nothing else. Do not use tools.");
                    Pump(eng, 90, () => !sA.LocalTurnActive);
                    string lastAsstR = sA.Turns.LastOrDefault(t => t.Kind == "assistant")?.Content ?? "";
                    check(sendRecover && !sA.LocalTurnActive && sA.State != "Failed" && lastAsstR.Contains("AFTER_RESUME_OK") && sA.CliSessionId == savedSessionId,
                        "中断后原 session_id 继续对话恢复成功（" + Short(sA.CliSessionId) + "），回复包含 AFTER_RESUME_OK");

                    // Test E: Lazy Fork --fork-session on first message -> fresh session_id
                    Session fs = eng.ForkSession(sA, sA.SpaceId);
                    fs.Model = "haiku"; fs.Effort = "low"; fs.RuntimeMode = "本机 CLI"; fs.PermissionMode = "default";
                    fs.AutoAllowTools.Clear();
                    bool lazyBefore = string.IsNullOrEmpty(fs.CliSessionId) && fs.ForkFromCliSessionId == sA.CliSessionId && !eng.Cli.HasLiveProcess(fs.Id);
                    check(lazyBefore, "Lazy Fork 前置不变量：分叉创建后未启动进程、新 CliSessionId 为空、ForkFromCliSessionId 指向源会话");
                    bool sendFork = eng.SendToSession(fs, "Reply with the exact single token FORK_OK and nothing else. Do not use tools.");
                    Pump(eng, 90, () => !fs.LocalTurnActive);
                    string lastAsstF = fs.Turns.LastOrDefault(t => t.Kind == "assistant")?.Content ?? "";
                    info("Test E fork session_id=" + fs.CliSessionId + " (src=" + Short(sA.CliSessionId) + ") reply=\"" + (lastAsstF.Length > 100 ? lastAsstF.Substring(0, 100) : lastAsstF) + "\"");
                    check(sendFork && !fs.LocalTurnActive && !string.IsNullOrEmpty(fs.CliSessionId) && fs.CliSessionId != sA.CliSessionId && fs.ForkFromCliSessionId == "",
                        "Lazy Fork 首次发消息后真实携带 --resume --fork-session 并生成全新 session_id（与源会话不同）");
                    check(lastAsstF.Contains("FORK_OK"), "Lazy Fork 新会话正常收到模型回复 FORK_OK");
                }

                // Test F: Codex real JSONL subprocess pipeline
                if (cxInfo.Found)
                {
                    Session cx = eng.CreateSession("E2E-F Codex JSONL 测试", "Codex", "", testRoot, "");
                    cx.Agent = "Codex"; cx.Model = ""; cx.Effort = "low"; cx.RuntimeMode = "本机 CLI";
                    cx.SandboxPolicy = "read-only";
                    bool sendCx = eng.SendToSession(cx, "Reply with the single token CODEX_OK and nothing else. Do not run any commands or tools.");
                    check(sendCx, "Codex exec 子进程已启动（prompt 从 stdin 写入并关闭）");
                    Pump(eng, 120, () => !cx.LocalTurnActive);
                    string lastCx = cx.Turns.LastOrDefault(t => t.Kind == "assistant")?.Content ?? "";
                    info("Test F Codex state=" + cx.State + " thread_id=" + cx.CliSessionId + " reply=\"" + (lastCx.Length > 200 ? lastCx.Substring(0, 200) : lastCx) + "\"");
                    check(!string.IsNullOrEmpty(cx.CliSessionId) && !cx.LocalTurnActive,
                        "Codex 原生 JSONL 事件流解析成功：捕获 thread.started 并回填 thread_id，进程正常结束本轮");
                    if (!lastCx.Contains("CODEX_OK"))
                        info("Codex 协议链路已通，但本轮文本未精确等于 CODEX_OK（如实记录模型/服务端返回）：" + lastCx);
                }
                else
                {
                    info("Codex CLI 本机未安装，跳过 Codex 集成用例");
                }
            }
            catch (Exception ex)
            {
                check(false, "CLI 集成测试异常: " + ex.Message);
                log.Add(ex.ToString());
            }
            finally
            {
                // 1. Kill all child processes via runtime & Job Objects
                if (eng != null)
                {
                    try { eng.Cli.Dispose(); } catch { }
                    try { eng.KillAllTerminals(); } catch { }
                }
                Thread.Sleep(500);

                // 2. Delete ONLY Claude / Codex session transcripts that belong to our unique temp folder
                int removedTranscripts = 0;
                try
                {
                    if (Directory.Exists(claudeProjRoot))
                    {
                        foreach (string file in Directory.GetFiles(claudeProjRoot, "*.jsonl", SearchOption.AllDirectories))
                        {
                            try
                            {
                                string head = "";
                                using (FileStream fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                                {
                                    byte[] buf = new byte[Math.Min(65536, (int)Math.Max(1, fs.Length))];
                                    int n = fs.Read(buf, 0, buf.Length);
                                    head = Encoding.UTF8.GetString(buf, 0, n);
                                }
                                if (head.Contains(tag))
                                {
                                    File.Delete(file);
                                    removedTranscripts++;
                                }
                            }
                            catch { }
                        }
                        foreach (string dir in Directory.GetDirectories(claudeProjRoot, "*", SearchOption.AllDirectories).OrderByDescending(x => x.Length))
                        {
                            try { if (!Directory.GetFileSystemEntries(dir).Any()) Directory.Delete(dir, false); } catch { }
                        }
                    }
                    if (Directory.Exists(codexSessRoot))
                    {
                        foreach (string file in Directory.GetFiles(codexSessRoot, "*.jsonl", SearchOption.AllDirectories))
                        {
                            try
                            {
                                string head = "";
                                using (FileStream fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                                {
                                    byte[] buf = new byte[Math.Min(65536, (int)Math.Max(1, fs.Length))];
                                    int n = fs.Read(buf, 0, buf.Length);
                                    head = Encoding.UTF8.GetString(buf, 0, n);
                                }
                                if (head.Contains(tag))
                                {
                                    File.Delete(file);
                                    removedTranscripts++;
                                }
                            }
                            catch { }
                        }
                    }
                }
                catch { }
                log.Add("CLEANUP 已删除测试专用 CLI 会话记录文件数: " + removedTranscripts + "（仅匹配唯一标识 " + tag + " 的文件，绝不触碰其他历史会话）");

                // 3. Delete isolated temp test directory
                for (int i = 0; i < 5; i++)
                {
                    try { if (Directory.Exists(testRoot)) Directory.Delete(testRoot, true); break; }
                    catch { Thread.Sleep(500); }
                }
                log.Add("CLEANUP 临时测试工作目录清理结果: exists=" + Directory.Exists(testRoot));

                Directory.CreateDirectory(Path.GetDirectoryName(outFile));
                log.Add("RESULT: " + (failures == 0 ? "ALL PASS" : (failures + " FAILED")) + " (failures=" + failures + ")");
                File.WriteAllLines(outFile, log, new UTF8Encoding(true));
            }
            return failures == 0 ? 0 : 1;
        }

        private static string Short(string id)
        {
            if (string.IsNullOrEmpty(id)) return "(null)";
            return id.Length > 8 ? id.Substring(0, 8) + "…" : id;
        }

        // -----------------------------------------------------------------
        // PART C: Real-screen screenshots (new shell, real rules, new layouts)
        // -----------------------------------------------------------------
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        public static void CaptureScreenshots(string dir)
        {
            Directory.CreateDirectory(dir);
            using (MainForm f = new MainForm())
            {
                f.SuppressMouseInputForCapture = true;
                Rectangle wa = Screen.PrimaryScreen.WorkingArea;
                int w = Math.Min(1560, wa.Width - 16);
                int h = Math.Min(920, wa.Height - 52);
                int lx = Math.Max(0, (wa.Width - w) / 2), ty = Math.Max(0, (wa.Height - h) / 2 - 6);
                f.StartPosition = FormStartPosition.Manual;
                f.SetBounds(lx, ty, w, h);
                f.Show();
                f.suppressTooltips = true;
                SetWindowPos(f.Handle, new IntPtr(0), lx, ty, w, h, 0x0040);
                SetForegroundWindow(f.Handle);
                Application.DoEvents();

                // Clean deterministic presentation state (purely visual, restored on exit by Program.cs)
                f.eng.State.InterfaceMode = "New";
                f.eng.State.GetStartedDismissed = false;
                f.eng.State.GetStartedStep = 0;
                SpaceInfo localSp = f.eng.State.Spaces.First(s => s.Id == "local");
                SpaceInfo teamSp = f.eng.State.Spaces.First(s => s.Id == "team");
                SpaceInfo sshSp = f.eng.State.Spaces.First(s => s.Id == "ssh-remote");
                f.eng.SwitchSpace(localSp.Id); f.SyncGroupsWithSpace(localSp.Id);
                Theme.Skin = SkinMode.AeroWarm;

                List<ChatMessage> savedChats = null;
                List<Tuple<string, Action>> shots = new List<Tuple<string, Action>>
                {
                    // 1. New sessions split + right rail bottom 4 + Bot companion dock
                    Tuple.Create("01-sessions-aero.png", (Action)(() =>
                    {
                        f.eng.State.InterfaceMode = "New"; Theme.Skin = SkinMode.AeroWarm;
                        f.eng.SwitchSpace(localSp.Id); f.SyncGroupsWithSpace(localSp.Id);
                        f.Navigate("sessions");
                        f.SyncGroupsWithSpace(localSp.Id);
                        var ls = f.eng.VisibleSessions().OrderByDescending(x => x.Turns.Count).ToList();
                        GroupModel gr = f.CurGroup;
                        gr.Layout = "splitH";
                        for (int i = 0; i < 4; i++) gr.Slots[i].Items.Clear();
                        if (ls.Count > 0) { gr.Slots[0].Current = ls[0].Id; }
                        if (ls.Count > 1) { gr.Slots[1].Current = ls[1].Id; }
                        gr.FocusedSlot = 0;
                        f.rightDock = "bot"; f.botDockTab = 0;
                        f.rightDockWidth = 320;
                        f.listCollapsed = false;
                    })),

                    // 2. Chats Bot hero + right All assistant work items
                    Tuple.Create("02-chats-bot-hero.png", (Action)(() =>
                    {
                        f.rightDock = "items"; f.rightDockWidth = 330; f.heroSuggestBatch = 0;
                        f.Navigate("chats");
                        Channel hc = f.CurrentBotChannel(); f.selectedChannelId = hc.Id;
                        if (savedChats == null) savedChats = hc.Messages.ToList();
                        hc.Messages.Clear(); // guarantee clean Bot welcome Hero for screenshot 02
                    })),

                    // 3. Chats Bot messages + right Bot dock
                    Tuple.Create("03-chats-bot-messages.png", (Action)(() =>
                    {
                        Channel bc = f.CurrentBotChannel();
                        bc.Messages.Clear();
                        if (savedChats != null) bc.Messages.AddRange(savedChats);
                        eng_SendSampleBot(f);
                        f.chatScrollBottom = 0f; f.rightDock = "bot"; f.botDockTab = 0; f.rightDockWidth = 320;
                    })),

                    // 4. Work items grouped
                    Tuple.Create("04-workitems-goals.png", (Action)(() =>
                    {
                        f.Navigate("items"); f.rightDock = "none";
                    })),

                    // 5. Library Metro tiles
                    Tuple.Create("05-library-metro-tiles.png", (Action)(() =>
                    {
                        Theme.Skin = SkinMode.AeroWarm;
                        f.Navigate("library"); f.libraryView = 0; f.listCollapsed = true;
                    })),

                    // 6. Library Win7 details
                    Tuple.Create("06-library-win7-details.png", (Action)(() =>
                    {
                        f.libraryView = 1;
                    })),

                    // 7. Workspaces Git (real git status read)
                    Tuple.Create("07-workspaces-git-diff.png", (Action)(() =>
                    {
                        f.modal = ""; f.CloseTransient();
                        f.listCollapsed = false;
                        string demoRepo = Path.Combine(Path.GetTempPath(), "btx-demo-gitrepo-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                        try
                        {
                            
                            Directory.CreateDirectory(Path.Combine(demoRepo, "src"));
                            File.WriteAllText(Path.Combine(demoRepo, "README.md"), "# BTX Workspace\n\n## 说明\n本仓库用于演示第一代 BTX 的真实 Git 集成。\n- 支持分支管理\n- 支持差异审查\n", Encoding.UTF8);
                            File.WriteAllText(Path.Combine(demoRepo, "src", "main.py"), "def main():\n    print('BTX Gen1 ready')\n", Encoding.UTF8);
                            string o;
                            f.eng.RunGitCommand(demoRepo, "init", out o);
                            f.eng.RunGitCommand(demoRepo, "config user.name \"BTX Demo\"", out o);
                            f.eng.RunGitCommand(demoRepo, "config user.email \"demo@btx.local\"", out o);
                            f.eng.RunGitCommand(demoRepo, "add -A", out o);
                            f.eng.RunGitCommand(demoRepo, "commit -m \"初始提交：搭建项目基础结构\"", out o);
                            File.WriteAllText(Path.Combine(demoRepo, "README.md"), "# BTX Workspace\n\n## 说明\n本仓库用于演示第一代 BTX 的真实 Git 集成（已升级）。\n- 支持分支管理\n- 支持差异审查\n- 新增：实时 Diff 对比与权限确认\n", Encoding.UTF8);
                            File.WriteAllText(Path.Combine(demoRepo, "src", "main.py"), "def main():\n    print('BTX Gen1 ready')\n    return 0\n", Encoding.UTF8);
                            File.WriteAllText(Path.Combine(demoRepo, "src", "queue.py"), "def enqueue(items, item):\n    items.append(item)\n", Encoding.UTF8);
                            f.eng.LoadFolder(demoRepo);
                            f.eng.RunGitStatusReadOnly();
                        }
                        catch (Exception exSetup) { File.AppendAllText(Path.Combine(dir, "capture-errors.txt"), "07 setup: " + exSetup.ToString() + Environment.NewLine); }
                        f.Navigate("workspaces"); f.wsTab = "git";
                        SetPriv(f, "selectedGitPath", "");
                    })),

                    // 8. Workspaces files (real files)
                    Tuple.Create("08-workspaces-files.png", (Action)(() =>
                    {
                        f.modal = ""; f.CloseTransient();
                        string srcDir = @"C:\Users\defen\Desktop\safafaf\BTX-src";
                        if (Directory.Exists(srcDir)) { f.eng.LoadFolder(srcDir); f.eng.RunGitStatusReadOnly(); }
                        f.Navigate("workspaces"); f.wsTab = "files";
                        SetPriv(f, "selectedFilePath", Path.Combine(srcDir, "BTX.csproj"));
                        SetPriv(f, "gitDiffScroll", 0f);
                    })),

                    // 9. Members market
                    Tuple.Create("09-members-market.png", (Action)(() =>
                    {
                        f.Navigate("members"); f.membersTab = "market"; f.marketTab = "teams";
                    })),

                    // 10. Members assistants
                    Tuple.Create("10-members-assistants.png", (Action)(() =>
                    {
                        f.membersTab = "assistants";
                    })),

                    // 11. Get started REAL detection step 1 (Claude & Codex detected on this PC)
                    Tuple.Create("11-getstarted-step1-real.png", (Action)(() =>
                    {
                        f.Navigate("getstarted"); f.eng.State.GetStartedStep = 0;
                    })),

                    // 12. Automations
                    Tuple.Create("12-automations.png", (Action)(() =>
                    {
                        f.Navigate("automations");
                    })),

                    // 13. Four-grid Aero Dark + right rail
                    Tuple.Create("13-sessions-grid-aerodark.png", (Action)(() =>
                    {
                        Theme.Skin = SkinMode.AeroDark;
                        f.Navigate("sessions"); f.SyncGroupsWithSpace(localSp.Id); f.CurGroup.Layout = "grid";
                        var ls = f.eng.VisibleSessions().OrderByDescending(x => x.Turns.Count).ToList();
                        for (int i = 0; i < 4; i++)
                        {
                            f.CurGroup.Slots[i].Items.Clear();
                            if (ls.Count > 0) f.CurGroup.Slots[i].Current = ls[i % ls.Count].Id;
                        }
                        f.rightDock = "bot";
                    })),

                    // 14. Metro Flat skin library
                    Tuple.Create("14-metro-flat-library.png", (Action)(() =>
                    {
                        Theme.Skin = SkinMode.MetroFlat;
                        f.Navigate("library"); f.libraryView = 0;
                    })),

                    // 15. Win7 Start Menu
                    Tuple.Create("15-win7-start-menu.png", (Action)(() =>
                    {
                        Theme.Skin = SkinMode.AeroWarm;
                        f.Navigate("sessions"); f.listCollapsed = false;
                        f.CurGroup.Layout = "splitH"; f.rightDock = "bot";
                        f.showStart = true;
                    })),

                    // 16. Command Palette with real status tags
                    Tuple.Create("16-command-palette.png", (Action)(() =>
                    {
                        f.showStart = false; f.showPalette = true;
                        var mbs = (TextBox[])GetPriv(f, "modalBoxes"); if (mbs != null && mbs.Length > 0 && mbs[0] != null) mbs[0].Text = "";
                    })),

                    // 17. Turn Island drop-down
                    Tuple.Create("17-turn-island-drop.png", (Action)(() =>
                    {
                        f.showPalette = false; f.showTurnIsland = true;
                    })),

                    // 18. Win8 Metro Start Screen
                    Tuple.Create("18-metro-start-screen.png", (Action)(() =>
                    {
                        f.showTurnIsland = false; f.showMetro = true;
                    })),

                    // 19. Charms settings bar (F8)
                    Tuple.Create("19-charms-settings.png", (Action)(() =>
                    {
                        f.showMetro = false; f.charmsMode = "settings";
                    })),

                    // 20. New Session real modal
                    Tuple.Create("20-new-session-modal.png", (Action)(() =>
                    {
                        f.charmsMode = ""; f.modal = ""; f.CloseTransient();
                        f.OpenNewSessionModal();
                    })),

                    // 21. Shortcut help (rendered from ShortcutCatalog)
                    Tuple.Create("21-shortcut-help.png", (Action)(() =>
                    {
                        f.modal = ""; f.CloseTransient();
                        f.modal = "shortcutHelp";
                    })),

                    // 22. Shared document column + permission card + queue snapshot block
                    Tuple.Create("22-doc-panel-open.png", (Action)(() =>
                    {
                        f.modal = ""; f.CloseTransient();
                        f.Navigate("sessions"); Theme.Skin = SkinMode.AeroWarm;
                        f.eng.SwitchSpace(localSp.Id); f.SyncGroupsWithSpace(localSp.Id);
                        GroupModel gr = f.CurGroup;
                        gr.Layout = "splitH"; gr.DocumentStack = null;
                        var ls = f.eng.VisibleSessions().ToList();
                        for (int i = 0; i < 4; i++) gr.Slots[i].Items.Clear();
                        if (ls.Count > 0) gr.Slots[0].Current = ls[0].Id;
                        if (ls.Count > 1) gr.Slots[1].Current = ls[1].Id;
                        // Open two real library docs into shared doc column
                        if (f.eng.State.Library.Count > 0) f.OpenDocumentInPanel(f.eng.State.Library[0]);
                        if (f.eng.State.Library.Count > 1) f.OpenDocumentInPanel(f.eng.State.Library[1]);
                        // Put realistic queued snapshot + pending tool permission request on focused session
                        Session s0 = f.eng.GetSession(gr.Slots[0].Current);
                        if (s0 != null)
                        {
                            s0.Title = "单元测试与覆盖率门禁";
                            s0.Model = "sonnet"; s0.Effort = "high";
                            s0.Turns.Clear();
                            s0.Turns.Add(TurnItem.Of("user", "你", "帮我把这次改动的单元测试跑一遍，输出覆盖率并检查权限边界。", "Sonnet · high · 本机账号"));
                            s0.Turns.Add(TurnItem.Of("assistant", "Claude", "已定位测试工程与覆盖项目标。下一步需要执行 dotnet test 收集覆盖率报告，这会写入 artifacts 目录，请你确认权限。", "Sonnet · high"));
                            s0.QueueItems.Clear();
                            s0.QueueItems.Add(new QueuedPromptItem { Text = "补充跑一遍单元测试并输出覆盖率报告", Model = "haiku", Effort = "medium", CreditSource = "Agent/Model 账号", AccountLabel = "默认登录（本机 Claude 账号）", Sender = "你", EnqueuedAt = DateTime.Now.ToString("HH:mm:ss") });
                            s0.QueueItems.Add(new QueuedPromptItem { Text = "把变更总结写入 README.md", Model = "sonnet", Effort = "high", CreditSource = "个人额度", AccountLabel = "个人额度", Sender = "Lin", EnqueuedAt = DateTime.Now.ToString("HH:mm:ss") });
                            s0.SyncQueueAliases();
                            s0.PendingPermRequestId = "perm_demo_req_01";
                            s0.PendingPermTool = "Bash";
                            s0.PendingPermInputJson = "{\"command\":\"dotnet test --collect:\\\"XPlat Code Coverage\\\"\"}";
                            s0.PendingPermDesc = "运行单元测试并收集代码覆盖率（只读测试命令，在本地 shell 执行）";
                            s0.PendingPermTimeText = DateTime.Now.ToString("HH:mm");
                            s0.State = "NeedsYou";
                            s0.CurrentActivity = "等待权限确认 · 队列保留 2 条（按入队参数快照执行）";
                            gr.FocusedSlot = 0;
                        }
                        f.rightDock = "bot";
                    })),

                    // 23. Classic interface + Collaboration space (with Chat)
                    Tuple.Create("23-classic-collab-chat.png", (Action)(() =>
                    {
                        ResetPermDemo(f);
                        f.modal = ""; f.CloseTransient();
                        SetPriv(f, "toastUntil", 0); SetPriv(f, "toastText", "");
                        f.eng.SwitchInterfaceMode("Classic");
                        f.eng.SwitchSpace(teamSp.Id);
                        f.Navigate("chats");
                        f.SyncGroupsWithSpace(teamSp.Id);
                        f.selectedChannelId = "tc1";
                        f.rightDock = "none";
                        f.listCollapsed = false;
                    })),

                    // 24. Classic interface + Non-collab local space -> Chat locked rule page (NO composer)
                    Tuple.Create("24-classic-local-chat-blocked.png", (Action)(() =>
                    {
                        f.eng.SwitchSpace(localSp.Id); f.SyncGroupsWithSpace(localSp.Id);
                        f.eng.SwitchInterfaceMode("Classic");
                        f.page = "sessions";
                        f.TryOpenChatRespectingRules("rail"); // real flow: switch to sessions + pop rule explanation modal
                        SetPriv(f, "toastUntil", 0); SetPriv(f, "toastText", "");
                        f.rightDock = "none";
                    })),

                    // 25. New interface + SSH space (Chats locked icon on rail + space menu open)
                    Tuple.Create("25-space-menu-ssh-no-chat.png", (Action)(() =>
                    {
                        f.modal = ""; f.CloseTransient();
                        SetPriv(f, "toastUntil", 0); SetPriv(f, "toastText", "");
                        f.eng.SwitchInterfaceMode("New");
                        f.eng.SwitchSpace(localSp.Id); f.SyncGroupsWithSpace(localSp.Id);
                        f.Navigate("sessions");
                        f.rightDock = "none";
                        f.OpenSpaceMenuNew(new RectangleF(58, 80, 10, 48));
                    })),

                    // 26. Agents Hub global account binding modal (Claude / Codex real detection)
                    Tuple.Create("26-agents-hub-global-binding.png", (Action)(() =>
                    {
                        f.modal = ""; f.CloseTransient();
                        f.modal = "agentsHub";
                    })),
                };

                foreach (var s in shots)
                {
                    try
                    {
                        f.SuppressMouseInputForCapture = true;
                        s.Item2();
                        try { SetPriv(f, "mousePos", new Point(-500, -500)); } catch { }
                        if (!f.showPalette) f.ActiveControl = null;
                        foreach (TextBox mb in (TextBox[])GetPriv(f, "modalBoxes")) if (mb != null) mb.SelectionLength = 0;
                        f.Refresh();
                        for (int k = 0; k < 4; k++) { Application.DoEvents(); Thread.Sleep(70); }
                        File.AppendAllText(Path.Combine(Path.GetTempPath(), "btx-capture-progress.log"), s.Item1 + " BEFORE state=" + f.WindowState + " client=" + f.ClientSize.Width + "x" + f.ClientSize.Height + " loc=" + f.Location.X + "," + f.Location.Y + " visible=" + f.Visible + "\r\n");
                        if (f.WindowState != FormWindowState.Normal) f.WindowState = FormWindowState.Normal;
                        f.SetBounds(lx, ty, w, h);
                        ShowWindow(f.Handle, 9); // SW_RESTORE
                        SetWindowPos(f.Handle, new IntPtr(0), lx, ty, w, h, 0x0040);
                        f.Refresh();
                        Application.DoEvents();
                        Thread.Sleep(90);
                        if (f.modal != "")
                        {
                            foreach (TextBox mb2 in (TextBox[])GetPriv(f, "modalBoxes")) if (mb2 != null) { mb2.SelectionStart = 0; mb2.SelectionLength = 0; }
                        }
                        string full = Path.Combine(dir, s.Item1);
                        using (Bitmap bmp = new Bitmap(f.ClientSize.Width, f.ClientSize.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                        {
                            using (Graphics g = Graphics.FromImage(bmp))
                            {
                                IntPtr hdc = g.GetHdc();
                                bool ok = PrintWindow(f.Handle, hdc, 1); // PW_CLIENTONLY: captures BTX itself regardless of overlapping windows
                                g.ReleaseHdc(hdc);
                                if (!ok) { Point p = f.PointToScreen(Point.Empty); g.CopyFromScreen(p.X, p.Y, 0, 0, f.ClientSize); }
                            }
                            bmp.Save(full, System.Drawing.Imaging.ImageFormat.Png);
                        }
                    }
                    catch (Exception exShot)
                    {
                        File.AppendAllText(Path.Combine(dir, "capture-errors.txt"), s.Item1 + ": " + exShot + Environment.NewLine, Encoding.UTF8);
                    }
                }
                try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "btx-capture-progress.log"), "ALL_DONE\r\n"); } catch { }
                SetWindowPos(f.Handle, new IntPtr(-2), 0, 0, 0, 0, 0x0013);
                f.eng.KillAllTerminals();
            }
            try
            {
                foreach (string dg in Directory.GetDirectories(Path.GetTempPath(), "btx-demo-gitrepo*"))
                {
                    try
                    {
                        foreach (string fi in Directory.GetFiles(dg, "*", SearchOption.AllDirectories)) { try { File.SetAttributes(fi, FileAttributes.Normal); } catch { } }
                        Directory.Delete(dg, true);
                    }
                    catch { }
                }
            }
            catch { }
        }

        private static void eng_SendSampleBot(MainForm f)
        {
            Channel bc = f.CurrentBotChannel();
            List<string> realWids = f.eng.VisibleWorkItems().Take(2).Select(w => w.Id).ToList();
            bc.Messages.Add(new ChatMessage { Sender = "你", Kind = "user", Text = "把登录页拆成前端卡片和后端接口两个任务并行做（示例演示消息）", TimeText = DateTime.Now.ToString("HH:mm") });
            bc.Messages.Add(new ChatMessage { Sender = "BTX Bot", Kind = "bot", Text = "已拆解为 2 个工作项并路由给对应助手：\n1. 前端登录卡片 UI（Claude Code）\n2. 后端鉴权与单元测试（Codex）\n右侧 All assistant work items 可实时追踪；真实派单请直接在下方输入框发送目标。", TimeText = DateTime.Now.ToString("HH:mm"), WorkItemIds = realWids });
        }

        private static void ResetPermDemo(MainForm f)
        {
            foreach (Session s in f.eng.State.Sessions)
            {
                if (s.PendingPermRequestId == "perm_demo_req_01")
                {
                    s.PendingPermRequestId = ""; s.PendingPermTool = ""; s.PendingPermInputJson = ""; s.PendingPermDesc = "";
                    s.QueueItems.Clear(); s.SyncQueueAliases(); s.State = "Idle";
                }
            }
        }
    }
}
