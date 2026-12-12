param([string]$Root=(Join-Path (Split-Path $PSScriptRoot) 'dist'),[string]$Preview)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName PresentationFramework,PresentationCore,WindowsBase
[void][Reflection.Assembly]::LoadFrom((Resolve-Path "$Root\tools\SshForward\SshForward.exe").Path)
function Assert-Forward($ok, $name) {
    if (!$ok) { throw "Failed: $name" }
    Write-Host "OK  $name"
}
function Invoke-UiButton([string]$name) {
    $window.FindName($name).RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Button]::ClickEvent))
}
function Draw-Preview($file) {
    $view=$window.Content
    $size=[Windows.Size]::new(834,591)
    $view.Measure($size)
    $view.Arrange([Windows.Rect]::new($size))
    $view.UpdateLayout()
    if (!$file) { return }
    $image=[Windows.Media.Imaging.RenderTargetBitmap]::new(834,591,96,96,[Windows.Media.PixelFormats]::Pbgra32)
    $image.Render($view)
    $encoder=[Windows.Media.Imaging.PngBitmapEncoder]::new()
    $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($image))
    $stream=[IO.File]::Create($file)
    try { $encoder.Save($stream) } finally { $stream.Dispose() }
}
$base=Join-Path $env:TEMP ('WinToolbox-forward-'+[guid]::NewGuid().ToString('N'))
$state=$base+'.json'
$config=$base+'.config'
try {
    @('Host *',' Host thor lab-box # aliases','Host *.example.org !bad','HostName bad') | Set-Content $config -Encoding ascii
    $app=[ForwardWindow]::new($state,$config)
    $window=$app.Window
    $hostBox=$window.FindName('Host')
    $remote=$window.FindName('Remote')
    $local=$window.FindName('Local')
    $rows=$window.FindName('Rows')
    Draw-Preview $null
    Assert-Forward ([RuleStore]::Aliases($config).Length -eq 2 -and $hostBox.Text -eq 'thor') 'SSH aliases'
    $names=[string[]]@('edge-lab','lab-box','thor','thor-dev','zen')
    $matchesByName=[HostPicker]::Matches($names,'dev@LAB',$true)
    Assert-Forward ($matchesByName.Count -eq 2 -and $matchesByName[0].Name -ceq 'dev@lab-box' -and
        $matchesByName[1].Name -ceq 'dev@edge-lab') 'alias ranking and user prefix'
    $allHosts=[HostPicker]::Matches($names,'thor',$false)
    Assert-Forward ($allHosts.Count -eq 5 -and $allHosts[2].Current -and !$allHosts[3].Current) 'browse all with exact selection'
    $reopened=[HostPicker]::Matches($names,'dev@thor',$false)
    Assert-Forward ($reopened.Count -eq 5 -and $reopened[2].Current -and $reopened[1].Name -ceq 'dev@lab-box') 'reopening list keeps username'
    Assert-Forward ([HostPicker]::Matches($names,'dev@other.example',$true).Count -eq 0) 'custom address not replaced'
    Assert-Forward ([HostPicker]::Matches($names,'',$true).Count -eq 5) 'clear search restores all hosts'
    foreach ($pair in @(@(1,11),@(80,180),@(443,1443),@(3000,13000),@(8080,18080),@(9999,19999),@(10000,10000),@(17777,17777),@(65535,65535))) {
        $remote.Text=[string]$pair[0]
        Assert-Forward ($local.Text -eq [string]$pair[1]) "default port $($pair[0])"
    }
    $local.Text='21001'
    $remote.Text='3000'
    Assert-Forward ($local.Text -eq '21001') 'manual override retained'
    Invoke-UiButton 'Auto'
    Assert-Forward ($local.Text -eq '13000') 'reset to automatic'
    Invoke-UiButton 'Save'
    Assert-Forward ($rows.Items.Count -eq 1 -and !$rows.Items[0].Running) 'save without starting'
    $hostBox.Text='dev@lab-box'
    $remote.Text='8080'
    $window.FindName('LoginPort').Text='2222'
    $window.FindName('Destination').Text='app.internal'
    Invoke-UiButton 'Save'
    $rules=[RuleStore]::Read($state)
    Assert-Forward ($rules.Count -eq 2 -and $rules[0].Arguments().EndsWith('-p 2222 -L 127.0.0.1:18080:app.internal:8080 dev@lab-box')) 'forward to another host and reload'
    Assert-Forward ($rules[1].Arguments().EndsWith('-L 127.0.0.1:13000:127.0.0.1:3000 thor')) 'loopback-only SSH command'
    $hostBox.Text='thor'
    $remote.Text='5173'
    Draw-Preview $Preview
    Invoke-UiButton 'Advanced'
    $remote.Text='17777'
    if ($Preview) { Draw-Preview ([IO.Path]::ChangeExtension($Preview,'advanced.png')) }
    $r=$rules[0]
    foreach ($bad in @('-oProxyCommand=test','a b','host;test','-D','user@','test@-bad','host:22')) {
        $r.Host=$bad
        $denied=$false
        try { $r.Validate() } catch { $denied=$true }
        Assert-Forward $denied 'invalid SSH host rejected'
    }
    $r.Host='thor'
    $r.Destination='[::1]'
    Assert-Forward ($r.Arguments().Contains(':[::1]:8080')) 'IPv6 destination'
    $listener=[Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0)
    $listener.Start()
    try {
        $r.LocalPort=$listener.LocalEndpoint.Port
        $tunnel=[Tunnel]::new($r)
        $denied=$false
        try { $tunnel.Start() } catch { $denied=$true }
        Assert-Forward ($denied -and !$tunnel.Running -and $listener.Server.IsBound) 'busy port protected'
        Invoke-UiButton 'Advanced'
        $remote.Text='4389'
        $local.Text=[string]$r.LocalPort
        Invoke-UiButton 'Start'
        $overlay=$window.FindName('Overlay')
        $suggestion=[int]$window.FindName('NewPort').Text
        Assert-Forward ($overlay.Visibility -eq 'Visible' -and $window.FindName('OldPort').Text -eq $local.Text -and
            $suggestion -gt 0 -and $suggestion -notin @($r.LocalPort,18080,13000)) 'busy port dialog and alternative'
        Invoke-UiButton 'Secondary'
        Assert-Forward ($overlay.Visibility -eq 'Collapsed' -and $remote.Text -eq '4389' -and $local.Text -eq [string]$r.LocalPort -and
            $rows.Items.Count -eq 2 -and [RuleStore]::Read($state).Count -eq 2) 'draft preserved without saving'
        Invoke-UiButton 'Save'
        $saved=$rows.Items[0]
        $startExisting=$app.GetType().GetMethod('StartExisting',[Reflection.BindingFlags]'Instance,NonPublic')
        $startExisting.Invoke($app,@($saved))
        Assert-Forward ($overlay.Visibility -eq 'Visible' -and !$saved.Running) 'busy saved rule opens dialog'
        Invoke-UiButton 'Dismiss'
        Assert-Forward ($remote.Text -eq '' -and [RuleStore]::Read($state)[0].LocalPort -eq $r.LocalPort) 'dismiss keeps saved rule'
        $startExisting.Invoke($app,@($saved))
        Invoke-UiButton 'Secondary'
        Assert-Forward ($remote.Text -eq '4389' -and $local.SelectedText -eq [string]$r.LocalPort) 'manual edit selects local port'
        $replacement=$saved.Rule.WithLocalPort($suggestion)
        Assert-Forward ($replacement.LocalPort -eq $suggestion -and $replacement.Target -eq $saved.Rule.Target -and
            $saved.Rule.LocalPort -eq $r.LocalPort) 'replacement changes only local port'
        Invoke-UiButton 'Cancel'
    } finally { $listener.Stop() }
    $ranges="  14387    14486 *`r`n 14487   14586`r`n"
    Assert-Forward ([LocalPorts]::RangeFor($ranges,14389) -eq "14387$([char]0x2013)14486" -and
        [LocalPorts]::RangeFor($ranges,14586) -eq "14487$([char]0x2013)14586" -and
        !([LocalPorts]::RangeFor($ranges,14386))) 'Windows TCP exclusion ranges'
    $window.Close()
} finally {
    foreach ($file in @($state,$config)) { if (Test-Path -LiteralPath $file) { Remove-Item -LiteralPath $file } }
}
