# Reads the words in a photo or a scanned PDF with the reader that's part of Windows.  Nothing leaves this computer.
# Runs apart from Smart Ledger, so a strange file can't disturb your books.  Prints one line for each row of words.
param([Parameter(Mandatory)][string]$Path, [switch]$Pdf)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding $false
Add-Type -AssemblyName System.Runtime.WindowsRuntime
$null = [Windows.Data.Pdf.PdfPageRenderOptions, Windows.Data.Pdf, ContentType = WindowsRuntime]
$null = [Windows.Storage.StorageFile, Windows.Storage, ContentType = WindowsRuntime]
$null = [Windows.Media.Ocr.OcrEngine, Windows.Foundation, ContentType = WindowsRuntime]
$null = [Windows.Graphics.Imaging.BitmapDecoder, Windows.Graphics, ContentType = WindowsRuntime]
$null = [Windows.Storage.Streams.InMemoryRandomAccessStream, Windows.Storage.Streams, ContentType = WindowsRuntime]
$null = [Windows.Data.Pdf.PdfDocument, Windows.Data.Pdf, ContentType = WindowsRuntime]
$null = [Windows.Globalization.Language, Windows.Globalization, ContentType = WindowsRuntime]

$methods = [System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 }
$withResult = ($methods | Where-Object { $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0]
$plain = ($methods | Where-Object { $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncAction' })[0]
function Wait-For($operation, [type]$type) { $task = $withResult.MakeGenericMethod($type).Invoke($null, @($operation)); $task.Wait(); $task.Result }

$engine = [Windows.Media.Ocr.OcrEngine]::TryCreateFromLanguage((New-Object Windows.Globalization.Language 'en-US'))
if (!$engine) { $engine = [Windows.Media.Ocr.OcrEngine]::TryCreateFromUserProfileLanguages() }
if (!$engine) { [Console]::Error.WriteLine('no-reader'); exit 3 }

function Read-Picture($stream) {
    $decoder = Wait-For ([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($stream)) ([Windows.Graphics.Imaging.BitmapDecoder])
    $long = [Math]::Max($decoder.PixelWidth, $decoder.PixelHeight)
    # Two sizes, because what one misreads the other often gets right.
    foreach ($goal in 2600, 3800) {
        $scale = [Math]::Min([Math]::Min($goal / $long, 3), [Windows.Media.Ocr.OcrEngine]::MaxImageDimension / $long)
        $size = New-Object Windows.Graphics.Imaging.BitmapTransform
        $size.ScaledWidth = [uint32]($decoder.PixelWidth * $scale); $size.ScaledHeight = [uint32]($decoder.PixelHeight * $scale)
        $size.InterpolationMode = 'Fant'
        $picture = Wait-For ($decoder.GetSoftwareBitmapAsync('Bgra8', 'Premultiplied', $size, 'RespectExifOrientation', 'DoNotColorManage')) ([Windows.Graphics.Imaging.SoftwareBitmap])
        $words = @((Wait-For ($engine.RecognizeAsync($picture)) ([Windows.Media.Ocr.OcrResult])).Lines | ForEach-Object { $_.Words } | ForEach-Object {
            [pscustomobject]@{ Text = $_.Text; X = $_.BoundingRect.X; Middle = $_.BoundingRect.Y + $_.BoundingRect.Height / 2; Height = $_.BoundingRect.Height } } | Sort-Object Middle)
        $picture.Dispose()
        # The reader splits a row where there's a gap, so put "Total" and its amount back together.
        $row = @()
        foreach ($word in $words) {
            if ($row.Count -and [Math]::Abs(($row | Measure-Object Middle -Average).Average - $word.Middle) -gt [Math]::Max(6, ($row | Measure-Object Height -Average).Average * 0.55)) { ($row | Sort-Object X | ForEach-Object Text) -join ' '; $row = @() }
            $row += $word
        }
        if ($row.Count) { ($row | Sort-Object X | ForEach-Object Text) -join ' ' }
    }
}

$file = Wait-For ([Windows.Storage.StorageFile]::GetFileFromPathAsync($Path)) ([Windows.Storage.StorageFile])
if ($Pdf) {
    $document = Wait-For ([Windows.Data.Pdf.PdfDocument]::LoadFromFileAsync($file)) ([Windows.Data.Pdf.PdfDocument])
    for ($i = 0; $i -lt [Math]::Min($document.PageCount, 5); $i++) {
        $page = $document.GetPage($i)
        $stream = New-Object Windows.Storage.Streams.InMemoryRandomAccessStream
        $options = New-Object Windows.Data.Pdf.PdfPageRenderOptions
        $options.DestinationHeight = 2600
        $plain.Invoke($null, @($page.RenderToStreamAsync($stream, $options))).Wait()
        Read-Picture $stream
        $page.Dispose()
    }
}
else { Read-Picture (Wait-For ($file.OpenReadAsync()) ([Windows.Storage.Streams.IRandomAccessStreamWithContentType])) }
