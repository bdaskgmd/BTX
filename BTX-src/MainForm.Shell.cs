using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Windows.Forms;

namespace BTX
{
    /// <summary>
    /// 外壳骨架（New / Classic 双界面无损切换）、空间与头像菜单、舞台文档 Tile 列、
    /// 队列快照与权限闭环 UI、工作项归档 Undo、真实模态面板。
    /// </summary>
    public partial class MainForm
    {
                private Dictionary<string, List<GroupModel>> groupsBySpace = new Dictionary<string, List<GroupModel>>();
        private string groupsLoadedSpaceId = "";

        public int botDockTab = 0;
        public string dockBotFilter = "";
        public int suggestBatchIndex = 0;
        public int heroSuggestBatch = 0;
        public int agentsHubTab = 0;

        private List<ImportedCliSession> importScanCache = null;
        private int importListPage = 0;
        public string expandedAutomationId = "";

        private TextBox[] permNoteBoxes = new TextBox[4];
        private RectangleF[] permNoteRects = new RectangleF[4];
        private bool[] permNoteWanted = new bool[4];
        private string[] permNoteCues = new string[4];

        private TextBox dockFilterBox = null;
        private RectangleF dockFilterRect = RectangleF.Empty;
        private bool dockFilterWanted = false;

        private class ArchiveSnapshotItem
        {
            public string WorkItemId;
            public bool WasArchived;
            public string SessionId;
            public bool SessionWasArchived;
        }
        private List<ArchiveSnapshotItem> lastArchiveSnapshot = null;

        private void DrawBugIcon(Graphics g, float cx, float cy, float s, Color c)
        {
            using (Pen p = new Pen(c, Math.Max(1.2f, s / 10f)))
            using (SolidBrush b = new SolidBrush(c))
            {
                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                RectangleF body = new RectangleF(cx - s * 0.27f, cy - s * 0.22f, s * 0.54f, s * 0.68f);
                g.FillEllipse(b, body);
                g.DrawEllipse(p, body);
                g.FillEllipse(b, cx - s * 0.2f, cy - s * 0.38f, s * 0.4f, s * 0.24f);
                float l = cx - s * 0.48f, r = cx + s * 0.48f;
                g.DrawLine(p, cx - s * 0.25f, cy - s * 0.1f, l, cy - s * 0.25f);
                g.DrawLine(p, cx - s * 0.27f, cy + s * 0.08f, l, cy + s * 0.08f);
                g.DrawLine(p, cx - s * 0.23f, cy + s * 0.24f, l, cy + s * 0.38f);
                g.DrawLine(p, cx + s * 0.25f, cy - s * 0.1f, r, cy - s * 0.25f);
                g.DrawLine(p, cx + s * 0.27f, cy + s * 0.08f, r, cy + s * 0.08f);
                g.DrawLine(p, cx + s * 0.23f, cy + s * 0.24f, r, cy + s * 0.38f);
            }
        }

        // ===== 空间级舞台布局记忆（切空间不串会话、不迁移 Groups 数据） =====
        public void SyncGroupsWithSpace(string spaceId)
        {
            if (groupsLoadedSpaceId == spaceId && groups != null) return;
            if (!string.IsNullOrEmpty(groupsLoadedSpaceId) && groups != null)
                groupsBySpace[groupsLoadedSpaceId] = groups;

            groupsLoadedSpaceId = spaceId;
            List<GroupModel> saved;
            if (groupsBySpace.TryGetValue(spaceId, out saved) && saved != null && saved.Count > 0)
            {
                groups = saved;
            }
            else
            {
                groups = new List<GroupModel>();
                List<Session> vis = eng.VisibleSessions().Take(2).ToList();
                GroupModel g0 = new GroupModel { Name = "默认舞台", Layout = vis.Count <= 1 ? "single" : "splitH" };
                for (int i = 0; i < vis.Count && i < g0.Slots.Count; i++)
                    g0.Slots[i].Current = vis[i].Id;
                g0.FocusedSlot = 0;
                groups.Add(g0);
            }
            activeGroup = 0;
            Channel keepCh = eng.State.Channels.FirstOrDefault(c => c.Id == selectedChannelId && (c.SpaceId ?? "local") == (spaceId ?? "local"));
            if (keepCh == null)
            {
                Channel curCh = eng.State.Channels.FirstOrDefault(c => c.SpaceId == spaceId && c.Kind == "bot")
                             ?? eng.State.Channels.FirstOrDefault(c => c.SpaceId == spaceId);
                selectedChannelId = curCh != null ? curCh.Id : (eng.State.Channels.Count > 0 ? eng.State.Channels[0].Id : "c0");
            }
        }

        public void SwitchSpaceHost(SpaceInfo target)
        {
            if (target == null) return;
            string prevId = eng.State.CurrentSpaceId;
            if (prevId != target.Id) groupsBySpace[prevId] = groups;
            eng.SwitchSpace(target.Id);
            groupsLoadedSpaceId = "";
            SyncGroupsWithSpace(target.Id);
            SpaceInfo sp = eng.GetCurrentSpace();
            if (page == "chats" && (sp == null || !sp.HasChat))
            {
                page = "sessions";
                Toast("已切到空间「" + target.Name + "」：该空间没有聊天（Messages），已直接落在 Sessions。");
            }
            else
            {
                Toast("已切到空间「" + target.Name + "」（" + target.HostName + "）—— Host 切换不迁移其他空间的会话或定时任务。");
            }
            eng.Save();
            CloseTransient();
        }

        public Channel CurrentBotChannel()
        {
            string sid = eng.State.CurrentSpaceId;
            Channel c = eng.State.Channels.FirstOrDefault(x => x.SpaceId == sid && x.Kind == "bot");
            if (c == null) c = eng.State.Channels.FirstOrDefault(x => x.SpaceId == sid);
            if (c == null)
            {
                c = new Channel { Id = "ch-bot-" + sid, SpaceId = sid, Name = "BTX Bot", Kind = "bot", Desc = "当前空间 Bot 协调器（支持 @助手 派单）" };
                eng.State.Channels.Add(c);
            }
            return c;
        }

        private float MenuTopY(RectangleF r) { return r.Y + (string.IsNullOrEmpty(menuTitle) ? 12 : 36); }

        public void OpenSpaceMenuNew(RectangleF anchor)
        {
            SpaceInfo sp = eng.GetCurrentSpace();
            List<MenuOption> items = new List<MenuOption>();
            items.Add(new MenuOption { Label = "Host 主机 · " + sp.HostName, Icon = sp.Kind == "本机" ? "monitor" : (sp.Kind == "SSH" ? "terminal" : "members"), Hint = sp.Kind, Action = () => { modal = "spaceSettings"; } });
            items.Add(MenuOption.Of("Space settings 空间设置", "gear", "", () => { modal = "spaceSettings"; }));
            items.Add(MenuOption.Of("Version 版本与关于", "bot", eng.State.Version, () => { modal = "about"; }));
            items.Add(MenuOption.Sep());
            items.Add(new MenuOption { Label = "All spaces 全部空间 (" + eng.State.Spaces.Count + ")", Icon = "folder", Disabled = true });
            foreach (SpaceInfo s in eng.State.Spaces)
            {
                SpaceInfo cap = s;
                string kindLabel = s.Kind == "本机" ? (s.IsCollab ? "本机协作" : "本机个人") : s.Kind;
                if (!s.HasChat) kindLabel += " · 无聊天";
                items.Add(new MenuOption
                {
                    Label = s.Name,
                    Icon = s.Kind == "本机" ? "home" : (s.Kind == "SSH" ? "terminal" : "globe"),
                    Hint = s.Id == sp.Id ? "✓" : kindLabel,
                    Action = () => SwitchSpaceHost(cap)
                });
            }
            items.Add(MenuOption.Sep());
            if (!sp.IsCollab && sp.Kind == "本机")
            {
                items.Add(MenuOption.Of("Make it a collab space 设为协作空间", "members", "", () =>
                {
                    sp.IsCollab = true;
                    sp.Role = "Owner";
                    CurrentBotChannel();
                    eng.Save();
                    Toast("本机空间「" + sp.Name + "」已开启协作：现在 Classic 界面也可以进入 Chats，并将按协作空间规则执行共享锁与权限归属。");
                }));
            }
            items.Add(MenuOption.Of("打开 Host 数据目录 (hosts/" + sp.Id + ")", "folder", "", () =>
            {
                string dir = Path.Combine(eng.DataDir, "hosts", sp.Id);
                Directory.CreateDirectory(dir);
                try { System.Diagnostics.Process.Start("explorer.exe", dir); } catch { }
            }));
            OpenMenu(anchor, items, "空间 · " + sp.HostName);
        }

        public void OpenAvatarMenuNew(RectangleF anchor)
        {
            SpaceInfo sp = eng.GetCurrentSpace();
            string user = eng.State.ActiveMemberName ?? "你";
            List<MenuOption> items = new List<MenuOption>();
            items.Add(new MenuOption { Label = user + "  ·  " + eng.CurrentMemberRole(), Icon = "members", Hint = sp.Name, Action = () => { modal = "spaceSettings"; } });
            items.Add(new MenuOption { Label = "切换本机测试身份（体验权限规则）", Icon = "eye", Disabled = true });
            foreach (MemberInfo m in eng.State.MembersRoster)
            {
                MemberInfo cm = m;
                items.Add(new MenuOption
                {
                    Label = "以「" + m.Name + "」身份操作",
                    Icon = "members",
                    Hint = (user == m.Name ? "✓ " : "") + m.Role + (CoreLogic.OccupiesSeat(m) ? " · 占席位" : " · 不占席位"),
                    Action = () =>
                    {
                        eng.SwitchMemberIdentity(cm.Name);
                        string note = cm.Role == "Observer" ? "观察成员只读：所有发送、派单与权限回答均被拒绝。" : ("现在以「" + cm.Name + "」(" + cm.Role + ") 身份查看，可验证他人会话锁与 Only X can answer。");
                        Toast(note);
                        Invalidate();
                    }
                });
            }
            items.Add(MenuOption.Sep());
            items.Add(MenuOption.Of("Agents · 全局账号绑定与 CLI 检测", "bot", "", () => { agentsHubTab = 0; modal = "agentsHub"; }));
            items.Add(MenuOption.Of("Models · 模型别名与推理强度", "spark", "", () => { agentsHubTab = 1; modal = "agentsHub"; }));
            items.Add(MenuOption.Of("Plugins · 本机命令行工具检测", "terminal", "", () => { agentsHubTab = 2; modal = "agentsHub"; }));
            items.Add(MenuOption.Of("Usage · 额度与用量", "coin", "", () => { rightDock = "credit"; }));
            items.Add(MenuOption.Of("Appearance & language 外观与界面", "palette", "", () => { modal = "settings"; }));
            items.Add(MenuOption.Of("Get started 新手引导", "check", "", () => { eng.State.GetStartedDismissed = false; Navigate("getstarted"); }));
            items.Add(MenuOption.Sep());
            items.Add(MenuOption.Of("在资源管理器打开数据目录 ~/.btx", "folder", "", () => { try { System.Diagnostics.Process.Start("explorer.exe", eng.DataDir); } catch { } }));
            items.Add(new MenuOption { Label = "退出 BTX 第一代（清理全部子进程）", Icon = "close", Danger = true, Action = () => Close() });
            OpenMenu(anchor, items, "账户 · " + sp.HostName);
        }

        public void OpenAppearanceMenuNew(RectangleF anchor)
        {
            bool isNew = eng.State.InterfaceMode != "Classic";
            OpenMenu(anchor, new List<MenuOption>
            {
                MenuOption.Of("界面：New（新版）", "spark", isNew ? "✓" : "", () => SwitchInterface("New")),
                MenuOption.Of("界面：Classic（经典）", "grid", !isNew ? "✓" : "", () => SwitchInterface("Classic")),
                MenuOption.Sep(),
                MenuOption.Of("Aero 暖米白（Win7 玻璃 + 暖纸）", "palette", Theme.Skin == SkinMode.AeroWarm ? "✓" : "", () => SetSkin(SkinMode.AeroWarm)),
                MenuOption.Of("Aero 暗夜玻璃（深色玻璃）", "palette", Theme.Skin == SkinMode.AeroDark ? "✓" : "", () => SetSkin(SkinMode.AeroDark)),
                MenuOption.Of("Metro 纯色磁贴（Win8 高饱和）", "start", Theme.Skin == SkinMode.MetroFlat ? "✓" : "", () => SetSkin(SkinMode.MetroFlat)),
                MenuOption.Sep(),
                MenuOption.Of("强调色：Mira 钴蓝", "check", Theme.Accent.ToArgb() == Theme.MetroCobalt.ToArgb() ? "✓" : "", () => SetAccent(Theme.MetroCobalt, "钴蓝")),
                MenuOption.Of("强调色：Metro 青绿", "check", Theme.Accent.ToArgb() == Theme.MetroTeal.ToArgb() ? "✓" : "", () => SetAccent(Theme.MetroTeal, "青绿")),
                MenuOption.Of("强调色：极光紫", "check", Theme.Accent.ToArgb() == Theme.MetroPurple.ToArgb() ? "✓" : "", () => SetAccent(Theme.MetroPurple, "极光紫")),
                MenuOption.Sep(),
                MenuOption.Of("显示顶部 Turn Island 状态岛", "eye", eng.State.TurnIslandVisible ? "✓" : "", () => { eng.State.TurnIslandVisible = !eng.State.TurnIslandVisible; SaveUiPrefs(); }),
                MenuOption.Of("折叠 / 展开左侧列表 (Ctrl+B)", "splitH", listCollapsed ? "已折叠" : "已展开", () => { listCollapsed = !listCollapsed; SaveUiPrefs(); })
            }, "外观与界面 (Appearance)");
        }

        public void SwitchInterface(string mode)
        {
            if (eng.State.InterfaceMode == mode) return;
            eng.SwitchInterfaceMode(mode);
            SaveUiPrefs();
            SpaceInfo sp = eng.GetCurrentSpace();
            if (mode == "Classic")
                Toast("已无损切换为 Classic 经典界面：左侧会话分组 + 底部账号卡 + 最右工具条。当前空间" + (CoreLogic.IsBotSharedChatAvailable(sp, "Classic") ? "支持 Chat。" : "非协作空间，点击 Chat 将显示规则说明。"));
            else
                Toast("已无损切换为 New 新版界面：左轨图标 + 列表列 + 舞台 + 右伴随栏。所有会话、队列与运行中的任务保持原样。");
            CloseTransient();
        }

        // ===== 舞台窗格矩形统一计算（扣除文档 Tile 列后的会话区） =====
        public RectangleF ComputeStageSessionArea(RectangleF stageR)
        {
            bool hasDoc = CurGroup.DocumentStack != null && CurGroup.DocumentStack.Items != null && CurGroup.DocumentStack.Items.Count > 0;
            float docW = hasDoc ? Math.Min(460, Math.Max(280, stageR.Width * 0.34f)) : 0f;
            float gap = docW > 0 ? 8 : 0;
            float w = stageR.Width - 12 - docW - gap;
            return new RectangleF(stageR.X + 6, stageR.Y + 46, Math.Max(160, w), Math.Max(120, stageR.Height - 52));
        }

        public RectangleF ComputeStageDocRect(RectangleF stageR)
        {
            if (CurGroup.DocumentStack == null || CurGroup.DocumentStack.Items == null || CurGroup.DocumentStack.Items.Count == 0) return RectangleF.Empty;
            float docW = Math.Min(460, Math.Max(280, stageR.Width * 0.34f));
            return new RectangleF(stageR.Right - docW - 6, stageR.Y + 46, docW, Math.Max(120, stageR.Height - 52));
        }

