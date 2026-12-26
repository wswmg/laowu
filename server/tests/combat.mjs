import assert from "node:assert/strict";
import { applyBattle, snapshot } from "../src/combat.js";

// Deterministic clock for boundary checks. The local WebSocket tests below
// also exercise the Workers runtime, the real wall clock and wire protocol.
function arena() {
  const online = ["A", "B", "C", "D"].map((id, index) => ({
    state: { id, combat: true, fight: { active: true, hp: 100, x: index * 30, y: 0 } }
  }));
  let now = 100_000;
  const advance = ms => { now += ms; };
  const status = i => snapshot(online[i].state, i, online.length, now);
  const fight = i => online[i].state.fight;
  const doOp = (i, op, extras = {}) => applyBattle(online, online[i], { op, ...extras }, now);
  const hit = (i, j, action) => doOp(i, "hit", { target: online[j].state.id, action });
  return { advance, status, fight, doOp, hit };
}

function verifyMechanics() {
  for (const [action, damage, range, wait] of [[1,9,160,420],[2,16,220,750],[3,19,300,1050],[5,24,200,1350]]) {
    const { hit, fight, status, advance } = arena();
    fight(1).x = range;
    fight(1).y = 1;
    assert.match(hit(0,1,action).message, /距离/);
    fight(1).y = 0;
    assert.equal(hit(0,1,action).damage, damage);
    assert.equal(status(1).hp, 100 - damage);
    assert.equal(status(0).swing, wait);
    assert.equal(status(0).focus, "B");
    fight(1).x = 100;
    advance(wait - 1);
    assert.match(hit(0,1,1).message, /上一招/);
    advance(1);
    assert.equal(status(0).focus, "");
    assert.equal(hit(0,1,1).damage, 9);
  }
  {
    const { doOp, status, advance } = arena();
    assert.equal(doOp(0,"move",{dx:1,dy:1}).action,-1);
    assert(Math.abs(Math.hypot(status(0).x,status(0).y)-42) < 1e-6);
    for (let i=0; i<10; i++) assert.equal(doOp(0,"move",{dx:1,dy:1}), undefined);
    advance(100);
    assert.match(doOp(0,"move",{dx:2,dy:1}).message, /方向/);
    for (let i=0; i<35; i++) {
      advance(100);
      doOp(0,"move",{dx:1,dy:1});
    }
    assert.equal(status(0).x,1000);
    assert.equal(status(0).y,600);
    doOp(0,"off");
    assert.deepEqual([status(0).x,status(0).y], [200,0]);
  }
  {
    const { hit, doOp, advance, status, fight } = arena();
    doOp(1,"off");
    fight(0).x = 300;
    hit(0,1,1);
    advance(4001);
    assert.equal(hit(0,1,1).hiss,false);
    advance(4000);
    assert.equal(hit(0,1,1).hiss,false);
    advance(4000);
    assert.equal(hit(0,1,1).hiss,true);
    assert.equal(status(1).active,true);
    assert.equal(status(1).hp,64);
    doOp(1,"off");
    doOp(1,"on");
    assert.equal(status(1).hp,64);
  }
  {
    const { hit, advance, status } = arena();
    hit(0,1,1);
    advance(450);
    hit(0,1,1);
    advance(450);
    hit(0,2,1);
    advance(450);
    assert.equal(hit(0,1,1).hiss,false);
    assert.equal(status(1).hp,73);
  }
  {
    const { hit, advance, status, doOp, fight } = arena();
    fight(1).hp = 39;
    assert.equal(hit(0,1,5).damage,24);
    assert.equal(status(1).hp,15);
    assert.equal(status(1).active,false);
    assert.equal(status(1).flee,8000);
    advance(4000);
    assert.equal(status(1).hp,57);
    for (const op of ["off","on","move","hit"]) assert.match(doOp(1,op).message,/逃跑/);
    assert.match(hit(0,1,5).message,/逃跑/);
    advance(3999);
    assert.equal(status(1).hp,99);
    assert.equal(status(1).flee,1);
    advance(1);
    assert.equal(status(1).flee,0);
    assert.equal(status(1).hp,100);
    doOp(1,"on");
    assert.equal(status(1).active,true);
    assert.equal(status(1).hp,100);
  }
  {
    const { hit, advance, status, doOp } = arena();
    // D attacked C, C and A attacked B, B hit A and interrupts its own swing.
    hit(3,2,1);
    hit(2,1,5);
    hit(0,1,5);
    hit(1,0,1);
    const gum = hit(1,3,4);
    assert.deepEqual([gum.action,gum.id,gum.target,gum.damage], [4,"B","B",-15]);
    assert.deepEqual([0,1,2,3].map(i => status(i).hp), [100,67,100,100]);
    for (const i of [0,1,2]) {
      assert.equal(status(i).chew,1800);
      assert.equal(status(i).swing,0);
      assert.equal(status(i).focus,"");
    }
    assert.equal(status(3).chew,0);
    advance(600);
    assert.match(hit(1,3,1).message,/嚼/);
    assert.equal(hit(3,1,1).action,4);
    assert.equal(status(1).chew,1200);
    assert.equal(status(1).hp,67);
    assert.equal(status(3).chew,1800);
    doOp(1,"move",{dx:1,dy:0});
    assert.equal(status(1).x,72);
    advance(1200);
    assert.match(hit(1,1,4).message,/冷却/);
    assert.equal(hit(1,3,5).damage,0);
    assert.equal(status(1).hp,67);
    assert.equal(status(1).chew,1800);
    advance(2199);
    assert.match(hit(1,1,4).message,/冷却/);
    advance(1);
    assert.equal(hit(1,1,4).damage,-15);
    assert.equal(status(1).hp,82);
  }
  console.log("OK  movement bounds, attack timing/ranges, combos, recovery, interruption and gum cooldown");
}

