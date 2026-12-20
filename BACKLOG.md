# WolfMark – backlog

Backlog je zoradený podľa míľnikov. Každý míľnik končí **funkčným, otestovaným stavom**, ktorý sa dá spustiť. Položky majú ID (`M1-03`), aby sa na ne dalo odkazovať v promptoch pre Claude Code („implementuj M2-04“).

Formát položky: **ID – názov** · popis · *Akceptačné kritériá (AK)*.

Legenda: 🟢 MVP · 🟡 odporúčané · ⚪ voliteľné

Stav: ✅ hotové a overené testami · 🟨 implementované, čaká na overenie na Windows / čiastočne · ⬜ otvorené

---

## M0 – Kostra projektu 🟢

- ✅ **M0-01 – Solution a projekty.** Vytvoriť štruktúru zo SPEC §2 (Core, Storage, Index, Sync.ClaudeCode, Editor, App + testy). `global.json` pre .NET 11, `Directory.Build.props` so spoločnými nastaveniami (`Nullable`, `TreatWarningsAsErrors`, `IsAotCompatible`, AOT/trim analyzéry).
  *Stav:* Build bez warningov (TreatWarningsAsErrors), Core/Storage/Index/Sync sú `net11.0` bez WinUI.
  *AK:* `dotnet build` prejde bez warningov; Core/Storage/Index nemajú referenciu na WinUI.
- ✅ **M0-02 – Prázdna WinUI 3 aplikácia s Native AOT.** Okno s Mica a vlastným title barom, `PublishAot=true`, `WindowsAppSDKSelfContained=true`, RID `win-x64` a `win-arm64`.
  *Stav:* Mica, vlastný title bar, `PublishAot`, self-contained, x64+ARM64. IL trimmer nad celou aplikáciou bez warningov; AOT publish beží v CI.
  Smoke test (`tools/smoke-windows.ps1`, CI po AOT publishi): importy všetkých binárok sú vo výstupe alebo súčasť
  Windows (bez .NET a VC++ redistributable), binárka sa spustí a vyrenderuje okno. Lokálne na Windows (2026-11-16):
  bez runtime súborov, štart a vykreslenie OK. Importy všetkých 37 binárok (vrátane oneskorených, `e_sqlite3`,
  `vec0`) prečítané z PE hlavičiek: len systémové DLL Windows, žiadny VC++ runtime ani .NET (WinAppSDK a Win2D majú
  CRT staticky).
  *AK:* `dotnet publish -c Release -r win-x64` vyprodukuje spustiteľný AOT binár; aplikácia sa spustí na čistom stroji bez nainštalovaného .NET.
- ✅ **M0-03 – Logovanie a DI.** Composition root, `ILogger` so súborovým sinkom v `%LOCALAPPDATA%\WolfMark\logs`, globálny handler neošetrených výnimiek.
  *Stav:* `AppHost` (ADR 0002), `FileLoggerProvider`, `BackgroundRunner` – test: výnimka sa zaloguje. Globálne handlery v `App`.
  *AK:* Výnimka v background tasku sa zaloguje a nezhodí aplikáciu.
- ✅ **M0-04 – CI.** GitHub Actions: build, testy, AOT publish pre x64 (artefakt).
  *Stav:* `.github/workflows/ci.yml` beží na každý push (Linux testy, Windows build/test/AOT publish x64/arm64,
  Avalonia AOT linux-x64/osx-arm64), `release.yml` na tag. Občasný pád testov na win-x64 (4 z 36 behov):
  `Full_reindex_of_10000_notes_is_fast` mal na runneri s Defenderom príliš tesný limit 10 s → 30 s; anotácie potom
  ukázali aj `External_edit_raises_exactly_one_change` – skutočná chyba watchera na Windows, opravená (M1-05).
  Padnuté testy sa vypíšu ako anotácie (`tools/ci-test-annotations.py`), ktoré sú verejné, hoci logy jobov
  vyžadujú admin práva. Akcie na Node 24 (checkout v7, setup-dotnet v6, upload v7, download v8).
  *AK:* Zelený pipeline na push.
- ✅ **M0-05 – Jedna inštancia.** Druhé spustenie aktivuje existujúce okno (Windows App SDK `AppInstance`).
  *Stav:* `AppInstance.FindOrRegisterForKey` + redirect bez blokovania STA. Smoke test: druhé spustenie na rovnakých
  dátach odovzdá aktiváciu (log „Activation redirected…“) a skončí, iný dátový priečinok = vlastná inštancia.
  Overené smoke testom na Windows (2026-11-16); že sa okno naozaj dostane do popredia, smoke test nevidí.
  *AK:* Dve spustenia = jedno okno.

## M1 – Directory engine 🟢

- ✅ **M1-01 – `NotePath` parser.** Parsovanie/generovanie ciest a názvov podľa SPEC §3.3 (tag, čas, sekundy, kolízny suffix, neštandardné názvy, diakritika, NFC).
  *Stav:* `NoteName`/`NotePath` + testy vrátane round-tripu a konfliktných kópií.
  *AK:* Unit testy pokrývajú všetky varianty gramatiky vrátane neplatných vstupov; round-trip parse→format je identita.
- ✅ **M1-02 – Konfigurácia koreňového adresára.** Detekcia OneDrive (premenné `OneDrive`, `OneDriveConsumer`, `OneDriveCommercial`), fallback, uloženie v lokálnych nastaveniach (STJ source-gen).
  *Stav:* `RootDirectoryResolver` + testy.
  *AK:* Na stroji s OneDrive je predvolený adresár v OneDrive; bez neho v Dokumentoch.
- ✅ **M1-03 – Asynchrónna enumerácia.** `IAsyncEnumerable<NoteFile>` cez celý strom; nespúšťa stiahnutie obsahu OneDrive placeholderov.
  *Stav:* 10 000 súborov < 2 s (test); enumerácia číta len metadáta (`FileSystemEnumerable`), placeholder atribúty testované.
  *AK:* Enumerácia 10 000 súborov < 2 s; test s placeholder atribútmi (mock) nečíta obsah.
- ✅ **M1-04 – CRUD a atomický zápis.** Create (s riešením kolízií), Read, Save (temp + replace), Rename (zmena tagu), Delete (do koša cez Shell API).
  *Stav:* Atomický zápis + test prerušeného zápisu; kôš: `WindowsRecycleBin` (SHFileOperation, CsWin32), v testoch `FolderRecycleBin`.
  *AK:* Simulovaný pád počas zápisu nezanechá poškodený ani prázdny súbor; zmazaný súbor je v koši.
- ✅ **M1-05 – File watcher a doménové udalosti.** `FileSystemWatcher` → `Channel` → debounce → `NoteEvent` (union typ). Pri pretečení bufferu plný rescan. Potlačenie ech vlastných zápisov.
  *Stav:* Test: externá úprava = presne 1 `NoteChanged`, vlastné uloženie/premenovanie/zmazanie = 0 externých udalostí.
  Windows občas doručí po debounce ešte jeden oneskorený `Changed` k tomu istému zápisu (zachytené na CI 2026-11-13) →
  externá zmena s obsahom, ktorý sme pre danú cestu už ohlásili, sa neohlási znova (po vlastnom uložení áno).
  *AK:* Úprava súboru v Notepade vyvolá presne jednu `NoteChanged`; vlastný save nevyvolá žiadnu.
- ✅ **M1-06 – Detekcia OneDrive konfliktných kópií.**
  *Stav:* `praca_1403-PC.md` → `ConflictOriginal`; v UI InfoBar + počítadlo konfliktov.
  *AK:* Súbor `praca_1403-PC.md` je rozpoznaný ako konflikt k `praca_1403.md`.
- ✅ **M1-07 – Tagy a farby.** Načítanie/zápis `.wolfmark/tags.json`, deterministické priradenie farby z palety, reakcia na externú zmenu súboru.
  *Stav:* FNV-1a hash → paleta 14 farieb; test „dva čisté stroje“.
  *AK:* Dva čisté stroje priradia novému tagu rovnakú farbu.

## M2 – Index: SQLite, FTS5, vektory 🟢

- ✅ **M2-01 – Schéma a single-writer.** Schéma zo SPEC §4.2, WAL, jedno zapisovacie spojenie za kanálom, migrácie cez `meta.schema_version`.
  *Stav:* Single writer + test 200 paralelných zápisov.
  *AK:* Paralelné požiadavky na zápis sa serializujú bez `database is locked`.
- ✅ **M2-02 – Inkrementálny indexer.** Odber `NoteEvent` + počiatočný sken; porovnanie `mtime` + hash; extrakcia titulku, náhľadu, tagu (len z názvu súboru – ADR 0010; pôvodne aj `#tag` v texte a front matter), počtu slov a úloh.
  *Stav:* mtime+size+hash; testy „druhý sken nič“, „1 zmena = 1 reindex“.
  *AK:* Druhé spustenie bez zmien nereindexuje nič; zmena jedného súboru reindexuje práve jeden.
- ✅ **M2-03 – FTS5 vyhľadávanie.** Tokenizer `unicode61 remove_diacritics 2`, zvýraznenie výsledkov (`highlight`/`snippet`).
  *Stav:* „poznamka“ nájde „poznámka“, snippet/highlight; FTS < 50 ms na 10 000 poznámkach (test). ADR 0003.
  *AK:* „poznamka“ nájde „poznámka“; dotaz < 50 ms na 10 000 poznámkach.
- 🟨 **M2-04 – sqlite-vec integrácia.** Načítanie extension pod Native AOT (x64 aj arm64 natívne binárky v publish výstupe).
  *Stav:* vec0 sa načíta a testy prechádzajú na linux-x64; `vec0.dll` je vo win-x64 výstupe. Balík nemá win-arm64 → na ARM64 vypnuté.
  *AK:* AOT publish spustí `SELECT vec_version()` úspešne.
- ↓ **M2-05 – Embedding provider** – odložené, presunuté do M9 – Rozšírenia (2026-11-13). Vyhľadávanie
  zatiaľ beží len nad FTS5; hybridná vrstva (M2-04, M2-06) je pripravená a zapne sa s providerom.
- ✅ **M2-06 – Hybridné vyhľadávanie.** FTS5 + vektorové výsledky zlúčené cez RRF; API `SearchAsync(query, filters, ct)`.
  *Stav:* RRF; test sémantického dotazu s testovacím providerom.
  *AK:* Sémantický dotaz („čo som riešil s deploymentom“) nájde relevantné poznámky bez presnej zhody slov.
- ✅ **M2-07 – Rebuild a kontrola integrity.** Príkaz rebuild s progresom; `integrity_check` pri štarte → automatický rebuild.
  *Stav:* `quick_check` + schema version, obnova poškodenej/zmazanej DB, `ResetAsync` (testy).
  *AK:* Zmazanie `index.db` počas behu → aplikácia ho postaví znovu bez pádu.

## M3 – Kalendár v databáze 🟢

- ✅ **M3-01 – Agregácia `calendar_days`.** Udržiavaná indexerom (počet, rozpad tagov).
  *Stav:* Prepočet dní v tej istej transakcii; test „do 1 s“.
  *AK:* Pridanie poznámky aktualizuje deň do 1 s.
- ✅ **M3-02 – Calendar service API.** `GetWeekAsync`, `GetMonthAsync`, `GetYearAsync`, ISO týždne, pondelok ako prvý deň.
  *Stav:* Testy týždeň 53 a 1. 1. v nedeľu.
  *AK:* Testy na hraniciach rokov (týždeň 53, 1. 1. v nedeľu).
- ✅ **M3-03 – Resync.** Plný a čiastočný (mesiac) resync z directory engine.
  *Stav:* `ScanMonthAsync`/`ScanDirectoryAsync` + test.
  *AK:* Ručne pridaný súbor do adresára (pri vypnutej aplikácii) sa po resyncu objaví v kalendári.
- ⬜ **M3-04 – Sviatky a meniny SK.** ⚪ Statická dátová vrstva.

## M4 – Markdown editor 🟢

- ✅ **M4-01 – Spike: voľba prístupu.** Porovnať `RichEditBox` + vlastné farbenie vs. vlastný control (Win2D/DirectWrite). Merať latenciu písania na 5 000 riadkoch, pamäť, AOT kompatibilitu. Výsledok zapísať do `docs/adr/0001-editor.md`.
  *Stav:* Merania v ADR 0001 (RichEdit: kláves → snímka p95 144 ms na 5 000 riadkoch) a ADR 0007 (Win2D: 2,5 ms p50, ~20 ms p95); aplikácia používa vlastný Win2D editor, RichEdit editor odstránený.
  *AK:* ADR s meraniami a rozhodnutím.
- ✅ **M4-02 – Inkrementálny markdown lexer.** Riadkový lexer so stavom (bloky kódu, front matter), výstup = rozsahy tokenov.
  *Stav:* Test: úprava riadku = 1 retokenizovaný riadok.
  *AK:* Úprava jedného riadku prepočíta len dotknuté riadky (test); benchmark < 1 ms na riadok.
- ✅ **M4-03 – Raw režim so zvýraznením.**
  *Stav:* Vlastný Win2D editor (ADR 0007); overené na Windows (kláves → snímka p50 2,5 ms na 5 000 riadkoch).
  *AK:* Písanie bez viditeľného oneskorenia; zvýraznenie dobehne asynchrónne.
- ✅ **M4-04 – Formátovaný (live preview) režim.** Skrývanie značiek mimo aktívneho riadku, klikateľné checkboxy, inline obrázky, tabuľky.
  *Stav:* Skrývanie značiek (na riadku s kurzorom ako čipy), checkbox klikom, obrázky ako blok, prepnutie `Ctrl+E` drží pohľad. Tabuľky (GFM, `MarkdownTable`): mimo kurzora mriežka (hlavička, zarovnanie stĺpcov, zalomenie buniek, čísla prvého a posledného riadku s bodkami), s kurzorom vnútri Markdown zdroj so stlmenými `|`; klik na bunku dá kurzor do jej zdroja; kopírovanie ako HTML tabuľka / text oddelený tabulátormi; vzdialené mriežky sa stavajú, keď je UI voľné. Overené na Windows aj Avalonia (2026-10-21, `tools/gen-table-note.py`).
  *AK:* Prepnutie `Ctrl+E` zachová kurzor a scroll; text sa nemení (round-trip bez strát).
- ✅ **M4-05 – Autosave a stav ukladania.** Debounce, uloženie pri strate fokusu/zatvorení, indikátor stavu.
  *Stav:* Debounce 800 ms, flush pri strate fokusu/deaktivácii/zatvorení, indikátor stavu. Test „zabitie procesu“
  (`AutosaveKillTests`): testovací exe spustí sám seba ako podproces, ten píše do `NoteEditorViewModel` (spoločný
  pre Windows aj Avalonia), po 1 s nečinnosti ho rodič zabije bez flushu – text je na disku. Overené, že pri
  dlhšom debounce (5 s) test padne; pod záťažou CPU 12/12 behov zelených.
  *AK:* Zabitie procesu po 1 s nečinnosti nestratí text.
- ✅ **M4-06 – Editovacie skratky.** Bold/italic/link, checkbox, odsadenie, pokračovanie zoznamu.
  *Stav:* Logika v `MarkdownEditing` + testy; v editore overené na Windows, kontextové menu s typom riadku a formátmi.
- ✅ **M4-07 – Vkladanie obrázkov** do `assets/` dňa.
  *Stav:* Schránka (bitmapa aj súbory), drag & drop (alt text = názov súboru s príponou), náhľad; riadok len s obrázkom je blok (kurzor pred/za, šípky ho preskočia, text vedľa ide na nový riadok), dvojklik otvorí originál, hover nápoveda; len relatívne cesty v koreni poznámok. Overené na Windows.
- 🟨 **M4-08 – Externé zmeny otvoreného súboru** (tichý reload / porovnanie pri konflikte).
  *Stav:* Tichý reload / InfoBar „Načítať z disku | Ponechať moje“.
  *Doplnené (2026-12-10, ADR 0020):* „Zobraziť rozdiel“ – riadkový rozdiel (`LineDiff`, spoločné vektory
  `testdata/line-diff.json` s telefónom) a štyri odpovede ako v telefóne: ponechať moju (len cez zobrazenú verziu),
  vziať novšiu, uložiť moju ako novú, upraviť ručne (značky `<<<<<<<`/`=======`/`>>>>>>>`, surový režim, do
  poznámky sa zapíše až bez značiek; odchod = nová poznámka). Testy `ExternalChangeTests`; Desktop overený snímkami
  pod Xvfb. **Otvorené:** dialóg vo Windows aplikácii (len typová kontrola) a skutočná zmena z telefónu cez OneDrive.
- ✅ **M4-09 – Hlavné okno v1.** Hlavička poznámky (výber tagu s farbou, čas, prepínač režimu, `+`), `Ctrl+N`, otvorenie poslednej poznámky pri štarte, vytvorenie súboru až po prvom znaku.
  *Stav:* Hotové. Štart do písania meraný (log + `tools/smoke-windows.ps1 -Checks startup`): **~545–565 ms**
  vo vyváženom režime napájania (2026-11-16; úsporný 1,2–1,6 s). Optimalizácie a merania v ADR 0011: editor bez
  rozloženia v konštruktore, fokus hneď po otvorení poznámky, vyhľadávanie pri prvom otvorení; réžia WinUI 3
  ~360 ms, preto pôvodných 300 ms nereálnych.
  *AK:* Od spustenia po písanie < 600 ms (AOT, vyvážený režim napájania; pôvodne 300 ms – ADR 0011).
- ✅ **M4-10 – Veľkosť písma a farebné emotikony.** `Ctrl` `+` / `Ctrl` `−` / `Ctrl+0`, `Ctrl`+koliesko (podľa znaku na rozložení), uloží sa do nastavení; farebné emotikony v Nastaveniach (Windows).
  *Stav:* Windows aj Avalonia (v0.3.2). Rýchly zoom kolieskom padal (natívny pád WinUI); obídené – zoom sa sčíta na jeden relayout, chyby kreslenia sa logujú („Editor drawing failed“). Skutočná príčina neznáma, čaká na záznam v logu.
