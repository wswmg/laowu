using System;
using System.IO;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;

namespace LaoWu
{
    // Original EXE remains a working launcher. A signed, confirmed version lives
    // next to the previous build under this Windows user's local app data.
    internal static class Installed
    {
        internal static readonly string Root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LaoWuCommunity","updates-v1");
        internal static readonly string VersionText=Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
        internal static readonly Version Current=new Version(VersionText);
        internal static readonly string EntryDir=Environment.GetEnvironmentVariable("LAOWU_ENTRY_FOLDER") ??
            AppDomain.CurrentDomain.BaseDirectory;
        const string ReadyKey="LAOWU_UPGRADE_READY";
        static string SignalName=Environment.GetEnvironmentVariable(ReadyKey);
        internal static bool IsChild {get {return !String.IsNullOrEmpty(SignalName);}}
        internal static int Content;
        internal static byte[] Confirmed;
        internal static string FileAt(string name) {return Path.Combine(Root,name);}
        internal static string Executable(ReleaseData release)
        {
            return Path.Combine(FileAt("app-"+release.code.sha256),"老吴.exe");
        }
        internal static byte[] Read(string path,int max=131072)
        {
            using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                if(f.Length<1||f.Length>max)throw new InvalidDataException("缓存大小不符");
                var bytes=new byte[(int)f.Length];int pos=0;
                while(pos<bytes.Length){int n=f.Read(bytes,pos,bytes.Length-pos);if(n==0)throw new EndOfStreamException();pos+=n;}
                return bytes;
            }
        }
        internal static void Write(string path,byte[] bytes,bool keepPrevious=false)
        {
            var folder=Path.GetDirectoryName(path);
            Directory.CreateDirectory(folder);
            string part=Path.Combine(folder,".write-"+Guid.NewGuid().ToString("N"));
            try{
                using(var f=new FileStream(part,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {f.Write(bytes,0,bytes.Length);f.Flush(true);}
                if(File.Exists(path))File.Replace(part,path,keepPrevious?path+".previous":null);
                else File.Move(part,path);
            }finally{if(File.Exists(part))File.Delete(part);}
        }
        internal static void RestoreContent()
        {
            foreach(string pointer in new[]{"pack.json","pack.json.previous"})
            try
            {
                var release=Feed.Verify(Read(FileAt(pointer)));
                var bytes=Read(FileAt(release.pack.file),release.pack.bytes);
                Feed.Check(bytes,release.pack);
                LiveContent.Parse(bytes).Apply();
                Content=release.contentVersion;return;
            }catch(Exception){/* Corruption or a first start: fall back to the embedded set. */}
        }
        internal static bool Available(ReleaseData data)
        {
            try{
                var path=Executable(data);
                Feed.Check(Read(path,data.code.bytes),data.code);
                return AssemblyName.GetAssemblyName(path).Version.ToString(3)==data.version;
            }catch(Exception){return false;}
        }

        // Signal only after loading the real WPF window. No file passed on the
        // command line is ever trusted or executed.
        internal static void Ready()
        {
            if(!IsChild)return;
            var id=SignalName; SignalName=null;
            Environment.SetEnvironmentVariable(ReadyKey,null);
            if(!id.StartsWith(@"Local\LaoWuReady.",StringComparison.Ordinal))return;
            try{using(var ok=EventWaitHandle.OpenExisting(id))ok.Set();}
            catch(WaitHandleCannotBeOpenedException){}
        }

        internal static bool Launch(byte[] signed,bool remember)
        {
            ReleaseData r=Feed.Verify(signed);
            if(new Version(r.version)<=Current)return false;
            string path=Executable(r);
            string name=@"Local\LaoWuReady."+Guid.NewGuid().ToString("N");
            using(var ready=new EventWaitHandle(false,EventResetMode.ManualReset,name))
            using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                if(!Available(r))throw new InvalidDataException("版本校验失败");
                var args=new ProcessStartInfo(path){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(path)};
                args.EnvironmentVariables[ReadyKey]=name;
                args.EnvironmentVariables["LAOWU_ENTRY_FOLDER"]=EntryDir;
                using(var child=Process.Start(args))
                {
                    if(child==null)return false;
                    var clock=Stopwatch.StartNew();
                    while(!ready.WaitOne(150))
                    {
                        if(child.HasExited)return false;
                        // Don't interrupt a slow startup or a pending character picker.
                        // Without a ready signal the previous launcher is still selected.
                        if(clock.Elapsed.TotalSeconds>50)return true;
                    }
                    if(remember){
                        try{Write(FileAt("active.json"),signed,true);}
                        catch(Exception){MessageBox.Show("新版已打开，但无法保存下次启动的版本。请检查磁盘空间。","老吴");}
                    }
                    return true;
                }
            }
        }
        internal static bool LaunchApproved()
        {
            if(IsChild)return false;
            foreach(var pointer in new[]{"active.json","active.json.previous"})
            {
                try{
                    var signed=Read(FileAt(pointer));
                    if(new Version(Feed.Verify(signed).version)<=Current)return false;
                    if(Launch(signed,false)){
                        if(pointer=="active.json.previous"){
                            try{ Write(FileAt("active.json"),signed); }catch(Exception){}
                        }
                        return true;
                    }
                }catch(Exception){/* Keep this known-working version if verification fails. */}
            }
            return false;
        }
        internal static void FinishRestart()
        {
            if(Confirmed==null)return;
            try{if(Launch(Confirmed,true))return;}catch(Exception){}
            MessageBox.Show("新版没有正常启动，正在恢复上一个版本。","老吴更新",MessageBoxButton.OK,MessageBoxImage.Information);
            var info=new ProcessStartInfo(Assembly.GetExecutingAssembly().Location){UseShellExecute=false};
            info.EnvironmentVariables.Remove(ReadyKey);
            info.EnvironmentVariables["LAOWU_ENTRY_FOLDER"]=EntryDir;
            Process.Start(info);
        }
    }

