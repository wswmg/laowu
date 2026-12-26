$ErrorActionPreference='Stop'
$dir=(Get-Item -LiteralPath (Join-Path $PSScriptRoot '..\client')).FullName
$framework=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$oldTemp=$env:TEMP
$oldTmp=$env:TMP
Push-Location -LiteralPath $PSScriptRoot
try {
    $env:TEMP=$PSScriptRoot
    $env:TMP=$PSScriptRoot
    $args=@('/nologo','/langversion:5','/codepage:65001','/main:LaoWu.DragTests','/out:DragTests.exe','/r:System.Web.Extensions.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/r:System.Xaml.dll','/r:System.Net.Http.dll','/r:System.IO.Compression.dll')
    foreach($lib in 'WindowsBase','PresentationCore','PresentationFramework'){$args+="/r:$framework\WPF\$lib.dll"}
    foreach($f in (Get-ChildItem -LiteralPath (Join-Path $dir 'art') -Filter '*.png')){
        if($f.BaseName -match '^\d+$'){$args+="/resource:$($f.FullName),sprite$($f.BaseName)"}
    }
    foreach($f in 'Main','Endpoints','Art','Dialogs','Network','LiveContent','Feed','Updates','Connectivity','Combat','BattleInput','Practice','Drag'){$args+=Join-Path $dir "$f.cs"}
    foreach($f in (Get-ChildItem -LiteralPath $dir -Filter 'Motion*.cs')){$args+=$f.FullName}
    $stage=[IO.File]::ReadAllText((Join-Path $dir 'Stage.cs'))
    if(!$stage.Contains('UpdateDrag(now)') -or !$stage.Contains('DragStep(p,now,dt)')) { throw 'Missing drag hooks' }
    & "$framework\csc.exe" @args (Join-Path $dir 'Stage.cs') '.\DragTests.cs'
    if($LASTEXITCODE -ne 0){throw 'compile error'}
    & '.\DragTests.exe'
    if($LASTEXITCODE -ne 0){throw 'tests failed'}
} finally {
    $env:TEMP=$oldTemp
    $env:TMP=$oldTmp
    Pop-Location
}
