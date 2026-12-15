# Namestitev filtrov HidriaPLC za Aurora Vision Studio 5.7 Professional in/ali Aurora Vision 5.7 Runtime (Executor)
#  - PLCSnap7Filters_x64.dll -> Dokumenti\Aurora Vision Studio 5.7 <Professional|Runtime>\Filters\x64\
#  - snap7.dll               -> namestitvena mapa Aurore (poleg AuroraVisionStudio.exe / AuroraVisionExecutor.exe);
#                               potrebne so administratorske pravice. Brez nje Aurora javi:
#                               "Unable to load filter library ... The specified module could not be found"
# Namesti v vse najdene namestitve (Professional in Runtime). Obstojece datoteke se pred zamenjavo shranijo kot *.bak_<datum_cas>.
# DLL filtra mora biti zgrajen za ISTO verzijo Aurore (npr. 5.7.5), kot je namescena.
# Zagon: desni klik -> "Run with PowerShell" (Aurora / Executor morata biti zaprta); za snap7.dll kot administrator.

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

$docs = [Environment]::GetFolderPath('MyDocuments')
$publicDocs = [Environment]::GetFolderPath('CommonDocuments')
$editions = @(
    @{ Name = 'Professional'; Exe = 'AuroraVisionStudio.exe';   Env = $env:AVS_PROFESSIONAL_SDK5_7 },
    @{ Name = 'Runtime';      Exe = 'AuroraVisionExecutor.exe'; Env = $null }
)
$found = 0
foreach ($e in $editions) {
    $folder = "Aurora Vision Studio 5.7 $($e.Name)"
    $candidates = @()
    if ($e.Env) { $candidates += (Split-Path -Parent $e.Env) }
    foreach ($root in @($env:ProgramFiles, 'C:\Program Files', 'D:\Program Files')) {
        if ($root) { $candidates += (Join-Path $root "Aurora Vision\$folder") }
    }
    $install = $candidates | Where-Object { $_ -and (Test-Path (Join-Path $_ $e.Exe)) } | Select-Object -First 1
    $userDir = Join-Path $docs "$folder\Filters\x64"
    $hasDocs = Test-Path (Join-Path $docs $folder)
    if (-not $install -and -not $hasDocs) { continue }
    $found++
    Write-Host "`n=== Aurora Vision 5.7 $($e.Name) ==="

    # 1) uporabniski filter (mapa uporabnika; Executor bere tudi Javni dokumenti\...\Filters\x64)
    Write-Host "1) Filter HidriaPLC -> $userDir"
    Copy-WithBackup (Join-Path $here 'PLCSnap7Filters_x64.dll') $userDir

    # 2) snap7.dll v namestitveno mapo
    if (-not $install) {
        Write-Host "2) Namestitvene mape ($($e.Exe)) nisem nasel. Rocno kopiraj snap7.dll poleg $($e.Exe)." -ForegroundColor Yellow
    } else {
        Write-Host "2) snap7.dll -> $install"
        try { Copy-WithBackup (Join-Path $here 'snap7.dll') $install }
        catch {
            Write-Host "  Ni pravic za pisanje. Zazeni PowerShell kot administrator in ponovi, ali rocno kopiraj snap7.dll v:`n  $install" -ForegroundColor Yellow
        }
    }
}
if ($found -eq 0) {
    Write-Host "Nisem nasel namestitve Aurora Vision 5.7 (Professional ali Runtime)." -ForegroundColor Yellow
} else {
    Write-Host "`nKoncano. Znova zazeni Aurora Vision Studio / Executor - v Studiu morajo biti v Toolboxu filtri HidriaPLC*,"
    Write-Host "Executor ob zagonu ne sme javiti 'Unable to load filter library ...PLCSnap7Filters_x64.dll'."
    Write-Host "Ce se napaka 'module could not be found' ponovi: namesti Microsoft Visual C++ 2015-2022 Redistributable (x64)."
}
Read-Host 'Pritisni Enter za zapiranje'
