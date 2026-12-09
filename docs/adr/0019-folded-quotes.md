# ADR 0019 – Dlhý citát sa skladá len zobrazením

- Stav: prijaté (2026-12-09)
- Súvisí: M13-08, M13-02, M13-03; ADR 0007 (editor), ADR 0018 (Android)

## Kontext
Import z Claude Code píše pod prompt stopu práce a Claudovu odpoveď (M13). Odpoveď má aj desiatky riadkov; poznámka
dňa by sa v nich stratila. Treba prvok, ktorý ukáže začiatok a zvyšok až na požiadanie.

Zvažované:
- `<details>`/`<summary>` – skladá ho aj GitHub, ale je to HTML v poznámke, lexer ho nepozná (dvakrát: C#, Kotlin)
  a v RAW režime aj v inom editore sú to značky navyše.
- Vlastná značka (napr. `> [!fold]`) – súbor prestáva byť obyčajný Markdown.
- **Dlhý citát `>`** – súbor ostáva čistý Markdown, import citáty píše už od M13-01, skladanie je vec zobrazenia.

## Rozhodnutie
Citát (súvislé riadky, ktoré lexer berie ako citát) sa vo formátovanom zobrazení zloží, ak má aspoň 5 riadkov: prvé
3 ostávajú, namiesto ostatných je jeden riadok „Zobraziť všetko (+N)“. Menej než 2 skryté riadky sa neskladajú.
Počítajú sa riadky zdroja, nie zalomené riadky na obrazovke – pravidlo je rovnaké na každej šírke a dá sa testovať.

- Pravidlo je v jadre dvakrát: `QuoteFold` (C#) a `QuoteFolds.kt`; drží ich `testdata/quote-folds.json`.
- **Tabuľka sa nepretína:** ak by hranica padla do tabuľky, skryje sa tabuľka celá (ukážu sa len riadky pred ňou);
  ak citát tabuľkou začína, ukáže sa celá. (Doplnené 2026-12-09 – z preťatej tabuľky ostávala surová hlavička.)
- Stav „otvorené“ sa nikam neukladá: platí, kým je poznámka otvorená. Otvorený citát má pod posledným riadkom
  „Zobraziť menej“, ktoré ho zloží späť (doplnené 2026-12-09 na podnet autora). Pohľad sa pritom posunie tak, aby
  „Zobraziť všetko“ prišlo pod ukazovateľ, kde sa kliklo (desktop); telefón sa vráti na miesto, kde bol pri otvorení.
- **Citát má zvislú čiaru** (formátovaný režim skrýva `>`): na desktope vo vnútri stĺpca s číslami riadkov, pri jeho
  pravom okraji, mimo čísel a značky zalomenia; cez všetky riadky, ktoré citát zaberá.
- **Tabuľka môže stáť v citáte** (`> | a | b |`): značky citátu sú predpona riadku, nie súčasť prvej bunky
  (`MarkdownTable.QuotePrefix`, `TableColumns.withoutQuote`).
- **Windows** (`MarkdownEditor.Folds.cs`): skryté riadky majú nulovú výšku ako riadky pod mriežkou tabuľky; prvý
  skrytý riadok nesie riadok na otvorenie. Otvára klik naň, alebo kurzor/výber v skrytých riadkoch (hľadanie,
  písanie, šípka vpravo na konci tretieho riadku). Šípky hore/dole zložený citát prekročia; klik ani ťahanie doň
  nepadne.
- **macOS/Linux** (`QuoteFoldGenerator`): skryté riadky sú jeden prvok AvaloniaEdit, ostatné zbalené cez
  `CollapseLines` – ako mriežka tabuľky.
- **Android**: renderer dostane text, v ktorom je zo zloženého citátu len začiatok a pod ním odkaz
  `wolfmark-fold:<riadok>` ako vlastný odsek (nie riadok citátu – ten by potreboval prázdny riadok `>`, ktorý
  knižnica kreslí s veľkou medzerou); ťuknutie citát otvorí alebo zloží (`QuoteFolds.collapse`, vlastný
  `UriHandler`). Renderer zmenený text rozloží odznova a stránka na chvíľu spadne na začiatok – po rozložení sa
  vráti na miesto.
- V RAW režime sa neskladá nič.

## Dôsledky
- Platí pre každý dlhý citát, nielen v importoch – aj v poznámke, ktorú používateľ píše. Pri písaní sa citát otvorí,
  len čo sa kurzor dostane do skrytej časti.
- Android: prázdne riadky citátu (`>`) kreslí knižnica s veľkou medzerou – vlastnosť rendereru, nie skladania.
