#Requires -Version 5.1
<#
.SYNOPSIS
    Draws the PocketVault Web's app icons from branding/pocketvault-primary-blue.png into src/PocketVault.Web/wwwroot/icons.

.DESCRIPTION
    The approved blue P logo is a rounded tile on a transparent background. An app icon has to be opaque
    (iOS fills transparency with black), so the full tile is set on the design
    system's --bg-app colour, at two sizes of margin:

      any        the tile fills most of the icon (Android's install icon, the iOS home screen icon)
      maskable   the tile sits inside the central 60%, the safe zone that Android may crop to a circle

    The output is committed, because the Web build should not need System.Drawing. Run this only when the
    logo changes; a test checks the files and the sizes the manifest declares.
#>
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$root = Split-Path $PSScriptRoot
$source = [Drawing.Image]::FromFile((Join-Path $root 'branding/pocketvault-primary-blue.png'))
$output = Join-Path $root 'src/PocketVault.Web/wwwroot/icons'
[IO.Directory]::CreateDirectory($output) | Out-Null

# Usar integralmente o P azul aprovado, preservando o branco central.
$crop = [Drawing.Rectangle]::new(0, 0, $source.Width, $source.Height)
# --bg-app of the design system (tokens.css), which a test keeps equal to the manifest's colours.
$background = [Drawing.ColorTranslator]::FromHtml('#0F1014')

function New-Icon([int] $size, [double] $fill, [string] $name) {
    $bitmap = [Drawing.Bitmap]::new($size, $size, [Drawing.Imaging.PixelFormat]::Format24bppRgb)
    $graphics = [Drawing.Graphics]::FromImage($bitmap)
    try {
        $graphics.Clear($background)
        $graphics.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $graphics.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::HighQuality
        $graphics.PixelOffsetMode = [Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $side = [int]($size * $fill)
        $offset = [int](($size - $side) / 2)
        $graphics.DrawImage($source, [Drawing.Rectangle]::new($offset, $offset, $side, $side), $crop, [Drawing.GraphicsUnit]::Pixel)
        $bitmap.Save((Join-Path $output $name), [Drawing.Imaging.ImageFormat]::Png)
    } finally { $graphics.Dispose(); $bitmap.Dispose() }
}

try {
    New-Icon 180 0.90 'apple-touch-icon-180.png'
    New-Icon 192 0.90 'icon-192.png'
    New-Icon 512 0.90 'icon-512.png'
    New-Icon 512 0.60 'icon-maskable-512.png'
} finally { $source.Dispose() }

Get-ChildItem $output | Select-Object Name, Length
