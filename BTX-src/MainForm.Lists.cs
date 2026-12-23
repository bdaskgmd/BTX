using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace BTX
{
    public partial class MainForm
    {
        public string selectedMemberId = "a1";
        public string selectedAutomationId = "au1";
        public int getStartedFocusStep = 0;

        private void DrawListColumn(Graphics g, RectangleF r)
        {
            using (SolidBrush b = new SolidBrush(Theme.ListBg)) g.FillRectangle(b, r);
            // Subtle top highlight and right border
            Kit.Line(g, r.Right - 0.5f, r.Y, r.Right - 0.5f, r.Bottom, Theme.Border, 1f);
            Kit.Line(g, r.Right - 2.5f, r.Y, r.Right - 2.5f, r.Bottom, Theme.Dark ? Color.FromArgb(20, 255, 255, 255) : Color.FromArgb(140, 255, 255, 255), 1f);

            string title = ListTitle(page);
            // Top header strip with glossy command bar feel
            RectangleF hdr = new RectangleF(r.X, r.Y, r.Width, 40);
            if (!Theme.Flat) Kit.FillGrad(g, hdr, 0, Theme.Dark ? Color.FromArgb(42, 47, 58) : Color.FromArgb(255, 255, 255), Theme.Dark ? Color.FromArgb(35, 40, 49) : Color.FromArgb(239, 236, 229));
            Kit.Line(g, r.X, r.Y + 39.5f, r.Right, r.Y + 39.5f, Theme.Border, 1f);
            Kit.Text(g, title, new RectangleF(r.X + 14, r.Y, r.Width - 84, 40), Theme.F(12.5f, FontStyle.Bold), Theme.Ink);

            // Fold button and + button
            RectangleF foldR = new RectangleF(r.Right - 34, r.Y + 8, 25, 24);
            RectangleF addR = new RectangleF(r.Right - 63, r.Y + 8, 26, 24);
            if (Hov(foldR)) Kit.Win7Selection(g, foldR, true);
            Gfx.Icon(g, "back", foldR.X + 12.5f, foldR.Y + 12, 12, Theme.Sub);
            RegHit(foldR, "list-fold", () => listCollapsed = true, "折叠列表 (Ctrl+B)");

            Gfx.Button(g, addR, "+", Theme.F(12f, FontStyle.Bold), "normal", Hov(addR), false);
            RegHit(addR, "list-add", () => HandleListPlus(page), "+" + ListAddTip(page));

            // Filter textbox
            RectangleF outerFilter = new RectangleF(r.X + 12, r.Y + 47, r.Width - 24, 25);
            DrawInputFrame(g, outerFilter, filterBox.Focused && !UiOverlayActive());
            Gfx.Icon(g, "search", outerFilter.X + 13, outerFilter.Y + 12.5f, 12, Theme.Dim);
            filterBoxRect = new RectangleF(outerFilter.X + 26, outerFilter.Y + 5, outerFilter.Width - 32, 16);
            filterBoxShow = true;

            float cy = r.Y + 80;
            if (page == "chats")
            {
                string[] tabs = { "全部", "私信", "频道", "线程" };
                float tw = (r.Width - 24) / 4f;
                for (int i = 0; i < tabs.Length; i++)
                {
                    RectangleF tr = new RectangleF(r.X + 12 + i * tw, cy, tw, 24);
                    bool on = chatFilterTab == tabs[i];
                    if (on) Kit.Win7Selection(g, tr, false);
                    else if (Hov(tr)) Kit.FillRR(g, tr, 4, Color.FromArgb(50, 120, 180, 240));
                    Kit.Text(g, tabs[i], tr, Theme.F(8.3f, on ? FontStyle.Bold : FontStyle.Regular), on ? Theme.Accent : Theme.Sub, StringAlignment.Center);
                    string cap = tabs[i];
                    RegHit(tr, "ch-tab-" + cap, () => { chatFilterTab = cap; listScroll = 0; }, "筛选：" + cap);
                }
                cy += 32;
            }
            else cy += 8;

            float bottomCardH = 68;
            RectangleF listView = new RectangleF(r.X + 4, cy, r.Width - 12, r.Bottom - cy - bottomCardH - 4);

            // Render list rows into a clipped region
            System.Drawing.Region oldClip = g.Clip;
            using (GraphicsPath cp = Gfx.RR(listView, 0)) g.SetClip(cp);
            listScrollMax = DrawListItems(g, r, listView, cy);
            g.Clip = oldClip;

            if (listScrollMax > 0)
            {
                float trackH = listView.Height;
                float ratio = Math.Min(1, trackH / (trackH + listScrollMax));
                float maxOff = listScrollMax;
                Gfx.ScrollBar(g, new RectangleF(r.Right - 13, listView.Y, 10, listView.Height), maxOff > 0 ? listScroll / maxOff : 0, ratio);
            }

            // Bottom local ownership card (Mira "Your data stays yours" in Win7 Aero info bar style)
            RectangleF foot = new RectangleF(r.X + 10, r.Bottom - bottomCardH + 4, r.Width - 20, bottomCardH - 12);
            Kit.FillGrad(g, foot, 6, Theme.Dark ? Color.FromArgb(44, 52, 68) : Color.FromArgb(245, 251, 255), Theme.Dark ? Color.FromArgb(36, 44, 58) : Color.FromArgb(227, 241, 253));
            Kit.DrawRR(g, foot, 6, Theme.Dark ? Color.FromArgb(76, 108, 156) : Color.FromArgb(158, 196, 232), 1f);
            Gfx.Icon(g, "lock", foot.X + 18, foot.Y + 20, 15, Theme.Accent);
            Kit.Text(g, "数据只属于你 · 本地", new RectangleF(foot.X + 32, foot.Y + 6, foot.Width - 38, 21), Theme.F(8.5f, FontStyle.Bold), Theme.Ink);
            Kit.Text(g, page == "sessions" ? $"并发上限 {eng.State.SessionsLimit} · 点此调额度" : "~/.btx · 移动删除由你决定", new RectangleF(foot.X + 32, foot.Y + 24, foot.Width - 38, 20), Theme.F(7.6f), Theme.Accent);
            RegHit(foot, "list-foot-local", () =>
            {
                if (page == "sessions") modal = "usage";
                else try { System.Diagnostics.Process.Start("explorer.exe", eng.DataDir); } catch { Toast(eng.DataDir); }
            }, "打开本机数据目录 ~/.btx");
        }

        private string FilterText() => filterBox != null ? filterBox.Text.Trim() : "";

        private string ListTitle(string p)
        {
            switch (p)
            {
                case "chats": return "Chats";
                case "sessions": return "Sessions";
                case "items": return "Work items";
                case "library": return "Library";
                case "workspaces": return "Workspaces";
                case "members": return "Members";
                case "automations": return "Automations";
                case "getstarted": return "Get started";
                default: return p;
            }
        }

        private string ListAddTip(string p)
        {
            switch (p)
            {
                case "chats": return "新建会话或直接给 BTX Bot 派单";
                case "sessions": return "新建 Agent 会话 (Ctrl+Shift+N)";
                case "items": return "新建工作项并交给助手";
                case "library": return "新建说明文档";
                case "workspaces": return "添加本机文件夹为工作区";
                case "members": return "新建助手（一句话描述职责）";
                case "automations": return "新建定时自动化";
                default: return "新建";
            }
        }

        private void HandleListPlus(string p)
        {
            if (p == "sessions" || p == "items" || p == "chats") OpenNewSessionModal();
            else if (p == "members") { formName = ""; formJob = ""; Navigate("members"); membersTab = "new"; }
            else if (p == "automations") { formName = ""; formPrompt = ""; formSchedule = "每天 09:00"; modal = "newAutomation"; }
            else if (p == "workspaces") { PickFolderDialog(); }
            else if (p == "library")
            {
                LibraryItem item = new LibraryItem { Id = "note-" + Guid.NewGuid().ToString("N").Substring(0, 6), Title = "未命名笔记 " + (eng.State.Library.Count + 1) + ".md", Kind = "文档", Author = "你", UpdatedAt = "刚刚", SizeText = "0.2 KB", ColorArgb = Theme.MetroAmber.ToArgb(), Content = "# 未命名笔记\n\n在这里记录你的方案与想法。\n" };
                eng.State.Library.Insert(0, item); OpenDocumentInPanel(item); eng.Save(); Toast("已新建笔记并在文档栏打开");
            }
        }

        private float DrawListItems(Graphics g, RectangleF col, RectangleF view, float topY)
        {
            string ft = FilterText();
            float y = topY - listScroll;
            float startY = y;

            if (page == "chats")
            {
                IEnumerable<Channel> chs = eng.VisibleChannels();
                if (chatFilterTab == "私信") chs = chs.Where(c => c.Kind == "dm" || c.Kind == "bot");
                else if (chatFilterTab == "频道") chs = chs.Where(c => c.Kind == "channel");
                else if (chatFilterTab == "线程") chs = chs.Where(c => c.Messages.Count > 2);
                if (ft != "") chs = chs.Where(c => c.Name.Contains(ft) || (c.LastPreview != null && c.LastPreview.Contains(ft)));

                Kit.Text(g, chatFilterTab == "全部" ? "消息与频道" : chatFilterTab, new RectangleF(view.X + 10, y, view.Width - 20, 24), Theme.F(8f, FontStyle.Bold), Theme.Dim);
                y += 26;

                foreach (Channel ch in chs)
                {
                    RectangleF r = new RectangleF(view.X + 2, y, view.Width - 6, 58);
                    if (r.Bottom > view.Y - 10 && r.Top < view.Bottom + 10)
                    {
                        bool sel = selectedChannelId == ch.Id;
                        if (sel) Kit.Win7Selection(g, r, false);
                        else if (Hov(r)) Kit.Win7Selection(g, r, true);

                        RectangleF av = new RectangleF(r.X + 10, r.Y + 12, 34, 34);
                        if (ch.Kind == "bot") Gfx.Mascot(g, new RectangleF(av.X + 2, av.Y + 2, 30, 29), RunningCount > 0 ? "running" : "idle");
                        else if (ch.Kind == "channel")
                        {
                            Color bc = ch.Id == "c1" ? Theme.MetroTeal : Theme.MetroPurple;
                            Kit.Avatar(g, av, "#", bc, true);
                        }
                        else
                        {
                            Assistant a = eng.State.Assistants.FirstOrDefault(x => x.Name == ch.Name);
                            Kit.Avatar(g, av, ch.Name, a != null ? a.AccentColor : Theme.MetroCobalt, true);
                        }
                        Color tc = Theme.Ink;
                        Kit.Text(g, ch.Name, new RectangleF(r.X + 52, r.Y + 7, r.Width - 92, 22), Theme.F(9.3f, ch.Unread > 0 || ch.Kind == "bot" ? FontStyle.Bold : FontStyle.Regular), tc);
                        string tm = ch.Messages.Count > 0 ? ch.Messages[ch.Messages.Count - 1].TimeText : "";
                        Kit.Text(g, tm, new RectangleF(r.Right - 50, r.Y + 8, 44, 20), Theme.FL(8f), Theme.Dim, StringAlignment.Far);
                        string preview = ch.Kind == "bot" ? ch.Desc : (string.IsNullOrEmpty(ch.LastPreview) ? (ch.Messages.Count > 0 ? ch.Messages[ch.Messages.Count - 1].Text : ch.Desc) : ch.LastPreview);
                        Kit.Text(g, preview, new RectangleF(r.X + 52, r.Y + 30, r.Width - 88, 22), Theme.F(8.2f), ch.Unread > 0 ? Theme.Accent : Theme.Sub);
                        if (ch.Unread > 0)
                        {
                            Gfx.FillEllipse(g, r.Right - 26, r.Y + 34, 18, 18, Theme.Accent);
                            Kit.Text(g, ch.Unread.ToString(), new RectangleF(r.Right - 26, r.Y + 34, 18, 18), Theme.FL(8f, FontStyle.Bold), Color.White, StringAlignment.Center);
                        }
                        string cid = ch.Id;
                        RegHit(r, "ch-row-" + cid, () => { selectedChannelId = cid; Channel c = eng.State.Channels.First(x => x.Id == cid); c.Unread = 0; page = "chats"; chatScrollBottom = ch.Kind == "bot" ? 99999f : 0f; }, "打开对话：" + ch.Name);
                    }
                    y += 62;
                }
            }
            else if (page == "sessions")
            {
                var list = eng.VisibleSessions().Where(s => !s.Archived);
                if (ft != "") list = list.Where(s => s.Title.Contains(ft) || s.WorkspaceName.Contains(ft) || s.Agent.Contains(ft) || s.Turns.Any(t => t.Content.Contains(ft)));
                // Group by WorkspaceName (Mira default: By folder)
                var groupsByWs = list.OrderByDescending(s => s.IsPinned).ThenBy(s => s.State == "NeedsYou" ? 0 : s.State == "Running" ? 1 : 2).GroupBy(s => s.WorkspaceName).ToList();
                Kit.Text(g, "按工作区分组  ·  By folder", new RectangleF(view.X + 10, y, view.Width - 20, 24), Theme.F(8f, FontStyle.Bold), Theme.Dim);
                y += 26;

                foreach (var grp in groupsByWs)
                {
                    RectangleF gh = new RectangleF(view.X + 6, y, view.Width - 10, 26);
                    Gfx.Icon(g, "folder", gh.X + 13, gh.Y + 13, 14, Color.FromArgb(224, 164, 44));
                    Kit.Text(g, grp.Key, new RectangleF(gh.X + 26, gh.Y, gh.Width - 60, gh.Height), Theme.F(8.8f, FontStyle.Bold), Theme.Sub);
                    RectangleF plusR = new RectangleF(gh.Right - 24, gh.Y + 2, 22, 22);
                    if (Hov(plusR)) Kit.Win7Selection(g, plusR, true);
                    Gfx.Icon(g, "plus", plusR.X + 11, plusR.Y + 11, 12, Theme.Sub);
                    string wsName = grp.Key;
                    RegHit(plusR, "ws-plus-" + wsName, () => { formWorkspace = wsName; OpenNewSessionModal(); }, "在此工作区新建会话");
                    y += 28;

                    foreach (Session s in grp.ToList())
                    {
                        RectangleF r = new RectangleF(view.X + 2, y, view.Width - 6, 50);
                        if (r.Bottom > view.Y - 10 && r.Top < view.Bottom + 10)
                        {
                            bool inStage = Enumerable.Range(0, LayoutSlotCount(CurGroup.Layout)).Any(i => CurGroup.GetIdAt(i) == s.Id);
                            bool hov = Hov(r);
                            if (inStage && page == "sessions") Kit.Win7Selection(g, r, false);
                            else if (hov) Kit.Win7Selection(g, r, true);
                            else if (inStage) Kit.Win7Selection(g, r, true);

                            // Status dot / icon
                            Color sc = s.Kind == "terminal" ? Color.FromArgb(90, 200, 130) : Theme.StateColor(s.State);
                            if (s.State == "Running")
                            {
                                int alpha = 120 + (int)(100 * Math.Sin(pulse * 2.2f + y * 0.05f));
                                Gfx.FillEllipse(g, r.X + 12, r.Y + 11, 11, 11, Color.FromArgb(Math.Abs(alpha / 2), sc));
                            }
                            Gfx.FillEllipse(g, r.X + 14, r.Y + 13, 7, 7, sc);

                            Kit.Text(g, s.Title, new RectangleF(r.X + 28, r.Y + 4, r.Width - 92, 22), Theme.F(8.8f, s.State == "NeedsYou" ? FontStyle.Bold : FontStyle.Regular), Theme.Ink);
                            string line2 = s.Kind == "terminal" ? "终端 · " + s.WorkspaceName : (s.State == "NeedsYou" ? "● 需要你的回答 · " + s.Agent : s.Agent + " · " + (s.ContextPercent) + "%");
                            Kit.Text(g, line2, new RectangleF(r.X + 28, r.Y + 25, r.Width - 70, 20), Theme.F(7.9f), s.State == "NeedsYou" ? Color.FromArgb(186, 108, 0) : Theme.Sub);
                            if (s.IsPinned) Gfx.Icon(g, "pin", r.Right - 14, r.Y + 15, 11, Theme.Dim);
                            else if (s.QueueItems.Count > 0) Gfx.Pill(g, r.Right - 34, r.Y + 9, "Q" + s.QueueItems.Count, Color.FromArgb(235, 231, 252), Color.FromArgb(90, 75, 170), Color.Empty, Theme.FL(7.5f, FontStyle.Bold));

                            string sid = s.Id;
                            RegHit(r, "sess-row-" + sid, () => SelectSessionInStage(sid), s.WorkspaceName + " · " + s.Agent + " · 右键更多操作", () => OpenSessionContextMenu(s, r));
                        }
                        y += 53;
                    }
                }
                // Footer actions in list
                RectangleF importR = new RectangleF(view.X + 8, y + 8, view.Width - 18, 30);
                Gfx.Button(g, importR, "从 Claude Code / Codex 导入…", Theme.F(8f, FontStyle.Bold), Theme.Dark ? "primary" : "normal", Hov(importR), false);
                RegHit(importR, "sess-import", OpenImportCliModal, "扫描并导入本机 ~/.claude 与 ~/.codex 真实历史会话记录");
            }
            else if (page == "items")
            {
                string[] tabs = { "全部", "待你确认", "进行中", "已完成" };
                float tw = (view.Width - 16) / 4f;
                for (int i = 0; i < tabs.Length; i++)
                {
                    RectangleF tr = new RectangleF(view.X + 8 + i * tw, y, tw, 24);
                    bool on = itemFilter == tabs[i];
                    if (on) Kit.Win7Selection(g, tr, false);
                    Kit.Text(g, tabs[i], tr, Theme.F(8f, on ? FontStyle.Bold : FontStyle.Regular), on ? Theme.Accent : Theme.Sub, StringAlignment.Center);
                    string cap = tabs[i];
                    RegHit(tr, "it-filter-" + cap, () => { itemFilter = cap; listScroll = 0; }, "筛选工作项");
                }
                y += 34;

                IEnumerable<WorkItem> wis = eng.VisibleWorkItems().Where(w => !w.Archived);
                if (itemFilter == "待你确认") wis = wis.Where(w => w.State == "NeedsYou");
                else if (itemFilter == "进行中") wis = wis.Where(w => w.State == "Running");
                else if (itemFilter == "已完成") wis = wis.Where(w => w.State == "Done");
                if (ft != "") wis = wis.Where(w => w.Title.Contains(ft) || w.Goal.Contains(ft));

                foreach (WorkItem wi in wis.ToList())
                {
                    RectangleF r = new RectangleF(view.X + 2, y, view.Width - 6, 64);
                    if (r.Bottom > view.Y - 10 && r.Top < view.Bottom + 10)
                    {
                        bool sel = selectedWorkItemId == wi.Id;
                        if (sel || Hov(r)) Kit.Win7Selection(g, r, sel);
                        Color c = wi.State == "NeedsYou" ? Color.FromArgb(214, 132, 14) : (wi.State == "Done" ? Color.FromArgb(42, 150, 80) : Theme.Accent);
                        Gfx.FillEllipse(g, r.X + 13, r.Y + 15, 8, 8, c);
                        Kit.Text(g, wi.Title, new RectangleF(r.X + 28, r.Y + 6, r.Width - 40, 22), Theme.F(9f, FontStyle.Bold), Theme.Ink);
                        Kit.Text(g, "目标：" + wi.Goal, new RectangleF(r.X + 28, r.Y + 27, r.Width - 38, 18), Theme.F(8f), Theme.Sub);
                        Gfx.Progress(g, new RectangleF(r.X + 28, r.Y + 50, r.Width - 104, 6), wi.Progress / 100f, c);
                        Kit.Text(g, wi.Progress + "%", new RectangleF(r.Right - 66, r.Y + 41, 54, 20), Theme.FL(8f, FontStyle.Bold), Theme.Sub, StringAlignment.Far);
                        string wid = wi.Id;
                        RegHit(r, "wi-row-" + wid, () => { selectedWorkItemId = wid; page = "items"; }, "查看工作项详情");
                    }
                    y += 68;
                }
            }
            else if (page == "library")
            {
                string[] kinds = { "全部", "文档", "表格", "报告" };
                float kx = view.X + 6;
                foreach (string k in kinds)
                {
                    string ks = k;
                    SizeF sz = Gfx.Measure(g, k, Theme.F(8f));
                    RectangleF kr = new RectangleF(kx, y, sz.Width + 18, 23);
                    bool on = libraryKindFilter == k;
                    Kit.FillRR(g, kr, 11, on ? Theme.Accent : Theme.PanelAlt);
                    Kit.Text(g, k, kr, Theme.F(8f, on ? FontStyle.Bold : FontStyle.Regular), on ? Color.White : Theme.Sub, StringAlignment.Center);
                    RegHit(kr, "lib-k-" + ks, () => { libraryKindFilter = ks; listScroll = 0; }, "按类型筛选资料");
                    kx += kr.Width + 5;
                }
                y += 34;
                IEnumerable<LibraryItem> libs = eng.State.Library;
                if (libraryKindFilter != "全部") libs = libs.Where(l => l.Kind == libraryKindFilter);
                if (ft != "") libs = libs.Where(l => l.Title.Contains(ft) || l.Content.Contains(ft));
                foreach (LibraryItem lib in libs.ToList())
                {
                    RectangleF r = new RectangleF(view.X + 2, y, view.Width - 6, 52);
                    if (r.Bottom > view.Y - 10 && r.Top < view.Bottom + 10)
                    {
                        if (Hov(r)) Kit.Win7Selection(g, r, true);
                        Kit.FillRR(g, new RectangleF(r.X + 10, r.Y + 11, 30, 30), 5, lib.AccentColor);
                        Gfx.Icon(g, lib.Kind == "表格" ? "grid" : lib.Kind == "日志" ? "terminal" : "file", r.X + 25, r.Y + 26, 16, Color.White);
                        Kit.Text(g, lib.Title, new RectangleF(r.X + 48, r.Y + 5, r.Width - 58, 24), Theme.F(8.7f, FontStyle.Bold), Theme.Ink);
                        Kit.Text(g, $"{lib.Kind} · {lib.Author} · {lib.SizeText}", new RectangleF(r.X + 48, r.Y + 28, r.Width - 58, 20), Theme.F(7.8f), Theme.Sub);
                        string lid = lib.Id;
                        RegHit(r, "lib-row-" + lid, () => { LibraryItem target = eng.GetLibraryItem(lid); if (target != null) OpenDocumentInPanel(target); }, "在右侧文档栏打开（不会遮挡会话）", () => OpenLibraryContextMenu(lib, r));
                    }
                    y += 56;
                }
            }
            else if (page == "workspaces")
            {
                Kit.Text(g, "已添加的工作区", new RectangleF(view.X + 10, y, view.Width - 20, 26), Theme.F(8f, FontStyle.Bold), Theme.Dim);
                y += 28;
                List<string> realWs = eng.State.WorkspacePaths.Where(System.IO.Directory.Exists).ToList();
                if (realWs.Count == 0) realWs.Add(SeedData.DefaultWorkspacePath());
                string[] wsNames = realWs.Select(p => new System.IO.DirectoryInfo(p).Name).Distinct().ToArray();
                foreach (string wn in wsNames)
                {
                    RectangleF r = new RectangleF(view.X + 2, y, view.Width - 6, 46);
                    bool sel = formWorkspace == wn;
                    if (sel) Kit.Win7Selection(g, r, false); else if (Hov(r)) Kit.Win7Selection(g, r, true);
                    Gfx.Icon(g, "folder", r.X + 20, r.Y + 23, 17, Color.FromArgb(226, 170, 52));
                    Kit.Text(g, wn, new RectangleF(r.X + 38, r.Y + 4, r.Width - 48, 22), Theme.F(9f, FontStyle.Bold), Theme.Ink);
                    int cnt = eng.State.Sessions.Count(s => s.WorkspaceName == wn && !s.Archived);
                    Kit.Text(g, cnt + " 个会话", new RectangleF(r.X + 38, r.Y + 23, r.Width - 48, 20), Theme.F(7.8f), Theme.Sub);
                    string cap = wn;
                    RegHit(r, "wspick-" + cap, () => { formWorkspace = cap; Toast("当前目标工作区设为 " + cap + "（新建会话默认使用）"); }, "设为默认工作区（用于新建会话）");
                    y += 50;
                }
                y += 12;
                Kit.Text(g, "本机磁盘（实时）", new RectangleF(view.X + 10, y, view.Width - 20, 24), Theme.F(8f, FontStyle.Bold), Theme.Dim);
                y += 26;
                RectangleF realR = new RectangleF(view.X + 2, y, view.Width - 6, 54);
                Kit.Win7Selection(g, realR, true);
                Gfx.Icon(g, "device", realR.X + 20, realR.Y + 24, 17, Theme.Accent);
                Kit.Text(g, System.IO.Path.GetFileName(eng.ActiveFolder.TrimEnd('\\')), new RectangleF(realR.X + 38, realR.Y + 6, realR.Width - 48, 22), Theme.F(9f, FontStyle.Bold), Theme.Ink);
                Kit.Text(g, eng.ActiveFolder.Length > 24 ? "…" + eng.ActiveFolder.Substring(eng.ActiveFolder.Length - 23) : eng.ActiveFolder, new RectangleF(realR.X + 38, realR.Y + 27, realR.Width - 48, 22), Theme.Mono(7.2f), Theme.Sub);
                RegHit(realR, "ws-real-folder", () => { wsTab = "files"; }, "当前正在浏览的真实本机目录（文件与 Git 页签见右侧）");
                y += 62;
                RectangleF addFolder = new RectangleF(view.X + 8, y, view.Width - 20, 30);
                Gfx.Button(g, addFolder, "添加本机文件夹…", Theme.F(8.5f), "normal", Hov(addFolder), false);
                RegHit(addFolder, "ws-add-real", PickFolderDialog, "使用 Windows 文件夹选择对话框添加目录");
            }
            else if (page == "members")
            {
                RectangleF nowR = new RectangleF(view.X + 2, y, view.Width - 6, 42);
                if (Hov(nowR)) Kit.Win7Selection(g, nowR, true);
                Gfx.Icon(g, "clock", nowR.X + 20, nowR.Y + 21, 16, Theme.Accent);
                Kit.Text(g, "Now · 谁正在做什么", new RectangleF(nowR.X + 38, nowR.Y, nowR.Width - 48, nowR.Height), Theme.F(9f, FontStyle.Bold), Theme.Ink);
                RegHit(nowR, "mem-now", () => { selectedMemberId = ""; membersTab = "assistants"; }, "查看所有助手实时动态");
                y += 48;
                Kit.Text(g, $"助手 ({eng.State.Assistants.Count})", new RectangleF(view.X + 10, y, view.Width - 20, 24), Theme.F(8f, FontStyle.Bold), Theme.Dim);
                y += 26;
                foreach (Assistant a in eng.State.Assistants)
                {
                    if (ft != "" && !a.Name.Contains(ft) && !a.Job.Contains(ft)) continue;
                    RectangleF r = new RectangleF(view.X + 2, y, view.Width - 6, 56);
                    bool sel = selectedMemberId == a.Id && membersTab == "assistants";
                    if (sel || Hov(r)) Kit.Win7Selection(g, r, sel || Hov(r));
                    if (a.IsBot) Gfx.Mascot(g, new RectangleF(r.X + 9, r.Y + 11, 32, 31), "running");
                    else Kit.Avatar(g, new RectangleF(r.X + 10, r.Y + 11, 32, 32), a.Name, a.AccentColor, true);
                    Kit.Text(g, a.Name, new RectangleF(r.X + 50, r.Y + 6, r.Width - 60, 22), Theme.F(9.2f, FontStyle.Bold), Theme.Ink);
                    Color stCol = a.StatusText.StartsWith("待你") ? Color.FromArgb(210, 124, 0) : (a.ActiveCount > 0 ? Color.FromArgb(40, 150, 80) : Theme.Dim);
                    Kit.Text(g, a.StatusText, new RectangleF(r.X + 50, r.Y + 28, r.Width - 60, 22), Theme.F(8f), stCol);
                    string aid = a.Id;
                    RegHit(r, "mem-row-" + aid, () => { selectedMemberId = aid; membersTab = "assistants"; page = "members"; }, a.Job);
                    y += 60;
                }
                y += 8;
                Kit.Text(g, "成员 (1)", new RectangleF(view.X + 10, y, view.Width - 20, 24), Theme.F(8f, FontStyle.Bold), Theme.Dim);
                y += 26;
                RectangleF uR = new RectangleF(view.X + 2, y, view.Width - 6, 46);
                Kit.Avatar(g, new RectangleF(uR.X + 10, uR.Y + 7, 32, 32), "我", Theme.MetroTeal, false);
                Kit.Text(g, "你 (工作站所有者)", new RectangleF(uR.X + 50, uR.Y + 3, uR.Width - 60, 22), Theme.F(9f, FontStyle.Bold), Theme.Ink);
                Kit.Text(g, "Owner · 拥有全部权限", new RectangleF(uR.X + 50, uR.Y + 23, uR.Width - 60, 20), Theme.F(7.8f), Theme.Sub);
            }
            else if (page == "automations")
            {
                Kit.Text(g, "定时触发的提示词（定时计划）", new RectangleF(view.X + 10, y, view.Width - 20, 26), Theme.F(8f, FontStyle.Bold), Theme.Dim);
                y += 30;
                foreach (Automation au in eng.State.Automations)
                {
                    if (ft != "" && !au.Name.Contains(ft) && !au.Prompt.Contains(ft)) continue;
                    RectangleF r = new RectangleF(view.X + 2, y, view.Width - 6, 58);
                    bool sel = selectedAutomationId == au.Id;
                    if (sel || Hov(r)) Kit.Win7Selection(g, r, sel || Hov(r));
                    Gfx.FillEllipse(g, r.X + 15, r.Y + 18, 8, 8, au.Enabled ? Color.FromArgb(40, 164, 92) : Color.FromArgb(170, 174, 182));
                    Kit.Text(g, au.Name, new RectangleF(r.X + 30, r.Y + 6, r.Width - 42, 24), Theme.F(9.2f, FontStyle.Bold), Theme.Ink);
                    Kit.Text(g, au.Schedule + " · 已运行 " + au.RunCount + " 次", new RectangleF(r.X + 30, r.Y + 31, r.Width - 42, 22), Theme.F(8f), Theme.Sub);
                    string aid = au.Id;
                    RegHit(r, "au-row-" + aid, () => selectedAutomationId = aid, "查看自动化详情");
                    y += 62;
                }
            }
            else if (page == "getstarted")
            {
                string[] names = { "01  安装首选 Agents", "02  连接模型与额度", "03  选择场景与起步方式" };
                string[] descs = { "Claude Code / Codex / DSH", "本机账号 / API Key / BTX 点数", "Messages 派单 或 Sessions 驾驶" };
                bool[] dones = { eng.State.InstalledClaude || eng.State.InstalledCodex, true, eng.State.GetStartedStep >= 3 };
                for (int i = 0; i < 3; i++)
                {
                    RectangleF r = new RectangleF(view.X + 2, y, view.Width - 6, 64);
                    bool sel = getStartedFocusStep == i;
                    if (sel || Hov(r)) Kit.Win7Selection(g, r, sel || Hov(r));
                    if (dones[i]) { Gfx.FillEllipse(g, r.X + 11, r.Y + 15, 20, 20, Color.FromArgb(38, 152, 84)); Gfx.Icon(g, "check", r.X + 21, r.Y + 25, 13, Color.White); }
                    else { Kit.FillRR(g, new RectangleF(r.X + 11, r.Y + 15, 20, 20), 10, Theme.Accent); Kit.Text(g, (i + 1).ToString(), new RectangleF(r.X + 11, r.Y + 15, 20, 20), Theme.FL(9f, FontStyle.Bold), Color.White, StringAlignment.Center); }
                    Kit.Text(g, names[i], new RectangleF(r.X + 40, r.Y + 8, r.Width - 50, 24), Theme.F(9.2f, FontStyle.Bold), Theme.Ink);
                    Kit.Text(g, descs[i], new RectangleF(r.X + 40, r.Y + 33, r.Width - 50, 22), Theme.F(8f), Theme.Sub);
                    int idx = i;
                    RegHit(r, "gs-step-" + i, () => getStartedFocusStep = idx, "跳转到第 " + (i + 1) + " 步");
                    y += 70;
                }
            }

            return Math.Max(0, y - startY - view.Height + 8);
        }

        public void DrawInputFrame(Graphics g, RectangleF r, bool focused)
        {
            if (focused)
                Kit.DrawRR(g, new RectangleF(r.X - 2, r.Y - 2, r.Width + 4, r.Height + 4), 5, Color.FromArgb(85, 120, 195, 250), 2f);
            Kit.FillRR(g, r, 3.5f, Theme.InputBg);
            Kit.DrawRR(g, r, 3.5f, focused ? Color.FromArgb(90, 148, 210) : Color.FromArgb(158, 174, 194), 1f);
            Kit.Line(g, r.X + 3, r.Y + 1, r.Right - 3, r.Y + 1, Theme.Dark ? Color.FromArgb(24, 26, 34) : Color.FromArgb(226, 232, 238), 1f);
        }

        public void PickFolderDialog()
        {
            using (FolderBrowserDialog fbd = new FolderBrowserDialog())
            {
                fbd.Description = "选择要添加为工作区 / 浏览的本机文件夹";
                fbd.SelectedPath = eng.ActiveFolder;
                if (fbd.ShowDialog(this) == DialogResult.OK)
                {
                    eng.LoadFolder(fbd.SelectedPath);
                    formWorkspace = System.IO.Path.GetFileName(fbd.SelectedPath.TrimEnd('\\'));
                    Navigate("workspaces");
                    wsTab = "files";
                    Toast("已加载本机文件夹：" + fbd.SelectedPath);
                }
            }
        }
    }
}
