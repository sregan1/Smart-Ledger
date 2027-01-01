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

# Everyone whose work is included, with their licenses.
$notices = [System.Text.StringBuilder]::new("Smart Ledger includes the following software.`n")
function Add-Notice($name, $license, $copyright, $files) {
    $texts = @($files | Where-Object { $_ } | ForEach-Object { Get-Content $_ -Raw })
    if (!$texts -and !$license) { throw "No license was found for $name." }
    [void]$notices.Append("`n" + ('=' * 78) + "`n$name`n$license`n$copyright`n")
    foreach ($text in $texts) { [void]$notices.Append("`n$text`n") }
}
$packages = (dotnet nuget locals global-packages --list) -replace '^global-packages:\s*', ''
$deps = Get-Content "$publish\SmartLedger.Server.deps.json" -Raw | ConvertFrom-Json -AsHashtable
$folders = @($deps.libraries.GetEnumerator() | Where-Object { $_.Value.type -eq 'package' } | ForEach-Object { Join-Path $packages $_.Value.path })
$folders += $deps.libraries.Keys | Where-Object { $_ -like 'runtimepack.*' } | ForEach-Object { Join-Path $packages ($_ -replace '^runtimepack\.', '').ToLowerInvariant() }
foreach ($folder in $folders | Sort-Object -Unique) {
    $spec = ([xml](Get-Content (Get-ChildItem $folder -Filter *.nuspec).FullName -Raw)).package.metadata
    $license = if ($spec.license.type -eq 'expression') { "License: $($spec.license.InnerText)" } elseif ($spec.licenseUrl) { "License: $($spec.licenseUrl)" }
    $files = Get-ChildItem $folder -Recurse -File -Include 'LICENSE*', 'THIRD-PARTY-NOTICES*', 'NOTICE*' | ForEach-Object FullName
    Add-Notice "$($spec.id) $($spec.version)" $license $spec.copyright $files
}
Add-Notice 'Liberation Sans 2.1.5' 'License: SIL Open Font License 1.1' '' "$root\src\SmartLedger.Server\Fonts\LICENSE.txt"
Push-Location "$root\web"
try { $modules = npm ls --omit=dev --all --parseable | Select-Object -Skip 1 | Sort-Object -Unique } finally { Pop-Location }
foreach ($module in $modules) {
    $about = Get-Content "$module\package.json" -Raw | ConvertFrom-Json
    Add-Notice "$($about.name) $($about.version)" "License: $($about.license)" '' (Get-ChildItem "$module\*" -File -Include 'LICENSE*', 'NOTICE*' | ForEach-Object FullName)
}
Get-ChildItem "$PSScriptRoot\licenses" -File | ForEach-Object { [void]$notices.Append("`n" + ('=' * 78) + "`nThe $($_.BaseName) license, for the software above that names it without including it`n`n$(Get-Content $_ -Raw)`n") }
Set-Content "$publish\THIRD-PARTY-NOTICES.txt" $notices.ToString()
Copy-Item "$root\LICENSE" "$publish\LICENSE.txt"

& $Compiler /Qp "/DVersion=$version" "$PSScriptRoot\SmartLedger.iss"
Get-Item "$PSScriptRoot\Output\SmartLedger-Setup.exe"