export async function checkCombat(connect, old) {
  verifyMechanics();
  const a = await connect();
  const b = await connect();
  const join = async (p, name, skin) => {
    p.send({ type:"join", name, skin, protocol:2, combat:true, skins:12 });
    const msg = await p.take("welcome");
    assert.equal(msg.combat,true);
    p.id = msg.id;
    return msg;
  };
  const first = await join(a,"橘猫",7);
  assert.equal(first.players.find(p=>p.id===old.id).combat,false);
  const welcome = await join(b,"白猫",1);
  assert.equal(welcome.players[2].battle.x,750);
  const roster = await a.take("roster", m=>m.players.length===3);
  assert.equal(roster.combat,true);
  assert.deepEqual(roster.players, welcome.players);
  const act = (p, op, extra={}) => p.send({type:"battle", op, ...extra});
  const state = (m,p) => m.players.find(q => q.id===p.id).battle;
  async function next(p,action=-1) {
    const event = await a.take("battle");
    assert.equal(event.id,p.id);
    assert.equal(event.action,action);
    assert.deepEqual(await b.take("battle"), event);
    return event;
  }
  act(a,"on");
  assert.equal(state(await next(a),a).active,true);
  act(a,"hit",{target:old.id,action:3});
  await a.take("error",m=>m.message.includes("更新"));
  act(a,"hit",{target:b.id,action:1});
  await a.take("error",m=>m.message.includes("距离"));
  const sentAt = Date.now();
  for (let i=0;i<25;i++) act(a,"move",{dx:1,dy:0});
  // Use a chat message as a per-socket barrier, since a busy local Worker
  // may need more than one movement interval to process all 25 requests.
  a.send({type:"chat",text:"普通聊天"});
  await Promise.all([a,b,old].map(p=>p.take("chat",m=>m.text==="普通聊天")));
  const moves = a.queue.filter(m=>m.type==="battle").length;
  assert(moves >= 1 && moves <= 1 + Math.floor((Date.now() - sentAt + 35) / 100));
  for (let i=1; i<=moves; i++) {
    const step = await next(a);
    assert.equal(state(step,a).x, Math.min(1000,500+i*42));
  }
  act(a,"hit",{target:b.id,action:3});
  const firstHit = await next(a,3);
  assert.equal(state(firstHit,b).hp,81);
  act(b,"on");
  await next(b);
  act(b,"hit",{action:4});
  const gum = await next(b,4);
  assert.equal(state(gum,b).hp,96);
  assert.equal(state(gum,a).chew,1800);
  assert.equal(state(gum,a).swing,0);
  assert.equal(gum.damage,-15);
  const previous = b.id;
  const refreshed = await join(b,"改名猫",2);
  assert.equal(b.id,previous);
  assert.equal(state(refreshed,b).hp,96);
  assert(state(refreshed,b).chew>0);
  a.send({type:"act",action:11,target:b.id});
  await old.take("act",m=>m.action===2);
  await b.take("act",m=>m.action===11);
  assert(!old.queue.some(m=>m.type==="battle"));
  b.send({type:"join",name:"改名猫",skin:2,protocol:2,combat:"true"});
  await b.take("welcome");
  await a.take("roster",m=>m.players.some(p=>p.id===b.id&&!p.combat));
  act(b,"on");
  await b.take("error",m=>m.message.includes("更新"));
  a.close();
  b.close();
  await old.take("roster",m=>m.players.length===1);
  console.log("OK  combat handshake, old-client isolation, cross-socket gum interrupt, movement throttling and chat");
}
