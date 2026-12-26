using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LaoWu;

#if PARENT
[assembly: AssemblyVersion("1.0.0.0")]
#elif OLDER
[assembly: AssemblyVersion("1.1.0.0")]
#elif NEWER
[assembly: AssemblyVersion("1.2.0.0")]
#else
#error Test build mode required
#endif

namespace LaoWu
{
    internal sealed class IsolatedTransport : HttpMessageHandler
    {
        internal static readonly Dictionary<string, byte[]> Store=new Dictionary<string, byte[]>();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            byte[] bytes;
            if(!Store.TryGetValue(request.RequestUri.AbsolutePath.Substring(1),out bytes))
                throw new InvalidDataException("Unexpected request");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(bytes)});
        }
    }
}

internal static class Harness
{
    static readonly DirectoryInfo Sandbox=Directory.GetParent(Installed.Root);
    static string Cache(string file){return Installed.FileAt(file);}
    static string Marker(string scenario,string version){return Cache(scenario+"-"+version+".start");}
    static string MutexName(){return @"Local\LaoWuUpgradeTest."+Sandbox.Name;}

    [STAThread] static int Main(string[] args)
    {
        try{
            if(!Sandbox.Name.StartsWith("case-") || Sandbox.Parent.Name!="upgradetest" ||
               !String.Equals(Sandbox.FullName,Path.GetFullPath(Installed.EntryDir).TrimEnd('\\'),StringComparison.OrdinalIgnoreCase))
                throw new Exception("Sandbox guard");
#if PARENT
            if(Installed.IsChild)throw new Exception("Test launcher unexpectedly nested");
            using(Key=new RSACryptoServiceProvider(new CspParameters(24){Flags=CspProviderFlags.CreateEphemeralKey})){
                Key.FromXmlString(Console.ReadLine().TrimStart('\ufeff'));
                Tests(args.Length==1&&args[0]=="slow");
            }
            return 0;
#else
            if(!Installed.IsChild || Installed.LaunchApproved())return 70;
            bool fresh;
            using(var own=new Mutex(true,MutexName(),out fresh)){
                if(!fresh)return 71;
                var id=File.ReadAllText(Cache("mode"));
                var mark=Marker(id,Installed.VersionText);
                Installed.Write(mark,Encoding.UTF8.GetBytes(Process.GetCurrentProcess().Id.ToString()));
                if(id.StartsWith("fail") && Installed.VersionText=="1.2.0")return 9;
                if(id=="hold"&&!SpinWait.SpinUntil(()=>File.Exists(Cache("go")),9000))return 10;
                if(id=="slow")Thread.Sleep(51500);
                Installed.Ready();
                if(Installed.IsChild)return 11;
                return 0;
            }
#endif
        }catch(Exception e){Console.WriteLine(e);return 1;}
    }
#if PARENT
    static readonly JavaScriptSerializer Json=new JavaScriptSerializer();
    static RSACryptoServiceProvider Key;
    static int Count;
    static string Active {get{return Cache("active.json");}}
    const string Old="1.1.0", New="1.2.0";
    static void Mode(string mode){File.WriteAllText(Cache("mode"),mode);}
    static bool ActiveIs(byte[] signed){return File.Exists(Active)&&Installed.Read(Active).SequenceEqual(signed);}
    static void Check(bool ok,string test)
    {
        if(!ok)throw new Exception("FAIL "+test);
        Console.WriteLine("PASS "+test);Count++;
    }
    static bool Rejected(Action test)
    {
        try{test();return false;}
        catch(InvalidDataException){return true;}
        catch(CryptographicException){return true;}
    }
    static void WaitChild(string scenario,string version)
    {
        var path=Marker(scenario,version);
        if(!File.Exists(path))throw new Exception("Missing child "+scenario);
        int pid=int.Parse(File.ReadAllText(path));
        try{using(var child=Process.GetProcessById(pid)){
            if(!child.WaitForExit(5000))throw new Exception("Test child still active");
        }}catch(ArgumentException){/* already exited */}
    }
    static Artifact Put(byte[] file,bool app)
    {
        using(var alg=SHA256.Create()){
            var hash=BitConverter.ToString(alg.ComputeHash(file)).Replace("-","").ToLowerInvariant();
            string path=(app?"app-":"pack-")+hash+(app?".bin":".zip");
            IsolatedTransport.Store[path]=file;
            return new Artifact{bytes=file.Length,file=path,sha256=hash};
        }
    }
    static byte[] Sign(string version,Artifact code,Artifact pack,bool mutate=false)
    {
        var payload=Encoding.UTF8.GetBytes(Json.Serialize(new ReleaseData{version=version,schema=1,notes="本地升级测试",
            code=code,pack=pack,contentVersion=2}));
        var sig=Key.SignData(payload,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
        if(mutate)sig[0]^=1;
        return Encoding.UTF8.GetBytes(Json.Serialize(new{payload=Convert.ToBase64String(payload),signature=Convert.ToBase64String(sig)}));
    }
    static byte[] DummyPack()
    {
        var embedded=new Art.Bundle(new string[6],new string[6],new string[6]);
        var pixel=BitmapSource.Create(1,1,96,96,PixelFormats.Pbgra32,null,new byte[4],4);
        pixel.Freeze();
        for(int s=0;s<6;s++)for(int p=0;p<11;p++)embedded.Frames[s,p]=pixel;
        typeof(Art).GetProperty("Embedded",BindingFlags.NonPublic|BindingFlags.Static).SetValue(null,embedded,null);
        Art.Current=embedded;
        var body=Json.Serialize(new{
            titles=Enumerable.Range(0,6).Select(n=>"测试"+n).ToArray(),
            moves=Enumerable.Range(0,6).Select(n=>new{title="动作"+n,caption="台词"+n}).ToArray(),
            chat=new{@base=3,perChar=.1,min=3,max=8},wander=new{min=5,max=10}});
        using(var target=new MemoryStream()){
            using(var zip=new ZipArchive(target,ZipArchiveMode.Create,true,Encoding.UTF8))
            using(var entry=zip.CreateEntry("config.json").Open()){
                var bytes=Encoding.UTF8.GetBytes(body);entry.Write(bytes,0,bytes.Length);
            }
            return target.ToArray();
        }
    }
    static void Offer(byte[] current,byte[] staged)
    {
        var ui=Dispatcher.CurrentDispatcher;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(ui));
        bool before=true,accept=false;
        int prompted=0,refreshed=0,closed=0;
        string note="";
        var frame=new DispatcherFrame();
        var timeout=new DispatcherTimer{Interval=TimeSpan.FromSeconds(7)};
        timeout.Tick+=delegate{frame.Continue=false;};
        Mode("prompt");
        using(var manager=new UpdateManager(()=>false,()=>true,()=>refreshed++,s=>note=s,r=>{
            prompted++;frame.Continue=false;
            before&=r.version==New && Installed.Available(r) && ActiveIs(current) &&
                Installed.Confirmed==null && !File.Exists(Marker("prompt",New));
            return accept;
        },()=>closed++)){
            timeout.Start();
            manager.Check(true);
            Dispatcher.PushFrame(frame);timeout.Stop();
            Check(before&&prompted==1,"staged, no activation before prompt ("+note+")");
            Check(ActiveIs(current)&&closed==0&&Installed.Confirmed==null,"decline keeps previous executable selected");
            Check(refreshed==1&&Installed.Content==2&&Art.Titles[0]=="测试0","signed resource hot update independent of executable approval");
            accept=true;
            manager.Check(true);
            Check(before&&prompted==2&&closed==1&&Installed.Confirmed.SequenceEqual(staged)&&ActiveIs(current)&&
                !File.Exists(Marker("prompt",New)),"approval only requests restart, does not launch or persist yet");
        }
    }
    static void Tests(bool slow)
    {
        Directory.CreateDirectory(Installed.Root);
        Console.WriteLine("Isolated parent "+Installed.VersionText);
        var prior=File.ReadAllBytes(Path.Combine(Sandbox.FullName,"OLDER.exe"));
        var next=File.ReadAllBytes(Path.Combine(Sandbox.FullName,"NEWER.exe"));
        var pack=Put(DummyPack(),false);
        var app1=Put(prior,true);var app2=Put(next,true);
        var old=Sign(Old,app1,pack);var good=Sign(New,app2,pack);
        var bad=Sign(New,app2,pack,true);
        var v1=Feed.Verify(old);var v2=Feed.Verify(good);
        var path=Installed.Executable(v2);
        Check(v1.version==Old&&v2.version==New&&Installed.VersionText=="1.0.0","Feed.Verify both signed manifests");
        Check(Rejected(()=>Feed.Verify(bad)) && Rejected(()=>Installed.Launch(bad,true)),"tampered signature rejected");
        Check(!Installed.LaunchApproved()&&!File.Exists(Active),"no approved version on first start");
        Check(!Installed.Launch(Sign("1.0.0",app1,pack),true),"same version skipped");
        Check(!Installed.Launch(Sign("0.9.0",app1,pack),true),"older version skipped");
        Installed.Write(Installed.Executable(v1),prior);
        Mode("seed");
        Check(Installed.Launch(old,true)&&ActiveIs(old),"approved old executable started, ready and saved");
        WaitChild("seed",Old);
        IsolatedTransport.Store["release.json"]=bad;
        Check(Rejected(()=>UpdateManager.Prepare(CancellationToken.None).GetAwaiter().GetResult())&&
            !File.Exists(path)&&ActiveIs(old),"tampered manifest never staged");
        IsolatedTransport.Store["release.json"]=good;
        Offer(old,good);
        Installed.Content=0;
        Installed.RestoreContent();
        Check(Installed.Content==2,"restore verified config ZIP from disk");
        var wrong=(byte[])next.Clone();wrong[100]^=1;
        Installed.Write(path,wrong);
        Check(!Installed.Available(v2)&&Rejected(()=>Installed.Launch(good,true))&&ActiveIs(old),"modified cached executable rejected");
        Installed.Write(path,next);
        Check(Rejected(()=>Installed.Launch(Sign("1.9.0",app2,pack),true))&&ActiveIs(old),"assembly and signed version mismatch rejected");
        Mode("fail");
        Check(!Installed.Launch(good,true)&&ActiveIs(old),"early exit without ready preserves active version");
        WaitChild("fail",New);
        Mode("hold");
        var delayed=Task.Run(()=>Installed.Launch(Installed.Confirmed,true));
        bool childStarted=SpinWait.SpinUntil(()=>File.Exists(Marker("hold",New)),6000);
        Check(childStarted&&!delayed.IsCompleted&&ActiveIs(old),"actually running, still waiting for child readiness");
        File.WriteAllText(Cache("go"),"ready");
        Check(delayed.GetAwaiter().GetResult()&&ActiveIs(good)&&Installed.Read(Active+".previous").SequenceEqual(old),
            "ready then atomically switch active and retain previous");
        WaitChild("hold",New);
        Mode("normal");
        Check(Installed.LaunchApproved()&&ActiveIs(good),"normal approved launcher path");
        WaitChild("normal",New);
        Mode("failApproved");
        Check(Installed.LaunchApproved()&&ActiveIs(old),"approved child exits early, earlier approval starts and is restored");
        WaitChild("failApproved",New);WaitChild("failApproved",Old);
        Installed.Write(Active,bad);
        Mode("tamper");
        Check(Installed.LaunchApproved()&&!File.Exists(Marker("tamper",New)),"corrupt active signature falls back to previous");
        WaitChild("tamper",Old);
        Installed.Write(Active,good);
        Installed.Write(path,wrong);
        Mode("damaged");
        Check(Installed.LaunchApproved()&&!File.Exists(Marker("damaged",New)),"corrupt cached app falls back to previous");
        WaitChild("damaged",Old);
        Installed.Write(path,next);
        Installed.Write(Active,bad);Installed.Write(Active+".previous",bad);
        Check(!Installed.LaunchApproved(),"both approvals invalid, keep bundled launcher");
        Installed.Write(Active,old);
        if(slow){
            Mode("slow");
            var clock=Stopwatch.StartNew();
            bool status=Installed.Launch(good,true);
            Console.WriteLine("Slow launch result="+status+" elapsed="+clock.Elapsed+" active="+Feed.Verify(Installed.Read(Active)).version);
            WaitChild("slow",New);
            Check(ActiveIs(old),"late ready cannot overwrite prior approval");
        }
        Check(!Directory.EnumerateFiles(Installed.Root,".write-*",SearchOption.AllDirectories).Any(),"no partial writes");
        Console.WriteLine("PASS "+Count+" checks");
    }
#endif
}
