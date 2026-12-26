import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import { existsSync, mkdirSync, readFileSync, renameSync, writeFileSync } from "node:fs";
import { resolve } from "node:path";

process.chdir(resolve(import.meta.dirname, ".."));

// Leave stdin/stdout attached so Cloudflare's login, account choices and
// workers.dev registration prompts work on a first-time deployment.
function wrangler(args, settings = {}) {
  const proc = spawnSync(process.execPath, ["node_modules/wrangler/bin/wrangler.js", ...args], {
    stdio: "inherit", env: { ...process.env, ...settings }
  });
  if (proc.error) throw proc.error;
  if (proc.status !== 0) throw new Error("Wrangler 未完成操作，请检查上方提示。");
}

function getEndpoint(lines) {
  for (const line of lines.trim().split(/\r?\n/).reverse()) {
    if (!line.trim()) continue;
    const row = JSON.parse(line);
    if (row.type !== "deploy" || !Array.isArray(row.targets)) continue;
    for (const target of row.targets) {
      if (typeof target !== "string" ||
          !/^https:\/\/[0-9a-z-]+\.[0-9a-z-]+\.workers\.dev\/?$/i.test(target)) continue;
      const url = new URL(target);
      if (url.hostname.split(".")[0] !== row.worker_name) continue;
      return "wss://" + url.hostname + "/ws";
    }
  }
  throw new Error("未读到新服务地址。请从 Cloudflare 控制台复制服务域名，按 README 手动填写。");
}

function setEndpoint(path, url) {
  const pending = path + "." + process.pid + ".tmp";
  writeFileSync(pending, url + "\r\n", { encoding: "utf8", flag: "wx" });
  renameSync(pending, path);
}

function main(mode) {
  const output = resolve(".wrangler");
  mkdirSync(output, { recursive: true });
  if (mode === "--check") {
    const example = { type: "deploy", worker_name: "example-cat-lobby",
      targets: ["https://example-cat-lobby.example.workers.dev"] };
    const url = getEndpoint(JSON.stringify(example));
    const mock = resolve(output, "server-test.txt");
    setEndpoint(mock, url);
    assert.equal(readFileSync(mock, "utf8"), "wss://example-cat-lobby.example.workers.dev/ws\r\n");
    assert.throws(() => getEndpoint('{"type":"deploy","targets":[]}'));
    wrangler(["deploy", "--dry-run"]);
    console.log("本地打包检查通过。没有联网部署，也没有更改客户端设置。");
    return;
  }
  if (mode !== "--publish") throw new Error("请通过 deploy.cmd 运行。");
  const client = resolve("../client");
  if (!existsSync(client)) throw new Error("请先完整解压，让 client 和 server 位于同一个目录。");
  console.log("《老吴》只需部署者登录。请在浏览器授权 Cloudflare。");
  console.log("将发布一个公共大厅。首次使用时，按提示选择一个未占用的 workers.dev 子域名。");
  wrangler(["login"]);
  const report = resolve(output, "deploy-" + Date.now() + ".jsonl");
  wrangler(["deploy"], { WRANGLER_OUTPUT_FILE_PATH: report });
  if (!existsSync(report)) throw new Error("没有收到部署报告，未修改客户端设置。");
  const endpoint = getEndpoint(readFileSync(report, "utf8"));
  const destination = resolve(client, "server.txt");
  setEndpoint(destination, endpoint);
  console.log("发布完成，联机地址已写入 " + destination);
  console.log(endpoint);
  console.log("重新打开游戏测试连接。分发时请把 server.txt 放在游戏程序旁。");
}

try { main(process.argv[2]); }
catch (e) {
  console.error(e.message);
  process.exitCode = 1;
}
