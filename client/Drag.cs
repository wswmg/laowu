using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;

namespace LaoWu
{
    internal sealed partial class Cat
    {
        // Local view coordinates only. No position changes are sent to the server.
        internal bool Pinned,PairHeight;
        internal double PinX,PinY,FromY,ToY,DropAngle,DropLift,LandingUntil;
    }

    internal sealed partial class Stage
    {
        private Cat pointer;
        private bool carried,wasFighting;
        private Point press;
        private double originalX,originalY,grabTime,swing,swingSpeed,sampledX;
        private const double Landing=.35;
        internal bool HasPointer {get{return pointer!=null;}}
        internal bool DragAnimating {get{return HasPointer||Cats.Any(c=>c.LandingUntil>Time);}}
        internal bool IsCarried(Cat p){return carried&&p!=null&&pointer==p;}
        private IEnumerable<Cat> DrawOrder()
        {
            if(!carried)return Cats;
            return Cats.Where(c=>c!=pointer).Concat(new[]{pointer});
        }

        private void BindDrag()
        {
            MouseMove+=delegate(object sender,MouseEventArgs e){
                if(!HasPointer)return;
                if(Arena||Hold||e.LeftButton!=MouseButtonState.Pressed||!IsMouseCaptured)StopDrag();
                else TrackDrag(e.GetPosition(this));
                e.Handled=true;
            };
            MouseUp+=delegate(object sender,MouseButtonEventArgs e){
                if(e.ChangedButton!=MouseButton.Left||!HasPointer)return;
                if(carried&&!Arena)TrackDrag(e.GetPosition(this));
                StopDrag();e.Handled=true;
            };
            LostMouseCapture+=delegate{if(HasPointer&&!IsMouseCaptured)StopDrag();};
            Unloaded+=delegate{StopDrag();};
        }

        private bool StartDrag(Cat cat,Point at)
        {
            if(Arena||Hold||cat==null||!Cats.Contains(cat))return false;
            StopDrag();
            if(!CaptureMouse())return false;
            BeginPointer(cat,at);
            return true;
        }
        private void BeginPointer(Cat cat,Point at)
        {
            pointer=cat;
            press=at;
            originalX=cat.Center;
            originalY=cat.Altitude+cat.Lift;
        }
        private double ClampX(double x)
        {
            double pad=Math.Min(52,ActualWidth*.5);
            return Limit(x,pad,ActualWidth-pad);
        }
        private double ClampY(double y)
        {
            // Leave room for the head, the name tag and the lifted pose.
            return Limit(y,0,Math.Max(0,ActualHeight-130));
        }
        private void TrackDrag(Point at)
        {
            Cat c=pointer;
            if(c==null)return;
            Vector delta=at-press;
            if(!carried)
            {
                if(Math.Abs(delta.X)<SystemParameters.MinimumHorizontalDragDistance&&
                   Math.Abs(delta.Y)<SystemParameters.MinimumVerticalDragDistance)return;
                foreach(var p in Cats)
                    if(p.Move>=0&&(p==c||p.Other==c.Id))EndAction(p);
                carried=true;
                grabTime=Time;
                sampledX=originalX;
                swing=swingSpeed=0;
                c.Move=-1;c.Other=null;c.Returning=false;c.PairHeight=false;
                c.Pinned=true;c.LandingUntil=0;c.RestUntil=0;
                c.Offset=c.Lift=c.Angle=c.Impact=0;c.Pose=47;
                Cursor=Cursors.Hand;
            }
            c.X=c.Home=c.Goal=c.PinX=ClampX(originalX+delta.X);
            c.Altitude=c.PinY=ClampY(originalY-delta.Y);
            InvalidateVisual();
        }

        internal void StopDrag()
        {
            Cat cat=pointer;
            if(cat==null)return;
            bool drop=carried;
            // Clear first: ReleaseMouseCapture may synchronously re-enter here.
            pointer=null;carried=false;
            if(IsMouseCaptured)ReleaseMouseCapture();
            if(!drop)return;
            ClearValue(CursorProperty);
            if(!Arena&&Cats.Contains(cat)){
                cat.DropAngle=cat.Angle;
                cat.DropLift=Math.Max(6,cat.Lift);
                cat.LandingUntil=Time+Landing;
                cat.Next=Time+4;
            }
            InvalidateVisual();
        }

