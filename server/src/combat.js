// Per-socket state lives in Durable Object WebSocket attachments. Deadlines
// use the server clock, never timestamps, positions or damage from clients.
const MOVEMENT_MS = 100;
const RECOVER_MS = 8_000;
const COMBO_MS = 4_000;
const GUM_COOLDOWN_MS = 4_000;
const CHEW_MS = 1_800;
const attacks = {
  1: { damage: 9,  reach: 160, cooldown: 420 },
  2: { damage: 16, reach: 220, cooldown: 750 },
  3: { damage: 19, reach: 300, cooldown: 1050 },
  5: { damage: 24, reach: 200, cooldown: 1350 }
};

const startX = (index, count) => (index + 1) * 1000 / (count + 1);
const left = (deadline, now) => Math.max(0, (deadline || 0) - now);
const clamp = (n, max) => Math.max(0, Math.min(max, n));
const error = message => ({ type: "error", message });

export function snapshot(state, index, count, now) {
  const f = state.fight ?? {};
  const flee = left(f.fleeUntil, now);
  const active = !!(state.combat && f.active && !flee);
  const swing = left(f.swingUntil, now);
  // Retain the HP at the moment of flight, so intermediate reads never
  // accumulate rounding errors or interrupt recovery while the object sleeps.
  const hp = f.fleeUntil ? Math.floor(100 - (100 - f.hp) * flee / RECOVER_MS) : (f.hp ?? 100);
  return {
    active, hp, x: active ? f.x : startX(index, count), y: active ? f.y : 0,
    flee, chew: left(f.chewUntil, now), focus: active && swing ? (f.focus || "") : "", swing
  };
}

function resetCombo(f) {
  f.comboTarget = "";
  f.comboCount = 0;
  f.comboUntil = 0;
}

export function leaveBattle(f) {
  if (!f) return;
  f.active = false;
  f.focus = "";
  resetCombo(f);
}

// Work on the current roster, marking only sockets whose attachment changed.
function edit(peer, now) {
  peer.dirty = true;
  const f = peer.state.fight ??= { hp: 100 };
  if (f.fleeUntil && now >= f.fleeUntil) {
    f.fleeUntil = 0;
    f.hp = 100;
  }
  return f;
}

function chew(peer, now) {
  const f = edit(peer, now);
  if (f.chewUntil > now || f.fleeUntil > now) return 0;
  f.chewUntil = now + CHEW_MS;
  f.focus = "";
  f.swingUntil = 0;
  // Passive transfers can interrupt a swing during the four-second cooldown,
  // but must neither heal again nor extend that existing cooldown.
  if (f.gumUntil > now) return 0;
  f.gumUntil = now + GUM_COOLDOWN_MS;
  const healed = Math.min(15, 100 - f.hp);
  f.hp += healed;
  return healed;
}

function acceptCommand(actor, op, now) {
  const s = actor.state;
  if (op === "move") {
    const next = s.nextMove || 0;
    // A little jitter tolerance without letting a client accumulate steps.
    if (next > now + 35) return false;
    s.nextMove = Math.max(next, now) + MOVEMENT_MS;
  } else {
    const credit = Math.min(8, (s.fightCredit ?? 8) + Math.max(0, now - (s.fightRefill ?? now)) / 200);
    if (credit < 1) return false;
    s.fightCredit = credit - 1;
    s.fightRefill = now;
  }
  actor.dirty = true;
  return true;
}

export function applyBattle(online, actor, data, now) {
  const { op, action, target, dx, dy } = data;
  if (!acceptCommand(actor, op, now)) return;
  const state = actor.state;
  if (!state.combat) return error("请更新游戏后再使用战斗模式");
  const f = edit(actor, now);
  if (f.fleeUntil > now) return error("正在逃跑回血，暂时不能战斗");
  const event = { type: "battle", id: state.id, target: "", action: -1, damage: 0, hiss: false };

  if (op === "on" || op === "off") {
    if (op === "off") leaveBattle(f);
    else if (!f.active) {
      f.x = startX(online.indexOf(actor), online.length);
      f.y = 0;
      f.active = true;
    }
    return event;
  }
  if (!f.active) return error("请先开启战斗模式");
  if (op === "move") {
    if (!Number.isInteger(dx) || !Number.isInteger(dy) ||
        Math.abs(dx) > 1 || Math.abs(dy) > 1 || (!dx && !dy)) {
      return error("移动方向无效");
    }
    const step = 42 / Math.hypot(dx, dy);
    f.x = clamp(f.x + dx * step, 1000);
    f.y = clamp(f.y + dy * step, 600);
    return event;
  }
  if (op !== "hit" || !Number.isInteger(action) || action < 1 || action > 5) {
    return error("请选择已有的招式");
  }
  if (f.chewUntil > now) return error("正在嚼口香糖，暂时不能攻击");
  if (action === 4) {
    if (f.gumUntil > now) return error("口香糖还在冷却");
    const healed = chew(actor, now);
    // Only immediate attackers are interrupted. Do not recursively spread
    // the effect through a chain of unrelated attackers.
    for (const other of online) {
      const attacker = other.state.fight;
      if (other.state.combat && attacker?.active && attacker.focus === state.id &&
          attacker.swingUntil > now) chew(other, now);
    }
    return { ...event, action: 4, target: state.id, damage: healed ? -healed : 0 };
  }

  if (f.swingUntil > now) return error("上一招还没结束");
  const victim = online.find(p => p.state.id === target);
  if (!victim || victim === actor) return error("请选择另一只在线的猫");
  if (!victim.state.combat) return error("对方需要更新游戏才能战斗");
  const pos = snapshot(victim.state, online.indexOf(victim), online.length, now);
  if (pos.flee) return error("对方正在逃跑回血");
  const attack = attacks[action];
  if (Math.hypot(f.x - pos.x, f.y - pos.y) > attack.reach) {
    return error("距离太远，再靠近一点");
  }
  if (pos.chew) {
    const healed = chew(actor, now);
    return { ...event, action: 4, target: state.id, damage: healed ? -healed : 0 };
  }

  const defender = edit(victim, now);
  const damage = Math.min(defender.hp, attack.damage);
  defender.hp -= damage;
  f.swingUntil = now + attack.cooldown;
  f.focus = target;
  f.comboCount = f.comboTarget === target && f.comboUntil >= now ? f.comboCount + 1 : 1;
  f.comboTarget = target;
  f.comboUntil = now + COMBO_MS;
  let hiss = false;
  if (defender.hp <= 15) {
    leaveBattle(defender);
    defender.fleeUntil = now + RECOVER_MS;
    defender.swingUntil = 0;
    resetCombo(f);
  } else if (f.comboCount >= 3) {
    hiss = true;
    defender.active = true;
    defender.x = pos.x;
    defender.y = pos.y;
    resetCombo(f);
  }
  return { ...event, action, target, damage, hiss };
}
