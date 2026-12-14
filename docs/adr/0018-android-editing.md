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

### Doplnené 2026-12-14: cesty z konfliktnej kópie (M12-27, rozhodnutie autora)
Konfliktná kópia OneDrive (`meno-POČÍTAČ.md`) vzniká práve pri práci z telefónu – klient OneDrive na počítači ju
odloží, keď sa jeho neodoslaná zmena stretne s verziou z telefónu – a dovtedy sa dala doriešiť len na počítači.
Telefón ju teraz ukáže vedľa poznámky, ktorej je kópiou (rozdiel cez `LineDiff`), a ponúkne štyri cesty
(`ConflictCopies`). Pravidlá „telefón nič nemaže“ a „premenúva len zmenou tagu“ tým dostávajú jednu spoločnú
výnimku: **len pre konfliktnú kópiu, len na výslovný pokyn, len s pripojením a len vo verzii, akú telefón ukazuje.**
- **Zlúčiť ručne:** koncept poznámky s oboma verziami a značkami (`<<<<<<<` … `>>>>>>>`) sa otvorí v editore; text
  so značkami sa neodošle (ako pri konflikte úpravy). Keď OneDrive zlúčenú poznámku má, kópia ide sama do koša –
  zlúčením splnila účel a „zlúčiť“ je ten výslovný pokyn; kým poznámka čaká na odoslanie alebo sa presun nepodarí,
  kópia ostáva a obrazovka povie prečo.
- **Použiť verziu z kópie:** text kópie sa zapíše do poznámky ako bežná úprava (cez verziu, ktorú telefón ukazuje;
  pri zmene inde sa nezapíše nič) a kópia ide do koša. Pýta sa dvakrát – nahrádza text poznámky.
- **Ponechať obe:** kópia sa premenuje na bežnú poznámku – meno stratí značku počítača a dostane to, čím sa líšia
  dve poznámky tej istej chvíle (`praca_0927-PC.md` → `praca_092727.md`, potom `-2`…). Obsadené meno sa nikdy
  nepreberie.
- **Kópiu do koša:** presun toho istého súboru do `.wolfmark/trash` (ADR 0016) pod menom, aké dáva `NoteTrash`
  (`meno.yyyyMMdd-HHmmss.md`, pri zhode `-2`…); počítač ho v Nastavenia → Kôš vidí a vie vrátiť. Pýta sa dvakrát.

Nič z toho nie je zmazanie a žiadny súbor sa neprepíše iným. Bežné poznámky telefón naďalej nemaže ani nepresúva.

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
