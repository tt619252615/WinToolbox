param(
    [Parameter(Position=0)][ValidateSet('new','build','test','help')][string]$Action='help',
    [Parameter(Position=1)][ValidatePattern('^[A-Za-z][A-Za-z0-9_-]{0,47}$')][string]$Id,
    [Parameter(Position=2)][string]$Name,
    [string]$Description,
    [string]$Keywords='',
    [ValidateSet('built','external')][string]$Kind='built'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
if ($Action -eq 'help') {
    Write-Host 'tool.cmd new Id "Display Name" [-Description "..."] [-Keywords "..."] [-Kind external]'
    Write-Host 'tool.cmd build [Id]    Build all or just one tool and refresh catalog'
    Write-Host 'tool.cmd test [Id]     Build and run isolated smoke checks (no tool launch)'
    exit 0
}
if ($Action -eq 'new') {
    if (!$Id) { throw 'Usage: tool.cmd new Id "Display Name"' }
    if (!$Name) { $Name = $Id }
    if (!$Description) { $Description = $Name }
    & "$PSScriptRoot\new-tool.ps1" -Id $Id -Name $Name -Description $Description -Keywords $Keywords -Kind $Kind
}
& "$PSScriptRoot\build.ps1" -Tool $Id
if ($Action -eq 'test') {
    & "$root\tests\smoke.ps1" -Tool $Id
}
if ($Id) { Write-Host 'In WinToolbox press F5 to refresh.' }
