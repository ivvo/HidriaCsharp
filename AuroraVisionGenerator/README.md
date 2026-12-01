# AVG – Aurora Vision Generator

Iz opisa projekta (postaje + rezultati na postajo) zgenerira Aurora Vision projekt iz predloge
`HidriaVisionTemplate` (Station 1 = vzorec), PLC del (SCL) in navodila.
Specifikacija: `D:\Claude\Dokumentacije\AuroraVision\Generator\AVG_SPEC.md`.

## Struktura

| Pot | Vsebina |
|---|---|
| `src/AuroraVisionGenerator.Core` | model (`Model/VisionProject.cs`, JSON), `Avcode/AvcodeDocument` (funkcije, globali, direktive – zapis bajt-v-bajt), `Avhmi/AvhmiDocument` (kontrole po imenu, lastnosti, vezave), `Validation/ProjectValidator` (statična preverba), `Text/TextFile` (BOM + CRLF) |
| `src/AuroraVisionGenerator.Core/Generation` | `ProjectGenerator` (orkestracija + mape), `AvcodeGenerator`, `AvhmiGenerator`, `LanguageFileGenerator`, `ResultGenerator` (rezultat 2 = vzorec za 2..R), `StationText` (pravila Station1 → StationK); `Plc/` (PlcLayout, PlcSclGenerator, SignalListGenerator), `Docs/` (DocBuilder, ProjectDocsGenerator) |
| `src/AuroraVisionGenerator.Core/Merge` + `Generation/ProjectUpdater.cs` | posodobitev obstoječega projekta: `LineMerge` (Myers + diff3), `AvcodeMerge` (po funkcijah/globalih), `.avg` v projektu = opis + baseline + varnostne kopije |
| `src/AuroraVisionGenerator.Wpf` | okno: projekt, PLC, postaje, rezultati; Odpri/Shrani (*.avg.json), Preveri, Generiraj projekt |
| `src/AuroraVisionGenerator.Cli` | `AuroraVisionGenerator.Cli <projekt.avg.json> <izhodna mapa>` ali `--primer <datoteka>` |
| `Examples` | primera opisa `Primer_2postaji.avg.json`, `Primer_rezultati.avg.json` (1/3/16 rezultatov) |
| `tests/AuroraVisionGenerator.Tests` | xUnit: povratni zapis predloge, struktura, validator, model |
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

## Faze

1. ✅ priprava predloge v Aurori · 2a ✅ osnova C# · 2b ✅ več postaj (Aurora OK) · 2c ✅ rezultati 1..16 (Aurora test čaka; tabela na zaslonu do 9 rezultatov – DetailedListView ima 16 stolpcev) · 3 ✅ PLC (SCL + signali CSV) + navodila (MD + HTML + DOCX) – TIA test čaka · 4 WPF · 5 ✅ Posodobi projekt (tristransko spajanje z `.avg\baseline`, Aurora test čaka)
