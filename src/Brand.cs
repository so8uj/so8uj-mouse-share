using System.Drawing;
using System.Drawing.Drawing2D;

namespace So8uj.MouseShare
{
    /// <summary>The so8uj colours and the keyboard and mouse share icon.</summary>
    internal static class Brand
    {
        public static readonly Color Ink = Color.FromArgb(16, 34, 25);     // #102219
        public static readonly Color Leaf = Color.FromArgb(112, 160, 62);  // #70A03E

        /// <summary>A keyboard and a mouse under wireless waves, in a 100 x 80 design box.</summary>
        public static void ShareIcon(Graphics g, float x, float y, float height, Color color)
        {
            GraphicsState state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(x, y);
            g.ScaleTransform(height / 80f, height / 80f);
            using (Pen pen = new Pen(color, 6f))
            using (Brush brush = new SolidBrush(color))
            {
                pen.StartCap = pen.EndCap = LineCap.Round;

                // wireless waves
                g.FillEllipse(brush, 45, 23, 10, 10);
                g.DrawArc(pen, 36, 14, 28, 28, 225, 90);
                g.DrawArc(pen, 24, 2, 52, 52, 228, 84);

                // keyboard
                using (GraphicsPath board = Theme.Round(new RectangleF(3, 40, 62, 36), 7))
                    g.DrawPath(pen, board);
                for (int i = 0; i < 4; i++)
                {
                    g.FillRectangle(brush, 12 + i * 12, 49, 7, 6);
                }
                g.FillRectangle(brush, 18, 62, 32, 6);

                // mouse
                using (GraphicsPath mouse = Theme.Round(new RectangleF(74, 40, 23, 36), 11.4f))
                    g.DrawPath(pen, mouse);
                g.DrawLine(pen, 85.5f, 48, 85.5f, 55);
            }
            g.Restore(state);
        }
    }
}
