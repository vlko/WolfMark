# CLAUDE.md – pravidlá pre prácu na projekte WolfMark

Čítaj najprv `SPEC.md` (čo a prečo) a `BACKLOG.md` (poradie práce). Pracuj vždy na jednej položke backlogu (`M2-04` a pod.), po dokončení over akceptačné kritériá a odškrtni ju.

## Stack v skratke
- .NET 11 (`global.json`, rollForward `latestFeature`), C# 15, WinUI 3 / Windows App SDK, **Native AOT od prvého commitu**.
- Doménová logika (Core, Storage, Index, Sync) nesmie referencovať WinUI – musí byť testovateľná v obyčajnom xUnit projekte.

## Tvrdé pravidlá
1. **AOT:** žiadna reflexia, `Activator.CreateInstance`, `Type.GetType` zo stringu, `dynamic`, reflexná JSON serializácia. JSON len cez `System.Text.Json` source generation (`JsonSerializerContext`). AOT a trim warningy sú chyby. Pred pridaním NuGet balíka over jeho AOT kompatibilitu (`IsAotCompatible`, testovací AOT publish).
2. **Bez EF Core** – `Microsoft.Data.Sqlite` s ručným mapovaním.
3. **UI vlákno je posvätné:** žiadne I/O, DB, embeddingy ani parsing na UI vlákne. Žiadne `.Result`, `.Wait()`, `GetAwaiter().GetResult()`. `CancellationToken` vo všetkých async API. Výsledky do UI cez `DispatcherQueue`.
   Výnimka: editor upravuje textový model a lexuje **dotknuté riadky** priamo na UI vlákne (ADR 0007) – je to rýchlejšie než prepnutie vlákna; celý dokument sa meria a lexuje na pozadí.
4. **Súbory sú zdroj pravdy**, SQLite je cache – každá funkcia musí fungovať aj po zmazaní `index.db`.
5. **Zápisy na disk sú atomické** (temp + replace). Nikdy natrvalo nemazať poznámky – len do koša (`.wolfmark/trash`, ADR 0016).
   Jediná výnimka: odstránenie z koša na výslovný pokyn používateľa (Nastavenia → Kôš), a aj to cez Kôš Windows tam, kde existuje.
6. **Do DB zapisuje len jeden writer** (kanál). Čítanie z oddelených spojení.
7. Interop cez **CsWin32**, nie ručné `DllImport`.
8. MVVM cez **CommunityToolkit.Mvvm** source generátory.

## Konvencie
- Identifikátory a komentáre v kóde po anglicky, UI texty cez `.resw` (sk, en).
- `Nullable` zapnuté, file-scoped namespaces, `sealed` triedy predvolene.
- Každá netriviálna logika (parser názvov, lexer, indexer, Claude Code parser) má unit testy; výkonovo citlivé časti benchmark (BenchmarkDotNet).
- Architektonické rozhodnutia zapisuj ako ADR do `docs/adr/NNNN-nazov.md`.

## Príkazy
```powershell
dotnet build WolfMark.sln -p:Platform=x64
dotnet test --solution WolfMark.CrossPlatform.slnf          # všetky testy (bez WinUI projektov)
dotnet build src/WolfMark.App -c Release -r win-x64 -p:Platform=x64        # najprv build: vytvorí WolfMark.pri
dotnet publish src/WolfMark.App -c Release -r win-x64 -p:Platform=x64      # AOT build
dotnet publish src/WolfMark.App -c Release -r win-arm64 -p:Platform=ARM64
python3 tools/gen-strings.py src/WolfMark.App/Strings      # po zmene UI textov (sk/en .resw + R.cs)
cd android; ./gradlew :core:test :app:assembleDebug :app:lintDebug          # Android aplikácia (JDK 21, Android SDK)
```
Na Linuxe/WSL: testy cez `WolfMark.CrossPlatform.slnf`; `dotnet build WolfMark.sln -p:Platform=x64`
typovo skontroluje aj WinUI projekty (PRI/manifest kroky sú mimo Windows vypnuté), spustiť sa nedajú.

