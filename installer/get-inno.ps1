# Downloads a known copy of Inno Setup into a folder, without installing it, and returns the compiler's path.
param([Parameter(Mandatory)][string]$Folder)
$ErrorActionPreference = 'Stop'
$file = Join-Path $Folder 'innosetup.exe'
New-Item $Folder -ItemType Directory -Force | Out-Null
Invoke-WebRequest 'https://github.com/jrsoftware/issrc/releases/download/is-7_1_1/innosetup-7.1.1-x64.exe' -OutFile $file
if ((Get-FileHash $file -Algorithm SHA256).Hash -ne '8A5A6711C3766A6E5FB74F280BA0E3551E719CE94538D901FDBD1F8F9920B3F0') { throw "The Inno Setup download isn't the expected file." }
$target = Join-Path $Folder 'app'
$run = Start-Process $file -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/PORTABLE=1', '/CURRENTUSER', '/NOICONS', "/DIR=`"$target`"" -Wait -PassThru
if ($run.ExitCode) { throw "Inno Setup couldn't be unpacked ($($run.ExitCode))." }
Join-Path $target 'ISCC.exe'
