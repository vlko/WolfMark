# ADR 0023 – Editor pre UI Automation: čítačky obrazovky a testy

- Stav: navrhnuté (2026-12-17) – vo vetve `m4-12-editor-accessibility`, na Windows overené čiastočne (Merania);
  o zlúčení rozhodne autor
- Backlog: M4-12
- Súvisí: ADR 0007 (kreslený editor), ADR 0011 (čas štartu), ADR 0014 (zmeny zvonka)

## Kontext
Editor sa kreslí cez Win2D (ADR 0007). Pre Windows je to obrázok: Narrator ani NVDA neprečítajú text, kurzor ani
výber, a text nevidí ani nič iné, čo stojí na UI Automation (UIA) – lupa sledujúca kurzor, hlasové ovládanie,
**automatizované testy**. Smoke test preto doteraz písanie do editora nesimuloval („Typing into the editor is not
simulated“) a to, čo editor ukazuje, vedel overiť len nepriamo z logu.

Položka je v MVP míľniku od v0.3.1 ako známe obmedzenie. Pre autora osobne čítačka cenu nemá; cenu má druhý
úžitok – editor, ktorý sa dá zvonka prečítať a napísať doň.

## Rozhodnutie
Editor ponúka UIA vzory **Text** (čítanie, pohyb, výber, obdĺžniky) a **Value** (celý text, klient ho smie
nastaviť). Kód: `src/WolfMark.Editor/MarkdownEditor.Automation.cs`, logika jednotiek textu
`src/WolfMark.Core/Markdown/TextUnits.cs` (bez WinUI, s testami).

- **Čo je text: text súboru, v oboch režimoch.** Offsety UIA sú offsety `MarkdownDocumentModel`. Vo FORMÁTe
  čítačka povie aj značky (`**`, `[text](url)`), ktoré na obrazovke nevidno. Dôvody: je to pravda o tom, čo sa
  upravuje; offsety sedia s výberom, hľadaním a úpravami bez prekladu; na čítanie a pohyb netreba layout; test
  porovná text editora so súborom znak po znaku. Čítať „to, čo vidno“ by znamenalo `LinePresentation` pre každý
  riadok, cez ktorý klient prejde – layout celého dokumentu na požiadanie klienta.
- **Jednotky:** znak (surrogátový pár je jeden, koniec riadku je znak), slovo (s medzerami za ním; interpunkcia je
  vlastné slovo; riadok začína slovo), riadok = **riadok súboru**, dokument. Formát → slovo, odsek → riadok,
  strana → dokument (pravidlo UIA: neznáma jednotka je najbližšia väčšia). Riadok nie je vizuálny riadok zalomeného
  odseku – ten by potreboval layout.
- **Obdĺžniky len z toho, čo je na obrazovke.** `GetBoundingRectangles` prejde riadky vo výreze a použije ich
  existujúce layouty; riadky mimo výrezu nevracia a nerozkladá. Obrázok a tabuľka kreslená ako mriežka dajú rámček
  riadku. Prázdny rozsah (kurzor) dá jeden úzky obdĺžnik.
- **Štýly:** nadpisy 1–3, citát a zoznamy ako `StyleId` – čítačka vie povedať „nadpis úrovne 2“. Iné atribúty
  (písmo, farba) editor nevracia.
- **Fokus má obal plátna.** `CanvasVirtualControl` je zapečatená trieda Win2D a nevie povedať, čím je. Okolo nej je
  `EditorSurface` (`UserControl`): drží klávesnicový fokus, dostáva klávesy a vracia peer. Fokusovaný prvok je tak
  ten, ktorý má Text pattern – čítačka idúca za fokusom pristane na texte. **Toto je jediná zmena, ktorá sa týka aj
  používateľa bez čítačky:** klávesnica a fokus už nejdú na plátno, ale na jeho obal (myš ostáva na plátne).
- **Value pattern = písanie pre testy.** `SetValue` nahradí celý text ako jeden krok späť cez tú istú cestu ako
  písanie (`ApplyEdit` → `TextEdited` → autosave); poznámka len na čítanie ho odmietne.
- **Identita:** `AutomationId` (`AutomationIds`: `NoteEditor`, `QuickNoteEditor`, `ExternalNoteEditor`,
  `DayPageEditor`) rovnaké vo všetkých jazykoch, meno „Text poznámky“ / „Note text“ z reťazcov. Desktop (Avalonia)
  dostal tie isté id a meno na textovej ploche AvaloniaEditu; čo čítačka prečíta vnútri, je vec AvaloniaEditu
  a tento ADR to nerieši.

