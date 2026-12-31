# Turns the top half of a PDF's first page into a picture, with the reader that's part of Windows.
param([Parameter(Mandatory)][string]$Pdf, [Parameter(Mandatory)][string]$Png)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Runtime.WindowsRuntime
$null = [Windows.Storage.StorageFile, Windows.Storage, ContentType = WindowsRuntime]
$null = [Windows.Data.Pdf.PdfDocument, Windows.Data.Pdf, ContentType = WindowsRuntime]
$null = [Windows.Data.Pdf.PdfPageRenderOptions, Windows.Data.Pdf, ContentType = WindowsRuntime]
$null = [Windows.Storage.Streams.InMemoryRandomAccessStream, Windows.Storage.Streams, ContentType = WindowsRuntime]
$methods = [System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 }
$withResult = ($methods | Where-Object { $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0]
$plain = ($methods | Where-Object { $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncAction' })[0]
function Wait-For($operation, [type]$type) { $task = $withResult.MakeGenericMethod($type).Invoke($null, @($operation)); $task.Wait(); $task.Result }
$file = Wait-For ([Windows.Storage.StorageFile]::GetFileFromPathAsync($Pdf)) ([Windows.Storage.StorageFile])
$page = (Wait-For ([Windows.Data.Pdf.PdfDocument]::LoadFromFileAsync($file)) ([Windows.Data.Pdf.PdfDocument])).GetPage(0)
$stream = New-Object Windows.Storage.Streams.InMemoryRandomAccessStream
$options = New-Object Windows.Data.Pdf.PdfPageRenderOptions
$options.DestinationWidth = 1100
$options.DestinationHeight = 720
$half = New-Object Windows.Foundation.Rect 0, 0, $page.Size.Width, ($page.Size.Width * 720 / 1100)
$options.SourceRect = $half
$plain.Invoke($null, @($page.RenderToStreamAsync($stream, $options))).Wait()
$from = [System.IO.WindowsRuntimeStreamExtensions]::AsStreamForRead($stream.GetInputStreamAt(0))
$to = [System.IO.File]::Create($Png)
$from.CopyTo($to); $to.Dispose(); $from.Dispose()
