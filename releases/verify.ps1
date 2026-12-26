#requires -Version 5.1
[CmdletBinding()]
param([string]$Directory)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'ReleaseTools.ps1')
if (-not $Directory) { $Directory = Join-Path $PSScriptRoot 'public' }
Assert-LaoWuRelease (Resolve-Path -LiteralPath $Directory).Path | ConvertTo-Json -Depth 5
