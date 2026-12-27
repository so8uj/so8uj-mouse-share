using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace So8uj.MouseShare
{
    /// <summary>Creates assets\app.ico from the logo. Run it with "build.bat assets".</summary>
    internal static class MakeAssets
    {
        private static void Main()
        {
            using (Image logo = Image.FromFile(@"assets\logo-white.png"))
                WriteIcon(@"assets\app.ico", new[] { 16, 24, 32, 48, 64, 128, 256 }, logo);
        }

        private static Bitmap IconImage(int size, Image logo)
        {
            Bitmap b = new Bitmap(size, size);
            using (Graphics g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                Theme.Fill(g, new RectangleF(0, 0, size - 0.5f, size - 0.5f), size * 0.2f, Brand.Ink, Brand.Ink);
                bool badge = size >= 48;   // too small to read below this
                float mark = size * (badge ? 0.56f : 0.76f);
                float at = badge ? size * 0.09f : (size - mark) / 2;
                // the S mark is the square at the left end of the logo
                g.DrawImage(logo, new RectangleF(at, at, mark, mark),
                    new RectangleF(0, 0, logo.Height * 0.985f, logo.Height), GraphicsUnit.Pixel);
                if (badge)
                {
                    RectangleF r = new RectangleF(size * 0.50f, size * 0.66f, size * 0.47f, size * 0.31f);
                    Theme.Fill(g, r, size * 0.1f, Brand.Leaf, Brand.Ink);
                    Brand.ShareIcon(g, r.X + r.Width * 0.12f, r.Y + r.Height * 0.08f, r.Height * 0.80f, Color.White);
                }
            }
            return b;
        }

        private static void WriteIcon(string path, int[] sizes, Image logo)
        {
            byte[][] images = new byte[sizes.Length][];
            for (int i = 0; i < sizes.Length; i++)
                using (Bitmap b = IconImage(sizes[i], logo))
                    images[i] = sizes[i] == 256 ? Png(b) : Dib(b);

            using (BinaryWriter w = new BinaryWriter(File.Create(path)))
            {
                w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
                int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    w.Write((byte)(sizes[i] % 256)); w.Write((byte)(sizes[i] % 256));
                    w.Write((byte)0); w.Write((byte)0);
                    w.Write((short)1); w.Write((short)32);
                    w.Write(images[i].Length); w.Write(offset);
                    offset += images[i].Length;
                }
                foreach (byte[] image in images) w.Write(image);
            }
        }

        private static byte[] Png(Bitmap b)
        {
            MemoryStream ms = new MemoryStream();
            b.Save(ms, ImageFormat.Png);
            return ms.ToArray();
        }

        private static byte[] Dib(Bitmap b)
        {
            MemoryStream ms = new MemoryStream();
            BinaryWriter w = new BinaryWriter(ms);
            w.Write(40); w.Write(b.Width); w.Write(b.Height * 2);
            w.Write((short)1); w.Write((short)32);
            for (int i = 0; i < 6; i++) w.Write(0);
            for (int y = b.Height - 1; y >= 0; y--)
                for (int x = 0; x < b.Width; x++) w.Write(b.GetPixel(x, y).ToArgb());
            w.Write(new byte[(b.Width + 31) / 32 * 4 * b.Height]);   // empty mask, alpha is used
            return ms.ToArray();
        }
    }
}
