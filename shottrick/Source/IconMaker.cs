using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.IO;

class IconMaker {
 static SolidColorBrush ColorOf(string s){return new SolidColorBrush((Color)ColorConverter.ConvertFromString(s));}
 [STAThread] static void Main(){
  int[] sizes={16,24,32,48,64,128,256};
  using(var output=new BinaryWriter(File.Create("ShotTrick.ico"))){
   output.Write((ushort)0);output.Write((ushort)1);output.Write((ushort)sizes.Length);
   int offset=6+16*sizes.Length;
   foreach(int n in sizes) {
    var v=new DrawingVisual();
    using(var dc=v.RenderOpen()){
     dc.PushTransform(new ScaleTransform(n/64.0,n/64.0));
     dc.DrawRoundedRectangle(ColorOf("#1C1B26"),null,new Rect(0,0,64,64),14,14);
     var gold=ColorOf("#FFD894");var pen=new Pen(gold,n<=24?3.9:3.2){LineJoin=PenLineJoin.Round,StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};
     dc.DrawGeometry(null,pen,Geometry.Parse("M9 16 H53 L31 40 Z M31 40 V54 M20 54 H42 M39 24 L52 6"));
     dc.DrawGeometry(ColorOf("#FB9C9F"),null,Geometry.Parse("M18 23 Q24 19 31 23 T44 23 L31 37 Z"));
     if(n>=24)dc.DrawEllipse(gold,null,new Point(39,21),3.6,3.6);
     dc.DrawGeometry(gold,null,Geometry.Parse("M17 2 L19 8 25 9.5 19 11 17 17 15 11 9 9.5 15 8 Z M51 31 L53 37 59 39 53 41 51 47 49 41 43 39 49 37 Z"));
     dc.Pop();
    }
    var bmp=new RenderTargetBitmap(n,n,96,96,PixelFormats.Pbgra32);bmp.Render(v);
    var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bmp));
    using(var result=new MemoryStream()){
     enc.Save(result);
     output.Write((byte)(n%256));output.Write((byte)(n%256));output.Write((ushort)0);output.Write((ushort)1);output.Write((ushort)32);
     output.Write((int)result.Length);output.Write(offset);
     long pos=output.BaseStream.Position;output.BaseStream.Position=offset;output.Write(result.ToArray());
     offset+=(int)result.Length;output.BaseStream.Position=pos;
    }
   }
  }
 }
}
