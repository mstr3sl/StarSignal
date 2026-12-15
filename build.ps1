$ErrorActionPreference = 'Stop'
if ([Threading.Thread]::CurrentThread.ApartmentState -ne 'STA') {
    & (Get-Process -Id $PID).Path -STA -NoProfile -File $PSCommandPath
    if ($LASTEXITCODE) { throw 'STA build failed' }
    return
}
Set-Location $PSScriptRoot
Add-Type -AssemblyName PresentationFramework
$star = [Windows.Markup.XamlReader]::Parse((Get-Content Star.xaml -Raw))
$frames = foreach ($n in 16,20,24,32,40,48,64,128,256) {
    $star.Measure([Windows.Size]::new($n,$n))
    $star.Arrange([Windows.Rect]::new(0,0,$n,$n))
    $star.UpdateLayout()
    $bitmap = [Windows.Media.Imaging.RenderTargetBitmap]::new($n,$n,96,96,[Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($star)
    $encoder = [Windows.Media.Imaging.PngBitmapEncoder]::new()
    $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $stream = [IO.MemoryStream]::new()
    $encoder.Save($stream)
    [pscustomobject]@{ Size=$n; Bytes=$stream.ToArray() }
    $stream.Dispose()
}
$writer = [IO.BinaryWriter]::new([IO.File]::Create((Join-Path $PSScriptRoot 'StarSignal.ico')))
try {
    $writer.Write([int16]0)
    $writer.Write([int16]1)
    $writer.Write([int16]$frames.Count)
    $offset = 6 + 16 * $frames.Count
    foreach ($frame in $frames) {
        $size = [byte]($frame.Size % 256)
        $writer.Write([byte[]]@($size,$size,0,0,1,0,32,0))
        $writer.Write([int]$frame.Bytes.Length)
        $writer.Write([int]$offset)
        $offset += $frame.Bytes.Length
    }
    foreach ($frame in $frames) { $writer.Write($frame.Bytes) }
} finally { $writer.Dispose() }
$fx = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
& "$fx\csc.exe" /nologo /target:winexe /optimize+ /out:StarSignal.exe /win32icon:StarSignal.ico /resource:Studio.xaml /resource:Star.xaml /reference:System.Web.Extensions.dll /reference:System.Xaml.dll /reference:Microsoft.CSharp.dll "/reference:$fx\WPF\PresentationFramework.dll" "/reference:$fx\WPF\PresentationCore.dll" "/reference:$fx\WPF\WindowsBase.dll" Dashboard.cs DiscordRpc.cs PresenceSettings.cs Session.cs
if ($LASTEXITCODE) { throw 'Dashboard build failed' }
& "$fx\csc.exe" /nologo /target:winexe /optimize+ /out:StarSignalSetup.exe /win32icon:StarSignal.ico /resource:StarSignal.exe,StarSignal.exe /reference:Microsoft.CSharp.dll Setup.cs
if ($LASTEXITCODE) { throw 'Installer build failed' }
