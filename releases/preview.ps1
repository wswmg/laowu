#requires -Version 5.1
[CmdletBinding()]
param(
    [string]$ContentRoot,
    [string]$OutDir,
    [switch]$Online
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'ReleaseTools.ps1')
. (Join-Path $PSScriptRoot 'PreviewTools.ps1')
$baseline = Join-Path $PSScriptRoot 'public'
if (!$ContentRoot) { $ContentRoot = Join-Path $PSScriptRoot 'content' }
if (!$OutDir) { $OutDir = Join-Path $PSScriptRoot 'preview' }
$null = [IO.Directory]::CreateDirectory($OutDir)
$OutDir = (Resolve-Path -LiteralPath $OutDir).ProviderPath
Assert-LaoWuPath $OutDir -Directory
$picture = Join-Path $OutDir '动作预览.png'
$report = Join-Path $OutDir '检查结果.txt'
$archive = Join-Path $PSScriptRoot ('.draft-' + [guid]::NewGuid().ToString('N') + '.zip')
$lines = [Collections.Generic.List[string]]::new()
function Add-CheckLine ([string]$Line) {
    $lines.Add($Line)
    Write-Host $Line
}
try {
    Add-CheckLine ('老吴  /  热更新检查    ' + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss K'))
    Add-CheckLine '本次不会签名、上传或更改正在运行的游戏。'
    $release = Assert-LaoWuRelease $baseline
    $sources = Get-LaoWuUpdateSources (Join-Path $baseline $release.code.file)
    $v = $release.contentVersion
    Add-CheckLine "本地正式版签名及文件校验通过    程序 $($release.version)    资源 $v"
    $errors = 0
    if ($Online) {
        $hosts = [ordered]@{'主入口'=$sources.Origin}
        if ($sources.Contains('Mirror')) { $hosts['备用入口'] = $sources.Mirror }
        foreach ($row in $hosts.GetEnumerator()) {
            try {
                Test-LaoWuEndpoint $row.Value $baseline $release
                Add-CheckLine "$($row.Key)通过    清单、资源包和程序与本地正式版一致"
            } catch { $errors++; Add-CheckLine "$($row.Key)未通过    $($_.Exception.Message)" }
        }
    } else { Add-CheckLine '离线预览，未检查网络。' }
    $ContentRoot = (Resolve-Path -LiteralPath $ContentRoot).ProviderPath
    New-LaoWuPack $ContentRoot $archive
    $app = Join-Path $baseline $release.code.file
    $pack = Join-Path $baseline $release.pack.file
    Invoke-LaoWuRender $app $archive $picture
    $config = Read-LaoWuConfig $archive
    Add-CheckLine "草稿加载通过    $($config.titles.Count) 只猫    $($config.titles.Count * 11) 张姿势图    $($config.moves.Count) 个互动动作"
    $changes = @(Get-LaoWuChanges $pack $archive)
    if ($changes.Count -eq 0) {
        Add-CheckLine '草稿与正式资源一致。无需发布。'
    } else {
        Add-CheckLine '草稿与正式版的差异如下'
        foreach ($change in $changes) { Add-CheckLine "  $change" }
    }
    if ($errors) { throw '部分在线文件未能核对，请先核实网络和版本。' }
    Add-CheckLine "按本地底稿计算，下一个可用资源编号为 $($v + 1)。"
    Add-CheckLine '检查完成，最新预览见同目录的「动作预览.png」。'
} catch {
    Add-CheckLine ('检查未通过    ' + $_.Exception.Message)
    Add-CheckLine '预览图可能来自上一次成功的检查，请以本次结果为准。'
    throw
} finally {
    if (Test-Path -LiteralPath $archive -PathType Leaf) { Remove-Item -LiteralPath $archive }
    [IO.File]::WriteAllLines($report,$lines,[Text.UTF8Encoding]::new($true))
}
