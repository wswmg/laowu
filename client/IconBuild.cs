using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.IO;
namespace LaoWu {
class IconBuild{
 [STAThread] public static void Main(){
    Art.Load();
    var stream=new MemoryStream();var size=new int[]{16,32,48,64,128,256};
    using(var writer=new BinaryWriter(File.Create("LaoWu.ico"))){
        writer.Write((ushort)0);writer.Write((ushort)1);writer.Write((ushort)size.Length);
        foreach(int n in size){
            var bitmap=new RenderTargetBitmap(n,n,96,96,PixelFormats.Pbgra32);
            var graphic=new DrawingVisual();
            using(var dc=graphic.RenderOpen()){
                dc.PushClip(new RectangleGeometry(new Rect(0,0,n,n),n*.23,n*.23));
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(255,207,85)),null,new Rect(0,0,n,n));
                dc.DrawImage(Art.Frames[2,4],new Rect(-.13*n,.05*n,1.52*n,1.52*n));
            }
            bitmap.Render(graphic);
            var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bitmap));
            int start=(int)stream.Position;enc.Save(stream);
            writer.Write((byte)n);writer.Write((byte)n);writer.Write((ushort)0);
            writer.Write((ushort)1);writer.Write((ushort)32);
            writer.Write((int)stream.Position-start);writer.Write(6+16*size.Length+start);
        }
        writer.Write(stream.ToArray());
    }
 }
}
}
