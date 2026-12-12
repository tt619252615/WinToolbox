param([string]$Root = (Join-Path (Split-Path $PSScriptRoot) 'dist'), [string]$Preview, [string]$Tool)
$ErrorActionPreference = 'Stop'
$Root = (Resolve-Path -LiteralPath $Root).Path
Add-Type -AssemblyName PresentationFramework,PresentationCore,WindowsBase
[void][Reflection.Assembly]::LoadFrom("$Root\WinToolbox.exe")
function Assert-Toolbox($Ok, $Label) {
    if (!$Ok) { throw "Failed: $Label" }
    Write-Host "OK  $Label"
}
$state = Join-Path $env:TEMP ("WinToolbox-" + [guid]::NewGuid().ToString('N') + '.json')
try {
    $lib = [Library]::new($Root,$state)
    $built = @($lib.Tools | Where-Object Kind -eq 'built')
    Assert-Toolbox ($built.Count -ge 1 -and !($built | Where-Object { !$_.Exists })) 'built files'
    Assert-Toolbox ($lib.Filter('HeRdR','all')[0].Id -eq 'CageThor') 'keyword search'
    Assert-Toolbox ($lib.Filter('WeixinLoginControl','all')[0].Id -eq 'Weixin') 'external manifest'
    if ($Tool) {
        $entry = @($lib.Tools | Where-Object Id -eq $Tool)
        Assert-Toolbox ($entry.Count -eq 1 -and $entry[0].Name) "catalog entry for $Tool"
        if ($entry[0].Kind -eq 'built') {
            Assert-Toolbox ($entry[0].Exists -and [Reflection.AssemblyName]::GetAssemblyName($entry[0].FileName)) "managed EXE for $Tool"
        }
    }
    $app = [Toolbox]::new($lib)
    # Inspect the popup without invoking any user programs or folder actions.
    $factory = [Toolbox].GetMethod('CreateMenu',[Reflection.BindingFlags]'Instance,NonPublic')
    $trigger = [Windows.Controls.Button]::new()
    foreach ($case in @(
        @{Kind='built'; Exists=$true; Actions='ProgramFolder,ProjectFolder'},
        @{Kind='external'; Exists=$true; Actions='ProgramFolder,ProjectFolder,ChangePath'},
        @{Kind='external'; Exists=$false; Actions='ProjectFolder,ChangePath'},
        @{Kind='local'; Exists=$true; Actions='ProgramFolder,ChangePath,Rename,Remove'}
    )) {
        $sample = [Tool]::new()
        $sample.Kind=$case.Kind
        $sample.Exists=$case.Exists
        $menu = $factory.Invoke($app,@($sample,$trigger))
        $items = @($menu.Items | Where-Object { $_ -is [Windows.Controls.MenuItem] })
        Assert-Toolbox (($items.Tag -join ',') -eq $case.Actions -and !($items | Where-Object { !$_.Icon })) "menu for $($case.Kind) (exists=$($case.Exists))"
    }
    $view = $app.Window.Content
    $height = [int]($app.Window.Height-39)
    $size = [Windows.Size]::new(836,$height)
    $view.Measure($size)
    $view.Arrange([Windows.Rect]::new($size))
    $view.UpdateLayout()
    $rows = $app.Window.FindName('Rows')
    Assert-Toolbox ($rows.Items.Count -eq $lib.Tools.Count) 'rendered tool list'
    if ($Preview) {
        $img = [Windows.Media.Imaging.RenderTargetBitmap]::new(836,$height,96,96,[Windows.Media.PixelFormats]::Pbgra32)
        $img.Render($view)
        $encoder = [Windows.Media.Imaging.PngBitmapEncoder]::new()
        $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($img))
        $stream = [IO.File]::Create($Preview)
        try { $encoder.Save($stream) } finally { $stream.Dispose() }
    }
    $app.Window.FindName('Search').Text='herdr'
    Assert-Toolbox ($rows.Items.Count -ge 1 -and $rows.Items.Id -contains 'CageThor') 'live filtering'
    $app.Window.FindName('Search').Text='__test_unmatched_term__'
    Assert-Toolbox ($app.Window.FindName('Blank').Visibility -eq 'Visible') 'empty search state'
    $app.Window.FindName('Clear').RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Button]::ClickEvent))
    Assert-Toolbox ($rows.Items.Count -eq $lib.Tools.Count) 'clear search'
    $app.Window.FindName('ListMode').IsChecked=$true
    $view.Measure($size)
    $view.Arrange([Windows.Rect]::new($size))
    $view.UpdateLayout()
    Assert-Toolbox ($lib.State.Compact -and $rows.ItemTemplate -eq $app.Window.Resources['Compact']) 'list layout'
    if ($Preview) {
        $img = [Windows.Media.Imaging.RenderTargetBitmap]::new(836,$height,96,96,[Windows.Media.PixelFormats]::Pbgra32)
        $img.Render($view)
        $encoder = [Windows.Media.Imaging.PngBitmapEncoder]::new()
        $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($img))
        $stream = [IO.File]::Create([IO.Path]::ChangeExtension($Preview,'list.png'))
        try { $encoder.Save($stream) } finally { $stream.Dispose() }
    }
    Assert-Toolbox ([Library]::new($Root,$state).State.Compact) 'persisted layout'
    $exe = Join-Path $env:WINDIR 'System32\notepad.exe'
    $lib.SetPath($null,$exe)
    $t = $lib.State.Added[0]
    $duplicate = $false
    try { $lib.SetPath($null,$exe) } catch { $duplicate = $true }
    Assert-Toolbox $duplicate 'reject duplicate'
    $lib.State.Pinned.Add($t.Id)
    $lib.State.Recent[$t.Id] = [DateTime]::UtcNow.Ticks
    $lib.Save()
    $lib = [Library]::new($Root,$state)
    Assert-Toolbox ($lib.Filter('','pins')[0].Id -eq $t.Id -and $lib.Filter('','recent')[0].Id -eq $t.Id) 'pin and recent persistence'
    $lib.Remove($lib.State.Added[0])
    Assert-Toolbox ($lib.State.Added.Count -eq 0 -and (Test-Path $exe)) 'remove reference only'
    $cage = [Reflection.Assembly]::LoadFrom("$Root\tools\CageThor\CageThor.exe")
    if (Test-Path "$Root\tools\CageThor\settings.local.json") {
        $method = $cage.GetType('CageThor').GetMethod('LoadSettings',[Reflection.BindingFlags]'Static,NonPublic')
        $method.Invoke($null,$null)
        Write-Host 'OK  Cage settings'
    }
    $lib.Tools | Format-Table Id,Exists,MissingSettings,Badge
    $app.Window.Close()
} finally {
    if (Test-Path -LiteralPath $state) { Remove-Item -LiteralPath $state }
}
