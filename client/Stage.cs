using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Input;

namespace LaoWu
{
    internal sealed partial class Cat
    {
        public string Id,Name,Speech="",Other;
        public int Skin,Dir=1,Move=-1,Pose,IdlePose;
        public double RestUntil,Home,X,Goal,Until,Next,Start,Finish,Offset,Lift,Angle,Anchor,Impact;
        public bool Reply,Notice;
        public int[] Sequence;
        public string Caption;
        public Rect Face=Rect.Empty,Tag=Rect.Empty;
        public double Center {get {return X+Offset;}}
        public FormattedText NameText,Words;
    }

    // Coordinates are DIPs measured from the working area's bottom edge.
    internal sealed partial class Stage : FrameworkElement
    {
        public readonly List<Cat> Cats=new List<Cat>();
        public string Me;
        public string Status="local";
        public double Time;
        public bool Hold;
        public Action<Cat,bool> Click;
        readonly Random random=new Random();
        static readonly Typeface Regular=new Typeface(new FontFamily("Microsoft YaHei UI"),FontStyles.Normal,FontWeights.Medium,FontStretches.Normal);
        static readonly Typeface Bold=new Typeface(new FontFamily("Microsoft YaHei UI"),FontStyles.Normal,FontWeights.Bold,FontStretches.Normal);
        static readonly Brush Ink=B(39,36,34),Dark=B(33,32,34,237),Fire=B(236,81,39),Gold=B(255,204,78),Milk=B(255,253,248),Mint=B(70,209,150),Gray=B(192,193,196),Shadow=B(22,20,32,42);
        static readonly Pen Edge=new Pen(B(42,27,18,90),1), LightEdge=new Pen(B(255,255,255,180),1);
        static Brush B(byte r,byte g,byte b,byte a=255) {var bsh=new SolidColorBrush(Color.FromArgb(a,r,g,b));bsh.Freeze();return bsh;}
        static double Limit(double x,double a,double b) {return Math.Max(a,Math.Min(x,b));}
        static double Ease(double s) {s=Limit(s,0,1);return s*s*(3-2*s);}
        FormattedText Text(string s,double size,Brush b,bool bold=false)
        {
            return new FormattedText(s,CultureInfo.GetCultureInfo("zh-CN"),FlowDirection.LeftToRight,bold?Bold:Regular,size,b,VisualTreeHelper.GetDpi(this).PixelsPerDip);
        }
        static double Tw(FormattedText f) {return Math.Ceiling(Math.Min(f.MaxTextWidth>0?f.MaxTextWidth:10000,f.WidthIncludingTrailingWhitespace));}
        public Stage()
        {
            RenderOptions.SetBitmapScalingMode(this,BitmapScalingMode.HighQuality);
            TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
            SizeChanged+=delegate {LayoutHomes(true);InvalidateVisual();};
            BindDrag();
            MouseDown+=delegate(object o,MouseButtonEventArgs e) {
                var pos=e.GetPosition(this);
                if(e.ChangedButton==MouseButton.Right&&HasPointer)StopDrag();
                if(e.ChangedButton==MouseButton.Left&&PadClick(pos)){e.Handled=true;return;}
                var c=Cats.LastOrDefault(p=>p.Face.Contains(pos)||p.Tag.Contains(pos));
                if(c==null) return;
                bool right=e.ChangedButton==MouseButton.Right;
                if(e.ChangedButton==MouseButton.Left&&Arena&&e.ClickCount==1&&Selected!=null){Selected(c);e.Handled=true;return;}
                if(right||(e.ChangedButton==MouseButton.Left && e.ClickCount==2)){
                    StopDrag();
                    e.Handled=true;
                    if(Click!=null) Click(c,right);
                }else if(e.ChangedButton==MouseButton.Left&&!Arena&&!Hold){
                    e.Handled=StartDrag(c,pos);
                }
            };
        }
        public Cat Find(string id){return Cats.FirstOrDefault(c=>c.Id==id);}
        public void UpdatePlayers(string me,Player[] players)
        {
            if(players==null)return;
            Cat previous=Find(Me);
            Me=me;
            var fresh=new List<Cat>();
            foreach(var p in players.Take(12))
            {
                if(p==null||String.IsNullOrEmpty(p.id)||String.IsNullOrWhiteSpace(p.name)||fresh.Any(x=>x.Id==p.id))continue;
                Cat c=Find(p.id)??new Cat{Id=p.id,X=-1,Next=Time+2+random.NextDouble()*5};
                c.Name=p.name.Length>32?p.name.Substring(0,32):p.name;
                c.NameText=Text(c.Name,12,Brushes.White,true);
                c.Skin=p.skin;fresh.Add(c);
            }
            Cats.Clear();
            Cats.AddRange(fresh);
            SyncDrag(previous);
            foreach(var c in Cats) if(!String.IsNullOrEmpty(c.Other)&&Find(c.Other)==null) EndAction(c);
            LayoutHomes(false); SyncFight(players);
            if(Arena)StopDrag();
            InvalidateVisual();
        }
        void LayoutHomes(bool reset)
        {
            double w=ActualWidth;
            if(w<40||Cats.Count==0)return;
            double stride=Math.Min(208,w/Cats.Count);
            for(int i=0;i<Cats.Count;i++)
            {
                Cat c=Cats[i];var pos=w*.5+(i-(Cats.Count-1)*.5)*stride;
                if(PlacePinned(c,reset))continue;
                c.Home=pos;if((reset||c.Move<0)&&!Arena)c.Goal=pos;
                if((reset&&!Arena)||c.X<0){c.X=pos;c.Dir=pos>w*.5?-1:1;}
            }
        }
        public void Say(string id,string s,double seconds=0,bool notice=false)
        {
            Cat c=Find(id);
            if(c==null||string.IsNullOrWhiteSpace(s))return;
            c.Notice=notice;c.RestUntil=0;c.Speech=s.Length>180?s.Substring(0,180):s;
            var pack=Art.Current;
            c.Until=Time+(seconds>0?seconds:Limit(pack.ChatBase+c.Speech.Length*pack.ChatPerChar,pack.ChatMin,pack.ChatMax));
            c.Words=Text(c.Speech,14,Ink);
            c.Words.MaxTextWidth=224;
            c.Words.MaxLineCount=7;c.Words.Trimming=TextTrimming.CharacterEllipsis;
            InvalidateVisual();
        }
        public void Act(string id,int m,string target)
        {
            Cat a=Find(id),b=Find(target);
            if(a==null||m<0||m>11||a.Escape>Time||a.Chew>Time)return;
            if(IsCarried(a)||IsCarried(b))return;
            if(b!=null&&(b.Escape>Time||b.Chew>Time))b=null;
            var pack=Art.Current;
            if(m>=pack.Moves.Length)m=2;
            if(b==a)b=null;
            foreach(var p in Cats) if(p.Move>=0 && (p==a || p==b || p.Other==id || (b!=null&&p.Other==b.Id))) EndAction(p);
            int sign=b==null?a.Dir:(a.X<=b.X?1:-1);
            double center=b==null?a.X:Limit((a.X+b.X)/2,142,ActualWidth-142);
            // In a group, let uninvolved cats step clear of the interaction.
            if(!Arena&&b!=null){
                var others=Cats.Where(c=>c!=a&&c!=b&&c.Move<0&&!c.Pinned&&!IsCarried(c)).OrderBy(c=>c.X).ToList();
                double stride=Math.Min(108,ActualWidth/(Cats.Count+.5));
                int left=others.Count(c=>c.X<center);
                center=Limit(center,Math.Min(ActualWidth/2,100+left*stride),Math.Max(ActualWidth/2,ActualWidth-100-(others.Count-left)*stride));
                for(int i=0;i<others.Count;i++){
                    var p=others[i];double spot=i<left?center-55-(left-i)*stride:center+55+(i-left+1)*stride;
                    p.Goal=Limit(spot,48,ActualWidth-48);p.Next=Time+4.1;
                }
            }
            double lead=b==null||Arena?0:.64;
            double length=pack.Durations[m];
            foreach(Cat p in b==null?new Cat[]{a}:new Cat[]{a,b})
            {
                AlignGesture(p,a,b);
                if(p.Notice){p.Words=null;p.Speech=String.Empty;p.Notice=false;}
                p.RestUntil=0;p.Move=m;p.Reply=p==b;p.Other=p==a?(b==null?"":b.Id):a.Id;
                // Keep a running action coherent if its pack is replaced mid-gesture.
                p.Sequence=pack.Sequences[m];p.Caption=pack.Captions[m];
                p.Start=Time+lead;p.Finish=p.Start+length;
                p.Anchor=p.X;p.Dir=(p==a?sign:-sign);
                p.Goal=b==null||Arena?p.X:center-p.Dir*55;
                p.Returning=false;
                p.Next=p.Finish+2+random.NextDouble()*3;
            }
        }

