# Builds the Windows installer into installer\Output.
#   -Compiler  Inno Setup 7's ISCC.exe, if it isn't in the usual place.
#   -SkipWeb   Use the screens that are already built.
param([string]$Compiler, [switch]$SkipWeb)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$root = Split-Path $PSScriptRoot
$publish = Join-Path $root 'publish'
$version = ([xml](Get-Content "$root\Directory.Build.props")).Project.PropertyGroup.Version

if (!$Compiler) {
    $Compiler = "$env:ProgramFiles\Inno Setup 7\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 7\ISCC.exe", "$env:LOCALAPPDATA\Programs\Inno Setup 7\ISCC.exe" | Where-Object { Test-Path $_ } | Select-Object -First 1
    if (!$Compiler) { throw 'Install Inno Setup 7 from https://jrsoftware.org, or pass -Compiler with the path to ISCC.exe.' }
}

if (!$SkipWeb) {
    Push-Location "$root\web"
    try { npm ci; npm run build } finally { Pop-Location }
}
if (!(Test-Path "$root\src\SmartLedger.Server\wwwroot\index.html")) { throw 'The screens are missing.  Run without -SkipWeb.' }

if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
dotnet publish "$root\src\SmartLedger.Server" -c Release -r win-x64 --self-contained -p:DebugType=none -o $publish
# Settings for running from source don't belong on someone's PC.
Remove-Item "$publish\appsettings.Development.json" -ErrorAction Ignore

& "$PSScriptRoot\notices.ps1" $publish

& $Compiler /Qp "/DVersion=$version" "$PSScriptRoot\SmartLedger.iss"
Get-Item "$PSScriptRoot\Output\SmartLedger-Setup.exe"
