using System;
using System.Windows;
using System.Windows.Media;

namespace LaoWu {
    internal sealed partial class Stage {
        const int Push=27, Stretch=28, Tuck=29, Brake=30, PawUp=31, PawOut=32, Apex=33, Dive=34,
            Watch=35, Oh=36, Shout=37, Blink=38, LeftCheek=39, RightCheek=40, Surprise=41, Roll=42;
        static bool Calling(int k){return k==Call||k==Oh||k==Hiss||k==Shout||k==46||k==50;}
        static double PoseHeight(int pose){
            if(pose==47||pose==48)return 89;
            if(pose==10)return 43;
            if(pose==28)return 46;
            if(pose==42||pose==63||pose==64)return 54;
            if(pose==19||pose==26||pose==34)return 58;
            if(pose==Arch||pose==Apex||pose==Raise||pose==60)return 84;
            if(pose>=49)return pose==49?67:81;
            if(pose==37||pose==14||pose==31||pose==32)return 76;
            return pose==1||pose==8?65:69;
        }
        static string LocalLine(Cat p,double t) {
            if(p.Sequence!=null)return p.Caption;
            if(p.Move==0){
                if(p.Skin==6&&p.Pose==44)return "为什么……";
                if(p.Skin==8&&p.Pose==50)return "你也来赴宴？";
            }
            if(p.Move==4){
                if(p.Skin==9)return t<1.76?"啃啃啃":"回血 +1";
                if(p.Skin==10)return t<.77?"……":t<2.17?"这粮新鲜吗":"回血 +1";
            }
            if(p.Skin==6&&p.Move==5&&t<1.0)return "让一让！";
            if(p.Skin==7&&p.Move==2&&t<.49)return "我可以哈你吗";
            return p.Caption;
        }
        static void Run(Cat p,double t,bool sprint){
            if(!sprint){
                p.Pose=(int)(t*7)%2==0?1:(p.Skin>=6?0:8);
                p.Lift=1.9*Arc(t*7%1);return;
            }
            double u=t*3.08%1;
            p.Pose=u<.2?Push:u<.48?Stretch:u<.67?Dive:Tuck;
            p.Lift=6*Arc(u/.67)+3*Arc((u-.67)/.33);
        }
        // Opening, two displaced bites, a pause, then close. The two types of
        // sheet have different ordering; do not reuse the shocked face as a lick.
        static int ChewPose(Cat p,double u){
            if(u<0)return Watch;
            if(p.Skin==9){
                if(u<.12)return 43;
                if(u>.78)return u<.94?46:43;
                double bite=(u-.12)*5.4%1;
                return bite<.36?44:bite<.78?45:46;
            }
            if(p.Skin==10)return u<.21?43:u<.34?44:u<.69?45:u<.89?46:45;
            if(u>.89)return p.Skin==8?52:LeftCheek;
            if(u>.77)return p.Skin<6?40:41;
            double t=u*5.36%1;
            return p.Skin<6?(t<.25?39:t<.52?40:t<.69?38:39):
                (t<.3?39:t<.61?40:t<.77?41:39);
        }
        static void Standoff(Cat p,double t){
            double turn=(t+(p.Reply?.76:0))%1.52;
            int s=p.Skin;
            p.Offset=p.Dir*(8*Arc(turn/.78)-3*Arc((turn-.8)/.72));
            p.Pose=turn<.14?Watch:turn<.26?Oh:turn<.51?Shout:turn<.63?Oh:turn<.75?Blink:Watch;
            if(s==6){
                // Front paws planted. Hold the frown, muzzle toward camera, slow blink.
                p.Offset=0;
                p.Pose=turn<.27?43:turn<.55?Oh:turn<1.04?44:turn<1.21?Blink:43;
            }else if(s==7){
                p.Pose=turn<.20?Watch:turn<.28?Oh:turn<.63?Shout:turn<.73?Blink:Watch;
            }else if(s==8){
                p.Pose=t<.26?43:t<.57?49:t<.9?50:t<1.31?51:t<1.61?53:t<1.95?54:t<2.27?46:t<2.62?53:52;
                p.Offset=p.Dir*(7*Ease(t/.27)-7*Ease((t-1.28)/.22));
            }else if(s==11){
                p.Pose=turn<.22?43:turn<.37?44:turn<.65?46:turn<1.05?45:43;
                p.Offset=0;
            }else if(s==10&&turn>.8)p.Pose=38;
        }
        static void Triple(Cat p,double t){
            // Three distinct attacks on the syllable, with longer last hold.
            double q=t<.74?t:t<1.4?t-.74:t-1.4;
            int beat=t<.74?0:t<1.4?1:2;
            p.Pose=q<.09?Watch:q<.21?Oh:q<(beat==2?.63:.37)?Shout:q<(beat==2?.79:.46)?Oh:q<(beat==2?1:.57)?Blink:Watch;
            p.Offset=p.Dir*(4+beat*3)*Arc(q/(beat==2?.81:.48));
            if(p.Skin==11){
                p.Offset=0;
                p.Pose=q<.13?43:q<.27?44:q<(beat==2?.64:.39)?46:q<(beat==2?.88:.52)?45:43;
            }else if(p.Skin==8){
                p.Pose=t<.44?55:t<.74?56:t<1.14?51:t<1.4?56:t<2.13?50:52;
            }else if(p.Skin==6 && q>.35 && q<.62)p.Pose=44;
        }
        static void Animate(Cat p,double t)
        {
            p.Pose=0;
            if(p.Sequence!=null){
                int frame=(int)(p.Sequence.Length*t/(p.Finish-p.Start));
                p.Pose=p.Sequence[Math.Min(p.Sequence.Length-1,Math.Max(0,frame))];return;
            }
            int s=p.Skin,d=p.Dir;
            if(p.Move==0){Standoff(p,t);return;}
            if(p.Move==4){
                double delay=p.Reply?.42:0;
                p.Pose=ChewPose(p,(t-delay)/(2.55-delay));return;
            }
            if(p.Reply){
                switch(p.Move){
                    case 1:
                        if(t<.49)p.Pose=Watch;
                        else if(t<.86)p.Pose=s==8?61:Brake;
                        else Triple(p,(t-.86)*1.42);
                        p.Offset=-d*10*Arc((t-.34)/.68);break;
                    case 2:
                        Recoil(p,t-.72,23,32);
                        if(t>1.52)p.Pose=t<1.95?Shout:Watch;break;
                    case 3:
                        p.Pose=t<.34?Watch:t<.67?Brake:t<1.13?Arch:t<1.53?Bound:t<2.4?Arch:t<2.67?Shout:Watch;
                        if(s==8)p.Pose=t<.52?49:t<1?61:t<2.47?62:52;
                        p.Offset=-d*19*Ease((t-.48)/.29)*(1-Ease((t-2)/.8));
                        p.Lift=21*Arc((t-1.13)/.4);break;
                    case 5:Recoil(p,t-1.035,40,36);break;
                }return;
            }
            switch(p.Move){
                case 1:Triple(p,t);break;
                case 2:
                    p.Pose=t<.13?Coil:t<.26?Oh:t<.46?Shout:t<.63?PawUp:t<.71?Wind:t<.94?PawOut:t<1.14?Land:t<1.37?PawUp:t<1.76?Shout:Watch;
                    if(s==7)p.Pose=t<.34?43:t<.69?44:t<1.0?45:t<1.39?46:t<1.82?Shout:Watch;
                    if(s==8)p.Pose=t<.23?51:t<.44?57:t<.70?58:t<1.02?59:t<1.27?58:t<1.77?60:51;
                    p.Offset=d*(-9*Ease(t/.49)+44*Ease((t-.54)/.21)-35*Ease((t-.94)/.58));
                    p.Lift=(s==7?3:11)*Arc((t-.57)/.38);
                    p.Impact=(t-.72)/.33;break;
                case 3:
                    p.Pose=t<.15?Watch:t<.37?Coil:t<.7?Arch:t<.91?Tuck:t<1.37?Arch:t<1.56?Bound:t<1.96?Arch:t<2.14?Tuck:t<2.46?Arch:t<2.7?Shout:Watch;
                    if(s==11)p.Pose=t<.34?43:t<.55?44:t<.86?45:t<1.35?Arch:t<1.56?45:t<2.1?Arch:t<2.39?46:43;
                    if(s==8)p.Pose=t<.28?49:t<.7?61:t<1.1?Arch:t<1.41?61:t<2?Arch:t<2.58?61:52;
                    p.Lift=12*Arc((t-.3)/.32)+19*Arc((t-.7)/.32)+15*Arc((t-1.37)/.28)+9*Arc((t-1.96)/.27);
                    p.Offset=d*(-13*Ease((t-.3)/.27)+31*Ease((t-.7)/.32)-37*Ease((t-1.37)/.28)+28*Ease((t-1.96)/.27)-9*Ease((t-2.42)/.4));break;
                case 5:
                    p.Pose=t<.16?Watch:t<.45?Coil:t<.56?Push:t<.68?Raise:t<.9?Apex:t<.97?Tuck:t<1.035?Dive:t<1.43?Land:t<1.61?Coil:t<1.97?Shout:t<2.18?Blink:Watch;
                    if(s==6)p.Pose=t<.15?43:t<.47?45:t<1.04?46:t<1.83?45:t<2.26?44:43;
                    if(s==8)p.Pose=t<.39?57:t<.58?58:t<.91?60:t<1.04?59:t<1.78?64:t<2.26?60:51;
                    p.Lift=(s==6?23:39)*Arc((t-.46)/.575)+5*Arc((t-1.035)/.24);
                    p.Offset=d*(-13*Ease(t/.44)+45*Ease((t-.55)/.485)-32*Ease((t-1.47)/.7));
                    p.Impact=(t-1.035)/.58;break;
            }
        }
        static void Recoil(Cat p,double t,double height,double distance){
            bool heavy=height>=30;
            p.Pose=t<-.2?Watch:t<0?Blink:t<.16?Brake:t<.35?Tuck:t<(heavy?.85:.5)?Roll:t<(heavy?1.09:.71)?Coil:Watch;
            if(p.Skin==8)p.Pose=t<0?49:t<.2?61:t<(heavy?.92:.48)?63:t<(heavy?1.24:.69)?64:52;
            p.Lift=height*Arc(t/(heavy?.54:.43));
            p.Offset=-p.Dir*distance*Ease(t/.27)*(1-Ease((t-(heavy?.83:.4))/.46));
        }
    }
}
