using System;
using System.Collections.Generic;

namespace LaoWu
{
    // Local counterpart of the lobby. The caller supplies Stage.Time in seconds.
    // Only detached snapshots leave this object, never mutable simulation state.
    internal sealed class Practice
    {
        private static readonly int[] Power = { 0, 9, 16, 19, 0, 24 };
        private static readonly int[] Reach = { 0, 160, 220, 300, 0, 200 };
        private static readonly int[] Delay = { 0, 420, 750, 1050, 4000, 1350 };
        private static readonly int[] Pattern = { 1, 2, 1, 5, 3, 1 };
        private const int Rest = 8000, Gum = 1800;

        private sealed class Fighter
        {
            public string Id, Name, Focus = "", Rival = "";
            public int Skin, Hp = 100, LowHp, Streak, Strikes;
            public bool Active, Ate;
            public double X, Y;
            public long MoveAt, AttackAt, HealAt, ChewingUntil, ReturnAt, LastHit;
            public long ThinkAt, StrikeAt;
        }

        private List<Fighter> cats = new List<Fighter>();
        private Fighter mine, changed;
        private long clock, lastFrame, botAttackAt;
        private int turn;

        private Fighter Find(string id)
        {
            foreach (var c in cats) if (c.Id == id) return c;
            return null;
        }

        public Player[] Sync(Player[] players, string myId)
        {
            var next = new List<Fighter>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            if (players != null) foreach (var p in players)
            {
                if (p == null || String.IsNullOrEmpty(p.id) || !ids.Add(p.id)) continue;
                var c = Find(p.id) ?? new Fighter { Id = p.id };
                c.Name = p.name;
                c.Skin = p.skin;
                next.Add(c);
            }
            cats = next;
            mine = Find(myId);
            foreach (var c in cats)
            {
                if (!ids.Contains(c.Focus)) c.Focus = "";
                if (!ids.Contains(c.Rival)) ResetCombo(c);
            }
            return Snapshot();
        }

        private int Left(long until) { return (int)Math.Max(0L, until - clock); }

        private Player[] Snapshot()
        {
            var result = new Player[cats.Count];
            for (int i = 0; i < cats.Count; i++)
            {
                var c = cats[i];
                if (!c.Active)
                {
                    c.X = (i + 1) * 1000.0 / (cats.Count + 1);
                    c.Y = 0;
                }
                result[i] = new Player {
                    id = c.Id, name = c.Name, skin = c.Skin, combat = true,
                    battle = new BattleState {
                        active = c.Active, hp = c.Hp, x = c.X, y = c.Y, flee = Left(c.ReturnAt),
                        chew = Left(c.ChewingUntil), swing = Left(c.AttackAt), focus = c.Focus
                    }
                };
            }
            changed = null;
            lastFrame = clock;
            return result;
        }

        private void Advance(double now)
        {
            clock = Math.Max(clock, (long)Math.Round(now * 1000));
            foreach (var c in cats)
            {
                if (c.AttackAt != 0 && c.AttackAt <= clock)
                {
                    c.AttackAt = 0;
                    c.Focus = "";
                    changed = c;
                }
                if (c.ChewingUntil != 0 && c.ChewingUntil <= clock)
                {
                    c.ChewingUntil = 0;
                    changed = c;
                }
                if (c.ReturnAt == 0) continue;
                int elapsed = Rest - Left(c.ReturnAt);
                c.Hp = c.LowHp + (100 - c.LowHp) * elapsed / Rest;
                if (elapsed >= Rest) c.ReturnAt = 0;
                if (elapsed >= Rest || clock - lastFrame >= 150) changed = c;
            }
        }

        private static Wire Error(string text)
        {
            return new Wire { type = "error", message = text };
        }

        private Wire Event(Fighter c, int action = -1, string target = "", int damage = 0, bool hiss = false)
        {
            return new Wire { type = "battle", combat = true, id = c.Id, target = target,
                action = action, damage = damage, hiss = hiss, players = Snapshot() };
        }

        private static void ResetCombo(Fighter c) { c.Streak = 0; c.Rival = ""; }

        private static void StandDown(Fighter c)
        {
            c.Active = false;
            c.Focus = "";
            ResetCombo(c);
        }

        private static double Distance(Fighter a, Fighter b)
        {
            double x = b.X - a.X, y = b.Y - a.Y;
            return Math.Sqrt(x*x + y*y);
        }

        private Wire Move(Fighter c, int dx, int dy)
        {
            if (dx < -1 || dx > 1 || dy < -1 || dy > 1 || (dx == 0 && dy == 0))
                return Error("移动方向无效");
            // Permit timer jitter without accumulating a speed advantage.
            if (c.MoveAt > clock + 35) return null;
            c.MoveAt = Math.Max(clock, c.MoveAt) + 100;
            double stride = 42.0 / Math.Sqrt(dx*dx + dy*dy);
            c.X = Math.Min(1000, Math.Max(0, c.X + dx * stride));
            c.Y = Math.Min(600, Math.Max(0, c.Y + dy * stride));
            return Event(c);
        }

