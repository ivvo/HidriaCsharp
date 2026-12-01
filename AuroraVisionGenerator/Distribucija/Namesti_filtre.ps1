# Namestitev filtrov HidriaPLC za Aurora Vision Studio 5.7 Professional
#  - PLCSnap7Filters_x64.dll -> Dokumenti\Aurora Vision Studio 5.7 Professional\Filters\x64\
#  - snap7.dll               -> namestitvena mapa Aurore (potrebne so administratorske pravice)
# Obstojeci datoteki se pred zamenjavo shranita kot *.bak_<datum_cas>.
# Zagon: desni klik -> "Run with PowerShell" (Aurora mora biti zaprta).

$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$stamp = Get-Date -Format 'yyyyMMdd_HHmmss'

function Copy-WithBackup($from, $toDir) {
    New-Item -ItemType Directory -Force -Path $toDir | Out-Null
    $target = Join-Path $toDir (Split-Path -Leaf $from)
    if (Test-Path $target) {
        if ((Get-FileHash $target).Hash -eq (Get-FileHash $from).Hash) { Write-Host "  ze enaka: $target"; return }
        Copy-Item $target "$target.bak_$stamp"
        Write-Host "  varnostna kopija: $target.bak_$stamp"
    }
    Copy-Item $from $target -Force
    Write-Host "  kopirano: $target"
}

# 1) uporabniski filter
$docs = [Environment]::GetFolderPath('MyDocuments')
$filterDir = Join-Path $docs 'Aurora Vision Studio 5.7 Professional\Filters\x64'
Write-Host "1) Filter HidriaPLC -> $filterDir"
Copy-WithBackup (Join-Path $here 'PLCSnap7Filters_x64.dll') $filterDir

# 2) snap7.dll v namestitveno mapo Aurore
$candidates = @()
if ($env:AVS_PROFESSIONAL_SDK5_7) { $candidates += (Split-Path -Parent $env:AVS_PROFESSIONAL_SDK5_7) }
$candidates += 'C:\Program Files\Aurora Vision\Aurora Vision Studio 5.7 Professional',
               'D:\Program Files\Aurora Vision\Aurora Vision Studio 5.7 Professional'
$install = $candidates | Where-Object { $_ -and (Test-Path (Join-Path $_ 'AuroraVisionStudio.exe')) } | Select-Object -First 1
if (-not $install) {
    Write-Host "2) Namestitvene mape Aurore nisem nasel. Rocno kopiraj snap7.dll poleg AuroraVisionStudio.exe." -ForegroundColor Yellow
} else {
    Write-Host "2) snap7.dll -> $install"
    try { Copy-WithBackup (Join-Path $here 'snap7.dll') $install }
    catch {
        Write-Host "  Ni pravic za pisanje. Zazeni PowerShell kot administrator in ponovi, ali rocno kopiraj snap7.dll v:`n  $install" -ForegroundColor Yellow
    }
}
Write-Host "`nKoncano. Znova zazeni Aurora Vision Studio - v Toolboxu morajo biti filtri HidriaPLC*."
Read-Host 'Pritisni Enter za zapiranje'
