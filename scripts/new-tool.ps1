param(
    [Parameter(Mandatory=$true,Position=0)]
    [ValidatePattern('^[A-Za-z][A-Za-z0-9_-]{0,47}$')][string]$Id,
    [string]$Name=$Id,
    [string]$Description=$Name,
    [string]$Keywords='',
    [ValidateSet('built','external')][string]$Kind='built'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
if ($Id -match '^(CON|PRN|AUX|NUL|COM\d|LPT\d)$' -or !$Name.Trim()) { throw 'Invalid tool name' }
$dir = Join-Path $root "tools\$Id"
if (Test-Path -LiteralPath $dir) { throw "Tool $Id already exists. Edit tools\$Id instead." }
New-Item -ItemType Directory -Path $dir -ErrorAction Stop | Out-Null
if ($Kind -eq 'built') {
    $source = Get-Content -LiteralPath "$root\templates\Program.cs" -Raw -Encoding UTF8
    $source.Replace('__TOOL__', $Id) | Set-Content -LiteralPath "$dir\Program.cs" -Encoding UTF8
} else {
    @{path="C:\Apps\$Id.exe"} | ConvertTo-Json | Set-Content -LiteralPath "$dir\settings.example.json" -Encoding UTF8
}
[ordered]@{name=$Name.Trim(); description=$Description; keywords=$Keywords; kind=$Kind.ToLowerInvariant()} |
    ConvertTo-Json | Set-Content -LiteralPath "$dir\tool.json" -Encoding UTF8
Write-Host "Created tools\$Id. Review tool.json and run .\tool.cmd test $Id after editing."