        static void EndAction(Cat p)
        {
            p.Returning=!String.IsNullOrEmpty(p.Other);
            p.Move=-1;p.Goal=p.Home;p.Other=null;p.Reply=false;
        }
        public void Step(double now)
        {
            double dt=Limit(now-Time,0,.1);
            Time=now;
            bool changed=AdvanceFight(now);
            changed|=UpdateDrag(now);
            foreach(var p in Cats)
            {
                if(p.Words!=null && now>=p.Until) {p.Words=null;p.Speech="";changed=true;}
                int prev=p.Pose;double last=p.X; bool wasActive=p.Move>=0;
                p.Lift=p.Offset=p.Angle=p.Impact=0;
                if(p.Move>=0 && now>=p.Finish)EndAction(p);
                if(Arena){
                    FightStep(p,now,dt);
                    changed=true;continue;
                }
                if(DragStep(p,now,dt)){changed=true;continue;}
                if(p.Move>=0)
                {
                    double t=now-p.Start;
                    if(t<0)
                    {
                        p.X=p.Anchor+(p.Goal-p.Anchor)*Ease((t+.64)/.64);
                        if(Math.Abs(p.Goal-p.Anchor)<8)p.Pose=0;
                        else if(t>-.095)p.Pose=30;
                        else Run(p,t+.64,Math.Abs(p.Goal-p.Anchor)>67);
                    }
                    else{p.X=p.Goal;Animate(p,t);}
                    changed=true;
                }
                else
                {
                    if(now>=p.Next && !Hold && p.Words==null)
                    {
                        p.Returning=false;
                        if(random.Next(3)==0){
                            p.IdlePose=random.Next(2)==0?9:10;
                            p.RestUntil=now+(p.IdlePose==9?2.7:6.5);
                            p.Next=p.RestUntil+1+random.NextDouble()*3;
                            p.Goal=p.X;
                        }else{
                        double range=Math.Max(0,Math.Min(48,ActualWidth/Math.Max(1,Cats.Count)/2-53));
                        p.Goal=Limit(p.Home+(random.NextDouble()*2-1)*range,47,ActualWidth-47);
                        var pack=Art.Current;
                        p.Next=now+pack.WanderMin+random.NextDouble()*(pack.WanderMax-pack.WanderMin);}
                    }
                    double dx=p.Goal-p.X;
                    if(Math.Abs(dx)>1 && !Hold && !p.Face.Contains(Mouse.GetPosition(this)))
                    {
                        if(!p.Returning)p.Dir=dx>0?1:-1;
                        p.X+=Math.Sign(dx)*Math.Min(Math.Abs(dx),Math.Max(37,Math.Abs(dx)*3.2)*dt);
                        Run(p,now,Math.Abs(dx)>57);
                    }
                    else if(now<p.RestUntil){
                        p.Returning=false;
                        p.Pose=p.IdlePose;
                        if(p.Pose==9){p.Pose=now%1.18<.52?39:now%1.18<.81?40:18;changed=true;}
                    }else {p.Pose=(now+p.Skin*.54)%5.8<.14?38:0;if(Math.Abs(dx)<=1)p.Returning=false;}
                    if(p.Words!=null&&p.Until-now<.25)changed=true;
                }
                if(wasActive||prev!=p.Pose||last!=p.X)changed=true;
            }
            if(!Arena&&Cats.Count>2)foreach(var c in Cats){
                if(!(c.Move>=0&&now<c.Start)&&!c.Returning)continue;
                double nearest=1000;
                foreach(var q in Cats)if(q!=c&&q.Move<0&&!q.Returning)nearest=Math.Min(nearest,Math.Abs(c.Center-q.X));
                c.Lift+=65*Ease((89-nearest)/62);
            }
            if(changed) InvalidateVisual();
        }

