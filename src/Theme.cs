using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PadDesk
{
    internal static class Theme
    {
        // Anime Astral-Tech Dark OLED Palette (Deep Indigo + Sakura Pink + Starlight Cyan + Astral Violet)
        public static readonly Color BgDeep = Color.FromArgb(13, 17, 32);
        public static readonly Color BgCard = Color.FromArgb(20, 26, 48);
        public static readonly Color BgCardAlt = Color.FromArgb(28, 36, 66);
        public static readonly Color BgInput = Color.FromArgb(16, 21, 39);
        public static readonly Color BgHover = Color.FromArgb(36, 46, 84);

        public static readonly Color GlassTop = Color.FromArgb(238, 17, 22, 42);
        public static readonly Color GlassBottom = Color.FromArgb(244, 12, 16, 32);
        public static readonly Color ItemRest = Color.FromArgb(178, 26, 34, 62);
        public static readonly Color ItemSelectLeft = Color.FromArgb(232, 62, 38, 86);
        public static readonly Color ItemSelectRight = Color.FromArgb(232, 26, 56, 92);

        public static readonly Color Sakura = Color.FromArgb(255, 132, 186);
        public static readonly Color SakuraSoft = Color.FromArgb(255, 174, 212);
        public static readonly Color Cyan = Color.FromArgb(110, 231, 255);
        public static readonly Color Violet = Color.FromArgb(168, 139, 250);
        public static readonly Color Mint = Color.FromArgb(94, 242, 214);
        public static readonly Color Coral = Color.FromArgb(255, 102, 136);
        public static readonly Color Amber = Color.FromArgb(255, 204, 112);

        public static readonly Color TextPrimary = Color.FromArgb(245, 247, 255);
        public static readonly Color TextSecondary = Color.FromArgb(178, 192, 226);
        public static readonly Color TextMuted = Color.FromArgb(124, 139, 178);
        public static readonly Color BorderSubtle = Color.FromArgb(66, 152, 178, 255);
        public static readonly Color BorderBright = Color.FromArgb(150, 255, 146, 198);

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        public static void EnableDarkTitleBar(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return;
            try
            {
                int enabled = 1;
                if (DwmSetWindowAttribute(hwnd, 20, ref enabled, sizeof(int)) != 0)
                    DwmSetWindowAttribute(hwnd, 19, ref enabled, sizeof(int));
            }
            catch { }
        }

        public static GraphicsPath RoundedRect(RectangleF r, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            float d = Math.Min(radius * 2f, Math.Min(r.Width, r.Height));
            if (d <= 0.5f) { path.AddRectangle(r); return path; }
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static void DrawFourPointStar(Graphics g, float cx, float cy, float radius, Color color)
        {
            float inner = radius * 0.28f;
            PointF[] pts = new PointF[]
            {
                new PointF(cx, cy - radius),
                new PointF(cx + inner, cy - inner),
                new PointF(cx + radius, cy),
                new PointF(cx + inner, cy + inner),
                new PointF(cx, cy + radius),
                new PointF(cx - inner, cy + inner),
                new PointF(cx - radius, cy),
                new PointF(cx - inner, cy - inner)
            };
            using (SolidBrush b = new SolidBrush(color))
                g.FillPolygon(b, pts);
        }

        public static void DrawCornerBrackets(Graphics g, RectangleF r, float len, float thickness, Color tlColor, Color brColor)
        {
            using (Pen pTl = new Pen(tlColor, thickness) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            using (Pen pBr = new Pen(brColor, thickness) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawLine(pTl, r.Left, r.Top + len, r.Left, r.Top);
                g.DrawLine(pTl, r.Left, r.Top, r.Left + len, r.Top);
                g.DrawLine(pTl, r.Right - len, r.Top, r.Right, r.Top);
                g.DrawLine(pTl, r.Right, r.Top, r.Right, r.Top + len);

                g.DrawLine(pBr, r.Left, r.Bottom - len, r.Left, r.Bottom);
                g.DrawLine(pBr, r.Left, r.Bottom, r.Left + len, r.Bottom);
                g.DrawLine(pBr, r.Right - len, r.Bottom, r.Right, r.Bottom);
                g.DrawLine(pBr, r.Right, r.Bottom, r.Right, r.Bottom - len);
            }
        }

        public static float MeasureKeycap(Graphics g, string label, Font font, float h)
        {
            SizeF sz = g.MeasureString(label, font, 200, StringFormat.GenericTypographic);
            return Math.Max(h, sz.Width + 14f);
        }

        public static float DrawKeycap(Graphics g, string label, Font font, float x, float y, float h, Color accent)
        {
            float w = MeasureKeycap(g, label, font, h);
            RectangleF rect = new RectangleF(x, y, w, h);
            using (GraphicsPath path = RoundedRect(rect, h * 0.38f))
            using (LinearGradientBrush fill = new LinearGradientBrush(rect,
                Color.FromArgb(220, 34, 42, 74), Color.FromArgb(230, 20, 25, 48), LinearGradientMode.Vertical))
            using (Pen border = new Pen(Color.FromArgb(200, accent.R, accent.G, accent.B), 1.3f))
            using (SolidBrush textBrush = new SolidBrush(accent))
            using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                g.FillPath(fill, path);
                g.DrawPath(border, path);
                g.DrawString(label, font, textBrush, new RectangleF(x, y + 0.5f, w, h), sf);
            }
            return w;
        }

        public static Image LoadEmbeddedImage(string resourceName)
        {
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                using (Stream s = asm.GetManifestResourceStream(resourceName))
                {
                    if (s == null) return null;
                    using (Image temp = Image.FromStream(s))
                        return new Bitmap(temp);
                }
            }
            catch
            {
                return null;
            }
        }

        public static void DrawCircularAvatar(Graphics g, Image img, RectangleF rect, Color ringStart, Color ringEnd)
        {
            GraphicsState state = g.Save();
            try
            {
                using (GraphicsPath clip = new GraphicsPath())
                {
                    clip.AddEllipse(rect);
                    using (SolidBrush bg = new SolidBrush(Color.FromArgb(240, 18, 24, 46)))
                        g.FillPath(bg, clip);
                    if (img != null)
                    {
                        g.SetClip(clip, CombineMode.Intersect);
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.DrawImage(img, rect);
                        g.ResetClip();
                    }
                    else
                    {
                        DrawFallbackEmblem(g, rect, ringStart, ringEnd);
                    }
                }
                using (LinearGradientBrush rimBrush = new LinearGradientBrush(rect, ringStart, ringEnd, 45f))
                using (Pen rim = new Pen(rimBrush, 2.2f))
                    g.DrawEllipse(rim, rect);
            }
            finally
            {
                g.Restore(state);
            }
        }

        static void DrawFallbackEmblem(Graphics g, RectangleF rect, Color c1, Color c2)
        {
            float cx = rect.X + rect.Width / 2f;
            float cy = rect.Y + rect.Height / 2f;
            DrawFourPointStar(g, cx, cy, rect.Width * 0.34f, c1);
            DrawFourPointStar(g, cx + rect.Width * 0.2f, cy - rect.Height * 0.2f, rect.Width * 0.12f, c2);
        }

        public sealed class AnimeColorTable : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground { get { return BgCard; } }
            public override Color ImageMarginGradientBegin { get { return BgCard; } }
            public override Color ImageMarginGradientMiddle { get { return BgCard; } }
            public override Color ImageMarginGradientEnd { get { return BgCard; } }
            public override Color MenuBorder { get { return Color.FromArgb(95, 130, 170, 255); } }
            public override Color MenuItemBorder { get { return Color.FromArgb(140, 255, 132, 186); } }
            public override Color MenuItemSelected { get { return BgHover; } }
            public override Color MenuItemSelectedGradientBegin { get { return Color.FromArgb(52, 42, 82); } }
            public override Color MenuItemSelectedGradientEnd { get { return Color.FromArgb(30, 56, 86); } }
            public override Color SeparatorDark { get { return Color.FromArgb(58, 130, 152, 215); } }
            public override Color SeparatorLight { get { return Color.Transparent; } }
        }

        public sealed class AnimeMenuRenderer : ToolStripProfessionalRenderer
        {
            public AnimeMenuRenderer() : base(new AnimeColorTable()) { RoundedEdges = false; }

            protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
            {
                Rectangle r = new Rectangle(4, 1, e.Item.Width - 8, e.Item.Height - 2);
                if (e.Item.Selected && e.Item.Enabled)
                {
                    e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    using (GraphicsPath p = RoundedRect(r, 6f))
                    using (LinearGradientBrush b = new LinearGradientBrush(r,
                        Color.FromArgb(62, 44, 92), Color.FromArgb(30, 58, 92), LinearGradientMode.Horizontal))
                    using (Pen pen = new Pen(Color.FromArgb(150, 255, 132, 186), 1f))
                    {
                        e.Graphics.FillPath(b, p);
                        e.Graphics.DrawPath(pen, p);
                    }
                    using (SolidBrush bar = new SolidBrush(Sakura))
                        e.Graphics.FillRectangle(bar, r.X + 2, r.Y + 5, 3, r.Height - 10);
                }
            }

            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                e.Graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                e.TextColor = e.Item.Enabled ? (e.Item.Selected ? TextPrimary : TextSecondary) : SakuraSoft;
                base.OnRenderItemText(e);
            }

            protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
            {
                int y = e.Item.Height / 2;
                using (Pen p = new Pen(Color.FromArgb(50, 150, 175, 255), 1f))
                    e.Graphics.DrawLine(p, 12, y, e.Item.Width - 12, y);
            }
        }
    }
}
