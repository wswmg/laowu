using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using LaoWu;

internal static class FeedTest
{
    static int passed;
    static RSACryptoServiceProvider testKey;
    static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
    static byte[] Bytes(string s) { return Encoding.UTF8.GetBytes(s); }
    static void Assert(bool ok, string label)
    {
        if(!ok) throw new Exception(label);
        Console.WriteLine("PASS " + label);
        passed++;
    }
    static void Reject(Action f, string label)
    {
        try { f(); } catch (Exception e) {
            if(!(e is InvalidDataException || e is ArgumentException || e is FormatException ||
                 e is OperationCanceledException || e is InvalidOperationException)) throw;
            Assert(true,label); return;
        }
        throw new Exception("Accepted: "+label);
    }
    static byte[] Envelope(byte[] payload, byte[] signature)
    {
        return Bytes(Json.Serialize(new { payload=Convert.ToBase64String(payload),
            signature=Convert.ToBase64String(signature) }));
    }
    static byte[] Sign(byte[] bytes)
    {
        return testKey.SignData(bytes,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
    }
    static ReleaseData Signed(string json)
    {
        var payload=Bytes(json);
        return Feed.Verify(Envelope(payload,Sign(payload)));
    }
    static Artifact Make(byte[] data,bool app)
    {
        using(var sha=SHA256.Create()){
            var hex=BitConverter.ToString(sha.ComputeHash(data)).Replace("-","").ToLowerInvariant();
            return new Artifact{ file=(app?"app-":"pack-")+hex+(app?".bin":".zip"),
                                 bytes=data.Length, sha256=hex };
        }
    }

    sealed class Stub : HttpMessageHandler
    {
        public int Calls;
        public string File;
        public Func<int,HttpResponseMessage> Next;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var count=++Calls;
            string origin=count==2?"https://mirror.example.invalid/":"https://updates.example.invalid/";
            if(req.RequestUri.AbsoluteUri!=origin+File||
               req.Method!=HttpMethod.Get || req.Headers.Authorization!=null || req.Headers.Contains("Cookie") ||
               req.Headers.AcceptEncoding.ToString()!="identity")
                throw new Exception("request");
            if(File=="release.json" && (!req.Headers.CacheControl.NoCache || !req.Headers.CacheControl.NoStore))
                throw new Exception("cache");
            return Task.FromResult(Next(count));
        }
    }
    sealed class UnknownLength : MemoryStream
    {
        public UnknownLength(byte[] bytes) : base(bytes) {}
        public override bool CanSeek { get { return false; } }
    }
    sealed class StalledStream : MemoryStream
    {
        readonly TaskCompletionSource<int> wait = new TaskCompletionSource<int>();
        public override bool CanSeek { get { return false; } }
        public override Task<int> ReadAsync(byte[] buffer,int offset,int count,CancellationToken token)
        {
            // Emulate a Framework stream ignoring cancellation until disposed.
            return wait.Task;
        }
        protected override void Dispose(bool disposing)
        {
            wait.TrySetCanceled();
            base.Dispose(disposing);
        }
    }
    static HttpResponseMessage Response(byte[] data)
    {
        return new HttpResponseMessage(HttpStatusCode.OK) {
            Content=new StreamContent(new UnknownLength(data))
        };
    }
    static byte[] Request(Stub stub, Artifact item, CancellationToken token)
    {
        // Inject only the local fake HTTP transport. Never open a network socket.
        using(var client=new HttpClient(stub)) {
            var method=typeof(Feed).GetMethod("Request",BindingFlags.Static|BindingFlags.NonPublic);
            return ((Task<byte[]>)method.Invoke(null,new object[]{client,item,token})).GetAwaiter().GetResult();
        }
    }
    static int Main()
    {
        try {
            var options=new CspParameters(24){Flags=CspProviderFlags.CreateEphemeralKey};
            using(testKey=new RSACryptoServiceProvider(options)){
                testKey.FromXmlString(Console.ReadLine().TrimStart('\ufeff'));
                Run();
            }
            Console.WriteLine("Passed "+passed+" checks");
            return 0;
        } catch(Exception e) { Console.WriteLine(e);return 1; }
    }
    static void Run()
    {
        var data=Bytes("binary test");
        var zip=Bytes("pack test");
        var app=Make(data,true);
        var pack=Make(zip,false);
        string json="  "+Json.Serialize(new {schema=1,version="1.1.0",notes="中文更改",code=app,
                                              contentVersion=1,pack=pack})+"\r\n";
        var release=Signed(json);
        Assert(release.version=="1.1.0"&&release.notes=="中文更改"&&release.contentVersion==1,"UTF8 signed exact bytes");
        Feed.Check(data,release.code);
        Feed.Check(zip,release.pack);
        Assert(true,"signed file sizes and both SHA-256 values");
        var plain=Bytes(json);
        var sig=Sign(plain);
        Reject(()=>Feed.Verify(Envelope(Bytes(json.Trim()),sig)),"changed whitespace");
        Reject(()=>Feed.Verify(Envelope(Bytes(json.Replace("1.1.0","1.1.1")),sig)),"changed payload");
        sig[5]^=1;
        Reject(()=>Feed.Verify(Envelope(plain,sig)),"changed signature");
        Reject(()=>Feed.Verify(Envelope(plain,new byte[256])),"wrong signature length");
        Reject(()=>Feed.Verify(Bytes("{\"signature\":\"x\",\"payload\":\"?\"}")),"bad base64");
        Reject(()=>Feed.Verify(new byte[131073]),"envelope byte limit");
        Reject(()=>Feed.Verify(new byte[]{0xFF}),"invalid UTF8");
        Reject(()=>Signed(json.Replace("\"schema\":1","\"schema\":2")),"unsupported schema");
        Reject(()=>Signed(json.Replace("\"contentVersion\":1","\"contentVersion\":0")),"content 0");
        Reject(()=>Signed(json.Replace("\"contentVersion\":1","\"contentVersion\":2147483648")),"content overflow");
        Reject(()=>Signed(json.Replace("\"contentVersion\":1","\"contentVersion\":\"1\"")),"content quoted int");
        foreach(var v in new[]{"1.1","1.2.3.4","-1.1.0","1.01.0","1.0.0 ","1.2.3-beta","1.2.2147483648"})
            Reject(()=>Signed(json.Replace("1.1.0",v)),"version "+v);
        Assert(Signed(json.Replace("1.1.0","0.0.0")).version=="0.0.0","version zero");
        Assert(Signed(json.Replace("\"contentVersion\":1","\"contentVersion\":2147483647")).contentVersion==int.MaxValue,"content max");
        foreach(var file in new[]{"../"+app.file,"https://example.invalid/a",app.file+"?abc",app.file+"#x",
                                 "pack-"+app.sha256+".zip","app-"+pack.sha256+".bin"})
            Reject(()=>Signed(json.Replace(app.file,file)),"untrusted path or role");
        Reject(()=>Signed(json.Replace(app.sha256,app.sha256.ToUpperInvariant())),"digest case");
        Reject(()=>Signed(json.Replace("\"bytes\":11","\"bytes\":25165825")),"file over 24 MiB");
        Reject(()=>Signed(json.Replace("\"bytes\":11","\"bytes\":0")),"empty file");
        Reject(()=>Feed.Check(new byte[data.Length],app),"wrong hash");
        Reject(()=>Feed.Check(new byte[data.Length+1],app),"wrong size");
        var none=CancellationToken.None;
        var cancelled=new CancellationToken(true);
        Reject(()=>Feed.Download(app,cancelled).GetAwaiter().GetResult(),"cancel download without I/O");
        Reject(()=>Feed.Manifest(cancelled).GetAwaiter().GetResult(),"cancel manifest without I/O");
        var maker=typeof(Feed).GetMethod("CreateClient",BindingFlags.Static|BindingFlags.NonPublic);
        using(var c=(HttpClient)maker.Invoke(null,null)) Assert(c!=null,"Framework HTTP/TLS handler construction");
        var envelope=Envelope(plain,Sign(plain));
        var stub=new Stub{File="release.json",Next=n=>n==1?new HttpResponseMessage(HttpStatusCode.ServiceUnavailable):Response(envelope)};
        Assert(Feed.Verify(Request(stub,null,none)).version=="1.1.0"&&stub.Calls==2,"503 -> fixed mirror, no-cache, signed manifest");
        stub=new Stub{File="release.json",Next=n=>n==1?new HttpResponseMessage(HttpStatusCode.Forbidden):Response(Envelope(plain,sig))};
        Reject(()=>Feed.Verify(Request(stub,null,none)),"reject modified signature from mirror");
        stub=new Stub{File=app.file,Next=n=>{
            if(n==1) throw new HttpRequestException("simulated offline");
            return Response(data);
        }};
        Feed.Check(Request(stub,app,none),app);
        Assert(stub.Calls==2,"network error -> mirror, same app path and digest");
        stub=new Stub{File=pack.file,Next=n=>n==1?new HttpResponseMessage(HttpStatusCode.GatewayTimeout):Response(new byte[zip.Length])};
        Reject(()=>Feed.Check(Request(stub,pack,none),pack),"reject mirror pack with wrong digest");
        stub=new Stub{File=pack.file,Next=n=>n<3?new HttpResponseMessage(HttpStatusCode.BadGateway):Response(zip)};
        Feed.Check(Request(stub,pack,none),pack);
        Assert(stub.Calls==3,"primary then mirror then primary only");
        stub=new Stub{File=app.file,Next=n=>Response(data)};
        Feed.Check(Request(stub,app,none),app);
        Assert(stub.Calls==1,"chunked file exactly at cap");
        stub=new Stub{File=app.file,Next=n=>Response(new byte[data.Length+1])};
        Reject(()=>Request(stub,app,none),"chunked file too long");
        Assert(stub.Calls==1,"no retries for invalid length");
        stub=new Stub{File=app.file,Next=n=>Response(new byte[data.Length-1])};
        Reject(()=>Request(stub,app,none),"truncated file");
        stub=new Stub{File=app.file,Next=n=>{
            var r=Response(data);r.Content.Headers.ContentLength=long.MaxValue;return r;
        }};
        Reject(()=>Request(stub,app,none),"advertised content length larger than allowed");
        stub=new Stub{File=app.file,Next=n=>{
            var r=Response(data);r.Content.Headers.ContentEncoding.Add("gzip");return r;
        }};
        Reject(()=>Request(stub,app,none),"unexpected compressed body");
        stub=new Stub{File="release.json",Next=n=>Response(new byte[131073])};
        Reject(()=>Request(stub,null,none),"oversized chunked manifest");
        stub=new Stub{File="release.json",Next=n=>new HttpResponseMessage(HttpStatusCode.Redirect)};
        Reject(()=>Request(stub,null,none),"reject redirect");
        Assert(stub.Calls==1,"no requests after 302");
        stub=new Stub{File="release.json",Next=n=>new HttpResponseMessage(HttpStatusCode.GatewayTimeout)};
        using(var cancel=new CancellationTokenSource(125)){
            Reject(()=>Request(stub,null,cancel.Token),"cancel between retries");
            Assert(stub.Calls==1,"only initial request before cancellation");
        }
        stub=new Stub{File="release.json",Next=n=>new HttpResponseMessage(HttpStatusCode.OK){
            Content=new StreamContent(new StalledStream())}};
        using(var cancel=new CancellationTokenSource(125)){
            Reject(()=>Request(stub,null,cancel.Token),"cancel stalled streaming read");
            Assert(stub.Calls==1,"no retry after cancellation during read");
        }
    }
}
