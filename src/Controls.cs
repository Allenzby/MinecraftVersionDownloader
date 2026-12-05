using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace McDownloader
{
    internal static class Theme
    {
        public static readonly Color Bg = Color.FromArgb(243, 246, 249);
        public static readonly Color Card = Color.White;
        public static readonly Color Border = Color.FromArgb(226, 232, 239);
        public static readonly Color InputBorder = Color.FromArgb(212, 220, 230);
        public static readonly Color Text = Color.FromArgb(43, 51, 60);
        public static readonly Color Muted = Color.FromArgb(108, 120, 133);
        public static readonly Color MutedLight = Color.FromArgb(158, 169, 180);
        public static readonly Color Accent = Color.FromArgb(76, 175, 80);
        public static readonly Color AccentHover = Color.FromArgb(67, 160, 71);
        public static readonly Color AccentDown = Color.FromArgb(56, 142, 60);
        public static readonly Color AccentDark = Color.FromArgb(46, 125, 50);
        public static readonly Color Warn = Color.FromArgb(198, 120, 30);
        public static readonly Color LogBg = Color.FromArgb(29, 35, 42);
        public static readonly Color LogText = Color.FromArgb(199, 208, 218);
    }

    /// <summary>
    /// 界面缩放。设计稿按 96 DPI（100%）写的，这里统一乘一个比例，
    /// 让 150%、200% 这类高缩放屏幕上的排版和字体保持一致。
    /// </summary>
    internal static class Ui
    {
        /// <summary>布局缩放比例（1 = 96 DPI 下的设计像素）。</summary>
        public static float Scale = 1F;

        /// <summary>字号缩放比例：抵消「字号是点、会自动跟着 DPI 变大」的部分。</summary>
        public static float FontFactor = 1F;

        public const int DesignWidth = 660;
        public const int DesignHeight = 652;

        public static void Init()
        {
            float dpi = 96F;
            try
            {
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
                {
                    dpi = g.DpiY;
                }
            }
            catch { }

            if (dpi < 96F) dpi = 96F;

            float scale = dpi / 96F;

            // 屏幕实在放不下时按比例收一点（比如小屏笔记本开到 150%）
            try
            {
                Rectangle wa = Screen.PrimaryScreen.WorkingArea;
                float fitH = (wa.Height - 60F) / DesignHeight;
                float fitW = (wa.Width - 60F) / DesignWidth;
                float fit = Math.Min(fitH, fitW);
                if (fit > 0F && fit < scale) scale = fit;
            }
            catch { }

            if (scale < 1F) scale = 1F;

            Scale = scale;
            FontFactor = scale * 96F / dpi;
        }

        /// <summary>设计像素 → 实际像素。</summary>
        public static int D(int v)
        {
            return (int)Math.Round(v * Scale);
        }

        /// <summary>设计像素 → 实际像素（浮点）。</summary>
        public static float DF(float v)
        {
            return v * Scale;
        }

        public static Font Font(string family, float size)
        {
            return Font(family, size, FontStyle.Regular);
        }

        public static Font Font(string family, float size, FontStyle style)
        {
            float s = size * FontFactor;
            if (s < 1F) s = 1F;
            return new Font(family, s, style);
        }
    }

    internal static class Draw
    {
        public static GraphicsPath Rounded(Rectangle r, int radius)
        {
            GraphicsPath path = new GraphicsPath();

            if (r.Width <= 0 || r.Height <= 0)
            {
                path.AddRectangle(r);
                return path;
            }

            if (radius <= 0)
            {
                path.AddRectangle(r);
                return path;
            }

            int d = radius * 2;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;

            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    public enum ButtonVariant
    {
        Primary,
        Secondary,
        Ghost
    }

    /// <summary>圆角按钮，自绘正常/悬停/按下/禁用状态。</summary>
    public class FlatButton : Button
    {
        private bool hover;
        private bool down;
        private ButtonVariant variant = ButtonVariant.Secondary;

        public ButtonVariant Variant
        {
            get { return variant; }
            set { variant = value; Invalidate(); }
        }

        public FlatButton()
        {
            SetStyle(ControlStyles.UserPaint
                | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw
                | ControlStyles.SupportsTransparentBackColor, true);

            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            UseVisualStyleBackColor = false;
            BackColor = Theme.Card;
            ForeColor = Theme.Text;
            Font = Ui.Font("Microsoft YaHei UI", 9.5F);
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            hover = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hover = false;
            down = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                down = true;
                Invalidate();
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            down = false;
            Invalidate();
            base.OnMouseUp(e);
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            Cursor = Enabled ? Cursors.Hand : Cursors.Default;
            Invalidate();
            base.OnEnabledChanged(e);
        }

        protected override void OnGotFocus(EventArgs e)
        {
            Invalidate();
            base.OnGotFocus(e);
        }

        protected override void OnLostFocus(EventArgs e)
        {
            Invalidate();
            base.OnLostFocus(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);

            Color fill;
            Color border;
            Color fore;

            if (variant == ButtonVariant.Primary)
            {
                fill = !Enabled ? Color.FromArgb(191, 216, 192)
                     : down ? Theme.AccentDown
                     : hover ? Theme.AccentHover
                     : Theme.Accent;
                border = Color.Transparent;
                fore = Color.White;
            }
            else if (variant == ButtonVariant.Secondary)
            {
                fill = !Enabled ? Color.FromArgb(248, 250, 252)
                     : down ? Color.FromArgb(237, 242, 247)
                     : hover ? Color.FromArgb(246, 249, 252)
                     : Color.White;
                border = !Enabled ? Color.FromArgb(236, 241, 246) : Theme.InputBorder;
                fore = !Enabled ? Theme.MutedLight : Theme.Text;
            }
            else
            {
                fill = down ? Color.FromArgb(234, 240, 246)
                     : hover ? Color.FromArgb(244, 248, 251)
                     : Color.White;
                border = Color.Transparent;
                fore = !Enabled ? Theme.MutedLight : Theme.Muted;
            }

            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            int radius = Math.Max(Ui.D(4), Math.Min(Ui.D(9), Height / 4));

            using (GraphicsPath path = Draw.Rounded(r, radius))
            {
                using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, path);
                if (border != Color.Transparent)
                {
                    using (Pen p = new Pen(border)) g.DrawPath(p, path);
                }
            }

            TextRenderer.DrawText(g, Text, Font, r, fore,
                TextFormatFlags.HorizontalCenter
                | TextFormatFlags.VerticalCenter
                | TextFormatFlags.EndEllipsis
                | TextFormatFlags.NoPrefix);

            if (Focused && ShowFocusCues)
            {
                ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(r, -6, -6), fore, fill);
            }
        }
    }

    /// <summary>绿勾复选框，替代系统默认样式。</summary>
    public class FlatCheckBox : CheckBox
    {
        private bool hover;

        public FlatCheckBox()
        {
            SetStyle(ControlStyles.UserPaint
                | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw, true);

            AutoSize = false;
            BackColor = Theme.Card;
            Font = Ui.Font("Microsoft YaHei UI", 9F);
            Cursor = Cursors.Hand;
            Height = Ui.D(24);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            hover = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hover = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            Cursor = Enabled ? Cursors.Hand : Cursors.Default;
            Invalidate();
            base.OnEnabledChanged(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);

            int box = Ui.D(18);
            int top = (Height - box) / 2;
            Rectangle br = new Rectangle(0, top, box, box);

            Color fill;
            Color border;

            if (!Enabled)
            {
                fill = Checked ? Color.FromArgb(191, 216, 192) : Color.FromArgb(245, 248, 250);
                border = Color.FromArgb(226, 232, 238);
            }
            else if (Checked)
            {
                fill = hover ? Theme.AccentHover : Theme.Accent;
                border = Theme.AccentDark;
            }
            else
            {
                fill = Color.White;
                border = hover ? Color.FromArgb(150, 165, 180) : Color.FromArgb(200, 210, 220);
            }

            using (GraphicsPath path = Draw.Rounded(br, Ui.D(5)))
            {
                using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, path);
                using (Pen p = new Pen(border)) g.DrawPath(p, path);
            }

            if (Checked)
            {
                using (Pen pen = new Pen(Color.White, Ui.DF(2.2F)))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    pen.LineJoin = LineJoin.Round;
                    g.DrawLines(pen, new PointF[]
                    {
                        new PointF(br.X + Ui.DF(4.4F), br.Y + Ui.DF(9.3F)),
                        new PointF(br.X + Ui.DF(7.5F), br.Y + Ui.DF(12.4F)),
                        new PointF(br.X + Ui.DF(13.4F), br.Y + Ui.DF(5.4F))
                    });
                }
            }

            Rectangle tr = new Rectangle(box + Ui.D(8), 0, Math.Max(10, Width - box - Ui.D(8)), Height);
            TextRenderer.DrawText(g, Text, Font, tr,
                Enabled ? Theme.Text : Theme.MutedLight,
                TextFormatFlags.VerticalCenter
                | TextFormatFlags.Left
                | TextFormatFlags.NoPrefix
                | TextFormatFlags.EndEllipsis);

            if (Focused && ShowFocusCues)
            {
                ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(tr, -2, -2));
            }
        }
    }

    /// <summary>
    /// 下拉框。系统 ComboBox 的高度是跟着字体算的，高 DPI 下会比设计稿矮一截；
    /// 这里改成自绘选项，让高度和设计稿一致。
    /// </summary>
    public class ScaledCombo : ComboBox
    {
        public ScaledCombo()
        {
            DropDownStyle = ComboBoxStyle.DropDownList;
            FlatStyle = FlatStyle.Flat;
            DrawMode = DrawMode.OwnerDrawFixed;
            BackColor = Color.White;
            ForeColor = Theme.Text;
            Font = Ui.Font("Microsoft YaHei UI", 9F);
            ItemHeight = ItemHeightForScale();
        }

        private static int ItemHeightForScale()
        {
            // 系统的 ComboBox 会在 ItemHeight 之外再加约 6 px 边框
            return Math.Max(12, Ui.D(26) - 6);
        }

        protected override void OnMeasureItem(MeasureItemEventArgs e)
        {
            base.OnMeasureItem(e);
            e.ItemHeight = ItemHeightForScale();
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            Graphics g = e.Graphics;

            bool isEdit = (e.State & DrawItemState.ComboBoxEdit) == DrawItemState.ComboBoxEdit;
            bool selected = !isEdit
                && (e.State & DrawItemState.Selected) == DrawItemState.Selected
                && (e.State & DrawItemState.Disabled) == 0;

            Color back = !Enabled ? Color.FromArgb(246, 249, 252)
                       : selected ? Color.FromArgb(233, 243, 234)
                       : Color.White;
            Color fore = !Enabled ? Theme.Muted
                       : selected ? Theme.AccentDark
                       : Theme.Text;

            using (SolidBrush b = new SolidBrush(back))
            {
                g.FillRectangle(b, e.Bounds);
            }

            if (e.Index < 0 || e.Index >= Items.Count) return;

            string text = GetItemText(Items[e.Index]);
            Rectangle r = new Rectangle(
                e.Bounds.X + Ui.D(4), e.Bounds.Y,
                Math.Max(8, e.Bounds.Width - Ui.D(8)), e.Bounds.Height);

            TextRenderer.DrawText(g, text, Font, r, fore,
                TextFormatFlags.Left
                | TextFormatFlags.VerticalCenter
                | TextFormatFlags.NoPrefix
                | TextFormatFlags.EndEllipsis);
        }
    }

    /// <summary>圆角进度条（0-100）。</summary>
    public class RoundProgress : Control
    {
        private int value;

        public int Value
        {
            get { return value; }
            set
            {
                int v = value;
                if (v < 0) v = 0;
                if (v > 100) v = 100;
                if (v != this.value)
                {
                    this.value = v;
                    Invalidate();
                }
            }
        }

        public RoundProgress()
        {
            SetStyle(ControlStyles.UserPaint
                | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw, true);

            BackColor = Theme.Card;
            Height = 10;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);

            Rectangle track = new Rectangle(0, 0, Width, Height);
            int radius = Math.Max(2, Height / 2);

            using (GraphicsPath tp = Draw.Rounded(track, radius))
            using (SolidBrush tb = new SolidBrush(Color.FromArgb(219, 228, 237)))
            {
                g.FillPath(tb, tp);
            }

            if (value <= 0) return;

            int w = (int)Math.Round(Width * value / 100.0);
            if (w < Height) w = Height;
            if (w > Width) w = Width;

            Rectangle fillRect = new Rectangle(0, 0, w, Height);
            using (GraphicsPath fp = Draw.Rounded(fillRect, radius))
            using (LinearGradientBrush fb = new LinearGradientBrush(
                fillRect, Theme.AccentHover, Color.FromArgb(109, 199, 113), 0F))
            {
                g.FillPath(fb, fp);
            }
        }
    }

    /// <summary>小的状态圆点。</summary>
    public class Dot : Control
    {
        private Color dotColor = Theme.MutedLight;

        public Color DotColor
        {
            get { return dotColor; }
            set { dotColor = value; Invalidate(); }
        }

        public Dot()
        {
            SetStyle(ControlStyles.UserPaint
                | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw, true);

            BackColor = Theme.Card;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);

            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (SolidBrush b = new SolidBrush(dotColor)) g.FillEllipse(b, r);
        }
    }

    /// <summary>带圆角边框的输入框，内部是普通 TextBox。</summary>
    public class PathBox : Panel
    {
        private readonly TextBox box;
        private bool focused;

        public PathBox()
        {
            SetStyle(ControlStyles.UserPaint
                | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw, true);

            BackColor = Theme.Card;
            Height = Ui.D(32);

            box = new TextBox();
            box.BorderStyle = BorderStyle.None;
            box.BackColor = Theme.Card;
            box.ForeColor = Theme.Text;
            box.Font = Font;
            box.GotFocus += delegate { focused = true; Invalidate(); };
            box.LostFocus += delegate { focused = false; Invalidate(); };
            Controls.Add(box);

            Click += delegate { box.Focus(); };
            Resize += delegate { LayoutBox(); };
            LayoutBox();
        }

        public TextBox Inner
        {
            get { return box; }
        }

        public override string Text
        {
            get { return box.Text; }
            set { box.Text = value; }
        }

        public event EventHandler ValueLeave
        {
            add { box.Leave += value; }
            remove { box.Leave -= value; }
        }

        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            if (box != null)
            {
                box.Font = Font;
                LayoutBox();
            }
        }

        private void LayoutBox()
        {
            if (box == null) return;
            int h = box.PreferredHeight;
            box.SetBounds(Ui.D(12), Math.Max(2, (Height - h) / 2),
                Math.Max(10, Width - Ui.D(24)), h);
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);

            if (box != null)
            {
                box.BackColor = Enabled ? Color.White : Color.FromArgb(246, 249, 252);
                box.ForeColor = Enabled ? Theme.Text : Theme.Muted;
            }

            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);

            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            Color fill = Enabled ? Color.White : Color.FromArgb(246, 249, 252);
            Color border = !Enabled
                ? Color.FromArgb(232, 237, 243)
                : (focused ? Theme.Accent : Theme.InputBorder);

            using (GraphicsPath path = Draw.Rounded(r, Ui.D(8)))
            {
                using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, path);
                using (Pen p = new Pen(border)) g.DrawPath(p, path);
            }
        }
    }

    /// <summary>深色圆角日志面板，内部带只读 RichTextBox（时间戳可单独着色）。</summary>
    public class LogPanel : Panel
    {
        [System.Runtime.InteropServices.DllImport("uxtheme.dll",
            CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hWnd, string subAppName, string subIdList);

        private readonly RichTextBox box;

        public RichTextBox Box
        {
            get { return box; }
        }

        public LogPanel()
        {
            SetStyle(ControlStyles.UserPaint
                | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw, true);

            BackColor = Theme.Card;

            box = new RichTextBox();
            box.Multiline = true;
            box.ReadOnly = true;
            box.BorderStyle = BorderStyle.None;
            box.BackColor = Theme.LogBg;
            box.ForeColor = Theme.LogText;
            box.Font = Ui.Font("Consolas", 9F);
            box.ScrollBars = RichTextBoxScrollBars.Vertical;
            box.WordWrap = true;
            box.DetectUrls = false;
            box.HideSelection = false;
            Controls.Add(box);

            Click += delegate { box.Focus(); };
            Resize += delegate { LayoutBox(); };
            LayoutBox();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                IntPtr h = box.Handle;
                // 让滚动条尽量跟随深色主题（不支持时静默忽略）
                SetWindowTheme(h, "DarkMode_Explorer", null);
            }
            catch { }
        }

        private void LayoutBox()
        {
            if (box == null) return;
            box.SetBounds(Ui.D(12), Ui.D(12),
                Math.Max(10, Width - Ui.D(24)), Math.Max(10, Height - Ui.D(24)));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);

            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath path = Draw.Rounded(r, Ui.D(10)))
            {
                using (SolidBrush b = new SolidBrush(Theme.LogBg)) g.FillPath(b, path);
                using (Pen p = new Pen(Color.FromArgb(18, 23, 29))) g.DrawPath(p, path);
            }
        }
    }

    /// <summary>深色渐变标题区：图标 + 标题 + 副标题 + 底部绿色细线。</summary>
    public class HeaderPanel : Panel
    {
        private readonly Font titleFont;
        private readonly Font subtitleFont;
        private Image appIcon;
        private string title = "";
        private string subtitle = "";

        public string Title
        {
            get { return title; }
            set { title = value; Invalidate(); }
        }

        public string Subtitle
        {
            get { return subtitle; }
            set { subtitle = value; Invalidate(); }
        }

        public Image AppIcon
        {
            get { return appIcon; }
            set { appIcon = value; Invalidate(); }
        }

        public HeaderPanel()
        {
            SetStyle(ControlStyles.UserPaint
                | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw, true);

            BackColor = Color.FromArgb(38, 47, 59);
            titleFont = Ui.Font("Microsoft YaHei UI", 14.5F, FontStyle.Bold);
            subtitleFont = Ui.Font("Microsoft YaHei UI", 8.5F);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            using (LinearGradientBrush bg = new LinearGradientBrush(
                ClientRectangle, Color.FromArgb(47, 59, 74), Color.FromArgb(29, 36, 45), 90F))
            {
                g.FillRectangle(bg, ClientRectangle);
            }

            float s = Height / 84F;
            if (s <= 0) s = 1F;

            int accentH = Math.Max(2, (int)Math.Round(3 * s));
            using (SolidBrush accent = new SolidBrush(Theme.Accent))
            {
                g.FillRectangle(accent, 0, Height - accentH, Width, accentH);
            }

            int badgeSize = (int)Math.Round(48 * s);
            int bx = (int)Math.Round(20 * s);
            int by = (int)Math.Round(16 * s);

            using (GraphicsPath badgePath = Draw.Rounded(
                new Rectangle(bx, by, badgeSize, badgeSize), Math.Max(4, (int)Math.Round(13 * s))))
            using (SolidBrush badgeBrush = new SolidBrush(Color.White))
            {
                g.FillPath(badgeBrush, badgePath);
            }

            if (appIcon != null)
            {
                int iconSize = (int)Math.Round(40 * s);
                int ix = bx + (badgeSize - iconSize) / 2;
                int iy = by + (badgeSize - iconSize) / 2;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(appIcon, new Rectangle(ix, iy, iconSize, iconSize));
            }

            int tx = (int)Math.Round(84 * s);
            TextRenderer.DrawText(g, title, titleFont,
                new Point(tx, (int)Math.Round(17 * s)), Color.White,
                TextFormatFlags.NoPrefix);

            TextRenderer.DrawText(g, subtitle, subtitleFont,
                new Point(tx, (int)Math.Round(46 * s)), Color.FromArgb(170, 182, 197),
                TextFormatFlags.NoPrefix);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                titleFont.Dispose();
                subtitleFont.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