        public RectangleF LastStageRectForDoc = RectangleF.Empty;

        public void DrawStageDocumentColumn(Graphics g, RectangleF r, GroupModel gr)
        {
            if (gr == null || gr.DocumentStack == null || gr.DocumentStack.Items.Count == 0) return;
            TileSlot ds = gr.DocumentStack;
            if (ds.Active < 0 || ds.Active >= ds.Items.Count) ds.Active = ds.Items.Count - 1;
            string curId = ds.Items[ds.Active];
            LibraryItem cur = eng.GetLibraryItem(curId) ?? eng.State.Library.FirstOrDefault();

            Gfx.Shadow(g, r, 6);
            Kit.FillRR(g, r, 7, Theme.Panel);
            Kit.DrawRR(g, r, 7, Theme.Accent, 1.2f);

            RectangleF tabStrip = new RectangleF(r.X + 4, r.Y + 4, r.Width - 64, 28);
            float tx = tabStrip.X;
            int shown = 0;
            for (int i = 0; i < ds.Items.Count && shown < 5; i++)
            {
                LibraryItem li = eng.GetLibraryItem(ds.Items[i]);
                string nm = li != null ? li.Title : "文档";
                string label = nm.Length > 8 ? nm.Substring(0, 7) + "…" : nm;
                float w = Math.Min(118, Gfx.Measure(g, label, Theme.F(8f)).Width + 40);
                if (tx + w > tabStrip.Right) break;
                RectangleF tr = new RectangleF(tx, tabStrip.Y, w, 26);
                bool on = i == ds.Active;
                Kit.FillRR(g, tr, 4, on ? (Theme.Dark ? Color.FromArgb(40, 74, 122) : Color.FromArgb(222, 238, 255)) : Theme.PanelAlt);
                Kit.DrawRR(g, tr, 4, on ? Theme.Accent : Theme.BorderSoft, 1f);
                Kit.Text(g, label, new RectangleF(tr.X + 6, tr.Y, w - 28, 26), Theme.F(7.8f, on ? FontStyle.Bold : FontStyle.Regular), on ? Theme.Accent : Theme.Sub);
                RectangleF closeT = new RectangleF(tr.Right - 22, tr.Y + 4, 18, 18);
                Gfx.Icon(g, "close", closeT.X + 9, closeT.Y + 9, 9, Theme.Sub);
                int capIdx = i;
                RegHit(closeT, "stg-doc-close-" + capIdx + "-" + ds.Items[i], () =>
                {
                    bool hadDocs = gr.DocumentStack != null && gr.DocumentStack.Items.Count > 0;
                    CoreLogic.CloseDocTabInGroup(gr, capIdx);
                    bool closedCol = hadDocs && (gr.DocumentStack == null || gr.DocumentStack.Items.Count == 0);
                    if (closedCol) Toast("已关闭最后一个文档标签：空文档列已移除，会话窗格恢复满宽（会话本身不受影响）。");
                    docScroll = 0;
                    eng.Save();
                }, "关闭该文档标签");
                RegHit(new RectangleF(tr.X, tr.Y, tr.Width - 22, tr.Height), "stg-doc-tab-" + capIdx, () => { ds.Active = capIdx; docScroll = 0; }, "切换到文档：" + nm);
                tx += w + 4;
                shown++;
            }
            RectangleF addB = new RectangleF(r.Right - 58, r.Y + 7, 24, 22);
            Gfx.Icon(g, "plus", addB.X + 12, addB.Y + 11, 12, Theme.Accent);
            RegHit(addB, "stg-doc-add", () => OpenAddDocToStackMenu(gr, addB), "把资料库中的另一篇文档堆进此文档 Tile 的 Tab 栈");
            RectangleF closeAllB = new RectangleF(r.Right - 30, r.Y + 7, 24, 22);
            Gfx.Icon(g, "close", closeAllB.X + 12, closeAllB.Y + 11, 11, Theme.Sub);
            RegHit(closeAllB, "stg-doc-closeall", () => { gr.DocumentStack = null; eng.Save(); Toast("已关闭文档列：所有会话窗格原样保留并回满宽度。"); }, "关闭整个文档列（不影响任何会话）");

            Kit.Line(g, r.X + 6, r.Y + 36, r.Right - 6, r.Y + 36, Theme.BorderSoft, 1f);

            if (cur != null)
            {
                Kit.Text(g, cur.Title + "  ·  Tab " + (ds.Active + 1) + "/" + ds.Items.Count, new RectangleF(r.X + 12, r.Y + 41, r.Width - 24, 26), Theme.F(10f, FontStyle.Bold), Theme.Ink);
                RectangleF body = new RectangleF(r.X + 12, r.Y + 72, r.Width - 26, r.Height - 116);
                DrawMarkdownLike(g, cur.Content, body);
                RectangleF expB = new RectangleF(r.X + 12, r.Bottom - 36, 126, 26);
                Gfx.Button(g, expB, "导出 Markdown", Theme.F(8f), "normal", Hov(expB), false);
                RegHit(expB, "stg-doc-exp", () =>
                {
                    string p = eng.SaveMarkdownToDisk(SafeFile(cur.Title) + (cur.Title.EndsWith(".md") ? "" : ".md"), cur.Content);
                    Toast("已导出：" + p);
                });
                Kit.Text(g, "文档只进文档栈，不进会话 Tab", new RectangleF(expB.Right + 8, expB.Y, r.Width - (expB.Width + 34), 26), Theme.F(7.3f), Theme.Dim);
            }
        }

        public void OpenAddDocToStackMenu(GroupModel gr, RectangleF anchor)
        {
            List<MenuOption> opts = new List<MenuOption>();
            foreach (LibraryItem li in eng.State.Library.Take(18))
            {
                LibraryItem cap = li;
                bool inStack = gr.DocumentStack != null && gr.DocumentStack.Items.Contains(li.Id);
                opts.Add(new MenuOption
                {
                    Label = li.Title.Length > 24 ? li.Title.Substring(0, 23) + "…" : li.Title,
                    Icon = "library",
                    Hint = inStack ? "已在栈中" : li.Kind,
                    Action = () =>
                    {
                        bool newCol;
                        CoreLogic.OpenDocumentInGroup(gr, cap.Id, out newCol);
                        docScroll = 0;
                        eng.Save();
                    }
                });
            }
            OpenMenu(anchor, opts, "加入文档 Tab 栈（复用此文档列）");
        }

        // ===== 队列快照列表 =====
        public float DrawQueueSnapshotBlock(Graphics g, Session s, RectangleF r, int slotIdx, bool compact)
        {
            if (s.QueueItems == null || s.QueueItems.Count == 0) return 0f;
            int maxShow = compact ? 1 : 3;
            float headH = 22;
            float rowH = compact ? 26 : 34;
            int extra = Math.Max(0, s.QueueItems.Count - maxShow);
            float totalH = headH + Math.Min(maxShow, s.QueueItems.Count) * rowH + (extra > 0 ? 18 : 0) + 4;

            Kit.FillRR(g, r, 5, Theme.Dark ? Color.FromArgb(34, 44, 62) : Color.FromArgb(244, 246, 252));
            Kit.DrawRR(g, r, 5, Color.FromArgb(150, 174, 216), 1f);

            Gfx.Icon(g, "clock", r.X + 13, r.Y + 12, 11, Theme.Accent);
            Kit.Text(g, "排队队列 " + s.QueueItems.Count + (s.Paused ? "（已暂停）" : "") + " · 参数快照已锁定", new RectangleF(r.X + 24, r.Y, r.Width - 120, headH), Theme.F(7.8f, FontStyle.Bold), Theme.Ink);
            RectangleF clearB = new RectangleF(r.Right - 92, r.Y + 2, 38, 18);
            Gfx.Button(g, clearB, "清空", Theme.F(7.2f), "normal", Hov(clearB), false);
            RegHit(clearB, "q-clear-" + s.Id, () => { s.QueueItems.Clear(); s.QueueCount = 0; s.QueuedPrompts.Clear(); eng.Save(); }, "清空排队队列（不影响正在执行的轮次）");
            RectangleF pauseB = new RectangleF(r.Right - 50, r.Y + 2, 46, 18);
            Gfx.Button(g, pauseB, s.Paused ? "继续" : "暂停", Theme.F(7.2f, FontStyle.Bold), s.Paused ? "primary" : "normal", Hov(pauseB), false);
            RegHit(pauseB, "q-pause-" + s.Id, () => { if (s.Paused) eng.ResumeQueue(s); else { s.Paused = true; eng.Save(); } }, s.Paused ? "继续按顺序执行队列" : "暂停队列自动执行");

            float ry = r.Y + headH;
            for (int i = 0; i < Math.Min(maxShow, s.QueueItems.Count); i++)
            {
                QueuedPromptItem q = s.QueueItems[i];
                int idx = i;
                Kit.Text(g, (i + 1).ToString() + ".", new RectangleF(r.X + 7, ry, 16, rowH), Theme.F(7.5f, FontStyle.Bold), Theme.Accent, StringAlignment.Center, StringAlignment.Center, false, false);
                Kit.Text(g, q.Text, new RectangleF(r.X + 23, ry, Math.Max(40, r.Width - (compact ? 66 : 84)), compact ? 22 : 18), Theme.F(7.8f), Theme.Ink, StringAlignment.Near, StringAlignment.Center, false, true);
                if (!compact)
                    Kit.Text(g, q.SnapshotLabel(), new RectangleF(r.X + 23, ry + 17, Math.Max(40, r.Width - 92), 15), Theme.F(6.8f), Theme.Dim, StringAlignment.Near, StringAlignment.Center, false, true);

                float bxR = r.Right - 62;
                RectangleF upR = new RectangleF(bxR, ry + (rowH - 20) / 2, 18, 20);
                RectangleF dnR = new RectangleF(bxR + 20, ry + (rowH - 20) / 2, 18, 20);
                RectangleF delR = new RectangleF(bxR + 40, ry + (rowH - 20) / 2, 20, 20);
                Kit.Text(g, "↑", upR, Theme.F(8f, FontStyle.Bold), Theme.Sub, StringAlignment.Center, StringAlignment.Center);
                Kit.Text(g, "↓", dnR, Theme.F(8f, FontStyle.Bold), Theme.Sub, StringAlignment.Center, StringAlignment.Center);
                Gfx.Icon(g, "close", delR.X + 10, delR.Y + 10, 9, Theme.Dim);
                RegHit(upR, "q-up-" + s.Id + "-" + i, () => eng.MoveQueued(s, idx, -1), "上移队列项");
                RegHit(dnR, "q-dn-" + s.Id + "-" + i, () => eng.MoveQueued(s, idx, 1), "下移队列项");
                RegHit(delR, "q-del-" + s.Id + "-" + i, () => eng.RemoveQueuedAt(s, idx), "移除该排队项");
                ry += rowH;
            }
            if (extra > 0)
                Kit.Text(g, "…另有 " + extra + " 条快照排队中（模型 / 强度 / 账号均已锁定）", new RectangleF(r.X + 22, ry, r.Width - 28, 18), Theme.F(7.2f), Theme.Sub);
            return totalH;
        }

        // ===== 权限卡 =====
        public float CalcRealPermissionCardHeight(Session s, bool compact)
        {
            return compact ? 108 : 158;
        }

        public void EnsureShellTextBoxes()
        {
            for (int i = 0; i < permNoteBoxes.Length; i++)
            {
                if (permNoteBoxes[i] == null)
                {
                    TextBox tb = new TextBox();
                    tb.Font = Theme.F(8.6f);
                    tb.BorderStyle = BorderStyle.FixedSingle;
                    tb.Visible = false;
                    int slot = i;
                    tb.KeyDown += (sender, e) =>
                    {
                        if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; e.Handled = true; tb.Visible = false; }
                        else if (e.KeyCode == Keys.Return && !e.Shift)
                        {
                            e.SuppressKeyPress = true;
                            SubmitPermNoteForSlot(slot);
                        }
                    };
                    Controls.Add(tb);
                    permNoteBoxes[i] = tb;
                }
            }
            if (dockFilterBox == null)
            {
                dockFilterBox = new TextBox { Font = Theme.F(8.4f), BorderStyle = BorderStyle.FixedSingle, Visible = false };
                Controls.Add(dockFilterBox);
            }
        }

        public void PlaceShellBoxes()
        {
            EnsureShellTextBoxes();
            bool hideAll = modal != "" || showPalette || showMetro || showStart || charmsMode != "" || showMetro || UiOverlayActive();
            for (int i = 0; i < 4; i++)
            {
                TextBox b = permNoteBoxes[i];
                bool want = !hideAll && permNoteWanted[i] && permNoteRects[i].Width > 40 && permNoteRects[i].Height > 12;
                if (!want) { b.Visible = false; continue; }
                Rectangle rr = Rectangle.Round(permNoteRects[i]);
                if (b.Bounds != rr) b.Bounds = rr;
                b.BackColor = Theme.InputBg;
                b.ForeColor = Theme.Ink;
                SetCue(b, permNoteCues[i] ?? "");
                b.Visible = true;
            }
            if (dockFilterBox != null)
            {
                bool want = !hideAll && dockFilterWanted && rightDock != "none" && dockFilterRect.Width > 40;
                if (!want) dockFilterBox.Visible = false;
                else
                {
                    Rectangle rr = Rectangle.Round(dockFilterRect);
                    if (dockFilterBox.Bounds != rr) dockFilterBox.Bounds = rr;
                    dockFilterBox.BackColor = Theme.InputBg;
                    dockFilterBox.ForeColor = Theme.Ink;
                    SetCue(dockFilterBox, "搜索工作项标题、负责人或结果…");
                    dockFilterBox.TextChanged -= DockFilter_TextChanged;
                    if (dockFilterBox.Text != dockBotFilter && !dockFilterBox.Focused) dockFilterBox.Text = dockBotFilter;
                    dockFilterBox.TextChanged += DockFilter_TextChanged;
                    if (!dockFilterBox.Visible) dockFilterBox.Visible = true;
                }
            }
        }

        private bool dockFilterHooked = false;
        private void DockFilter_TextChanged(object sender, EventArgs e)
        {
            if (dockFilterBox != null) { dockBotFilter = dockFilterBox.Text; Invalidate(); }
        }

        public void ResetShellBoxFlags()
        {
            EnsureShellTextBoxes();
            for (int i = 0; i < 4; i++) { permNoteWanted[i] = false; permNoteRects[i] = RectangleF.Empty; }
            dockFilterWanted = false;
            if (!dockFilterHooked && dockFilterBox != null)
            {
                dockFilterBox.TextChanged += DockFilter_TextChanged;
                dockFilterHooked = true;
            }
            if (modal != "" || showPalette || showMetro)
            {
                foreach (TextBox b in permNoteBoxes) if (b != null) b.Visible = false;
                if (dockFilterBox != null) dockFilterBox.Visible = false;
            }
        }

        private void SubmitPermNoteForSlot(int slotIdx)
        {
            Session s = SessionAtSlot(slotIdx);
            if (s == null || string.IsNullOrEmpty(s.PendingPermRequestId)) { Toast("当前没有待确认的权限请求"); return; }
            string note = permNoteBoxes[slotIdx].Text.Trim();
            if (s.PendingPermTool == "AskUserQuestion")
            {
                if (string.IsNullOrEmpty(note)) { Toast("请在输入框填写回答内容，或点「拒绝」跳过提问"); return; }
                eng.AnswerPermissionEx(s, "deny", "用户的回答是：" + note);
            }
            else
            {
                if (string.IsNullOrEmpty(note)) note = "用户拒绝了本次工具调用";
                eng.AnswerPermissionEx(s, "deny", note);
            }
            permNoteBoxes[slotIdx].Clear();
        }