## UI
- UI je v C# bez XAML (ADR 0002): väzby cez `Ui.Bind`, zoznamy cez `ItemsRepeater` + `ElementFactory`,
  farby cez `Theming/Palette`. View modely (`partial`, CommunityToolkit.Mvvm) nesmú robiť I/O na UI vlákne –
  volania služieb obaľ do `Task.Run`.
- Dve aplikácie: `WolfMark.App` (WinUI, Windows) a `WolfMark.Desktop` (Avalonia, macOS/Linux; ADR 0005). Každá
  funkcia ide do oboch v tej istej zmene. Logika patrí do `WolfMark.Presentation` (view modely, `SettingsEdit`,
  `NoteTexts`, `LaunchCommand`…) s unit testami; v UI projektoch ostáva len skladanie prvkov a väzby.
- Po zmene overiť: testy, `dotnet build WolfMark.sln`, `tools/smoke-linux.sh` nad buildom Desktopu; Windows smoke
  (`tools/smoke-windows.ps1`) beží na Windows a v CI.

## Android (`android/`, ADR 0017, 0018)
- Kotlin + Compose; logika bez Androidu patrí do modulu `core` (čistá JVM, unit testy), v `app` ostáva UI, MSAL a WorkManager.
- Pravidlá názvov súborov, protokol zdieľania, formátovacie príkazy editora (`MarkdownEditing`), lexer Markdownu
  (`MarkdownLineLexer`), skladanie dlhých citátov (`QuoteFold`, ADR 0019), rozdiel dvoch verzií (`LineDiff`, ADR 0020), meno kópie súboru spoza poznámok (`ExternalName`, ADR 0021), stránka dňa (`SessionNoteTurns`, `DayPage`, `DayStrip`, `WorkHours`, ADR 0022) a šablóny poznámok (`NoteTemplate`, ADR 0024) existujú dvakrát (C# a Kotlin). Držia ich pri sebe `testdata/*.json`:
  zmena pravidla = zmena oboch implementácií aj vektorov v tej istej zmene.
- Aplikácia poznámky číta, pridáva nové (`Share_HHmm.md`, obrázky do `assets`) a upravuje existujúce (ADR 0018).
  Existujúcu poznámku prepíše **len cez verziu, z ktorej úprava vyšla** (`GraphClient.replace` s `cTag`); pri zmene
  inde nič nezapíše a rozhodne používateľ. Nové súbory len s `conflictBehavior=fail`. Nikdy nemaže. Premenúva
  **len zmenou tagu** (`NoteRetag`, meno podľa `NoteName.withTag`), len s pripojením.
  Jediná výnimka: **konfliktnú kópiu** (`meno-POČÍTAČ.md`) smie na výslovný pokyn používateľa **presunúť do koša
  poznámok** (`.wolfmark/trash`, ADR 0016) alebo **premenovať na bežnú poznámku** (`ConflictCopies`, ADR 0018) –
  presun a premenovanie, nie zmazanie; nič iné sa presunúť nedá a žiadny súbor sa tým neprepíše.
- Šablóny tagov (`.wolfmark/templates`, ADR 0024) telefón **len číta** (kópia v `NoteMirror`, vyplnenie `TemplateFill`);
  píšu sa na počítači. Poznámka, v ktorej je len šablóna, sa neukladá ani neposiela.
- Súbor `.md` z inej aplikácie (ADR 0021) len číta (`OpenFileActivity`, iba `content:`); medzi poznámky ho dostane
  len kópia cez `EditStore`. Jeho meno ani obsah nie sú dôveryhodné: meno ide vždy cez `ExternalName`, obrázky sa neotvárajú.
- Rozpísaný text patrí do `EditStore`, nie do kópie poznámok (`NoteMirror` je obraz OneDrive a prepisuje sa).

## Pri neistote
- Ak sa API Windows App SDK / .NET 11 líši od tvojich predpokladov, over v dokumentácii (odkazy v `SPEC.md` §10) – špecifikácia vznikla počas RC verzií .NET 11 (GA 11.0.100 je od 10. 11. 2026).
- Ak niečo nejde pod AOT, zastav sa, zapíš problém a navrhni alternatívu namiesto obchádzania analyzérov.
