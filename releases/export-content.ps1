#requires -Version 5.1
[CmdletBinding()]
param([switch]$WithFrames)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
# Read the built-in defaults from the developer's own Windows client.
if ($PSVersionTable.PSEdition -ne 'Desktop' -or [Threading.Thread]::CurrentThread.ApartmentState -ne 'STA') {
    $opts = @()
    if ($WithFrames) { $opts += '-WithFrames' }
    & "$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -NonInteractive -STA -File $PSCommandPath @opts
    if ($LASTEXITCODE -ne 0) { throw '资源导出失败' }
    return
}
Add-Type -AssemblyName WindowsBase,PresentationCore,PresentationFramework,System.Web.Extensions
. (Join-Path $PSScriptRoot 'ReleaseTools.ps1')
Assert-LaoWuPath $PSScriptRoot -Directory
$root = Join-Path $PSScriptRoot 'content'
$config = Join-Path $root 'config.json'
$frames = Join-Path $root 'frames'
$examples = Join-Path $root 'base-frames'
$exe = Join-Path $PSScriptRoot '..\client\老吴.exe'
Assert-LaoWuPath $exe
$null = [IO.Directory]::CreateDirectory($root)
Assert-LaoWuPath $root -Directory
$null = [IO.Directory]::CreateDirectory($frames)
Assert-LaoWuPath $frames -Directory
if ($WithFrames -and (Test-Path -LiteralPath $examples)) {
    throw '已有 content/base-frames，请先备份并移走旧的参考图。'
}
$assembly = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($exe))
$flags = [Reflection.BindingFlags]'Static,Public,NonPublic'
$art = $assembly.GetType('LaoWu.Art',$true)
$art.GetMethod('Load',$flags).Invoke($null,$null)
$bundle = $art.GetField('Current',$flags).GetValue($null)
function Read-Setting([string]$Name) {
    return ,$bundle.GetType().GetField($Name,[Reflection.BindingFlags]'Instance,Public,NonPublic').GetValue($bundle)
}
if (!(Test-Path -LiteralPath $config)) {
    $titles = Read-Setting 'Titles'
    $moves = Read-Setting 'Moves'
    $captions = Read-Setting 'Captions'
    $durations = Read-Setting 'Durations'
    $sequences = Read-Setting 'Sequences'
    $actions = for ($i=0; $i -lt $moves.Length; ++$i) {
        $row = [ordered]@{title=$moves[$i]; caption=$captions[$i]}
        if ($i -ge 6) { $row.poses = $sequences[$i]; $row.duration = $durations[$i] }
        $row
    }
    $settings = [ordered]@{
        titles = $titles; moves = $actions
        chat = [ordered]@{
            base = Read-Setting 'ChatBase'; perChar = Read-Setting 'ChatPerChar'
            min = Read-Setting 'ChatMin'; max = Read-Setting 'ChatMax'
        }
        wander = [ordered]@{min = Read-Setting 'WanderMin'; max = Read-Setting 'WanderMax'}
    }
    $data = $script:LaoWuUtf8.GetBytes((ConvertTo-Json -InputObject $settings -Depth 10))
    $file = [IO.File]::Open($config,[IO.FileMode]::CreateNew)
    try { $file.Write($data,0,$data.Length) } finally { $file.Dispose() }
    Write-Host '已从本地客户端生成 content/config.json。'
} else {
    Assert-LaoWuPath $config
    Write-Host '保留已有的 content/config.json。'
}
$archive = Join-Path $PSScriptRoot ('.draft-' + [guid]::NewGuid().ToString('N') + '.zip')
try {
    New-LaoWuPack $root $archive
    $parser = $assembly.GetType('LaoWu.LiveContent',$true).GetMethod('Parse',$flags)
    $params = [object[]]::new(1)
    $params[0] = [IO.File]::ReadAllBytes($archive)
    $null = $parser.Invoke($null,$params)
    Write-Host '当前配置和覆盖图已通过本地客户端解析。'
} finally {
    if ([IO.File]::Exists($archive)) { [IO.File]::Delete($archive) }
}
if (!$WithFrames) { return }

# Reference images are never packaged automatically. Copy selected edits into frames/.
$null = [IO.Directory]::CreateDirectory($examples)
Assert-LaoWuPath $examples -Directory
$poses = Read-Setting 'Frames'
for ($skin=0; $skin -lt $poses.GetLength(0); ++$skin) {
    for ($pose=0; $pose -lt $poses.GetLength(1); ++$pose) {
        $src = $poses[$skin,$pose]
        $edge = [Math]::Max($src.PixelWidth,$src.PixelHeight)
        if ($edge -gt 480) {
            $scale = 480.0 / $edge
            $src = [Windows.Media.Imaging.TransformedBitmap]::new($src,[Windows.Media.ScaleTransform]::new($scale,$scale))
        }
        $w = $src.PixelWidth
        $h = $src.PixelHeight
        $format = [Windows.Media.PixelFormats]::Bgra32
        $source = [Windows.Media.Imaging.FormatConvertedBitmap]::new($src,$format,$null,0)
        $data = [byte[]]::new(4 * $w * $h)
        $source.CopyPixels($data,4 * $w,0)
        $image = [Windows.Media.Imaging.BitmapSource]::Create($w,$h,96,96,$format,$null,$data,4 * $w)
        $encoder = [Windows.Media.Imaging.PngBitmapEncoder]::new()
        $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($image))
        $file = [IO.File]::Open((Join-Path $examples "$skin-$pose.png"),[IO.FileMode]::CreateNew)
        try { $encoder.Save($file) } finally { $file.Dispose() }
    }
}
Write-Host "已导出 $($poses.Length) 张基础帧参考图到 content/base-frames。只把修改过的图放入 content/frames。"
