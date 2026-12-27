using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace So8uj.MouseShare
{
    internal static class Theme
    {
        // Built around the so8uj logo colours.
        public static readonly Color Back = Color.FromArgb(242, 245, 239);
        public static readonly Color Card = Color.White;
        public static readonly Color Border = Color.FromArgb(222, 229, 217);
        public static readonly Color Text = Brand.Ink;
        public static readonly Color Muted = Color.FromArgb(94, 110, 100);
        public static readonly Color Accent = Color.FromArgb(85, 130, 44);      // leaf, dark enough for white text
        public static readonly Color AccentSoft = Color.FromArgb(238, 245, 231);
        public static readonly Color Green = Color.FromArgb(76, 118, 40);
        public static readonly Color Amber = Color.FromArgb(180, 100, 6);
        public static readonly Color Red = Color.FromArgb(196, 45, 40);

        public static GraphicsPath Round(RectangleF r, float radius)
        {
            float d = radius * 2;
            GraphicsPath p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void Fill(Graphics g, RectangleF r, float radius, Color fill, Color border)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath p = Round(r, radius))
            using (Brush b = new SolidBrush(fill))
            using (Pen pen = new Pen(border))
            {
                g.FillPath(b, p);
                g.DrawPath(pen, p);
            }
        }
    }

    /// <summary>Dark bar with the logo and the share icon.</summary>
    internal sealed class Header : Panel
    {
        private readonly Image logo;

        public Header()
        {
            DoubleBuffered = true;
            BackColor = Brand.Ink;
            using (System.IO.Stream s = System.Reflection.Assembly.GetExecutingAssembly()
                       .GetManifestResourceStream("logo-white.png"))
            using (Image i = Image.FromStream(s))
                logo = new Bitmap(i);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            float k = DeviceDpi / 96f;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            float wide = logo.Width * 40f / logo.Height;
            g.DrawImage(logo, 20 * k, 22 * k, wide * k, 40 * k);

            float x = 20 + wide + 14;
            using (Pen divider = new Pen(Brand.Leaf, 2 * k))
                g.DrawLine(divider, x * k, 24 * k, x * k, 60 * k);
            Brand.ShareIcon(g, (x + 14) * k, 22 * k, 40 * k, Brand.Leaf);

            int left = (int)((x + 72) * k);
            using (Font title = new Font("Segoe UI Semibold", 13f))
                TextRenderer.DrawText(g, "Mouse Share", title, new Point(left, (int)(18 * k)), Color.White);
            TextRenderer.DrawText(g, "1 keyboard, 1 mouse, " + Net.MaxPcs + " PCs", Font,
                new Point(left + (int)(2 * k), (int)(45 * k)), Color.FromArgb(178, 196, 185));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) logo.Dispose();
            base.Dispose(disposing);
        }
    }

    /// <summary>Rounded text field; the border lights up while typing.</summary>
    internal sealed class Input : Panel
    {
        public readonly TextBox Box = new TextBox();

        public Input()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            Cursor = Cursors.IBeam;
            Box.BorderStyle = BorderStyle.None;
            Box.Font = new Font("Consolas", 11.5f);
            Box.ForeColor = Theme.Text;
            Box.GotFocus += delegate { Invalidate(); };
            Box.LostFocus += delegate { Invalidate(); };
            Box.ReadOnlyChanged += delegate { Invalidate(); };
            Controls.Add(Box);
            Click += delegate { Box.Focus(); };
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int pad = (int)(12 * DeviceDpi / 96f);
            Box.SetBounds(pad, (Height - Box.PreferredHeight) / 2, Width - 2 * pad, Box.PreferredHeight);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            float k = DeviceDpi / 96f;
            Color fill = Box.ReadOnly ? Theme.Back : Color.White;
            Box.BackColor = fill;
            e.Graphics.Clear(Parent.BackColor);
            Theme.Fill(e.Graphics, new RectangleF(0, 0, Width - 1, Height - 1), 8 * k, fill,
                Box.Focused ? Brand.Leaf : Theme.Border);
            if (!Box.Focused) return;
            using (Pen ring = new Pen(Brand.Leaf, 2 * k))
            using (System.Drawing.Drawing2D.GraphicsPath p = Theme.Round(new RectangleF(1, 1, Width - 3, Height - 3), 8 * k))
                e.Graphics.DrawPath(ring, p);
        }
    }

    /// <summary>White rounded panel.</summary>
    internal sealed class Card : Panel
    {
        public Card()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = Theme.Card;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Theme.Back);
            Theme.Fill(e.Graphics, new RectangleF(0, 0, Width - 1, Height - 1), 12 * DeviceDpi / 96f, Theme.Card, Theme.Border);
        }
    }

    internal enum ButtonKind { Primary, Selected, Danger, Secondary }

    internal sealed class FlatButton : Button
    {
        private ButtonKind kind = ButtonKind.Secondary;
        private bool hover;

        public FlatButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Cursor = Cursors.Hand;
        }

        public ButtonKind Kind
        {
            get { return kind; }
            set { kind = value; Invalidate(); }
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Color fill = kind == ButtonKind.Primary ? Theme.Accent : kind == ButtonKind.Selected ? Brand.Ink
                : kind == ButtonKind.Danger ? Theme.Red : Theme.Card;
            Color text = kind == ButtonKind.Secondary ? Theme.Text : Color.White;
            Color border = kind == ButtonKind.Secondary ? Theme.Border : fill;
            if (hover && Enabled) fill = kind == ButtonKind.Secondary ? Theme.Back : ControlPaint.Light(fill, 0.25f);
            if (!Enabled)
            {
                // The chosen tab keeps its dark fill and white text; the rest turn grey.
                if (kind == ButtonKind.Selected) text = Color.White;
                else
                {
                    fill = border = Theme.Border;
                    text = Theme.Muted;
                }
            }

            e.Graphics.Clear(Parent == null ? Theme.Card : Parent.BackColor);
            Theme.Fill(e.Graphics, new RectangleF(0, 0, Width - 1, Height - 1), 8 * DeviceDpi / 96f, fill, border);
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            if (Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(ClientRectangle, -4, -4));
        }
    }

    /// <summary>Coloured dot with a short status text, right aligned.</summary>
    internal sealed class StatusPill : Control
    {
        private Color color = Theme.Muted;

        public StatusPill()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);
        }

        public void Set(string text, Color c)
        {
            color = c;
            Text = text;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            float k = DeviceDpi / 96f;
            e.Graphics.Clear(Parent.BackColor);
            Size size = TextRenderer.MeasureText(Text, Font);
            float w = Math.Min(Width - 1, size.Width + 36 * k);
            RectangleF r = new RectangleF(Width - 1 - w, 0, w, Height - 1);
            Theme.Fill(e.Graphics, r, r.Height / 2, Color.White, Color.White);
            using (Brush b = new SolidBrush(color))
                e.Graphics.FillEllipse(b, r.X + 12 * k, r.Height / 2 - 4 * k, 8 * k, 8 * k);
            TextRenderer.DrawText(e.Graphics, Text, Font,
                new Rectangle((int)(r.X + 24 * k), 0, (int)(r.Width - 28 * k), Height), color,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        }
    }

    internal sealed class ScreenItem
    {
        public string Key, Title, State;
        public bool Self, Online, Active;
    }

    /// <summary>The PCs drawn as monitors in a row; drag one to change the arrangement.</summary>
    internal sealed class ArrangeView : Control
    {
        private const int SlotWidth = 148, Gap = 12, ScreenHeight = 92;

        private List<ScreenItem> items = new List<ScreenItem>(), waiting;
        private readonly Dictionary<string, float> drawnAt = new Dictionary<string, float>();
        private readonly Timer animation = new Timer();
        private ScreenItem dragged;
        private int grabOffset, dragX, dropIndex;

        /// <summary>A PC was dropped at a new position (counted from the left).</summary>
        public event Action<string, int> Moved;
        public event Action<string> Removed;

        public ArrangeView()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);
            animation.Interval = 15;
            animation.Tick += delegate { Animate(); };
        }

        private float K { get { return DeviceDpi / 96f; } }

        public void SetItems(List<ScreenItem> list)
        {
            if (dragged != null) { waiting = list; return; }   // do not change under the user's hand
            items = list;
            Invalidate();
            animation.Start();
        }

        private float SlotX(int index, int count)
        {
            float total = count * SlotWidth * K + (count - 1) * Gap * K;
            return (Width - total) / 2 + index * (SlotWidth + Gap) * K;
        }

        /// <summary>Where each item belongs, leaving a hole where the dragged one would land.</summary>
        private float Target(ScreenItem item)
        {
            int i = items.IndexOf(item);
            if (dragged != null && item != dragged)
            {
                if (i > items.IndexOf(dragged)) i--;
                if (i >= dropIndex) i++;
            }
            return SlotX(i, items.Count);
        }

        private void Animate()
        {
            bool moving = false;
            foreach (ScreenItem item in items)
            {
                float target = Target(item), x;
                if (!drawnAt.TryGetValue(item.Key, out x)) x = target;
                x += (target - x) * 0.35f;
                if (Math.Abs(target - x) < 0.5f) x = target; else moving = true;
                drawnAt[item.Key] = x;
            }
            Invalidate();
            if (!moving) animation.Stop();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Theme.Card);
            if (items.Count == 0)
            {
                TextRenderer.DrawText(g, Text, Font, ClientRectangle, Theme.Muted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
                return;
            }
            foreach (ScreenItem item in items)
            {
                if (item == dragged) continue;
                float x;
                if (!drawnAt.TryGetValue(item.Key, out x)) x = Target(item);
                DrawMonitor(g, item, x, 4 * K, false);
            }
            if (dragged != null) DrawMonitor(g, dragged, dragX, 0, true);
        }

        private void DrawMonitor(Graphics g, ScreenItem item, float x, float y, bool lifted)
        {
            float k = K;
            Color border = item.Active || lifted ? Theme.Accent : item.Online ? Brand.Leaf : Theme.Border;
            Color fill = item.Active ? Brand.Ink : item.Online ? Theme.AccentSoft : Theme.Back;
            Color text = item.Active ? Color.White : item.Online ? Theme.Text : Theme.Muted;

            RectangleF screen = new RectangleF(x, y, SlotWidth * k - 1, ScreenHeight * k);
            if (lifted)
                Theme.Fill(g, new RectangleF(screen.X + 3 * k, screen.Y + 6 * k, screen.Width, screen.Height),
                    10 * k, Color.FromArgb(30, 0, 0, 0), Color.Transparent);
            Theme.Fill(g, screen, 10 * k, fill, border);
            using (Brush stand = new SolidBrush(border))
            {
                g.FillRectangle(stand, x + screen.Width / 2 - 8 * k, screen.Bottom, 16 * k, 8 * k);
                g.FillRectangle(stand, x + screen.Width / 2 - 24 * k, screen.Bottom + 8 * k, 48 * k, 4 * k);
            }

            using (Font bold = new Font("Segoe UI Semibold", Font.Size))
                TextRenderer.DrawText(g, item.Title, bold,
                    new Rectangle((int)(x + 6 * k), (int)(y + 24 * k), (int)(screen.Width - 12 * k), (int)(22 * k)), text,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(g, item.State, Font,
                new Rectangle((int)x, (int)(y + 50 * k), (int)screen.Width, (int)(22 * k)),
                item.Active ? Color.White : item.Online ? Theme.Green : Theme.Muted, TextFormatFlags.HorizontalCenter);

            if (Removable(item))
                TextRenderer.DrawText(g, "\u2715", Font, CloseBox(x, y), Theme.Muted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        private static bool Removable(ScreenItem item) { return !item.Self && !item.Online; }

        private Rectangle CloseBox(float x, float y)
        {
            return new Rectangle((int)(x + (SlotWidth - 26) * K), (int)(y + 4 * K), (int)(22 * K), (int)(22 * K));
        }

        private ScreenItem At(Point p)
        {
            for (int i = 0; i < items.Count; i++)
                if (new RectangleF(SlotX(i, items.Count), 0, SlotWidth * K, Height).Contains(p)) return items[i];
            return null;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            ScreenItem item = At(e.Location);
            if (e.Button != MouseButtons.Left || item == null) return;
            float x = SlotX(items.IndexOf(item), items.Count);
            if (Removable(item) && CloseBox(x, 4 * K).Contains(e.Location))
            {
                if (Removed != null) Removed(item.Key);
                return;
            }
            if (items.Count < 2) return;
            dragged = item;
            grabOffset = e.X - (int)x;
            dragX = (int)x;
            dropIndex = items.IndexOf(item);
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragged == null)
            {
                Cursor = At(e.Location) != null && items.Count > 1 ? Cursors.SizeWE : Cursors.Default;
                return;
            }
            dragX = Math.Max(0, Math.Min(Width - (int)(SlotWidth * K), e.X - grabOffset));
            float step = (SlotWidth + Gap) * K;
            dropIndex = Math.Max(0, Math.Min(items.Count - 1, (int)Math.Round((dragX - SlotX(0, items.Count)) / step)));
            Invalidate();
            animation.Start();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            Drop(true);
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture) Drop(false);
        }

        private void Drop(bool keep)
        {
            if (dragged == null) return;
            ScreenItem item = dragged;
            dragged = null;
            int from = items.IndexOf(item);
            bool changed = keep && dropIndex != from;
            drawnAt[item.Key] = dragX;
            if (changed)
            {
                items.RemoveAt(from);
                items.Insert(dropIndex, item);
            }
            waiting = null;
            animation.Start();
            Invalidate();
            if (changed && Moved != null) Moved(item.Key, dropIndex);
            else if (waiting != null) SetItems(waiting);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) animation.Dispose();
            base.Dispose(disposing);
        }
    }
}
