# ADR 0022 – Stránka dňa: deň ako jedna časová os na čítanie

- Stav: prijaté (2026-12-15, rozhodnutie autora nad maketou)
- Backlog: M9-02
- Súvisí: ADR 0007 (kreslený editor), ADR 0019 (skladané citáty), ADR 0020 (poznámka načítaná znova drží miesto), ADR 0011 (čas štartu)

## Kontext
Aplikácia ukazuje vždy jednu poznámku; deň sa dá prejsť len klikaním v histórii. SPEC §7 chce „všetky poznámky
dňa za sebou ako jedna stránka“. Deň pritom netvoria len vlastné poznámky: väčšinu času zaberá práca s Claude Code
(M7, M13), ktorej poznámka `ClaudeCode_HHmm.md` je jedno sedenie s mnohými promptmi počas celého dňa. Sedení beží
viac naraz a kým Claude pracuje, autor píše iné poznámky – jeden blok „sedenie“ na osi by to zakryl.

## Rozhodnutie
- **Stránka je len na čítanie.** Nič nezapisuje; klik na hlavičku udalosti alebo dvojklik do textu otvorí poznámku
  na tom riadku a stránku zavrie. Úlohy sa tu neodškrtávajú.
- **Jeden zložený dokument v jednom editore**, nie editor na poznámku. `DayPage.Compose` (Core, bez I/O) zloží text
  dňa a zoznam udalostí s rozsahmi riadkov; `Resolve(riadok)` vedie späť k súboru a jeho riadku. Výber a kopírovanie
  idú cez celý deň, virtualizácia, obrázky, tabuľky a skladané citáty sú tie isté ako v poznámke. Stránka má
  **vlastnú inštanciu editora** – rozpísaná poznámka za ňou ostáva nedotknutá (text, späť, kurzor).
  Viac editorov pod sebou sme zamietli: fokus, výber cez hranice, výkon Win2D a pri úpravách autosave a konflikty
  pre každý súbor zvlášť.
- **Udalosti osi:**
  - *poznámka* – celý text (bez front matter) na čase vzniku;
  - *zmena poznámky* – len titulok, na čase poslednej zmeny súboru, ak je aspoň 10 minút po vzniku
    (`DayPage.MinEditGap`); aj pre poznámku iného dňa zmenenú v tento deň (najviac 20). Čiara ich so vznikom nespája –
    k poznámke sa človek vracia;
  - *prompt Claude Code* a zvlášť *koniec ťahu* (trvanie, stopa, odpoveď) – každý na svojom čase. Čo sa stalo
    medzitým, stojí medzi nimi.
- **Dráhy.** Ťah s koncom dostane najľavejšiu voľnú dráhu od promptu po koniec; súbežné sedenia majú každé svoju
  (najviac 4, ďalšie bežia bez dráhy). Otvorený ťah (bez konca) má len prerušovaný koniec pod promptom. Koniec hneď
  pod vlastným promptom je s ním jeden blok bez čiary.
- **Ťahy sa čítajú z textu poznámky** (`SessionNoteTurns`): `### HH:mm` mimo kódu a front matter, riadok
  `> HH:mm – HH:mm · trvanie[ · značka][ · počty]`. Formát už je na disku (píše ho `SessionNoteRenderer`), import sa
  nemení a stránka funguje aj po zmazaní `index.db` a transkriptov. Tolerantne: poznámka bez nadpisov je bežná
  poznámka. Pravidlo bude existovať aj v Kotline – drží ho `testdata/session-turns.json`; test
  `SessionTurnsRoundTripTests` hlási, keď sa renderer a parser rozídu.
- **Hlavička udalosti nie je Markdown** – editor ju neprechádza lexerom (meno projektu `my_project_` nie je kurzíva).
  Blok kódu, ktorý poznámka nezavrela, sa v zloženom texte zavrie, aby nepohltil ďalšiu udalosť.
- **Rozloženie:** stránka zaberie okno pod riadkom dátumu (bez týždenného pásu, poznámky, histórie a tag railu).
  ‹ › skáču na predchádzajúci / nasledujúci **deň s poznámkami** (s aktívnym tagom: s poznámkou toho tagu); kde už
  žiadny nie je, šípka je neaktívna. Vstup tlačidlom v hlavičke a `Ctrl+Shift+D`, von `Esc` alebo to isté tlačidlo –
  okno potom ukáže deň, na ktorom stránka skončila. Režim sa nepamätá.
