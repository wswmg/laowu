# 老吴备用入口

这是一个可选的 Cloudflare Pages 项目。它通过服务绑定连接[已部署的联机大厅](../server/README.md)，两个入口共用同一份在线名单。首页提供 HTTP 和 WebSocket 自检，不会加入大厅。

## 配置和发布

1. 先部署自己的大厅。在本目录的 `wrangler.jsonc` 中，把 `name` 从 `example-cat-portal` 改为可用的 Pages 项目名。
2. 将 `services[0].service` 从 `example-cat-lobby` 改成已部署的 Worker 名，与 `../server/wrangler.jsonc` 的 `name` 一致。Pages 和 Worker 应在同一个 Cloudflare 账号下。保留绑定名 `LOBBY` 和输出目录 `./public`。
3. 本项目使用 Pages 高级模式，入口是 `public/_worker.js`，首页由 Pages 提供的 `ASSETS` 绑定读取。无需额外的构建命令或第二个 Durable Object。
4. 在 `../server` 运行过 `npm ci` 后，回到本目录。以下 Windows PowerShell 命令使用本项目的 Wrangler，项目已经存在时跳过创建步骤。按需把生产分支名 `main` 换成自己的分支。

```powershell
$wrangler = '..\server\node_modules\.bin\wrangler.cmd'
$project = (Get-Content -Raw .\wrangler.jsonc | ConvertFrom-Json).name
& $wrangler login
& $wrangler pages project create $project --production-branch main
& $wrangler pages deploy .\public --project-name $project --branch main
```

打开部署结果中的 Pages 首页，确认「大厅服务」和「实时连接」均显示正常。复制页面生成的 WebSocket 地址，在游戏里选择「大厅设置」→「修改大厅地址」。页面根据当前域名生成地址，绑定自己的域名后无需再改 HTML。

如需在客户端内置备用地址，可将 `../client/Endpoints.example.cs` 复制为 `Endpoints.local.cs`，在本地分别填写主大厅 `primary` 和备用入口 `backup`，然后重新编译。

## 可选的更新镜像

默认 `vars.UPDATE_ORIGIN` 为空，更新路径返回 404，大厅和自检仍然可用。仅在已配置自己的签名更新服务时，才填写该服务的 HTTPS 根地址，例如 `https://updates.example.org`。不要填写备用入口自身、子目录、查询参数或登录信息。

入口只代理 `/release.json`、`/app-<64位小写十六进制哈希>.bin`、`/pack-<64位小写十六进制哈希>.zip` 的 GET 请求，不把访客的请求头或查询参数转交给更新源，也不跟随重定向。客户端需要配置对应的更新源、镜像和验签公钥。