        public Session SessionAtSlot(int slotIdx)
        {
            if (CurGroup == null || slotIdx < 0 || slotIdx >= CurGroup.Slots.Count) return null;
            string sid = CurGroup.GetIdAt(slotIdx);
            return sid.StartsWith("doc:") ? null : eng.GetSession(sid);
        }

        public void DrawRealPermissionCard(Graphics g, Session s, RectangleF r, int slotIdx, bool compact)
        {
            bool gateOk = CoreLogic.EvaluatePermissionAnswer(s, eng.State.ActiveMemberName, eng.CurrentMemberRole(), eng.GetCurrentSpace().IsCollab).Allowed;
            Color border = gateOk ? Color.FromArgb(228, 154, 46) : Color.FromArgb(205, 92, 92);
            Color bg = Theme.Dark ? Color.FromArgb(56, 42, 24) : (gateOk ? Color.FromArgb(255, 249, 236) : Color.FromArgb(252, 238, 238));

            Kit.FillRR(g, r, 6, bg);
            Kit.DrawRR(g, r, 6, border, 1.4f);

            string tool = string.IsNullOrEmpty(s.PendingPermTool) ? "Permission" : s.PendingPermTool;
            Gfx.Icon(g, gateOk ? "shield" : "lock", r.X + 15, r.Y + 14, 13, gateOk ? Color.FromArgb(198, 118, 14) : Color.FromArgb(190, 60, 60));
            Kit.Text(g, tool + (gateOk ? "  ·  需要权限确认" : "  ·  Only " + s.RequestedBy + " can answer"),
                new RectangleF(r.X + 28, r.Y + 2, r.Width - 104, 24), Theme.F(8.6f, FontStyle.Bold), gateOk ? (Theme.Dark ? Color.FromArgb(255, 198, 110) : Color.FromArgb(168, 96, 0)) : Color.FromArgb(180, 50, 50));
            Kit.Text(g, s.PendingPermTimeText, new RectangleF(r.Right - 74, r.Y + 3, 64, 22), Theme.FL(7.5f), Theme.Dim, StringAlignment.Far);

            if (!gateOk)
            {
                Kit.Text(g, "只有派单人「" + s.RequestedBy + "」可以回答这次权限请求。你可以切换到该身份（头像菜单），或为会话分叉一份由你驱动。",
                    new RectangleF(r.X + 12, r.Y + 28, r.Width - 24, r.Height - 66), Theme.F(8f), Theme.Ink, StringAlignment.Near, StringAlignment.Near, true);
                RectangleF fB = new RectangleF(r.X + 12, r.Bottom - 32, 116, 25);
                Gfx.Button(g, fB, "分叉一份给我", Theme.F(7.8f, FontStyle.Bold), "primary", Hov(fB), false);
                RegHit(fB, "perm-fork-" + s.Id, () => ForkToMe(s), "创建属于你的分叉会话，绕过他人会话锁");
                return;
            }

            string detail = Engine.FormatPermDetailStatic(s.PendingPermInputJson, s.PendingPermDesc);
            float detailH = compact ? 26 : 38;
            Kit.Text(g, detail, new RectangleF(r.X + 12, r.Y + 26, r.Width - 24, detailH), Theme.F(7.8f), Theme.Ink, StringAlignment.Near, StringAlignment.Near, true, true);

            EnsureShellTextBoxes();
            int sIdx = Math.Max(0, Math.Min(3, slotIdx));
            RectangleF noteR = new RectangleF(r.X + 12, r.Y + 28 + detailH + 2, r.Width - 24, 21);
            DrawInputFrame(g, new RectangleF(noteR.X - 3, noteR.Y - 2, noteR.Width + 6, 24), permNoteBoxes[sIdx].Focused);
            permNoteWanted[sIdx] = true;
            permNoteRects[sIdx] = new RectangleF(noteR.X + 3, noteR.Y + 2, noteR.Width - 6, 17);
            permNoteCues[sIdx] = tool == "AskUserQuestion" ? "输入你的回答（Enter 或点「发送回答」）…" : "可输入拒绝理由（拒绝时传给模型），或直接点允许…";

            float by = r.Bottom - 31;
            float availW = Math.Max(120, r.Width - 36);
            RectangleF b1 = new RectangleF(r.X + 10, by, availW * 0.26f, 25);
            RectangleF b2 = new RectangleF(b1.Right + 8, by, availW * 0.28f, 25);
            RectangleF b3 = new RectangleF(b2.Right + 8, by, r.Right - 10 - (b2.Right + 8), 25);

            if (tool == "AskUserQuestion")
            {
                Gfx.Button(g, b1, "发送回答", Theme.F(7.8f, FontStyle.Bold), "primary", Hov(b1), false);
                RegHit(b1, "perm-ans-" + s.Id, () => SubmitPermNoteForSlot(sIdx), "把输入框中的文字作为用户回答发给 Agent");
                Gfx.Button(g, b2, "拒绝并跳过", Theme.F(7.6f, FontStyle.Bold), "normal", Hov(b2), false);
                RegHit(b2, "perm-den-" + s.Id, () => { eng.AnswerPermissionEx(s, "deny", "用户跳过了这次提问"); permNoteBoxes[sIdx].Clear(); }, "拒绝回答此问题");
            }
            else
            {
                Gfx.Button(g, b1, "允许一次", Theme.F(7.8f, FontStyle.Bold), "primary", Hov(b1), false);
                RegHit(b1, "perm-alw-" + s.Id, () => { eng.AnswerPermissionEx(s, "allow", ""); permNoteBoxes[sIdx].Clear(); }, "允许本次调用（Claude CLI 原生回调 allow）");
                Gfx.Button(g, b2, "始终允许", Theme.F(7.6f, FontStyle.Bold), "normal", Hov(b2), false);
                RegHit(b2, "perm-always-" + s.Id, () => { eng.AnswerPermissionEx(s, "always", ""); permNoteBoxes[sIdx].Clear(); }, "加入本会话白名单并回传 permission_suggestions");
            }
            Gfx.Button(g, b3, "拒绝并说明", Theme.F(7.5f, FontStyle.Bold), "normal", Hov(b3), false);
            RegHit(b3, "perm-deny-" + s.Id, () => SubmitPermNoteForSlot(sIdx), "拒绝本次调用并把输入框里的理由回传给模型");
        }

        public float DrawSendGateStrip(Graphics g, Session s, RectangleF r, int slotIdx, bool compact)
        {
            SendGateResult gate = CoreLogic.EvaluateSendPermission(s, eng.State.ActiveMemberName, eng.CurrentMemberRole(), eng.GetCurrentSpace().IsCollab);
            if (gate.Allowed) return 0f;
            float h = compact ? 34 : 44;
            RectangleF rr = new RectangleF(r.X, r.Y, r.Width, h);
            Kit.FillRR(g, rr, 5, Theme.Dark ? Color.FromArgb(46, 40, 32) : Color.FromArgb(255, 244, 228));
            Kit.DrawRR(g, rr, 5, Color.FromArgb(220, 164, 74), 1f);
            Gfx.Icon(g, "lock", rr.X + 14, rr.Y + (compact ? 17 : 15), 12, Color.FromArgb(186, 118, 18));
            float btnW = gate.SuggestFork ? 108 : 0;
            Kit.Text(g, gate.Message, new RectangleF(rr.X + 26, rr.Y + 2, rr.Width - 34 - btnW, compact ? 30 : 40), Theme.F(7.5f, FontStyle.Bold), Theme.Dark ? Color.FromArgb(245, 208, 140) : Color.FromArgb(138, 84, 8), StringAlignment.Near, StringAlignment.Center, true, true);
            if (gate.SuggestFork)
            {
                RectangleF fb = new RectangleF(rr.Right - 104, rr.Y + (h - 24) / 2, 98, 24);
                Gfx.Button(g, fb, "分叉一份给我", Theme.F(7.6f, FontStyle.Bold), "primary", Hov(fb), false);
                RegHit(fb, "lock-fork-" + s.Id, () => ForkToMe(s), "Mira 规则：Fork creates one you own — 复制历史但由你独占驱动");
            }
            return h + 4;
        }

        public void ForkToMe(Session s)
        {
            if (s == null) return;
            Session ns = eng.ForkSession(s);
            if (ns != null)
            {
                SelectSessionInStage(ns.Id);
                Toast("已创建属于你的分叉会话「" + ns.Title + "」：完整复制已有对话上下文，归属你本人，首次发送时将原生 fork 独立会话。");
            }
        }

        private static readonly string[][] SuggestPool = new[]
        {
            new[] { "阅读当前工作区的目录与代码结构，写一份清晰的架构说明 README.md 保存到当前目录，并告诉我核心模块之间的关系。", "理解工作区架构" },
            new[] { "检查当前工作区的代码，找出 3 个最值得修复的潜在缺陷或边界条件问题，先列出来经我确认再修改。", "代码缺陷排查" },
            new[] { "为当前项目补一组核心逻辑的单元测试并实际运行，把通过结果和失败原因汇报给我。", "编写并运行测试" },
            new[] { "审查最近改动的代码风格与命名，给出保持行为不变的精简重构建议（不要直接改文件，先给我看方案）。", "代码重构评审" },
            new[] { "在这个工作目录下创建一个 hello-btx.txt 文件，内容写「BTX First Generation Works」，然后读取它验证内容是否正确。", "验证工具写入" },
            new[] { "查看当前目录的 Git 状态（如果是 Git 仓库），总结未提交改动都在做什么。", "总结 Git 改动" },
            new[] { "列出当前目录下的所有文件和子文件夹，按用途归类说明，并统计代码行数最多的 5 个文件。", "盘点文件与规模" },
            new[] { "用命令行查看本机当前内存占用最高的 5 个进程，整理成简明表格回复给我。", "本机进程体检" },
            new[] { "写一个 30 行以内的 Python 小工具脚本放到当前工作目录：统计指定文本文件的词频 Top 20，并附使用说明。", "写实用小脚本" }
        };

        public void DrawNewSessionHeroInTile(Graphics g, Session s, RectangleF r, int slotIdx, bool compact)
        {
            float cx = r.X + 22, cw = r.Width - 44;
            Gfx.Mascot(g, new RectangleF(r.X + r.Width / 2f - 28, r.Y + 10, 56, 54), "idle");
            float y = r.Y + 68;
            Kit.Text(g, s.Title == "New session" ? "New session" : s.Title, new RectangleF(cx, y, cw, 28), Theme.F(14f, FontStyle.Bold), Theme.Ink, StringAlignment.Center);
            y += 30;
            string modelLbl = ModelDisplayName(s.Model);
            Kit.Text(g, s.Agent + " · " + modelLbl + " · " + s.WorkspaceName + "  ·  本机真实 CLI 驱动", new RectangleF(cx, y, cw, 20), Theme.F(8.2f), Theme.Sub, StringAlignment.Center);
            y += 24;
            if (compact) return;

            float cardW = Math.Min(640, cw);
            float cardX = r.X + (r.Width - cardW) / 2f;
            Kit.Text(g, "交给它一件事开始吧（点卡片直接运行 · 点铅笔仅填入）", new RectangleF(cardX, y, cardW - 92, 24), Theme.F(8.4f, FontStyle.Bold), Theme.Ink);
            RectangleF shufB = new RectangleF(cardX + cardW - 88, y + 1, 88, 22);
            Gfx.Button(g, shufB, "换一批 ↻", Theme.F(7.6f), "normal", Hov(shufB), false);
            RegHit(shufB, "hero-shuf-" + s.Id, () => { suggestBatchIndex = (suggestBatchIndex + 1) % 1000; Invalidate(); }, "换一批建议任务");
            y += 28;

            for (int i = 0; i < 3; i++)
            {
                int poolIdx = (suggestBatchIndex * 3 + i) % SuggestPool.Length;
                string prompt = SuggestPool[poolIdx][0];
                string tag = SuggestPool[poolIdx][1];
                float chH = 50;
                if (y + chH > r.Bottom - 26) break;
                RectangleF cr = new RectangleF(cardX, y, cardW, chH);
                bool hov = Hov(cr);
                Kit.FillRR(g, cr, 6, Theme.Panel);
                Kit.DrawRR(g, cr, 6, hov ? Theme.Accent : Theme.Border, hov ? 1.3f : 1f);
                Gfx.Pill(g, cr.X + 10, cr.Y + 6, tag, Color.FromArgb(232, 240, 255), Theme.Accent, Color.Empty, Theme.F(7.2f, FontStyle.Bold));
                Kit.Text(g, prompt, new RectangleF(cr.X + 10, cr.Y + 24, cardW - 58, 24), Theme.F(7.8f), Theme.Ink, StringAlignment.Near, StringAlignment.Center, false, true);

                RectangleF penR = new RectangleF(cr.Right - 42, cr.Y + 11, 32, 28);
                Kit.FillRR(g, penR, 5, Theme.PanelAlt);
                Gfx.Icon(g, "edit", penR.X + 16, penR.Y + 14, 13, Theme.Accent);
                int slotCap = slotIdx;
                string pCap = prompt;
                Session sCap = s;
                RegHit(cr, "tile-hero-run-" + s.Id + "-" + i, () =>
                {
                    eng.SendToSession(sCap, pCap);
                }, "点击卡片立即发送给本机 CLI 执行（会消耗额度）");
                RegHit(penR, "tile-hero-fill-" + s.Id + "-" + i, () =>
                {
                    EnsurePromptBoxText(slotCap, pCap);
                }, "点铅笔图标：只填入输入框，不立即运行");
                y += chH + 8;
            }
            Kit.Text(g, "点卡片主体 = 直接发送执行（消耗本机账号额度）   ·   点右侧铅笔 = 仅填入下方输入框", new RectangleF(cardX, y + 2, cardW, 22), Theme.F(7.5f), Theme.Dim, StringAlignment.Center);
        }

        private void EnsurePromptBoxText(int slotIdx, string text)
        {
            if (slotIdx >= 0 && slotIdx < promptBoxes.Length)
            {
                promptBoxes[slotIdx].Text = text;
                promptBoxes[slotIdx].Visible = true;
                promptBoxes[slotIdx].Focus();
                promptBoxes[slotIdx].SelectionStart = promptBoxes[slotIdx].Text.Length;
            }
        }

        public void AttachFilesToBox(TextBox target)
        {
            if (target == null) return;
            using (OpenFileDialog ofd = new OpenFileDialog())
            {
                ofd.Title = "选择要附加给 Agent 的文件（路径将插入输入框）";
                ofd.Multiselect = true;
                if (ofd.ShowDialog(this) == DialogResult.OK)
                {
                    string cur = target.Text ?? "";
                    string prefix = cur.Length > 0 && !cur.EndsWith(" ") && !cur.EndsWith("\n") ? cur + "\n" : cur;
                    string files = string.Join("\n", ofd.FileNames.Select(f => "\"" + f + "\""));
                    target.Text = prefix + files;
                    target.Focus();
                    target.SelectionStart = target.Text.Length;
                    Toast("已把 " + ofd.FileNames.Length + " 个真实文件路径插入输入框（发送时会一并交给 CLI 读取）。");
                }
            }
        }

        // ===== Undo 可撤销 Toast =====
        private Action undoToastAction = null;
        private string undoToastButtonText = "撤销 Undo";

        public void ShowUndoToast(string message, Action undoAct, string btnText = "撤销 Undo")
        {
            toastText = message;
            toastUntil = Environment.TickCount + 6500;
            undoToastAction = undoAct;
            undoToastButtonText = btnText;
            Invalidate();
        }