- **Kreslenie osi je vec editora** (ľavý okraj namiesto čísel riadkov): stĺpec času, stĺpec dráh, farba tagu –
  tri pevné šírky, text všetkých udalostí začína na tej istej zvislici. Win2D: `MarkdownEditor.Timeline.cs`;
  Avalonia: `TimelineMargin` + `TimelineRules`.
- **Dlhé udalosti sa skladajú** (doplnené 2026-12-15 po prvom skúšaní): telo poznámky alebo promptu s aspoň 8
  riadkami sa ukáže zložené na 5 (`DayPage.Folds`; tabuľka sa neprereže – pravidlo citátov `QuoteFold.ShownOff`).
  Je to ten istý mechanizmus ako skladané citáty (ADR 0019), editory dostanú len ďalšie rozsahy
  (`QuoteFold.Merge`). **Ovládanie je v prvom stĺpci osi:** pod časom udalosti „▸ +N“ (rozbalí) alebo „▾“ (zbalí
  späť, bez cesty na koniec poznámky); v texte ostáva len tichý riadok „⋯“. Citát konca ťahu si necháva svoje
  riadky ▸/▴. Sklady sa nevnárajú: citát vnútri zloženej poznámky vlastný sklad nemá, rozbalená poznámka ho ukáže
  celý. Nový deň je vždy zložený; obnova toho istého dňa rozbalené drží (podľa prvého riadku skladu – ak medzitým
  pribudla udalosť vyššie, rozbalenie sa môže stratiť, ako pri citátoch).
- **„Otvoriť ↗“ na konci hlavičky** každej udalosti a ruka nad hlavičkou: klik otvorí poznámku, pri Claude Code
  sedenie na riadku toho promptu (konca ťahu). Dvojklik hneď po kliknutí na sklad (do 600 ms) poznámku neotvára.
- **Prehľad dňa – pás 0–24 h nad stránkou** (doplnené 2026-12-15): vodorovný, pevný pri posúvaní, vždy celých 24
  hodín (pevná mierka – dni sa dajú porovnať; zvislý pás by bral textu šírku a v nízkom okne by hodina mala pár
  pixelov). `DayStrip` (Core): ťah Claude Code je úsek od promptu po koniec, poznámka úsek od vzniku po poslednú
  zmenu v ten deň vo farbe tagu – **odhad**, súbor viac nevie; dnes je značka „teraz“
  a otvorený ťah siaha po ňu. **Výška pásu je stála:** dve pásma pevnej výšky (poznámky, Claude Code) si výšku
  delia medzi toľko riadkov, koľko vecí v ten deň bežalo naraz – bez stropu 4 dráh osi; desať súbežných sedení je
  desať tenkých pruhov, od 12 sa ďalšie kreslia cez posledný riadok polopriesvitne (`DayStripLayout`, spoločné
  pre obe aplikácie). Sedenie drží svoj riadok, kým je voľný. **Klik** stránku len posunie na udalosť pod ním
  (úsek, inak prvá udalosť od toho času), nič neotvára. **Rámik** na páse ukazuje časť dňa, ktorá je práve
  v okne: editory hlásia viditeľné riadky (`VisibleLinesChanged`), `DayStrip.VisibleSpan` z nich spraví od–do.
  Pás je z tvarov (obdĺžniky v `Canvas`), nie vlastné kreslenie – tooltip má každý úsek zadarmo.
