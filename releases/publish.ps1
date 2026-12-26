#requires -Version 5.1
[CmdletBinding()]
param([switch]$Publish)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'ReleaseTools.ps1')

$configPath = Join-Path $PSScriptRoot 'wrangler.jsonc'
if (-not (Test-Path -LiteralPath $configPath -PathType Leaf)) {
    throw '尚未配置发布目标。请把 wrangler.example.jsonc 复制为 wrangler.jsonc，填写自己的 name 和 account_id。'
}
Assert-LaoWuPath $configPath
$config = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($configPath))
if (@($config.PSObject.Properties).Count -ne 6 -or $config.name -isnot [string] -or
    $config.name -cnotmatch '\A[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\z' -or
    $config.account_id -isnot [string] -or $config.account_id -cnotmatch '\A[a-f0-9]{32}\z') {
    throw '请在 wrangler.jsonc 中填写独立的 Worker 名称和自己的 32 位账号 ID。'
}
if ($config.compatibility_date -cne '2026-06-01' -or
    $config.workers_dev -isnot [bool] -or !$config.workers_dev -or
    $config.preview_urls -isnot [bool] -or $config.preview_urls -or
    @($config.assets.PSObject.Properties).Count -ne 3 -or
    $config.assets.directory -cne './public' -or $config.assets.html_handling -cne 'none' -or
    $config.assets.not_found_handling -cne 'none') {
    throw '静态资源配置与模板不一致。请仅修改 name 和 account_id。'
}

$source = Join-Path $PSScriptRoot 'public'
$release = Assert-LaoWuRelease $source
$hosts = Get-LaoWuUpdateSources (Join-Path $source $release.code.file)
$origin = [Uri]$hosts.Origin
$pattern = '\A' + [Regex]::Escape($config.name) + '\.[a-z0-9-]+\.workers\.dev\z'
if (!$origin.IsDefaultPort -or $origin.Host -cnotmatch $pattern) {
    throw '已签名客户端的更新主地址与目标 Worker 名称不一致。使用自定义域名时请自行托管 public/ 中的三个文件。'
}
$server = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\server'))
$node = Join-Path $server 'node_modules\node-win-x64\bin\node.exe'
$cli = Join-Path $server 'node_modules\wrangler\bin\wrangler.js'
if (-not (Test-Path -LiteralPath $node -PathType Leaf) -or -not (Test-Path -LiteralPath $cli -PathType Leaf)) {
    throw '未找到本地 Wrangler。请按 README.md 在 server 目录安装工具依赖。'
}

# _headers is configuration read by Wrangler, not a fourth public asset.
# This temporary deployment snapshot keeps the signed directory unmodified.
$id = [Guid]::NewGuid().ToString('N')
$name = '.publish-' + $id
$stage = Join-Path $PSScriptRoot $name
$assets = Join-Path $stage 'public'
$null = [IO.Directory]::CreateDirectory($assets)
try {
    foreach ($file in @('release.json', $release.code.file, $release.pack.file)) {
        [IO.File]::Copy((Join-Path $source $file), (Join-Path $assets $file))
    }
    $null = Assert-LaoWuRelease $assets
    [IO.File]::WriteAllText((Join-Path $stage 'wrangler.jsonc'),
        (ConvertTo-Json -InputObject $config -Depth 5), $script:LaoWuUtf8)
    $headers = @"
/*
  X-Content-Type-Options: nosniff
  X-Robots-Tag: noindex
/
  Cache-Control: no-store, max-age=0, must-revalidate
/release.json
  Cache-Control: no-store, max-age=0, must-revalidate
  Content-Type: application/json; charset=utf-8
/$($release.code.file)
  Cache-Control: public, max-age=31536000, immutable
  Content-Type: application/octet-stream
/$($release.pack.file)
  Cache-Control: public, max-age=31536000, immutable
  Content-Type: application/zip
"@
    [IO.File]::WriteAllText((Join-Path $assets '_headers'), $headers, $script:LaoWuUtf8)
    $arguments = @('deploy','--config','wrangler.jsonc')
    if (-not $Publish) { $arguments += '--dry-run' }
    $old = @{}
    $settings = @{
        CI = 'true'; WRANGLER_SEND_METRICS = 'false'; WRANGLER_HIDE_BANNER = 'true'
        CLOUDFLARE_ACCOUNT_ID = $config.account_id
        WRANGLER_LOG_PATH = (Join-Path $stage 'logs'); CLOUDFLARE_LOAD_DEV_VARS_FROM_DOT_ENV = 'false'
    }
    Push-Location -LiteralPath $stage
    try {
        foreach ($key in $settings.Keys) {
            $old[$key] = [Environment]::GetEnvironmentVariable($key)
            [Environment]::SetEnvironmentVariable($key, $settings[$key])
        }
        $mode = if ($Publish) { '发布' } else { '预演' }
        Write-Host "$mode $($origin.Host) | 程序 $($release.version) | 资源 $($release.contentVersion)"
        & $node $cli @arguments
        if ($LASTEXITCODE -ne 0) { throw "Wrangler exited $LASTEXITCODE. No login was attempted by this script." }
    } finally {
        foreach ($key in $old.Keys) { [Environment]::SetEnvironmentVariable($key, $old[$key]) }
        Pop-Location
    }
} finally {
    $resolved = (Resolve-Path -LiteralPath $stage).Path
    Assert-LaoWuPath $resolved -Directory
    if ([IO.Path]::GetDirectoryName($resolved) -ne (Resolve-Path -LiteralPath $PSScriptRoot).Path -or
        [IO.Path]::GetFileName($resolved) -cne $name -or $name -cnotmatch '^\.publish-[0-9a-f]{32}$') {
        throw "Expected an isolated staging directory. Preserving $stage."
    }
    Remove-Item -LiteralPath $resolved -Recurse -Force
}
