<#
.SYNOPSIS
  앱 아이콘(.ico)을 XAML 벡터 원본에서 만든다.

.DESCRIPTION
  src/RemoteView.App/Assets/AppIcon.xaml 의 DrawingImage(RV.AppIcon)를 WPF로 크기별 렌더링해
  PNG 프레임(16·20·24·32·40·48·64·256)으로 된 src/RemoteView.App/Assets/RemoteView.ico 를 쓴다.
  아이콘 모양을 바꿀 때는 AppIcon.xaml 만 고치고 이 스크립트를 다시 실행한다(생성물은 커밋).
  콘솔 출력은 영어로 쓴다.

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File scripts/make-icon.ps1
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore, PresentationFramework, WindowsBase

$root = Split-Path -Parent $PSScriptRoot
$source = Join-Path $root 'src\RemoteView.App\Assets\AppIcon.xaml'
$target = Join-Path $root 'src\RemoteView.App\Assets\RemoteView.ico'
$sizes = @(16, 20, 24, 32, 40, 48, 64, 256)

$stream = [System.IO.File]::OpenRead($source)
try { $dictionary = [System.Windows.Markup.XamlReader]::Load($stream) }
finally { $stream.Dispose() }
$image = $dictionary['RV.AppIcon']
if (-not $image) { throw "RV.AppIcon was not found in $source" }

$frames = foreach ($size in $sizes) {
    $visual = New-Object System.Windows.Media.DrawingVisual
    $context = $visual.RenderOpen()
    $context.DrawImage($image, (New-Object System.Windows.Rect(0, 0, $size, $size)))
    $context.Close()
    $bitmap = New-Object System.Windows.Media.Imaging.RenderTargetBitmap($size, $size, 96, 96, [System.Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    $encoder = New-Object System.Windows.Media.Imaging.PngBitmapEncoder
    $encoder.Frames.Add([System.Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $memory = New-Object System.IO.MemoryStream
    $encoder.Save($memory)
    [pscustomobject]@{ Size = $size; Bytes = $memory.ToArray() }
}

# ICO: ICONDIR (6 bytes) + ICONDIRENTRY (16 bytes each) + PNG payloads.
$output = New-Object System.IO.MemoryStream
$writer = New-Object System.IO.BinaryWriter($output)
$writer.Write([uint16]0)
$writer.Write([uint16]1)
$writer.Write([uint16]$frames.Count)
$offset = 6 + 16 * $frames.Count
foreach ($frame in $frames) {
    $dimension = if ($frame.Size -ge 256) { 0 } else { $frame.Size }
    $writer.Write([byte]$dimension)
    $writer.Write([byte]$dimension)
    $writer.Write([byte]0)
    $writer.Write([byte]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]32)
    $writer.Write([uint32]$frame.Bytes.Length)
    $writer.Write([uint32]$offset)
    $offset += $frame.Bytes.Length
}
foreach ($frame in $frames) { $writer.Write($frame.Bytes) }
$writer.Flush()
[System.IO.File]::WriteAllBytes($target, $output.ToArray())
$writer.Dispose()

Write-Host "[make-icon] wrote $target ($($frames.Count) frames: $($sizes -join ', '))"