        private int Chew(Fighter c)
        {
            c.ChewingUntil = clock + Gum;
            c.AttackAt = 0;
            c.Focus = "";
            if (clock < c.HealAt) return 0;
            int amount = Math.Min(15, 100 - c.Hp);
            c.Hp += amount;
            c.HealAt = clock + Delay[4];
            return amount;
        }

        private Wire Hit(Fighter c, int action, Fighter victim)
        {
            if (action < 1 || action > 5) return Error("请选择已有的招式");
            if (c.ChewingUntil > clock) return Error("正在嚼口香糖，暂时不能攻击");
            if (action == 4)
            {
                if (clock < c.HealAt) return Error("口香糖还在冷却");
                int healed = Chew(c);
                // Only the active cast spreads. A forced chew never propagates again.
                foreach (var attacker in cats)
                    if (attacker.Active && attacker.Focus == c.Id && attacker.AttackAt > clock &&
                        attacker.ChewingUntil <= clock && attacker.ReturnAt == 0)
                        Chew(attacker);
                return Event(c, 4, c.Id, -healed);
            }
            if (c.AttackAt > clock) return Error("上一招还没结束");
            if (victim == null || victim == c) return Error("请选择另一只在线的猫");
            if (victim.ReturnAt > clock) return Error("对方正在逃跑回血");
            if (Distance(c, victim) > Reach[action]) return Error("距离太远，再靠近一点");
            if (victim.ChewingUntil > clock)
                return Event(c, 4, c.Id, -Chew(c));

            c.Focus = victim.Id;
            c.AttackAt = clock + Delay[action];
            c.Streak = c.Rival == victim.Id && clock - c.LastHit <= 4000 ? c.Streak + 1 : 1;
            c.Rival = victim.Id;
            c.LastHit = clock;
            bool hiss = c.Streak >= 3;
            if (hiss) ResetCombo(c);
            int damage = Math.Min(victim.Hp, Power[action]);
            victim.Hp -= damage;
            if (victim.Hp <= 15)
            {
                StandDown(victim);
                ResetCombo(c);
                victim.AttackAt = 0;
                victim.LowHp = victim.Hp;
                victim.ReturnAt = clock + Rest;
                hiss = false;
            }
            else if (hiss && !victim.Active)
            {
                victim.Active = true;
                victim.Strikes = 0;
                victim.Ate = false;
                victim.ThinkAt = victim.StrikeAt = clock + 750;
            }
            return Event(c, action, victim.Id, damage, hiss);
        }

        public Wire Command(string op, int action, string target, int dx, int dy, double now)
        {
            Advance(now);
            if (mine == null) return Error("请先选择自己的猫");
            if (mine.ReturnAt > clock) return Error("正在逃跑回血，暂时不能战斗");
            if (op == "on" || op == "off")
            {
                if (op == "on") mine.Active = true;
                else StandDown(mine);
                return Event(mine);
            }
            if (!mine.Active) return Error("请先开启战斗模式");
            if (op == "move") return Move(mine, dx, dy);
            if (op == "hit") return Hit(mine, action, Find(target));
            return Error("请选择已有的招式");
        }

        public Wire Tick(double now)
        {
            Advance(now);
            if (mine == null) return null;
            // Round-robin scheduling lets a second opponent approach without
            // delivering both hits in one frame. No burst catch-up after a pause.
            for (int i = 0; i < cats.Count; i++)
            {
                int index = (turn + i) % cats.Count;
                var c = cats[index];
                if (c == mine || !c.Active || c.ReturnAt > clock) continue;
                if (!mine.Active)
                {
                    StandDown(c);
                    return Event(c);
                }
                if (clock < c.ThinkAt || clock < c.ChewingUntil) continue;
                double range = Distance(c, mine);
                bool ready = clock >= c.StrikeAt && clock >= botAttackAt && clock >= c.AttackAt;
                if (ready && range <= Reach[3])
                {
                    int move = Pattern[c.Strikes % Pattern.Length];
                    if (!c.Ate && c.Hp <= 35 && c.Strikes > 0 && clock >= c.HealAt)
                    {
                        move = 4;
                        c.Ate = true;
                    }
                    else if (range > Reach[move]) move = range <= Reach[2] ? 2 : 3;
                    Wire result = Hit(c, move, mine);
                    c.Strikes++;
                    c.StrikeAt = clock + (result.action == 4 ? Gum + 450 : Delay[move] + 570);
                    c.ThinkAt = clock + 260;
                    botAttackAt = clock + 480;
                    turn = index + 1;
                    return result;
                }
                if (range <= 115 || c.MoveAt > clock) continue;
                double x = mine.X - c.X, y = mine.Y - c.Y;
                int dx = Math.Abs(x) < Math.Abs(y)*.42 ? 0 : Math.Sign(x);
                int dy = Math.Abs(y) < Math.Abs(x)*.42 ? 0 : Math.Sign(y);
                c.ThinkAt = clock + 165;
                turn = index + 1;
                return Move(c, dx, dy);
            }
            return changed == null ? null : Event(changed);
        }
    }
}
