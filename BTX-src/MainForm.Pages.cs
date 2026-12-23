using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace BTX
{
    public partial class MainForm
    {
        public string librarySelectedId = "lib1";
        public string selectedFilePath = "";
        public HashSet<string> formSkills = new HashSet<string> { "代码重构", "单元测试" };
        public string pendingAssignAssistantId = "";
        public int RunningCount => eng.RunningCount;
        public int NeedsYouCount => eng.NeedsYouCount;
        public int ActiveWorkItemCount => eng.ActiveWorkItemCount;

        // ================= 1. Work items page =================
        private void DrawWorkItemsPage(Graphics g, RectangleF r)
        {
            Kit.Paper(g, r);
            RectangleF head = new RectangleF(r.X + 20, r.Y + 16, r.Width - 40, 42);
            Kit.Text(g, "工作项 Work items", head, Theme.F(15f, FontStyle.Bold), Theme.Ink);
            Kit.Text(g, "团队与 BTX Bot 正在跟进的事 · 按目标聚合，向下可直达执行会话", new RectangleF(r.X + 20, head.Bottom - 4, r.Width - 40, 24), Theme.F(8.8f), Theme.Sub);

            // Win8 Metro summary tiles
            float ty = head.Bottom + 34;
            float tw = (r.Width - 40 - 24) / 4f;
            int nNeed = eng.State.WorkItems.Count(w => !w.Archived && w.State == "NeedsYou");
            int nRun = eng.State.WorkItems.Count(w => !w.Archived && w.State == "Running");
            int nDone = eng.State.WorkItems.Count(w => !w.Archived && w.State == "Done");
            int nGoals = eng.State.WorkItems.Where(w => !w.Archived).Select(w => w.Goal).Distinct().Count();
            DrawMiniMetroTile(g, new RectangleF(r.X + 20, ty, tw, 88), "待我确认", nNeed.ToString(), "点击筛选阻塞项", Theme.MetroAmber, () => itemFilter = itemFilter == "待我确认" ? "全部" : "待我确认");
            DrawMiniMetroTile(g, new RectangleF(r.X + 20 + (tw + 8), ty, tw, 88), "正在推进", nRun.ToString(), "助手在会话中执行", Theme.Accent, () => itemFilter = itemFilter == "进行中" ? "全部" : "进行中");
            DrawMiniMetroTile(g, new RectangleF(r.X + 20 + 2 * (tw + 8), ty, tw, 88), "已完成交付", nDone.ToString(), "成果已归档", Theme.MetroGreen, () => itemFilter = itemFilter == "已完成" ? "全部" : "已完成");
            DrawMiniMetroTile(g, new RectangleF(r.X + 20 + 3 * (tw + 8), ty, tw, 88), "活跃目标", nGoals.ToString(), "Goals 驱动的工作", Theme.MetroPurple, () => itemsByGoal = !itemsByGoal);

            // Toolbar row
            float by = ty + 102;
            string[] ftabs = { "全部", "待我确认", "进行中", "已完成", "已归档" };
            float fx = r.X + 20;
            foreach (string t in ftabs)
            {
                float w = Gfx.Measure(g, t, Theme.F(8.5f)).Width + 24;
                RectangleF chip = new RectangleF(fx, by, w, 28);
                bool on = itemFilter == t;
                Gfx.Button(g, chip, t, Theme.F(8.5f, on ? FontStyle.Bold : FontStyle.Regular), on ? "primary" : "normal", Hov(chip), false);
                string tc = t;
                RegHit(chip, "wip-ftab-" + t, () => { itemFilter = tc; pageScroll = 0; }, "筛选工作项");
                fx += w + 6;
            }
            RectangleF grpBtn = new RectangleF(r.Right - 300, by, 138, 28);
            Gfx.Button(g, grpBtn, itemsByGoal ? "按目标分组：开" : "按工作项平铺", Theme.F(8.2f), "normal", Hov(grpBtn), false);
            RegHit(grpBtn, "wip-bygoal", () => itemsByGoal = !itemsByGoal, "切换 List by：By goal / By work item（Mira 右侧栏同样支持）");
            RectangleF handBtn = new RectangleF(r.Right - 154, by, 134, 28);
            Gfx.Button(g, handBtn, "交给 BTX Bot", Theme.F(8.5f, FontStyle.Bold), "primary", Hov(handBtn), false);
            RegHit(handBtn, "wip-hand-bot", () => OpenNewSessionModal(), "创建目标并交给 BTX Bot 拆解");

            // Content area split: list left (60%), detail right (40%)
            RectangleF contentR = new RectangleF(r.X + 20, by + 40, r.Width - 40, r.Bottom - (by + 40) - 16);
            float detailW = Math.Max(280, contentR.Width * 0.38f);
            RectangleF listR = new RectangleF(contentR.X, contentR.Y, contentR.Width - detailW - 14, contentR.Height);
            RectangleF detR = new RectangleF(listR.Right + 14, contentR.Y, detailW, contentR.Height);

            DrawWorkItemCardsList(g, listR);
            DrawWorkItemDetail(g, detR);
        }

        private void DrawWorkItemCardsList(Graphics g, RectangleF r)
        {
            IEnumerable<WorkItem> src = eng.State.WorkItems;
            if (itemFilter == "已归档") src = src.Where(w => w.Archived);
            else
            {
                src = src.Where(w => !w.Archived);
                if (itemFilter == "待我确认") src = src.Where(w => w.State == "NeedsYou");
                else if (itemFilter == "进行中") src = src.Where(w => w.State == "Running");
                else if (itemFilter == "已完成") src = src.Where(w => w.State == "Done");
            }

            var ordered = itemsByGoal ? src.OrderByDescending(w => w.State == "NeedsYou").ThenBy(w => w.Goal).ToList() : src.OrderByDescending(w => w.State == "NeedsYou").ToList();

            // Simple virtual list with measured heights
            float totalH = 0;
            string lastGoal = "\0";
            List<Tuple<string, object, float>> blocks = new List<Tuple<string, object, float>>();
            foreach (WorkItem w in ordered)
            {
                if (itemsByGoal && w.Goal != lastGoal) { blocks.Add(Tuple.Create("goal", (object)w.Goal, 36f)); totalH += 36; lastGoal = w.Goal; }
                blocks.Add(Tuple.Create("card", (object)w, 112f)); totalH += 120;
            }
            float maxS = Math.Max(0, totalH - r.Height);
            pageScroll = Math.Max(0, Math.Min(pageScroll, maxS));
            float y = r.Y - pageScroll;

            System.Drawing.Region oldC = g.Clip;
            using (GraphicsPath cp = Gfx.RR(r, 0)) g.SetClip(cp);
            foreach (var b in blocks)
            {
                if (b.Item1 == "goal")
                {
                    if (y + 34 > r.Y - 20 && y < r.Bottom + 20)
                    {
                        RectangleF gr = new RectangleF(r.X, y, r.Width - 6, 32);
                        Kit.FillGrad(g, gr, 5, Theme.Dark ? Color.FromArgb(50, 62, 84) : Color.FromArgb(231, 240, 252), Theme.Dark ? Color.FromArgb(40, 50, 68) : Color.FromArgb(214, 229, 249));
                        Kit.DrawRR(g, gr, 5, Color.FromArgb(172, 200, 232), 1f);
                        Gfx.Icon(g, "spark", gr.X + 16, gr.Y + 16, 14, Theme.Accent);
                        Kit.Text(g, "目标：" + b.Item2, new RectangleF(gr.X + 30, gr.Y, gr.Width - 150, gr.Height), Theme.F(9f, FontStyle.Bold), Theme.Ink);
                        int cnt = ordered.Count(w => w.Goal == (string)b.Item2 && w.State != "Done");
                        Kit.Text(g, cnt + " 项未完成", new RectangleF(gr.Right - 110, gr.Y, 98, gr.Height), Theme.F(8f), Theme.Sub, StringAlignment.Far);
                    }
                    y += b.Item3;
                }
                else
                {
                    WorkItem wi = (WorkItem)b.Item2;
                    if (y + 110 > r.Y - 20 && y < r.Bottom + 20)
                        DrawWorkItemCard(g, wi, new RectangleF(r.X, y, r.Width - 10, 110));
                    y += b.Item3;
                }
            }
            g.Clip = oldC;
        }

        private void DrawWorkItemCard(Graphics g, WorkItem wi, RectangleF r)
        {
            bool sel = selectedWorkItemId == wi.Id;
            bool hov = Hov(r);
            Kit.FillRR(g, r, 8, Theme.Panel);
            Kit.DrawRR(g, r, 8, sel ? Theme.Accent : (wi.State == "NeedsYou" ? Color.FromArgb(220, 172, 88) : (hov ? Color.FromArgb(150, 182, 224) : Theme.Border)), sel ? 1.6f : 1f);

            // Left color bar & state
            Color sc = wi.State == "NeedsYou" ? Color.FromArgb(214, 126, 12) : (wi.State == "Done" ? Theme.MetroGreen : Theme.Accent);
            Kit.FillRR(g, new RectangleF(r.X, r.Y + 12, 4, r.Height - 24), 2, sc);
            string stKey = wi.State == "NeedsYou" ? "NeedsYou" : (wi.State == "Done" ? "Done" : "Running");
            Kit.StatePill(g, r.Right - 90, r.Y + 12, stKey, true);

            Kit.Text(g, wi.Title, new RectangleF(r.X + 16, r.Y + 8, r.Width - 112, 26), Theme.F(10f, FontStyle.Bold), Theme.Ink);
            Kit.Text(g, "目标：" + wi.Goal + "   ·   发起人：" + wi.CreatedBy + "  " + wi.TimeText, new RectangleF(r.X + 16, r.Y + 34, r.Width - 32, 20), Theme.F(8f), Theme.Sub);

            // Assignee pills
            float ax = r.X + 16;
            foreach (string an in wi.Assignees.Take(3))
            {
                Assistant a = eng.State.Assistants.FirstOrDefault(x => x.Name == an);
                Color ac = a != null ? a.AccentColor : Theme.MetroTeal;
                RectangleF tag = new RectangleF(ax, r.Y + 57, Math.Min(130, Gfx.Measure(g, an, Theme.F(7.8f)).Width + 34), 22);
                Kit.FillRR(g, tag, 11, Color.FromArgb(Theme.Dark ? 56 : 238, Theme.Dark ? 66 : 245, Theme.Dark ? 84 : 252));
                Gfx.FillEllipse(g, tag.X + 7, tag.Y + 7, 8, 8, ac);
                Kit.Text(g, an, new RectangleF(tag.X + 18, tag.Y, tag.Width - 20, 22), Theme.F(7.8f), Theme.Ink);
                ax += tag.Width + 6;
            }
            Gfx.Progress(g, new RectangleF(r.X + 16, r.Bottom - 16, r.Width - 210, 6), wi.Progress / 100f, sc);

            // Action buttons
            RectangleF openS = new RectangleF(r.Right - 186, r.Bottom - 34, 82, 26);
            Gfx.Button(g, openS, "打开会话", Theme.F(7.8f), "normal", Hov(openS), false);
            string sid = wi.SessionIds.Count > 0 ? wi.SessionIds[0] : "";
            RegHit(openS, "wicard-open-" + wi.Id, () => { if (sid != "") SelectSessionInStage(sid); else eng.HandToBot(wi.Title, "c0"); });

            RectangleF archB = new RectangleF(r.Right - 96, r.Bottom - 34, 82, 26);
            Gfx.Button(g, archB, wi.Archived ? "恢复" : "归档", Theme.F(7.8f), "flat", Hov(archB), false);
            string wid = wi.Id;
            RegHit(archB, "wicard-arch-" + wi.Id, () => { WorkItem target = eng.GetWorkItem(wid); if (target != null) { target.Archived = !target.Archived; eng.Save(); } });
            RegHit(new RectangleF(r.X + 6, r.Y + 2, r.Width - 198, 78), "wicard-sel-" + wi.Id, () => selectedWorkItemId = wid, "选中查看右侧讨论详情");
        }

        private void DrawWorkItemDetail(Graphics g, RectangleF r)
        {
            WorkItem wi = eng.GetWorkItem(selectedWorkItemId) ?? eng.State.WorkItems.FirstOrDefault(w => !w.Archived);
            Kit.FillRR(g, r, 8, Theme.Panel);
            Kit.DrawRR(g, r, 8, Theme.Border, 1f);
            if (wi == null) { Kit.Text(g, "选择一个工作项查看详情", r, Theme.F(9f), Theme.Sub, StringAlignment.Center); return; }

            Kit.Text(g, "工作项详情 · #" + wi.Id.Substring(0, Math.Min(6, wi.Id.Length)), new RectangleF(r.X + 14, r.Y + 8, r.Width - 28, 22), Theme.F(8f, FontStyle.Bold), Theme.Sub);
            float y = r.Y + 34;
            Kit.Text(g, wi.Title, new RectangleF(r.X + 14, y, r.Width - 28, 52), Theme.F(11f, FontStyle.Bold), Theme.Ink, StringAlignment.Near, StringAlignment.Near, true);
            y += 56;
            Kit.Text(g, "归属目标：" + wi.Goal, new RectangleF(r.X + 14, y, r.Width - 28, 24), Theme.F(8.5f), Theme.Accent);
            y += 28;
            Gfx.Progress(g, new RectangleF(r.X + 14, y, r.Width - 88, 8), wi.Progress / 100f, wi.State == "Done" ? Theme.MetroGreen : Theme.Accent);
            Kit.Text(g, wi.Progress + "%", new RectangleF(r.Right - 66, y - 8, 52, 24), Theme.FL(9f, FontStyle.Bold), Theme.Sub, StringAlignment.Far);
            y += 22;

            // Discussion / rounds (Mira: open item shows discussion, assistant rounds & results)
            Kit.Text(g, "讨论与执行轮次", new RectangleF(r.X + 14, y, r.Width - 28, 24), Theme.F(8.8f, FontStyle.Bold), Theme.Ink);
            y += 28;
            RectangleF notesBox = new RectangleF(r.X + 12, y, r.Width - 24, Math.Max(80, r.Bottom - y - 62));
            Kit.FillRR(g, notesBox, 5, Theme.CardSoft);
            System.Drawing.Region oc = g.Clip; using (GraphicsPath cp = Gfx.RR(notesBox, 4)) g.SetClip(cp);
            float ny = notesBox.Y + 10;
            List<TurnItem> notes = wi.Notes.Count > 0 ? wi.Notes : new List<TurnItem> { TurnItem.Of("user", wi.CreatedBy, "请跟进并交付结果：" + wi.Title), TurnItem.Of("assistant", string.Join("、", wi.Assignees.ToArray()), wi.State == "Done" ? "工作已完成，产物与变更已同步到资料库，可随时打开关联会话复核。" : (wi.State == "NeedsYou" ? "在关键修改前暂停，等待你在下方会话中确认权限。" : "正在按计划推进，每一轮工具调用与测试结果都记录在关联会话里。")) };
            foreach (TurnItem n in notes.Take(5))
            {
                if (ny > notesBox.Bottom) break;
                Kit.Text(g, n.Title + " · " + n.TimeText, new RectangleF(notesBox.X + 10, ny, notesBox.Width - 20, 20), Theme.F(7.8f, FontStyle.Bold), Theme.Accent);
                float th = WrapMeasure(g, n.Content, Theme.F(8.2f), notesBox.Width - 22).Height;
                Kit.Text(g, n.Content, new RectangleF(notesBox.X + 10, ny + 20, notesBox.Width - 20, th + 6), Theme.F(8.2f), Theme.Ink, StringAlignment.Near, StringAlignment.Near, true);
                ny += th + 36;
            }
            g.Clip = oc;

            // Bottom actions
            RectangleF fBtn = new RectangleF(r.X + 12, r.Bottom - 46, (r.Width - 34) / 2f, 32);
            Gfx.Button(g, fBtn, "交给 BTX Bot", Theme.F(8.3f, FontStyle.Bold), "primary", Hov(fBtn), false);
            string wid = wi.Id;
            RegHit(fBtn, "wi-det-bot-" + wi.Id, () =>
            {
                WorkItem target = eng.GetWorkItem(wid);
                if (target != null)
                {
                    eng.HandToBot("继续跟进工作项「" + target.Title + "」，推进剩余部分并汇总结果", "c0");
                    Navigate("chats"); selectedChannelId = "c0";
                }
            });
            RectangleF hBtn = new RectangleF(fBtn.Right + 10, r.Bottom - 46, fBtn.Width, 32);
            Gfx.Button(g, hBtn, "自己开会话做", Theme.F(8.3f), "normal", Hov(hBtn), false);
            RegHit(hBtn, "wi-det-self-" + wi.Id, () => { WorkItem target = eng.GetWorkItem(wid); formPrompt = target != null ? target.Title : ""; OpenNewSessionModal(); });
        }

        // ================= 2. Library page =================
        private void DrawLibraryPage(Graphics g, RectangleF r)
        {
            Kit.Paper(g, r);
            Kit.Text(g, "资料库 Library", new RectangleF(r.X + 20, r.Y + 12, 280, 34), Theme.F(15f, FontStyle.Bold), Theme.Ink);
            Kit.Text(g, "空间中的页面、表格与文件 —— 包含 Agent 会话交付的成果（交付物自动沉淀到 Library）", new RectangleF(r.X + 20, r.Y + 44, r.Width - 260, 22), Theme.F(8.5f), Theme.Sub);

            // View toggle (Win8 Tiles vs Win7 Details)
            RectangleF v2 = new RectangleF(r.Right - 114, r.Y + 16, 96, 28);
            RectangleF v1 = new RectangleF(v2.X - 104, r.Y + 16, 96, 28);
            Gfx.Button(g, v1, "磁贴视图", Theme.F(8.5f), libraryView == 0 ? "primary" : "normal", Hov(v1), false);
            Gfx.Button(g, v2, "列表视图", Theme.F(8.5f), libraryView == 1 ? "primary" : "normal", Hov(v2), false);
            RegHit(v1, "lib-view-tiles", () => libraryView = 0, "Win8 Metro 磁贴视图");
            RegHit(v2, "lib-view-list", () => libraryView = 1, "Win7 资源管理器详细信息视图");
            RectangleF newNote = new RectangleF(v1.X - 92, r.Y + 16, 84, 28);
            Gfx.Button(g, newNote, "+ 笔记", Theme.F(8.3f), "normal", Hov(newNote), false);
            RegHit(newNote, "lib-new-note", () => HandleListPlus("library"));

            // Kind filter pills
            string[] kinds = { "全部", "文档", "表格", "配置", "报告", "日志" };
            float kx = r.X + 20, ky = r.Y + 76;
            foreach (string k in kinds)
            {
                float w = Gfx.Measure(g, k, Theme.F(8.5f)).Width + 28;
                RectangleF chip = new RectangleF(kx, ky, w, 26);
                bool on = libraryKindFilter == k;
                Kit.FillRR(g, chip, 13, on ? Theme.Accent : Theme.Panel);
                Kit.DrawRR(g, chip, 13, on ? Theme.Accent : Theme.Border, 1f);
                Kit.Text(g, k, chip, Theme.F(8.5f, on ? FontStyle.Bold : FontStyle.Regular), on ? Color.White : Theme.Sub, StringAlignment.Center);
                string kc = k;
                RegHit(chip, "lib-kind-" + k, () => libraryKindFilter = kc, "筛选 " + k);
                kx += w + 8;
            }

            IEnumerable<LibraryItem> items = eng.State.Library;
            if (libraryKindFilter != "全部") items = items.Where(l => l.Kind == libraryKindFilter);
            List<LibraryItem> list = items.ToList();

            RectangleF area = new RectangleF(r.X + 20, ky + 38, r.Width - 40, r.Bottom - (ky + 38) - 16);
            if (libraryView == 0)
            {
                // Win8 Metro tile mosaic (varied 2x1 wide tiles + 1x1 square tiles)
                int simCol = 0, simRows = list.Count == 0 ? 1 : 1;
                for (int i = 0; i < list.Count; i++)
                {
                    int spn = (i % 5 == 0 || list[i].Kind == "表格") ? 2 : 1;
                    if (simCol + spn > 4) { simCol = 0; simRows++; }
                    simCol += spn;
                    if (simCol >= 4) { simCol = 0; simRows++; }
                }
                if (simCol == 0 && list.Count > 0) simRows--;
                float twW = (area.Width - 36) / 4f;
                float twFit = (area.Height - (simRows - 1) * 12) / simRows;
                float tw = Math.Max(170, Math.Min(twW, twFit));
                if (twFit < 170) tw = Math.Min(twW, 310);
                float x = area.X, y = area.Y;
                float rowH = tw + 12;
                int col = 0;
                System.Drawing.Region oc = g.Clip;
                using (GraphicsPath cp = Gfx.RR(area, 0)) g.SetClip(cp);
                float totalBottom = area.Y;
                for (int i = 0; i < list.Count; i++)
                {
                    LibraryItem lib = list[i];
                    bool wide = i % 5 == 0 || lib.Kind == "表格";
                    int span = wide ? 2 : 1;
                    if (col + span > 4) { col = 0; y += rowH; }
                    float wTile = tw * span + 10 * (span - 1);
                    RectangleF tr = new RectangleF(x + col * (tw + 10), y - pageScroll, wTile, tw);
                    if (tr.Bottom > area.Y - 20 && tr.Top < area.Bottom + 20)
                        DrawLibraryMetroTile(g, lib, tr, wide);
                    totalBottom = Math.Max(totalBottom, tr.Bottom + pageScroll);
                    col += span;
                    if (col >= 4) { col = 0; y += rowH; }
                }
                g.Clip = oc;
                pageScroll = Math.Max(0, Math.Min(pageScroll, Math.Max(0, totalBottom - area.Bottom + 20)));
            }
            else
            {
                // Win7 Explorer Details + Preview pane
                float previewW = Math.Max(260, area.Width * 0.34f);
                RectangleF listBox = new RectangleF(area.X, area.Y, area.Width - previewW - 12, area.Height);
                RectangleF prevBox = new RectangleF(listBox.Right + 12, area.Y, previewW, area.Height);
                Kit.FillRR(g, listBox, 4, Theme.Panel);
                Kit.DrawRR(g, listBox, 4, Theme.Border, 1f);

                float wName = listBox.Width * 0.44f;
                float[] ws = { wName, listBox.Width * 0.14f, listBox.Width * 0.17f, listBox.Width * 0.15f, listBox.Width * 0.10f };
                string[] cols = { "名称", "类型", "作者", "修改日期", "大小" };
                Kit.ExplorerHeader(g, new RectangleF(listBox.X + 1, listBox.Y + 1, listBox.Width - 2, 26), cols, ws);

                float ry = listBox.Y + 28;
                foreach (LibraryItem lib in list)
                {
                    RectangleF row = new RectangleF(listBox.X + 1, ry, listBox.Width - 2, 34);
                    bool sel = librarySelectedId == lib.Id;
                    if (sel) Kit.Win7Selection(g, row, false);
                    else if (Hov(row)) Kit.Win7Selection(g, row, true);
                    Gfx.FillEllipse(g, row.X + 12, row.Y + 10, 14, 14, lib.AccentColor);
                    Gfx.Icon(g, "file", row.X + 19, row.Y + 17, 10, Color.White);
                    Kit.Text(g, lib.Title, new RectangleF(row.X + 34, row.Y, wName - 36, row.Height), Theme.F(8.5f, sel ? FontStyle.Bold : FontStyle.Regular), Theme.Ink);
                    Kit.Text(g, lib.Kind, new RectangleF(row.X + wName, row.Y, ws[1] - 4, row.Height), Theme.F(8.2f), Theme.Sub);
                    Kit.Text(g, lib.Author, new RectangleF(row.X + ws[0] + ws[1], row.Y, ws[2] - 4, row.Height), Theme.F(8.2f), Theme.Sub);
                    Kit.Text(g, lib.UpdatedAt, new RectangleF(row.X + ws[0] + ws[1] + ws[2], row.Y, ws[3] - 4, row.Height), Theme.F(8f), Theme.Sub);
                    Kit.Text(g, lib.SizeText, new RectangleF(row.X + ws[0] + ws[1] + ws[2] + ws[3], row.Y, ws[4] - 4, row.Height), Theme.F(8f), Theme.Sub);
                    string lid = lib.Id;
                    RegHit(row, "lib-drow-" + lid, () => { librarySelectedId = lid; OpenDocumentInPanel(lib); }, "在右侧文档栏打开（完整预览）");
                    ry += 34;
                }

                LibraryItem selLib = eng.GetLibraryItem(librarySelectedId) ?? list.FirstOrDefault();
                Kit.FillRR(g, prevBox, 4, Theme.Panel);
                Kit.DrawRR(g, prevBox, 4, Theme.Border, 1f);
                if (selLib != null)
                {
                    Kit.FillGrad(g, new RectangleF(prevBox.X + 1, prevBox.Y + 1, prevBox.Width - 2, 5), 2, selLib.AccentColor, selLib.AccentColor);
                    Kit.Text(g, selLib.Title, new RectangleF(prevBox.X + 12, prevBox.Y + 14, prevBox.Width - 24, 44), Theme.F(10f, FontStyle.Bold), Theme.Ink, StringAlignment.Near, StringAlignment.Near, true);
                    Kit.Text(g, selLib.Author + " · " + selLib.UpdatedAt, new RectangleF(prevBox.X + 12, prevBox.Y + 58, prevBox.Width - 24, 20), Theme.F(7.8f), Theme.Sub);
                    RectangleF pv = new RectangleF(prevBox.X + 8, prevBox.Y + 84, prevBox.Width - 16, prevBox.Height - 146);
                    System.Drawing.Region oc2 = g.Clip; using (GraphicsPath cp = Gfx.RR(pv, 0)) g.SetClip(cp);
                    DrawMarkdownLikeInRect(g, selLib.Content, pv);
                    g.Clip = oc2;
                    RectangleF ob = new RectangleF(prevBox.X + 12, prevBox.Bottom - 48, prevBox.Width - 24, 34);
                    Gfx.Button(g, ob, "在右侧文档栏打开 →", Theme.F(8.5f, FontStyle.Bold), "primary", Hov(ob), false);
                    RegHit(ob, "lib-prev-open", () => OpenDocumentInPanel(selLib));
                }
            }
        }

        private void DrawMarkdownLikeInRect(Graphics g, string content, RectangleF r)
        {
            string[] lines = content.Replace("\r", "").Split('\n');
            float y = r.Y;
            foreach (string raw in lines.Take(24))
            {
                if (y > r.Bottom - 18) break;
                string ln = raw.TrimEnd().Replace("**", "");
                if (ln.StartsWith("# ")) { Kit.Text(g, ln.Substring(2), new RectangleF(r.X + 6, y, r.Width - 12, 28), Theme.F(11f, FontStyle.Bold), Theme.Ink); y += 32; }
                else if (ln.StartsWith("## ")) { Kit.Text(g, ln.Substring(3), new RectangleF(r.X + 6, y, r.Width - 12, 24), Theme.F(9.5f, FontStyle.Bold), Theme.Accent); y += 27; }
                else if (ln.Trim().Length > 0)
                {
                    float h = WrapMeasure(g, ln, Theme.F(8.4f), r.Width - 14).Height;
                    Kit.Text(g, ln, new RectangleF(r.X + 6, y, r.Width - 12, h + 4), Theme.F(8.4f), Theme.Sub, StringAlignment.Near, StringAlignment.Near, true, false);
                    y += h + 5;
                }
                else y += 6;
            }
        }

        private void DrawLibraryMetroTile(Graphics g, LibraryItem lib, RectangleF r, bool wide)
        {
            Color c = lib.AccentColor;
            bool hov = Hov(r);
            // Win8 Metro tile (crisp square, solid color, live preview content inside, bottom label)
            Kit.FillRR(g, r, 2, hov ? Gfx.Shift(c, 16) : c);
            if (hov) Kit.DrawRR(g, r, 2, Color.White, 2f);

            Gfx.Icon(g, lib.Kind == "表格" ? "grid" : lib.Kind == "日志" ? "terminal" : lib.Kind == "配置" ? "gear" : "file", r.X + 22, r.Y + 22, 20, Color.White);
            Gfx.Pill(g, r.Right - 62, r.Y + 10, lib.Kind, Color.FromArgb(46, 255, 255, 255), Color.White, Color.Empty, Theme.F(7.5f, FontStyle.Bold));

            // Live preview lines inside the tile (like Win8 live tiles)
            string[] snippets = lib.Content.Replace("\r", "").Split('\n').Where(l => l.Trim().Length > 0).Take(3).ToArray();
            if (snippets.Length > 0)
            {
                float sy = r.Y + 46;
                int maxL = wide ? 4 : 2;
                for (int i = 0; i < Math.Min(maxL, snippets.Length); i++)
                {
                    string s = snippets[i].Replace("#", "").Trim();
                    if (s.Length > (wide ? 40 : 16)) s = s.Substring(0, wide ? 39 : 15) + "…";
                    Kit.Text(g, s, new RectangleF(r.X + 14, sy, r.Width - 28, 20), wide ? Theme.F(8.6f) : Theme.F(7.8f), Color.FromArgb(236, 248, 255, 255));
                    sy += 21;
                }
            }

            RectangleF foot = new RectangleF(r.X, r.Bottom - 50, r.Width, 50);
            Kit.FillRR(g, foot, 2, Color.FromArgb(36, 0, 0, 0));
            Kit.Text(g, lib.Title, new RectangleF(r.X + 12, r.Bottom - 48, r.Width - 24, 24), Theme.F(8.3f, FontStyle.Bold), Color.White, StringAlignment.Near, StringAlignment.Center, false, true);
            Kit.Text(g, lib.Author + " · " + lib.UpdatedAt, new RectangleF(r.X + 12, r.Bottom - 24, r.Width - 24, 19), Theme.F(7.2f), Color.FromArgb(218, 255, 255, 255), StringAlignment.Near, StringAlignment.Center, false, true);

            RegHit(r, "lib-mtile-" + lib.Id, () => { librarySelectedId = lib.Id; OpenDocumentInPanel(lib); }, "在右侧文档栏打开：" + lib.Title, () => OpenLibraryContextMenu(lib, r));
        }

        // ================= 3. Workspaces & Git (Win7 Ribbon + Explorer) =================
        private void DrawWorkspacesPage(Graphics g, RectangleF r)
        {
            // Win7 / Office 2010 Ribbon background
            RectangleF ribbon = new RectangleF(r.X, r.Y, r.Width, 102);
            Kit.FillGrad(g, ribbon, 0, Theme.Dark ? Color.FromArgb(42, 56, 82) : Color.FromArgb(238, 246, 253), Theme.Dark ? Color.FromArgb(32, 42, 62) : Color.FromArgb(211, 229, 247));
            Kit.Line(g, r.X, ribbon.Bottom, r.Right, ribbon.Bottom, Color.FromArgb(148, 182, 218), 1f);

            // Ribbon tab headers (File blue tab + Workspaces + Git)
            RectangleF fileTab = new RectangleF(r.X + 10, r.Y + 6, 66, 26);
            Kit.FillGrad(g, fileTab, 4, Color.FromArgb(58, 136, 232), Color.FromArgb(28, 86, 186));
            Kit.DrawRR(g, fileTab, 4, Color.FromArgb(22, 66, 152), 1f);
            Kit.Text(g, "文件", fileTab, Theme.F(8.8f, FontStyle.Bold), Color.White, StringAlignment.Center);
            RegHit(fileTab, "ribbon-file", () => OpenMenu(fileTab, new List<MenuOption>
            {
                MenuOption.Of("打开本机文件夹…", "folder", "", PickFolderDialog),
                MenuOption.Of("在资源管理器中打开当前目录", "monitor", "", () => { try { System.Diagnostics.Process.Start("explorer.exe", eng.ActiveFolder); } catch { } }),
                MenuOption.Of("保存空间快照到资料库", "library", "", () => { eng.State.Library.Insert(0, new LibraryItem { Id = "ws-" + Guid.NewGuid().ToString("N").Substring(0, 5), Title = "工作区 Git 状态快照.md", Kind = "报告", Author = "你", UpdatedAt = "刚刚", SizeText = "1.5 KB", ColorArgb = Theme.MetroCobalt.ToArgb(), Content = "# 工作区状态快照\n\n目录：" + eng.ActiveFolder + "\n\n未提交变更数：" + eng.State.GitChanges.Count + "\n当前分支：" + eng.State.CurrentBranch + "\n" }); eng.Save(); Toast("工作区快照已保存到资料库"); })
            }, "文件菜单"));

            string[] rtabs = { "工作区", "Git 与分支", "会话终端" };
            string[] rtabKeys = { "files", "git", "commits" };
            float rx = fileTab.Right + 8;
            for (int i = 0; i < 3; i++)
            {
                RectangleF rt = new RectangleF(rx, r.Y + 6, 98, 26);
                bool on = (i == 0 && wsTab == "files") || (i == 1 && (wsTab == "git" || wsTab == "commits")) || (i == 2 && false);
                if (on) { Kit.FillRR(g, rt, 4, Theme.Panel); Kit.DrawRR(g, rt, 4, Color.FromArgb(158, 190, 226), 1f); }
                Kit.Text(g, rtabs[i], rt, Theme.F(8.6f, on ? FontStyle.Bold : FontStyle.Regular), on ? Theme.Accent : Theme.Ink, StringAlignment.Center);
                string k = rtabKeys[i];
                if (i == 2) RegHit(rt, "rtab-term", OpenTerminalInFocusedSlot, "打开本机终端窗格");
                else RegHit(rt, "rtab-" + i, () => { wsTab = k; pageScroll = 0; }, "Ribbon 选项卡：" + rtabs[i]);
                rx += rt.Width + 4;
            }

            // Ribbon body groups (y+36 .. y+100)
            float gy = r.Y + 38;
            DrawRibbonGroup(g, new RectangleF(r.X + 10, gy, 242, 58), "目录与工作区", new[]
            {
                Tuple.Create("添加文件夹", "folder", (Action)PickFolderDialog),
                Tuple.Create("资源管理器", "monitor", (Action)(() => { try { System.Diagnostics.Process.Start("explorer.exe", eng.ActiveFolder); } catch { } })),
                Tuple.Create("刷新目录", "refresh", (Action)(() => { eng.LoadFolder(eng.ActiveFolder); Toast("已重新读取本机目录与 Git 状态"); }))
            });
            DrawRibbonGroup(g, new RectangleF(r.X + 262, gy, 256, 58), "版本控制 Git", new[]
            {
                Tuple.Create("更改 (" + eng.State.GitChanges.Count + ")", "git", (Action)(() => { wsTab = "git"; })),
                Tuple.Create("提交历史", "clock", (Action)(() => { wsTab = "commits"; })),
                Tuple.Create("切换分支", "branch", (Action)(() => OpenBranchMenu(new RectangleF(r.X + 350, gy + 30, 180, 20))))
            });
            DrawRibbonGroup(g, new RectangleF(r.X + 528, gy, 240, 58), "协作与检查", new[]
            {
                Tuple.Create("新建分支", "branch", (Action)CreateNewGitBranchNow),
                Tuple.Create("审查差异", "eye", (Action)(() => { wsTab = "git"; if (eng.State.GitChanges.Count > 0) selectedGitPath = eng.State.GitChanges[0].Path; })),
                Tuple.Create("终端审查", "terminal", (Action)OpenTerminalInFocusedSlot)
            });

            // Address / branch bar below ribbon
            RectangleF bar = new RectangleF(r.X, r.Y + 102, r.Width, 38);
            Kit.FillGrad(g, bar, 0, Theme.Panel, Theme.CardSoft);
            Kit.Line(g, r.X, bar.Bottom, r.Right, bar.Bottom, Theme.Border, 1f);
            Gfx.Icon(g, "folder", r.X + 22, bar.Y + 19, 15, Color.FromArgb(226, 170, 52));
            Kit.Text(g, "本机磁盘 › " + eng.ActiveFolder, new RectangleF(r.X + 36, bar.Y, r.Width - 380, bar.Height), Theme.F(8.6f, FontStyle.Bold), Theme.Ink);
            RectangleF brBtn = new RectangleF(r.Right - 322, bar.Y + 6, 182, 26);
            Kit.FillRR(g, brBtn, 5, Theme.Panel);
            Kit.DrawRR(g, brBtn, 5, Theme.Border, 1f);
            Gfx.Icon(g, "branch", brBtn.X + 13, brBtn.Y + 13, 13, Theme.Accent);
            Kit.Text(g, eng.ActiveFolderIsGit ? (string.IsNullOrEmpty(eng.State.CurrentBranch) ? "HEAD" : eng.State.CurrentBranch) : "非 Git 仓库", new RectangleF(brBtn.X + 26, brBtn.Y, 136, brBtn.Height), Theme.Mono(8.2f, FontStyle.Bold), eng.ActiveFolderIsGit ? Theme.Ink : Theme.Sub);
            Gfx.Icon(g, "chevD", brBtn.Right - 11, brBtn.Y + 13, 9, Theme.Sub);
            RegHit(brBtn, "ws-branch-pill", () => OpenBranchMenu(brBtn), "切换当前分支");

            RectangleF togF = new RectangleF(r.Right - 132, bar.Y + 6, 118, 26);
            Gfx.Button(g, togF, "在舞台开终端", Theme.F(8f), "normal", Hov(togF), false);
            RegHit(togF, "ws-open-term-here", () =>
            {
                Session t = eng.CreateTerminalSession("终端 · " + System.IO.Path.GetFileName(eng.ActiveFolder));
                t.WorkspacePath = eng.ActiveFolder; t.WorkspaceName = eng.ActiveFolder;
                eng.CloseSessionTerminal(t); t.Turns.Clear(); eng.EnsureTerminal(t);
                CurGroup.Slots[CurGroup.FocusedSlot].Current = t.Id;
                Navigate("sessions");
            }, "在 eng.ActiveFolder 中启动真实 CMD 终端");

            RectangleF content = new RectangleF(r.X + 16, bar.Bottom + 10, r.Width - 32, r.Bottom - bar.Bottom - 24);
            if (wsTab == "git") DrawGitChangesView(g, content);
            else if (wsTab == "commits") DrawCommitHistoryView(g, content);
            else DrawWorkspaceFilesView(g, content);
        }

        private void DrawRibbonGroup(Graphics g, RectangleF r, string label, Tuple<string, string, Action>[] items)
        {
            Kit.Line(g, r.Right + 6, r.Y + 2, r.Right + 6, r.Bottom - 2, Color.FromArgb(130, 140, 170, 205), 1f);
            float bw = (r.Width - 8) / items.Length;
            for (int i = 0; i < items.Length; i++)
            {
                RectangleF b = new RectangleF(r.X + i * bw, r.Y, bw - 4, 40);
                if (Hov(b)) Kit.Win7Selection(g, b, true);
                Gfx.Icon(g, items[i].Item2, b.X + b.Width / 2, b.Y + 12, 17, Theme.Accent);
                Kit.Text(g, items[i].Item1, new RectangleF(b.X, b.Y + 22, b.Width, 18), Theme.F(7.4f), Theme.Ink, StringAlignment.Center);
                RegHit(b, "rb-" + items[i].Item1, items[i].Item3, items[i].Item1);
            }
            Kit.Text(g, label, new RectangleF(r.X, r.Bottom - 16, r.Width - 10, 16), Theme.F(7.4f, FontStyle.Bold), Theme.Sub, StringAlignment.Center);
        }

        private void OpenBranchMenu(RectangleF anchor)
        {
            List<MenuOption> opts = new List<MenuOption>();
            if (!eng.ActiveFolderIsGit)
            {
                eng.RunGitStatusReadOnly();
            }
            string outTxt = "";
            if (eng.ActiveFolderIsGit)
            {
                bool ok = eng.RunGitCommand(eng.ActiveFolder, "branch --format=\"%(refname:short)\"", out outTxt);
                if (ok)
                {
                    string curBr = "";
                    eng.RunGitCommand(eng.ActiveFolder, "rev-parse --abbrev-ref HEAD", out curBr);
                    foreach (string raw in outTxt.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        string bName = raw.Trim();
                        if (!System.Text.RegularExpressions.Regex.IsMatch(bName, @"^[A-Za-z0-9._/\-]+$")) continue;
                        string brCap = bName;
                        opts.Add(new MenuOption { Label = bName, Icon = "branch", Hint = bName == curBr.Trim() ? "✓ 当前分支" : "", Action = () => DoCheckoutBranch(brCap) });
                    }
                }
                else
                {
                    opts.Add(new MenuOption { Label = "读取分支失败：" + (outTxt.Length > 40 ? outTxt.Substring(0, 40) : outTxt), Disabled = true });
                }
            }
            else
            {
                opts.Add(new MenuOption { Label = "当前目录不是 Git 仓库", Disabled = true, Hint = eng.ActiveFolder });
                opts.Add(new MenuOption { Label = "在此目录执行 git init 初始化仓库", Icon = "git", Action = () =>
                {
                    if (eng.RunGitCommand(eng.ActiveFolder, "init", out string initOut)) { eng.LoadFolder(eng.ActiveFolder); eng.RunGitStatusReadOnly(); Toast("已真实执行 git init 初始化仓库：" + eng.ActiveFolder); }
                    else Toast("git init 失败：" + initOut);
                } });
            }
            opts.Add(new MenuOption { Label = "＋ 新建并检出真实 Git 分支…", Icon = "plus", Hint = "git checkout -b", Action = CreateNewGitBranchNow });
            opts.Add(new MenuOption { Label = "刷新分支与状态", Icon = "refresh", Action = () => { eng.RunGitStatusReadOnly(); Toast("已刷新真实 Git 状态。"); } });
            OpenMenu(anchor, opts, "Git 分支（真实读取本机 git 仓库）");
        }

        private void DoCheckoutBranch(string branchName)
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(branchName ?? "", @"^[A-Za-z0-9._/\-]+$")) { Toast("非法分支名。"); return; }
            if (eng.RunGitCommand(eng.ActiveFolder, "checkout \"" + branchName + "\"", out string gitOut))
            {
                eng.State.CurrentBranch = branchName;
                eng.LoadFolder(eng.ActiveFolder);
                eng.RunGitStatusReadOnly();
                eng.Save();
                Toast("已真实切换分支到 " + branchName + "（git checkout 成功）");
            }
            else
            {
                Toast("切换分支失败（工作区未改动）：" + (string.IsNullOrEmpty(gitOut) ? "git 返回非零退出码" : (gitOut.Length > 140 ? gitOut.Substring(0, 140) + "…" : gitOut)));
            }
        }

        private void CreateNewGitBranchNow()
        {
            string nb = "btx/task-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            if (eng.RunGitCommand(eng.ActiveFolder, "checkout -b \"" + nb + "\"", out string gitOut))
            {
                eng.State.CurrentBranch = nb;
                eng.LoadFolder(eng.ActiveFolder);
                eng.RunGitStatusReadOnly();
                eng.Save();
                Toast("已真实创建并检出分支 " + nb + "（当前目录：" + eng.ActiveFolder + "）");
            }
            else
            {
                Toast("创建分支失败：" + (string.IsNullOrEmpty(gitOut) ? "请先确认目录是 Git 仓库且 git 已安装" : (gitOut.Length > 150 ? gitOut.Substring(0, 150) + "…" : gitOut)));
            }
        }

        private void DrawWorkspaceFilesView(Graphics g, RectangleF r)
        {
            Kit.Text(g, eng.WorkspaceSourceNote, new RectangleF(r.X + 4, r.Y - 2, r.Width - 8, 24), Theme.F(8f, FontStyle.Bold), Theme.MetroTeal);
            RectangleF listR = new RectangleF(r.X, r.Y + 28, r.Width * 0.56f, Math.Max(120, r.Height - 34));
            RectangleF prevR = new RectangleF(listR.Right + 12, r.Y + 28, r.Width - listR.Width - 12, Math.Max(120, r.Height - 34));

            Kit.FillRR(g, listR, 4, Theme.Panel);
            Kit.DrawRR(g, listR, 4, Theme.Border, 1f);
            float wName = listR.Width * 0.52f;
            float[] ws = { wName, listR.Width * 0.24f, listR.Width * 0.24f };
            Kit.ExplorerHeader(g, new RectangleF(listR.X + 1, listR.Y + 1, listR.Width - 2, 26), new[] { "名称", "修改日期", "大小" }, ws);

            float y = listR.Y + 28;
            System.Drawing.Region oc = g.Clip; using (GraphicsPath cp = Gfx.RR(listR, 2)) g.SetClip(cp);
            foreach (FileEntry fe in eng.FolderFiles.Take(80))
            {
                if (y + 30 > listR.Bottom - 3) break;
                RectangleF row = new RectangleF(listR.X + 1, y, listR.Width - 2, 30);
                bool sel = selectedFilePath == fe.FullPath;
                if (sel) Kit.Win7Selection(g, row, false); else if (Hov(row)) Kit.Win7Selection(g, row, true);
                Gfx.Icon(g, fe.IsDir ? "folder" : "file", row.X + 18, row.Y + 15, 15, fe.IsDir ? Color.FromArgb(226, 170, 52) : Theme.Accent);
                string nm = fe.Name.Length > 32 ? fe.Name.Substring(0, 31) + "…" : fe.Name;
                Kit.Text(g, nm, new RectangleF(row.X + 32, row.Y, wName - 34, row.Height), Theme.F(8.4f, fe.IsDir ? FontStyle.Bold : FontStyle.Regular), Theme.Ink);
                Kit.Text(g, fe.Modified, new RectangleF(row.X + wName, row.Y, ws[1] - 4, row.Height), Theme.F(7.8f), Theme.Sub);
                Kit.Text(g, fe.SizeText, new RectangleF(row.X + wName + ws[1], row.Y, ws[2] - 4, row.Height), Theme.F(7.8f), Theme.Sub);
                FileEntry cap = fe;
                RegHit(row, "file-row-" + fe.Name, () =>
                {
                    selectedFilePath = cap.FullPath;
                    if (!cap.IsDir) ShowLocalFilePreview(cap);
                    else Toast("已选中文件夹 " + cap.Name + "（双击进入）");
                }, cap.IsDir ? "双击进入该子文件夹" : "点击在右侧预览文件内容");
                // Double-click detection via rightClick? Use small enter icon on right for folders
                if (fe.IsDir)
                {
                    RectangleF enterR = new RectangleF(row.Right - 30, row.Y + 4, 26, 22);
                    Gfx.Icon(g, "chevR", enterR.X + 13, enterR.Y + 11, 10, Theme.Sub);
                    RegHit(enterR, "file-enter-" + fe.Name, () => { eng.LoadFolder(cap.FullPath); selectedFilePath = ""; }, "进入子文件夹");
                }
                y += 30;
            }
            g.Clip = oc;

            // Right file preview pane (Win7 Explorer preview handler)
            Kit.FillRR(g, prevR, 4, Theme.Panel);
            Kit.DrawRR(g, prevR, 4, Theme.Border, 1f);
            Kit.FillGrad(g, new RectangleF(prevR.X + 1, prevR.Y + 1, prevR.Width - 2, 34), 4, Theme.CardSoft, Theme.PanelAlt);
            Kit.Text(g, string.IsNullOrEmpty(selectedFilePath) ? "预览窗格（点击左侧文件）" : System.IO.Path.GetFileName(selectedFilePath), new RectangleF(prevR.X + 12, prevR.Y, prevR.Width - 24, 34), Theme.F(9f, FontStyle.Bold), Theme.Ink);

            string previewText = "";
            if (!string.IsNullOrEmpty(selectedFilePath) && File.Exists(selectedFilePath)) previewText = eng.ReadLocalFileText(selectedFilePath);
            RectangleF pv = new RectangleF(prevR.X + 10, prevR.Y + 40, prevR.Width - 20, prevR.Height - 96);
            Kit.FillRR(g, pv, 3, Color.FromArgb(250, 251, 253));
            Kit.DrawRR(g, pv, 3, Theme.BorderSoft, 1f);
            if (previewText != "")
            {
                string[] lines = previewText.Replace("\r", "").Split('\n');
                float ly = pv.Y + 6 - gitDiffScroll;
                int idx = 1;
                using (Region oc2 = g.Clip) { using (GraphicsPath cp = Gfx.RR(pv, 2)) g.SetClip(cp);
                    foreach (string ln in lines)
                    {
                        if (ly > pv.Bottom + 20) break;
                        if (ly > pv.Y - 22)
                        {
                            Kit.Text(g, (idx++).ToString(), new RectangleF(pv.X + 4, ly, 26, 18), Theme.Mono(7.5f), Theme.Dim, StringAlignment.Far);
                            Kit.Text(g, ln, new RectangleF(pv.X + 36, ly, pv.Width - 44, 18), Theme.Mono(8.2f), Theme.Ink);
                        }
                        else idx++;
                        ly += 17;
                    }
                }
            }
            else
                Kit.Text(g, "点击左侧文件即可在此预览源码或文本。\r\n\r\n所有读取都在本机完成，只读不修改。", new RectangleF(pv.X + 12, pv.Y + 12, pv.Width - 24, 80), Theme.F(8.5f), Theme.Dim, StringAlignment.Near, StringAlignment.Near, true);

            RectangleF openDoc = new RectangleF(prevR.X + 10, prevR.Bottom - 44, prevR.Width - 20, 32);
            Gfx.Button(g, openDoc, "在文档栏中打开此文件", Theme.F(8.3f, FontStyle.Bold), "normal", Hov(openDoc), false);
            // Use enabled check inside action
            string pathCap = selectedFilePath;
            // Replace last RegHit by dedicated below
            RegHit(openDoc, "file-open-doc-" + pathCap, () =>
            {
                if (string.IsNullOrEmpty(pathCap) || !File.Exists(pathCap)) { Toast("请先选择一个文件"); return; }
                OpenDocumentInPanel(eng.OpenLocalFileAsDocument(pathCap));
            });
        }

        private void ShowLocalFilePreview(FileEntry fe)
        {
            gitDiffScroll = 0;
        }

        private void DrawGitChangesView(Graphics g, RectangleF r)
        {
            float leftW = Math.Max(260, r.Width * 0.36f);
            RectangleF leftR = new RectangleF(r.X, r.Y, leftW, r.Height - 68);
            RectangleF diffR = new RectangleF(leftR.Right + 12, r.Y, r.Width - leftR.Width - 12, r.Height - 68);

            // Left Git change list
            Kit.FillRR(g, leftR, 4, Theme.Panel);
            Kit.DrawRR(g, leftR, 4, Theme.Border, 1f);
            RectangleF lh = new RectangleF(leftR.X + 1, leftR.Y + 1, leftR.Width - 2, 32);
            Kit.FillGrad(g, lh, 4, Theme.CardSoft, Theme.PanelAlt);
            Gfx.Icon(g, "git", lh.X + 18, lh.Y + 16, 15, Theme.Accent);
            Kit.Text(g, eng.ActiveFolderIsGit ? $"更改 ({eng.State.GitChanges.Count}) · 分支 {eng.State.CurrentBranch}" : "非 Git 仓库目录 · 可初始化", new RectangleF(lh.X + 32, lh.Y, lh.Width - 44, lh.Height), Theme.F(8.6f, FontStyle.Bold), Theme.Ink, StringAlignment.Near, StringAlignment.Center, false, true);

            float y = lh.Bottom + 4;
            foreach (GitChange gc in eng.State.GitChanges)
            {
                RectangleF row = new RectangleF(leftR.X + 2, y, leftR.Width - 4, 44);
                bool sel = selectedGitPath == gc.Path || (string.IsNullOrEmpty(selectedGitPath) && y == lh.Bottom + 4);
                if (sel) Kit.Win7Selection(g, row, false); else if (Hov(row)) Kit.Win7Selection(g, row, true);
                Color stc = gc.Status.Contains("A") ? Color.FromArgb(34, 152, 80) : Color.FromArgb(218, 138, 22);
                Kit.FillRR(g, new RectangleF(row.X + 10, row.Y + 10, 22, 22), 4, stc);
                Kit.Text(g, gc.Status, new RectangleF(row.X + 10, row.Y + 10, 22, 22), Theme.FL(8.5f, FontStyle.Bold), Color.White, StringAlignment.Center);
                Kit.Text(g, gc.Path, new RectangleF(row.X + 40, row.Y + 3, row.Width - 112, 24), Theme.Mono(8.4f, FontStyle.Bold), Theme.Ink);
                Kit.Text(g, $"+{gc.Added} 新增  -{gc.Removed} 删除", new RectangleF(row.X + 40, row.Y + 23, row.Width - 50, 20), Theme.F(7.6f), Theme.Sub);
                string pathCap = gc.Path;
                RegHit(row, "gitc-" + gc.Path, () => { selectedGitPath = pathCap; gitDiffScroll = 0; }, "查看此文件的 Diff");
                y += 46;
            }

            // Right Diff viewer
            Kit.FillRR(g, diffR, 4, Theme.Panel);
            Kit.DrawRR(g, diffR, 4, Theme.Border, 1f);
            GitChange current = eng.State.GitChanges.FirstOrDefault(x => x.Path == selectedGitPath) ?? eng.State.GitChanges.FirstOrDefault();
            if (current != null)
            {
                RectangleF dh = new RectangleF(diffR.X + 1, diffR.Y + 1, diffR.Width - 2, 32);
                Kit.FillGrad(g, dh, 4, Color.FromArgb(52, 66, 88), Color.FromArgb(38, 50, 68));
                Kit.Text(g, "diff --git a/" + current.Path + " b/" + current.Path, new RectangleF(dh.X + 12, dh.Y, dh.Width - 24, dh.Height), Theme.Mono(8.6f, FontStyle.Bold), Color.White);

                RectangleF bodyR = new RectangleF(diffR.X + 2, dh.Bottom, diffR.Width - 4, diffR.Height - 34);
                Kit.FillRR(g, bodyR, 2, Color.FromArgb(252, 253, 255));
                System.Drawing.Region oc = g.Clip; using (GraphicsPath cp = Gfx.RR(bodyR, 2)) g.SetClip(cp);
                string[] lines = current.Diff.Replace("\r", "").Split('\n');
                float ly = bodyR.Y + 8 - gitDiffScroll;
                foreach (string ln in lines)
                {
                    Color bg = Color.Transparent, fg = Theme.Ink;
                    if (ln.StartsWith("diff --git") || ln.StartsWith("index ") || ln.StartsWith("--- ") || ln.StartsWith("+++ ") || ln.StartsWith("new file")) { fg = Theme.Sub; }
                    else if (ln.StartsWith("@@")) { bg = Color.FromArgb(226, 236, 252); fg = Color.FromArgb(42, 88, 168); }
                    else if (ln.StartsWith("+")) { bg = Color.FromArgb(228, 247, 234); fg = Color.FromArgb(22, 110, 52); }
                    else if (ln.StartsWith("-")) { bg = Color.FromArgb(253, 232, 230); fg = Color.FromArgb(176, 46, 38); }
                    if (bg != Color.Transparent) using (SolidBrush b = new SolidBrush(bg)) g.FillRectangle(b, new RectangleF(bodyR.X, ly - 2, bodyR.Width, 22));
                    Kit.Text(g, ln.Length == 0 ? " " : ln, new RectangleF(bodyR.X + 12, ly - 2, bodyR.Width - 20, 22), Theme.Mono(8.8f), fg);
                    ly += 22;
                }
                g.Clip = oc;
            }
            else Kit.Text(g, eng.ActiveFolderIsGit ? "当前工作树干净，没有未提交的更改。" : "非 Git 仓库目录 · 初始化后可在此查看真实分支差异（diff）", diffR, Theme.F(9.5f), Theme.Sub, StringAlignment.Center);

            // Commit bar at bottom (ONLY shown for real Git repositories; otherwise honest git init guide)
            RectangleF commitBar = new RectangleF(r.X, r.Bottom - 58, r.Width, 58);
            Kit.FillGrad(g, commitBar, 6, Theme.Dark ? Color.FromArgb(46, 56, 76) : Color.FromArgb(240, 248, 255), Theme.Dark ? Color.FromArgb(34, 44, 60) : Color.FromArgb(218, 235, 252));
            Kit.DrawRR(g, commitBar, 6, Color.FromArgb(160, 196, 232), 1f);
            Gfx.Icon(g, "git", commitBar.X + 22, commitBar.Y + 29, 17, Theme.Accent);
            if (eng.ActiveFolderIsGit)
            {
                RectangleF ci = new RectangleF(commitBar.X + 40, commitBar.Y + 13, commitBar.Width - 240, 32);
                DrawInputFrame(g, ci, commitBox.Focused);
                commitBoxShow = true; commitBoxRect = new RectangleF(ci.X + 10, ci.Y + 7, ci.Width - 20, 19);
                RectangleF doCommit = new RectangleF(ci.Right + 10, commitBar.Y + 12, 150, 34);
                Gfx.Button(g, doCommit, "提交到 " + eng.State.CurrentBranch, Theme.F(8.5f, FontStyle.Bold), "primary", Hov(doCommit), false);
                RegHit(doCommit, "git-commit-btn", DoCommitAction, "真实执行 git add -A 与 git commit（弹窗二次确认后修改本机 Git 仓库）");
            }
            else
            {
                commitBoxShow = false;
                Kit.Text(g, "当前目录尚未初始化 Git 仓库 · 初始化后即可使用分支、差异对比与真实提交", new RectangleF(commitBar.X + 40, commitBar.Y, commitBar.Width - 230, commitBar.Height), Theme.F(8.4f), Theme.Sub, StringAlignment.Near, StringAlignment.Center, false, true);
                RectangleF initB = new RectangleF(commitBar.Right - 174, commitBar.Y + 12, 160, 34);
                Gfx.Button(g, initB, "初始化 Git（git init）", Theme.F(8.2f, FontStyle.Bold), "primary", Hov(initB), false);
                RegHit(initB, "git-init-bottom-btn", () =>
                {
                    string outT;
                    if (eng.RunGitCommand(eng.ActiveFolder, "init", out outT)) { eng.LoadFolder(eng.ActiveFolder); eng.RunGitStatusReadOnly(); Toast("已真实执行 git init：" + eng.ActiveFolder); }
                    else Toast("git init 失败：" + outT);
                }, "在本机目录真实执行 git init 初始化仓库");
            }
        }

        private void DoCommitAction()
        {
            string msg = string.IsNullOrWhiteSpace(commitBox.Text) ? "chore: update from BTX workbench" : commitBox.Text.Trim();
            commitBox.Clear();
            if (eng.ActiveFolderIsGit)
            {
                // Real repo: ask explicit confirmation before running git add -u / commit
                modal = "confirmGit"; formPrompt = msg; pageScroll = 0; Invalidate();
            }
            else
            {
                commitBox.Text = msg;
                Toast("当前目录不是 Git 仓库，未执行任何提交。请先点击「初始化 Git（git init）」后再提交。");
            }
        }


        private string gitLogCacheKey = "";
        private void RefreshRealGitLog(bool forceToast, string forceKey = null)
        {
            gitLogCacheKey = forceKey ?? ((eng.ActiveFolderIsGit ? eng.ActiveFolder + "|" + eng.State.CurrentBranch : "NOGIT") + "|" + eng.State.GitChanges.Count);
            eng.State.CommitHistory.Clear();
            if (!eng.ActiveFolderIsGit) return;
            try
            {
                string outT;
                bool ok = eng.RunGitCommand(eng.ActiveFolder, "log -n 30 --pretty=format:%h%x09%s%x09%an%x09%ad --date=format:%m-%d %H:%M", out outT);
                if (ok && !string.IsNullOrWhiteSpace(outT))
                {
                    foreach (string ln in outT.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        string[] parts = ln.Split('\t');
                        if (parts.Length >= 2) eng.State.CommitHistory.Add(parts[0] + "  " + parts[1] + (parts.Length > 2 ? "   (" + parts[2] + (parts.Length > 3 ? ", " + parts[3] : "") + ")" : ""));
                        else eng.State.CommitHistory.Add(ln);
                    }
                }
            }
            catch { }
        }

        private void DrawCommitHistoryView(Graphics g, RectangleF r)
        {
            Kit.FillRR(g, r, 6, Theme.Panel);
            Kit.DrawRR(g, r, 6, Theme.Border, 1f);
            string keyNow = (eng.ActiveFolderIsGit ? eng.ActiveFolder + "|" + eng.State.CurrentBranch : "NOGIT") + "|" + eng.State.GitChanges.Count;
            if (gitLogCacheKey != keyNow) RefreshRealGitLog(false, keyNow);
            Kit.Text(g, eng.ActiveFolderIsGit ? ("提交历史 · " + eng.State.CurrentBranch + "（实时 git log）") : "提交历史 · 非 Git 仓库目录", new RectangleF(r.X + 18, r.Y + 10, r.Width - 170, 32), Theme.F(10f, FontStyle.Bold), Theme.Ink, StringAlignment.Near, StringAlignment.Center, false, true);
            RectangleF rlB = new RectangleF(r.Right - 124, r.Y + 12, 106, 26);
            Gfx.Button(g, rlB, "刷新 git log", Theme.F(7.8f), "normal", Hov(rlB), false);
            RegHit(rlB, "git-log-refresh", () => RefreshRealGitLog(true), "重新执行本机 git log 只读读取最新提交");
            Kit.Line(g, r.X + 1, r.Y + 46, r.Right - 1, r.Y + 46, Theme.Border, 1f);
            float y = r.Y + 64;
            if (eng.ActiveFolderIsGit && eng.State.CommitHistory.Count > 0)
            {
                Kit.Line(g, r.X + 34, r.Y + 66, r.X + 34, r.Bottom - 30, Color.FromArgb(130, 186, 240), 2f);
                foreach (string c in eng.State.CommitHistory)
                {
                    if (y + 40 > r.Bottom - 38) break;
                    Gfx.FillEllipse(g, r.X + 27, y + 5, 15, 15, Theme.Accent);
                    Gfx.FillEllipse(g, r.X + 30, y + 8, 9, 9, Color.White);
                    Kit.Text(g, c, new RectangleF(r.X + 54, y, r.Width - 80, 28), Theme.Mono(8.6f), Theme.Ink, StringAlignment.Near, StringAlignment.Center, false, true);
                    y += 40;
                }
            }
            else
            {
                Kit.Text(g, eng.ActiveFolderIsGit ? "当前分支暂无提交记录（空仓库），提交后将在此显示真实历史。" : "非 Git 目录没有提交历史。可在「Git 与分支」点击「初始化 Git」创建真实仓库。", new RectangleF(r.X + 30, r.Y + 90, r.Width - 60, 44), Theme.F(9.2f), Theme.Sub);
            }
            Kit.Text(g, "数据源：本机只读 git log（最多 30 条），绝不展示伪造提交哈希。只读读取，不修改仓库。", new RectangleF(r.X + 24, r.Bottom - 34, r.Width - 48, 24), Theme.F(7.8f), Theme.Sub);
        }

        // ================= 4. Members, Assistant market & New assistant =================
        private void DrawMembersPage(Graphics g, RectangleF r)
        {
            Kit.Paper(g, r);
            // Top tabs matching Mira Members list (Now / Assistant market / New assistant)
            string[] tabs = { "助手与成员", "助手市场 (Teams & Single)", "+ 新建助手" };
            string[] keys = { "assistants", "market", "new" };
            float tx = r.X + 20, ty = r.Y + 14;
            for (int i = 0; i < 3; i++)
            {
                float w = i == 0 ? 126 : (i == 1 ? 216 : 116);
                RectangleF t = new RectangleF(tx, ty, w, 32);
                bool on = membersTab == keys[i];
                Gfx.Button(g, t, tabs[i], Theme.F(9f, on ? FontStyle.Bold : FontStyle.Regular), on ? "primary" : "normal", Hov(t), false);
                string k = keys[i];
                RegHit(t, "mem-tab-" + k, () => { membersTab = k; pageScroll = 0; if (k == "new" && formName == "") formJob = formJob ?? ""; }, tabs[i]);
                tx += w + 8;
            }

            RectangleF body = new RectangleF(r.X + 20, ty + 44, r.Width - 40, r.Bottom - ty - 56);
            if (membersTab == "assistants") DrawAssistantsView(g, body);
            else if (membersTab == "market") DrawAssistantMarketView(g, body);
            else DrawNewAssistantForm(g, body);
        }

        private void DrawAssistantsView(Graphics g, RectangleF r)
        {
            // "Now · Who's doing what" banner (Mira Members > Now)
            RectangleF nowBox = new RectangleF(r.X, r.Y, r.Width, 86);
            Kit.FillRR(g, nowBox, 8, Theme.Dark ? Color.FromArgb(34, 46, 72) : Color.FromArgb(235, 244, 255));
            Kit.DrawRR(g, nowBox, 8, Theme.Dark ? Color.FromArgb(70, 106, 170) : Color.FromArgb(170, 206, 244), 1f);
            Kit.Text(g, "Now · 谁正在做什么", new RectangleF(nowBox.X + 16, nowBox.Y + 8, 220, 24), Theme.F(10f, FontStyle.Bold), Theme.Accent);
            Kit.Text(g, "聊天是交流，接活才是派单——助手接活后会开启独立会话并记入工作项。", new RectangleF(nowBox.X + 220, nowBox.Y + 10, nowBox.Width - 240, 22), Theme.F(8.2f), Theme.Sub);

            var activeAs = eng.State.Assistants.Where(a => !a.IsBot && a.ActiveCount > 0).Take(4).ToList();
            float cw = (nowBox.Width - 32) / 4f;
            for (int i = 0; i < 4; i++)
            {
                RectangleF cell = new RectangleF(nowBox.X + 14 + i * cw, nowBox.Y + 36, cw - 10, 42);
                if (i < activeAs.Count)
                {
                    Assistant a = activeAs[i];
                    Gfx.FillEllipse(g, cell.X + 4, cell.Y + 8, 8, 8, a.StatusText.StartsWith("待你") ? Color.FromArgb(224, 138, 18) : Theme.MetroGreen);
                    Kit.Text(g, a.Name, new RectangleF(cell.X + 18, cell.Y - 2, cell.Width - 22, 22), Theme.F(8.4f, FontStyle.Bold), Theme.Ink);
                    string st = a.StatusText.Length > 22 ? a.StatusText.Substring(0, 21) + "…" : a.StatusText;
                    Kit.Text(g, st, new RectangleF(cell.X + 4, cell.Y + 20, cell.Width - 8, 20), Theme.F(7.5f), Theme.Sub);
                }
                else if (i == 3)
                {
                    RectangleF addT = new RectangleF(cell.X, cell.Y, cell.Width - 10, 36);
                    Gfx.Button(g, addT, "+ 组建更多助手", Theme.F(8f), "flat", Hov(addT), false);
                    RegHit(addT, "now-add-team", () => membersTab = "market", "从助手市场一键添加团队");
                }
            }

            // Grid of assistant cards
            float gridY = nowBox.Bottom + 14;
            RectangleF gridRect = new RectangleF(r.X, gridY, r.Width, r.Bottom - gridY);
            System.Drawing.Region oc = g.Clip; using (GraphicsPath cp = Gfx.RR(gridRect, 0)) g.SetClip(cp);
            int cols = r.Width > 820 ? 3 : 2;
            float cardW = (r.Width - (cols - 1) * 12) / cols;
            float cardH = 186;
            float y = gridY - pageScroll;
            for (int i = 0; i < eng.State.Assistants.Count; i++)
            {
                int c = i % cols, row = i / cols;
                RectangleF cr = new RectangleF(r.X + c * (cardW + 12), y + row * (cardH + 12), cardW, cardH);
                if (cr.Bottom > gridRect.Y - 20 && cr.Top < gridRect.Bottom + 20)
                    DrawAssistantCard(g, eng.State.Assistants[i], cr);
            }
            float rows = (float)Math.Ceiling(eng.State.Assistants.Count / (double)cols);
            float totalH = rows * (cardH + 12) + 86;
            pageScroll = Math.Max(0, Math.Min(pageScroll, Math.Max(0, totalH - r.Height)));
            g.Clip = oc;
        }

        private void DrawAssistantCard(Graphics g, Assistant a, RectangleF r)
        {
            bool hov = Hov(r);
            Kit.FillRR(g, r, 8, Theme.Panel);
            Kit.DrawRR(g, r, 8, hov ? Theme.Accent : Theme.Border, hov ? 1.4f : 1f);
            Kit.FillRR(g, new RectangleF(r.X + 1, r.Y + 1, r.Width - 2, 5), 2, a.AccentColor);

            if (a.IsBot) Gfx.Mascot(g, new RectangleF(r.X + 14, r.Y + 16, 40, 38), RunningCount > 0 ? "running" : "idle");
            else Kit.Avatar(g, new RectangleF(r.X + 14, r.Y + 16, 38, 38), a.Name, a.AccentColor, true);
            Kit.Text(g, a.Name, new RectangleF(r.X + 62, r.Y + 12, r.Width - 128, 24), Theme.F(10.5f, FontStyle.Bold), Theme.Ink);
            Kit.Text(g, a.Handle, new RectangleF(r.X + 62, r.Y + 34, r.Width - 128, 20), Theme.Mono(8f), Theme.Sub);

            if (a.IsBot) Gfx.Pill(g, r.Right - 68, r.Y + 18, "协调器", Color.FromArgb(226, 239, 255), Theme.Accent, Color.Empty, Theme.F(7.5f, FontStyle.Bold));
            else Gfx.Pill(g, r.Right - 68, r.Y + 18, "助手", Theme.PanelAlt, Theme.Sub, Color.Empty, Theme.F(7.5f));

            // Job sentence (Mira's core job field)
            RectangleF jobBox = new RectangleF(r.X + 14, r.Y + 62, r.Width - 28, 48);
            Kit.FillRR(g, jobBox, 5, Theme.CardSoft);
            Kit.Text(g, a.Job, new RectangleF(jobBox.X + 8, jobBox.Y + 2, jobBox.Width - 16, jobBox.Height - 4), Theme.F(8f), Theme.Ink, StringAlignment.Near, StringAlignment.Near, true);

            // Model & effort chip
            Kit.Text(g, $"{a.Agent} · {ShortModel(string.IsNullOrEmpty(a.Model) ? (a.Agent.Contains("Codex") ? CodexDefaultModelLabel() : "sonnet") : a.Model)} · {a.Effort}", new RectangleF(r.X + 14, r.Y + 114, r.Width - 28, 20), Theme.F(7.8f, FontStyle.Bold), Theme.Sub);
            Color sc = a.StatusText.StartsWith("待你") ? Color.FromArgb(214, 124, 0) : (a.ActiveCount > 0 ? Color.FromArgb(40, 150, 80) : Theme.Dim);
            Kit.Text(g, "● " + a.StatusText, new RectangleF(r.X + 14, r.Y + 133, r.Width - 28, 20), Theme.F(7.8f), sc);

            // Action buttons
            RectangleF msgB = new RectangleF(r.X + 14, r.Bottom - 32, 76, 26);
            Gfx.Button(g, msgB, "发消息", Theme.F(7.8f), "normal", Hov(msgB), false);
            string aid = a.Id;
            RegHit(msgB, "as-msg-" + aid, () => OpenDirectMessage(a), "与该助手单独对话（DM）");

            RectangleF jobB = new RectangleF(msgB.Right + 8, r.Bottom - 32, 86, 26);
            Gfx.Button(g, jobB, "派工作", Theme.F(7.8f), "primary", Hov(jobB), false);
            RegHit(jobB, "as-dispatch-" + aid, () =>
            {
                if (a.IsBot) { selectedChannelId = "c0"; Navigate("chats"); chatBox.Focus(); }
                else { pendingAssignAssistantId = aid; formPrompt = ""; modal = "dispatchAssistant"; }
            }, "把一项工作交给它（自动开启专属会话与工作项）");

            RectangleF setB = new RectangleF(jobB.Right + 8, r.Bottom - 32, 64, 26);
            Gfx.Button(g, setB, "设置", Theme.F(7.8f), "flat", Hov(setB), false);
            RegHit(setB, "as-set-" + aid, () => OpenEditAssistantModal(a), "修改模型、推理强度与额度来源");
        }

        private void OpenDirectMessage(Assistant a)
        {
            Channel ch = eng.State.Channels.FirstOrDefault(c => c.Kind == "dm" && c.Name == a.Name);
            if (ch == null)
            {
                ch = new Channel { Id = "dm-" + Guid.NewGuid().ToString("N").Substring(0, 6), Name = a.Name, Kind = "dm", Desc = $"{a.Agent} · {a.Model} · {a.Effort}" };
                ch.Messages.Add(new ChatMessage { Sender = a.Name, Kind = "assistant", TimeText = DateTime.Now.ToString("HH:mm"), Text = $"我是 {a.Name}（{a.Agent}）。职责：{a.Job}。直接跟我说你的需求，我接手后会开启自己的工作会话。" });
                eng.State.Channels.Add(ch);
            }
            selectedChannelId = ch.Id;
            Navigate("chats");
            Invalidate();
        }

        private void OpenEditAssistantModal(Assistant a)
        {
            pendingAssignAssistantId = a.Id;
            formAgent = a.Agent; formModel = a.Model; formEffort = a.Effort;
            modal = "editAssistant";
        }

        private class TeamTemplate
        {
            public string Name, Desc, Tag;
            public Color Color;
            public Tuple<string, string>[] Roles; // name, job
        }

        private List<TeamTemplate> GetTeamTemplates()
        {
            return new List<TeamTemplate>
            {
                new TeamTemplate { Name = "一人公司团队", Tag = "4 个助手", Desc = "独立开发：从产品、海报、文案到账目，各有一双手。", Color = Theme.MetroCobalt,
                    Roles = new[] { Tuple.Create("产品工匠·Builder", "从想法到上线，负责功能实现与迭代"), Tuple.Create("客服小助手·Support", "回答用户问题，汇总反馈与需求"), Tuple.Create("内容主理·Content", "发布文案、配图创意与社媒排期"), Tuple.Create("账务管家·Finance", "记账、对账、报销与收入分析") } },
                new TeamTemplate { Name = "增长与营销团队", Tag = "3 个助手", Desc = "为市场团队配齐内容、投放与用户运营——每条线一双手。", Color = Theme.MetroPurple,
                    Roles = new[] { Tuple.Create("内容主笔·Editor", "选题、撰写、配图与短视频脚本"), Tuple.Create("投放优化师·Ads", "广告计划、创意素材与归因复盘"), Tuple.Create("用户运营·Ops", "社群、邮件与召回活动运营") } },
                new TeamTemplate { Name = "独立游戏开发小队", Tag = "4 个助手", Desc = "玩法原型、像素与 3D 资产、关卡脚本、测试与宣发同步推进。", Color = Theme.MetroCoral,
                    Roles = new[] { Tuple.Create("主程序·Gameplay", "核心玩法逻辑、物理与性能优化"), Tuple.Create("美术工坊·Art", "概念原画、UI 风格与材质规范"), Tuple.Create("关卡叙事·Level", "关卡结构、剧情脚本与数值表"), Tuple.Create("QA 猎虫人·QA", "自动化测试、兼容性矩阵与回归") } },
                new TeamTemplate { Name = "电商运营小队", Tag = "4 个助手", Desc = "店铺运营、广告投放、客服与复购——一条线一双手。", Color = Theme.MetroAmber,
                    Roles = new[] { Tuple.Create("店长·ShopOps", "商品上架文案与详情页优化"), Tuple.Create("投手·AdsOpt", "直通车与信息流计划调优"), Tuple.Create("客服·CS", "售前售后标准话术与工单"), Tuple.Create("私域运营·CRM", "老客复购与会员活动") } }
            };
        }

        private void DrawAssistantMarketView(Graphics g, RectangleF r)
        {
            // Sub-tabs Teams / Single like Mira screenshot
            RectangleF st1 = new RectangleF(r.X, r.Y, 120, 30);
            RectangleF st2 = new RectangleF(st1.Right + 8, r.Y, 120, 30);
            Gfx.Button(g, st1, "团队 Teams", Theme.F(8.8f), marketTab == "teams" ? "primary" : "normal", Hov(st1), false);
            Gfx.Button(g, st2, "单个助手", Theme.F(8.8f), marketTab == "single" ? "primary" : "normal", Hov(st2), false);
            RegHit(st1, "mkt-teams", () => marketTab = "teams");
            RegHit(st2, "mkt-single", () => marketTab = "single");
            Kit.Text(g, "找不到想要的？点击「新建助手」，一句话就能配一个。", new RectangleF(st2.Right + 20, r.Y, r.Width - 280, 30), Theme.F(8.5f), Theme.Sub);

            float gy = r.Y + 42;
            RectangleF view = new RectangleF(r.X, gy, r.Width, r.Bottom - gy);
            System.Drawing.Region oc = g.Clip; using (GraphicsPath cp = Gfx.RR(view, 0)) g.SetClip(cp);

            if (marketTab == "teams")
            {
                List<TeamTemplate> teams = GetTeamTemplates();
                int cols = r.Width > 780 ? 2 : 1;
                float cw = (r.Width - (cols - 1) * 14) / cols;
                float ch = 276;
                for (int i = 0; i < teams.Count; i++)
                {
                    TeamTemplate t = teams[i];
                    RectangleF cr = new RectangleF(r.X + (i % cols) * (cw + 14), gy + (i / cols) * (ch + 14) - pageScroll, cw, ch);
                    if (cr.Bottom < view.Y - 20 || cr.Top > view.Bottom + 20) continue;
                    Kit.FillRR(g, cr, 8, Theme.Panel);
                    Kit.DrawRR(g, cr, 8, Theme.Border, 1f);
                    Kit.FillRR(g, new RectangleF(cr.X + 1, cr.Y + 1, cr.Width - 2, 5), 2, t.Color);
                    Kit.Text(g, t.Name, new RectangleF(cr.X + 16, cr.Y + 10, cr.Width - 110, 28), Theme.F(11f, FontStyle.Bold), Theme.Ink);
                    Gfx.Pill(g, cr.Right - 90, cr.Y + 15, t.Tag, Theme.PanelAlt, Theme.Sub, Color.Empty, Theme.F(7.5f));
                    Kit.Text(g, t.Desc, new RectangleF(cr.X + 16, cr.Y + 40, cr.Width - 32, 34), Theme.F(8.3f), Theme.Sub, StringAlignment.Near, StringAlignment.Near, true);

                    float ry = cr.Y + 80;
                    foreach (var role in t.Roles)
                    {
                        RectangleF rr = new RectangleF(cr.X + 14, ry, cr.Width - 28, 36);
                        Kit.FillRR(g, rr, 4, Theme.CardSoft);
                        Gfx.FillEllipse(g, rr.X + 10, ry + 11, 14, 14, t.Color);
                        Kit.Text(g, role.Item1, new RectangleF(rr.X + 32, ry - 1, 140, 20), Theme.F(8.2f, FontStyle.Bold), Theme.Ink);
                        Kit.Text(g, role.Item2, new RectangleF(rr.X + 32, ry + 16, rr.Width - 40, 19), Theme.F(7.4f), Theme.Sub);
                        ry += 40;
                    }
                    Kit.Text(g, "由 BTX Bot 统筹派单", new RectangleF(cr.X + 16, cr.Bottom - 40, 180, 30), Theme.F(8f), Theme.Dim);
                    RectangleF addB = new RectangleF(cr.Right - 110, cr.Bottom - 42, 96, 32);
                    Gfx.Button(g, addB, "添加团队", Theme.F(8.5f, FontStyle.Bold), "primary", Hov(addB), false);
                    TeamTemplate cap = t;
                    RegHit(addB, "mkt-add-" + t.Name, () => AddTeamFromTemplate(cap), "一键把整支团队加入空间（由 BTX Bot 统一协调）");
                }
            }
            else
            {
                Tuple<string, string, string, Color>[] singles =
                {
                    Tuple.Create("性能压测专家", "专做 k6 / JMeter 压测矩阵、火焰图解读与 P95 瓶颈归因。", "DSH · DeepSeek V4", Theme.MetroTeal),
                    Tuple.Create("安全审计员", "审查权限边界、密钥泄露风险、SQL 注入与依赖漏洞。", "Claude Code · Opus 4.8", Theme.MetroCoral),
                    Tuple.Create("Rust 系统工匠", "负责高并发原生模块、内存安全与跨平台编译。", "Codex · GPT-5.4-Codex", Theme.MetroCobalt),
                    Tuple.Create("文案与本地化", "中英日韩多语言润色、品牌语调一致性与术语库维护。", "Antigravity · Gemini 4 Pro", Theme.MetroPurple)
                };
                float cw = (r.Width - 14) / 2;
                for (int i = 0; i < singles.Length; i++)
                {
                    var s = singles[i];
                    RectangleF cr = new RectangleF(r.X + (i % 2) * (cw + 14), gy + (i / 2) * 146 - pageScroll, cw, 132);
                    Kit.FillRR(g, cr, 8, Theme.Panel); Kit.DrawRR(g, cr, 8, Theme.Border, 1f);
                    Kit.Avatar(g, new RectangleF(cr.X + 14, cr.Y + 16, 38, 38), s.Item1, s.Item4, true);
                    Kit.Text(g, s.Item1, new RectangleF(cr.X + 62, cr.Y + 12, cr.Width - 150, 26), Theme.F(10.5f, FontStyle.Bold), Theme.Ink);
                    Kit.Text(g, s.Item3, new RectangleF(cr.X + 62, cr.Y + 38, cr.Width - 150, 20), Theme.Mono(7.8f), Theme.Sub);
                    Kit.Text(g, s.Item2, new RectangleF(cr.X + 14, cr.Y + 64, cr.Width - 140, 42), Theme.F(8.3f), Theme.Sub, StringAlignment.Near, StringAlignment.Near, true);
                    RectangleF ab = new RectangleF(cr.Right - 108, cr.Bottom - 46, 92, 32);
                    Gfx.Button(g, ab, "添加", Theme.F(8.5f, FontStyle.Bold), "primary", Hov(ab), false);
                    var cap = s;
                    RegHit(ab, "mkt-add-s-" + i, () => AddSingleAssistant(cap.Item1, cap.Item2, cap.Item3, cap.Item4));
                }
            }
            g.Clip = oc;
        }

        private void AddTeamFromTemplate(TeamTemplate t)
        {
            int added = 0;
            foreach (var role in t.Roles)
            {
                if (eng.State.Assistants.Any(a => a.Name == role.Item1)) continue;
                string agent = role.Item1.Contains("程序") || role.Item1.Contains("Builder") || role.Item1.Contains("测试") || role.Item1.Contains("QA") ? "Claude Code" : (role.Item1.Contains("美术") || role.Item1.Contains("内容") ? "Antigravity" : "Codex");
                eng.State.Assistants.Add(new Assistant
                {
                    Id = "as-" + Guid.NewGuid().ToString("N").Substring(0, 6),
                    Name = role.Item1, Handle = "@" + role.Item1.GetHashCode().ToString("x").TrimStart('-').Substring(0, 6),
                    Job = role.Item2, Agent = agent, Model = Engine.DefaultModelForAgent(agent), Effort = "high",
                    ColorArgb = t.Color.ToArgb(), StatusText = "新加入 · 待命", Skills = new List<string> { "团队协作", "文档沉淀" }
                });
                added++;
            }
            eng.RefreshAssistantsPublic();
            eng.Save();
            Toast($"已把「{t.Name}」加入空间（新增 {added} 位助手），BTX Bot 已可为其派单");
            membersTab = "assistants";
        }

        private void AddSingleAssistant(string name, string job, string modelStr, Color col)
        {
            if (eng.State.Assistants.Any(a => a.Name == name)) { Toast("该助手已在成员列表中"); return; }
            string ag = modelStr.Contains("Codex") ? "Codex" : (modelStr.Contains("Gemini") ? "Antigravity" : (modelStr.Contains("DeepSeek") ? "DSH" : "Claude Code"));
            eng.State.Assistants.Add(new Assistant { Id = "as-" + Guid.NewGuid().ToString("N").Substring(0, 6), Name = name, Handle = "@" + Guid.NewGuid().ToString("N").Substring(0, 5), Job = job, Agent = ag, Model = Engine.DefaultModelForAgent(ag), Effort = "high", ColorArgb = col.ToArgb(), StatusText = "新加入 · 待命" });
            eng.Save();
            Toast("已添加助手：" + name);
            membersTab = "assistants";
        }

        private void DrawNewAssistantForm(Graphics g, RectangleF r)
        {
            bool inputsAllowed = !UiOverlayActive();
            Kit.Text(g, "新建助手 New assistant", new RectangleF(r.X + 8, r.Y, r.Width - 16, 34), Theme.F(15f, FontStyle.Bold), Theme.Ink);
            Kit.Text(g, "一句话就够了，马上可用；之后对它说「从现在起……」它也会把这句话记成自己的规则。", new RectangleF(r.X + 8, r.Y + 34, r.Width - 16, 24), Theme.F(8.8f), Theme.Sub);

            RectangleF card = new RectangleF(r.X + 8, r.Y + 70, Math.Min(780, r.Width - 16), r.Height - 78);
            Kit.FillRR(g, card, 10, Theme.Panel);
            Kit.DrawRR(g, card, 10, Theme.Border, 1f);

            float x = card.X + 24, w = card.Width - 48, y = card.Y + 18;
            // Name row with preview avatar
            Color previewC = Theme.MetroCobalt;
            Kit.Avatar(g, new RectangleF(x, y, 44, 44), string.IsNullOrEmpty(formName) ? "助" : formName, previewC, true);
            DrawInputFrame(g, new RectangleF(x + 56, y, w - 56, 44), modalBoxes[0].Focused);
            modalBoxShow[0] = inputsAllowed; modalBoxRects[0] = new RectangleF(x + 70, y + 11, w - 84, 22); modalBoxCues[0] = "助手名字（例如：性能压测专家）";
            formName = modalBoxes[0].Visible ? modalBoxes[0].Text : formName;
            y += 58;

            Kit.Text(g, "它能为你做什么（一句话职责，BTX Bot 按此派活）", new RectangleF(x, y, w, 24), Theme.F(9f, FontStyle.Bold), Theme.Ink);
            y += 28;
            DrawInputFrame(g, new RectangleF(x, y, w, 54), modalBoxes[1].Focused);
            modalBoxShow[1] = inputsAllowed; modalBoxRects[1] = new RectangleF(x + 12, y + 8, w - 24, 38); modalBoxCues[1] = "例如：只改 web/ 下的页面，完成后必须跑一遍 lint 和单元测试。"; modalBoxMulti[1] = false;
            formJob = modalBoxes[1].Visible ? modalBoxes[1].Text : formJob;
            y += 68;

            // Model / Effort / Credit / Workspace 2x2 grid (Mira New assistant layout)
            float half = (w - 16) / 2f;
            DrawFormSelector(g, new RectangleF(x, y, half, 52), "Model 模型", formModel + " (" + formAgent + ")", () => OpenModelForFormModalAnchor(new RectangleF(x, y + 24, half, 20), 0));
            DrawFormSelector(g, new RectangleF(x + half + 16, y, half, 52), "Effort 推理强度", formEffort, () => OpenMenu(new RectangleF(x + half + 16, y + 24, half, 20), new[] { "low", "medium", "high", "xhigh" }.Select(e => new MenuOption { Label = e, Hint = formEffort == e ? "✓" : "", Action = () => formEffort = e }).ToList(), "推理强度"));
            y += 64;
            DrawFormSelector(g, new RectangleF(x, y, half, 52), "Credit source 额度来源", formCredit, () => OpenMenu(new RectangleF(x, y + 24, half, 20), new[] { "自动 (Auto)", "本机账号", "BTX 点数", "空间点数" }.Select(e => new MenuOption { Label = e, Hint = formCredit == e ? "✓" : "", Action = () => formCredit = e }).ToList(), "额度来源"));
            DrawFormSelector(g, new RectangleF(x + half + 16, y, half, 52), "Workspace 默认工作区", formWorkspace, () => OpenMenu(new RectangleF(x + half + 16, y + 24, half, 20), new[] { "Default-Workspace", "btx-workbench", "btx-ui-kit" }.Select(e => new MenuOption { Label = e, Hint = formWorkspace == e ? "✓" : "", Action = () => formWorkspace = e }).ToList(), "默认工作区"));
            y += 68;

            // Skills picker chips
            Kit.Text(g, "Skills 技能标签（点击增减，用于智能匹配任务）", new RectangleF(x, y, w, 24), Theme.F(9f, FontStyle.Bold), Theme.Ink);
            y += 30;
            float sx = x;
            foreach (string sk in new[] { "代码重构", "单元测试", "代码审查", "UI 设计", "数据分析", "撰写文档", "性能压测", "运维脚本" })
            {
                float cw = Gfx.Measure(g, sk, Theme.F(8.2f)).Width + 24;
                if (sx + cw > x + w) { sx = x; y += 32; }
                bool on = formSkills.Contains(sk);
                Kit.FillRR(g, new RectangleF(sx, y, cw, 26), 13, on ? Theme.Accent : Theme.PanelAlt);
                Kit.DrawRR(g, new RectangleF(sx, y, cw, 26), 13, on ? Theme.Accent : Theme.Border, 1f);
                Kit.Text(g, (on ? "✓ " : "+ ") + sk, new RectangleF(sx, y, cw, 26), Theme.F(8.2f, FontStyle.Bold), on ? Color.White : Theme.Sub, StringAlignment.Center);
                string skc = sk;
                RegHit(new RectangleF(sx, y, cw, 26), "fskill-" + sk, () => { if (formSkills.Contains(skc)) formSkills.Remove(skc); else formSkills.Add(skc); });
                sx += cw + 8;
            }

            // Bottom create/cancel
            float by = card.Bottom - 58;
            RectangleF createB = new RectangleF(x + w - 136, by, 136, 36);
            Gfx.Button(g, createB, "创建助手", Theme.F(9.5f, FontStyle.Bold), "primary", Hov(createB), false);
            RegHit(createB, "create-ass-submit", CreateAssistantFromForm, "创建后立即可被 BTX Bot 调用");
            RectangleF cancelB = new RectangleF(createB.X - 98, by, 88, 36);
            Gfx.Button(g, cancelB, "取消", Theme.F(9f), "normal", Hov(cancelB), false);
            RegHit(cancelB, "create-ass-cancel", () => { modalBoxes[0].Clear(); modalBoxes[1].Clear(); membersTab = "assistants"; });
        }

        private void OpenModelForFormModalAnchor(RectangleF anchor, int mode)
        {
            string[] agents = { "Claude Code", "Codex", "Antigravity", "DSH", "Kimi Code" };
            OpenMenu(anchor, agents.Select(ag => new MenuOption { Label = ag + " · " + Engine.DefaultModelForAgent(ag), Icon = "bot", Hint = formAgent == ag ? "✓" : "", Action = () => { formAgent = ag; formModel = Engine.DefaultModelForAgent(ag); } }).ToList(), "选择默认 Agent 与模型");
        }

        private void DrawFormSelector(Graphics g, RectangleF r, string label, string value, Action onClick)
        {
            Kit.Text(g, label, new RectangleF(r.X, r.Y - 2, r.Width, 20), Theme.F(8f), Theme.Sub);
            RectangleF vr = new RectangleF(r.X, r.Y + 20, r.Width, 30);
            DrawInputFrame(g, vr, Hov(vr));
            Kit.Text(g, value.Length > 28 ? value.Substring(0, 27) + "…" : value, new RectangleF(vr.X + 10, vr.Y, vr.Width - 36, vr.Height), Theme.F(8.6f, FontStyle.Bold), Theme.Ink);
            Gfx.Icon(g, "chevD", vr.Right - 14, vr.Y + 15, 10, Theme.Sub);
            RegHit(vr, "fsel-" + label, onClick, label);
        }

        private void CreateAssistantFromForm()
        {
            string nm = string.IsNullOrWhiteSpace(formName) ? "新助手 " + (eng.State.Assistants.Count + 1) : formName.Trim();
            string job = string.IsNullOrWhiteSpace(formJob) ? "听从 BTX Bot 与你指派的任务，完成后汇报结果。" : formJob.Trim();
            eng.State.Assistants.Add(new Assistant
            {
                Id = "as-" + Guid.NewGuid().ToString("N").Substring(0, 6),
                Name = nm, Handle = "@" + Guid.NewGuid().ToString("N").Substring(0, 5), Job = job,
                Agent = formAgent, Model = formModel, Effort = formEffort, CreditSource = formCredit == "自动 (Auto)" ? "本机账号" : formCredit,
                ColorArgb = Color.FromArgb(70, 120 + eng.State.Assistants.Count * 17 % 110, 190).ToArgb(),
                StatusText = "新创建 · 待命", Skills = formSkills.ToList()
            });
            eng.Save();
            modalBoxes[0].Clear(); modalBoxes[1].Clear();
            formName = ""; formJob = "";
            selectedMemberId = eng.State.Assistants.Last().Id;
            membersTab = "assistants";
            Toast($"助手「{nm}」已加入空间！对它说「从现在起……」也会成为它的长期规则。");
        }

        // ================= 5. Automations page =================
        private void DrawAutomationsPage(Graphics g, RectangleF r)
        {
            Kit.Paper(g, r);
            Kit.Text(g, "自动化 Automations", new RectangleF(r.X + 22, r.Y + 14, 320, 34), Theme.F(15f, FontStyle.Bold), Theme.Ink);
            Kit.Text(g, "定时运行的提示词 —— 到点自动启动独立会话执行，结果与产物自动归档到资料库。", new RectangleF(r.X + 22, r.Y + 46, r.Width - 220, 24), Theme.F(8.8f), Theme.Sub);
            RectangleF newAu = new RectangleF(r.Right - 166, r.Y + 18, 144, 32);
            Gfx.Button(g, newAu, "+ 新建自动化", Theme.F(9f, FontStyle.Bold), "primary", Hov(newAu), false);
            RegHit(newAu, "au-new-btn", () => { formName = ""; formPrompt = ""; formSchedule = "每天 09:00"; modal = "newAutomation"; }, "新建定时任务");

            // Info banner (Mira: schedules stay on their host)
            RectangleF info = new RectangleF(r.X + 22, r.Y + 80, r.Width - 44, 46);
            Kit.FillRR(g, info, 6, Color.FromArgb(230, 244, 255));
            Kit.DrawRR(g, info, 6, Color.FromArgb(170, 206, 240), 1f);
            Gfx.Icon(g, "lock", info.X + 20, info.Y + 23, 15, Theme.Accent);
            Kit.Text(g, "重要规则：定时任务保存在创建它的 Host 上。切换空间不会迁移定时任务；只有在该 Host 在线时才会触发。", new RectangleF(info.X + 38, info.Y, info.Width - 48, info.Height), Theme.F(8.4f), Theme.Ink);

            float y = info.Bottom + 14;
            foreach (Automation au in eng.State.Automations)
            {
                RectangleF card = new RectangleF(r.X + 22, y, r.Width - 44, 142);
                bool sel = selectedAutomationId == au.Id;
                Kit.FillRR(g, card, 8, Theme.Panel);
                Kit.DrawRR(g, card, 8, sel ? Theme.Accent : (Hov(card) ? Color.FromArgb(156, 190, 232) : Theme.Border), sel ? 1.4f : 1f);
                Kit.FillRR(g, new RectangleF(card.X, card.Y + 14, 4, card.Height - 28), 2, au.Enabled ? Theme.MetroTeal : Theme.Dim);

                Kit.FillRR(g, new RectangleF(card.X + 18, card.Y + 18, 38, 38), 8, au.Enabled ? Theme.MetroTeal : Color.FromArgb(140, 148, 160));
                Gfx.Icon(g, "clock", card.X + 37, card.Y + 37, 21, Color.White);
                Kit.Text(g, au.Name, new RectangleF(card.X + 68, card.Y + 12, card.Width - 330, 28), Theme.F(11f, FontStyle.Bold), Theme.Ink);
                Gfx.Pill(g, card.X + 68 + Gfx.Measure(g, au.Name, Theme.F(11f, FontStyle.Bold)).Width + 12, card.Y + 16, au.Schedule, Color.FromArgb(225, 239, 255), Theme.Accent, Color.Empty, Theme.F(8f, FontStyle.Bold));

                Kit.Text(g, au.Prompt, new RectangleF(card.X + 68, card.Y + 46, card.Width - 260, 44), Theme.F(8.6f), Theme.Sub, StringAlignment.Near, StringAlignment.Near, true);
                Kit.Text(g, $"上次：{au.LastRun}   ·   下次：{au.NextRun}   ·   累计执行 {au.RunCount} 次   ·   Agent: {au.Agent}", new RectangleF(card.X + 68, card.Y + 98, card.Width - 240, 26), Theme.F(8f), Theme.Dim);

                // Win8 toggle switch on right
                Kit.Text(g, au.Enabled ? "已启用" : "已停用", new RectangleF(card.Right - 196, card.Y + 20, 56, 24), Theme.F(8f, FontStyle.Bold), au.Enabled ? Theme.MetroTeal : Theme.Sub, StringAlignment.Far);
                RectangleF tog = new RectangleF(card.Right - 132, card.Y + 20, 42, 22);
                Gfx.Toggle(g, tog, au.Enabled, Hov(tog));
                string aid = au.Id;
                RegHit(tog, "au-tog-" + aid, () => { Automation target = eng.State.Automations.FirstOrDefault(x => x.Id == aid); if (target != null) { target.Enabled = !target.Enabled; eng.Save(); } }, "启用 / 停用此自动化");

                RectangleF runNow = new RectangleF(card.Right - 126, card.Y + 56, 108, 30);
                Gfx.Button(g, runNow, "▶ 立即运行", Theme.F(8.3f, FontStyle.Bold), "normal", Hov(runNow), false);
                RegHit(runNow, "au-run-now-" + aid, () => RunAutomationNow(aid), "立即按此提示词启动一次会话（演示沙盒）");

                RectangleF delB = new RectangleF(card.Right - 126, card.Y + 96, 108, 28);
                Gfx.Button(g, delB, "删除自动化", Theme.F(8f), "flat", Hov(delB), false);
                RegHit(delB, "au-del-" + aid, () => { eng.State.Automations.RemoveAll(x => x.Id == aid); eng.Save(); Toast("已删除自动化"); });

                RegHit(new RectangleF(card.X + 10, card.Y + 4, card.Width - 150, 18), "au-sel-" + aid, () => selectedAutomationId = aid, "");
                y += 154;
            }
        }

        private void RunAutomationNow(string aid)
        {
            eng.RunAutomationById(aid, true, out string msg);
            Toast(msg);
        }

        // ================= 6. Get Started (Mira's exact 3-step flow) =================
        private void DrawGetStartedPage(Graphics g, RectangleF r)
        {
            Kit.Paper(g, r);
            // Top bar of Get started (Mira: 01 Install agents / ✓ Connect models / 03 Pick scenarios + Later)
            RectangleF top = new RectangleF(r.X + 16, r.Y + 12, r.Width - 32, 50);
            Kit.FillRR(g, top, 10, Theme.Panel);
            Kit.DrawRR(g, top, 10, Theme.Border, 1f);
            Gfx.Mascot(g, new RectangleF(top.X + 14, top.Y + 12, 26, 25), "running");
            Kit.Text(g, "Get started", new RectangleF(top.X + 48, top.Y, 120, top.Height), Theme.F(11f, FontStyle.Bold), Theme.Ink);

            // Step pills
            string[] stepLabels = { "01  安装 Agents", eng.State.InstalledClaude || eng.State.InstalledCodex ? "✓  连接模型与额度" : "02  连接模型与额度", "03  选择场景与起步" };
            float stepAvail = top.Right - 96 - (top.X + 156);
            float stepW = Math.Max(120, Math.Min(186, (stepAvail - 16) / 3f));
            float sx = top.X + 156 + Math.Max(0, (stepAvail - (stepW * 3 + 16)) / 2f);
            for (int i = 0; i < 3; i++)
            {
                RectangleF sr = new RectangleF(sx + i * (stepW + 8), top.Y + 11, stepW, 28);
                bool on = eng.State.GetStartedStep == i || (getStartedFocusStep == i && eng.State.GetStartedStep >= 3);
                bool active = eng.State.GetStartedStep == i;
                Kit.FillRR(g, sr, 14, active ? Theme.Accent : (on ? Color.FromArgb(224, 238, 255) : Theme.PanelAlt));
                Kit.Text(g, stepLabels[i], sr, Theme.F(8.3f, FontStyle.Bold), active ? Color.White : (on ? Theme.Accent : Theme.Sub), StringAlignment.Center);
                int idx = i;
                RegHit(sr, "gs-pill-" + i, () => {
                    if (idx == 1 && !(CliDiscovery.GetClaude().Found || CliDiscovery.GetCodex().Found)) { Toast("请先完成第 1 步：本机至少安装 Claude Code 或 Codex 其中一个 CLI 后再进入模型额度设置。"); return; }
                    eng.State.GetStartedStep = idx; getStartedFocusStep = idx; pageScroll = 0;
                }, "跳转到第 " + (i + 1) + " 步");
            }
            RectangleF laterB = new RectangleF(top.Right - 84, top.Y + 12, 70, 26);
            Gfx.Button(g, laterB, "稍后", Theme.F(8.3f), "flat", Hov(laterB), false);
            RegHit(laterB, "gs-later", () => { eng.State.GetStartedDismissed = true; eng.Save(); Navigate("sessions"); Toast("已跳过新手引导（Later）：右栏 Get started 入口已隐藏。之后可在左下头像菜单随时重新打开。"); }, "暂时跳过新手引导（点 Later 后右栏不再显示此入口）");

            int step = Math.Max(0, Math.Min(2, eng.State.GetStartedStep));
            getStartedFocusStep = step;
            if (step == 0) DrawGetStartedStep1(g, new RectangleF(r.X + 30, top.Bottom + 22, r.Width - 60, r.Bottom - top.Bottom - 38));
            else if (step == 1) DrawGetStartedStep2(g, new RectangleF(r.X + 30, top.Bottom + 22, r.Width - 60, r.Bottom - top.Bottom - 38));
            else DrawGetStartedStep3(g, new RectangleF(r.X + 30, top.Bottom + 22, r.Width - 60, r.Bottom - top.Bottom - 38));
        }

        private void DrawGetStartedStep1(Graphics g, RectangleF r)
        {
            Kit.Text(g, "第 1 步：安装并检测本机 Agents", new RectangleF(r.X, r.Y, r.Width, 38), Theme.F(20f, FontStyle.Bold), Theme.Ink);
            Kit.Text(g, "BTX 直接驱动你本机真实的 Claude Code 与 Codex CLI。这里只读取真实检测结果，绝不伪造「模拟安装完成」。", new RectangleF(r.X, r.Y + 40, r.Width, 26), Theme.F(8.8f), Theme.Sub);

            CliToolInfo cl = CliDiscovery.GetClaude();
            CliToolInfo cx = CliDiscovery.GetCodex();

            // Two REAL cards only (no fake DSH / Kimi cards)
            string[,] info =
            {
                { "Claude Code", "Anthropic 官方 CLI", "@anthropic-ai/claude-code", "claude", cl.Found ? "1" : "0", cl.Version, cl.ExePath, "196", "112", "62" },
                { "Codex", "OpenAI 官方 CLI", "@openai/codex", "codex", cx.Found ? "1" : "0", cx.Version, cx.ExePath, "24", "122", "182" }
            };
            float gap = 18, cw = (r.Width - gap) / 2f, cy = r.Y + 82, chH = 208;
            for (int i = 0; i < 2; i++)
            {
                RectangleF cr = new RectangleF(r.X + i * (cw + gap), cy, cw, chH);
                bool inst = info[i, 4] == "1";
                Color col = Color.FromArgb(int.Parse(info[i, 7]), int.Parse(info[i, 8]), int.Parse(info[i, 9]));
                Kit.FillRR(g, cr, 10, Theme.Panel);
                Kit.DrawRR(g, cr, 10, inst ? Color.FromArgb(60, 176, 112) : col, 1.6f);
                Kit.FillRR(g, new RectangleF(cr.X + 18, cr.Y + 18, 40, 40), 9, col);
                Gfx.Icon(g, i == 0 ? "bot" : "terminal", cr.X + 38, cr.Y + 38, 22, Color.White);
                Kit.Text(g, info[i, 0], new RectangleF(cr.X + 70, cr.Y + 14, cr.Width - 170, 28), Theme.F(13f, FontStyle.Bold), Theme.Ink);
                Kit.Text(g, info[i, 1], new RectangleF(cr.X + 70, cr.Y + 40, cr.Width - 170, 22), Theme.F(8.2f), Theme.Sub);
                Gfx.Pill(g, cr.Right - 112, cr.Y + 20, inst ? "已检测到" : "未安装", inst ? Color.FromArgb(220, 246, 232) : Color.FromArgb(250, 232, 228), inst ? Color.FromArgb(24, 132, 72) : Color.FromArgb(190, 60, 44), Color.Empty, Theme.F(7.8f, FontStyle.Bold));

                if (inst)
                {
                    Kit.Text(g, "版本：" + info[i, 5] + "（原生 exe 子进程驱动）", new RectangleF(cr.X + 18, cr.Y + 74, cr.Width - 36, 24), Theme.F(8.4f, FontStyle.Bold), Theme.MetroGreen);
                    Kit.Text(g, info[i, 6], new RectangleF(cr.X + 18, cr.Y + 100, cr.Width - 36, 22), Theme.Mono(7.4f), Theme.Dim, StringAlignment.Near, StringAlignment.Center, false, true);
                }
                else
                {
                    Kit.Text(g, "官方安装包：" + info[i, 2] + "（需本机已装 Node.js / npm）", new RectangleF(cr.X + 18, cr.Y + 76, cr.Width - 36, 24), Theme.F(8.2f), Theme.Sub);
                }

                RectangleF instB = new RectangleF(cr.X + 18, cr.Bottom - 54, 170, 34);
                Gfx.Button(g, instB, inst ? "在终端中运行登录/验证" : "打开官方终端执行安装", Theme.F(8f, FontStyle.Bold), inst ? "normal" : "primary", Hov(instB), false);
                string pkg = info[i, 2]; string bin = info[i, 3]; bool isInst = inst;
                RegHit(instB, "gs-inst-real-" + i, () =>
                {
                    try
                    {
                        string cmd = isInst
                            ? ("/k echo 已找到 " + bin + "！输入 " + bin + " 后按提示 /login 或 auth login 登录（如已登录可直接关闭此窗口）。 & cmd.exe")
                            : ("/k echo 正在执行官方 npm 全局安装命令：npm install -g " + pkg + " & npm install -g " + pkg + " & echo. & echo 安装结束后请回到 BTX 点击「重新检测 CLI」。 & cmd.exe");
                        System.Diagnostics.Process.Start("cmd.exe", cmd);
                        Toast(isInst ? "已打开终端窗口供你验证登录状态。" : "已打开真实系统终端执行 npm install -g " + pkg + "（安装过程真实可见，装完点「重新检测」）。");
                    }
                    catch (Exception ex) { Toast("无法启动终端：" + ex.Message); }
                }, isInst ? "打开系统 CMD 验证 CLI 可运行" : "打开系统 CMD 真实执行 npm 安装命令（绝不伪造进度）");

                RectangleF copyB = new RectangleF(instB.Right + 10, cr.Bottom - 54, 128, 34);
                Gfx.Button(g, copyB, "复制安装命令", Theme.F(8f), "normal", Hov(copyB), false);
                string cpCmd = "npm install -g " + pkg;
                RegHit(copyB, "gs-copy-cmd-" + i, () => { try { Clipboard.SetText(cpCmd); Toast("已复制到剪贴板：" + cpCmd); } catch { } }, cpCmd);
            }

            // Detection tools strip (real ProbeAllPathTools)
            float my = cy + chH + 16;
            RectangleF recB = new RectangleF(r.X, my, 150, 32);
            Gfx.Button(g, recB, "↻ 重新检测 CLI", Theme.F(8.4f, FontStyle.Bold), "normal", Hov(recB), false);
            RegHit(recB, "gs-refresh-cli", () => { CliDiscovery.GetClaude(true); CliDiscovery.GetCodex(true); CliDiscovery.ProbeAllPathTools(true); Toast("已重新探测 PATH 与 npm 目录中的 Claude Code / Codex 原生可执行文件。"); Invalidate(); });
            Kit.Text(g, "本机 Node：" + (CliDiscovery.ProbeAllPathTools().FirstOrDefault(t => t.Name == "node")?.Version ?? "未检测到") + "    Git：" + (CliDiscovery.ProbeAllPathTools().FirstOrDefault(t => t.Name == "git")?.Version ?? "未检测到"), new RectangleF(recB.Right + 14, my, r.Width - 170, 32), Theme.F(8f), Theme.Sub);

            float by = r.Bottom - 52;
            bool anyInstalled = cl.Found || cx.Found;
            Kit.Text(g, anyInstalled ? "✓ 已检测到至少一个 Agent CLI，可以继续下一步" : "需先安装 Claude Code 或 Codex 任一 CLI 才能继续（也可点右上角「稍后」跳过引导）", new RectangleF(r.X, by + 4, r.Width - 140, 30), Theme.F(8.4f, FontStyle.Bold), anyInstalled ? Theme.MetroGreen : Color.FromArgb(190, 104, 20));
            RectangleF nextB = new RectangleF(r.Right - 110, by, 110, 38);
            Gfx.Button(g, nextB, anyInstalled ? "下一步 →" : "下一步（需先安装）", Theme.F(8.4f, FontStyle.Bold), anyInstalled ? "primary" : "flat", Hov(nextB), false);
            RegHit(nextB, "gs-next-1", () =>
            {
                if (!CliDiscovery.GetClaude(true).Found && !CliDiscovery.GetCodex(true).Found)
                {
                    Toast("官方规则：请先在本机安装 Claude Code 或 Codex 中任意一个 CLI，再点击下一步（或点击右上角「稍后」直接跳过引导）。");
                    return;
                }
                eng.State.InstalledClaude = CliDiscovery.GetClaude().Found;
                eng.State.InstalledCodex = CliDiscovery.GetCodex().Found;
                eng.State.GetStartedStep = 1; pageScroll = 0; eng.Save();
            });
        }

        private void StartInstallAgent(string agentName)
        {
            string pkg = agentName.Contains("Codex") ? "@openai/codex" : "@anthropic-ai/claude-code";
            try
            {
                System.Diagnostics.Process.Start("cmd.exe", "/k npm install -g " + pkg + " & echo 安装完成后回到 BTX 点击「重新检测」 & cmd.exe");
                Toast("已在真实系统终端打开 npm 安装窗口（不使用模拟进度）。");
            }
            catch (Exception ex) { Toast("打开安装终端失败：" + ex.Message); }
        }

        public void FinishInstallImpl(string agentName)
        {
            CliToolInfo cl = CliDiscovery.GetClaude(true);
            CliToolInfo cx = CliDiscovery.GetCodex(true);
            eng.State.InstalledClaude = cl.Found;
            eng.State.InstalledCodex = cx.Found;
            eng.Save();
            if (cl.Found || cx.Found) Toast("本机真实检测：Claude Code " + (cl.Found ? cl.Version : "未安装") + " · Codex " + (cx.Found ? cx.Version : "未安装") + "（真实状态，无模拟安装）");
            else Toast("本机暂未检测到 Claude Code / Codex CLI，请点击卡片上的「打开官方终端执行安装」进行真实安装。");
        }

        private void DrawGetStartedStep2(Graphics g, RectangleF r)
        {
            Kit.Text(g, "第 2 步：连接模型与选择额度来源", new RectangleF(r.X, r.Y, r.Width, 38), Theme.F(20f, FontStyle.Bold), Theme.Ink);
            Kit.Text(g, "官方三额度源互不自动回退。BTX 直接复用你本机 CLI 已登录的凭据（~/.claude、~/.codex），绝不窃取或篡改配置文件。", new RectangleF(r.X, r.Y + 40, r.Width, 26), Theme.F(8.8f), Theme.Sub);

            float cw = (r.Width - 24) / 3f, cy = r.Y + 80, chH = 192;
            string[] names = { "Agent/Model 账号", "个人额度", "空间额度" };
            string[] descs = {
                "使用你自己的 Claude 或 ChatGPT 订阅 / API Key。真实 CLI 直接使用你本机登录凭据，三额度源不自动回退。",
                "使用你的个人 BTX 托管额度（与 Agent 自带账号分开结算，余额不足不会自动回退到账号额度）。",
                "使用协作空间的共享额度池（仅协作空间可开启；个人非协作空间该项置灰不可选）。"
            };
            for (int i = 0; i < 3; i++)
            {
                string src = names[i];
                bool dis = src == "空间额度" && !eng.GetCurrentSpace().IsCollab;
                bool sel = (eng.GetCurrentSpace().DefaultCreditSource ?? "Agent/Model 账号") == src;
                RectangleF cr = new RectangleF(r.X + i * (cw + 12), cy, cw, chH);
                DrawCreditChoiceCard(g, cr, src + (dis ? "（当前空间不可用）" : ""), src, descs[i], sel, () =>
                {
                    if (dis) { Toast("空间额度需要空间已开启协作（IsCollab=true）才可使用，可在 Space settings 中开启。"); return; }
                    eng.GetCurrentSpace().DefaultCreditSource = src;
                    eng.State.CreditMode = src == "Agent/Model 账号" ? "本机账号" : "托管额度";
                    eng.Save();
                    Toast("默认额度来源已设为：" + src);
                }, dis ? Theme.Dim : (i == 0 ? Theme.MetroTeal : (i == 1 ? Theme.MetroCobalt : Theme.MetroPurple)));
            }

            float dy = cy + chH + 18;
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            bool hasClaude = Directory.Exists(Path.Combine(home, ".claude")) || File.Exists(Path.Combine(home, ".claude.json"));
            bool hasCodex = Directory.Exists(Path.Combine(home, ".codex"));
            RectangleF det = new RectangleF(r.X, dy, r.Width, 94);
            Kit.FillRR(g, det, 8, Theme.Panel);
            Kit.DrawRR(g, det, 8, Theme.Border, 1f);
            Gfx.Icon(g, "shield", det.X + 26, det.Y + 32, 22, Theme.MetroTeal);
            Kit.Text(g, hasClaude || hasCodex ? "本机真实凭据目录已就绪（只读检测）" : "本机尚未检测到登录目录", new RectangleF(det.X + 46, det.Y + 10, det.Width - 70, 26), Theme.F(10f, FontStyle.Bold), Theme.Ink);
            Kit.Text(g, (hasClaude ? "✓ ~/.claude 存在（Claude 已配置）  " : "○ 未检测到 ~/.claude  ") + (hasCodex ? "✓ ~/.codex 存在（Codex 已配置）" : "○ 未检测到 ~/.codex") + "。如需登录请点下方「打开登录终端」。", new RectangleF(det.X + 46, det.Y + 38, det.Width - 70, 24), Theme.F(8f), Theme.Sub);
            Kit.Text(g, "默认模型参数：Claude 用别名 sonnet / opus / haiku；Codex 默认读取 ~/.codex/config.toml（当前：" + CodexDefaultModelLabel() + "）。", new RectangleF(det.X + 46, det.Y + 62, det.Width - 70, 22), Theme.F(7.6f), Theme.Accent, StringAlignment.Near, StringAlignment.Center, false, true);

            float by = r.Bottom - 52;
            RectangleF loginB = new RectangleF(r.X, by, 170, 38);
            Gfx.Button(g, loginB, "打开 CLI 登录终端", Theme.F(8.4f), "normal", Hov(loginB), false);
            RegHit(loginB, "gs-login-term", () =>
            {
                System.Diagnostics.Process.Start("cmd.exe", "/k echo 提示：Claude 执行 claude auth login 或 claude 后输入 /login ；Codex 执行 codex login 。完成后关闭窗口即可。 & cmd.exe");
                Toast("已打开系统命令行窗口供你完成官方登录。");
            });
            RectangleF backB = new RectangleF(loginB.Right + 10, by, 100, 38);
            Gfx.Button(g, backB, "← 上一步", Theme.F(9f), "normal", Hov(backB), false);
            RegHit(backB, "gs-back-2", () => { eng.State.GetStartedStep = 0; eng.Save(); });
            RectangleF nextB = new RectangleF(r.Right - 110, by, 110, 38);
            Gfx.Button(g, nextB, "下一步 →", Theme.F(9.5f, FontStyle.Bold), "primary", Hov(nextB), false);
            RegHit(nextB, "gs-next-2", () => { eng.State.GetStartedStep = 2; eng.Save(); });
        }

        private void DrawCreditChoiceCard(Graphics g, RectangleF r, string title, string sub, string desc, bool sel, Action click, Color color)
        {
            Kit.FillRR(g, r, 10, Theme.Panel);
            Kit.DrawRR(g, r, 10, sel ? Theme.Accent : Theme.Border, sel ? 2f : 1f);
            if (sel) Kit.FillRR(g, new RectangleF(r.X + 2, r.Y + 2, r.Width - 4, 6), 3, Theme.Accent);
            Gfx.FillEllipse(g, r.Right - 44, r.Y + 20, 24, 24, sel ? Theme.Accent : Color.FromArgb(210, 216, 226));
            if (sel) Gfx.Icon(g, "check", r.Right - 32, r.Y + 32, 13, Color.White);
            Kit.Text(g, title, new RectangleF(r.X + 20, r.Y + 20, r.Width - 80, 32), Theme.F(13f, FontStyle.Bold), Theme.Ink);
            Gfx.Pill(g, r.X + 20, r.Y + 60, sub, Color.FromArgb(230, 242, 255), Theme.Accent, Color.Empty, Theme.F(8f, FontStyle.Bold));
            Kit.Text(g, desc, new RectangleF(r.X + 20, r.Y + 100, r.Width - 40, 88), Theme.F(9f), Theme.Sub, StringAlignment.Near, StringAlignment.Near, true);
            RegHit(r, "cred-card-" + title, click, sel ? "当前已选择" : "点击设为默认额度来源");
        }

        private void DrawGetStartedStep3(Graphics g, RectangleF r)
        {
            Kit.Text(g, "选择你的场景与起步方式", new RectangleF(r.X, r.Y, r.Width, 38), Theme.F(20f, FontStyle.Bold), Theme.Ink);
            Kit.Text(g, "你主要想用 BTX 做什么？（可多选，BTX Bot 会据此调整它的示例推荐）", new RectangleF(r.X, r.Y + 40, r.Width, 24), Theme.F(9f), Theme.Sub);

            // Scenario chips row
            string[] tags = { "编写代码", "方案与文档", "设计", "运营与内容", "数据分析", "其他" };
            Color[] tc = { Theme.MetroCobalt, Color.FromArgb(196, 112, 62), Theme.MetroCoral, Theme.MetroAmber, Theme.MetroTeal, Theme.MetroPurple };
            float tx = r.X, ty = r.Y + 72;
            for (int i = 0; i < tags.Length; i++)
            {
                bool on = eng.State.ScenarioTags.Contains(tags[i]);
                float w = Gfx.Measure(g, tags[i], Theme.F(9f, FontStyle.Bold)).Width + 48;
                RectangleF tr = new RectangleF(tx, ty, w, 32);
                Kit.FillRR(g, tr, 16, on ? Color.FromArgb(Theme.Dark ? 50 : 226, Theme.Dark ? 76 : 240, Theme.Dark ? 126 : 255) : Theme.Panel);
                Kit.DrawRR(g, tr, 16, on ? Theme.Accent : tc[i], 1.2f);
                Gfx.FillEllipse(g, tr.X + 10, tr.Y + 9, 14, 14, tc[i]);
                if (on) Gfx.Icon(g, "check", tr.X + 17, tr.Y + 16, 9, Color.White);
                Kit.Text(g, tags[i], new RectangleF(tr.X + 28, tr.Y, w - 34, 32), Theme.F(9f, FontStyle.Bold), on ? Theme.Accent : Theme.Ink);
                string tag = tags[i];
                RegHit(tr, "gs-tag-" + tag, () => { if (eng.State.ScenarioTags.Contains(tag)) eng.State.ScenarioTags.Remove(tag); else eng.State.ScenarioTags.Add(tag); eng.Save(); });
                tx += w + 10;
            }

            // Two big preview cards (exact layout of Mira's Step 3 screenshot)
            float cy = ty + 52, cw = (r.Width - 20) / 2f, chH = r.Height - (cy - r.Y) - 16;
            if (chH < 260) chH = 260;
            RectangleF c1 = new RectangleF(r.X, cy, cw, chH);
            RectangleF c2 = new RectangleF(c1.Right + 20, cy, cw, chH);

            // Card 1: Hand to BTX Bot
            DrawScenarioCardShell(g, c1, Theme.MetroCobalt);
            // Mini illustration of bot parallel run inside card
            RectangleF ill = new RectangleF(c1.X + 16, c1.Y + 16, c1.Width - 32, Math.Min(170, chH - 150));
            Kit.FillRR(g, ill, 8, Color.FromArgb(245, 247, 252));
            Kit.DrawRR(g, ill, 8, Theme.Border, 1f);
            RectangleF promptBar = new RectangleF(ill.X + 12, ill.Y + 12, ill.Width - 24, 28);
            Kit.FillGrad(g, promptBar, 6, Color.FromArgb(64, 132, 240), Color.FromArgb(34, 94, 210));
            Kit.Text(g, "重构认证会话，补单测并生成变更日志…", new RectangleF(promptBar.X + 10, promptBar.Y, promptBar.Width - 20, promptBar.Height), Theme.F(8.2f, FontStyle.Bold), Color.White);

            Gfx.Mascot(g, new RectangleF(ill.X + 14, ill.Y + 48, 24, 23), "running");
            Kit.Text(g, "BTX Bot  拆成 3 路并行任务", new RectangleF(ill.X + 44, ill.Y + 46, ill.Width - 60, 26), Theme.F(8.4f, FontStyle.Bold), Theme.Ink);
            string[] rows = { "Claude Code   核心修改与重构", "Codex   边界测试与审查", "DSH   变更总结与归档" };
            for (int i = 0; i < 3; i++)
            {
                float ry = ill.Y + 80 + i * 26;
                if (ry + 22 > ill.Bottom - 6) break;
                Gfx.FillEllipse(g, ill.X + 22, ry + 6, 8, 8, i == 1 ? Theme.MetroTeal : Color.FromArgb(196, 112, 62));
                Kit.Text(g, rows[i], new RectangleF(ill.X + 36, ry, ill.Width - 110, 22), Theme.F(7.8f), Theme.Ink);
                if (i != 1) Gfx.Pill(g, ill.Right - 58, ry + 2, "Done", Color.FromArgb(228, 246, 234), Color.FromArgb(32, 138, 70), Color.Empty, Theme.F(7f, FontStyle.Bold));
                else Gfx.Progress(g, new RectangleF(ill.Right - 92, ry + 9, 64, 5), 0.68f, Theme.MetroTeal);
            }
            float t1y = ill.Bottom + 10;
            Kit.Text(g, "交给 BTX Bot  ▶ 12s 演示", new RectangleF(c1.X + 18, t1y, c1.Width - 36, 26), Theme.F(10.5f, FontStyle.Bold), Theme.Ink);
            Kit.Text(g, "只描述目标，BTX Bot 拆分任务并在完成后带回结果。", new RectangleF(c1.X + 18, t1y + 28, c1.Width - 36, 40), Theme.F(8.4f), Theme.Sub, StringAlignment.Near, StringAlignment.Near, true);
            float infoH1 = c1.Bottom - 64 - (t1y + 72);
            if (infoH1 >= 80)
            {
                RectangleF ib1 = new RectangleF(c1.X + 18, t1y + 72, c1.Width - 36, Math.Min(infoH1, 108));
                Kit.FillRR(g, ib1, 8, Color.FromArgb(247, 250, 255));
                Kit.DrawRR(g, ib1, 8, Theme.Border, 1f);
                string[] bl1 = { "BTX Bot 自动拆解目标并分派助手", "每路助手在独立会话并行执行", "完成后结果与产物自动回流到这里" };
                for (int bi = 0; bi < 3; bi++)
                {
                    Kit.Text(g, "✓", new RectangleF(ib1.X + 14, ib1.Y + 10 + bi * 28, 20, 22), Theme.F(8.5f, FontStyle.Bold), Theme.MetroCobalt, StringAlignment.Center);
                    Kit.Text(g, bl1[bi], new RectangleF(ib1.X + 36, ib1.Y + 10 + bi * 28, ib1.Width - 48, 22), Theme.F(8.3f), Theme.Ink);
                }
            }
            RectangleF b1 = new RectangleF(c1.X + 18, c1.Bottom - 50, c1.Width - 36, 36);
            Gfx.Button(g, b1, "从消息开始   Start in Messages  →", Theme.F(8.8f, FontStyle.Bold), "primary", Hov(b1), false);
            RegHit(b1, "gs-start-messages", () =>
            {
                eng.State.GetStartedStep = 3; eng.State.GetStartedDismissed = true; eng.Save();
                if (!eng.GetCurrentSpace().HasChat) { Navigate("sessions"); Toast("当前空间无聊天（Messages），已为你进入 Sessions 模式。"); }
                else { selectedChannelId = CurrentBotChannel().Id; Navigate("chats"); Toast("已进入消息模式：直接告诉 BTX Bot 你要什么"); }
            });

            // Card 2: Drive sessions yourself
            DrawScenarioCardShell(g, c2, Theme.MetroTeal);
            RectangleF ill2 = new RectangleF(c2.X + 16, c2.Y + 16, c2.Width - 32, Math.Min(170, chH - 150));
            Kit.FillRR(g, ill2, 8, Theme.TermBg);
            // mini split panes inside terminal preview
            Kit.Line(g, ill2.X + ill2.Width / 2, ill2.Y + 8, ill2.X + ill2.Width / 2, ill2.Bottom - 8, Color.FromArgb(70, 84, 106), 1.5f);
            Kit.Text(g, "Claude", new RectangleF(ill2.X + 12, ill2.Y + 8, 90, 20), Theme.F(8f, FontStyle.Bold), Color.FromArgb(242, 162, 110));
            Kit.Text(g, "const tok = read…\n- return legacyVer…\n+ return await ve…\n\n  +48   -12", new RectangleF(ill2.X + 12, ill2.Y + 32, ill2.Width / 2 - 20, 110), Theme.Mono(8f), Color.FromArgb(206, 224, 242), StringAlignment.Near, StringAlignment.Near, false, false);
            Kit.Text(g, "Codex", new RectangleF(ill2.X + ill2.Width / 2 + 12, ill2.Y + 8, 90, 20), Theme.F(8f, FontStyle.Bold), Color.FromArgb(112, 224, 178));
            Kit.Text(g, "代码审查\n 0 blockers\n\n✓ 18 passed\n✓ 0 blockers\n  1.24s · 0 err", new RectangleF(ill2.X + ill2.Width / 2 + 12, ill2.Y + 30, ill2.Width / 2 - 20, Math.Max(80, ill2.Height - 38)), Theme.F(7.8f), Color.FromArgb(160, 236, 196), StringAlignment.Near, StringAlignment.Near, false, false);

            float t2y = ill2.Bottom + 10;
            Kit.Text(g, "自己掌控会话  ▶ 10s 演示", new RectangleF(c2.X + 18, t2y, c2.Width - 36, 26), Theme.F(10.5f, FontStyle.Bold), Theme.Ink);
            Kit.Text(g, "多个 Agent 并排运行在同一工作区，由你亲自驾驶。", new RectangleF(c2.X + 18, t2y + 28, c2.Width - 36, 40), Theme.F(8.4f), Theme.Sub, StringAlignment.Near, StringAlignment.Near, true);
            float infoH2 = c2.Bottom - 64 - (t2y + 72);
            if (infoH2 >= 80)
            {
                RectangleF ib2 = new RectangleF(c2.X + 18, t2y + 72, c2.Width - 36, Math.Min(infoH2, 108));
                Kit.FillRR(g, ib2, 8, Color.FromArgb(245, 251, 250));
                Kit.DrawRR(g, ib2, 8, Theme.Border, 1f);
                string[] bl2 = { "自选 Agent、模型、推理强度与额度", "支持 1×1 / 1×2 / 2×1 / 2×2 窗格并排", "中途可随时插话排队或 /compact 压缩" };
                for (int bi = 0; bi < 3; bi++)
                {
                    Kit.Text(g, "✓", new RectangleF(ib2.X + 14, ib2.Y + 10 + bi * 28, 20, 22), Theme.F(8.5f, FontStyle.Bold), Theme.MetroTeal, StringAlignment.Center);
                    Kit.Text(g, bl2[bi], new RectangleF(ib2.X + 36, ib2.Y + 10 + bi * 28, ib2.Width - 48, 22), Theme.F(8.3f), Theme.Ink);
                }
            }
            RectangleF b2 = new RectangleF(c2.X + 18, c2.Bottom - 50, c2.Width - 36, 36);
            Gfx.Button(g, b2, "从会话开始   Start in Sessions  →", Theme.F(8.8f, FontStyle.Bold), "normal", Hov(b2), false);
            RegHit(b2, "gs-start-sessions", () =>
            {
                eng.State.GetStartedStep = 3; eng.State.GetStartedDismissed = true; eng.Save();
                CurGroup.Layout = "splitH";
                Navigate("sessions");
                Toast("已进入多窗格会话模式：中间驾驶 Agent，右侧 BTX Bot 随时待命");
            });

            if (eng.State.GetStartedStep >= 3 || true)
            {
                RectangleF backB = new RectangleF(r.X, r.Bottom - 0, 1, 1); // no-op placeholder
            }
        }

        private void DrawScenarioCardShell(Graphics g, RectangleF r, Color accent)
        {
            Kit.FillRR(g, r, 10, Theme.Panel);
            Kit.DrawRR(g, r, 10, Theme.Border, 1f);
        }
    }
}