    internal sealed class UpdateManager : IDisposable
    {
        internal sealed class Prepared
        {
            internal byte[] Signed;
            internal ReleaseData Data;
            internal LiveContent Changes;
            internal bool NewCode;
            internal string Error;
        }
        readonly CancellationTokenSource stop=new CancellationTokenSource();
        readonly DispatcherTimer poll=new DispatcherTimer(DispatcherPriority.Background);
        readonly Action refresh;
        readonly Action<string> note;
        readonly Func<bool> busy,offline;
        readonly Func<ReleaseData,bool> confirm;
        readonly Action close;
        bool running,report,disposed;
        Prepared staged;
        string declined="";
        public UpdateManager(Func<bool> occupied,Func<bool> local,Action repaint,Action<string> say,Func<ReleaseData,bool> prompt,Action restart)
        {
            busy=occupied;offline=local;refresh=repaint;note=say;confirm=prompt;close=restart;
            poll.Interval=TimeSpan.FromSeconds(5);
            poll.Tick+=delegate{poll.Interval=TimeSpan.FromMinutes(10);if(!offline())Check(false);};
            poll.Start();
        }
        public string Label
        {
            get{
                if(staged!=null)return "重启更新到 v"+staged.Data.version+"…";
                return running?"正在检查更新…":"检查更新   v"+Installed.VersionText;
            }
        }
        internal static async Task<Prepared> Prepare(CancellationToken token)
        {
            var signed=await Feed.Manifest(token).ConfigureAwait(false);
            var release=Feed.Verify(signed);
            var result=new Prepared{Signed=signed,Data=release};
            if(release.contentVersion>Installed.Content)
            {
                try{
                    var pack=await Feed.Download(release.pack,token).ConfigureAwait(false);
                    var changes=LiveContent.Parse(pack);
                    token.ThrowIfCancellationRequested();
                    Installed.Write(Installed.FileAt(release.pack.file),pack);
                    Installed.Write(Installed.FileAt("pack.json"),signed,true);
                    result.Changes=changes;
                }catch(OperationCanceledException){throw;}
                catch(Exception){result.Error="资源未通过检查，继续使用原有素材";}
            }
            if(new Version(release.version)>Installed.Current) {
            try
            {
                if(!Installed.Available(release)){
                    byte[] code=await Feed.Download(release.code,token).ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    Installed.Write(Installed.Executable(release),code);
                }
                if(!Installed.Available(release))throw new InvalidDataException("新版程序与签名信息不匹配。");
                result.NewCode=true;
            }
            catch(OperationCanceledException){throw;}
            catch(Exception){
                if(result.Changes==null)throw;
                result.Error="资源已更新，程序稍后重试";
            }
            }
            return result;
        }
        public async void Check(bool manual)
        {
            if(disposed)return;
            if(manual && staged!=null && !running){Offer();return;}
            report|=manual;
            if(running){if(manual)note("正在检查更新…");return;}
            running=true;
            if(manual)note("正在检查更新…");
            try{
                var token=stop.Token;
                var result=await Task.Run(()=>Prepare(token),token);
                while(!disposed&&busy())await Task.Delay(400,token);
                if(disposed)return;
                if(result.Changes!=null && result.Data.contentVersion>Installed.Content)
                {
                    result.Changes.Apply();
                    Installed.Content=result.Data.contentVersion;
                    refresh();
                }
                if(result.NewCode){
                    staged=result;
                    if(declined!=result.Data.version||report)Offer();
                }
                else if(report)note(result.Error??("已是最新版本  v"+Installed.VersionText+" · 资源 "+Installed.Content));
                poll.Interval=TimeSpan.FromMinutes(result.Error==null?10:2);
            }catch(OperationCanceledException){if(!disposed && report)note("检查更新超时，稍后重试");}
            catch(Exception e){
                if(!disposed){
                    poll.Interval=TimeSpan.FromMinutes(2);
                    if(report)note(e is InvalidDataException?"更新校验未通过，已保留原版本":"更新服务暂时不可用，稍后自动重试");
                }
            }finally{running=false;report=false;}
        }
        void Offer()
        {
            if(staged==null||disposed||busy())return;
            if(!confirm(staged.Data)){declined=staged.Data.version;return;}
            Installed.Confirmed=staged.Signed;
            close();
        }
        public void Dispose(){disposed=true;poll.Stop();stop.Cancel();}
    }
}
