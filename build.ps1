# Build, testovi i pravljenje instalacionog paketa (dist\NoteManager-Setup.zip).
# XAML kompajler WinUI-ja ne podržava veoma duge putanje, zato se build radi preko privremenog
# slova diska (subst), koje se na kraju uklanja.
param([switch]$SkipTests, [switch]$SkipExcel)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$dotnetLocal = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet'
if (Test-Path (Join-Path $dotnetLocal 'dotnet.exe')) { $env:PATH = "$dotnetLocal;$env:PATH" }
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'

$drive = $null
if ($root.Length -gt 60) {
    foreach ($l in 'N', 'Q', 'W', 'Y', 'Z') { if (-not (Test-Path "${l}:\")) { $drive = "${l}:"; break } }
    subst $drive $root
    $work = "$drive\"
} else { $work = $root }

try {
    Push-Location $work
    if (-not $SkipTests) {
        dotnet test tests/NoteManager.Tests -c Release
        if ($LASTEXITCODE -ne 0) { throw 'Testovi nisu prošli.' }
        if (-not $SkipExcel -and (Test-Path 'HKLM:\SOFTWARE\Classes\Excel.Application')) {
            powershell -NoProfile -STA -ExecutionPolicy Bypass -File tools\excel-paste-test.ps1
            if ($LASTEXITCODE -ne 0) { throw 'Excel test lepljenja nije prošao.' }
        }
    }
    $out = Join-Path $work 'dist\package'
    if (Test-Path $out) { Remove-Item $out -Recurse -Force }
    dotnet publish src/NoteManager.App -c Release -r win-x64 --self-contained true -p:Platform=x64 -o (Join-Path $out 'NoteManager')
    if ($LASTEXITCODE -ne 0) { throw 'Publish nije uspeo.' }
    Copy-Item installer\Install.ps1, installer\Uninstall.ps1, installer\Install.cmd $out
    Copy-Item README.md $out -ErrorAction SilentlyContinue
    $zip = Join-Path $work 'dist\NoteManager-Setup.zip'
    if (Test-Path $zip) { Remove-Item $zip }
    Compress-Archive -Path (Join-Path $out '*') -DestinationPath $zip
    Write-Host "Gotovo: $zip" -ForegroundColor Green
}
finally {
    Pop-Location
    if ($drive) { subst $drive /D }
}
