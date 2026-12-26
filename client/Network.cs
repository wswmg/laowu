using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Threading;

namespace LaoWu
{
    internal sealed class BattleState
    {
        public bool active { get; set; }
        public int hp { get; set; }
        public double x { get; set; }
        public double y { get; set; }
        public int flee { get; set; }
        public int chew { get; set; }
        public string focus { get; set; }
        public int swing { get; set; }

        public BattleState() { hp = 100; focus = ""; }
    }

    internal sealed class Player
    {
        public string id { get; set; }
        public string name { get; set; }
        public int skin { get; set; }
        public bool combat { get; set; }
        public BattleState battle { get; set; }
    }

    internal sealed class Wire
    {
        public string type { get; set; }
        public string id { get; set; }
        public string text { get; set; }
        public string target { get; set; }
        public string message { get; set; }
        public int action { get; set; }
        public bool combat { get; set; }
        public int damage { get; set; }
        public bool hiss { get; set; }
        public Player[] players { get; set; }
    }

    internal sealed class Network : IDisposable
    {
        private const int PingMs = 25000;
        private static readonly string Primary = Endpoints.Primary;
        private static readonly string Alternate = Endpoints.Backup;
        private const int LastAction = 11;
        private const int MaxMessage = 65536;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        private readonly object gate = new object();
        private readonly Dispatcher ui;
        private readonly Action<Wire> onMessage;
        private readonly Action<string> onState;
        private readonly CancellationTokenSource stop = new CancellationTokenSource();
        private bool started, disposed;
        private int generation;
        private object profile;
        private Session active;
        private string connectedUrl = "";

        internal string ConnectedUrl
        {
            get { lock (gate) return connectedUrl; }
        }

        // A fresh queue per connection prevents old chats and gestures being replayed.
        private sealed class Session
        {
            public readonly Queue<object> Queue = new Queue<object>();
            public readonly SemaphoreSlim Ready = new SemaphoreSlim(0);
            public bool Welcomed, CanBattle;

            // The caller holds gate. An unresponsive socket must not grow an unlimited queue.
            public void Put(object item)
            {
                if (Queue.Count >= 128) return;
                Queue.Enqueue(item);
                Ready.Release();
            }
        }

        public Network(Dispatcher ui, Action<Wire> onMessage, Action<string> onState)
        {
            this.ui = ui;
            this.onMessage = onMessage;
            this.onState = onState;
        }

        public void Start(string url, string name, int skin)
        {
            lock (gate)
            {
                if (started || disposed) return;
                started = true;
                connectedUrl = url ?? "";
                profile = new { type = "join", name = name, skin = skin, protocol = 2, combat = true, skins = 12 };
            }
            Task.Run(() => Run(url));
        }

        public void Join(string name, int skin)
        {
            lock (gate)
            {
                if (disposed) return;
                profile = new { type = "join", name = name, skin = skin, protocol = 2, combat = true, skins = 12 };
                if (active != null) active.Put(profile);
            }
        }

        public void Chat(string text)
        {
            Send(new { type = "chat", text = text });
        }

        public void Act(int action, string target)
        {
            if (action >= 0 && action <= LastAction)
                Send(new { type = "act", action = action, target = target ?? "" });
        }

        public void Battle(string op, int action, string target, int dx, int dy)
        {
            if (op != "on" && op != "off" && op != "move" && op != "hit") return;
            if (op == "hit" && (action < 1 || action > 5)) return;
            if (op == "move" && (dx < -1 || dx > 1 || dy < -1 || dy > 1 || (dx == 0 && dy == 0))) return;
            lock (gate)
            {
                if (disposed || active == null || !active.Welcomed || !active.CanBattle) return;
                // Do not queue stale movement behind a slow transport or crowd out chat.
                if (op == "move" && active.Queue.Count >= 2) return;
                active.Put(new { type = "battle", op = op, action = action, target = target ?? "", dx = dx, dy = dy });
            }
        }

        private void Send(object item)
        {
            lock (gate)
            {
                if (!disposed && active != null && active.Welcomed) active.Put(item);
            }
        }

        private bool Current(int epoch)
        {
            lock (gate) return !disposed && epoch == generation;
        }

        private void Post(int epoch, Wire message, string state)
        {
            if (!Current(epoch) || ui.HasShutdownStarted) return;
            ui.BeginInvoke(new Action(delegate
            {
                // Check again on the dispatcher, including between welcome and online.
                if (message != null && Current(epoch)) onMessage(message);
                if (state != null && Current(epoch)) onState(state);
            }));
        }

        private async Task Run(string url)
        {
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri) ||
                (uri.Scheme != "ws" && uri.Scheme != "wss"))
            {
                Post(0, null, "offline");
                return;
            }
            // Framework builds targeting an older runtime may not enable TLS 1.2 by default.
            if (uri.Scheme == "wss" && (int)ServicePointManager.SecurityProtocol != 0)
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;