        const int Stare=11,Round=12,Call=13,Hiss=14,Bite=15,Open=16,Side=17,Lick=18,
            Coil=19,Wind=20,Strike=21,Flinch=22,Arch=23,Bound=24,Raise=25,Land=26;

        static double Arc(double t){t=Limit(t,0,1);return 4*t*(1-t);}

        protected override void OnRender(DrawingContext dc)
        {
            if(ActualWidth<20)return;
            double floor=ActualHeight-2;
            var tags=new List<Rect>();var balloons=new List<Rect>();
            foreach(var p in DrawOrder())
            {
                var img=Art.Image(p.Skin,p.Pose);
                double ratio=(double)img.PixelWidth/img.PixelHeight;
                double maxH=PoseHeight(p.Pose);
                double h=Math.Min(maxH,(p.Pose==28?110:p.Pose==10?75:96)/ratio),w=h*ratio;
                double x=Limit(Math.Round(p.Center),w*.5+1,ActualWidth-w*.5-1),y=floor-p.Lift-p.Altitude;
                if(p.Angle!=0)y-=1.5;
                p.Face=new Rect(x-w/2,y-h,w,h);
                if(!IsCarried(p)){
                    double air=Limit(p.Lift/50,0,1);
                    dc.PushOpacity(1-air*.72);
                    dc.DrawEllipse(Shadow,null,new Point(x,floor-p.Altitude-1),Math.Min(w*.35,26)*(1-.43*air),2);
                    dc.Pop();
                }
                dc.PushTransform(new TranslateTransform(x,y));
                if(p.Angle!=0)dc.PushTransform(new RotateTransform(p.Angle,0,-h*(IsCarried(p) ? .82 : .4)));
                if(p.Dir<0) dc.PushTransform(new ScaleTransform(-1,1));
                dc.DrawImage(img,new Rect(-w/2,-h,w,h));
                if(p.Dir<0)dc.Pop();
                if(p.Angle!=0)dc.Pop();dc.Pop();
                Accent(dc,p,x,y,w,h);
                if(p.Pose==10)dc.DrawText(Text("z Z",12,Milk,true),new Point(x+p.Dir*18-10,y-h-13));
                if(p.Impact>0&&p.Impact<1)
                {
                    double u=p.Impact;
                    dc.PushOpacity(1-u);
                    if(p.Move==5||p.Attack==5)
                    {
                        for(int i=0;i<2;i++) dc.DrawEllipse(null,new Pen(i==0?Gold:Milk,3-i),
                            new Point(x,y-4),13+u*(82-i*27),4+u*(9-i*4));
                    }
                    double cx=x+p.Dir*38,cy=y-(p.Move==5||p.Attack==5?3:37);
                    for(int i=0;i<7;i++)
                    {
                        double ang=i*Math.PI/6,dx=Math.Cos(ang),dy=-Math.Sin(ang);
                        dc.DrawLine(new Pen(i%2==0?Gold:Fire,3),new Point(cx+dx*(7+u*12),cy+dy*(7+u*12)),new Point(cx+dx*(19+u*23),cy+dy*(19+u*23)));
                    }
                    dc.Pop();
                }
                if(p.Move==4&&Time>p.Start+(p.Reply?.45:.12))
                {
                    double u=(Time-p.Start)%1.15/1.15;
                    double cx=x+32,cy=y-25-40*u;
                    dc.PushOpacity(1-u*u);
                    var green=new Pen(Mint,4);
                    dc.DrawLine(green,new Point(cx-6,cy),new Point(cx+6,cy));dc.DrawLine(green,new Point(cx,cy-6),new Point(cx,cy+6));
                    dc.Pop();
                }
            }
            foreach(var p in Cats)
            {
                bool mine=p.Id==Me;
                var txt=p.NameText;
                double max=Math.Max(56,Math.Min(166,ActualWidth/Math.Max(1,Cats.Count)-6));
                txt.MaxTextWidth=max-(mine?26:16);txt.MaxLineCount=1;txt.Trimming=TextTrimming.CharacterEllipsis;
                double w=Tw(txt)+(mine?26:16);
                bool bar=Arena&&p.CanFight;
                if(bar)w=Math.Max(70,w);
                double space=IsCarried(p)?91:p.Pose==10?54:p.Move>=0||Arena?85:72;
                double top=Math.Max(2,floor-Math.Max(space,p.Face.Height+Math.Max(0,p.Lift)+1)-p.Altitude-(bar?38:26));
                Rect tag=new Rect(Limit(Math.Round(p.Center-w*.5),3,ActualWidth-w-3),Math.Round(top),w,bar?32:21);
                while(tags.Any(r=>r.IntersectsWith(tag))&&tag.Y>tag.Height+4)tag.Offset(0,-tag.Height-2);
                p.Tag=tag;tags.Add(tag);
                dc.DrawRoundedRectangle(Dark,LightEdge,tag,8,8);
                if(mine)dc.DrawEllipse(Status=="online"?Mint:Status=="local"?Gold:Gray,null,new Point(tag.Left+9,tag.Y+10.5),3,3);
                dc.DrawText(txt,new Point(tag.Left+(mine?18:8),tag.Top+(21-txt.Height)/2));
                if(bar)Health(dc,p,tag);
            }
            var speakers=Cats.Where(c=>c.Words!=null).OrderBy(c=>c.Center).ToList();
            bool lanes=speakers.Count>=3&&speakers.Any(c=>c.Speech.Length>18)&&speakers.Count<=5;
            foreach(var p in Cats)
            {
                bool spoken=p.Words!=null;
                bool performing=p.Move>=0 && Time>p.Start && (p.Move==0?Calling(p.Pose):!p.Reply);
                if(!spoken&&!performing)continue;
                string line=p.Caption;
                if(!spoken)line=LocalLine(p,Time-p.Start);
                if(!spoken&&p.Move==1&&line=="内个内个内个")line=Time-p.Start<.74?"内个":Time-p.Start<1.4?"内个内个":line;
                var word=spoken?p.Words:Text(line,13,Ink,true);
                if(spoken){
                    double width=ActualWidth/Math.Max(1,speakers.Count)-34;
                    word.MaxTextWidth=Limit(width,lanes?62:174,224);
                    word.SetFontSize(lanes&&width<140?12:14);
                    word.MaxLineCount=lanes?10:7;
                }
                double w=Tw(word)+22,h=word.Height+13;
                double x=Limit(p.Center-w*.5,4,ActualWidth-w-4);
                if(lanes&&spoken)x=ActualWidth*(speakers.IndexOf(p)+.5)/speakers.Count-w*.5;
                Rect r=new Rect(Math.Round(x),Math.Round(p.Tag.Y-h-10),w,h);
                while((tags.Any(b=>b.IntersectsWith(r))||balloons.Any(b=>b.IntersectsWith(r)))&&r.Y>8)
                    r.Offset(0,-12);
                if(r.Y<2)r.Y=2;
                balloons.Add(r);
                Brush bkg=spoken?Milk:(p.Move==4?Mint:Gold);
                if(spoken)dc.PushOpacity(Limit((p.Until-Time)*4,0,1));
                var shadow=r;shadow.Offset(0,2);
                dc.DrawRoundedRectangle(Shadow,null,shadow,11,11);
                dc.DrawRoundedRectangle(bkg,Edge,r,11,11);
                var tail=new StreamGeometry();
                double tip=Limit(p.Center,r.Left+14,r.Right-14);
                using(var g=tail.Open()){
                    g.BeginFigure(new Point(tip-6,r.Bottom-1),true,true);
                    g.LineTo(new Point(tip,r.Bottom+5),true,false);g.LineTo(new Point(tip+6,r.Bottom-1),true,false);
                }
                dc.DrawGeometry(bkg,null,tail);
                dc.DrawText(word,new Point(r.Left+11,r.Top+5.5));
                if(spoken)dc.Pop();
            }
            if(Arena)DrawFight(dc);
        }
    }
}
