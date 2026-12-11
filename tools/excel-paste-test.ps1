# Proverava stvarno lepljenje Copy Excel izlaza u Microsoft Excel (COM automatizacija, nevidljiv Excel).
# Uzorke pravi jedinični test Write_excel_paste_samples (dotnet test) iz pravog koda aplikacije:
# %TEMP%\nm-excel-samples.json sa tekstom (TSV) i HTML verzijom, kao što ih aplikacija stavlja u clipboard.
# Pokretanje: powershell -STA -ExecutionPolicy Bypass -File tools\excel-paste-test.ps1
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
$samples = Get-Content (Join-Path $env:TEMP 'nm-excel-samples.json') -Raw -Encoding UTF8 | ConvertFrom-Json

function Set-Clip($text, $cfhtml) {
    $do = New-Object System.Windows.Forms.DataObject
    $do.SetData([System.Windows.Forms.DataFormats]::UnicodeText, $text)
    # CF_HTML se upisuje kao UTF-8 bajtovi (kao što radi WinRT DataPackage u aplikaciji)
    if ($cfhtml) { $do.SetData('HTML Format', (New-Object System.IO.MemoryStream (, [Text.Encoding]::UTF8.GetBytes($cfhtml + [char]0)))) }
    [System.Windows.Forms.Clipboard]::SetDataObject($do, $true)
    Start-Sleep -Milliseconds 200
}

$fail = 0
$xl = New-Object -ComObject Excel.Application
$xl.Visible = $false
$xl.DisplayAlerts = $false
try {
    $wb = $xl.Workbooks.Add()
    $ws = $wb.Worksheets.Item(1)
    $ws.Activate() | Out-Null
    foreach ($mode in 'text+html', 'text-only') {
        $base = if ($mode -eq 'text+html') { 1 } else { 20 }
        for ($r = 0; $r -lt $samples.Count; $r++) {
            $s = $samples[$r]
            if ($mode -eq 'text+html') { Set-Clip $s.text $s.html } else { Set-Clip $s.text $null }
            $ws.Range("A$($base + $r)").Select() | Out-Null
            $ok = $false
            for ($try = 0; $try -lt 8 -and -not $ok; $try++) {
                try { $ws.Paste(); $ok = $true } catch { Start-Sleep -Milliseconds 400 }
            }
            if (-not $ok) { throw "Excel nije prihvatio lepljenje (red $($base + $r))." }
        }
        for ($r = 0; $r -lt $samples.Count; $r++) {
            $row = $base + $r
            for ($c = 0; $c -lt 7; $c++) {
                $cell = $ws.Cells.Item($row, $c + 1)
                $text = [string]$cell.Text
                $exp = [string]$samples[$r].expected[$c]
                if ($cell.HasFormula) { $fail++; Write-Output "FAIL [$mode] red $row kolona $([char](65 + $c)): FORMULA '$($cell.Formula)'" }
                elseif ($mode -eq 'text+html' -and $text -ne $exp) { $fail++; Write-Output "FAIL [$mode] red $row kolona $([char](65 + $c)): '$text' != '$exp'" }
                elseif ($mode -eq 'text-only' -and $text.Trim() -ne $exp -and -not ($exp -match '^\+\d' )) { $fail++; Write-Output "FAIL [$mode] red $row kolona $([char](65 + $c)): '$text' != '$exp'" }
            }
            if ([string]$ws.Cells.Item($row, 8).Text -ne '') { $fail++; Write-Output "FAIL [$mode] red ${row}: višak kolona (H)" }
        }
        Write-Output "[$mode] provereno $($samples.Count) redova x 7 kolona"
    }
    $wb.Close($false)
}
finally {
    $xl.Quit()
    [System.Runtime.InteropServices.Marshal]::ReleaseComObject($xl) | Out-Null
    [System.Windows.Forms.Clipboard]::Clear()
}
if ($fail -eq 0) { Write-Output "EXCEL PASTE: OK" } else { Write-Output "EXCEL PASTE: $fail grešaka"; exit 1 }
