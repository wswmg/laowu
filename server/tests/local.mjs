import assert from "node:assert/strict";
import { spawn, spawnSync } from "node:child_process";
import { once } from "node:events";
import { mkdtempSync, mkdirSync } from "node:fs";
import { checkCombat } from "./combat.mjs";
import { createServer } from "node:net";
import { resolve } from "node:path";
import { setTimeout as wait } from "node:timers/promises";

// An isolated, loopback-only instance. Never reads the packaged cloud URL.
process.chdir(resolve(import.meta.dirname, ".."));
const socket = createServer();
socket.listen(0, "127.0.0.1");
await once(socket, "listening");
const { port } = socket.address();
socket.close();
await once(socket, "close");
const http = "http://127.0.0.1:" + port;
const endpoint = "ws://127.0.0.1:" + port + "/ws";
const modules = resolve(process.env.LAOWU_TEST_MODULES || "node_modules");
mkdirSync(".wrangler", { recursive: true });
const runtime = spawn(process.execPath, [
  resolve(modules, "wrangler/wrangler-dist/cli.js"), "dev", "--local",
  "--ip", "127.0.0.1", "--port", String(port), "--inspector-port", "0",
  "--show-interactive-dev-session=false", "--log-level=warn",
  "--persist-to", mkdtempSync(resolve(".wrangler/laowu-test-"))
], {
  stdio: ["ignore", "inherit", "inherit"],
  env: { ...process.env, WRANGLER_SEND_METRICS: "false", WRANGLER_HIDE_BANNER: "true",
    CLOUDFLARE_CF_FETCH_ENABLED: "false", WRANGLER_LOG_PATH: resolve(".wrangler/logs"),
    WRANGLER_HOME: resolve(".wrangler/test-home") }
});

const all = [];

async function until(test, note, timeout = 6000) {
  const deadline = Date.now() + timeout;
  while (Date.now() < deadline) {
    if (runtime.exitCode !== null) throw new Error("Wrangler exited " + runtime.exitCode);
    const result = await test();
    if (result) return result;
    await wait(20);
  }
  throw new Error("Timed out waiting for " + note);
}

async function connect() {
  const ws = new WebSocket(endpoint);
  const queue = [];
  const peer = {
    queue, ws,
    send(data) { ws.send(typeof data === "string" ? data : JSON.stringify(data)); },
    take(type, predicate = () => true, timeout) {
      return until(() => {
        const idx = queue.findIndex(m => m.type === type && predicate(m));
        return idx < 0 ? undefined : queue.splice(idx, 1)[0];
      }, type, timeout);
    },
    async join(name, skin, protocol) {
      this.send({ type: "join", name, skin, protocol });
      const msg = await this.take("welcome");
      assert.deepEqual(msg.players.find(p => p.id === msg.id), { id: msg.id, name, skin });
      this.id = msg.id;
      return msg;
    },
    close() { if (ws.readyState === WebSocket.OPEN) ws.close(1000, "bye"); }
  };
  ws.onmessage = event => queue.push(JSON.parse(event.data));
  ws.onclose = event => { peer.closed = event.code; };
  all.push(peer);
  await once(ws, "open");
  return peer;
}

