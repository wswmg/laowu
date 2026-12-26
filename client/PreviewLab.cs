using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PathIcon = System.Windows.Shapes.Path;
using System.Windows.Threading;

[assembly:AssemblyTitle("老吴动作室")]
[assembly:AssemblyProduct("老吴动作室")]

namespace LaoWu
{
    // This assembly shares only the simulation's data types. No launcher, profile,
    // update client, multiplayer transport or desktop integration is linked.
    internal sealed class BattleState
    {
        public bool active {get;set;}
        public int hp {get;set;}
        public double x {get;set;}
        public double y {get;set;}
        public int flee {get;set;}
        public int chew {get;set;}
        public string focus {get;set;}
        public int swing {get;set;}
        public BattleState(){hp=100;focus="";}
    }
    internal sealed class Player
    {
        public string id {get;set;}
        public string name {get;set;}
        public int skin {get;set;}
        public bool combat {get;set;}
        public BattleState battle {get;set;}
    }
    internal sealed class Wire
    {
        public string type {get;set;}
        public string id {get;set;}
        public string target {get;set;}
        public string message {get;set;}
        public int action {get;set;}
        public int damage {get;set;}
        public bool hiss {get;set;}
        public bool combat {get;set;}
        public Player[] players {get;set;}
    }

    internal sealed class PreviewLab : Window
    {
        const int W=1040,H=744,SceneW=704,SceneH=366,Fps=30;
        const string MainId="left", OtherId="right";
        static readonly Brush Ink=ColorOf(0x253D3F), Soft=ColorOf(0x677B79), Accent=ColorOf(0x127465),
            Tint=ColorOf(0xDEF4E9), Pale=ColorOf(0xF6F3EC), BorderColor=ColorOf(0xEAE5D9),
            Paper=ColorOf(0xFFFBF4), White=Brushes.White, Gold=ColorOf(0xFFDB74), Orange=ColorOf(0xE75A32);
        static readonly string[] FightNames={"快爪三连","哈气进攻","突进追击","嚼糖打断","撼地一击","残血逃跑"};
        static readonly int[] FightLength={106,91,93,186,95,430};
        static readonly int[] FightPose={21,14,24,15,25,8};
        static readonly int[] Pose={14,16,21,23,15,25};
        static readonly double[] Speeds={1,.5,.25};
        readonly Canvas sheet=new Canvas{Width=W,Height=H},viewport=new Canvas{Width=SceneW,Height=SceneH};
        readonly DispatcherTimer timer=new DispatcherTimer(DispatcherPriority.Render);
        readonly Stopwatch clock=new Stopwatch();
        const int PerPage=6;
        static int DefaultLeft {get{return Art.Titles.Length>6?6:2;}}
        static int DefaultRight {get{return Art.Titles.Length>7?7:3;}}
        readonly Button[] heroes=new Button[2],cats=new Button[Art.Titles.Length],moves=new Button[6],modes=new Button[2],sizes=new Button[2];
        readonly Button[] pages=new Button[(Art.Titles.Length+PerPage-1)/PerPage];
        readonly int[] skins={DefaultLeft,DefaultRight};
        readonly Border[] dots=new Border[Art.Titles.Length],numbers=new Border[6];
        readonly Image[] portraits=new Image[Art.Titles.Length];
        readonly TextBlock[] names=new TextBlock[Art.Titles.Length];
        readonly Image[] moveIcons=new Image[6];
        readonly TextBlock[] moveTitles=new TextBlock[6];
        Button loopButton,playButton,speedButton,previous,next,swap;
        TextBlock stamp,caption,selection;
        Scrub bar;
        Stage stage;
        Practice practice;
        int role,clip,frame,last,speedIndex;
        int page=DefaultLeft/PerPage;
        double ratio=1,remainder;
        bool fight,large=true,play=true,repeat=true;

