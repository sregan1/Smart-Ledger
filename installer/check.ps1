# Installs, updates, and removes Smart Ledger for real.  Only for a throwaway machine, such as GitHub's.
#   -Previous  An earlier installer to start from, to check that updating keeps the books.
param([Parameter(Mandatory)][string]$Setup, [string]$Previous)
$ErrorActionPreference = 'Stop'
if (!$env:CI) { throw 'This changes the computer it runs on, so it only runs in CI.' }
$url = 'http://localhost:5185'
$data = "$env:ProgramData\SmartLedger"
$app = "$env:ProgramFiles\Smart Ledger"

function Confirm-That($name, $ok) { if ($ok) { "ok    $name" } else { Get-Content "$env:TEMP\setup.log" -ErrorAction Ignore | Select-Object -Last 60; Get-WinEvent -LogName Application -MaxEvents 10 -ErrorAction Ignore | Format-List TimeCreated, ProviderName, Message; throw "FAILED  $name" } }
function Invoke-Silent($file, $more) { (Start-Process $file -ArgumentList (@('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART') + $more) -Wait -PassThru).ExitCode }
function Get-Reply($path) { try { (Invoke-WebRequest "$url$path" -UseBasicParsing).StatusCode } catch { $_.Exception.Message } }

# Someone could have made this folder first, to keep a way in.
New-Item $data -ItemType Directory | Out-Null
icacls $data /grant '*S-1-5-32-545:(OI)(CI)F' | Out-Null

