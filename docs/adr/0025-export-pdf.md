# ADR 0025 – Export do PDF: stránka dňa a jedna poznámka

- Stav: prijaté (2026-12-18, rozhodnutia autora), vo vetve `m9-06-export-pdf`; overené na Linuxe (testy, build, smoke Desktopu) a autorom na Windows (2026-12-19)
- Backlog: M9-06
- Súvisí: ADR 0022 (stránka dňa), ADR 0019 (skladané citáty), ADR 0006 (veľkosť buildu), ADR 0005 (Avalonia)

## Kontext
SPEC §7 chce „export dňa/týždňa/tagu do jedného `.md` alebo PDF“. Autor rozsah zúžil: **PDF sa robí z dvoch miest** –
zo **stránky dňa** (jediné miesto, kde majú zmysel aj ťahy Claude Code) a z **jednej poznámky** cez pravý klik
v histórii. Týždeň a tag do `.md` sa **nerobia**: súbory `.md` sú na disku tak či tak.

Knižnica na PDF, ktorá by bola overene čistá pod Native AOT a rovnaká pre WinUI aj Avaloniu, nie je: Skia (PDF backend)
je len v Desktope a Windows aplikáciu by zväčšila asi o 9 MB; tlač cez „Microsoft Print to PDF“ je len na Windows,
potrebuje dialóg tlače a dala by dva rôzne výstupy.

## Rozhodnutie
- **Vlastný zapisovač PDF v `WolfMark.Core/Pdf`**, bez závislostí a bez reflexie, s unit testami; rovnaké bajty na
  každom systéme (čas vzniku je parameter).
  - `TrueTypeFont` číta z TTF to, čo PDF potrebuje (`cmap` 4/12, `hmtx`, metriky).
  - `PdfDocument`/`PdfPage`: text ako Type0/CIDFontType2 (Identity-H) s `ToUnicode` – dá sa hľadať a kopírovať;
    čiary, obdĺžniky, kruhy, obrázky, odkazy na web ako anotácie. Prúdy sú stlačené (`ZLibStream`).
  - `PdfImage`: JPEG ide dnu tak, ako je (s otočením podľa EXIF); PNG bez priehľadnosti si necháva svoje riadky
    (prediktor), s priehľadnosťou sa rozbalí na farbu a mäkkú masku.
  - `PdfMarkdown` + `PdfFlow`: sadzba Markdownu do stĺpca so zalamovaním a lámaním strán podľa tých istých pravidiel,
    akými ho ukazuje editor (`MarkdownLineLexer`, `LinePresentation`, `MarkdownTable`, `QuoteFold`): riadok textu je
    riadok na papieri. Každý vysádzaný riadok sa hlási (`RowPlaced`) – vedľa nich sa kreslí os dňa.
- **Pribalené písma (SIL OFL), vložené do PDF:** Barlow Regular/Italic/Bold na text, Barlow Condensed na časy osi
  (ako na obrazovke), JetBrains Mono na kód. Systémové písma sme zamietli: iný výstup na každom počítači, na Linuxe
  môžu chýbať a licencia na vkladanie je nejasná. Pribudli `Barlow-Regular.ttf`, `Barlow-Italic.ttf` a
  `JetBrainsMono-Regular.ttf` (spolu asi 0,6 MB) v `src/WolfMark.App/Assets/Fonts`; Windows ich číta ako súbory vedľa
  exe, Desktop ako svoje zdroje (`PdfFonts.Source`).
- **PDF stránky dňa** (`DayPagePdf`) vyzerá ako stránka: dátum a súhrn, **pás 0–24 h** (`DayStripLayout`, mimopracovný
  čas plochou sivou, značka „teraz“, bez rámika viditeľnej časti), pod ním udalosti na **časovej osi s dráhami**
  súbežných sedení – pravidlá kreslenia z `TimelineMargin`. Dráhy sa kreslia po riadkoch, takže pokračujú cez zlom
  strany. Hlavička udalosti nie je Markdown, „Otvoriť ↗“ v PDF nie je.
- **Zložené ostane zložené.** Dlhá poznámka, prompt či citát odpovede, ktoré sú na obrazovke zložené, sú zložené aj
  v PDF (riadok „… +N“ namiesto skrytých riadkov); čo čitateľ rozbalil, je celé. Editory na to dávajú `OpenFolds`.
  Deň plný sedení tak nemá desiatky strán a rozsah si autor riadi na stránke.
- **PDF jednej poznámky** (`NotePdf`): deň, farba tagu, tag a čas, pod čiarou celý text – nič zložené, front matter
  preč. Funguje aj pre poznámku Claude Code.
- **Vždy svetlé farby** (papier), A4. Pod každou stranou „WolfMark · dátum“ a „2 / 5“.
- **Ovládanie:** na stránke dňa tlačidlo v hlavičke vedľa zatvorenia a `Ctrl+Shift+E`; v histórii „Exportovať do
  PDF…“ v ponuke poznámky (neaktívne pre súbor len v cloude). Kam uložiť, sa pýta systémový dialóg
  (`FileSavePicker` z Windows App SDK, `StorageProvider` v Avalonii); navrhnuté meno `2026-12-16.pdf`,
  `2026-12-16_praca_1403.pdf`.
- **Bez I/O na UI vlákne, zápis atomický:** `PdfExport` číta písma, poznámku a obrázky a zapisuje (`AtomicFile`)
  v `Task.Run`. Export v priečinku poznámok nič nemení. Obrázky len miestne súbory vnútri priečinka poznámok
  (`MarkdownImageLink.TryResolveLocal`), ako v editore.
- **Android sa nemení** – telefón PDF nerobí; `testdata/*.json` sa netýka.

## Dôsledky a obmedzenia
- **Znak, ktorý písma nemajú** (emoji, čínština…), je prázdny štvorček; export na ňom nespadne. Náhradné písmo
  by znamenalo pribaliť megabajty.
- **Písma sa vkladajú celé** (bez podmnožiny glyfov): PDF má aj pri krátkej poznámke 0,3–0,45 MB. Podmnožina je
  možné neskoršie vylepšenie.
- **Obrázky:** JPEG a PNG. GIF, WebP, BMP, prekladaný PNG a CMYK JPEG sa nekreslia – ostane text odkazu. Fotka sa
  nezmenšuje: PDF je o ňu väčšie.
- Tučná kurzíva je tučná (štvrté písmo za to nestojí). Vnorené zoznamy sú odsadené podľa medzier, bez číslovania úrovní.
- Úseky pásu, ktoré sú na obrazovke priesvitné (otvorený ťah), sú v PDF svetlejšie – PDF tu priesvitnosť nepoužíva.
- Smoke testy oboch aplikácií (`--screenshots`) ukladajú aj `day-page.pdf` a `note.pdf` a kontrolujú ich – dôkaz, že
  publikovaná (AOT) aplikácia svoje písma nájde.