        static SolidColorBrush ColorOf(int rgb)
        {
            var b=new SolidColorBrush(Color.FromRgb((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb));
            b.Freeze();return b;
        }
        static T Put<T>(Canvas parent,T child,double x,double y) where T:FrameworkElement
        {
            Canvas.SetLeft(child,x);Canvas.SetTop(child,y);parent.Children.Add(child);return child;
        }
        static Border Box(double w,double h,double r,Brush fill)
        {
            return new Border{Width=w,Height=h,Background=fill,CornerRadius=new CornerRadius(r)};
        }
        static TextBlock Label(string text,double size,Brush fill,bool bold=false)
        {
            return new TextBlock{Text=text,FontSize=size,Foreground=fill,FontWeight=bold?FontWeights.Bold:FontWeights.Normal,
                TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center};
        }
        static Image Draw(ImageSource source,double w,double h)
        {
            var img=new Image{Source=source,Width=w,Height=h,Stretch=Stretch.Uniform};
            RenderOptions.SetBitmapScalingMode(img,BitmapScalingMode.HighQuality);
            return img;
        }
        static PathIcon Symbol(string data,Brush fill,double w,double h)
        {
            return new PathIcon{Data=Geometry.Parse(data),Fill=fill,Width=w,Height=h,Stretch=Stretch.Fill};
        }
        static Button ButtonAt(Canvas parent,double x,double y,double w,double h,double radius,string hint,Action action)
        {
            var shape=new FrameworkElementFactory(typeof(Border));
            shape.SetValue(Border.CornerRadiusProperty,new CornerRadius(radius));
            shape.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));
            shape.SetValue(Border.BorderBrushProperty,new TemplateBindingExtension(Control.BorderBrushProperty));
            shape.SetValue(Border.BorderThicknessProperty,new TemplateBindingExtension(Control.BorderThicknessProperty));
            var view=new FrameworkElementFactory(typeof(ContentPresenter));
            view.SetValue(HorizontalAlignmentProperty,HorizontalAlignment.Center);
            view.SetValue(VerticalAlignmentProperty,VerticalAlignment.Center);
            shape.AppendChild(view);
            var b=new Button{Width=w,Height=h,Background=Brushes.Transparent,Foreground=Ink,
                BorderBrush=Brushes.Transparent,BorderThickness=new Thickness(1.5),FontSize=14,
                FontWeight=FontWeights.SemiBold,ToolTip=hint,Cursor=Cursors.Hand,
                Template=new ControlTemplate(typeof(Button)){VisualTree=shape}};
            AutomationProperties.SetName(b,hint);
            b.Click+=delegate{action();};
            b.MouseEnter+=delegate{b.Opacity=.77;};
            b.MouseLeave+=delegate{b.Opacity=1;};
            return Put(parent,b,x,y);
        }
        static void Select(Button b,bool on,bool dark=false)
        {
            b.Background=on?(dark?Accent:Tint):(dark?Brushes.Transparent:White);
            b.Foreground=on?(dark?White:Accent):(dark?Soft:Ink);
            b.BorderBrush=dark?Brushes.Transparent:on?Accent:BorderColor;
        }

        public PreviewLab()
        {
            Title="老吴动作室";Icon=Art.Image(2,0);
            WindowStartupLocation=WindowStartupLocation.CenterScreen;
            WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;AllowsTransparency=true;Background=Brushes.Transparent;
            var area=SystemParameters.WorkArea;
            ratio=Math.Min(1,Math.Min((area.Width-20)/W,(area.Height-20)/H));
            Width=W*ratio;Height=H*ratio;
            sheet.Background=Paper;
            sheet.Clip=new RectangleGeometry(new Rect(0,0,W,H),20,20);
            sheet.SetValue(TextBlock.FontFamilyProperty,new FontFamily("Microsoft YaHei UI, Microsoft YaHei, Segoe UI"));
            Content=new Viewbox{Stretch=Stretch.Uniform,Child=sheet};
            Header();Screen();Characters();Transport();Actions();
            Put(sheet,new Border{Width=W,Height=H,CornerRadius=new CornerRadius(20),BorderThickness=new Thickness(1),
                BorderBrush=ColorOf(0xDAD8CC),IsHitTestVisible=false},0,0);
            RefreshDesign();Reset();
            timer.Interval=TimeSpan.FromMilliseconds(16);
            timer.Tick+=delegate{Advance();};
            Loaded+=delegate{clock.Restart();timer.Start();};
            Closed+=delegate{timer.Stop();};
            PreviewKeyDown+=Keys;
        }

