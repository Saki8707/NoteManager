# Rezervna kopija PRE prelaska sa stare instalacije (Install.cmd) na verziju sa automatskim ažuriranjem.
# Samo KOPIRA — originalni podaci i program se ne menjaju.
# Pokretanje (Note Manager mora biti zatvoren: ikonica pored sata -> Izlaz):
#   powershell -ExecutionPolicy Bypass -File tools\pre-upgrade-backup.ps1
param(
    [string]$LocalAppData = $env:LOCALAPPDATA,
    [string]$BackupRoot = (Join-Path $env:USERPROFILE 'NoteManager-backup'),
    [string[]]$ShortcutPaths = @(
        (Join-Path ([Environment]::GetFolderPath('Programs')) 'Note Manager.lnk'),
        (Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'Note Manager.lnk')),
    [switch]$SkipRunningCheck
)
$ErrorActionPreference = 'Stop'
$data = Join-Path $LocalAppData 'NoteManager'
$program = Join-Path $LocalAppData 'Programs\NoteManager'

if (-not $SkipRunningCheck -and (Get-Process NoteManager -ErrorAction SilentlyContinue)) {
    throw 'Note Manager je pokrenut. Zatvori ga (ikonica pored sata -> Izlaz) pa pokreni skriptu ponovo.'
}
if (-not (Test-Path $data)) { throw "Nije pronađen folder sa podacima: $data" }

$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$dest = Join-Path $BackupRoot "pre-1.1.0-$stamp"
New-Item -ItemType Directory -Force (Join-Path $dest 'data') | Out-Null

Copy-Item (Join-Path $data '*') (Join-Path $dest 'data') -Recurse -Force
if (Test-Path $program) {
    New-Item -ItemType Directory -Force (Join-Path $dest 'program') | Out-Null
    Copy-Item (Join-Path $program '*') (Join-Path $dest 'program') -Recurse -Force
}
New-Item -ItemType Directory -Force (Join-Path $dest 'shortcuts') | Out-Null
foreach ($l in $ShortcutPaths) { if (Test-Path $l) { Copy-Item $l (Join-Path $dest ("shortcuts\" + ($(if ($l -like '*Start Menu*' -or $l -like '*StartMenu*') { 'start-' } else { 'desktop-' }) + (Split-Path $l -Leaf)))) } }
$run = (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name NoteManager -ErrorAction SilentlyContinue).NoteManager
Set-Content (Join-Path $dest 'autostart.txt') ($(if ($run) { $run } else { '' })) -Encoding UTF8

# provera: kontrolni zbirovi originala i kopije moraju biti isti
$bad = 0
foreach ($pair in @(@($data, 'data'), @($program, 'program'))) {
    if (-not (Test-Path $pair[0])) { continue }
    Get-ChildItem $pair[0] -Recurse -File | ForEach-Object {
        $rel = $_.FullName.Substring($pair[0].Length).TrimStart('\')
        $c = Join-Path (Join-Path $dest $pair[1]) $rel
        if (-not (Test-Path $c) -or (Get-FileHash $c).Hash -ne (Get-FileHash $_.FullName).Hash) { $bad++; Write-Warning "Razlika: $rel" }
    }
}
if ($bad -gt 0) { throw "Rezervna kopija NIJE ispravna ($bad razlika). Ne nastavljaj sa instalacijom." }
Write-Host "Rezervna kopija je napravljena i proverena: $dest" -ForegroundColor Green
Write-Host 'Sadrži podatke (šifrovane) i ključ za njih — čuvaj je kao poverljivu i ne šalji je nikome.'
$dest
