#requires -Version 5.1
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $fw 'csc.exe'
$common = @('/nologo','/codepage:65001','/langversion:5','/optimize+','/platform:anycpu',
    '/r:System.Web.Extensions.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/r:System.Xaml.dll')
foreach ($library in 'WindowsBase','PresentationCore','PresentationFramework') {
    $common += "/r:$fw\WPF\$library.dll"
}
$ids = @(0..13) + @(15..26)
$sources = @('Main.cs','Endpoints.cs','Stage.cs','Art.cs','Dialogs.cs','Network.cs','LiveContent.cs','Feed.cs',
    'Updates.cs','Connectivity.cs','Combat.cs','BattleInput.cs','Practice.cs','Drag.cs')
if (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'Endpoints.local.cs') -PathType Leaf) { $sources += 'Endpoints.local.cs' }
$sources += @(Get-ChildItem -LiteralPath $PSScriptRoot -Filter 'Motion*.cs' -File |
    Sort-Object Name | ForEach-Object { $_.Name })
$root = (Resolve-Path -LiteralPath $PSScriptRoot).ProviderPath
$name = '.build-' + [Guid]::NewGuid().ToString('N')
$tmp = Join-Path $root $name
$dest = Join-Path $root '老吴.exe'
$null = New-Item -ItemType Directory -Path $tmp
Push-Location -LiteralPath $tmp
try {
    $files = @('AssetBuild.cs','MotionArt.cs','IconBuild.cs') + $sources
    foreach ($id in $ids) { $files += "art\$id.png" }
    foreach ($file in $files) {
        if (!(Test-Path -LiteralPath "..\$file" -PathType Leaf)) { throw "缺少构建文件 $file" }
    }
    & $csc @common '/out:AssetBuild.exe' '..\AssetBuild.cs'
    if ($LASTEXITCODE -ne 0) { throw '图集工具编译失败' }
    # Use a consistent scale. Sheets 2 and 3 have absolute crop coordinates
    # and are always copied byte for byte.
    foreach ($profile in '800','784','752','720','688','640') {
        $sheets = "art-$profile"
        & .\AssetBuild.exe '..\art' $sheets $profile
        if ($LASTEXITCODE -ne 0) { throw '图集处理失败' }
        $size = (Get-ChildItem -LiteralPath $sheets -File | Measure-Object -Property Length -Sum).Sum
        if ($size -ge 23MB) { continue }
        $resources = foreach ($id in $ids) { "/resource:$sheets\$id.png,sprite$id" }
        & $csc @common @resources '/out:IconBuild.exe' '..\IconBuild.cs' '..\Art.cs' '..\MotionArt.cs'
        if ($LASTEXITCODE -ne 0) { throw '图标工具编译失败' }
        & .\IconBuild.exe
        if ($LASTEXITCODE -ne 0) { throw '图标生成失败，请核对图集和裁切范围' }
        $client = @('/r:System.Net.Http.dll','/r:System.IO.Compression.dll',
            '/target:winexe',
            '/win32icon:LaoWu.ico','/out:老吴.exe')
        if (Test-Path -LiteralPath '..\..\releases\public-key.xml' -PathType Leaf) {
            $client += '/resource:..\..\releases\public-key.xml,releasePublicKey'
        }
        $code = @($sources | ForEach-Object { "..\$_" })
        & $csc @common @resources @client @code
        if ($LASTEXITCODE -ne 0) { throw '客户端编译失败' }
        $app = Get-Item -LiteralPath '.\老吴.exe'
        if ($app.Length -ge 23MB) { continue }
        [IO.File]::Copy((Join-Path $tmp 'LaoWu.ico'),(Join-Path $root 'LaoWu.ico'),$true)
        [IO.File]::Copy($app.FullName,$dest,$true)
        Write-Host ('已编译老吴 {0}，{1:N0} 字节（{2:N2} MiB），图集方案 {3}' -f
            $app.VersionInfo.FileVersion,$app.Length,($app.Length / 1MB),$profile)
        return
    }
    throw '各图集方案均超出 23 MiB 目标，保留原有程序。'
} finally {
    Pop-Location
    $resolved = (Resolve-Path -LiteralPath $tmp).ProviderPath
    if ([IO.Path]::GetDirectoryName($resolved) -eq $root -and
        [IO.Path]::GetFileName($resolved) -ceq $name -and $name -cmatch '^\.build-[0-9a-f]{32}$' -and
        !((Get-Item -LiteralPath $resolved -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
