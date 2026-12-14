# ADR 0018 – Úprava poznámok v telefóne: zápis len cez verziu, z ktorej úprava vyšla

- Stav: prijaté (2026-11-22, rozhodnutie autora)
- Backlog: M12-11 až M12-16
- Backlog: M12-17 (zmena tagu), M12-18 (nová poznámka)
- Mení: pravidlo z ADR 0017 a `CLAUDE.md` „aplikácia poznámky len číta a pridáva nové“

## Kontext
Android aplikácia poznámky doteraz len čítala (kópia z OneDrive cez Microsoft Graph) a pridávala nové zdieľaním
(ADR 0017). Autor chce poznámku v telefóne aj upraviť, aj bez pripojenia. Tú istú poznámku môže medzitým zmeniť
počítač; desktop takú situáciu rieši podmieneným uložením podľa hashu obsahu (ADR 0014). Telefón na súbor nevidí –
má len Graph – a jeho kópia môže byť hodiny stará.

## Rozhodnutie
- **Telefón prepíše poznámku len cez verziu, z ktorej úprava vyšla.** Kópia v telefóne si ku každej poznámke
  pamätá `cTag` (značka obsahu v OneDrive). Zápis (`GraphClient.replace`) najprv porovná aktuálny `cTag` položky
  a potom otvorí nahrávaciu reláciu (`createUploadSession`) s hlavičkou `If-Match: <cTag>` – pri zmene inde
  odpovie Graph 412 a nič sa nezapíše. Relácia preto, že pre ňu je podmienka v dokumentácii Graphu; jednoduché
  nahratie (`PUT …/content`) ju zdokumentovanú nemá. Poznámka sa adresuje svojím **id**, nie cestou: zmena tagu na
  počítači je premenovanie a úprava z telefónu má prísť do tej istej poznámky.
- **Rozpísaný text nikdy neleží v kópii poznámok.** Kópia (`NoteMirror`) je obraz OneDrive a zoznam zmien ju
  prepisuje. Úpravy sú v `EditStore` (jedna na poznámku, v súboroch aplikácie, nie v cache): `DRAFT` počas písania,
  `READY` po dokončení, `CONFLICT` pri zmene inde. Bez pripojenia úprava čaká a pošle ju `DeliveryWorker` – tá istá
  úloha, čo doručuje zdieľania.
- **Konflikt rozhoduje používateľ nad rozdielom.** Keď je v OneDrive iná verzia, telefón si ju stiahne k úprave
  a ukáže rozdiel. Voľby: *ponechať moju* (zápis cez verziu, ktorú používateľ práve videl – ak sa zmenila znova,
  konflikt sa ukáže znova), *vziať novšiu* (úprava sa zahodí), *uložiť moju ako novú* (nová poznámka toho istého
  dňa a tagu, meno ako pri druhej poznámke tej istej minúty – sekundy, potom `-2`, `-3`). Rovnaký text na oboch
  stranách konflikt nie je.
  Štvrtá voľba *upraviť ručne* (doplnené 2026-12-07): obe verzie v jednom texte, rozdiely medzi značkami
  `<<<<<<<` / `=======` / `>>>>>>>` ako vo verzionovacom systéme, v editore. Úprava je potom založená na verzii
  OneDrive, ktorá bola zobrazená; s ponechanými značkami sa neodošle. Nie je to automatické zlučovanie – text
  skladá človek.
- **Poznámka zmazaná inde** je konflikt bez druhej verzie; „ponechať moju“ ju vytvorí znova pod pôvodným menom.
- **Telefón nič nemaže** a nové súbory vytvára len s `conflictBehavior=fail`.
- **Premenúva len zmenou tagu** (doplnené 2026-11-23, rozhodnutie autora). Tag je v názve súboru (ADR 0010), takže
  iný tag je premenovanie: `PATCH` položky podľa id s menom podľa pravidla desktopu (`NoteName.WithTag`, spoločné
  vektory `retag`); obsadené meno dostane sekundy a potom `-2`, `-3` ako pri `ChangeTagAsync`. Len **s pripojením
  a hneď** – žiadna fronta: premenovanie, ktoré by čakalo, by sa mohlo stretnúť s iným menom, a jeho zlyhanie by
  nemal kto rozhodnúť. Je **nepodmienené** (bez `If-Match`): obsah sa ním nestráca, a ak tag medzitým zmenil aj
  počítač, platí posledná zmena. Čo Graph spraví pri premenovaní na obsadené meno, dokumentácia nehovorí – telefón
  si preto meno najprv overí a 409 berie ako obsadené. Rozpísaná úprava ide s poznámkou (viaže sa na id).
- **Text ako na desktope:** v editore `\n`, pri zápise konce riadkov, aké mal súbor; UTF-8 bez BOM. Prázdny text sa
  zapíše ako jeden koniec riadka (reláciou sa prázdny súbor nahrať nedá). Importy z Claude Code (tag `ClaudeCode`
  alebo `source: claudecode`) sa neupravujú – prepisuje ich synchronizácia.

