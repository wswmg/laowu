// Compile with client/Network.cs and client/Endpoints.cs. No game windows, profiles,
// saved lobby addresses or production network resources are used.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace LaoWu
{
    internal static class NetworkCheck
    {
        private static int result = 1;

        private static void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }

        private sealed class Peer : IDisposable
        {
            internal readonly Network Client;
            internal readonly string Name;
            internal string Id;
            private readonly List<Wire> messages = new List<Wire>();

            internal Peer(string name)
            {
                Name = name;
                Client = new Network(Dispatcher.CurrentDispatcher, messages.Add,
                    s => Console.WriteLine("Network.cs {0}: {1}", Name, s));
            }

            internal async Task<Wire> Take(string kind, Predicate<Wire> matches = null)
            {
                var timer = Stopwatch.StartNew();
                while (timer.ElapsedMilliseconds < 6000)
                {
                    var problem = messages.Find(m => m.type == "error");
                    if (problem != null) throw new Exception(Name + ": " + problem.message);
                    int i = messages.FindIndex(m => m.type == kind && (matches == null || matches(m)));
                    if (i >= 0)
                    {
                        Wire value = messages[i];
                        messages.RemoveAt(i);
                        return value;
                    }
                    await Task.Delay(12);
                }
                throw new TimeoutException(Name + ": missing " + kind);
            }

            internal async Task Join(string endpoint, int skin)
            {
                Client.Start(endpoint, Name, skin);
                var m = await Take("welcome");
                Id = m.id;
                var self = m.players.Single(p => p.id == Id);
                Check(m.combat && self.combat && self.name == Name && self.skin == skin, "join handshake");
                Check(!self.battle.active && self.battle.hp == 100, "initial HP or stance");
            }

            internal BattleState State(Wire message)
            {
                return message.players.Single(p => p.id == Id).battle;
            }

            public void Dispose() { Client.Dispose(); }
        }

        private static async Task<Wire> Command(Peer source, Peer other, string op, int action = -1)
        {
            string target = op == "hit" ? (action == 4 ? source.Id : other.Id) : "";
            source.Client.Battle(op, action, target, op == "move" ? 1 : 0, 0);
            var packets = await Task.WhenAll(source.Take("battle"), other.Take("battle"));
            foreach (var m in packets)
            {
                Check(m.id == source.Id && m.action == action && m.target == target, "battle event data");
                Check(m.players.Length == 2 && m.players.All(p => p.combat), "battle roster");
                foreach (var p in new[] { source, other })
                {
                    BattleState lhs = p.State(packets[0]), rhs = p.State(m);
                    Check(lhs.active == rhs.active && lhs.hp == rhs.hp && lhs.x == rhs.x && lhs.y == rhs.y
                        && lhs.chew == rhs.chew && lhs.swing == rhs.swing && lhs.focus == rhs.focus,
                        "clients disagree on battle state");
                }
            }
            return packets[0];
        }

        private static async Task Run(string endpoint)
        {
            using (var a = new Peer("Cat A"))
            using (var b = new Peer("Cat B"))
            {
                await a.Join(endpoint, 7);
                await b.Join(endpoint, 2);
                var roster = await a.Take("roster", m => m.players.Length == 2);
                Check(roster.combat && a.Id != b.Id, "legacy or duplicate identity");
                double start = a.State(roster).x;
                Check(Math.Abs(start - 1000.0 / 3) < 0.001, "roster position");
                var message = await Command(a, b, "on");
                Check(a.State(message).active && !b.State(message).active, "manual on");
                for (int step = 1; step <= 5; step++)
                {
                    if (step > 1) await Task.Delay(130);
                    message = await Command(a, b, "move");
                    Check(Math.Abs(a.State(message).x - start - step * 42) < 0.001, "step size");
                }
                Console.WriteLine("OK  Network.cs two native clients, roster, stance and five 42-unit steps");
                for (int hit = 1; hit <= 3; hit++)
                {
                    if (hit > 1) await Task.Delay(510);
                    int action = hit == 3 ? 5 : 1;
                    message = await Command(a, b, "hit", action);
                    Check(message.damage == (hit == 3 ? 24 : 9), "attack damage");
                    Check(b.State(message).hp == (hit == 3 ? 58 : 100 - hit * 9), "HP after hit");
                    Check(b.State(message).active == (hit == 3) && message.hiss == (hit == 3), "third hit hiss");
                    Check(a.State(message).focus == b.Id && a.State(message).swing > 0, "server attack target");
                }
                message = await Command(b, a, "hit", 4);
                Check(message.damage == -15 && b.State(message).hp == 73, "heal without damage rollback");
                Check(a.State(message).swing == 0 && a.State(message).focus == "", "gum interrupt");
                Check(a.State(message).chew == 1800 && b.State(message).chew == 1800, "shared chew state");
                message = await Command(b, a, "off");
                Check(!b.State(message).active && b.State(message).hp == 73, "exit cannot reset HP");
                message = await Command(a, b, "off");
                Check(!a.State(message).active && Math.Abs(a.State(message).x - start) < 0.001, "exit position");
                Console.WriteLine("OK  Network.cs HP 100/91/82/58, third-hit hiss, shared gum +15, exits at HP 73");
            }
            await Task.Delay(200);
        }

        [STAThread]
        public static int Main(string[] args)
        {
            Uri uri;
            if (args.Length != 1 || !Uri.TryCreate(args[0], UriKind.Absolute, out uri)
                || uri.Scheme != "ws" || uri.Host != "127.0.0.1" || uri.AbsolutePath != "/ws") return 2;
            Dispatcher d = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(d));
            d.BeginInvoke(new Action(async delegate {
                try { await Run(args[0]); result = 0; }
                catch (Exception ex) { Console.Error.WriteLine(ex); }
                finally { d.BeginInvokeShutdown(DispatcherPriority.Normal); }
            }));
            Dispatcher.Run();
            return result;
        }
    }
}
