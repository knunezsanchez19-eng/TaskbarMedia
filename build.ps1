$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$srcDir = Join-Path $root "src"
$outExe = Join-Path $root "TaskbarMedia.exe"
$icoPath = Join-Path $root "app.ico"

# Generate crisp app.ico if it doesn't exist yet
Add-Type -AssemblyName System.Drawing
function New-RoundedRectPath([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    if ($d -gt $w) { $d = $w }
    if ($d -gt $h) { $d = $h }
    $path.AddArc($x, $y, $d, $d, 180, 90)
    $path.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $path.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $path.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

if (-not (Test-Path $icoPath)) {
    $bmp = New-Object System.Drawing.Bitmap(64, 64)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)

    $bgPath = New-RoundedRectPath 4 4 56 56 16
    $bgBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 244, 98, 194))
    $g.FillPath($bgBrush, $bgPath)

    $barBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 20, 18, 22))
    $b1 = New-RoundedRectPath 18 26 6 20 3
    $b2 = New-RoundedRectPath 29 16 6 30 3
    $b3 = New-RoundedRectPath 40 22 6 24 3
    $g.FillPath($barBrush, $b1)
    $g.FillPath($barBrush, $b2)
    $g.FillPath($barBrush, $b3)

    $g.Dispose()
    $bgBrush.Dispose()
    $barBrush.Dispose()

    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $pngBytes = $ms.ToArray()
    $ms.Dispose()
    $bmp.Dispose()

    # Write valid PNG-backed ICO file (supported on Windows Vista+)
    $fs = [System.IO.File]::Create($icoPath)
    $bw = New-Object System.IO.BinaryWriter($fs)
    $bw.Write([uint16]0)  # Reserved
    $bw.Write([uint16]1)  # Type = ICO
    $bw.Write([uint16]1)  # Count = 1
    $bw.Write([byte]64)   # Width
    $bw.Write([byte]64)   # Height
    $bw.Write([byte]0)    # Colors
    $bw.Write([byte]0)    # Reserved
    $bw.Write([uint16]1)  # Planes
    $bw.Write([uint16]32) # Bit count
    $bw.Write([uint32]$pngBytes.Length)
    $bw.Write([uint32]22) # Offset
    $bw.Write($pngBytes)
    $bw.Close()
    $fs.Close()
}

$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$netFx = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
$wpf = "$netFx\WPF"
$winmd = "C:\Windows\System32\WinMetadata"

$sources = Get-ChildItem -Path $srcDir -Filter "*.cs" | Sort-Object Name | Select-Object -ExpandProperty FullName

$argsList = @(
    "/nologo",
    "/target:winexe",
    "/optimize+",
    "/platform:x64",
    "/win32icon:$icoPath",
    "/out:$outExe",
    "/r:$wpf\PresentationCore.dll",
    "/r:$wpf\PresentationFramework.dll",
    "/r:$wpf\WindowsBase.dll",
    "/r:$netFx\System.Xaml.dll",
    "/r:$netFx\System.Drawing.dll",
    "/r:$netFx\System.Windows.Forms.dll",
    "/r:$netFx\System.Runtime.dll",
    "/r:$netFx\System.Threading.Tasks.dll",
    "/r:$netFx\System.Runtime.InteropServices.WindowsRuntime.dll",
    "/r:$winmd\Windows.Media.winmd",
    "/r:$winmd\Windows.Foundation.winmd",
    "/r:$winmd\Windows.Storage.winmd"
) + $sources

Write-Host "Compilando TaskbarMedia.exe..." -ForegroundColor Cyan
& $csc @argsList

if ($LASTEXITCODE -ne 0) {
    Write-Error "La compilacion fallo con codigo $LASTEXITCODE"
    exit $LASTEXITCODE
}

Write-Host "Listo: $outExe" -ForegroundColor Green
