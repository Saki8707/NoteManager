# Zajednička provera za skripte: da li Windows preusmerava %LOCALAPPDATA% ovog procesa u privatnu kopiju
# nekog paketa (npr. kada je PowerShell pokrenut iz Claude desktop aplikacije). Vraća ime paketa ili $null.
function Get-NmRedirectingPackage {
    param([string]$LocalAppData = $env:LOCALAPPDATA)
    $name = 'nm-redirect-probe-' + [guid]::NewGuid().ToString('N') + '.tmp'
    $probe = Join-Path $LocalAppData $name
    try {
        Set-Content -Path $probe -Value 'x' -ErrorAction Stop -WhatIf:$false -Confirm:$false
        $packages = Join-Path $LocalAppData 'Packages'
        if (-not (Test-Path $packages)) { return $null }
        foreach ($p in Get-ChildItem $packages -Directory -ErrorAction SilentlyContinue) {
            if (Test-Path (Join-Path $p.FullName "LocalCache\Local\$name")) { return $p.Name }
        }
        return $null
    }
    catch { return $null }
    finally { Remove-Item $probe -Force -ErrorAction SilentlyContinue -WhatIf:$false -Confirm:$false }
}

function Assert-NmNotRedirected {
    $pkg = Get-NmRedirectingPackage
    if ($pkg) {
        throw "Ovaj PowerShell radi unutar paketa '$pkg' (npr. pokrenut iz Claude aplikacije), pa Windows prikazuje preusmerenu kopiju %LOCALAPPDATA% — NE tvoje stvarne podatke. Otvori Windows PowerShell iz Start menija i pokreni skriptu tamo."
    }
}
