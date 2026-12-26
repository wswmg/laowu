# 老吴联机大厅

一个 Cloudflare Worker 配合一个 SQLite 模式的 Durable Object，所有玩家进入同一大厅。大厅允许 12 个同时连接，适合三五位朋友一起玩。可以先在本机测试，远程联机只需一人部署。

## 本机运行

使用 Node.js 22.24 或更新版本。在本目录运行下列命令。Windows PowerShell 可将 `npm` 写为 `npm.cmd`。

```sh
npm ci
npm test
npm run dev
```

服务只监听本机。打开 `http://127.0.0.1:8787/health` 应能看到包含 `"service":"laowu"` 的 JSON。右键猫咪，进入「大厅设置」→「修改大厅地址」，填入 `ws://127.0.0.1:8787/ws`。按 Ctrl+C 停止服务。

Windows x64 上也可直接运行 `local.cmd`，脚本会在本目录安装缺少的工具。回环地址只对本机生效，远程玩家需要可访问的 HTTPS 或 WSS 地址。

## 联机测试

- `npm test` 启动隔离的本地 Worker，检查加入、换装、聊天、动作、心跳、重连、战斗、容量、限频和不同版本客户端同场时的兼容性。
- `npm run test:timeout` 额外等待未加入和失联连接真正超时，约需 90 秒。
- `npm run test:network` 在 Windows x64 上使用 .NET Framework 4.8 的 C# 编译器，将 `../client/Network.cs`、`../client/Endpoints.cs` 和测试程序一起编译，用两个客户端联机。
- `deploy.cmd --check` 检查地址转换并预演打包，不会发布或更改游戏连接地址。

## 自建远程大厅

1. 在自己的 Cloudflare 账号下启用 Workers 和 [workers.dev 子域名](https://developers.cloudflare.com/workers/configuration/routing/workers-dev/)。
2. 把 `wrangler.jsonc` 的示例名称 `example-cat-lobby` 改成自己的 Worker 名。请先确认同名服务未用于其他项目。保留 `LOBBY` 绑定、`CatLobby` 类名和初始迁移配置。
3. 在 Windows x64 上运行 `deploy.cmd --publish`，在浏览器中核对账号并授权。脚本将创建或更新该 Worker，成功后把地址写入同级 `client` 下的 `server.txt`。单独双击脚本只会预演。
4. 也可以在本目录依次运行 `npx wrangler login` 和 `npx wrangler deploy`。手动发布后，将部署返回的 HTTPS 地址转换成 `wss://你的域名/ws`，以 UTF-8 单独写进游戏程序旁的 `server.txt`，或在游戏内修改大厅地址。
5. 从两台电脑分别加入，确认可以看到彼此并互发气泡。朋友只需要游戏和大厅地址。分发时请保留程序旁的 `server.txt`，不要提交自己的地址、`.wrangler`、账号配置或授权信息。

如需另一个访问入口，可以按 [备用入口说明](../backup/README.md) 将 Pages 绑定到同一个 Worker。

## 大厅行为

任何知道公开地址的人都可以进入，看到在线昵称和之后的对话。昵称可重复，聊天和动作只实时转发，服务不会将它们保存到数据库。别在公共大厅发送敏感内容。

每次连接使用临时编号。客户端每 25 秒发送心跳，未加入的连接约 15 秒后释放，失联连接约 75 秒后移除。客户端通过 `protocol: 2`、`combat: true`、`skins: 12` 声明支持的能力。旧版看不到的皮肤会显示为 2 号猫，不支持战斗的玩家不会被攻击。
