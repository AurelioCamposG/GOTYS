# Compila la app y deja "Orquesta GOTY.exe" junto a los .txt.
# Uso (desde la carpeta Orquesta Goty):  powershell -ExecutionPolicy Bypass -File app\build.ps1
$ErrorActionPreference = 'Stop'
$app = $PSScriptRoot
$root = Split-Path $app -Parent

# icono: medalla de oro (se genera una sola vez)
$ico = Join-Path $app 'icono.ico'
if (-not (Test-Path $ico)) {
    Add-Type -AssemblyName System.Drawing
    $pngs = foreach ($s in 16, 24, 32, 48, 64, 128, 256) {
        $bmp = New-Object System.Drawing.Bitmap $s, $s
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.SmoothingMode = 'AntiAlias'
        $g.Clear([System.Drawing.Color]::Transparent)
        $m = [Math]::Max(1, [int]($s * 0.04))
        $rect = New-Object System.Drawing.Rectangle $m, $m, ($s - 2 * $m), ($s - 2 * $m)
        $path = New-Object System.Drawing.Drawing2D.GraphicsPath
        $path.AddEllipse($rect)
        $br = New-Object System.Drawing.Drawing2D.PathGradientBrush $path
        $br.CenterPoint = New-Object System.Drawing.PointF ($s * 0.34), ($s * 0.3)
        $br.CenterColor = [System.Drawing.Color]::FromArgb(255, 255, 246, 214)
        $br.SurroundColors = @([System.Drawing.Color]::FromArgb(255, 176, 128, 36))
        $g.FillEllipse($br, $rect)
        $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(150, 120, 84, 20)), ([Math]::Max(1, $s / 48))
        $g.DrawEllipse($pen, $rect)
        if ($s -ge 24) {
            $font = New-Object System.Drawing.Font 'Segoe UI', ($s * 0.42), ([System.Drawing.FontStyle]::Bold), ([System.Drawing.GraphicsUnit]::Pixel)
            $fmt = New-Object System.Drawing.StringFormat
            $fmt.Alignment = 'Center'; $fmt.LineAlignment = 'Center'
            $tb = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(200, 90, 62, 10))
            $g.DrawString('1', $font, $tb, (New-Object System.Drawing.RectangleF 0, ($s * 0.02), $s, $s), $fmt)
        }
        $g.Dispose()
        $ms = New-Object System.IO.MemoryStream
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        $bmp.Dispose()
        , @($s, $ms.ToArray())
    }
    $out = New-Object System.IO.MemoryStream
    $w = New-Object System.IO.BinaryWriter $out
    $w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$pngs.Count)
    $offset = 6 + 16 * $pngs.Count
    foreach ($p in $pngs) {
        $sz = if ($p[0] -ge 256) { 0 } else { $p[0] }
        $w.Write([byte]$sz); $w.Write([byte]$sz); $w.Write([byte]0); $w.Write([byte]0)
        $w.Write([UInt16]1); $w.Write([UInt16]32); $w.Write([UInt32]$p[1].Length); $w.Write([UInt32]$offset)
        $offset += $p[1].Length
    }
    foreach ($p in $pngs) { $w.Write([byte[]]$p[1]) }
    [System.IO.File]::WriteAllBytes($ico, $out.ToArray())
}

$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (-not $dotnet) { $dotnet = 'C:\Program Files\dotnet\dotnet.exe' }
& $dotnet publish (Join-Path $app 'OrquestaGoty.csproj') -c Release -o (Join-Path $app 'publish') --nologo
if ($LASTEXITCODE -ne 0) { throw "La compilación falló" }
Copy-Item (Join-Path $app 'publish\Orquesta GOTY.exe') (Join-Path $root 'Orquesta GOTY.exe') -Force
Write-Host "Listo: $(Join-Path $root 'Orquesta GOTY.exe')"