## Výkon – ako je to postavené
Zásada: **kto UIA nepoužíva, neplatí nič merateľné; kto ho používa, neplatí viac, než si vypýta.**

| Kedy | Čo sa deje | Cena |
|---|---|---|
| Vytvorenie editora | jeden `UserControl` navyše, dve vlastnosti (`AutomationId`, `Name`) | raz na editor; pri štarte nemerateľné (Merania) |
| Kláves, žiadny klient | `NotifyAutomation`: peer neexistuje → návrat | jedno porovnanie s `null` |
| Kláves, klient bez odberu udalostí | `AutomationPeer.ListenerExists` ×2 | dve volania WinRT, bez udalosti |
| Kláves, klient počúva | `RaiseAutomationEvent` (text, výber) | fáza `AutomationEvent` v `--trace-editor` |
| Otázka klienta | odpoveď z modelu, obdĺžniky z layoutov vo výreze | fáza `AutomationQuery`, na UI vlákne |

- Peer vzniká až vtedy, keď sa naň UIA prvý raz opýta (`OnCreateAutomationPeer`).
- Udalosť výberu sa posiela len pri skutočnej zmene kurzora alebo kotvy, nie pri každom `AfterChange`.
- Otázky klienta bežia na UI vlákne (tak XAML volá peery) – medzi klávesmi, nie namiesto nich. Najhoršia otázka,
  akú klient vie položiť („posuň sa o všetky znaky“), prejde model bez alokácií a bez layoutu.
- `Value` a `DocumentRange.GetText(-1)` vracajú celý text: reťazec, ktorý model drží v cache do ďalšej úpravy;
  kópiu cez hranicu procesu platí klient, ktorý si ho vypýtal.

## Merania

### Jednotky textu (Linux, BenchmarkDotNet, `TextUnitsBenchmarks`)
i9-13900H, .NET 11.0.0, ShortRun; poznámka s 500 a 5 000 riadkami (~40 k a ~400 k znakov). Nič nealokuje.

| Otázka klienta | 500 riadkov | 5 000 riadkov |
|---|---:|---:|
| ďalšie slovo (`NextWord`) | 0,10 µs | 0,11 µs |
| ďalší riadok (`NextLine`) | 0,08 µs | 0,10 µs |
| cez celú poznámku po znakoch (`AllCharacters`) | 71 µs | 706 µs |
| cez celú poznámku po slovách (`AllWords`) | 70 µs | 716 µs |
| cez celú poznámku po riadkoch (`AllLines`) | 0,8 µs | 7,9 µs |

Bežná otázka čítačky (ďalšie slovo, ďalší riadok) nezávisí od dĺžky poznámky. Najhoršia možná otázka stojí na
5 000 riadkoch 0,7 ms – menej než dvadsatina snímky.

Pre porovnanie `TypeOneCharacter` (model pri jednom klávese) z toho istého behu: 1,4 µs (500 riadkov)
a 13 µs (5 000 riadkov).

### Čo treba zmerať na Windows (nedá sa z WSL)
1. **Štart** – `main` proti vetve, ten istý stroj, AOT publish oboch:
   `pwsh tools/smoke-windows.ps1 -PublishDir publish/win-x64 -Checks startup` (medián z 3 teplých štartov).
2. **Písanie** – `pwsh tools/smoke-windows.ps1 -PublishDir publish/win-x64 -Checks editorperf`: 200 skutočných
   klávesov do poznámky s 5 000 riadkami, raz bez klienta a raz s klientom, ktorý počúva udalosti a po každom
   klávese sa pýta na text a obdĺžnik pri kurzore. Vypíše kláves → snímka (p50/p95/max) pre oba behy, čas udalostí
   a čas odpovedí. Zlyhá, ak je medián s klientom o viac než `-AutomationBudgetMs` (8 ms, pol snímky) horší.
   Počas behu nepísať – klávesy idú do okna aplikácie (a len kým je vpredu).
3. **Funkcia** – `-Checks editor` (beží aj predvolene a v CI): nájdenie podľa id, text = súbor, pohyb po riadkoch,
   výber, obdĺžniky vnútri editora, `SetValue` → autosave, udalosti.
4. **Narrator** – naživo: či fokus do editora ohlási text poznámky ako upraviteľné pole, či šípky čítajú
   znak/slovo/riadok, či sa ozýva písanie a či povie nadpis.

