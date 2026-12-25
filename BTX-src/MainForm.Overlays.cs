using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace BTX
{
    public partial class MainForm
    {
        private int overlayHitStart = 0;
        private string initializedModalTag = "";

        private RectangleF overlayStartRect, overlayPaletteRect, overlayTurnRect, overlayNotifRect, overlayCalRect;
        private RectangleF overlayCharmsBarRect, overlayCharmsFlyRect, modalOuterRect;
        private float charmsSearchBoxY = 150;
        private float paletteInputY = 80;

        // ============================================================
        //  Master overlay paint
        // ============================================================
        private void DrawOverlaysImpl(Graphics g)
        {
            overlayHitStart = hitRegions.Count;
            if (modal == "") initializedModalTag = "";

            // Aero Peek thumbnails when hovering task buttons (only when no overlay blocking)
            if (!UiOverlayActive() && menuItems == null && taskButtonRects.Count == taskButtonSessionIds.Count)
            {
                for (int i = 0; i < taskButtonRects.Count; i++)
                {
                    if (taskButtonRects[i].Contains(mousePos))
                    {
                        Session s = eng.GetSession(taskButtonSessionIds[i]);
                        if (s != null) DrawAeroPeek(g, s, new PointF(taskButtonRects[i].X + taskButtonRects[i].Width / 2f, taskButtonRects[i].Y));
                        break;
                    }
                }
            }

            // Win8 Metro Start Screen (full screen takeover)
            if (showMetro) DrawMetroStartScreen(g);

            if (!showMetro)
            {
                if (showCalendar) DrawCalendarFlyout(g);
                if (showNotifications) DrawNotificationsFlyout(g);
                if (showTurnIsland) DrawTurnIslandDrop(g);
                if (showStart) DrawWin7StartMenu(g);
                if (charmsMode != "") DrawCharms(g);
                if (showPalette) DrawCommandPalette(g);
            }

            // Modal dialog on top
            if (modal != "") DrawModalDialog(g);

            // Popup dropdown menu always on very top
            if (menuItems != null) DrawPopupMenu(g);
        }

        // ---------------- Aero Peek thumbnail ----------------
        private void DrawAeroPeek(Graphics g, Session s, PointF anchorBottom)
        {
            float w = 268, h = 184;
            float x = Math.Max(8, Math.Min(Width - w - 8, anchorBottom.X - w / 2));
            RectangleF r = new RectangleF(x, anchorBottom.Y - h - 8, w, h);
            Gfx.Shadow(g, r, 8);
            Kit.FillGrad(g, r, 7, Color.FromArgb(246, 250, 255), Color.FromArgb(210, 230, 248));
            Kit.DrawRR(g, r, 7, Color.FromArgb(120, 165, 210), 1.2f);
            Kit.FillGrad(g, new RectangleF(r.X, r.Y, r.Width, 28), 7, Color.FromArgb(210, 232, 252), Color.FromArgb(170, 206, 240));
            Gfx.Icon(g, "spark", r.X + 14, r.Y + 14, 12, Theme.Accent);
            Kit.Text(g, s.Title.Length > 20 ? s.Title.Substring(0, 19) + "…" : s.Title, new RectangleF(r.X + 24, r.Y, r.Width - 30, 28), Theme.F(8.3f, FontStyle.Bold), Theme.Ink);

            RectangleF screen = new RectangleF(r.X + 12, r.Y + 34, r.Width - 24, 110);
            Kit.FillRR(g, screen, 4, Theme.Dark ? Color.FromArgb(34, 40, 52) : Color.FromArgb(250, 252, 255));
            Kit.DrawRR(g, screen, 4, Theme.BorderSoft, 1f);
            Gfx.Mascot(g, new RectangleF(screen.X + 10, screen.Y + 10, 26, 25), s.State == "Running" ? "running" : "idle");
            Kit.Text(g, s.Agent + " · " + ShortModel(s.Model), new RectangleF(screen.X + 44, screen.Y + 10, screen.Width - 54, 22), Theme.F(8f, FontStyle.Bold), Theme.Ink);
            Kit.StatePill(g, screen.X + screen.Width - 86, screen.Y + 12, s.State, true);
            Kit.Text(g, s.CurrentActivity, new RectangleF(screen.X + 12, screen.Y + 44, screen.Width - 24, 38), Theme.F(7.8f), Theme.Sub, StringAlignment.Near, StringAlignment.Near, true);
            Gfx.Progress(g, new RectangleF(screen.X + 12, screen.Bottom - 16, screen.Width - 24, 6), s.ContextPercent / 100f, Theme.Accent);
            Kit.Text(g, "点击任务栏按钮切换到此会话", new RectangleF(r.X + 14, r.Bottom - 28, r.Width - 28, 22), Theme.F(7.6f), Theme.Sub);
        }

        // ---------------- Popup menu (Win7 Aero menu on Mira items) ----------------
        private void DrawPopupMenu(Graphics g)
        {
            if (menuItems == null) return;
            RectangleF r = menuRect;
            Gfx.Shadow(g, r, 10);
            Kit.FillRR(g, r, 6, Theme.Panel);
            Kit.DrawRR(g, r, 6, Theme.Dark ? Color.FromArgb(100, 130, 180) : Color.FromArgb(118, 156, 200), 1f);
            Kit.DrawRR(g, new RectangleF(r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2), 5, Color.FromArgb(90, 255, 255, 255), 1f);

            float top = r.Y + 6;
            if (!string.IsNullOrEmpty(menuTitle))
            {
                RectangleF tr = new RectangleF(r.X + 1, r.Y + 1, r.Width - 2, 30);
                Kit.FillGrad(g, tr, 5, Theme.Dark ? Color.FromArgb(54, 66, 88) : Color.FromArgb(236, 246, 255), Theme.Dark ? Color.FromArgb(44, 54, 72) : Color.FromArgb(214, 233, 252));
                Gfx.Icon(g, "spark", tr.X + 16, tr.Y + 15, 13, Theme.Accent);
                Kit.Text(g, menuTitle, new RectangleF(tr.X + 28, tr.Y, tr.Width - 34, tr.Height), Theme.F(8.3f, FontStyle.Bold), Theme.Accent);
                Kit.Line(g, r.X + 6, tr.Bottom, r.Right - 6, tr.Bottom, Color.FromArgb(190, 208, 230), 1f);
                top = tr.Bottom + 5;
            }

            // Left gutter strip like classic Win7 menu icons column
            using (SolidBrush gb = new SolidBrush(Theme.Dark ? Color.FromArgb(36, 42, 54) : Color.FromArgb(243, 247, 252)))
                g.FillRectangle(gb, new RectangleF(r.X + 4, top, 28, Math.Max(0, r.Bottom - top - 5)));

            top = MenuTopY(r);
            float y = top - menuScroll;
            System.Drawing.Region oc = g.Clip;
            using (GraphicsPath cp = Gfx.RR(r, 6)) g.SetClip(cp);
            foreach (MenuOption opt in menuItems)
            {
                float h = opt.Separator ? 10 : 30;
                if (opt.Separator)
                {
                    if (y + h >= top - 4 && y <= r.Bottom - 4)
                        Kit.Line(g, r.X + 34, y + 4, r.Right - 10, y + 4, Theme.Dark ? Color.FromArgb(70, 80, 100) : Color.FromArgb(218, 224, 232), 1f);
                }
                else
                {
                    RectangleF ir = new RectangleF(r.X + 4, y, r.Width - 8, h);
                    bool hover = ir.Contains(mousePos) && y >= top - 4 && y + h <= r.Bottom - 2;
                    if (hover && !opt.Disabled) Kit.Win7Selection(g, ir, false);
                    else if (opt.Checked) Kit.Win7Selection(g, ir, true);

                    Color tc = opt.Disabled ? Theme.Dim : (opt.Danger ? Color.FromArgb(196, 42, 36) : Theme.Ink);
                    if (!string.IsNullOrEmpty(opt.Icon)) Gfx.Icon(g, opt.Icon, r.X + 18, y + h / 2f, 14, opt.Disabled ? Theme.Dim : (opt.Danger ? Color.FromArgb(196, 42, 36) : Theme.Accent));
                    if (opt.Checked) Gfx.Icon(g, "check", r.X + 18, y + h / 2f, 12, Theme.Accent);
                    Kit.Text(g, opt.Label, new RectangleF(r.X + 36, y, Math.Max(40, r.Width - (string.IsNullOrEmpty(opt.Hint) ? 50 : 158)), h), Theme.F(8.6f, opt.Danger ? FontStyle.Bold : FontStyle.Regular), tc, StringAlignment.Near, StringAlignment.Center, false, true);
                    if (!string.IsNullOrEmpty(opt.Hint))
                        Kit.Text(g, opt.Hint, new RectangleF(r.Right - 122, y, 112, h), Theme.F(8f), opt.Disabled ? Theme.Dim : Theme.Sub, StringAlignment.Far, StringAlignment.Center, false, true);
                }
                y += h;
            }
            g.Clip = oc;

            // Menu inner scroll support via mouse wheel when hovered
            float totalH = menuItems.Sum(i => i.Separator ? 10 : 30) + 6;
            float avail = r.Bottom - top - 4;
            if (totalH > avail)
            {
                menuScroll = Math.Max(0, Math.Min(menuScroll, totalH - avail));
                Gfx.ScrollBar(g, new RectangleF(r.Right - 7, top + 2, 6, avail - 4), totalH > avail ? menuScroll / (totalH - avail) : 0, avail / totalH);
            }
        }

        // ---------------- Win7 Start Menu ----------------
        private void DrawWin7StartMenu(Graphics g)
        {
            float w = 434, h = 492;
            float x = 4, y = Height - 44 - h + 4;
            if (y < 40) { y = 40; h = Math.Max(380, Height - 90); }
            overlayStartRect = new RectangleF(x, y, w, h);
            RectangleF r = overlayStartRect;

            // Outer Aero glass frame
            Gfx.Shadow(g, r, 12);
            Kit.FillGrad(g, r, 8, Color.FromArgb(118, 182, 238), Color.FromArgb(38, 112, 194));
            Kit.DrawRR(g, r, 8, Color.FromArgb(18, 62, 122), 1.5f);
            Kit.DrawRR(g, new RectangleF(r.X + 2, r.Y + 2, r.Width - 4, r.Height - 4), 6, Color.FromArgb(180, 226, 255), 1f);

            // Right glass pane (iconic Win7 blue glass column)
            RectangleF rightPane = new RectangleF(r.X + w - 172, r.Y + 8, 164, r.Height - 86);
            using (SolidBrush rb = new SolidBrush(Color.FromArgb(70, 18, 68, 140))) g.FillRectangle(rb, rightPane);
            Kit.FillGrad(g, new RectangleF(rightPane.X, rightPane.Y, rightPane.Width, rightPane.Height / 2), 0, Color.FromArgb(64, 255, 255, 255), Color.FromArgb(14, 255, 255, 255));
            Kit.Line(g, rightPane.X, r.Y + 8, rightPane.X, rightPane.Bottom, Color.FromArgb(90, 20, 70, 130), 1f);

            // Left white programs pane
            RectangleF leftPane = new RectangleF(r.X + 8, r.Y + 8, rightPane.X - r.X - 12, r.Height - 86);
            Kit.FillRR(g, leftPane, 4, Color.FromArgb(253, 253, 255));
            Kit.DrawRR(g, leftPane, 4, Color.FromArgb(112, 156, 204), 1f);

            // User avatar overlapping glass seam
            RectangleF av = new RectangleF(rightPane.X - 8, r.Y + 14, 52, 52);
            Gfx.Shadow(g, av, 4);
            Kit.FillGrad(g, av, 6, Color.FromArgb(255, 216, 110), Color.FromArgb(232, 148, 38));
            Kit.DrawRR(g, av, 6, Color.FromArgb(255, 244, 210), 2f);
            Gfx.Mascot(g, new RectangleF(av.X + 9, av.Y + 9, 34, 33), RunningCount > 0 ? "running" : "idle");
            Kit.Text(g, "本地用户", new RectangleF(av.X + 58, av.Y + 4, 104, 24), Theme.F(9.5f, FontStyle.Bold), Color.White);
            Kit.Text(g, eng.CurrentSpace.Name.Length > 8 ? eng.CurrentSpace.Name.Substring(0, 7) + "…" : eng.CurrentSpace.Name, new RectangleF(av.X + 58, av.Y + 26, 106, 20), Theme.F(7.6f), Color.FromArgb(214, 236, 255));

            // Right pane links (Win7 classic list)
            MenuOption[] rlinks =
            {
                new MenuOption { Label = "文档 (资料库)", Icon = "library", Action = () => Navigate("library") },
                new MenuOption { Label = "工作区", Icon = "folder", Action = () => Navigate("workspaces") },
                new MenuOption { Label = "并行会话", Icon = "sessions", Action = () => Navigate("sessions") },
                new MenuOption { Label = "助手与成员", Icon = "members", Action = () => Navigate("members") },
                new MenuOption { Label = "控制面板", Icon = "gear", Action = () => { showStart = false; modal = "settings"; } },
                new MenuOption { Label = "外观与皮肤", Icon = "palette", Action = () => { showStart = false; OpenAppearanceMenu(new RectangleF(70, Height - 330, 230, 120)); } },
                new MenuOption { Label = "帮助与支持", Icon = "bot", Action = () => { showStart = false; modal = "shortcutHelp"; } }
            };
            float ry = av.Bottom + 24;
            foreach (var l in rlinks)
            {
                RectangleF lr = new RectangleF(rightPane.X + 8, ry, rightPane.Width - 16, 30);
                bool hv = lr.Contains(mousePos);
                if (hv)
                {
                    Kit.FillRR(g, lr, 4, Color.FromArgb(110, 196, 232, 255));
                    Kit.DrawRR(g, lr, 4, Color.FromArgb(160, 210, 245, 255), 1f);
                }
                Gfx.Icon(g, l.Icon, lr.X + 14, lr.Y + 15, 14, Color.White);
                Kit.Text(g, l.Label, new RectangleF(lr.X + 28, lr.Y, lr.Width - 32, lr.Height), Theme.F(8.5f, FontStyle.Bold), Color.White);
                RegHit(lr, "start-rl-" + l.Label, l.Action, l.Label);
                ry += 35;
            }

            // Shutdown button (bottom of right pane, red glossy)
            RectangleF shutB = new RectangleF(rightPane.X + 8, leftPane.Bottom - 38, rightPane.Width - 16, 30);
            Kit.FillGrad(g, shutB, 5, Color.FromArgb(238, 132, 112), Color.FromArgb(192, 58, 44));
            Kit.DrawRR(g, shutB, 5, Color.FromArgb(120, 28, 20), 1f);
            Kit.FillRR(g, new RectangleF(shutB.X + 3, shutB.Y + 2, shutB.Width - 6, 10), 3, Color.FromArgb(80, 255, 255, 255));
            Kit.Text(g, "退出 BTX", shutB, Theme.F(8.5f, FontStyle.Bold), Color.White, StringAlignment.Center);
            RegHit(shutB, "start-shutdown", () => { isClosing = true; Close(); }, "退出 BTX 桌面软件");

            // Left list items (with search filtering from modalBoxes[0])
            string q = modalBoxes[0].Text.Trim().ToLowerInvariant();
            var items = new List<Tuple<string, string, string, Action>>
            {
                Tuple.Create("BTX Bot · 消息派单", "把目标交给 BTX Bot 拆解并行助手", "bot", (Action)(() => { selectedChannelId = "c0"; Navigate("chats"); })),
                Tuple.Create("并行会话 Sessions", "多窗格并行驾驶 Claude / Codex / DSH", "sessions", (Action)(() => Navigate("sessions"))),
                Tuple.Create("新建并行会话…", "Ctrl+Shift+N · 选 Agent / 模型 / 推理强度", "plus", (Action)(() => OpenNewSessionModal())),
                Tuple.Create("工作项 Work items", "按目标与待确认聚合的工作看板", "items", (Action)(() => Navigate("items"))),
                Tuple.Create("资料库 Library", "Agent 交付文档与空间文件", "library", (Action)(() => Navigate("library"))),
                Tuple.Create("Metro 动态磁贴开始屏", "Win8 磁贴桌面 (F12)", "start", (Action)(() => { showStart = false; showMetro = true; })),
                Tuple.Create("命令面板 ⌘K", "Ctrl+K 全文查找会话与命令", "search", (Action)(() => { CloseTransient(); showPalette = true; focusPaletteOnShow = true; modalBoxes[0].Clear(); })),
                Tuple.Create("本机 CMD 终端窗格", "在舞台中打开真实 cmd.exe", "terminal", (Action)(() => { showStart = false; OpenTerminalInFocusedSlot(); })),
                Tuple.Create("逻辑与快捷键指南", "Mira 工作流 × Win7/8 交互对照 (F1)", "file", (Action)(() => { showStart = false; modal = "shortcutHelp"; }))
            };
            List<Tuple<string, string, string, Action>> shownList = string.IsNullOrEmpty(q) ? items.Take(8).ToList() : items.Where(i => i.Item1.ToLowerInvariant().Contains(q) || i.Item2.ToLowerInvariant().Contains(q)).ToList();
            if (!string.IsNullOrEmpty(q) && shownList.Count == 0)
            {
                // Also offer searching sessions and library
                foreach (Session s in eng.State.Sessions.Where(s => s.Title.ToLowerInvariant().Contains(q)).Take(5))
                    shownList.Add(Tuple.Create("会话：" + s.Title, "打开会话 · " + s.Agent, "chat", (Action)(() => { string sid = s.Id; CloseTransient(); SelectSessionInStage(sid); })));
                foreach (LibraryItem l in eng.State.Library.Where(l => l.Title.ToLowerInvariant().Contains(q)).Take(3))
                    shownList.Add(Tuple.Create("文档：" + l.Title, "在右侧文档栏打开", "file", (Action)(() => { CloseTransient(); OpenDocumentInPanel(l); })));
            }

            Kit.Text(g, string.IsNullOrEmpty(q) ? "常用程序与 BTX 核心功能" : "搜索结果（" + shownList.Count + "）", new RectangleF(leftPane.X + 12, leftPane.Y + 6, leftPane.Width - 24, 24), Theme.F(8f, FontStyle.Bold), Theme.Sub);
            float iy = leftPane.Y + 32;
            if (shownList.Count == 0)
                Kit.Text(g, "未找到匹配项，试试“会话”“皮肤”“终端”或“助手”", new RectangleF(leftPane.X + 12, iy + 10, leftPane.Width - 24, 40), Theme.F(8.5f), Theme.Dim);
            int maxStartItems = Math.Max(3, (int)((leftPane.Height - 84) / 43f));
            foreach (var it in shownList.Take(maxStartItems))
            {
                RectangleF ir = new RectangleF(leftPane.X + 4, iy, leftPane.Width - 8, 41);
                bool hv = ir.Contains(mousePos);
                if (hv) Kit.Win7Selection(g, ir, false);
                Kit.FillRR(g, new RectangleF(ir.X + 8, ir.Y + 5, 30, 30), 6, hv ? Theme.Accent : Color.FromArgb(218, 234, 252));
                Gfx.Icon(g, it.Item3, ir.X + 23, ir.Y + 20, 17, hv ? Color.White : Theme.Accent);
                Kit.Text(g, it.Item1, new RectangleF(ir.X + 46, ir.Y + 2, ir.Width - 50, 22), Theme.F(8.8f, FontStyle.Bold), Theme.Ink);
                Kit.Text(g, it.Item2, new RectangleF(ir.X + 46, ir.Y + 21, ir.Width - 50, 19), Theme.F(7.5f), Theme.Sub);
                RegHit(ir, "start-li-" + it.Item1, it.Item4, it.Item1);
                iy += 43;
            }

            // Instant search box at bottom-left (Win7 signature)
            RectangleF searchFrame = new RectangleF(leftPane.X + 8, leftPane.Bottom - 40, leftPane.Width - 16, 32);
            Kit.FillRR(g, searchFrame, 3, Color.White);
            Kit.DrawRR(g, searchFrame, 3, modalBoxes[0].Focused ? Theme.Accent : Color.FromArgb(156, 186, 218), 1.2f);
            modalBoxShow[0] = true;
            modalBoxRects[0] = new RectangleF(searchFrame.X + 30, searchFrame.Y + 7, searchFrame.Width - 36, 19);
            modalBoxCues[0] = "搜索程序和文件";
            Gfx.Icon(g, "search", searchFrame.X + 15, searchFrame.Y + 16, 14, Theme.Accent);
        }

        // ---------------- Command Palette (Ctrl+K / ⌘K) ----------------
        private void DrawCommandPalette(Graphics g)
        {
            float w = 640, h = 498;
            RectangleF r = new RectangleF((Width - w) / 2f, Math.Max(84, (Height - h) * 0.32f), w, h);
            overlayPaletteRect = r;
            // Backdrop tint only below titlebar
            using (SolidBrush b = new SolidBrush(Color.FromArgb(62, 20, 40, 70))) g.FillRectangle(b, new RectangleF(0, 72, Width, Height - 116));
            Gfx.Shadow(g, r, 16);
            Kit.FillRR(g, r, 10, Theme.Panel);
            Kit.DrawRR(g, r, 10, Theme.Accent, 1.6f);

            // Input header band
            RectangleF inpBand = new RectangleF(r.X + 1, r.Y + 1, r.Width - 2, 54);
            Kit.FillGrad(g, inpBand, 9, Theme.Dark ? Color.FromArgb(42, 58, 88) : Color.FromArgb(232, 242, 255), Theme.Dark ? Color.FromArgb(34, 46, 70) : Color.FromArgb(218, 234, 254));
            Gfx.Icon(g, "search", r.X + 26, r.Y + 28, 20, Theme.Accent);
            DrawInputFrame(g, new RectangleF(r.X + 46, r.Y + 11, r.Width - 118, 33), modalBoxes[0].Focused);
            modalBoxShow[0] = true;
            modalBoxRects[0] = new RectangleF(r.X + 58, r.Y + 18, r.Width - 142, 20);
            modalBoxCues[0] = "输入会话名称、Agent、页面或命令…（↑↓ 选择，Enter 执行）";
            Gfx.Pill(g, r.Right - 62, r.Y + 17, "Esc", Theme.Panel, Theme.Sub, Theme.Border, Theme.Mono(8f, FontStyle.Bold));

            List<PaletteEntry> all = GetFilteredPaletteImpl();
            string q = modalBoxes[0].Text.Trim();
            if (q.Length == 0)
            {
                Kit.Text(g, "  按状态排序：等你处理 → 运行中 → 最近活跃（BTX Command Palette）", new RectangleF(r.X + 12, r.Y + 58, r.Width - 24, 22), Theme.F(7.6f), Theme.Sub);
            }
            paletteIndex = Math.Max(0, Math.Min(paletteIndex, Math.Max(0, all.Count - 1)));

            float y = r.Y + 84;
            RectangleF listR = new RectangleF(r.X + 8, y, r.Width - 16, r.Bottom - y - 10);
            for (int i = 0; i < Math.Min(10, all.Count); i++)
            {
                PaletteEntry e = all[i];
                RectangleF ir = new RectangleF(listR.X, y + i * 38, listR.Width, 36);
                bool sel = i == paletteIndex;
                if (sel) Kit.Win7Selection(g, ir, false); else if (ir.Contains(mousePos)) Kit.Win7Selection(g, ir, true);

                Kit.FillRR(g, new RectangleF(ir.X + 8, ir.Y + 6, 24, 24), 5, e.Tag == "等你处理" ? Color.FromArgb(255, 232, 190) : (e.Tag == "运行中" ? Color.FromArgb(222, 238, 255) : Theme.PanelAlt));
                Gfx.Icon(g, e.Icon, ir.X + 20, ir.Y + 18, 13, e.Tag == "等你处理" ? Color.FromArgb(196, 112, 0) : Theme.Accent);
                string t = e.Title.Length > 38 ? e.Title.Substring(0, 37) + "…" : e.Title;
                Kit.Text(g, t, new RectangleF(ir.X + 40, ir.Y - 1, ir.Width - 140, 22), Theme.F(8.8f, sel ? FontStyle.Bold : FontStyle.Regular), Theme.Ink);
                string sub = e.Sub.Length > 40 ? e.Sub.Substring(0, 39) + "…" : e.Sub;
                Kit.Text(g, sub, new RectangleF(ir.X + 40, ir.Y + 18, ir.Width - 140, 17), Theme.F(7.4f), Theme.Sub);
                if (!string.IsNullOrEmpty(e.Tag))
                    Gfx.Pill(g, ir.Right - 86, ir.Y + 9, e.Tag, e.Tag == "等你处理" ? Color.FromArgb(255, 238, 206) : Color.FromArgb(226, 240, 255), e.Tag == "等你处理" ? Color.FromArgb(184, 104, 0) : Theme.Accent, Color.Empty, Theme.F(7.4f, FontStyle.Bold));
                int idx = i;
                RegHit(ir, "pal-item-" + i, () => { CloseTransient(); all[idx].Act?.Invoke(); }, "执行：" + e.Title);
            }
            if (all.Count == 0)
                Kit.Text(g, "没有找到匹配“" + q + "”的结果", new RectangleF(listR.X, listR.Y + 40, listR.Width, 40), Theme.F(10f), Theme.Dim, StringAlignment.Center);
        }

        private List<PaletteEntry> GetFilteredPaletteImpl()
        {
            string q = (modalBoxes[0] != null ? modalBoxes[0].Text : "").Trim().ToLowerInvariant();
            List<PaletteEntry> all = new List<PaletteEntry>();
            string[] pages = { "chats", "sessions", "items", "library", "workspaces", "members", "automations", "getstarted" };
            foreach (string p in pages)
            {
                string pg = p;
                string title = PageTitle(p);
                if (title.ToLowerInvariant().Contains(q) || pg.Contains(q))
                    all.Add(new PaletteEntry { Title = title, Sub = "页面导航 · " + pg, Icon = p == "sessions" ? "sessions" : (p == "chats" ? "chat" : "grid"), Act = () => { if (pg == "chats") TryOpenChatRespectingRules("palette"); else Navigate(pg); } });
            }

            all.Add(new PaletteEntry { Title = "新建会话…", Sub = "命令 · 在当前空间创建 Claude Code / Codex 会话", Icon = "plus", Act = () => OpenNewSessionModal() });
            all.Add(new PaletteEntry { Title = "切换界面：新版 New ↔ 经典 Classic", Sub = "外观与骨架切换 · 快捷键 Ctrl+Shift+I", Icon = "restore", Act = () => SwitchInterface(eng.State.InterfaceMode == "Classic" ? "New" : "Classic") });
            all.Add(new PaletteEntry { Title = "导入本机 CLI 历史会话…", Sub = "扫描 ~/.claude 与 ~/.codex 真实 JSONL 会话记录", Icon = "refresh", Act = OpenImportCliModal });
            all.Add(new PaletteEntry { Title = "Agents / Models / Plugins 与全局账号绑定", Sub = "Agent 级账号绑定（设一次全局生效）与模型参数说明", Icon = "bot", Act = () => { agentsHubTab = 0; modal = "agentsHub"; } });
            all.Add(new PaletteEntry { Title = "外观 Appearance（皮肤 / New / Classic）", Sub = "切换材质与界面骨架", Icon = "palette", Act = () => OpenAppearanceMenuNew(new RectangleF(200, 120, 180, 34)) });
            all.Add(new PaletteEntry { Title = "提交反馈 Feedback", Sub = "保存反馈到本机 ~/.btx/feedback 目录", Icon = "warn", Act = () => modal = "feedback" });

            foreach (SpaceInfo sp in eng.State.Spaces)
            {
                SpaceInfo capSp = sp;
                string t = "切换空间：" + sp.Name;
                if (t.ToLowerInvariant().Contains(q) || sp.Name.ToLowerInvariant().Contains(q))
                    all.Add(new PaletteEntry { Title = t, Sub = sp.Kind + " · " + (sp.IsCollab ? "协作空间" : "非协作") + (sp.HasChat ? " · 有聊天" : " · 无聊天"), Icon = "home", Act = () => SwitchSpaceHost(capSp) });
            }

            foreach (MemberInfo m in eng.State.MembersRoster)
            {
                string nm = m.Name;
                string t = "切换当前身份为：" + nm + "（" + m.Role + "）";
                if (t.ToLowerInvariant().Contains(q))
                    all.Add(new PaletteEntry { Title = t, Sub = "验证共享会话锁 / 权限回答人规则", Icon = "members", Act = () => { eng.SwitchMemberIdentity(nm); Toast("当前操作身份已切换为 " + nm + "（" + m.Role + "）"); } });
            }

            // Sessions of current space (plus turn text search like official Cmd+K)
            foreach (Session s in eng.VisibleSessions())
            {
                string title = s.Title;
                bool matchTitle = title.ToLowerInvariant().Contains(q) || s.WorkspaceName.ToLowerInvariant().Contains(q) || s.Agent.ToLowerInvariant().Contains(q);
                string matchedText = "";
                if (!matchTitle && q.Length >= 2 && s.Kind != "terminal")
                {
                    TurnItem hitTurn = s.Turns.LastOrDefault(t => t.Content != null && t.Content.ToLowerInvariant().Contains(q));
                    if (hitTurn != null) { matchTitle = true; matchedText = "正文命中：" + (hitTurn.Content.Length > 42 ? hitTurn.Content.Substring(0, 42) + "…" : hitTurn.Content).Replace("\n", " "); }
                }
                if (!matchTitle) continue;
                Session cap = s;
                all.Add(new PaletteEntry { Title = title, Sub = (matchedText != "" ? matchedText : s.Agent + " · " + ModelDisplayName(s.Model)) + " · " + s.WorkspaceName, Icon = s.Kind == "terminal" ? "terminal" : "bot", Tag = s.Kind == "terminal" ? "终端" : (s.State == "NeedsYou" ? "等你处理" : (s.LocalTurnActive ? "运行中" : "会话")), Act = () => { SpaceInfo osp = eng.State.Spaces.FirstOrDefault(x => x.Id == cap.SpaceId); if (osp != null && osp.Id != eng.State.CurrentSpaceId) SwitchSpaceHost(osp); SelectSessionInStage(cap.Id); } });
            }

            foreach (LibraryItem lib in eng.State.Library.Take(30))
            {
                if (!lib.Title.ToLowerInvariant().Contains(q)) continue;
                LibraryItem capL = lib;
                all.Add(new PaletteEntry { Title = "文档：" + lib.Title, Sub = "在舞台右侧共享文档列打开", Icon = "file", Act = () => OpenDocumentInPanel(capL) });
            }

            if (q.Length > 0)
            {
                string qCap = q;
                all.Insert(0, new PaletteEntry { Title = "问 BTX Bot：「" + (modalBoxes[0].Text.Trim().Length > 24 ? modalBoxes[0].Text.Trim().Substring(0, 24) + "…" : modalBoxes[0].Text.Trim()) + "」", Sub = "交给 BTX Bot 拆解派单执行", Icon = "spark", Act = () =>
                {
                    SpaceInfo sp = eng.GetCurrentSpace();
                    if (!sp.HasChat) { OpenNewSessionModal(); Toast("当前空间无聊天，已为你打开新建会话"); return; }
                    string txt = modalBoxes[0].Text.Trim();
                    CloseTransient();
                    Navigate("chats");
                    selectedChannelId = CurrentBotChannel().Id;
                    eng.SendChat(CurrentBotChannel(), txt);
                    chatScrollBottom = 99999f;
                } });
            }

            // Sort: non-palette-prompt items first if query matches, top 22
            return all.Take(22).ToList();
        }

        // ---------------- Turn Island dropdown (Mira signature) ----------------
        private void DrawTurnIslandDrop(Graphics g)
        {
            var targets = eng.State.Sessions.Where(s => !s.Archived && (s.State == "NeedsYou" || s.State == "Running")).OrderBy(s => s.State == "NeedsYou" ? 0 : 1).Take(6).ToList();
            float needBodyH = targets.Count == 0 ? 92f : targets.Sum(t => t.State == "NeedsYou" ? 104f : 70f);
            float w = 436;
            float x = Math.Max(70, Math.Min(Width - w - 60, turnIslandRect.X + turnIslandRect.Width / 2 - w / 2));
            float y = turnIslandRect.Bottom + 8;
            float autoH = Math.Min(Height - y - 90, Math.Max(148, needBodyH + 58));
            RectangleF r = new RectangleF(x, y, w, autoH);
            overlayTurnRect = r;
            Gfx.Shadow(g, r, 12);
            Kit.FillRR(g, r, 10, Theme.Panel);
            Kit.DrawRR(g, r, 10, Theme.Accent, 1.4f);

            Kit.FillGrad(g, new RectangleF(r.X + 1, r.Y + 1, r.Width - 2, 40), 9, Theme.Dark ? Color.FromArgb(42, 60, 92) : Color.FromArgb(232, 242, 255), Theme.Dark ? Color.FromArgb(32, 46, 70) : Color.FromArgb(214, 233, 253));
            Gfx.Mascot(g, new RectangleF(r.X + 12, r.Y + 8, 26, 25), NeedsYouCount > 0 ? "NeedsYou" : (RunningCount > 0 ? "running" : "idle"));
            Kit.Text(g, $"Turn Island · {NeedsYouCount} 待回答 · {RunningCount} 运行中", new RectangleF(r.X + 44, r.Y, r.Width - 100, 40), Theme.F(9.2f, FontStyle.Bold), Theme.Ink);
            RectangleF togB = new RectangleF(r.Right - 58, r.Y + 10, 46, 22);
            Gfx.Button(g, togB, "隐藏", Theme.F(7.5f), "normal", Hov(togB), false);
            RegHit(togB, "ti-hide", () => { eng.State.TurnIslandVisible = false; showTurnIsland = false; });

            float ry = r.Y + 48;
            if (targets.Count == 0)
                Kit.Text(g, "当前没有需要处理或正在运行的会话。\n你可以安心去喝杯咖啡 ☕", new RectangleF(r.X + 20, ry + 20, r.Width - 40, 80), Theme.F(9.5f), Theme.Sub, StringAlignment.Near, StringAlignment.Near, true);
            foreach (Session s in targets)
            {
                if (ry + 84 > r.Bottom - 8) break;
                RectangleF cr = new RectangleF(r.X + 10, ry, r.Width - 20, s.State == "NeedsYou" ? 96 : 62);
                Kit.FillRR(g, cr, 6, s.State == "NeedsYou" ? Color.FromArgb(255, 247, 230) : Theme.CardSoft);
                Kit.DrawRR(g, cr, 6, s.State == "NeedsYou" ? Color.FromArgb(224, 176, 92) : Theme.BorderSoft, 1f);
                Kit.StatePill(g, cr.X + 10, cr.Y + 8, s.State, true);
                string title = s.Title.Length > 22 ? s.Title.Substring(0, 21) + "…" : s.Title;
                Kit.Text(g, title, new RectangleF(cr.X + 88, cr.Y + 5, cr.Width - 200, 24), Theme.F(8.6f, FontStyle.Bold), Theme.Ink);
                RectangleF openB = new RectangleF(cr.Right - 78, cr.Y + 7, 68, 22);
                Gfx.Button(g, openB, "接管 →", Theme.F(7.8f, FontStyle.Bold), "normal", Hov(openB), false);
                string sid = s.Id;
                RegHit(openB, "ti-open-" + sid + "-" + (int)ry, () => { showTurnIsland = false; SelectSessionInStage(sid); }, "打开底层会话直接接管");

                if (s.State == "NeedsYou")
                {
                    string q = s.PendingQuestion.Length > 38 ? s.PendingQuestion.Substring(0, 37) + "…" : s.PendingQuestion;
                    Kit.Text(g, q, new RectangleF(cr.X + 10, cr.Y + 30, cr.Width - 20, 22), Theme.F(7.8f), Theme.Ink);
                    RectangleF a1 = new RectangleF(cr.X + 10, cr.Y + 58, 112, 28);
                    RectangleF a2 = new RectangleF(a1.Right + 8, cr.Y + 58, 118, 28);
                    Gfx.Button(g, a1, "✓ 允许并继续", Theme.F(8f, FontStyle.Bold), "primary", Hov(a1), false);
                    Gfx.Button(g, a2, "拒绝修改", Theme.F(8f), "normal", Hov(a2), false);
                    RegHit(a1, "ti-ok-" + sid + "-" + (int)ry, () => eng.AnswerPermission(s, "选择 1：允许（由 Turn Island 内联回答）"), "原地回答，会话继续执行");
                    RegHit(a2, "ti-no-" + sid + "-" + (int)ry, () => eng.AnswerPermission(s, "拒绝该写入，改为只输出修改建议"), "拒绝并在会话中继续");
                    ry += 104;
                }
                else
                {
                    string act = s.CurrentActivity.Length > 32 ? s.CurrentActivity.Substring(0, 31) + "…" : s.CurrentActivity;
                    Kit.Text(g, act, new RectangleF(cr.X + 10, cr.Y + 34, cr.Width - 20, 22), Theme.F(7.8f), Theme.Sub);
                    ry += 70;
                }
            }
        }

        // ---------------- Notifications flyout ----------------
        private void DrawNotificationsFlyout(Graphics g)
        {
            float w = 360;
            RectangleF r = new RectangleF(Width - 50 - w - 8, 72 + 40, w, Math.Min(470, Height - 210));
            overlayNotifRect = r;
            Gfx.Shadow(g, r, 12);
            Kit.FillRR(g, r, 8, Theme.Panel);
            Kit.DrawRR(g, r, 8, Theme.Border, 1.2f);
            Kit.Text(g, "通知中心 · BTX", new RectangleF(r.X + 14, r.Y + 6, 190, 34), Theme.F(10f, FontStyle.Bold), Theme.Ink);
            RectangleF readB = new RectangleF(r.Right - 90, r.Y + 11, 78, 24);
            Gfx.Button(g, readB, "全部已读", Theme.F(7.8f), "normal", Hov(readB), false);
            RegHit(readB, "notif-all-read", () => { foreach (NoticeItem n in eng.Notices) n.Read = true; });

            float y = r.Y + 44;
            if (eng.Notices.Count == 0)
                Kit.Text(g, "暂无通知。会话需要你确认或完成时会出现在这里。", new RectangleF(r.X + 16, y + 20, r.Width - 32, 80), Theme.F(8.6f), Theme.Sub, StringAlignment.Near, StringAlignment.Near, true);
            foreach (NoticeItem n in eng.Notices.Take(9))
            {
                if (y + 58 > r.Bottom - 8) break;
                RectangleF nr = new RectangleF(r.X + 8, y, r.Width - 16, 52);
                bool hv = Hov(nr) && menuItems == null;
                Kit.FillRR(g, nr, 5, n.Read ? Theme.CardSoft : Color.FromArgb(232, 243, 255));
                if (nr.Contains(mousePos)) Kit.Win7Selection(g, nr, true);
                Color c = n.Kind == "NeedsYou" ? Color.FromArgb(220, 134, 18) : (n.Kind == "Done" ? Theme.MetroGreen : Theme.Accent);
                Gfx.FillEllipse(g, nr.X + 10, nr.Y + 12, 8, 8, c);
                Kit.Text(g, n.Text.Length > 26 ? n.Text.Substring(0, 25) + "…" : n.Text, new RectangleF(nr.X + 24, nr.Y + 4, nr.Width - 86, 24), Theme.F(8.2f, !n.Read ? FontStyle.Bold : FontStyle.Regular), Theme.Ink);
                Kit.Text(g, n.TimeText + " · " + (n.Kind == "NeedsYou" ? "待你确认" : "会话动态"), new RectangleF(nr.X + 24, nr.Y + 27, nr.Width - 40, 20), Theme.F(7.5f), Theme.Sub);
                string sid = n.SessionId;
                RegHit(nr, "notif-item-" + n.GetHashCode(), () => { n.Read = true; showNotifications = false; if (!string.IsNullOrEmpty(sid) && eng.GetSession(sid) != null) SelectSessionInStage(sid); });
                y += 58;
            }
        }

        // ---------------- Win7 Calendar & Clock flyout ----------------
        private void DrawCalendarFlyout(Graphics g)
        {
            float w = 330, h = 388;
            RectangleF r = new RectangleF(Width - w - 6, Height - 44 - h - 2, w, h);
            overlayCalRect = r;
            Gfx.Shadow(g, r, 10);
            Kit.FillGrad(g, r, 8, Color.FromArgb(225, 240, 254), Color.FromArgb(196, 222, 248));
            Kit.DrawRR(g, r, 8, Color.FromArgb(88, 136, 190), 1.2f);
            Kit.FillRR(g, new RectangleF(r.X + 6, r.Y + 6, r.Width - 12, r.Height - 12), 6, Theme.Panel);

            // Analog clock (Win7 clock gadget style)
            float cx = r.X + r.Width / 2, cy = r.Y + 78, rad = 50;
            Gfx.FillEllipse(g, cx - rad, cy - rad, rad * 2, rad * 2, Color.FromArgb(236, 244, 252));
            for (int t = 0; t < 12; t++)
            {
                double ang = t * Math.PI / 6 - Math.PI / 2;
                float x1 = (float)(cx + Math.Cos(ang) * (rad - 7)), y1 = (float)(cy + Math.Sin(ang) * (rad - 7));
                float x2 = (float)(cx + Math.Cos(ang) * (rad - 13)), y2 = (float)(cy + Math.Sin(ang) * (rad - 13));
                Kit.Line(g, x1, y1, x2, y2, Theme.Ink, 1.5f);
            }
            DateTime now = DateTime.Now;
            double hAng = ((now.Hour % 12) + now.Minute / 60.0) * Math.PI / 6 - Math.PI / 2;
            double mAng = now.Minute * Math.PI / 30 - Math.PI / 2;
            Kit.Line(g, cx, cy, (float)(cx + Math.Cos(hAng) * 26), (float)(cy + Math.Sin(hAng) * 26), Theme.Ink, 3f);
            Kit.Line(g, cx, cy, (float)(cx + Math.Cos(mAng) * 38), (float)(cy + Math.Sin(mAng) * 38), Theme.Accent, 2f);
            Gfx.FillEllipse(g, cx - 3, cy - 3, 6, 6, Theme.Accent);

            Kit.Text(g, now.ToString("yyyy年M月d日"), new RectangleF(r.X, r.Y + 136, r.Width, 28), Theme.F(11f, FontStyle.Bold), Theme.Ink, StringAlignment.Center);
            Kit.Text(g, now.ToString("dddd", new System.Globalization.CultureInfo("zh-CN")) + " · 农历冬至节气后", new RectangleF(r.X, r.Y + 162, r.Width, 22), Theme.F(8.5f), Theme.Sub, StringAlignment.Center);

            // Month grid
            string[] wd = { "日", "一", "二", "三", "四", "五", "六" };
            float gx = r.X + 16, gw = (r.Width - 32) / 7f, gy = r.Y + 192;
            for (int i = 0; i < 7; i++) Kit.Text(g, wd[i], new RectangleF(gx + i * gw, gy, gw, 22), Theme.F(8f, FontStyle.Bold), i == 0 ? Color.FromArgb(190, 60, 50) : Theme.Sub, StringAlignment.Center);
            DateTime first = new DateTime(now.Year, now.Month, 1);
            int startDow = (int)first.DayOfWeek, days = DateTime.DaysInMonth(now.Year, now.Month);
            for (int d = 1; d <= days; d++)
            {
                int cell = startDow + d - 1, col = cell % 7, row = cell / 7;
                RectangleF cr = new RectangleF(gx + col * gw + 2, gy + 24 + row * 26, gw - 4, 24);
                if (d == now.Day)
                {
                    Kit.FillRR(g, cr, 12, Theme.Accent);
                    Kit.Text(g, d.ToString(), cr, Theme.FL(8.5f, FontStyle.Bold), Color.White, StringAlignment.Center);
                }
                else
                    Kit.Text(g, d.ToString(), cr, Theme.FL(8.5f), Theme.Ink, StringAlignment.Center);
            }
        }

        // ---------------- Win8 Charms bar & flyouts ----------------
        private void DrawCharms(Graphics g)
        {
            // Right dark Metro charms strip
            RectangleF bar = new RectangleF(Width - 80, 0, 80, Height);
            overlayCharmsBarRect = bar;
            Kit.FillRR(g, bar, 0, Color.FromArgb(238, 28, 30, 34));
            Kit.Line(g, bar.X, 0, bar.X, bar.Height, Color.FromArgb(70, 255, 255, 255), 1f);

            // Top small clock & date inside charms bar (Win8 exact)
            Kit.Text(g, DateTime.Now.ToString("HH:mm"), new RectangleF(bar.X, bar.Y + 12, bar.Width, 26), Theme.FL(12f, FontStyle.Regular), Color.White, StringAlignment.Center);
            Kit.Text(g, DateTime.Now.ToString("M/d"), new RectangleF(bar.X, bar.Y + 34, bar.Width, 20), Theme.FL(9f), Color.FromArgb(200, 255, 255, 255), StringAlignment.Center);

            MenuOption[] items =
            {
                new MenuOption { Hint = "search", Icon = "search", Label = "搜索" },
                new MenuOption { Hint = "share", Icon = "share", Label = "共享" },
                new MenuOption { Hint = "start", Icon = "start", Label = "开始" },
                new MenuOption { Hint = "devices", Icon = "monitor", Label = "设备" },
                new MenuOption { Hint = "settings", Icon = "gear", Label = "设置" }
            };
            for (int i = 0; i < items.Length; i++)
            {
                float cy = bar.Y + Height * 0.26f + i * 76;
                RectangleF ir = new RectangleF(bar.X + 8, cy, 64, 62);
                bool on = charmsMode == items[i].Hint;
                bool hv = ir.Contains(mousePos);
                if (on || hv) Kit.FillRR(g, ir, 2, on ? Color.FromArgb(120, 255, 255, 255) : Color.FromArgb(50, 255, 255, 255));
                Gfx.Icon(g, items[i].Icon, ir.X + 32, cy + 22, 22, Color.White);
                Kit.Text(g, items[i].Label, new RectangleF(ir.X, cy + 36, 64, 22), Theme.F(8.2f), Color.White, StringAlignment.Center);
                string k = items[i].Hint;
                RegHit(ir, "charm-btn-" + k, () =>
                {
                    if (k == "start") { charmsMode = ""; showMetro = true; }
                    else { charmsMode = charmsMode == k ? "" : k; }
                }, "Win8 超级按钮：" + items[i].Label);
            }

            // Metro charm flyout panel anchored left of charms bar
            if (charmsMode == "start") return;
            RectangleF fly = new RectangleF(Width - 80 - 336, 0, 336, Height);
            overlayCharmsFlyRect = fly;
            Gfx.Shadow(g, fly, 14);
            Kit.FillRR(g, fly, 0, Color.FromArgb(248, 34, 38, 48));
            Kit.Line(g, fly.X, 0, fly.X, fly.Height, Color.FromArgb(90, 255, 255, 255), 1f);

            Color lightSub = Color.FromArgb(196, 208, 224);
            if (charmsMode == "search")
            {
                Kit.Text(g, "搜索", new RectangleF(fly.X + 24, fly.Y + 24, 200, 48), Theme.FL(26f), Color.White);
                RectangleF sf = new RectangleF(fly.X + 24, fly.Y + 86, fly.Width - 48, 38);
                Kit.FillRR(g, sf, 0, Color.FromArgb(54, 60, 74));
                Kit.DrawRR(g, sf, 0, Color.FromArgb(140, 180, 230), 1f);
                Gfx.Icon(g, "search", sf.X + 20, sf.Y + 19, 16, Color.White);
                modalBoxShow[0] = true;
                modalBoxRects[0] = new RectangleF(sf.X + 38, sf.Y + 9, sf.Width - 46, 20);
                modalBoxCues[0] = "搜索会话、文档与页面";

                string q = modalBoxes[0].Text.Trim().ToLowerInvariant();
                float y = fly.Y + 146;
                Kit.Text(g, "BTX 应用内搜索", new RectangleF(fly.X + 24, y, 280, 28), Theme.F(10f, FontStyle.Bold), lightSub);
                y += 36;
                if (string.IsNullOrEmpty(q))
                {
                    string[] recent = { "并行会话", "BTX Bot", "资料库", "工作区 Git", "自动化" };
                    foreach (string rt in recent)
                    {
                        RectangleF rr = new RectangleF(fly.X + 24, y, fly.Width - 48, 32);
                        if (rr.Contains(mousePos)) Kit.FillRR(g, rr, 0, Color.FromArgb(60, 255, 255, 255));
                        Kit.Text(g, "◷  " + rt, new RectangleF(rr.X + 10, y, rr.Width - 20, 32), Theme.F(9f), Color.White);
                        string rq = rt;
                        RegHit(rr, "charm-rec-" + rt, () => { modalBoxes[0].Text = rq; });
                        y += 36;
                    }
                }
                else
                {
                    var matches = GetFilteredPaletteImpl().Take(10).ToList();
                    foreach (var m in matches)
                    {
                        RectangleF rr = new RectangleF(fly.X + 24, y, fly.Width - 48, 46);
                        if (rr.Contains(mousePos)) Kit.FillRR(g, rr, 0, Color.FromArgb(50, Theme.Accent));
                        Kit.Text(g, m.Title.Length > 20 ? m.Title.Substring(0, 19) + "…" : m.Title, new RectangleF(rr.X + 8, y + 2, rr.Width - 16, 24), Theme.F(9f, FontStyle.Bold), Color.White);
                        Kit.Text(g, m.Sub.Length > 28 ? m.Sub.Substring(0, 27) + "…" : m.Sub, new RectangleF(rr.X + 8, y + 24, rr.Width - 16, 20), Theme.F(7.4f), lightSub);
                        var act = m.Act;
                        RegHit(rr, "charm-res-" + m.Title + "-" + (int)y, () => { charmsMode = ""; act?.Invoke(); });
                        y += 50;
                        if (y > fly.Bottom - 60) break;
                    }
                    if (matches.Count == 0) Kit.Text(g, "没有匹配结果", new RectangleF(fly.X + 24, y, 280, 32), Theme.F(9f), lightSub);
                }
            }
            else if (charmsMode == "share")
            {
                Kit.Text(g, "共享", new RectangleF(fly.X + 24, fly.Y + 24, 200, 48), Theme.FL(26f), Color.White);
                Kit.Text(g, "与团队分享当前工作台的成果", new RectangleF(fly.X + 24, fly.Y + 74, 280, 24), Theme.F(8.8f), lightSub);

                float y = fly.Y + 120;
                DrawCharmsActionCard(g, ref y, fly, "导出当前会话为 Markdown", "生成完整对话、工具调用与计划清单 .md 文件", () =>
                {
                    Session s = eng.GetSession(CurGroup.GetIdAt(CurGroup.FocusedSlot)) ?? eng.VisibleSessions().FirstOrDefault(); if (s == null) { charmsMode = ""; Toast("当前没有可导出的会话"); return; }
                    string p = eng.SaveMarkdownToDisk("share-" + SafeFileName(s.Title) + ".md", eng.ExportSessionMarkdown(s));
                    charmsMode = ""; Toast("已导出并分享就绪：" + p);
                });
                DrawCharmsActionCard(g, ref y, fly, "复制空间状态摘要到剪贴板", "粘贴到飞书 / 邮件 / 微信群即可同步进度", () =>
                {
                    string txt = $"【BTX 工作台进度】\n空间：{eng.CurrentSpace.Name}\n运行中会话：{RunningCount}，待我确认：{NeedsYouCount}\n活跃工作项：{ActiveWorkItemCount}\n资料库文档：{eng.State.Library.Count} 篇";
                    try { Clipboard.SetText(txt); } catch { }
                    charmsMode = ""; Toast("进度摘要已复制到剪贴板");
                });
                DrawCharmsActionCard(g, ref y, fly, "邀请成员加入本机协作空间", "基于 Mira Collab 逻辑：最多 3 人免费实时协作", () =>
                {
                    charmsMode = "";
                    SpaceInfo csp = eng.GetCurrentSpace();
                    csp.IsCollab = true;
                    csp.HasChat = true;
                    if (csp.Kind != "SSH" && csp.Kind != "协作") { } // keep Host type
                    eng.Save();
                    string shareTxt = "BTX 本地协作空间邀请说明\n空间名称：" + csp.Name + "\nHost：" + csp.HostName + "\n本机已启用协作模式（IsCollab=true，HasChat=true）。在局域网/中继服务接入前，可通过头像菜单切换成员身份在本机验证权限与锁规则。";
                    try { Clipboard.SetText(shareTxt); } catch { }
                    Toast("已将当前空间真实切换为协作空间（IsCollab=true，聊天已开启）；邀请说明已复制到剪贴板（未伪造外部链接）。");
                });
            }
            else if (charmsMode == "devices")
            {
                Kit.Text(g, "设备", new RectangleF(fly.X + 24, fly.Y + 24, 200, 48), Theme.FL(26f), Color.White);
                Kit.Text(g, "投影与外接显示器", new RectangleF(fly.X + 24, fly.Y + 74, 280, 24), Theme.F(8.8f), lightSub);
                float y = fly.Y + 124;
                RectangleF devCard = new RectangleF(fly.X + 24, y, fly.Width - 48, 96);
                Kit.FillRR(g, devCard, 2, Color.FromArgb(52, 58, 70));
                Gfx.Icon(g, "monitor", devCard.X + 32, devCard.Y + 40, 28, Color.FromArgb(120, 200, 255));
                Kit.Text(g, "本机主显示器", new RectangleF(devCard.X + 58, devCard.Y + 16, 220, 26), Theme.F(10f, FontStyle.Bold), Color.White);
                Kit.Text(g, Screen.PrimaryScreen.Bounds.Width + "×" + Screen.PrimaryScreen.Bounds.Height + " · 已连接", new RectangleF(devCard.X + 58, devCard.Y + 46, 220, 22), Theme.F(8f), lightSub);
                y += 118;
                DrawCharmsActionCard(g, ref y, fly, "扩展视图：Win8 全屏磁贴开始屏", "把看板铺满整个屏幕（F12 切换）", () => { charmsMode = ""; showMetro = true; });
            }
            else if (charmsMode == "settings")
            {
                Kit.Text(g, "设置", new RectangleF(fly.X + 24, fly.Y + 24, 200, 48), Theme.FL(26f), Color.White);
                Kit.Text(g, "BTX 个性化与工作台设置", new RectangleF(fly.X + 24, fly.Y + 74, 280, 24), Theme.F(8.8f), lightSub);

                float y = fly.Y + 118;
                Kit.Text(g, "界面布局（无损切换 · 快捷键 Ctrl+Shift+I）", new RectangleF(fly.X + 24, y, 280, 24), Theme.F(9.2f, FontStyle.Bold), Color.White);
                y += 28;
                RectangleF nbL = new RectangleF(fly.X + 24, y, 136, 30);
                RectangleF cbL = new RectangleF(nbL.Right + 8, y, 136, 30);
                bool isNewLayout = eng.State.InterfaceMode != "Classic";
                Kit.FillRR(g, nbL, 3, isNewLayout ? Color.FromArgb(37, 87, 199) : Color.FromArgb(54, 62, 80));
                Kit.FillRR(g, cbL, 3, !isNewLayout ? Color.FromArgb(37, 87, 199) : Color.FromArgb(54, 62, 80));
                Kit.Text(g, "New 并行舞台", nbL, Theme.F(8.8f, FontStyle.Bold), Color.White, StringAlignment.Center);
                Kit.Text(g, "Classic 经典", cbL, Theme.F(8.8f, FontStyle.Bold), Color.White, StringAlignment.Center);
                RegHit(nbL, "charm-layout-new", () => { SwitchInterface("New"); charmsMode = "settings"; });
                RegHit(cbL, "charm-layout-classic", () => { SwitchInterface("Classic"); charmsMode = "settings"; });
                y += 44;
                Kit.Text(g, "界面风格 (Skin)", new RectangleF(fly.X + 24, y, 280, 26), Theme.F(9.5f, FontStyle.Bold), Color.White);
                y += 34;
                string[] skNames = { "Aero 暖白", "Aero 暗夜", "Metro 纯色" };
                for (int i = 0; i < 3; i++)
                {
                    RectangleF sr = new RectangleF(fly.X + 24, y + i * 38, fly.Width - 48, 32);
                    bool on = (int)Theme.Skin == i;
                    Kit.FillRR(g, sr, 0, on ? Theme.Accent : Color.FromArgb(50, 58, 74));
                    if (on) Kit.DrawRR(g, sr, 0, Color.White, 1f);
                    Kit.Text(g, (on ? "● " : "○ ") + skNames[i], new RectangleF(sr.X + 12, sr.Y, sr.Width - 24, sr.Height), Theme.F(9f, on ? FontStyle.Bold : FontStyle.Regular), Color.White);
                    SkinMode sm = (SkinMode)i;
                    RegHit(sr, "charm-skin-" + i, () => SetSkin(sm));
                }
                y += 128;
                DrawCharmsToggleRow(g, ref y, fly, "显示顶部 Turn Island", eng.State.TurnIslandVisible, () => { eng.State.TurnIslandVisible = !eng.State.TurnIslandVisible; });
                DrawCharmsToggleRow(g, ref y, fly, "折叠左侧会话列表", listCollapsed, () => { listCollapsed = !listCollapsed; });

                // Concurrency stepper
                Kit.Text(g, "最大并行会话数 (" + eng.State.SessionsLimit + ")", new RectangleF(fly.X + 24, y + 8, 220, 28), Theme.F(9f), Color.White);
                RectangleF minus = new RectangleF(fly.Right - 112, y + 8, 32, 30);
                RectangleF plus = new RectangleF(fly.Right - 72, y + 8, 32, 30);
                Kit.FillRR(g, minus, 0, Color.FromArgb(58, 66, 84)); Kit.FillRR(g, plus, 0, Color.FromArgb(58, 66, 84));
                Kit.Text(g, "−", minus, Theme.F(11f, FontStyle.Bold), Color.White, StringAlignment.Center);
                Kit.Text(g, "+", plus, Theme.F(11f, FontStyle.Bold), Color.White, StringAlignment.Center);
                RegHit(minus, "charm-conc-minus", () => { eng.State.SessionsLimit = Math.Max(1, eng.State.SessionsLimit - 1); eng.Save(); });
                RegHit(plus, "charm-conc-plus", () => { eng.State.SessionsLimit = Math.Min(8, eng.State.SessionsLimit + 1); eng.Save(); });
                y += 62;

                float by = fly.Bottom - 130;
                Kit.Line(g, fly.X + 24, by, fly.Right - 24, by, Color.FromArgb(70, 255, 255, 255), 1f);
                RectangleF b1 = new RectangleF(fly.X + 24, by + 16, fly.Width - 48, 34);
                Kit.FillRR(g, b1, 0, Color.FromArgb(54, 62, 80));
                Kit.Text(g, "更多高级选项（打开设置面板）", b1, Theme.F(8.8f, FontStyle.Bold), Color.White, StringAlignment.Center);
                RegHit(b1, "charm-more-settings", () => { charmsMode = ""; modal = "settings"; });
            }
        }

        private void DrawCharmsActionCard(Graphics g, ref float y, RectangleF fly, string title, string desc, Action click)
        {
            RectangleF c = new RectangleF(fly.X + 24, y, fly.Width - 48, 88);
            bool hv = c.Contains(mousePos);
            Kit.FillRR(g, c, 2, hv ? Color.FromArgb(72, 82, 104) : Color.FromArgb(52, 58, 70));
            Kit.Text(g, title, new RectangleF(c.X + 16, c.Y + 12, c.Width - 32, 26), Theme.F(9.5f, FontStyle.Bold), Color.White);
            Kit.Text(g, desc, new RectangleF(c.X + 16, c.Y + 40, c.Width - 32, 38), Theme.F(8f), Color.FromArgb(192, 204, 220), StringAlignment.Near, StringAlignment.Near, true);
            RegHit(c, "charm-act-" + title, click);
            y += 102;
        }

        private void DrawCharmsToggleRow(Graphics g, ref float y, RectangleF fly, string label, bool on, Action click)
        {
            Kit.Text(g, label, new RectangleF(fly.X + 24, y + 4, 224, 28), Theme.F(9f), Color.White);
            Gfx.Toggle(g, new RectangleF(fly.Right - 84, y + 8, 44, 22), on, true);
            RegHit(new RectangleF(fly.X + 20, y, fly.Width - 40, 38), "ctog-" + label, click);
            y += 46;
        }

        private string SafeFileName(string s)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return s.Length > 40 ? s.Substring(0, 40) : s;
        }

        // ---------------- Win8 Full-screen Metro Start Screen ----------------
        private void DrawMetroStartScreen(Graphics g)
        {
            RectangleF full = new RectangleF(0, 0, Width, Height);
            Color bgTop = Theme.AccentName == "青绿" ? Color.FromArgb(14, 116, 134) : (Theme.AccentName == "极光紫" ? Color.FromArgb(74, 44, 136) : Color.FromArgb(20, 92, 170));
            Color bgBot = Color.FromArgb(Math.Max(8, bgTop.R - 14), Math.Max(20, bgTop.G - 52), Math.Max(40, bgTop.B - 64));
            Kit.FillGrad(g, full, 0, bgTop, bgBot);

            // Subtle Metro vertical rhythm lines
            using (SolidBrush pb = new SolidBrush(Color.FromArgb(14, 255, 255, 255)))
            {
                for (int i = -2; i < 32; i++)
                {
                    float px = i * 96f;
                    g.FillRectangle(pb, new RectangleF(px, 0, 18, Height));
                }
            }

            // Header: Segoe UI Light Start
            Kit.Text(g, "开始", new RectangleF(48, 26, 180, 66), Theme.FL(36f), Color.White);
            Kit.Text(g, "BTX 第一代  ·  多智能体协作工作台", new RectangleF(50, 94, 420, 24), Theme.F(9.5f, FontStyle.Bold), Color.FromArgb(212, 238, 255));
            Kit.Text(g, "点击任意动态磁贴直接进入对应页面或执行系统功能", new RectangleF(50, 116, 460, 20), Theme.F(8f), Color.FromArgb(180, 220, 245));

            // Top-right user tile & clock
            RectangleF av = new RectangleF(Width - 82, 32, 36, 36);
            Kit.FillRR(g, av, 2, Color.FromArgb(255, 206, 96));
            Gfx.Mascot(g, new RectangleF(av.X + 5, av.Y + 5, 26, 26), RunningCount > 0 ? "running" : "idle");
            Kit.Text(g, "本地用户", new RectangleF(Width - 186, 30, 96, 22), Theme.F(8.5f, FontStyle.Bold), Color.White, StringAlignment.Far);
            Kit.Text(g, DateTime.Now.ToString("HH:mm") + "   " + DateTime.Now.ToString("M/d dddd", new System.Globalization.CultureInfo("zh-CN")), new RectangleF(Width - 360, 52, 270, 22), Theme.FL(9f), Color.FromArgb(215, 240, 255), StringAlignment.Far);

            // 6 medium slots per row spanning full width
            float left = 48, rightPad = 48, gap = 14;
            float availW = Width - left - rightPad;
            float slotW = (availW - 5 * gap) / 6f;
            Func<int, int, float, float, RectangleF> cell = (slot, span, rowY, h) => new RectangleF(left + slot * (slotW + gap), rowY, span * slotW + (span - 1) * gap, h);

            float mh = 146;
            float r1Y = 172, r2Y = r1Y + mh + gap, r3LabelY = r2Y + mh + 22, r3Y = r3LabelY + 32;
            float r4Y = r3Y + mh + gap;

            Kit.Text(g, "工作台与协作", new RectangleF(left, r1Y - 26, 300, 22), Theme.FL(11f, FontStyle.Bold), Color.FromArgb(220, 240, 255));

            // --- Row 1 ---
            RectangleF tBot = cell(0, 2, r1Y, mh);
            DrawLiveTileWide(g, tBot, Theme.MetroCobalt, "BTX Bot 智能协调", "拆解目标 · 派给助手 · 跟踪交付", "bot", () => { showMetro = false; selectedChannelId = "c0"; chatScrollBottom = 99999f; Navigate("chats"); }, true);
            Gfx.Mascot(g, new RectangleF(tBot.X + 22, tBot.Y + 26, 64, 62), RunningCount > 0 ? "running" : "idle", Color.FromArgb(120, 200, 255));
            Kit.Text(g, "双层起步：派结果 vs 亲自驾驶", new RectangleF(tBot.X + 98, tBot.Y + 26, tBot.Width - 110, 24), Theme.F(9f, FontStyle.Bold), Color.FromArgb(230, 242, 255));
            Kit.Text(g, "含「每天/早上9点」自动建定时任务", new RectangleF(tBot.X + 98, tBot.Y + 52, tBot.Width - 110, 22), Theme.F(8f), Color.FromArgb(200, 230, 255));

            RectangleF tSess = cell(2, 2, r1Y, mh);
            Kit.FillRR(g, tSess, 1.5f, tSess.Contains(mousePos) ? Gfx.Shift(Theme.MetroTeal, 18) : Theme.MetroTeal);
            Kit.Text(g, RunningCount.ToString(), new RectangleF(tSess.X + 18, tSess.Y + 14, 60, 56), Theme.FL(32f, FontStyle.Bold), Color.White);
            Kit.Text(g, "个会话正在并行", new RectangleF(tSess.X + 72, tSess.Y + 24, 160, 24), Theme.F(10f, FontStyle.Bold), Color.White);
            Kit.Text(g, $"并发上限 {eng.State.SessionsLimit} 槽位", new RectangleF(tSess.X + 72, tSess.Y + 50, 160, 22), Theme.F(8f), Color.FromArgb(210, 255, 245));
            Session liveS = eng.State.Sessions.FirstOrDefault(s => s.State == "Running");
            if (liveS != null)
                Kit.Text(g, "▶ " + liveS.CurrentActivity, new RectangleF(tSess.X + 20, tSess.Y + 78, tSess.Width - 40, 20), Theme.F(7.6f), Color.FromArgb(220, 255, 248));
            Kit.Text(g, "并行会话 Sessions", new RectangleF(tSess.X + 18, tSess.Bottom - 44, tSess.Width - 36, 24), Theme.F(10f, FontStyle.Bold), Color.White);
            RegHit(tSess, "metro-sessions-wide", () => { showMetro = false; Navigate("sessions"); }, "进入多窗格并行会话");

            DrawLiveTile(g, cell(4, 1, r1Y, mh), Theme.MetroAmber, "待你回答", NeedsYouCount.ToString(), NeedsYouCount > 0 ? "有阻塞项待拍板" : "当前无阻塞", () =>
            {
                showMetro = false;
                Session ns = eng.State.Sessions.FirstOrDefault(s => s.State == "NeedsYou" && !s.Archived);
                if (ns != null) SelectSessionInStage(ns.Id); else Navigate("sessions");
            });
            DrawLiveTile(g, cell(5, 1, r1Y, mh), Theme.MetroGreen, "助手工作项", ActiveWorkItemCount.ToString(), "进行中目标", () => { showMetro = false; Navigate("items"); });

            // --- Row 2 ---
            DrawLiveTile(g, cell(0, 1, r2Y, mh), Color.FromArgb(46, 128, 214), "资料库", eng.State.Library.Count.ToString(), "文档与交付物", () => { showMetro = false; Navigate("library"); });
            DrawLiveTile(g, cell(1, 1, r2Y, mh), Theme.MetroCoral, "工作区 Git", eng.State.GitChanges.Count.ToString(), "处未提交更改", () => { showMetro = false; wsTab = "git"; Navigate("workspaces"); });
            DrawLiveTile(g, cell(2, 1, r2Y, mh), Theme.MetroPurple, "自动化", eng.State.Automations.Count(x => x.Enabled).ToString(), "定时任务启用中", () => { showMetro = false; Navigate("automations"); });
            DrawLiveTile(g, cell(3, 1, r2Y, mh), Color.FromArgb(84, 102, 140), "助手成员", (eng.State.Assistants.Count - 1).ToString(), "加入你的团队", () => { showMetro = false; membersTab = "assistants"; Navigate("members"); });
            DrawLiveTile(g, cell(4, 1, r2Y, mh), Color.FromArgb(32, 36, 44), "CMD 终端", "C:\\", "本机真实命令行", () => { showMetro = false; OpenTerminalInFocusedSlot(); });
            DrawLiveTile(g, cell(5, 1, r2Y, mh), Color.FromArgb(230, 112, 48), "新手引导", "01", "三步配置工作流", () => { showMetro = false; eng.State.GetStartedStep = 2; Navigate("getstarted"); });

            // --- Row 3 ---
            Kit.Text(g, "系统与个性化", new RectangleF(left, r3LabelY, 300, 24), Theme.FL(11f, FontStyle.Bold), Color.FromArgb(220, 240, 255));
            RectangleF tGitLive = cell(0, 2, r3Y, mh);
            bool glHov = tGitLive.Contains(mousePos);
            Kit.FillRR(g, tGitLive, 1.5f, glHov ? Color.FromArgb(44, 54, 76) : Color.FromArgb(30, 38, 56));
            Kit.Icon(g, "git", tGitLive.X + 28, tGitLive.Y + 36, 30, Color.FromArgb(110, 200, 255));
            Kit.Text(g, "main 分支 · 未提交更改 " + eng.State.GitChanges.Count + " 个", new RectangleF(tGitLive.X + 52, tGitLive.Y + 20, tGitLive.Width - 68, 28), Theme.F(9.5f, FontStyle.Bold), Color.White);
            string diffPeek = eng.State.GitChanges.Count > 0 ? (eng.State.GitChanges[0].Path + "   +" + eng.State.GitChanges[0].Added + " -" + eng.State.GitChanges[0].Removed) : "工作区干净，没有未提交修改";
            Kit.Text(g, diffPeek, new RectangleF(tGitLive.X + 52, tGitLive.Y + 50, tGitLive.Width - 68, 22), Theme.Mono(8f), Color.FromArgb(140, 230, 170));
            Kit.Text(g, "工作区与 Git · 查看 Diff 与提交", new RectangleF(tGitLive.X + 18, tGitLive.Bottom - 38, tGitLive.Width - 36, 24), Theme.F(9.5f, FontStyle.Bold), Color.FromArgb(220, 236, 255));
            RegHit(tGitLive, "metro-git-live", () => { showMetro = false; wsTab = "git"; Navigate("workspaces"); });

            string skinLabel = Theme.Skin == SkinMode.AeroWarm ? "Aero 暖白" : (Theme.Skin == SkinMode.AeroDark ? "Aero 暗夜" : "Metro 纯色");
            DrawLiveTile(g, cell(2, 1, r3Y, mh), Color.FromArgb(96, 64, 160), "切换皮肤", "◐", skinLabel, () =>
            {
                SkinMode nextSkin = Theme.Skin == SkinMode.AeroWarm ? SkinMode.AeroDark : (Theme.Skin == SkinMode.AeroDark ? SkinMode.MetroFlat : SkinMode.AeroWarm);
                SetSkin(nextSkin);
            });
            DrawLiveTile(g, cell(3, 1, r3Y, mh), Color.FromArgb(12, 128, 116), "BTX 点数", eng.State.CreditBalance.ToString(), "额度与计费", () => { showMetro = false; modal = "usage"; });
            DrawLiveTile(g, cell(4, 1, r3Y, mh), Color.FromArgb(38, 108, 180), "命令面板", "⌘K", "Ctrl+K 全局搜索", () => { showMetro = false; CloseTransient(); showPalette = true; modalBoxes[0].Clear(); });
            DrawLiveTile(g, cell(5, 1, r3Y, mh), Color.FromArgb(90, 96, 110), "超级按钮", "⚙", "Win8 Charms 栏", () => { showMetro = false; charmsMode = "settings"; });

            // --- Row 4 (only when tall enough) ---
            if (r4Y + mh < Height - 56)
            {
                RectangleF tBack = cell(0, 2, r4Y, mh);
                DrawLiveTileWide(g, tBack, Color.FromArgb(18, 52, 98), "返回工作台桌面", "Esc / F12 回到当前窗口", "eye", () => { showMetro = false; }, false);
                Gfx.Icon(g, "monitor", tBack.X + 36, tBack.Y + 50, 44, Color.FromArgb(150, 214, 255));
                Kit.Text(g, "已并行运行 " + RunningCount + " 个 Agent 会话", new RectangleF(tBack.X + 84, tBack.Y + 34, tBack.Width - 100, 32), Theme.FL(11f, FontStyle.Bold), Color.FromArgb(200, 232, 255));

                RectangleF tHelp = cell(2, 2, r4Y, mh);
                DrawLiveTileWide(g, tHelp, Color.FromArgb(44, 96, 150), "逻辑与快捷键指南 (F1)", "Mira 产品机制 × Win7 Aero / Win8 Metro 交互对照", "file", () => { showMetro = false; modal = "shortcutHelp"; }, false);
                Kit.Text(g, "F1", new RectangleF(tHelp.X + 20, tHelp.Y + 12, 120, 52), Theme.FL(28f, FontStyle.Bold), Color.FromArgb(170, 220, 255));

                DrawLiveTile(g, cell(4, 1, r4Y, mh), Color.FromArgb(70, 82, 110), "重置演示", "↺", "恢复初始状态", () => { showMetro = false; modal = "confirmReset"; });
                DrawLiveTile(g, cell(5, 1, r4Y, mh), Color.FromArgb(168, 56, 46), "退出 BTX", "×", "关闭工作台", () => { isClosing = true; Close(); });
            }

            // Bottom Metro strip
            RectangleF botBar = new RectangleF(0, Height - 44, Width, 44);
            Kit.FillRR(g, botBar, 0, Color.FromArgb(44, 18, 46, 84));
            Kit.Text(g, "BTX Start Screen  ·  Win8 Live Tiles", new RectangleF(24, botBar.Y, 360, 44), Theme.FL(10f, FontStyle.Bold), Color.FromArgb(210, 236, 255));
            Kit.Text(g, "所有磁贴数据实时联动会话引擎   ·   按 Esc 或 F12 返回桌面", new RectangleF(Width - 560, botBar.Y, 520, 44), Theme.F(8.5f), Color.FromArgb(210, 236, 255), StringAlignment.Far);
            RectangleF escB = new RectangleF(Width / 2f - 84, botBar.Y + 8, 168, 28);
            Kit.FillRR(g, escB, 4, Color.FromArgb(80, 255, 255, 255));
            Kit.Text(g, "← 回到桌面 (Esc)", escB, Theme.F(8.5f, FontStyle.Bold), Color.White, StringAlignment.Center);
            RegHit(escB, "metro-esc-btn", () => showMetro = false);
        }

        private void DrawLiveTile(Graphics g, RectangleF r, Color c, string label, string big, string sub, Action act)
        {
            bool hov = r.Contains(mousePos);
            Kit.FillRR(g, r, 1.5f, hov ? Gfx.Shift(c, 18) : c);
            if (hov) Kit.DrawRR(g, r, 1.5f, Color.FromArgb(180, 255, 255, 255), 1.5f);
            Kit.Text(g, big, new RectangleF(r.X + 14, r.Y + 12, r.Width - 28, 56), big.Length <= 2 ? Theme.FL(30f) : Theme.FL(26f), Color.White);
            Kit.Text(g, label, new RectangleF(r.X + 12, r.Bottom - 44, r.Width - 24, 24), Theme.F(9.5f, FontStyle.Bold), Color.White);
            string s = sub.Length > 14 ? sub.Substring(0, 13) + "…" : sub;
            Kit.Text(g, s, new RectangleF(r.X + 12, r.Bottom - 22, r.Width - 24, 18), Theme.F(7.4f), Color.FromArgb(220, 255, 255, 255));
            RegHit(r, "metro-tile-" + label, act, label + "（点击打开）");
        }

        private void DrawLiveTileWide(Graphics g, RectangleF r, Color c, string title, string desc, string icon, Action act, bool isMascot)
        {
            bool hov = r.Contains(mousePos);
            Kit.FillRR(g, r, 1.5f, hov ? Gfx.Shift(c, 18) : c);
            if (hov) Kit.DrawRR(g, r, 1.5f, Color.FromArgb(180, 255, 255, 255), 1.5f);
            if (!isMascot && icon != "eye")
            {
                float tx = icon == "sessions" ? r.X + 222 : r.X + 20;
            }
            Kit.Text(g, title, new RectangleF(r.X + (isMascot ? 104 : 18), r.Bottom - 52, r.Width - (isMascot ? 116 : 30), 24), Theme.F(10f, FontStyle.Bold), Color.White, StringAlignment.Near, StringAlignment.Center, false, true);
            Kit.Text(g, desc, new RectangleF(r.X + (isMascot ? 104 : 18), r.Bottom - 28, r.Width - (isMascot ? 116 : 30), 20), Theme.F(7.6f), Color.FromArgb(220, 255, 255, 255), StringAlignment.Near, StringAlignment.Center, false, true);
            RegHit(r, "metro-wide-" + title, act, title);
        }

        // ============================================================
        //  Modal dialogs
        // ============================================================
        private void DrawModalDialog(Graphics g)
        {
            using (SolidBrush dim = new SolidBrush(Color.FromArgb(110, 14, 30, 58)))
                g.FillRectangle(dim, new RectangleF(0, 72, Width, Height - 116));

            float w = 560, h = 520;
            switch (modal)
            {
                case "newSession": w = 608; h = 584; break;
                case "dispatchAssistant": w = 540; h = 420; break;
                case "editAssistant": w = 540; h = 440; break;
                case "newAutomation": w = 548; h = 440; break;
                case "usage": w = 600; h = 540; break;
                case "settings": w = 640; h = 556; break;
                case "shortcutHelp": w = 760; h = 600; break;
                case "about": w = 540; h = 470; break;
                case "feedback": w = 660; h = 540; break;
                case "importCli": w = 820; h = 620; break;
                case "agentsHub": w = 820; h = 600; break;
                case "spaceSettings": w = 680; h = 580; break;
                case "classicChatRule": w = 580; h = 390; break;
                default: w = 520; h = 340; break;
            }
            RectangleF m = new RectangleF((Width - w) / 2f, Math.Max(48, Math.Min(Height - h - 54, (Height - h) / 2f)), w, h);
            modalOuterRect = m;
            Gfx.Shadow(g, m, 16);
            Kit.FillRR(g, m, 8, Theme.Panel);
            Kit.DrawRR(g, m, 8, Color.FromArgb(70, 120, 186), 1.5f);
            // 格点取景框 + 弹窗入场：网格骨架解构（截图模式关闭以保证稳定画面）
            Lattice.Brackets(g, m, Color.FromArgb(170, 150, 206, 255), 16f, 1.8f, -6f);
            if (modal != modalAnimSeen) { modalAnimSeen = modal; modalEnterTick = Environment.TickCount; }
            if (!SuppressMouseInputForCapture)
            {
                float mp = (Environment.TickCount - modalEnterTick) / 640f;
                if (mp > 0f && mp < 1f) Lattice.Deconstruct(g, new RectangleF(m.X + 2, m.Y + 2, m.Width - 4, m.Height - 4), mp, Theme.Accent);
            }

            // Aero glossy blue glass titlebar
            RectangleF hdr = new RectangleF(m.X + 1, m.Y + 1, m.Width - 2, 40);
            Kit.FillGrad(g, hdr, 7, Color.FromArgb(116, 190, 250), Color.FromArgb(40, 114, 204));
            Kit.FillRR(g, new RectangleF(hdr.X + 4, hdr.Y + 3, hdr.Width - 8, 14), 5, Color.FromArgb(80, 255, 255, 255));
            Kit.Line(g, m.X + 8, hdr.Bottom, m.Right - 8, hdr.Bottom, Color.FromArgb(180, 222, 255), 1.5f);

            string title = ModalTitleFor(modal);
            Gfx.Icon(g, "bot", hdr.X + 22, hdr.Y + 20, 16, Color.White);
            Kit.Text(g, title, new RectangleF(hdr.X + 38, hdr.Y, hdr.Width - 90, hdr.Height), Theme.F(10f, FontStyle.Bold), Color.White);

            RectangleF closeBtn = new RectangleF(hdr.Right - 36, hdr.Y + 7, 26, 26);
            Kit.FillGrad(g, closeBtn, 12, Color.FromArgb(240, 140, 120), Color.FromArgb(192, 52, 38));
            Kit.DrawRR(g, closeBtn, 12, Color.FromArgb(120, 24, 16), 1f);
            Kit.DrawRR(g, new RectangleF(closeBtn.X + 1, closeBtn.Y + 1, closeBtn.Width - 2, closeBtn.Height - 2), 11, Color.FromArgb(150, 255, 230, 210), 1f);
            Gfx.Icon(g, "close", closeBtn.X + 13, closeBtn.Y + 13, 12, Color.White);
            RegHit(closeBtn, "modal-close-x", CloseTransient, "关闭 (Esc)");
            RegIntro(closeBtn, "modal-close-x", "close", "关闭对话框", "Esc", "关闭当前对话框并返回工作台；未提交的输入不会保存。", "Esc", "", Theme.MetroCoral, "点击关闭", true);

            RectangleF body = new RectangleF(m.X + 22, hdr.Bottom + 12, m.Width - 44, m.Height - 64);

            switch (modal)
            {
                case "newSession": DrawNewSessionModalBody(g, body); break;
                case "dispatchAssistant": DrawDispatchAssistantBody(g, body); break;
                case "editAssistant": DrawEditAssistantBody(g, body); break;
                case "newAutomation": DrawNewAutomationBody(g, body); break;
                case "usage": DrawUsageBody(g, body); break;
                case "settings": DrawSettingsBody(g, body); break;
                case "shortcutHelp": DrawShortcutHelpBody(g, body); break;
                case "about": DrawAboutBody(g, body); break;
                case "feedback": DrawFeedbackBody(g, body); break;
                case "importCli": DrawImportCliBody(g, body); break;
                case "agentsHub": DrawAgentsHubBody(g, body); break;
                case "spaceSettings": DrawSpaceSettingsBody(g, body); break;
                case "classicChatRule": DrawClassicChatRuleBody(g, body); break;
                case "confirmCli": DrawConfirmBody(g, body, "切换到本机真实 CLI 模式？", $"当前会话「{pendingCliSession?.Title}」将调用你电脑上的 {pendingCliSession?.Agent ?? "Claude"} 命令行工具，并使用你自己的本机账号与配额。\n\nBTX 不会自动替你调用外部模型：只有你切换到「本机 CLI」后发送消息时，才会启动本机真实 claude / codex 子进程（Claude 长驻 stream-json 并逐工具回调请求权限确认，Codex 按 exec/resume 与沙箱策略逐轮执行）。", "确认启用本机 CLI", DoEnableCli, "保持演示沙盒"); break;
                case "confirmDelete": DrawConfirmBody(g, body, "删除这条会话记录？", $"确定删除会话「{pendingDeleteSession?.Title}」？\n该会话的本地记录与未保存输出将从列表移除（已保存到资料库的文档不会删除）。", "确认删除", () =>
                {
                    if (pendingDeleteSession != null) { eng.CloseSessionTerminal(pendingDeleteSession); foreach (var gr in groups) foreach (var sl in gr.Slots) sl.Items.Remove(pendingDeleteSession.Id); eng.State.Sessions.Remove(pendingDeleteSession); eng.Save(); }
                    pendingDeleteSession = null; CloseTransient();
                }, "取消"); break;
                case "confirmGit": DrawConfirmBody(g, body, "在本机 Git 仓库执行提交？", $"将对目录\n{eng.ActiveFolder}\n执行：git add -u 以及 git commit -m \"{formPrompt}\"。\n\n这会真实修改该 Git 仓库的提交历史。确认继续？", "执行提交", ExecuteRealGitCommit, "取消"); break;
                case "confirmReset": DrawConfirmBody(g, body, "重置为初始演示数据？", "这会清空当前本机空间中的会话、工作项与演示进度，恢复出厂演示数据。已导出到磁盘的 Markdown 文件不受影响。", "确认重置", () => { eng.ResetDemo(); CloseTransient(); Toast("已恢复初始演示数据"); }, "取消"); break;
                default:
                    Kit.Text(g, title, body, Theme.F(10f), Theme.Ink);
                    RectangleF ok = new RectangleF(body.Right - 100, body.Bottom - 36, 100, 34);
                    Gfx.Button(g, ok, "确定", Theme.F(9f, FontStyle.Bold), "primary", Hov(ok), false);
                    RegHit(ok, "modal-def-ok", CloseTransient);
                    break;
            }
        }

        private string ModalTitleFor(string m)
        {
            switch (m)
            {
                case "newSession": return "新建并行会话 · New Session（真实本机 CLI）";
                case "dispatchAssistant": return "给助手派工作";
                case "editAssistant": return "助手参数设置";
                case "newAutomation": return "新建自动化定时任务（最短间隔 10 分钟）";
                case "usage": return "额度与计费来源 · Credit & Usage";
                case "settings": return "设置与外观 · Control Panel";
                case "shortcutHelp": return "BTX 第一代 · 快捷键与逻辑指南（ShortcutCatalog 统一数据源）";
                case "about": return "关于 BTX 第一代";
                case "confirmCli": return "本机 CLI 权限确认";
                case "confirmDelete": return "删除会话确认";
                case "confirmGit": return "Git 提交确认（真实执行）";
                case "confirmReset": return "重置初始演示数据";
                case "feedback": return "Feedback · 产品反馈（真实保存至本机文件）";
                case "importCli": return "Import CLI History · 导入本机真实会话历史";
                case "agentsHub": return "Agents · Models · Plugins · AI 大脑（全局配置与真实调度）";
                case "spaceSettings": return "Space settings · 空间设置与成员席位";
                case "classicChatRule": return "规则说明 · 经典界面的 Chat 使用范围";
                default: return "BTX";
            }
        }

        private void DrawConfirmBody(Graphics g, RectangleF r, string head, string desc, string okLabel, Action okAct, string cancelLabel)
        {
            Gfx.Icon(g, "warn", r.X + 24, r.Y + 30, 32, Color.FromArgb(220, 144, 24));
            Kit.Text(g, head, new RectangleF(r.X + 50, r.Y + 12, r.Width - 60, 38), Theme.F(13f, FontStyle.Bold), Theme.Ink);
            Kit.Text(g, desc, new RectangleF(r.X + 8, r.Y + 64, r.Width - 16, r.Height - 130), Theme.F(9.2f), Theme.Ink, StringAlignment.Near, StringAlignment.Near, true);

            RectangleF ok = new RectangleF(r.Right - 126, r.Bottom - 44, 126, 36);
            Gfx.Button(g, ok, okLabel, Theme.F(9f, FontStyle.Bold), "primary", Hov(ok), false);
            RegHit(ok, "confirm-ok-" + head, okAct);
            RectangleF c = new RectangleF(ok.X - 102, r.Bottom - 44, 92, 36);
            Gfx.Button(g, c, cancelLabel, Theme.F(9f), "normal", Hov(c), false);
            RegHit(c, "confirm-cancel-" + head, CloseTransient);
        }

        private void DoEnableCli()
        {
            if (pendingCliSession != null)
            {
                pendingCliSession.RuntimeMode = "本机 CLI";
                eng.Save();
                Toast("会话「" + pendingCliSession.Title + "」已切换为真实本机 CLI；下一次发送将调用 " + pendingCliSession.Agent);
            }
            pendingCliSession = null;
            CloseTransient();
        }

        private void ExecuteRealGitCommit()
        {
            string msg = string.IsNullOrWhiteSpace(formPrompt) ? "chore: update from BTX" : formPrompt.Replace("\"", "'").Trim();
            string dir = eng.ActiveFolder;
            CloseTransient();
            try
            {
                string safeMsg = msg.Replace("\"", "'");
                string addOut;
                bool addOk = eng.RunGitCommand(dir, "add -A", out addOut);
                if (!addOk) { Toast("git add 失败：" + (addOut.Length > 80 ? addOut.Substring(0, 80) + "…" : addOut)); return; }
                string cmOut;
                bool cmOk = eng.RunGitCommand(dir, "commit -m \"" + safeMsg + "\"", out cmOut);
                eng.RunGitStatusReadOnly();
                string summary = cmOut.Trim().Replace("\r", " ").Replace("\n", " ");
                if (cmOk) Toast("已真实提交到 Git：" + (summary.Length > 60 ? summary.Substring(0, 60) + "…" : summary));
                else Toast("git commit 未成功（如无可提交变更或未配置 user.name）：" + (summary.Length > 60 ? summary.Substring(0, 60) + "…" : summary));
                RefreshRealGitLog(true);
            }
            catch (Exception ex) { Toast("执行 git 失败：" + ex.Message); }
        }

        // ---------- Modal: New Session ----------
        private void DrawNewSessionModalBody(Graphics g, RectangleF r)
        {
            if (initializedModalTag != "newSession")
            {
                modalBoxes[2].Text = "";
                modalBoxes[3].Text = formPrompt ?? "";
                modalBoxes[4].Text = SeedData.DefaultWorkspacePath();
                formPrompt = "";
                if (string.IsNullOrEmpty(formAgent) || (formAgent != "Claude Code" && formAgent != "Codex")) formAgent = "Claude Code";
                formModel = formAgent == "Codex" ? "" : "sonnet";
                formCredit = eng.GetCurrentSpace().DefaultCreditSource ?? "Agent/Model 账号";
                initializedModalTag = "newSession";
            }

            float x = r.X, w = r.Width, y = r.Y;
            CliToolInfo cl = CliDiscovery.GetClaude();
            CliToolInfo cx = CliDiscovery.GetCodex();
            Kit.Text(g, "真实本机 CLI 会话 · 留空 Prompt 则仅创建空白会话（绝不自动发送、绝不消耗模型额度）。", new RectangleF(x, y, w, 24), Theme.F(8.4f, FontStyle.Bold), Theme.Accent);
            y += 30;

            float half = (w - 14) / 2f;
            RectangleF aR = new RectangleF(x, y, half, 50);
            string agDisplay = formAgent + (formAgent.Contains("Codex") ? (cx.Found ? " · " + cx.Version : "（未安装）") : (cl.Found ? " · " + cl.Version : "（未安装）"));
            DrawFormSelector(g, aR, "Agent 运行时（仅本机已安装 CLI）", agDisplay, () =>
            {
                OpenMenu(aR, new List<MenuOption>
                {
                    new MenuOption { Label = "Claude Code", Icon = "bot", Hint = cl.Found ? (formAgent == "Claude Code" ? "✓ " + cl.Version : cl.Version) : "本机未安装", Disabled = !cl.Found, Action = () => { formAgent = "Claude Code"; formModel = "sonnet"; } },
                    new MenuOption { Label = "Codex", Icon = "terminal", Hint = cx.Found ? (formAgent == "Codex" ? "✓ " + cx.Version : cx.Version) : "本机未安装", Disabled = !cx.Found, Action = () => { formAgent = "Codex"; formModel = ""; formEffort = "high"; } }
                }, "选择真实 Agent");
            });

            RectangleF mR = new RectangleF(x + half + 14, y, half, 50);
            string modelDisp = string.IsNullOrEmpty(formModel) ? (formAgent.Contains("Codex") ? "跟随 config.toml（" + CodexDefaultModelLabel() + "）" : "Claude 默认模型") : ModelDisplayName(formModel);
            DrawFormSelector(g, mR, "Model 模型参数（真实传给 CLI）", modelDisp, () =>
            {
                List<MenuOption> ms = new List<MenuOption>();
                if (!formAgent.Contains("Codex"))
                {
                    ms.Add(new MenuOption { Label = "默认模型（不传 --model）", Hint = formModel == "" ? "✓" : "", Action = () => formModel = "" });
                    foreach (string mm in new[] { "sonnet", "opus", "haiku" }) { string mc = mm; ms.Add(new MenuOption { Label = ModelDisplayName(mc) + "（" + mc + "）", Hint = formModel == mc ? "✓" : "", Action = () => formModel = mc }); }
                }
                else
                {
                    ms.Add(new MenuOption { Label = "跟随 ~/.codex/config.toml（" + CodexDefaultModelLabel() + "）", Hint = formModel == "" ? "✓" : "", Action = () => formModel = "" });
                    string cm = CodexDefaultModelLabel();
                    if (cm != "config.toml 默认") ms.Add(new MenuOption { Label = cm, Hint = formModel == cm ? "✓" : "", Action = () => formModel = cm });
                }
                OpenMenu(mR, ms, "选择模型");
            });
            y += 58;

            RectangleF eR = new RectangleF(x, y, half, 50);
            DrawFormSelector(g, eR, "Effort 推理强度", formEffort, () =>
            {
                string[] efs = formAgent.Contains("Codex") ? new[] { "low", "medium", "high", "xhigh" } : new[] { "low", "medium", "high", "xhigh", "max" };
                OpenMenu(eR, efs.Select(ef => new MenuOption { Label = ef, Hint = formEffort == ef ? "✓" : "", Action = () => formEffort = ef }).ToList(), "推理强度");
            });
            RectangleF crR = new RectangleF(x + half + 14, y, half, 50);
            DrawFormSelector(g, crR, "Credit source 额度来源", formCredit, () =>
            {
                List<MenuOption> opts = new List<MenuOption>();
                foreach (string csrc in new[] { "Agent/Model 账号", "个人额度", "空间额度" })
                {
                    string cc = csrc;
                    bool dis = cc == "空间额度" && !eng.GetCurrentSpace().IsCollab;
                    opts.Add(new MenuOption { Label = cc, Hint = dis ? "仅协作空间" : (formCredit == cc ? "✓" : ""), Disabled = dis, Action = () => formCredit = cc });
                }
                OpenMenu(crR, opts, "三额度源（互不自动回退）");
            });
            y += 58;

            DrawFormSelector(g, new RectangleF(x, y, w, 46), "Workspace 工作目录（会话列表快速选择，或下方输入任意真实存在的本机路径）", Path.GetFileName(modalBoxes[4].Text.TrimEnd('\\')) + "  —  " + modalBoxes[4].Text, () =>
            {
                List<string> dirs = new List<string> { SeedData.DefaultWorkspacePath() };
                foreach (string wp in eng.State.WorkspacePaths) if (Directory.Exists(wp) && !dirs.Contains(wp)) dirs.Add(wp);
                OpenMenu(new RectangleF(x, y + 20, w, 20), dirs.Take(8).Select(d => new MenuOption { Label = new DirectoryInfo(d).Name, Hint = d, Action = () => { modalBoxes[4].Text = d; formWorkspace = new DirectoryInfo(d).Name; } }).ToList(), "选择已添加的工作目录");
            });
            y += 50;
            DrawInputFrame(g, new RectangleF(x, y, w, 28), modalBoxes[4].Focused);
            modalBoxShow[4] = true; modalBoxMulti[4] = false; modalBoxRects[4] = new RectangleF(x + 10, y + 5, w - 20, 18); modalBoxCues[4] = "本机真实目录路径（如 D:\\Projects\\app）";
            y += 33;

            Kit.Text(g, "会话标题（留空自动生成）", new RectangleF(x, y, w - 220, 20), Theme.F(7.8f), Theme.Sub);
            Kit.Text(g, "权限模式：" + (formAgent.Contains("Codex") ? "Codex 沙箱 workspace-write" : "Claude 逐工具权限确认"), new RectangleF(x + w - 240, y, 240, 20), Theme.F(7.2f, FontStyle.Bold), Theme.Dim, StringAlignment.Far);
            y += 20;
            DrawInputFrame(g, new RectangleF(x, y, w, 28), modalBoxes[2].Focused);
            modalBoxShow[2] = true; modalBoxMulti[2] = false; modalBoxRects[2] = new RectangleF(x + 10, y + 5, w - 20, 18); modalBoxCues[2] = "例如：重构登录模块 / 分析项目结构";
            y += 33;

            Kit.Text(g, "第一条提示词 Prompt（可选！留空则不启动模型）", new RectangleF(x, y, w, 20), Theme.F(7.8f, FontStyle.Bold), Theme.Sub);
            y += 21;
            DrawInputFrame(g, new RectangleF(x, y, w, Math.Max(36, r.Bottom - 54 - y)), modalBoxes[3].Focused);
            modalBoxShow[3] = true; modalBoxMulti[3] = true; modalBoxRects[3] = new RectangleF(x + 10, y + 5, w - 20, Math.Max(26, r.Bottom - 64 - y)); modalBoxCues[3] = "输入你想让 Agent 做的第一件事；也可以留空，创建后在窗格里慢慢输入…（Enter 换行，点下方按钮启动）";

            float by = r.Bottom - 40;
            RectangleF bg1 = new RectangleF(x, by, 190, 34);
            Gfx.Button(g, bg1, "仅创建空白会话（不发 Prompt）", Theme.F(8.2f), "normal", Hov(bg1), false);
            RegHit(bg1, "new-sess-queue-only", () => CreateSessionFromModal(false));

            RectangleF bc = new RectangleF(r.Right - 190, by, 190, 34);
            Gfx.Button(g, bc, "创建并启动会话 →", Theme.F(9f, FontStyle.Bold), "primary", Hov(bc), false);
            RegHit(bc, "new-sess-create", () => CreateSessionFromModal(true));
        }

        public bool formUseWorktree = true;

        private void CreateSessionFromModal(bool runPrompt)
        {
            string wsPath = modalBoxes[4].Text.Trim();
            if (string.IsNullOrEmpty(wsPath) || !Directory.Exists(wsPath)) wsPath = SeedData.DefaultWorkspacePath();
            string title = string.IsNullOrWhiteSpace(modalBoxes[2].Text) ? "" : modalBoxes[2].Text.Trim();
            string prompt = modalBoxes[3].Text.Trim();
            if (title == "") title = prompt.Length > 0 ? (prompt.Length > 18 ? prompt.Substring(0, 18) + "…" : prompt) : "New session";
            if (formAgent != "Claude Code" && formAgent != "Codex") formAgent = "Claude Code";

            // 创建时不传 startImmediately，先设好模型/Effort/额度快照，再统一走 SendToSession
            Session s = eng.CreateSession(title, formAgent, formModel, wsPath, "", false, "", "", "", false);
            s.Effort = formEffort;
            s.CreditSource = formCredit;
            s.Model = formModel;
            s.RuntimeMode = "本机 CLI";
            s.UseWorktree = false;
            eng.Save();

            int target = Math.Min(CurGroup.FocusedSlot, LayoutSlotCount(CurGroup.Layout) - 1);
            CurGroup.Slots[target].Current = s.Id;
            CurGroup.FocusedSlot = target;
            page = "sessions";

            if (runPrompt && prompt.Length > 0)
            {
                eng.SendToSession(s, prompt);
                Toast("已创建并发送首条 Prompt 到「" + s.Title + "」（" + s.Agent + " · " + ModelDisplayName(s.Model) + "）。");
            }
            else if (prompt.Length > 0)
            {
                EnsureShellTextBoxes();
                // 将 Prompt 放入该槽位输入框草稿，等用户确认后按 Enter 发送
                promptBoxes[target].Text = prompt;
                Toast("已创建会话；Prompt 已作为草稿放入输入框，确认后按 Enter 才发送（未运行、未计费）。");
            }
            else
            {
                Toast("已创建空白会话「" + s.Title + "」并放入舞台（未发送任何请求）。");
            }
            initializedModalTag = "";
            modalBoxes[2].Clear(); modalBoxes[3].Clear();
            CloseTransient();
        }

        // ---------- Modal: Dispatch to specific assistant ----------
        private void DrawDispatchAssistantBody(Graphics g, RectangleF r)
        {
            Assistant a = eng.GetAssistant(pendingAssignAssistantId);
            if (a == null) { CloseTransient(); return; }
            float y = r.Y;
            Kit.FillRR(g, new RectangleF(r.X, y, r.Width, 72), 8, Theme.CardSoft);
            Kit.Avatar(g, new RectangleF(r.X + 12, y + 14, 44, 44), a.Name, a.AccentColor, true);
            Kit.Text(g, a.Name + "  " + a.Handle, new RectangleF(r.X + 68, y + 8, r.Width - 80, 28), Theme.F(11f, FontStyle.Bold), Theme.Ink);
            Kit.Text(g, a.Agent + " · " + (string.IsNullOrEmpty(a.Model) ? (a.Agent.Contains("Codex") ? CodexDefaultModelLabel() : "默认模型") : a.Model) + " · " + a.Effort, new RectangleF(r.X + 68, y + 36, r.Width - 80, 24), Theme.F(8.4f), Theme.Sub);
            y += 86;
            Kit.Text(g, a.Job, new RectangleF(r.X + 4, y, r.Width - 8, 40), Theme.F(8.4f), Theme.Sub, StringAlignment.Near, StringAlignment.Near, true);
            y += 50;

            Kit.Text(g, "交给 TA 的工作（会开启一条独立会话，并记入「助手工作项」）", new RectangleF(r.X, y, r.Width, 24), Theme.F(8.8f, FontStyle.Bold), Theme.Ink);
            y += 28;
            DrawInputFrame(g, new RectangleF(r.X, y, r.Width, 72), modalBoxes[2].Focused);
            modalBoxShow[2] = true; modalBoxRects[2] = new RectangleF(r.X + 12, y + 10, r.Width - 24, 52); modalBoxCues[2] = "例如：帮我审查并修复这个模块的所有空引用风险…";
            modalBoxMulti[2] = true;

            float by = r.Bottom - 44;
            RectangleF go = new RectangleF(r.Right - 176, by, 176, 36);
            Gfx.Button(g, go, "派给 TA 并启动 →", Theme.F(9f, FontStyle.Bold), "primary", Hov(go), false);
            RegHit(go, "dispatch-go", () =>
            {
                string prompt = modalBoxes[2].Text.Trim();
                if (string.IsNullOrEmpty(prompt)) { Toast("请先填写要交给 TA 的工作内容"); return; }
                // Create dedicated work item + session via Engine HandToBot with @handle mention or direct CreateSession
                Session s = eng.CreateSession(prompt.Length > 20 ? prompt.Substring(0, 20) : prompt, a.Agent, a.Model, formWorkspace, prompt, true, a.Id, "", "c0");
                s.AssistantId = a.Id;
                WorkItem wi = new WorkItem { Id = "w-" + Guid.NewGuid().ToString("N").Substring(0, 6), Title = prompt.Length > 28 ? prompt.Substring(0, 27) + "…" : prompt, Goal = "定向指派 · " + a.Name, State = "Running", Assignees = new List<string> { a.Name }, SessionIds = new List<string> { s.Id }, Progress = 8, CreatedBy = "你", TimeText = DateTime.Now.ToString("HH:mm") };
                eng.State.WorkItems.Insert(0, wi);
                s.WorkItemId = wi.Id;
                s.IsAssistantWork = true;
                eng.Save();
                modalBoxes[2].Clear(); modalBoxMulti[2] = false;
                CloseTransient();
                SelectSessionInStage(s.Id);
                Toast($"已把任务交给「{a.Name}」，已开启专属会话并记入工作项");
            });
            RectangleF cancel = new RectangleF(go.X - 100, by, 90, 36);
            Gfx.Button(g, cancel, "取消", Theme.F(9f), "normal", Hov(cancel), false);
            RegHit(cancel, "dispatch-cancel", () => { modalBoxes[2].Clear(); modalBoxMulti[2] = false; CloseTransient(); });
        }

        // ---------- Modal: Edit assistant settings ----------
        private void DrawEditAssistantBody(Graphics g, RectangleF r)
        {
            Assistant a = eng.GetAssistant(pendingAssignAssistantId);
            if (a == null) { CloseTransient(); return; }
            float y = r.Y;
            Kit.Text(g, a.Name + " (" + a.Handle + ")", new RectangleF(r.X, y, r.Width, 30), Theme.F(13f, FontStyle.Bold), Theme.Ink);
            y += 40;
            Kit.Text(g, "Model 模型", new RectangleF(r.X, y, r.Width, 22), Theme.F(8.5f, FontStyle.Bold), Theme.Sub);
            RectangleF mSel = new RectangleF(r.X, y + 24, r.Width, 32);
            DrawFormSelector(g, mSel, "", a.Agent + " · " + ModelDisplayName(a.Model), () =>
            {
                string[] ms = a.Agent.Contains("Codex") ? new[] { "", CodexDefaultModelLabel() }.Where(x => !string.IsNullOrEmpty(x) || x == "").Distinct().ToArray() : new[] { "", "sonnet", "opus", "haiku" };
                OpenMenu(mSel, ms.Select(m => new MenuOption { Label = string.IsNullOrEmpty(m) ? "默认模型（config/CLI 默认）" : ModelDisplayName(m), Hint = a.Model == m ? "✓" : "", Action = () => { a.Model = m; } }).ToList(), "选择真实模型参数");
            });
            y += 66;
            float half = (r.Width - 12) / 2f;
            DrawFormSelector(g, new RectangleF(r.X, y, half, 52), "Effort 推理强度", a.Effort, () => OpenMenu(new RectangleF(r.X, y + 20, half, 20), new[] { "low", "medium", "high", "xhigh" }.Select(e => new MenuOption { Label = e, Hint = a.Effort == e ? "✓" : "", Action = () => a.Effort = e }).ToList(), "推理强度"));
            RectangleF crR = new RectangleF(r.X + half + 12, y, half, 52);
            DrawFormSelector(g, crR, "Credit source 额度来源", a.CreditSource, () => OpenMenu(crR, new[] { "Agent/Model 账号", "个人额度", "空间额度" }.Select(c => new MenuOption { Label = c, Hint = a.CreditSource == c ? "✓" : "", Action = () => a.CreditSource = c }).ToList(), "额度来源"));
            y += 62;
            Kit.Text(g, "一句话职责（Job）—— 对它说「从现在起……」也可以修改", new RectangleF(r.X, y, r.Width, 22), Theme.F(8.3f), Theme.Sub);
            y += 24;
            DrawInputFrame(g, new RectangleF(r.X, y, r.Width, 52), modalBoxes[2].Focused);
            if (initializedModalTag != "editAssistant:" + a.Id) { modalBoxes[2].Text = a.Job; initializedModalTag = "editAssistant:" + a.Id; }
            modalBoxShow[2] = true; modalBoxMulti[2] = true; modalBoxRects[2] = new RectangleF(r.X + 10, y + 6, r.Width - 20, 38); modalBoxCues[2] = "职责描述";

            float by = r.Bottom - 44;
            RectangleF save = new RectangleF(r.Right - 120, by, 120, 36);
            Gfx.Button(g, save, "保存设置", Theme.F(9f, FontStyle.Bold), "primary", Hov(save), false);
            RegHit(save, "edit-as-save", () =>
            {
                if (!string.IsNullOrWhiteSpace(modalBoxes[2].Text)) a.Job = modalBoxes[2].Text.Trim();
                eng.Save(); modalBoxes[2].Clear(); CloseTransient(); Toast("已保存「" + a.Name + "」的设置");
            });
        }

        // ---------- Modal: New Automation ----------
        private void DrawNewAutomationBody(Graphics g, RectangleF r)
        {
            float y = r.Y;
            Kit.Text(g, "到点自动启动独立会话执行；定时任务保存在当前 Host（" + eng.CurrentSpace.Name + "）上。", new RectangleF(r.X, y, r.Width, 24), Theme.F(8.5f), Theme.Sub);
            y += 32;
            Kit.Text(g, "任务名称", new RectangleF(r.X, y, r.Width, 22), Theme.F(8.5f, FontStyle.Bold), Theme.Ink);
            y += 25;
            DrawInputFrame(g, new RectangleF(r.X, y, r.Width, 30), modalBoxes[2].Focused);
            modalBoxShow[2] = true; modalBoxRects[2] = new RectangleF(r.X + 10, y + 5, r.Width - 20, 20); modalBoxCues[2] = "例如：每日 Git 变更简报";
            y += 40;
            Kit.Text(g, "定时周期", new RectangleF(r.X, y, r.Width, 22), Theme.F(8.5f, FontStyle.Bold), Theme.Ink);
            y += 25;
            DrawFormSelector(g, new RectangleF(r.X, y, r.Width, 48), "", formSchedule, () => OpenMenu(new RectangleF(r.X, y, r.Width, 20), new[] { "每天 09:00", "工作日 09:00", "每 1 小时", "每周一 09:00", "每天 18:00" }.Select(s => new MenuOption { Label = s, Hint = formSchedule == s ? "✓" : "", Action = () => formSchedule = s }).ToList(), "选择定时周期"));
            y += 58;
            Kit.Text(g, "提示词 Prompt（到点自动发给 Agent 执行）", new RectangleF(r.X, y, r.Width, 22), Theme.F(8.5f, FontStyle.Bold), Theme.Ink);
            y += 25;
            DrawInputFrame(g, new RectangleF(r.X, y, r.Width, 44), modalBoxes[3].Focused);
            modalBoxShow[3] = true; modalBoxRects[3] = new RectangleF(r.X + 10, y + 6, r.Width - 20, 30); modalBoxCues[3] = "例如：汇总过去 24 小时工作区的改动，生成 5 句话简报存入资料库";

            float by = r.Bottom - 44;
            RectangleF create = new RectangleF(r.Right - 120, by, 120, 36);
            Gfx.Button(g, create, "创建自动化", Theme.F(9f, FontStyle.Bold), "primary", Hov(create), false);
            RegHit(create, "new-au-create", CreateAutomationFromModal);
        }

        private void CreateAutomationFromModal()
        {
            string nm = string.IsNullOrWhiteSpace(modalBoxes[2].Text) ? "新定时任务" : modalBoxes[2].Text.Trim();
            string pr = string.IsNullOrWhiteSpace(modalBoxes[3].Text) ? "汇总当前工作区状态并输出简报。" : modalBoxes[3].Text.Trim();
            eng.State.Automations.Insert(0, new Automation { Id = "au-" + Guid.NewGuid().ToString("N").Substring(0, 6), Name = nm, Prompt = pr, Schedule = formSchedule, Enabled = true, LastRun = "尚未运行", NextRun = formSchedule, RunCount = 0, Agent = "Claude Code" });
            eng.Save();
            modalBoxes[2].Clear(); modalBoxes[3].Clear();
            CloseTransient();
            page = "automations";
            Toast($"自动化「{nm}」已创建（{formSchedule}）");
        }

        // ---------- Modal: Usage & Credit ----------
        private void DrawUsageBody(Graphics g, RectangleF r)
        {
            SpaceInfo sp = eng.GetCurrentSpace();
            float y = r.Y;
            Kit.Text(g, "三额度源（官方规则：额度互不自动回退，用量按你选的来源结算）", new RectangleF(r.X, y, r.Width, 26), Theme.F(10f, FontStyle.Bold), Theme.Ink);
            y += 32;

            string[] names = { "Agent/Model 账号", "个人额度", "空间额度" };
            string[] subs = {
                "默认推荐：直接使用你本机已登录的 Claude 订阅 / OpenAI ChatGPT 或 API Key，BTX 不加收任何模型费。",
                "个人 BTX 托管额度池（与空间池分开，不自动跨池扣费）。",
                "空间成员共享的额度池（仅协作空间可用，由空间管理员配置）。"
            };
            for (int i = 0; i < 3; i++)
            {
                string src = names[i];
                RectangleF card = new RectangleF(r.X, y, r.Width, 66);
                bool sel = (sp.DefaultCreditSource ?? "Agent/Model 账号") == src;
                Kit.FillRR(g, card, 8, sel ? Theme.CardSoft : Theme.Panel);
                Kit.DrawRR(g, card, 8, sel ? Theme.Accent : Theme.Border, sel ? 1.6f : 1f);
                Kit.Text(g, src, new RectangleF(card.X + 14, card.Y + 6, 190, 26), Theme.F(9.4f, FontStyle.Bold), sel ? Theme.Accent : Theme.Ink);
                Kit.Text(g, subs[i], new RectangleF(card.X + 14, card.Y + 31, card.Width - 150, 32), Theme.F(7.6f), Theme.Sub, StringAlignment.Near, StringAlignment.Near, true);
                RectangleF b = new RectangleF(card.Right - 118, card.Y + 18, 104, 30);
                Gfx.Button(g, b, sel ? "当前默认 ✓" : "设为空间默认", Theme.F(7.8f, FontStyle.Bold), sel ? "flat" : "primary", Hov(b), false);
                RegHit(b, "usage-src-" + i, () =>
                {
                    if (src == "空间额度" && !sp.IsCollab) { Toast("空间额度仅协作空间可用（可在 Space settings 开启协作空间）。"); return; }
                    sp.DefaultCreditSource = src;
                    eng.Save();
                    Toast("当前空间默认额度来源已设为：" + src + "（三额度源不自动回退）");
                });
                y += 74;
            }

            y += 8;
            List<Session> vis = eng.VisibleSessions().Where(s => !s.Archived).ToList();
            double sumReal = vis.Sum(s => s.RealCostUsd);
            long sumTok = vis.Sum(s => (long)Math.Max(0, s.TokensUsed));
            RectangleF box = new RectangleF(r.X, y, r.Width, 74);
            Kit.FillRR(g, box, 8, Theme.PanelAlt);
            Kit.Text(g, "当前空间真实统计（本机 CLI 实报实销）", new RectangleF(box.X + 14, box.Y + 8, box.Width - 28, 24), Theme.F(8.6f, FontStyle.Bold), Theme.Ink);
            Kit.Text(g, "Claude JSON result 回传累计费用：$" + sumReal.ToString("0.0000") + "    ·    会话记录 Token 累计：" + sumTok.ToString("N0") + "（Codex 未回传金额时如实计 $0，不做假数）", new RectangleF(box.X + 14, box.Y + 34, box.Width - 28, 32), Theme.F(7.8f), Theme.Sub, StringAlignment.Near, StringAlignment.Near, true);
            y += 88;

            Kit.Text(g, "单轮费用安全上限 MaxBudgetPerTurnUsd（仅对支持 --max-budget-usd 的 Claude CLI 生效，防止失控）", new RectangleF(r.X, y, r.Width, 24), Theme.F(8f, FontStyle.Bold), Theme.Sub);
            y += 28;
            double[] budgets = { 0.3, 0.5, 1.0, 3.0 };
            for (int i = 0; i < budgets.Length; i++)
            {
                double bv = budgets[i];
                RectangleF bb = new RectangleF(r.X + i * ((r.Width - 24) / 4f + 8), y, (r.Width - 24) / 4f, 32);
                bool on = Math.Abs(eng.State.MaxBudgetPerTurnUsd - bv) < 0.01;
                Gfx.Button(g, bb, "$" + bv.ToString("0.0"), Theme.F(8.6f, FontStyle.Bold), on ? "primary" : "normal", Hov(bb), false);
                RegHit(bb, "budget-btn-" + i, () => { eng.State.MaxBudgetPerTurnUsd = bv; eng.Save(); Toast("已设置单轮 Claude CLI 预算上限为 $" + bv.ToString("0.0")); });
            }

            RectangleF closeB = new RectangleF(r.Right - 120, r.Bottom - 36, 120, 32);
            Gfx.Button(g, closeB, "关闭", Theme.F(8.8f, FontStyle.Bold), "normal", Hov(closeB), false);
            RegHit(closeB, "usage-close", CloseTransient);
        }

        // ---------- Modal: Settings ----------
        private void DrawSettingsBody(Graphics g, RectangleF r)
        {
            float y = r.Y;
            // Interface skeleton selector: New vs Classic (same Mira logic, dual skin)
            Kit.Text(g, "界面骨架 Interface（Mira 逻辑，双风格外壳自由切换）", new RectangleF(r.X, y, r.Width, 24), Theme.F(9.6f, FontStyle.Bold), Theme.Ink);
            y += 28;
            RectangleF nCard = new RectangleF(r.X, y, (r.Width - 12) / 2f, 68);
            RectangleF cCard = new RectangleF(nCard.Right + 12, y, (r.Width - 12) / 2f, 68);
            bool isNew = eng.State.InterfaceMode != "Classic";
            DrawSkinCardBtn(g, nCard, "新版 New 界面", "左轨空间图标+7页+底部圆头像菜单；右栏 Bot+底部沉底4项", isNew, () => SwitchInterface("New"));
            DrawSkinCardBtn(g, cCard, "经典 Classic 界面", "左侧等你处理/置顶/工作区+左下账号卡；最右经典工具条", !isNew, () => SwitchInterface("Classic"));
            y += 80;

            Kit.Text(g, "Windows 材质与主题（Win7 Aero 玻璃 / Win8 Metro 扁平）", new RectangleF(r.X, y, r.Width, 24), Theme.F(9.4f, FontStyle.Bold), Theme.Ink);
            y += 28;
            string[] skins = { "Aero 暖白", "Aero 暗夜玻璃", "Metro 纯色磁贴" };
            for (int i = 0; i < 3; i++)
            {
                RectangleF sr = new RectangleF(r.X + i * ((r.Width - 16) / 3f + 8), y, (r.Width - 16) / 3f, 36);
                SkinMode sm = (SkinMode)i;
                bool on = (int)Theme.Skin == i;
                Gfx.Button(g, sr, skins[i], Theme.F(8.4f, FontStyle.Bold), on ? "primary" : "normal", Hov(sr), false);
                RegHit(sr, "set-skin-" + i, () => SetSkin(sm));
            }
            y += 48;

            Kit.Text(g, "强调色 Accent", new RectangleF(r.X, y, r.Width, 22), Theme.F(8.8f, FontStyle.Bold), Theme.Sub);
            y += 26;
            Color[] accents = { Color.FromArgb(24, 104, 210), Color.FromArgb(0, 132, 124), Color.FromArgb(196, 78, 32), Color.FromArgb(122, 62, 190), Color.FromArgb(210, 52, 72) };
            string[] anames = { "经典蓝", "青绿", "日落橙", "极光紫", "Metro 红" };
            for (int i = 0; i < accents.Length; i++)
            {
                RectangleF ar = new RectangleF(r.X + i * 62, y, 48, 28);
                Kit.FillRR(g, ar, 5, accents[i]);
                if (Theme.AccentName == anames[i]) Kit.DrawRR(g, ar, 5, Color.Black, 2f);
                Color ac = accents[i]; string an = anames[i];
                RegHit(ar, "acc-" + i, () => SetAccent(ac, an), "设为" + an + "强调色");
            }
            y += 42;

            Kit.Text(g, "本机数据目录与并发槽（真实约束同时运行的 CLI 进程数）", new RectangleF(r.X, y, r.Width, 24), Theme.F(8.6f, FontStyle.Bold), Theme.Ink);
            y += 26;
            Kit.Text(g, "数据目录：%USERPROFILE%\\.btx\\   ·   并发槽上限：" + eng.State.SessionsLimit, new RectangleF(r.X, y, r.Width - 150, 26), Theme.F(8f), Theme.Sub);
            RectangleF slotB = new RectangleF(r.Right - 138, y - 2, 138, 28);
            Gfx.Button(g, slotB, "调整并发槽…", Theme.F(8f), "normal", Hov(slotB), false);
            RegHit(slotB, "set-slots", () =>
            {
                List<MenuOption> opts = new List<MenuOption>();
                foreach (int lim in new[] { 1, 2, 4, 6 }) { int l = lim; opts.Add(new MenuOption { Label = l + " 个并发会话", Hint = eng.State.SessionsLimit == l ? "✓" : "", Action = () => { eng.State.SessionsLimit = l; eng.Save(); } }); }
                OpenMenu(slotB, opts, "Sessions 并发上限");
            });
            y += 38;

            RectangleF bImport = new RectangleF(r.X, y, 200, 32);
            Gfx.Button(g, bImport, "导入本机 CLI 历史…", Theme.F(8.2f), "normal", Hov(bImport), false);
            RegHit(bImport, "set-import", OpenImportCliModal);
            RectangleF bReset = new RectangleF(bImport.Right + 12, y, 200, 32);
            Gfx.Button(g, bReset, "重置出厂演示数据…", Theme.F(8.2f), "normal", Hov(bReset), false);
            RegHit(bReset, "set-reset", () => { modal = "confirmReset"; });

            RectangleF closeB = new RectangleF(r.Right - 110, r.Bottom - 34, 110, 32);
            Gfx.Button(g, closeB, "完成", Theme.F(8.6f, FontStyle.Bold), "primary", Hov(closeB), false);
            RegHit(closeB, "set-close", CloseTransient);
        }

        private void DrawSkinCardBtn(Graphics g, RectangleF r, string title, string sub, bool on, Action click)
        {
            Kit.FillRR(g, r, 8, on ? Theme.CardSoft : Theme.PanelAlt);
            Kit.DrawRR(g, r, 8, on ? Theme.Accent : Theme.Border, on ? 1.8f : 1f);
            Kit.Text(g, (on ? "✓ " : "") + title, new RectangleF(r.X + 12, r.Y + 6, r.Width - 20, 24), Theme.F(9f, FontStyle.Bold), on ? Theme.Accent : Theme.Ink);
            Kit.Text(g, sub, new RectangleF(r.X + 12, r.Y + 30, r.Width - 20, 34), Theme.F(7.2f), Theme.Sub, StringAlignment.Near, StringAlignment.Near, true);
            RegHit(r, "iface-card-" + title, click);
        }

        // ---------- Modal: Shortcut & Logic Guide ----------
        private void DrawShortcutHelpBody(Graphics g, RectangleF r)
        {
            List<ShortcutEntry> entries = ShortcutCatalog.Entries;
            int half = (entries.Count + 1) / 2;
            float colW = (r.Width - 20) / 2f;
            for (int i = 0; i < entries.Count; i++)
            {
                int col = i < half ? 0 : 1;
                int row = i < half ? i : i - half;
                float cx = r.X + col * (colW + 20);
                float cy = r.Y + row * 33;
                ShortcutEntry se = entries[i];
                RectangleF rowR = new RectangleF(cx, cy, colW, 28);
                Kit.FillRR(g, rowR, 4, i % 2 == 0 ? Theme.PanelAlt : Theme.Panel);
                Kit.FillRR(g, new RectangleF(rowR.X + 6, rowR.Y + 3, 112, 22), 4, Theme.Panel);
                Kit.DrawRR(g, new RectangleF(rowR.X + 6, rowR.Y + 3, 112, 22), 4, Theme.Border, 1f);
                Kit.Text(g, se.KeyText, new RectangleF(rowR.X + 6, rowR.Y + 3, 112, 22), Theme.F(7.6f, FontStyle.Bold), Theme.Accent, StringAlignment.Center);
                Kit.Text(g, se.Description, new RectangleF(rowR.X + 124, rowR.Y, rowR.Width - 130, rowR.Height), Theme.F(7.6f), Theme.Ink, StringAlignment.Near, StringAlignment.Center, false, true);
            }

            float ny = r.Y + ((half + 1) * 33) + 6;
            RectangleF noteR = new RectangleF(r.X, ny, r.Width, Math.Max(50, r.Bottom - ny));
            Kit.FillRR(g, noteR, 6, Theme.CardSoft);
            Kit.DrawRR(g, noteR, 6, Theme.BorderSoft, 1f);
            Kit.Text(g, "唯一数据源：ShortcutCatalog（程序行为与本帮助表完全一致）。Esc 或 F1 随时打开/关闭说明。\n重要保留键承诺：Ctrl+C / Ctrl+V / Ctrl+X / Ctrl+A / Ctrl+Z / Ctrl+Y 永远是原生文本编辑键，BTX 绝不拦截（Charms 栏使用 F8 或键盘菜单键）。\n输入框编辑：Enter 发送，Shift+Enter 换行；运行中可用 Steer 插队打断当前轮，或用 Stop 按钮中断。", new RectangleF(noteR.X + 12, noteR.Y + 6, noteR.Width - 24, noteR.Height - 10), Theme.F(7.8f), Theme.Sub, StringAlignment.Near, StringAlignment.Near, true);
        }

        // ---------- Modal: About ----------
        private void DrawAboutBody(Graphics g, RectangleF r)
        {
            Gfx.Mascot(g, new RectangleF(r.X + r.Width / 2 - 42, r.Y + 4, 84, 82), "idle");
            Kit.Text(g, "BTX · 第一代", new RectangleF(r.X, r.Y + 92, r.Width, 38), Theme.FL(22f, FontStyle.Bold), Theme.Ink, StringAlignment.Center);
            Kit.Text(g, "多智能体并行协作工作台  v1.0.0", new RectangleF(r.X, r.Y + 130, r.Width, 26), Theme.F(10f, FontStyle.Bold), Theme.Accent, StringAlignment.Center);
            RectangleF desc = new RectangleF(r.X + 16, r.Y + 168, r.Width - 32, 124);
            Kit.FillRR(g, desc, 6, Theme.CardSoft);
            Kit.Text(g, "· 产品逻辑参考 Mira（mira.pro）：BTX Bot 派单 + 并行 Sessions 双模式，\n  Group / Tile / Tabs 三层窗格、工作项、资料库、自动化、助手市场。\n· 视觉融合 Mira 暖米白与钴蓝识别，以及 Windows 7 Aero 玻璃与\n  Windows 8 Metro 动态磁贴 / 开始屏 / 超级按钮。\n· 原生 C# WinForms 编译为单文件 EXE，兼容 Windows 7 SP1 至 Windows 11。",
                new RectangleF(desc.X + 14, desc.Y + 6, desc.Width - 28, desc.Height - 12), Theme.F(8.3f), Theme.Ink, StringAlignment.Near, StringAlignment.Near, true);
            Kit.Text(g, "Your data stays yours.  默认演示沙盒安全运行，不消耗真实额度。", new RectangleF(r.X, desc.Bottom + 10, r.Width, 26), Theme.F(8.4f, FontStyle.Bold), Theme.MetroTeal, StringAlignment.Center);

            RectangleF metroB = new RectangleF(r.X + 44, r.Bottom - 44, 186, 36);
            Gfx.Button(g, metroB, "体验 Win8 开始屏 (F12)", Theme.F(8.8f, FontStyle.Bold), "normal", Hov(metroB), false);
            RegHit(metroB, "about-metro", () => { CloseTransient(); showMetro = true; });
            RectangleF okB = new RectangleF(r.Right - 150, r.Bottom - 44, 104, 36);
            Gfx.Button(g, okB, "关闭", Theme.F(9f, FontStyle.Bold), "primary", Hov(okB), false);
            RegHit(okB, "about-ok", CloseTransient);
        }

        // ---------------- Open New Session entry ----------------
        public void OpenNewSessionModalImpl()
        {
            CloseTransient();
            modal = "newSession";
            formUseWorktree = true;
            Invalidate();
        }

        private void SubmitModalDefaultImpl()
        {
            if (showPalette) return;
            if (charmsMode == "search") { modal = ""; return; } // live search already filters on keystroke
            if (showStart) return;
            if (modal == "newSession") CreateSessionFromModal(true);
            else if (modal == "importCli" || modal == "feedback" || modal == "agentsHub") { /* search / note boxes do not auto-close */ }
            else if (modal == "newAutomation") CreateAutomationFromModal();
            else if (modal == "editAssistant")
            {
                Assistant a = eng.GetAssistant(pendingAssignAssistantId);
                if (a != null && !string.IsNullOrWhiteSpace(modalBoxes[2].Text)) a.Job = modalBoxes[2].Text.Trim();
                eng.Save(); modalBoxes[2].Clear(); CloseTransient(); Toast("已保存助手设置");
            }
            else if (modal == "confirmCli") DoEnableCli();
            else if (modal == "") { if (page == "members" && membersTab == "new") CreateAssistantFromForm(); }
        }

        private void HandleModalMouseImpl(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            // Hit-test only overlay-owned RegHits (registered after overlayHitStart)
            for (int i = hitRegions.Count - 1; i >= overlayHitStart; i--)
            {
                HitRegion h = hitRegions[i];
                if (h.Enabled && h.Click != null && h.Rect.Contains(e.Location))
                {
                    h.Click();
                    Invalidate();
                    return;
                }
            }
            // Click outside modal dismisses it
            if (!modalOuterRect.Contains(e.Location)) CloseTransient();
            Invalidate();
        }

        private bool HandleOverlayMouseImpl(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left && e.Button != MouseButtons.Right) return false;

            if (showMetro)
            {
                for (int i = hitRegions.Count - 1; i >= overlayHitStart; i--)
                {
                    HitRegion h = hitRegions[i];
                    if (h.Enabled && h.Click != null && h.Rect.Contains(e.Location) && h.Id.StartsWith("metro"))
                    {
                        h.Click(); Invalidate(); return true;
                    }
                }
                // Clicking outside tiles on Metro background returns to desktop? Keep open like real Win8 (only Esc/start returns), except right click opens app bar hint
                if (e.Button == MouseButtons.Right) Toast("按 Esc 或点击底部「回到桌面」返回工作台");
                return true;
            }

            List<RectangleF> activeBoxes = new List<RectangleF>();
            if (showCalendar && overlayCalRect != RectangleF.Empty) activeBoxes.Add(overlayCalRect);
            if (showNotifications && overlayNotifRect != RectangleF.Empty) activeBoxes.Add(overlayNotifRect);
            if (showTurnIsland && overlayTurnRect != RectangleF.Empty) activeBoxes.Add(overlayTurnRect);
            if (showStart && overlayStartRect != RectangleF.Empty) activeBoxes.Add(overlayStartRect);
            if (charmsMode != "")
            {
                activeBoxes.Add(overlayCharmsBarRect);
                if (charmsMode != "start") activeBoxes.Add(overlayCharmsFlyRect);
            }
            if (showPalette && overlayPaletteRect != RectangleF.Empty) activeBoxes.Add(overlayPaletteRect);

            if (activeBoxes.Count == 0) return false;

            foreach (RectangleF box in activeBoxes)
            {
                if (box.Contains(e.Location))
                {
                    if (e.Button == MouseButtons.Left)
                    {
                        for (int i = hitRegions.Count - 1; i >= overlayHitStart; i--)
                        {
                            HitRegion h = hitRegions[i];
                            if (h.Enabled && h.Click != null && h.Rect.Contains(e.Location))
                            {
                                h.Click(); Invalidate(); return true;
                            }
                        }
                    }
                    return true;
                }
            }

            // Click outside all overlays: close them and consume click (standard OS behavior)
            showCalendar = showNotifications = showTurnIsland = showStart = showPalette = false;
            charmsMode = "";
            menuItems = null;
            Invalidate();
            return true;
        }

        private void PlaceModalBoxesImpl()
        {
            // Focus the right input box shortly after modal/palette/start opens
            for (int i = 0; i < modalBoxes.Length; i++)
            {
                TextBox b = modalBoxes[i];
                bool want = modalBoxShow[i];
                if (!want || rInvalid(modalBoxRects[i])) { if (b.Visible) b.Visible = false; continue; }

                // Strict ownership per overlay context:
                if (modal != "")
                {
                    // Modal uses boxes 2, 3, 4, 5
                    if (i < 2 || i > 5) { if (b.Visible) b.Visible = false; continue; }
                }
                else if (showPalette || showStart || charmsMode != "")
                {
                    // Search overlays use box 0 only
                    if (i != 0) { if (b.Visible) b.Visible = false; continue; }
                }
                else
                {
                    // Page-level form (e.g. New Assistant form uses 0 & 1): hide when any overlay is active
                    if (UiOverlayActive()) { if (b.Visible) b.Visible = false; continue; }
                }

                RectangleF r = Rectangle.Round(modalBoxRects[i]);
                b.Multiline = modalBoxMulti[i];
                b.AcceptsReturn = modalBoxMulti[i];
                if (charmsMode != "" && modal == "")
                {
                    b.BackColor = Color.FromArgb(54, 60, 74);
                    b.ForeColor = Color.White;
                }
                else
                {
                    b.BackColor = Theme.InputBg;
                    b.ForeColor = Theme.Ink;
                }
                if (b.Left != (int)r.X || b.Top != (int)r.Y || b.Width != (int)r.Width || b.Height != (int)r.Height)
                    b.SetBounds((int)r.X, (int)r.Y, (int)r.Width, (int)r.Height);
                if (b.UseSystemPasswordChar != modalBoxSecret[i]) b.UseSystemPasswordChar = modalBoxSecret[i];
                SetCue(b, modalBoxCues[i] ?? "");
                if (!b.Visible) b.Visible = true;

                // Auto-focus primary box once per overlay open
                string ctxKey = modal != "" ? "modal:" + modal : (showPalette ? "pal" : (showStart ? "start" : (charmsMode == "search" ? "cs" : "page")));
                if (initializedBoxContext != ctxKey)
                {
                    initializedBoxContext = ctxKey;
                    try { b.Focus(); } catch { }
                }
            }
        }

        private string initializedBoxContext = "";
        private bool rInvalid(RectangleF r) => r.Width < 24 || r.Height < 10;
    }
}