async function checkProtocol() {
  assert.deepEqual(await (await fetch(http + "/health")).json(), { service: "laowu", version: 1 });
  assert.equal((await fetch(http + "/ws")).status, 426);
  assert.equal((await fetch(http + "/missing")).status, 404);
  const a = await connect();
  const first = await a.join("阿花", 0);
  assert.equal(first.players.length, 1);
  await a.take("roster", m => m.players.length === 1);
  const b = await connect();
  await b.join("年糕", 5);
  const c = await connect();
  await c.join("煤球", 2);
  assert.equal(new Set([a.id, b.id, c.id]).size, 3);
  for (const p of [a, b, c]) {
    const roster = await p.take("roster", m => m.players.length === 3);
    assert.deepEqual(roster.players.map(q => q.name).sort(), ["阿花","年糕","煤球"].sort());
    p.send({ type: "ping" });
    assert.deepEqual(await p.take("pong"), { type: "pong" });
  }
  const old = a.id;
  await a.join("猫".repeat(12), 3);
  assert.equal(a.id, old);
  for (const p of [a,b,c]) await p.take("roster", m =>
    m.players.some(q => q.id === a.id && q.name === "猫".repeat(12) && q.skin === 3));
  const text = "猫".repeat(79) + "🐈";
  a.send({ type: "chat", id: b.id, text });
  for (const p of [a, b, c]) {
    assert.deepEqual(await p.take("chat"), { type: "chat", id: a.id, text });
  }
  for (let action = 0; action < 6; action++) {
    const target = action % 2 ? a.id : "";
    b.send({ type: "act", action, target });
    for (const p of [a, b, c]) {
      assert.deepEqual(await p.take("act"), { type: "act", id: b.id, action, target });
    }
  }
  c.close();
  await a.take("roster", m => m.players.length === 2 && !m.players.some(q => q.id === c.id));
  const next = await connect();
  const rejoined = await next.join("煤球", 2);
  assert.notEqual(next.id, c.id);
  assert.equal(rejoined.players.length, 3);
  next.send('{ "type": "ping" }');
  await next.take("pong");
  assert(!next.queue.some(m => ["chat", "act"].includes(m.type)));
  console.log("OK  join, rename, 3-player roster, chat, 6 actions, heartbeat, leave and reconnect");

  const bad = await connect();
  for (const msg of [
    "{invalid", { type: "chat", text: "hello" },
    { type: "join", skin: 6, name: "bad" }, { type: "join", skin: 0, name: "猫".repeat(13) },
    { type: "join", skin: 0, name: " \n " }
  ]) {
    bad.send(msg);
    await bad.take("error");
  }
  await bad.join("小黑", 4);
  for (const msg of [
    { type: "chat", text: "猫".repeat(81) }, { type: "chat", text: "猫\n猫" },
    { type: "act", action: 6, target: "" }, { type: "act", action: 4, target: c.id }
  ]) {
    next.send(msg);
    await next.take("error");
  }
  assert(!a.queue.some(m => ["chat", "act"].includes(m.type)));
  for (let i = 0; i < 25; ++i) bad.send({ type: "chat", text: "hi" });
  await bad.take("error", m => m.message.includes("操作太快"));
  const extras = [];
  for (let i = 0; i < 8; ++i) {
    const peer = await connect();
    extras.push(peer);
    await peer.join("猫" + i, i % 6);
  }
  await a.take("roster", m => m.players.length === 12);
  const overflow = await connect();
  await overflow.take("error", m => m.message.includes("已满"));
  await until(() => overflow.closed === 4003, "full lobby close");
  const large = extras[0];
  large.send("x".repeat(2049));
  await large.take("error");
  await until(() => large.closed === 4002, "oversized frame close");
  for (const peer of all) if (peer !== a) peer.close();
  await a.take("roster", m => m.players.length === 1);
  console.log("OK  validation, rate limit, 12-client cap, oversized frame");
  return a;
}

