using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace BTX
{
    public class MenuOption
    {
        public string Label { get; set; } = "";
        public string Icon { get; set; } = "";
        public string Hint { get; set; } = "";
        public Action Action { get; set; }
        public bool Separator { get; set; }
        public bool Checked { get; set; }
        public bool Disabled { get; set; }
        public bool Danger { get; set; }

        public static MenuOption Sep() { return new MenuOption { Separator = true }; }
        public static MenuOption Of(string label, string icon, string hint, Action act)
        {
            return new MenuOption { Label = label, Icon = icon, Hint = hint, Action = act };
        }
    }

    public class HitRegion
    {
        public RectangleF Rect;
        public string Id = "";
        public Action Click;
        public Action RightClick;
        public string Tip = "";
        public bool Enabled = true;
        public bool CloseMenusOnClick = true;
    }

    public static class Kit
    {
        // Mira felt paper with subtle 1px dot matrix (from mira.pro hero background)
        public static void Paper(Graphics g, RectangleF r)
        {
            using (SolidBrush b = new SolidBrush(Theme.Felt)) g.FillRectangle(b, r);
            if (!Theme.Dark && !Theme.Flat)
            {
                using (SolidBrush d = new SolidBrush(Color.FromArgb(24, 70, 90, 125)))
                {
                    for (float y = r.Y + 8; y < r.Bottom; y += 22)
                    {
                        for (float x = r.X + 8; x < r.Right; x += 22)
                            g.FillRectangle(d, x, y, 1.4f, 1.4f);
                    }
                }
            }
        }

        // Win7 Aero glass gradient with horizon gloss and diagonal light streaks
        public static void GlassBar(Graphics g, RectangleF r, bool taskbarStyle = false)
        {
            if (Theme.Flat)
            {
                using (SolidBrush b = new SolidBrush(taskbarStyle ? Color.FromArgb(28, 48, 86) : Theme.Accent)) g.FillRectangle(b, r);
                return;
            }
            Color c0, c1, c2, c3;
            if (taskbarStyle)
            {
                if (Theme.Dark) { c0 = Color.FromArgb(38, 54, 86); c1 = Color.FromArgb(24, 36, 62); c2 = Color.FromArgb(18, 28, 50); c3 = Color.FromArgb(24, 38, 68); }
                else { c0 = Color.FromArgb(168, 205, 240); c1 = Color.FromArgb(122, 173, 222); c2 = Color.FromArgb(104, 158, 212); c3 = Color.FromArgb(130, 180, 228); }
            }
            else
            {
                if (Theme.Dark) { c0 = Color.FromArgb(48, 72, 114); c1 = Color.FromArgb(32, 52, 88); c2 = Color.FromArgb(26, 44, 76); c3 = Color.FromArgb(34, 56, 94); }
                else { c0 = Color.FromArgb(226, 242, 254); c1 = Color.FromArgb(183, 218, 247); c2 = Color.FromArgb(160, 206, 244); c3 = Color.FromArgb(178, 217, 248); }
            }
            using (LinearGradientBrush b = new LinearGradientBrush(new PointF(0, r.Y), new PointF(0, r.Y + r.Height), c0, c3))
            {
                b.InterpolationColors = new System.Drawing.Drawing2D.ColorBlend
                {
                    Positions = new[] { 0f, 0.47f, 0.5f, 1f },
                    Colors = new[] { c0, c1, c2, c3 }
                };
                g.FillRectangle(b, r);
            }
            // Diagonal light beams
            using (GraphicsPath clip = new GraphicsPath()) { clip.AddRectangle(r); Region old = g.Clip; g.SetClip(clip);
                using (Pen p = new Pen(taskbarStyle ? Color.FromArgb(24, 255, 255, 255) : Color.FromArgb(46, 255, 255, 255), 28f))
                {
                    g.DrawLine(p, r.X + r.Width * 0.15f, r.Bottom + 20, r.X + r.Width * 0.28f, r.Y - 20);
                    g.DrawLine(p, r.X + r.Width * 0.62f, r.Bottom + 20, r.X + r.Width * 0.77f, r.Y - 20);
                }
                g.Clip = old; }
            Line(g, r.X, r.Y + 1, r.Right, r.Y + 1, taskbarStyle ? Color.FromArgb(90, 255, 255, 255) : Color.FromArgb(190, 255, 255, 255), 1f);
            Line(g, r.X, r.Bottom - 1, r.Right, r.Bottom - 1, Color.FromArgb(110, 42, 84, 134), 1f);
        }

        // Classic Windows 7 Explorer / ListView selection
        public static void Win7Selection(Graphics g, RectangleF r, bool hover)
        {
            if (Theme.Flat)
            {
                using (SolidBrush b = new SolidBrush(hover ? Color.FromArgb(230, 239, 250) : Color.FromArgb(208, 228, 250))) g.FillRectangle(b, r);
                using (SolidBrush ab = new SolidBrush(Theme.Accent)) g.FillRectangle(ab, r.X, r.Y, 3.5f, r.Height);
                DrawRect(g, r, hover ? Color.FromArgb(150, 190, 232) : Theme.Accent, 1f);
                return;
            }
            if (hover && !Theme.Dark)
            {
                FillGrad(g, r, 4, Color.FromArgb(239, 247, 255), Color.FromArgb(219, 236, 253));
                DrawRR(g, r, 4, Color.FromArgb(166, 200, 233), 1f);
            }
            else if (hover && Theme.Dark)
            {
                FillRR(g, r, 4, Color.FromArgb(45, 56, 76));
                DrawRR(g, r, 4, Color.FromArgb(70, 96, 136), 1f);
            }
            else
            {
                Color t = Theme.Dark ? Color.FromArgb(53, 88, 138) : Color.FromArgb(229, 243, 255);
                Color bt = Theme.Dark ? Color.FromArgb(41, 68, 108) : Color.FromArgb(204, 231, 252);
                Color bd = Theme.Dark ? Color.FromArgb(86, 138, 206) : Color.FromArgb(125, 162, 206);
                FillGrad(g, r, 4, t, bt);
                DrawRR(g, r, 4, bd, 1f);
                DrawRR(g, new RectangleF(r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2), 3, Color.FromArgb(95, 255, 255, 255), 1f);
            }
        }

        public static void DrawRect(Graphics g, RectangleF r, Color c, float w = 1f)
        {
            using (Pen p = new Pen(c, w)) g.DrawRectangle(p, r.X, r.Y, r.Width, r.Height);
        }

        public static void FillRR(Graphics g, RectangleF r, float rad, Color c) => Gfx.FillRR(g, r, rad, c);
        public static void DrawRR(Graphics g, RectangleF r, float rad, Color c, float w = 1f) => Gfx.DrawRR(g, r, rad, c, w);
        public static void FillGrad(Graphics g, RectangleF r, float rad, Color a, Color b) => Gfx.FillGrad(g, r, rad, a, b);
        public static void Text(Graphics g, string s, RectangleF r, Font f, Color c, StringAlignment h = StringAlignment.Near, StringAlignment v = StringAlignment.Center, bool wrap = false, bool ellipsis = true) => Gfx.Text(g, s, r, f, c, h, v, wrap, ellipsis);
        public static void Line(Graphics g, float x1, float y1, float x2, float y2, Color c, float w = 1f) => Gfx.Line(g, x1, y1, x2, y2, c, w);
        public static void Icon(Graphics g, string name, float cx, float cy, float s, Color c) => Gfx.Icon(g, name, cx, cy, s, c);

        public static void Avatar(Graphics g, RectangleF r, string text, Color bg, bool square = true)
        {
            if (square) FillGrad(g, r, 6, Gfx.Shift(bg, 22), Gfx.Shift(bg, -14));
            else
            {
                using (SolidBrush b = new SolidBrush(bg)) g.FillEllipse(b, r.X, r.Y, r.Width, r.Height);
                using (Pen p = new Pen(Color.FromArgb(90, 255, 255, 255), 1.2f)) g.DrawEllipse(p, r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2);
            }
            if (square)
                DrawRR(g, new RectangleF(r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2), 5, Color.FromArgb(90, 255, 255, 255), 1f);
            string label = string.IsNullOrEmpty(text) ? "?" : (text.Length >= 2 && text.StartsWith("@") ? text.Substring(1, 1).ToUpper() : (text.Length >= 2 && IsAscii(text[0]) && IsAscii(text[1]) ? text.Substring(0, 2).ToUpper() : text.Substring(0, 1)));
            Text(g, label, r, Theme.F(Math.Max(8f, r.Height * 0.34f), FontStyle.Bold), Color.White, StringAlignment.Center, StringAlignment.Center, false, false);
        }

        private static bool IsAscii(char c) => c >= 'A' && c <= 'z';

        public static void StatePill(Graphics g, float x, float y, string state, bool compact = false)
        {
            Color c = Theme.StateColor(state);
            string txt = compact ? Theme.StateLabel(state).Replace("运行中", "运行").Replace("已完成", "完成").Replace("排队中", "排队").Replace("待你回答", "待答") : Theme.StateLabel(state);
            Color bg = Theme.Dark ? Gfx.Shift(c, -110) : Color.FromArgb(
                state == "Running" ? 229 : state == "NeedsYou" ? 255 : state == "Done" ? 230 : state == "Failed" ? 253 : 238,
                state == "Running" ? 238 : state == "NeedsYou" ? 244 : state == "Done" ? 246 : state == "Failed" ? 234 : 236,
                state == "Running" ? 255 : state == "NeedsYou" ? 216 : state == "Done" ? 232 : state == "Failed" ? 234 : 250);
            Gfx.Pill(g, x, y, txt, bg, Theme.Dark ? Gfx.Shift(c, 70) : Gfx.Shift(c, -18), Color.Empty, Theme.F(compact ? 7.8f : 8.2f, FontStyle.Bold), true, c);
        }

        // Win7 Explorer Details header row
        public static void ExplorerHeader(Graphics g, RectangleF r, string[] cols, float[] widths, string sortCol = null, bool sortAsc = true)
        {
            float x = r.X;
            for (int i = 0; i < cols.Length; i++)
            {
                RectangleF cr = new RectangleF(x, r.Y, widths[i], r.Height);
                bool h = i.ToString() == sortCol;
                if (Theme.Flat) FillRR(g, cr, 0, Theme.PanelAlt);
                else FillGrad(g, cr, 2, Theme.Dark ? Color.FromArgb(56, 61, 72) : Color.FromArgb(252, 253, 254), Theme.Dark ? Color.FromArgb(45, 50, 60) : Color.FromArgb(233, 236, 241));
                DrawRect(g, cr, Theme.Dark ? Color.FromArgb(70, 76, 90) : Color.FromArgb(210, 214, 222), 1f);
                Text(g, cols[i], new RectangleF(cr.X + 8, cr.Y, cr.Width - 22, cr.Height), Theme.F(8.5f), Theme.Sub);
                if (h || cols[i] == sortCol)
                {
                    float cx2 = cr.Right - 14, cy2 = cr.Y + cr.Height / 2f;
                    Line(g, cx2 - 4, cy2 + (sortAsc ? -2 : 2), cx2, cy2 + (sortAsc ? 2 : -2), Theme.Sub, 1.3f);
                    Line(g, cx2, cy2 + (sortAsc ? 2 : -2), cx2 + 4, cy2 + (sortAsc ? -2 : 2), Theme.Sub, 1.3f);
                }
                x += widths[i];
            }
        }

        public static void SegmentedTabs(Graphics g, RectangleF r, string[] items, int active, string idPrefix, Func<RectangleF, string, bool> registerHover)
        {
            float w = r.Width / items.Length;
            for (int i = 0; i < items.Length; i++)
            {
                RectangleF tab = new RectangleF(r.X + i * w, r.Y, w, r.Height);
                bool on = i == active;
                if (on)
                {
                    FillGrad(g, tab, 4, Theme.Panel, Theme.CardSoft);
                    DrawRR(g, tab, 4, Theme.Accent, 1.2f);
                    Line(g, tab.X + 8, tab.Y + 3, tab.Right - 8, tab.Y + 3, Theme.Accent, 2.5f);
                }
                Text(g, items[i], tab, Theme.F(9f, on ? FontStyle.Bold : FontStyle.Regular), on ? Theme.Accent : Theme.Sub, StringAlignment.Center);
            }
        }
    }
}