        public void DrawToastWithUndo(Graphics g)
        {
            if (Environment.TickCount > toastUntil || string.IsNullOrEmpty(toastText))
            {
                undoToastAction = null;
                return;
            }
            System.Drawing.Drawing2D.GraphicsState stToast = g.Save();
            g.ResetClip();
            g.ResetTransform();
            float tw = Math.Min(700, Gfx.Measure(g, toastText, Theme.F(8.4f, FontStyle.Bold)).Width + 56 + (undoToastAction != null ? 104 : 0));
            float tyBase = Height - 92;
            // Native TextBox controls render above GDI+; lift the toast above any overlapping composer so it never gets clipped
            for (int pass = 0; pass < 4; pass++)
            {
                RectangleF cand = new RectangleF((Width - tw) / 2f, tyBase, tw, 38);
                float minTop = tyBase;
                foreach (Control c in Controls)
                {
                    if (c.Visible && c is TextBox && c.Bounds.IntersectsWith(Rectangle.Round(cand)))
                        minTop = Math.Min(minTop, c.Bounds.Top - 46);
                }
                if (minTop >= tyBase - 1) break;
                tyBase = Math.Max(84, minTop);
            }
            RectangleF tr = new RectangleF((Width - tw) / 2f, tyBase, tw, 38);
            Gfx.Shadow(g, tr, 18);
            Kit.FillRR(g, tr, 18, Color.FromArgb(32, 40, 52));
            Kit.DrawRR(g, tr, 18, Theme.Accent, 1.2f);
            float textW = tr.Width - 44 - (undoToastAction != null ? 96 : 0);
            Kit.Text(g, toastText, new RectangleF(tr.X + 22, tr.Y, textW, 38), Theme.F(8.4f, FontStyle.Bold), Color.White, StringAlignment.Center, StringAlignment.Center, false, true);
            if (undoToastAction != null)
            {
                RectangleF ub = new RectangleF(tr.Right - 92, tr.Y + 6, 82, 26);
                Gfx.Button(g, ub, undoToastButtonText, Theme.F(8f, FontStyle.Bold), "primary", Hov(ub), false);
                RegHit(ub, "toast-undo-btn", () =>
                {
                    Action act = undoToastAction;
                    undoToastAction = null;
                    toastUntil = 0;
                    act?.Invoke();
                    eng.Save();
                    Invalidate();
                }, "点击撤销刚才的操作，完整还原状态");
            }
            g.Restore(stToast);
        }

        public void ArchiveWorkItemWithUndo(WorkItem wi)
        {
            if (wi == null) return;
            List<ArchiveSnapshotItem> snap = new List<ArchiveSnapshotItem>();
            ArchiveSnapshotItem it = new ArchiveSnapshotItem { WorkItemId = wi.Id, WasArchived = wi.Archived };
            Session ls = wi.SessionIds.Count > 0 ? eng.GetSession(wi.SessionIds[0]) : null;
            if (ls != null) { it.SessionId = ls.Id; it.SessionWasArchived = ls.Archived; }
            snap.Add(it);
            lastArchiveSnapshot = snap;
            eng.ArchiveWorkItemEx(wi, true);
            eng.Save();
            ShowUndoToast("已归档工作项「" + (wi.Title.Length > 14 ? wi.Title.Substring(0, 13) + "…" : wi.Title) + "」", () =>
            {
                foreach (ArchiveSnapshotItem s in snap)
                {
                    WorkItem w = eng.GetWorkItem(s.WorkItemId);
                    if (w != null) w.Archived = s.WasArchived;
                    if (!string.IsNullOrEmpty(s.SessionId)) { Session sx = eng.GetSession(s.SessionId); if (sx != null) sx.Archived = s.SessionWasArchived; }
                }
                lastArchiveSnapshot = null;
                Toast("已撤销归档：工作项与原会话状态已完整还原");
            });
        }

        public void ArchiveReadWithUndo()
        {
            List<ArchiveSnapshotItem> snap = new List<ArchiveSnapshotItem>();
            foreach (WorkItem w in eng.VisibleWorkItems())
            {
                if (w.Archived) continue;
                if (w.State == "Done" && !w.Unread)
                {
                    ArchiveSnapshotItem it = new ArchiveSnapshotItem { WorkItemId = w.Id, WasArchived = w.Archived };
                    Session ls = w.SessionIds.Count > 0 ? eng.GetSession(w.SessionIds[0]) : null;
                    if (ls != null) { it.SessionId = ls.Id; it.SessionWasArchived = ls.Archived; }
                    snap.Add(it);
                }
            }
            if (snap.Count == 0) { Toast("当前没有「已完成且已读」的工作项需要归档（未读结果不会被误归档）"); return; }
            int n = eng.ArchiveReadWorkItemsNow();
            lastArchiveSnapshot = snap;
            ShowUndoToast("已归档 " + n + " 个已读完成的工作项（未读结果保留）", () =>
            {
                foreach (ArchiveSnapshotItem s in snap)
                {
                    WorkItem w = eng.GetWorkItem(s.WorkItemId);
                    if (w != null) w.Archived = s.WasArchived;
                    if (!string.IsNullOrEmpty(s.SessionId)) { Session sx = eng.GetSession(s.SessionId); if (sx != null) sx.Archived = s.SessionWasArchived; }
                }
                lastArchiveSnapshot = null;
                Toast("已撤销批量归档：所有工作项已恢复");
            });
        }

        // ===== 助手工作项伴随面板 =====
        public void DrawAssistantWorkItemsPanel(Graphics g, RectangleF r, bool includeSearch)
        {
            Kit.FillRR(g, r, 4, Theme.Panel);
            float x = r.X + 12, w = r.Width - 24, y = r.Y + 10;

            List<WorkItem> all = CoreLogic.SortWorkItems(eng.VisibleWorkItems());
            int nNeed = all.Count(w => w.State == "NeedsYou");
            int nRun = all.Count(w => w.State == "Running" || w.State == "Queued");
            int nUnread = all.Count(w => w.State == "Done" && w.Unread);
            int nRead = all.Count(w => w.State == "Done" && !w.Unread);

            Kit.Text(g, "助手工作项（优先级排序）", new RectangleF(x, y, w - 96, 24), Theme.F(9.4f, FontStyle.Bold), Theme.Ink);
            RectangleF arBtn = new RectangleF(r.Right - 102, y - 2, 88, 26);
            Gfx.Button(g, arBtn, "Archive read", Theme.F(7.4f, FontStyle.Bold), "normal", Hov(arBtn), false);
            RegHit(arBtn, "wi-arch-read-dock", () => ArchiveReadWithUndo(), "归档所有已完成且已读的工作项（可点击撤销 Undo）");
            y += 26;
            Kit.Text(g, "需处理 " + nNeed + "  ·  进行中 " + nRun + "  ·  未读 " + nUnread + "  ·  已读 " + nRead, new RectangleF(x, y, w, 20), Theme.F(7.5f), Theme.Sub);
            y += 24;

            if (includeSearch)
            {
                EnsureShellTextBoxes();
                DrawInputFrame(g, new RectangleF(x, y, w, 26), dockFilterBox != null && dockFilterBox.Focused);
                dockFilterWanted = true;
                dockFilterRect = new RectangleF(x + 8, y + 5, w - 16, 16);
                y += 32;

                float fx = x;
                foreach (string filter in new[] { "", "你", "Lin", "Wei" })
                {
                    string label = filter == "" ? "全部负责人" : "负责人:" + filter;
                    float fw = Gfx.Measure(g, label, Theme.F(7.5f)).Width + 18;
                    if (fx + fw > x + w) break;
                    RectangleF fr = new RectangleF(fx, y, fw, 22);
                    bool sel = dockBotFilter == filter;
                    Kit.FillRR(g, fr, 10, sel ? Theme.Accent : Theme.PanelAlt);
                    Kit.Text(g, label, fr, Theme.F(7.3f, sel ? FontStyle.Bold : FontStyle.Regular), sel ? Color.White : Theme.Sub, StringAlignment.Center);
                    string cf = filter;
                    RegHit(fr, "wi-owner-" + filter, () => { dockBotFilter = cf; if (dockFilterBox != null && !dockFilterBox.Focused) dockFilterBox.Text = ""; }, "按负责人筛选");
                    fx += fw + 5;
                }
                y += 28;
            }

            IEnumerable<WorkItem> shown = all;
            if (!string.IsNullOrEmpty(dockBotFilter))
            {
                if (dockBotFilter == "你" || dockBotFilter == "Lin" || dockBotFilter == "Wei")
                    shown = shown.Where(w => w.Assignees.Contains(dockBotFilter) || w.RequestedBy == dockBotFilter);
                else
                {
                    string q = dockBotFilter.Trim();
                    shown = shown.Where(w => w.Title.Contains(q) || w.Goal.Contains(q) || w.Notes.Any(nt => nt != null && nt.Content != null && nt.Content.Contains(q)) || w.RequestedBy.Contains(q) || w.Assignees.Any(a => a.Contains(q)));
                }
            }

            RectangleF listR = new RectangleF(x, y, w, r.Bottom - y - 8);
            System.Drawing.Region oldClip = g.Clip;
            g.SetClip(listR);
            float cy = listR.Y + 2 - Math.Max(0, pageScroll);
            string[] groupKeys = { "Needs you · 等你处理", "Running / Queued · 进行中", "Unread results · 未读结果", "Read · 已完成已读" };
            for (int gi = 0; gi < 4; gi++)
            {
                int prio = gi;
                List<WorkItem> bucket = shown.Where(w => CoreLogic.WorkItemPriority(w) == prio).ToList();
                if (bucket.Count == 0) continue;
                Kit.Text(g, groupKeys[gi] + " (" + bucket.Count + ")", new RectangleF(listR.X + 2, cy, listR.Width - 4, 22), Theme.F(7.8f, FontStyle.Bold), Theme.Accent);
                cy += 24;
                foreach (WorkItem wi in bucket)
                {
                    float cardH = 78;
                    if (cy + cardH > listR.Y - 20 && cy < listR.Bottom + 20)
                        DrawWorkItemRichCard(g, wi, new RectangleF(listR.X, cy, listR.Width, cardH));
                    cy += cardH + 6;
                }
            }
            float maxScroll = Math.Max(0, cy - listR.Y - listR.Height);
            pageScroll = Math.Max(0, Math.Min(pageScroll, maxScroll));
            g.Clip = oldClip;
            Gfx.ScrollBar(g, new RectangleF(r.Right - 7, listR.Y, 5, listR.Height), maxScroll > 0 ? pageScroll / maxScroll : 0, Math.Min(1, listR.Height / Math.Max(1, listR.Height + maxScroll)));
        }

        private void DrawWorkItemRichCard(Graphics g, WorkItem wi, RectangleF r)
        {
            Kit.FillRR(g, r, 6, Theme.Dark ? Color.FromArgb(36, 42, 54) : Color.FromArgb(250, 251, 254));
            Kit.DrawRR(g, r, 6, wi.Unread && wi.State == "Done" ? Theme.Accent : Theme.BorderSoft, wi.Unread && wi.State == "Done" ? 1.2f : 1f);
            Color sc = Theme.StateColor(wi.State == "NeedsYou" ? "NeedsYou" : (wi.State == "Done" ? "Done" : "Running"));
            using (SolidBrush sb = new SolidBrush(sc)) g.FillEllipse(sb, r.X + 10, r.Y + 13, 8, 8);
            Kit.Text(g, wi.Title, new RectangleF(r.X + 24, r.Y + 4, r.Width - 96, 22), Theme.F(8.4f, FontStyle.Bold), Theme.Ink, StringAlignment.Near, StringAlignment.Center, false, true);

            RectangleF pinB = new RectangleF(r.Right - 64, r.Y + 5, 22, 20);
            Gfx.Icon(g, "pin", pinB.X + 11, pinB.Y + 10, 11, wi.Pinned ? Theme.Accent : Theme.Dim);
            RegHit(pinB, "wi-pin-" + wi.Id, () => { wi.Pinned = !wi.Pinned; eng.Save(); }, wi.Pinned ? "取消置顶" : "置顶工作项");
            RectangleF arcB = new RectangleF(r.Right - 38, r.Y + 5, 28, 20);
            Gfx.Icon(g, "archive", arcB.X + 14, arcB.Y + 10, 11, Theme.Sub);
            RegHit(arcB, "wi-arc-" + wi.Id, () => ArchiveWorkItemWithUndo(wi), "归档此工作项（可撤销 Undo）");

            string owner = wi.Assignees.Count > 0 ? string.Join(", ", wi.Assignees) : "助手";
            string metaLine = "负责人: " + owner + "  ·  派单: " + (string.IsNullOrEmpty(wi.RequestedBy) ? "你" : wi.RequestedBy);
            Kit.Text(g, metaLine, new RectangleF(r.X + 24, r.Y + 24, r.Width - 30, 20), Theme.F(7.4f, FontStyle.Bold), wi.State == "NeedsYou" ? Color.FromArgb(186, 108, 0) : Theme.Sub);
            string body = wi.State == "NeedsYou" ? "需要你拍板：打开会话直接回复即可继续" : (wi.Notes.Count > 0 && wi.Notes[wi.Notes.Count - 1] != null && !string.IsNullOrEmpty(wi.Notes[wi.Notes.Count - 1].Content) ? wi.Notes[wi.Notes.Count - 1].Content : wi.Goal);
            Kit.Text(g, body, new RectangleF(r.X + 24, r.Y + 44, r.Width - 32, 30), Theme.F(7.4f), Theme.Ink, StringAlignment.Near, StringAlignment.Near, true, true);

            string wid = wi.Id;
            RectangleF openR = new RectangleF(r.X, r.Y + 26, r.Width - 70, r.Height - 26);
            RegHit(openR, "wi-open-" + wid, () =>
            {
                wi.Unread = false;
                selectedWorkItemId = wid;
                Session ls = wi.SessionIds.Count > 0 ? eng.GetSession(wi.SessionIds[0]) : null;
                if (ls != null) SelectSessionInStage(ls.Id); else Navigate("items");
                eng.Save();
            }, "打开这项工作对应的会话（清除未读标记）");
        }

