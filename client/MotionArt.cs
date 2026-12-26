using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LaoWu {
    internal static partial class Art {
        // 0..10 stay unchanged on the wire. 11..64 are local animation keys.
        static readonly BitmapSource[,] motions=new BitmapSource[12,65];
        sealed class Island {
            public int l,r,t,b,count,id;
            public int cx { get {return (l+r)/2;} }
            public int cy { get {return (t+b)/2;} }
        }
        static BitmapSource[] Sheet(int atlas,int cols=4) {
            using(var file=Assembly.GetExecutingAssembly().GetManifestResourceStream("sprite"+atlas)) {
                if(file==null)throw new InvalidDataException("缺少图集 "+atlas);
                var src=new FormatConvertedBitmap(BitmapFrame.Create(file,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad),PixelFormats.Pbgra32,null,0);
                src.Freeze();
                int w=src.PixelWidth,h=src.PixelHeight,area=w*h;
                var pix=new byte[area*4];src.CopyPixels(pix,w*4,0);
                // A cat can extend past a nominal gutter, notably a raised paw or tail.
                // Identify the connected silhouettes once, before showing the window.
                var labels=new int[area];var q=new int[area];
                var parts=new List<Island>();int id=0;
                for(int i=0;i<area;i++){
                    if(pix[i*4+3]<132||labels[i]!=0)continue;
                    var s=new Island{l=w,t=h,id=++id};
                    int head=0,end=1;q[0]=i;labels[i]=id;
                    while(head<end){
                        int n=q[head++],x=n%w,y=n/w;
                        if(x<s.l)s.l=x;if(x>s.r)s.r=x;if(y<s.t)s.t=y;if(y>s.b)s.b=y;
                        for(int k=0;k<4;k++){
                            if((k==0&&x==0)||(k==1&&x==w-1))continue;
                            int a=n+(k==0?-1:k==1?1:k==2?-w:w);
                            if(a<0||a>=area||labels[a]!=0||pix[a*4+3]<132)continue;
                            q[end++]=a;labels[a]=id;
                        }
                    }
                    s.count=end;
                    if(end>area/1400)parts.Add(s);
                }
                var selected=parts.OrderByDescending(c=>c.count).Take(4*cols).OrderBy(c=>c.cy).ToList();
                var ret=new BitmapSource[4*cols];
                if(selected.Count!=ret.Length)throw new InvalidDataException("图集 "+atlas+" 的独立形态数为 "+selected.Count);
                var used=new HashSet<int>(selected.Select(c=>c.id));
                for(int row=0;row<4;row++) {
                    int col=0;
                    foreach(var s in selected.Skip(row*cols).Take(cols).OrderBy(c=>c.cx)){
                        int left=Math.Max(0,s.l-1),top=Math.Max(0,s.t-1);
                        int sw=Math.Min(w,s.r+2)-left,sh=Math.Min(h,s.b+2)-top;
                        if(sw<w/(cols*6)||sh<h/27)throw new InvalidDataException("图集 "+atlas+" 的形态不全 "+row+","+col);
                        byte[] frame=new byte[sw*sh*4];
                        for(int y=0;y<sh;y++){
                            int start=(top+y)*w+left;
                            Buffer.BlockCopy(pix,start*4,frame,y*sw*4,sw*4);
                            for(int x=0;x<sw;x++){
                                int k=start+x,owner=labels[k];
                                if(owner==s.id)continue;
                                if(owner==0){
                                    if(pix[k*4+3]<22)Array.Clear(frame,(y*sw+x)*4,4);
                                    else if((x==0||y==0||x==sw-1||y==sh-1)&&
                                        !(x>0&&labels[k-1]==s.id||x<sw-1&&labels[k+1]==s.id||y>0&&labels[k-w]==s.id||y<sh-1&&labels[k+w]==s.id))
                                        Array.Clear(frame,(y*sw+x)*4,4);
                                }else if(used.Contains(owner))Array.Clear(frame,(y*sw+x)*4,4);
                            }
                        }
                        var img=BitmapSource.Create(sw,sh,96,96,PixelFormats.Pbgra32,null,frame,sw*4);
                        img.Freeze();ret[row*cols+col++]=img;
                    }
                }
                return ret;
            }
        }
        static void LoadMotion(Bundle pack) {
            for(int i=0;i<3;i++){
                var classic=Sheet(8+i);var faces=Sheet(11+i);var newRun=Sheet(20+i);
                for(int k=0;k<16;k++){
                    int s=i*2+k/8,key=k%8;
                    motions[s,27+key]=classic[k];motions[s,35+key]=faces[k];
                    motions[6+s,27+key]=newRun[k];
                }
            }
            for(int s=6;s<12;s++){
                var a=Sheet(s==6?24:s+8);
                // Anchor each reaction in this cat's own anatomy and silhouette.
                int[] seq={0,1,0,6,-5,5,9,4,1,10,3,0,6,6,7,8,9,9,10,4,-4,-5,-3,5,-2,-6,4};
                for(int k=0;k<seq.Length;k++){
                    int key=seq[k];var f=key<0?motions[s,27-key]:a[key];
                    if(k<11)pack.Frames[s,k]=f;else motions[s,k]=f;
                }
                int[] face={0,6,7,2,8,9,10,11,12,13,14,15};
                for(int k=0;k<face.Length;k++)motions[s,35+k]=a[face[k]];
                pack.Icons[s]=pack.Frames[s,0];
            }
            var special=Sheet(23);
            for(int i=0;i<16;i++)motions[8,49+i]=special[i];
            pack.Icons[8]=pack.Frames[8,0]=special[0];
            for(int n=0;n<2;n++){
                var lifted=Sheet(25+n,3);
                for(int s=0;s<12;s++)motions[s,47+n]=lifted[s];
            }
        }
    }
}
