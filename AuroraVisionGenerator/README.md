# AVG – Aurora Vision Generator

Iz opisa projekta (postaje + rezultati na postajo) zgenerira Aurora Vision projekt iz predloge
`HidriaVisionTemplate` (Station 1 = vzorec), PLC del (SCL) in navodila.
Specifikacija: `D:\Claude\Dokumentacije\AuroraVision\Generator\AVG_SPEC.md`.

## Struktura

| Pot | Vsebina |
|---|---|
| `src/AuroraVisionGenerator.Core` | model (`Model/VisionProject.cs`, JSON), `Avcode/AvcodeDocument` (funkcije, globali, direktive – zapis bajt-v-bajt), `Avhmi/AvhmiDocument` (kontrole po imenu, lastnosti, vezave), `Validation/ProjectValidator` (statična preverba), `Text/TextFile` (BOM + CRLF) |
| `src/AuroraVisionGenerator.Core/Generation` | `ProjectGenerator` (orkestracija + mape), `AvcodeGenerator`, `AvhmiGenerator`, `LanguageFileGenerator`, `ResultGenerator` (rezultat 2 = vzorec za 2..R), `StationText` (pravila Station1 → StationK); `Plc/` (PlcLayout, PlcSclGenerator, SignalListGenerator, HmiScreenGenerator), `Docs/` (DocBuilder, ProjectDocsGenerator) |
| izhod generiranega projekta | `<ime>.avproj/.avcode/.avhmi/.avview`, `Files`, `Recipes\StationK`, `SavedFiles`; `PLC\<ime>_PLC.scl` + `<ime>_Signali.csv`; `PLC\HMI_KTP700\Screens\Vision_StationK.xml` (zaslon KTP700 v TIA Openness XML za uvoz s TIA_ToolKit – postopek v PLC navodilih, pogl. 7); `Navodila\` (.docx/.html/.md) |
| `src/AuroraVisionGenerator.Core/Merge` + `Generation/ProjectUpdater.cs` | posodobitev obstoječega projekta: `LineMerge` (Myers + diff3), `AvcodeMerge` (po funkcijah/globalih), `.avg` v projektu = opis + baseline + varnostne kopije |
| `src/AuroraVisionGenerator.Wpf` | okno: projekt, PLC, postaje, rezultati; Odpri/Shrani (*.avg.json), Preveri, Generiraj projekt |
| `src/AuroraVisionGenerator.Cli` | `AuroraVisionGenerator.Cli <projekt.avg.json> <izhodna mapa>` ali `--primer <datoteka>` |
| `Examples` | primera opisa `Primer_2postaji.avg.json`, `Primer_rezultati.avg.json` (1/3/16 rezultatov) |
| `tests/AuroraVisionGenerator.Tests` | xUnit: povratni zapis predloge, struktura, validator, model, posodabljanje |
| `publish.ps1`, `Distribucija/` | paket za sodelavce (glej Distribucija) |
| `Template/HidriaVisionTemplate` | predloga (kopija iz `MyProjects\HidriaVisionTemplate`, verzija v `TEMPLATE_VERSION.txt`) |

## Ukazi

```
dotnet build
dotnet test
dotnet run --project src\AuroraVisionGenerator.Wpf
dotnet run --project src\AuroraVisionGenerator.Cli -- Examples\Primer_2postaji.avg.json D:\Claude\AuroraVisionGenerator_Izhod\Test2Postaji
```

## Pravila

- Aurora nima CLI: statični validator ujame najpogostejše napake, končna potrditev je vedno **Program Issues** v Aurori.
- Datoteke zapisuj kot Aurora: `.avcode` brez BOM, `.avhmi` z BOM, oboje CRLF (`TextFile` to ohrani).
- Postaje v kodi so `Station1..N`; prikazno ime le v napisih. Recepti per postaja v `Recipes\<Id>\`. Število postaj ni omejeno.
- Ob spremembi predloge v Aurori jo znova kopiraj v `Template\` (delovne datoteke iz `MyProjects`, ne `git show` – git hrani LF).

## Distribucija (paket za sodelavce)

```
.\publish.ps1
```

Zažene teste, zgradi samostojen `AVG_Generator.exe` (win-x64, self-contained, single file – sodelavci ne potrebujejo .NET) in sestavi
`artifacts\AVG_Generator_<datum>\` + `.zip` (mapa `artifacts\` je v `.gitignore`):

| V paketu | Od kod |
|---|---|
| `AVG_Generator.exe` | `dotnet publish src\AuroraVisionGenerator.Wpf` |
| `Template\` | `Template\` (mora ostati poleg .exe – `FindTemplateDirectory` jo išče ob .exe) |
| `Primeri\` | `Examples\*.avg.json` |
| `Navodila\AVG_NAVODILA_UPORABA.*` | `-GuideDir` (privzeto `D:\Claude\Dokumentacije\AuroraVision`; vir `_src\content_avg_uporaba.txt`, `gen_docs.ps1`) |
| `Filtri\PLCSnap7Filters_x64.dll`, `snap7.dll` | `-FilterDll` (privzeto živa mapa filtrov v Dokumentih), `-Snap7Dll` (privzeto namestitev Aurore) |
| `Filtri\Namesti_filtre.ps1`, `PREBERI.txt` | `Distribucija\` |
| `VERZIJA.txt` | commit generatorja, `TEMPLATE_VERSION.txt`, datum filtra |

- Filter mora biti **Release** build – skripta zavrne DLL, ki uvaža Debug runtime (`MSVCP140D`, `ucrtbased` …), ker ta deluje samo na PC-jih z Visual Studiom.
- `PLCSnap7Filters` tu NE gradimo: njegov OutDir je živa mapa filtrov Aurore. Za paket iz drugega vira ga zgradi iz kopije izvorne kode z drugim OutDir in podaj `-FilterDll`.
- Stikala: `-SkipTests`, `-NoFilters`, `-Name`, `-OutRoot`.
- Pred objavo preveri, da je generator commitan (vrstica `Generator:` v `VERZIJA.txt`).

## Faze

1. ✅ priprava predloge v Aurori · 2a ✅ osnova C# · 2b ✅ več postaj (Aurora OK) · 2c ✅ rezultati 1..16 (Aurora OK; tabela na zaslonu do 9 rezultatov – DetailedListView ima 16 stolpcev) · 3 ✅ PLC (SCL + signali CSV) + navodila (MD + HTML + DOCX) – TIA test čaka · 4 ✅ WPF · 5 ✅ Posodobi projekt (tristransko spajanje z `.avg\baseline`, Aurora OK) · distribucija ✅ `publish.ps1`
