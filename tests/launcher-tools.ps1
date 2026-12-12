# Test the time guard and command generation without touching live network settings.
param([string]$Root=(Join-Path (Split-Path $PSScriptRoot) 'dist'))
$ErrorActionPreference='Stop'
$Root=(Resolve-Path $Root).Path
$frp=[Reflection.Assembly]::LoadFrom("$Root\tools\FrpcStart\FrpcStart.exe")
$net=[Reflection.Assembly]::LoadFrom("$Root\tools\NetworkSwitch\NetworkSwitch.exe")
function Assert-Result($ok,[string]$test) {
    if (!$ok) { throw "Failed: $test" }
    Write-Host "OK  $test"
}
$morning=$frp.GetType('Program').GetMethod('Morning',[Reflection.BindingFlags]'NonPublic,Static')
foreach ($case in @(@('00:00:00',$true),@('09:09:59',$true),@('09:10:00',$false),@('23:59:59',$false))) {
    $actual=$morning.Invoke($null,@([TimeSpan]::Parse($case[0])))
    Assert-Result ($actual -eq $case[1]) "login $($case[0])"
}
$profile=[Activator]::CreateInstance($net.GetType('Profile'))
$profile.address='192.0.2.10'
$profile.prefix=24
$profile.gateway='192.0.2.1'
$profile.gatewayMetric=256
$profile.dns='192.0.2.53'
$manual=$profile.Commands(42,$false)
$automatic=$profile.Commands(42,$true)
Assert-Result ($manual[0] -eq 'interface ipv4 set address name=42 source=static address=192.0.2.10/24 gateway=192.0.2.1 gwmetric=256 store=persistent') 'manual address and gateway'
Assert-Result ($manual[1] -eq 'interface ipv4 set dnsservers name=42 source=static address=192.0.2.53 validate=no') 'static DNS'
Assert-Result ($automatic.Count -eq 2 -and $automatic[0] -eq 'interface ipv4 set address name=42 source=dhcp store=persistent' -and $automatic[1] -eq 'interface ipv4 set dnsservers name=42 source=dhcp') 'automatic IPv4 and DNS'
$link=[Activator]::CreateInstance($net.GetType('Link'))
$link.Connected=$true
$link.Simple=$true
$link.Saved=$true
$link.ValidateChange($true)
foreach ($flag in 'Connected','Simple','Saved') {
    $link.$flag=$false
    $blocked=$false
    try { $link.ValidateChange($true) } catch { $blocked=$true }
    Assert-Result $blocked "refuse unsafe state ($flag)"
    $link.$flag=$true
}
$link.Dhcp=$true
$link.Saved=$false
$link.AutoDns=$true
$link.ValidateChange($false)
$link.Preferred=$true
Assert-Result (!$link.Ready($true)) 'missing DHCP gateway and DNS'
$link.Gateway='192.0.2.1'
$link.Dns='192.0.2.53'
Assert-Result ($link.Ready($true)) 'usable DHCP lease'

# The two mock programs only write a local marker and briefly wait.
$temp=Join-Path $env:TEMP ('WinToolbox-test-'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $temp | Out-Null
try {
    $source=@"
using System.Diagnostics;
using System.IO;
using System.Threading;
class LocalFixture {
    static void Main() {
        if (Process.GetCurrentProcess().ProcessName=="python") {
            File.AppendAllText("count.txt","1");
            using (Process.Start(new ProcessStartInfo(Path.GetFullPath("frpc.exe")) {
                UseShellExecute=false, CreateNoWindow=true })) {}
        } else Thread.Sleep(4500);
    }
}
"@
    $source | Set-Content -LiteralPath "$temp\LocalFixture.cs" -Encoding UTF8
    $compiler="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
    & $compiler /nologo /target:exe "/out:$temp\python.exe" "$temp\LocalFixture.cs"
    if ($LASTEXITCODE) { throw 'Failed to compile fixture' }
    Copy-Item -LiteralPath "$temp\python.exe" -Destination "$temp\frpc.exe"
    $demo=[Activator]::CreateInstance($frp.GetType('Launcher'))
    $demo.python="$temp\python.exe"
    $demo.script="$temp\run_frpc.py"
    $first=$demo.Start()
    $second=$demo.Start()
    Assert-Result ($first -match 'PID' -and $second -match 'PID' -and (Get-Content "$temp\count.txt" -Raw) -eq '1') 'manual start and duplicate suppression'
} finally {
    foreach ($p in (Get-Process -Name frpc -ErrorAction SilentlyContinue)) {
        if ($p.Path -eq "$temp\frpc.exe") { [void]$p.WaitForExit(5500) }
    }
    foreach ($file in 'LocalFixture.cs','count.txt','python.exe','frpc.exe') {
        $path=Join-Path $temp $file
        if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path }
    }
    [IO.Directory]::Delete($temp,$false)
}
