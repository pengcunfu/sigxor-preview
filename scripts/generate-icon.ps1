# 生成 SigXorQuickLook 应用图标：渲染多尺寸 PNG、ICO 与 256px 预览图。
# 用法: powershell -ExecutionPolicy Bypass -File scripts/generate-icon.ps1
Add-Type -AssemblyName PresentationCore
Add-Type -AssemblyName WindowsBase

$root = Split-Path -Parent $PSScriptRoot
$designDir = Join-Path $root 'design\quicklook-icon'
$pngDir = Join-Path $designDir 'png'
$resDir = Join-Path $root 'SigXorQuickLook\Resources'
New-Item -ItemType Directory -Force -Path $pngDir, $resDir | Out-Null

function New-Brush([string]$hex) {
    $b = New-Object System.Windows.Media.SolidColorBrush(
        [System.Windows.Media.ColorConverter]::ConvertFromString($hex))
    $b.Freeze()
    return $b
}

$bgBrush = New-Brush '#2563EB'
$white = New-Brush '#FFFFFF'
$line = New-Brush '#BFDBFE'

function New-IconPng([int]$size) {
    $visual = New-Object System.Windows.Media.DrawingVisual
    $dc = $visual.RenderOpen()
    $scale = $size / 1024.0
    $dc.PushTransform((New-Object System.Windows.Media.ScaleTransform($scale, $scale)))

    # 圆角方底
    $bg = New-Object System.Windows.Rect(0, 0, 1024, 1024)
    $dc.DrawRoundedRectangle($bgBrush, $null, $bg, 220, 220)

    # 放大镜圆环
    $ringPen = New-Object System.Windows.Media.Pen($white, 96)
    $dc.DrawEllipse($null, $ringPen, (New-Object System.Windows.Point(448, 436)), 196, 196)

    # 放大镜手柄（圆头：线段 + 两端圆）
    $handlePen = New-Object System.Windows.Media.Pen($white, 112)
    $dc.DrawLine($handlePen,
        (New-Object System.Windows.Point(600, 588)),
        (New-Object System.Windows.Point(792, 780)))
    $dc.DrawEllipse($white, $null, (New-Object System.Windows.Point(600, 588)), 56, 56)
    $dc.DrawEllipse($white, $null, (New-Object System.Windows.Point(792, 780)), 56, 56)

    # 镜片里的文本行
    $dc.DrawRoundedRectangle($line, $null, (New-Object System.Windows.Rect(352, 360, 192, 44)), 22, 22)
    $dc.DrawRoundedRectangle($line, $null, (New-Object System.Windows.Rect(352, 440, 128, 44)), 22, 22)

    $dc.Pop()
    $dc.Close()

    $bmp = New-Object System.Windows.Media.Imaging.RenderTargetBitmap(
        $size, $size, 96, 96, [System.Windows.Media.PixelFormats]::Pbgra32)
    $bmp.Render($visual)

    $encoder = New-Object System.Windows.Media.Imaging.PngBitmapEncoder
    $encoder.Frames.Add([System.Windows.Media.Imaging.BitmapFrame]::Create($bmp))
    $ms = New-Object System.IO.MemoryStream
    $encoder.Save($ms)
    $bytes = $ms.ToArray()
    $ms.Dispose()
    return $bytes
}

$sizes = @(16, 24, 32, 48, 64, 128, 256)
$frames = @()
foreach ($size in $sizes) {
    $bytes = New-IconPng $size
    [System.IO.File]::WriteAllBytes((Join-Path $pngDir "quicklook-$size.png"), $bytes)
    $frames += ,@($size, $bytes)
}

# ICO container with PNG frames
$ms = New-Object System.IO.MemoryStream
$bw = New-Object System.IO.BinaryWriter($ms)
$bw.Write([UInt16]0)
$bw.Write([UInt16]1)
$bw.Write([UInt16]$frames.Count)
$offset = 6 + 16 * $frames.Count
foreach ($frame in $frames) {
    $size = [int]$frame[0]
    $bytes = [byte[]]$frame[1]
    $bw.Write([Byte]$(if ($size -ge 256) { 0 } else { $size }))
    $bw.Write([Byte]$(if ($size -ge 256) { 0 } else { $size }))
    $bw.Write([Byte]0)
    $bw.Write([Byte]0)
    $bw.Write([UInt16]1)
    $bw.Write([UInt16]32)
    $bw.Write([UInt32]$bytes.Length)
    $bw.Write([UInt32]$offset)
    $offset += $bytes.Length
}
foreach ($frame in $frames) {
    $bw.Write([byte[]]$frame[1])
}
$bw.Flush()
[System.IO.File]::WriteAllBytes((Join-Path $resDir 'icon.ico'), $ms.ToArray())
[System.IO.File]::WriteAllBytes((Join-Path $designDir 'quicklook-icon.ico'), $ms.ToArray())
$icon256 = ($frames | Where-Object { [int]$_[0] -eq 256 } | Select-Object -First 1)[1]
[System.IO.File]::WriteAllBytes((Join-Path $designDir 'preview.png'), [byte[]]$icon256)
$bw.Dispose(); $ms.Dispose()
Write-Host "[ok] icon generated"