- ✅ **M4-11 – Celé okno** (`F11`, na macOS `Ctrl+Cmd+F`, tlačidlo pred `+`): riadok s časmi a `×`, formátovanie a editor (dátum od M6-07 nie).
  *Stav:* Windows overené; Avalonia skompilované, na Macu neoverené.
- 🟨 **M4-12 – Prístupnosť editora** (UI Automation text pattern pre čítačky obrazovky; známe obmedzenie od v0.3.1). ADR 0023.
  *Stav (2026-12-17, vetva `m4-12-editor-accessibility`):* editor ponúka vzory Text a Value –
  text súboru v oboch režimoch, pohyb po znakoch, slovách a riadkoch (`TextUnits`, testy), výber, obdĺžniky len
  z riadkov na obrazovke, nadpisy/citáty/zoznamy ako štýly. Fokus a klávesnicu drží obal plátna (`EditorSurface`).
  Editory majú `AutomationId` (`AutomationIds`) a meno – aj na Desktope (tam len meno a id; čítanie je vec AvaloniaEditu).
  Smoke test: `editor` (text = súbor, pohyb, výber, obdĺžniky, `SetValue` → autosave – prvá kontrola, ktorá do
  editora „píše“), `editorperf` (latencia písania s klientom UIA a bez neho, nie predvolene).
  *Výkon:* bez klienta stojí kláves jedno porovnanie s `null`; s klientom fázy `AutomationEvent`/`AutomationQuery`
  v `--trace-editor`. Benchmark `TextUnitsBenchmarks`.
  *Windows 2026-12-17:* AOT build beží, `editor` 9/9, štart medián 443 ms, kláves → snímka p50 4,67 ms bez klienta
  a 5,11 ms s počúvajúcim klientom (udalosti 0,45 ms na kláves; bez klienta žiadna práca navyše) – ADR 0023.
  Štart: obal plátna nestojí nič merateľné (435 vs 432 ms bez neho, 15 striedavých štartov). Písanie, diakritika,
  AltGr, skratky, Tab v zozname a fokus prešli ručne.
  *Otvorené:* Narrator naživo (AK), IME s kompozíciou.
  *AK:* Narrator prečíta text poznámky, kurzor a výber; písanie bez klienta nie je pomalšie (kláves → snímka).
- 🟨 **M4-13 – Prepínač RAW/FORMÁT, na ktorom vidno, čo je zapnuté.** Dve tlačidlá sa líšili len odtieňom výplne
  (`#E5E2D9` vs `#EFEDE6`). Teraz jeden spojený prepínač na spoločnej koľajnici, zapnutý režim je plný blok
  (`TodayFill`/`TodayInk`, ADR 0004). WinUI: klik na už zapnutý segment ho vypol a ostali vypnuté oba
  (`ToggleButton` sa prepína sám) – stav sa po kliknutí vracia z režimu.
  *AK:* WinUI aj Avalonia, hlavné okno aj okno externého súboru, svetlá aj tmavá téma; šírka sa prepnutím nemení.
  *Stav:* Linux smoke 28/28, snímky z Avalonie (svetlá, tmavá) skontrolované. **Otvorené:** overiť na Windows.

## M5 – História záznamov 🟢

- ✅ **M5-01 – Virtualizovaný zoznam** pod editorom s posuvným oddeľovačom, farebný pruh tagu, dátum, čas, titulok, náhľad; stránkovanie z indexu.
  *Stav:* Overené na Windows (2026-10-21): 10 000 poznámok z `tools/gen-history.py`, scroll kolieskom, posuvníkom aj s filtrom tagu bez zaseknutia UI (`--trace-editor`: žiadny UiStall ≥ 20 ms počas scrollu; štyri len pri štarte).
  *AK:* Plynulý scroll cez 10 000 položiek.
- ✅ **M5-02 – Filtre** podľa tagu a dňa; živá aktualizácia pri nových/zmenených poznámkach.
- ✅ **M5-03 – Vyhľadávanie `Ctrl+K`** (command paleta nad `SearchAsync`), filtre `#tag`, `@YYYY-MM`.
- ✅ **M5-04 – Kontextové akcie:** zmena tagu, otvoriť v Prieskumníkovi, zmazať, kopírovať odkaz.
  *Stav:* Windows mal menu hotové; Desktop (macOS/Linux) ho pri poznámkach nemal vôbec – doplnené (aj „Otvoriť
  priečinok“ pri externých súboroch, potvrdenie zmazania). Logika spoločná v `MainViewModel` (`HistoryActionsTests`).
  Desktop skompilovaný, na macOS/Linux nevyskúšaný (2026-11-16).

## M6 – Kalendár v UI 🟢

- ✅ **M6-01 – Kompaktná týždenná lišta** pod title barom: dni s počtom záznamov a farebnými prúžkami tagov, navigácia týždňov, dnešok zvýraznený.
  *Stav:* Týždenný pás podľa ADR 0004 (hranaté bunky, šrafované minulé dni, rám dneška, štítok).
- ✅ **M6-02 – Plný kalendár (ročný pohľad)** podľa SPEC §5.2: mriežka mesiacov s číslami týždňov, bunky vyplnené farbami tagov, dnešok, legenda tagov s filtrovaním.
  *AK:* Plynulý scroll celým rokom; klik na deň otvorí deň.
  *Stav:* Nahradené rozhodnutím ADR 0004 (2026-11-16): namiesto ročného pohľadu týždenný pás a po rozbalení mesačná
  mriežka (čísla týždňov, farby tagov, počty, dnešok, štítky medzi týždňami, filter cez lištu tagov).
- ✅ **M6-03 – „Lupa“ na týždeň** a štítky pod týždňom.
  *Stav:* Štítky medzi týždňami sú; „lupu“ nahrádza týždenný pás (ADR 0004).
- ✅ **M6-04 – Mesačný pohľad** a prepínanie Rok/Mesiac.
  *Stav:* Mesačný pohľad je; prepínač Rok/Mesiac odpadol s ročným pohľadom (ADR 0004).
- 🟨 **M6-05 – Prístupnosť kalendára** (klávesnica, Narrator popisy buniek).
  *Stav:* Šípky/Enter/Esc, Narrator popisy buniek.