            // Only the two built-in endpoints are interchangeable. Never send a
            // custom lobby's nickname or traffic to a different host.
            bool builtIn = Primary != "" && Alternate != "" && (url == Primary || url == Alternate);
            int backoff = 1000;
            Random jitter = new Random();
            CancellationToken lifetime = stop.Token;
            while (!lifetime.IsCancellationRequested)
            {
                int epoch;
                lock (gate)
                {
                    if (disposed) return;
                    epoch = ++generation;
                    connectedUrl = url;
                }
                Post(epoch, null, "connecting");
                Session session = new Session();
                try
                {
                    await Connect(uri, session, epoch, lifetime, builtIn ? 8000 : 18000);
                }
                catch (Exception e)
                {
                    // Network failures and malformed responses are isolated to this session.
                    Debug.WriteLine("WebSocket: " + e.GetType().Name);
                }
                finally
                {
                    lock (gate) active = null;
                    session.Ready.Dispose();
                }
                if (!Current(epoch)) return;
                Post(epoch, null, "offline");
                if (session.Welcomed) backoff = 1000;
                else if (builtIn)
                {
                    // Connect has disposed its socket and drained both loops. On a
                    // healthy session's disconnect first retry its last good URL.
                    url = url == Primary ? Alternate : Primary;
                    uri = new Uri(url);
                }
                try { await Task.Delay(backoff + jitter.Next(400), lifetime); }
                catch (OperationCanceledException) { return; }
                backoff = Math.Min(30000, 2 * backoff);
            }
        }

        private async Task Connect(Uri uri, Session session, int epoch, CancellationToken lifetime, int handshakeMs)
        {
            using (ClientWebSocket ws = new ClientWebSocket())
            using (CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime))
            using (timeout.Token.Register(ws.Abort))
            {
                timeout.CancelAfter(handshakeMs);
                await ws.ConnectAsync(uri, timeout.Token);
                lock (gate)
                {
                    if (disposed) return;
                    active = session;
                    session.Put(profile);
                }
                Task sender = WriteLoop(ws, session, timeout.Token);
                Task reader = ReadLoop(ws, session, epoch, timeout);
                await Task.WhenAny(sender, reader);
                lock (gate) active = null;
                timeout.Cancel();
                // Never dispose a socket or the semaphore while the peer loop still runs.
                await Task.WhenAll(sender, reader);
            }
        }

        private async Task WriteLoop(ClientWebSocket ws, Session session, CancellationToken token)
        {
            JavaScriptSerializer json = new JavaScriptSerializer();
            Stopwatch elapsed = Stopwatch.StartNew();
            while (true)
            {
                token.ThrowIfCancellationRequested();
                object item;
                long untilPing = PingMs - elapsed.ElapsedMilliseconds;
                if (untilPing > 0 && await session.Ready.WaitAsync((int)untilPing, token))
                {
                    lock (gate) item = session.Queue.Dequeue();
                }
                else
                {
                    item = new { type = "ping" };
                    elapsed.Restart();
                }
                byte[] payload = Utf8.GetBytes(json.Serialize(item));
                await ws.SendAsync(new ArraySegment<byte>(payload), WebSocketMessageType.Text, true, token);
            }
        }

        private async Task ReadLoop(ClientWebSocket ws, Session session, int epoch, CancellationTokenSource timeout)
        {
            JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = MaxMessage, RecursionLimit = 16 };
            ArraySegment<byte> chunk = new ArraySegment<byte>(new byte[4096]);
            using (MemoryStream body = new MemoryStream())
            {
                while (!timeout.IsCancellationRequested)
                {
                    WebSocketReceiveResult r = await ws.ReceiveAsync(chunk, timeout.Token);
                    if (r.MessageType != WebSocketMessageType.Text || body.Length + r.Count > MaxMessage)
                        return;
                    body.Write(chunk.Array, chunk.Offset, r.Count);
                    if (!r.EndOfMessage) continue;
                    // UTF-8 characters may straddle both frames and receive buffers.
                    Wire msg = json.Deserialize<Wire>(Utf8.GetString(body.GetBuffer(), 0, (int)body.Length));
                    body.SetLength(0);
                    if (msg == null || !Current(epoch)) return;
                    if (msg.type == "welcome")
                    {
                        if (String.IsNullOrEmpty(msg.id) || msg.players == null) return;
                        bool first;
                        lock (gate)
                        {
                            first = !session.Welcomed;
                            session.Welcomed = true;
                            session.CanBattle = msg.combat;
                        }
                        timeout.CancelAfter(2 * PingMs + 10000);
                        Post(epoch, msg, first ? "online" : null);
                    }
                    else if (msg.type == "pong")
                    {
                        if (session.Welcomed) timeout.CancelAfter(2 * PingMs + 10000);
                    }
                    else if (session.Welcomed && msg.type == "roster" && msg.players != null)
                    {
                        lock (gate) session.CanBattle = msg.combat;
                        Post(epoch, msg, null);
                    }
                    else if (msg.type == "error" || (session.Welcomed &&
                        ((msg.type == "battle" && session.CanBattle && msg.players != null &&
                          !String.IsNullOrEmpty(msg.id) && (msg.action == -1 || (msg.action >= 1 && msg.action <= 5))) ||
                         (msg.type == "act" && msg.action >= 0 && msg.action <= LastAction) ||
                         (msg.type == "chat" && msg.text != null))))
                        Post(epoch, msg, null);
                }
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (disposed) return;
                disposed = true;
                active = null;
            }
            // Abort may enter Framework socket code. Keep it off the UI thread.
            Task.Run(() => stop.Cancel());
        }
    }
}
