# Note Manager — deinstalacija. Lokalni podaci (%LOCALAPPDATA%\NoteManager) se brišu samo uz potvrdu.
$dest = Join-Path $env:LOCALAPPDATA 'Programs\NoteManager'
Get-Process NoteManager -ErrorAction SilentlyContinue | Stop-Process -Force
Remove-Item (Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\Note Manager.lnk') -Force -ErrorAction SilentlyContinue
Remove-Item (Join-Path ([Environment]::GetFolderPath('Desktop')) 'Note Manager.lnk') -Force -ErrorAction SilentlyContinue
Remove-Item 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\NoteManager' -Recurse -Force -ErrorAction SilentlyContinue
Remove-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name NoteManager -ErrorAction SilentlyContinue
$answer = Read-Host 'Obrisati i lokalne podatke (tabove, istoriju, statistiku, podešavanja)? [d/N]'
if ($answer -match '^[dDyY]') { Remove-Item (Join-Path $env:LOCALAPPDATA 'NoteManager') -Recurse -Force -ErrorAction SilentlyContinue }
Start-Process cmd.exe -ArgumentList "/c timeout /t 2 >nul & rmdir /s /q `"$dest`"" -WindowStyle Hidden
Write-Host 'Note Manager je uklonjen.'
