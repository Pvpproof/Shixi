// Shixi.png is the transparent 512 px export of Shixi.svg. Pack the same
// master at each Windows shell scale so the tray does not scale a 16px frame up.
using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Collections.Generic;

public class IconBuilder {
    static byte[] Render(Image art, int size) {
        using (var icon = new Bitmap(size, size, PixelFormat.Format32bppArgb))
        using (var g = Graphics.FromImage(icon))
        using (var stream = new MemoryStream())
        using (var attr = new ImageAttributes()) {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.CompositingQuality = CompositingQuality.HighQuality;
            attr.SetWrapMode(WrapMode.TileFlipXY);
            g.DrawImage(art, new Rectangle(0, 0, size, size), 0, 0, art.Width, art.Height, GraphicsUnit.Pixel, attr);
            icon.Save(stream, ImageFormat.Png);
            return stream.ToArray();
        }
    }

    static void Main(string[] args) {
        if (args.Length != 2) throw new ArgumentException("Usage: Icon master.png output.ico");
        int[] sizes = {16,20,24,32,40,48,64,128,256};
        var images = new List<byte[]>();
        using (var art = Image.FromFile(args[0])) {
            if (art.Width != 512 || art.Height != 512) throw new InvalidDataException("Expected 512px artwork.");
            foreach (int size in sizes) images.Add(Render(art, size));
        }
        using (BinaryWriter bw = new BinaryWriter(File.Create(args[1]))) {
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
