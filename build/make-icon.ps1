<#
.SYNOPSIS
  Draws AuraBar's icon (design v3: a near-black tile with the amber dewdrop hanging from its top
  edge) and writes src/AuraBar.App/Assets/AuraBar.ico with the sizes Windows asks for.
  Run it again only when the mark changes; the .ico is checked in.
#>
param([string]$Output = (Join-Path $PSScriptRoot '..\src\AuraBar.App\Assets\AuraBar.ico'))

Add-Type -AssemblyName System.Drawing
$ErrorActionPreference = 'Stop'

function New-Mark([int]$size) {
  $bitmap = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $g = [System.Drawing.Graphics]::FromImage($bitmap)
  $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'
  $g.Clear([System.Drawing.Color]::Transparent)

  # The tile: panel colour, rounded like the panel's corners.
  $radius = [single]($size * 0.22)
  $tile = New-Object System.Drawing.Drawing2D.GraphicsPath
  $d = 2 * $radius
  $tile.AddArc(0, 0, $d, $d, 180, 90); $tile.AddArc($size - $d, 0, $d, $d, 270, 90)
  $tile.AddArc($size - $d, $size - $d, $d, $d, 0, 90); $tile.AddArc(0, $size - $d, $d, $d, 90, 90); $tile.CloseFigure()
  $g.FillPath((New-Object System.Drawing.SolidBrush([System.Drawing.ColorTranslator]::FromHtml('#0A0A0B'))), $tile)

  # The dewdrop: flat top on the tile's edge, concave shoulders, round bottom (same geometry as the notch).
  $w = [single]($size * 0.34); $h = [single]($size * 0.50); $s = [single]($size * 0.13)
  $total = $w + 2 * $s; $x = ($size - $total) / 2; $r = [Math]::Min($w / 2, $h - $s)
  $drop = New-Object System.Drawing.Drawing2D.GraphicsPath
  $drop.AddLine($x, 0, $x + $total, 0)
  $drop.AddBezier($x + $total, 0, $x + $total - $s * 0.67, 0, $x + $total - $s, $s * 0.33, $x + $total - $s, $s)
  $drop.AddLine($x + $total - $s, $s, $x + $total - $s, $h - $r)
  $drop.AddArc($x + $total - $s - 2 * $r, $h - 2 * $r, 2 * $r, 2 * $r, 0, 90)
  $drop.AddArc($x + $s, $h - 2 * $r, 2 * $r, 2 * $r, 90, 90)
  $drop.AddLine($x + $s, $h - $r, $x + $s, $s)
  $drop.AddBezier($x + $s, $s, $x + $s, $s * 0.33, $x + $s * 0.67, 0, $x, 0)
  $drop.CloseFigure()
  $g.SetClip($tile)
  $g.FillPath((New-Object System.Drawing.SolidBrush([System.Drawing.ColorTranslator]::FromHtml('#E6B869'))), $drop)

  # At small sizes the dot would only be noise.
  if ($size -ge 32) {
    $dot = [single]($size * 0.11)
    $g.FillEllipse((New-Object System.Drawing.SolidBrush([System.Drawing.ColorTranslator]::FromHtml('#2A1F0B'))),
      ($size - $dot) / 2, $h - $r - $dot / 2, $dot, $dot)
  }

  $g.Dispose()
  $stream = New-Object System.IO.MemoryStream
  $bitmap.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png)
  $bitmap.Dispose()
  , $stream.ToArray()
}

$sizes = 16, 20, 24, 32, 48, 64, 256
$images = foreach ($size in $sizes) { , (New-Mark $size) }

# ICO: a 6-byte header, one 16-byte directory entry per image, then the images (stored as PNG).
$file = New-Object System.IO.MemoryStream
$writer = New-Object System.IO.BinaryWriter($file)
$writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
  $dimension = if ($sizes[$i] -ge 256) { 0 } else { $sizes[$i] }   # 0 means 256
  $writer.Write([byte]$dimension); $writer.Write([byte]$dimension); $writer.Write([byte]0); $writer.Write([byte]0)
  $writer.Write([uint16]1); $writer.Write([uint16]32)
  $writer.Write([uint32]$images[$i].Length); $writer.Write([uint32]$offset)
  $offset += $images[$i].Length
}
foreach ($image in $images) { $writer.Write([byte[]]$image) }
$writer.Flush()
[System.IO.File]::WriteAllBytes((Resolve-Path (Split-Path $Output)).Path + '\' + (Split-Path $Output -Leaf), $file.ToArray())
"Wrote $Output ($($sizes -join ', ') px, $($file.Length) bytes)"