        public void DrawBotCompanionDock(Graphics g, RectangleF r)
        {
            Kit.FillRR(g, r, 4, Theme.Panel);
            RectangleF tabsR = new RectangleF(r.X + 8, r.Y + 8, r.Width - 52, 28);
            string[] tabs = { "对话", "助手工作项" };
            for (int i = 0; i < 2; i++)
            {
                float tw = tabsR.Width / 2f;
                RectangleF tr = new RectangleF(tabsR.X + i * tw, tabsR.Y, tw - 2, 28);
                bool on = botDockTab == i;
                Kit.FillRR(g, tr, 5, on ? (Theme.Dark ? Color.FromArgb(38, 96, 178) : Color.FromArgb(218, 236, 255)) : Theme.PanelAlt);
                Kit.DrawRR(g, tr, 5, on ? (Theme.Dark ? Color.FromArgb(110, 175, 255) : Theme.Accent) : Theme.BorderSoft, 1f);
                Kit.Text(g, tabs[i], tr, Theme.F(8.4f, on ? FontStyle.Bold : FontStyle.Regular), on ? (Theme.Dark ? Color.White : Theme.Accent) : Theme.Sub, StringAlignment.Center, StringAlignment.Center, false, false);
                int capI = i;
                RegHit(tr, "botdock-tab-" + i, () => { botDockTab = capI; pageScroll = 0; }, tabs[i] == "对话" ? "与当前空间的 BTX Bot 对话" : "查看所有派给助手的工作项");
                RegIntro(tr, "botdock-tab-" + i, i == 0 ? "bot" : "items", i == 0 ? "对话 · 与 BTX Bot" : "助手工作项", "右侧伴随栏", i == 0 ? "在当前空间直接和 BTX Bot 对话：真实 AI 大脑理解意图、回复、拆单派单或创建定时自动化。" : "查看所有派给助手的工作项：进度、状态与结果回流一列掌握。", "", i == 0 ? ("当前频道：" + (CurrentBotChannel() != null ? CurrentBotChannel().Name : "—")) : ("共 " + eng.VisibleWorkItems().Count + " 项 · 待你处理 " + NeedsYouCount), i == 0 ? Theme.Accent : Theme.MetroTeal);
            }
            RectangleF closeB = new RectangleF(r.Right - 36, r.Y + 10, 26, 24);
            Gfx.Icon(g, "close", closeB.X + 13, closeB.Y + 12, 12, Theme.Sub);
            RegHit(closeB, "botdock-close", () => { rightDock = "none"; });

            if (botDockTab == 1)
            {
                DrawAssistantWorkItemsPanel(g, new RectangleF(r.X + 4, r.Y + 42, r.Width - 8, r.Height - 48), true);
                return;
            }

            Channel ch = CurrentBotChannel();
            float composerH = 112;
            RectangleF msgR = new RectangleF(r.X + 8, r.Y + 44, r.Width - 16, r.Height - 44 - composerH - 8);

            System.Drawing.Region oldClip = g.Clip;
            g.SetClip(msgR);
            float totalH = 0;
            bool hasUser = ch.Messages.Any(m => m.Kind == "user");
            if (!hasUser) totalH += 276;
            foreach (ChatMessage m in ch.Messages) totalH += CalcChatMsgHeight(g, m, msgR.Width - 16) + 10;
            if (ch.BotThinking) totalH += 80;
            float maxSc = Math.Max(0, totalH - msgR.Height + 16);
            float offset = (chatScrollBottom > 50000 || chatScrollBottom >= maxSc - 2) ? maxSc : Math.Max(0, Math.Min(maxSc, chatScrollBottom));

            float yy = msgR.Y + 8 - offset;
            if (!hasUser)
            {
                Gfx.Mascot(g, new RectangleF(msgR.X + 8, yy + 2, 38, 36), "idle");
                Kit.Text(g, "把要做的事交给我，\n也可以只聊聊想法。", new RectangleF(msgR.X + 52, yy, msgR.Width - 60, 44), Theme.F(10f, FontStyle.Bold), Theme.Ink, StringAlignment.Near, StringAlignment.Near, true);
                yy += 52;
                string[] dLabels = { "工作项", "资料库", "自动化", "会话" };
                string[] dPages = { "items", "library", "automations", "sessions" };
                float dx = msgR.X + 4;
                for (int i = 0; i < 4; i++)
                {
                    float bw = (msgR.Width - 24) / 4f;
                    RectangleF br = new RectangleF(dx, yy, bw - 4, 26);
                    Kit.FillRR(g, br, 5, Theme.CardSoft);
                    Kit.Text(g, dLabels[i], br, Theme.F(7.6f, FontStyle.Bold), Theme.Accent, StringAlignment.Center);
                    string dp = dPages[i];
                    RegHit(br, "bdock-dest-" + i, () => Navigate(dp), "打开" + dLabels[i]);
                    dx += bw;
                }
                yy += 34;
                string[] samples = { "看看这个工作区有什么，写一份简短说明文档", "每天早上 9 点帮我汇总一下昨天的工作区改动", "让 Claude 写一个快排算法并测试一下" };
                for (int i = 0; i < 3; i++)
                {
                    RectangleF scR = new RectangleF(msgR.X + 2, yy, msgR.Width - 10, 38);
                    Kit.FillRR(g, scR, 5, Hov(scR) ? Color.FromArgb(228, 239, 255) : Theme.CardSoft);
                    Kit.DrawRR(g, scR, 5, Theme.BorderSoft, 1f);
                    Kit.Text(g, samples[i], new RectangleF(scR.X + 8, scR.Y + 2, scR.Width - 38, 34), Theme.F(7.5f), Theme.Ink, StringAlignment.Near, StringAlignment.Center, true, true);
                    Gfx.Icon(g, "send", scR.Right - 16, scR.Y + 19, 11, Theme.Accent);
                    string promptC = samples[i];
                    string chIdC = ch.Id;
                    RegHit(scR, "bdock-sample-" + i, () => { eng.HandToBot(promptC, chIdC); chatScrollBottom = 99999f; }, "点卡片立即交给 BTX Bot 派单执行（会真实运行）");
                    yy += 44;
                }
            }

            foreach (ChatMessage m in ch.Messages)
            {
                float mh = CalcChatMsgHeight(g, m, msgR.Width - 16);
                if (yy + mh > msgR.Y - 40 && yy < msgR.Bottom + 40)
                    DrawChatMessageBlock(g, ch, m, msgR.X + 4, yy, msgR.Width - 14, mh);
                yy += mh + 10;
            }
            if (ch.BotThinking)
            {
                if (yy + 70 > msgR.Y - 40 && yy < msgR.Bottom + 40)
                    DrawBotThinkingBlock(g, msgR.X + 4, yy, msgR.Width - 14, 70);
                yy += 80;
            }
            g.Clip = oldClip;

            RectangleF compR = new RectangleF(r.X + 8, r.Bottom - composerH - 4, r.Width - 16, composerH);
            Gfx.Shadow(g, compR, 6);
            Kit.FillRR(g, compR, 8, Theme.InputBg);
            Kit.DrawRR(g, compR, 8, Theme.Accent, 1f);
            RectangleF inp = new RectangleF(compR.X + 10, compR.Y + 8, compR.Width - 20, 40);
            DrawInputFrame(g, inp, dockChatBox.Focused);
            dockChatBoxShow = true;
            dockChatBoxRect = new RectangleF(inp.X + 6, inp.Y + 6, inp.Width - 12, inp.Height - 12);

            RectangleF plusB = new RectangleF(compR.X + 10, compR.Y + 54, 30, 24);
            Gfx.Button(g, plusB, "+", Theme.F(11f, FontStyle.Bold), "normal", Hov(plusB), false);
            RegHit(plusB, "bdock-plus", () => AttachFilesToBox(dockChatBox), "附加本机真实文件路径");

            RectangleF sendB = new RectangleF(compR.Right - 68, compR.Y + 54, 58, 24);
            Gfx.Button(g, sendB, "发送", Theme.F(8f, FontStyle.Bold), "primary", Hov(sendB), false);
            RegHit(sendB, "bdock-send", () =>
            {
                string t = dockChatBox.Text; dockChatBox.Clear();
                Channel cc = CurrentBotChannel();
                if (!string.IsNullOrWhiteSpace(t)) { eng.SendChat(cc, t); chatScrollBottom = 99999f; }
            }, "发送给当前空间 BTX Bot");
            Kit.Text(g, "@助手名 派单 · Shift+Enter 换行", new RectangleF(compR.X + 46, compR.Y + 54, compR.Width - 124, 24), Theme.F(7.2f), Theme.Dim, StringAlignment.Near, StringAlignment.Center, false, true);
        }

        public void DrawCreditDockPanel(Graphics g, RectangleF r)
        {
            Kit.FillRR(g, r, 4, Theme.Panel);
            float x = r.X + 12, w = r.Width - 24, y = r.Y + 12;
            Kit.Text(g, "Credit · 额度与用量", new RectangleF(x, y, w - 32, 24), Theme.F(9.8f, FontStyle.Bold), Theme.Ink);
            RectangleF closeB = new RectangleF(r.Right - 34, y, 24, 24);
            Gfx.Icon(g, "close", closeB.X + 12, closeB.Y + 12, 11, Theme.Sub);
            RegHit(closeB, "credit-dock-close", () => rightDock = "none");
            y += 30;

            SpaceInfo sp = eng.GetCurrentSpace();
            Kit.Text(g, "空间：" + sp.Name, new RectangleF(x, y, w, 20), Theme.F(8.2f, FontStyle.Bold), Theme.Sub);
            y += 22;

            string[] sources = { "Agent/Model 账号", "个人额度", "空间额度" };
            string[] descs = { "走本机已登录的 Claude / Codex 订阅或 API 额度（本机真实 CLI 默认使用）", "使用个人 BTX 额度包（按套餐周期重置，互不自动回退）", "使用协作空间管理员分配的共享额度池（仅协作空间可用）" };
            for (int i = 0; i < 3; i++)
            {
                string src = sources[i];
                bool on = (sp.DefaultCreditSource ?? "Agent/Model 账号") == src;
                RectangleF cr = new RectangleF(x, y, w, 48);
                Kit.FillRR(g, cr, 6, on ? (Theme.Dark ? Color.FromArgb(34, 68, 112) : Color.FromArgb(230, 241, 255)) : Theme.CardSoft);
                Kit.DrawRR(g, cr, 6, on ? Theme.Accent : Theme.BorderSoft, on ? 1.3f : 1f);
                Kit.Text(g, (on ? "● " : "○ ") + src, new RectangleF(cr.X + 10, cr.Y + 3, cr.Width - 20, 20), Theme.F(8.4f, FontStyle.Bold), on ? Theme.Accent : Theme.Ink);
                Kit.Text(g, descs[i], new RectangleF(cr.X + 10, cr.Y + 22, cr.Width - 18, 24), Theme.F(7.1f), Theme.Sub, StringAlignment.Near, StringAlignment.Near, true, true);
                RegHit(cr, "credit-dock-src-" + i, () =>
                {
                    if (src == "空间额度" && !sp.IsCollab) { Toast("个人空间没有共享额度池：需先把空间设为协作空间或让管理员分配空间额度。"); return; }
                    sp.DefaultCreditSource = src;
                    eng.Save();
                    Toast("当前空间默认额度来源设为「" + src + "」（作用于之后新建会话；已有会话保持原额度来源不串用）");
                }, "选择空间默认额度来源（新会话生效）");
                y += 54;
            }

            y += 6;
            float realCost = eng.VisibleSessions().Sum(s => (float)s.RealCostUsd);
            long totalTokens = eng.VisibleSessions().Sum(s => s.RealInputTokens + s.RealOutputTokens);
            RectangleF statR = new RectangleF(x, y, w, 64);
            Kit.FillRR(g, statR, 6, Theme.PanelAlt);
            Kit.Text(g, "本机真实 CLI 累计花费（当前空间）", new RectangleF(statR.X + 10, statR.Y + 4, statR.Width - 20, 20), Theme.F(7.5f, FontStyle.Bold), Theme.Sub);
            Kit.Text(g, "$" + realCost.ToString("F4") + "  ·  " + totalTokens.ToString("N0") + " tokens", new RectangleF(statR.X + 10, statR.Y + 24, statR.Width - 20, 32), Theme.F(11f, FontStyle.Bold), Theme.Accent);
            y += 74;

            Kit.Text(g, "每轮花费安全上限 (--max-budget-usd)", new RectangleF(x, y, w, 20), Theme.F(7.8f, FontStyle.Bold), Theme.Ink);
            y += 22;
            double[] budgets = { 0.3, 0.5, 1.0, 3.0 };
            float bw = (w - 18) / 4f;
            for (int i = 0; i < budgets.Length; i++)
            {
                double bval = budgets[i];
                RectangleF bb = new RectangleF(x + i * (bw + 6), y, bw, 26);
                bool on = Math.Abs(eng.State.MaxBudgetPerTurnUsd - bval) < 0.01;
                Kit.FillRR(g, bb, 5, on ? Theme.Accent : Theme.PanelAlt);
                Kit.Text(g, "$" + bval.ToString("0.#"), bb, Theme.F(8f, FontStyle.Bold), on ? Color.White : Theme.Ink, StringAlignment.Center);
                RegHit(bb, "credit-bud-" + i, () => { eng.State.MaxBudgetPerTurnUsd = bval; eng.Save(); Toast("每轮预算上限设为 $" + bval + "（Claude CLI 超预算自动停止本轮）"); });
            }
            y += 36;

            Kit.Text(g, "规则说明：\n· 三种额度源互不自动回退：某一来源额度耗尽不会偷换到另一来源扣费。\n· 额度按套餐每月重置，未用完不滚存；1 额度 = $1 API 标准用量。\n· Agent 账号绑定按 Agent 全局生效（头像 → Agents 查看绑定）。", new RectangleF(x, y, w, 110), Theme.F(7.5f), Theme.Sub, StringAlignment.Near, StringAlignment.Near, true);

            RectangleF openU = new RectangleF(x, r.Bottom - 40, w, 30);
            Gfx.Button(g, openU, "打开完整用量面板", Theme.F(8.2f, FontStyle.Bold), "normal", Hov(openU), false);
            RegHit(openU, "credit-dock-more", () => { modal = "usage"; });
        }

        public void DrawRunningPagesDock(Graphics g, RectangleF r)
        {
            Kit.FillRR(g, r, 4, Theme.Panel);
            float x = r.X + 12, w = r.Width - 24, y = r.Y + 12;
            Kit.Text(g, "Remote desktop · Running pages", new RectangleF(x, y, w - 30, 24), Theme.F(9.2f, FontStyle.Bold), Theme.Ink);
            RectangleF closeB = new RectangleF(r.Right - 32, y, 24, 24);
            Gfx.Icon(g, "close", closeB.X + 12, closeB.Y + 12, 11, Theme.Sub);
            RegHit(closeB, "pages-dock-close", () => rightDock = "none");
            y += 28;
            Kit.Text(g, "实时探测本机 TCP 监听端口（点击在系统浏览器打开真实页面）：", new RectangleF(x, y, w, 22), Theme.F(7.6f), Theme.Sub);
            y += 26;

            List<int> listening = new List<int>();
            try
            {
                int[] candidates = { 3000, 3001, 4200, 5173, 5174, 8000, 8080, 8888, 9000 };
                var eps = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners();
                var ports = new HashSet<int>(eps.Select(ep => ep.Port));
                foreach (int p in candidates) if (ports.Contains(p)) listening.Add(p);
            }
            catch { }

            if (listening.Count == 0)
            {
                RectangleF er = new RectangleF(x, y, w, 88);
                Kit.FillRR(g, er, 6, Theme.CardSoft);
                Kit.Text(g, "当前未检测到常见本地开发端口在监听（3000 / 5173 / 8000 / 8080 等）。\n当你的 Agent 在会话中启动 dev server 后，点击「重新探测」即可看到并直接打开。", new RectangleF(er.X + 12, er.Y + 8, er.Width - 24, er.Height - 16), Theme.F(7.8f), Theme.Sub, StringAlignment.Near, StringAlignment.Near, true);
            }
            else
            {
                foreach (int port in listening)
                {
                    RectangleF pr = new RectangleF(x, y, w, 42);
                    Kit.FillRR(g, pr, 5, Theme.CardSoft);
                    Kit.Text(g, "http://localhost:" + port, new RectangleF(pr.X + 10, pr.Y, pr.Width - 90, 42), Theme.F(8.6f, FontStyle.Bold), Theme.Accent, StringAlignment.Near, StringAlignment.Center);
                    RectangleF ob = new RectangleF(pr.Right - 68, pr.Y + 8, 58, 26);
                    Gfx.Button(g, ob, "打开", Theme.F(7.8f, FontStyle.Bold), "primary", Hov(ob), false);
                    string url = "http://localhost:" + port;
                    RegHit(ob, "page-open-" + port, () => { try { System.Diagnostics.Process.Start(url); } catch (Exception ex) { Toast("无法打开浏览器：" + ex.Message); } }, "在默认浏览器中打开 " + url);
                    y += 48;
                }
            }
            RectangleF refreshB = new RectangleF(x, r.Bottom - 40, w, 28);
            Gfx.Button(g, refreshB, "重新探测本机端口", Theme.F(8f), "normal", Hov(refreshB), false);
            RegHit(refreshB, "pages-refresh", () => Invalidate());
        }

