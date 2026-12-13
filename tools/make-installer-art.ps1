param(
    [string]$OutDir = (Join-Path (Split-Path -Parent $PSScriptRoot) "installer")
)

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing

function Add-Glow {
    param($Graphics, [single]$Cx, [single]$Cy, [single]$Radius, [Drawing.Color]$Color)
    $path = New-Object Drawing.Drawing2D.GraphicsPath
    $path.AddEllipse($Cx - $Radius, $Cy - $Radius, $Radius * 2, $Radius * 2)
    $brush = New-Object Drawing.Drawing2D.PathGradientBrush($path)
    $brush.CenterPoint = New-Object Drawing.PointF($Cx, $Cy)
    $brush.CenterColor = $Color
    $brush.SurroundColors = @([Drawing.Color]::FromArgb(0, $Color.R, $Color.G, $Color.B))
    $Graphics.FillPath($brush, $path)
    $brush.Dispose()
    $path.Dispose()
}

$width = 150
$height = 57

$bmp = New-Object Drawing.Bitmap($width, $height, [Drawing.Imaging.PixelFormat]::Format24bppRgb)
$g = [Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.TextRenderingHint = [Drawing.Text.TextRenderingHint]::ClearTypeGridFit

$rect = New-Object Drawing.Rectangle(0, 0, $width, $height)
$bg = New-Object Drawing.Drawing2D.LinearGradientBrush(
    $rect,
    [Drawing.Color]::FromArgb(255, 4, 18, 28),
    [Drawing.Color]::FromArgb(255, 18, 14, 34),
    [Drawing.Drawing2D.LinearGradientMode]::ForwardDiagonal)
$g.FillRectangle($bg, $rect)
$bg.Dispose()

$glowR = [single]($height * 1.7)
Add-Glow $g 26 6 $glowR ([Drawing.Color]::FromArgb(58, 90, 190, 255))
Add-Glow $g 128 54 $glowR ([Drawing.Color]::FromArgb(52, 165, 140, 255))

$cx = 26.0
$cy = $height / 2.0

$ring = New-Object Drawing.Drawing2D.GraphicsPath
$ring.AddEllipse([single]($cx - 15), [single]($cy - 15), 30, 30)
$ringBrush = New-Object Drawing.Drawing2D.LinearGradientBrush(
    (New-Object Drawing.Rectangle(11, 13, 30, 30)),
    [Drawing.Color]::FromArgb(255, 100, 210, 255),
    [Drawing.Color]::FromArgb(255, 180, 155, 255),
    [Drawing.Drawing2D.LinearGradientMode]::ForwardDiagonal)
$ringPen = New-Object Drawing.Pen($ringBrush, 2.0)
$g.DrawPath($ringPen, $ring)
$ringPen.Dispose()
$ringBrush.Dispose()
$ring.Dispose()

$white = New-Object Drawing.SolidBrush([Drawing.Color]::FromArgb(255, 244, 248, 255))
$fmtC = New-Object Drawing.StringFormat
$fmtC.Alignment = [Drawing.StringAlignment]::Center
$fmtC.LineAlignment = [Drawing.StringAlignment]::Center

$fontG = New-Object Drawing.Font("Segoe UI Semibold", 13, [Drawing.FontStyle]::Regular, [Drawing.GraphicsUnit]::Pixel)
$g.DrawString("G", $fontG, $white, (New-Object Drawing.RectangleF([single]($cx - 15), [single]($cy - 15), 30, 30)), $fmtC)
$fontG.Dispose()

$fmtL = New-Object Drawing.StringFormat
$fmtL.Alignment = [Drawing.StringAlignment]::Near
$fmtL.LineAlignment = [Drawing.StringAlignment]::Center
$fontTitle = New-Object Drawing.Font("Segoe UI Semibold", 15, [Drawing.FontStyle]::Regular, [Drawing.GraphicsUnit]::Pixel)
$g.DrawString("GlassLink", $fontTitle, $white, (New-Object Drawing.RectangleF([single]($cx + 22), 8, [single]($width - $cx - 26), [single]($height - 16))), $fmtL)
$fontTitle.Dispose()
$fmtL.Dispose()
$fmtC.Dispose()
$white.Dispose()

$border = New-Object Drawing.Pen([Drawing.Color]::FromArgb(90, 100, 210, 255), 1.0)
$g.DrawRectangle($border, 0, 0, $width - 1, $height - 1)
$border.Dispose()

$g.Dispose()
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$bmp.Save((Join-Path $OutDir "header.bmp"), [Drawing.Imaging.ImageFormat]::Bmp)
$bmp.Dispose()

Get-ChildItem (Join-Path $OutDir "header.bmp") | Format-Table Name, Length -AutoSize
