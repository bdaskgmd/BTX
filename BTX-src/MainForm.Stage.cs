using System;
using System.Collections.Generic;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace BTX
{
    public partial class MainForm
    {
        private readonly HashSet<string> planExpanded = new HashSet<string>();
        public int docFontBump = 0;
        public bool suppressTooltips;

        public static SizeF WrapMeasure(Graphics g, string text, Font f, float width)
        {
            if (string.IsNullOrEmpty(text)) return new SizeF(0, f.Height);
            using (StringFormat sf = (StringFormat)StringFormat.GenericTypographic.Clone())
            {
                sf.FormatFlags = StringFormatFlags.LineLimit;
                sf.Trimming = StringTrimming.None;
                return g.MeasureString(text, f, new SizeF(Math.Max(20, width), 8000f), sf);
            }
        }

        // ---------------- Session stage (Groups -> Tiles -> Tabs) ----------------
        private void DrawSessionsStage(Graphics g, RectangleF r)
        {
            lastCenterRect = r;
            Kit.Paper(g, r);
            GroupModel gr = CurGroup;

            // Group strip
            RectangleF strip = new RectangleF(r.X, r.Y, r.Width, 42);
            if (!Theme.Flat) Kit.FillGrad(g, strip, 0, Theme.Dark ? Color.FromArgb(40, 46, 58) : Color.FromArgb(243, 248, 253), Theme.Dark ? Color.FromArgb(33, 38, 48) : Color.FromArgb(228, 238, 248));
            Kit.Line(g, r.X, strip.Bottom, r.Right, strip.Bottom, Theme.Border, 1f);

            float rx = r.Right - 10;
            string[,] layBtns = { { "grid", "2×2 四宫格" }, { "splitV", "上下 2×1 分屏" }, { "splitH", "左右 1×2 分屏" }, { "single", "单窗格 1×1" } };
            for (int i = 0; i < 4; i++)
            {
                RectangleF lr = new RectangleF(rx - 30, strip.Y + 8, 28, 26);
                bool on = gr.Layout == layBtns[i, 0];
                if (on) Kit.Win7Selection(g, lr, false); else if (Hov(lr)) Kit.Win7Selection(g, lr, true);
                Gfx.Icon(g, layBtns[i, 0] == "single" ? "monitor" : layBtns[i, 0], lr.X + 14, lr.Y + 13, 14, on ? Theme.Accent : Theme.Sub);
                string lm = layBtns[i, 0];
                RegHit(lr, "lay-" + lm, () => { CurGroup.Layout = lm; CurGroup.FocusedSlot = 0; }, layBtns[i, 1]);
                rx -= 33;
            }
            RectangleF termBtn = new RectangleF(rx - 84, strip.Y + 7, 80, 28);
            Gfx.Button(g, termBtn, "＞_ 终端", Theme.F(8.2f), "normal", Hov(termBtn), false);
            RegHit(termBtn, "open-term-pane", OpenTerminalInFocusedSlot, "在焦点窗格中启动真实本机 CMD 终端");
            rx = termBtn.X - 6;
            RectangleF newSessBtn = new RectangleF(rx - 80, strip.Y + 7, 80, 28);
            Gfx.Button(g, newSessBtn, "+ 会话", Theme.F(8.2f), "primary", Hov(newSessBtn), false);
            RegHit(newSessBtn, "stage-new-sess", () => OpenNewSessionModal(), "在焦点窗格新建并行会话");
            rx = newSessBtn.X - 6;
            RectangleF docBtn = new RectangleF(Math.Max(r.X + 420, rx - 112), strip.Y + 7, 112, 28);
            if (docBtn.Right < termBtn.X - 4 && docBtn.X > r.X + 160)
            {
                bool docOn = gr.DocumentStack != null;
                Gfx.Button(g, docBtn, docOn ? ("文档列(" + gr.DocumentStack.Items.Count + ")") : "＋共享文档", Theme.F(8f), docOn ? "flat" : "normal", Hov(docBtn), false);
                RegHit(docBtn, "stage-doc-col-btn", () =>
                {
                    if (gr.DocumentStack == null)
                    {
                        OpenAddDocToStackMenu(gr, new RectangleF(docBtn.X, docBtn.Bottom, docBtn.Width, docBtn.Height));
                    }
                    else
                    {
                        List<MenuOption> opts = new List<MenuOption>();
                        foreach (string did in gr.DocumentStack.Items.ToList())
                        {
                            LibraryItem li = eng.GetLibraryItem(did);
                            if (li == null) continue;
                            string lid = did;
                            opts.Add(new MenuOption { Label = li.Title, Icon = "file", Hint = gr.DocumentStack.Active >= 0 && gr.DocumentStack.Items[Math.Min(gr.DocumentStack.Active, gr.DocumentStack.Items.Count - 1)] == lid ? "✓ 当前" : "", Action = () => { gr.DocumentStack.Current = lid; } });
                        }
                        opts.Add(new MenuOption { Label = "添加文档到文档列…", Icon = "plus", Action = () => OpenAddDocToStackMenu(gr, new RectangleF(docBtn.X, docBtn.Bottom, docBtn.Width, docBtn.Height)) });
                        opts.Add(new MenuOption { Label = "关闭文档列（会话回满全宽）", Icon = "close", Action = () => { gr.DocumentStack = null; Toast("已关闭共享文档列，舞台会话自动回满宽度。"); } });
                        OpenMenu(new RectangleF(docBtn.X, docBtn.Bottom, docBtn.Width, docBtn.Height), opts, "共享文档 Tile 栈（本空间当前 Group 独立）");
                    }
                }, "舞台右侧共享文档列：同一文档只开一个 Tab，跨窗格复用，不占用会话 Tab 槽位");
            }

            float groupMaxRight = Math.Min(rx, docBtn.X) - 8;
            if (groupMaxRight < r.X + 140) groupMaxRight = rx - 8;

            float gx = r.X + 10;
            int hiddenGroups = 0;
            for (int i = 0; i < groups.Count; i++)
            {
                GroupModel gm = groups[i];
                float tw = Math.Min(142, Math.Max(96, Gfx.Measure(g, gm.Name, Theme.F(8.8f)).Width + 48));
                if (gx + tw > groupMaxRight) { hiddenGroups++; continue; }
                RectangleF tr = new RectangleF(gx, strip.Y + 6, tw, 30);
                bool on = i == activeGroup;
                if (on)
                {
                    Kit.FillGrad(g, tr, 6, Theme.Dark ? Color.FromArgb(58, 76, 110) : Color.White, Theme.Dark ? Color.FromArgb(44, 58, 86) : Color.FromArgb(237, 245, 254));
                    Kit.DrawRR(g, tr, 6, Theme.Accent, 1.2f);
                    Kit.Line(g, tr.X + 8, tr.Y + 3, tr.Right - 8, tr.Y + 3, Theme.Accent, 2.5f);
                }
                else if (Hov(tr)) Kit.Win7Selection(g, tr, true);

                Gfx.Icon(g, gm.Layout == "grid" ? "grid" : (gm.Layout == "single" ? "monitor" : "splitH"), tr.X + 15, tr.Y + 15, 13, on ? Theme.Accent : Theme.Sub);
                Kit.Text(g, gm.Name, new RectangleF(tr.X + 24, tr.Y, tr.Width - 42, tr.Height), Theme.F(8.4f, on ? FontStyle.Bold : FontStyle.Regular), on ? Theme.Ink : Theme.Sub);
                if (groups.Count > 1)
                {
                    RectangleF xR = new RectangleF(tr.Right - 19, tr.Y + 8, 15, 14);
                    Gfx.Icon(g, "close", xR.X + 8, xR.Y + 7, 9, Theme.Dim);
                    int gidx = i;
                    RegHit(xR, "grp-close-" + gidx, () => CloseGroup(gidx), "关闭此分组视图（会话继续在后台运行）");
                }
                int gi = i;
                RegHit(new RectangleF(tr.X, tr.Y, tr.Width - 20, tr.Height), "grp-tab-" + i, () => { activeGroup = gi; CloseTransient(); }, gm.Name + "（分组：每个场景保持独立窗格布局）");
                gx += tw + 6;
            }

            if (hiddenGroups > 0 && gx + 66 < groupMaxRight)
            {
                RectangleF moreG = new RectangleF(gx + 2, strip.Y + 9, 66, 24);
                Gfx.Button(g, moreG, "更多 ▾", Theme.F(8f), "normal", Hov(moreG), false);
                RegHit(moreG, "grp-more", () => OpenMenu(moreG, groups.Select((gm, idx) => new MenuOption { Label = gm.Name, Icon = "grid", Hint = idx == activeGroup ? "✓" : "", Action = () => activeGroup = idx }).ToList(), "切换分组 Group"));
                gx += 72;
            }
            if (gx + 28 < groupMaxRight)
            {
                RectangleF addGrp = new RectangleF(gx + 2, strip.Y + 9, 26, 24);
                Gfx.Button(g, addGrp, "+", Theme.F(11f, FontStyle.Bold), "normal", Hov(addGrp), false);
                RegHit(addGrp, "grp-add", AddNewGroup, "新建分组 Group（当前空间隔离）");
            }

            // Draw session slots inside session area; draw shared document column on the right of stage
            int count = LayoutSlotCount(gr.Layout);
            for (int i = 0; i < 4; i++) slotRects[i] = RectangleF.Empty;
            for (int i = 0; i < count; i++)
            {
                if (SlotRect(i, out RectangleF tr)) DrawSessionTile(g, i, gr, tr);
            }
            if (gr.DocumentStack != null && gr.DocumentStack.Items.Count > 0)
            {
                RectangleF docR = ComputeStageDocRect(r);
                DrawStageDocumentColumn(g, docR, gr);
            }
        }

        public bool SlotRectImpl(int i, out RectangleF r)
        {
            RectangleF area = ComputeStageSessionArea(lastCenterRect);
            float left = area.X + 6, right = area.Right - 6, top = area.Y + 4, bottom = area.Bottom - 6;
            float w = Math.Max(120, right - left), h = Math.Max(120, bottom - top);
            string lay = CurGroup.Layout;
            float gap = 8;
            if (lay == "single" || (i == 0 && LayoutSlotCount(lay) == 1)) r = new RectangleF(left, top, w, h);
            else if (lay == "splitH") { float cw = (w - gap) / 2; r = new RectangleF(left + Math.Min(1, i) * (cw + gap), top, cw, h); }
            else if (lay == "splitV") { float ch = (h - gap) / 2; r = new RectangleF(left, top + Math.Min(1, i) * (ch + gap), w, ch); }
            else { float cw = (w - gap) / 2, ch = (h - gap) / 2; int c = i % 2, row = i / 2; r = new RectangleF(left + c * (cw + gap), top + row * (ch + gap), cw, ch); }
            return true;
        }

        public string GetSlotScrollKeyImpl(int i)
        {
            GroupModel g = CurGroup;
            if (i >= 0 && i < g.Slots.Count) return g.GetIdAt(i);
            return "slot" + i;
        }

        private string ModelDisplayName(string m)
        {
            if (string.IsNullOrEmpty(m) || m == "默认模型") return "默认";
            switch (m)
            {
                case "sonnet": return "Sonnet";
                case "opus": return "Opus";
                case "haiku": return "Haiku";
                default: return m;
            }
        }

        private string CodexDefaultModelLabel()
        {
            try
            {
                string cfg = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex", "config.toml");
                if (File.Exists(cfg))
                {
                    foreach (string line in File.ReadAllLines(cfg))
                    {
                        string t = line.Trim();
                        if (t.StartsWith("model") && !t.StartsWith("model_") && t.Contains("="))
                        {
                            string v = t.Substring(t.IndexOf('=') + 1).Trim().Trim('"');
                            if (v.Length > 0) return v;
                        }
                    }
                }
            }
            catch { }
            return "config.toml 默认";
        }

        private void DrawSessionTile(Graphics g, int i, GroupModel gr, RectangleF r)
        {
            if (i < 0 || i >= gr.Slots.Count) return;
            TileSlot slot = gr.Slots[i];
            string curId = slot.Current;
            Session s = string.IsNullOrEmpty(curId) || curId.StartsWith("doc:") ? null : eng.GetSession(curId);

            // 规范化旧会话 SpaceId（null/空 视为本机默认空间），杜绝 null != "local" 误删窗格会话
            if (s != null && string.IsNullOrEmpty(s.SpaceId)) s.SpaceId = string.IsNullOrEmpty(gr.SpaceId) ? "local" : gr.SpaceId;
            string effGroupSp = string.IsNullOrEmpty(gr.SpaceId) ? "local" : gr.SpaceId;
            if (s != null && s.SpaceId != effGroupSp)
            {
                slot.Items.Remove(curId);
                slot.Active = 0;
                while (slot.Items.Count > 0)
                {
                    Session cand = eng.GetSession(slot.Current);
                    if (cand == null) { slot.Items.RemoveAt(slot.Active); continue; }
                    if (string.IsNullOrEmpty(cand.SpaceId)) cand.SpaceId = effGroupSp;
                    if (cand.SpaceId == effGroupSp) { s = cand; break; }
                    slot.Items.RemoveAt(slot.Active);
                }
                curId = slot.Current;
                s = string.IsNullOrEmpty(curId) ? null : eng.GetSession(curId);
                if (s != null && string.IsNullOrEmpty(s.SpaceId)) s.SpaceId = effGroupSp;
            }
            if (s == null)
            {
                DrawEmptySlotBody(g, i, gr, r, thdr: null);
                return;
            }

            bool focused = gr.FocusedSlot == i;
            bool compact = r.Width < 430 || r.Height < 470;
            Color tileBg = s != null && s.Kind == "terminal" ? Color.FromArgb(15, 23, 36) : Theme.Panel;
            Kit.FillRR(g, r, 7, tileBg);
            Kit.DrawRR(g, r, 7, focused ? Theme.Accent : Theme.Border, focused ? 1.6f : 1f);

            // ---------- 终端窗格（真实 cmd.exe）----------
            if (s != null && s.Kind == "terminal")
            {
                RectangleF hdr = new RectangleF(r.X, r.Y, r.Width, 36);
                Kit.FillRR(g, hdr, 6, Theme.PanelAlt);
                Gfx.Icon(g, "terminal", hdr.X + 18, hdr.Y + 18, 15, Theme.Accent);
                Kit.Text(g, s.Title + " · " + s.WorkspacePath, new RectangleF(hdr.X + 30, hdr.Y, hdr.Width - 70, 36), Theme.F(8.2f, FontStyle.Bold), Theme.Ink, StringAlignment.Near, StringAlignment.Center, false, true);
                RectangleF tx = new RectangleF(hdr.Right - 30, hdr.Y + 8, 22, 20);
                Gfx.Icon(g, "close", tx.X + 11, tx.Y + 10, 10, Theme.Dim);
                string termId = s.Id;
                RegHit(tx, "term-close-" + termId, () => { eng.CloseSessionTerminal(s); slot.Items.Remove(termId); }, "关闭终端进程并移除窗格标签");
                RegHit(new RectangleF(hdr.X, hdr.Y, hdr.Width - 34, hdr.Height), "term-focus-" + termId, () => gr.FocusedSlot = i, "聚焦此窗格");

                RectangleF bodyR = new RectangleF(r.X + 10, hdr.Bottom + 6, r.Width - 20, Math.Max(40, r.Bottom - hdr.Bottom - 84));
                Kit.Text(g, "本机命令提示符 · 工作目录 " + s.WorkspacePath, new RectangleF(bodyR.X, bodyR.Y, bodyR.Width, 20), Theme.Mono(7.6f), Color.FromArgb(120, 210, 170));
                float ty = bodyR.Y + 22;
                System.Drawing.Region oldC = g.Clip;
                g.SetClip(bodyR);
                foreach (TurnItem t in s.Turns)
                {
                    if (ty > bodyR.Bottom) break;
                    Color col = t.Kind == "user" ? Color.FromArgb(120, 224, 255) : (t.Tag == "err" || (t.Content ?? "").Contains("错误") ? Color.FromArgb(255, 150, 140) : Color.FromArgb(206, 224, 238));
                    string prefix = t.Kind == "user" ? "> " : "";
                    Kit.Text(g, prefix + t.Content, new RectangleF(bodyR.X, ty, bodyR.Width, 120), Theme.Mono(8f), col, StringAlignment.Near, StringAlignment.Near, true, true);
                    float th = WrapMeasure(g, prefix + t.Content, Theme.Mono(8f), bodyR.Width).Height + 6;
                    ty += Math.Max(18, th);
                }
                g.Clip = oldC;

                promptBoxVisible[i] = true;
                RectangleF pr = new RectangleF(r.X + 10, r.Bottom - 40, r.Width - 74, 30);
                promptBoxRects[i] = pr;
                promptBoxes[i].Tag = s.Id;
                promptBoxes[i].BackColor = Color.FromArgb(24, 34, 50);
                DrawInputFrame(g, pr, promptBoxes[i].Focused);
                RectangleF runB = new RectangleF(pr.Right + 8, pr.Y, 52, 30);
                Gfx.Button(g, runB, "执行", Theme.F(8.4f, FontStyle.Bold), "primary", Hov(runB), false);
                RegHit(runB, "term-run-" + termId, () => { string cmd = promptBoxes[i].Text; if (cmd.Trim().Length == 0) return; promptBoxes[i].Clear(); if (cmd.Trim().Equals("cls", StringComparison.OrdinalIgnoreCase)) { s.Turns.Clear(); eng.SendToSession(s, "cls"); } else eng.SendToSession(s, cmd); }, "在真实 cmd.exe 中执行该命令");
                return;
            }

            // ---------- 会话窗格 ----------
            // Header (36px)
            RectangleF thdr = new RectangleF(r.X, r.Y, r.Width, 36);
            if (!Theme.Flat) Kit.FillGrad(g, thdr, 0, Theme.Panel, Theme.CardSoft);
            else Kit.FillRR(g, thdr, 6, Theme.PanelAlt);
            if (s == null)
            {
                DrawEmptySlotBody(g, i, gr, r, thdr);
                return;
            }

            RectangleF dotR = new RectangleF(thdr.X + 12, thdr.Y + 12, 12, 12);
            Color sc = Theme.StateColor(s.State);
            using (SolidBrush sb = new SolidBrush(sc)) g.FillEllipse(sb, dotR.X, dotR.Y, 9, 9);
            Kit.Text(g, s.Title, new RectangleF(thdr.X + 28, thdr.Y, Math.Max(80, thdr.Width - (compact ? 150 : 260)), 36), Theme.F(9.2f, FontStyle.Bold), Theme.Ink, StringAlignment.Near, StringAlignment.Center, false, true);
            string sidCap = s.Id;
            RegHit(thdr, "tile-hdr-focus-" + i, () => { gr.FocusedSlot = i; }, "点击聚焦第 " + (i + 1) + " 窗格（Alt+" + (i + 1) + "）", () => OpenSessionContextMenu(s, thdr));

            if (!compact)
            {
                string costStr = s.RealCostUsd > 0 ? "$" + s.RealCostUsd.ToString("0.0000") : "";
                if (s.LocalTurnActive) costStr = (string.IsNullOrEmpty(costStr) ? "" : costStr + " · ") + "运行中";
                if (costStr != "") Kit.Text(g, costStr, new RectangleF(thdr.Right - 168, thdr.Y, 92, 36), Theme.F(7.6f, FontStyle.Bold), s.LocalTurnActive ? Theme.Accent : Theme.Dim, StringAlignment.Far);
                RectangleF mCapsule = new RectangleF(thdr.Right - 156, thdr.Y + 8, 84, 20);
                Gfx.Pill(g, mCapsule.X, mCapsule.Y, s.Agent.Contains("Codex") ? "Codex" : "Claude", s.Agent.Contains("Codex") ? Color.FromArgb(225, 245, 238) : Color.FromArgb(244, 233, 224), s.Agent.Contains("Codex") ? Color.FromArgb(24, 128, 96) : Color.FromArgb(180, 96, 44), Color.Empty, Theme.F(7.2f, FontStyle.Bold));
            }
            // Context menu & close buttons
            RectangleF moreR = new RectangleF(thdr.Right - 64, thdr.Y + 8, 24, 20);
            Gfx.Icon(g, "dots", moreR.X + 12, moreR.Y + 10, 12, Theme.Sub);
            RegHit(moreR, "tile-more-" + i, () => OpenSessionContextMenu(s, new RectangleF(moreR.X, moreR.Bottom, moreR.Width, moreR.Height)), "会话操作菜单（Fork / 共享 / 切换界面 / 压缩上下文等）");
            RectangleF closeR = new RectangleF(thdr.Right - 32, thdr.Y + 8, 22, 20);
            Gfx.Icon(g, "close", closeR.X + 11, closeR.Y + 10, 10, Theme.Dim);
            RegHit(closeR, "tile-close-" + i, () =>
            {
                slot.Items.Remove(sidCap);
                slot.Active = Math.Max(0, Math.Min(slot.Active, slot.Items.Count - 1));
            }, "从当前窗格标签栈移除此会话（会话继续在后台运行）");

            float topAfterHdr = thdr.Bottom;

            // Tab stack (only sessions/terminals, never documents)
            List<string> validTabs = slot.Items.Where(id => !string.IsNullOrEmpty(id) && (eng.GetSession(id)?.SpaceId == gr.SpaceId)).ToList();
            if (validTabs.Count > 1 && r.Height > 380)
            {
                RectangleF tabsR = new RectangleF(r.X, topAfterHdr, r.Width, 25);
                Kit.FillRR(g, tabsR, 0, Theme.PanelAlt);
                float tx2 = tabsR.X + 4;
                foreach (string tid in validTabs)
                {
                    Session ts = eng.GetSession(tid);
                    if (ts == null) continue;
                    float tw = Math.Min(130, Math.Max(64, Gfx.Measure(g, ts.Title, Theme.F(7.6f)).Width + 26));
                    if (tx2 + tw > tabsR.Right - 6) break;
                    RectangleF tr2 = new RectangleF(tx2, tabsR.Y + 3, tw, 20);
                    bool on = tid == curId;
                    if (on) Kit.FillRR(g, tr2, 4, Theme.PanelAlt);
                    Kit.Text(g, ts.Title, new RectangleF(tr2.X + 5, tr2.Y, tr2.Width - 8, tr2.Height), Theme.F(7.2f, on ? FontStyle.Bold : FontStyle.Regular), on ? Theme.Accent : Theme.Sub, StringAlignment.Near, StringAlignment.Center, false, true);
                    string tidCap = tid;
                    RegHit(tr2, "tile-tab-" + i + "-" + tidCap, () => { slot.Current = tidCap; gr.FocusedSlot = i; }, ts.Title);
                    tx2 += tw + 3;
                }
                topAfterHdr = tabsR.Bottom;
            }

            // Sub-header meta row (24px): 模型 / 参数 / 驱动者 / RuntimeMode
            RectangleF metaR = new RectangleF(r.X + 8, topAfterHdr + 2, r.Width - 16, 24);
            Color rtCol = s.RuntimeMode == "本机 CLI" ? Color.FromArgb(30, 152, 98) : Theme.Dim;
            Kit.Text(g, ModelDisplayName(s.Model) + " · " + s.Effort + " · " + (s.RuntimeMode == "本机 CLI" ? "本机 CLI" : "演示沙盒"), new RectangleF(metaR.X + 4, metaR.Y, metaR.Width * 0.68f, 24), Theme.F(7.4f, FontStyle.Bold), rtCol, StringAlignment.Near, StringAlignment.Center, false, true);
            if (!compact)
                Kit.Text(g, s.State == "NeedsYou" ? "待你处理" : s.State == "Running" ? "运行中" : s.State == "Done" ? "已完成" : s.State == "Failed" ? "失败" : "就绪", new RectangleF(metaR.Right - 90, metaR.Y, 86, 24), Theme.F(7.4f), sc, StringAlignment.Far);
            float topAfterMeta = metaR.Bottom + 2;

            // ---------- Bottom blocks stack: [Queue] [Perm] [Gate] [Composer] ----------
            SendGateResult gate = CoreLogic.EvaluateSendPermission(s, eng.State.ActiveMemberName, eng.CurrentMemberRole(), eng.GetCurrentSpace().IsCollab);
            bool hasUserTurn = s.Turns.Any(t => t.Kind == "user");
            bool isHero = !hasUserTurn && s.Kind != "terminal" && s.State != "NeedsYou";

            float bottomY = r.Bottom - 6;
            float compH = compact ? 80 : 96;
            RectangleF compArea = new RectangleF(r.X + 8, bottomY - compH, r.Width - 16, compH);
            bottomY = compArea.Y - 4;

            // Queue snapshot block (above composer)
            if (s.QueueItems != null && s.QueueItems.Count > 0 && bottomY - topAfterMeta > 140)
            {
                float rowH = compact ? 26 : 34;
                int maxShow = compact ? 1 : 3;
                int extra = Math.Max(0, s.QueueItems.Count - maxShow);
                float qh = 22 + Math.Min(maxShow, s.QueueItems.Count) * rowH + (extra > 0 ? 18 : 0) + 4;
                RectangleF qRect = new RectangleF(compArea.X, bottomY - qh, compArea.Width, qh);
                float used = DrawQueueSnapshotBlock(g, s, qRect, i, compact);
                bottomY -= (used + 4);
            }

            // Real CLI permission card OR demo sandbox question card
            bool isRealPerm = !string.IsNullOrEmpty(s.PendingPermRequestId) && s.State == "NeedsYou";
            bool isDemoQ = string.IsNullOrEmpty(s.PendingPermRequestId) && s.State == "NeedsYou";
            if (isRealPerm || isDemoQ)
            {
                float wantH = isRealPerm ? (compact ? 134 : 172) : 112;
                wantH = Math.Min(wantH, Math.Max(86, bottomY - topAfterMeta - 96));
                RectangleF pRect = new RectangleF(compArea.X, bottomY - wantH, compArea.Width, wantH);
                if (isRealPerm) DrawRealPermissionCard(g, s, pRect, i, compact || wantH < 160);
                else DrawLegacyDemoPermCard(g, s, pRect);
                bottomY = pRect.Top - 4;
            }

            // Lock / share / observer strip when send is gated
            bool lockStripShown = false;
            if (!gate.Allowed && !isHero)
            {
                float stripH = compact ? 34 : 44;
                float availForStrip = bottomY - topAfterMeta - 70;
                if (availForStrip >= stripH)
                {
                    RectangleF lRect = new RectangleF(compArea.X, bottomY - stripH, compArea.Width, stripH);
                    float used = DrawSendGateStrip(g, s, lRect, i, compact);
                    bottomY -= (used + 2);
                    lockStripShown = true;
                }
            }

            // Middle body area: Hero (no user turns) OR Transcript OR Plan strip
            float bodyTop = topAfterMeta + 4;
            float bodyBottom = Math.Max(bodyTop + 24, bottomY - 4);
            RectangleF midRect = new RectangleF(r.X + 10, bodyTop, r.Width - 20, bodyBottom - bodyTop);

            if (isHero)
            {
                DrawNewSessionHeroInTile(g, s, midRect, i, compact);
                lockStripShown = false;
                if (!gate.Allowed)
                {
                    Kit.Text(g, gate.Message, new RectangleF(compArea.X, compArea.Bottom - 22, compArea.Width, 20), Theme.F(7.2f), Color.FromArgb(200, 90, 20), StringAlignment.Near, StringAlignment.Center, false, true);
                }
            }
            else
            {
                RectangleF planRect = RectangleF.Empty;
                if (s.RuntimeMode == "演示沙盒" && s.Plan != null && s.Plan.Count > 0 && midRect.Height > 150)
                {
                    planRect = new RectangleF(midRect.X, midRect.Bottom - 26, midRect.Width, 24);
                    Kit.FillRR(g, planRect, 4, Theme.PanelAlt);
                    string pTxt = string.Join("  ", s.Plan.Select(p => (p.Done ? "✓ " : (p.Active ? "▶ " : "○ ")) + p.Text));
                    Kit.Text(g, pTxt, new RectangleF(planRect.X + 6, planRect.Y, planRect.Width - 12, 24), Theme.F(7.2f), Theme.Sub, StringAlignment.Near, StringAlignment.Center, false, true);
                }

                RectangleF trRect = new RectangleF(midRect.X, midRect.Y, midRect.Width, planRect.IsEmpty ? midRect.Height : Math.Max(24, planRect.Top - midRect.Y - 4));
                float totalH = 8;
                List<float> ths = new List<float>();
                foreach (TurnItem t in s.Turns)
                {
                    float h = TurnHeight(g, s, t, trRect.Width);
                    ths.Add(h);
                    totalH += h + 7;
                }
                float maxSc = Math.Max(0, totalH - trRect.Height);
                string sk = GetSlotScrollKey(i);
                float curS = tileScrollBottom.TryGetValue(sk, out float cv) ? cv : 0f;
                curS = Math.Max(0, Math.Min(maxSc, curS));
                tileScrollBottom[sk] = curS;

                System.Drawing.Region oc = g.Clip;
                using (GraphicsPath gp = Gfx.RR(trRect, 2)) g.SetClip(gp);
                float cy3 = trRect.Bottom - totalH + curS + 4;
                for (int ti = 0; ti < s.Turns.Count; ti++)
                {
                    float hh = ths[ti];
                    if (cy3 + hh >= trRect.Y - 4 && cy3 <= trRect.Bottom + 4)
                        DrawTurnItem(g, s, s.Turns[ti], new RectangleF(trRect.X, cy3, trRect.Width, hh), i);
                    cy3 += hh + 7;
                }
                g.Clip = oc;
            }

            // ---------- Rich Composer (多行输入 + Steer/Stop + 附件 + 参数 chips) ----------
            DrawRichTileComposer(g, s, compArea, i, !gate.Allowed, lockStripShown, s.LocalTurnActive || s.State == "Running" || s.State == "NeedsYou");
        }

        private void DrawRichTileComposer(Graphics g, Session s, RectangleF area, int slotIdx, bool sendGated, bool lockStripShown, bool running)
        {
            Color borderCol = promptBoxes[slotIdx].Focused ? Theme.Accent : (sendGated ? Color.FromArgb(226, 150, 90) : Theme.Border);
            Kit.FillRR(g, area, 8, Theme.InputBg);
            Kit.DrawRR(g, area, 8, borderCol, promptBoxes[slotIdx].Focused ? 1.4f : 1f);

            float chipsH = 28;
            RectangleF inputZone = new RectangleF(area.X + 6, area.Y + 5, area.Width - 12, area.Height - chipsH - 8);

            // Left + attachment button
            RectangleF attachB = new RectangleF(inputZone.X, inputZone.Bottom - 26, 26, 24);
            Kit.FillRR(g, attachB, 5, Hov(attachB) ? Theme.CardSoft : Theme.PanelAlt);
            Kit.DrawRR(g, attachB, 5, Theme.BorderSoft, 1f);
            Gfx.Icon(g, "plus", attachB.X + 13, attachB.Y + 12, 12, Theme.Sub);
            RegHit(attachB, "tile-attach-" + slotIdx, () => AttachFilesToBox(promptBoxes[slotIdx]), "附加本地文件路径到输入框（CLI 会读取你给出的本机文件路径）");

            // Right action buttons: Send, Steer, Stop
            float rightX = inputZone.Right;
            if (s.LocalTurnActive || s.State == "Running")
            {
                RectangleF stopB = new RectangleF(rightX - 26, inputZone.Bottom - 26, 26, 24);
                Kit.FillRR(g, stopB, 5, Color.FromArgb(225, 84, 64));
                Gfx.Icon(g, "stop", stopB.X + 13, stopB.Y + 12, 11, Color.White);
                RegHit(stopB, "tile-stop-" + slotIdx, () => { eng.StopGeneration(s); Toast("已发送 interrupt 中断当前轮；队列保留，可点击「恢复」继续。"); }, "Stop · 立即中断当前生成（Ctrl+C 语义由按钮执行，键盘 Ctrl+C 保留复制）");
                rightX = stopB.X - 5;
            }
            if (s.State == "Paused" && s.QueueItems.Count > 0)
            {
                RectangleF resB = new RectangleF(rightX - 46, inputZone.Bottom - 26, 46, 24);
                Gfx.Button(g, resB, "恢复", Theme.F(7.8f, FontStyle.Bold), "normal", Hov(resB), false);
                RegHit(resB, "tile-resume-" + slotIdx, () => eng.ResumeQueue(s), "恢复被 Stop 暂停的队列");
                rightX = resB.X - 5;
            }
            RectangleF sendB = new RectangleF(rightX - 28, inputZone.Bottom - 26, 28, 24);
            if (!sendGated)
            {
                Gfx.FillRR(g, sendB, 5, Theme.Accent);
                Gfx.Icon(g, "send", sendB.X + 14, sendB.Y + 12, 12, Color.White);
            }
            else
            {
                Kit.FillRR(g, sendB, 5, Theme.PanelAlt);
                Gfx.Icon(g, "lock", sendB.X + 14, sendB.Y + 12, 11, Theme.Dim);
            }
            int siCap = slotIdx;
            RegHit(sendB, "tile-send-" + slotIdx, () =>
            {
                string id = Convert.ToString(promptBoxes[siCap].Tag);
                string txt = promptBoxes[siCap].Text;
                if (string.IsNullOrWhiteSpace(txt)) return;
                promptBoxes[siCap].Clear();
                SubmitTileInput(id, txt);
            }, sendGated ? "当前会话被规则拦截：请查看上方锁条或菜单 Fork" : "发送（Enter 发送，Shift+Enter 换行）");

            // Steer button above send when running (插队并中断当前轮)
            if (s.LocalTurnActive || s.State == "Running")
            {
                RectangleF steerB = new RectangleF(rightX - 58, inputZone.Top, 56, 24);
                Kit.FillRR(g, steerB, 4, Hov(steerB) ? Color.FromArgb(218, 236, 255) : Theme.PanelAlt);
                Kit.DrawRR(g, steerB, 4, Theme.Accent, 1f);
                Kit.Text(g, "Steer", steerB, Theme.F(7.4f, FontStyle.Bold), Theme.Accent, StringAlignment.Center);
                int si2 = slotIdx;
                RegHit(steerB, "tile-steer-" + slotIdx, () =>
                {
                    string t = promptBoxes[si2].Text;
                    if (string.IsNullOrWhiteSpace(t)) { Toast("先在输入框写下要插话转向的内容，再点 Steer 立即插队打断当前轮。"); return; }
                    promptBoxes[si2].Clear();
                    Session ss = eng.GetSession(Convert.ToString(promptBoxes[si2].Tag));
                    if (ss != null) eng.SteerSession(ss, t);
                }, "Steer 插队：把输入内容插入队列首位并 interrupt 当前轮立即执行");
            }

            promptBoxVisible[slotIdx] = !lockStripShown && (!sendGated || s.PendingPermRequestId != "" && s.State == "NeedsYou");
            // Allow typing even when locked unless actively restricted by lock strip; keep enabled for drafts:
            promptBoxVisible[slotIdx] = !lockStripShown;
            promptBoxRects[slotIdx] = new RectangleF(attachB.Right + 6, inputZone.Y, Math.Max(40, sendB.Left - (attachB.Right + 6) - (running ? 2 : 0)), inputZone.Height - 4);
            // If Steer overlaps input horizontally on very narrow boxes, place steer inline cleanly by reducing input width when running:
            if (s.LocalTurnActive || s.State == "Running")
            {
                float rb = inputZone.Right - 28 - 5;
                promptBoxRects[slotIdx].Width = Math.Max(36, rb - promptBoxRects[slotIdx].X - 4);
            }
            promptBoxes[slotIdx].Tag = s.Id;

            // Bottom parameter chips row (真实 Agent / Model / Effort / CreditSource / Folder)
            float cx = area.X + 8;
            float cy = area.Bottom - chipsH + 2;
            float rightLimit = area.Right - 6;
            currentChipRightLimit = rightLimit;
            DrawParamChip(g, ref cx, cy, rightLimit, s.Agent.Contains("Codex") ? "Codex" : "Claude", r2 => OpenAgentPicker(s, r2));
            DrawParamChip(g, ref cx, cy, rightLimit, ModelDisplayName(s.Model), r2 => OpenModelPicker(s, r2));
            if (area.Width > 370)
                DrawParamChip(g, ref cx, cy, rightLimit, s.Effort, r2 => OpenEffortPicker(s, r2));
            DrawParamChip(g, ref cx, cy, rightLimit, s.CreditSource == "Agent/Model 账号" ? "账号额度" : (s.CreditSource == "空间额度" ? "空间额度" : "个人额度"), r2 => OpenCreditPicker(s, r2));
            // Folder chip on far right if space remains
            float fw = Math.Min(130, Math.Max(60, rightLimit - cx - 4));
            if (fw >= 64)
            {
                RectangleF fchip = new RectangleF(cx, cy + 1, fw, 22);
                if (Hov(fchip)) Kit.Win7Selection(g, fchip, true);
                Gfx.Icon(g, "folder", fchip.X + 10, fchip.Y + 11, 11, Color.FromArgb(226, 168, 50));
                Kit.Text(g, s.WorkspaceName, new RectangleF(fchip.X + 18, fchip.Y, fchip.Width - 28, fchip.Height), Theme.F(7.4f), Theme.Sub, StringAlignment.Near, StringAlignment.Center, false, true);
                RegHit(fchip, "folder-chip-" + slotIdx, () => OpenWorkspacePickerFor(s, new RectangleF(fchip.X, fchip.Top - 4, fchip.Width, fchip.Height)), s.WorkspacePath + "（点击切换本机工作目录；右键打开 Git/终端）", () =>
                {
                    eng.LoadFolder(s.WorkspacePath);
                    eng.RunGitStatusReadOnly();
                    Navigate("workspaces");
                });
            }
        }

        private void DrawParamChip(Graphics g, ref float cx, float cy, float limit, string label, Action<RectangleF> onClick)
        {
            Font f = Theme.F(7.4f, FontStyle.Bold);
            float w = Math.Min(96, Gfx.Measure(g, label, f).Width + 24);
            if (cx + w > limit - 44) return;
            RectangleF r = new RectangleF(cx, cy + 1, w, 22);
            Kit.FillRR(g, r, 5, Hov(r) ? Theme.CardSoft : Theme.PanelAlt);
            Kit.DrawRR(g, r, 5, Theme.BorderSoft, 1f);
            Kit.Text(g, label, new RectangleF(r.X + 5, r.Y, r.Width - 16, r.Height), f, Theme.Ink, StringAlignment.Near, StringAlignment.Center, false, true);
            Gfx.Icon(g, "chevD", r.Right - 7, r.Y + 11, 7, Theme.Dim);
            Action<RectangleF> act = onClick;
            RegHit(r, "pchip-" + label + "-" + cx.ToString("0"), () => act(r), "点击设置：" + label);
            cx += w + 4;
        }

        private void DrawEmptySlot(Graphics g, int idx, RectangleF r)
        {
            float cy = r.Y + r.Height * 0.24f;
            Gfx.Mascot(g, new RectangleF(r.X + r.Width / 2f - 22, cy, 44, 42), "idle");
            Kit.Text(g, "空窗格 · 选择一个会话开始工作", new RectangleF(r.X + 10, cy + 52, r.Width - 20, 28), Theme.F(11f, FontStyle.Bold), Theme.Ink, StringAlignment.Center);
            Kit.Text(g, "会话在后台独立运行，此窗格只负责显示", new RectangleF(r.X + 10, cy + 80, r.Width - 20, 22), Theme.F(8.5f), Theme.Sub, StringAlignment.Center);

            float bw = Math.Min(260, r.Width - 40);
            RectangleF b1 = new RectangleF(r.X + (r.Width - bw) / 2f, cy + 116, bw, 34);
            Gfx.Button(g, b1, "选择已有会话放入", Theme.F(9f, FontStyle.Bold), "primary", Hov(b1), false);
            RegHit(b1, "empty-pick-" + idx, () => { CurGroup.FocusedSlot = idx; OpenStackTabMenu(idx, b1); }, "从现有会话中选择");
            RectangleF b2 = new RectangleF(r.X + (r.Width - bw) / 2f, cy + 158, bw, 32);
            Gfx.Button(g, b2, "+ 新建 Agent 会话", Theme.F(8.8f), "normal", Hov(b2), false);
            RegHit(b2, "empty-new-" + idx, () => { CurGroup.FocusedSlot = idx; OpenNewSessionModal(); });
            RectangleF b3 = new RectangleF(r.X + (r.Width - bw) / 2f, cy + 196, bw, 32);
            Gfx.Button(g, b3, "＞_ 打开本机 CMD 终端", Theme.F(8.8f), "normal", Hov(b3), false);
            RegHit(b3, "empty-term-" + idx, () => { CurGroup.FocusedSlot = idx; OpenTerminalInFocusedSlot(); });
        }

        private void DrawTerminalBody(Graphics g, Session s, RectangleF r, int slotIdx)
        {
            RectangleF termBox = new RectangleF(r.X + 2, r.Y + 2, r.Width - 4, r.Height - 6);
            Kit.FillRR(g, termBox, 4, Theme.TermBg);
            Kit.DrawRR(g, termBox, 4, Color.FromArgb(64, 80, 106), 1f);

            // Terminal toolbar inside dark area
            RectangleF tb = new RectangleF(termBox.X + 8, termBox.Y + 5, termBox.Width - 16, 22);
            Kit.Text(g, "cmd.exe · " + (s.WorkspacePath.Length > 28 ? s.WorkspacePath.Substring(0, 27) + "…" : s.WorkspacePath), new RectangleF(tb.X, tb.Y, tb.Width - 120, tb.Height), Theme.Mono(8f), Color.FromArgb(150, 200, 160));
            Kit.Text(g, "重启 shell", new RectangleF(tb.Right - 112, tb.Y, 54, tb.Height), Theme.F(8f), Color.FromArgb(170, 205, 250), StringAlignment.Center);
            Kit.Text(g, "清屏", new RectangleF(tb.Right - 52, tb.Y, 46, tb.Height), Theme.F(8f), Color.FromArgb(170, 205, 250), StringAlignment.Center);
            RegHit(new RectangleF(tb.Right - 112, tb.Y, 54, 24), "term-restart-" + s.Id, () => { eng.CloseSessionTerminal(s); s.Turns.Clear(); eng.EnsureTerminal(s); }, "重启本机 cmd.exe 进程");
            RegHit(new RectangleF(tb.Right - 52, tb.Y, 52, 24), "term-clear-" + s.Id, () => { s.Turns.Clear(); }, "清空终端显示");

            List<TurnItem> lines = s.Turns.Where(t => t.Kind == "term" || t.Kind == "termIn").ToList();
            Font mf = Theme.Mono(9f);
            float lh = 17f, maxW = termBox.Width - 24;
            float totalH = 0;
            foreach (TurnItem l in lines) totalH += Math.Max(lh, WrapMeasure(g, l.Content, mf, maxW).Height) + 1;
            float viewY = termBox.Y + 30, viewH = termBox.Height - 36;
            string key = "term-" + s.Id;
            float sb = tileScrollBottom.TryGetValue(key, out float sv) ? sv : 0;
            float termMax = Math.Max(0, totalH - viewH);
            sb = Math.Max(0, Math.Min(sb, termMax));
            tileScrollBottom[key] = sb;
            float y = Math.Min(viewY, viewY + viewH - totalH + sb);
            foreach (TurnItem l in lines)
            {
                float lhThis = Math.Max(lh, WrapMeasure(g, l.Content, mf, maxW).Height) + 1;
                if (y + lhThis >= viewY && y < viewY + viewH)
                {
                    Color c = l.Kind == "termIn" ? Color.FromArgb(130, 225, 165) : Color.FromArgb(224, 232, 242);
                    if (!l.Kind.Equals("termIn") && (l.Content.Contains("错误") || l.Content.Contains("error"))) c = Color.FromArgb(255, 130, 120);
                    Kit.Text(g, l.Content, new RectangleF(termBox.X + 12, y, maxW, lhThis + 8), mf, c, StringAlignment.Near, StringAlignment.Near, true, false);
                }
                y += lhThis;
            }
            promptBoxVisible[slotIdx] = true;
            // Native terminal input is placed at bottom of composerOuter; cue handles prompt text
        }

        private string ToolCardSummaryText(TurnItem t)
        {
            if (t == null) return "";
            string c = t.Content ?? "";
            if (!string.IsNullOrWhiteSpace(c) && c.TrimStart().StartsWith("{"))
            {
                try
                {
                    var ser = new System.Web.Script.Serialization.JavaScriptSerializer();
                    var d = ser.Deserialize<Dictionary<string, object>>(c);
                    if (d != null)
                    {
                        foreach (string k in new string[] { "command", "file_path", "pattern", "query", "url", "description", "prompt", "content" })
                        {
                            if (d.ContainsKey(k) && d[k] != null && !string.IsNullOrEmpty(d[k].ToString()))
                            {
                                string v = d[k].ToString().Replace("\r", " ").Replace("\n", " ").Trim();
                                return v.Length > 110 ? v.Substring(0, 110) + "…" : v;
                            }
                        }
                    }
                }
                catch { }
            }
            string firstLine = c;
            int nl = firstLine.IndexOfAny(new char[] { '\r', '\n' });
            if (nl >= 0) firstLine = firstLine.Substring(0, nl);
            firstLine = firstLine.Trim();
            if (string.IsNullOrEmpty(firstLine)) firstLine = t.Title ?? "";
            return firstLine.Length > 110 ? firstLine.Substring(0, 110) + "…" : firstLine;
        }

        private string ToolCardDetailText(TurnItem t)
        {
            if (t == null) return "";
            string c = t.Content ?? "";
            // 若工具结果是 Claude stream-json 的 tool_result content JSON，提取其中的 text 字段便于阅读
            string trimmed = c.TrimStart();
            if (trimmed.StartsWith("["))
            {
                try
                {
                    var ser = new System.Web.Script.Serialization.JavaScriptSerializer();
                    var arr = ser.Deserialize<List<Dictionary<string, object>>>(c);
                    if (arr != null && arr.Count > 0)
                    {
                        var texts = new List<string>();
                        foreach (var obj in arr)
                            if (obj != null && obj.ContainsKey("text") && obj["text"] != null)
                                texts.Add(obj["text"].ToString());
                        if (texts.Count > 0) return string.Join("\n", texts.ToArray());
                    }
                }
                catch { }
            }
            return c;
        }

        private float TurnHeight(Graphics g, Session s, TurnItem t, float w)
        {
            if (t.Kind == "user")
            {
                float bw = Math.Min(w - 14, Math.Max(120, w * 0.88f));
                float th = WrapMeasure(g, t.Content ?? "", Theme.F(9f), bw - 24).Height;
                return Math.Max(34, th + 26);
            }
            if (t.Kind == "tool")
            {
                if (!t.Expanded) return 34;
                string detail = ToolCardDetailText(t);
                int lineCount = Math.Max(1, detail.Split(new[] { '\n' }, StringSplitOptions.None).Length);
                float wrapH = WrapMeasure(g, detail, Theme.Mono(7.8f), w - 28).Height;
                float estH = Math.Max(wrapH, lineCount * 14f);
                return 34 + Math.Min(250, estH + 14);
            }
            if (t.Kind == "thinking")
            {
                if (!t.Expanded) return 28;
                return 28 + WrapMeasure(g, t.Content ?? "", Theme.F(8.2f), w - 32).Height + 10;
            }
            if (t.Kind == "system")
            {
                return Math.Max(26, WrapMeasure(g, t.Content ?? "", Theme.F(8f), w - 32).Height + 14);
            }
            // assistant / subagent
            Font bf = Theme.F(9f);
            float h = 24 + WrapMeasure(g, t.Content ?? "", bf, w - 22).Height + 12;
            return Math.Max(40, h);
        }

        private void DrawTurnItem(Graphics g, Session s, TurnItem t, RectangleF r, int slotIdx)
        {
            if (t.Kind == "user")
            {
                float bw = Math.Min(r.Width - 14, Math.Max(120, r.Width * 0.88f));
                RectangleF br = new RectangleF(r.Right - bw, r.Y, bw, r.Height);
                Kit.FillRR(g, br, 9, Theme.Dark ? Color.FromArgb(52, 82, 132) : Color.FromArgb(218, 236, 255));
                Kit.DrawRR(g, br, 9, Theme.Dark ? Color.FromArgb(88, 126, 188) : Color.FromArgb(180, 212, 250), 1f);
                Kit.Text(g, t.Content ?? "", new RectangleF(br.X + 12, br.Y + 6, br.Width - 24, br.Height - 10), Theme.F(9f), Theme.Ink, StringAlignment.Near, StringAlignment.Near, true, true);
                return;
            }
            if (t.Kind == "tool")
            {
                Color stCol = t.ToolState == "running" ? Theme.Accent : (t.ToolState == "error" || t.ToolState == "denied" ? Color.FromArgb(214, 66, 52) : Color.FromArgb(32, 162, 98));
                Color bg = Theme.Dark ? Color.FromArgb(38, 43, 54) : Color.FromArgb(246, 248, 252);
                Kit.FillRR(g, r, 6, bg);
                Kit.DrawRR(g, r, 6, Theme.BorderSoft, 1f);
                Gfx.Icon(g, t.Expanded ? "chevD" : "chevR", r.X + 14, r.Y + 17, 10, Theme.Dim);
                string toolTitle = string.IsNullOrEmpty(t.ToolName) ? (string.IsNullOrEmpty(t.Title) ? "工具调用" : t.Title) : t.ToolName;
                Kit.Text(g, toolTitle, new RectangleF(r.X + 24, r.Y + 2, Math.Min(150, r.Width * 0.36f), 30), Theme.F(8.2f, FontStyle.Bold), Theme.Ink, StringAlignment.Near, StringAlignment.Center, false, true);
                Kit.Text(g, ToolCardSummaryText(t), new RectangleF(r.X + 30 + Math.Min(130, r.Width * 0.32f), r.Y + 2, Math.Max(40, r.Width - Math.Min(130, r.Width * 0.32f) - 110), 30), Theme.Mono(7.4f), Theme.Sub, StringAlignment.Near, StringAlignment.Center, false, true);
                string badge = t.ToolState == "running" ? "执行中" : (t.ToolState == "error" ? "失败" : (t.ToolState == "denied" ? "已拒绝" : "已完成"));
                Kit.FillRR(g, new RectangleF(r.Right - 62, r.Y + 8, 54, 18), 9, Color.FromArgb(38, stCol.R, stCol.G, stCol.B));
                Kit.Text(g, badge, new RectangleF(r.Right - 62, r.Y + 8, 54, 18), Theme.F(6.8f, FontStyle.Bold), stCol, StringAlignment.Center);

                if (t.Expanded)
                {
                    string detail = ToolCardDetailText(t);
                    // 修复：显示工具参数与结果正文 t.Content（绝不画 t.Meta 的 UUID）
                    Kit.Text(g, string.IsNullOrEmpty(detail) ? "（该工具调用暂无文本输出）" : detail, new RectangleF(r.X + 14, r.Y + 34, r.Width - 28, Math.Min(248, r.Height - 40)), Theme.Mono(7.8f), Theme.Dark ? Color.FromArgb(205, 214, 226) : Color.FromArgb(60, 70, 86), StringAlignment.Near, StringAlignment.Near, true, true);
                }
                string sidT = s.Id;
                RegHit(new RectangleF(r.X, r.Y, r.Width, 32), "tool-toggle-" + sidT + "-" + s.Turns.IndexOf(t), () => { t.Expanded = !t.Expanded; }, t.Expanded ? "点击收起工具详情" : "点击展开工具参数与真实执行输出");
                return;
            }
            if (t.Kind == "thinking")
            {
                Kit.FillRR(g, r, 6, Theme.PanelAlt);
                Kit.Text(g, "思考过程 " + (t.Expanded ? "▾" : "▸"), new RectangleF(r.X + 10, r.Y + 3, r.Width - 20, 24), Theme.F(7.8f, FontStyle.Bold), Theme.Dim);
                if (t.Expanded)
                    Kit.Text(g, t.Content ?? "", new RectangleF(r.X + 12, r.Y + 28, r.Width - 24, r.Height - 32), Theme.F(8.2f), Theme.Sub, StringAlignment.Near, StringAlignment.Near, true, true);
                RegHit(new RectangleF(r.X, r.Y, r.Width, 28), "think-toggle-" + s.Id + "-" + s.Turns.IndexOf(t), () => t.Expanded = !t.Expanded, "展开 / 收起思考过程");
                return;
            }
            if (t.Kind == "system")
            {
                Kit.FillRR(g, r, 5, Color.FromArgb(24, Theme.Accent.R, Theme.Accent.G, Theme.Accent.B));
                Kit.Text(g, t.Content ?? "", new RectangleF(r.X + 10, r.Y + 2, r.Width - 20, r.Height - 4), Theme.F(7.8f), Theme.Sub, StringAlignment.Near, StringAlignment.Center, true, true);
                return;
            }
            // assistant / subagent
            Kit.Text(g, t.Kind == "subagent" ? "子代理" : (s.Agent.Contains("Codex") ? "Codex" : "Claude"), new RectangleF(r.X + 2, r.Y, r.Width - 4, 20), Theme.F(7.6f, FontStyle.Bold), t.Kind == "subagent" ? Theme.MetroPurple : Theme.Accent);
            DrawMarkdownLike(g, t.Content ?? "", new RectangleF(r.X, r.Y + 22, r.Width, Math.Max(18, r.Height - 26)));
        }

        private Color ToolColor(string tool)
        {
            if (tool.Contains("Bash")) return Color.FromArgb(40, 52, 68);
            if (tool.Contains("Edit") || tool.Contains("Write")) return Color.FromArgb(30, 136, 96);
            if (tool.Contains("Read")) return Color.FromArgb(42, 102, 200);
            if (tool.Contains("Artifact")) return Theme.MetroPurple;
            return Theme.Accent;
        }

        private string ToolShort(string tool)
        {
            if (tool.Contains("Bash")) return ">_";
            if (tool.Contains("Edit") || tool.Contains("Write")) return "E";
            if (tool.Contains("Read")) return "R";
            if (tool.Contains("Glob")) return "G";
            if (tool.Contains("Artifact")) return "A";
            return "T";
        }

        private string AgentShort(string agent)
        {
            if (agent.Contains("Claude")) return "C";
            if (agent.Contains("Codex")) return "Cx";
            if (agent.Contains("Gemini") || agent.Contains("Antigravity")) return "G";
            if (agent.Contains("DSH") || agent.Contains("DeepSeek")) return "DS";
            if (agent.Contains("Kimi")) return "K";
            if (agent.Contains("Qwen")) return "Q";
            return "A";
        }

        private string ShortModel(string m)
        {
            if (string.IsNullOrEmpty(m)) return "默认模型";
            return m.Replace("Claude ", "").Replace("-Codex", "");
        }

        // ---------------- Plan strip ----------------
        private void DrawPlanStrip(Graphics g, Session s, RectangleF r, bool expanded)
        {
            Kit.FillRR(g, r, 5, Theme.CardSoft);
            Kit.DrawRR(g, r, 5, Theme.BorderSoft, 1f);
            int done = s.Plan.Count(p => p.Done);
            Gfx.Icon(g, expanded ? "chevD" : "chevR", r.X + 14, r.Y + 14, 10, Theme.Sub);
            Kit.Text(g, $"计划进度  {done}/{s.Plan.Count}", new RectangleF(r.X + 24, r.Y, 110, 28), Theme.F(8.2f, FontStyle.Bold), Theme.Ink);
            PlanStep activeStep = s.Plan.FirstOrDefault(p => p.Active && !p.Done) ?? s.Plan.LastOrDefault(p => p.Done);
            if (!expanded && activeStep != null)
                Kit.Text(g, (activeStep.Done ? "✓ " : "▶ ") + activeStep.Text, new RectangleF(r.X + 132, r.Y, r.Width - 180, 28), Theme.F(8f), Theme.Sub);
            Gfx.Progress(g, new RectangleF(r.Right - 56, r.Y + 12, 44, 5), (float)done / s.Plan.Count, Theme.Accent);
            RegHit(new RectangleF(r.X, r.Y, r.Width, 28), "plan-toggle-" + s.Id, () => { if (planExpanded.Contains(s.Id)) planExpanded.Remove(s.Id); else planExpanded.Add(s.Id); }, "展开 / 收起代理实时计划");

            if (expanded)
            {
                float y = r.Y + 30;
                foreach (PlanStep ps in s.Plan.Take(5))
                {
                    Color c = ps.Done ? Color.FromArgb(38, 150, 80) : (ps.Active ? Theme.Accent : Theme.Dim);
                    if (ps.Done) { Gfx.FillEllipse(g, r.X + 14, y + 3, 13, 13, c); Gfx.Icon(g, "check", r.X + 20.5f, y + 9.5f, 8, Color.White); }
                    else { Kit.DrawRR(g, new RectangleF(r.X + 14, y + 3, 13, 13), 3, c, 1.3f); }
                    Kit.Text(g, ps.Text, new RectangleF(r.X + 34, y, r.Width - 44, 20), Theme.F(8.2f, ps.Active ? FontStyle.Bold : FontStyle.Regular), ps.Active ? Theme.Ink : (ps.Done ? Theme.Sub : Theme.Dim));
                    y += 20;
                }
            }
        }

        // ---------------- Permission card (Needs you) ----------------
        private void DrawPermissionCard(Graphics g, Session s, RectangleF r, bool compact)
        {
            Kit.FillGrad(g, r, 6, Color.FromArgb(255, 250, 234), Color.FromArgb(255, 241, 208));
            Kit.DrawRR(g, r, 6, Color.FromArgb(222, 174, 86), 1.3f);
            Gfx.Icon(g, "warn", r.X + 18, r.Y + 18, 16, Color.FromArgb(192, 114, 12));
            Kit.Text(g, "需要你的确认", new RectangleF(r.X + 32, r.Y + 4, 150, 28), Theme.F(9f, FontStyle.Bold), Color.FromArgb(150, 86, 0));
            if (r.Width > 360) Kit.Text(g, "回答后会话原地继续，不重启", new RectangleF(r.Right - 186, r.Y + 4, 174, 28), Theme.F(7.6f), Color.FromArgb(166, 116, 40), StringAlignment.Far);

            float qH = r.Height - (compact ? 72 : 80);
            Kit.Text(g, s.PendingQuestion, new RectangleF(r.X + 12, r.Y + 28, r.Width - 24, qH), Theme.F(8.3f, FontStyle.Bold), Color.FromArgb(62, 44, 18), StringAlignment.Near, StringAlignment.Near, true);

            float by = r.Bottom - (compact ? 36 : 42);
            float bw = (r.Width - 36) / 3f;
            RectangleF b1 = new RectangleF(r.X + 10, by, bw - 2, 30);
            RectangleF b2 = new RectangleF(b1.Right + 5, by, bw - 2, 30);
            RectangleF b3 = new RectangleF(b2.Right + 5, by, bw - 4, 30);
            Gfx.Button(g, b1, compact ? "允许" : "1 · 允许", Theme.F(8.1f, FontStyle.Bold), "primary", Hov(b1), false);
            Gfx.Button(g, b2, compact ? "持续允许" : "2 · 本会话允许", Theme.F(8.1f), "normal", Hov(b2), false);
            Gfx.Button(g, b3, compact ? "拒绝" : "3 · 拒绝并说明", Theme.F(8.1f), "normal", Hov(b3), false);
            RegHit(b1, "perm-1-" + s.Id, () => eng.AnswerPermission(s, "选择 1：允许一次，继续执行验证"));
            RegHit(b2, "perm-2-" + s.Id, () => eng.AnswerPermission(s, "选择 2：本会话内允许此类操作，继续执行"));
            RegHit(b3, "perm-3-" + s.Id, () => eng.AnswerPermission(s, "选择 3：暂不修改该文件，跳过并给出说明"));
        }

        // ---------------- Composer (model / effort / credit / runtime selectors) ----------------
        private void DrawTileComposer(Graphics g, int slotIdx, Session s, RectangleF r, bool compact)
        {
            bool isTerm = s.Kind == "terminal";
            Kit.FillRR(g, r, 6, Theme.InputBg);
            Kit.DrawRR(g, r, 6, Theme.Border, 1.1f);
            // Top inner highlight
            Kit.Line(g, r.X + 8, r.Y + 1.5f, r.Right - 8, r.Y + 1.5f, Theme.Dark ? Color.FromArgb(25, 255, 255, 255) : Color.White, 1.5f);

            currentChipRightLimit = r.Right - 8;
            if (!compact && !isTerm)
            {
                // Selector chips row 1 (Agent, Model, Effort, Credit)
                float cx = r.X + 8, cy = r.Y + 7;
                DrawSelectorChip(g, ref cx, cy, "bot", s.Agent, (ar) => OpenAgentPicker(s, ar), s.Agent);
                DrawSelectorChip(g, ref cx, cy, "spark", ShortModel(s.Model), (ar) => OpenModelPicker(s, ar), "选择模型（每个会话独立）");
                DrawSelectorChip(g, ref cx, cy, "", "推理 " + s.Effort, (ar) => OpenEffortPicker(s, ar), "推理强度 Effort");
                DrawSelectorChip(g, ref cx, cy, "coin", s.CreditSource, (ar) => OpenCreditPicker(s, ar), "计费来源（互不自动切换）");

                // Native input row 2
                float inpY = cy + 28;
                RectangleF inpBg = new RectangleF(r.X + 8, inpY, r.Width - 58, 27);
                DrawInputFrame(g, inpBg, promptBoxes[slotIdx].Focused);
                Gfx.Icon(g, "plus", inpBg.X + 14, inpBg.Y + 13.5f, 12, Theme.Sub);
                promptBoxVisible[slotIdx] = true;
                promptBoxRects[slotIdx] = new RectangleF(inpBg.X + 25, inpBg.Y + 5, inpBg.Width - 32, 18);
                promptBoxes[slotIdx].Tag = s.Id;

                // Send button
                RectangleF sendB = new RectangleF(inpBg.Right + 7, inpY - 1, 34, 29);
                Gfx.Button(g, sendB, "", Theme.F(9f), "primary", Hov(sendB), false);
                Gfx.Icon(g, "send", sendB.X + 17, sendB.Y + 14.5f, 14, Color.White);
                RegHit(sendB, "send-tile-" + s.Id + "-" + slotIdx, () => { string txt = promptBoxes[slotIdx].Text; promptBoxes[slotIdx].Clear(); SubmitTileInput(s.Id, txt); }, "发送（Enter）");

                // Row 3: workspace, worktree, runtime
                float ry = inpY + 33, rx = r.X + 10;
                float footRight = r.Right - (s.State == "Running" ? 72 : 12);
                float savedFootLim = currentChipRightLimit; currentChipRightLimit = footRight;
                string wsShort = s.WorkspaceName.Length > 10 ? s.WorkspaceName.Substring(0, 9) + "…" : s.WorkspaceName;
                if (rx < footRight - 60) DrawMiniFooterLink(g, ref rx, ry, "folder", wsShort, () => OpenWorkspacePickerFor(s, new RectangleF(r.X + 10, ry, 180, 26)));
                if (s.UseWorktree && rx < footRight - 70) { string brShort = s.Branch.Length > 12 ? s.Branch.Substring(0, 11) + "…" : s.Branch; DrawMiniFooterLink(g, ref rx, ry, "branch", brShort, () => Toast("隔离分支 Worktree：" + s.Branch + "（避免多个 Agent 改同一工作树冲突）")); }
                if (rx < footRight - 54) DrawMiniFooterLink(g, ref rx, ry, s.RuntimeMode == "本机 CLI" ? "play" : "eye", s.RuntimeMode, () => OpenRuntimePicker(s, new RectangleF(Math.Max(r.X + 10, rx - 60), ry, 220, 28)), "切换 演示沙盒 / 本机真实 CLI");
                currentChipRightLimit = savedFootLim;
                if (s.State == "Running")
                    Kit.Text(g, $"队列 {s.QueueCount}", new RectangleF(r.Right - 68, ry, 56, 22), Theme.F(7.8f, FontStyle.Bold), Theme.Accent, StringAlignment.Far);
            }
            else
            {
                // Compact composer (multi-pane)
                float cy = r.Y + 5, cx = r.X + 6;
                if (!isTerm)
                {
                    DrawCompactChip(g, ref cx, cy, s.Agent.Contains("Codex") ? "Codex" : s.Agent.Replace(" Code", ""), (ar) => OpenAgentPicker(s, ar), "切换 Agent");
                    DrawCompactChip(g, ref cx, cy, ShortModel(s.Model).Length > 10 ? ShortModel(s.Model).Substring(0, 9) + "…" : ShortModel(s.Model), (ar) => OpenModelPicker(s, ar), "切换模型");
                    DrawCompactChip(g, ref cx, cy, s.RuntimeMode == "本机 CLI" ? "CLI" : "沙盒", (ar) => OpenRuntimePicker(s, ar), "运行引擎：" + s.RuntimeMode);
                }
                float inpY = cy + 25;
                RectangleF inpBg = new RectangleF(r.X + 7, inpY, r.Width - 52, 28);
                DrawInputFrame(g, inpBg, promptBoxes[slotIdx].Focused);
                promptBoxVisible[slotIdx] = true;
                promptBoxRects[slotIdx] = new RectangleF(inpBg.X + 9, inpBg.Y + 5, inpBg.Width - 16, 18);
                promptBoxes[slotIdx].Tag = s.Id;

                RectangleF sendB = new RectangleF(inpBg.Right + 5, inpY, 30, 28);
                Gfx.Button(g, sendB, "", Theme.F(9f), "primary", Hov(sendB), false);
                Gfx.Icon(g, "send", sendB.X + 15, sendB.Y + 14, 13, Color.White);
                RegHit(sendB, "send-tile-c-" + s.Id + "-" + slotIdx, () => { string txt = promptBoxes[slotIdx].Text; promptBoxes[slotIdx].Clear(); SubmitTileInput(s.Id, txt); }, "发送（Enter）");
            }
        }

        private void DrawSelectorChip(Graphics g, ref float cx, float cy, string icon, string label, Action<RectangleF> onClick, string tip)
        {
            string txt = label.Length > 14 ? label.Substring(0, 13) + "…" : label;
            Font f = Theme.F(8f);
            float w = Gfx.Measure(g, txt, f).Width + (icon != "" ? 34 : 24);
            if (cx + w > rRightLimit()) w = Math.Max(52, rRightLimit() - cx);
            RectangleF r = new RectangleF(cx, cy, w, 23);
            bool h = Hov(r);
            Kit.FillRR(g, r, 5, h ? Color.FromArgb(228, 240, 254) : Theme.PanelAlt);
            Kit.DrawRR(g, r, 5, h ? Theme.Accent : Theme.BorderSoft, 1f);
            float tx = r.X + 6;
            if (icon != "") { Gfx.Icon(g, icon, r.X + 12, cy + 11.5f, 11, Theme.Sub); tx = r.X + 21; }
            Kit.Text(g, txt, new RectangleF(tx, cy, Math.Max(10, w - (tx - r.X) - 12), 23), f, Theme.Ink);
            Gfx.Icon(g, "chevD", r.Right - 9, cy + 11.5f, 8, Theme.Dim);
            RegHit(r, "chip-" + label + "-" + cx.ToString("0") + "-" + cy.ToString("0"), () => onClick(r), tip);
            cx += w + 5;
        }

        private float currentChipRightLimit = 10000;
        private float rRightLimit() => currentChipRightLimit;

        private void DrawCompactChip(Graphics g, ref float cx, float cy, string label, Action<RectangleF> onClick, string tip)
        {
            Font f = Theme.F(7.6f);
            float w = Math.Min(88, Gfx.Measure(g, label, f).Width + 22);
            if (cx + w > rRightLimit()) w = Math.Max(36, rRightLimit() - cx);
            RectangleF r = new RectangleF(cx, cy, w, 21);
            Kit.FillRR(g, r, 4, Hov(r) ? Color.FromArgb(222, 238, 253) : Theme.PanelAlt);
            Kit.DrawRR(g, r, 4, Theme.BorderSoft, 1f);
            Kit.Text(g, label, new RectangleF(r.X + 4, cy, Math.Max(10, w - 16), 21), f, Theme.Ink);
            Gfx.Icon(g, "chevD", r.Right - 8, cy + 10.5f, 7, Theme.Dim);
            RegHit(r, "cchip-" + label + "-" + cx.ToString("0"), () => onClick(r), tip);
            cx += w + 4;
        }

        private void DrawMiniFooterLink(Graphics g, ref float x, float y, string icon, string label, Action onClick, string tip = "")
        {
            string txt = label;
            Font f = Theme.F(7.6f);
            float w = Gfx.Measure(g, txt, f).Width + 30;
            if (x + w > currentChipRightLimit) w = Math.Max(50, currentChipRightLimit - x);
            RectangleF r = new RectangleF(x, y, w, 21);
            if (Hov(r)) Kit.FillRR(g, r, 4, Theme.PanelAlt);
            Gfx.Icon(g, icon, r.X + 9, y + 10.5f, 11, Theme.Sub);
            Kit.Text(g, txt, new RectangleF(r.X + 18, y, Math.Max(20, w - 22), 21), f, Theme.Sub);
            RegHit(r, "mfl-" + label + "-" + x.ToString("0"), onClick, tip == "" ? label : tip);
            x += w + 4;
        }

        // ---------------- Pickers ----------------
        private void OpenAgentPicker(Session s, RectangleF anchor)
        {
            if (s == null) return;
            List<MenuOption> opts = new List<MenuOption>();
            CliToolInfo cl = CliDiscovery.GetClaude();
            CliToolInfo cx = CliDiscovery.GetCodex();

            opts.Add(new MenuOption { Label = "Claude Code", Icon = "bot", Hint = s.Agent.Contains("Claude") ? "✓" : (cl.Found ? cl.Version : "未安装"), Disabled = !cl.Found, Action = () => eng.SwitchSessionAgent(s, "Claude Code") });
            opts.Add(new MenuOption { Label = "Codex", Icon = "terminal", Hint = s.Agent.Contains("Codex") ? "✓" : (cx.Found ? cx.Version : "未安装"), Disabled = !cx.Found, Action = () => eng.SwitchSessionAgent(s, "Codex") });
            opts.Add(new MenuOption { Label = "Agent、模型与账号绑定管理…", Icon = "gear", Action = () => { agentsHubTab = 0; modal = "agentsHub"; } });
            OpenMenu(anchor, opts, "切换 Agent（保留会话记录并写入交接摘要）");
        }

        private void OpenModelPicker(Session s, RectangleF anchor)
        {
            if (s == null) return;
            List<MenuOption> opts = new List<MenuOption>();
            bool isCodex = s.Agent.Contains("Codex");
            if (!isCodex)
            {
                // Claude CLI --model aliases (实测 sonnet/opus/haiku 均可被 claude.exe 解析)
                opts.Add(new MenuOption { Label = "默认模型（跟随 Claude Code 默认）", Icon = "spark", Hint = string.IsNullOrEmpty(s.Model) ? "✓" : "", Action = () => { s.Model = ""; eng.Save(); } });
                opts.Add(new MenuOption { Label = "Sonnet", Icon = "bot", Hint = (s.Model == "sonnet" ? "✓ " : "") + "均衡主力（alias: sonnet）", Action = () => { s.Model = "sonnet"; eng.Save(); } });
                opts.Add(new MenuOption { Label = "Opus", Icon = "spark", Hint = (s.Model == "opus" ? "✓ " : "") + "深度推理（alias: opus）", Action = () => { s.Model = "opus"; eng.Save(); } });
                opts.Add(new MenuOption { Label = "Haiku", Icon = "terminal", Hint = (s.Model == "haiku" ? "✓ " : "") + "极速低成本（alias: haiku）", Action = () => { s.Model = "haiku"; eng.Save(); } });
            }
            else
            {
                string cfgModel = CodexDefaultModelLabel();
                opts.Add(new MenuOption { Label = "跟随本机 config.toml（" + cfgModel + "）", Icon = "gear", Hint = string.IsNullOrEmpty(s.Model) ? "✓" : "", Action = () => { s.Model = ""; eng.Save(); } });
                if (cfgModel != "config.toml 默认")
                    opts.Add(new MenuOption { Label = cfgModel, Icon = "terminal", Hint = s.Model == cfgModel ? "✓" : "本机配置模型", Action = () => { s.Model = cfgModel; eng.Save(); } });
            }
            opts.Add(new MenuOption { Label = "全局 Agent 账号绑定（只设一次，各模型无需重复设）…", Icon = "lock", Action = () => { agentsHubTab = 0; modal = "agentsHub"; } });
            OpenMenu(anchor, opts, (isCodex ? "Codex" : "Claude Code") + " 真实模型参数");
        }

        private void OpenEffortPicker(Session s, RectangleF anchor)
        {
            if (s == null) return;
            string[] efforts = s.Agent.Contains("Codex") ? new[] { "low", "medium", "high", "xhigh" } : new[] { "low", "medium", "high", "xhigh", "max" };
            List<MenuOption> opts = new List<MenuOption>();
            foreach (string ef in efforts)
            {
                string eCap = ef;
                opts.Add(new MenuOption { Label = eCap.ToUpperInvariant(), Icon = "spark", Hint = s.Effort == eCap ? "✓" : "", Action = () => { s.Effort = eCap; eng.Save(); } });
            }
            OpenMenu(anchor, opts, "推理强度 Effort（Claude --effort / Codex model_reasoning_effort）");
        }

        private void OpenCreditPicker(Session s, RectangleF anchor)
        {
            List<MenuOption> opts = new List<MenuOption>();
            string[] sources = { "Agent/Model 账号", "个人额度", "空间额度" };
            string[] descs = {
                "使用你自己的 Claude / ChatGPT 订阅或 API Key（三额度源不自动回退）",
                "使用你的个人 BTX 托管额度",
                "使用当前协作空间的共享额度池（需空间管理员开启）"
            };
            for (int i = 0; i < sources.Length; i++)
            {
                string sc2 = sources[i];
                bool dis = sc2 == "空间额度" && (eng.GetCurrentSpace() == null || !eng.GetCurrentSpace().IsCollab);
                opts.Add(new MenuOption { Label = sc2, Icon = "coin", Hint = dis ? "仅协作空间可用" : ((s != null && s.CreditSource == sc2) || (s == null && eng.GetCurrentSpace().DefaultCreditSource == sc2) ? "✓" : ""), Disabled = dis, Action = () =>
                {
                    if (s != null) { s.CreditSource = sc2; eng.Save(); }
                    else { eng.GetCurrentSpace().DefaultCreditSource = sc2; eng.Save(); }
                } });
            }
            opts.Add(new MenuOption { Label = "查看账号绑定与用量…", Icon = "gear", Action = () => { rightDock = "credit"; } });
            OpenMenu(anchor, opts, "选择本次会话的额度来源（Credit source）");
        }

        private void OpenRuntimePicker(Session s, RectangleF anchor)
        {
            if (s == null) return;
            List<MenuOption> opts = new List<MenuOption>
            {
                new MenuOption { Label = "本机 CLI（真实子进程 claude.exe / codex.exe）", Icon = "terminal", Hint = s.RuntimeMode == "本机 CLI" ? "✓" : "", Action = () => { s.RuntimeMode = "本机 CLI"; eng.Save(); Toast("已切换为本机真实 CLI：发送将启动本机 claude / codex 子进程并使用你的真实账号额度。"); } },
                new MenuOption { Label = "演示沙盒（不调用外部模型，仅演示界面流转）", Icon = "eye", Hint = s.RuntimeMode == "演示沙盒" ? "✓" : "", Action = () => { s.RuntimeMode = "演示沙盒"; eng.Save(); Toast("当前为演示沙盒模式：回复由内置模拟器生成，不会消耗真实额度，也不产生真实代码修改。"); } }
            };
            OpenMenu(anchor, opts, "运行引擎（明确区分真实 CLI 与演示沙盒）");
        }

        public Session pendingCliSession = null;

        private void OpenWorkspacePickerFor(Session s, RectangleF anchor)
        {
            if (s == null) return;
            List<MenuOption> opts = new List<MenuOption>();
            List<string> dirs = new List<string>();
            if (!string.IsNullOrEmpty(s.WorkspacePath) && Directory.Exists(s.WorkspacePath)) dirs.Add(s.WorkspacePath);
            foreach (string wp in eng.State.WorkspacePaths)
            {
                if (Directory.Exists(wp) && !dirs.Any(d => string.Equals(d, wp, StringComparison.OrdinalIgnoreCase))) dirs.Add(wp);
            }
            if (Directory.Exists(eng.ActiveFolder) && !dirs.Any(d => string.Equals(d, eng.ActiveFolder, StringComparison.OrdinalIgnoreCase))) dirs.Add(eng.ActiveFolder);
            foreach (string dir in dirs.Take(8))
            {
                string dCap = dir;
                string nm = Path.GetFileName(dCap.TrimEnd('\\'));
                opts.Add(new MenuOption { Label = nm, Icon = "folder", Hint = s.WorkspacePath == dCap ? "✓ 当前" : dCap, Action = () =>
                {
                    s.WorkspacePath = dCap; s.WorkspaceName = string.IsNullOrEmpty(nm) ? dCap : nm;
                    eng.LoadFolder(dCap);
                    eng.Save();
                    Toast("会话工作目录已设为 " + dCap + "（下次启动 CLI 时生效）");
                } });
            }
            opts.Add(new MenuOption { Label = "浏览本机文件夹添加新目录…", Icon = "folder", Action = () =>
            {
                using (FolderBrowserDialog fbd = new FolderBrowserDialog())
                {
                    fbd.Description = "选择本机工作目录（出于安全不允许选择用户主目录或盘符根目录）";
                    if (!string.IsNullOrEmpty(s.WorkspacePath) && Directory.Exists(s.WorkspacePath)) fbd.SelectedPath = s.WorkspacePath;
                    if (fbd.ShowDialog(this) == DialogResult.OK)
                    {
                        if (eng.AddWorkspaceFolder(fbd.SelectedPath, out string reason))
                        {
                            s.WorkspacePath = fbd.SelectedPath; s.WorkspaceName = new DirectoryInfo(fbd.SelectedPath).Name;
                            eng.Save();
                            Toast("已添加并切换到工作目录：" + fbd.SelectedPath);
                        }
                        else Toast("无法添加该目录：" + reason);
                    }
                }
            } });
            opts.Add(new MenuOption { Label = "打开此目录的文件与 Git 面板", Icon = "git", Action = () => { eng.LoadFolder(s.WorkspacePath); eng.RunGitStatusReadOnly(); Navigate("workspaces"); } });
            OpenMenu(anchor, opts, "会话工作目录 Workspace（当前空间目录隔离）");
        }

        private void SubmitTileInputImpl(string id, string txt)
        {
            Session s = eng.GetSession(id);
            if (s == null || string.IsNullOrWhiteSpace(txt)) return;
            if (s.Kind == "terminal")
            {
                if (txt.Trim().Equals("cls", StringComparison.OrdinalIgnoreCase)) { s.Turns.Clear(); eng.SendToSession(s, "cls"); return; }
                eng.SendToSession(s, txt);
                return;
            }
            SendGateResult gate = CoreLogic.EvaluateSendPermission(s, eng.State.ActiveMemberName, eng.CurrentMemberRole(), eng.GetCurrentSpace().IsCollab);
            if (!gate.Allowed)
            {
                if (gate.SuggestFork)
                {
                    Session fs = eng.ForkSession(s, eng.State.CurrentSpaceId);
                    if (fs != null)
                    {
                        SelectSessionInStage(fs.Id);
                        eng.SendToSession(fs, txt);
                        Toast("原会话不可直接发送：" + gate.Message + " —— 已为你自动 Lazy Fork 到自己的会话并发送！");
                        return;
                    }
                }
                Toast("无法发送：" + gate.Message);
                return;
            }
            if (txt.Trim().Equals("/compact", StringComparison.OrdinalIgnoreCase)) { eng.CompactSession(s); Toast("已请求压缩上下文"); return; }
            eng.SendToSession(s, txt);
            // 发送后自动把滚动位置吸到底部以查看新回复与流式工具调用
            for (int i = 0; i < 4; i++)
            {
                if (CurGroup.GetIdAt(i) == s.Id) tileScrollBottom[GetSlotScrollKey(i)] = 0f;
            }
        }

        // ---------------- Context menus & actions ----------------
        private void CloseTabInSlot(int slotIdx, int tabIdx)
        {
            TileSlot slot = CurGroup.Slots[slotIdx];
            if (tabIdx < 0 || tabIdx >= slot.Items.Count) return;
            string removed = slot.Items[tabIdx];
            Session rs = eng.GetSession(removed);
            if (rs != null && rs.Kind == "terminal") eng.CloseSessionTerminal(rs);
            slot.Items.RemoveAt(tabIdx);
            slot.Active = Math.Max(0, Math.Min(slot.Active, slot.Items.Count - 1));
        }

        private void CloseGroup(int idx)
        {
            if (idx < 0 || idx >= groups.Count) return;
            groups.RemoveAt(idx);
            activeGroup = Math.Max(0, Math.Min(activeGroup, groups.Count - 1));
            Toast("已关闭分组视图；其中会话继续在后台运行");
        }

        private void AddNewGroup()
        {
            string sid = eng.State.CurrentSpaceId;
            GroupModel ng = new GroupModel { Name = "分组 " + (groups.Count + 1), Layout = "single", SpaceId = sid };
            Session first = eng.VisibleSessions().FirstOrDefault(s => !s.Archived && s.Kind != "terminal");
            if (first != null) ng.Slots[0].Current = first.Id;
            groups.Add(ng);
            activeGroup = groups.Count - 1;
            Toast("已新建独立分组视图「" + ng.Name + "」（仅属于当前空间）");
        }

        private void OpenTerminalInFocusedSlot()
        {
            Session t = eng.CreateTerminalSession();
            int idx = Math.Min(CurGroup.FocusedSlot, LayoutSlotCount(CurGroup.Layout) - 1);
            CurGroup.FocusedSlot = idx;
            CurGroup.Slots[idx].Current = t.Id;
            page = "sessions";
            CloseTransient();
            Toast("已启动真实本机 CMD 终端窗格");
        }

        private void OpenStackTabMenu(int slotIdx, RectangleF anchor)
        {
            List<MenuOption> opts = new List<MenuOption>();
            opts.Add(new MenuOption { Label = "新建会话到当前标签栈…", Icon = "plus", Action = () => OpenNewSessionModal() });
            opts.Add(new MenuOption { Label = "打开本机命令提示符标签", Icon = "terminal", Action = () => OpenTerminalInFocusedSlot() });
            foreach (Session s in eng.VisibleSessions().Where(x => !x.Archived).Take(18))
            {
                Session cap = s;
                opts.Add(new MenuOption { Label = s.Title, Icon = s.Kind == "terminal" ? "terminal" : "bot", Hint = s.Agent.Contains("Codex") ? "Codex" : "Claude", Action = () =>
                {
                    CurGroup.FocusedSlot = slotIdx;
                    CurGroup.Slots[slotIdx].Current = cap.Id;
                } });
            }
            opts.Add(new MenuOption { Label = "把资料库文档放进共享文档列（不进会话栈）…", Icon = "library", Action = () => OpenAddDocToStackMenu(CurGroup, anchor) });
            OpenMenu(anchor, opts, "向窗格标签栈添加会话（文档请走右侧共享文档列）");
        }

        private void OpenSessionContextMenuImpl(Session s, RectangleF anchor)
        {
            if (s == null) return;
            GroupModel gr = CurGroup;
            bool isShared = s.SharedWithMembers;
            List<MenuOption> opts = new List<MenuOption>();
            opts.Add(new MenuOption { Label = "聚焦并查看会话", Icon = "eye", Action = () => SelectSessionInStage(s.Id) });
            opts.Add(new MenuOption { Label = "Fork 到我这儿（Lazy Fork）", Icon = "branch", Hint = "首次发消息才 fork", Action = () => ForkToMe(s) });
            opts.Add(new MenuOption { Label = isShared ? "取消共享给空间成员（仅创建者/Owner 可见）" : "共享给当前空间成员", Icon = "share", Action = () =>
            {
                s.SharedWithMembers = !isShared;
                eng.Save();
                Toast(s.SharedWithMembers ? "已共享给空间成员：成员可查看，但发送/回答权限受 Mira 规则锁限制。" : "已取消共享：私人会话仅创建者本人与空间 Owner 可见。");
            } });
            opts.Add(new MenuOption { Label = "共享文档栈：添加当前工作区文档…", Icon = "file", Action = () => OpenAddDocToStackMenu(gr, anchor) });
            if (s.Kind != "terminal")
            {
                opts.Add(new MenuOption { Label = "运行 /compact 压缩上下文", Icon = "refresh", Action = () => { eng.CompactSession(s); } });
                opts.Add(new MenuOption { Label = "打开运行引擎设置（本机 CLI / 演示沙盒）", Icon = "gear", Action = () => OpenRuntimePicker(s, anchor) });
            }
            if (!string.IsNullOrEmpty(s.CliSessionId) || !string.IsNullOrEmpty(s.ForkFromCliSessionId))
            {
                string nativeId = !string.IsNullOrEmpty(s.CliSessionId) ? s.CliSessionId : s.ForkFromCliSessionId;
                string cmdTxt = (s.Agent.Contains("Codex") ? "codex resume " : "claude --resume ") + nativeId;
                opts.Add(new MenuOption { Label = "复制 CLI 恢复命令", Icon = "copy", Hint = "可复制到终端执行", Action = () =>
                {
                    try { Clipboard.SetText(cmdTxt); Toast("已复制恢复命令：" + cmdTxt); } catch { Toast("复制失败"); }
                } });
            }
            opts.Add(new MenuOption { Label = s.Archived ? "取消归档会话" : "归档会话（移出活跃列表，可恢复）", Icon = "archive", Action = () => { s.Archived = !s.Archived; eng.Save(); Toast(s.Archived ? "会话已归档。" : "已取消归档。"); } });
            opts.Add(new MenuOption { Label = "删除会话（连同展示记录移除）", Icon = "close", Danger = true, Action = () =>
            {
                eng.State.Sessions.RemoveAll(x => x.Id == s.Id);
                foreach (GroupModel g2 in groups) foreach (TileSlot sl2 in g2.Slots) { if (sl2.Items.Remove(s.Id)) sl2.Active = Math.Max(0, Math.Min(sl2.Active, sl2.Items.Count - 1)); }
                eng.Save();
                Toast("已删除会话记录。");
            } });
            OpenMenu(anchor, opts, s.Title);
        }

        private Session pendingDeleteSession = null;

        private string SafeFile(string s)
        {
            foreach (char c in System.IO.Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return s;
        }

        public void SelectSessionInStageImpl(string id)
        {
            Session s = eng.GetSession(id);
            if (s == null) return;
            if (s.Archived) s.Archived = false;
            page = "sessions";
            CloseTransient();
            GroupModel gr = CurGroup;
            // If already visible in any slot of current group, focus it
            for (int i = 0; i < LayoutSlotCount(gr.Layout); i++)
            {
                int found = gr.Slots[i].Items.IndexOf(id);
                if (found >= 0) { gr.Slots[i].Active = found; gr.FocusedSlot = i; return; }
            }
            int target = gr.FocusedSlot;
            if (target >= LayoutSlotCount(gr.Layout)) target = 0;
            gr.Slots[target].Current = id;
            gr.FocusedSlot = target;
        }

        public void OpenDocumentInPanel(LibraryItem lib)
        {
            if (lib == null) return;
            GroupModel gr = CurGroup;
            int colsBefore = gr.DocumentStack != null ? 1 : 0;
            bool alreadyOpen = gr.DocumentStack != null && gr.DocumentStack.Items.Contains(lib.Id);
            CoreLogic.OpenDocumentInGroup(gr, lib.Id, out bool openedNewColumn);
            if (page != "sessions")
            {
                // 从 Library / 搜索等处打开文档时，切回舞台以便并排查看文档列与会话
                Navigate("sessions");
            }
            pageScroll = 0;
            Toast(openedNewColumn ? ("已在舞台右侧新开共享文档列（会话区自动让宽）· " + lib.Title)
                                  : ("文档列已存在：已复用并切换到该文档 Tab · " + lib.Title));
        }

        private void OpenLibraryContextMenu(LibraryItem lib, RectangleF anchor)
        {
            OpenMenu(anchor, new List<MenuOption>
            {
                MenuOption.Of("在右侧文档栏打开", "file", "不遮挡 Agent", () => OpenDocumentInPanel(lib)),
                MenuOption.Of("复制全文到剪贴板", "copy", "", () => { try { Clipboard.SetText(lib.Content); Toast("已复制文档内容"); } catch { } }),
                MenuOption.Of("导出为 Markdown 文件到 ~/.btx/exports", "export", "", () => { string p = eng.SaveMarkdownToDisk(SafeFile(lib.Title) + (lib.Title.EndsWith(".md") ? "" : ".md"), lib.Content); Toast("已导出：" + p); })
            }, lib.Title);
        }

        // ---------------- Chats page (Mira Bot welcome + handoff cards) ----------------
        private void DrawChatsStage(Graphics g, RectangleF r)
        {
            Kit.Paper(g, r);
            Channel ch = CurrentMainChannel();
            ch.Unread = 0;

            // Header
            RectangleF hdr = new RectangleF(r.X, r.Y, r.Width, 58);
            using (SolidBrush hb = new SolidBrush(Theme.Panel)) g.FillRectangle(hb, hdr);
            Kit.Line(g, r.X, hdr.Bottom, r.Right, hdr.Bottom, Theme.Border, 1f);

            if (ch.Kind == "bot") Gfx.Mascot(g, new RectangleF(r.X + 16, hdr.Y + 13, 32, 31), RunningCount > 0 ? "running" : "idle");
            else Kit.Avatar(g, new RectangleF(r.X + 16, hdr.Y + 13, 32, 32), ch.Kind == "channel" ? "#" : ch.Name, ch.Kind == "channel" ? Theme.MetroTeal : Theme.MetroPurple, true);

            Kit.Text(g, ch.Name, new RectangleF(r.X + 58, hdr.Y + 7, 220, 26), Theme.F(12f, FontStyle.Bold), Theme.Ink);
            float tagX = r.X + 58 + Gfx.Measure(g, ch.Name, Theme.F(12f, FontStyle.Bold)).Width + 10;
            if (ch.Kind == "bot") Gfx.Pill(g, tagX, hdr.Y + 11, "协调器 Ask me", Color.FromArgb(225, 238, 255), Theme.Accent, Color.Empty, Theme.F(8f, FontStyle.Bold));
            else if (ch.Kind == "channel") Gfx.Pill(g, tagX, hdr.Y + 11, "空间频道", Theme.PanelAlt, Theme.Sub, Color.Empty, Theme.F(8f));
            string hdrDesc = ch.Kind == "bot" ? ("调度大脑：" + eng.AiBrainLabel() + " · 意图理解 / 拆单 / 回复均由真实大模型生成") : ch.Desc;
            Kit.Text(g, hdrDesc, new RectangleF(r.X + 58, hdr.Y + 31, r.Width - 280, 22), Theme.F(8.5f), Theme.Sub, StringAlignment.Near, StringAlignment.Center, false, true);

            RectangleF bAll = new RectangleF(r.Right - 206, hdr.Y + 14, 124, 30);
            Gfx.Button(g, bAll, "所有助手工作项", Theme.F(8.5f), "normal", Hov(bAll), false);
            RegHit(bAll, "chat-open-items-dock", () => { rightDock = rightDock == "items" ? "none" : "items"; }, "在右侧打开「全部助手工作项」栏");
            RectangleF bShare = new RectangleF(r.Right - 74, hdr.Y + 14, 60, 30);
            Gfx.Button(g, bShare, "分享", Theme.F(8.5f), "normal", Hov(bShare), false);
            RegHit(bShare, "chat-share", () => { charmsMode = "share"; CloseOtherPopups(); charmsMode = "share"; }, "导出或分享本次讨论纪要");

            float composerH = 112;
            RectangleF composerArea = new RectangleF(r.X + 20, r.Bottom - composerH - 12, r.Width - 40, composerH);
            DrawMainChatComposer(g, ch, composerArea);

            RectangleF msgView = new RectangleF(r.X + 14, hdr.Bottom + 6, r.Width - 28, composerArea.Y - (hdr.Bottom + 6) - 10);

            // Measure message blocks bottom-anchored
            float totalH = 12;
            bool hasUserMsg = ch.Messages.Any(m => m.Kind == "user");
            // Mutual exclusion: empty-bot Hero replaces message list (no stacked intro bubble); once user speaks, pure conversation stream.
            float heroH = (ch.Kind == "bot" && !hasUserMsg) ? (msgView.Width > 620 ? 312 : 356) : 0;
            totalH += heroH;
            List<ChatMessage> visibleMsgs = heroH > 0 ? new List<ChatMessage>() : ch.Messages;
            List<float> msgHeights = new List<float>();
            foreach (ChatMessage m in visibleMsgs)
            {
                float mh = CalcChatMsgHeight(g, m, msgView.Width - 60);
                msgHeights.Add(mh); totalH += mh + 12;
            }
            float thinkingH = (ch.BotThinking && heroH <= 0) ? 70f : 0f;
            if (thinkingH > 0) totalH += thinkingH + 12;
            totalH += 10;
            float maxScroll = Math.Max(0, totalH - msgView.Height);
            float sb = Math.Max(0, Math.Min(chatScrollBottom, maxScroll));
            chatScrollBottom = sb;
            float y = Math.Min(msgView.Y + 6, msgView.Bottom - totalH + sb + 10);

            System.Drawing.Region oldClip = g.Clip;
            using (GraphicsPath cp = Gfx.RR(msgView, 0)) g.SetClip(cp);
            if (heroH > 0) DrawBotWelcomeHero(g, new RectangleF(msgView.X + 12, y, msgView.Width - 30, heroH));
            y += heroH;

            for (int i = 0; i < visibleMsgs.Count; i++)
            {
                float mh = msgHeights[i];
                if (y + mh > msgView.Y - 40 && y < msgView.Bottom + 40) DrawChatMessageBlock(g, ch, visibleMsgs[i], msgView.X + 12, y, msgView.Width - 34, mh);
                y += mh + 12;
            }
            if (thinkingH > 0)
            {
                if (y + thinkingH > msgView.Y - 40 && y < msgView.Bottom + 40) DrawBotThinkingBlock(g, msgView.X + 12, y, msgView.Width - 34, thinkingH);
                y += thinkingH + 12;
            }
            g.Clip = oldClip;

            if (maxScroll > 8)
                Gfx.ScrollBar(g, new RectangleF(r.Right - 12, msgView.Y + 4, 10, msgView.Height - 8), maxScroll > 0 ? sb / maxScroll : 0, Math.Min(1, msgView.Height / totalH));
        }

        private void DrawBotWelcomeHero(Graphics g, RectangleF r)
        {
            Kit.FillRR(g, r, 10, Theme.Panel);
            Lattice.CardWash(g, r, Theme.Radius(10f), 0.95f, true);   // 格点洗底：点阵行波 + 网格骨架解构
            Kit.DrawRR(g, r, 10, Theme.BorderSoft, 1f);
            Lattice.Brackets(g, r, Theme.Dark ? Color.FromArgb(120, 150, 200, 255) : Color.FromArgb(120, Theme.Accent), 14f, 1.8f, -5f);
            Lattice.EdgeTicks(g, new RectangleF(r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2), Theme.Dark ? Color.FromArgb(46, 160, 200, 255) : Color.FromArgb(40, Theme.Accent), 24f, 3f);
            RectangleF mascotR = new RectangleF(r.X + 18, r.Y + 14, 36, 34);
            Gfx.Mascot(g, mascotR, RunningCount > 0 ? "running" : "idle");

            Kit.Text(g, "把你的目标交给 BTX Bot", new RectangleF(r.X + 64, r.Y + 14, Math.Max(160, r.Width - 250), 28), Theme.F(14f, FontStyle.Bold), Theme.Ink, StringAlignment.Near, StringAlignment.Center, false, true);
            Kit.Text(g, "真实 AI 调度大脑：" + eng.AiBrainLabel() + " 先理解意图再决定答复 / 拆单 / 派给谁 · 点卡片立即执行，铅笔仅填入输入框", new RectangleF(r.X + 64, r.Y + 42, Math.Max(160, r.Width - 80), 22), Theme.F(8.2f), Theme.Sub, StringAlignment.Near, StringAlignment.Center, false, true);

            RectangleF shuffleB = new RectangleF(r.Right - 116, r.Y + 18, 100, 26);
            Kit.FillRR(g, shuffleB, 13, Hov(shuffleB) ? Color.FromArgb(222, 238, 255) : Theme.PanelAlt);
            Kit.DrawRR(g, shuffleB, 13, Theme.Border, 1f);
            Gfx.Icon(g, "refresh", shuffleB.X + 15, shuffleB.Y + 13, 12, Theme.Accent);
            Kit.Text(g, "换一批建议", new RectangleF(shuffleB.X + 26, shuffleB.Y, shuffleB.Width - 28, shuffleB.Height), Theme.F(7.8f, FontStyle.Bold), Theme.Accent, StringAlignment.Near, StringAlignment.Center, false, false);
            RegHit(shuffleB, "hero-shuffle-btn", () => { heroSuggestBatch++; Invalidate(); }, "Shuffle：换一批新的任务建议");
            RegIntro(shuffleB, "hero-shuffle-btn", "refresh", "Shuffle · 换一批建议", "智能建议", "在 3 组任务建议之间循环切换；建议只是提示词模板，点击卡片才会真实交给 Bot 执行。", "", "当前第 " + ((Math.Abs(heroSuggestBatch) % 3) + 1) + " / 3 组", Theme.Accent, "点击换一批");

            string[][] sets =
            {
                new[] { "梳理工作区结构", "排查并修复一个问题", "实现一个实用小工具", "梳理工作区结构与模块职责，写一份中文说明文档保存到资料库", "先运行 git status 查看当前改动，找出潜在问题并给出修复建议", "在当前工作目录写一个 Python 小脚本整理文件，并解释用法" },
                new[] { "两个 Agent 并排对比", "生成提交信息草稿", "写一个单元测试", "让 Claude Code 与 Codex 各分析一次这个目录，对比结论", "分析当前未提交的 git 改动，给出简洁准确的 commit message 建议", "阅读工作区核心代码，为关键函数补充边界情况测试用例" },
                new[] { "整理待办与文档", "代码安全巡检", "制作 README 摘要", "列出当前项目文件清单，按模块归类并写成 Markdown 笔记保存到资料库", "只读检查项目配置与脚本，列出可能泄露密钥或风险命令的位置", "阅读现有代码结构，起草一份清晰的 README 使用说明草稿" }
            };
            string[] cur = sets[Math.Abs(heroSuggestBatch) % sets.Length];
            string[] titles = { cur[0], cur[1], cur[2] };
            string[] prompts = { cur[3], cur[4], cur[5] };
            string[] metas = { "保存结果到资料库", "Git 工作区真实检查", "真实 CLI 执行" };
            Color[] colors = { Theme.MetroCoral, Theme.MetroTeal, Theme.MetroPurple };
            string[] icons = { "folder", "branch", "terminal" };

            float cardY = r.Y + 72;
            bool horiz = r.Width > 620;
            for (int i = 0; i < 3; i++)
            {
                float cw = horiz ? (r.Width - 28) / 3f : r.Width;
                float chH = horiz ? 156 : 92;
                RectangleF cr = new RectangleF(r.X + 12 + (horiz ? i * (cw + 2) : 0) + (horiz ? i * 8 : 0), horiz ? cardY : cardY + i * (chH + 8), cw - (horiz ? 2 : 0), chH);
                // recompute clean evenly spaced 3 cards
                float gapX = 10;
                float realCw = horiz ? (r.Width - 24 - gapX * 2) / 3f : r.Width - 24;
                cr = new RectangleF(r.X + 12 + (horiz ? i * (realCw + gapX) : 0), horiz ? cardY : cardY + i * (chH + 8), realCw, chH);
                if (i == 0) lastHeroCard0Rect = cr;
                bool hov = Hov(cr);
                Gfx.Shadow(g, cr, 8);
                Kit.FillRR(g, cr, 8, Theme.Panel);
                Kit.DrawRR(g, cr, 8, hov ? Theme.Accent : Theme.Border, hov ? 1.4f : 1f);
                if (hov) Lattice.Brackets(g, cr, Theme.Accent, 11f, 2.1f, 4.5f);
                Kit.FillRR(g, new RectangleF(cr.X + 1, cr.Y + 1, cr.Width - 2, 4), 2, colors[i]);
                Kit.FillRR(g, new RectangleF(cr.X + 12, cr.Y + 12, 26, 26), 6, colors[i]);
                Gfx.Icon(g, icons[i], cr.X + 25, cr.Y + 25, 14, Color.White);
                Kit.Text(g, titles[i], new RectangleF(cr.X + 44, cr.Y + 11, cr.Width - 88, 28), Theme.F(9.6f, FontStyle.Bold), Theme.Ink, StringAlignment.Near, StringAlignment.Center, false, true);

                // Pencil icon (fill input only) at top-right or bottom-right (官方语义：铅笔=填入，卡片=立即运行)
                RectangleF penR = new RectangleF(cr.Right - 34, cr.Y + 11, 26, 26);
                if (Hov(penR)) Kit.Win7Selection(g, penR, true);
                Gfx.Icon(g, "edit", penR.X + 13, penR.Y + 13, 13, Theme.Accent);
                string promptCap = prompts[i];
                string chIdCap = CurrentBotChannel().Id;
                RegHit(penR, "hero-pen-" + heroSuggestBatch + "-" + i, () =>
                {
                    chatBox.Text = promptCap;
                    chatBox.Visible = true;
                    chatBox.Focus();
                    Toast("已填入输入框（未运行）：你可以修改后再按 Enter 发送。");
                }, "仅填入输入框（不运行、不计费）");

                if (horiz)
                {
                    Kit.Text(g, prompts[i], new RectangleF(cr.X + 12, cr.Y + 46, cr.Width - 24, 64), Theme.F(8.1f), Theme.Sub, StringAlignment.Near, StringAlignment.Near, true, true);
                    Kit.Text(g, "▶ 点击立即执行 · " + metas[i], new RectangleF(cr.X + 12, cr.Bottom - 28, cr.Width - 24, 24), Theme.F(7.6f, FontStyle.Bold), colors[i], StringAlignment.Near, StringAlignment.Center, false, true);
                }
                else
                {
                    Kit.Text(g, "点击立即交给 Bot 执行", new RectangleF(cr.X + 44, cr.Bottom - 28, cr.Width - 52, 22), Theme.F(7.6f, FontStyle.Bold), colors[i]);
                }
                RegHit(new RectangleF(cr.X, cr.Y, cr.Width, cr.Height), "hero-card-run-" + heroSuggestBatch + "-" + i, () =>
                {
                    // 卡片主体：立即交给 Bot 真实派单执行
                    eng.HandToBot(promptCap, chIdCap);
                    chatScrollBottom = 0;
                    Toast("已把任务交给 BTX Bot 派单执行，进度与结果会实时回流到这里。");
                }, "点击立即交给 BTX Bot 派单执行（点铅笔图标则只填入输入框）");
                RegIntro(new RectangleF(cr.X, cr.Y, cr.Width, cr.Height), "hero-card-" + i, icons[i], titles[i], "智能建议卡 · " + metas[i], prompts[i], "", "第 " + ((Math.Abs(heroSuggestBatch) % sets.Length) + 1) + "/" + sets.Length + " 组 · 交给真实 AI 大脑理解", colors[i], "点击卡片立即执行 · 铅笔仅填入输入框");
            }

            float fy = horiz ? (cardY + 166) : (cardY + 3 * 100 + 8);
            if (fy + 24 < r.Bottom)
            {
                Kit.Text(g, "成果归档去向：", new RectangleF(r.X + 12, fy, 90, 24), Theme.F(8.2f), Theme.Sub);
                float fx = r.X + 104;
                string[] destNames = { "工作项", "资料库", "自动化", "会话" };
                string[] destPages = { "items", "library", "automations", "sessions" };
                for (int i = 0; i < 4; i++)
                {
                    RectangleF dr = new RectangleF(fx, fy, 68, 24);
                    if (Hov(dr)) Kit.Win7Selection(g, dr, true);
                    Kit.Text(g, destNames[i], dr, Theme.F(8f, FontStyle.Bold), Theme.Ink, StringAlignment.Center);
                    string dp = destPages[i];
                    RegHit(dr, "hero-dest-" + i, () => Navigate(dp), "打开" + destNames[i]);
                    fx += 74;
                }
            }
        }

        // BTX Bot 正在等待真实 AI 大脑返回时的思考气泡（含引擎名与动态省略号；计入滚动高度）
        private void DrawBotThinkingBlock(Graphics g, float x, float y, float w, float h)
        {
            RectangleF card = new RectangleF(x, y, w, h);
            Kit.FillRR(g, card, 8, Theme.Panel);
            Lattice.CardWash(g, card, Theme.Radius(8f), 0.9f, true);   // 思考中的格点行波 + 骨架解构
            Kit.DrawRR(g, card, 8, Color.FromArgb(172, 206, 240), 1f);
            Lattice.Brackets(g, card, Color.FromArgb(150, Theme.Accent), 8f, 1.6f, -3f);
            Kit.FillRR(g, new RectangleF(card.X, card.Y + 10, 3.5f, card.Height - 20), 1.5f, Theme.Accent);
            Gfx.Mascot(g, new RectangleF(card.X + 12, card.Y + 10, 26, 25), "running");
            int dots = (Environment.TickCount / 350) % 4;
            string label = "BTX Bot 正在思考" + new string('·', dots);
            Kit.Text(g, label, new RectangleF(card.X + 46, card.Y + 6, card.Width - 170, 24), Theme.F(9.2f, FontStyle.Bold), Theme.Ink);
            Kit.Text(g, "真实调用中", new RectangleF(card.Right - 106, card.Y + 6, 94, 24), Theme.F(7.6f, FontStyle.Bold), Theme.Accent, StringAlignment.Far);
            Kit.Text(g, "真实 AI 调度 · " + eng.AiBrainLabel() + " · 正在理解意图、决定是否拆单与派给哪位助手…", new RectangleF(card.X + 46, card.Y + 30, card.Width - 60, 24), Theme.F(8f), Theme.Sub, StringAlignment.Near, StringAlignment.Center, false, true);
        }

        private float CalcChatMsgHeight(Graphics g, ChatMessage m, float w)
        {
            Font bf = Theme.F(9f);
            float th = WrapMeasure(g, m.Text, bf, w - 40).Height;
            int wiCount = m.WorkItemIds != null ? m.WorkItemIds.Count : 0;
            return 26 + th + 12 + (wiCount > 0 ? (wiCount * 44 + 12) : 0);
        }

        private void DrawChatMessageBlock(Graphics g, Channel ch, ChatMessage m, float x, float y, float w, float h)
        {
            if (m.Kind == "user")
            {
                // Mira user turn: clean card with blue left accent on warm surface
                float bw = Math.Min(w - 70, Math.Max(160, WrapMeasure(g, m.Text, Theme.F(9f), w - 120).Width + 34));
                float bh = WrapMeasure(g, m.Text, Theme.F(9f), bw - 28).Height + 26;
                RectangleF bubble = new RectangleF(x + w - bw, y, bw, Math.Max(44, bh));
                Kit.FillGrad(g, bubble, 8, Theme.Dark ? Color.FromArgb(45, 72, 114) : Color.FromArgb(235, 244, 255), Theme.Dark ? Color.FromArgb(37, 60, 96) : Color.FromArgb(219, 236, 254));
                Kit.DrawRR(g, bubble, 8, Theme.Dark ? Color.FromArgb(80, 126, 192) : Color.FromArgb(172, 206, 240), 1f);
                Kit.Avatar(g, new RectangleF(bubble.X - 36, y + 2, 28, 28), "我", Theme.MetroTeal, false);
                Kit.Text(g, "你  ·  " + m.TimeText, new RectangleF(bubble.X + 12, bubble.Y + 3, bubble.Width - 24, 20), Theme.F(7.8f, FontStyle.Bold), Theme.Dark ? Color.FromArgb(146, 202, 255) : Theme.Accent);
                Kit.Text(g, m.Text, new RectangleF(bubble.X + 12, bubble.Y + 22, bubble.Width - 22, bubble.Height - 24), Theme.F(9f), Theme.Ink, StringAlignment.Near, StringAlignment.Near, true);
                return;
            }

            RectangleF card = new RectangleF(x, y, w, h);
            bool isBot = m.Kind == "bot";
            Kit.FillRR(g, card, 8, Theme.Panel);
            Kit.DrawRR(g, card, 8, isBot ? Color.FromArgb(172, 206, 240) : Theme.Border, 1f);
            if (isBot)
            {
                Kit.FillRR(g, new RectangleF(card.X, card.Y + 10, 3.5f, card.Height - 20), 1.5f, Theme.Accent);
                Gfx.Mascot(g, new RectangleF(card.X + 12, card.Y + 10, 26, 25), RunningCount > 0 ? "running" : "idle");
            }
            else
            {
                Assistant a = eng.State.Assistants.FirstOrDefault(p => p.Name == m.Sender);
                Kit.Avatar(g, new RectangleF(card.X + 12, card.Y + 10, 26, 26), m.Sender, a != null ? a.AccentColor : Theme.MetroPurple, true);
            }
            Kit.Text(g, m.Sender, new RectangleF(card.X + 46, card.Y + 6, card.Width - 130, 24), Theme.F(9.2f, FontStyle.Bold), Theme.Ink);
            Kit.Text(g, m.TimeText, new RectangleF(card.Right - 72, card.Y + 6, 60, 24), Theme.FL(8f), Theme.Dim, StringAlignment.Far);
            if (!string.IsNullOrEmpty(m.Brain))
            {
                Font bf = Theme.F(7.1f, FontStyle.Bold);
                string btxt = AiBrain.Head("AI · " + m.Brain, 30);
                float bw = Gfx.Measure(g, btxt, bf).Width + 20;
                float bx = card.X + 46 + Gfx.Measure(g, m.Sender, Theme.F(9.2f, FontStyle.Bold)).Width + 8;
                if (bx + bw <= card.Right - 78)
                    Gfx.Pill(g, bx, card.Y + 10, btxt, Color.FromArgb(222, 240, 236), Theme.MetroTeal, Color.Empty, bf);
            }
            Kit.Text(g, m.Text, new RectangleF(card.X + 46, card.Y + 30, card.Width - 60, h - 36), Theme.F(9f), Theme.Ink, StringAlignment.Near, StringAlignment.Near, true);

            if (m.WorkItemIds != null && m.WorkItemIds.Count > 0)
            {
                float wy = card.Y + 34 + WrapMeasure(g, m.Text, Theme.F(9f), card.Width - 64).Height + 6;
                foreach (string wid in m.WorkItemIds)
                {
                    WorkItem wi = eng.GetWorkItem(wid);
                    if (wi == null) continue;
                    Session ls = wi.SessionIds.Count > 0 ? eng.GetSession(wi.SessionIds[0]) : null;
                    RectangleF wr = new RectangleF(card.X + 46, wy, card.Width - 62, 38);
                    Kit.FillRR(g, wr, 5, Theme.CardSoft);
                    Kit.DrawRR(g, wr, 5, wi.State == "NeedsYou" ? Color.FromArgb(224, 176, 92) : Theme.BorderSoft, 1f);
                    Color sc = Theme.StateColor(wi.State == "NeedsYou" ? "NeedsYou" : (wi.State == "Done" ? "Done" : "Running"));
                    Gfx.FillEllipse(g, wr.X + 11, wr.Y + 15, 8, 8, sc);
                    string who = wi.Assignees.Count > 0 ? wi.Assignees[0] : "助手";
                    string stTxt = wi.State == "Done" ? "已完成 · 点击查看结果" : (wi.State == "NeedsYou" ? "待你确认 · 需要拍板" : (ls != null ? ls.CurrentActivity : "正在处理…"));
                    if (stTxt.Length > 32) stTxt = stTxt.Substring(0, 31) + "…";
                    Kit.Text(g, who + "  ·  " + stTxt, new RectangleF(wr.X + 26, wr.Y, wr.Width - 126, 38), Theme.F(8.2f, wi.State == "NeedsYou" ? FontStyle.Bold : FontStyle.Regular), wi.State == "NeedsYou" ? Color.FromArgb(186, 108, 0) : Theme.Ink);
                    string openLabel = ls != null ? "打开会话 →" : "查看详情 →";
                    Kit.Text(g, openLabel, new RectangleF(wr.Right - 98, wr.Y, 90, 38), Theme.F(8.2f, FontStyle.Bold), Theme.Accent, StringAlignment.Far);
                    string sid = ls != null ? ls.Id : "";
                    string widCap = wi.Id;
                    RegHit(wr, "chat-wi-" + widCap + "-" + wy.ToString("0"), () =>
                    {
                        selectedWorkItemId = widCap;
                        if (sid != "") SelectSessionInStage(sid); else Navigate("items");
                    }, "打开这项工作的底层会话（可直接接管方向盘）");
                    wy += 44;
                }
            }
        }

        private void DrawMainChatComposer(Graphics g, Channel ch, RectangleF r)
        {
            if (ch == null) return;
            Kit.FillRR(g, r, 10, Theme.InputBg);
            Kit.DrawRR(g, r, 10, chatBox.Focused ? Theme.Accent : Theme.Border, chatBox.Focused ? 1.4f : 1f);

            RectangleF topLine = new RectangleF(r.X + 14, r.Y + 7, r.Width - 28, 24);
            Kit.Text(g, ch.Kind == "bot" ? ("发给 BTX Bot（" + eng.GetCurrentSpace().Name + "） · @助手名 可点名指定助手") : ("发到频道 #" + ch.Name), topLine, Theme.F(7.6f), Theme.Dim);

            // Attach button (+)
            RectangleF plusB = new RectangleF(r.X + 10, r.Bottom - 48, 28, 30);
            Kit.FillRR(g, plusB, 6, Hov(plusB) ? Theme.CardSoft : Theme.PanelAlt);
            Gfx.Icon(g, "plus", plusB.X + 14, plusB.Y + 15, 14, Theme.Sub);
            RegHit(plusB, "main-chat-attach", () => AttachFilesToBox(chatBox), "把本机文件路径加入输入框（供 CLI 读取）");

            float sendW = 68;
            RectangleF sb = new RectangleF(r.Right - sendW - 12, r.Bottom - 48, sendW, 30);
            Gfx.Button(g, sb, "发送", Theme.F(8.4f, FontStyle.Bold), "primary", Hov(sb), false);
            RegHit(sb, "main-chat-send", () =>
            {
                string t = chatBox.Text;
                if (string.IsNullOrWhiteSpace(t)) return;
                chatBox.Clear();
                eng.SendChat(CurrentMainChannel(), t);
                chatScrollBottom = 0;
            }, "发送消息（Enter 发送，Shift+Enter 换行）");

            chatBoxShow = true;
            chatBoxRect = new RectangleF(plusB.Right + 8, r.Bottom - 46, Math.Max(40, sb.X - (plusB.Right + 8) - 8), 38);
            Kit.Text(g, "Enter 发送 · Shift+Enter 换行 · 额度来源：" + (eng.GetCurrentSpace().DefaultCreditSource ?? "Agent/Model 账号"), new RectangleF(r.X + 16, r.Y + 32, r.Width - 32, 20), Theme.F(7.2f), Theme.Dim);
        }

        // ---------------- Right dock ----------------
        private void DrawRightDock(Graphics g, RectangleF r)
        {
            Kit.Line(g, r.X, r.Y, r.X, r.Bottom, Theme.Border, 1f);
            using (SolidBrush b = new SolidBrush(Theme.ListBg)) g.FillRectangle(b, r);

            if (rightDock == "bot")
            {
                // DrawBotCompanionDock 自带顶栏、Tab 切换（Bot 对话 / 助手工作项）与底部多行输入
                DrawBotCompanionDock(g, r);
                return;
            }

            RectangleF hdr = new RectangleF(r.X, r.Y, r.Width, 44);
            Kit.FillGrad(g, hdr, 0, Theme.Panel, Theme.CardSoft);
            Kit.Line(g, r.X, hdr.Bottom, r.Right, hdr.Bottom, Theme.Border, 1f);
            RectangleF closeR = new RectangleF(r.Right - 30, hdr.Y + 12, 22, 20);
            Gfx.Icon(g, "close", closeR.X + 11, closeR.Y + 10, 11, Theme.Dim);
            RegHit(closeR, "dock-close", () => rightDock = "none", "收起右侧栏");

            if (rightDock == "items")
            {
                Gfx.Icon(g, "items", hdr.X + 20, hdr.Y + 22, 17, Theme.Accent);
                Kit.Text(g, "助手工作项", new RectangleF(hdr.X + 34, hdr.Y, r.Width - 120, hdr.Height), Theme.F(10f, FontStyle.Bold), Theme.Ink);
                RectangleF archB = new RectangleF(hdr.Right - 118, hdr.Y + 10, 84, 24);
                Gfx.Button(g, archB, "归档已读", Theme.F(7.4f), "normal", Hov(archB), false);
                RegHit(archB, "dock-arch-read", () => ArchiveReadWithUndo(), "一键归档已完成且已读的工作项（Toast 提供 6 秒 Undo 撤销）");
                DrawAssistantWorkItemsPanel(g, new RectangleF(r.X + 8, hdr.Bottom + 6, r.Width - 16, r.Bottom - hdr.Bottom - 12), true);
            }
            else if (rightDock == "credit")
            {
                Gfx.Icon(g, "coin", hdr.X + 20, hdr.Y + 22, 17, Theme.MetroAmber);
                Kit.Text(g, "Credit · 额度与用量", new RectangleF(hdr.X + 34, hdr.Y, r.Width - 90, hdr.Height), Theme.F(10f, FontStyle.Bold), Theme.Ink);
                DrawCreditDockPanel(g, new RectangleF(r.X + 12, hdr.Bottom + 10, r.Width - 24, r.Bottom - hdr.Bottom - 20));
            }
            else if (rightDock == "pages")
            {
                Gfx.Icon(g, "monitor", hdr.X + 20, hdr.Y + 22, 17, Theme.Accent);
                Kit.Text(g, "Remote desktop · Running pages", new RectangleF(hdr.X + 34, hdr.Y, r.Width - 90, hdr.Height), Theme.F(9f, FontStyle.Bold), Theme.Ink);
                DrawRunningPagesDock(g, new RectangleF(r.X + 12, hdr.Bottom + 10, r.Width - 24, r.Bottom - hdr.Bottom - 20));
            }
            else if (rightDock == "overview")
            {
                Gfx.Icon(g, "grid", hdr.X + 20, hdr.Y + 22, 17, Theme.Accent);
                Kit.Text(g, "空间概览 Overview", new RectangleF(hdr.X + 34, hdr.Y, r.Width - 90, hdr.Height), Theme.F(10f, FontStyle.Bold), Theme.Ink);
                DrawSpaceOverviewDock(g, new RectangleF(r.X + 14, hdr.Bottom + 12, r.Width - 28, r.Bottom - hdr.Bottom - 24));
            }
        }

        private float CalcDockMsgHeight(Graphics g, ChatMessage m, float w)
        {
            float th = WrapMeasure(g, m.Text, Theme.F(8.4f), w - 16).Height;
            return 24 + th + 10 + (m.WorkItemIds != null && m.WorkItemIds.Count > 0 ? Math.Min(3, m.WorkItemIds.Count) * 28 + 4 : 0);
        }

        private void DrawDockMsg(Graphics g, ChatMessage m, float x, float y, float w, float h)
        {
            bool user = m.Kind == "user";
            RectangleF r = new RectangleF(x, y, w, h);
            Kit.FillRR(g, r, 7, user ? Color.FromArgb(Theme.Dark ? 42 : 227, Theme.Dark ? 62 : 240, Theme.Dark ? 98 : 253) : Theme.Panel);
            Kit.DrawRR(g, r, 7, user ? Color.FromArgb(172, 206, 240) : Theme.BorderSoft, 1f);
            Kit.Text(g, m.Sender + " · " + m.TimeText, new RectangleF(r.X + 8, r.Y + 4, r.Width - 16, 20), Theme.F(7.5f, FontStyle.Bold), user ? Theme.Accent : Theme.Sub);
            Kit.Text(g, m.Text, new RectangleF(r.X + 8, r.Y + 22, r.Width - 16, r.Height - 26), Theme.F(8.4f), Theme.Ink, StringAlignment.Near, StringAlignment.Near, true, false);
            if (!user && m.WorkItemIds != null && m.WorkItemIds.Count > 0)
            {
                float wy = r.Bottom - (Math.Min(3, m.WorkItemIds.Count) * 28 + 4);
                foreach (string wid in m.WorkItemIds.Take(3))
                {
                    WorkItem wi = eng.GetWorkItem(wid); if (wi == null) continue;
                    Color c = wi.State == "Done" ? Color.FromArgb(38, 150, 80) : (wi.State == "NeedsYou" ? Color.FromArgb(206, 118, 0) : Theme.Accent);
                    Gfx.FillEllipse(g, x + 14, wy + 10, 7, 7, c);
                    Kit.Text(g, (wi.Assignees.Count > 0 ? wi.Assignees[0] : "") + " · " + Theme.StateLabel(wi.State), new RectangleF(x + 26, wy, w - 126, 26), Theme.F(7.6f), Theme.Sub);
                    RectangleF op = new RectangleF(r.Right - 92, wy + 3, 86, 20);
                    Kit.FillRR(g, op, 4, Theme.PanelAlt);
                    Kit.Text(g, "查看会话 →", op, Theme.F(7.5f, FontStyle.Bold), Theme.Accent, StringAlignment.Center);
                    string sid = wi.SessionIds.Count > 0 ? wi.SessionIds[0] : "";
                    RegHit(op, "dock-open-" + wid, () => { if (sid != "") SelectSessionInStage(sid); else Navigate("items"); });
                    wy += 28;
                }
            }
        }

        private void DrawWorkItemsDockList(Graphics g, RectangleF view)
        {
            string[] order = { "NeedsYou", "Running", "Queued", "Done" };
            string[] heads = { "需要你处理", "正在进行中", "排队等待", "最近完成" };
            float y = view.Y - (pageScroll > 0 ? pageScroll % 1 : 0);
            y = view.Y;
            float totalH = 0;
            // Compute positions first for simple scroll
            List<Tuple<string, float>> drawPlan = new List<Tuple<string, float>>();
            foreach (string st in order)
            {
                var group = eng.State.WorkItems.Where(w => !w.Archived && (st == "Running" ? (w.State == "Running" || w.State == "Queued") : w.State == st)).ToList();
                if (group.Count == 0) continue;
                drawPlan.Add(Tuple.Create("H:" + st, 24f)); totalH += 24;
                foreach (WorkItem w in group) { drawPlan.Add(Tuple.Create(w.Id, 66f)); totalH += 70; }
            }
            float off = Math.Max(0, pageScroll);
            float cy = view.Y - off;
            System.Drawing.Region oldC = g.Clip;
            using (GraphicsPath cp = Gfx.RR(view, 0)) g.SetClip(cp);
            foreach (var item in drawPlan)
            {
                if (item.Item1.StartsWith("H:"))
                {
                    string st = item.Item1.Substring(2);
                    string label = st == "NeedsYou" ? "待你回答" : st == "Running" ? "进行中" : st == "Done" ? "已完成" : st;
                    if (cy + 24 >= view.Y && cy < view.Bottom)
                        Kit.Text(g, label, new RectangleF(view.X + 8, cy, view.Width - 16, 24), Theme.F(8f, FontStyle.Bold), Theme.Sub);
                    cy += 24;
                }
                else
                {
                    WorkItem wi = eng.GetWorkItem(item.Item1);
                    if (wi != null && cy + 66 >= view.Y && cy < view.Bottom)
                        DrawDockWorkItemCard(g, wi, new RectangleF(view.X + 2, cy, view.Width - 12, 64));
                    cy += 70;
                }
            }
            g.Clip = oldC;
        }

        private void DrawDockWorkItemCard(Graphics g, WorkItem wi, RectangleF r)
        {
            bool hov = Hov(r);
            Kit.FillRR(g, r, 6, Theme.Panel);
            Kit.DrawRR(g, r, 6, wi.State == "NeedsYou" ? Color.FromArgb(222, 172, 80) : (hov ? Theme.Accent : Theme.Border), 1f);
            string stateKey = wi.State == "NeedsYou" ? "NeedsYou" : (wi.State == "Done" ? "Done" : "Running");
            Color c = Theme.StateColor(stateKey);
            Kit.FillRR(g, new RectangleF(r.X, r.Y + 8, 3.5f, r.Height - 16), 1.5f, c);
            Kit.Text(g, wi.Title, new RectangleF(r.X + 12, r.Y + 4, r.Width - 86, 22), Theme.F(8.4f, FontStyle.Bold), Theme.Ink);
            Kit.StatePill(g, r.Right - 74, r.Y + 6, stateKey, true);
            string who = wi.Assignees.Count > 0 ? wi.Assignees[0] : "助手";
            Kit.Text(g, who + " · " + (wi.State == "NeedsYou" ? "等待你拍板" : wi.Progress + "% 完成"), new RectangleF(r.X + 12, r.Y + 25, r.Width - 24, 20), Theme.F(7.8f), Theme.Sub);
            Gfx.Progress(g, new RectangleF(r.X + 12, r.Bottom - 11, r.Width - 86, 5), wi.Progress / 100f, c);
            Kit.Text(g, "详情 →", new RectangleF(r.Right - 68, r.Bottom - 21, 60, 18), Theme.F(7.6f, FontStyle.Bold), Theme.Accent, StringAlignment.Far);
            string wid = wi.Id;
            RegHit(r, "dock-wi-card-" + wid, () => { selectedWorkItemId = wid; Navigate("items"); }, "打开工作项讨论与详情");
        }

        private void DrawOverviewDock(Graphics g, RectangleF r)
        {
            // Win8 Metro mini tiles summary
            RectangleF t1 = new RectangleF(r.X, r.Y, (r.Width - 8) / 2, 82);
            RectangleF t2 = new RectangleF(t1.Right + 8, r.Y, (r.Width - 8) / 2, 82);
            DrawMiniMetroTile(g, t1, "运行中会话", RunningCount.ToString(), "Agent 并行推进", Theme.Accent, () => Navigate("sessions"));
            DrawMiniMetroTile(g, t2, "待你回答", NeedsYouCount.ToString(), NeedsYouCount > 0 ? "需要立即拍板" : "没有阻塞项", NeedsYouCount > 0 ? Theme.MetroAmber : Theme.MetroTeal, () => { rightDock = "items"; });

            float y = r.Y + 96;
            Kit.Text(g, "会话来源分布", new RectangleF(r.X, y, r.Width, 24), Theme.F(9f, FontStyle.Bold), Theme.Ink);
            y += 28;
            int ownCount = eng.State.Sessions.Count(s => s.Kind == "session" && !s.IsAssistantWork && !s.Archived);
            int botCount = eng.State.Sessions.Count(s => s.Kind == "session" && s.IsAssistantWork && !s.Archived);
            int total = Math.Max(1, ownCount + botCount);
            DrawStatBar(g, r, ref y, "BTX Bot 派单会话", botCount, (float)botCount / total, Theme.Accent);
            DrawStatBar(g, r, ref y, "你直接驱动的会话", ownCount, (float)ownCount / total, Theme.MetroTeal);

            y += 14;
            Kit.Text(g, "按助手分的任务负载", new RectangleF(r.X, y, r.Width, 24), Theme.F(9f, FontStyle.Bold), Theme.Ink);
            y += 30;
            foreach (Assistant a in eng.State.Assistants.Where(x => !x.IsBot))
            {
                Kit.Avatar(g, new RectangleF(r.X, y, 24, 24), a.Name, a.AccentColor, true);
                Kit.Text(g, a.Name, new RectangleF(r.X + 32, y - 2, r.Width - 80, 22), Theme.F(8.3f, FontStyle.Bold), Theme.Ink);
                Kit.Text(g, a.ActiveCount + " 进行中", new RectangleF(r.Right - 64, y - 2, 64, 22), Theme.F(7.6f), Theme.Sub, StringAlignment.Far);
                Gfx.Progress(g, new RectangleF(r.X + 32, y + 21, r.Width - 32, 5), Math.Min(1, a.ActiveCount / 4f), a.AccentColor);
                y += 42;
            }

            RectangleF turnTgl = new RectangleF(r.X, y + 8, r.Width, 32);
            Gfx.Button(g, turnTgl, eng.State.TurnIslandVisible ? "顶部 Turn Island：已开启（点击隐藏）" : "顶部 Turn Island：已隐藏（点击开启）", Theme.F(8f), "normal", Hov(turnTgl), false);
            RegHit(turnTgl, "ov-turn-toggle", () => eng.State.TurnIslandVisible = !eng.State.TurnIslandVisible);
        }

        private void DrawStatBar(Graphics g, RectangleF r, ref float y, string label, int count, float pct, Color c)
        {
            Kit.Text(g, label, new RectangleF(r.X, y, r.Width - 40, 20), Theme.F(8f), Theme.Sub);
            Kit.Text(g, count.ToString(), new RectangleF(r.Right - 40, y, 40, 20), Theme.FL(8.5f, FontStyle.Bold), Theme.Ink, StringAlignment.Far);
            Gfx.Progress(g, new RectangleF(r.X, y + 22, r.Width, 6), pct, c);
            y += 36;
        }

        private void DrawMiniMetroTile(Graphics g, RectangleF r, string label, string big, string sub, Color c, Action click)
        {
            bool hov = Hov(r);
            Kit.FillRR(g, r, 1.5f, hov ? Gfx.Shift(c, 16) : c);
            Kit.Text(g, big, new RectangleF(r.X + 12, r.Y + 2, r.Width - 24, r.Height * 0.46f), Theme.FL(Math.Max(16f, r.Height * 0.25f), FontStyle.Regular), Color.White, StringAlignment.Near, StringAlignment.Center, false, false);
            Kit.Text(g, label, new RectangleF(r.X + 12, r.Y + r.Height * 0.52f, r.Width - 24, r.Height * 0.24f), Theme.F(8.3f, FontStyle.Bold), Color.White, StringAlignment.Near, StringAlignment.Center, false, false);
            Kit.Text(g, sub, new RectangleF(r.X + 12, r.Y + r.Height * 0.75f, r.Width - 24, r.Height * 0.23f), Theme.F(7.1f), Color.FromArgb(220, 255, 255, 255), StringAlignment.Near, StringAlignment.Center, false, false);
            RegHit(r, "mini-mt-" + label, click, label);
        }

        private void DrawLivePagesDock(Graphics g, RectangleF r)
        {
            Kit.Text(g, "空间内正在运行的 Web 服务与屏幕预览", new RectangleF(r.X, r.Y, r.Width, 22), Theme.F(8f), Theme.Sub);
            // Fake but live-reactive browser preview
            RectangleF br = new RectangleF(r.X, r.Y + 30, r.Width, r.Width + 40);
            Kit.FillRR(g, br, 6, Theme.Panel);
            Kit.DrawRR(g, br, 6, Theme.Border, 1f);
            Kit.FillGrad(g, new RectangleF(br.X, br.Y, br.Width, 30), 6, Color.FromArgb(245, 248, 252), Color.FromArgb(230, 236, 244));
            Gfx.FillEllipse(g, br.X + 12, br.Y + 11, 8, 8, Color.FromArgb(230, 96, 84));
            Gfx.FillEllipse(g, br.X + 24, br.Y + 11, 8, 8, Color.FromArgb(240, 190, 60));
            Gfx.FillEllipse(g, br.X + 36, br.Y + 11, 8, 8, Color.FromArgb(70, 190, 90));
            RectangleF urlBar = new RectangleF(br.X + 54, br.Y + 6, br.Width - 66, 19);
            Kit.FillRR(g, urlBar, 9, Color.White);
            Kit.Text(g, "http://localhost:5173/dashboard", new RectangleF(urlBar.X + 8, urlBar.Y, urlBar.Width - 16, urlBar.Height), Theme.Mono(7.6f), Theme.Sub);

            RectangleF inner = new RectangleF(br.X + 8, br.Y + 38, br.Width - 16, br.Height - 48);
            using (SolidBrush bg = new SolidBrush(Color.FromArgb(247, 248, 252))) g.FillRectangle(bg, inner);
            Kit.Text(g, "BTX 实时任务看板", new RectangleF(inner.X + 12, inner.Y + 10, inner.Width - 24, 26), Theme.F(11f, FontStyle.Bold), Theme.Ink);
            Kit.Text(g, "Live preview · 数据随引擎实时更新", new RectangleF(inner.X + 12, inner.Y + 34, inner.Width - 24, 20), Theme.F(7.8f), Theme.Sub);
            float ty = inner.Y + 64;
            foreach (Session s in eng.State.Sessions.Where(x => x.Kind == "session" && !x.Archived).Take(4))
            {
                RectangleF row = new RectangleF(inner.X + 12, ty, inner.Width - 24, 46);
                Kit.FillRR(g, row, 4, Color.White);
                Kit.DrawRR(g, row, 4, Color.FromArgb(224, 228, 236), 1f);
                Kit.FillRR(g, new RectangleF(row.X, row.Y, 4, row.Height), 2, Theme.StateColor(s.State));
                string t = s.Title.Length > 15 ? s.Title.Substring(0, 14) + "…" : s.Title;
                Kit.Text(g, t, new RectangleF(row.X + 10, row.Y + 2, row.Width - 18, 22), Theme.F(8f, FontStyle.Bold), Theme.Ink);
                Kit.Text(g, s.Agent + " · " + s.ContextPercent + "%", new RectangleF(row.X + 10, row.Y + 23, row.Width - 18, 20), Theme.F(7.2f), Theme.Sub);
                ty += 52;
            }
            Kit.Text(g, "部署状态：本地预览运行中", new RectangleF(inner.X + 12, inner.Bottom - 30, inner.Width - 24, 24), Theme.F(7.8f, FontStyle.Bold), Theme.MetroTeal);

            RectangleF snapB = new RectangleF(r.X, br.Bottom + 12, r.Width, 32);
            Gfx.Button(g, snapB, "截取预览快照到资料库", Theme.F(8.5f), "primary", Hov(snapB), false);
            RegHit(snapB, "live-snap", () =>
            {
                LibraryItem li = new LibraryItem { Id = "snap-" + Guid.NewGuid().ToString("N").Substring(0, 5), Title = "运行页面快照 " + DateTime.Now.ToString("HHmmss") + ".md", Kind = "报告", Author = "实时预览", UpdatedAt = "刚刚", SizeText = "1.2 KB", ColorArgb = Theme.MetroCoral.ToArgb(), Content = "# 运行页面快照\n\n抓取时间：" + DateTime.Now + "\n\n当前并行运行 " + RunningCount + " 个会话，待你确认 " + NeedsYouCount + " 个。\n" };
                eng.State.Library.Insert(0, li); eng.Save(); Toast("预览快照已保存到资料库");
            });
        }

        // ---------------- Right document panel (never covers agents) ----------------
        private void DrawDocPanel(Graphics g, RectangleF r)
        {
            Kit.Line(g, r.X, r.Y, r.X, r.Bottom, Theme.Border, 1.2f);
            using (SolidBrush b = new SolidBrush(Theme.Panel)) g.FillRectangle(b, r);

            // Tab bar of stacked documents (Mira document stack)
            RectangleF tabsBar = new RectangleF(r.X, r.Y, r.Width, 36);
            Kit.FillGrad(g, tabsBar, 0, Theme.CardSoft, Theme.PanelAlt);
            Kit.Line(g, r.X, tabsBar.Bottom, r.Right, tabsBar.Bottom, Theme.Border, 1f);
            float tx = r.X + 8;
            for (int i = 0; i < docTabIds.Count; i++)
            {
                LibraryItem item = eng.GetLibraryItem(docTabIds[i]);
                string title = item != null ? item.Title : docTabIds[i];
                float tw = Math.Min(170, Math.Max(90, Gfx.Measure(g, title, Theme.F(8f)).Width + 34));
                RectangleF tr = new RectangleF(tx, tabsBar.Y + 5, tw - 4, 27);
                if (tr.Right > r.Right - 36) break;
                bool on = i == docTabIndex;
                if (on) { Kit.FillRR(g, tr, 5, Theme.Panel); Kit.DrawRR(g, tr, 5, Theme.Accent, 1f); }
                Kit.Text(g, title, new RectangleF(tr.X + 7, tr.Y, tr.Width - 26, tr.Height), Theme.F(8f, on ? FontStyle.Bold : FontStyle.Regular), on ? Theme.Ink : Theme.Sub);
                int idx = i;
                RegHit(new RectangleF(tr.Right - 22, tr.Y, 20, tr.Height), "doc-x-" + i, () =>
                {
                    docTabIds.RemoveAt(idx);
                    if (docTabIds.Count == 0) { docPanelOpen = false; docTabIndex = 0; }
                    else docTabIndex = Math.Max(0, Math.Min(docTabIndex, docTabIds.Count - 1));
                }, "关闭此文档标签");
                RegHit(new RectangleF(tr.X, tr.Y, tr.Width - 22, tr.Height), "doc-tab-" + i, () => { docTabIndex = idx; docScroll = 0; }, title);
                tx += tw;
            }
            RectangleF closeCol = new RectangleF(r.Right - 28, tabsBar.Y + 9, 20, 18);
            Gfx.Icon(g, "close", closeCol.X + 10, closeCol.Y + 9, 10, Theme.Sub);
            RegHit(closeCol, "doc-col-close", () => docPanelOpen = false, "收起右侧文档栏（不影响任何 Agent 会话）");

            LibraryItem cur = docTabIds.Count > 0 ? eng.GetLibraryItem(docTabIds[Math.Max(0, Math.Min(docTabIndex, docTabIds.Count - 1))]) : null;
            if (cur == null) { Kit.Text(g, "暂无打开的文档", r, Theme.F(9f), Theme.Sub, StringAlignment.Center); return; }

            // Document header
            RectangleF dh = new RectangleF(r.X + 12, tabsBar.Bottom + 8, r.Width - 24, 58);
            Kit.FillRR(g, dh, 6, Color.FromArgb(Theme.Dark ? 42 : 240, Theme.Dark ? 56 : 247, Theme.Dark ? 78 : 255));
            Kit.FillRR(g, new RectangleF(dh.X, dh.Y, 4, dh.Height), 2, cur.AccentColor);
            Kit.Text(g, cur.Title, new RectangleF(dh.X + 12, dh.Y + 2, dh.Width - 20, 28), Theme.F(10f, FontStyle.Bold), Theme.Ink);
            Kit.Text(g, $"{cur.Kind} · {cur.Author} · {cur.UpdatedAt}", new RectangleF(dh.X + 12, dh.Y + 28, dh.Width - 20, 24), Theme.F(8f), Theme.Sub);

            // Toolbar buttons
            float ty = dh.Bottom + 6;
            RectangleF expB = new RectangleF(r.X + 12, ty, 86, 25);
            Gfx.Button(g, expB, "导出 .md", Theme.F(7.8f), "normal", Hov(expB), false);
            RegHit(expB, "doc-export", () => { string p = eng.SaveMarkdownToDisk(SafeFile(cur.Title), cur.Content); Toast("已导出到 " + p); });
            RectangleF cpyB = new RectangleF(expB.Right + 6, ty, 72, 25);
            Gfx.Button(g, cpyB, "复制全文", Theme.F(7.8f), "normal", Hov(cpyB), false);
            RegHit(cpyB, "doc-copy", () => { try { Clipboard.SetText(cur.Content); Toast("已复制全文到剪贴板"); } catch { } });
            RectangleF sessB = new RectangleF(cpyB.Right + 6, ty, 108, 25);
            Gfx.Button(g, sessB, "回到会话舞台", Theme.F(7.8f), "flat", Hov(sessB), false);
            RegHit(sessB, "doc-back-sess", () => { Navigate("sessions"); }, "返回并行会话页（文档栏仍保留）");

            RectangleF bodyR = new RectangleF(r.X + 12, ty + 34, r.Width - 24, r.Bottom - (ty + 34) - 10);
            System.Drawing.Region oldClip = g.Clip;
            using (GraphicsPath cp = Gfx.RR(bodyR, 0)) g.SetClip(cp);

            if (cur.Kind == "表格" || (cur.Content.Contains(",") && cur.Content.Split('\n').FirstOrDefault(l => l.Contains(",")) != null && cur.Title.EndsWith(".csv")))
                DrawCsvDocument(g, cur.Content, bodyR);
            else
                DrawMarkdownLike(g, cur.Content, bodyR);

            g.Clip = oldClip;
        }

        private void DrawCsvDocument(Graphics g, string content, RectangleF r)
        {
            string[] rows = content.Replace("\r", "").Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
            int cols = rows.Length > 0 ? rows[0].Split(',').Length : 2;
            float[] ws = new float[cols];
            float each = (r.Width - 4) / cols;
            for (int i = 0; i < cols; i++) ws[i] = each;
            string[] heads = rows.Length > 0 ? rows[0].Split(',') : new string[0];
            float y = r.Y - docScroll;
            float totalH = (rows.Length) * 34 + 10;
            docScroll = Math.Max(0, Math.Min(docScroll, Math.Max(0, totalH - r.Height)));
            y = r.Y - docScroll;
            Kit.ExplorerHeader(g, new RectangleF(r.X, y, r.Width - 4, 28), heads, ws);
            y += 28;
            for (int i = 1; i < rows.Length; i++)
            {
                string[] cells = rows[i].Split(',');
                if (y + 32 >= r.Y && y <= r.Bottom)
                {
                    using (SolidBrush bg = new SolidBrush(i % 2 == 0 ? Theme.PanelAlt : Theme.Panel)) g.FillRectangle(bg, new RectangleF(r.X, y, r.Width - 4, 32));
                    float x = r.X;
                    for (int c = 0; c < cols; c++)
                    {
                        string val = c < cells.Length ? cells[c] : "";
                        Kit.Text(g, val, new RectangleF(x + 7, y, each - 10, 32), Theme.F(8.5f), c == 0 ? Theme.Ink : Theme.Accent);
                        x += each;
                    }
                    Kit.Line(g, r.X, y + 32, r.Right - 4, y + 32, Theme.BorderSoft, 1f);
                }
                y += 32;
            }
        }

        private void DrawMarkdownLike(Graphics g, string content, RectangleF r)
        {
            string[] lines = (content ?? "").Replace("\r", "").Split('\n');
            float pad = 14;
            RectangleF card = new RectangleF(r.X + 2, r.Y - docScroll, r.Width - 16, r.Height + 2000);
            // First measure total height
            float totalH = 26;
            float fsize = 9f + docFontBump;
            foreach (string raw in lines)
            {
                string ln = raw.TrimEnd();
                if (ln.StartsWith("# ")) totalH += 40;
                else if (ln.StartsWith("## ")) totalH += 34;
                else if (ln.StartsWith("```")) totalH += 22;
                else if (string.IsNullOrWhiteSpace(ln)) totalH += 9;
                else totalH += WrapMeasure(g, ln, Theme.F(fsize), r.Width - 44).Height + 5;
            }
            totalH += 30;
            docScroll = Math.Max(0, Math.Min(docScroll, Math.Max(0, totalH - r.Height)));

            float y = r.Y - docScroll + 6;
            bool inCode = false;
            foreach (string raw in lines)
            {
                string ln = raw.TrimEnd();
                if (ln.StartsWith("```")) { inCode = !inCode; y += 22; continue; }
                if (string.IsNullOrWhiteSpace(ln)) { y += 9; continue; }
                if (y > r.Bottom + 40) break;
                if (y + 30 < r.Y) { y += ln.StartsWith("#") ? 36 : WrapMeasure(g, ln, Theme.F(fsize), r.Width - 44).Height + 5; continue; }

                string clean = ln.Replace("**", "");
                if (inCode || ln.StartsWith("    ") || ln.TrimStart().StartsWith("{") || ln.TrimStart().StartsWith("\""))
                {
                    float h = WrapMeasure(g, clean, Theme.Mono(8.2f), r.Width - 60).Height + 8;
                    RectangleF cb = new RectangleF(r.X + 8, y, r.Width - 32, Math.Max(24, h));
                    Kit.FillRR(g, cb, 4, Color.FromArgb(246, 248, 251));
                    Kit.DrawRR(g, cb, 4, Color.FromArgb(220, 226, 236), 1f);
                    Kit.Text(g, clean, new RectangleF(cb.X + 8, cb.Y + 3, cb.Width - 14, cb.Height - 4), Theme.Mono(8.2f), Color.FromArgb(42, 72, 120), StringAlignment.Near, StringAlignment.Near, true, false);
                    y += cb.Height + 4;
                }
                else if (ln.StartsWith("# "))
                {
                    Kit.Text(g, ln.Substring(2), new RectangleF(r.X + 10, y, r.Width - 36, 38), Theme.F(fsize + 4.5f, FontStyle.Bold), Theme.Ink);
                    Kit.Line(g, r.X + 10, y + 40, r.Right - 24, y + 40, Theme.Accent, 2f);
                    y += 42;
                }
                else if (ln.StartsWith("## "))
                {
                    Kit.Text(g, ln.Substring(3), new RectangleF(r.X + 10, y, r.Width - 36, 32), Theme.F(fsize + 1.5f, FontStyle.Bold), Theme.Accent);
                    y += 34;
                }
                else if (ln.StartsWith("- ") || ln.StartsWith("* "))
                {
                    Gfx.FillEllipse(g, r.X + 14, y + 8, 5, 5, Theme.Accent);
                    float th = WrapMeasure(g, clean.Substring(2), Theme.F(fsize), r.Width - 54).Height;
                    Kit.Text(g, clean.Substring(2), new RectangleF(r.X + 26, y, r.Width - 50, th + 4), Theme.F(fsize), Theme.Ink, StringAlignment.Near, StringAlignment.Near, true, false);
                    y += th + 5;
                }
                else
                {
                    float th = WrapMeasure(g, clean, Theme.F(fsize), r.Width - 40).Height;
                    Kit.Text(g, clean, new RectangleF(r.X + 10, y, r.Width - 36, th + 4), Theme.F(fsize), Theme.Sub, StringAlignment.Near, StringAlignment.Near, true, false);
                    y += th + 5;
                }
            }
            if (totalH > r.Height + 8)
                Gfx.ScrollBar(g, new RectangleF(r.Right - 12, r.Y + 2, 10, r.Height - 4), totalH > r.Height ? docScroll / (totalH - r.Height) : 0, Math.Min(1, r.Height / totalH));
        }
    

        private void DrawEmptySlotBody(Graphics g, int i, GroupModel gr, RectangleF r, RectangleF? thdr)
        {
            promptBoxVisible[i] = false;
            float topY = thdr.HasValue ? thdr.Value.Bottom + 10 : r.Y + 14;
            if (!thdr.HasValue)
            {
                Kit.Text(g, "空白窗格 " + (i + 1), new RectangleF(r.X + 14, r.Y + 10, r.Width - 28, 28), Theme.F(9f, FontStyle.Bold), Theme.Dim);
                RectangleF nxB = new RectangleF(r.Right - 40, r.Y + 11, 26, 24);
                Gfx.Icon(g, "plus", nxB.X + 13, nxB.Y + 12, 13, Theme.Accent);
                RegHit(nxB, "empty-plus-" + i, () => gr.FocusedSlot = i, "聚焦第 " + (i + 1) + " 窗格");
                topY = r.Y + 44;
            }
            RectangleF box = new RectangleF(r.X + 24, topY + Math.Max(0, (r.Bottom - topY - 150) / 2f), r.Width - 48, 136);
            Kit.FillRR(g, box, 10, Theme.PanelAlt);
            Kit.DrawRR(g, box, 10, Theme.BorderSoft, 1f);
            Gfx.Icon(g, "sessions", box.X + box.Width / 2, box.Y + 26, 24, Theme.Accent);
            Kit.Text(g, "此窗格尚未放入会话", new RectangleF(box.X + 12, box.Y + 48, box.Width - 24, 24), Theme.F(9.4f, FontStyle.Bold), Theme.Ink, StringAlignment.Center);
            RectangleF b1 = new RectangleF(box.X + 14, box.Bottom - 48, (box.Width - 36) / 2f, 32);
            RectangleF b2 = new RectangleF(b1.Right + 8, box.Bottom - 48, box.Width - (b1.Width + 28) + 2, 32);
            Gfx.Button(g, b1, "新建会话…", Theme.F(8.2f, FontStyle.Bold), "primary", Hov(b1), false);
            int ic = i;
            RegHit(b1, "empty-new-" + i, () => { gr.FocusedSlot = ic; OpenNewSessionModal(); });
            Gfx.Button(g, b2, "选择会话…", Theme.F(8.2f), "normal", Hov(b2), false);
            RegHit(b2, "empty-pick-" + i, () => { gr.FocusedSlot = ic; OpenStackTabMenu(ic, new RectangleF(b2.X, b2.Top - 4, b2.Width, b2.Height)); });
        }

        private void DrawLegacyDemoPermCard(Graphics g, Session s, RectangleF r)
        {
            Kit.FillRR(g, r, 6, Theme.Dark ? Color.FromArgb(48, 42, 26) : Color.FromArgb(255, 249, 234));
            Kit.DrawRR(g, r, 6, Color.FromArgb(224, 164, 58), 1.2f);
            Gfx.Icon(g, "warn", r.X + 15, r.Y + 15, 13, Theme.MetroAmber);
            Kit.Text(g, "演示沙盒 · 决策确认", new RectangleF(r.X + 28, r.Y + 2, r.Width - 40, 26), Theme.F(8.2f, FontStyle.Bold), Theme.Ink);
            Kit.Text(g, string.IsNullOrEmpty(s.PendingQuestion) ? "演示会话等待你的决定" : s.PendingQuestion, new RectangleF(r.X + 12, r.Y + 28, r.Width - 24, Math.Max(24, r.Height - 66)), Theme.F(7.8f), Theme.Sub, StringAlignment.Near, StringAlignment.Near, true, true);
            RectangleF b1 = new RectangleF(r.X + 10, r.Bottom - 31, (r.Width - 32) / 2f, 24);
            RectangleF b2 = new RectangleF(b1.Right + 12, r.Bottom - 31, (r.Width - 32) / 2f, 24);
            Gfx.Button(g, b1, "允许继续", Theme.F(7.6f, FontStyle.Bold), "primary", Hov(b1), false);
            RegHit(b1, "demo-allow-" + s.Id, () => eng.AnswerPermissionEx(s, "allow", "用户允许继续（演示）"));
            Gfx.Button(g, b2, "拒绝停止", Theme.F(7.6f), "normal", Hov(b2), false);
            RegHit(b2, "demo-deny-" + s.Id, () => eng.AnswerPermissionEx(s, "deny", "用户拒绝（演示）"));
        }
        private void DrawSpaceOverviewDock(Graphics g, RectangleF r)
        {
            List<Session> vis = eng.VisibleSessions().Where(s => !s.Archived).ToList();
            SpaceInfo sp = eng.GetCurrentSpace();
            float y = r.Y;
            Kit.Text(g, sp.Name, new RectangleF(r.X, y, r.Width, 26), Theme.F(11f, FontStyle.Bold), Theme.Ink); y += 26;
            Kit.Text(g, "Host：" + sp.HostName + " · " + (sp.IsCollab ? "协作空间" : "非协作空间") + " · 我的角色：" + eng.CurrentMemberRole(), new RectangleF(r.X, y, r.Width, 24), Theme.F(7.8f), Theme.Sub, StringAlignment.Near, StringAlignment.Near, true); y += 42;

            string[,] stats = {
                { "会话总数", vis.Count(s => s.Kind != "terminal").ToString(), Theme.Accent.ToString() },
                { "本机 CLI 运行中", vis.Count(s => s.LocalTurnActive).ToString(), "green" },
                { "待你处理 NeedsYou", vis.Count(s => s.State == "NeedsYou").ToString(), "orange" },
                { "已完成 Done", vis.Count(s => s.State == "Done").ToString(), "green" }
            };
            float sw = (r.Width - 10) / 2f;
            for (int i = 0; i < stats.Length; i++)
            {
                RectangleF sr = new RectangleF(r.X + (i % 2) * (sw + 10), y + (i / 2) * 66, sw, 58);
                Kit.FillRR(g, sr, 8, Theme.Panel);
                Kit.DrawRR(g, sr, 8, Theme.BorderSoft, 1f);
                Kit.Text(g, stats[i, 1], new RectangleF(sr.X + 10, sr.Y + 4, sr.Width - 20, 30), Theme.F(15f, FontStyle.Bold), Theme.Accent);
                Kit.Text(g, stats[i, 0], new RectangleF(sr.X + 10, sr.Bottom - 24, sr.Width - 20, 20), Theme.F(7.6f), Theme.Sub);
            }
            y += 140;

            float realCost = (float)vis.Sum(s => s.RealCostUsd);
            Kit.Text(g, "本空间真实 API/CLI 计费估算：$" + realCost.ToString("0.0000") + "（按 Claude JSON 回传真实 cost 累加）", new RectangleF(r.X, y, r.Width, 36), Theme.F(8f), Theme.Sub, StringAlignment.Near, StringAlignment.Near, true); y += 40;

            RectangleF b1 = new RectangleF(r.X, y, r.Width, 32);
            Gfx.Button(g, b1, "管理会话并发槽上限（当前 " + eng.State.SessionsLimit + "）", Theme.F(8.2f), "normal", Hov(b1), false);
            RegHit(b1, "ov-slots", () =>
            {
                List<MenuOption> opts = new List<MenuOption>();
                foreach (int lim in new[] { 1, 2, 4, 6 })
                {
                    int l = lim;
                    opts.Add(new MenuOption { Label = l + " 个并发会话槽", Icon = "grid", Hint = eng.State.SessionsLimit == l ? "✓" : "", Action = () => { eng.State.SessionsLimit = l; eng.Save(); Toast("已设置同时运行的本机 CLI 会话上限为 " + l + "，超出请求进入队列（真实限制）。"); } });
                }
                OpenMenu(b1, opts, "Sessions 并发上限（真实约束同时存活的 CLI 子进程数）");
            });
            y += 40;

            RectangleF b2 = new RectangleF(r.X, y, r.Width, 32);
            Gfx.Button(g, b2, "查看助手工作项列表", Theme.F(8.2f), "normal", Hov(b2), false);
            RegHit(b2, "ov-items", () => { rightDock = "items"; });
            y += 40;
            RectangleF b3 = new RectangleF(r.X, y, r.Width, 32);
            Gfx.Button(g, b3, "扫描并导入本机 CLI 历史", Theme.F(8.2f), "normal", Hov(b3), false);
            RegHit(b3, "ov-import", OpenImportCliModal, "扫描 ~/.claude/projects 与 ~/.codex/sessions 中真实会话 JSONL（自动排除临时目录探针）");
        }
    }
}