        public void OpenClassicAccountMenu(RectangleF anchor)
        {
            SpaceInfo sp = eng.GetCurrentSpace();
            List<MenuOption> items = new List<MenuOption>();
            items.Add(MenuOption.Of("Space settings（" + sp.Name + " · " + sp.Role + "）", "gear", "", () => modal = "spaceSettings"));
            items.Add(MenuOption.Sep());
            foreach (SpaceInfo s in eng.State.Spaces)
            {
                SpaceInfo cs = s;
                items.Add(new MenuOption { Label = "空间：" + s.Name, Icon = "globe", Hint = s.Id == sp.Id ? "✓" : "", Action = () => SwitchSpaceHost(cs) });
            }
            items.Add(MenuOption.Sep());
            foreach (MemberInfo m in eng.State.MembersRoster)
            {
                string nm = m.Name;
                items.Add(new MenuOption { Label = "身份：" + nm + " (" + m.Role + ")", Icon = "members", Hint = eng.State.ActiveMemberName == nm ? "✓" : "", Action = () => { eng.SwitchMemberIdentity(nm); Toast("已切换身份为 " + nm); } });
            }
            items.Add(MenuOption.Sep());
            items.Add(MenuOption.Of("切回 New 新版界面", "spark", eng.State.InterfaceMode != "Classic" ? "✓" : "", () => SwitchInterface("New")));
            OpenMenu(anchor, items, sp.HostName + " · 账户与空间");
        }

        public bool TryOpenChatRespectingRules(string via)
        {
            SpaceInfo sp = eng.GetCurrentSpace();
            if (eng.State.InterfaceMode == "Classic" && !sp.IsCollab && sp.Kind == "本机")
            {
                page = "sessions";
                modal = "classicChatRule";
                menuItems = null;
                Invalidate();
                return false;
            }
            if (!sp.HasChat)
            {
                Toast("空间「" + sp.Name + "」是远端 SSH 空间，没有聊天（Messages）：请直接在 Sessions 中工作。");
                page = "sessions";
                return false;
            }
            if (via == "dock") { rightDock = "bot"; botDockTab = 0; }
            else Navigate("chats");
            return true;
        }

        public void DrawClassicChatRuleBody(Graphics g, RectangleF r)
        {
            SpaceInfo sp = eng.GetCurrentSpace();
            Gfx.Icon(g, "lock", r.X + 16, r.Y + 16, 22, Theme.Accent);
            Kit.Text(g, "经典界面只有协作空间才有 chat", new RectangleF(r.X + 34, r.Y + 2, r.Width - 34, 32), Theme.F(12f, FontStyle.Bold), Theme.Ink);
            string desc = "当前空间「" + sp.Name + "」（" + sp.Kind + "，IsCollab=" + (sp.IsCollab ? "true" : "false") + "）是非协作空间。\n\n按照 Classic 界面规则：Classic（经典）界面只有协作空间才有 chat 与 BTX Bot；本机个人空间、非协作空间与 SSH 空间进入经典界面时，会直接落在 Sessions，不提供聊天入口。\n\n你可以选择以下任一方式继续：";
            Kit.Text(g, desc, new RectangleF(r.X, r.Y + 44, r.Width, 156), Theme.F(8.8f), Theme.Sub, StringAlignment.Near, StringAlignment.Near, true);

            RectangleF b1 = new RectangleF(r.X, r.Bottom - 92, r.Width, 34);
            Gfx.Button(g, b1, "切到新版界面（New）并进入 Chats", Theme.F(9f, FontStyle.Bold), "primary", Hov(b1), false);
            RegHit(b1, "ccr-switch-new", () => { SwitchInterface("New"); CloseTransient(); Navigate("chats"); }, "切换到支持 Chats 的 New 界面");

            RectangleF b2 = new RectangleF(r.X, r.Bottom - 48, r.Width, 34);
            bool canCollab = sp.Kind == "本机";
            if (canCollab)
            {
                Gfx.Button(g, b2, "将本机空间「" + sp.Name + "」开启为协作空间（Make it a collab space）", Theme.F(8.4f, FontStyle.Bold), "normal", Hov(b2), false);
                RegHit(b2, "ccr-make-collab", () =>
                {
                    sp.IsCollab = true; sp.Role = "Owner";
                    eng.Save(); CloseTransient();
                    Toast("已把本机空间开启为协作空间：现在 Classic 界面拥有 chat 与 BTX Bot，并启用共享与权限规则。");
                }, "把本机空间设为协作空间后即可在 Classic 使用 chat");
            }
            else
            {
                Gfx.Button(g, b2, "SSH 远端空间不支持聊天（请切到本机或协作空间）", Theme.F(8.2f), "normal", false, false);
            }
        }

        private string lastFeedbackSavedPath = "";

        public void DrawFeedbackBody(Graphics g, RectangleF r)
        {
            if (initializedModalTag != "feedback")
            {
                modalBoxes[2].Text = "";
                modalBoxMulti[2] = true;
                initializedModalTag = "feedback";
            }
            float y = r.Y;
            Kit.Text(g, "你的反馈会真实写入本机文件（不假装发送给云端）：", new RectangleF(r.X, y, r.Width, 24), Theme.F(9f, FontStyle.Bold), Theme.Ink);
            y += 28;
            DrawInputFrame(g, new RectangleF(r.X, y, r.Width, 120), modalBoxes[2].Focused);
            modalBoxShow[2] = true;
            modalBoxMulti[2] = true;
            modalBoxRects[2] = new RectangleF(r.X + 8, y + 8, r.Width - 16, 104);
            modalBoxCues[2] = "写下你遇到的问题、期望的行为或改进建议（支持多行，Enter 换行）…";
            y += 132;

            string sysInfo = "将自动附带运行环境信息：\n· 版本 " + eng.State.Version + " · 界面 " + eng.State.InterfaceMode + " · 皮肤 " + Theme.Skin +
                "\n· 当前空间 " + eng.GetCurrentSpace().Name + "（Host: " + eng.GetCurrentSpace().HostName + "） · 页面 " + page +
                "\n· 系统 " + Environment.OSVersion.VersionString + " · " + (IntPtr.Size == 8 ? "x64" : "x86") +
                "\n· Claude: " + (CliDiscovery.GetClaude().Found ? CliDiscovery.GetClaude().Version : "未安装") + " / Codex: " + (CliDiscovery.GetCodex().Found ? CliDiscovery.GetCodex().Version : "未安装");

            RectangleF infoR = new RectangleF(r.X, y, r.Width, 108);
            Kit.FillRR(g, infoR, 6, Theme.CardSoft);
            Kit.Text(g, sysInfo, new RectangleF(infoR.X + 12, infoR.Y + 6, infoR.Width - 24, infoR.Height - 12), Theme.F(7.8f), Theme.Sub, StringAlignment.Near, StringAlignment.Near, true);
            y += 116;

            if (!string.IsNullOrEmpty(lastFeedbackSavedPath))
            {
                Kit.Text(g, "已保存到：" + lastFeedbackSavedPath, new RectangleF(r.X, y, r.Width - 110, 26), Theme.F(7.5f, FontStyle.Bold), Theme.MetroTeal, StringAlignment.Near, StringAlignment.Center, false, true);
                RectangleF openF = new RectangleF(r.Right - 104, y, 104, 26);
                Gfx.Button(g, openF, "打开文件位置", Theme.F(7.6f), "normal", Hov(openF), false);
                RegHit(openF, "fb-open-loc", () => { try { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + lastFeedbackSavedPath + "\""); } catch { } });
            }

            RectangleF cancelB = new RectangleF(r.X, r.Bottom - 38, 92, 32);
            Gfx.Button(g, cancelB, "取消", Theme.F(8.6f), "normal", Hov(cancelB), false);
            RegHit(cancelB, "fb-cancel", CloseTransient);

