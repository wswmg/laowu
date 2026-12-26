function Get-LaoWuLocalKeyId {
    $cfg = Join-Path $PSScriptRoot 'signing.local.json'
    $xml = Join-Path $PSScriptRoot 'public-key.xml'
    foreach ($file in $cfg, $xml) {
        if (-not [IO.File]::Exists($file)) { throw '尚未初始化本项目的签名密钥。首次使用请先运行 init-key.ps1。' }
        Assert-LaoWuPath $file
    }
    $key = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($cfg))
    if ($key.containerId -isnot [string] -or $key.containerId -cnotmatch '\A[a-f0-9]{32}\z' -or
        $key.publicKeySha256 -isnot [string] -or $key.publicKeySha256 -cne (Get-LaoWuHash $xml)) {
        throw '签名配置与本地公钥不匹配。请恢复这个项目原有的签名配置和公钥。'
    }
    return $key.containerId
}

function Open-LaoWuSigningKey {
    [CmdletBinding()]
    param([switch]$Initialize)
    $id = if ($Initialize) { [Guid]::NewGuid().ToString('N') } else { Get-LaoWuLocalKeyId }
    $params = [System.Security.Cryptography.CspParameters]::new(24)
    $params.KeyContainerName = 'DesktopPets.SelfHost.' + $id
    $params.KeyNumber = [int][System.Security.Cryptography.KeyNumber]::Exchange
    $flags = [System.Security.Cryptography.CspProviderFlags]::NoPrompt
    if ($Initialize) {
        $flags = $flags -bor [System.Security.Cryptography.CspProviderFlags]::UseNonExportableKey
    } else {
        $flags = $flags -bor [System.Security.Cryptography.CspProviderFlags]::UseExistingKey
    }
    $params.Flags = $flags
    $rsa = [System.Security.Cryptography.RSACryptoServiceProvider]::new(3072, $params)
    try {
        $info = $rsa.CspKeyContainerInfo
        if ($rsa.PublicOnly -or $rsa.KeySize -ne 3072 -or $info.ProviderType -ne 24 -or
            $info.Exportable -or $info.MachineKeyStore -or $info.KeyContainerName -cne $params.KeyContainerName) {
            throw 'Unexpected signing key or CSP properties. Refusing to continue.'
        }
        $rsa.PersistKeyInCsp = -not $Initialize
        if (-not $Initialize) {
            $keyFile = Join-Path $PSScriptRoot 'public-key.xml'
            if ($rsa.ToXmlString($false) -cne [IO.File]::ReadAllText($keyFile).Trim()) {
                throw 'Current Windows user signing key does not match public-key.xml.'
            }
        }
        return $rsa
    } catch {
        $rsa.Dispose()
        throw
    }
}
