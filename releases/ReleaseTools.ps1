# Utility functions shared by the offline packager and the publisher.
Add-Type -AssemblyName System.IO.Compression
$script:LaoWuUtf8 = [Text.UTF8Encoding]::new($false, $true)

function Assert-LaoWuPath([string]$Path, [switch]$Directory) {
    $item = Get-Item -LiteralPath $Path -Force -ErrorAction Stop
    if ($item.PSIsContainer -ne [bool]$Directory -or
        ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Expected a regular file or directory, not a link: $Path"
    }
}

function Get-LaoWuVersion([string]$Path) {
    $info = [Diagnostics.FileVersionInfo]::GetVersionInfo($Path)
    if ([string]::IsNullOrWhiteSpace($info.FileVersion) -or $info.FilePrivatePart -ne 0) {
        throw 'Expected a Windows executable with three-part FileVersion (optional final .0).'
    }
    return '{0}.{1}.{2}' -f $info.FileMajorPart, $info.FileMinorPart, $info.FileBuildPart
}

function Get-LaoWuHash([string]$Path) {
    $hasher = [Security.Cryptography.SHA256]::Create()
    $stream = [IO.File]::OpenRead($Path)
    try { return [BitConverter]::ToString($hasher.ComputeHash($stream)).Replace('-', '').ToLowerInvariant() }
    finally { $stream.Dispose(); $hasher.Dispose() }
}

# Inspect only a locally built client or the app in an authenticated release.
# This reads the two static URL fields, never the game's entry point.
function Get-LaoWuUpdateSources([string]$App) {
    $key = Join-Path $PSScriptRoot 'public-key.xml'
    Assert-LaoWuPath $key
    Assert-LaoWuPath $App
    $client = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($App))
    $stream = $client.GetManifestResourceStream('releasePublicKey')
    if (!$stream) { throw '客户端没有嵌入本项目的更新公钥。请先初始化密钥并重新编译。' }
    try {
        $reader = [IO.StreamReader]::new($stream,$script:LaoWuUtf8)
        try { $xml = $reader.ReadToEnd().Trim() } finally { $reader.Dispose() }
    } finally { $stream.Dispose() }
    if ($xml -cne [IO.File]::ReadAllText($key,$script:LaoWuUtf8).Trim()) {
        throw '客户端内置公钥与 public-key.xml 不一致。请重新编译本项目的客户端。'
    }
    $endpoints = $client.GetType('LaoWu.Endpoints',$true)
    $sources = [ordered]@{}
    foreach ($field in 'Origin','Mirror') {
        $url = $endpoints.GetField($field,[Reflection.BindingFlags]'Static,Public,NonPublic').GetValue($null)
        if ($field -ceq 'Mirror' -and [string]::IsNullOrEmpty($url)) { continue }
        $uri = $null
        if ($url -isnot [string] -or ![Uri]::TryCreate($url,[UriKind]::Absolute,[ref]$uri) -or
            $uri.Scheme -ne 'https' -or $uri.UserInfo -or $uri.Query -or $uri.Fragment -or
            $uri.AbsolutePath -cne '/' -or $url -notmatch '\Ahttps://[^/@\\?#\s]+/?\z') {
            throw "请在 client/Endpoints.local.cs 中设置 $field 为自建的 HTTPS 根地址并重新编译。"
        }
        $sources[$field] = $uri.AbsoluteUri
    }
    return $sources
}

function Assert-LaoWuEntry([string]$Name, [long]$Length) {
    if ($Name -ceq 'config.json') { $limit = 16KB }
    elseif ($Name -cmatch '^frames/(?:[0-9]|1[01])-(?:[0-9]|10)\.png$') { $limit = 1280KB }
    else { throw "Invalid resource path: $Name" }
    if ($Length -le 0 -or $Length -gt $limit) { throw "Resource size out of bounds: $Name" }
}