- 🟨 **M6-06 – Vizuálne doladenie** podľa referencie (papierové pozadie, karta, typografia dátumu, pilulky tagov), light/dark.
  *Farby kalendára (2026-10-21, ADR 0004):* v týždennom páse šrafy minulých dní `\` každé 4 px a farby tagov stlmené (svetlá 40 %, tmavá 25 %), mesačná mriežka plné farby bez šrafov, číslo minulého dňa so záznamom = plná farba prvého tagu o 60 % tmavšia / o 80 % svetlejšia. Zatiaľ OK, **ešte doladiť** (čitateľnosť čísla nad pásom iného tagu, malé čísla v mesačnej mriežke, tmavá téma); náhľady `temp_design/calendar-*.png`.
  *~~Známy problém~~ (vyriešené vo verzii 0.6.0) – preblikávanie pri zmene veľkosti okna:* farby/text sa pri resize striedajú („zasedne“ ↔ „silno čierne“), občas tak ostanú; položky histórie sa pri resize na chvíľu vykreslia dvojmo. Zistenia: bez system backdropu sa odkryté plochy pri resize kreslia čierne; Mica nastavená v konštruktore okna preblikávala, nastavená po aktivácii pomohla čiastočne; text pravdepodobne prepína ClearType ↔ grayscale podľa kompozície (Mica, ContentDialog, live resize) – v réžii WinUI/Windows App SDK (2.5.1), nie .NET. Experiment: Nastavenia → Diagnostika → „Vykresľovanie okna“ (Mica vs. bez backdropu + pozadie triedy okna v farbe papiera) – **nepomohla ani jedna varianta** (overené 2026-10-16). Neoverené hypotézy na ďalšie kolo: ClearType ↔ grayscale (porovnať zväčšené screenshoty textu), prekresľovanie `ItemsRepeater` histórie pri zmene šírky (pevná výška riadkov), opakované `OnThemeChanged`/`Palette.Apply` počas resize (zalogovať). Vrátiť sa po ďalšej verzii Windows App SDK; ak pretrvá, nahlásiť do microsoft-ui-xaml s minimálnou ukážkou. *2026-11-13:* **vyriešené** aktualizáciou na Windows App SDK 2.6.5 (overené na Windows); diagnostický prepínač „Vykresľovanie okna“ odstránený, Mica sa nastavuje po prvej aktivácii.

- 🟨 **M6-07 – Hlavička ako na Androide.** Dátum vľavo a v tom istom riadku vpravo ovládanie kalendára (‹ › DNES, rozbalenie) s titulkom týždňa/mesiaca pod ním (M12-09); ušetrí riadok hlavičky kalendára. V celom okne sa skryje celý riadok – dátum aj ovládanie.
  *AK:* WinUI aj Avalonia rovnako; tlačidlá sa neposúvajú s dĺžkou titulku; F11/Esc/× vráti hlavičku.
  *Stav:* Avalonia overená snímkami zo `smoke-linux.sh` (hlavné okno, mesiac, celé okno), WinUI len skompilované. **Otvorené:** pozrieť na Windows, prefotiť `docs/screenshots/*.png`.

- 🟨 **M6-08 – Mesiac ako samostatné zobrazenie, Dnes ako po štarte.** Rozbalený kalendár skryje poznámku (riadok
  s tagom a formátovaním, editor, delič) a pod mesiacom je história cez zvyšok okna – ako na Androide. Deň v mesiaci
  sa len vyberie a zúži históriu; poznámka vybraná z histórie (aj z hľadania, odkazu, `Ctrl+N`) prepne do týždňa na jej
  týždeň a deň. **Dnes** zruší všetky filtre (tag, deň, otvorené úlohy), vyberie dnešok a nemení týždeň/mesiac.
  Aplikácia štartuje vždy v týždni (`CalendarExpanded` sa už nepoužíva). Android rovnako (`UiState.opened`,
  `UiState.atToday`). Navyše: ikona kalendára namiesto šípok pri prepínači mesiaca, TODAY bez medzery, v celom okne
  rovnaké okraje vľavo aj vpravo a editor zarovnaný s lištou, čiara nad históriou bez odskoku (Windows).
  *AK:* WinUI aj Avalonia rovnako; celé okno (F11) má prednosť pred mesiacom a po návrate sa mesiac obnoví.
  *Stav:* `CalendarModeTests` (8), `StateTransitionsTest` (5, Android), testy 717, Linux smoke 28/28, snímka mesiaca
  z Avalonie skontrolovaná. Windows smoke 30/30 a snímky z Windows (2026-11-19); autor potvrdil výber poznámky z histórie v mesačnom režime.
  **Otvorené:** Dnes so zapnutými filtrami a F11 z mesačného režimu neoverené ručne.
- 🟨 **M6-09 – Preblikávanie: prvky občas na polovičnom krytí (Windows).** Čísla v týždennom páse (aj v mesiaci) sú
  raz výrazné, raz „zasednuté“ – ten istý príznak ako pri M6-06, teraz aj bez zmeny veľkosti okna.
  *Zistenia (2026-11-19, pixely snímok `temp_design/correct_today.png`, `shaded_today.png`):* zasednuté prvky majú
  **presne 50 % krytie**, nie inú farbu (dnešná 19: `#867770` = `#1F1F1E` na 50 % nad `#EDCFC1`). Po jednotlivých
  prvkoch a nielen v kalendári: číslo dňa, výplň bunky, celé tlačidlá (Today, abc, RAW/FORMÁT, + NOVÁ), veľký dátum.
  Nie je to ClearType ↔ grayscale. Aplikácia krytie 0.5 nikde nenastavuje a nemá žiadne prechody ani animácie –
  **príčina neznáma**.
  *Príčina (2026-11-19):* opakované prechodové štetce s priehľadnými zarážkami (`LinearGradientBrush`, `Absolute`,
  `Repeat`) – šrafy minulých dní v týždennom páse a bodkované čiary. Kým sú na obrazovke, WinUI (Windows App SDK
  2.6.5) kreslí iné texty, okraje a výplne okna na polovičnom krytí, po každom prekreslení iné. Výpis vykresľovania
  mal pritom všetky hodnoty správne (krytie 1, farby plne kryté) – chyba je pod XAML. Overené vypínaním: bez oboch
  štetcov žiadne preblikávanie, len bez šráf veľmi občas, len bez bodkovaných čiar stále. Krytie 0.5 v histórii
  (odškrtnutá úloha, chýbajúci súbor) s tým nesúvisí (pokus s 0.4/0.6: stále presne 50 %).
  *Oprava:* šrafy sú čiary (`Path` v `CalendarDayCell`), bodkovaná čiara prerušovaný ťah (`Ui.DottedLine`); opakované
  prechodové štetce sa vo WinUI aplikácii nepoužívajú (ADR 0004). Avalonia sa nemenila.
  *Opravené popri tom:* jedno načítanie týždňa prekreslilo pás asi 40-krát (každá vlastnosť každého dňa) – teraz
  raz (`WeekStripViewModel.DaysChanged`); bunka sa neprekresľuje, ak sa nezmenila (WinUI); svetlejšia výplň pod
  ukazovateľom ostávala po skrytí bunky; rozbalenie mesiaca ho kreslilo dvakrát, najprv zo starých dát.
  *Stav:* `WeekStripTests` (3), testy 720, Linux smoke 28/28. Autor potvrdil na Windows, že preblikávanie zmizlo
  (2026-11-19). **Otvorené:** nahlásiť do microsoft-ui-xaml s minimálnou ukážkou.

## M7 – Synchronizácia z Claude Code 🟢

- ✅ **M7-01 – Tolerantný JSONL parser** (`history.jsonl`, transkripty v `projects/`), STJ source-gen, neznáme polia ignorovať.
  *Stav:* Testy na viacerých formátoch, poškodený riadok sa preskočí.
  *AK:* Testy na vzorových súboroch z viacerých verzií Claude Code; poškodený riadok sa preskočí.
- ✅ **M7-02 – Filtrovanie promptov človeka** (bez `tool_result`, systémových a kompakčných správ).
- ✅ **M7-03 – Zápis poznámok** `ClaudeCode_HHmm.md` po sedeniach, rozdelenie cez polnoc, hlavička (projekt, branch, session).
  *Stav:* Test rozdelenia cez polnoc.
- ✅ **M7-04 – Idempotentný inkrementálny sync** so stavom v DB.
  *Stav:* Test: žiadne duplicity aj po zmazaní indexu (hľadá podľa `session:` vo front matter).
  *AK:* Opakovaný sync nevytvorí duplicity; nový prompt sa doplní do existujúcej poznámky.
- ✅ **M7-05 – Spúšťanie:** pri štarte, periodicky, voliteľne watcher.
  *Stav:* `ClaudeCodeSyncScheduler`: štart, interval, voliteľný watcher; `SyncSchedulerTests` s falošným časom
  (2026-11-13). Pri tom opravené: „Synchronizovať teraz“ pri zapnutom watcheri čakalo 5 s; zápisy počas 5 s okna
  spustili hneď ďalší, zbytočný sync.
- ✅ **M7-06 – Filter citlivých údajov** a vylúčenie projektov.
- ✅ **M7-07 – Upozornenie na `cleanupPeriodDays`.**
  *Stav:* Kontrola + zápis do `settings.json` (test); InfoBar v UI.
- ⬜ **M7-08 – ⚪ Hook `UserPromptSubmit`** + malý CLI `wolfmark-cli capture` pre real-time zápis. Pozri aj M13-06.

## M8 – Pohodlie a integrácia s Windows 🟡

- ✅ **M8-01 – Globálna skratka rýchleho zápisu** (malé okno, Enter uloží a skryje). ADR 0012.
  *Stav:* Hotové, ručne overené na Windows a smoke `quicknote` 4/4 na Windows (2026-11-16): samostatné okno „Rýchla poznámka“ (nová poznámka dnešného
  dňa bez tagu, výber tagu, ukladá priebežne, Esc / Ctrl+Enter skryje, „Pokračovať v hlavnom okne“ = celé okno),
  hlavné okno sa nemení. Windows: `RegisterHotKey`, Nastavenia → Všeobecné → Rýchla poznámka (predvolene vypnutá,
  `Win+Shift+N`, nahratie stlačením, obsadená skratka = oznámenie). macOS/Linux: `--quick-note` pre systémovú
  skratku (príkaz na skopírovanie v Nastaveniach); funguje aj na Windows. Testy `KeyChordTests`, smoke `quicknote`
  (Linux 4/4 nad buildom vo WSL, 2026-11-16).
  *AK:* skratka otvorí okno nad inou aplikáciou aj so skrytým hlavným oknom; napísaný text je po Esc v novej
  poznámke (súbor), prázdna poznámka nevznikne; opakovaná skratka s rozpísaným textom ho nezahodí; obsadená
  skratka sa ohlási; vypnutá skratka sa neregistruje.
- ✅ **M8-02 – Tray ikona**, minimalizácia do tray, štart s Windows.
  *Stav:* Hotové, ručne overené na Windows (2026-11-16): Nastavenia → Windows (štart = HKCU `Run` s `--autostart`;
  pri zapnutom tray štartuje skryto), zatvorenie okna skryje do oblasti oznámení (`Infrastructure/TrayIcon.cs`,
  Shell_NotifyIcon + subclass okna), menu Zobraziť / Nastavenia… / Ukončiť.
- ✅ **M8-03 – Jump list** a protokol `wolfmark://`. ADR 0013.
  *Stav:* Hotové, ručne overené na Windows (protokol aj v demo režime, jump list mimo dema; 2026-11-16): odkazy `wolfmark://today|day/…|note/…|new|search?q=…`
  (len navigujú; cesta musí ostať v strome poznámok), jump list Nová poznámka / Dnes / Hľadať (`ICustomDestinationList`
  cez CsWin32; nie v deme a prenosnom režime), protokol prepínačom v Nastaveniach → Markdown súbory, „Kopírovať odkaz
  wolfmark://“ v histórii. Linux: akcie desktop entry + `x-scheme-handler/wolfmark`; macOS: `CFBundleURLTypes`
  + ponuka v Docku. Testy `AppLinkTests`, smoke `links` (Linux 6/6 vo WSL, 2026-11-16).
  *AK:* jump list ukazuje tri úlohy a každá funguje so spustenou aj nespustenou aplikáciou; po zapnutí protokolu
  otvorí `wolfmark://…` z prehliadača/Win+R správny deň, poznámku či vyhľadávanie; neplatný odkaz sa ohlási; vypnutie
  protokol odstráni.
- ✅ **M8-04 – Nastavenia** (SPEC §4.6) vrátane zmeny koreňového adresára s presunom.
  *Stav:* Hotové, šírka textu ručne overená na Windows (2026-11-16): priečinok (presun/prepnutie), téma, backdrop, jazyk, editor
  (písmo, veľkosť, čísla riadkov, farebné emotikony, **šírka textu**), Claude Code, rebuild indexu; v titulku verzia,
  Diagnostika s kopírovaním. Šírka textu (2026-11-16): Nastavenia → Editor → „Šírka textu“ = Celé okno (predvolené)
  / ~60 / ~80 / ~100 / ~120 znakov (`EditorMaxLineLength`, popisok „pre široké monitory“); počet znakov podľa priemernej šírky znaku zvoleného písma
  a veľkosti, širšie okno stĺpec textu (aj s číslami riadkov) vycentruje, posuvník ostáva pri okraji. V oboch
  aplikáciách (`MarkdownEditor.MaxLineLength`, Avalonia `MarkdownTextEditor.MaxLineLength`). Voľba embedding modelu
  presunutá do M2-05. Skratka rýchleho zápisu: M8-01.
  *AK:* pri ~80 znakoch má riadok bežného textu v širokom okne ~80 znakov a je vycentrovaný; Ctrl +/− šírku stĺpca
  prepočíta; užšie okno zalamuje na šírku okna; „Celé okno“ = správanie ako predtým; klik a výber v posunutom texte
  trafí správny znak; obrázky a tabuľky sa zmestia do stĺpca.
- ✅ **M8-05 – Premenovanie a zlúčenie tagov** (hromadné premenovanie súborov s rollbackom pri chybe).
  Nastavenia → Tagy: zoznam tagov (aj bez poznámok, z `tags.json`), pridanie nového; pri každom tagu vyskakovacie okno
  s farbou, titulkami v kalendári, „Zobraziť poznámky“, premenovaním (na existujúci tag = zlúčenie) a odstránením
  (poznámky stratia tag). Výber tagu v hlavičke ponúka farbu a titulky len pri vytváraní nového tagu.
  Mení sa len názov súboru (`praca_1403.md` → `robota_1403.md`), tag je len tam (ADR 0010). Poznámky sa hľadajú v súboroch,
  nie v indexe (`TagRenamer`); pri chybe sa už premenované vrátia späť. Premenovanie prenesie farbu a štítky v `tags.json`,
  pri zlúčení ostane farba cieľa. `#ClaudeCode` sa premenovať nedá (patrí synchronizácii).
  *AK:* po premenovaní majú všetky poznámky nový tag v názve, kalendár a lišta ukazujú nový tag s pôvodnou farbou; otvorená
  poznámka sa ďalej ukladá do premenovaného súboru; zlúčenie v rovnakej minúte nestratí ani jednu poznámku; chyba
  pri premenovaní vráti súbory späť. *Stav:* Hotové, otestované (`TagRenamerTests`) a overené na Windows (2026-11-13).
- ✅ **M8-06 – Lokalizácia** sk/en.
  *Stav:* `.resw` sk/en generované z jednej tabuľky (`tools/gen-strings.py`). Kontrola 2026-11-16: chýbal len
  „Bez tagu“ v legende; natvrdo písané texty v UI žiadne. Nastavenie „Dátumy a čas v jazyku aplikácie“ (inak podľa
  regiónu systému) v oboch aplikáciách – predtým Windows vždy región, Avalonia vždy jazyk (`UiCulture`); a
  „24-hodinový čas“ (predvolene zapnutý, prebije 12-hodinový formát jazyka aj regiónu).
- 🟨 **M8-07 – Indikátor OneDrive stavu** a UI pre konflikty.
  *Stav:* Čiastočne: konflikty v UI, ikona pre placeholdery; stav synchronizácie OneDrive nie.
  Nastavenia → OneDrive (vlastná stránka, len keď priečinok poznámok leží v OneDrive – `RootDirectoryResolver.FindOneDrive`:
  premenné prostredia na Windows, `~/Library/CloudStorage/OneDrive-…` na macOS): ktorý OneDrive (osobný / pracovný),
  počet poznámok a koľko je len online, konfliktné kópie, „Vždy ponechať na tomto zariadení“ (len Windows, len
  informácia), čas poslednej kontroly celého priečinka a posledných dní (M11-16); tlačidlo „Skontrolovať priečinok“
  = plný sken bez zmazania indexu (`AppHost.CheckFolderAsync`). Sken opraví aj príznak „len online“ pri súbore,
  ktorý OneDrive stiahol alebo uvoľnil bez zmeny času a veľkosti. Testy: `SettingsTests`, `IndexerTests`,
  `OneDriveInfoTests`. Na Windows overené autorom (2026-11-22, osobný OneDrive). **Otvorené:** macOS (detekcia len podľa cesty, neoverené).
  Stav otvorenej poznámky (len Windows, len v OneDrive): vedľa „Uložené“ sa ukáže „· čaká na OneDrive“ alebo
  „· v OneDrive“. `WindowsCloudSyncProbe` číta príznak „in sync“ jedného súboru cez handle (`CreateFile` len
  na atribúty + `CfGetPlaceholderInfo`, CsWin32). Prvá verzia čítala reparse tag z `FindFirstFile` a na Windows
  ukazovala „čaká“ natrvalo (2026-11-20) – Windows značku pred procesom zrejme maskuje. `CloudSyncTracker`
  sa pýta po otvorení, po uložení a pri návrate do okna, a kým je stav „čaká“, ešte po 2, 5, 15 a 30 s. Testy:
  `CloudSyncTests` (falošná sonda, falošný čas). Stav celého priečinka („synchronizuje sa N súborov“) vedome nie.
  Na Windows overené autorom v AOT builde (2026-11-22).
- 🟨 **M8-08 – WolfMark ako predvolený editor `.md`** (Windows, macOS, Linux), ADR 0008.
  *Stav:* Implementované, čaká na overenie: súbor ako argument (aj presmerovaný bežiacej inštancii – jedna
  na dátový priečinok), súbor zo stromu prepne poznámku, mimo stromu vlastné okno (Uložiť, otázka pri
  zatvorení, zmena na disku, kópia do dnešných poznámok, stavový riadok), externé súbory v histórii,
  registrácia v Nastaveniach (Windows HKCU + Predvolené aplikácie, macOS Launch Services, Linux xdg-mime).
  Smoke test (`-Checks files`): súbor mimo poznámok = vlastné okno, druhé spustenie ho odovzdá bežiacej inštancii,
  ten istý súbor znova = to isté okno, poznámka zo stromu = hlavný editor – na Windows 5/5 (2026-11-16).
  Registrácia na Windows (HKCU + Predvolené aplikácie) ručne overená 2026-11-16. Linux: `tools/smoke-linux.sh`
  (Xvfb, rovnaké kontroly) 10/10 nad buildom vo WSL (2026-11-16), v CI nad AOT binárkou. **Zostáva:** macOS
  a registrácia na Linuxe (xdg-mime) – ručne.
  *Zmena (2026-12-14, ADR 0021):* kópia do dnešných poznámok si necháva meno súboru, očistené
  (`ExternalName`, `DirectoryEngine.CreateCopyAsync`; `Report.md`, potom `Report-2.md`); meno, ktoré nič
  použiteľné nedá alebo vyzerá ako meno poznámky, sa nahradí časom ako doteraz. Testy pravidla (spoločné
  vektory) a enginu. Na Windows overené autorom (2026-12-14).
- ✅ **M8-09 – Prenosný režim** (ADR 0009): značka `WolfMark.portable.json` vedľa exe, dáta v `WolfMarkData`
  (`local/`, `notes/` – relatívne cesty), zapnutie (Kopírovať/Presunúť) a vypnutie (kopírovať späť) v Nastaveniach
  s upozornením, integrácia so systémom v prenosnom režime vypnutá.
  *Akceptácia:* po zapnutí a reštarte sú poznámky, vyhľadávanie a nastavenia z prenosného priečinka; po presune
  priečinka (iné písmeno disku) aplikácia funguje; zmazaná poznámka ide do `.wolfmark/trash`; poškodená značka
  zastaví štart s hlásením; vypnutie vráti dáta do profilu; z Program Files je voľba nedostupná s dôvodom.
  *Stav:* Hotové, overené na Windows (vydané vo verzii 0.5.0).

## M9 – Rozšírenia 🟡/⚪

- 🟨 **M9-01 – 🟡 Úlohy:** pohľad „Nedokončené“ naprieč dňami, počty v kalendári.
  „Nedokončené“ v histórii ukáže namiesto poznámok to, čo treba spraviť: poznámky s otvorenými úlohami podľa dňa
  vzniku (odškrtnutie nemení poradie) a pod každou jej úlohy. Štvorček úlohu odškrtne – v otvorenej poznámke ako
  úpravu editora (jeden krok späť), inak priamo v súbore a len ak sa od načítania nezmenil; text úlohy otvorí
  poznámku s kurzorom na jej riadku. Filter tagu a dňa platí aj tu, pri „Nedokončené“ je počet všetkých otvorených
  úloh. Úlohy v poznámkach z Claude Code sa len zobrazujú (import je len na čítanie). Bunka dňa v týždennom pásiku aj
  v mesiaci má v rohu počet otvorených úloh, čítačka obrazovky ho povie. Index: tabuľka `note_tasks` (schéma 4 –
  prvý štart index prestaví). Logika: `NoteContentInfo.Tasks`, `TaskLines`, `HistoryService.GetOpenTasksAsync`,
  `HistoryTaskViewModel`, `MainViewModel.CompleteTaskAsync`.
  *Stav:* testy `TaskLinesTests`, `OpenTasksTests`, `IndexerTests`; Desktop overený na snímke (`open-tasks.png`
  pribudla do `--screenshots` a smoke testov); Windows treba vyskúšať na Windows. Otvorené: úlohy s termínom,
  zoradenie podľa priority, odškrtnutie späť zo zoznamu (ide cez Ctrl+Z v editore).
- 🟨 **M9-02 – 🟡 Stránka dňa** (všetky poznámky dňa ako jedna stránka; ADR 0022). Tlačidlo v hlavičke alebo
  `Ctrl+Shift+D`: vybraný deň na čítanie cez celé okno pod dátumom, ako časová os. Vlastné poznámky v plnom znení
  na čase vzniku; zvlášť miesto poslednej zmeny (titulok, aspoň 10 min po vzniku; aj poznámky iných dní zmenené
  v ten deň) – bez spojovacej čiary. Sedenie Claude Code sa rozpadne na ťahy: prompt a koniec ťahu (trvanie,
  stopa, odpoveď zložená ako citát) sú dve udalosti, každá na svojom čase; medzi nimi beží dráha sedenia, súbežné
  sedenia majú každé svoju (najviac 4), otvorený ťah končí prerušovane. Ťah prerušený používateľom je len jeho
  prompt so značkou preškrtnutého krúžku – bez dráhy a bez vlastného konca, stopa pod promptom. Tri pevné stĺpce (čas, dráhy, obsah),
  udalosti delí vodorovná čiara. ‹ › skáču na predchádzajúci / nasledujúci deň s poznámkami (s tagom: toho tagu),
  na kraji je šípka neaktívna; DNES ide na dnešok. Klik na hlavičku udalosti alebo dvojklik do textu otvorí
  poznámku na tom riadku; `Esc` alebo tlačidlo zavrie a okno ukáže deň, kde stránka skončila. Len na čítanie.
  Dlhá poznámka alebo prompt (od 8 riadkov) je zložená na 5 riadkov; prepínač je v stĺpci času pod časom udalosti
  („▸ +N“ / „▾“), v texte ostáva len „⋯“. Na konci každej hlavičky je „Otvoriť ↗“ – pri Claude Code skok na daný
  prompt v sedení.
  **Prehľad dňa:** nad stránkou pevný vodorovný pás 0–24 h stálej výšky – poznámky (vznik → posledná zmena) a ťahy
  Claude Code (prompt → koniec) ako úseky vo farbe tagu, značka „teraz“. Pásmo má len to, čo deň obsahuje (deň bez sedení nedrží pre ne miesto);
  čas mimo pracovných hodín a nepracovné dni sú podfarbené (Nastavenia → Pracovný čas: od–do, dni v týždni;
  `LocalSettings.WorkHours`, `WorkHours.OffSpans`). Pásma poznámok a
  Claude Code si výšku delia medzi súbežné veci (aj 10 sedení naraz). Klik posunie stránku na udalosť; rámik na
  páse ukazuje, ktorá časť dňa je práve v okne (`DayStrip`, `DayStripLayout`, `DayStripView`).
  Logika: `SessionNoteTurns`, `DayPage` (Core), `HistoryService.GetDayAsync` / `GetChangedOnDayAsync` /
  `GetAdjacentDayAsync`, `DayPageViewModel`, `MainViewModel.ToggleDayPageAsync`; kreslenie osi v editoroch
  (`MarkdownEditor.Timeline.cs`, `TimelineMargin`).
  *AK:* deň s dvoma súbežnými sedeniami a poznámkou medzi nimi je zoradený podľa času a dráhy sedia; šípky
  preskakujú prázdne dni; stránka nič nezapíše; funguje po zmazaní `index.db` (po preindexovaní).
  *Stav (2026-12-15):* testy `SharedSessionTurnVectorsTests`, `DayPageTests` (Core aj Presentation),
  `DayQueriesTests`, `SessionTurnsRoundTripTests`, `DayStripTests`, `DayStripLayoutTests`, `WorkHoursTests`,
  `SettingsEditTests` – 924 testov prešlo; build celého riešenia bez varovaní; Desktop
  overený na snímke (`day-page.png` pribudla do `--screenshots` a oboch smoke skriptov), `smoke-linux.sh` 28/28.
  Os, zbalenie, dvojklik, „Otvoriť“ a oprava pádu s IME: autor prešiel na Windows (2026-12-15).
  **Pás 0–24 h a oddiel Pracovný čas v Nastaveniach treba na Windows vyskúšať** – sú len typovo skontrolované.
  Android: M12-30.
  Otvorené: hľadanie na stránke (Ctrl+F), odškrtnutie úlohy priamo na stránke, deň len so zmenami (bez vzniknutých
  poznámok) šípky preskočia.
- 🟨 **M2-05 – 🟡 Embedding provider** (presunuté z M2 – odložené 2026-11-13, ID ostáva kvôli odkazom v kóde a ADR 0003).
  Rozhranie `IEmbeddingProvider`; implementácia ONNX Runtime + multilingválny model; stiahnutie modelu pri prvom použití s overením hashu; chunking; dávkové počítanie v pozadí s nízkou prioritou.
  *Stav:* Čiastočne: `IEmbeddingProvider`, chunking, `EmbeddingIndexer` (nízka priorita, zmena modelu = prepočet). **ONNX provider + model chýba.**
  Patrí sem aj **voľba embedding modelu v Nastaveniach → Index** (SPEC §4.6, presunuté z M8-04) – má zmysel až s prvým modelom.
  *AK:* Indexovanie embeddingov nezvýši latenciu UI (merať); AOT build bez trim warningov. Ak ONNX pod AOT zlyhá, zdokumentovať a navrhnúť alternatívu.
  *Postup:* najprv spike – AOT publish s `Microsoft.ML.OnnxRuntime` (win-x64/arm64, linux-x64, osx-arm64), tokenizér bez reflexie, model (napr. `multilingual-e5-small`) → ADR.
- ⬜ **M9-03 – 🟡 Podobné poznámky** pod editorom (vektory) – „k tejto téme si písal 3. 9.“ (SPEC §8).
  *Závisí od:* **M2-05** – bez ONNX providera a modelu nie sú vektory, z ktorých by sa dalo vyberať; najprv teda
  spike ONNX pod Native AOT. **M2-04** – `sqlite-vec` nemá win-arm64, na ARM64 panel nebude. Len počítač
  (telefón vektory nemá). Samotná položka je malá: panel a dotaz na najbližšie vektory; M2-05 zároveň zapne
  sémantické hľadanie v Ctrl+K (M2-06).
- 🟨 **M9-04 – 🟡 Wiki odkazy a spätné odkazy.** `[[2026/11/16/praca_1403]]` (píše „Kopírovať odkaz“),
  `[[praca_1403]]` (najnovšia poznámka toho mena) a `[[2026-11-16]]` (deň); `[[cieľ|popis]]`. Ctrl+klik alebo
  „Otvoriť odkazovanú poznámku“ v ponuke editora; odkaz, ktorý nikam nevedie, sa ohlási. Index má tabuľku
  `note_links` (schéma 3 – index sa pri prvom štarte prestavia) a pod časom poznámky je tlačidlo „Odkazuje sem: n“
  s ponukou odkazujúcich poznámok. Logika: `WikiLinks`, `MainViewModel.OpenWikiLinkAsync`, `HistoryService.GetBacklinksAsync`.
  *Stav:* testy `WikiLinksTests`, `IndexerTests`, `HistoryActionsTests`; Desktop overený na snímke; Windows smoke 30/30 (2026-11-17).
- 🟨 **M9-12 – 🟡 Hľadanie a nahradenie v poznámke** (Ctrl+F, Ctrl+H; Enter/F3 ďalší, Shift späť, Esc zavrie).
  Lišta v rohu editora, aktuálny výskyt je výber v editore, počítadlo „3 z 12“, rozlišovanie veľkosti písmen,
  nahradenie jedného alebo všetkých ako jeden krok späť. Logika: `TextSearch`, `FindViewModel`. Len hlavný editor
  (nie okná externých súborov a rýchlej poznámky); bez zvýraznenia všetkých výskytov naraz.
  Lišta sa zavrie, keď sa v editore otvorí iná poznámka. Na Windows vzniká až pri prvom Ctrl+F (nezdržuje štart).
  *Stav:* testy `TextSearchTests`, `FindViewModelTests`; Desktop overený na snímke; Windows smoke 30/30 a vyskúšané
  autorom (2026-11-17).
- 🟨 **M9-13 – 🟡 Jeden kôš a obnova z neho** (ADR 0016): `.wolfmark/trash` na všetkých platformách, Nastavenia →
  Kôš (zoznam, Obnoviť, Odstrániť, Vyprázdniť, uchovávanie – predvolene „Nikdy“).
  *AK:* zmazaná poznámka je v zozname s titulkom a časom; Obnoviť ju vráti na pôvodné miesto a otvorí; obsadené meno
  nič neprepíše; odstránenie ide na Windows do Koša Windows; kôš prežije zmazanie `index.db`.
  *Stav:* testy `NoteTrashTests`, `TrashModelTests`; Desktop overený na snímke; Windows smoke 30/30 (2026-11-17).
- ✅ **M9-05 – 🟡 Šablóny** pre tagy. ADR 0024.
  *Stav (2026-12-17, vetva `m9-05-templates`):* tag má ľubovoľne veľa šablón (`.wolfmark/templates/<tag>/<názov>.md`).
  Nová poznámka a zmena tagu: jediná šablóna ide do prázdnej poznámky hneď, z viacerých (a v rozpísanej poznámke)
  sa vyberá v pruhu; vybraná ide na kurzor. Poznámka, v ktorej je len šablóna, nevznikne na disku. Premenné:
  dátum a jeho časti, posun `{{date+7}}`, formát `{{date:dd.MM.yyyy}}`, dni týždňa, odkaz na deň, `{{tag}}`,
  `{{cursor}}`, `{{previous}}`, `{{open.tasks}}`, `{{number}}` (číslo z miesta, kde ho píše šablóna, +1).
  Nastavenia → Tagy → Šablóny: zoznam, nová, zmazanie do koša; editor šablóny vo vlastnom okne s čipmi premenných.
  Windows, Desktop aj Android (telefón len číta). Logika dvakrát (C#, Kotlin) nad `testdata/note-templates.json`.
  Linux: testy, build, smoke so snímkami `templates.png` a `template-editor.png`.
  Windows 2026-12-18: AOT publish, smoke 39/39 vrátane oboch snímok.
  Autor vyskúšal na Windows (2026-12-18): funguje podľa dohody; stav „Šablóna – uloží sa prvým znakom“ s tromi
  bodkami a nápovedou.
  Autor vyskúšal aj v telefóne (2026-12-18, APK 0.13.1 z vetvy): funguje.
  *Známe:* Esc pruh s ponukou nezatvára (zavrie ho výber, krížik, „Bez šablóny“, písanie); v telefóne ho písanie nezavrie.
  *AK:* tag s jednou šablónou – Ctrl+N dá vyplnenú poznámku s kurzorom na `{{cursor}}`; s dvoma – výber; bez písania
  po poznámke neostane súbor.
- ✅ **M9-06 – 🟡 Export do PDF: stránka dňa a jedna poznámka.** ADR 0025.
  Rozsah určil autor (2026-12-18): PDF sa robí zo **stránky dňa** (M9-02, aj s ťahmi Claude Code) a z **jednej
  poznámky**; *týždeň a tag do `.md` sa nerobia* (súbory `.md` sú na disku tak či tak).
  Stránka dňa: tlačidlo v hlavičke vedľa zatvorenia alebo `Ctrl+Shift+E` → systémový dialóg uloženia
  (`2026-12-16.pdf`). PDF vyzerá ako stránka: dátum a súhrn, pás 0–24 h, časová os s dráhami súbežných sedení;
  **čo je na obrazovke zložené, je zložené aj v PDF** („… +N“), čo je rozbalené, je celé. Poznámka: „Exportovať do
  PDF…“ v ponuke histórie (`2026-12-16_praca_1403.pdf`) – deň, tag a čas, celý text. Vlastný zapisovač PDF bez
  závislostí (`WolfMark.Core/Pdf`: `TrueTypeFont`, `PdfDocument`, `PdfImage`, `PdfMarkdown`), pribalené písma Barlow
  a JetBrains Mono vložené do PDF, text sa dá hľadať a kopírovať, odkazy na web sú klikateľné, obrázky JPEG/PNG.
  Logika: `DayPagePdf`, `NotePdf`, `PdfExport`, `MainViewModel.ExportDayPageAsync` / `ExportNoteAsync`.
  *AK:* deň s dvoma súbežnými sedeniami a poznámkou medzi nimi má v PDF to isté poradie a dráhy ako na obrazovke;
  zložená poznámka je zložená, rozbalená celá; export v priečinku poznámok nič nezmení; zlyhaný zápis sa ohlási.
  *Stav (2026-12-18, vetva `m9-06-export-pdf`):* testy `TrueTypeFontTests`, `PdfDocumentTests`, `PdfImageTests`,
  `PdfMarkdownTests`, `PdfExportTests` – 1038 testov prešlo; build celého riešenia bez varovaní; `smoke-linux.sh`
  28/28 (krok snímok ukladá a kontroluje aj `day-page.pdf` a `note.pdf`); vykreslené PDF skontrolované na Linuxe.
  Windows 2026-12-19: AOT publish cez `tools/run-test-build.ps1 -Demo` prešiel a autor export vyskúšal – funguje.
  `smoke-windows.ps1` 39/39 vrátane kontroly `day-page.pdf` a `note.pdf` (štart 438 ms).
  *Známe:* emoji a znaky mimo písem sú prázdne štvorčeky; GIF/WebP sa nekreslia (ostane text odkazu); písma sa
  vkladajú celé (PDF má aspoň 0,3 MB); telefón PDF nerobí.
- ⬜ **M9-07 – ⚪ Lokálny MCP server** na čítanie/vyhľadávanie v zápisníku pre Claude.
- ⬜ **M9-08 – ⚪ Read-only vrstva Outlook/Google kalendára.**
- ⬜ **M9-09 – ⚪ LLM zhrnutie dňa/týždňa.**
- ⬜ **M9-10 – ⚪ Šifrované súkromné poznámky.**
- ⬜ **M9-11 – ⚪ Štatistiky a heatmapa.**

## M10 – Distribúcia 🟡

- ⬜ **M10-01 – MSIX balík** a podpis; overiť prístup k OneDrive a `~/.claude`.
- ⬜ **M10-02 – winget manifest.**
- ⬜ **M10-03 – Automatické aktualizácie** (MSIX App Installer alebo vlastný mechanizmus).
- ✅ **M10-04 – README a screenshoty.** Anglické README; `--demo <dir>` (izolované demo dáta: poznámky, Claude Code
  transkripty, nastavenia aj index v jednom priečinku, `DemoDataSeeder`) a `--screenshots <dir>` (RenderTargetBitmap → PNG
  do `docs/screenshots`, potom koniec). *Stav:* README so screenshotmi v `docs/screenshots` (2026-11-05). Smoke test ich generuje znova pri každom CI behu
  (artefakt `smoke-win-x64`), na Windows overené 2026-11-16 (8 obrázkov) – aktualizácia = skopírovať ich do `docs/screenshots`.

## M11 – Stabilita a parita 🟢

Z review 2026-11-17 (čítanie kódu, tri prieskumy). Poradie: najprv strata dát, potom spoľahlivosť, parita, CI a dokumentácia.

- 🟨 **M11-01 – Autosave neprepíše zmenu zvonka.** Uloženie otvorenej poznámky je podmienené hashom obsahu, ktorý editor
  naposledy videl (`DirectoryEngine.TrySaveAsync`); pri nezhode alebo nezodpovedanom „Načítať z disku / Ponechať moje“
  sa neukladá. Odchod z poznámky (iná poznámka, koniec aplikácie) s nezodpovedanou zmenou uloží text editora ako novú
  poznámku vedľa pôvodnej – nestratí sa ani jedna verzia.
  *AK:* zmena súboru iným programom počas písania sa neprepíše ani pred hlásením watchera; „Ponechať moje“ prepíše
  a ukladanie pokračuje; „Načítať z disku“ ukáže verziu z disku; zmazaný súbor sa ďalším uložením vytvorí znova.
  *Stav:* Implementované, testy `ExternalChangeTests`, `DirectoryEngineTests.TrySave_*`; smoke `external`
  (zmena otvorenej poznámky iným programom sa načíta, aplikácia ju neprepíše) – Linux 4/4 vo WSL, Windows 4/4
  (2026-11-17).
- 🟨 **M11-02 – Kôš nikdy nemaže natrvalo.** Kôš Windows len na pevných lokálnych diskoch (`WindowsRecycleBin.CanRecycle`);
  na sieťových a vymeniteľných diskoch `.wolfmark/trash` v koreni (ako v prenosnom režime). `FOF_WANTNUKEWARNING`: ak by
  Windows položku predsa zničil (Kôš vypnutý, položka väčšia než Kôš), najprv sa opýta.
  *AK:* koreň na sieťovom disku alebo USB: zmazaná poznámka je v `.wolfmark/trash`; koreň na `C:`: v Koši.
  *Stav:* Implementované, **čaká na ručné overenie na Windows** (z WSL sa overiť nedá).
- 🟨 **M11-03 – Presun dát zastaví import a watcher.** `ClaudeCodeSyncScheduler.DisposeAsync` zastaví slučku a počká
  na bežiaci import; presun koreňa ide v oboch aplikáciách cez `AppHost.MoveNotesAsync` (zastavenie, kópia, overenie,
  starý priečinok do koša), chyba sa ohlási v Nastaveniach a po úspechu sa aplikácia hneď reštartuje (do starého
  priečinka už nesmie nič zapísať). Desktop predtým posielal starý koreň do koša vnútri neho samého.
  *Stav:* Implementované, testy `SyncSchedulerTests.Dispose_*`; presun v UI čaká na overenie na Windows a Linuxe.
- 🟨 **M11-04 – Zlyhaný štart sa ohlási.** Ak sa nedajú načítať tagy alebo otvoriť index, hlavné okno ukáže chybu
  (`AppHost.StartupError`, `Error_Startup`) namiesto prázdnych zoznamov bez slova.
  *Stav:* Implementované, test `DemoHostTests.A_failed_start_is_reported`; smoke `recovery` (poškodený
  `settings.json` – kópia a štart; index, ktorý sa nedá otvoriť – záznam v logu a okno) – Linux 3/3 vo WSL,
  Windows 3/3 (2026-11-17).
- 🟨 **M11-05 – `tags.json` a `settings.json`.** Nečitateľný alebo poškodený `tags.json` sa pred prvou zmenou odloží ako
  `tags.broken-<čas>.json` (`BrokenFile.KeepCopy`); zápisy `TagStore` idú po jednom a stav berú až vo svojom ťahu.
  Poškodený `settings.json` sa odloží ako `settings.broken-<čas>.json` a hlavné okno to ohlási (`Error_SettingsInvalid`)
  – platia predvolené hodnoty vrátane priečinka poznámok.
  *Stav:* Implementované, testy `TagStoreTests` (kópia, súbežné zmeny), `SettingsTests`; hlásenie v UI čaká na overenie.
- 🟨 **M11-06 – Premenovanie tagu a súborov.** Konfliktná kópia ostáva konfliktnou (`NoteName.WithTag` aj kolízne mená
  nesú značku); rollback vracia presné pôvodné mená (`DirectoryEngine.RenameAsync`); premenovanie líšiace sa len
  veľkosťou písmen na Linuxe už nenechá `.rename.tmp`; autosave čaká, kým editor premenuje svoj súbor.
  *Stav:* Implementované, testy `NoteNameTests`, `TagRenamerTests`.
- 🟨 **M11-07 – `NotesMover`:** kópia sa zapíše na disk (flush) a overuje sa obsahom, nie len veľkosťou.
  *Stav:* Implementované; existujúce testy presunu prechádzajú, nový test na poškodenú kópiu nie je.
- 🟨 **M11-08 – Index.** Po nedokončenej obnove sa writer otvorí znova pri ďalšom zápise (`ReopenWriter`);
  `ApplyAsync` čaká na bežiaci sken (starší text už neprepíše novší); súbor zmazaný počas skenu sa neindexuje;
  „nezmenený“ súbor bez riadku v DB sa pri ďalšom skene prečíta. `IOERR`/`READONLY` ostávajú dôvodom na obnovu
  zámerne – index je cache a zmazaný súbor DB sa inak neopraví.
  *Stav:* Implementované; bez nových testov (súbehy sa v teste nedajú spoľahlivo vyvolať).
- 🟨 **M11-09 – Watcher.** Presun poznámky do skrytého priečinka = zmazanie; A→B→C je jedno premenovanie A→C; zmazaný
  priečinok s bodkou v názve sa preskenuje; po chybe sa watcher vytvorí znova (aj opakovane, kým je priečinok preč);
  návrat súboru na skôr uložený obsah je zmena. Rast `SelfWriteRegistry` neriešený – je ohraničený počtom poznámok.
  *Stav:* Implementované, testy `NoteWatcherTests` (5 nových); odpojenie sieťového disku čaká na overenie na Windows.
- 🟨 **M11-10 – Claude Code sync.** Hotové: vylúčený projekt platí pre priečinok a jeho obsah, nie pre susedov
  s rovnakým začiatkom; zalomenie riadka v `session`/`branch` nepridá kľúče do front matter (testy).
  **Otvorené:** kurzor namiesto parsovania celého transkriptu (SPEC §4.7) – obnovené relácie kopírujú staršie správy
  do nového súboru, takže poradie v súbore nie je spoľahlivé; treba reálne vzorky a ADR. **Rozhodnuté 2026-11-17:** zahodená poznámka
  Claude Code sa pri ďalšom importe vráti – je to synchronizácia (záloha promptov), nie vlastná poznámka; vlastná
  verzia vzniká kópiou („Kopírovať do vlastnej poznámky“). Zmenu tagu týchto poznámok obe aplikácie nedovolia.
- 🟨 **M11-11 – Úniky a UI vlákno.** Desktop: `Palette.Changed` len kým je prvok na obrazovke / okno otvorené
  (`Ui.OnPaletteChanged`), zoznam písiem sa plní až po zobrazení Nastavení (stále na UI vlákne – `FontManager`
  mimo neho neoverený), `OnDrop` s ošetrením chyby. App: externé okno pri zatvorení ukončí kontrolu pravopisu
  (`MarkdownEditor.ReleaseSpelling`). `Debouncer` chyby loguje. Otvorené: `async void` lambda v `MainViewModel`.
  *Stav:* Implementované, len skompilované – čaká na overenie na Windows a Linuxe.
- 🟨 **M11-12 – Spoločná logika do `WolfMark.Presentation`.** Presunuté a otestované: uloženie nastavení a kontrola
  reštartu (`SettingsEdit`), presun priečinka a prenosný režim (`MainViewModel.MoveNotesAsync`,
  `SwitchPortableAsync`), rýchla poznámka vrátane umiestnenia okna (`QuickNoteViewModel`), nadpis dňa, stav uloženia
  a časy poznámky (`NoteTexts`), zoom, návrat okna na obrazovku, otvorenie prvého konfliktu, `crash.txt`
  (`CrashFile`), príkazové riadky s `--demo` (`LaunchCommand`), diagnostika (`DiagnosticInfo`).
  **Otvorené:** akcie ponuky histórie a zatváranie externého okna (v oboch aplikáciách ostali kópie).
  *Stav:* testy `SettingsEditTests`, `RelocationTests`, `QuickNoteTests`, `NoteTextsTests`; Linux smoke 27/27 vo WSL
  a Windows smoke 30/30 (2026-11-17). **Čaká na preklikanie Nastavení** v oboch aplikáciách (smoke ich neotvára).
- 🟨 **M11-13 – Parita Desktopu.** Doplnené: Claude Code (vylúčené projekty, sledovanie, interval, „Synchronizovať“
  len keď sync beží), Index a diagnostika s kopírovaním, verzia v titulku Nastavení, pole písma vypnuté pri monospace,
  čip filtra v histórii a „Nedokončené“ podľa view modelu, hlásenie chyby pri otvorení Nastavení, návrat okna na
  obrazovku, štart po prihlásení na Linuxe (XDG autostart), skratky s ⌘ v textoch na macOS, názvy ikonových
  tlačidiel pre čítačky obrazovky. „OK“ v Nastaveniach App ide z reťazcov; CI stráži, že texty sú vygenerované z tabuľky.
  Dokončené 2026-11-17: klávesnica v kalendári (šípky, Enter/Medzera, fokus po Ctrl+Shift+C, rámček fokusu), bunky
  kalendára ako tlačidlá pre čítačky obrazovky, názvy pre riadky histórie a hľadania, záložky tagov, tlačidlá
  formátovania a vzorky farieb; placeholder editora; kopírovanie a vystrihnutie rozšírené na okolitý Markdown;
  Ctrl+klik na úlohu v surovom režime; štart po prihlásení aj na macOS (launch agent) a skrytý štart do oblasti
  oznámení (`--autostart`); `--screenshots` (spoločný `ScreenshotScript`, kreslí okno do obrázka – funguje aj pod
  Xvfb); výber ikony aplikácie (Linux; na macOS ukazuje Dock ikonu balíka). Opravené prekresľovanie stavového
  riadka históriou pri rozbalenom mesiaci.
  **Rozdiely platforiem, ktoré ostávajú:** kontrola pravopisu (ADR 0005), vypnutie farebných emotikonov a popis pri
  ťahaní obrázka (Avalonia ich nemá), `--trace-editor` (meria Win2D editor).
  *Stav:* testy 571, Linux smoke 28/28 vrátane novej kontroly `screenshots`; kalendár, filter, placeholder a všetky
  stránky Nastavení overené na snímkach pod Xvfb, skrytý štart cez stav okna v X11. Neoverené: macOS (launch agent,
  ⌘ v textoch), čítačka obrazovky naživo, kopírovanie do schránky. Windows smoke 30/30 so spoločným
  snímkovacím skriptom (2026-11-17).
- 🟨 **M11-14 – CI a release.** Hotové: `release.yml` pred vydaním spúšťa unit testy a smoke (Windows x64, Linux)
  nad binárkou, ktorá sa vydáva, zapisuje `SHA256SUMS.txt` a právo zápisu má len job vydania; CI ruší prekonané behy,
  na macOS spúšťa unit testy (zatiaľ len informatívne) a stráži vygenerované reťazce; `benchmarks/WolfMark.Benchmarks`
  (BenchmarkDotNet, v procese – 0.15 ešte nepozná .NET 11); verzia na jednom mieste (`Directory.Build.props`);
  `.editorconfig`, `.gitattributes`; Dependabot (NuGet, Actions); `THIRD-PARTY-NOTICES.md` v oboch balíkoch;
  `launchSettings.json` mimo repozitára; analyzátory CA2000, CA2213 a CA1849 znova zapnuté (bez nálezov).
  Benchmark 2026-11-17 (WSL, krátky beh): lexovanie riadka 70 ns (AK M4-02 „< 1 ms“), otvorenie poznámky s 5 000
  riadkami 0,6 ms, znak uprostred nej 15 µs.
  **Otvorené:** smoke na macOS a win-arm64 (bežec ARM64 build nespustí), podpis a notarizácia (M10), benchmarky
  indexera a enumerácie súborov, CA1001.
  *Stav:* testy 563, Linux smoke 27/27 a Windows smoke 30/30 (2026-11-17). Workflowy sú overené len parserom
  YAML – **prvý beh na GitHube ukáže zvyšok**; `release.yml` až pri tagu.
- 🟨 **M11-15 – Dokumentácia.** README: rýchla poznámka, odkazy a jump list, šírka textu, kôš mimo Koša Windows,
  zmena zvonka, kópia poškodených nastavení, skutočné správanie Ctrl+K, sémantické hľadanie ako plán, nový roadmap.
  SPEC: úvodná poznámka o odchýlkach s odkazmi na ADR, obe aplikácie v štruktúre a požiadavkách, zrušené časti
  označené, §9 rozhodnuté. BACKLOG M2-02 podľa ADR 0010. `CLAUDE.md`: výnimka lexera (ADR 0007), dve aplikácie
  a postup overenia. ADR 0002 odkazuje na 0011. Nové ADR 0014 (zmena zvonka) a 0015 (kôš podľa disku).
  **Otvorené:** riadok „Stav“ v starších ADR, ADR k stratégii smoke testov a redakcii tajomstiev.
- ✅ **M11-16 – Poistka watcheru: kontrola posledných dní.** Watcher môže ostať ticho bez chyby (uspanie počítača,
  pozastavený OneDrive) a okrem štartu disk s indexom nič neporovnávalo. Pri aktivácii okna a po prebudení
  (minútový časovač mlčal aspoň 3 min) sa porovnajú priečinky posledných 7 dní – jeden mesiac, okolo prvého dva
  (`AppHost.RefreshRecentAsync`, `RecentScan`, `NoteIndexer.ScanMonthAsync`). Len metadáta, obsah iba pri zmenenom
  čase alebo veľkosti; najviac raz za 5 minút, až po štartovom skene, nikdy na UI vlákne. Platí aj mimo OneDrive.
  *AK:* poznámka, ktorá pribudla alebo zmizla v posledných dňoch bez udalosti watcheru, sa po návrate do okna
  prejaví v kalendári a histórii bez reštartu. *Stav:* `RecentScanTests` (výber mesiacov, interval, sken bez
  watcheru). Starší mesiac nájde len watcher alebo štart – vedome. Na Windows overené autorom (2026-11-22).
  Doplnené 2026-11-23 (otvorená poznámka sa po zmene z telefónu neobnovila): súbor, ktorý synchronizačný klient
  vymení presunom stiahnutej verzie, príde watcheru ako „vytvorený“ – editor ho teraz berie ako zmenu otvorenej
  poznámky (`NoteCreated` pre otvorenú cestu), zmazanie a vytvorenie v jednom okamihu je zmena, nie nová poznámka,
  a pri návrate do okna sa otvorená poznámka porovná so súborom (`NoteEditorViewModel.CheckDiskAsync`): bez
  rozpísaných úprav sa načíta, s nimi sa opýta. Testy `ExternalChangeTests` (+3), `NoteWatcherTests` (+2).
  Autor potvrdil na Windows s OneDrive, že sa otvorená poznámka po zmene z telefónu obnoví (2026-11-23).
- 🟨 **M11-17 – Otvorená poznámka premenovaná pod rukou.** Zmena tagu na inom zariadení (telefón, M12-17) je
  premenovanie súboru. Skutočné premenovanie editor nasledoval už predtým; nové je, že ho nasleduje aj vtedy, keď
  ho synchronizačný klient doručí ako zmazanie starého a vznik nového súboru – inak by otvorená poznámka vyzerala
  zmazaná a ďalším písaním by vznikla znova pod starým tagom. `NotePath.IsRetagOf` (ten istý deň a čas v mene, iný
  tag); watcher také zmazanie + vznik hlási ako jedno `NoteRenamed` (polovica páru počká na druhú); editor vezme
  novovzniknutú poznámku toho istého okamihu za svoju, aj keď prišla až po hláške o zmazaní, a pri návrate do okna
  si ju nájde sám (`CheckDiskAsync`). Rozpísané úpravy ostávajú a uložia sa pod novým menom; ak prišiel s novým
  menom aj nový text, načíta sa alebo sa editor opýta (ADR 0014). *Stav:* `ExternalChangeTests` (+5),
  `NoteWatcherTests` (+2), Linux smoke. **Otvorené:** ako premenovanie od OneDrive na Windows naozaj dorazí.

Návrhy funkcií z review (mimo existujúcich M9): hľadanie a nahradenie v poznámke (Ctrl+F/H), obnova z koša v UI,
záloha/verzie poznámok (SPEC §7), osnova dlhej poznámky, pripnuté poznámky.
- ✅ **M11-18 – Štart, keď predvolené písmo systému nefunguje (macOS/Linux).** Pod `LANG=sk_SK.UTF-8` (aj `cs_CZ`)
  aplikácia spadla pri vytváraní editora: „Could not create glyphTypeface. Font family: $Default“. Skia/fontconfig
  tam ako predvolené písmo vrátili písmo bez mena, ktoré sa nedá načítať; písma pýtané menom sa našli. Videné vo WSL
  kontajneri bez DejaVu/Noto – na bežnom desktope sa to stať nemusí, ale pád pri štarte je privysoká cena.
  *Stav (2026-12-10):* `DefaultFont.Replacement()` pred štartom overí predvolené písmo a ak nefunguje, nastaví
  prvé dostupné z bežných (`Noto Sans`, `DejaVu Sans`, … `Liberation Sans`, `FreeSans`), inak písmo, ktoré systém má
  pre latinku. Keď predvolené funguje, nič sa nemení. Overené spustením pod `C`, `sk_SK.UTF-8`, `cs_CZ.UTF-8`
  (predtým pád, teraz 9/9 snímok), `smoke-linux.sh` 28/28. Na macOS nespustené.

## M12 – Android a zdieľanie 🟡

Zdieľanie z telefónu do poznámok s tagom `Share` a prehliadač poznámok (SPEC §4.8, ADR 0017). Poradie: po M12-04
funguje zdieľanie samo cez OneDrive, priama cesta a prehliadač prichádzajú potom.

- 🟨 **M12-01 – Protokol zdieľania.** Rámec `ShareFrame` (AES-256-GCM nad TCP), správa `ShareMessage` s prílohami,
  odpoveď `ShareResponse`; spoločné vektory `testdata/share-frames.json` a `testdata/note-names.json`.
  *AK:* vektory z nezávislej implementácie sedia na bajt; zlý kľúč, zmenený bajt, zlá hlavička a poškodená správa sú
  odmietnuté. *Stav:* hotové v C# (`ShareProtocolTests`, `SharedNoteNameVectorsTests`); Kotlin strana v M12-03.
- 🟨 **M12-02 – Príjem na počítači.** `ShareReceiver` (poznámka `Share_HHmm.md`, obrázky do `assets`, duplicity,
  hodiny), `ShareListener`, `ShareService` so súborom `.wolfmark/share/<id>.json`; nastavenie v oboch aplikáciách,
  predvolene vypnuté. *AK:* rámec poslaný cez loopback vytvorí poznámku, opakovanie ju nezdvojí, bez kľúča žiadna
  odpoveď; vypnutie zmaže oznámenie. *Stav:* testy 697, Linux smoke 28/28 (bežný build, 2026-11-17). **Otvorené:**
  AOT publish (vo WSL chýba linker – ukáže CI), stránka Nastavení a výzva brány firewall na Windows, smoke kontrola
  s bežiacou aplikáciou.
- 🟨 **M12-10 – Oznámenie o novom zdieľaní na počítači.** Keď za behu príde poznámka s tagom `Share` (cez sieť od
  `ShareReceiver`, alebo ako súbor z OneDrive cez watcher), okno ukáže zatvárateľný pruh „Zdieľané z telefónu“
  s názvom a tlačidlom Otvoriť; ďalšie zdieľania pruh aktualizujú („3 nové zdieľania; posledné: …“). Na Windows
  navyše systémové oznámenie z ikony v oblasti oznámení, keď okno nie je v popredí alebo je skryté; kliknutie
  otvorí poznámku (bez „zatvárať do oblasti oznámení“ ikona existuje len počas oznámenia). Poznámka označená `Share`
  ručne oznámením nie je. *Stav:* `ShareArrivalTests` (vrátane súboru zapísaného do bežiacej aplikácie), testy 709,
  Linux smoke 28/28. Autor potvrdil zdieľanie z telefónu do WolfMarku na Windows (2026-11-19; ktorou cestou prišlo a či sa ukázalo
  systémové oznámenie, nie je zapísané). **Otvorené:** macOS/Linux majú len pruh.
- 🟨 **M12-03 – Android: kostra, prihlásenie, priečinok poznámok.** Projekt `android/` (moduly `core`, `app`), port
  názvov súborov a protokolu s testami proti spoločným vektorom, MSAL (osobný účet), výber priečinka v OneDrive.
  *AK:* `./gradlew test` zelený; po prihlásení aplikácia vypíše priečinok poznámok. *Stav:* `:core:test` 35 testov (z toho `LiveDesktopTest` beží len proti zadanému desktopu),
  `assembleDebug` a `lintDebug` (varovania = chyby) prechádzajú (WSL, 2026-11-17). **Otvorené:** registrácia aplikácie
  v Microsoft Entra (autor) a prvé prihlásenie na zariadení – MSAL je overený len kompiláciou.
- 🟨 **M12-04 – Zdieľanie textu a odkazov cez OneDrive, fronta.** `ShareActivity` (`ACTION_SEND`, `text/*`),
  `ShareComposer`, nahratie cez Graph s kolíznymi názvami (`ShareDelivery`), `ShareQueue` + `DeliveryWorker`.
  *AK:* odkaz zdieľaný z prehliadača sa objaví vo WolfMarku ako `Share_HHmm.md`; zdieľanie v lietadlovom režime sa
  doručí po pripojení, raz. *Stav:* logika overená testami proti falošnému OneDrive (kolízie, pokračovanie po
  výpadku, chýbajúce priečinky). **Otvorené:** skutočný Graph (`conflictBehavior=fail` pri nahratí podľa cesty,
  vytváranie priečinkov) a správanie na zariadení.
- 🟨 **M12-05 – Obrázky.** `image/*` a `ACTION_SEND_MULTIPLE`, nahratie do `assets` dňa, odkazy v poznámke; HEIC/AVIF
  sa ukladá ako JPEG. *Stav:* ako M12-04.
- 🟨 **M12-06 – Priama cesta v telefóne.** Čítanie `.wolfmark/share/*.json`, pokus o počítač na Wi-Fi alebo VPN,
  prechod na OneDrive. *AK:* pri bežiacom počítači je poznámka v okne do pár sekúnd; pri vypnutom príde cez OneDrive,
  raz. *Stav:* `ShareClient` overený proti falošnému počítaču, spoločným vektorom a cez loopback proti skutočnému
  `ShareService` (`LiveDesktopTest`: poznámka s obrázkom vznikla, opakovanie ju nezdvojilo, cudzí kľúč bez odpovede). **Otvorené:** telefón proti
  skutočnému desktopu (brána firewall, sieť).
- 🟨 **M12-07 – Prehliadač poznámok.** Graph delta, lokálna kópia (`NoteMirror`), dni a poznámky, filter podľa tagu,
  Markdown, obrázky. Len na čítanie. *Stav:* kópia overená testami (zmeny, premenovanie, zmazaný priečinok, stránkovanie,
  expirovaný delta odkaz); UI len skompilované. **Otvorené:** vzhľad a správanie na zariadení, delta nad podpriečinkom
  na skutočnom OneDrive.
- 🟨 **M12-08 – CI a vydanie APK.** Job `android` v `ci.yml` (testy, debug build, lint, APK ako artefakt), Dependabot
  pre Gradle. Vlastný podpisový kľúč (`wolfmark.keystore`…) podpisuje debug aj release build; odtlačok pre Microsoft
  Entra sa číta z kľúča (`printSignatureHash`), verzia z tagu. `release.yml` má job `android`, ktorý s kľúčom
  v secretoch pridá do vydania `WolfMark-<verzia>-android.apk`, bez neho vydanie prejde bez APK.
  *Stav:* job `android` prešiel na GitHube (2026-11-17, bez kľúča); so skúšobným kľúčom lokálne overený podpis oboch
  APK, odtlačok, verzia a adresa návratu z prihlásenia. **Otvorené:** kľúč a secrety autora, `release.yml` až pri tagu.
- 🟨 **M12-09 – Vzhľad podľa desktopu.** Paleta, písma Barlow a ikony desktopu; nadpis dňa vľavo a ovládanie
  kalendára vpravo, týždenný pás (šikmé pásy tagov, šrafovanie minulých dní, rámik dneška, bodky, úlohy), témy
  týždňa, zvislé záložky tagov vpravo, detail poznámky s históriou pod ním a posuvným deličom, mesiac ako samostatné
  zobrazenie s históriou, len poznámka na celú obrazovku, stránka Nastavení (účet, priečinok, téma, veľkosť textu,
  zdieľanie), zväčšovanie textu dvoma prstami. Jadro: farby tagov ako desktop (`tags.json`, FNV paleta; spoločné
  vektory `testdata/tag-colors.json`), kalendárový model, počty úloh. *Stav:* `:core:test` 44 testov, xUnit test
  vektorov farieb, lint čistý; obrazovky vykreslené na JVM (Roborazzi, 9 snímok, svetlá, tmavá aj slovenčina)
  a porovnané so snímkami desktopu. Na telefóne (Android 16) autor potvrdil vzhľad, zoom dvoma prstami a ťahanie deliča
  s pamätaním polohy (2026-11-18). *Doplnené (2026-12-14):* prepínač „Otvorené úlohy“ v hlavičke histórie
  (počet všetkých otvorených úloh; poznámky s úlohami podľa dňa vzniku, políčko úlohu odškrtne – M12-22 –, text
  otvorí poznámku, filter tagu a dňa platí; importy sa len ukazujú) a štítky medzi týždňami v mesiaci (prvá
  poznámka týždňa s tagom, ktorý má na počítači zapnuté „štítky v kalendári“ – `showInCalendarLabels` v `tags.json`;
  ťuknutie ju otvorí). Test `CalendarModel.weekLabel`, snímky `open-tasks` a `month-labels`. Počet otvorených úloh
  v rohu dňa (týždeň aj mesiac) berie farbu z pásu, na ktorom stojí – na úzkej bunke telefónu to býval iný než
  posledný a číslo vyšlo biele na svetlom –, je mimo rámika dneška, v týždni o niečo väčší, a povie ho aj čítačka
  obrazovky (podnet autora 2026-12-14). **Otvorené:** overiť
  na telefóne (tabuľky s mriežkou: M12-19).
- 🟨 **M12-11 – Úprava poznámok: bezpečný zápis a fronta úprav (jadro).** ADR 0018. `GraphClient.replace` – nová
  verzia existujúcej poznámky podľa id, len cez verziu, z ktorej úprava vyšla (porovnanie `cTag`, potom nahrávacia
  relácia s `If-Match`); `EditStore` (jedna úprava na poznámku: koncept / hotová / konflikt, prežije zabitie
  aplikácie), `EditDelivery` (zápis, konflikt s oboma textami, tri rozhodnutia: ponechať moju, vziať novšiu, uložiť
  ako novú), `NoteMirror.version/adopt`, `NoteContent` (konce riadkov, BOM, poznámky len na čítanie),
  `DeliveryWorker` posiela aj úpravy. *AK:* úprava sa zapíše len vtedy, keď je v OneDrive verzia, z ktorej vyšla;
  inak sa nič neprepíše a oba texty ostanú v telefóne; offline úprava sa doručí po pripojení, raz.
  *Stav:* `EditDeliveryTest` (20) proti falošnému OneDrive – aj služba, ktorá podmienku ignoruje, a služba, ktorá
  ju vždy odmietne. **Otvorené:** skutočný Graph (formát `If-Match`, odpoveď relácie) – overiteľné až s M12-13.
- 🟨 **M12-12 – Formátovanie a lexer ako na desktope (jadro).** Kotlinové porty `MarkdownEditing` (tučné, kurzíva,
  prečiarknuté, kód, odkaz, úloha, nadpisy, zoznamy, citát, pokračovanie zoznamu, odsadenie) a `MarkdownLineLexer`
  (tokeny pre zvýraznenie, stav riadka). Spoločné vektory vygenerované z desktopovej implementácie:
  `testdata/markdown-editing.json` (101 príkazov) a `testdata/markdown-lexer.json` (dokumenty po riadkoch) – číta
  ich `SharedMarkdownVectorsTests` (xUnit) aj `MarkdownVectorsTest` (JUnit). Navyše `LineInfo` (riadok kurzora)
  a `LineDiff` (riadkový rozdiel so zbalením nezmenených úsekov). *AK:* ten istý príkaz nad tým istým textom dá
  na telefóne rovnaký text aj výber ako na desktope. *Stav:* oba testy prechádzajú; v aplikácii sa zatiaľ
  nepoužíva (M12-14, M12-16).
- 🟨 **M12-13 – Režim úprav.** Ceruzka v lište poznámky otvorí editor (`NoteEditor`, textové pole so stavom
  `TextFieldState` – má vlastné späť); v lište číslo riadka kurzora „R 3/12“, späť a „hotovo“. Režim úprav má
  obrazovku pre seba ako „len poznámka“: kalendár, história ani záložky tagov nie sú vidno (upresnenie autora
  2026-11-22; prvá verzia nechávala kalendár a históriu pod klávesnicou). Klávesnica je vyňatá z okrajov okna
  a editor nechá voľnú tú svoju časť, ktorú prekrýva (`keyboardCover`). Po skončení úprav sa vráti predošlé zobrazenie.
  Rozpísaný text sa ukladá ako koncept sekundu po poslednom znaku a pri odchode aplikácie do pozadia; „hotovo“,
  Späť alebo prechod inam z neho spraví úpravu na odoslanie a poznámka sa hneď číta upravená. Rovnaký text ako
  predtým sa neposiela. Obnovenie zoznamu počas písania editor nezatvorí. Koncept je vidno na farbe ceruzky,
  konflikt na výstražnej ikone; stavový riadok počíta čakajúce úpravy a konflikty. „Hotovo“ odošle úpravu hneď
  z otvorenej aplikácie (`MainViewModel.sendEdits`); `DeliveryWorker` ostáva len pre to, čo sa teraz odoslať nedá.
  Prvá verzia odoslanie nechávala celé na WorkManageri a na telefóne sa po „hotovo“ nič neodoslalo, kým autor
  neodoslal ručne (2026-11-23; ručné odoslanie prešlo – skutočný OneDrive podmienený zápis prijíma).
  Autor potvrdil na telefóne (2026-11-23): úprava sa zapíše do OneDrive a dorazí na počítač (podľa OneDrive
  klienta za 3–5 minút). Priama cesta úprav cez lokálnu sieť sa nerobí – skomplikovala by proces (rozhodnutie autora). Importy z Claude Code sa
  neupravujú. *AK:* úprava z telefónu sa objaví na počítači; klávesnica nezmenší poznámku; po zabití aplikácie
  je rozpísaný text späť. *Stav:* zostavenie, lint, snímky Roborazzi (úpravy svetlá/tmavá, len poznámka, koncept,
  konflikt). View model bez unit testov (potrebuje aplikáciu s MSAL). **Otvorené – na telefóne:** klávesnica
  a výška poznámky, skutočný zápis do OneDrive (`If-Match`), správanie pri zmene tej istej poznámky na počítači.
- 🟨 **M12-16 – Zvýrazňovanie Markdownu a prepínač RAW | FORMÁT.** Editor farbí text tokenmi desktopového lexera
  (`MarkdownHighlight` nad `MarkdownLineLexer`, M12-12): nadpisy väčšie a tučné, tučné, kurzíva, prečiarknuté, kód,
  odkazy, citát, značky zoznamu, úlohy (hotové prečiarknuté), front matter a značky Markdownu stlmené – len vzhľad,
  text a pozície kurzora sa nemenia (`OutputTransformation`). Lexuje sa celá poznámka pri každej zmene (lineárne;
  nad 200 000 znakov bez farieb) – „len zmenené riadky“ ako na desktope netreba, kým sa to neprejaví.
  Enter v zozname, úlohe a citáte pokračuje položkou, na prázdnej zoznam ukončí (`MarkdownEditing.continueList`).
  Prepínač RAW | FORMÁT v lište počas úprav (dve spojené tlačidlá ako M4-13): FORMÁT je náhľad rozpísaného textu
  čítačkou, len na čítanie; koncept, kurzor ani režim úprav sa ním nekončia. Písanie priamo vo formátovanom
  pohľade vedome nie. *Stav:* test rozsahov v jadre, snímky (úpravy svetlá/tmavá, náhľad). **Otvorené – na
  telefóne:** plynulosť písania pri dlhej poznámke, Enter v zozname s rôznymi klávesnicami, návrat kurzora z náhľadu.
- 🟨 **M12-14 – Menu pri označení textu.** Po označení textu v editore sa namiesto systémovej lišty ukáže vlastný
  panel (`WithFormatMenu`, `FormatMenu`): hore systémové položky (vystrihnúť, kopírovať, vložiť, vybrať všetko),
  pod nimi **B** *I* ~~S~~ `<>` odkaz a nadpis 1–3, zoznam, úloha, citát. Príkaz zmení označený text presne ako na
  desktope (`MarkdownEditing.apply`, spoločné vektory z M12-12); blokové príkazy platia pre všetky riadky výberu
  a druhé použitie ich vráti na odsek. Panel neberie fokus – klávesnica aj výber ostávajú. Compose 1.12 má nové
  kontextové menu textu zapnuté predvolene (`LocalTextToolbar` sa už nepoužije), panel je preto jeho poskytovateľ
  (`LocalTextContextMenuToolbarProvider`). Bez výberu sa menu neukáže – vedome. *Stav:* `FormatMenuTest` (označenie
  slova dvojitým ťuknutím → panel so systémovými položkami → tučné / úloha, výber ostane), test príkazov v jadre,
  snímka panelu. **Otvorené – na telefóne:** poloha panela pri výbere hore a dole, rúčky výberu, vloženie zo schránky.
- ✅ **M12-15 – Konflikt s rozdielom.** Úprava, ktorá v OneDrive našla inú verziu, sa otvorí z výstražnej ikony
  v lište poznámky alebo zo stavového riadka (`ConflictScreen`): riadkový rozdiel (`LineDiff`, nezmenené úseky
  zbalené) – modrou to, čo má len telefón, žltou to, čo má len OneDrive – a tri rozhodnutia: *Uložiť moju ako novú*
  (nič sa nestratí, prvá voľba), *Ponechať moju* (zápis cez verziu, ktorá je zobrazená; ak sa medzitým zmenila
  znova, ukáže sa nový rozdiel), *Vziať novšiu*. Poznámka zmazaná inde: *Uložiť môj text znova* / *Zahodiť môj text*.
  Krížik alebo Späť = neskôr, úprava čaká v telefóne. Bez spojenia rozhodnutie ohlási chybu a ostane na obrazovke.
  *Stav:* rozhodnutia pokrýva `EditDeliveryTest` (M12-11), rozdiel `MarkdownVectorsTest`; obrazovka snímkami
  (svetlá, tmavá, zmazaná poznámka po slovensky). Autor potvrdil, že sa konflikt na telefóne zobrazil (2026-12-07).
  Doplnená štvrtá voľba *Upraviť ručne* (návrh autora): obe verzie sa spoja do jedného textu, rozdielne miesta sú
  medzi značkami `<<<<<<< telefón` / `=======` / `>>>>>>> OneDrive` (`LineDiff.merged`), a otvorí sa editor; značky
  sú v ňom zvýraznené. Výsledok sa zapíše cez verziu OneDrive, ktorá bola zobrazená. Kým sú značky v texte,
  úprava sa neodošle a ostane ako koncept (`LineDiff.hasMarkers`) – aby sa `<<<<<<<` nedostalo do poznámky
  odchodom z editora. *Stav:* test spojenia a značiek v jadre, snímka editora so spojeným textom; view model bez
  unit testov. Autor potvrdil na telefóne aj ručnú úpravu konfliktu (2026-12-08).
- 🟨 **M12-17 – Zmena tagu v telefóne (len s pripojením).** Ťuknutie na štítok tagu nad poznámkou – pri čítaní
  aj počas úprav – otvorí výber (`TagPicker`): bez tagu, existujúce tagy, nový tag s kontrolou znakov. Tag je
  v názve súboru, takže ide o premenovanie v OneDrive hneď (`NoteRetag`, `GraphClient.rename`); bez pripojenia sa
  nič nezmení a aplikácia to povie. Meno podľa desktopu (`NoteName.withTag`, spoločné vektory `retag`
  v `testdata/note-names.json`), obsadené meno dostane sekundy a číslo; značka konfliktnej kópie ostáva; poznámky
  mimo `tag_HHmm` a importy Claude Code sa nepremenúvajú. Kópia v telefóne aj rozpísaná úprava idú s poznámkou.
  ADR 0018 a `CLAUDE.md`: telefón premenúva len zmenou tagu. *AK:* poznámka má po zmene tagu v OneDrive nové meno
  a to isté id; nič sa neprepíše. *Stav:* `NoteRetagTest` (7) proti falošnému OneDrive, vektory v oboch jazykoch,
  test výberu tagu, snímka. **Otvorené – na telefóne:** skutočný Graph (`PATCH` mena, správanie pri obsadenom
  mene) a ako premenovanie dorazí na desktop (M11-17).
  Autor na telefóne (2026-12-05): zmena tagu online funguje, ale aplikácia pri nej vyzerala zamrznutá a offline
  nič viditeľné nepovedala (hláška bola len v stavovom riadku). Doplnené: počas premenovania výber ukazuje
  koliesko s „Mením tag v OneDrive…“, a keď sa tag nezmení (bez spojenia, chyba), výber ostane otvorený
  a dôvod je napísaný priamo v ňom. Stav s kolieskom nemá snímku (nekonečná animácia zasekne snímkový test).
- 🟨 **M12-18 – Nová poznámka v telefóne.** Tlačidlo + v hornej lište otvorí prázdny editor pre dnešok a aktuálny
  čas; tag je ten, podľa ktorého sa práve filtruje (inak žiadny), a mení sa ťuknutím na štítok – kým poznámka nie
  je v OneDrive, je to len jej budúce meno, takže to ide aj bez pripojenia. Poznámka, do ktorej sa nič nenapísalo,
  nevznikne. Rozpísaný text sa ukladá ako koncept; „hotovo“ ju odošle ako nový súbor (`EditDelivery`,
  `GraphClient.create` s `conflictBehavior=fail`, obsadené meno dostane sekundy a číslo), bez pripojenia počká.
  V histórii a kalendári je hneď (`UiState.unsent`, text z `EditStore`) a dá sa ďalej upravovať ešte pred odoslaním;
  po odoslaní ju kópia prevezme bez sťahovania (`NoteMirror.adoptNew`). *AK:* poznámka napísaná v telefóne sa
  objaví na počítači pod menom `tag_HHmm.md` dňa, keď vznikla, raz. *Stav:* `EditDeliveryTest` (+2: offline a raz,
  obsadené meno, prázdna nevznikne), snímka prázdneho editora. View model bez unit testov. **Otvorené – na
  telefóne:** celý priebeh, aj v režime lietadlo a po zabití aplikácie s rozpísanou novou poznámkou.
  Autor potvrdil, že aplikácia na telefóne funguje (2026-12-05); jednotlivé otvorené body vyššie nemenoval.
- ✅ **M12-19 – Čítačka: tabuľky s mriežkou a obrázky ako na desktope.** Tabuľka je vlastný komponent (`NoteTable`)
  podľa desktopového `TableElementGenerator`: rámik, zvislé čiary medzi stĺpcami, hrubšia čiara pod hlavičkou,
  hlavička tučná na podfarbenom riadku, zarovnanie podľa oddeľovacieho riadka; stĺpce sú široké podľa textu a keď
  sa tabuľka nezmestí, široké sa zúžia a text sa zalomí (`TableColumns.fit` = desktopové `FitColumns`). Formát
  v bunkách (tučné, kód, odkazy, prečiarknuté) kreslí lexer z M12-12. Obrázok je náhľad vysoký najviac 5 riadkov
  textu, menší ostane menší, nikdy širší než text (`NotePicture`, pravidlo `PreviewSize`); ťuknutie ho otvorí na
  celú obrazovku s priblížením dvoma prstami (`ImageViewer`, v aplikácii – súbory z kópie sa nedávajú iným
  aplikáciám). Platí aj v náhľade FORMAT. Knižnica kreslí každý obrázok ako vlastný blok, preto sa nahrádza blok,
  nie veľkosť v texte. Tým je uzavretý bod „tabuľky bez rámika“ z M12-09. *Stav:* testy šírok a delenia riadka
  v jadre, snímky (tri tabuľky svetlá/tmavá, náhľad obrázka zo súboru, celá obrazovka), test ťuknutia na obrázok.
  Autor potvrdil na telefóne (2026-12-08).
- ✅ **M12-20 – Najnovšie poznámky sa sťahujú prvé.** Synchronizácia brala poznámky v poradí, v akom ich vracia
  OneDrive (od najstarších), takže dnešná prišla až na konci. (Podnet autora 2026-12-09.)
  *Stav (2026-12-09):* `NoteMirror` najprv prejde celý zoznam zmien (len výpis; zmazania, presuny a priečinky zapíše
  hneď), potom sťahuje od najnovšej poznámky podľa dňa a času v ceste, po skupinách vedľa seba; farby tagov ako prvé.
  Odkaz zoznamu zmien sa uloží až po všetkom – prerušený beh zopakuje len výpis, stiahnuté sa nesťahuje znova. Test
  poradia nad falošným OneDrive.

- ✅ **M12-21 – Telefón otvorí súbor `.md` a skopíruje ho do poznámok** (ADR 0021). Súbor zo správcu súborov,
  z prílohy alebo zo stiahnutých sa otvorí vo WolfMarku na čítanie; „Skopírovať do poznámok“ z neho urobí novú
  poznámku dneška pod jeho vlastným menom, očisteným od všetkého, čo by mohlo uškodiť (cesty, neviditeľné znaky,
  vyhradené mená, mená vyzerajúce ako `tag_HHmm`). Bez histórie otvorených súborov a bez úpravy originálu.
  Rovnaké meno dáva kópii aj počítač (M8-08). (Podnet autora 2026-12-13.)
  *AK:* `.md` otvorený z inej aplikácie sa dá prečítať; jeho kópia sa objaví na počítači raz, v dnešnom priečinku,
  pod menom súboru (pri obsadenom mene s číslom), aj keď bola urobená bez pripojenia; iný než Markdown súbor sa
  odmietne so správou; originál ostane nezmenený.
  *Stav (2026-12-14):* `OpenFileActivity` (len `content:`), `ExternalFile` (typ, 4 MiB, UTF-8, obrázky len
  menom), `ExternalName` + `NewNote.copyPath`, kópia cez `EditStore`/`EditDelivery`; po skopírovaní sa otvorí
  hlavné okno na novej poznámke. Testy: spoločné vektory `external-names.json` (C# aj Kotlin), čítanie a typ,
  mená kópií, doručenie mena so znakmi `# % ' & +` nad falošným OneDrive, snímky obrazovky.
  *Oprava (2026-12-14, z telefónu autora):* príloha z Outlooku má konce riadkov `\r\n` a čítačka z nej ukázala
  tabuľku ako jeden riadok – `NoteText.body` dáva čítačke vždy `\n` (aj pre poznámky z OneDrive). Otvorenie
  z Outlooku a kópia overené autorom na telefóne.
  **Otvorené:** Súbory a Stiahnuté, kópia bez pripojenia; kópia na Windows.
- ✅ **M12-22 – 🟡 Odškrtnutie úlohy v čítačke.** Ťuknutie na políčko úlohy (`- [ ]` / `- [x]`) v čítanej
  poznámke úlohu prepne bez otvorenia editora. Zmena je úprava ako každá iná: ide do `EditStore` a do OneDrive
  cez verziu, z ktorej vyšla (`GraphClient.replace` s `cTag`), bez pripojenia počká, pri zmene inde rozhodne
  používateľ na obrazovke rozdielu. Nie pre importy z Claude Code, ani kým poznámka má rozpísaný koncept alebo
  čaká na rozhodnutie o konflikte.
  *AK:* odškrtnutá úloha je na počítači odškrtnutá; poznámka a počty úloh v histórii a kalendári sa zmenia hneď,
  aj bez pripojenia; dve rýchle ťuknutia nevyrobia konflikt samy so sebou; stránka pri ťuknutí neodskočí.
  *Stav (2026-12-14):* `TaskLines` (úloha sa pozná podľa znenia riadku a poradia medzi rovnakými – zobrazený text
  nie je text súboru), `EditDelivery.toggleTask` pod tým istým zámkom ako odosielanie, políčka v čítačke
  (`ReaderTask`, aj v citátoch). Testy jadra: prepnutie, druhé ťuknutie pred odoslaním aj po ňom, koncept,
  konflikt, import, neodoslaná poznámka, konce riadkov `\r\n`.
  *Opravy (2026-12-14, z telefónu autora):* políčko je vysoké ako riadok textu poznámky (pri menšom písme bol
  riadok s úlohou vyšší než ostatné a políčko sedelo pod textom); riadok napísaný hneď pod zoznamom je v čítačke
  aj vo FORMÁTe samostatný riadok ako na počítači – Markdown ho číta ako pokračovanie poslednej položky, preto
  čítačka pred neho vkladá prázdny riadok (`ReaderText.ownLines`; odsadený riadok ostáva súčasťou položky).
  Rovnako každý riadok textu: „Text⏎Druhý riadok“ sa vo FORMÁTe spájalo medzerou do jedného riadku; čítačka teraz
  láme riadok tam, kde ho autor ukončil (dve medzery na konci riadku len v texte pre vykresľovač – kód, tabuľky
  a podčiarknuté nadpisy sa nemenia). Políčko je zdvihnuté k písmenám, nie na stred výšky riadku.
  Odškrtávanie, výšku a zarovnanie políčka aj zalamovanie riadkov autor potvrdil na telefóne (2026-12-14).
- ✅ **M12-23 – 🟡 Obrázok do poznámky pri úprave.** Ikona obrázka v lište editora: odfotiť alebo vybrať obrázok
  (systémový výber fotiek, bez povolení). Súbor čaká pri úprave v telefóne, do textu sa na miesto kurzora vloží
  `![](assets/HHmm-NN.jpg)`; pri odoslaní ide obrázok do `assets` dňa pred poznámkou (`conflictBehavior=fail`,
  obsadené meno dostane ďalšie číslo a odkaz v texte sa prepíše). Obrázok, na ktorý text už neodkazuje, sa nepošle.
  HEIC/AVIF sa uložia ako JPEG (ako pri zdieľaní). (Podnet autora 2026-12-14.)
  *AK:* poznámka s fotkou z telefónu ukáže fotku na počítači; bez pripojenia počká poznámka aj fotka; obrázok
  iného súboru sa neprepíše; fotku vidno v čítačke telefónu hneď.
  *Stav (2026-12-14):* `EditStore.newPicture/pictures/picture`, `EditDelivery.withPictures`, `PictureMenu`,
  `FileProvider` (cieľ pre fotoaparát). Testy jadra: poradie, obsadené meno, zahodený obrázok, nová poznámka
  s obrázkom, bez pripojenia. **Otvorené:** overiť na telefóne (fotoaparát, výber, veľké fotky); nahratie, pri
  ktorom sa stratí odpoveď, nechá v `assets` obrázok navyše (ako pri zdieľaní).
- ✅ **M12-24 – ⚪ Skratka a dlaždica „Nová poznámka“.** Dlhé stlačenie ikony aplikácie a dlaždica v rýchlych
  nastaveniach otvoria aplikáciu rovno s prázdnou poznámkou (M12-18). *Stav (2026-12-14):* dynamická skratka
  (`ShortcutManagerCompat` – statická by menovala balík a debug build má iný), `NewNoteTile`. **Otvorené:**
  overiť na telefóne.
- ✅ **M12-25 – ⚪ Zdieľanie poznámky von.** Ikona nad poznámkou: ako text (bez front matter) alebo ako súbor
  `.md` (cez `FileProvider`, len na čítanie, len cieľovej aplikácii). V poznámkach sa nič nemení.
  *Stav (2026-12-14):* `MainViewModel.shareNote`, `ShareMenu`. **Otvorené:** overiť na telefóne; obrázky
  poznámky sa neposielajú.
- ✅ **M12-27 – 🟡 Konfliktná kópia v telefóne povie, čo je.** Výkričník pri poznámke v histórii znamenal
  konfliktnú kópiu OneDrive (`meno-POČÍTAČ.md`), ale nič to nehovorilo. Ťuknutie na výkričník alebo podržanie
  riadku otvorí obrazovku: čo konfliktná kópia je a ako vznikla, rozdiel oproti poznámke, ktorej je kópiou
  (`LineDiff`), tlačidlá na otvorenie jednej či druhej, a ako sa kópie zbaviť na počítači („Presunúť kópiu do
  koša“). Telefón sám nič nemaže (ADR 0018). (Podnet autora 2026-12-14: po vložení fotky do poznámky zmenenej
  predtým na počítači sa objavila kópia – tú vyrába klient OneDrive na počítači, keď sa jeho ešte neodoslaná
  zmena stretne s verziou z telefónu; telefón kópie nevyrába.)
  *Stav (2026-12-14):* `MainViewModel.explainConflictCopy`, `CopyConflictScreen`, snímka `conflict-copy`.
  *Doplnené (2026-12-14, rozhodnutie autora):* tlačidlo „Presunúť kópiu do koša“ (s potvrdením) presunie
  konfliktnú kópiu do koša poznámok `.wolfmark/trash` pod menom, aké dáva počítač – tam sa dá vrátiť (Nastavenia →
  Kôš). Jediná výnimka z „telefón nemaže“ (CLAUDE.md, ADR 0018): len konfliktná kópia, len s pripojením, len vo
  verzii, akú telefón ukazuje, nič sa neprepíše. `ConflictCopies.trash`, `GraphClient.move`; testy jadra nad falošným
  OneDrive (meno v koši, obsadené meno, iná než konfliktná kópia, zmenená inde, čakajúca úprava, bez pripojenia).
  *Doplnené (2026-12-14, podnet autora „vyriešiť aj inak ako zmazaním kópie“):* ďalšie tri cesty na tej istej
  obrazovke – **Zlúčiť ručne** (koncept poznámky s oboma verziami a značkami v editore; po uložení sa kópia ukáže
  znova), **Použiť verziu z kópie** (text kópie do poznámky ako bežná úprava, kópia do koša; pýta sa dvakrát)
  a **Ponechať obe** (kópia sa premenuje na bežnú poznámku, napr. `praca_092727.md` – druhá výnimka, z „premenúva
  len zmenou tagu“, tiež len pre konfliktné kópie). Testy jadra `ConflictCopiesTest` (11): každá cesta, poznámka
  zmenená inde, bez pripojenia, obsadené meno, nič sa neodošle so značkami.
  *Oprava (2026-12-14, z telefónu autora):* po ručnom zlúčení a uložení kópia ostala a konflikt pôsobil
  nevyriešený – obrazovka ju len ukázala znova. Uloženie zlúčenej poznámky teraz kópiu samo presunie do koša
  (až keď ju OneDrive má; inak kópia ostane a obrazovka povie prečo). Zlúčenie, ktoré skončí textom poznámky bez
  zmeny, je tiež zlúčenie. Nedokončené zlúčenie (značky ostali v texte) to povie na obrazovke kópie, nie len
  v stavovom riadku; „Zlúčiť ručne“ v ňom pokračuje a „Použiť verziu z kópie“ ho zahodí – predtým sa odmietlo
  nezrozumiteľnou hláškou o čakajúcej úprave. Iná čakajúca úprava poznámky (koncept bez značiek, neodoslaná zmena)
  sa neprepíše a hláška povie, čo s ňou.
  *Oprava 2 (2026-12-14, z telefónu autora: „ani jedna akcia nevyriešila konflikt, vraj mám edit waiting“):*
  poznámka mala v telefóne vlastnú čakajúcu úpravu (pôvodnú s fotkou, v konflikte s verziou z počítača) a tá
  stála v ceste všetkému – obrazovka kópie to hlásila až po ťuknutí a nepovedala, kde úprava je. Teraz ju
  pomenuje vopred (koho je, v akom stave, prípadne prečo sa neodoslala) a tlačidlo „Najprv vyriešiť túto úpravu“
  zavedie k nej: konflikt úpravy otvorí na rozhodnutie, koncept v editore, neodoslanú skúsi odoslať. Kontrola
  „kópia sa nezmenila“ porovná text, keď OneDrive nedá značku verzie.
  **Otvorené:** overiť na telefóne a proti skutočnému OneDrive (presun podľa id priečinka, premenovanie), obnovu
  z koša na počítači.
- ✅ **M12-29 – 🟡 Nastavenia → Čaká.** Čo v telefóne čaká, bolo roztrúsené (stavový riadok, výkričník v histórii,
  farba ceruzky) a ľahko sa prehliadlo. Prvá časť Nastavení to vypíše na jednom mieste: úpravy v konflikte
  s verziou v OneDrive, konfliktné kópie, hotové neodoslané úpravy (s dôvodom, keď ich OneDrive odmietol)
  a nedokončené koncepty – každá položka s názvom a cestou, ťuknutie zavedie rovno k nej (obrazovka konfliktu,
  obrazovka kópie, editor, odoslanie). Keď čaká niečo na rozhodnutie, ozubené koliesko má bodku. Pri konfliktnej
  kópii je povedané, že sa dá vyriešiť aj na počítači. (Podnet autora 2026-12-14.)
  *Stav (2026-12-14):* `UiState.waiting`, `MainViewModel.openWaiting`, snímky `settings-waiting`, `week-waiting`.
  **Otvorené:** overiť na telefóne.
- ✅ **M12-28 – ⚪ Tlačidlo úlohy v editore telefónu.** Vedľa obrázka: riadok s kurzorom sa stane úlohou
  (`- [ ] `), položka zoznamu úlohou, úloha sa odškrtne a zas otvorí – ako Ctrl+Shift+L na počítači
  (`MarkdownEditing.toggleTask`, spoločné vektory). *Stav (2026-12-14):* tlačidlo v lište editora.
  **Otvorené:** overiť na telefóne.
- *Overenie (2026-12-14):* M12-21 až M12-25 a M12-27 až M12-29 autor prešiel na telefóne (otvorenie `.md` zo
  Súborov, Stiahnutých aj Outlooku, fotka, skratka a dlaždica, zdieľanie von, cesty z konfliktnej kópie proti
  skutočnému OneDrive, Nastavenia → Čaká, tlačidlo úlohy) a kópiu so zachovaným menom na Windows (M8-08);
  rovnaké zalomenie riadkov na počítači a v telefóne. Pri fotke si všimol, že sa najprv ukáže väčšia a potom
  menšia – bola to fotka na výšku: kým sa obrázok nenačíta, držalo sa mu miesto na šírku a potom sa zúžil.
  Rozmery obrázkov poznámky sa teraz zistia už pri príprave jej textu, pred vykreslením (`PictureSizes`: len
  hlavička súboru a orientácia z EXIF), pre viac obrázkov naraz (najviac 4), a pamätajú sa, kým aplikácia beží;
  rovnako naraz sa obrázky prvý raz sťahujú (doteraz po jednom). **Otvorené:** pozrieť na telefóne.
- 🟨 **M12-30 – 🟡 Stránka dňa v telefóne.** To isté čo M9-02 na počítači (ADR 0022), z `NoteMirror`. Tlačidlo
  v hornom pruhu (v hlavičke dátumu preň na telefóne nie je miesto) ukáže vybraný deň ako časovú os na čítanie:
  poznámky v plnom znení, miesta ich poslednej zmeny, prompty Claude Code a zvlášť konce ťahov, súbežné sedenia
  v dráhach. Nad osou pás 0–24 h stálej výšky (úseky vo farbe tagu, pásmo len pre to, čo deň má, čas mimo
  pracovných hodín pásikovaný, „teraz“, rámik viditeľnej časti); ťuknutie naň posunie zoznam na udalosť. Dlhá
  poznámka alebo prompt (od 8 riadkov) je zložená na 5, prepínač „▸ +N“ / „▾“ je pod časom. ‹ › skáču po dňoch
  s poznámkami (s tagom: toho tagu), „Otvoriť ↗“ alebo ťuknutie na hlavičku otvorí poznámku. Nastavenia →
  Pracovný čas (zapnuté, od–do po polhodinách, dni) – vlastné nastavenie telefónu. Len čítanie: nič sa
  nezapisuje, úlohy sa tu neodškrtávajú.
  `core`: `SessionNoteTurns`, `DayPage`, `DayStrip`, `DayStripLayout`, `WorkHours` – porty z C#, držané vektormi
  `testdata/session-turns.json` a `testdata/day-timeline.json` (18 dní: poradie, dráhy, páry, sklady, texty,
  úseky pásu; C# test `SharedDayTimelineVectorsTests` nad tým istým súborom). `app`: `DayPageView` v `UiState`,
  `ui/DayPage.kt`, text udalosti kreslí `ReaderMarkdown` (vyňaté z `NoteMarkdown`, aby sa dalo skladať pod seba).
  *Stav (2026-12-15):* `:core:test`, `:app:testDebugUnitTest` (177 testov), `assembleDebug`, `lintDebug` bez
  chýb; snímky `day-page`, `day-page-dark`, `day-page-empty` z testu. **Na telefóne nevyskúšané.** Rozdiely oproti
  počítaču: otvorenie poznámky neskočí na riadok promptu (čítačka telefónu to nevie), súhrn dňa je vo vlastnom
  riadku pod dátumom, dvojklik do textu neotvára. Otvorené: obnova otvorenej stránky po synchronizácii drží
  rozbalené poznámky len podľa cesty a riadku.
- ⬜ **M12-26 – ⚪ Hľadanie v telefóne.** *Odložené (2026-12-14): nízka priorita, až keď bude jasné, či to autor
  chce.* Fulltext nad kópiou poznámok v telefóne (názov a text), bez pripojenia: lupa v hlavičke histórie, pole
  hľadania a výsledky namiesto histórie – riadok ako v histórii s úryvkom a zvýraznenou zhodou; filter tagu a dňa
  platí aj tu. Dopyt ako na počítači v zjednodušenej podobe: všetky slová (AND), `"presná fráza"`, `#tag`,
  `@2026-10`; bez ohľadu na veľkosť písmen a diakritiku. Neodoslané úpravy sa hľadajú v texte z `EditStore`.
  *Návrh (rozobraté 2026-12-14):* bez indexu – pri každom dopyte prejsť súbory kópie na pozadí (poznámky sú malé;
  index by znamenal závislosť alebo ďalšiu cache, ktorú treba držať so synchronizáciou); keby to na telefóne bolo
  pomalé, cache znormalizovaných textov v pamäti. Poradie: zhoda v názve, potom novšie. Jadro `NoteSearch`
  (dopyt, zloženie textu bez diakritiky s mapou pozícií pre zvýraznenie, úryvok) s testami; parsovanie dopytu
  držať pri `SearchQuery` počítača spoločnými vektormi. Len Android, bez zmeny počítača a bez novej závislosti.
  Nebude: sémantické hľadanie a radenie podľa relevancie, hľadanie v poznámkach, ktoré ešte nie sú stiahnuté,
  skok na zhodu v otvorenej poznámke (vykresľovač nemá pozície textu – samostatná úloha).
  *AK:* slovo z poznámky spred roka sa nájde bez pripojenia do sekundy, aj napísané bez diakritiky; výsledok
  otvorí poznámku; hľadanie neblokuje písanie do poľa.

## M13 – Claude Code: čo sa dialo po prompte 🟡

Import (M7) zapisuje len prompty človeka; z poznámky nevidno, čo po nich Claude robil. Cieľ: pod každým promptom
(`### HH:mm`) stopa práce, v tom istom súbore `ClaudeCode_HHmm.md` – prežije zmazanie transkriptu
(`cleanupPeriodDays`) a dá sa v nej hľadať. Prieskum transkriptov 2026-12-09: formát je interný a mení sa
s verziami, všetko čítať tolerantne (M7-01). Pre všetky položky platí: import ostáva idempotentný (M7-04) – stopa
vyjde z toho istého transkriptu vždy rovnako; filter citlivých údajov aj na nový obsah (M7-06); výstupy nástrojov
sa do poznámky neprepisujú; záznamy podagentov (`isSidechain`) nie sú ťahy človeka; ťah cez polnoc (M7-03).

- ✅ **M13-01 – 🟡 Čas práce po prompte.** K promptu „14:03 – 14:41 · 38 min“ z časov záznamov ťahu
  (`timestamp`, `system/turn_duration`). Prerušený alebo nedokončený ťah sa označí.
  *AK:* testy na vzorových transkriptoch (ťah s nástrojmi, prerušený, cez polnoc, s podagentom); opakovaný import
  nič nezmení.
  *Stav (2026-12-09):* `TurnAssembler` skladá ťah z `assistant`, `tool_result`, značky prerušenia a `turn_duration`;
  účtovné záznamy (`api-request`…, zapisujú sa aj o pol hodiny neskôr) koniec neposúvajú. Pod promptom riadok
  `> 14:03 – 14:41 · 38 min`: koniec = posledný záznam ťahu, trvanie = `turn_duration` (nepočíta čakanie na človeka –
  schválenie plánu, otázku), inak rozdiel časov. Značky: *prerušené*; *nedokončené* (ďalší prompt prišiel bez konca
  ťahu, alebo transkript v ťahu končí – vtedy „14:03 – … · nedokončené“ bez konca, aby sa poznámka počas práce
  neprepisovala pri každom importe); prompt napísaný počas práce (`promptSource: queued`) ťah neoznačuje. Slová sú
  v jazyku aplikácie (sk/en). Existujúce poznámky sa po aktualizácii raz prepíšu (pečiatka tvaru v `meta`); poznámku,
  ktorú používateľ odstránil, prepis nevráti. Demo dáta majú dokončené ťahy. Overené: testy (786 prešlo), build riešenia,
  `smoke-linux.sh` 28/28; na 580 skutočných ťahoch tohto projektu 523 dokončených, 8 prerušených, 3 pokračujúce,
  1 otvorený, 45 bez práce (lokálne príkazy). Windows aplikácia má tú istú logiku (spoločný `AppHost`), spustená
  nebola.
- ✅ **M13-02 – 🟡 Stopa činnosti z nástrojov.** Počítané fakty z `tool_use`: upravené súbory (`Edit`/`Write`,
  mená), spustené príkazy podľa `Bash.description`, behy testov, commity so správou (`git commit`), podagenti,
  web. Bez LLM.
  *Stav (2026-12-09):* krátky zoznam v citáte pod riadkom času (rozhodnutie autora 2026-12-09):
  `> - súbory (2): …`, `> - príkazy (12): … +8`, `> - testy: 2×`, `> - commit: <prvý riadok správy>`,
  `> - podagenti (1): …`, `> - web: 2×`. Mien súborov najviac 6, príkazov 4, commitov 3, podagentov 3; zvyšok ako
  počet. Príkaz bez `description` = prvý riadok príkazu (najviac 80 znakov). Commit sa číta z `-m "…"` aj z
  here-dokumentu; testy podľa bežných spúšťačov (`dotnet test`, `gradlew … test`, `pytest`, `npm test`, `cargo test`…).
  Volanie zapísané dvakrát (rovnaké `id`) sa počíta raz. Čítanie a hľadanie stopu nenechávajú. Otvorený ťah stopu
  nemá (poznámka by sa prepisovala pri každom volaní). Filter citlivých údajov platí aj tu; výstupy nástrojov sa
  nečítajú. Úpravy súborov cez shell (`python`, `sed`) sa medzi súbory nedostanú – sú len medzi príkazmi.
  *Zmena tvaru (autor, 2026-12-09):* počty sú v prvom riadku za časom (`· súbory 2 · príkazy 12 · testy 2 ·
  commit 1 · podagenti 1 · web 2` – slovo pred číslom, aby nebolo treba skloňovať), zoznam pod ním nesie už len
  mená; stopa a odpoveď sú jeden citát, oddelené prázdnym riadkom citátu. Zložený citát tak ukazuje riadok času
  s počtami a prvé dve položky zoznamu, odpoveď je celá až po otvorení. Android kreslí citát sám (čiara, bežné
  medzery odsekov) – knižnica kreslila prázdny riadok citátu ako veľkú medzeru.
- ✅ **M13-03 – 🟡 Claudova záverečná odpoveď.** Posledný text ťahu (`stop_reason: end_turn`) pod promptom;
  voliteľné v Nastavenia → Claude Code (obe aplikácie).
  *Stav (2026-12-09):* celá odpoveď (rozhodnutie autora) ako vlastný citát pod stopou – editor ju zloží na prvé tri
  riadky (M13-08). Odpoveď = text poslednej správy dokončeného ťahu; reči pred volaním nástroja k nej nepatria,
  prerušený a nedokončený ťah odpoveď nemá. Prepínač „Importovať Claudovu záverečnú odpoveď“ (predvolene zapnutý);
  zmena poznámky raz prepíše. Na 57 skutočných transkriptoch má odpoveď všetkých 998 dokončených ťahov, priemer
  15 riadkov, najviac 81. Demo dáta majú úpravu súboru, príkaz a dlhšiu odpoveď. Overené: testy (810 prešlo), build
  riešenia, `smoke-linux.sh` 28/28, obrázok poznámky v editore macOS/Linux; nastavenia Windows aplikácie nespustené.
- ✅ **M13-04 – ⚪ Zhrnutie po `/compact`.** Pôvodne „hotové súhrny z Claude Code“ (názov sedenia, `away_summary`,
  zhrnutie po `/compact`). Rozhodnutia autora (2026-12-10): názov sedenia je samostatný bod (M13-10),
  `away_summary` sa neimportuje, zhrnutie po zhustení kontextu sa importuje **celé**.
  *Stav (2026-12-10):* pod promptom `/compact` (pri automatickom zhustení pod promptom, pri ktorom nastalo) vlastný
  citát `> kontext zhustený (ručne|automaticky)` a za prázdnym riadkom citátu celé zhrnutie – editor ho zloží.
  Z textu je odrezaný rámec pre model: úvodná veta, `<system-reminder>`, `Summary:` a záverečné pokyny s cestou
  k transkriptu; neznámy tvar ostáva celý. Claude Code píše zhrnutie *pred* záznam príkazu `/compact`, preto čaká
  na nasledujúci prompt. Novšie verzie zapisujú lomkový príkaz dvakrát (ako napísaný aj ako záznam príkazu,
  v tom istom okamihu) – importuje sa raz (týkalo sa každého príkazu, nielen `/compact`). Prepínač v Nastavenia →
  Claude Code (obe aplikácie), filter citlivých údajov platí. Na 57 skutočných transkriptoch: 24 zhustení
  (23 ručných pod `/compact`, 1 automatické), priemer 16 tisíc znakov, rámec nikde neostal, kontrola formátu nič
  nehlási. Overené: testy, build, `smoke-linux.sh`; nastavenia Windows aplikácie nespustené.
- ⬜ **M13-05 – ⚪ LLM zhrnutie sedenia alebo dňa.** Vlastné zhrnutie modelom nad stopou z M13-01 až 03;
  nadväzuje na M9-09. *Otvorené:* model (API kľúč alebo lokálny), cena, nedeterministický výsledok vs. M7-04.
- ⬜ **M13-06 – ⚪ Zápis v reálnom čase cez hooky.** `Stop`/`PostToolUse` popri `UserPromptSubmit` z M7-08 –
  nezávislé od formátu transkriptu; vyžaduje inštaláciu hookov a CLI.
- ✅ **M13-07 – 🟡 Kontrola čítania transkriptu.** Formát je interný; keď sa zmení, import potichu prestane niečo
  vidieť. Import má poznať, že transkriptu nerozumie, a napísať to do poznámky aj s verziou Claude Code z transkriptu
  – podnet na opravu alebo novú verziu. Bez falošných poplachov na starých a krátkych sedeniach. (Podnet autora
  2026-12-09.)
  *Stav (2026-12-09):* `TranscriptHealth` počíta pri čítaní a hlási tri veci: záznamy `user`/`assistant` bez času
  alebo správy (≥ 3 a aspoň pätina), odpovede bez jediného promptu (≥ 3 odpovede), ťahy bez konca (≥ 3 za sebou
  nasledujúce a žiadny dokončený). Pod hlavičkou poznámky potom riadok `> ⚠ Import tomuto transkriptu nerozumie
  (Claude Code 2.4.0): nenašiel sa koniec ťahu. …` (sk/en), v logu varovanie, v `SyncResult.NotUnderstood` počet.
  Čo sa prečítať dalo, importuje sa ďalej. Testy: premenované `stop_reason`, `timestamp`, `type: user`; krátke
  a nedokončené sedenia bez poplachu; 57 skutočných transkriptov (verzie 2.1.300 – 2.1.339) bez hlásenia.
  *Otvorené:* keď sa nenájde žiadny prompt, poznámka nevznikne a hlásenie je len v logu – chýba oznam v aplikácii
  (obe; vzor: upozornenie na `cleanupPeriodDays`). S M13-02/03 pribudol štvrtý príznak: odpovede bez čitateľného
  obsahu (≥ 5 odpovedí bez jediného známeho bloku, alebo ≥ 3 dokončené ťahy bez textu odpovede). Premenovanie
  nástroja (`Edit`, `Bash`) alebo jeho polí kontrola nepozná – stopa by len schudla.
  *Oznam v aplikácii (2026-12-10):* transkripty, ktorým import nerozumie, si pamätá pri stave importu
  (`claude_sync_problems`) – nezmenený transkript sa znova nečíta a oznam musí ostať aj po reštarte. `SyncResult`
  nesie ich počet a najnovšiu verziu Claude Code; oba editory ukážu oznam „Import z Claude Code nerozumie niektorým
  transkriptom“ (aj keď nevznikla žiadna poznámka). Zavretý sa vráti, až keď sa počet zmení; zmizne, keď im import
  po aktualizácii rozumie alebo ich Claude Code zmaže. Testy importu a view modelu; macOS/Linux pozreté na obrázku,
  Windows nespustené.
- ✅ **M13-08 – 🟡 Skladací blok v editore.** Markdown prvok, ktorý ukáže prvé tri riadky textu a zvyšok až po
  rozkliknutí – pre záverečnú odpoveď (M13-03) a stopu (M13-02). (Podnet autora 2026-12-09; syntax: dlhý citát `>`
  skladaný len zobrazením, ADR 0019.)
  *Stav (2026-12-09):* citát s aspoň 5 riadkami ukáže prvé 3 a riadok „Zobraziť všetko (+N)“; otvorí ho klik, na
  desktope aj kurzor v skrytej časti (hľadanie, písanie). Pravidlo `QuoteFold` (C#) / `QuoteFolds.kt` nad spoločnými
  vektormi `testdata/quote-folds.json`. macOS/Linux: overené na obrázkoch (zložené, otvorené), `smoke-linux.sh`.
  Android: test ťuknutia na odkaz (Robolectric), snímka `quote-folded`. Windows: napísané podľa vzoru tabuliek,
  prekladá sa, **nespustené** – overiť: klik na riadok, šípky cez zložený citát, hľadanie textu v skrytej časti,
  poznámka končiaca citátom.
  *Doplnené 2026-12-09 (pripomienky autora po vyskúšaní):* citát má zvislú čiaru vo vnútri stĺpca čísel pri jeho pravom okraji (predtým
  ho vo formátovanom režime odlišovala len kurzíva); tabuľka v citáte je mriežka (desktop aj Android) a zloženie ju
  nikdy nepretne; otvorený citát sa dá zložiť späť („Zobraziť menej“). Overené: macOS/Linux na obrázkoch, Android
  testom ťuknutia tam aj späť a snímkou; Windows znova len preložené – overiť aj „Zobraziť menej“ a čiaru pri
  zalomenom riadku.
  Autor potvrdil na Windows (2026-12-10).
- ✅ **M13-09 – 🟢 Prompty napísané počas práce chýbali.** Správa odoslaná, kým Claude pracuje, je v transkripte ako
  `attachment` typu `queued_command` (`commandMode: prompt`, `origin.kind: human`), nie ako `user` – M7-02 ju
  neimportoval. Tie isté záznamy nesú aj `task-notification` – tie nie.
  *Stav (2026-12-09):* importuje sa s časom napísania (`attachment.timestamp`); ťah pred ňou ostáva bez značky
  (pokračuje). Test; na skutočných transkriptoch pribudlo ~100 promptov, žiadny dvakrát. Existujúce poznámky sa
  doplnia pri jednorazovom prepise (spolu s M13-01).
- 🟨 **M13-11 – Otvorená poznámka sa po importe obnoví a drží miesto.** Otvorená `ClaudeCode_HHmm.md` ostávala
  po importe stará, kým sa neprepla inam a späť: import zapisuje cez engine (udalosť `Local`), editor bral len
  zmeny zvonku. Editor teraz pri zápise aplikácie porovná hash súboru (`CheckDiskAsync`) – vlastné uloženie nič
  nespustí. Poznámka načítaná znova drží posun, kurzor a rozbalené citáty (`LoadRequest.KeepView`, oba editory) a
  stavový riadok na 4 s povie „Načítaná novšia verzia“. ADR 0020. Testy `ExternalChangeTests`; Desktop overený
  pod Xvfb (posun aj rozbalený citát po prepísaní ostali). **Otvorené:** overiť vo Windows aplikácii.
- 🟨 **M13-13 – 🟡 Pokračovanie sedenia v novom transkripte sa importuje raz.** Keď Claude Code pokračuje
  v sedení v novom súbore, nový transkript si nesie **celú históriu starého pod novým ID sedenia** (tie isté
  `uuid`; videné 2026-11-22: dva transkripty WolfMark so 766 zo 769 spoločnými záznamami, pri WolfDeck tri kópie).
  Import bral každý súbor ako sedenie, takže ten istý prompt skončil vo dvoch-troch poznámkach `ClaudeCode_HHmm.md`.
  **Pravidlo:** prompt, ktorý už má poznámka iného sedenia toho dňa (tá istá minúta, ten istý text), sa znova
  neimportuje. Rozhodujú poznámky na disku, nie index – funguje po zmazaní `index.db` aj pre poznámky, ktorých
  transkript už Claude Code zmazal. Ak tento transkript vie o ťahu viac (starší často končí uprostred ťahu, ktorý
  novší dokončil – `SessionTurn.Completeness`), prompt ostane tu a poznámka druhého sedenia sa spraví znova bez
  neho (ak jeho transkript ešte existuje). Poznámka, v ktorej neostane ani jeden prompt, ide **do koša**
  (`.wolfmark/trash`, dá sa obnoviť) – nikdy sa nemaže. `RenderVersion` 7: po aktualizácii sa všetko raz prejde a
  existujúce duplicity sa upracú. Logika: `ClaudeCodeSync.WithoutPromptsOfOtherNotesAsync`,
  `OtherSessionNotesAsync`, `RemoveSessionNoteAsync`.
  *AK:* sedenie pokračované v novom súbore dá pre každý prompt jednu poznámku; opakovaný import nič nezmení.
  *Stav (2026-12-15):* testy `ContinuedSessionTests` (pokračovanie, oba súbory od začiatku, ťah dokončený v novšom,
  upratanie existujúcich duplicít s košom, `/compact`, tie isté slová v inej minúte); 933 testov prešlo. Na kópii
  autorových transkriptov (61 súborov, 1 256 promptov): po importe starou verziou 152 poznámok, po novej 143 – 9
  úplných duplikátov v koši, žiadny prompt vo dvoch poznámkach, druhý beh bez zmeny. **Na Windows nad skutočnými
  poznámkami nevyskúšané.** Známe: ak používateľ poznámku staršieho sedenia zmazal, pokračovanie pri ďalšej zmene
  jej prompty dovezie pod svojím menom; ten istý prompt napísaný dvakrát v tej istej minúte v jednom sedení
  ostáva dvakrát (sú to dva prompty). Stránka dňa si svoje obídenie (ADR 0022) necháva pre poznámky, ktorých
  transkripty už neexistujú.
- ✅ **M13-12 – Najnovšie sedenia prvé a ľahká kontrola živých sedení.** Autor (2026-12-10): najnovšie sedenia
  majú prednosť a posledných pár sa má sledovať častejšie – bez prechádzania všetkých súborov.
  *Stav:* celý prechod (`ClaudeCodeSync.SyncAsync`) radí transkripty od najnovšieho – pri prvom importe a pri
  jednorazovom prepise po zmene tvaru je aktuálne sedenie prvé. Medzi dvoma prechodmi beží každú minútu
  `SyncLiveAsync` (`ClaudeCodeSyncScheduler.LiveInterval`): pozrie najviac 5 transkriptov zmenených za posledných
  30 min (`LiveFiles`, `LiveWindow`), tie, ktoré pomenoval watcher (`Touch` – aj staré sedenie, v ktorom sa
  pokračuje), a priečinky projektov, ktorým sa zmenil čas (nové sedenie = nový súbor); nič iné nevymenúva ani
  nečíta. Watcher budí túto kontrolu, nie celý prechod; „Synchronizovať teraz“ a nastavený interval ostávajú
  celým prechodom. Kontrola, ktorá nič nenašla, sa neoznamuje (stavový riadok sa nemení). Bez watchera staré
  sedenie, v ktorom sa pokračuje, počká na celý prechod – ako doteraz. Zvlášť rozvrh pre staré sedenia sa
  nerobí: kontrola nezmeneného transkriptu je len porovnanie veľkosti a času.
  *Overené:* `LiveSyncTests`, `SyncSchedulerTests`; nad 57 skutočnými transkriptmi celý prechod 29 s, ďalší
  0,8 s (jeden zmenený), kontrola bez zmien 30 ms. Na Windows nespustené (čas zmeny priečinka pri novom súbore
  overí test v CI).
  *Známe (2026-12-14):* test `SyncSchedulerTests.Between_two_whole_passes_the_live_sessions_are_looked_at_every_minute`
  je nestabilný – pri príprave vydania 0.12.0 spadol 2× zo 4 behov na 10-sekundovom limite (čakanie na počet
  časovačov falošných hodín sa zrejme minie s tým, kedy plánovač časovač vytvorí). Kód plánovača sa v 0.12.0
  nemenil. **Otvorené:** spevniť test (alebo nájsť preteky v plánovači).
  Pri príprave 0.13.0 (2026-12-15) padali striedavo aj ďalšie testy tej triedy (`Runs_at_start_and_after_each_interval`)
  a raz za deň po jednom teste z `WolfMark.Presentation.Tests` (`OpenTasksTests`, `CalendarModeTests`, `WeekStripTests` –
  „Destination array was not long enough“, zrejme zdieľaný stav medzi súbežnými triedami testov); v opakovaní prešli.
  Pri príprave 0.14.0 (2026-12-18 až 20) spadol raz ten istý test plánovača (v troch opakovaniach prešiel 2×) a raz
  `DayPageTests.The_page_shows_the_day_as_a_timeline_of_notes_turns_and_later_changes` z `WolfMark.Presentation.Tests`
  (tri opakovania prešli).
- ⬜ **M13-10 – ⚪ Názov sedenia v titulku poznámky.** *Treba premyslieť – zatiaľ sa nerobí* (autor, 2026-12-10).
  Zámer: titulok ostáva meno projektu a len sa rozšíri o názov sedenia (`# WolfMark – Projekt a backlog 13`), aby
  sa sedenia jedného projektu dali v histórii rozlíšiť.
  *Zistenia (transkripty tohto stroja, 2026-12-10):*
  - Názov je záznam `{"type":"ai-title","aiTitle":"…","sessionId":"…"}` – bez času, zapisuje sa opakovane
    (v tomto projekte vyše 2000 záznamov) a **počas sedenia sa mení**: v dlhom sedení až 12 rôznych názvov.
    `custom-title` (názov zadaný používateľom) sa tu nevyskytuje ani raz – tvar jeho poľa nie je overený.
  - Titulok poznámky je dnes **kľúčom počtov podľa projektu v týždennom páse**: `CalendarService.GetWeekTopicsAsync`
    zoskupuje Claude poznámky podľa `n.title`. Rozšírený titulok by z každého sedenia spravil vlastný „projekt“.
    Inde sa titulok ako projekt nepoužíva; história a kalendár ho len zobrazujú.
  *Otvorené:*
  - projekt oddeliť od titulku (stĺpec v indexe = zmena schémy a prestavba indexu vrátane embeddingov), alebo
    zoskupovať podľa časti titulku pred oddeľovačom (bez zmeny schémy, ale krehké);
  - ktorý z meniacich sa názvov platí – posledný v transkripte, alebo ten, čo platil na konci dňa danej poznámky
    (sedenie cez viac dní má poznámku na každý deň);
  - titulok by sa počas bežiaceho sedenia menil (poznámka sa prepíše, názov v histórii „skáče“);
  - či nestačí názov ako riadok pod titulkom namiesto v ňom.
