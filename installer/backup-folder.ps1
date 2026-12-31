# Picks a folder for backup copies, and lets Smart Ledger use it.  It runs as you, because Smart Ledger's own
# Windows account can't open your files, and it gives access to only the folder you choose.
#   -Folder  Skips the window.  Used to check the installer.
param([string]$Folder)
$ErrorActionPreference = 'Stop'
$account = 'NT SERVICE\SmartLedger'
$title = 'Smart Ledger backup folder'
function Show-Problem($text) {
    if ($Folder) { [Console]::Error.WriteLine($text) } else { [void][System.Windows.Forms.MessageBox]::Show($text, $title, 'OK', 'Warning') }
    exit 1
}

Add-Type -AssemblyName System.Windows.Forms
$chosen = $Folder
if (!$chosen) {
    $window = New-Object System.Windows.Forms.FolderBrowserDialog
    $window.Description = 'Choose where to keep copies of your backups, such as a folder in OneDrive or on a USB drive.  A "Smart Ledger backups" folder is made inside it.'
    if ($env:OneDrive -and (Test-Path -LiteralPath $env:OneDrive)) { $window.SelectedPath = $env:OneDrive }
    # Keeps the window in front of the browser.
    $owner = New-Object System.Windows.Forms.Form -Property @{ TopMost = $true; ShowInTaskbar = $false; Opacity = 0 }
    $owner.Show()
    $answer = $window.ShowDialog($owner)
    $owner.Dispose()
    if ($answer -ne 'OK') { exit 0 }
    $chosen = $window.SelectedPath
}

if ($chosen.StartsWith('\\')) { Show-Problem 'Network folders are not supported.  Choose a folder in OneDrive or on a USB drive.' }
# Always its own folder, so nothing else you keep there is shared.
if ((Split-Path $chosen -Leaf) -ne 'Smart Ledger backups') { $chosen = Join-Path $chosen 'Smart Ledger backups' }
try { [void][System.IO.Directory]::CreateDirectory($chosen) } catch { Show-Problem "That folder can't be used.  $($_.Exception.Message)" }

# Drives without permissions, such as most USB sticks, don't need this and refuse it.
$format = ([System.IO.DriveInfo]([System.IO.Path]::GetPathRoot($chosen))).DriveFormat
if ($format -in 'NTFS', 'ReFS') {
    & "$env:SystemRoot\System32\icacls.exe" $chosen /grant "${account}:(OI)(CI)M" /Q | Out-Null
    if ($LASTEXITCODE -ne 0) { Show-Problem "Windows wouldn't let Smart Ledger use that folder.  Choose one that belongs to you." }
}
if ($Folder) { $chosen } else { Start-Process ('http://localhost:5185/backups?folder=' + [Uri]::EscapeDataString($chosen)) }
