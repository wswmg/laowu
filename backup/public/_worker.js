const assets = /^\/(?:app-[0-9a-f]{64}\.bin|pack-[0-9a-f]{64}\.zip)$/;

function fail(status) {
  return new Response(null, { status, headers: { "Cache-Control": "no-store" } });
}

async function update(path, env, self) {
  // Only the deployer's configuration can select the upstream. An unconfigured
  // portal still serves the game lobby, but has no public update routes.
  const value = env.UPDATE_ORIGIN?.trim();
  if (!value) return fail(404);
  const upstreamUrl = new URL(value);
  if (upstreamUrl.protocol !== "https:" || upstreamUrl.origin === self ||
      upstreamUrl.username || upstreamUrl.password || upstreamUrl.pathname !== "/" ||
      upstreamUrl.search || upstreamUrl.hash) return fail(502);
  // Do not pass through request headers, query parameters or redirects.
  const manifest = path === "/release.json";
  const upstream = await fetch(upstreamUrl.origin + path, { method: "GET", redirect: "manual" });
  if (upstream.status !== 200) {
    if (upstream.body) await upstream.body.cancel();
    return fail(upstream.status === 404 ? 404 : 502);
  }
  const mime = manifest ? "application/json; charset=utf-8"
    : path.endsWith(".bin") ? "application/octet-stream" : "application/zip";
  return new Response(upstream.body, {
    headers: {
      "Content-Type": mime,
      "Cache-Control": manifest ? "no-store, max-age=0, must-revalidate" : "public, max-age=31536000, immutable",
      "X-Content-Type-Options": "nosniff"
    }
  });
}

export default {
  async fetch(request, env) {
    if (request.method !== "GET") return fail(405);
    const url = new URL(request.url);
    const path = url.pathname;
    try {
      if (path === "/ws" || path === "/health") {
        // Return the original response unchanged to preserve the WebSocket.
        return await env.LOBBY.fetch(request);
      }
      if (path === "/release.json" || assets.test(path)) return await update(path, env, url.origin);
      if (path === "/") {
        const page = await env.ASSETS.fetch(new Request(url.origin + "/"));
        if (page.status !== 200) return fail(503);
        const socketOrigin = (url.protocol === "https:" ? "wss://" : "ws://") + url.host;
        return new Response(page.body, {
          headers: {
            "Content-Type": "text/html; charset=utf-8",
            "Cache-Control": "no-store",
            "Referrer-Policy": "no-referrer",
            "X-Content-Type-Options": "nosniff",
            "Content-Security-Policy": "default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; connect-src 'self' " + socketOrigin + "; base-uri 'none'; form-action 'none'; frame-ancestors 'none'"
          }
        });
      }
      return fail(404);
    } catch {
      return fail(502);
    }
  }
};
