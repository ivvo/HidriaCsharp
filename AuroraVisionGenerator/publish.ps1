# Sestavi distribucijski paket AVG za sodelavce:
#   <OutRoot>\AVG_Generator_<datum>\  +  <OutRoot>\AVG_Generator_<datum>.zip
# Vsebina: AVG_Generator.exe (samostojen, brez .NET), Template\, Primeri\, Navodila\,
#          Filtri\ (PLCSnap7Filters_x64.dll Release + snap7.dll + Namesti_filtre.ps1), VERZIJA.txt, PREBERI.txt
#
# Primer:
#   .\publish.ps1 -FilterDll "<mapa Release builda>\PLCSnap7Filters_x64.dll"
#
# FilterDll mora biti RELEASE build (Debug potrebuje MSVCP140D/ucrtbased in dela samo s Visual Studiom).
# Ne gradi PLCSnap7Filters tu: njegov OutDir je ziva mapa filtrov Aurore (glej CLAUDE.md).

param(
    [string]$OutRoot   = (Join-Path $PSScriptRoot 'artifacts'),
    [string]$FilterDll = (Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Aurora Vision Studio 5.7 Professional\Filters\x64\PLCSnap7Filters_x64.dll'),
    [string]$Snap7Dll  = $(if ($env:AVS_PROFESSIONAL_SDK5_7) { Join-Path (Split-Path -Parent $env:AVS_PROFESSIONAL_SDK5_7) 'snap7.dll' } else { '' }),
    [string]$GuideDir  = 'D:\Claude\Dokumentacije\AuroraVision',
    [string]$Name      = ('AVG_Generator_' + (Get-Date -Format 'yyyy-MM-dd')),
    [switch]$SkipTests,
    [switch]$NoFilters
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$pkg  = Join-Path $OutRoot $Name
$zip  = "$pkg.zip"
$utf8Bom = New-Object System.Text.UTF8Encoding($true)

function Get-DllImports([string]$path) {
    $s = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($path))
    [regex]::Matches($s, '[A-Za-z0-9_\-\.]+\.dll') | ForEach-Object Value | Sort-Object -Unique
}

if (Test-Path $pkg) { throw "Mapa $pkg ze obstaja - izberi drug -Name ali jo odstrani." }
if (Test-Path $zip) { throw "$zip ze obstaja - izberi drug -Name ali ga odstrani." }

# 0) preverba filtrov (pred gradnjo, da ne ostane pol paketa)
if (-not $NoFilters) {
    if (-not (Test-Path $FilterDll)) { throw "FilterDll ne obstaja: $FilterDll (ali uporabi -NoFilters)." }
    if ((Get-DllImports $FilterDll) -match '^(MSVCP140D|VCRUNTIME140D|VCRUNTIME140_1D|ucrtbased)\.dll$') {
        throw ("{0} je DEBUG build (uvaza Debug runtime). Potreben je Release." -f $FilterDll)
    }
    if (-not $Snap7Dll -or -not (Test-Path $Snap7Dll)) { throw "snap7.dll ni najden ($Snap7Dll) - podaj -Snap7Dll." }
}

# 1) testi
if (-not $SkipTests) {
    Write-Host '1) dotnet test'
    dotnet test (Join-Path $root 'AuroraVisionGenerator.sln') --nologo -v q
    if ($LASTEXITCODE -ne 0) { throw 'Testi niso uspeli.' }
}

# 2) samostojen .exe
Write-Host '2) dotnet publish (win-x64, self-contained, single file)'
$pub = Join-Path $OutRoot "_publish_$Name"
dotnet publish (Join-Path $root 'src\AuroraVisionGenerator.Wpf') -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none -o $pub --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish ni uspel.' }

# 3) sestava mape
Write-Host "3) paket -> $pkg"
New-Item -ItemType Directory -Force -Path $pkg, "$pkg\Primeri", "$pkg\Navodila" | Out-Null
Copy-Item (Join-Path $pub 'AuroraVisionGenerator.Wpf.exe') (Join-Path $pkg 'AVG_Generator.exe')
Remove-Item $pub -Recurse -Force
Copy-Item (Join-Path $root 'Template') $pkg -Recurse
Copy-Item (Join-Path $root 'Examples\*.avg.json') "$pkg\Primeri"

$guides = Get-ChildItem $GuideDir -Filter 'AVG_NAVODILA_UPORABA.*' -ErrorAction SilentlyContinue
if ($guides) { $guides | Copy-Item -Destination "$pkg\Navodila" }
else { Write-Warning "Navodil AVG_NAVODILA_UPORABA.* ni v $GuideDir (vir: _src\content_avg_uporaba.txt, gen_docs.ps1)." }

$filterInfo = 'Filtri: niso prilozeni'
if (-not $NoFilters) {
    New-Item -ItemType Directory -Force -Path "$pkg\Filtri" | Out-Null
    Copy-Item $FilterDll, $Snap7Dll, (Join-Path $root 'Distribucija\Namesti_filtre.ps1') "$pkg\Filtri"
    $filterInfo = "Filtri:    PLCSnap7Filters_x64.dll Release ($((Get-Item $FilterDll).LastWriteTime.ToString('d. M. yyyy HH:mm'))), snap7.dll"
}

# 4) VERZIJA.txt + PREBERI.txt
# zadnji commit, ki se dotakne te mape; ce trenutna veja generatorja nima (npr. tia-toolkit), vzemi main
$commit = (git -C $root log -1 --format='%h %cd' --date=short -- . 2>$null)
if ($commit) {
    if (git -C $root status --porcelain -- . 2>$null) { $commit += ' (+ necommitane spremembe)' }
} else {
    $commit = (git -C $root log -1 --format='%h %cd' --date=short main -- . 2>$null)
    $commit = if ($commit) { "$commit (main; delovna mapa ni na veji z generatorjem - preveri, da je enaka)" } else { 'neznan (ni v gitu)' }
}
$tpl = Get-Content (Join-Path $root 'Template\HidriaVisionTemplate\TEMPLATE_VERSION.txt') -Raw
# tocna verzija Aurore iz .avproj predloge (Version="5.7.5" Revision="80526"): filter in Executor delujeta samo v isti verziji
$avproj = Get-ChildItem (Join-Path $root 'Template\HidriaVisionTemplate') -Filter *.avproj | Select-Object -First 1
$aurora = 'Aurora Vision Studio 5.7 Professional (verzija predloge ni znana)'
if ($avproj -and ((Get-Content $avproj.FullName -TotalCount 1) -match 'Version="([\d\.]+)"\s+Revision="(\d+)"')) {
    $aurora = "Aurora Vision Studio $($Matches[1]) Professional (revizija $($Matches[2])) in Runtime $($Matches[1]) - Executor in filter zahtevata isto verzijo kot Studio"
}
$ver = @"
AVG - Aurora Vision Generator
Paket:     $(Get-Date -Format 'd. M. yyyy')
Generator: $commit
Predloga:  $($tpl.Trim())
$filterInfo
$aurora
"@
[IO.File]::WriteAllText("$pkg\VERZIJA.txt", $ver, $utf8Bom)
Copy-Item (Join-Path $root 'Distribucija\PREBERI.txt') $pkg

# 5) ZIP
Write-Host "4) ZIP -> $zip"
Compress-Archive -Path $pkg -DestinationPath $zip -CompressionLevel Optimal
Write-Host ("Koncano: {0} ({1:N1} MB)" -f $zip, ((Get-Item $zip).Length / 1MB))
