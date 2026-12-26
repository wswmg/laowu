import { DurableObject } from "cloudflare:workers";
import { applyBattle, leaveBattle, snapshot } from "./combat.js";

const CAPACITY = 12;
const JOIN_MS = 15_000;
const IDLE_MS = 75_000;
const BURST = 8;
const REFILL_MS = 500;
const PING = '{"type":"ping"}';
const PONG = '{"type":"pong"}';
const OPEN = 1;

// A single named Durable Object coordinates every Windows client.
export default {
  fetch(request, env) {
    const path = new URL(request.url).pathname;
    if (request.method !== "GET") return new Response(null, { status: 405 });
    if (path === "/" || path === "/health") {
      return Response.json({ service: "laowu", version: 1 }, {
        headers: { "Cache-Control": "no-store" }
      });
    }
    if (path !== "/ws") return new Response(null, { status: 404 });
    if (request.headers.get("Upgrade")?.toLowerCase() !== "websocket") {
      return new Response("WebSocket required", { status: 426 });
    }
    return env.LOBBY.getByName("main").fetch(request);
  }
};

function clean(value, maxLength) {
  if (typeof value !== "string") return "";
  const s = value.trim().normalize("NFC");
  // Single-line bubbles only. Reject controls, broken surrogates and bidi overrides.
  if (!s || /[\p{Cc}\p{Cs}\u2028-\u202e\u2066-\u2069]/u.test(s) ||
      !/[^\p{Cf}\p{Z}]/u.test(s) || [...s].length > maxLength) return "";
  return s;
}

// Negotiate per socket at join, including after a hibernation or a profile change.
// Attachments from a previous version do not have a protocol field.
function validIndex(n, protocol) {
  return Number.isInteger(n) && n >= 0 && n <= (protocol === 2 ? 11 : 5);
}

// Protocol 2 also shipped with six icons. A socket may already have the new
// pack, even if it joined before this Worker learned the explicit skins flag.
function skinProtocol(viewer) {
  return viewer.protocol === 2 && (viewer.skins === 12 || viewer.skin >= 6) ? 2 : 1;
}

function send(socket, data) {
  try {
    if (socket.readyState === OPEN) socket.send(JSON.stringify(data));
  } catch {
    // A client disappearing during a broadcast must not affect the others.
    try { socket.close(1011, "Connection lost"); } catch {}
  }
}

function error(socket, message) {
  send(socket, { type: "error", message });
}

export class CatLobby extends DurableObject {
  constructor(ctx, env) {
    super(ctx, env);
    // The canonical 25-second heartbeat does not need to wake a sleeping object.
    ctx.setWebSocketAutoResponse(new WebSocketRequestResponsePair(PING, PONG));
  }

  sockets() {
    return this.ctx.getWebSockets().filter(ws => ws.readyState === OPEN);
  }

  online() {
    return this.sockets()
      .map(ws => ({ ws, state: ws.deserializeAttachment() }))
      .filter(({ state }) => state?.name)
      .sort((a, b) => a.state.opened - b.state.opened ||
        a.state.id.localeCompare(b.state.id));
  }

  players(online, protocol, combat = false, now = Date.now()) {
    return online.map(({ state }, index) => {
      const { id, name, skin } = state;
      const player = { id, name, skin: validIndex(skin, protocol) ? skin : 2 };
      if (combat) {
        player.combat = state.combat === true;
        player.battle = snapshot(state, index, online.length, now);
      }
      return player;
    });
  }

  broadcast(data, online = this.online(), legacy = data) {
    for (const { ws, state } of online) send(ws, state.protocol === 2 ? data : legacy);
  }

  // Both roster and battle packets contain all players. Share the same
  // recipient-specific projection without mutating anyone's actual skin.
  roster(online = this.online(), event = { type: "roster" }, now = Date.now()) {
    const groups = new Map();
    for (const { ws, state } of online) {
      if (event.type === "battle" && !state.combat) continue;
      const skins = skinProtocol(state);
      const version = state.combat ? skins + 2 : skins;
      if (!groups.has(version)) groups.set(version, this.players(online, skins, state.combat, now));
      send(ws, { ...event, combat: true, players: groups.get(version) });
    }
  }

  battle(id, data, now) {
    const online = this.online();
    const actor = online.find(p => p.state.id === id);
    if (!actor) return;
    const result = applyBattle(online, actor, data, now);
    if (result?.type === "battle") actor.state.seen = now;
    for (const p of online) if (p.dirty) p.ws.serializeAttachment(p.state);
    if (!result) return;
    if (result.type === "error") return send(actor.ws, result);
    this.roster(online, result, now);
  }