if (!$Previous) { $Previous = $Setup }
Confirm-That 'installs' ((Invoke-Silent $Previous "/LOG=$env:TEMP\setup.log") -eq 0)
Confirm-That 'answers' ((Get-Reply '/api/health') -eq 200)
Confirm-That 'shows its page' ((Invoke-WebRequest $url -UseBasicParsing).Content -match '<title>Smart Ledger')
$service = Get-CimInstance Win32_Service -Filter "Name='SmartLedger'"
Confirm-That 'runs under its own account' ($service.StartName -eq 'NT SERVICE\SmartLedger' -and $service.StartMode -eq 'Auto')
Confirm-That 'path is quoted' ($service.PathName -eq "`"$app\SmartLedger.Server.exe`"")
$who = @((Get-Acl $data).Access | ForEach-Object { $_.IdentityReference.Value } | Sort-Object -Unique)
Confirm-That "only the right accounts can open the books ($who)" (($who -join '|') -eq 'BUILTIN\Administrators|NT AUTHORITY\SYSTEM|NT SERVICE\SmartLedger')
$who = @((Get-Acl "$data\company.db").Access | ForEach-Object { $_.IdentityReference.Value } | Sort-Object -Unique)
Confirm-That "the same goes for the files ($who)" (($who -join '|') -eq 'BUILTIN\Administrators|NT AUTHORITY\SYSTEM|NT SERVICE\SmartLedger')
Confirm-That 'nothing outside this PC can connect' (@(Get-NetTCPConnection -LocalPort 5185 -State Listen).LocalAddress.Where({ $_ -notin '127.0.0.1', '::1' }).Count -eq 0)

for ($i = 0; $i -lt 60; $i++) { try { $practice = Invoke-RestMethod 'http://localhost:5186/api/practice'; break } catch { Start-Sleep -Milliseconds 500 } }
Confirm-That 'practice company answers' ($practice.statementBalance -eq 21690.10)

# Set up a company, so there's something to lose.
$session = New-Object Microsoft.PowerShell.Commands.WebRequestSession
function Send-Json($method, $path, $body) {
    $token = (Invoke-RestMethod "$url/api/session" -WebSession $session).token
    Invoke-RestMethod "$url$path" -Method $method -WebSession $session -ContentType 'application/json' -Headers @{ 'X-SmartLedger-Token' = $token } -Body ($body | ConvertTo-Json)
}
Send-Json POST '/api/setup' @{ companyName = 'Check Co'; booksBegin = '2027-01-01'; userName = 'owner'; password = 'correct horse battery' } | Out-Null
$before = (Get-Item "$data\company.db").CreationTimeUtc

# Only after the update, because the earlier version may not have this yet.
function Test-BackupFolder {
    # Someone's own folder, which the service can't open until the script lets it in.
    $mine = Join-Path ([Environment]::GetFolderPath('UserProfile')) 'Copies'
    New-Item $mine -ItemType Directory -Force | Out-Null
    icacls $mine /inheritance:r /grant:r "${env:USERNAME}:(OI)(CI)F" | Out-Null
    $reply = 'it was let in'
    try { Send-Json PUT '/api/backup-copy' @{ folder = "$mine\Direct"; isLocked = $false; password = $null } | Out-Null } catch { $reply = "$($_.Exception.Message)  $($_.ErrorDetails)" }
    Confirm-That "the service can't open your folders by itself ($reply)" ($reply -match 'allowed')
    $folder = powershell.exe -NoProfile -ExecutionPolicy Bypass -STA -File "$app\backup-folder.ps1" -Folder $mine
    Confirm-That "the folder script works ($folder)" ($LASTEXITCODE -eq 0 -and (Test-Path $folder))
    Send-Json PUT '/api/backup-copy' @{ folder = "$folder"; isLocked = $true; password = 'four quiet words here' } | Out-Null
    Confirm-That 'backups are copied there and checked' (@(Get-ChildItem $folder -Filter '*.locked.slbackup').Count -eq 1 -and (Invoke-RestMethod "$url/api/backup-copy" -WebSession $session).lastError -eq '')
    Confirm-That 'the page can open the folder window' ((Get-ItemProperty 'Registry::HKEY_LOCAL_MACHINE\Software\Classes\smartledger-folder\shell\open\command').'(default)' -like "*powershell.exe`" * -File `"$app\backup-folder.ps1`"")
}

# Reading a photo uses a part of Windows that the service has to be able to start.
function Test-Receipt {
    Add-Type -AssemblyName System.Drawing
    $photo = "$env:TEMP\receipt.png"
    $picture = New-Object System.Drawing.Bitmap 900, 700
    $pen = [System.Drawing.Graphics]::FromImage($picture); $pen.Clear('White')
    $font = New-Object System.Drawing.Font 'Arial', 36
    $y = 40
    foreach ($line in 'Corner Hardware', '03/05/2026', 'Hammer   20.00', 'Subtotal   20.00', 'Total   21.65') { $pen.DrawString($line, $font, [System.Drawing.Brushes]::Black, 40, $y); $y += 110 }
    $pen.Dispose(); $picture.Save($photo); $picture.Dispose()
    # Some copies of Windows Server don't have the reader at all.  Then the photo is kept, and you choose its charge.
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$app\Reading\read-receipt.ps1" -Path $photo 2>$null | Out-Null
    $canRead = $LASTEXITCODE -eq 0
    $token = (Invoke-RestMethod "$url/api/session" -WebSession $session).token
    Invoke-RestMethod "$url/api/receipts?name=receipt.png" -Method POST -WebSession $session -ContentType 'application/octet-stream' -Headers @{ 'X-SmartLedger-Token' = $token } -InFile $photo | Out-Null
    $receipt = @(Invoke-RestMethod "$url/api/receipts" -WebSession $session)[0]
    Confirm-That 'keeps a receipt' ($receipt.name -eq 'receipt.png')
    if ($canRead) { Confirm-That "the service reads a photo ($($receipt.total) on $($receipt.date))" ($receipt.total -eq 21.65 -and $receipt.date -eq '2026-03-05') }
    else { 'SKIPPED  reading a photo, because this Windows has no reader' }
}

$version = (Get-Item $Setup).VersionInfo.ProductVersion.Trim()
# The second time is a plain reinstall of the same version.
foreach ($how in 'updates', 'reinstalls') {
    Confirm-That "$how over what's there" ((Invoke-Silent $Setup "/LOG=$env:TEMP\setup.log") -eq 0)
    Confirm-That "$how to version $version" ((Invoke-RestMethod "$url/api/session" -WebSession $session).version -eq $version)
}
Test-BackupFolder
Test-Receipt
Confirm-That 'answers after the update' ((Get-Reply '/api/health') -eq 200)
Confirm-That 'kept the books' ((Get-Item "$data\company.db").CreationTimeUtc -eq $before -and (Invoke-RestMethod "$url/api/company" -WebSession $session).name -eq 'Check Co')

"a brand new secret`na brand new secret" | & "$app\SmartLedger.Server.exe" reset-password
Confirm-That 'resets a password' ($LASTEXITCODE -eq 0)
$session = New-Object Microsoft.PowerShell.Commands.WebRequestSession
Send-Json POST '/api/login' @{ userName = 'owner'; password = 'a brand new secret' } | Out-Null
Confirm-That 'signs in with it' ((Invoke-RestMethod "$url/api/company" -WebSession $session).name -eq 'Check Co')

Invoke-Silent "$app\unins000.exe" @() | Out-Null
for ($i = 0; $i -lt 40 -and (Test-Path "$app\SmartLedger.Server.exe"); $i++) { Start-Sleep -Milliseconds 500 }
Confirm-That 'removes the program and service' (!(Test-Path "$app\SmartLedger.Server.exe") -and !(Get-Service SmartLedger -ErrorAction Ignore))
Confirm-That 'leaves the books' (Test-Path "$data\company.db")
Confirm-That 'installs again' ((Invoke-Silent $Setup "/LOG=$env:TEMP\setup.log") -eq 0)
Confirm-That 'finds the old books' (!(Invoke-RestMethod "$url/api/session").setupNeeded)
