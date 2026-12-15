# Ručna rezervna kopija podataka (i programa ako postoji) — npr. pre prelaska sa stare instalacije.
# Samo KOPIRA — originalni podaci i program se ne menjaju.
#
# VAŽNO: pokreni iz OBIČNOG Windows PowerShell-a (Start meni → Windows PowerShell), NE iz Claude aplikacije
# ili drugog programa koji je MSIX paket. Takvi programi vide preusmerenu (privatnu) kopiju %LOCALAPPDATA%,
# pa bi kopija sadržala pogrešne/zastarele podatke. Skripta to proverava i tada odbija rad.
#
# Pokretanje (Note Manager mora biti zatvoren: ikonica pored sata -> Izlaz):
#   powershell -ExecutionPolicy Bypass -File tools\pre-upgrade-backup.ps1
param(
    [string]$LocalAppData = $env:LOCALAPPDATA,
    [string]$BackupRoot = (Join-Path $env:USERPROFILE 'NoteManager-backup'),
    [string[]]$ShortcutPaths = @(
        (Join-Path ([Environment]::GetFolderPath('Programs')) 'Note Manager.lnk'),
        (Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'Note Manager.lnk')),
    [switch]$SkipRunningCheck,
    [switch]$SkipPackageCheck
)
$ErrorActionPreference = 'Stop'

if (-not $SkipPackageCheck) {
    . (Join-Path $PSScriptRoot 'redirect-check.ps1')
    Assert-NmNotRedirected
}

$data = Join-Path $LocalAppData 'NoteManager'
$program = Join-Path $LocalAppData 'Programs\NoteManager'

if (-not $SkipRunningCheck -and (Get-Process NoteManager -ErrorAction SilentlyContinue)) {
    throw 'Note Manager je pokrenut. Zatvori ga (ikonica pored sata -> Izlaz) pa pokreni skriptu ponovo.'
}
if (-not (Test-Path (Join-Path $data 'key.dat'))) { throw "Nije pronađen folder sa podacima (key.dat): $data" }

# aktuelnost: prikaz vremena poslednje izmene podataka, da se vidi da su to današnji/očekivani podaci
$dataFiles = Get-ChildItem $data -File | Where-Object { $_.Name -like 'notemanager.db*' -or $_.Name -eq 'settings.json' }
$newest = ($dataFiles | Sort-Object LastWriteTime -Descending | Select-Object -First 1)
Write-Host ("Podaci: {0}  (poslednja izmena: {1:dd.MM.yyyy HH:mm}, {2})" -f $data, $newest.LastWriteTime, $newest.Name)

$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$dest = Join-Path $BackupRoot "manual-$stamp"
New-Item -ItemType Directory -Force (Join-Path $dest 'data') | Out-Null

# podaci (bez podfoldera backups — to su već postojeće kopije aplikacije)
Get-ChildItem $data -Force | Where-Object { $_.Name -ne 'backups' } | ForEach-Object {
    Copy-Item $_.FullName (Join-Path $dest 'data') -Recurse -Force
}
if (Test-Path $program) {
    New-Item -ItemType Directory -Force (Join-Path $dest 'program') | Out-Null
    Copy-Item (Join-Path $program '*') (Join-Path $dest 'program') -Recurse -Force
}
New-Item -ItemType Directory -Force (Join-Path $dest 'shortcuts') | Out-Null
foreach ($l in $ShortcutPaths) { if (Test-Path $l) { Copy-Item $l (Join-Path $dest ("shortcuts\" + ($(if ($l -like '*Start Menu*' -or $l -like '*StartMenu*') { 'start-' } else { 'desktop-' }) + (Split-Path $l -Leaf)))) } }
$run = (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name NoteManager -ErrorAction SilentlyContinue).NoteManager
Set-Content (Join-Path $dest 'autostart.txt') ($(if ($run) { $run } else { '' })) -Encoding UTF8
Set-Content (Join-Path $dest 'info.txt') ("Napravljeno: {0:yyyy-MM-dd HH:mm:ss}`r`nPoslednja izmena podataka u originalu: {1:yyyy-MM-dd HH:mm:ss} ({2})" -f (Get-Date), $newest.LastWriteTime, $newest.Name) -Encoding UTF8

# provera: kontrolni zbirovi originala i kopije moraju biti isti
$bad = 0
foreach ($pair in @(@($data, 'data'), @($program, 'program'))) {
    if (-not (Test-Path $pair[0])) { continue }
    Get-ChildItem $pair[0] -Recurse -File | Where-Object { $_.FullName -notlike "*\backups\*" } | ForEach-Object {
        $rel = $_.FullName.Substring($pair[0].Length).TrimStart('\')
        $c = Join-Path (Join-Path $dest $pair[1]) $rel
        if (-not (Test-Path $c) -or (Get-FileHash $c).Hash -ne (Get-FileHash $_.FullName).Hash) { $bad++; Write-Warning "Razlika: $rel" }
    }
}
if ($bad -gt 0) { throw "Rezervna kopija NIJE ispravna ($bad razlika). Ne nastavljaj." }
Write-Host "Rezervna kopija je napravljena i proverena: $dest" -ForegroundColor Green
Write-Host 'Sadrži podatke (šifrovane) i ključ za njih - čuvaj je kao poverljivu i ne šalji je nikome.'
$dest