### Windows, 2026-12-17 (stroj autora, win-x64 AOT publish vetvy)
- **Funkcia** (`-Checks editor`): nájdený ako `ControlType.Edit` „Note text“ s fokusom, text = súbor, pohyb po
  riadkoch, výber, obdĺžnik textu vnútri editora, `SetValue` uložený autosave, počúvajúci klient dostal udalosti,
  čistý log (9/9).
- **Štart** (`-Checks startup`, rozpočet 600 ms): obal plátna **nestojí nič merateľné**. Striedavo v jednom behu,
  15 štartov na variant (`-StartupExperiment no-editor-surface -StartupRuns 15`): medián **435 ms** s obalom,
  **432 ms** bez neho (plátno drží fokus samo, bez peera); žiadny krok značiek štartu sa nelíši o viac než 3 ms.
  Build proti buildu vyšla vetva najprv horšie (medián 450 vs 422 ms na `main`, po 9 štartoch v rôznom čase) – tri
  štarty na beh sa pritom líšili až o 60 ms, takže to bol šum merania, nie vetva. Poučenie: dva varianty porovnávať
  len striedavo a s `-StartupRuns 15`; skript pred ukončením aplikácie čaká na značky štartu.
- **Písanie** (`-Checks editorperf`, 200 klávesov, 5 000 riadkov; klient počúva udalosti textu a výberu a po každom
  klávese sa pýta na text a obdĺžnik pri kurzore):

| | bez klienta | s klientom |
|---|---:|---:|
| kláves → snímka p50 / p95 / max | 4,67 / 10,3 / 19,97 ms | 5,11 / 10,15 / 11,46 ms |
| úprava (model, layout, v nej aj udalosti) p50 / p95 / max | 1,19 / 1,38 / 1,51 ms | 1,59 / 1,91 / 2,39 ms |
| udalosti pre klienta (2 na kláves, prijatých 400) | žiadne | p50 0,45 / p95 0,56 / max 0,94 ms |
| odpovede klientovi na UI vlákne (761 otázok) | žiadne | p50 0,01 / p95 0,18 / max 0,49 ms |

  **Bez klienta:** editor nezaznamenal žiadnu udalosť ani otázku – cesta klávesu je tá istá ako pred zmenou.
  **S počúvajúcim klientom:** kláves stojí o ~0,45 ms viac (medián kláves → snímka +0,44 ms, rozpočet 8 ms); p95 sa
  nepohlo. Celá cena je `RaiseAutomationEvent` ×2; otázky klienta sú zanedbateľné.
  Prvý beh toho dňa bol s klientom, ktorý sa len pýtal (poslucháč sa neskompiloval): 4,58 vs 4,59 ms – klient bez
  odberu udalostí nestojí nič merateľné.

## Čo sa môže ukázať na Windows inak
Prvé dve položky sa 2026-12-17 potvrdili (obdĺžnik textu 1518,958 99×19 vnútri editora 1463,946 756×120; AOT
build beží), tretia ostáva.
- **Súradnice.** `GetBoundingRectangles` a `RangeFromPoint` rátajú so súradnicami obsahu okna (ako
  `GetBoundingRectangleCore`); ak ich XAML neprevádza na obrazovku sám, obdĺžniky budú posunuté – kontrola
  „rectangles of the text are inside the editor“ to ukáže.
- **Native AOT.** Peer a rozsah implementujú rozhrania WinRT (`ITextProvider`, `ITextRangeProvider`,
  `IValueProvider`). Zostavenie s AOT a trim analyzátormi je bez varovaní; AOT publish a beh sa dajú overiť len na
  Windows (CI).
- **Klávesnica cez obal.** Písanie, IME, mŕtve klávesy, AltGr a Tab treba prejsť ručne – cesta je tá istá, zmenil sa
  prvok, ktorý udalosti dostáva.

## Zvažované
- **Fokus nechať na plátne** a peer zavesiť na `MarkdownEditor`: žiadna zmena vstupu, ale fokusovaný prvok by nebol
  ten s textom a čo čítačka ohlási, by záviselo od toho, ako XAML hľadá peer nad prvkom bez neho. Zamietnuté.
- **Čítať zobrazený text** (bez značiek): prirodzenejšie na počúvanie, drahšie a s prekladom offsetov. Dá sa doplniť
  ako voľba, ak to niekto bude potrebovať.
- **Vizuálne riadky** pre jednotku Line: potrebujú layout riadkov mimo výrezu. Zamietnuté kvôli výkonu.
- **Vlastný testovací kanál** (pipe, príkazový riadok) namiesto UIA pre smoke testy: menej kódu, ale len pre testy;
  UIA dáva testy aj čítačky jedným rozhraním a testuje to, čo používa skutočný klient.
