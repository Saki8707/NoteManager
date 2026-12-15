# Povratak na staru instalaciju (1.0.0) iz rezervne kopije koju je napravio pre-upgrade-backup.ps1.
# Koraci: (1) deinstalira verziju sa automatskim ažuriranjem (podaci ostaju), (2) vraća stari program,
# prečice i unos u „Aplikacije“, (3) samo ako je zadato -RestoreData, vraća i podatke iz kopije.
# Pokretanje (Note Manager mora biti zatvoren):
#   powershell -ExecutionPolicy Bypass -File tools\rollback-to-legacy.ps1 -Backup "<folder kopije>" [-RestoreData]
# -WhatIf samo prikazuje šta bi se uradilo.
#
# VAŽNO: pokreni iz OBIČNOG Windows PowerShell-a (Start meni), NE iz Claude aplikacije — tamo Windows
# prikazuje preusmerenu kopiju %LOCALAPPDATA% i registra. Skripta to proverava i tada odbija rad.
# -RestoreData odbija kopiju čiji su podaci STARIJI od trenutnih (zaštita od vraćanja zastarelih podataka),
# osim uz izričit -AllowOlderData.
[CmdletBinding(SupportsShouldProcess = $true)]
param(
    [Parameter(Mandatory = $true)][string]$Backup,
    [switch]$RestoreData,
    [switch]$AllowOlderData,
    [string]$LocalAppData = $env:LOCALAPPDATA,
    [string]$StartMenuDir = [Environment]::GetFolderPath('Programs'),
    [string]$DesktopDir = [Environment]::GetFolderPath('DesktopDirectory'),
    [string]$UninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\NoteManager',
    [switch]$SkipRunningCheck,
    [switch]$SkipVelopackUninstall,
    [switch]$SkipPackageCheck
)
$ErrorActionPreference = 'Stop'
$data = Join-Path $LocalAppData 'NoteManager'
$program = Join-Path $LocalAppData 'Programs\NoteManager'
$velopack = Join-Path $LocalAppData 'NoteManagerApp'

if (-not $SkipPackageCheck) {
    . (Join-Path $PSScriptRoot 'redirect-check.ps1')
    Assert-NmNotRedirected
}

if (-not (Test-Path (Join-Path $Backup 'program\NoteManager.exe'))) { throw "U kopiji nema starog programa: $Backup\program" }
if ($RestoreData -and -not (Test-Path (Join-Path $Backup 'data\key.dat'))) { throw "U kopiji nema podataka: $Backup\data" }
if ($RestoreData -and -not $AllowOlderData) {
    $cur = Get-ChildItem $data -File -ErrorAction SilentlyContinue | Where-Object { $_.Name -like 'notemanager.db*' } | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    $bak = Get-ChildItem (Join-Path $Backup 'data') -File | Where-Object { $_.Name -like 'notemanager.db*' } | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if ($cur -and $bak -and $bak.LastWriteTime -lt $cur.LastWriteTime) {
        throw ("Podaci u kopiji ({0:dd.MM.yyyy HH:mm}) su STARIJI od trenutnih ({1:dd.MM.yyyy HH:mm}). Vraćanje bi izgubilo novije unose. Ako si sigurna, dodaj -AllowOlderData." -f $bak.LastWriteTime, $cur.LastWriteTime)
    }
}
if (-not $SkipRunningCheck -and (Get-Process NoteManager -ErrorAction SilentlyContinue)) {
    throw 'Note Manager je pokrenut. Zatvori ga (ikonica pored sata -> Izlaz) pa pokreni skriptu ponovo.'
}

# 1) deinstalacija nove verzije (Velopack ne dira %LOCALAPPDATA%\NoteManager)
#    Koristi se tačna komanda koju je Velopack upisao u „Aplikacije“ (Settings -> Apps).
$updateExe = Join-Path $velopack 'Update.exe'
if (-not $SkipVelopackUninstall -and (Test-Path $updateExe)) {
    $uninstall = (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\NoteManagerApp' -ErrorAction SilentlyContinue).UninstallString
    if ($PSCmdlet.ShouldProcess($velopack, 'Deinstalacija verzije sa automatskim ažuriranjem')) {
        if ($uninstall) {
            Start-Process cmd.exe -ArgumentList '/c', $uninstall -Wait -WindowStyle Hidden
        } else {
            throw "Nije pronađen unos NoteManagerApp u Aplikacijama. Deinstaliraj 'Note Manager' ručno (Settings -> Apps), pa pokreni skriptu sa -SkipVelopackUninstall."
        }
    }
}

# 2) stari program, prečice, unos u Aplikacije
if ($PSCmdlet.ShouldProcess($program, 'Vraćanje starog programa iz kopije')) {
    New-Item -ItemType Directory -Force $program | Out-Null
    Copy-Item (Join-Path $Backup 'program\*') $program -Recurse -Force
}
$exe = Join-Path $program 'NoteManager.exe'
$wsh = New-Object -ComObject WScript.Shell
foreach ($dir in $StartMenuDir, $DesktopDir) {
    $lnk = Join-Path $dir 'Note Manager.lnk'
    if ($PSCmdlet.ShouldProcess($lnk, 'Prečica na stari program')) {
        New-Item -ItemType Directory -Force $dir | Out-Null
        $s = $wsh.CreateShortcut($lnk); $s.TargetPath = $exe; $s.WorkingDirectory = $program
        $s.IconLocation = (Join-Path $program 'Assets\app.ico'); $s.Save()
    }
}
if ($PSCmdlet.ShouldProcess($UninstallKey, 'Unos u Aplikacije')) {
    New-Item -Path $UninstallKey -Force | Out-Null
    Set-ItemProperty $UninstallKey DisplayName 'Note Manager'
    Set-ItemProperty $UninstallKey DisplayVersion ((Get-Item $exe).VersionInfo.ProductVersion)
    Set-ItemProperty $UninstallKey InstallLocation $program
    Set-ItemProperty $UninstallKey DisplayIcon (Join-Path $program 'Assets\app.ico')
    Set-ItemProperty $UninstallKey UninstallString "powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$program\Uninstall.ps1`""
}

# 3) podaci — samo na izričit zahtev; trenutni podaci se prvo sačuvaju sa strane
if ($RestoreData) {
    $aside = "$data.pre-rollback-" + (Get-Date -Format 'yyyyMMdd-HHmmss')
    if ($PSCmdlet.ShouldProcess($data, "Vraćanje podataka iz kopije (trenutni se čuvaju u $aside)")) {
        if (Test-Path $data) { Copy-Item $data $aside -Recurse -Force }
        New-Item -ItemType Directory -Force $data | Out-Null
        Get-ChildItem $data -File | Remove-Item -Force
        Copy-Item (Join-Path $Backup 'data\*') $data -Recurse -Force
    }
}
Write-Host 'Povratak na staru verziju je završen.' -ForegroundColor Green
