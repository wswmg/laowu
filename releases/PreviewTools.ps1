#requires -Version 5.1
# Offline preview uses the previously authenticated build. Never load executable
# bytes from a draft, an unverified download or a URI from a manifest.
function Invoke-LaoWuRender([string]$App, [string]$Archive, [string]$Picture) {
    $framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
    $compiler = Join-Path $framework 'csc.exe'
    $source = Join-Path $PSScriptRoot 'Preview.cs'
    foreach ($file in @($source,$App,$Archive,$compiler)) { Assert-LaoWuPath $file }
    $tool = Join-Path ([IO.Path]::GetDirectoryName($Picture)) ('Preview-' + [guid]::NewGuid().ToString('N') + '.exe')
    try {
        $refs = @('/r:System.Xaml.dll',"/r:$framework\WPF\WindowsBase.dll","/r:$framework\WPF\PresentationCore.dll","/r:$framework\WPF\PresentationFramework.dll")
        $log = & $compiler /nologo /codepage:65001 /langversion:5 /target:exe /optimize+ @refs "/out:$tool" $source 2>&1
        if ($LASTEXITCODE -ne 0) { throw ("无法编译本地预览工具。`n" + ($log -join [Environment]::NewLine)) }
        $result = & $tool $App $Archive $Picture 2>&1
        if ($LASTEXITCODE -ne 0 -or -not [IO.File]::Exists($Picture)) {
            throw ('实际客户端无法加载这份草稿。' + ($result -join [Environment]::NewLine))
        }
    } finally {
        if ([IO.File]::Exists($tool)) { [IO.File]::Delete($tool) }
    }
}

# Only use filenames and lengths taken from a verified local snapshot.
# Check both hosts directly. Do not silently fall back from one to the other.
function Test-LaoWuEndpoint([string]$Origin, [string]$Baseline, $Release) {
    $oldTls = [Net.ServicePointManager]::SecurityProtocol
    try {
        [Net.ServicePointManager]::SecurityProtocol = $oldTls -bor [Net.SecurityProtocolType]::Tls12
        foreach ($name in @('release.json',$Release.pack.file,$Release.code.file)) {
            $local = Join-Path $Baseline $name
            $size = [IO.FileInfo]::new($local).Length
            $request = [Net.HttpWebRequest]::Create($Origin + $name)
            $request.AllowAutoRedirect = $false
            $request.Timeout = 15000
            $request.ReadWriteTimeout = 30000
            $request.Headers['Cache-Control'] = 'no-cache'
            $request.Headers['Accept-Encoding'] = 'identity'
            $reply = $request.GetResponse()
            try {
                if ([int]$reply.StatusCode -ne 200 -or $reply.ContentEncoding -or
                    ($reply.ContentLength -ge 0 -and $reply.ContentLength -ne $size)) {
                    throw "文件大小、状态或编码与本地底稿不符（$name）。"
                }
                $stream = $reply.GetResponseStream()
                $hash = [Security.Cryptography.SHA256]::Create()
                try {
                    $buf = [byte[]]::new(65536)
                    $sum = 0
                    while (($n = $stream.Read($buf,0,$buf.Length)) -gt 0) {
                        $sum += $n
                        if ($sum -gt $size) { throw "线上文件超过本地长度（$name）。" }
                        $null = $hash.TransformBlock($buf,0,$n,$buf,0)
                    }
                    $null = $hash.TransformFinalBlock($buf,0,0)
                    $actual = [BitConverter]::ToString($hash.Hash).Replace('-','').ToLowerInvariant()
                    if ($sum -ne $size -or $actual -cne (Get-LaoWuHash $local)) {
                        throw "线上与本地底稿不一致（$name）。请先核对已发布的版本。"
                    }
                } finally { $hash.Dispose(); $stream.Dispose() }
            } finally { $reply.Dispose() }
        }
    } finally { [Net.ServicePointManager]::SecurityProtocol = $oldTls }
}

function Read-LaoWuConfig([string]$ZipPath) {
    $f = [IO.File]::OpenRead($ZipPath)
    try {
        $zip = [IO.Compression.ZipArchive]::new($f,[IO.Compression.ZipArchiveMode]::Read,$true)
        try {
            $reader = [IO.StreamReader]::new($zip.GetEntry('config.json').Open(),$script:LaoWuUtf8)
            try { return (ConvertFrom-Json -InputObject $reader.ReadToEnd() -ErrorAction Stop) }
            finally { $reader.Dispose() }
        } finally { $zip.Dispose() }
    } finally { $f.Dispose() }
}

function Get-LaoWuChanges([string]$Before, [string]$After) {
    $old = Assert-LaoWuPack $Before -Fingerprint
    $new = Assert-LaoWuPack $After -Fingerprint
    if ($old['config.json'] -cne $new['config.json']) {
        $a = Read-LaoWuConfig $Before
        $b = Read-LaoWuConfig $After
        $details = @()
        foreach ($group in @('titles','moves','chat','wander')) {
            if ($group -eq 'titles' -or $group -eq 'moves') {
                $label = if ($group -eq 'titles') { '猫咪' } else { '动作' }
                for ($i = 0; $i -lt [Math]::Max($a.$group.Count,$b.$group.Count); ++$i) {
                    $left = if ($i -lt $a.$group.Count) { ConvertTo-Json -InputObject $a.$group[$i] -Compress -Depth 5 } else { '无' }
                    $right = if ($i -lt $b.$group.Count) { ConvertTo-Json -InputObject $b.$group[$i] -Compress -Depth 5 } else { '无' }
                    if ($left -cne $right) { $details += "$label $i  $left → $right" }
                }
            } else {
                $label = if ($group -eq 'chat') { '聊天气泡' } else { '闲逛间隔' }
                foreach ($field in $a.$group.PSObject.Properties.Name) {
                    if ($a.$group.$field -ne $b.$group.$field) {
                        $details += "$label $field  $($a.$group.$field) → $($b.$group.$field)"
                    }
                }
            }
        }
        if (!$details.Count) { '配置文件格式有变化，未检测到参数变化。' } else { $details }
    }
    foreach ($name in @($old.Keys) + @($new.Keys) | Sort-Object -Unique) {
        if ($name -ceq 'config.json') { continue }
        if (!$new.ContainsKey($name)) { "移除覆盖图  $name" }
        elseif (!$old.ContainsKey($name)) { "加入图片  $name" }
        elseif ($old[$name] -cne $new[$name]) { "替换图片  $name" }
    }
}
