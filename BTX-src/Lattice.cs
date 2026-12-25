using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace BTX
{
    // =========================================================================
    // Lattice · 格点视觉层（仿 Google 的「全动态网格骨架解构」）
    //   Backdrop    : 页面底 —— 24px 格点阵 + 行波高亮 + 斜向波带内「骨架生长 → 完整骨架 → 解构回格点」
    //   CardWash    : 圆角卡片内的格点洗底（Hero 卡 / 思考气泡 等）
    //   Brackets    : 四角取景括号（组件「清晰表现」）
    //   Deconstruct : 页面切换入场 —— 网格骨架向中线收缩并沉淀为格点
    //   EdgeTicks   : 卡片边缘的格点刻度
    //   RailDeco    : 左右轨的格点纹理 + 沿边缘滑行的节点
    //   Node / DotsRow / Grip : 脉冲节点、点线分隔、3×2 格点抓手
    // 全部由 Environment.TickCount 驱动（120ms 计时器重绘 → 连续动画），无缓存、无外部资源。
    // =========================================================================
    public static class Lattice
    {
        public static float T => (float)(Environment.TickCount % 3600000) / 1000f;

        private static int A(float alpha)
        {
            int v = (int)Math.Round(alpha);
            return v < 0 ? 0 : (v > 255 ? 255 : v);
        }

        private static Color Scale(Color c, float k) => Color.FromArgb(A(c.A * k), c.R, c.G, c.B);

        public static Color DotBase()
        {
            if (Theme.Dark) return Color.FromArgb(40, 112, 156, 228);
            if (Theme.Flat) return Color.FromArgb(28, 96, 116, 148);
            return Color.FromArgb(30, 74, 98, 136);
        }

        public static Color HiBase()
        {
            if (Theme.Dark) return Color.FromArgb(160, 132, 196, 255);
            if (Theme.Flat) return Color.FromArgb(170, Theme.Accent.R, Theme.Accent.G, Theme.Accent.B);
            return Color.FromArgb(180, Theme.Accent.R, Theme.Accent.G, Theme.Accent.B);
        }

        public static Color LineBase()
        {
            if (Theme.Dark) return Color.FromArgb(150, 188, 220);
            if (Theme.Flat) return Color.FromArgb(118, 138, 164);
            return Color.FromArgb(96, 124, 166);
        }

        // ------------------------------------------------------------------ Backdrop
        public static void Backdrop(Graphics g, RectangleF r, float intensity = 1f, bool skeleton = true)
        {
            if (r.Width < 16 || r.Height < 16) return;
            GraphicsState st = g.Save();
            using (GraphicsPath clip = new GraphicsPath())
            {
                clip.AddRectangle(r);
                g.SetClip(clip, CombineMode.Intersect);
                BackdropCore(g, r, intensity, skeleton);
            }
            g.Restore(st);
        }

        private static void BackdropCore(Graphics g, RectangleF r, float intensity, bool skeleton)
        {
            float t = T;
            float w = r.Width, h = r.Height;
            // 1) 行波格点：焦点沿 Lissajous 轨迹游走，衰减波纹扫过点阵并点亮格点
            float fx = r.X + w * (0.5f + 0.40f * (float)Math.Sin(t * 0.19f));
            float fy = r.Y + h * (0.42f + 0.34f * (float)Math.Cos(t * 0.27f));
            float sp = 24f;
            float maxD = (float)Math.Sqrt(w * w + h * h) * 0.55f + 80f;
            Color cBase = Scale(DotBase(), intensity);
            Color cHi = HiBase();
            using (SolidBrush bBase = new SolidBrush(cBase))
            using (SolidBrush b1 = new SolidBrush(Scale(cHi, 0.22f * intensity)))
            using (SolidBrush b2 = new SolidBrush(Scale(cHi, 0.48f * intensity)))
            using (SolidBrush b3 = new SolidBrush(Scale(cHi, 0.82f * intensity)))
            {
                int iy = 0;
                for (float y = r.Y + 12f; y < r.Bottom; y += sp, iy++)
                {
                    int ix = 0;
                    for (float x = r.X + 12f; x < r.Right; x += sp, ix++)
                    {
                        bool major = (ix % 4 == 0) && (iy % 4 == 0);
                        float dx = x - fx, dy = y - fy;
                        float d = (float)Math.Sqrt(dx * dx + dy * dy);
                        float wave = (float)Math.Sin(d * 0.050f - t * 2.3f);
                        float atten = 1f - d / maxD;
                        if (atten < 0f) atten = 0f;
                        float energy = wave * atten;
                        if (energy > 0.34f)
                        {
                            float k = (energy - 0.34f) / 0.66f;
                            float sz = 2.2f + 2.6f * k + (major ? 1.3f : 0f);
                            g.FillEllipse(k > 0.52f ? b3 : (k > 0.2f ? b2 : b1), x - sz * 0.5f, y - sz * 0.5f, sz, sz);
                        }
                        else
                        {
                            float bs = major ? 2.1f : 1.4f;
                            g.FillRectangle(bBase, x - bs * 0.5f, y - bs * 0.5f, bs, bs);
                        }
                    }
                }
            }
            if (skeleton) SkeletonBand(g, r, t, intensity);
        }

        // 斜向波带：骨架在带前段从格点生长，中段完整，后段收缩解构、节点沉淀为发亮的格点（全动态）
        private static void SkeletonBand(Graphics g, RectangleF r, float t, float intensity)
        {
            float w = r.Width, h = r.Height;
            float cell = 48f;
            float period = w * 0.55f + h * 0.83f + 520f;
            float travel = (t * 92f) % period;
            Color lc = LineBase();
            Color hc = HiBase();
            using (Pen p1 = new Pen(Color.FromArgb(A(20 * intensity), lc), 1f))
            using (Pen p2 = new Pen(Color.FromArgb(A(42 * intensity), lc), 1f))
            using (Pen p3 = new Pen(Color.FromArgb(A(68 * intensity), lc), 1f))
            using (Pen pTick = new Pen(Color.FromArgb(A(30 * intensity), lc), 1f))
            using (SolidBrush nb1 = new SolidBrush(Color.FromArgb(A(120 * intensity), hc)))
            using (SolidBrush nb2 = new SolidBrush(Color.FromArgb(A(220 * intensity), hc)))
            {
                int cy = 0;
                for (float y = r.Y + 12f; y < r.Bottom; y += cell, cy++)
                {
                    int cx = 0;
                    for (float x = r.X + 12f; x < r.Right; x += cell, cx++)
                    {
                        float proj = (x - r.X) * 0.55f + (y - r.Y) * 0.83f;
                        float m = (proj - travel) % period;
                        if (m < 0f) m += period;
                        if (m < 430f)
                        {
                            float a;
                            if (m < 110f) a = m / 110f;
                            else if (m < 250f) a = 1f;
                            else a = 1f - (m - 250f) / 180f;
                            if (a < 0.03f) continue;
                            float grow;
                            if (m < 110f) grow = m / 110f;
                            else if (m < 250f) grow = 1f;
                            else grow = 1f - (m - 250f) / 180f;
                            Pen pen = a > 0.72f ? p3 : (a > 0.36f ? p2 : p1);
                            float lw = cell * grow;
                            g.DrawLine(pen, x, y, Math.Min(x + lw, r.Right), y);
                            g.DrawLine(pen, x, y, x, Math.Min(y + lw, r.Bottom));
                            if (m > 250f)
                            {
                                float kk = (m - 250f) / 180f; // 0..1 解构进度
                                float sz = 2.6f + 2.8f * kk;
                                g.FillEllipse(kk > 0.5f ? nb2 : nb1, x - sz * 0.5f, y - sz * 0.5f, sz, sz);
                            }
                        }
                        else
                        {
                            // 远场稀疏刻度（固定哈希，不闪烁）
                            int hsh = (cx * 73856093) ^ (cy * 19349663);
                            if (((hsh >> 3) & 31) == 0)
                            {
                                g.DrawLine(pTick, x - 2.5f, y, x + 2.5f, y);
                                g.DrawLine(pTick, x, y - 2.5f, x, y + 2.5f);
                            }
                        }
                    }
                }
            }
        }

        // ------------------------------------------------------------------ CardWash
        public static void CardWash(Graphics g, RectangleF r, float radius, float intensity = 0.8f, bool skeleton = true)
        {
            if (r.Width < 24 || r.Height < 16) return;
            GraphicsState st = g.Save();
            using (GraphicsPath p = Gfx.RR(r, radius))
            {
                g.SetClip(p, CombineMode.Intersect);
                BackdropCore(g, r, intensity, skeleton);
            }
            g.Restore(st);
        }

        // ------------------------------------------------------------------ Brackets / ticks / nodes
        public static void Brackets(Graphics g, RectangleF r, Color c, float len = 10f, float w = 1.6f, float inset = 0f)
        {
            RectangleF q = RectangleF.Inflate(r, inset, inset);
            float l = Math.Min(len, Math.Min(q.Width, q.Height) * 0.42f);
            if (l < 1.5f) return;
            using (Pen p = new Pen(c, w))
            {
                p.StartCap = LineCap.Round;
                p.EndCap = LineCap.Round;
                g.DrawLine(p, q.Left, q.Top, q.Left + l, q.Top);
                g.DrawLine(p, q.Left, q.Top, q.Left, q.Top + l);
                g.DrawLine(p, q.Right, q.Top, q.Right - l, q.Top);
                g.DrawLine(p, q.Right, q.Top, q.Right, q.Top + l);
                g.DrawLine(p, q.Left, q.Bottom, q.Left + l, q.Bottom);
                g.DrawLine(p, q.Left, q.Bottom, q.Left, q.Bottom - l);
                g.DrawLine(p, q.Right, q.Bottom, q.Right - l, q.Bottom);
                g.DrawLine(p, q.Right, q.Bottom, q.Right, q.Bottom - l);
            }
        }

        public static void EdgeTicks(Graphics g, RectangleF r, Color c, float spacing = 24f, float len = 3.2f)
        {
            if (r.Width < spacing * 2 || r.Height < spacing * 2) return;
            using (Pen p = new Pen(c, 1f))
            {
                for (float x = r.X + spacing; x < r.Right - 4f; x += spacing)
                {
                    g.DrawLine(p, x, r.Y, x, r.Y + len);
                    g.DrawLine(p, x, r.Bottom, x, r.Bottom - len);
                }
                for (float y = r.Y + spacing; y < r.Bottom - 4f; y += spacing)
                {
                    g.DrawLine(p, r.X, y, r.X + len, y);
                    g.DrawLine(p, r.Right, y, r.Right - len, y);
                }
            }
        }

        public static void Node(Graphics g, float cx, float cy, float phaseOffset, Color c)
        {
            float k = 0.5f + 0.5f * (float)Math.Sin(T * 2.2f + phaseOffset);
            float ringR = 5f + 5f * k;
            using (Pen p = new Pen(Color.FromArgb(A(150 * (1f - k)), c), 1.2f)) g.DrawEllipse(p, cx - ringR, cy - ringR, ringR * 2f, ringR * 2f);
            using (SolidBrush b = new SolidBrush(c)) g.FillEllipse(b, cx - 2.4f, cy - 2.4f, 4.8f, 4.8f);
        }

        public static void DotsRow(Graphics g, float x1, float x2, float y, Color c, float gap = 6f, float size = 2f)
        {
            if (x2 <= x1 + size) return;
            using (SolidBrush b = new SolidBrush(c))
                for (float x = x1; x <= x2 - size + 0.01f; x += gap) g.FillEllipse(b, x, y - size * 0.5f, size, size);
        }

        public static void Grip(Graphics g, float x, float y, Color c)
        {
            using (SolidBrush b = new SolidBrush(c))
                for (int iy = 0; iy < 2; iy++)
                    for (int ix = 0; ix < 3; ix++)
                        g.FillEllipse(b, x + ix * 5f, y + iy * 5f, 2.2f, 2.2f);
        }

        // 左右轨的格点纹理 + 沿内侧边缘滑行的节点（全动态）
        public static void RailDeco(Graphics g, RectangleF r, bool leftRail)
        {
            if (r.Width < 20 || r.Height < 40) return;
            float t = T;
            using (SolidBrush b = new SolidBrush(Color.FromArgb(22, 255, 255, 255)))
            {
                for (float y = r.Y + 16f; y < r.Bottom - 12f; y += 24f)
                    for (float x = r.X + 9f; x < r.Right - 6f; x += 16f)
                        g.FillRectangle(b, x, y, 1.3f, 1.3f);
            }
            float cy = r.Y + 28f + (r.Height - 56f) * (0.5f + 0.5f * (float)Math.Sin(t * 0.42f + (leftRail ? 0f : 2.1f)));
            float ex = leftRail ? r.Right - 1.5f : r.X + 1.5f;
            using (Pen p = new Pen(Color.FromArgb(46, 176, 224, 255), 1.4f))
                g.DrawLine(p, ex, cy - 15f, ex, cy + 15f);
            using (SolidBrush halo = new SolidBrush(Color.FromArgb(64, 160, 214, 255))) g.FillEllipse(halo, ex - 5f, cy - 5f, 10f, 10f);
            using (SolidBrush sb = new SolidBrush(Color.FromArgb(225, 226, 244, 255))) g.FillEllipse(sb, ex - 2.2f, cy - 2.2f, 4.4f, 4.4f);
        }

        // ------------------------------------------------------------------ Deconstruct（入场：骨架 → 格点）
        public static void Deconstruct(Graphics g, RectangleF r, float p, Color accent)
        {
            if (p <= 0f || p >= 1f || r.Width < 60 || r.Height < 60) return;
            GraphicsState st = g.Save();
            using (GraphicsPath clip = new GraphicsPath())
            {
                clip.AddRectangle(r);
                g.SetClip(clip, CombineMode.Intersect);
                float fade = (float)Math.Pow(1.0 - p, 1.25);
                float cell = 46f;
                float shrink = p * 0.94f;
                float cx = r.X + r.Width * 0.5f, cy = r.Y + r.Height * 0.5f;
                // 1) 向中线收缩的骨架线
                using (Pen vp = new Pen(Color.FromArgb(A(96 * fade), accent), 1f))
                {
                    for (float x = r.X + 14f; x < r.Right; x += cell)
                    {
                        float half = r.Height * 0.5f * (1f - shrink);
                        if (half > 3f) g.DrawLine(vp, x, cy - half, x, cy + half);
                    }
                    for (float y = r.Y + 14f; y < r.Bottom; y += cell)
                    {
                        float half = r.Width * 0.5f * (1f - shrink);
                        if (half > 3f) g.DrawLine(vp, cx - half, y, cx + half, y);
                    }
                }
                // 2) 交点格点：随 p 长大并接管骨架
                float dk = Math.Min(1f, p * 1.7f);
                int da = A((70 + 150 * fade) * dk);
                if (da > 3)
                {
                    using (SolidBrush db = new SolidBrush(Color.FromArgb(da, accent)))
                        for (float y = r.Y + 14f; y < r.Bottom; y += cell)
                            for (float x = r.X + 14f; x < r.Right; x += cell)
                            {
                                float s = 1.6f + 2.2f * p;
                                g.FillEllipse(db, x - s * 0.5f, y - s * 0.5f, s, s);
                            }
                }
                // 3) 前沿扫描线 + 薄光带
                float sy = r.Y + r.Height * p;
                using (SolidBrush band = new SolidBrush(Color.FromArgb(A(20 * fade), accent)))
                    g.FillRectangle(band, r.X, sy - 22f, r.Width, 22f);
                using (Pen sp = new Pen(Color.FromArgb(A(120 * fade), accent), 1.4f))
                    g.DrawLine(sp, r.X, sy, r.Right, sy);
            }
            g.Restore(st);
        }
    }
}
