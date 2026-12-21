// Build the mark at every Windows shell icon size.
using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Collections.Generic;

public class IconBuilder {
    // All geometry is in a 100 x 100 design space.
    static void DrawTile(Graphics g) {
        using (var tile = new GraphicsPath())
        using (var blue = new LinearGradientBrush(new Point(35, 8), new Point(64, 92),
            Color.FromArgb(77, 137, 255), Color.FromArgb(29, 62, 219)))
        using (var edge = new Pen(Color.FromArgb(45, 0, 27, 135), 1))
        using (var shine = new LinearGradientBrush(new Point(0, 0), new Point(0, 100),
            Color.FromArgb(85, Color.White), Color.FromArgb(0, Color.White)))
        using (var light = new Pen(shine, .6f)) {
            tile.AddBezier(60, 3, 87, 3, 97, 13, 97, 40);
            tile.AddBezier(97, 60, 97, 87, 87, 97, 60, 97);
            tile.AddBezier(40, 97, 13, 97, 3, 87, 3, 60);
            tile.AddBezier(3, 40, 3, 13, 13, 3, 40, 3);
            tile.CloseFigure();
            blue.WrapMode = WrapMode.TileFlipXY;
            g.FillPath(blue, tile);
            g.DrawPath(edge, tile);
            var state = g.Save();
            g.TranslateTransform(0, .6f);
            g.DrawPath(light, tile);
            g.Restore(state);
        }
    }

    static void DrawClock(Graphics g, int size) {
        bool small = size <= 24;
        float r = small ? 34 : 33;
        float slot = small ? 37 : 37.5f;
        Color blue = Color.FromArgb(39, 89, 222);
        g.TranslateTransform(50, 50);
        using (var shadow = new SolidBrush(Color.FromArgb(5, 2, 30, 105))) {
            for (int i = 12; i > 0; --i) {
                float s = r + i * .42f;
                g.FillEllipse(shadow, -s, 2.8f - s, 2*s, 2*s);
            }
        }

        // The reserved time slot lifts out of the dial between twelve and two.
        using (var face = new LinearGradientBrush(new Point(-15, -42), new Point(14, 42),
            Color.White, Color.FromArgb(227, 239, 255)))
        using (var sky = new LinearGradientBrush(new Point(8, -35), new Point(-2, 0),
            Color.FromArgb(161, 244, 255), Color.FromArgb(66, 174, 255))) {
            sky.WrapMode = WrapMode.TileFlipXY;
            g.FillPie(face, -r, -r, 2*r, 2*r, -30, 300);
            g.FillPie(sky, -slot, -slot, 2*slot, 2*slot, -86, 52);
        }

        // Keep only the strongest marks at taskbar sizes.
        if (size >= 40) {
            var state = g.Save();
            using (var tick = new Pen(Color.FromArgb(110, blue))) {
                tick.StartCap = tick.EndCap = LineCap.Round;
                for (int i = 0; i < 9; i++) {
                    bool major = i % 3 == 0;
                    if (major || size >= 64) {
                        tick.Width = major ? 2.4f : 1.3f;
                        g.DrawLine(tick, r - (major ? 7 : 5.3f), 0, r - 5, 0);
                    }
                    g.RotateTransform(30);
                }
            }
            g.Restore(state);
        }
        using (var hand = new Pen(blue, small ? 7.5f : 5.3f)) {
            hand.StartCap = hand.EndCap = LineCap.Round;
            hand.LineJoin = LineJoin.Round;
            g.DrawLines(hand, new[] { new PointF(-13.1f, -9.2f), PointF.Empty, new PointF(18.2f, -10.5f) });
        }
        if (size > 16) {
            using (var hub = new SolidBrush(Color.FromArgb(250, 103, 81)))
                g.FillEllipse(hub, -4, -4, 8, 8);
        }
    }

    static byte[] Render(int size) {
        // Supersample the small frames, where a hand can be just one pixel wide.
        using (var art = new Bitmap(4 * size, 4 * size, PixelFormat.Format32bppPArgb))
        using (var g = Graphics.FromImage(art))
        using (var icon = new Bitmap(size, size, PixelFormat.Format32bppArgb))
        using (var output = Graphics.FromImage(icon))
        using (var stream = new MemoryStream()) {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.ScaleTransform(art.Width / 100f, art.Height / 100f);
            DrawTile(g);
            DrawClock(g, size);
            output.InterpolationMode = InterpolationMode.HighQualityBicubic;
            output.PixelOffsetMode = PixelOffsetMode.Half;
            output.DrawImage(art, new Rectangle(0, 0, size, size));
            icon.Save(stream, ImageFormat.Png);
            return stream.ToArray();
        }
    }

    static void Main(string[] args) {
        int[] sizes = {16,20,24,32,40,48,64,128,256};
        List<byte[]> images = new List<byte[]>();
        foreach (int size in sizes) images.Add(Render(size));
        using (BinaryWriter bw = new BinaryWriter(File.Create(args[0]))) {
            bw.Write((ushort)0);bw.Write((ushort)1);bw.Write((ushort)sizes.Length);
            int offset=6+16*sizes.Length;
            for(int i=0;i<sizes.Length;i++){
                bw.Write((byte)sizes[i]);bw.Write((byte)sizes[i]);bw.Write((ushort)0);
                bw.Write((ushort)1);bw.Write((ushort)32);bw.Write(images[i].Length);bw.Write(offset);
                offset+=images[i].Length;
            }
            foreach(byte[] bytes in images) bw.Write(bytes);
        }
    }
}
