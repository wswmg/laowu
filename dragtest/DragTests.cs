using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LaoWu {
 internal sealed partial class Stage {
    static int passed;
    static void Check(bool ok,string name){if(!ok)throw new Exception(name);passed++;}
    static bool Near(double a,double b){return Math.Abs(a-b)<.01;}
    void Size(double w,double h){
        Width=w;Height=h;Measure(new Size(w,h));Arrange(new Rect(0,0,w,h));UpdateLayout();
    }
    void Advance(int count){
        for(int i=0;i<count;i++)Step(Time+.033);
    }
    void Swipe(Cat c,double x,double y){
        BeginPointer(c,new Point(0,0));
        TrackDrag(new Point(x,-y));
        DragStep(c,Time+.033,.033);
        StopDrag();
        Advance(12);
    }
    public void VerifyDrag(){
        Check(Endpoints.Primary==""&&Endpoints.Backup==""&&Endpoints.Origin==""&&Endpoints.Mirror=="","empty bundled endpoints");
        Check(!Feed.Enabled&&new Profile().Url=="","offline and updates disabled");
        Check(Endpoints.Address("https://lobby.example.invalid")=="wss://lobby.example.invalid/ws","manual lobby");
        Check(Endpoints.Address("ws://127.0.0.1:8787/ws")=="ws://127.0.0.1:8787/ws","loopback");
        Check(Endpoints.Address("ws://lobby.example.invalid/ws")==null,"reject remote cleartext");
        Check(Endpoints.UpdateRoot("http://updates.example.invalid")==""&&Endpoints.UpdateRoot("https://example.invalid/?a=b")=="","reject invalid update origins");
        Size(1200,800);
        var a=new Player{id="a",name="A",skin=0};
        var b=new Player{id="b",name="B",skin=1};
        var d=new Player{id="d",name="D",skin=2};
        var list=new[]{a,b,d};
        UpdatePlayers("a",list);
        var c=Find("b");
        Check(c.Face.IsEmpty && c.Tag.IsEmpty,"no phantom hover before first render");
        double origin=c.Center;
        BeginPointer(c,new Point(80,40));
        TrackDrag(new Point(81,41));
        Check(!IsCarried(c)&&!c.Pinned&&Near(c.Center,origin),"threshold");
        StopDrag();
        BeginPointer(c,new Point(0,0));
        TrackDrag(new Point(30,-360));
        Check(IsCarried(c)&&DrawOrder().Last()==c&&c.Pose==47,"picked");
        for(int i=1;i<=6;i++){
            TrackDrag(new Point(30+i*28,-360));Time+=.033;
            Check(DragStep(c,Time,.033),"drag active");
        }
        Check(c.Angle>10&&c.Angle<32&&c.Pose==48,"swing right");
        for(int i=1;i<=9;i++){
            TrackDrag(new Point(198-i*28,-360));Time+=.033;DragStep(c,Time,.033);
        }
        Check(c.Angle< -8&&c.Angle> -32,"swing left");
        double x=c.X,y=c.Altitude;
        Check(Near(x,origin-54)&&Near(y,360),"grip coordinates");
        Say("b","测试气泡");
        Act("a",2,"b");
        Check(Find("a").Move==-1&&c.Words!=null,"gesture guard and chat");
        StopDrag();
        Check(!HasPointer&&c.Pinned&&DragAnimating,"released");
        Advance(4);
        Check(c.Pose==19,"landing crouch");
        Advance(8);
        Check(!DragAnimating&&Near(c.Angle,0)&&Near(c.Lift,0),"settled");
        Advance(3700);
        Check(Near(c.Center,x)&&Near(c.Altitude,y),"pinned 122 seconds");
        UpdatePlayers("a",new[]{b,d,a});
        Check(Near(c.Center,x)&&Near(c.Altitude,y),"roster reorder");
        Act("a",2,"b");
        Advance(28);
        Check(Near(Find("a").Altitude,c.Altitude)&&Near(c.Altitude,y/2),"paired alignment");
        Advance(230);
        Check(Near(c.Altitude,y)&&Near(Find("a").Altitude,0)&&Math.Abs(c.X-x)<1.1,"paired return");
        for(int m=0;m<6;m++) {
            var actor=Find("a");
            Swipe(actor,320-actor.X,580-actor.Altitude);
            double ax=actor.X,ay=actor.Altitude;
            Act(m%2==0?"a":"b",m,m%2==0?"b":"a");
            Advance(12);
            Check(c.Altitude>y&&c.Altitude<ay&&actor.Altitude<ay&&actor.Altitude>y,"dual approach "+m);
            Advance(11);
            Check(Near(c.Altitude,actor.Altitude)&&Near(c.Altitude,(ay+y)/2),"dual alignment "+m);
            Advance(230);
            Check(Near(c.X,x)&&Near(c.Altitude,y)&&Near(actor.X,ax)&&Near(actor.Altitude,ay),"dual return "+m);
        }
        Swipe(Find("a"),0,1000);
        Swipe(c,0,1000);
        Act("a",5,"b");Advance(25);
        Check(Near(c.Altitude,Find("a").Altitude)&&c.Altitude<=600,"both pinned at ceiling");
        Act("b",4,"");Advance(210);
        Check(Near(c.Altitude,670)&&Near(Find("a").Altitude,670),"solo override and recovery");
        Swipe(c,0,y-c.Altitude);
        b.combat=true;b.battle=new BattleState{active=true,hp=100,x=110,y=0};
        UpdatePlayers("a",list);
        Advance(20);
        Check(Arena&&!StartDrag(c,new Point(0,0))&&c.Altitude<2,"arena owns positions");
        b.battle.active=false;UpdatePlayers("a",list);Advance(2);
        Check(!Arena&&Near(c.Altitude,y)&&Near(c.X,x),"restore after battle");
        Swipe(c,3000,3000);
        Check(c.X==1148&&c.Altitude==670,"edge clamp");
        Size(700,430);Advance(12);
        Check(c.X<=648&&c.Altitude<=300,"resized");
        Swipe(c,-4000,-4000);
        Check(c.X==52&&c.Altitude==0,"bottom clamp");
        ResetPositions();
        Check(Cats.All(p=>!p.Pinned&&p.Altitude==0&&p.X==p.Home),"reset");
        BeginPointer(c,new Point());TrackDrag(new Point(87,-100));
        Advance(1);
        Check(!HasPointer,"capture loss");
        BeginPointer(c,new Point());TrackDrag(new Point(87,-100));
        UpdatePlayers("a",new[]{a,d});
        Check(!HasPointer&&Cats.Count==2,"friend disconnected");
        Swipe(Find("a"),46,160);
        double sx=Find("a").X;
        UpdatePlayers("l",new[]{new Player{id="l",name="L"}});
        Check(Near(Find("l").X,sx)&&Near(Find("l").Altitude,160),"self reconnected");
        var bitmap=new RenderTargetBitmap(700,430,96,96,PixelFormats.Pbgra32);
        bitmap.Render(this);
        var sample=new byte[4];bitmap.CopyPixels(new Int32Rect(10,10,1,1),sample,4,0);
        Check(sample[3]==0,"empty pixel transparent");
        Console.WriteLine("PASS "+passed+" drag, gesture, combat, release, layout and alpha checks");
    }
 }
 internal static class DragTests{
    [STAThread]public static int Main(){
        try{Art.Load();new Stage().VerifyDrag();return 0;}
        catch(Exception e){Console.WriteLine("FAIL "+e);return 1;}
    }
 }
}
