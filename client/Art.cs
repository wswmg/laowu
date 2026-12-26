using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LaoWu
{
    internal static partial class Art
    {
        // Built on the worker thread, published only after all images are frozen.
        // The original sheets stay available as the base of every independent pack.
        internal sealed class Bundle
        {
            internal readonly string[] Titles, Moves, Captions;
            internal readonly int[][] Sequences;
            internal readonly double[] Durations;
            internal readonly BitmapSource[,] Frames;
            internal readonly ImageSource[] Icons;
            internal double ChatMin=4.6, ChatMax=12, ChatBase=3.9, ChatPerChar=.12;
            internal double WanderMin=4, WanderMax=10;

            internal Bundle(string[] titles, string[] moves, string[] captions)
            {
                Titles=titles; Moves=moves; Captions=captions;
                Frames=new BitmapSource[titles.Length,11];
                Icons=new ImageSource[titles.Length];
                Sequences=new int[moves.Length][];
                Durations=new double[moves.Length];
                new double[]{3.1,2.7,2.25,3.0,2.55,2.65}.CopyTo(Durations,0);
            }
        }

        internal static Bundle Embedded {get; private set;}
        internal static volatile Bundle Current;
        public static string[] Titles {get {return Current.Titles;}}
        public static string[] Moves {get {return Current.Moves;}}
        public static BitmapSource[,] Frames {get {return Current.Frames;}}
        public static ImageSource[] Icons {get {return Current.Icons;}}
        internal static int SafeSkin(int id) {return id>=0 && id<Titles.Length ? id : 2;}
        internal static int MovePose(int id)
        {
            if(id<0||id>=Moves.Length)return 0;
            return id<6 ? id+2 : Current.Sequences[id][0];
        }

        // Poses 0..10 are the stable resource-pack IDs. The expression sheets
        // provide additional in-between poses for the six original characters.
        static readonly BitmapSource[,] expressions=new BitmapSource[6,16];
        static readonly int[] compatible={2,6,3,4,0,6,6,9,7,4,4,5,5,5,4,7};
        public static BitmapSource Image(int skin,int pose)
        {
            skin=SafeSkin(skin);
            if(pose<0 || pose>64)pose=0;
            if(pose<11)return Frames[skin,pose];
            if(pose>=27 || skin>=6){
                var additional=motions[skin,pose];
                return additional??Frames[skin,pose<27?compatible[pose-11]:0];
            }
            int index=pose-11, slot=compatible[index];
            if(skin>=6 || !Object.ReferenceEquals(Frames[skin,slot],Embedded.Frames[skin,slot]))
                return Frames[skin,slot];
            return expressions[skin,index]??Frames[skin,slot];
        }
        static void Expressions(Bundle pack)
        {
            int[] small={0,1,3,7,8,10,13,14};
            // Hand-measured transparent gutters between the poses.
            int[][] rows={ new[]{0,309,626,934,1254},new[]{0,325,632,929,1254},
                new[]{0,318,626,934,1254},new[]{0,319,625,943,1254} };
            for(int i=0;i<4;i++)
            using(var input=Assembly.GetExecutingAssembly().GetManifestResourceStream("sprite"+(i+4)))
            {
                var src=new FormatConvertedBitmap(BitmapFrame.Create(input,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad),PixelFormats.Pbgra32,null,0);
                src.Freeze();
                int w=src.PixelWidth,h=src.PixelHeight;
                byte[] data=new byte[w*h*4];src.CopyPixels(data,w*4,0);
                for(int k=0;k<16;k++){
                    int row=k/4,col=k%4;
                    int skin=i==0?k/8:i==3?4+k/8:i+1;
                    int key=(i==0||i==3)?small[k%8]:k;
                    int[] cuts=new[]{0,320,633,954,1254};
                    if(i==0)cuts=new[]{0,310,644,944,1254};
                    if(i==1)cuts=new[]{0,327,628,954,1254};
                    if(i==1 && row==3)cuts=new[]{0,327,639,919,1254};
                    if(i==2)cuts=new[]{0,329,627,944,1254};
                    if(i==3 && row==1)cuts=new[]{0,316,642,962,1254};
                    int x0=cuts[col]*w/1254,x1=cuts[col+1]*w/1254;
                    int y0=rows[i][row]*h/1254,y1=rows[i][row+1]*h/1254;
                    if(i==3&&col==3&&row==0)y1=317*h/1254;
                    if(i==3&&col==3&&row==1)y0=317*h/1254;
                    if(i==0 && key==13)y1=(row==1?555:1182)*h/1254;
                    int l=w,r=-1,t=h,b=-1;
                    for(int y=y0;y<y1;y++)for(int x=x0;x<x1;x++){
                        if(data[(y*w+x)*4+3]<95)continue;
                        l=Math.Min(l,x);t=Math.Min(t,y);r=Math.Max(r,x);b=Math.Max(b,y);
                    }
                    if(r-l<60 || b-t<60)throw new InvalidDataException("动作帧缺失");
                    var frame=new CroppedBitmap(src,new Int32Rect(l,t,r-l+1,b-t+1));
                    frame.Freeze();expressions[skin,key]=frame;
                }
            }
            for(int s=0;s<6;s++){
                if(s!=2&&s!=3){
                    expressions[s,2]=pack.Frames[s,3]; expressions[s,4]=pack.Frames[s,0];
                    expressions[s,5]=expressions[s,1]; expressions[s,6]=pack.Frames[s,6];
                    expressions[s,9]=pack.Frames[s,4]; expressions[s,11]=expressions[s,13];
                    expressions[s,12]=pack.Frames[s,5]; expressions[s,15]=pack.Frames[s,7];
                }
                pack.Frames[s,2]=expressions[s,0];
                pack.Frames[s,3]=expressions[s,2];
                pack.Frames[s,5]=expressions[s,12];
                pack.Frames[s,7]=expressions[s,15];
            }
        }
        public static void Load()
        {
            var pack=new Bundle(
                new[]{"长条大橘", "斜眼狸花", "圆头老吴", "刘海基米", "西装吴总", "拳王橘", "丑橘", "耄耋", "阉会猫", "玉米哥", "新鲜哥", "学院派黑猫"},
                new[]{"老吴对峙", "内个内个内个", "哈气强化普攻", "棘背龙形态", "嚼口香糖回血", "老吴撼地掌"},
                new[]{"老吴——","内个内个内个","哈！","棘背龙形态","回血 +1","撼地掌！"});
            for(int i=0;i<4;i++)
            using (Stream input=Assembly.GetExecutingAssembly().GetManifestResourceStream("sprite"+i))
            {
                var sheet=new FormatConvertedBitmap(BitmapFrame.Create(input, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad),PixelFormats.Pbgra32,null,0);
                sheet.Freeze();
                int w=sheet.PixelWidth,h=sheet.PixelHeight;
                byte[] pixels=new byte[w*h*4];
                sheet.CopyPixels(pixels,w*4,0);
                // Atlas rows are two poses high per skin. Ignore transparent margins
                // for foot alignment while keeping the original image intact.
                for(int k=0;k<(i==3?18:16);k++)
                {
                    int x=k%4,y=k/4,s=i*2+k/8,p=k%8;
                    int x0=w*x/4,x1=w*(x+1)/4,y0=h*y/4,y1=h*(y+1)/4;
                    if(i==2){if(x==1)x1=637;if(x==2)x0=637;}
                    if(i==3){
                        // The idle atlas has asymmetric cells to accommodate tails.
                        s=k/3;p=k%3+8;
                        int[] lines={0,295,582,886,1170,1468,1774};
                        int[] edges={0,new int[]{327,328,339,340,323,325}[s],582,887};
                        x0=edges[k%3];x1=edges[k%3+1];y0=lines[s];y1=lines[s+1];
                    }
                    int l=w,r=0,t=h,b=0;
                    for(int cy=y0;cy<y1;cy++)
                    for(int cx=x0;cx<x1;cx++)
                    {
                        if(pixels[(cy*w+cx)*4+3]<80) continue;
                        l=Math.Min(l,cx);r=Math.Max(r,cx);t=Math.Min(t,cy);b=Math.Max(b,cy);
                    }
                    if(l>=r || t>=b) throw new InvalidDataException("精灵表读取错误");
                    BitmapSource frame=new CroppedBitmap(sheet,new Int32Rect(l,t,r-l+1,b-t+1));
                    frame.Freeze();
                    pack.Frames[s,p]=frame;
                    if(p==0) pack.Icons[s]=frame;
                }
            }
            Expressions(pack);
            LoadMotion(pack);
            Embedded=pack;
            Current=pack;
        }
    }
}
