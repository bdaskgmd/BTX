using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace BTX
{
    public enum SkinMode { AeroWarm = 0, AeroDark = 1, MetroFlat = 2 }

    public static class Theme
    {
        public static SkinMode Skin = SkinMode.AeroWarm;
        public static Color Accent = Color.FromArgb(37, 87, 199); // Mira cobalt #2557C7
        public static string AccentName = "钴蓝";

        public static readonly Color MetroCobalt = Color.FromArgb(37, 87, 199);
        public static readonly Color MetroTeal = Color.FromArgb(0, 139, 148);
        public static readonly Color MetroPurple = Color.FromArgb(105, 78, 190);
        public static readonly Color MetroCoral = Color.FromArgb(211, 79, 55);
        public static readonly Color MetroAmber = Color.FromArgb(226, 154, 24);
        public static readonly Color MetroGreen = Color.FromArgb(39, 138, 82);

        private static readonly Dictionary<string, Font> fontCache = new Dictionary<string, Font>();

        public static Font F(float size, FontStyle style = FontStyle.Regular)
        {
            string key = "yh|" + size.ToString("0.##") + "|" + (int)style;
            if (!fontCache.TryGetValue(key, out Font f))
            {
                f = new Font("Microsoft YaHei UI", size * 4f / 3f, style, GraphicsUnit.Pixel);
                fontCache[key] = f;
            }
            return f;
        }

        public static Font FL(float size, FontStyle style = FontStyle.Regular)
        {
            string key = "sg|" + size.ToString("0.##") + "|" + (int)style;
            if (!fontCache.TryGetValue(key, out Font f))
            {
                f = new Font("Segoe UI", size * 4f / 3f, style, GraphicsUnit.Pixel);
                fontCache[key] = f;
            }
            return f;
        }

        public static Font FLite(float size)
        {
            string key = "sgl|" + size.ToString("0.##");
            if (!fontCache.TryGetValue(key, out Font f))
            {
                try { f = new Font("Segoe UI Light", size * 4f / 3f, FontStyle.Regular, GraphicsUnit.Pixel); }
                catch { f = new Font("Segoe UI", size * 4f / 3f, FontStyle.Regular, GraphicsUnit.Pixel); }
                fontCache[key] = f;
            }
            return f;
        }

        public static Font Mono(float size, FontStyle style = FontStyle.Regular)
        {
            string key = "mo|" + size.ToString("0.##") + "|" + (int)style;
            if (!fontCache.TryGetValue(key, out Font f))
            {
                f = new Font("Consolas", size * 4f / 3f, style, GraphicsUnit.Pixel);
                fontCache[key] = f;
            }
            return f;
        }

        public static bool Dark => Skin == SkinMode.AeroDark;
        public static bool Flat => Skin == SkinMode.MetroFlat;
        public static float Radius(float r) => Flat ? 1f : r;

        public static Color Felt => Dark ? Color.FromArgb(24, 26, 30) : (Flat ? Color.FromArgb(244, 244, 244) : Color.FromArgb(247, 245, 240));
        public static Color Panel => Dark ? Color.FromArgb(34, 37, 43) : Color.White;
        public static Color PanelAlt => Dark ? Color.FromArgb(43, 47, 55) : Color.FromArgb(242, 240, 234);
        public static Color ListBg => Dark ? Color.FromArgb(29, 31, 36) : Color.FromArgb(246, 244, 239);
        public static Color CardSoft => Dark ? Color.FromArgb(41, 45, 53) : Color.FromArgb(251, 250, 247);
        public static Color Border => Dark ? Color.FromArgb(56, 60, 70) : (Flat ? Color.FromArgb(198, 198, 198) : Color.FromArgb(213, 209, 200));
        public static Color BorderSoft => Dark ? Color.FromArgb(45, 49, 58) : Color.FromArgb(231, 228, 221);
        public static Color Ink => Dark ? Color.FromArgb(240, 243, 248) : Color.FromArgb(23, 25, 29);
        public static Color Sub => Dark ? Color.FromArgb(182, 190, 204) : Color.FromArgb(89, 95, 107);
        public static Color Dim => Dark ? Color.FromArgb(148, 158, 176) : Color.FromArgb(138, 143, 152);
        public static Color InputBg => Dark ? Color.FromArgb(40, 44, 52) : Color.White;
        public static Color TermBg => Color.FromArgb(26, 31, 40);

        public static Color StateColor(string state)
        {
            switch (state)
            {
                case "Running": return Accent;
                case "NeedsYou": return Color.FromArgb(196, 118, 12);
                case "Done": return Color.FromArgb(38, 138, 72);
                case "Failed": return Color.FromArgb(198, 58, 52);
                case "Queued": return Color.FromArgb(112, 102, 190);
                case "Stalled": return Color.FromArgb(176, 92, 32);
                default: return Dim;
            }
        }

        public static string StateLabel(string state)
        {
            switch (state)
            {
                case "Running": return "运行中";
                case "NeedsYou": return "待你回答";
                case "Done": return "已完成";
                case "Failed": return "失败";
                case "Queued": return "排队中";
                case "Stalled": return "停滞";
                default: return state;
            }
        }
    }

    public static class Gfx
    {
        public static void Smooth(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        }

        public static GraphicsPath RR(RectangleF r, float radius)
        {
            GraphicsPath p = new GraphicsPath();
            if (radius <= 0.5f || r.Width < 2 || r.Height < 2)
            {
                p.AddRectangle(r);
                p.CloseFigure();
                return p;
            }
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void FillRR(Graphics g, RectangleF r, float radius, Color c)
        {
            using (GraphicsPath p = RR(r, Theme.Radius(radius)))
            using (SolidBrush b = new SolidBrush(c)) g.FillPath(b, p);
        }

        public static void DrawRR(Graphics g, RectangleF r, float radius, Color c, float w = 1f)
        {
            using (GraphicsPath p = RR(r, Theme.Radius(radius)))
            using (Pen pen = new Pen(c, w)) g.DrawPath(pen, p);
        }

        public static void FillGrad(Graphics g, RectangleF r, float radius, Color top, Color bottom)
        {
            if (r.Width <= 0 || r.Height <= 0) return;
            using (GraphicsPath p = RR(r, Theme.Radius(radius)))
            using (LinearGradientBrush b = new LinearGradientBrush(r, top, bottom, 90f))
                g.FillPath(b, p);
        }

        public static void Shadow(Graphics g, RectangleF r, float radius)
        {
            for (int i = 5; i >= 1; i--)
            {
                Color c = Color.FromArgb(10, 0, 0, 0);
                FillRR(g, new RectangleF(r.X - i * 0.6f + 1, r.Y - i * 0.4f + 2, r.Width + i * 1.2f, r.Height + i * 1.2f), radius + i, c);
            }
        }

        public static SizeF Measure(Graphics g, string s, Font f)
        {
            if (string.IsNullOrEmpty(s)) return SizeF.Empty;
            using (StringFormat sf = (StringFormat)StringFormat.GenericTypographic.Clone())
            {
                sf.Trimming = StringTrimming.None;
                sf.FormatFlags = StringFormatFlags.NoWrap;
                return g.MeasureString(s, f, new PointF(0, 0), sf);
            }
        }

        private static string FitSingleLine(Graphics g, string s, Font f, float maxW)
        {
            if (maxW <= 2) return "";
            SizeF full = Measure(g, s, f);
            if (full.Width <= maxW) return s;
            const string dots = "…";
            float dw = Measure(g, dots, f).Width;
            int lo = 0, hi = s.Length - 1, best = 0;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                float w = Measure(g, s.Substring(0, mid), f).Width + dw;
                if (w <= maxW) { best = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
            return best > 0 ? s.Substring(0, best).TrimEnd() + dots : dots;
        }

        public static void Text(Graphics g, string s, RectangleF r, Font f, Color c, StringAlignment h = StringAlignment.Near, StringAlignment v = StringAlignment.Center, bool wrap = false, bool ellipsis = true)
        {
            if (string.IsNullOrEmpty(s) || r.Width <= 1 || r.Height <= 1) return;
            using (StringFormat sf = (StringFormat)StringFormat.GenericTypographic.Clone())
            {
                sf.Alignment = h;
                sf.LineAlignment = v;
                sf.Trimming = StringTrimming.None;
                if (wrap)
                {
                    sf.FormatFlags = StringFormatFlags.LineLimit;
                    using (SolidBrush b = new SolidBrush(c)) g.DrawString(s, f, b, r, sf);
                }
                else
                {
                    sf.FormatFlags = StringFormatFlags.NoWrap;
                    string draw = ellipsis ? FitSingleLine(g, s, f, r.Width) : s;
                    using (SolidBrush b = new SolidBrush(c)) g.DrawString(draw, f, b, r, sf);
                }
            }
        }

        public static float Pill(Graphics g, float x, float y, string text, Color bg, Color fg, Color border = default, Font font = null, bool dot = false, Color dotColor = default)
        {
            font = font ?? Theme.F(8.5f);
            SizeF sz = Measure(g, text, font);
            float h = font.Height + 7;
            float w = sz.Width + (dot ? 30 : 20);
            RectangleF r = new RectangleF(x, y, w, h);
            FillRR(g, r, h / 2f, bg);
            if (border != Color.Empty) DrawRR(g, r, h / 2f, border, 1f);
            if (dot) FillEllipse(g, x + 7, y + h / 2f - 3, 6, 6, dotColor == Color.Empty ? fg : dotColor);
            Text(g, text, new RectangleF(x + (dot ? 15 : 8), y, w - (dot ? 21 : 16), h), font, fg, StringAlignment.Center, StringAlignment.Center, false, false);
            return w;
        }

        public static void FillEllipse(Graphics g, float x, float y, float w, float h, Color c)
        {
            using (SolidBrush b = new SolidBrush(c)) g.FillEllipse(b, x, y, w, h);
        }

        public static void Line(Graphics g, float x1, float y1, float x2, float y2, Color c, float width = 1f)
        {
            using (Pen p = new Pen(c, width)) { p.StartCap = LineCap.Round; p.EndCap = LineCap.Round; g.DrawLine(p, x1, y1, x2, y2); }
        }

        // Windows 7 Aero glossy gel button
        public static void Button(Graphics g, RectangleF r, string text, Font f, string variant, bool hover, bool down, bool enabled = true, Color? customColor = null)
        {
            if (r.Width <= 0 || r.Height <= 0) return;
            Color ink = Theme.Ink;
            bool flat = Theme.Flat;
            if (variant == "flat")
            {
                if (hover && enabled) FillRR(g, r, 5, Theme.Dark ? Color.FromArgb(48, 58, 74) : Color.FromArgb(226, 238, 251));
                Text(g, text, r, f, enabled ? ink : Theme.Dim, StringAlignment.Center, StringAlignment.Center);
                return;
            }
            if (variant == "link")
            {
                Text(g, text, r, f, hover && enabled ? Color.FromArgb(20, 90, 200) : Theme.Accent, StringAlignment.Center, StringAlignment.Center);
                if (hover && enabled) Line(g, r.X + 4, r.Bottom - 4, r.Right - 4, r.Bottom - 4, Theme.Accent, 1f);
                return;
            }

            Color cTop, cBot, bord, txt;
            Color? cc = customColor;
            if (variant == "primary")
            {
                Color a = cc ?? Theme.Accent;
                cTop = Shift(a, 26); cBot = Shift(a, -18); bord = Shift(a, -48); txt = Color.White;
            }
            else if (variant == "metro")
            {
                Color a = cc ?? Theme.Accent;
                RectangleF rr = new RectangleF(r.X, r.Y, r.Width, r.Height);
                Color fill = !enabled ? Color.FromArgb(176, 176, 176) : (down ? Shift(a, -22) : (hover ? Shift(a, 18) : a));
                FillRR(g, rr, 1, fill);
                Text(g, text, new RectangleF(rr.X, rr.Y - 1, rr.Width, rr.Height), f, Color.White, StringAlignment.Center, StringAlignment.Center);
                return;
            }
            else if (variant == "dark")
            {
                cTop = Color.FromArgb(50, 53, 60); cBot = Color.FromArgb(28, 30, 35); bord = Color.FromArgb(20, 21, 24); txt = Color.White;
            }
            else
            {
                if (Theme.Dark) { cTop = Color.FromArgb(66, 72, 84); cBot = Color.FromArgb(48, 53, 64); bord = Color.FromArgb(88, 100, 122); txt = Color.FromArgb(235, 240, 248); }
                else { cTop = Color.FromArgb(253, 253, 253); cBot = Color.FromArgb(231, 237, 244); bord = Color.FromArgb(164, 176, 194); txt = Color.FromArgb(28, 32, 38); }
            }

            if (!enabled) { cTop = Theme.Dark ? Color.FromArgb(45, 48, 56) : Color.FromArgb(240, 240, 238); cBot = cTop; bord = Theme.Border; txt = Theme.Dim; }
            else if (down) { cTop = Shift(cBot, -14); cBot = Shift(cTop, 8); }
            else if (hover)
            {
                bord = Color.FromArgb(72, 132, 198);
                using (SolidBrush glow = new SolidBrush(Color.FromArgb(55, 80, 150, 245)))
                using (GraphicsPath gp = RR(new RectangleF(r.X - 2, r.Y - 2, r.Width + 4, r.Height + 4), Theme.Radius(6))) g.FillPath(glow, gp);
                if (variant != "primary" && variant != "dark")
                {
                    if (Theme.Dark) { cTop = Color.FromArgb(62, 100, 158); cBot = Color.FromArgb(44, 74, 122); bord = Color.FromArgb(108, 164, 238); txt = Color.White; }
                    else { cTop = Color.FromArgb(242, 249, 255); cBot = Color.FromArgb(209, 232, 252); txt = Color.FromArgb(18, 46, 92); }
                }
            }

            FillGrad(g, r, 5, cTop, cBot);
            // Top glossy specular band (Win7 gel signature)
            if (!flat && enabled)
            {
                RectangleF topHalf = new RectangleF(r.X + 1.5f, r.Y + 1.5f, r.Width - 3f, Math.Max(3, r.Height * 0.46f));
                Color gTop = variant == "primary" || variant == "dark" ? Color.FromArgb(88, 255, 255, 255) : Color.FromArgb(215, 255, 255, 255);
                Color gBot = Color.FromArgb(12, 255, 255, 255);
                using (GraphicsPath p = RR(new RectangleF(r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2), 4.5f))
                {
                    Region old = g.Clip;
                    g.SetClip(p);
                    using (LinearGradientBrush b = new LinearGradientBrush(topHalf, gTop, gBot, 90f)) g.FillRectangle(b, topHalf);
                    g.Clip = old;
                }
            }
            DrawRR(g, r, 5, bord, 1f);
            if (!flat)
                DrawRR(g, new RectangleF(r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2), 4, Color.FromArgb(120, 255, 255, 255), 1f);
            Text(g, text, new RectangleF(r.X, r.Y - 1, r.Width, r.Height), f, txt, StringAlignment.Center, StringAlignment.Center);
        }

        public static Color Shift(Color c, int d)
        {
            return Color.FromArgb(c.A, Math.Max(0, Math.Min(255, c.R + d)), Math.Max(0, Math.Min(255, c.G + d)), Math.Max(0, Math.Min(255, c.B + d)));
        }

        public static Color WithAlpha(Color c, int a) => Color.FromArgb(Math.Max(0, Math.Min(255, a)), c.R, c.G, c.B);

        public static void Toggle(Graphics g, RectangleF r, bool on, bool hover)
        {
            Color bg = on ? Theme.Accent : (Theme.Dark ? Color.FromArgb(72, 76, 86) : Color.FromArgb(182, 186, 194));
            if (hover) bg = Shift(bg, 14);
            FillRR(g, r, 3, bg);
            DrawRR(g, r, 3, Theme.Dark ? Color.FromArgb(110, 118, 134) : Color.FromArgb(135, 140, 150), 1f);
            float tw = r.Height - 6;
            float tx = on ? r.Right - tw - 3 : r.X + 3;
            FillRR(g, new RectangleF(tx, r.Y + 3, tw, tw), 2, Color.White);
        }

        public static void Progress(Graphics g, RectangleF r, float pct, Color color)
        {
            pct = Math.Max(0, Math.Min(1, pct));
            FillRR(g, r, 3, Theme.Dark ? Color.FromArgb(52, 56, 66) : Color.FromArgb(227, 231, 236));
            DrawRR(g, r, 3, Theme.Dark ? Color.FromArgb(70, 76, 90) : Color.FromArgb(196, 204, 214), 1f);
            if (pct <= 0) return;
            RectangleF fill = new RectangleF(r.X + 1, r.Y + 1, (r.Width - 2) * pct, r.Height - 2);
            if (fill.Width > 0.5f)
            {
                FillGrad(g, fill, 2.5f, Shift(color, 28), color);
                // Win7 progress gloss stripes
                using (SolidBrush sb = new SolidBrush(Color.FromArgb(46, 255, 255, 255)))
                {
                    for (float x = fill.X + 4; x < fill.Right - 4; x += 9)
                        g.FillRectangle(sb, x, fill.Y + 1, 4, fill.Height - 2);
                }
            }
        }

        public static void ScrollBar(Graphics g, RectangleF track, float scrollRatio, float thumbRatio)
        {
            if (track.Height < 40 || thumbRatio >= 0.99f) return;
            FillRR(g, track, 3, Theme.Dark ? Color.FromArgb(38, 41, 48) : Color.FromArgb(236, 238, 241));
            DrawRR(g, track, 3, Theme.Dark ? Color.FromArgb(60, 65, 76) : Color.FromArgb(210, 215, 222), 1f);
            float th = Math.Max(28, (track.Height - 40) * Math.Min(1, thumbRatio));
            float avail = track.Height - 40 - th;
            float ty = track.Y + 20 + avail * Math.Max(0, Math.Min(1, scrollRatio));
            RectangleF thR = new RectangleF(track.X + 2, ty, track.Width - 4, th);
            FillGrad(g, thR, 3, Theme.Dark ? Color.FromArgb(92, 102, 120) : Color.FromArgb(214, 229, 244), Theme.Dark ? Color.FromArgb(70, 78, 94) : Color.FromArgb(184, 207, 233));
            DrawRR(g, thR, 3, Theme.Dark ? Color.FromArgb(110, 124, 148) : Color.FromArgb(146, 170, 198), 1f);
            Icon(g, "chevD", track.Right - track.Width / 2f, track.Bottom - 10, 10, Theme.Sub);
            Icon(g, "chevD", track.Right - track.Width / 2f, track.Top + 10, 10, Theme.Sub);
            // flip top chevron
            Line(g, track.X + 4, track.Top + 12, track.X + track.Width / 2, track.Top + 7, Theme.Sub, 1.4f);
            Line(g, track.X + track.Width / 2, track.Top + 7, track.Right - 4, track.Top + 12, Theme.Sub, 1.4f);
        }

        // Mira-style blue robot mark with glass shine + eyes that respond to state
        public static void Mascot(Graphics g, RectangleF r, string state = "idle", Color? baseColor = null)
        {
            Color c = baseColor ?? Theme.MetroCobalt;
            RectangleF body = new RectangleF(r.X, r.Y + r.Height * 0.12f, r.Width, r.Height * 0.88f);
            // top twin crown bumps (Mira "m" silhouette)
            FillRR(g, new RectangleF(r.X + r.Width * 0.24f, r.Y, r.Width * 0.22f, r.Height * 0.3f), r.Width * 0.1f, c);
            FillRR(g, new RectangleF(r.X + r.Width * 0.52f, r.Y, r.Width * 0.22f, r.Height * 0.3f), r.Width * 0.1f, c);
            FillGrad(g, body, r.Width * 0.28f, Shift(c, 22), Shift(c, -20));
            // glass gloss
            FillRR(g, new RectangleF(r.X + r.Width * 0.1f, body.Y + r.Height * 0.04f, r.Width * 0.8f, r.Height * 0.2f), r.Height * 0.09f, Color.FromArgb(58, 255, 255, 255));
            DrawRR(g, body, r.Width * 0.28f, Shift(c, -50), 1f);
            // eyes
            float ex1 = r.X + r.Width * 0.3f, ex2 = r.X + r.Width * 0.62f;
            float ey = r.Y + r.Height * 0.44f;
            float ew = r.Width * 0.11f, eh = r.Height * 0.28f;
            if (state == "running")
            {
                FillRR(g, new RectangleF(ex1, ey, ew, eh), ew / 2, Color.White);
                FillRR(g, new RectangleF(ex2, ey, ew, eh), ew / 2, Color.White);
            }
            else if (state == "NeedsYou")
            {
                FillRR(g, new RectangleF(ex1 + 2, ey, ew, eh), ew / 2, Color.White);
                FillRR(g, new RectangleF(ex2 + 2, ey, ew, eh), ew / 2, Color.White);
            }
            else
            {
                Line(g, ex1, ey + eh * 0.6f, ex1 + ew, ey + eh * 0.6f, Color.White, Math.Max(1.8f, r.Width * 0.06f));
                Line(g, ex2, ey + eh * 0.6f, ex2 + ew, ey + eh * 0.6f, Color.White, Math.Max(1.8f, r.Width * 0.06f));
            }
        }

        public static void WindowsFlag(Graphics g, RectangleF r)
        {
            float w = (r.Width - 3) / 2, h = (r.Height - 3) / 2;
            using (SolidBrush b1 = new SolidBrush(Color.FromArgb(244, 112, 44))) g.FillPolygon(b1, new[] { new PointF(r.X, r.Y + 2), new PointF(r.X + w - 1, r.Y), new PointF(r.X + w - 1, r.Y + h - 1), new PointF(r.X, r.Y + h) });
            using (SolidBrush b2 = new SolidBrush(Color.FromArgb(126, 196, 65))) g.FillPolygon(b2, new[] { new PointF(r.X + w + 2, r.Y), new PointF(r.Right, r.Y + 2), new PointF(r.Right, r.Y + h), new PointF(r.X + w + 2, r.Y + h - 1) });
            using (SolidBrush b3 = new SolidBrush(Color.FromArgb(43, 139, 228))) g.FillPolygon(b3, new[] { new PointF(r.X, r.Y + h + 2), new PointF(r.X + w - 1, r.Y + h + 1), new PointF(r.X + w - 1, r.Bottom), new PointF(r.X, r.Bottom - 2) });
            using (SolidBrush b4 = new SolidBrush(Color.FromArgb(247, 193, 35))) g.FillPolygon(b4, new[] { new PointF(r.X + w + 2, r.Y + h + 1), new PointF(r.Right, r.Y + h + 2), new PointF(r.Right, r.Bottom - 2), new PointF(r.X + w + 2, r.Bottom) });
        }

        public static void StartOrb(Graphics g, RectangleF r, bool hover, bool down)
        {
            if (hover || down)
            {
                float pad = 7;
                using (SolidBrush gb = new SolidBrush(Color.FromArgb(70, 110, 200, 255))) g.FillEllipse(gb, r.X - pad, r.Y - pad, r.Width + pad * 2, r.Height + pad * 2);
                using (SolidBrush gb2 = new SolidBrush(Color.FromArgb(80, 255, 190, 80))) g.FillEllipse(gb2, r.X - 3, r.Y - 3, r.Width + 6, r.Height + 6);
            }
            using (GraphicsPath clip = new GraphicsPath()) { clip.AddEllipse(r); Region old = g.Clip; g.SetClip(clip);
                using (LinearGradientBrush b = new LinearGradientBrush(r, Color.FromArgb(28, 54, 94), Color.FromArgb(10, 20, 38), 90f)) g.FillEllipse(b, r);
                g.Clip = old; }
            // inner ring
            using (Pen p = new Pen(Color.FromArgb(160, 170, 215, 255), 2f)) g.DrawEllipse(p, r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2);
            WindowsFlag(g, new RectangleF(r.X + r.Width * 0.24f, r.Y + r.Height * 0.23f, r.Width * 0.52f, r.Height * 0.52f));
            // glossy dome highlight
            using (LinearGradientBrush hb = new LinearGradientBrush(new RectangleF(r.X, r.Y, r.Width, r.Height * 0.48f), Color.FromArgb(130, 255, 255, 255), Color.FromArgb(5, 255, 255, 255), 90f))
            using (GraphicsPath hp = new GraphicsPath()) { hp.AddEllipse(r.X + 2, r.Y + 2, r.Width - 4, r.Height * 0.48f); g.FillPath(hb, hp); }
            using (Pen rim = new Pen(Color.FromArgb(210, 20, 40, 75), 1.4f)) g.DrawEllipse(rim, r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1);
        }

        public static void Icon(Graphics g, string name, float cx, float cy, float s, Color c)
        {
            float w = Math.Max(1.4f, s / 11f);
            using (Pen p = new Pen(c, w)) using (SolidBrush b = new SolidBrush(c))
            {
                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round; p.LineJoin = LineJoin.Round;
                float l = cx - s / 2f, t = cy - s / 2f, r = cx + s / 2f, bt = cy + s / 2f;
                switch (name)
                {
                    case "chat":
                        using (GraphicsPath gp = RR(new RectangleF(l, t + 1, s, s * 0.76f), s * 0.22f)) g.DrawPath(p, gp);
                        Line(g, l + s * 0.24f, t + s * 0.74f, l + s * 0.22f, bt, c, w);
                        Line(g, l + s * 0.24f, bt - 1, l + s * 0.46f, bt - 1, c, w);
                        FillEllipse(g, cx - s * 0.26f, cy - s * 0.1f, w * 1.3f, w * 1.3f, c);
                        FillEllipse(g, cx - w * 0.65f, cy - s * 0.1f, w * 1.3f, w * 1.3f, c);
                        FillEllipse(g, cx + s * 0.15f, cy - s * 0.1f, w * 1.3f, w * 1.3f, c);
                        break;
                    case "sessions":
                    case "grid":
                        DrawRR(g, new RectangleF(l, t, s, s), 2, c, w);
                        Line(g, cx, t, cx, bt, c, w); Line(g, l, cy, r, cy, c, w);
                        break;
                    case "splitH":
                        DrawRR(g, new RectangleF(l, t, s, s), 2, c, w); Line(g, cx, t, cx, bt, c, w);
                        break;
                    case "splitV":
                        DrawRR(g, new RectangleF(l, t, s, s), 2, c, w); Line(g, l, cy, r, cy, c, w);
                        break;
                    case "items":
                        DrawRR(g, new RectangleF(l, t, s, s), 2.5f, c, w);
                        Line(g, l + s * 0.2f, cy, l + s * 0.42f, cy + s * 0.22f, c, w);
                        Line(g, l + s * 0.42f, cy + s * 0.22f, r - s * 0.18f, t + s * 0.26f, c, w);
                        break;
                    case "library":
                        DrawRR(g, new RectangleF(l, t, s * 0.44f, s), 1.5f, c, w);
                        DrawRR(g, new RectangleF(l + s * 0.5f, t + s * 0.12f, s * 0.46f, s * 0.88f), 1.5f, c, w);
                        break;
                    case "git":
                    case "branch":
                        g.DrawEllipse(p, l + 1, t, s * 0.28f, s * 0.28f);
                        g.DrawEllipse(p, l + 1, bt - s * 0.28f, s * 0.28f, s * 0.28f);
                        g.DrawEllipse(p, r - s * 0.28f - 1, t + s * 0.16f, s * 0.28f, s * 0.28f);
                        Line(g, l + s * 0.14f, t + s * 0.28f, l + s * 0.14f, bt - s * 0.28f, c, w);
                        using (GraphicsPath bp = new GraphicsPath()) { bp.AddBezier(r - s * 0.14f, t + s * 0.42f, r - s * 0.14f, cy + s * 0.22f, l + s * 0.14f, cy, l + s * 0.14f, cy); g.DrawPath(p, bp); }
                        break;
                    case "members":
                        g.DrawEllipse(p, cx - s * 0.28f, t, s * 0.42f, s * 0.42f);
                        using (GraphicsPath mp = new GraphicsPath()) { mp.AddArc(cx - s * 0.46f, cy + s * 0.08f, s * 0.78f, s * 0.7f, 180, 180); g.DrawPath(p, mp); }
                        g.DrawEllipse(p, cx + s * 0.16f, t + s * 0.1f, s * 0.34f, s * 0.34f);
                        Line(g, r - s * 0.08f, cy + s * 0.32f, r - s * 0.08f, bt - 1, c, w);
                        break;
                    case "auto":
                    case "clock":
                        g.DrawEllipse(p, l + 1, t + 1, s - 2, s - 2);
                        Line(g, cx, t + s * 0.22f, cx, cy, c, w); Line(g, cx, cy, r - s * 0.24f, cy + s * 0.14f, c, w);
                        break;
                    case "bot":
                        Mascot(g, new RectangleF(l, t, s, s), "running", c == Color.White ? Theme.MetroCobalt : c);
                        break;
                    case "botWhite":
                        DrawRR(g, new RectangleF(l, t + s * 0.14f, s, s * 0.8f), s * 0.26f, c, w);
                        Line(g, l + s * 0.28f, t + s * 0.14f, l + s * 0.28f, t, c, w);
                        Line(g, r - s * 0.28f, t + s * 0.14f, r - s * 0.28f, t, c, w);
                        FillEllipse(g, cx - s * 0.22f, cy - s * 0.06f, w * 1.5f, w * 1.8f, c);
                        FillEllipse(g, cx + s * 0.13f, cy - s * 0.06f, w * 1.5f, w * 1.8f, c);
                        break;
                    case "plus":
                        Line(g, l + s * 0.12f, cy, r - s * 0.12f, cy, c, w); Line(g, cx, t + s * 0.12f, cx, bt - s * 0.12f, c, w);
                        break;
                    case "minus":
                        Line(g, l + s * 0.12f, cy, r - s * 0.12f, cy, c, w);
                        break;
                    case "close":
                        Line(g, l + s * 0.18f, t + s * 0.18f, r - s * 0.18f, bt - s * 0.18f, c, w);
                        Line(g, r - s * 0.18f, t + s * 0.18f, l + s * 0.18f, bt - s * 0.18f, c, w);
                        break;
                    case "maximize":
                        g.DrawRectangle(p, l + s * 0.16f, t + s * 0.16f, s * 0.68f, s * 0.68f);
                        break;
                    case "restore":
                        g.DrawRectangle(p, l + s * 0.28f, t + s * 0.24f, s * 0.54f, s * 0.54f);
                        Line(g, l + s * 0.18f, bt - s * 0.22f, l + s * 0.18f, t + s * 0.12f, c, w);
                        Line(g, l + s * 0.18f, t + s * 0.12f, r - s * 0.14f, t + s * 0.12f, c, w);
                        break;
                    case "back":
                        Line(g, r - s * 0.15f, cy, l + s * 0.15f, cy, c, w);
                        Line(g, l + s * 0.15f, cy, cx, t + s * 0.15f, c, w);
                        Line(g, l + s * 0.15f, cy, cx, bt - s * 0.15f, c, w);
                        break;
                    case "forward":
                        Line(g, l + s * 0.15f, cy, r - s * 0.15f, cy, c, w);
                        Line(g, r - s * 0.15f, cy, cx, t + s * 0.15f, c, w);
                        Line(g, r - s * 0.15f, cy, cx, bt - s * 0.15f, c, w);
                        break;
                    case "refresh":
                        g.DrawArc(p, l + 2, t + 2, s - 4, s - 4, 30, 275);
                        g.FillPolygon(b, new[] { new PointF(r - s * 0.05f, t + s * 0.18f), new PointF(r - s * 0.02f, cy - s * 0.04f), new PointF(cx + s * 0.04f, t + s * 0.2f) });
                        break;
                    case "search":
                        g.DrawEllipse(p, l + 1, t + 1, s * 0.68f, s * 0.68f);
                        Line(g, l + s * 0.65f, t + s * 0.65f, r - 1, bt - 1, c, w * 1.2f);
                        break;
                    case "chevR":
                        Line(g, cx - s * 0.15f, t + s * 0.2f, cx + s * 0.18f, cy, c, w);
                        Line(g, cx + s * 0.18f, cy, cx - s * 0.15f, bt - s * 0.2f, c, w);
                        break;
                    case "chevD":
                        Line(g, l + s * 0.2f, cy - s * 0.15f, cx, cy + s * 0.18f, c, w);
                        Line(g, cx, cy + s * 0.18f, r - s * 0.2f, cy - s * 0.15f, c, w);
                        break;
                    case "dots":
                        FillEllipse(g, l + 1, cy - w * 0.6f, w * 1.2f, w * 1.2f, c);
                        FillEllipse(g, cx - w * 0.6f, cy - w * 0.6f, w * 1.2f, w * 1.2f, c);
                        FillEllipse(g, r - w * 1.8f, cy - w * 0.6f, w * 1.2f, w * 1.2f, c);
                        break;
                    case "folder":
                        DrawRR(g, new RectangleF(l, t + s * 0.22f, s, s * 0.66f), 2, c, w);
                        g.DrawLines(p, new[] { new PointF(l + 1, t + s * 0.3f), new PointF(l + s * 0.16f, t + s * 0.12f), new PointF(l + s * 0.48f, t + s * 0.12f), new PointF(l + s * 0.6f, t + s * 0.3f) });
                        break;
                    case "file":
                        DrawRR(g, new RectangleF(l + s * 0.15f, t, s * 0.7f, s), 1.5f, c, w);
                        Line(g, l + s * 0.3f, t + s * 0.35f, r - s * 0.3f, t + s * 0.35f, c, w);
                        Line(g, l + s * 0.3f, cy, r - s * 0.3f, cy, c, w);
                        Line(g, l + s * 0.3f, cy + s * 0.24f, r - s * 0.38f, cy + s * 0.24f, c, w);
                        break;
                    case "terminal":
                        DrawRR(g, new RectangleF(l, t, s, s * 0.88f), 2, c, w);
                        Line(g, l + s * 0.22f, t + s * 0.28f, l + s * 0.44f, t + s * 0.46f, c, w);
                        Line(g, l + s * 0.44f, t + s * 0.46f, l + s * 0.22f, t + s * 0.64f, c, w);
                        Line(g, cx, t + s * 0.66f, r - s * 0.24f, t + s * 0.66f, c, w);
                        break;
                    case "monitor":
                        DrawRR(g, new RectangleF(l, t, s, s * 0.72f), 2, c, w);
                        Line(g, cx, t + s * 0.72f, cx, bt - s * 0.06f, c, w);
                        Line(g, l + s * 0.24f, bt - s * 0.06f, r - s * 0.24f, bt - s * 0.06f, c, w);
                        break;
                    case "bell":
                        using (GraphicsPath bp = new GraphicsPath()) { bp.AddArc(l + s * 0.16f, t + s * 0.12f, s * 0.68f, s * 0.72f, 180, 180); bp.AddLine(l + s * 0.84f, t + s * 0.5f, r, bt - s * 0.18f); bp.AddLine(r, bt - s * 0.18f, l, bt - s * 0.18f); bp.AddLine(l, bt - s * 0.18f, l + s * 0.16f, t + s * 0.5f); bp.CloseFigure(); g.DrawPath(p, bp); }
                        Line(g, cx - 2, bt - s * 0.06f, cx + 2, bt - s * 0.06f, c, w);
                        break;
                    case "palette":
                        g.DrawEllipse(p, l + 1, t + 1, s - 2, s - 2);
                        FillEllipse(g, l + s * 0.25f, t + s * 0.25f, w * 1.2f, w * 1.2f, c);
                        FillEllipse(g, l + s * 0.55f, t + s * 0.22f, w * 1.2f, w * 1.2f, c);
                        FillEllipse(g, l + s * 0.24f, t + s * 0.56f, w * 1.2f, w * 1.2f, c);
                        break;
                    case "brush":
                        using (Pen bp2 = new Pen(c, Math.Max(1.5f, w * 1.2f))) { bp2.StartCap = LineCap.Round; bp2.EndCap = LineCap.Round; g.DrawLine(bp2, cx - s * 0.04f, cy - s * 0.04f, cx + s * 0.32f, cy - s * 0.40f); }
                        using (SolidBrush bb2 = new SolidBrush(c)) { g.FillPolygon(bb2, new PointF[] { new PointF(cx - s * 0.10f, cy - s * 0.14f), new PointF(cx + s * 0.04f, cy), new PointF(cx - s * 0.18f, cy + s * 0.20f), new PointF(cx - s * 0.36f, cy + s * 0.36f), new PointF(cx - s * 0.28f, cy + s * 0.16f) }); }
                        break;
                    case "feedback":
                        DrawRR(g, new RectangleF(l + 1, t + 2, s - 2, s * 0.68f), 3f, c, w);
                        Line(g, l + s * 0.28f, t + s * 0.68f, l + s * 0.22f, bt - 1, c, w);
                        Line(g, l + s * 0.22f, bt - 1, l + s * 0.48f, t + s * 0.68f, c, w);
                        Line(g, l + s * 0.25f, cy - s * 0.14f, r - s * 0.25f, cy - s * 0.14f, c, w);
                        Line(g, l + s * 0.25f, cy + s * 0.08f, r - s * 0.34f, cy + s * 0.08f, c, w);
                        break;
                    case "coin":
                        g.DrawEllipse(p, l + 1, t + 1, s - 2, s - 2);
                        Line(g, cx - s * 0.17f, cy - s * 0.22f, cx, cy, c, w * 1.1f);
                        Line(g, cx + s * 0.17f, cy - s * 0.22f, cx, cy, c, w * 1.1f);
                        Line(g, cx, cy, cx, cy + s * 0.26f, c, w * 1.1f);
                        Line(g, cx - s * 0.16f, cy - s * 0.03f, cx + s * 0.16f, cy - s * 0.03f, c, w * 1.05f);
                        Line(g, cx - s * 0.16f, cy + s * 0.12f, cx + s * 0.16f, cy + s * 0.12f, c, w * 1.05f);
                        break;
                    case "card":
                        DrawRR(g, new RectangleF(l, t + s * 0.14f, s, s * 0.72f), 2.5f, c, w);
                        Line(g, l, cy - s * 0.08f, r, cy - s * 0.08f, c, w);
                        Line(g, l + s * 0.18f, cy + s * 0.16f, l + s * 0.42f, cy + s * 0.16f, c, w);
                        break;
                    case "gear":
                        g.DrawEllipse(p, cx - s * 0.2f, cy - s * 0.2f, s * 0.4f, s * 0.4f);
                        g.DrawEllipse(p, cx - s * 0.38f, cy - s * 0.38f, s * 0.76f, s * 0.76f);
                        for (int i = 0; i < 8; i++)
                        {
                            double a = i * Math.PI / 4;
                            Line(g, cx + (float)Math.Cos(a) * s * 0.36f, cy + (float)Math.Sin(a) * s * 0.36f, cx + (float)Math.Cos(a) * s * 0.5f, cy + (float)Math.Sin(a) * s * 0.5f, c, w * 1.1f);
                        }
                        break;
                    case "home":
                        g.DrawLines(p, new[] { new PointF(l, cy), new PointF(cx, t), new PointF(r, cy) });
                        DrawRR(g, new RectangleF(l + s * 0.18f, cy - 1, s * 0.64f, bt - cy), 1.5f, c, w);
                        break;
                    case "start":
                        float hw = s * 0.42f, gap = s * 0.1f;
                        g.FillRectangle(b, l, t, hw, hw); g.FillRectangle(b, l + hw + gap, t, hw, hw);
                        g.FillRectangle(b, l, t + hw + gap, hw, hw); g.FillRectangle(b, l + hw + gap, t + hw + gap, hw, hw);
                        break;
                    case "share":
                        Line(g, cx, t + s * 0.1f, cx, bt - s * 0.25f, c, w);
                        Line(g, cx, t + s * 0.1f, l + s * 0.24f, t + s * 0.38f, c, w);
                        Line(g, cx, t + s * 0.1f, r - s * 0.24f, t + s * 0.38f, c, w);
                        g.DrawArc(p, l + s * 0.12f, cy - s * 0.05f, s * 0.76f, s * 0.8f, 0, 180);
                        break;
                    case "device":
                        DrawRR(g, new RectangleF(l, t + s * 0.08f, s * 0.66f, s * 0.84f), 2, c, w);
                        DrawRR(g, new RectangleF(l + s * 0.54f, t + s * 0.24f, s * 0.44f, s * 0.68f), 2, c, w);
                        break;
                    case "send":
                        Line(g, cx, bt - s * 0.16f, cx, t + s * 0.18f, c, w * 1.2f);
                        Line(g, l + s * 0.2f, cy - s * 0.1f, cx, t + s * 0.18f, c, w * 1.2f);
                        Line(g, r - s * 0.2f, cy - s * 0.1f, cx, t + s * 0.18f, c, w * 1.2f);
                        break;
                    case "play":
                        g.FillPolygon(b, new[] { new PointF(l + s * 0.22f, t + s * 0.14f), new PointF(r - s * 0.14f, cy), new PointF(l + s * 0.22f, bt - s * 0.14f) });
                        break;
                    case "stop":
                        FillRR(g, new RectangleF(l + s * 0.2f, t + s * 0.2f, s * 0.6f, s * 0.6f), 1.5f, c);
                        break;
                    case "check":
                        Line(g, l + s * 0.15f, cy, l + s * 0.4f, bt - s * 0.2f, c, w * 1.2f);
                        Line(g, l + s * 0.4f, bt - s * 0.2f, r - s * 0.12f, t + s * 0.2f, c, w * 1.2f);
                        break;
                    case "warn":
                        using (GraphicsPath wp = new GraphicsPath()) { wp.AddPolygon(new[] { new PointF(cx, t), new PointF(r, bt), new PointF(l, bt) }); g.DrawPath(p, wp); }
                        Line(g, cx, t + s * 0.32f, cx, cy + s * 0.12f, c, w); Line(g, cx, bt - s * 0.2f, cx, bt - s * 0.18f, c, w * 1.4f);
                        break;
                    case "lock":
                    case "shield":
                        DrawRR(g, new RectangleF(l + s * 0.18f, cy - s * 0.05f, s * 0.64f, s * 0.62f), 2, c, w);
                        g.DrawArc(p, l + s * 0.28f, t + s * 0.06f, s * 0.44f, s * 0.5f, 180, 180);
                        break;
                    case "archive":
                        DrawRR(g, new RectangleF(l, t + s * 0.12f, s, s * 0.76f), 2, c, w);
                        Line(g, l, t + s * 0.36f, r, t + s * 0.36f, c, w);
                        Line(g, cx - s * 0.16f, cy + s * 0.12f, cx + s * 0.16f, cy + s * 0.12f, c, w);
                        break;
                    case "pin":
                        Line(g, cx, t, cx, bt, c, w);
                        g.DrawPolygon(p, new[] { new PointF(l + s * 0.2f, t + s * 0.15f), new PointF(r - s * 0.2f, t + s * 0.15f), new PointF(r - s * 0.28f, cy), new PointF(l + s * 0.28f, cy) });
                        break;
                    case "edit":
                        Line(g, l + s * 0.16f, bt - s * 0.16f, r - s * 0.16f, t + s * 0.16f, c, w * 1.5f);
                        Line(g, l + s * 0.12f, bt - s * 0.3f, l + s * 0.3f, bt - s * 0.12f, c, w);
                        break;
                    case "copy":
                        DrawRR(g, new RectangleF(l + s * 0.2f, t + s * 0.22f, s * 0.68f, s * 0.72f), 1.5f, c, w);
                        Line(g, l + s * 0.12f, t + s * 0.68f, l + s * 0.12f, t + s * 0.06f, c, w);
                        Line(g, l + s * 0.12f, t + s * 0.06f, r - s * 0.3f, t + s * 0.06f, c, w);
                        break;
                    case "eye":
                        using (GraphicsPath ep = new GraphicsPath()) { ep.AddBezier(l, cy, l + s * 0.25f, t - s * 0.1f, r - s * 0.25f, t - s * 0.1f, r, cy); ep.AddBezier(r, cy, r - s * 0.25f, bt + s * 0.1f, l + s * 0.25f, bt + s * 0.1f, l, cy); g.DrawPath(p, ep); }
                        FillEllipse(g, cx - s * 0.14f, cy - s * 0.14f, s * 0.28f, s * 0.28f, c);
                        break;
                    case "spark":
                        g.DrawLines(p, new[] { new PointF(cx, t), new PointF(cx + s * 0.12f, cy - s * 0.12f), new PointF(r, cy), new PointF(cx + s * 0.12f, cy + s * 0.12f), new PointF(cx, bt), new PointF(cx - s * 0.12f, cy + s * 0.12f), new PointF(l, cy), new PointF(cx - s * 0.12f, cy - s * 0.12f), new PointF(cx, t) });
                        break;
                    case "globe":
                        g.DrawEllipse(p, l + 1, t + 1, s - 2, s - 2);
                        g.DrawEllipse(p, cx - s * 0.2f, t + 1, s * 0.4f, s - 2);
                        Line(g, l + 2, cy, r - 2, cy, c, w);
                        break;
                    case "wifi":
                        g.DrawArc(p, l - 1, cy - s * 0.2f, s + 2, s * 1.1f, 220, 100);
                        g.DrawArc(p, l + s * 0.2f, cy, s * 0.6f, s * 0.66f, 225, 90);
                        FillEllipse(g, cx - 1.8f, cy + s * 0.32f, 3.6f, 3.6f, c);
                        break;
                    case "star":
                        PointF[] pts = new PointF[10];
                        for (int i = 0; i < 10; i++) { double a = -Math.PI / 2 + i * Math.PI / 5; float rr2 = i % 2 == 0 ? s * 0.5f : s * 0.22f; pts[i] = new PointF(cx + (float)Math.Cos(a) * rr2, cy + (float)Math.Sin(a) * rr2); }
                        g.DrawPolygon(p, pts);
                        break;
                    default:
                        g.DrawEllipse(p, l + s * 0.2f, t + s * 0.2f, s * 0.6f, s * 0.6f);
                        break;
                }
            }
        }
    }
}