            RectangleF submitB = new RectangleF(r.Right - 186, r.Bottom - 38, 186, 32);
            Gfx.Button(g, submitB, "保存反馈到本机文件", Theme.F(8.8f, FontStyle.Bold), "primary", Hov(submitB), false);
            RegHit(submitB, "fb-submit", () => SubmitFeedbackReal(sysInfo));
        }

        public void SubmitFeedbackReal(string sysInfo)
        {
            string content = modalBoxes[2].Text.Trim();
            if (content.Length == 0) { Toast("请先输入反馈内容"); return; }
            string fbDir = Path.Combine(eng.DataDir, "feedback");
            Directory.CreateDirectory(fbDir);
            string fileName = "feedback-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".md";
            string full = Path.Combine(fbDir, fileName);
            string md = "# BTX 反馈 · " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\n\n## 反馈内容\n\n" + content + "\n\n## 运行环境\n\n" + sysInfo.Replace("· ", "- ") + "\n";
            File.WriteAllText(full, md, new System.Text.UTF8Encoding(true));
            lastFeedbackSavedPath = full;
            modalBoxes[2].Clear();
            eng.Save();
            Toast("反馈已真实写入：" + full);
        }

        public void OpenImportCliModal()
        {
            modal = "importCli";
            importListPage = 0;
            RefreshImportScan();
            Invalidate();
        }

        public void RefreshImportScan()
        {
            List<ImportedCliSession> all = new List<ImportedCliSession>();
            try { all.AddRange(CliHistoryScanner.ScanClaude(30)); } catch { }
            try { all.AddRange(CliHistoryScanner.ScanCodex(20)); } catch { }
            importScanCache = all.OrderByDescending(x => x.ModifiedUtc.Ticks).ToList();
        }

        public void DrawImportCliBody(Graphics g, RectangleF r)
        {
            if (importScanCache == null) RefreshImportScan();
            Kit.Text(g, "扫描到本机 " + importScanCache.Count + " 条真实 CLI 历史会话（来自 ~/.claude/projects 与 ~/.codex/sessions）", new RectangleF(r.X, r.Y, r.Width - 100, 24), Theme.F(8.6f, FontStyle.Bold), Theme.Ink);
            RectangleF reB = new RectangleF(r.Right - 90, r.Y - 2, 90, 26);
            Gfx.Button(g, reB, "重新扫描", Theme.F(7.8f), "normal", Hov(reB), false);
            RegHit(reB, "imp-refresh", () => { RefreshImportScan(); importListPage = 0; }, "重新扫描本机 JSONL 历史文件");

            float y = r.Y + 34;
            int pageSize = 7;
            int pages = Math.Max(1, (int)Math.Ceiling(importScanCache.Count / (double)pageSize));
            importListPage = Math.Max(0, Math.Min(pages - 1, importListPage));
            List<ImportedCliSession> slice = importScanCache.Skip(importListPage * pageSize).Take(pageSize).ToList();

            foreach (ImportedCliSession imp in slice)
            {
                bool already = eng.State.Sessions.Any(s => s.CliSessionId == imp.CliSessionId);
                RectangleF row = new RectangleF(r.X, y, r.Width, 52);
                Kit.FillRR(g, row, 5, Theme.CardSoft);
                Kit.DrawRR(g, row, 5, Theme.BorderSoft, 1f);
                Gfx.Pill(g, row.X + 8, row.Y + 7, imp.Agent.Contains("Codex") ? "Codex" : "Claude", imp.Agent.Contains("Codex") ? Color.FromArgb(226, 244, 234) : Color.FromArgb(232, 236, 255), imp.Agent.Contains("Codex") ? Color.FromArgb(30, 130, 80) : Theme.Accent, Color.Empty, Theme.F(7.2f, FontStyle.Bold));
                Kit.Text(g, imp.Title, new RectangleF(row.X + 66, row.Y + 4, row.Width - 230, 22), Theme.F(8.4f, FontStyle.Bold), Theme.Ink, StringAlignment.Near, StringAlignment.Center, false, true);
                string cwd = imp.WorkspacePath ?? "";
                Kit.Text(g, cwd + "  ·  " + new DateTime(imp.ModifiedUtc.ToLocalTime().Ticks).ToString("MM-dd HH:mm"), new RectangleF(row.X + 66, row.Y + 26, row.Width - 230, 20), Theme.F(7.2f), Theme.Sub, StringAlignment.Near, StringAlignment.Center, false, true);

                ImportedCliSession cap = imp;
                RectangleF actB = new RectangleF(row.Right - 150, row.Y + 12, 140, 28);
                Gfx.Button(g, actB, already ? "已在 BTX · 打开" : "导入并打开", Theme.F(8f, FontStyle.Bold), already ? "normal" : "primary", Hov(actB), false);
                RegHit(actB, "imp-row-" + imp.CliSessionId, () =>
                {
                    Session s = eng.ImportCliHistory(cap);
                    CloseTransient();
                    Navigate("sessions");
                    SelectSessionInStage(s.Id);
                    Toast("已打开会话「" + s.Title + "」：历史消息已导入，发消息将通过原生 --resume / resume 续聊（不重复消耗首段上下文）。");
                }, "导入后在舞台窗格中打开，可继续对话");
                y += 58;
            }
            if (slice.Count == 0)
                Kit.Text(g, "未扫描到可用的本机 CLI 历史会话。你可以先在终端跑一次 claude 或 codex，再点击「重新扫描」。", new RectangleF(r.X, y + 20, r.Width, 60), Theme.F(9f), Theme.Sub);

            RectangleF prevB = new RectangleF(r.X, r.Bottom - 38, 90, 30);
            Gfx.Button(g, prevB, "上一页", Theme.F(8f), "normal", importListPage > 0, false);
            RegHit(prevB, "imp-prev", () => { if (importListPage > 0) importListPage--; });
            RectangleF nextB = new RectangleF(prevB.Right + 8, r.Bottom - 38, 90, 30);
            Gfx.Button(g, nextB, "下一页", Theme.F(8f), "normal", importListPage < pages - 1, false);
            RegHit(nextB, "imp-next", () => { if (importListPage < pages - 1) importListPage++; });
            Kit.Text(g, "第 " + (importListPage + 1) + "/" + pages + " 页", new RectangleF(nextB.Right + 10, r.Bottom - 38, 110, 30), Theme.F(8f), Theme.Sub, StringAlignment.Near, StringAlignment.Center);

            RectangleF closeB = new RectangleF(r.Right - 96, r.Bottom - 38, 96, 30);
            Gfx.Button(g, closeB, "完成", Theme.F(8.4f, FontStyle.Bold), "primary", Hov(closeB), false);
            RegHit(closeB, "imp-done", CloseTransient);
        }

        public void DrawAgentsHubBody(Graphics g, RectangleF r)
        {
            string[] tabs = { "Agents · 全局账号绑定", "Models · 模型与强度", "Plugins · 命令行工具", "AI 大脑 · 真实调度" };
            string[] tabDescs =
            {
                "按 Agent 全局生效的账号与凭据检测：只读检测 ~/.claude 与 ~/.codex/auth.json，不上传、不读取密钥内容。",
                "Claude Code / Codex 的模型别名、Effort 与切换时机：空闲时改模型，下一次发送重启长驻进程并按 --resume 续接上下文。",
                "实时探测 PATH 上的命令行工具（claude / codex / git / node / python 等）与版本，缺失不影响 BTX 其他功能。",
                "BTX Bot 的真实调度大脑：运行模式、OpenAI 兼容 / Anthropic API、Claude Code / Codex 一次性结构化调用与真实测试连接。"
            };
            for (int i = 0; i < 4; i++)
            {
                float tabW = (r.Width - 18) / 4f;
                RectangleF tr = new RectangleF(r.X + i * (tabW + 6), r.Y, tabW, 30);
                bool on = agentsHubTab == i;
                Kit.FillRR(g, tr, 6, on ? Theme.Accent : Theme.PanelAlt);
                Kit.Text(g, tabs[i], tr, Theme.F(8.4f, FontStyle.Bold), on ? Color.White : Theme.Sub, StringAlignment.Center);
                int cap = i;
                RegHit(tr, "ah-tab-" + i, () => { agentsHubTab = cap; }, tabs[i]);
                RegIntro(tr, "ah-tab-" + i, i == 0 ? "members" : (i == 1 ? "grid" : (i == 2 ? "terminal" : "bot")), tabs[i], "Agents Hub · 第 " + (i + 1) + " 个 Tab", tabDescs[i], "", on ? "当前打开" : "点击切换 Tab", i == 3 ? Theme.MetroTeal : Theme.Accent, "点击切换", true);
            }
            float y = r.Y + 40;
            RectangleF body = new RectangleF(r.X, y, r.Width, r.Bottom - y - 42);

            if (agentsHubTab == 0)
            {
                if (initializedModalTag != "agentsHub0")
                {
                    modalBoxes[2].Text = eng.GetGlobalAccountBinding("Claude Code");
                    modalBoxes[4].Text = eng.GetGlobalAccountBinding("Codex");
                    initializedModalTag = "agentsHub0";
                }
                var claude = CliDiscovery.GetClaude();
                var codex = CliDiscovery.GetCodex();

                DrawAgentBindingCard(g, new RectangleF(body.X, body.Y, body.Width, 108), "Claude Code", claude.Found, claude.Version, claude.ExePath, 2,
                    "原生协议：长驻 stream-json + stdio 权限回调（can_use_tool）。模型别名支持 sonnet / opus / haiku。");
                DrawAgentBindingCard(g, new RectangleF(body.X, body.Y + 118, body.Width, 108), "Codex", codex.Found, codex.Version, codex.ExePath, 4,
                    "原生协议：codex exec --json 逐轮执行 + resume 线程续接，沙箱策略约束工具权限（不弹窗审批）。");

                float yy = body.Y + 236;
                string homeDir = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                string clCred = Path.Combine(homeDir, ".claude", ".credentials.json");
                string cxCred = Path.Combine(homeDir, ".codex", "auth.json");
                bool clOk = File.Exists(clCred) || Directory.Exists(Path.Combine(homeDir, ".claude"));
                bool cxOk = File.Exists(cxCred);
                RectangleF ck = new RectangleF(body.X, yy, body.Width, 76);
                Kit.FillRR(g, ck, 7, Theme.Panel);
                Kit.DrawRR(g, ck, 7, Theme.BorderSoft, 1f);
                Kit.Text(g, "本机凭据文件只读检测（不上传、不读取密钥内容）", new RectangleF(ck.X + 12, ck.Y + 6, ck.Width - 24, 20), Theme.F(8f, FontStyle.Bold), Theme.Ink);
                string lineCl = (File.Exists(clCred) ? "✔ 已检测到凭据文件：" : (clOk ? "○ ~/.claude 目录已存在（CLI 托管凭据）" : "× 未发现 ~/.claude 登录凭据"));
                string lineCx = (cxOk ? "✔ 已检测到凭据文件：~/.codex/auth.json" : "× 未发现 ~/.codex/auth.json（可用下方按钮打开终端登录）");
                Kit.Text(g, lineCl + "\n" + lineCx, new RectangleF(ck.X + 12, ck.Y + 26, ck.Width - 24, 44), Theme.F(7.5f), clOk ? Theme.Sub : Theme.Sub, StringAlignment.Near, StringAlignment.Near, true, false);
                yy += 84;
                Kit.Text(g, "账号绑定规则：按 Agent 全局生效（对该 Agent 的所有现有与新会话统一生效，不是单会话设置）。此处账号标签用于额度归属展示与多配置区分。",
                    new RectangleF(body.X, yy, body.Width, 42), Theme.F(7.6f), Theme.Sub, StringAlignment.Near, StringAlignment.Near, true);
            }
            else if (agentsHubTab == 1)
            {
                string[] rows =
                {
                    "Claude Code 模型别名（--model）：sonnet（均衡主力） / opus（深度推理） / haiku（极速低成本）",
                    "Claude Effort（--effort）：low / medium / high / xhigh / max（窗格 Effort 下拉真实传给 CLI）",
                    "Codex 模型：默认读取 ~/.codex/config.toml 的 model 配置，也可在窗格 Model 菜单指定模型 slug",
                    "Codex Effort：low / medium / high / xhigh（通过 -c model_reasoning_effort=... 真实传入）",
                    "模型切换时机：会话空闲时修改 Model / Effort，下一次发送会按新参数重启长驻进程并 --resume 原会话上下文",
                    "跨 Agent 切换（Claude ↔ Codex）：终止旧进程、清空原生 session id，保留展示历史并在下次发送自动携带交接摘要"
                };
                float yy = body.Y + 4;
                foreach (string row in rows)
                {
                    Kit.FillRR(g, new RectangleF(body.X, yy, body.Width, 52), 6, Theme.CardSoft);
                    Kit.Text(g, row, new RectangleF(body.X + 12, yy + 4, body.Width - 24, 44), Theme.F(8f), Theme.Ink, StringAlignment.Near, StringAlignment.Center, true);
                    yy += 58;
                }
            }
            else if (agentsHubTab == 2)
            {
                var tools = CliDiscovery.ProbeAllPathTools();
                float yy = body.Y + 2;
                foreach (CliToolInfo t in tools)
                {
                    RectangleF tr = new RectangleF(body.X, yy, body.Width, 42);
                    Kit.FillRR(g, tr, 5, Theme.CardSoft);
                    Gfx.Icon(g, t.Found ? "check" : "close", tr.X + 18, tr.Y + 21, 14, t.Found ? Theme.MetroTeal : Theme.Dim);
                    Kit.Text(g, t.Name, new RectangleF(tr.X + 34, tr.Y + 2, 110, 38), Theme.F(8.6f, FontStyle.Bold), Theme.Ink, StringAlignment.Near, StringAlignment.Center);
                    string info = t.Found ? ((string.IsNullOrEmpty(t.Version) ? "已安装" : t.Version) + (string.IsNullOrEmpty(t.AuthStatus) ? "" : "  ·  " + t.AuthStatus)) : "未在 PATH 中检测到";
                    Kit.Text(g, info, new RectangleF(tr.X + 146, tr.Y + 2, body.Width - 158, 20), Theme.F(8f, FontStyle.Bold), t.Found ? Theme.Accent : Theme.Dim, StringAlignment.Near, StringAlignment.Center, false, true);
                    Kit.Text(g, t.Found ? t.ExePath : "（未安装不影响 BTX 其他功能）", new RectangleF(tr.X + 146, tr.Y + 21, body.Width - 158, 18), Theme.F(6.8f), Theme.Sub, StringAlignment.Near, StringAlignment.Center, false, true);
                    yy += 46;
                    if (yy > body.Bottom - 40) break;
                }
            }
            else
            {
                DrawAiBrainTab(g, body);
            }

            if (agentsHubTab == 0)
            {
                RectangleF saveB = new RectangleF(r.X, r.Bottom - 38, 170, 32);
                Gfx.Button(g, saveB, "保存全局账号绑定", Theme.F(8.4f, FontStyle.Bold), "primary", Hov(saveB), false);
                RegHit(saveB, "ah-save-bind", () =>
                {
                    eng.SetGlobalAccountBinding("Claude Code", modalBoxes[2].Text);
                    eng.SetGlobalAccountBinding("Codex", modalBoxes[4].Text);
                    eng.Save();
                    Toast("已保存全局绑定：Claude Code → 「" + eng.GetGlobalAccountBinding("Claude Code") + "」，Codex → 「" + eng.GetGlobalAccountBinding("Codex") + "」（对该 Agent 全部会话立即生效）");
                });
                RectangleF loginB = new RectangleF(saveB.Right + 10, r.Bottom - 38, 190, 32);
                Gfx.Button(g, loginB, "打开 CLI 登录终端窗口", Theme.F(8.2f), "normal", Hov(loginB), false);
                RegHit(loginB, "ah-open-login", () =>
                {
                    try
                    {
                        System.Diagnostics.Process.Start("cmd.exe", "/k echo 登录指引：Claude 输入 claude auth login 或运行 claude 后输入 /login ；Codex 输入 codex login。登录完成后关闭本窗口即可。 & cmd.exe");
                        Toast("已打开独立本机命令行窗口，可在其中执行官方登录命令");
                    }
                    catch (Exception ex) { Toast("打开终端失败：" + ex.Message); }
                });
            }
            else if (agentsHubTab == 3)
            {
                RectangleF saveB = new RectangleF(r.X, r.Bottom - 38, 170, 32);
                Gfx.Button(g, saveB, "保存 AI 大脑配置", Theme.F(8.4f, FontStyle.Bold), "primary", Hov(saveB), false);
                RegHit(saveB, "ai-save", SaveAiConfigFromUi, "保存后 BTX Bot 下一条消息立即改用新的大脑");
                RectangleF testB = new RectangleF(saveB.Right + 10, r.Bottom - 38, 144, 32);
                Gfx.Button(g, testB, aiTabTestPending ? "正在真实测试…" : "真实测试连接", Theme.F(8.4f, FontStyle.Bold), "normal", Hov(testB), false);
                RegHit(testB, "ai-test", () => { if (!aiTabTestPending) RunAiConnectionTest(); }, "用当前面板里的配置发一次真实调用（约 10 秒，会产生极少量模型费用）");
            }
            RectangleF okB = new RectangleF(r.Right - 100, r.Bottom - 38, 100, 32);
            Gfx.Button(g, okB, "关闭", Theme.F(8.6f, FontStyle.Bold), agentsHubTab == 0 ? "normal" : "primary", Hov(okB), false);
            RegHit(okB, "ah-ok", CloseTransient);
        }

        // ---------------------------------------------------------------------
        // Agents Hub · AI 大脑 tab（真实 AI 调度配置 / 状态 / 真实测试连接）
        // ---------------------------------------------------------------------
        private void DrawAiBrainTab(Graphics g, RectangleF body)
        {
            AiConfig ai = eng.State.Ai ?? (eng.State.Ai = new AiConfig());
            if (initializedModalTag != "agentsHub3")
            {
                modalBoxes[2].Text = ai.ApiBaseUrl ?? "";
                modalBoxes[3].Text = ai.ApiKey ?? "";
                modalBoxes[4].Text = ai.ApiModel ?? "";
                modalBoxes[5].Text = ai.CliModel ?? "";
                initializedModalTag = "agentsHub3";
            }
            modalBoxSecret[3] = true; // API Key 密码遮罩

            // ---------- 1) 当前状态卡
            RectangleF stR = new RectangleF(body.X, body.Y, body.Width, 74);
            Kit.FillRR(g, stR, 7, Theme.Panel);
            Kit.DrawRR(g, stR, 7, Color.FromArgb(100, 176, 130), 1.2f);
            string modeNow = AiBrain.NormalizeMode(ai.Mode);
            bool live = modeNow != "off" && (modeNow == "cli" || (modeNow == "auto" && !AiBrain.ApiConfigured(ai)) || AiBrain.ApiConfigured(ai));
            Gfx.FillEllipse(g, stR.X + 14, stR.Y + 16, 9, 9, live ? Theme.MetroTeal : Theme.Dim);
            Kit.Text(g, "当前调度大脑：" + AiBrain.StatusLabel(ai), new RectangleF(stR.X + 30, stR.Y + 6, stR.Width - 44, 24), Theme.F(10f, FontStyle.Bold), live ? Theme.MetroTeal : Theme.Sub, StringAlignment.Near, StringAlignment.Center, false, true);
            string lastLine = string.IsNullOrEmpty(ai.LastStatus) ? "上次调用：尚未调用（发出第一条 Bot 消息时会真实调用一次）" : ("上次调用：" + ai.LastStatus);
            Kit.Text(g, lastLine, new RectangleF(stR.X + 14, stR.Y + 30, stR.Width - 28, 20), Theme.F(8f), Theme.Ink, StringAlignment.Near, StringAlignment.Center, false, true);
            string stat = "累计调用 " + ai.Calls + " 次 · 失败 " + ai.Failures + " 次" + (string.IsNullOrEmpty(ai.LastError) ? "" : " · 最近错误：" + AiBrain.Head(ai.LastError, 64));
            Kit.Text(g, stat, new RectangleF(stR.X + 14, stR.Y + 49, stR.Width - 28, 20), Theme.F(7.6f), string.IsNullOrEmpty(ai.LastError) ? Theme.Sub : Color.FromArgb(190, 70, 60), StringAlignment.Near, StringAlignment.Center, false, true);

            // ---------- 2) 运行模式
            float y = body.Y + 82;
            Kit.Text(g, "运行模式", new RectangleF(body.X, y, 72, 28), Theme.F(8.4f, FontStyle.Bold), Theme.Ink, StringAlignment.Near, StringAlignment.Center);
            string[] modeIds = { "auto", "api", "cli", "off" };
            string[] modeNames = { "自动（推荐）", "OpenAI 兼容 API", "本机 CLI", "关闭" };
            string[] modeTips =
            {
                "自动：填了 API Key 就走 OpenAI 兼容 API，否则走本机 CLI（Claude Code / Codex）",
                "始终用 OpenAI 兼容 Chat Completions API（也支持 Anthropic 原生 /v1/messages）",
                "始终用本机 CLI（Claude Code 或 Codex）做一次性结构化调用",
                "关闭 AI 大脑，退回本地关键词规则路由（不产生模型费用）"
            };
            float mx = body.X + 78;
            float[] modeW = { 116, 132, 92, 64 };
            for (int i = 0; i < 4; i++)
            {
                RectangleF pr = new RectangleF(mx, y, modeW[i], 28);
                bool on = modeNow == modeIds[i];
                Kit.FillRR(g, pr, 14, on ? Theme.Accent : Theme.PanelAlt);
                Kit.DrawRR(g, pr, 14, on ? Theme.Accent : Theme.Border, 1f);
                Kit.Text(g, modeNames[i], pr, Theme.F(8.2f, on ? FontStyle.Bold : FontStyle.Regular), on ? Color.White : Theme.Sub, StringAlignment.Center);
                string mid = modeIds[i];
                string mtip = modeTips[i];
                RegIntro(pr, "ai-mode-" + mid, "spark", modeNames[i], "AI 大脑 · 运行模式", mtip, "", on ? "当前生效" : "点击切换（下一条 Bot 消息生效）", Theme.Accent, "点击切换模式", true);
                RegHit(pr, "ai-mode-" + mid, () =>
                {
                    AiConfig curAi = eng.State.Ai ?? (eng.State.Ai = new AiConfig());
                    curAi.Mode = mid;
                    eng.Save();
                    Toast("AI 大脑运行模式：" + AiBrain.StatusLabel(curAi) + "（下一条 Bot 消息生效）");
                    Invalidate();
                }, mtip);
                mx += modeW[i] + 8;
            }

            // ---------- 3) API 配置（3 行）
            y = body.Y + 116;
            DrawAiInputRow(g, new RectangleF(body.X, y, body.Width, 30), "Base URL", 2, "例如 https://api.openai.com/v1 或 https://api.deepseek.com/v1");
            DrawAiInputRow(g, new RectangleF(body.X, y + 33, body.Width, 30), "API Key", 3, "sk-…（仅保存在本机 state.json，输入已遮罩）");
            DrawAiInputRow(g, new RectangleF(body.X, y + 66, body.Width, 30), "API 模型", 4, "例如 gpt-4o-mini / deepseek-chat / qwen-plus / claude-sonnet-4-5");

            // ---------- 4) 本机 CLI 配置
            y = body.Y + 216;
            Kit.Text(g, "CLI 引擎", new RectangleF(body.X, y, 72, 28), Theme.F(8.4f, FontStyle.Bold), Theme.Ink, StringAlignment.Near, StringAlignment.Center);
            string[] cliEngines = { "Claude Code", "Codex" };
            string[] cliNames = { "Claude Code · claude -p", "Codex · codex exec" };
            float cx = body.X + 78;
            for (int i = 0; i < 2; i++)
            {
                RectangleF cr = new RectangleF(cx, y, 176, 28);
                bool on = string.Equals((ai.CliEngine ?? "Claude Code").Trim(), cliEngines[i], StringComparison.OrdinalIgnoreCase);
                Kit.FillRR(g, cr, 14, on ? Theme.MetroTeal : Theme.PanelAlt);
                Kit.DrawRR(g, cr, 14, on ? Theme.MetroTeal : Theme.Border, 1f);
                Kit.Text(g, cliNames[i], cr, Theme.F(8.2f, on ? FontStyle.Bold : FontStyle.Regular), on ? Color.White : Theme.Sub, StringAlignment.Center);
                string engName = cliEngines[i];
                RegIntro(cr, "ai-cli-" + i, "terminal", cliNames[i], "AI 大脑 · 本机 CLI 引擎", "一次性结构化调用（不写入任何会话历史），复用本机已登录账号：" + (i == 0 ? "claude -p --output-format json --json-schema" : "codex exec --ephemeral --output-schema") + "。", "", on ? "当前引擎" : "点击切换引擎", Theme.MetroTeal, "点击切换引擎", true);
                RegHit(cr, "ai-cli-" + i, () =>
                {
                    AiConfig curAi = eng.State.Ai ?? (eng.State.Ai = new AiConfig());
                    curAi.CliEngine = engName;
                    if (engName == "Codex" && string.Equals((curAi.CliModel ?? "").Trim(), "haiku", StringComparison.OrdinalIgnoreCase))
                    {
                        curAi.CliModel = "";
                        try { modalBoxes[5].Text = ""; } catch { }
                    }
                    eng.Save();
                    Toast("AI 大脑 CLI 引擎：" + AiBrain.StatusLabel(curAi) + "（下一条 Bot 消息生效）");
                    Invalidate();
                }, "选择本机 CLI 引擎（一次性结构化调用，不写入任何会话历史）");
                cx += 184;
            }
            DrawAiInputRow(g, new RectangleF(body.X, y + 33, body.Width, 30), "CLI 模型", 5, "Claude：haiku / sonnet / opus；Codex：留空 = 默认模型");
            Kit.Text(g, "调用链路：Claude 用 --json-schema，Codex 用 exec --output-schema + --ephemeral；复用本机已登录账号；失败自动退回规则路由并如实提示。", new RectangleF(body.X, y + 65, body.Width, 20), Theme.F(7.2f), Theme.Sub, StringAlignment.Near, StringAlignment.Center, false, true);

            // ---------- 5) 测试结果
            RectangleF tr2 = new RectangleF(body.X, body.Y + 304, body.Width, 46);
            Kit.FillRR(g, tr2, 6, Theme.CardSoft);
            Kit.DrawRR(g, tr2, 6, aiTabTestState == 1 ? Color.FromArgb(100, 176, 130) : (aiTabTestState == 2 ? Color.FromArgb(210, 120, 100) : Theme.BorderSoft), 1f);
            string tmsg = string.IsNullOrEmpty(aiTabTestResult) ? "尚未测试：点下方「真实测试连接」，会用当前面板里的配置真实调用一次模型并校验返回的调度 JSON。" : aiTabTestResult;
            Color tcol = aiTabTestState == 1 ? Theme.MetroTeal : (aiTabTestState == 2 ? Color.FromArgb(190, 70, 60) : Theme.Sub);
            Kit.Text(g, tmsg, new RectangleF(tr2.X + 12, tr2.Y + 2, tr2.Width - 24, tr2.Height - 4), Theme.F(7.8f, aiTabTestState == 0 ? FontStyle.Regular : FontStyle.Bold), tcol, StringAlignment.Near, StringAlignment.Center, true, true);
        }

        private void DrawAiInputRow(Graphics g, RectangleF r, string label, int boxIdx, string cue)
        {
            Kit.Text(g, label, new RectangleF(r.X, r.Y, 74, r.Height), Theme.F(8.4f, FontStyle.Bold), Theme.Ink, StringAlignment.Near, StringAlignment.Center);
            RectangleF frame = new RectangleF(r.X + 78, r.Y, r.Width - 78, r.Height);
            DrawInputFrame(g, frame, modalBoxes[boxIdx].Focused);
            modalBoxShow[boxIdx] = true; modalBoxMulti[boxIdx] = false;
            float reserveRight = (boxIdx == 3) ? 66 : 0; // 右侧留给「已填写 / 未填写」状态胶囊
            modalBoxRects[boxIdx] = new RectangleF(frame.X + 8, frame.Y + 6, frame.Width - 16 - reserveRight, frame.Height - 12);
            modalBoxCues[boxIdx] = cue;
            if (boxIdx == 3)
            {
                modalBoxSecret[boxIdx] = true;
                bool hasKey = !string.IsNullOrWhiteSpace(modalBoxes[3].Text);
                Gfx.Pill(g, frame.Right - 60, frame.Y + 3, hasKey ? "已填写" : "未填写", hasKey ? Color.FromArgb(214, 242, 234) : Theme.PanelAlt, hasKey ? Theme.MetroTeal : Theme.Dim, Color.Empty, Theme.F(7.2f, FontStyle.Bold));
            }
        }

        private void SaveAiConfigFromUi()
        {
            AiConfig ai = eng.State.Ai ?? (eng.State.Ai = new AiConfig());
            ai.ApiBaseUrl = (modalBoxes[2].Text ?? "").Trim();
            ai.ApiKey = (modalBoxes[3].Text ?? "").Trim();
            ai.ApiModel = (modalBoxes[4].Text ?? "").Trim();
            ai.CliModel = (modalBoxes[5].Text ?? "").Trim();
            if (string.IsNullOrEmpty(ai.CliEngine)) ai.CliEngine = "Claude Code";
            if (AiBrain.NormalizeMode(ai.Mode) == "api" && !AiBrain.ApiConfigured(ai))
            {
                Toast("API 模式需要填完整：Base URL、API Key、模型名");
                return;
            }
            eng.Save();
            initializedModalTag = "";
            Toast("已保存 AI 大脑配置：" + AiBrain.StatusLabel(ai) + "（下一条 BTX Bot 消息立即生效）");
            Invalidate();
        }

        private void RunAiConnectionTest()
        {
            AiConfig cur = eng.State.Ai ?? new AiConfig();
            AiConfig cfg = new AiConfig();
            cfg.Mode = AiBrain.NormalizeMode(cur.Mode);
            cfg.ApiBaseUrl = (modalBoxes[2].Text ?? "").Trim();
            cfg.ApiKey = (modalBoxes[3].Text ?? "").Trim();
            cfg.ApiModel = (modalBoxes[4].Text ?? "").Trim();
            cfg.CliEngine = string.IsNullOrEmpty(cur.CliEngine) ? "Claude Code" : cur.CliEngine;
            cfg.CliModel = (modalBoxes[5].Text ?? "").Trim();
            aiTabTestPending = true;
            aiTabTestState = 0;
            aiTabTestResult = "正在真实调用 " + AiBrain.StatusLabel(cfg) + " …（通常 5~25 秒）";
            Invalidate();
            System.Threading.Tasks.Task.Run(() =>
            {
                AiBrainResult r;
                try { r = AiBrain.TestConnection(cfg); }
                catch (Exception ex) { r = AiBrain.Fail(ex.Message); }
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        aiTabTestPending = false;
                        if (r != null && r.Ok)
                        {
                            aiTabTestState = 1;
                            string cost = r.CostUsd > 0 ? " · $" + r.CostUsd.ToString("0.0000", System.Globalization.CultureInfo.InvariantCulture) : "";
                            aiTabTestResult = "✔ 真实调用成功 · " + (r.Engine ?? "") + " · " + r.LatencyMs + " ms" + cost + " · 模型回复：" + AiBrain.Head(r.Reply, 64);
                        }
                        else
                        {
                            aiTabTestState = 2;
                            aiTabTestResult = "✘ 真实调用失败：" + AiBrain.Head(r != null ? r.Error : "未知错误", 200);
                        }
                        initializedModalTag = "";
                        Invalidate();
                    }));
                }
                catch { }
            });
        }

        private void DrawAgentBindingCard(Graphics g, RectangleF r, string agent, bool found, string version, string exePath, int boxIdx, string note)
        {
            Kit.FillRR(g, r, 7, Theme.CardSoft);
            Kit.DrawRR(g, r, 7, found ? Color.FromArgb(100, 176, 130) : Theme.Border, 1.2f);
            Kit.Avatar(g, new RectangleF(r.X + 12, r.Y + 12, 34, 34), agent.Contains("Codex") ? "Cx" : "C", agent.Contains("Codex") ? Theme.MetroTeal : Theme.MetroCobalt, true);
            Kit.Text(g, agent + (found ? "  ·  已安装 " + version : "  ·  未检测到"), new RectangleF(r.X + 56, r.Y + 8, r.Width - 66, 24), Theme.F(9.4f, FontStyle.Bold), found ? Theme.MetroTeal : Color.FromArgb(190, 70, 60));
            Kit.Text(g, found ? exePath : note, new RectangleF(r.X + 56, r.Y + 30, r.Width - 68, 20), Theme.F(7f), Theme.Sub, StringAlignment.Near, StringAlignment.Center, false, true);
            Kit.Text(g, "全局账号绑定：", new RectangleF(r.X + 14, r.Y + 62, 86, 26), Theme.F(8f, FontStyle.Bold), Theme.Ink, StringAlignment.Near, StringAlignment.Center);
            DrawInputFrame(g, new RectangleF(r.X + 98, r.Y + 62, r.Width - 264, 28), modalBoxes[boxIdx].Focused);
            modalBoxShow[boxIdx] = true; modalBoxMulti[boxIdx] = false;
            modalBoxRects[boxIdx] = new RectangleF(r.X + 108, r.Y + 68, r.Width - 284, 18);
            modalBoxCues[boxIdx] = "例如：默认订阅账号 / 工作 API Key 配置";
            Kit.Text(g, "生效范围：\n全部 " + agent + " 会话", new RectangleF(r.Right - 158, r.Y + 59, 148, 36), Theme.F(7.2f, FontStyle.Bold), Theme.Accent, StringAlignment.Near, StringAlignment.Center, true, false);
        }

        public void DrawSpaceSettingsBody(Graphics g, RectangleF r)
        {
            SpaceInfo sp = eng.GetCurrentSpace();
            float y = r.Y;
            RectangleF card = new RectangleF(r.X, y, r.Width, 76);
            Kit.FillRR(g, card, 7, Theme.CardSoft);
            Kit.Avatar(g, new RectangleF(card.X + 12, card.Y + 14, 48, 48), sp.Name, sp.Kind == "本机" ? Theme.MetroCobalt : (sp.Kind == "SSH" ? Color.FromArgb(70, 76, 90) : Theme.MetroTeal), true);
            Kit.Text(g, sp.Name + "   ·   Role: " + sp.Role, new RectangleF(card.X + 72, card.Y + 8, card.Width - 82, 28), Theme.F(11f, FontStyle.Bold), Theme.Ink);
            Kit.Text(g, "Host: " + sp.HostName + "  ·  类型: " + sp.Kind + "  ·  IsCollab: " + sp.IsCollab + "  ·  HasChat: " + sp.HasChat, new RectangleF(card.X + 72, card.Y + 38, card.Width - 82, 24), Theme.F(8f), Theme.Sub);
            y += 88;

            Kit.Text(g, "空间成员与席位（占用席位的协作成员 / 不占席位的观察员）", new RectangleF(r.X, y, r.Width, 22), Theme.F(8.8f, FontStyle.Bold), Theme.Ink);
            y += 26;
            foreach (MemberInfo m in eng.State.MembersRoster)
            {
                MemberInfo cm = m;
                RectangleF mr = new RectangleF(r.X, y, r.Width, 34);
                bool cur = m.Name == eng.State.ActiveMemberName;
                Kit.FillRR(g, mr, 4, cur ? (Theme.Dark ? Color.FromArgb(36, 68, 110) : Color.FromArgb(228, 240, 255)) : Theme.PanelAlt);
                Kit.Text(g, m.Name + (cur ? "（当前身份）" : ""), new RectangleF(mr.X + 10, mr.Y, 170, 34), Theme.F(8.4f, FontStyle.Bold), Theme.Ink, StringAlignment.Near, StringAlignment.Center);
                Kit.Text(g, m.Role + "  ·  " + (CoreLogic.OccupiesSeat(m) ? "占席位" : "不占席位"), new RectangleF(mr.X + 180, mr.Y, mr.Width - 310, 34), Theme.F(8f), Theme.Sub, StringAlignment.Near, StringAlignment.Center);
                RectangleF swB = new RectangleF(mr.Right - 116, mr.Y + 5, 106, 24);
                Gfx.Button(g, swB, cur ? "当前使用中" : "切换为此身份", Theme.F(7.4f, FontStyle.Bold), cur ? "normal" : "primary", Hov(swB), false);
                RegHit(swB, "ss-sw-" + m.Name, () => { eng.SwitchMemberIdentity(cm.Name); Invalidate(); }, "切换当前操作身份以验证空间权限规则");
                y += 38;
            }

            y += 8;
            Kit.Text(g, "默认额度来源（新建会话默认使用）：" + (sp.DefaultCreditSource ?? "Agent/Model 账号"), new RectangleF(r.X, y, r.Width - 140, 26), Theme.F(8.4f, FontStyle.Bold), Theme.Ink);
            RectangleF crM = new RectangleF(r.Right - 130, y - 2, 130, 28);
            Gfx.Button(g, crM, "更改额度来源", Theme.F(8f), "normal", Hov(crM), false);
            RegHit(crM, "ss-credit", () =>
            {
                OpenMenu(crM, new List<MenuOption>
                {
                    MenuOption.Of("Agent/Model 账号", "coin", "", () => { sp.DefaultCreditSource = "Agent/Model 账号"; eng.Save(); }),
                    MenuOption.Of("个人额度", "coin", "", () => { sp.DefaultCreditSource = "个人额度"; eng.Save(); }),
                    MenuOption.Of("空间额度", "coin", "", () => { sp.DefaultCreditSource = "空间额度"; eng.Save(); })
                }, "默认额度来源");
            });
            y += 38;

            RectangleF footB = new RectangleF(r.X, r.Bottom - 36, r.Width, 32);
            if (!sp.IsCollab && sp.Kind == "本机")
            {
                Gfx.Button(g, footB, "Make it a collab space（将本机空间设为协作空间）", Theme.F(8.6f, FontStyle.Bold), "primary", Hov(footB), false);
                RegHit(footB, "ss-make-collab", () => { sp.IsCollab = true; sp.Role = "Owner"; eng.Save(); Toast("已开启协作模式"); Invalidate(); });
            }
            else
            {
                Gfx.Button(g, footB, "完成", Theme.F(8.8f, FontStyle.Bold), "primary", Hov(footB), false);
                RegHit(footB, "ss-ok", CloseTransient);
            }
        }
    }
}
