$ErrorActionPreference='Stop'

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$csp = [System.Security.Cryptography.CspParameters]::new(24)
$csp.Flags = [System.Security.Cryptography.CspProviderFlags]::CreateEphemeralKey
$rsa = [System.Security.Cryptography.RSACryptoServiceProvider]::new(3072,$csp)
Push-Location -LiteralPath $PSScriptRoot
try {
    $rsa.PersistKeyInCsp=$false
    [IO.File]::WriteAllText((Join-Path $PSScriptRoot 'test-public.xml'),$rsa.ToXmlString($false))
    & $csc /nologo /target:exe /codepage:65001 /langversion:5 /r:System.Net.Http.dll /r:System.Web.Extensions.dll /resource:test-public.xml,releasePublicKey /out:FeedTest.exe ..\client\Endpoints.cs Endpoints.test.cs ..\client\Feed.cs FeedTest.cs
    if($LASTEXITCODE -ne 0) { throw 'Test build failed' }
    # Ephemeral test key, passed in memory via stdin, never written to a file.
    $rsa.ToXmlString($true) | & '.\FeedTest.exe'
    if($LASTEXITCODE -ne 0) { throw 'Test failed' }
} finally {
    Pop-Location
    $rsa.Dispose()
}