- **Pás po prvom skúšaní** (2026-12-15): riadok čiarok za každú udalosť je preč – autorovi vizuálne nesedel;
  udalosť bez úseku (prompt bez ťahu) na páse nie je, klik do prázdna pri jej čase k nej vedie. **Pásmo má len to,
  čo deň obsahuje:** deň len s poznámkami (alebo zápisník bez Claude Code) dá celú výšku poznámkam a naopak, pre
  sedenia sa miesto nedrží; výška pásu ostáva každý deň rovnaká a pruh má strop hrúbky (`MaxBarHeight`), aby jedna
  poznámka nebola blok. **Pracovný čas:** `LocalSettings.WorkHours` (zapnuté, od–do v minútach, dni v týždni;
  predvolene Po–Pi 8:00–17:00), Nastavenia → Všeobecné → Pracovný čas v oboch aplikáciách. Pás čas mimo neho – a
  celý nepracovný deň – podfarbí (`WorkHours.OffSpans`); práca tam je tak vidno. Podfarbenie je to isté ako
  prázdny minulý deň v týždennom páse: sivá prázdnej bunky pod pásikmi papiera (`Palette.EmptyCell` +
  `Palette.PastHatch`; na Windows pásiky ako čiary, nie gradient) – jeden vizuálny jazyk a svetlejšie než výplň
  rámika viditeľnej časti. Len podfarbenie, žiadny súčet:
  úsek poznámky je odhad a číslo by sa dalo zle vyložiť. Nastavenie je miestne pre počítač ako ostatné v
  `settings.json`; hodiny, ktoré nedávajú zmysel (koniec nie po začiatku), nepodfarbia nič.
- **Prerušený ťah** (Esc; doplnené 2026-12-15): je to len jeho prompt – jedna udalosť so značkou „krúžok
  preškrtnutý čiarkou“ namiesto bodky, bez dráhy a bez samostatného konca. Hlavička nesie `· prerušené · trvanie`,
  to, čo ťah stihol spraviť (počty, mená), stojí ako citát pod promptom. Na páse je to úsek po miesto prerušenia,
  bledší než dokončený. Spozná sa podľa slova za trvaním v riadku ťahu – `SessionNoteTurns.InterruptedWords`
  pozná slovo importu vo všetkých jazykoch aplikácie, lebo poznámka si drží jazyk, v ktorom vznikla. „Nedokončený“
  ťah s koncom (ďalší prompt prišiel bez konca ťahu) ostáva dvoma udalosťami s dráhou.
- **Ten istý prompt vo viacerých poznámkach sa ukáže raz** (doplnené 2026-12-15): sedenie, v ktorom Claude Code
  pokračuje v novom transkripte, si nesie celú históriu a import z každého transkriptu robí poznámku (M13-13) –
  na osi boli tie isté prompty dva- až trikrát, každý vo vlastnej dráhe. `DayPage` preto z ťahov toho istého
  projektu, tej istej minúty a toho istého textu promptu ukáže jeden: ten, ktorý vie najviac (s koncom pred
  otvoreným pred promptom bez ťahu – starší transkript často končí uprostred ťahu, ktorý novší dokončil), pri
  rovnosti prvý. Je to obídenie na strane zobrazenia; poznámky ostávajú, ako sú. Príčinu rieši import (M13-13, 2026-12-15) –
  obídenie ostáva pre poznámky, ktorých transkripty už neexistujú a import ich nemá z čoho spraviť znova.
- **Obnova:** zmena indexu načíta zobrazený deň znova a pohľad drží miesto (ADR 0020). Súbory len v cloude sa
  nesťahujú – ukážu sa titulkom. Na Windows vzniká pohľad až pri prvom otvorení (ADR 0011).

## Dôsledky
- Čas poslednej zmeny je čas súboru: zmení ho aj synchronizácia alebo premenovanie tagu, nielen písanie. Preto
  prah 10 minút a strop 20 poznámok z iných dní.
- Sekundy na osi nie sú, poradie v rámci jednej minúty je preto pravidlo: najprv konce ťahov, ktoré začali skôr,
  potom poznámky, potom prompty v poradí, v akom boli napísané – a ťah kratší než minúta má svoj koniec hneď pod
  svojím promptom, pred ďalším promptom tej istej minúty. (Pôvodne stáli všetky také konce až za všetkými promptmi
  minúty a tri rýchle ťahy po sebe vyzerali ako tri súbežné – oprava 2026-12-15.) Na páse si z toho istého dôvodu
  sedenie drží svoj riadok aj pre viac ťahov jednej minúty; iné sedenie v tej minúte dostane vlastný.
- Android (M12-30) má tú istú os z `NoteMirror`: udalosti, dráhy, sklady a pás počíta port v `core` proti
  spoločným vektorom (`testdata/session-turns.json`, `testdata/day-timeline.json`); zložený text nepotrebuje –
  udalosti sú položky zoznamu a každú kreslí čítačka. Otvorenie poznámky tam neskočí na riadok.
