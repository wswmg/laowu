#requires -Version 5.1
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'ReleaseTools.ps1')
. (Join-Path $PSScriptRoot 'signing.ps1')

Assert-LaoWuPath $PSScriptRoot -Directory
$path = Join-Path $PSScriptRoot 'public-key.xml'
$config = Join-Path $PSScriptRoot 'signing.local.json'
if (!(Test-Path -LiteralPath $path) -and !(Test-Path -LiteralPath $config)) {
    if (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'public\release.json')) {
        throw '已有签名清单。请恢复本项目的公钥和签名配置，不能直接生成另一套密钥。'
    }
    $created = [Collections.Generic.List[string]]::new()
    function Write-NewFile([string]$Destination, [string]$Value) {
        $bytes = $script:LaoWuUtf8.GetBytes($Value)
        $file = [IO.File]::Open($Destination, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
        try {
            $created.Add($Destination)
            $file.Write($bytes, 0, $bytes.Length)
            $file.Flush($true)
        } finally { $file.Dispose() }
    }
    $rsa = Open-LaoWuSigningKey -Initialize
    try {
        Write-NewFile $path ($rsa.ToXmlString($false))
        $local = [ordered]@{
            containerId = $rsa.CspKeyContainerInfo.KeyContainerName.Split('.')[-1]
            publicKeySha256 = Get-LaoWuHash $path
        }
        Write-NewFile $config (ConvertTo-Json -InputObject $local)
        $rsa.PersistKeyInCsp = $true
    } catch {
        foreach ($item in $created) { [IO.File]::Delete($item) }
        throw
    } finally { $rsa.Dispose() }
} elseif (!(Test-Path -LiteralPath $path) -or !(Test-Path -LiteralPath $config)) {
    throw '签名文件不完整。请恢复本项目原有的 public-key.xml 和 signing.local.json，脚本不会覆盖现有文件。'
}

$check = Open-LaoWuSigningKey
try {
    Write-Host '已验证本项目的 RSA-3072 签名密钥，私钥保存在当前 Windows 用户的独立容器中。'
    Write-Host '发布程序前请配置 client/Endpoints.local.cs，并重新编译客户端以嵌入 public-key.xml。'
} finally { $check.Dispose() }