function New-LaoWuPack([string]$Root, [string]$Destination) {
    $frames = Join-Path $Root 'frames'
    Assert-LaoWuPath $Root -Directory
    $names = [string[]]@()
    if (Test-Path -LiteralPath $frames) {
        Assert-LaoWuPath $frames -Directory
        $names = [string[]]@(Get-ChildItem -LiteralPath $frames -File -Force |
            Where-Object { $_.Extension -ieq '.png' } | ForEach-Object { 'frames/' + $_.Name })
    }
    [Array]::Sort($names, [StringComparer]::Ordinal)
    $file = [IO.File]::Open($Destination, [IO.FileMode]::CreateNew, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
    try {
        $archive = [IO.Compression.ZipArchive]::new($file, [IO.Compression.ZipArchiveMode]::Create, $true, $script:LaoWuUtf8)
        try {
            $total = [long]0
            foreach ($name in (@('config.json') + $names)) {
                $path = Join-Path $Root $name
                Assert-LaoWuPath $path
                $length = [IO.FileInfo]::new($path).Length
                Assert-LaoWuEntry $name $length
                $total += $length
                if ($total -gt 32MB) { throw 'Combined uncompressed resources exceed 32 MiB.' }
                $entry = $archive.CreateEntry($name, [IO.Compression.CompressionLevel]::Optimal)
                # Keep content hashes stable when only the EXE was rebuilt.
                $entry.LastWriteTime = [DateTimeOffset]::new(2020, 1, 1, 0, 0, 0, [TimeSpan]::Zero)
                $entry.ExternalAttributes = 0
                $src = [IO.File]::OpenRead($path)
                try {
                    $out = $entry.Open()
                    try { $src.CopyTo($out) } finally { $out.Dispose() }
                } finally { $src.Dispose() }
            }
        } finally { $archive.Dispose() }
    } finally { $file.Dispose() }
    Assert-LaoWuPack $Destination
}

function Assert-LaoWuPack([string]$Path, [switch]$Fingerprint) {
    if ([IO.FileInfo]::new($Path).Length -gt 24MB) { throw 'Resource ZIP exceeds 24 MiB.' }
    $file = [IO.File]::OpenRead($Path)
    try {
        $archive = [IO.Compression.ZipArchive]::new($file, [IO.Compression.ZipArchiveMode]::Read, $true, $script:LaoWuUtf8)
        try {
            $seen = @{}
            $total = [long]0
            foreach ($entry in $archive.Entries) {
                $name = $entry.FullName
                Assert-LaoWuEntry $name $entry.Length
                if ($seen.ContainsKey($name)) { throw "Duplicate ZIP entry: $name" }
                $seen[$name] = $true
                $total += $entry.Length
                if ($entry.Length -le 0 -or $total -gt 32MB) { throw "Invalid ZIP size: $name" }
                $src = $entry.Open()
                try {
                    $buffer = [IO.MemoryStream]::new()
                    try { $src.CopyTo($buffer); $bytes = $buffer.ToArray() }
                    finally { $buffer.Dispose() }
                } finally { $src.Dispose() }
                if ($bytes.Length -ne $entry.Length) { throw "Truncated entry: $name" }
                if ($Fingerprint) {
                    $hasher = [Security.Cryptography.SHA256]::Create()
                    try { $seen[$name] = [BitConverter]::ToString($hasher.ComputeHash($bytes)) }
                    finally { $hasher.Dispose() }
                }
                if ($name -ceq 'config.json') {
                    $json = $script:LaoWuUtf8.GetString($bytes).TrimStart([char]0xfeff)
                    if (-not $json.TrimStart().StartsWith('{')) { throw 'config.json must contain a JSON object.' }
                    $null = ConvertFrom-Json -InputObject $json -ErrorAction Stop
                } elseif ($bytes.Length -lt 24 -or [BitConverter]::ToString($bytes, 0, 8) -cne '89-50-4E-47-0D-0A-1A-0A') {
                    throw "Not a PNG image: $name"
                }
            }
            if (-not $seen.ContainsKey('config.json')) { throw 'ZIP must include config.json.' }
            if ($Fingerprint) { return $seen }
        } finally { $archive.Dispose() }
    } finally { $file.Dispose() }
}

function Test-LaoWuSamePack([string]$First, [string]$Second) {
    $a = Assert-LaoWuPack $First -Fingerprint
    $b = Assert-LaoWuPack $Second -Fingerprint
    if ($a.Count -ne $b.Count) { return $false }
    foreach ($name in $a.Keys) {
        if ($b.Keys -cnotcontains $name -or $a[$name] -cne $b[$name]) { return $false }
    }
    return $true
}

function New-LaoWuArtifact([string]$InputFile, [string]$Stage, [string]$Kind) {
    $hash = Get-LaoWuHash $InputFile
    if ($Kind -ceq 'app') { $fileName = 'app-' + $hash + '.bin' }
    else { $fileName = 'pack-' + $hash + '.zip' }
    $dest = Join-Path $Stage $fileName
    [IO.File]::Move($InputFile, $dest)
    return [ordered]@{ file = $fileName; bytes = [long]([IO.FileInfo]::new($dest).Length); sha256 = $hash }
}

function Assert-LaoWuRelease([string]$Directory) {
    Assert-LaoWuPath $Directory -Directory
    $entries = @(Get-ChildItem -LiteralPath $Directory -Force)
    if ($entries.Count -ne 3) { throw 'Release directory must contain exactly three files.' }
    foreach ($item in $entries) { Assert-LaoWuPath $item.FullName }
    $manifest = Join-Path $Directory 'release.json'
    if ([IO.FileInfo]::new($manifest).Length -gt 64KB) { throw 'Manifest too large.' }
    $envelope = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($manifest, $script:LaoWuUtf8))
    if (@($envelope.PSObject.Properties).Count -ne 2) { throw 'Unexpected unsigned metadata.' }
    $bytes = [Convert]::FromBase64String($envelope.payload)
    $signature = [Convert]::FromBase64String($envelope.signature)
    $params = [Security.Cryptography.CspParameters]::new(24)
    $params.Flags = [Security.Cryptography.CspProviderFlags]::CreateEphemeralKey
    $rsa = [Security.Cryptography.RSACryptoServiceProvider]::new($params)
    try {
        $keyFile = Join-Path $PSScriptRoot 'public-key.xml'
        Assert-LaoWuPath $keyFile
        $publicKey = [IO.File]::ReadAllText($keyFile).Trim()
        $rsa.FromXmlString($publicKey)
        if (-not $rsa.PublicOnly -or $rsa.KeySize -ne 3072 -or -not $rsa.VerifyData(
            $bytes, [Security.Cryptography.CryptoConfig]::MapNameToOID('SHA256'), $signature)) {
            throw 'Invalid signature or unexpected public key.'
        }
    } finally { $rsa.Dispose() }
    $res = ConvertFrom-Json -InputObject ($script:LaoWuUtf8.GetString($bytes))
    if ($res.schema -ne 1 -or $res.version -cnotmatch '^\d+\.\d+\.\d+$' -or $res.contentVersion -lt 1) {
        throw 'Unsupported release payload.'
    }
    foreach ($key in 'code','pack') {
        $part = $res.$key
        $expected = if ($key -ceq 'code') { 'app-' + $part.sha256 + '.bin' } else { 'pack-' + $part.sha256 + '.zip' }
        if ($part.sha256 -cnotmatch '^[a-f0-9]{64}$' -or $part.file -cne $expected -or
            $entries.Name -cnotcontains $expected -or $part.bytes -le 0 -or $part.bytes -gt 24MB) {
            throw "Invalid name or size: $key"
        }
        $path = Join-Path $Directory $expected
        if ([IO.FileInfo]::new($path).Length -ne $part.bytes -or (Get-LaoWuHash $path) -cne $part.sha256) {
            throw "Release hash/length mismatch: $key"
        }
        if ($key -ceq 'code') {
            if ((Get-LaoWuVersion $path) -cne $res.version) { throw 'EXE file version does not match manifest.' }
        } else { Assert-LaoWuPack $path }
    }
    return $res
}
