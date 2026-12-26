using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace LaoWu
{
    internal sealed partial class Cat
    {
        public bool CanFight,Armed,Returning;
        public double WorldX,WorldY,Altitude,Escape,Chew,Howl,Hit,Cast,NextHit,Gain,Rest,
            RunX,RunY,RunTime,DamageEnd,DamageValue,LastStep,WalkUntil;
        public int HP=100,Attack=-1,StartHP;
        public double StrikeX,StrikeY;
    }

    internal sealed partial class Stage
    {
        public bool Arena {get;private set;}
        public bool Controls,FocusedPad;
        public string Target="";
        public string Tip="";
        public double TipUntil;
        public Action<int> PressPad;
        public Action<Cat> Selected;
        readonly Rect[] buttons=new Rect[11];
        static readonly string[] keys={"0 嚼糖","1 快爪","2 ↓","3 哈气","4 ←","5 换猫","6 →","7 突进","8 ↑","9 撼地","退出"};
        static readonly Brush Sky=B(113,209,249),Rose=B(255,119,98),Slate=B(50,51,60,243);
        public void Toast(string s,double seconds=1.7){Tip=s;TipUntil=Time+seconds;InvalidateVisual();}
        bool PadClick(Point pt){
            if(!Controls||PressPad==null||!Arena)return false;
            for(int i=0;i<buttons.Length;i++)if(buttons[i].Contains(pt)){PressPad(i);return true;}
            return false;
        }
        public static double Distance(Cat a,Cat b){
            double x=b.WorldX-a.WorldX,y=b.WorldY-a.WorldY;return Math.Sqrt(x*x+y*y);
        }
        public Cat Enemy(bool cycle)
        {
            Cat a=Find(Me);if(a==null)return null;
            var group=Cats.Where(c=>c!=a&&c.CanFight&&c.Escape<=Time).ToList();
            var b=group.Find(c=>c.Id==Target);
            if(group.Count==0){Target="";return null;}
            if(b==null)b=group.OrderBy(c=>Distance(a,c)).First();
            else if(cycle)b=group[(group.IndexOf(b)+1)%group.Count];
            Target=b.Id;return b;
        }

        void SyncFight(Player[] players)
        {
            bool was=Arena;
            foreach(var member in players){
                if(member==null)continue;
                Cat c=Find(member.id);if(c==null)continue;
                var s=member.battle;
                c.CanFight=member.combat&&s!=null;
                if(!c.CanFight){
                    c.Armed=false;c.Escape=c.Chew=0;
                    c.WorldX=(Cats.IndexOf(c)+1)*1000.0/(Cats.Count+1);c.WorldY=0;continue;
                }
                bool eating=c.Chew>Time;
                if(s.active&&c.Armed&&s.flee==0&&(s.x!=c.WorldX||s.y!=c.WorldY)){
                    if(s.x!=c.WorldX)c.Dir=s.x>c.WorldX?1:-1;
                    c.WalkUntil=Time+.15;
                }
                if(s.flee>0 && c.Escape<=Time){
                    c.RunX=Limit((c.X-54)/Math.Max(1,ActualWidth-108),0,1);
                    c.RunY=Limit(c.Altitude/Math.Max(1,ActualHeight-190),0,1);
                    c.Attack=-1;c.Howl=c.Hit=0;c.RunTime=Time;
                }
                if(s.chew>0&&!eating){
                    c.Attack=-1;c.Howl=c.Hit=0;if(c.Rest<=Time)c.Rest=Time+2.2+s.chew*.001;
                    if(c.Move>=0)EndAction(c);
                    c.Gain=Time+1.8;
                    c.DamageValue=Math.Max(0,s.hp-c.HP);
                    c.DamageEnd=Time+.94;
                }
                c.Armed=s.active&&s.flee<=0;
                c.HP=c.StartHP=(int)Limit(s.hp,0,100);
                c.WorldX=Limit(s.x,0,1000);c.WorldY=Limit(s.y,0,600);
                c.Escape=s.flee<=0?0:Time+Math.Min(8,s.flee*.001);
                c.LastStep=Time;
                c.Chew=s.chew<=0?0:Time+Math.Min(1.8,s.chew*.001);
                c.NextHit=Time+Math.Min(1.5,Math.Max(0,s.swing)*.001);
                if(!c.Armed&&c.Escape<=Time)c.Attack=-1;
            }
            Arena=Cats.Any(p=>p.Armed||p.Escape>Time||p.Chew>Time);
            if(was!=Arena)ChangeArena();
            if(Arena)Enemy(false);
        }
        void ChangeArena()
        {
            foreach(var p in Cats){
                if(p.Move>=0)EndAction(p);
                if(Arena&&p.Notice){p.Words=null;p.Speech="";p.Notice=false;}
                p.Pose=0;p.Lift=p.Impact=p.Offset=p.Angle=0;
                p.Next=Time+3;
                if(!Arena){
                    p.X=p.Goal=p.Home;p.Altitude=0;p.Attack=-1;
                    p.Dir=p.Home>ActualWidth/2?-1:1;
                }
            }
            if(!Arena){Target="";Array.Clear(buttons,0,buttons.Length);}
        }
        public void Battle(Wire msg)
        {
            if(msg==null)return;
            if(msg.type=="error"){Toast(msg.message);return;}
            if(msg.players==null)return;
            SyncFight(msg.players);
            var a=Find(msg.id);var b=Find(msg.target);
            if(a!=null&&b!=null&&a!=b&&msg.action>0&&msg.action<=5&&msg.action!=4&&msg.damage>0){
                if(a.Move>=0)EndAction(a);
                if(b.Move>=0)EndAction(b);
                a.Cast=Time;a.Attack=msg.action;a.StrikeX=b.X;a.StrikeY=b.Altitude;
                a.Dir=a.WorldX<=b.WorldX?1:-1;b.Dir=-a.Dir;
                b.Hit=Time+.44;b.DamageEnd=Time+.89;b.DamageValue=-msg.damage;
                if(msg.hiss){
                    b.Howl=Time+.89;
                    if(b.Id==Me){Target=a.Id;Toast("连中三下，自动参战！点自己的猫接管小键盘",3);}
                }
            }
            InvalidateVisual();
        }
        bool AdvanceFight(double now)
        {
            if(!Arena)return false;
            foreach(var p in Cats){
                if(p.Escape>0){
                    if(now>=p.Escape){p.HP=100;p.Escape=p.Altitude=0;p.X=p.Home;}
                    else p.HP=(int)Limit(p.StartHP+(100-p.StartHP)*(now-p.LastStep)/Math.Max(.001,p.Escape-p.LastStep),p.StartHP,99);
                }
            }
            if(!Cats.Any(p=>p.Armed||p.Escape>now||p.Chew>now)){Arena=false;ChangeArena();}
            return true;
        }
        static double Bounce(double u){return 1-Math.Abs(1-u%2);}
        void FightStep(Cat p,double now,double dt)
        {
            double width=Math.Max(1,ActualWidth-112),height=Math.Max(1,ActualHeight-194);
            if(p.Escape>now){
                double t=now-p.RunTime;
                double phase=p.RunX+t*.72;
                p.Dir=phase%2<1?1:-1;p.X=56+width*Bounce(phase);
                p.Altitude=height*Bounce(p.RunY+t*1.13);
                Run(p,t,true);
                if(phase%1>.946)p.Pose=Brake;
                return;
            }
            double x=56+width*p.WorldX/1000,y=height*p.WorldY/600;
            // A small horizontal stagger keeps both faces visible at contact.
            foreach(var q in Cats)if(q!=p&&q.Escape<=now&&Math.Abs(q.WorldY-p.WorldY)*height/600<44){
                double dx=(p.WorldX-q.WorldX)*width/1000;
                if(Math.Abs(dx)<76)x+=(76-Math.Abs(dx))*.5*(dx==0?Math.Sign(Cats.IndexOf(p)-Cats.IndexOf(q)):Math.Sign(dx));
            }
            double f=1-Math.Exp(-24*dt);
            p.X+=(Limit(x,52,ActualWidth-52)-p.X)*f;
            p.Altitude+=(y-p.Altitude)*f;
            p.Pose=p.Armed?Stare:0;
            if(p.Chew>now){
                double t=Limit(1.8+now-p.Chew,0,1.8);
                p.Pose=ChewPose(p,t/1.8);return;
            }
            if(p.Howl>now){p.Pose=Hiss;p.Offset=-p.Dir*8*Arc((p.Howl-now)/.89);return;}
            if(p.Attack>=0){
                int a=p.Attack;
                double length=a==1?.42:a==2?.75:a==3?1.05:1.35;
                double t=(now-p.Cast)/length;
                if(t>=1)p.Attack=-1;
                else{
                    {
                        double reach=Limit((p.StrikeX-p.X)*p.Dir-72,0,Math.Max(0,ActualWidth*.34));
                        double dive=Ease((t-.09)/.21)*(1-Ease((t-.4)/.56));
                        p.Offset=p.Dir*reach*dive;
                        p.Lift+=(p.StrikeY-p.Altitude)*dive;
                    }
                    if(a==1)p.Pose=t<.22?PawUp:t<.59?PawOut:t<.81?Wind:Watch;
                    if(a==2)p.Pose=t<.1?Oh:t<.26?Shout:t<.35?PawUp:t<.6?PawOut:t<.74?Coil:t<.88?Shout:Watch;
                    if(a==3){p.Pose=t<.14?Arch:t<.29?Stretch:t<.44?PawOut:t<.63?Brake:t<.85?Arch:Watch;p.Lift+=17*Arc((t-.08)/.39);}
                    if(a==5){p.Pose=t<.08?Coil:t<.15?Push:t<.25?Apex:t<.32?Dive:t<.58?Land:t<.76?Shout:Watch;p.Lift+=34*Arc((t-.072)/.248);}
                    if(p.Skin==8)p.Pose=t<.13?57:t<.27?58:t<.49?59:t<.64?58:60;
                    if(p.Skin==7&&a==2)p.Pose=t<.17?43:t<.35?44:t<.61?45:46;
                    if(p.Skin==6&&a==5)p.Pose=t<.12?45:t<.32?46:t<.66?45:43;
                    p.Impact=(t-(a==5?.32:a==2?.35:a==3?.29:.22))/.36;
                    return;
                }
            }
            if(p.Hit>now){Recoil(p,.44+now-p.Hit,13,13);return;}
            if(p.Move>=0){Animate(p,Math.Max(0,now-p.Start));return;}
            if(p.WalkUntil>now || Math.Abs(x-p.X)>3 || Math.Abs(y-p.Altitude)>3){
                Run(p,now,true);
            }
        }
        void Accent(DrawingContext dc,Cat p,double x,double y,double w,double h)
        {
            int d=p.Dir;
            if(p.Pose==Hiss||p.Pose==Call||p.Pose==Shout){
                double a=x+d*w*.44,b=y-h*.63;
                for(int i=-1;i<=1;i++){
                    double len=10+(i==0?8:1)+Math.Sin(Time*32+i)*3;
                    var start=new Point(a+d*7,b+i*5);var end=new Point(a+d*len,b+i*12);
                    dc.DrawLine(new Pen(Dark,3.5),start,end);
                    dc.DrawLine(new Pen(p.Pose==Hiss?Gold:Milk,2),start,end);
                }
            }
            if(p.Pose==Bound||p.Pose==Arch){
                for(int i=-1;i<=1;i++){
                    double cx=x+i*9-d*w*.11,cy=y-h+3+Math.Abs(i)*3;
                    dc.DrawLine(new Pen(Dark,3.5),new Point(cx,cy),new Point(cx+4*i,cy-8));
                    dc.DrawLine(new Pen(Gold,2),new Point(cx,cy),new Point(cx+4*i,cy-8));
                }
            }
            if(p.Pose==Strike||p.Pose==PawOut||p.Pose==59||(p.Skin==6&&p.Pose==46)||p.Escape>Time){
                for(int i=0;i<3;i++){
                    double cx=x-d*w*.45,cy=y-h*(.3+i*.18);
                    dc.DrawLine(new Pen(i==1?Gold:Milk,2),new Point(cx,cy),new Point(cx-d*(i==1?21:12),cy+2));
                }
            }
        }
        void Health(DrawingContext dc,Cat p,Rect tag)
        {
            var c=p.Escape>Time?Sky:p.HP<=30?Rose:p.HP<=55?Gold:Mint;
            double span=tag.Width-33;
            var track=new Rect(tag.Left+7,tag.Top+22,span,4);
            dc.DrawRoundedRectangle(B(85,85,91),null,track,2,2);
            track.Width=span*p.HP*.01;dc.DrawRoundedRectangle(c,null,track,2,2);
            dc.DrawText(Text(p.HP.ToString(),9,c,true),new Point(tag.Right-23,tag.Top+16));
            if(Target==p.Id&&Find(Me)!=null&&Find(Me).Armed){
                dc.DrawRoundedRectangle(null,new Pen(Gold,1.6),tag,8,8);
            }
        }
        void Badge(DrawingContext dc,string text,double x,double y,Brush b)
        {
            var ft=Text(text,12,b,true);
            double width=Tw(ft)+16;
            var box=new Rect(Limit(x-width/2,3,ActualWidth-width-3),Math.Max(1,y),width,23);
            dc.DrawRoundedRectangle(Dark,LightEdge,box,9,9);
            dc.DrawText(ft,new Point(box.Left+8,box.Top+3));
        }
        void DrawFight(DrawingContext dc)
        {
            foreach(var p in Cats){
                double x=p.Face.X+p.Face.Width*.5;
                string status=p.Escape>Time?"无敌 · 回血":p.Chew>Time?"嚼嚼嚼":p.Howl>Time?"哈！参战":p.Attack==1?"快爪":p.Attack==2?"哈气！":p.Attack==3?"突进":p.Attack==5?"撼地掌":"";
                if(status!=""&&p.Words==null)
                    Badge(dc,status,x,p.Tag.Y-27,p.Escape>Time?Sky:p.Chew>Time?Mint:Gold);
                if(p.DamageEnd>Time&&p.DamageValue!=0)
                    Badge(dc,(p.DamageValue>0?"+":"")+p.DamageValue.ToString("0"),x-p.Dir*51,p.Face.Top+20-38*(1-(p.DamageEnd-Time)),p.DamageValue>0?Mint:Rose);
            }
            var me=Find(Me);
            Array.Clear(buttons,0,buttons.Length);
            if(!Controls||me==null)return;
            if(me.Armed){
                var foe=Enemy(false);
                string info=foe==null?"等待可对战的猫咪":("锁定 "+foe.Name+"   距离 "+Math.Round(Distance(me,foe)));
                string label=FocusedPad?"战斗中    "+info+"     4 6 8 2 移动    5 切换":"点自己的猫启用小键盘    "+info;
                int[] order={4,6,8,2,5,1,3,7,9,0,10};
                double step=Math.Min(60,(ActualWidth-30)/11),width=step*11+12;
                var panel=new Rect(Math.Round((ActualWidth-width)/2),9,width,66);
                dc.DrawRoundedRectangle(Dark,LightEdge,panel,14,14);
                var ft=Text(label,12,Milk,true);ft.MaxTextWidth=width-20;ft.MaxLineCount=1;
                dc.DrawText(ft,new Point(panel.Left+(panel.Width-Tw(ft))/2,16));
                for(int i=0;i<order.Length;i++){
                    int k=order[i];var r=new Rect(panel.Left+8+i*step,39,step-4,27);buttons[k]=r;
                    bool heal=k==0, move=i<5;
                    bool far=!move&&!heal&&k!=10&&(foe==null||Distance(me,foe)>(k==1?160:k==3?220:k==7?300:200));
                    var brush=move?Slate:heal?Mint:k==10?Rose:far?Gray:Gold;
                    double cool=heal?Math.Max(me.Rest,me.Chew)-Time:move||k==10?0:Math.Max(me.NextHit,me.Chew)-Time;
                    dc.DrawRoundedRectangle(brush,move?LightEdge:null,r,7,7);
                    if(cool>0)dc.DrawRoundedRectangle(B(43,34,33,105),null,new Rect(r.Left,r.Top,r.Width*Limit(cool/(heal?4.0:1.35),0,1),27),7,7);
                    var txt=Text(heal&&cool>0?cool.ToString("0.0")+"s":keys[k],step<48?10:12,move?Milk:Ink,true);
                    dc.DrawText(txt,new Point(r.X+(r.Width-Tw(txt))/2,r.Y+(r.Height-txt.Height)/2));
                }
            }
            if(TipUntil>Time)Badge(dc,Tip,ActualWidth/2,me.Armed?80:15,Gold);
        }
    }
}
