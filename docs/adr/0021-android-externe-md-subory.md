# ADR 0021 – Súbor `.md` otvorený v telefóne a meno kópie medzi poznámkami

- Stav: prijaté (2026-12-14, rozhodnutie autora)
- Backlog: M12-21, M8-08
- Súvisí: ADR 0008 (externé `.md` súbory na počítači), ADR 0017 (názov súboru je celý kontrakt), ADR 0018 (úprava v telefóne)

## Kontext
Telefón vedel prijať zdieľanie a ukázať poznámky z OneDrive, ale súbor `.md` zo správcu súborov, z prílohy alebo
zo stiahnutých súborov otvoriť nevedel. Počítač to vie od ADR 0008: súbor mimo poznámok má vlastné okno a tlačidlo
„Skopírovať do mojich poznámok“. Kópia tam dostala meno podľa času (`HHmm.md`) – z `Report Q3.md` sa stala
poznámka `1432.md` a pôvodné meno sa stratilo.

Meno súboru z inej aplikácie je cudzí vstup: posiela ho poskytovateľ obsahu alebo ten, kto prílohu poslal.

## Rozhodnutie

### Telefón: čítať a skopírovať, nič viac
- `OpenFileActivity` prijíma `ACTION_VIEW` len pre adresy `content:` (to, čo iná aplikácia odovzdá; nikdy cestu –
  cesta by mohla ukázať aj do vlastných súborov aplikácie). Typy `text/markdown` a `text/x-markdown`; pri
  `text/plain` a `application/octet-stream` len keď adresa končí na `.md`/`.markdown`.
- Súbor sa prečíta raz, do pamäte, najviac 4 MiB, ako UTF-8 (BOM sa zahodí). Čo nie je Markdown podľa mena
  (alebo podľa typu, keď meno nič nehovorí) alebo nie je text, sa neukáže – len dôvod.
- **Len na čítanie.** Úprava originálu by znamenala zápis cez cudzieho poskytovateľa, ktorý ho často nedovolí
  (prílohy), a druhé pravidlá ukladania popri ADR 0018. Kto chce písať, skopíruje si súbor do poznámok.
- **Obrázky sa neukazujú** – namiesto každého je jeho popis. Súbor zvonku hovorí, kde má obrázky; aplikácia
  neotvorí nič, čo pomenuje (súbor telefónu ani adresu na webe), a súbory vedľa neho cez `content:` ani nevidí.
- **Žiadna história otvorených súborov** (na počítači `ExternalFiles`): povolenie čítať adresu trvá len chvíľu.
- **Kópia** je nová poznámka dneška ako tá z tlačidla + (M12-18): text ide do `EditStore` ako hotový, odošle ho
  `EditDelivery` (`GraphClient.create`, `conflictBehavior=fail`), bez pripojenia počká. Nič sa neprepisuje ani
  nemaže. Kopíruje sa celý text vrátane front matter, s koncami riadkov `\n`. Bez prihlásenia sa súbor dá čítať,
  kopírovať nie. Po skopírovaní sa otvorí hlavné okno na novej poznámke.

### Kópia si nechá meno súboru – na telefóne aj na počítači
`ExternalName.Clean` (C#) / `ExternalName.clean` (Kotlin), spoločné vektory `testdata/external-names.json`.
Výsledok je meno súboru s príponou `.md`, alebo nič – vtedy sa kópia pomenuje časom ako doteraz. Kroky:

1. Len posledný segment za `/` alebo `\` – žiadne priečinky, žiadna cesta nahor.
2. Riadiace znaky (okrem tabulátora a koncov riadkov, tie sú medzera), neviditeľné formátovacie znaky (nulová
   šírka, obrátenie smeru textu U+202E…) a polovice znakov preč; `\ / : * ? " < > |` preč; každá medzera je
   obyčajná medzera, viac medzier jedna. NFC.
3. Prípona `.md`/`.markdown` (aj opakovaná) preč; meno vždy dostane práve jednu `.md`.
4. Medzery a bodky z oboch koncov preč, zo začiatku aj `~` (`NotePath` súbory začínajúce `.` a `~` nepovažuje
   za poznámky; Windows bodku na konci zahodí).
5. Najviac 100 znakov (kódových bodov).
6. **Nič**, ak nič nezostalo, ak je to meno vyhradené vo Windows (`CON`, `NUL`, `COM1`…, aj s príponou),
   začína na `_vti_` (OneDrive) – **alebo ak ho `NoteName` prečíta ako meno poznámky.** Súbor `2024.md` by sa
   inak stal poznámkou napísanou o 20:24 a `praca_0930.md` by dostal tag a čas, ktoré nikdy nemal.

Obsadené meno dostane číslo: `Report.md`, `Report-2.md`, `Report-3.md`… (počítač `DirectoryEngine.CreateCopyAsync`,
telefón `NewNote.copyPath` a pri odoslaní `EditDelivery`). Meno sa nikde neskladá do cesty ani adresy ručne:
na počítači ide cez `NotePath`, v telefóne ho `GraphClient` kóduje po segmentoch.

## Dôsledky
- Kópia je poznámka s **neštandardným názvom** (SPEC §3.3): patrí dňu podľa priečinka, čas má podľa súboru, nemá
  tag a v telefóne sa jej tag nedá zmeniť (zmena tagu je premenovanie podľa gramatiky). Je to cena za meno,
  podľa ktorého sa dá nájsť; kto chce tag, premenuje ju na počítači.
- Pravidlo existuje dvakrát; zmena = obe implementácie aj vektory v tej istej zmene (CLAUDE.md).
- Aplikácie, ktoré `.md` hlásia ako `text/plain` alebo `application/octet-stream` a meno v adrese nemajú,
  WolfMark medzi „Otvoriť v“ neponúknu. Zobrať každý `text/plain` by ho ponúkalo pri každom textovom súbore.

## Zamietnuté
- **Meno ako tag** (`Report-Q3_1432.md`): poznámka by ostala štandardná, ale každý otvorený súbor by pridal do
  lišty tagov jednorazový tag.
- **Úprava a uloženie späť v telefóne** – pozri vyššie.
- **Schéma `file:`** – moderné aplikácie ju neposielajú a je to cesta, ktorou by iná aplikácia mohla dať prečítať
  vlastné súbory WolfMarku.
