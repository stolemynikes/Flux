# Builds Flux with the C# compiler that ships with Windows (.NET Framework 4.8). No SDK needed.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$fw  = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$csc = "$fw\csc.exe"
$wpf = "$fw\WPF"
New-Item -ItemType Directory -Force build, dist | Out-Null

# ---- icon: dark glass rounded square with the white Flux wave, PNG-in-ICO ----
if (-not (Test-Path src\app.ico)) {
    Add-Type -AssemblyName System.Drawing
    $sizes = 16, 32, 48, 256
    $pngs = foreach ($s in $sizes) {
        $bmp = New-Object System.Drawing.Bitmap $s, $s
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.SmoothingMode = 'AntiAlias'
        $g.ScaleTransform($s / 256.0, $s / 256.0)
        $path = New-Object System.Drawing.Drawing2D.GraphicsPath
        $r = 56; $d = $r * 2
        $path.AddArc(0, 0, $d, $d, 180, 90); $path.AddArc(256 - $d, 0, $d, $d, 270, 90)
        $path.AddArc(256 - $d, 256 - $d, $d, $d, 0, 90); $path.AddArc(0, 256 - $d, $d, $d, 90, 90); $path.CloseFigure()
        $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 0x2A, 0x30, 0x3C))), $path)
        $g.DrawPath((New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(110, 255, 255, 255)), 8), $path)
        # wave from the logo (24-unit SVG path M4 12 c3-6 5-6 8 0 s5 6 8 0), scaled to 256
        $k = 256 / 24.0
        $c = @(4,12, 7,6, 9,6, 12,12, 15,18, 17,18, 20,12)
        $wave = [System.Drawing.PointF[]](0..6 | ForEach-Object { [System.Drawing.PointF]::new($c[2 * $_] * $k, $c[2 * $_ + 1] * $k) })
        $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::White), 26
        $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
        $g.DrawBeziers($pen, $wave)
        $g.Dispose()
        $ms = New-Object System.IO.MemoryStream
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
        , $ms.ToArray()
    }
    $out = New-Object System.IO.MemoryStream
    $bw = New-Object System.IO.BinaryWriter $out
    $bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $s = $sizes[$i]; $b = if ($s -ge 256) { 0 } else { $s }
        $bw.Write([byte]$b); $bw.Write([byte]$b); $bw.Write([byte]0); $bw.Write([byte]0)
        $bw.Write([uint16]1); $bw.Write([uint16]32); $bw.Write([uint32]$pngs[$i].Length); $bw.Write([uint32]$offset)
        $offset += $pngs[$i].Length
    }
    foreach ($p in $pngs) { $bw.Write($p) }
    [System.IO.File]::WriteAllBytes("$PWD\src\app.ico", $out.ToArray())
}

$refs = @("/r:$wpf\PresentationFramework.dll", "/r:$wpf\PresentationCore.dll", "/r:$wpf\WindowsBase.dll",
          "/r:$fw\System.Xaml.dll", '/r:System.Management.dll', '/r:System.Web.Extensions.dll', '/r:System.Core.dll')
$core = 'src\Engine.cs', 'src\Catalog.cs', 'src\Hardware.cs'
$common = '/nologo', '/optimize+', '/platform:x64', '/nowarn:4014'

function Compile($outFile, $target, $main, $manifest, $files) {
    & $csc @common "/target:$target" "/out:$outFile" "/main:$main" "/win32manifest:$manifest" /win32icon:src\app.ico `
        /resource:src\MainWindow.xaml,MainWindow.xaml @refs @files
    if ($LASTEXITCODE -ne 0) { throw "compile failed: $outFile" }
}

Compile 'dist\Flux.exe'           winexe Flux.Program  src\app.manifest     ($core + 'src\App.cs')
Compile 'build\Flux.Preview.exe'  winexe Flux.Program  src\invoker.manifest ($core + 'src\App.cs')
Compile 'build\Flux.SelfTest.exe' exe    Flux.SelfTest src\invoker.manifest ($core + 'src\SelfTest.cs')

& .\build\Flux.SelfTest.exe
if ($LASTEXITCODE -ne 0) { throw 'self test failed' }

Compress-Archive -Path dist\Flux.exe, README.md -DestinationPath dist\Flux.zip -Force
Write-Host "Built dist\Flux.exe and dist\Flux.zip"
