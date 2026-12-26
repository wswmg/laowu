# 老吴 · 自建签名更新

只想本地运行或开大厅时，可以跳过整个目录。默认构建不需要更新服务器、签名密钥或 Cloudflare 账号。此工具用于给**你自己编译并分发的客户端**提供程序和资源更新。示例不含可用账号、密钥、更新地址或发布目标。

以下命令在 Windows x64 的 Windows PowerShell 5.1 中执行，当前目录为本文件所在的 `releases`。只使用你信任的源码和自己编译的客户端。导出及预览会调用客户端的资源解析代码，不会启动游戏或连接大厅。

## 第一次构建

1. 选一个你能控制的 HTTPS 根地址。地址不能带子路径、查询参数或凭据。只需一个主地址，备用地址可留空。用自己的静态文件服务器即可，下面也提供了可选的 Workers 发布脚本。
2. 如果还没有 `../client/Endpoints.local.cs`，复制 `../client/Endpoints.example.cs` 为这个文件。将 `origin` 填为更新主地址，`mirror` 可填托管同一份文件的备用地址。不要把令牌写进客户端。大厅使用另外的 `primary` 和 `backup`。
3. 在本目录执行下列命令。首条命令在当前 Windows 用户下创建独立、随机命名的 RSA-3072 密钥容器。再次执行只核验现有密钥。第二条命令把公钥和更新地址编进客户端。

```powershell
.\init-key.ps1
..\client\build.ps1
.\export-content.ps1
.\prepare.ps1 -ContentVersion 1 -Notes '首次发布'
.\verify.ps1
.\preview.ps1
```

`export-content.ps1` 从内置资源生成 `content/config.json`，保留已有草稿。加上 `-WithFrames` 可把 132 张参考图另存到 `content/base-frames/`。把需要替换的图放到 `content/frames/`，参考图不会自动加入压缩包。预览图和差异报告在 `preview/`。

`prepare.ps1` 会核对内置公钥和更新地址，并让相应客户端实际解析资源。已签名的清单、程序和资源包写入 `public/`，上一版保存在 `snapshots/`。程序版本取自 EXE 的 FileVersion，格式为三段数字或末尾附加 `.0`。资源编号从 1 开始。

## 发布到自己的 HTTPS 站点

只上传 `public/` 里的三个文件，保持原文件名。在站点根目录先放好 `app-*.bin` 与 `pack-*.zip`，最后上传 `release.json`。让清单响应带 `Cache-Control: no-store`。三个路径都应直接返回对应文件，不应跳转、要求登录或返回网页。备用站点也需要同步相同文件。

完成后运行 `.\preview.ps1 -Online`，依次下载已签名客户端内置的主、备用地址上的文件，与本地版本核对。普通 `.\preview.ps1` 全程离线。首次把 `../client/老吴.exe` 通过可信渠道发给朋友。其他公钥签发的客户端无法接收此处的更新。

## 可选的 Workers 发布脚本

此方式只适用于以 `https://<Worker 名>.<你的子域>.workers.dev/` 为更新主地址的构建。请用独立的静态资源 Worker，避免覆盖大厅或已有服务。

1. 在本目录将 `wrangler.example.jsonc` 复制成 `wrangler.jsonc`。只填写你自己的 `name` 和 `account_id`，后者是 32 位十六进制账号标识。请保留有效 JSON 格式。
2. 按服务器说明安装 Node.js。若尚未安装项目依赖，在 `../server` 目录执行 `npm.cmd ci --include=dev --include=optional` 后回到本目录。在本机自行完成 Wrangler 授权，核对目标账号和 Worker 名称。脚本不会替你登录。
3. 执行 `.\publish.cmd --check` 预演。直接运行 `.\publish.cmd` 也只预演。缺少配置、签名无效或目标与内置主地址不符都会停止。
4. 确认预演结果后，显式执行 `.\publish.cmd --publish` 才会上传。另一种写法是 `.\publish.ps1 -Publish`。脚本只发布主站，会将三个文件复制到临时目录并附加静态响应头配置。备用站点请自行同步。

## 后续更新

| 变更 | 本地打包命令 |
| --- | --- |
| 只改资源并沿用现有程序 | `.\prepare.ps1 -ContentOnly -ContentVersion 2 -Notes '更新表情'` |
| 只改程序并沿用现有资源 | `.\prepare.ps1 -CodeOnly -Notes '修复显示问题'` |
| 同时改程序和资源 | `.\prepare.ps1 -ContentVersion 3 -Notes '新增玩法和配图'` |

改程序时提高 FileVersion 后重新编译，改资源时提高 ContentVersion。每次先完成本地校验和预览，再选择上面的发布方式。若改用别处保存的草稿，给预览和打包命令传入同一 `-ContentRoot` 目录。旧版本可用 `.\verify.ps1 -Directory 目录路径` 校验。

- 程序和 ZIP 各自上限 24 MiB。UTF-8 的 `config.json` 最多 16 KiB。文件名为 `frames/皮肤编号-姿势编号.png`，两项编号分别是 0～11 和 0～10，不带前导零。
- 使用宽高各 16～512 像素、8 位 RGBA、非交错 PNG。单张不超过 1280 KiB，图片合计不超过 1600 万像素，解压后全部文件合计不超过 32 MiB。
- 私钥仅在当前 Windows 用户的不可导出 CSP 容器中。妥善保留该 Windows 用户、`signing.local.json` 和 `public-key.xml`。本地签名配置仅记录随机容器标识和公钥指纹，复制文件不能迁移签名权。丢失密钥后，需要通过独立可信渠道重新分发内置新公钥的客户端。
- 避免将本地签名配置、账号配置和授权凭据提交到仓库。不要把整个 `releases/` 作为公开网站目录。
