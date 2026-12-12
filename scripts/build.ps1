param([switch]$Open, [string]$OutputDir, [string]$Tool)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
if (!$OutputDir) { $OutputDir = Join-Path $root 'dist' }
$framework = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$csc = "$framework\csc.exe"
if (!(Test-Path $csc)) { throw 'Requires Windows x64 and .NET Framework 4.8.' }

function Get-WpfOptions([string]$Xaml) {
    @("/reference:$framework\WPF\PresentationCore.dll", "/reference:$framework\WPF\PresentationFramework.dll",
      "/reference:$framework\WPF\WindowsBase.dll", '/reference:System.Xaml.dll', "/resource:$Xaml,Main.xaml")
}

function Build-Executable([string]$Source, [string]$Exe, [string[]]$Options) {
    $sources = @(Get-ChildItem -LiteralPath $Source -Filter '*.cs' -File | ForEach-Object FullName)
    if (!$sources) { throw "No C# files in $Source" }
    $icon = Join-Path $Source 'app.ico'
    if (Test-Path -LiteralPath $icon) { $Options += "/win32icon:$icon" }
    & $csc /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 /warnaserror+ /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Management.dll /reference:System.Web.Extensions.dll "/out:$Exe" @Options @sources
    if ($LASTEXITCODE) { throw "Build failed: $Exe" }
    Write-Host "Built $Exe"
}

New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null
$catalog = @()
if ($Tool -and ($Tool -cnotmatch '^[A-Za-z][A-Za-z0-9_-]{0,47}$' -or !(Test-Path -LiteralPath "$root\tools\$Tool\tool.json"))) {
    throw "Unknown tool: $Tool"
}
foreach ($folder in (Get-ChildItem -LiteralPath "$root\tools" -Directory | Sort-Object Name)) {
    $id = $folder.Name
    $src = $folder.FullName
    $manifest = Get-Content -LiteralPath "$src\tool.json" -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($id -cnotmatch '^[A-Za-z][A-Za-z0-9_-]{0,47}$' -or !$manifest.name -or $manifest.kind -cnotin @('external','built')) {
        throw "Invalid tool metadata in $src"
    }
    $dest = Join-Path $OutputDir "tools\$id"
    New-Item -ItemType Directory -Path $dest -Force | Out-Null
    if ($manifest.kind -eq 'built' -and (!$Tool -or $Tool -eq $id -or !(Test-Path -LiteralPath "$dest\$id.exe"))) {
        $options = @()
        if (Test-Path -LiteralPath "$src\Main.xaml") { $options = Get-WpfOptions "$src\Main.xaml" }
        Build-Executable $src "$dest\$id.exe" $options
    }
    if (Test-Path -LiteralPath "$src\app.ico") { Copy-Item -LiteralPath "$src\app.ico" -Destination $dest -Force }
    if (Test-Path -LiteralPath "$src\settings.local.json") {
        Get-Content -LiteralPath "$src\settings.local.json" -Encoding UTF8 -Raw | ConvertFrom-Json | Out-Null
        Copy-Item -LiteralPath "$src\settings.local.json" -Destination $dest -Force
    } elseif (Test-Path -LiteralPath "$dest\settings.local.json") {
        throw "Stale settings for $id in output. Move settings.local.json out of $dest or restore it in $src."
    }
    $catalog += [ordered]@{ id=$id; name=$manifest.name; description=$manifest.description; keywords=$manifest.keywords
        kind=$manifest.kind; port=[int]$manifest.port; needsSettings=(Test-Path -LiteralPath "$src\settings.example.json") }
}

if (!$Tool -or !(Test-Path -LiteralPath "$OutputDir\WinToolbox.exe")) {
    $wpf = Get-WpfOptions "$root\app\Main.xaml"
    Build-Executable "$root\app" "$OutputDir\WinToolbox.exe" ($wpf + '/reference:Microsoft.VisualBasic.dll')
}
ConvertTo-Json -InputObject $catalog -Depth 4 | Set-Content -LiteralPath "$OutputDir\catalog.json" -Encoding UTF8
if ($Open) { Start-Process -FilePath "$OutputDir\WinToolbox.exe" }
