using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Interop;
using System.Reflection;
using Forms=System.Windows.Forms;

[assembly:AssemblyTitle("老吴")]
[assembly:AssemblyCompany("老吴")]
[assembly:AssemblyProduct("老吴 · 桌面猫咪")]
[assembly:AssemblyVersion("1.2.1.0")]
[assembly:AssemblyFileVersion("1.2.1.0")]

namespace LaoWu
{
    internal sealed class Profile
    {
        public static readonly string DefaultServer = Endpoints.Primary;
        static readonly string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LaoWuCommunity");
        static readonly string file=Path.Combine(dir,"profile.txt");
        public string Name="",Url=DefaultServer,Base=DefaultServer;
        public int Skin=2;
        public bool First=true;
        public void Read()
        {
            try{
                string server=Path.Combine(Installed.EntryDir,"server.txt");
                if(File.Exists(server))Base=Endpoints.Address(File.ReadAllText(server))??DefaultServer;
                Url=Base;
                if(!File.Exists(file))return;
                var rows=File.ReadAllLines(file);int k;
                if(rows.Length>=2 && !String.IsNullOrWhiteSpace(rows[0]) && rows[0].Length<=24 && int.TryParse(rows[1],out k) && k>=0&&k<=11){
                    Name=rows[0];Skin=k;First=false;
                    if(rows.Length>=4&&rows[2]==Base)Url=Endpoints.Address(rows[3])??Base;
                }
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
        public void Save(){
            try{Directory.CreateDirectory(dir);File.WriteAllLines(file,new[]{Name,Skin.ToString(),Base,Url});}
            catch(Exception){MessageBox.Show("这台电脑暂时无法保存角色。下次打开时可能需要重新选择。","老吴");}
        }
    }

    internal sealed partial class Desktop : Window
    {
        public readonly Stage stage=new Stage();
        readonly Profile settings;
        readonly Stopwatch clock=Stopwatch.StartNew();
        readonly DispatcherTimer timer;
        readonly Forms.NotifyIcon tray;
        Network network;
        UpdateManager updates;
        bool occupied,closed,showDemo;
        string state="local";
        double lastCheck;
        ContextMenu popup;

        public Desktop(Profile profile)
        {
            settings=profile;Title="老吴";
            WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;
            AllowsTransparency=true;Topmost=true;ShowInTaskbar=false;ShowActivated=false;
            Background=Brushes.Transparent;Content=stage;
            // An alpha-zero layered window lets clicks outside the visible sprites through.
            stage.Click=delegate(Cat c,bool right){if(right)Menu(c);else PromptChat();};
            WindowStartupLocation=WindowStartupLocation.Manual;
            BindPad();
            Fit();
            tray=new Forms.NotifyIcon{Text="老吴",Icon=System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location),Visible=true};
            tray.MouseClick+=delegate(object sender,Forms.MouseEventArgs e){
                Dispatcher.BeginInvoke(new Action(delegate{
                    if(!closed)Menu(stage.Find(stage.Me));
                }));
            };
            timer=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(33)};
            timer.Tick+=delegate{
                double now=clock.Elapsed.TotalSeconds;
                if(now-lastCheck>2){Fit();lastCheck=now;}
                stage.Step(now);
                BattleTick(now);
                var interval=stage.Arena||stage.DragAnimating||stage.Cats.Any(c=>c.Move>=0||c.Returning||Math.Abs(c.Goal-c.X)>1||c.Pose==1||c.Pose==8||(c.Words!=null&&c.Until-now<.35))?33:100;
                if(timer.Interval.TotalMilliseconds!=interval)timer.Interval=TimeSpan.FromMilliseconds(interval);
            };
            Loaded+=delegate{
                timer.Start();Connect();
                if(Feed.Enabled)updates=new UpdateManager(
                    ()=>occupied || stage.HasPointer || (popup!=null && popup.IsOpen),()=>state=="local",
                    ()=>stage.InvalidateVisual(),
                    s=>stage.Say(stage.Me,s,4.8,true),
                    r=>{occupied=true;try{return Dialogs.ConfirmUpdate(r,Art.Icons[Art.SafeSkin(settings.Skin)]);}finally{occupied=false;}},
                    Close);
                Dispatcher.BeginInvoke(new Action(Installed.Ready),DispatcherPriority.ApplicationIdle);
            };
            Deactivated+=delegate{stage.StopDrag();};
            Closed+=delegate{
                closed=true;stage.StopDrag();timer.Stop();if(updates!=null)updates.Dispose();if(network!=null)network.Dispose();
                tray.Visible=false;tray.Dispose();Application.Current.Shutdown();
            };
        }