async function checkMixedVersions(survivor) {
  // Discard broadcasts intentionally generated by the previous rate-limit test.
  survivor.queue.length = 0;
  const fresh = await connect();
  fresh.send({ type: "ping" });
  assert.deepEqual(await fresh.take("pong"), { type: "pong" });
  await fresh.join("新橘", 11, 2);
  const modern = await connect();
  const legacy = await connect();
  const welcome = await modern.join("新狸花", 6, 2);
  assert.equal(welcome.players.find(p => p.id === fresh.id).skin, 11);
  // String "2" and individual action messages cannot grant protocol-2 capabilities.
  legacy.send({ type: "join", name: "旧猫", skin: 6, protocol: "2" });
  await legacy.take("error", e => e.message.includes("猫咪"));
  const oldWelcome = await legacy.join("旧猫", 5);
  const isGroup = m => m.players.length === 4 && m.players.some(p => p.id === legacy.id);
  const prior = await survivor.take("roster", isGroup);
  assert.deepEqual(prior.players, oldWelcome.players);
  const peers = [fresh, modern, legacy, survivor];
  for (const peer of [fresh, modern, legacy]) {
    const players = (await peer.take("roster", isGroup)).players;
    assert.equal(players.find(p => p.id === legacy.id).skin, 5);
    assert.equal(players.find(p => p.id === fresh.id).skin, peer === legacy ? 2 : 11);
    assert.equal(players.find(p => p.id === modern.id).skin, peer === legacy ? 2 : 6);
  }
  for (const action of [5, 6, 11]) {
    fresh.send({ type: "act", action, target: legacy.id });
    for (const peer of peers) {
      const expected = action > 5 && (peer === legacy || peer === survivor) ? 2 : action;
      assert.deepEqual(await peer.take("act"), { type: "act", id: fresh.id, action: expected, target: legacy.id });
    }
  }
  legacy.send({ type: "act", action: 6, protocol: 2 });
  await legacy.take("error", e => e.message.includes("动作"));
  modern.send({ type: "join", name: "越界", skin: 12, protocol: 2 });
  await modern.take("error", e => e.message.includes("猫咪"));
  for (const action of [-1, 1.5, 12]) {
    modern.send({ type: "act", action });
    await modern.take("error", e => e.message.includes("动作"));
  }
  fresh.send({ type: "chat", text: "老吴——" });
  for (const peer of peers) {
    assert.deepEqual(await peer.take("chat"), { type: "chat", id: fresh.id, text: "老吴——" });
    assert(!peer.queue.some(m => m.type === "act"));
  }
  await fresh.join("新橘", 8, 2);
  for (const peer of [modern, legacy]) {
    const roster = await peer.take("roster", isGroup);
    assert.equal(roster.players.find(p => p.id === fresh.id).skin, peer === legacy ? 2 : 8);
  }
  // A successful legacy rejoin also resets the protocol of that connection.
  const downgraded = await fresh.join("新橘", 0);
  assert.equal(downgraded.players.find(p => p.id === modern.id).skin, 2);
  fresh.send({ type: "act", action: 11 });
  await fresh.take("error", e => e.message.includes("动作"));
  for (const peer of [fresh, modern, legacy]) peer.close();
  await survivor.take("roster", m => m.players.length === 1 && m.players[0].id === survivor.id);
  console.log("OK  mixed clients, pre-join pong, skin/action fallback, profile changes, validation");
}

async function checkSkinCompatibility(legacy) {
  const fresh = await connect();
  const old = await connect();
  const packed = await connect();
  const plain = await connect();
  const skin = (msg, peer) => msg.players.find(p => p.id === peer.id).skin;
  const safe = msg => assert(msg.players.every(p => Number.isInteger(p.skin) && p.skin >= 0 && p.skin < 6));
  const join = async (peer, name, skin, combat, skins) => {
    peer.send({ type: "join", protocol: 2, name, skin, combat, skins });
    const msg = await peer.take("welcome");
    if (peer.id) assert.equal(msg.id, peer.id);
    peer.id = msg.id;
    return msg;
  };
  // A 1.2.0 player who has not yet received the pack can fight but has only
  // six icons. A 1.2.1 client may wear a classic skin and still see all twelve.
  await join(fresh, "新版", 11, true, 12);
  const before = await join(old, "旧战斗", 1, true);
  safe(before);
  assert.equal(skin(before, fresh), 2);
  assert(before.players.find(p => p.id === fresh.id).combat);
  const ready = await join(packed, "资源已到", 6, false);
  assert.equal(skin(ready, fresh), 11); // Old build using a new skin, no flag.
  safe(await join(plain, "旧互动", 4, false, "12")); // No type coercion.
  for (const peer of [fresh, old, packed, plain, legacy]) {
    const roster = await peer.take("roster", m => m.players.length === 5);
    const extended = peer === fresh || peer === packed;
    assert.equal(skin(roster, fresh), extended ? 11 : 2);
    assert.equal(skin(roster, packed), extended ? 6 : 2);
    assert.equal(skin(roster, old), 1);
    assert.equal(skin(roster, plain), 4);
    if (!extended) safe(roster);
    assert.equal("battle" in roster.players[0], peer === fresh || peer === old);
  }
  old.send({ type: "battle", op: "on", skins: 12 });
  const initial = await old.take("battle");
  safe(initial);
  const full = await fresh.take("battle");
  assert.equal(skin(full, fresh), 11);
  assert.equal(skin(full, packed), 6);
  assert.deepEqual(initial, {
    ...full, players: full.players.map(p => p.skin < 6 ? p : { ...p, skin: 2 })
  });
  old.send({ type: "battle", op: "hit", action: 3, target: fresh.id });
  const hit = await old.take("battle");
  safe(hit);
  assert.equal(hit.damage, 19);
  assert.equal(hit.target, fresh.id);
  assert.equal((await fresh.take("battle")).players.find(p => p.id === fresh.id).battle.hp, 81);
  fresh.send({ type: "act", action: 11, target: old.id });
  for (const peer of [fresh, old, plain, packed, legacy]) {
    const act = await peer.take("act");
    assert.equal(act.action, peer === legacy ? 2 : 11);
    assert(!peer.queue.some(m => m.type === "battle"));
  }
  // Re-negotiate without leaving the shared arena. Keep id, state and the
  // real skins, even for players who were masked in an earlier snapshot.
  const upgraded = await join(old, "旧战斗", 1, true, 12);
  assert.equal(skin(upgraded, fresh), 11);
  assert.equal(skin(upgraded, packed), 6);
  assert(upgraded.players.find(p => p.id === old.id).battle.active);
  assert.equal(skin(await old.take("roster", m => m.players.length === 5), fresh), 11);
  safe(await join(old, "旧战斗", 1, true, "12"));
  safe(await old.take("roster", m => m.players.length === 5));
  const inferred = await join(old, "旧战斗", 8, true);
  assert.equal(skin(inferred, fresh), 11);
  old.send({ type: "battle", op: "off" });
  assert.equal(skin(await old.take("battle"), fresh), 11);
  assert.equal(skin(await fresh.take("battle"), old), 8);
  for (const peer of [fresh, old, packed, plain]) peer.close();
  await legacy.take("roster", m => m.players.length === 1);
  console.log("OK  five mixed peers, 6/12 icons in welcome, roster and battle, unchanged actions, live pack upgrade");
}

