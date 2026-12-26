#requires -Version 5.1
[CmdletBinding(DefaultParameterSetName='Both')]
param(
    [Parameter(Mandatory=$true, ParameterSetName='Both')]
    [Parameter(Mandatory=$true, ParameterSetName='Content')]
    [ValidateRange(1, 2147483647)][int]$ContentVersion,
    [Parameter(Mandatory=$true)][ValidateNotNullOrEmpty()][string]$Notes,
    [Parameter(ParameterSetName='Both')][Parameter(ParameterSetName='Content')]
    [ValidateNotNullOrEmpty()][string]$ContentRoot,
    [Parameter(Mandatory=$true, ParameterSetName='Code')][switch]$CodeOnly,
    [Parameter(Mandatory=$true, ParameterSetName='Content')][switch]$ContentOnly
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'signing.ps1')
. (Join-Path $PSScriptRoot 'ReleaseTools.ps1')
. (Join-Path $PSScriptRoot 'PreviewTools.ps1')

$public = Join-Path $PSScriptRoot 'public'
$client = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\client'))
$exe = Join-Path $client '老吴.exe'
$assets = Join-Path $PSScriptRoot 'content'
if ($ContentRoot) { $assets = (Resolve-Path -LiteralPath $ContentRoot -ErrorAction Stop).ProviderPath }
$id = [Guid]::NewGuid().ToString('N')
$stage = Join-Path $PSScriptRoot ('.prepare-' + $id)
$appTemp = Join-Path $stage 'app.tmp'
$zipTemp = Join-Path $stage 'pack.tmp'
$snapshots = Join-Path $PSScriptRoot 'snapshots'
$snapshot = Join-Path $snapshots ([DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss') + '-' + $id)
$old = $null
$rsa = Open-LaoWuSigningKey
try {
    if (Test-Path -LiteralPath $public) {
        Assert-LaoWuPath $public -Directory
        if (@(Get-ChildItem -LiteralPath $public -Force).Count) { $old = Assert-LaoWuRelease $public }
    }
    if (($CodeOnly -or $ContentOnly) -and -not $old) { throw 'Prepare a full release first.' }
    $null = [IO.Directory]::CreateDirectory($stage)
    if ($ContentOnly) {
        [IO.File]::Copy((Join-Path $public $old.code.file), $appTemp)
    } else {
        Assert-LaoWuPath $exe
        [IO.File]::Copy($exe, $appTemp)
    }
    $version = Get-LaoWuVersion $appTemp
    if ([IO.FileInfo]::new($appTemp).Length -gt 24MB) { throw '客户端最多接受 24 MiB 的程序文件。' }
    $null = Get-LaoWuUpdateSources $appTemp
    if ($CodeOnly) {
        $ContentVersion = [int]$old.contentVersion
        [IO.File]::Copy((Join-Path $public $old.pack.file), $zipTemp)
    } else {
        New-LaoWuPack $assets $zipTemp
        # Framework and modern .NET may emit different ZIP headers for the
        # exact same content. Reuse the previous archive if its entries match.
        if ($old -and (Get-LaoWuHash $zipTemp) -cne $old.pack.sha256) {
            $prior = Join-Path $public $old.pack.file
            if (Test-LaoWuSamePack $prior $zipTemp) { [IO.File]::Copy($prior, $zipTemp, $true) }
        }
        if ($old) {
            if ((Get-LaoWuHash $zipTemp) -cne $old.pack.sha256) {
                # The installed client receives the resources before a program restart.
                # Run that client's own parser against the exact bytes we will sign.
                Invoke-LaoWuRender (Join-Path $public $old.code.file) $zipTemp (Join-Path $stage 'check.png')
                [IO.File]::Delete((Join-Path $stage 'check.png'))
            } elseif ($ContentOnly) {
                throw '资源与上一版完全相同，未生成新的签名清单。'
            }
        }
    }
    if (!$old -or $version -ne $old.version) {
        # The new executable must load the actual pack, including a pack
        # retained by a code-only release. First release has no baseline.
        Invoke-LaoWuRender $appTemp $zipTemp (Join-Path $stage 'check.png')
        [IO.File]::Delete((Join-Path $stage 'check.png'))
    }
    $code = New-LaoWuArtifact $appTemp $stage 'app'
    $pack = New-LaoWuArtifact $zipTemp $stage 'pack'
    if ($old) {
        if ([version]$version -lt [version]$old.version -or $ContentVersion -lt $old.contentVersion) {
            throw 'Versions cannot move backwards.'
        }
        if ($version -eq $old.version -and $code.sha256 -cne $old.code.sha256) {
            throw 'The executable changed. Increase FileVersion before preparing a new release.'
        }
        if ($ContentVersion -eq $old.contentVersion -and $pack.sha256 -cne $old.pack.sha256) {
            throw 'The resource pack changed. Increase ContentVersion.'
        }
        if ($version -eq $old.version -and $ContentVersion -eq $old.contentVersion) {
            Write-Host 'Identical versions and files. Existing signed release retained.'
            return
        }
    }
    $payload = [ordered]@{
        schema = 1; version = $version; notes = $Notes
        code = $code; contentVersion = $ContentVersion; pack = $pack
    }
    $bytes = $script:LaoWuUtf8.GetBytes((ConvertTo-Json -Depth 5 -Compress -InputObject $payload))
    $signature = $rsa.SignData($bytes, [Security.Cryptography.CryptoConfig]::MapNameToOID('SHA256'))
    $envelope = [ordered]@{
        payload = [Convert]::ToBase64String($bytes)
        signature = [Convert]::ToBase64String($signature)
    }
    $path = Join-Path $stage 'release.json'
    [IO.File]::WriteAllText($path, (ConvertTo-Json -Compress -InputObject $envelope), $script:LaoWuUtf8)
    $null = Assert-LaoWuRelease $stage
    if (Test-Path -LiteralPath $public) {
        $null = [IO.Directory]::CreateDirectory($snapshots)
        Assert-LaoWuPath $snapshots -Directory
        [IO.Directory]::Move($public, $snapshot)
    }
    try { [IO.Directory]::Move($stage, $public) }
    catch {
        if ((Test-Path -LiteralPath $snapshot) -and -not (Test-Path -LiteralPath $public)) {
            [IO.Directory]::Move($snapshot, $public)
        }
        throw
    }
    Write-Host "Ready: app $version, resources $ContentVersion"
    Write-Host "EXE  $($code.sha256)   $($code.bytes) bytes"
    Write-Host "ZIP  $($pack.sha256)   $($pack.bytes) bytes"
    if ($old) { Write-Host "Previous release saved in $snapshot" }
} finally {
    $rsa.Dispose()
    # Only dispose files created in this run's private working directory.
    if (Test-Path -LiteralPath $stage) {
        Assert-LaoWuPath $stage -Directory
        foreach ($item in Get-ChildItem -LiteralPath $stage -File -Force) {
            if ($item.Name -cmatch '^(release\.json|check\.png|app\.tmp|pack\.tmp|app-[0-9a-f]{64}\.bin|pack-[0-9a-f]{64}\.zip)$') {
                [IO.File]::Delete($item.FullName)
            }
        }
        [IO.Directory]::Delete($stage, $false)
    }
}