        void Fit()
        {
            var area=SystemParameters.WorkArea;
            // Maintain one stable coordinate space throughout a grab. Unpainted
            // pixels stay alpha-zero for the desktop underneath.
            double height=area.Height;
            if(Width!=area.Width)Width=area.Width;if(Height!=height)Height=height;
            if(Left!=area.Left)Left=area.Left;if(Top!=area.Bottom-height)Top=area.Bottom-height;
        }
        void Local()
        {
            var list=new List<Player>();
            list.Add(new Player{id="local",name=settings.Name,skin=settings.Skin});
            if(showDemo)
            {
                list.Add(new Player{id="demo1",name="陪练 · 奶牛",skin=settings.Skin==3?4:3});
                list.Add(new Player{id="demo2",name="陪练 · 大橘",skin=settings.Skin==0?5:0});
            }
            stage.UpdatePlayers("local",practice.Sync(list.ToArray(),"local"));
        }
        void Connect()
        {
            if(network!=null){network.Dispose();network=null;}
            showDemo=false;practice=new Practice();hasCombat=false;
            Local();
            if(string.IsNullOrEmpty(settings.Url)){
                State("local");stage.Say("local","离线试玩 · 拖动猫咪，右键叫来陪练",5,true);return;
            }
            State("connecting");
            network=new Network(Dispatcher,Receive,State);
            network.Start(settings.Url,settings.Name,settings.Skin);
        }
        void State(string next)
        {
            if(closed)return;
            if(next!="online" && stage.Me!="local")Local();
            if(next=="online"&&state!="online")stage.Say(stage.Me,"已上线 · 拖动摆放，双击聊天，右键互动",4.5,true);
            if(next=="offline"&&state!="offline")stage.Say(stage.Me,"连接中断，正在重试",3.6);
            state=stage.Status=next;
            TrayText();stage.InvalidateVisual();
        }
        string StatusText()
        {
            switch(state){
                case "online":return (network!=null&&network.ConnectedUrl==Backup?"备用入口   ":"大厅在线   ")+stage.Cats.Count+" 人";
                case "connecting":return "正在连接大厅";
                case "offline":return "已断线 · 自动重连中";
                default:return "离线试玩";
            }
        }
        void TrayText(){tray.Text="老吴  ·  "+StatusText();}
        void Receive(Wire m)
        {
            if(closed)return;
            switch(m.type)
            {
                case "welcome":hasCombat=m.combat;stage.UpdatePlayers(m.id,m.players);TrayText();break;
                case "roster":stage.UpdatePlayers(stage.Me,m.players);TrayText();break;
                case "chat":stage.Say(m.id,m.text);break;
                case "act":stage.Act(m.id,m.action,m.target);break;
                case "battle":stage.Battle(m);break;
                case "error":Feedback(m.message);break;
            }
        }

        void PromptChat()
        {
            if(occupied||closed)return;
            occupied=true;
            try{
                string s=Dialogs.Chat(settings.Name,Art.Icons[Art.SafeSkin(settings.Skin)],state=="local");
                if(!String.IsNullOrWhiteSpace(s)){
                    if(state=="online" && network!=null)network.Chat(s);
                    else if(state=="local")stage.Say(stage.Me,s);
                    else stage.Say(stage.Me,"未发送 · 正在重连大厅");
                }
            }finally{occupied=false;}
        }
        void Pick()
        {
            if(occupied)return;occupied=true;
            try{
                if(Dialogs.Pick(ref settings.Name,ref settings.Skin,Art.Icons,Art.Titles,false)){
                    settings.Save();
                    if(network!=null)network.Join(settings.Name,settings.Skin);
                    if(state!="online")Local();
                }
            }finally{occupied=false;}
        }
        static readonly string Backup=Endpoints.Backup;
        void Diagnose()
        {
            if(occupied)return;
            occupied=true;
            try{ Connectivity.Show(network==null?settings.Url:network.ConnectedUrl); }
            finally{occupied=false;}
        }
        void ChangeServer()
        {
            if(occupied)return;occupied=true;
            try{
                string v=Dialogs.Server(settings.Url);
                if(v!=null){settings.Url=v;settings.Save();Connect();}
            }finally{occupied=false;}
        }
        void InvokeMove(int m,string target)
        {
            var c=stage.Find(target);
            if(target!=""&&c==null){stage.Say(stage.Me,"这只猫已经下线了");return;}
            if(Self!=null&&Self.Armed&&m>=2&&m<=5){
                if(m!=4&&c!=null&&(!c.CanFight||c.Escape>stage.Time)){Feedback("这只猫暂时不能被攻击");return;}
                if(c!=null)stage.Target=c.Id;
                TakePad();DoKey(m==2?3:m==3?7:m==4?0:9);return;
            }
            if(state=="online" && network!=null)network.Act(m,target);
            else if(state=="local")stage.Act(stage.Me,m,target);
            else stage.Say(stage.Me,"未发送 · 正在连接大厅");
        }

