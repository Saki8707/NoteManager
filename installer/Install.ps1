# Note Manager — instalacija za trenutnog korisnika (bez administratorskih prava).
# Kopira aplikaciju u %LOCALAPPDATA%\Programs\NoteManager, pravi prečicu u Start meniju
# i unos u "Aplikacije" (Settings > Apps) za deinstalaciju. Podaci korisnika se ne diraju.
#   -DesktopShortcut      napravi prečicu na radnoj površini bez pitanja
#   -NoDesktopShortcut    ne pravi prečicu na radnoj površini i ne pitaj
param([switch]$DesktopShortcut, [switch]$NoDesktopShortcut)
$ErrorActionPreference = 'Stop'
$src = Join-Path $PSScriptRoot 'NoteManager'
if (-not (Test-Path (Join-Path $src 'NoteManager.exe'))) { throw "Nije pronađen folder 'NoteManager' sa NoteManager.exe pored ove skripte." }
$dest = Join-Path $env:LOCALAPPDATA 'Programs\NoteManager'

Get-Process NoteManager -ErrorAction SilentlyContinue | ForEach-Object {
    Write-Host 'Note Manager je pokrenut — zatvorite ga (Izlaz iz tray menija) pa pokrenite instalaciju ponovo.' -ForegroundColor Yellow
    exit 1
}

Write-Host "Instaliram u $dest ..."
if (Test-Path $dest) { Remove-Item $dest -Recurse -Force }
New-Item -ItemType Directory -Force $dest | Out-Null
Copy-Item (Join-Path $src '*') $dest -Recurse -Force
Copy-Item (Join-Path $PSScriptRoot 'Uninstall.ps1') $dest -Force

$exe = Join-Path $dest 'NoteManager.exe'
$startMenu = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs'
$wsh = New-Object -ComObject WScript.Shell
function New-AppShortcut([string]$path) {
    $lnk = $wsh.CreateShortcut($path)
    $lnk.TargetPath = $exe
    $lnk.WorkingDirectory = $dest
    $lnk.IconLocation = (Join-Path $dest 'Assets\app.ico')
    $lnk.Description = 'Unos napomena i kopiranje u CRM, Kayako i Excel'
    $lnk.Save()
}
New-AppShortcut (Join-Path $startMenu 'Note Manager.lnk')

# Prečica na radnoj površini (GetFolderPath poštuje i OneDrive "Radna površina")
$desktopLnk = Join-Path ([Environment]::GetFolderPath('Desktop')) 'Note Manager.lnk'
$wantDesktop = $DesktopShortcut.IsPresent
if (-not $DesktopShortcut -and -not $NoDesktopShortcut) {
    $answer = Read-Host 'Napraviti prečicu na radnoj površini (Desktop)? [D/n]'
    $wantDesktop = -not ($answer -match '^[nN]')
}
if ($wantDesktop) { New-AppShortcut $desktopLnk; Write-Host 'Prečica na radnoj površini je napravljena.' }

$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\NoteManager'
New-Item -Path $key -Force | Out-Null
$ver = (Get-Item $exe).VersionInfo.ProductVersion
Set-ItemProperty $key DisplayName 'Note Manager'
Set-ItemProperty $key DisplayVersion $ver
Set-ItemProperty $key Publisher 'Note Manager'
Set-ItemProperty $key InstallLocation $dest
Set-ItemProperty $key DisplayIcon (Join-Path $dest 'Assets\app.ico')
Set-ItemProperty $key UninstallString "powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$dest\Uninstall.ps1`""
Set-ItemProperty $key NoModify 1 -Type DWord
Set-ItemProperty $key NoRepair 1 -Type DWord

Write-Host 'Instalacija je završena. Note Manager je u Start meniju.' -ForegroundColor Green
Start-Process $exe