- **Režim úprav má obrazovku pre seba** (ako „len poznámka“): bez kalendára, histórie a záložiek tagov; po
  skončení sa vráti predošlé zobrazenie.

- **Nová poznámka z telefónu** (M12-18) je nový súbor `tag_HHmm.md` dnešného dňa – to isté, čo zdieľanie, len
  s vlastným textom a tagom. Čaká v `EditStore` s vlastným id (`new-…`), kým ju OneDrive nemá; v zoznamoch je hneď.

### Doplnené 2026-12-14: úloha odškrtnutá v čítačke a obrázok pri úprave (M12-22, M12-23)
- **Odškrtnutie úlohy je úprava.** Ťuknutie na políčko nezapisuje nič mimo pravidiel vyššie: zmení text
  (`TaskLines.toggle`), uloží ho do `EditStore` ako hotovú úpravu nad verziou z kópie a pošle ju. Úloha sa hľadá
  podľa znenia riadku a poradia medzi rovnakými riadkami, nie podľa čísla riadku – čítačka neukazuje text súboru
  (front matter je preč, dlhé citáty sú zložené). Zmena sa robí pod tým istým zámkom ako odoslanie
  (`EditDelivery.toggleTask`): ťuknutie počas odosielania počká a nadviaže na odoslanú verziu, takže dve rýchle
  ťuknutia sa nestretnú ako konflikt. Koncept z editora a nerozhodnutý konflikt sa neprepisujú – tam sa netiká.
- **Obrázok vložený pri úprave čaká pri úprave**, nie v kópii poznámok: `EditStore` ho drží v priečinku úpravy pod
  menom `HHmm-NN.ext` a text naň odkazuje ako `assets/<meno>`. Pri odoslaní idú obrázky pred poznámkou (ako pri
  zdieľaní, ADR 0017), každý s `conflictBehavior=fail`; obsadené meno dostane ďalšie číslo a odkaz v texte sa
  prepíše – od najvyššieho čísla, aby sa dva obrázky tej istej poznámky nepomiešali. Telefón tak stále nič
  neprepisuje ani nemaže; obrázok, na ktorý text už neodkazuje, sa jednoducho nepošle.

### Doplnené 2026-12-14: konfliktná kópia do koša poznámok (M12-27, rozhodnutie autora)
Pravidlo „telefón nič nemaže“ má jednu výnimku. Konfliktnú kópiu OneDrive (`meno-POČÍTAČ.md`) – a nič iné – smie
telefón na výslovný pokyn (tlačidlo s potvrdením) **presunúť do koša poznámok** `.wolfmark/trash` (ADR 0016):
- je to presun toho istého súboru (Graph `PATCH` s novým rodičom a menom), nie zmazanie; počítač ho v Nastavenia →
  Kôš vidí a vie vrátiť, meno má tvar, aký dáva `NoteTrash` (`meno.yyyyMMdd-HHmmss.md`, pri zhode `-2`…);
- len s pripojením, len kópiu, ktorú telefón má vo verzii, akú ukazuje (zmenená inde sa nepresunie), a len bez
  čakajúcej úpravy; obsadené meno v koši sa nikdy neprepíše;
- dôvod: konfliktná kópia vzniká práve pri práci z telefónu a bez tejto možnosti sa nedala doriešiť tam, kde si ju
  používateľ všimol. Bežné poznámky telefón naďalej nemaže ani nepresúva.

## Dôsledky
- Kontrola a zápis nie sú jedna atomická operácia (ako pri ADR 0014): medzi otvorením relácie a nahratím bajtov je
  okno v milisekundách. Stratu vtedy kryje história verzií OneDrive.
- Formát hodnoty `If-Match` a to, či osobný OneDrive podmienku pri relácii naozaj vynúti, sa dá overiť len na
  zariadení. Kód preto nespolieha len na hlavičku (predchádzajúce porovnanie `cTag`) a odmietnutie značky pri
  nezmenenom súbore hlási ako chybu, nie ako konflikt.
- Zápis stojí tri až štyri požiadavky (položka, relácia, bajty, prípadne položka znova) namiesto jednej.
- Počítač, ktorý má poznámku otvorenú, zmenu z telefónu načíta; ak sa v nej práve píše, opýta sa (ADR 0014).

## Zamietnuté alternatívy
- **`PUT …/content` s `If-Match`:** jedna požiadavka, ale podmienka pri tomto volaní nie je v dokumentácii Graphu.
- **Vždy uložiť ako novú poznámku:** žiadny konflikt, ale z každej úpravy na cestách vznikne duplikát.
- **Zlučovanie po riadkoch (three-way merge):** potrebuje spoločného predka a pri poznámkach by tiché zlúčenie
  mohlo vyrobiť text, ktorý nikto nenapísal. Rozdiel a rozhodnutie človeka stačí.
- **Úpravy priamo v kópii poznámok:** zoznam zmien kópiu prepisuje a vyprázdnenie cache by úpravu zmazalo.