        static MenuItem Item(ItemsControl parent,string title,Action act,ImageSource img=null)
        {
            var item=new MenuItem{Header=new TextBlock{Text=title,Margin=new Thickness(3,3,12,3)},Foreground=Brushes.Black};
            if(img!=null)item.Icon=new Image{Source=img,Width=16,Height=16,Stretch=Stretch.Uniform};
            if(act!=null)item.Click+=delegate(object sender,RoutedEventArgs e){
                e.Handled=true;
                item.Dispatcher.BeginInvoke(act,DispatcherPriority.Input);
            };
            parent.Items.Add(item);return item;
        }
        void ActionsFor(ItemsControl menu,string target)
        {
            for(int i=0;i<Art.Moves.Length;i++)
            {
                int n=i;
                Item(menu,Art.Moves[n],delegate{InvokeMove(n,target);},Art.Frames[Art.SafeSkin(settings.Skin),Art.MovePose(n)]);
            }
        }
        void Menu(Cat clicked)
        {
            if(occupied||closed)return;
            stage.StopDrag();
            if(popup!=null&&popup.IsOpen){popup.IsOpen=false;return;}
            string target=clicked==null||clicked.Id==stage.Me?"":clicked.Id;
            var menu=new ContextMenu{
                FontFamily=new FontFamily("Microsoft YaHei UI"),FontSize=13,
                BorderThickness=new Thickness(1),Padding=new Thickness(3),MinWidth=214,
                Background=new SolidColorBrush(Color.FromRgb(255,253,248)),Placement=PlacementMode.MousePoint,
                HasDropShadow=true,StaysOpen=false
            };
            popup=menu;stage.Hold=true;
            var head=new MenuItem{IsEnabled=false,
                Header=new TextBlock{Text=StatusText(),Margin=new Thickness(2,4,0,4),
                Foreground=new SolidColorBrush(Color.FromRgb(155,62,29)),FontWeight=FontWeights.Bold}};
            menu.Items.Add(head);
            Item(menu,"复位所有猫咪",delegate{stage.ResetPositions();}).ToolTip="回到默认位置。战斗中的猫咪会在结束后归位。";
            if(clicked!=null){
            BattleMenu(menu,clicked);
            Item(menu,state=="local"?"试发气泡":"发消息给大家",PromptChat,Art.Icons[Art.SafeSkin(settings.Skin)]);
            menu.Items.Add(new Separator());
            if(target=="")
            {
                if(stage.Cats.Count>1)
                {
                    var others=Item(menu,"选择互动对象",null);
                    foreach(var c in stage.Cats.Where(x=>x.Id!=stage.Me))
                    {
                        var other=Item(others,c.Name,null,Art.Icons[Art.SafeSkin(c.Skin)]);ActionsFor(other,c.Id);
                    }
                }
                ActionsFor(menu,"");
            }
            else
            {
                Item(menu,"对「"+clicked.Name+"」互动",null,Art.Icons[Art.SafeSkin(clicked.Skin)]).IsEnabled=false;
                ActionsFor(menu,target);
            }
            }
            menu.Items.Add(new Separator());
            Item(menu,"换猫 / 改名",Pick);
            if(state=="local")Item(menu,showDemo?"送走陪练":"叫来两只陪练",delegate{showDemo=!showDemo;Local();});
            if(state!="online"&&state!="local") Item(menu,"立即重连",Connect);
            var more=Item(menu,"大厅设置",null);
            if(settings.Url.StartsWith("wss://"))Item(more,"连接检测",Diagnose);
            if(Backup!=""&&settings.Url!=Backup)Item(more,"使用备用入口",delegate{settings.Url=Backup;settings.Save();Connect();});
            Item(more,"修改大厅地址",ChangeServer);
            if(settings.Url!="")Item(more,"离线试玩",delegate{settings.Url="";settings.Save();Connect();});
            if(settings.Base!=""&&settings.Url!=settings.Base)Item(more,"返回默认大厅",delegate{
                settings.Url=settings.Base;
                settings.Save();Connect();
            });
            if(updates!=null)Item(menu,updates.Label,delegate{updates.Check(true);});
            Item(menu,"退出老吴",Close);
            menu.Closed+=delegate{stage.Hold=false;};
            menu.PlacementTarget=stage;
            menu.IsOpen=true;
        }
    }

    internal static class Startup
    {
        [STAThread]
        public static void Main(string[] args)
        {
            try
            {
                if(Feed.Enabled && Installed.LaunchApproved())return;
                bool fresh;
                using(Mutex mutex=new Mutex(true,"Local\\LaoWu.Community.Main.1",out fresh))
                {
                    if(!fresh){if(!Installed.IsChild)MessageBox.Show("老吴已经在运行。若要更换程序版本，请先右键原来的猫，选择「退出老吴」。","老吴");return;}
                    var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
                    Art.Load();if(Feed.Enabled)Installed.RestoreContent();var profile=new Profile();profile.Read();

                    if(profile.First)
                    {
                        if(!Dialogs.Pick(ref profile.Name,ref profile.Skin,Art.Icons,Art.Titles,true))return;
                        profile.Save();
                    }
                    var desktop=new Desktop(profile);
                    app.MainWindow=desktop;
                    app.Run(desktop);
                    GC.KeepAlive(mutex);
                }
                Installed.FinishRestart();
            }catch(Exception e){if(!Installed.IsChild)MessageBox.Show("无法启动老吴。"+Environment.NewLine+e.Message,"老吴");}
        }
    }
}
