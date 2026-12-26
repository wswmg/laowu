using System;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;

namespace LaoWu
{
    internal sealed partial class Desktop
    {
        Practice practice=new Practice();
        bool hasCombat,large;
        double nextMotion;
        Cat Self {get{return stage.Find(stage.Me);}}
        void Feedback(string s)
        {
            if(stage.Arena)stage.Toast(s);
            else stage.Say(stage.Me,s,3,true);
        }
        void TakePad(){
            if(closed||occupied)return;
            Activate();stage.Focus();Keyboard.Focus(stage);
        }
        void BindPad()
        {
            stage.Focusable=true;stage.Controls=true;
            stage.Selected=delegate(Cat cat){
                Cat self=Self;
                if(self==null||!self.Armed)return;
                TakePad();
                if(cat==self)return;
                if(!cat.CanFight){Feedback("对方需要更新到 1.2.0 才能对战");return;}
                if(cat.Escape>stage.Time){Feedback("它正在无敌回血");return;}
                stage.Target=cat.Id;Feedback("已锁定 "+cat.Name);
            };
            stage.PressPad=delegate(int k){TakePad();DoKey(k);};
            PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
                if(!CanInput())return;
                Key key=e.Key;
                int k=key>=Key.NumPad0&&key<=Key.NumPad9?(int)key-(int)Key.NumPad0:
                      key>=Key.D0&&key<=Key.D9?(int)key-(int)Key.D0:
                      key==Key.Escape?10:key==Key.Left?4:key==Key.Right?6:key==Key.Up?8:key==Key.Down?2:-1;
                if(k<0)return;
                e.Handled=true;
                if(!e.IsRepeat)DoKey(k);
            };
        }
        bool CanInput(){
            return !closed&&IsActive&&IsKeyboardFocusWithin&&!occupied&&!stage.Hold&&
                Self!=null&&Self.Armed&&Keyboard.Modifiers==ModifierKeys.None;
        }
        static bool Down(Key n,Key num,Key arrow){
            return Keyboard.IsKeyDown(n)||Keyboard.IsKeyDown(num)||Keyboard.IsKeyDown(arrow);
        }
        void BattleTick(double now)
        {
            if(large!=stage.Arena){large=stage.Arena;Fit();}
            stage.FocusedPad=CanInput();
            if(state=="local"&&(stage.Arena||large))stage.Battle(practice.Tick(now));
            if(!stage.FocusedPad||now<nextMotion)return;
            int dx=(Down(Key.NumPad6,Key.D6,Key.Right)?1:0)-(Down(Key.NumPad4,Key.D4,Key.Left)?1:0);
            int dy=(Down(Key.NumPad8,Key.D8,Key.Up)?1:0)-(Down(Key.NumPad2,Key.D2,Key.Down)?1:0);
            if(dx!=0||dy!=0)Motion(dx,dy);
        }
        void SendBattle(string op,int action=-1,string target="",int dx=0,int dy=0)
        {
            if(state=="online"&&network!=null&&hasCombat)network.Battle(op,action,target,dx,dy);
            else if(state=="local"){
                Wire w=practice.Command(op,action,target,dx,dy,stage.Time);
                if(w!=null&&w.type=="error")Feedback(w.message);else stage.Battle(w);
            }
            else Feedback(state=="online"?"当前大厅还没开启对战":"请等大厅连上再试");
        }
        void ToggleFight(bool on)
        {
            if(on){
                if(state=="local"&&!showDemo){showDemo=true;Local();}
                TakePad();
            }
            SendBattle(on?"on":"off");
        }
        void Motion(int dx,int dy)
        {
            if(stage.Time+.001<nextMotion)return;
            nextMotion=stage.Time+.096;SendBattle("move",-1,"",dx,dy);
        }
        void DoKey(int k)
        {
            Cat self=Self;
            if(self==null||!self.Armed)return;
            if(k==10){ToggleFight(false);return;}
            if(k==5){stage.Enemy(true);return;}
            if(k==4||k==6||k==2||k==8){Motion(k==4?-1:k==6?1:0,k==2?-1:k==8?1:0);return;}
            if(k==0){SendBattle("hit",4,self.Id);return;}
            var target=stage.Enemy(false);
            if(target==null){Feedback("没有可攻击的猫，请等朋友上线或回血结束");return;}
            int action=k==1?1:k==3?2:k==7?3:5;
            SendBattle("hit",action,target.Id);
        }
        void BattleMenu(ItemsControl parent,Cat clicked)
        {
            Cat me=Self;if(me==null)return;
            if(me.Escape>stage.Time){Item(parent,"无敌回血中 · 暂时脱战",null).IsEnabled=false;return;}
            if(!me.Armed){
                Item(parent,state=="local"?"开启战斗形态 · 召唤陪练":"开启战斗形态",delegate{ToggleFight(true);},Art.Image(me.Skin,14));
                return;
            }
            Item(parent,"退出战斗形态    Esc",delegate{ToggleFight(false);});
            if(clicked!=me&&clicked.CanFight&&clicked.Escape<=stage.Time){
                Item(parent,"锁定「"+clicked.Name+"」",delegate{stage.Target=clicked.Id;TakePad();});
            }
            var menu=Item(parent,"战斗招式",null);
            int[] keys={1,3,7,9,0};
            string[] labels={"快爪    1","哈气强化普攻    3","棘背龙突进    7","撼地掌    9","嚼口香糖回血    0"};
            for(int i=0;i<keys.Length;i++){
                int key=keys[i];
                Item(menu,labels[i],delegate{
                    if(key!=0&&clicked!=me&&(!clicked.CanFight||clicked.Escape>stage.Time)){Feedback("这只猫暂时不能被攻击");return;}
                    TakePad();if(clicked!=me)stage.Target=clicked.Id;DoKey(key);
                });
            }
            Item(parent,"接管小键盘",TakePad);
        }
    }
}
