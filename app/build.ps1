# Builds bin\RustVibrance.exe with the C# compiler that ships with Windows (.NET Framework 4.8). No SDK needed.
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$out = Join-Path (Split-Path $root) 'bin'
New-Item -ItemType Directory -Force $out | Out-Null
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) { throw "csc.exe not found at $csc (.NET Framework 4.x is required)" }

# app icon: rounded green square with a half-filled disc, PNG frames packed into an .ico
Add-Type -AssemblyName System.Drawing
$ico = Join-Path $root 'app.ico'
$frames = foreach ($s in 16, 24, 32, 48, 256) {
    $b = New-Object Drawing.Bitmap $s, $s
    $g = [Drawing.Graphics]::FromImage($b); $g.SmoothingMode = 'AntiAlias'
    $r = New-Object Drawing.RectangleF 0, 0, ($s - 1), ($s - 1)
    $rad = $s * 0.26; $d = $rad * 2
    $p = New-Object Drawing.Drawing2D.GraphicsPath
    $p.AddArc($r.X, $r.Y, $d, $d, 180, 90); $p.AddArc($r.Right - $d, $r.Y, $d, $d, 270, 90)
    $p.AddArc($r.Right - $d, $r.Bottom - $d, $d, $d, 0, 90); $p.AddArc($r.X, $r.Bottom - $d, $d, $d, 90, 90); $p.CloseFigure()
    $br = New-Object Drawing.Drawing2D.LinearGradientBrush $r, ([Drawing.Color]::FromArgb(140, 210, 20)), ([Drawing.Color]::FromArgb(70, 140, 0)), 45
    $g.FillPath($br, $p)
    $c = $s * 0.24; $w = $s - 2 * $c
    $white = [Drawing.Color]::FromArgb(240, 255, 255, 255)
    $g.FillPie((New-Object Drawing.SolidBrush $white), $c, $c, $w, $w, 90, 180)
    $g.DrawEllipse((New-Object Drawing.Pen $white, ([Math]::Max(1, $s / 16))), $c, $c, $w, $w)
    $ms = New-Object IO.MemoryStream; $b.Save($ms, [Drawing.Imaging.ImageFormat]::Png); $g.Dispose(); $b.Dispose()
    , @($s, $ms.ToArray())
}
$fs = [IO.File]::Create($ico); $bw = New-Object IO.BinaryWriter $fs
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$frames.Count)
$offset = 6 + 16 * $frames.Count
foreach ($f in $frames) {
    $s = $f[0]; $data = $f[1]
    $bw.Write([byte]($s % 256)); $bw.Write([byte]($s % 256)); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([uint16]1); $bw.Write([uint16]32); $bw.Write([uint32]$data.Length); $bw.Write([uint32]$offset)
    $offset += $data.Length
}
foreach ($f in $frames) { $bw.Write($f[1]) }
$bw.Close()

$refs = 'System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll', 'System.Web.Extensions.dll' | % { "/r:$_" }
# x64 because nvapi64.dll is 64-bit
& $csc /nologo /target:winexe /platform:x64 /optimize+ /warn:4 "/win32icon:$ico" "/out:$out\RustVibrance.exe" @refs (Get-ChildItem "$root\src\*.cs").FullName
if ($LASTEXITCODE -ne 0) { throw "Build failed" }
Write-Host "Built $out\RustVibrance.exe"
