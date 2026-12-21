// Build the mark at every Windows shell icon size.
using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Collections.Generic;
public class IconBuilder {
    static void Main(string[] args) {
        int[] sizes = {16,20,24,32,40,48,64,128,256};
        List<byte[]> images = new List<byte[]>();
        foreach (int w in sizes) {
            using (Bitmap bmp=new Bitmap(w,w,PixelFormat.Format32bppArgb))
            using (Graphics g=Graphics.FromImage(bmp))
            using (GraphicsPath tile = new GraphicsPath())
            using (MemoryStream s = new MemoryStream()) {
                g.SmoothingMode=SmoothingMode.AntiAlias;
                g.ScaleTransform(w/100f,w/100f);
                tile.AddArc(2,2,42,42,180,90);
                tile.AddArc(56,2,42,42,270,90);
                tile.AddArc(56,56,42,42,0,90);
                tile.AddArc(2,56,42,42,90,90);
                tile.CloseFigure();
                using (var b=new LinearGradientBrush(new Point(0,0),new Point(100,90),Color.FromArgb(56,99,250),Color.FromArgb(27,61,218)))
                    g.FillPath(b,tile);
                g.FillPolygon(Brushes.White,new[]{new Point(14,69),new Point(35,20),new Point(49,20),new Point(28,69)});
                g.FillPolygon(Brushes.White,new[]{new Point(30,80),new Point(56,20),new Point(70,20),new Point(44,80)});
                g.FillPolygon(Brushes.White,new[]{new Point(51,80),new Point(72,31),new Point(86,31),new Point(65,80)});
                bmp.Save(s,ImageFormat.Png);
                images.Add(s.ToArray());
            }
        }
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
