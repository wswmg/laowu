param([switch]$Slow)
$ErrorActionPreference='Stop'
$id=[Guid]::NewGuid().ToString('N')
$folder=Join-Path $PSScriptRoot "case-$id"
$client=Join-Path $PSScriptRoot '..\client'
$net=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$null=New-Item -ItemType Directory -Path $folder
$original=Get-Location
$oldTemp=$env:TEMP
$oldTmp=$env:TMP
try {
    Set-Location -LiteralPath $folder
    $env:TEMP=$folder
    $env:TMP=$folder
    $root=Join-Path $folder 'cache'
    $updates=[IO.File]::ReadAllText((Join-Path $client 'Updates.cs'))
    $rx=[regex]'internal static readonly string Root\s*=\s*Path.Combine\(\s*Environment.GetFolderPath\(Environment.SpecialFolder.LocalApplicationData\),"LaoWuCommunity","updates-v1"\);'
    if($rx.Matches($updates).Count -ne 1) { throw 'Source layout changed. Check test sandbox before compiling.' }
    $updates=$updates.Replace($rx.Match($updates).Value,('internal static readonly string Root = @"'+$root+'";'))
    $updates=$updates.Replace('LAOWU_UPGRADE_READY',"LW_TEST_READY_$id").Replace('LAOWU_ENTRY_FOLDER',"LW_TEST_ENTRY_$id")
    $updates=$updates.Replace('Local\LaoWuReady.',"Local\UpgradeTestReady.$id.")
    $updates=$updates.Replace(([char]0x8001).ToString()+([char]0x5434).ToString()+'.exe','TestLaoWuChild.exe')
    if($updates.Contains('SpecialFolder.') -or $updates.Contains('Local\LaoWuReady.') -or
       $updates.Contains('LAOWU_') -or !$updates.Contains('TestLaoWuChild.exe')){ throw 'Unsafe sandbox configuration' }
    $feed=[IO.File]::ReadAllText((Join-Path $client 'Feed.cs'))
    $feed=$feed.Replace('new HttpClient(handler)', 'new HttpClient(new IsolatedTransport())')
    if(!$feed.Contains('new HttpClient(new IsolatedTransport())') -or $feed.Contains('new HttpClient(handler)')){ throw 'Test transport not installed' }
    [IO.File]::WriteAllText((Join-Path $folder 'Updates.test.cs'),$updates)
    [IO.File]::WriteAllText((Join-Path $folder 'Feed.test.cs'),$feed)
    foreach($name in 'LiveContent.cs','Art.cs','MotionArt.cs') { Copy-Item -LiteralPath (Join-Path $client $name) -Destination $folder }
    $argsForCsc=@('/nologo','/codepage:65001','/langversion:5','/optimize+','/target:exe',
        '/r:System.Net.Http.dll','/r:System.Web.Extensions.dll','/r:System.IO.Compression.dll','/r:System.Xaml.dll',
        "/r:$net\WPF\WindowsBase.dll","/r:$net\WPF\PresentationCore.dll","/r:$net\WPF\PresentationFramework.dll",
        '/resource:public-test-only.xml,releasePublicKey')
    $files=@('Updates.test.cs','Feed.test.cs','LiveContent.cs','Art.cs','MotionArt.cs','..\Harness.cs','..\..\client\Endpoints.cs','..\..\feedtest\Endpoints.test.cs')
    $key=[System.Security.Cryptography.RSACryptoServiceProvider]::new(3072,[System.Security.Cryptography.CspParameters]@{
        ProviderType=24
        Flags=[System.Security.Cryptography.CspProviderFlags]::CreateEphemeralKey
    })
    $key.PersistKeyInCsp=$false
    [IO.File]::WriteAllText((Join-Path $folder 'public-test-only.xml'),$key.ToXmlString($false))
    foreach($type in 'OLDER','NEWER','PARENT') {
        & "$net\csc.exe" @argsForCsc "/define:$type" "/out:$type.exe" @files
        if($LASTEXITCODE -ne 0){throw "Build error $type"}
    }
    Write-Output "Local fixture $folder"
    $mode=if($Slow){'slow'}else{'fast'}
    $key.ToXmlString($true) | & '.\PARENT.exe' $mode
    if($LASTEXITCODE -ne 0){throw "Tests failed with code $LASTEXITCODE"}
} finally {
    if($null -ne $key){$key.Dispose()}
    $env:TEMP=$oldTemp
    $env:TMP=$oldTmp
    Set-Location -LiteralPath $original.Path
}
