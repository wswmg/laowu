[CmdletBinding()]
param(
    [switch]$SelfTest,
    [string]$Screenshot,
    [ValidateRange(1,12)][int]$Clip = 1,
    [ValidateRange(0,3000)][int]$Frame = 34,
    [switch]$DesktopSize,
    [string]$Output = (Join-Path $PSScriptRoot '老吴动作室.exe')
)
$ErrorActionPreference = 'Stop'
$Output = [IO.Path]::GetFullPath($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output))
if ($Screenshot) { $Screenshot = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Screenshot) }
$fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $fw 'csc.exe'
Push-Location -LiteralPath $PSScriptRoot
try {
    $flags = @('/nologo','/langversion:5','/optimize+','/target:winexe','/platform:anycpu','/codepage:65001',
        '/r:System.Xaml.dll','/main:LaoWu.PreviewLab',"/out:$Output")
    foreach ($lib in 'WindowsBase','PresentationCore','PresentationFramework') {
        $flags += "/r:$fw\WPF\$lib.dll"
    }
    if (Test-Path -LiteralPath '.\LaoWu.ico') { $flags += '/win32icon:LaoWu.ico' }
    $sprites = @(0..13) + @(15..26)
    foreach ($i in $sprites) {
        if (-not (Test-Path -LiteralPath ".\art\$i.png")) { throw "缺少 art\$i.png" }
        $flags += "/resource:art\$i.png,sprite$i"
    }
    $sources = @('PreviewLab.cs','Art.cs','Stage.cs','Combat.cs','Practice.cs','Drag.cs')
    $sources += @(Get-ChildItem -LiteralPath '.' -Filter 'Motion*.cs' -File | ForEach-Object { $_.Name })
    & $csc @flags @sources
    if ($LASTEXITCODE -ne 0) { throw '动作室编译失败' }
    Write-Output "已编译 $Output，共 $($sprites.Count) 张图集"
    if ($SelfTest -or $Screenshot) {
        $params = @()
        if ($SelfTest) { $params += '--self-test' }
        if ($Screenshot) {
            $params += @('--screenshot',$Screenshot,'--clip',"$Clip",'--frame',"$Frame")
            if ($DesktopSize) { $params += '--desktop-size' }
        }
        & $Output @params | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "界面自测失败，退出码 $LASTEXITCODE" }
        if ($SelfTest) { Write-Output '已通过交互与回放自测' }
        if ($Screenshot) { Write-Output "已保存 $Screenshot" }
    }
} finally { Pop-Location }
