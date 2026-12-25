using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace BTX
{
    // 浮动介绍卡的数据描述（组件「清晰表现」+ hover 介绍）
    public class IntroSpec
    {
        public string Key = "";
        public string Icon = "spark";
        public string Title = "";
        public string Sub = "";
        public string Desc = "";
        public string Shortcut = "";
        public string Live = "";
        public string ActionHint = "点击打开";
        public Color Accent = Color.Empty;
        public RectangleF Rect;
    }

    public partial class MainForm
    {
        private IntroSpec pendingIntro = null;
        private IntroSpec hoveredIntro = null;
        private string introHoverKey = "";
        private int introHoverSince = 0;

        // 注册一个「浮动介绍」热区：与 RegHit 成对调用（后注册的覆盖先注册的 → 最上层组件优先）。
        // inModal=true 用于弹窗内部组件（弹窗打开时主体热区不参与命中）。
        private void RegIntro(RectangleF r, string key, string icon, string title, string sub, string desc, string shortcut = "", string live = "", Color? accent = null, string actionHint = "点击打开", bool inModal = false)
        {
            if (r.Width < 6 || r.Height < 6) return;
            if (!r.Contains(mousePos)) return;
            if (inModal) { if (modal == "") return; }
            else if (UiOverlayActive()) return;
            IntroSpec s = new IntroSpec();
            s.Key = key; s.Icon = icon ?? "spark"; s.Title = title ?? ""; s.Sub = sub ?? "";
            s.Desc = desc ?? ""; s.Shortcut = shortcut ?? ""; s.Live = live ?? "";
            s.ActionHint = actionHint ?? "";
            s.Accent = accent.HasValue ? accent.Value : Theme.Accent;
            s.Rect = r;
            pendingIntro = s;
        }

        private static Color IntroMix(Color c, float alpha)
        {
            int a = (int)Math.Round(Math.Max(0f, Math.Min(1f, alpha)) * 255f);
            return Color.FromArgb(a, c.R, c.G, c.B);
        }

        private static Color IntroFade(Color c, float k)
        {
            int a = (int)Math.Round(c.A * Math.Max(0f, Math.Min(1f, k)));
            return Color.FromArgb(a, c.R, c.G, c.B);
        }

        // OnPaintSafe 末尾（Overlays 之后、Toast 之前）调用：画出高亮取景框与浮动介绍卡
        private void DrawHoverIntro(Graphics g)
        {
            IntroSpec cur = pendingIntro;
            if (cur == null)
            {
                hoveredIntro = null; introHoverKey = ""; introHoverSince = 0;
                return;
            }
            int now = Environment.TickCount;
            if (cur.Key != introHoverKey) { introHoverKey = cur.Key; introHoverSince = now; }
            hoveredIntro = cur;
            float raw = (now - introHoverSince) / 160f;
            if (raw < 0f) raw = 0f;
            if (raw > 1f) raw = 1f;
            float e = 1f - (float)Math.Pow(1.0 - raw, 3.0); // easeOutCubic

            Color ac = Theme.Dark ? Gfx.Shift(cur.Accent, 62) : cur.Accent;
            DrawIntroHighlight(g, cur, ac, e);
            DrawIntroCard(g, cur, ac, e);
        }

        // 清晰表现：柔光描边 + 四角取景括号 + 右上角脉冲格点
        private void DrawIntroHighlight(Graphics g, IntroSpec s, Color ac, float e)
        {
            RectangleF r = s.Rect;
            float t = Lattice.T;
            float pulse = 0.5f + 0.5f * (float)Math.Sin(t * 3.1f);
            float pad = 2.5f + 2.5f * e;
            RectangleF ring = RectangleF.Inflate(r, pad, pad);
            using (GraphicsPath gp = Gfx.RR(ring, 9f))
            using (Pen p = new Pen(IntroMix(ac, 0.92f * e), 1.6f)) g.DrawPath(p, gp);
            using (GraphicsPath glow = Gfx.RR(RectangleF.Inflate(r, pad + 3.5f, pad + 3.5f), 11f))
            using (Pen gp2 = new Pen(IntroMix(ac, 0.16f * e), 3.6f)) g.DrawPath(gp2, glow);
            Lattice.Brackets(g, r, IntroMix(ac, e), 12f, 2.1f, 4.5f + 2.5f * (1f - e));
            float nx = r.Right + 4.5f, ny = r.Y - 4.5f;
            float rr = 5f + 5f * pulse;
            using (Pen rp = new Pen(IntroMix(ac, (1f - pulse) * 0.7f * e), 1.3f)) g.DrawEllipse(rp, nx - rr, ny - rr, rr * 2f, rr * 2f);
            using (SolidBrush sb = new SolidBrush(IntroMix(ac, 0.95f * e))) g.FillEllipse(sb, nx - 2.7f, ny - 2.7f, 5.4f, 5.4f);
            using (SolidBrush wh = new SolidBrush(IntroMix(Color.White, 0.9f * e))) g.FillEllipse(wh, nx - 1f, ny - 1f, 2f, 2f);
        }

        // 浮动介绍卡：图标 + 标题 + 副标题/快捷键 + 说明 + 实时状态 + 操作提示 + 格点抓手
        private void DrawIntroCard(Graphics g, IntroSpec s, Color ac, float e)
        {
            float w = 328f;
            float pad = 15f;
            float innerW = w - pad * 2f;
            Font fTitle = Theme.F(10.2f, FontStyle.Bold);
            Font fSub = Theme.F(7.7f);
            Font fDesc = Theme.F(8.5f);
            Font fLive = Theme.F(7.9f, FontStyle.Bold);
            Font fShort = Theme.Mono(7.5f, FontStyle.Bold);
            Font fFoot = Theme.F(7.4f);

            bool hasDesc = !string.IsNullOrEmpty(s.Desc);
            SizeF descSz = hasDesc ? WrapMeasure(g, s.Desc, fDesc, innerW) : SizeF.Empty;
            float hDesc = descSz.Height;
            bool hasLive = !string.IsNullOrEmpty(s.Live);
            bool hasShort = !string.IsNullOrEmpty(s.Shortcut);

            // 统一纵向预算（见下方绘制游标）
            float h = pad + 36f + 18f;               // header + 分隔区
            if (hasDesc) h += hDesc + 10f;
            if (hasLive) h += 25f;
            h += 30f;                                 // footer
            h += 8f;

            // 位置：优先组件右侧 → 左侧 → 下方
            float side = 1f;
            float x = s.Rect.Right + 16f;
            if (x + w > Width - 10f) { side = -1f; x = s.Rect.X - w - 16f; }
            if (x < 8f)
            {
                side = 0f;
                x = Math.Max(8f, Math.Min(Width - w - 8f, s.Rect.X + s.Rect.Width * 0.5f - w * 0.5f));
            }
            float cy = s.Rect.Y + s.Rect.Height * 0.5f - h * 0.5f;
            float cyMax = Height - h - 10f;
            if (cyMax < 76f) cyMax = 76f;
            float y = Math.Max(76f, Math.Min(cyMax, cy));
            if (side == 0f)
            {
                float below = s.Rect.Bottom + 12f;
                if (below + h < Height - 54f) y = below;
            }
            float slide = (1f - e) * 10f;
            if (side > 0f) x -= slide; else if (side < 0f) x += slide; else y -= slide * 0.6f;

            RectangleF card = new RectangleF(x, y, w, h);
            float fa = 0.18f + 0.82f * e;

            // ---- 底座（阴影 / 渐变 / 描边） ----
            Gfx.Shadow(g, card, 12);
            Color bgTop, bgBot, borderC, ink, sub, dim;
            if (Theme.Dark)
            {
                bgTop = Color.FromArgb(44, 50, 63); bgBot = Color.FromArgb(31, 36, 47);
                borderC = Color.FromArgb(120, ac); ink = Color.FromArgb(242, 245, 250);
                sub = Color.FromArgb(188, 198, 214); dim = Color.FromArgb(146, 156, 176);
            }
            else if (Theme.Flat)
            {
                bgTop = Color.White; bgBot = Color.White;
                borderC = Color.FromArgb(190, ac); ink = Color.FromArgb(22, 24, 28);
                sub = Color.FromArgb(92, 98, 110); dim = Color.FromArgb(132, 138, 148);
            }
            else
            {
                bgTop = Color.FromArgb(254, 254, 252); bgBot = Color.FromArgb(245, 248, 253);
                borderC = Color.FromArgb(190, ac); ink = Color.FromArgb(22, 25, 31);
                sub = Color.FromArgb(88, 95, 108); dim = Color.FromArgb(134, 140, 152);
            }
            if (Theme.Flat) Kit.FillRR(g, card, 7, IntroFade(bgTop, fa));
            else Kit.FillGrad(g, card, 11, IntroFade(bgTop, fa), IntroFade(bgBot, fa));
            Kit.DrawRR(g, card, 11, IntroFade(borderC, fa * 0.9f), 1.2f);
            // 顶部 accent 发丝条（贴在卡片上边缘）
            Kit.FillRR(g, new RectangleF(card.X + pad, card.Y, 42f, 3f), 1.5f, IntroFade(ac, fa));

            // ---- 指向组件的小菱形指针 ----
            if (side != 0f)
            {
                float py = s.Rect.Y + s.Rect.Height * 0.5f;
                if (py < card.Y + 26f) py = card.Y + 26f;
                if (py > card.Bottom - 26f) py = card.Bottom - 26f;
                float ex = side > 0f ? card.X : card.Right;
                float tipX = ex - side * 6.5f;
                PointF[] dia =
                {
                    new PointF(tipX, py),
                    new PointF(ex, py - 6.5f),
                    new PointF(ex + side * 6.5f, py),
                    new PointF(ex, py + 6.5f)
                };
                using (SolidBrush pb = new SolidBrush(IntroFade(bgTop, fa))) g.FillPolygon(pb, dia);
                using (Pen pp = new Pen(IntroFade(borderC, fa * 0.9f), 1.2f))
                {
                    g.DrawLine(pp, tipX, py, ex, py - 6.5f);
                    g.DrawLine(pp, tipX, py, ex, py + 6.5f);
                }
            }

            // ---- Header：图标块（带格点微纹）+ 标题 + 副标题 + 快捷键 ----
            float top = card.Y + pad;
            RectangleF icR = new RectangleF(card.X + pad, top, 36f, 36f);
            if (Theme.Flat) Kit.FillRR(g, icR, 6, IntroFade(ac, fa));
            else Kit.FillGrad(g, icR, 9, IntroFade(Gfx.Shift(ac, 26), fa), IntroFade(Gfx.Shift(ac, -18), fa));
            using (SolidBrush wb = new SolidBrush(Color.FromArgb((int)(52 * fa), 255, 255, 255)))
            {
                g.FillEllipse(wb, icR.Right - 9f, icR.Y + 5f, 2f, 2f);
                g.FillEllipse(wb, icR.Right - 14f, icR.Y + 10f, 2f, 2f);
                g.FillEllipse(wb, icR.Right - 9f, icR.Y + 15f, 2f, 2f);
            }
            Gfx.Icon(g, s.Icon, icR.X + 18f, icR.Y + 18f, 18f, IntroFade(Color.White, fa));

            float titleX = icR.Right + 10f;
            float titleW = card.Right - pad - titleX;
            if (hasShort)
            {
                SizeF ssz = Gfx.Measure(g, s.Shortcut, fShort);
                float pw = ssz.Width + 18f, ph = 21f;
                RectangleF pr = new RectangleF(card.Right - pad - pw, top + 1f, pw, ph);
                Kit.FillRR(g, pr, 5, IntroFade(Theme.Dark ? Color.FromArgb(58, 66, 84) : Color.FromArgb(236, 240, 247), fa));
                Kit.DrawRR(g, pr, 5, IntroFade(Theme.Dark ? Color.FromArgb(96, 110, 138) : Color.FromArgb(204, 212, 226), fa), 1f);
                Kit.Text(g, s.Shortcut, pr, fShort, IntroFade(Theme.Dark ? Color.FromArgb(214, 226, 246) : Color.FromArgb(52, 62, 80), fa), StringAlignment.Center, StringAlignment.Center, false, false);
                titleW = Math.Max(60f, pr.X - 8f - titleX);
            }
            Kit.Text(g, s.Title, new RectangleF(titleX, top - 1f, titleW, 21f), fTitle, IntroFade(ink, fa), StringAlignment.Near, StringAlignment.Center, false, true);
            if (!string.IsNullOrEmpty(s.Sub))
                Kit.Text(g, s.Sub, new RectangleF(titleX, top + 19f, titleW, 16f), fSub, IntroFade(sub, fa), StringAlignment.Near, StringAlignment.Center, false, true);

            // ---- 点线分隔 ----
            float divY = top + 36f + 8f;
            Lattice.DotsRow(g, card.X + pad, card.Right - pad, divY, IntroFade(dim, 0.5f * fa), 7f, 2.1f);

            // ---- 说明正文 ----
            float yy = divY + 10f;
            if (hasDesc)
            {
                Kit.Text(g, s.Desc, new RectangleF(card.X + pad, yy - 1f, innerW, hDesc + 6f), fDesc, IntroFade(Theme.Dark ? Color.FromArgb(216, 224, 236) : Color.FromArgb(50, 56, 68), fa), StringAlignment.Near, StringAlignment.Near, true, false);
                yy += hDesc + 4f;
            }

            // ---- 实时状态行（真实数据） ----
            if (hasLive)
            {
                yy += 5f;
                float t = Lattice.T;
                float pk = 0.5f + 0.5f * (float)Math.Sin(t * 3.4f);
                float hx = card.X + pad + 5f, hy = yy + 9f;
                using (Pen hp = new Pen(IntroMix(ac, (1f - pk) * 0.55f * fa), 1.1f)) g.DrawEllipse(hp, hx - 3.5f - 2.5f * pk, hy - 3.5f - 2.5f * pk, 7f + 5f * pk, 7f + 5f * pk);
                using (SolidBrush db = new SolidBrush(IntroMix(ac, 0.95f * fa))) g.FillEllipse(db, hx - 3f, hy - 3f, 6f, 6f);
                Kit.Text(g, s.Live, new RectangleF(card.X + pad + 14f, yy, innerW - 14f, 18f), fLive, IntroFade(Theme.Dark ? Color.FromArgb(206, 226, 250) : Color.FromArgb(38, 66, 110), fa), StringAlignment.Near, StringAlignment.Center, false, true);
            }

            // ---- Footer：操作提示 + 3×2 格点抓手 ----
            float fy = card.Bottom - 30f;
            if (!string.IsNullOrEmpty(s.ActionHint))
            {
                using (SolidBrush fb = new SolidBrush(IntroFade(ac, 0.92f * fa))) g.FillEllipse(fb, card.X + pad, fy + 8f, 3.4f, 3.4f);
                Kit.Text(g, s.ActionHint, new RectangleF(card.X + pad + 9f, fy, innerW - 24f, 19f), fFoot, IntroFade(Theme.Dark ? Color.FromArgb(186, 200, 224) : Color.FromArgb(74, 82, 98), fa), StringAlignment.Near, StringAlignment.Center, false, true);
            }
            Lattice.Grip(g, card.Right - pad - 13f, fy + 5f, IntroFade(dim, 0.75f * fa));
        }
    }
}