        void Header()
        {
            var drag=Put(sheet,new Border{Width=W,Height=74,Background=Brushes.Transparent},0,0);
            drag.MouseLeftButtonDown+=delegate{if(Mouse.LeftButton==MouseButtonState.Pressed)DragMove();};
            var badge=Put(sheet,Box(46,46,16,Gold),25,15);
            badge.IsHitTestVisible=false;
            badge.Child=Draw(Art.Image(2,0),39,39);
            Put(sheet,Label("老吴动作室",24,Ink,true),83,20).IsHitTestVisible=false;
            var offline=Put(sheet,Box(91,27,14,Tint),222,25);
            offline.IsHitTestVisible=false;
            var hint=Label("●  离线预览",12,Accent,true);hint.TextAlignment=TextAlignment.Center;offline.Child=hint;
            Put(sheet,Box(196,40,13,ColorOf(0xF0EDE5)),712,18);
            for(int i=0;i<2;i++){
                int k=i;
                sizes[i]=ButtonAt(sheet,716+i*94,22,94,32,10,i==0?"和桌宠相同的大小":"放大查看动作细节",delegate{
                    if(large==(k==1))return;
                    large=k==1;
                    RebuildAt(frame);RefreshDesign();
                });
                sizes[i].Content=i==0?"桌面大小":"放大预览";
            }
            var min=ButtonAt(sheet,931,19,38,38,12,"最小化",delegate{WindowState=WindowState.Minimized;});
            min.Content=Symbol("M0 0 H14 V2 H0 Z",Soft,13,2);
            var close=ButtonAt(sheet,973,19,38,38,12,"关闭动作室",Close);
            close.Content=Symbol("M0 2 L2 0 7 5 12 0 14 2 9 7 14 12 12 14 7 9 2 14 0 12 5 7 Z",Ink,13,13);
        }
        void Screen()
        {
            var card=Put(sheet,Box(SceneW,458,20,White),24,76);
            card.BorderBrush=BorderColor;card.BorderThickness=new Thickness(1);
            viewport.Clip=new RectangleGeometry(new Rect(0,0,SceneW,SceneH),19,19);
            viewport.Background=new ImageBrush(Landscape());
            Put(sheet,viewport,24,76);
        }
        static DrawingImage Landscape()
        {
            var group=new DrawingGroup();
            using(var dc=group.Open()){
                dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(168,223,248),Color.FromRgb(255,249,209),90),
                    null,new Rect(0,0,SceneW,SceneH));
                dc.DrawEllipse(ColorOf(0xFFF8C0),null,new Point(582,78),42,42);
                dc.DrawEllipse(ColorOf(0xFFDF74),null,new Point(582,78),33,33);
                foreach(var point in new[]{new Point(52,69),new Point(503,115),new Point(282,32)}){
                    dc.PushTransform(new TranslateTransform(point.X,point.Y));
                    if(point.Y<50)dc.PushTransform(new ScaleTransform(.62,.62));
                    dc.PushOpacity(.86);
                    dc.DrawGeometry(White,null,Geometry.Parse("M0,20 Q0,5 19,6 Q26,-15 49,0 Q68,-3 72,13 Q89,12 92,23 L0,23 Z"));
                    dc.Pop();if(point.Y<50)dc.Pop();dc.Pop();
                }
                dc.DrawGeometry(ColorOf(0xAEDFD9),null,Geometry.Parse("M0,184 Q57,117 119,184 T237,195 Q278,151 358,211 Q408,227 509,169 T704,184 V366 H0 Z"));
                dc.DrawGeometry(ColorOf(0x85C8B6),null,Geometry.Parse("M0,248 Q126,139 235,223 Q351,302 494,210 Q580,155 704,219 V366 H0 Z"));
                dc.DrawGeometry(ColorOf(0xA4D68E),null,Geometry.Parse("M0,240 C185,208 316,318 493,258 Q622,207 704,251 V366 H0 Z"));
                dc.DrawGeometry(ColorOf(0xD0EB9F),null,Geometry.Parse("M0,280 Q157,240 331,288 T704,251 V366 H0 Z"));
                dc.DrawGeometry(ColorOf(0xFFEFBE),null,Geometry.Parse("M0,333 Q136,307 351,319 T704,314 V366 H0 Z"));
                foreach(var p in new[]{new Point(32,304),new Point(63,288),new Point(94,314),new Point(590,312),new Point(636,292),new Point(667,309)}){
                    dc.PushTransform(new TranslateTransform(p.X,p.Y));
                    dc.DrawGeometry(ColorOf(0x67B389),null,Geometry.Parse("M0,19 Q-14,16 -10,4 Q0,5 0,16 Q3,4 12,8 Q10,18 0,19"));
                    for(int j=0;j<5;j++){
                        double theta=2*Math.PI*j/5;
                        dc.DrawEllipse(White,null,new Point(5*Math.Sin(theta),-5*Math.Cos(theta)),4,4);
                    }
                    dc.DrawEllipse(ColorOf(0xF9B941),null,new Point(0,0),3.5,3.5);dc.Pop();
                }
                foreach(var p in new[]{new Point(23,350),new Point(125,334),new Point(170,347),new Point(547,340),new Point(654,336),new Point(680,352)})
                    dc.DrawEllipse(ColorOf(0xEFDA9E),null,p,7,2);
            }
            var result=new DrawingImage(group);result.Freeze();return result;
        }

        void Characters()
        {
            var card=Put(sheet,Box(270,458,20,White),746,76);
            card.BorderBrush=BorderColor;card.BorderThickness=new Thickness(1);
            Put(sheet,Label("出场角色",18,Ink,true),763,91);
            swap=ButtonAt(sheet,925,89,74,30,10,"交换主角和搭档",delegate{
                int old=skins[0];skins[0]=skins[1];skins[1]=old;ChangeCast();
            });
            swap.Content="⇄  互换";swap.FontSize=13;swap.Background=Pale;swap.Foreground=Accent;
            for(int i=0;i<2;i++){
                int k=i;
                heroes[i]=ButtonAt(sheet,762+122*i,127,116,56,12,i==0?"更换主角":"更换搭档",delegate{
                    role=k;page=skins[k]/PerPage;RefreshDesign();
                });
            }
            if(pages.Length==1)selection=Put(sheet,Label("",12,Soft),763,197);
            else{
                Put(sheet,Box(238,31,11,Pale),762,190);
                double span=232.0/pages.Length;
                for(int i=0;i<pages.Length;i++){
                    int k=i;
                    int count=Math.Min(PerPage,cats.Length-i*PerPage);
                    string tab=i==0?"经典款":i==1?"新伙伴":"第 "+(i+1)+" 页";
                    var button=pages[i]=ButtonAt(sheet,765+(pages.Length-1-i)*span,193,span,25,9,
                        "查看"+tab,delegate{page=k;RefreshGallery();});
                    button.FontSize=13;button.Content=tab+"  "+count;
                }
            }
            for(int i=0;i<cats.Length;i++){
                int k=i;
                int slot=i%PerPage;
                var b=cats[i]=ButtonAt(sheet,762+(slot%2)*122,228+(slot/2)*97,116,91,12,Art.Titles[i],delegate{
                    if(skins[1-role]==k)skins[1-role]=skins[role];
                    skins[role]=k;ChangeCast();
                });
                var tile=new Canvas{Width=112,Height=87};
                portraits[i]=Put(tile,Draw(Art.Image(i,0),88,56),12,5);
                var title=names[i]=Put(tile,Label(Art.Titles[i],13,Ink,true),1,64);
                title.TextAlignment=TextAlignment.Center;title.Width=110;
                dots[i]=Put(tile,Box(18,18,9,Accent),89,4);
                var tick=Label("✓",12,White,true);tick.TextAlignment=TextAlignment.Center;dots[i].Child=tick;
                b.Content=tile;
            }
        }
        void Transport()
        {
            bar=Put(sheet,new Scrub{Width=544,Height=26},44,450);
            bar.Begin=delegate{Playing(false);};
            bar.Seek=delegate(double v){Seek((int)Math.Round(last*v));};
            stamp=Put(sheet,Label("",13,Soft,true),596,453);stamp.Width=111;stamp.TextAlignment=TextAlignment.Right;
            caption=Put(sheet,Label("",16,Ink,true),46,490);caption.Width=201;
            previous=ButtonAt(sheet,289,482,42,42,18,"上一帧  ←",delegate{Step(-1);});
            next=ButtonAt(sheet,421,482,42,42,18,"下一帧  →",delegate{Step(1);});
            previous.Content=Symbol("M0 0 H2 V15 H0 Z M3 7.5 L14 0 V15 Z",Ink,15,16);
            next.Content=Symbol("M12 0 H14 V15 H12 Z M0 0 L11 7.5 0 15 Z",Ink,15,16);
            playButton=ButtonAt(sheet,352,479,48,48,24,"播放 / 暂停  空格",delegate{Playing(!play);});
            playButton.Background=Accent;
            speedButton=ButtonAt(sheet,526,484,90,37,12,"切换正常、半速和四分之一速",delegate{
                speedIndex=(speedIndex+1)%Speeds.Length;clock.Restart();RefreshTransport();
            });
            loopButton=ButtonAt(sheet,626,484,80,37,12,"开启或关闭循环播放",delegate{repeat=!repeat;RefreshTransport();});
            loopButton.Content="↻  循环";
        }
        void Actions()
        {
            Put(sheet,Box(216,40,13,ColorOf(0xF0EDE5)),24,550);
            for(int j=0;j<2;j++){
                int k=j;
                modes[j]=ButtonAt(sheet,28+j*104,554,104,32,10,j==0?"双猫互动":"离线战斗演示",delegate{
                    if(fight==(k==1))return;
                    fight=k==1;Choose(0);
                });
                modes[j].Content=j==0?"日常互动":"战斗招式";
            }
            var keys=Put(sheet,Label("1 – 6  选招      空格  播放 / 暂停      ←  →  逐帧",13,Soft),551,560);
            keys.Width=461;keys.TextAlignment=TextAlignment.Right;
            for(int i=0;i<6;i++){
                int k=i;
                var b=moves[i]=ButtonAt(sheet,24+167*i,603,157,116,16,"按 "+(i+1)+" 播放此动作",delegate{Choose(k);});
                var tile=new Canvas{Width=153,Height=112};b.Content=tile;
                var num=numbers[i]=Put(tile,Box(23,23,8,Pale),8,8);
                var label=Label((i+1).ToString(),12,Soft,true);label.TextAlignment=TextAlignment.Center;num.Child=label;
                moveIcons[i]=Put(tile,Draw(Art.Image(skins[0],0),102,70),26,8);
                moveTitles[i]=Put(tile,Label("",14,Ink,true),3,83);
                moveTitles[i].Width=147;moveTitles[i].TextAlignment=TextAlignment.Center;
            }
        }

        void RefreshGallery()
        {
            if(selection!=null)selection.Text=role==0?"点击下方头像更换主角":"点击下方头像更换搭档";
            else for(int i=0;i<pages.Length;i++)Select(pages[i],page==i,true);
            for(int i=0;i<cats.Length;i++){
                cats[i].Visibility=i/PerPage==page?Visibility.Visible:Visibility.Collapsed;
                Select(cats[i],skins[role]==i);
                dots[i].Visibility=skins[role]==i?Visibility.Visible:Visibility.Hidden;
            }
        }
        void RefreshDesign()
        {
            for(int i=0;i<2;i++){
                Select(sizes[i],large==(i==1),true);
                Select(modes[i],fight==(i==1),true);
                Select(heroes[i],role==i);
                var column=new StackPanel();
                var tag=Label(i==0?"主角":"搭档",12,role==i?Accent:Soft);
                tag.TextAlignment=TextAlignment.Center;column.Children.Add(tag);
                var title=Label(Art.Titles[skins[i]],15,role==i?Accent:Ink,true);
                title.TextAlignment=TextAlignment.Center;column.Children.Add(title);
                heroes[i].Content=column;
            }
            RefreshGallery();
            for(int i=0;i<6;i++){
                bool chosen=i==clip;
                Select(moves[i],chosen);
                numbers[i].Background=chosen?Gold:Pale;
                moveTitles[i].Text=fight?FightNames[i]:Art.Moves[i];
                moveTitles[i].Foreground=chosen?Accent:Ink;
                moveIcons[i].Source=Art.Image(skins[0],fight?FightPose[i]:Pose[i]);
            }
            caption.Text=moveTitles[clip].Text;
            RefreshTransport();
        }
        void RefreshTransport()
        {
            playButton.Content=play?Symbol("M0 0 H5 V16 H0 Z M10 0 H15 V16 H10 Z",White,15,17):
                Symbol("M0 0 L14 8 0 16 Z",White,16,19);
            speedButton.Content=speedIndex==0?"1×  倍速":speedIndex==1?"0.5×  慢放":"0.25×  慢放";
            speedButton.FontSize=13;
            Select(speedButton,speedIndex!=0);Select(loopButton,repeat);
        }
        void UpdateTime()
        {
            bar.Fraction=(double)frame/last;
            bar.InvalidateVisual();
            stamp.Text=string.Format(CultureInfo.InvariantCulture,"{0:0.00} / {1:0.00} 秒",frame/(double)Fps,last/(double)Fps);
        }
        void Keys(object sender,KeyEventArgs e)
        {
            if(Keyboard.Modifiers!=ModifierKeys.None)return;
            if(e.Key==Key.Left)Step(-1);
            else if(e.Key==Key.Right)Step(1);
            else if(e.Key==Key.Space){if(!e.IsRepeat)Playing(!play);}
            else if(e.Key>=Key.D1&&e.Key<=Key.D6)Choose(e.Key-Key.D1);
            else if(e.Key>=Key.NumPad1&&e.Key<=Key.NumPad6)Choose(e.Key-Key.NumPad1);
            else if(e.Key==Key.Home){Playing(false);Seek(0);}
            else if(e.Key==Key.End){Playing(false);Seek(last);}
            else return;
            e.Handled=true;
        }
        void Playing(bool value)
        {
            if(value&&frame>=last)Seek(0);
            play=value;clock.Restart();remainder=0;RefreshTransport();
        }
        void Step(int delta){Playing(false);Seek(frame+delta);}
        void ChangeCast()
        {
            // Keep a paused pose when comparing different characters.
            page=skins[role]/PerPage;
            RebuildAt(frame);RefreshDesign();
        }
        void Choose(int index)
        {
            clip=index;play=true;RefreshDesign();Reset();
        }
        void Advance()
        {
            double elapsed=clock.Elapsed.TotalSeconds;clock.Restart();
            if(!play||WindowState==WindowState.Minimized)return;
            remainder+=Math.Min(.25,elapsed)*Fps*Speeds[speedIndex];
            int count=(int)remainder;
            if(count==0)return;
            remainder-=count;
            AdvanceFrames(count);
        }
        void AdvanceFrames(int count)
        {
            int target=frame+count;
            if(target>last){
                if(!repeat){Seek(last);Playing(false);return;}
                target%=last+1;Reset();
            }
            Seek(target);
        }
        void RebuildAt(int position){Reset();Seek(position);}
        void Reset()
        {
            viewport.Children.Clear();
            double scale=large?(fight?(clip==5?1.30:1.78):2.0):1/ratio;
            double w=SceneW/scale,h=(SceneH-10)/scale;
            stage=new Stage{Width=w,Height=h,RenderTransform=new ScaleTransform(scale,scale),
                IsHitTestVisible=false,Status="local",Controls=false,Hold=false,Click=null,
                FocusedPad=false,PressPad=null,Selected=null};
            Put(viewport,stage,0,0);
            stage.Measure(new Size(w,h));stage.Arrange(new Rect(0,0,w,h));
            var players=new[]{new Player{id=MainId,name=Art.Titles[skins[0]],skin=skins[0],combat=true},
                new Player{id=OtherId,name=Art.Titles[skins[1]],skin=skins[1],combat=true}};
            practice=fight?new Practice():null;
            stage.UpdatePlayers(MainId,fight?practice.Sync(players,MainId):players);
            frame=0;
            if(fight){
                last=FightLength[clip];
                Dispatch(practice.Command("on",-1,"",0,0,0));
            }else{
                stage.Act(MainId,clip,OtherId);
                last=(int)Math.Ceiling((stage.Find(MainId).Finish+.86)*Fps);
            }
            stage.Step(0);
            UpdateTime();clock.Restart();remainder=0;
        }
        void Dispatch(Wire reply)
        {
            if(reply==null)return;
            if(reply.type=="error")throw new InvalidOperationException(reply.message+"，第 "+frame+" 帧");
            stage.Battle(reply);
        }
        void BattleInput(double now)
        {
            int steps=clip==2?2:clip==1?3:5;
            if(frame>=5&&frame<5+steps*4&&(frame-5)%4==0)
                Dispatch(practice.Command("move",-1,"",1,0,now));
            int action=0;
            if(clip==0||clip==3){
                if(frame==32||frame==50||frame==68)action=1;
                if(clip==3){
                    if(frame==92)Dispatch(practice.Tick(now));
                    if(frame==100)action=4;
                }
            }else if(clip==1&&frame==32)action=2;
            else if(clip==2&&frame==32)action=3;
            else if(clip==4&&frame==32)action=5;
            else if(clip==5){
                if(frame==32||frame==76||frame==120||frame==164)action=5;
                if(frame>164&&frame%5==0)Dispatch(practice.Tick(now));
            }
            if(action!=0)Dispatch(practice.Command("hit",action,action==4?MainId:OtherId,0,0,now));
        }
        void Seek(int target)
        {
            target=Math.Max(0,Math.Min(last,target));
            if(target<frame)Reset();
            while(frame<target){
                double now=++frame/(double)Fps;
                if(fight)BattleInput(now);
                // Don't let the editor's pointer pause the walk back to the starting marks.
                else foreach(var cat in stage.Cats)cat.Face=Rect.Empty;
                stage.Step(now);
            }
            stage.InvalidateVisual();UpdateTime();
        }

        sealed class Scrub:FrameworkElement
        {
            internal Action Begin;
            internal Action<double> Seek;
            internal double Fraction;
            internal Scrub(){Cursor=Cursors.Hand;ToolTip="拖动查看任意一帧";}
            internal void At(double x){Seek(Math.Max(0,Math.Min(1,(x-8)/(ActualWidth-16))));}
            protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
            {
                Begin();CaptureMouse();At(e.GetPosition(this).X);e.Handled=true;
            }
            protected override void OnMouseMove(MouseEventArgs e)
            {
                if(IsMouseCaptured)At(e.GetPosition(this).X);
            }
            protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
            {
                if(IsMouseCaptured){At(e.GetPosition(this).X);ReleaseMouseCapture();}
            }
            protected override void OnRender(DrawingContext dc)
            {
                double span=Math.Max(0,ActualWidth-16),filled=span*Fraction;
                dc.DrawRectangle(Brushes.Transparent,null,new Rect(RenderSize));
                dc.DrawRoundedRectangle(BorderColor,null,new Rect(8,10,span,6),3,3);
                dc.DrawRoundedRectangle(Accent,null,new Rect(8,10,filled,6),3,3);
                dc.DrawEllipse(Orange,new Pen(White,2),new Point(filled+8,13),8,8);
            }
        }

        // Headless checks instantiate exactly the same window tree, without Show().
        void LayoutForTest()
        {
            sheet.Measure(new Size(W,H));sheet.Arrange(new Rect(0,0,W,H));sheet.UpdateLayout();
        }
        static void Press(Button button){button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
        static void Check(bool ok,string error){if(!ok)throw new InvalidOperationException(error);}
        void CheckChoice(int id,int position)
        {
            if(page!=id/PerPage)Press(pages[id/PerPage]);
            LayoutForTest();
            Check(cats[id].Visibility==Visibility.Visible&&cats.Count(b=>b.Visibility==Visibility.Visible)==
                Math.Min(PerPage,cats.Length-page*PerPage),"角色分页");
            var portrait=portraits[id];
            Check(portrait.Source!=null&&portrait.ActualWidth>0&&portrait.ActualHeight>0&&
                portrait.ActualWidth<=89&&portrait.ActualHeight<=57,"头像布局 "+id);
            var measure=Label(Art.Titles[id],13,Ink,true);
            measure.FontFamily=names[id].FontFamily;
            measure.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
            Check(measure.DesiredSize.Width<=names[id].ActualWidth&&names[id].Text==Art.Titles[id],"标题截断 "+id);
            Press(cats[id]);LayoutForTest();
            Check(skins[role]==id&&stage.Find(role==0?MainId:OtherId).Skin==id&&
                skins[0]!=skins[1]&&frame==position&&!play,"更换角色 "+id);
            var title=(TextBlock)((StackPanel)heroes[role].Content).Children[1];
            Check(title.Text==Art.Titles[id]&&title.ActualWidth<=110,"出场角色截断 "+id);
        }
        void SelfTest()
        {
            LayoutForTest();
            Check(!fight&&play&&clip==0&&skins[0]==DefaultLeft&&skins[1]==DefaultRight&&
                stage.Cats.Count==2&&page==DefaultLeft/PerPage,"首屏");
            if(cats.Length==12)Check(skins[0]==6&&skins[1]==7&&page==1,"新伙伴优先显示");
            Press(playButton);Press(next);Check(!play&&frame==1,"逐帧");
            Press(previous);Check(frame==0,"后退");
            bar.Begin();bar.At(bar.ActualWidth/2);Check(Math.Abs(frame-last*.5)<=1,"进度拖动");
            int midpoint=frame;
            Press(heroes[1]);CheckChoice(5,midpoint);
            Press(swap);Check(skins[0]==5&&skins[1]==DefaultLeft&&page==DefaultLeft/PerPage,"互换");
            Press(heroes[0]);
            for(int i=0;i<cats.Length;i++)CheckChoice(i,midpoint);
            CheckChoice(DefaultLeft,midpoint);Press(heroes[1]);CheckChoice(DefaultRight,midpoint);
            Press(sizes[0]);Check(!large&&frame==midpoint,"桌面大小");
            Press(sizes[1]);Press(speedButton);Check(Speeds[speedIndex]==.5,"慢放");
            Press(speedButton);Press(speedButton);Press(loopButton);Seek(last-2);AdvanceFrames(4);
            Check(frame==last&&!repeat&&!play,"播完暂停");
            Press(playButton);Press(loopButton);Seek(last-1);AdvanceFrames(4);
            Check(frame==2&&play&&repeat,"循环");
            for(int mode=0;mode<2;mode++){
                Press(modes[mode]);
                for(int m=0;m<6;m++){
                    Press(moves[m]);Check(clip==m&&fight==(mode==1)&&frame==0,"动作切换");
                    int mid=fight?(m==5?234:m==3?107:72):Math.Min(47,last);
                    Seek(mid);LayoutForTest();
                    Cat a=stage.Find(MainId),b=stage.Find(OtherId);
                    int pa=a.Pose,pb=b.Pose,hp=b.HP;double pos=b.X;
                    if(fight){
                        Check(stage.Arena,"没有进入战斗");
                        if(m==3)Check(a.Chew>stage.Time&&b.Chew>stage.Time,"口香糖没有打断反击");
                        else if(m==5)Check(b.Escape>stage.Time&&b.HP<100,"没有触发逃跑");
                        else Check(hp<100,"招式没有命中");
                    }else Check(a.Move==m&&b.Move==m,"没有触发双人动作");
                    Seek(last);
                    if(fight&&m==5)Check(stage.Find(OtherId).HP==100,"未满血归队");
                    Seek(mid);LayoutForTest();
                    a=stage.Find(MainId);b=stage.Find(OtherId);
                    Check(a.Pose==pa&&b.Pose==pb&&b.HP==hp&&Math.Abs(b.X-pos)<.001,"回拖不一致");
                }
            }
        }
        void Capture(string file,int mode,int move,int index,bool desktopSize,int left,int right)
        {
            Check(left>=0&&right>=0&&left<cats.Length&&right<cats.Length&&left!=right,"请选择两个不同的角色编号");
            role=0;skins[0]=left;skins[1]=right;page=left/PerPage;large=!desktopSize;fight=mode==1;
            Choose(move);Seek(index);LayoutForTest();
            var bmp=new RenderTargetBitmap(W,H,96,96,PixelFormats.Pbgra32);
            bmp.Render(sheet);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(file)));
            using(var output=File.Create(file))encoder.Save(output);
        }
        [STAThread]
        public static int Main(string[] args)
        {
            bool batch=args.Length>0;
            try{
                var app=new Application();
                Art.Load();
                var lab=new PreviewLab();
                if(!batch)return app.Run(lab);
                if(args.Contains("--self-test"))lab.SelfTest();
                int capture=Array.IndexOf(args,"--screenshot");
                if(capture>=0){
                    int opt=Array.IndexOf(args,"--clip");
                    int chosen=opt<0?1:int.Parse(args[opt+1]);
                    int at=Array.IndexOf(args,"--frame");
                    int time=at<0?34:int.Parse(args[at+1]);
                    int cast=Array.IndexOf(args,"--skins");
                    int left=cast<0?DefaultLeft:int.Parse(args[cast+1]);
                    int right=cast<0?DefaultRight:int.Parse(args[cast+2]);
                    Check(chosen>=1&&chosen<=12&&time>=0,"动作编号需在 1 到 12 之间，帧号从 0 开始");
                    lab.Capture(args[capture+1],chosen>6?1:0,(chosen-1)%6,time,args.Contains("--desktop-size"),left,right);
                }
                return 0;
            }catch(Exception error){
                if(batch)Console.Error.WriteLine(error);
                else MessageBox.Show("动作室无法打开。"+Environment.NewLine+error.Message,"老吴动作室");
                return 1;
            }
        }
    }
}