        private void SyncDrag(Cat previous)
        {
            if(HasPointer&&!Cats.Contains(pointer))StopDrag();
            // A reconnect replaces the local placeholder with a new player id.
            var me=Find(Me);
            if(previous==null||!previous.Pinned||me==null||me==previous||me.Pinned)return;
            me.Pinned=true;me.PinX=previous.PinX;me.PinY=previous.PinY;
            PlacePinned(me,true);
        }
        private bool PlacePinned(Cat c,bool reset)
        {
            if(!c.Pinned)return false;
            if(ActualWidth>0)c.Home=c.PinX=ClampX(c.PinX);
            if(ActualHeight>0)c.PinY=ClampY(c.PinY);
            if(!Arena&&(reset||c.X<0||IsCarried(c))){
                c.X=c.Goal=c.Home;c.Altitude=c.PinY;
            }
            return true;
        }
        internal void ResetPositions()
        {
            StopDrag();
            foreach(var c in Cats){
                c.Pinned=c.PairHeight=false;c.LandingUntil=0;
                if(Arena)continue;
                if(c.Move>=0)EndAction(c);
                c.Returning=false;c.Altitude=c.Offset=c.Lift=c.Angle=c.Impact=0;
                c.Pose=0;c.RestUntil=0;c.Next=Time+4;
            }
            LayoutHomes(true);
            InvalidateVisual();
        }

        private bool UpdateDrag(double now)
        {
            // Capture loss can accompany a modal window, display change or a
            // switch to another program. A lost button-up never traps input.
            if(HasPointer&&(Arena||Hold||!IsMouseCaptured||Mouse.LeftButton!=MouseButtonState.Pressed))StopDrag();
            if(wasFighting==Arena)return false;
            wasFighting=Arena;
            foreach(var c in Cats){
                c.PairHeight=false;c.LandingUntil=0;
                if(!Arena&&c.Pinned)PlacePinned(c,true);
            }
            return true;
        }
        private void AlignGesture(Cat p,Cat actor,Cat other)
        {
            p.LandingUntil=0;
            if(Arena)return;
            if(other==null||!(actor.Pinned||other.Pinned)){
                if(p.PairHeight){p.PairHeight=false;p.Altitude=p.Pinned?p.PinY:0;}
                return;
            }
            p.FromY=p.Altitude;
            // Reserve headroom for a leap if both cats are parked near the top.
            p.ToY=Math.Min((actor.Altitude+other.Altitude)*.5,Math.Max(0,ActualHeight-200));
            p.PairHeight=true;
        }
        private bool DragStep(Cat p,double now,double dt)
        {
            if(IsCarried(p))
            {
                // A damped pendulum trails pointer velocity. Integrating in short
                // substeps keeps direction changes smooth on a delayed frame.
                double age=now-grabTime;
                double target=Limit((p.X-sampledX)/Math.Max(.012,dt)*.036,-24,24);
                sampledX=p.X;
                for(double left=dt;left>0;left-=.01){
                    double h=Math.Min(.01,left);
                    swingSpeed+=((target-swing)*172-swingSpeed*8.8)*h;
                    swing=Limit(swing+swingSpeed*h,-30,30);
                }
                p.Pose=Math.Abs(swing)>13||age%.74>.52?48:47;
                p.Angle=swing+Math.Sin(age*4)*1.4;
                p.Lift=9*Ease(age/.11)+Math.Sin(age*6.7)*2.1;
                p.Altitude=p.PinY;p.X=p.PinX;
                return true;
            }
            if(p.Move>=0)
            {
                if(p.PairHeight)p.Altitude=p.FromY+(p.ToY-p.FromY)*Ease((now-p.Start+.64)/.64);
                return false;
            }
            if(p.PairHeight){
                double home=p.Pinned?p.PinY:0;
                p.Altitude+=(home-p.Altitude)*(1-Math.Exp(-11*dt));
                if(Math.Abs(p.Altitude-home)<.45){p.Altitude=home;p.PairHeight=false;}
                InvalidateVisual();
            }
            if(!p.Pinned)return false;
            if(!p.PairHeight)p.Altitude=p.PinY;
            if(p.LandingUntil>now){
                double t=now-p.LandingUntil+Landing;
                p.Angle=p.DropAngle*(1-Ease(t/.11));
                p.Lift=t<.10?p.DropLift*(1-Ease(t/.10)):Math.Max(0,Math.Sin((t-.10)*Math.PI/.22)*3.6);
                p.Pose=t<.09?47:t<.25?19:0;
                return true;
            }
            // Leave normal resting and speech logic intact but never wander
            // away from the chosen spot, even after a roster change.
            p.LandingUntil=0;
            if(!p.Returning)p.X=p.Goal=p.PinX;
            else p.Goal=p.PinX;
            if(now>=p.Next&&!Hold&&p.Words==null){
                p.IdlePose=random.Next(2)==0?9:10;
                p.RestUntil=now+(p.IdlePose==9?2.7:6.5);p.Next=p.RestUntil+5+random.NextDouble()*5;
            }
            return false;
        }
    }
}