  async fetch() {
    const [client, server] = Object.values(new WebSocketPair());
    if (this.sockets().length >= CAPACITY) {
      server.accept();
      error(server, "大厅已满，请稍后再试");
      server.close(4003, "Lobby full");
    } else {
      const now = Date.now();
      // Attachments survive hibernation. No messages or names are written to SQL.
      this.ctx.acceptWebSocket(server);
      server.serializeAttachment({
        id: crypto.randomUUID(), name: "", skin: 0,
        opened: now, seen: now, credit: BURST, refill: now
      });
      const due = now + JOIN_MS;
      const next = await this.ctx.storage.getAlarm();
      if (next === null || due < next) await this.ctx.storage.setAlarm(due);
    }
    return new Response(null, { status: 101, webSocket: client });
  }

  webSocketMessage(ws, raw) {
    if (ws.readyState !== OPEN) return;
    const state = ws.deserializeAttachment();
    if (!state) return;
    const now = Date.now();
    if (typeof raw !== "string" || raw.length > 2048) {
      error(ws, "只支持简短的文字消息");
      ws.close(4002, "Unsupported frame");
      return;
    }
    let data;
    try { data = JSON.parse(raw); }
    catch { data = null; }
    if (data?.type === "battle" && state.name) return this.battle(state.id, data, now);

    // Battle input has its own cadence. Running or attacking must not use
    // the message budget for chat, profile changes or ordinary gestures.
    const credit = Math.min(BURST, state.credit + Math.max(0, now - state.refill) / REFILL_MS);
    if (credit < 1) return error(ws, "操作太快，请稍等一下");
    state.credit = credit - 1;
    state.refill = now;
    ws.serializeAttachment(state);
    if (!data) return error(ws, "消息格式有误");

    if (data?.type === "join") {
      const name = clean(data.name, 12);
      const protocol = data.protocol === 2 ? 2 : 1;
      const combat = protocol === 2 && data.combat === true;
      const skins = protocol === 2 && data.skins === 12 ? 12 : 6;
      if (!name) return error(ws, "昵称须为 1 到 12 个字");
      if (!validIndex(data.skin, protocol)) return error(ws, "请选择已有的猫咪");
      const changed = name !== state.name || data.skin !== state.skin || state.combat !== combat ||
        (state.skins === 12) !== (skins === 12);
      if (!combat) leaveBattle(state.fight);
      Object.assign(state, { name, skin: data.skin, protocol, combat, skins, seen: now });
      ws.serializeAttachment(state);
      const online = this.online();
      send(ws, { type: "welcome", id: state.id, combat: true, players: this.players(online, skinProtocol(state), combat, now) });
      if (changed) this.roster(online);
      return;
    }
    if (!state.name) return error(ws, "请先选择猫咪并起名");
    if (data?.type === "ping") {
      // Well-formed JSON heartbeat with noncanonical whitespace.
      state.seen = now;
      ws.serializeAttachment(state);
      return send(ws, { type: "pong" });
    }
    if (data?.type === "chat") {
      const text = clean(data.text, 80);
      if (!text) return error(ws, "消息须为 1 到 80 个字");
      state.seen = now;
      ws.serializeAttachment(state);
      return this.broadcast({ type: "chat", id: state.id, text });
    }
    if (data?.type === "act") {
      if (!validIndex(data.action, state.protocol)) return error(ws, "请选择已有的动作");
      const online = this.online();
      const target = data.target ?? "";
      if (target !== "" && !online.some(p => p.state.id === target)) {
        return error(ws, "这只猫已经下线了");
      }
      state.seen = now;
      ws.serializeAttachment(state);
      const act = { type: "act", id: state.id, action: data.action, target };
      return this.broadcast(act, online, act.action > 5 ? { ...act, action: 2 } : act);
    }
    error(ws, "无法识别这条消息");
  }

  webSocketClose(ws) {
    if (ws.deserializeAttachment()?.name) this.roster();
  }

  webSocketError(ws) {
    try { ws.close(1011, "Socket error"); } catch {}
    this.roster();
  }

  async alarm() {
    const now = Date.now();
    let next = Infinity;
    let changed = false;
    for (const ws of this.sockets()) {
      const state = ws.deserializeAttachment();
      const ping = this.ctx.getWebSocketAutoResponseTimestamp(ws)?.getTime() ?? 0;
      const expires = state.name
        ? Math.max(state.seen, ping) + IDLE_MS
        : state.opened + JOIN_MS;
      if (expires > now) {
        next = Math.min(next, expires);
        continue;
      }
      if (state.name) changed = true;
      ws.serializeAttachment(null);
      try { ws.close(4001, "Timed out"); } catch {}
    }
    if (changed) this.roster();
    if (next !== Infinity) await this.ctx.storage.setAlarm(next);
  }
}
