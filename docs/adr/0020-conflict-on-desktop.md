# ADR 0020 – Otvorená poznámka zmenená inde: rozdiel a štyri odpovede aj na počítači

- Stav: prijaté (2026-12-10, rozhodnutie autora)
- Backlog: M4-08, M13-11
- Súvisí: ADR 0014 (externé zmeny, podmienené uloženie), ADR 0018 (úprava v telefóne), ADR 0019 (skladané citáty)

## Kontext
Poznámku otvorenú na počítači môže zmeniť niekto iný: telefón cez OneDrive, iný editor – a aj sama aplikácia
(import z Claude Code prepisuje `ClaudeCode_HHmm.md`, kým Claude pracuje). ADR 0014 zaviedol podmienené uloženie
a oznam „Zmenené mimo aplikácie“ s dvoma voľbami (načítať z disku / ponechať moje). Chýbalo:

- **Zápis aplikácie editor nevidel.** Engine svoj zápis hlási ako `ChangeOrigin.Local` a ozvenu sledovača súborov
  potlačí; editor bral len `External`. Otvorená Claude poznámka ostala stará až do prepnutia inam a späť.
- **Opätovné načítanie skákalo** – posun na začiatok, rozbalené citáty zbalené. Pri poznámke, ktorá sa prepisuje
  počas čítania, nepoužiteľné.
- **Pri rozpísanom texte nebolo vidno, čo sa zmenilo**, a „ponechať moje“ prepisovalo naslepo aj verziu, ktorá
  prišla až po ozname. Telefón (ADR 0018) pritom ukazuje rozdiel a ponúka štyri odpovede.

## Rozhodnutie
- **Editor reaguje aj na zápis aplikácie.** Pri `NoteChanged`/`NoteCreated` s pôvodom `Local` pre otvorenú poznámku
  porovná hash súboru s tým, čo naposledy čítal alebo zapísal (`CheckDiskAsync`). Vlastné uloženie editora nič
  nespustí – hash sedí.
- **Tá istá poznámka načítaná znova drží miesto** (`LoadRequest.KeepView`): zvislý posun podľa prvého viditeľného
  riadku, kurzor, rozbalené citáty; okno si neberie fokus. Bez rozpísaných zmien sa načíta bez otázky a stavový
  riadok to na chvíľu povie („Načítaná novšia verzia“).
- **Pri rozpísanom texte rozhoduje človek nad rozdielom.** Oznam má „Zobraziť rozdiel“: riadkový rozdiel verzie
  v editore a verzie v súbore (`LineDiff`, port z Kotlinu, spoločné vektory `testdata/line-diff.json`) a odpovede
  ako v telefóne:
  - *ponechať moju* – zápis **cez verziu, ktorá bola zobrazená** (`TrySaveAsync` s jej hashom); ak sa súbor
    medzitým zmenil znova, nič sa neprepíše a otázka sa vráti;
  - *vziať novšiu* – text editora sa zahodí;
  - *uložiť moju ako novú* – nová poznámka toho istého dňa a tagu, otvorená ukáže verziu zo súboru;
  - *upraviť ručne* – obe verzie v jednom texte, rozdiely medzi `<<<<<<<` / `=======` / `>>>>>>>`.
  Rovnaký text na oboch stranách konflikt nie je. Dialóg zavretý bez odpovede nič nemení.
- **Text so značkami sa do poznámky nezapíše.** Kým ich má (`IsMerging`), automatické uloženie čaká a oznam hovorí
  prečo; editor je v surovom režime, lebo vo formátovanom je `>>>>>>>` citát. Odchod z poznámky taký text uloží ako
  novú poznámku – nič sa nestratí a súbor ostane, aký je. Platí to len pre text z „upraviť ručne“: značky napísané
  do bežnej poznámky (zápisky o gite) sú obyčajný text.
- Pôvodné dve voľby v ozname ostávajú (rýchla odpoveď bez pozerania rozdielu).

## Dôsledky
- Každé uloženie editora stojí jedno prečítanie otvoreného súboru navyše (mimo UI vlákna) – editor nevie, čí zápis
  udalosť `Local` hlási, kým neporovná hash.
- `LineDiff` existuje dvakrát (C#, Kotlin); zmena pravidla je zmena oboch a vektorov.
- Poznámka zmazaná inde ostáva pri pôvodnom ozname: ďalším písaním vznikne znova (ADR 0014).
- Konfliktné kópie OneDrive (`praca_1403-PC.md`, M1-06) rozdiel zatiaľ neukazujú – dialóg by sa dal použiť aj tam.

## Zamietnuté alternatívy
- **Automatické zlučovanie po riadkoch:** potrebuje spoločného predka a mohlo by potichu vyrobiť text, ktorý nikto
  nenapísal (rovnaký dôvod ako v ADR 0018).
- **Prepínať do surového režimu len zobrazením, bez zmeny prepínača:** prepínač by tvrdil „formátovaný“ nad surovým
  textom.
- **Rozlišovať zápisy aplikácie značkou v udalosti (kto zapísal):** viac kódu vo všetkých volajúcich; porovnanie
  hashu rieši aj zápisy, na ktoré by sa zabudlo.