async function checkTimeout(live) {
  console.log("Waiting for real 15 s / 75 s timers with 25 s heartbeats...");
  const idle = await connect();
  await idle.join("闲猫", 1);
  const pending = await connect();
  const heartbeat = setInterval(() => live.send({ type: "ping" }), 25_000);
  try {
    // Local WebSocket proxies can take up to another 10 seconds to complete
    // a close handshake initiated by a hibernated object.
    await until(() => pending.ws.readyState >= WebSocket.CLOSING, "no-join timeout", 20_000);
    await until(() => pending.closed === 4001, "no-join close frame", 16_000);
    await until(() => idle.ws.readyState >= WebSocket.CLOSING, "no-heartbeat timeout", 69_000);
    await until(() => idle.closed === 4001, "no-heartbeat close frame", 16_000);
    await live.take("roster", m => m.players.length === 1 && m.players[0].id === live.id);
    assert.equal(live.ws.readyState, WebSocket.OPEN);
    live.send({ type: "chat", text: "醒了" });
    await live.take("chat", m => m.text === "醒了");
    console.log("OK  unjoined and inactive sockets timeout while the healthy cat stays online");
  } finally {
    clearInterval(heartbeat);
  }
}

// Windows x64, with the source client next to server: npm.cmd run test:network
function checkWindowsClient() {
  const framework = resolve(process.env.SystemRoot, "Microsoft.NET/Framework64/v4.0.30319");
  const output = resolve(".wrangler/NetworkCheck.exe");
  function run(exe, args) {
    const test = spawnSync(exe, args, { stdio: "inherit", timeout: 30000, windowsHide: true });
    if (test.error) throw test.error;
    assert.equal(test.status, 0, "Native client check failed: " + exe);
  }
  run(resolve(framework, "csc.exe"), [
    "/nologo", "/target:exe", "/langversion:5", "/codepage:65001", "/out:" + output,
    "/reference:System.Web.Extensions.dll", "/reference:" + resolve(framework, "WPF/WindowsBase.dll"),
    resolve("tests/NetworkCheck.cs"), resolve("../client/Network.cs"), resolve("../client/Endpoints.cs")
  ]);
  run(output, [endpoint]);
}

try {
  await until(() => fetch(http + "/health").then(r => r.ok, () => false), "Wrangler startup", 35000);
  if (process.argv.includes("--network")) checkWindowsClient();
  const survivor = await checkProtocol();
  await checkMixedVersions(survivor);
  await checkSkinCompatibility(survivor);
  await checkCombat(connect, survivor);
  if (process.argv.includes("--timeout")) await checkTimeout(survivor);
} finally {
  for (const p of all) p.close();
  await wait(150);
  runtime.kill();
}
