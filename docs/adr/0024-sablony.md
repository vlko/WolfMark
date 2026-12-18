# ADR 0024 – Šablóny poznámok podľa tagu

- Stav: prijaté (2026-12-17, rozhodnutia autora), vo vetve `m9-05-templates`; Windows smoke prešiel, ručne a na telefóne neoverené
- Backlog: M9-05
- Súvisí: ADR 0010 (tag je v mene súboru), ADR 0016 (jeden kôš), ADR 0017/0018 (Android), ADR 0023 (id pre UIA)

## Kontext
Nová poznámka začínala vždy prázdna. Stretnutia, denný plán či retro majú pritom zakaždým tú istú kostru. Autor
chcel: viac šablón na tag, výber pri novej poznámke a pri zmene tagu, premenné (hlavne dátum), editor šablón
v Nastaveniach → Tagy v bežnom Markdown editore s ponukou premenných, a šablóny aj v telefóne.

## Rozhodnutie

### Kde šablóny žijú
`<poznámky>/.wolfmark/templates/<tag>/<názov>.md` – obyčajné súbory, názov šablóny je meno súboru. Synchronizuje ich
OneDrive, dajú sa upraviť čímkoľvek. Zápis je atomický, zmazaná šablóna ide do koša poznámok, premenovaný, zlúčený
alebo odstránený tag berie šablóny so sebou (pri zlúčení ostanú obe šablóny rovnakého mena: `Plan (starý-tag)`).
Nič sa necachuje a neindexuje: `TemplateStore` číta z disku, keď poznámka vzniká. Poznámky bez tagu šablóny nemajú.

### Kedy sa šablóna použije
| Situácia | 0 šablón | 1 šablóna | viac |
|---|---|---|---|
| nová poznámka s tagom | prázdna | vloží sa hneď | ponuka |
| zmena tagu, poznámka prázdna | nič | vloží sa hneď | ponuka |
| zmena tagu, poznámka rozpísaná | nič | ponuka | ponuka |

- **Prázdna** je poznámka bez textu, alebo nová poznámka, v ktorej je len nedotknutá šablóna. Zmena tagu takej
  poznámky šablónu vymení (alebo odoberie, ak nový tag žiadnu nemá).
- **Samotná šablóna nie je úprava:** na disku (v telefóne medzi rozpísanými) sa poznámka objaví až s prvým vlastným
  znakom – Ctrl+N omylom nič nezanechá a neposunie `{{number}}`. Stav pri tagu to hovorí: „Šablóna – uloží sa
  prvým znakom“ (`SaveState.Template`), nie „Nová – vznikne prvým znakom“ nad textom, ktorý tam už je. Zvažované
  a zamietnuté autorom (2026-12-18): ukladať po výbere z pruhu, ukladať vždy.
- **Rozpísaná poznámka sa bez výberu nikdy nezmení.** Vybraná šablóna ide na miesto kurzora ako jedna úprava.
- Ponuka je pruh medzi oznámeniami okna (Windows: s ostatnými lištami pri poznámke; Desktop: nad stavovým riadkom;
  telefón: nad editorom): tlačidlo za každú šablónu a „Bez šablóny“. Zavrie ju výber, krížik, písanie alebo iná
  poznámka. V telefóne sa ponúka len pri písaní (nová poznámka, zmena tagu s otvoreným editorom).
- Rýchla poznámka a okno externého súboru šablóny neponúkajú.

### Premenné
`{{meno}}`; čo nie je známa premenná, ostáva v texte. Dátum je deň poznámky, názvy dní a mesiacov v jazyku UI.

- Dátum a jeho časti: `date`, `date.long`, `time`, `day`, `day.short`, `day.number`, `week` (ISO), `week.start`,
  `week.end`, `month`, `month.number`, `quarter`, `year`, `yesterday`, `tomorrow`.
- Dni týždňa: `monday` … `sunday` (v týždni poznámky), `next.monday` … (prvý taký po dni poznámky).
- Ku každej dátumovej: posun v dňoch `{{date+7}}`, formát `{{date:dd.MM.yyyy}}` (`d dd ddd dddd M MM MMM MMMM yy yyyy
  H HH mm`, ostatné znaky doslova; mesiac za číslom dňa je v tvare „17. decembra“), odkaz na deň `{{date.link}}`.
- `tag`, `cursor` (kam sa postaví kurzor; bez neho na koniec).
- Z predošlých poznámok tagu – čítajú sa len vtedy, keď ich šablóna obsahuje (`NoteTemplate.Needs`):
  - `previous` – wiki odkaz na poslednú staršiu poznámku tagu;
  - `open.tasks` – jej neodškrtnuté úlohy, **skopírované** ako `- [ ] text`; pôvodná poznámka sa nemení;
  - `number` – **riadok šablóny je vzor**: pevný text musí sedieť, iné premenné sú „čokoľvek“, na mieste `number`
    sa čaká číslo. Hľadá sa v starších poznámkach tagu od najnovšej (najviac 30), prvý vyhovujúci riadok dá číslo
    a výsledok je o 1 väčší, s rovnakou šírkou (`007` → `008`). Nič nevyhovuje → 1. Vzoru musí vyhovieť **celý
    riadok**; každá šablóna tagu má tak vlastné číslovanie a ručne opravené číslo sa prenáša ďalej.

### Kde je logika
- `WolfMark.Core/Notes/NoteTemplate.cs` – čisté funkcie `Expand`, `Needs`, `OpenTasksOf`, zoznam `Variables`.
  **Existuje dvakrát** (Kotlin `NoteTemplate.kt`); drží ich `testdata/note-templates.json`. Preto vlastné tabuľky
  názvov dní a mesiacov (nie `CultureInfo`/`Locale`) a vlastný porovnávač vzoru (nie regulárny výraz).
- `WolfMark.Storage/Tags/TemplateStore.cs` – súbory; `HistoryService.GetOlderByTagAsync` – staršie poznámky tagu.
- `WolfMark.Presentation`: `NoteEditorViewModel` (`TemplateChoices`, `ApplyTemplateAsync`, `InsertRequested`),
  `TemplateFiller` (kontext z indexu a súborov, mimo UI vlákna; na index čaká najviac 5 s, bez neho sú hodnoty
  z iných poznámok prázdne), `TagTemplatesModel` (Nastavenia: názvy, uloženie, kôš, premenné s dnešnou hodnotou).
- UI: `TemplateEditorWindow` v oboch aplikáciách (názov, editor, Uložiť/Zrušiť, čipy premenných – klik vloží na
  kurzor, nápoveda ukáže dnešnú hodnotu), otvára sa z ponuky tagu v Nastaveniach → Tagy.
- Android: `NoteMirror` drží kópiu šablón (priečinok vypíše znova, keď ho zmienka v zozname zmien alebo prvý beh
  označí za neaktuálny), `TemplateFill` plní z kópie poznámok. **Telefón šablóny len číta.**

## Zvažované
- **Šablóny v `tags.json`:** jeden súbor, ale Markdown v JSON-e a konflikt celého súboru pri súbežnej úprave.
- **`{{count}}` (poradie poznámky tagu)** namiesto `number`: nezávisí od textu, ale nedá sa ručne opraviť a pri
  viacerých šablónach tagu čísluje všetky spolu. Autor chcel číslo z miesta, kde ho šablóna píše.
- **Označiť prenesené úlohy v pôvodnej poznámke:** šablóna by prepisovala iný súbor. Zamietnuté.
- **Otázka pri vložení (`{{?Názov}}`), `{{selection}}`, `{{clipboard}}`:** neskôr, ak budú chýbať.

## Overenie
- Testy: `SharedNoteTemplateVectorsTests` + Kotlin `NoteTemplateTest` (34 spoločných vektorov), `TemplateStoreTests`,
  `NoteTemplateTests`, `TagTemplatesModelTests`, `NoteMirrorTest` (šablóny v kópii, vyplnenie).
- Desktop (Linux, Xvfb): `--screenshots` kreslí `templates.png` (ponuka pri novej poznámke) a `template-editor.png`;
  smoke testy ich očakávajú.
- Windows, 2026-12-18 (AOT publish, stroj autora): `tools/smoke-windows.ps1` 39/39 – aplikácia beží, `--screenshots`
  nakreslil aj `templates.png` a `template-editor.png` (pruh aj okno editora šablón sa pod AOT vytvoria), čisté logy.
  Štart: medián 462 ms z 3 štartov (rozpočet 600); proti stavu pred šablónami nemerané striedavo (ADR 0023: tri
  štarty na rozdiel 20 ms nestačia).
- **Neoverené:** ručné prejdenie na Windows (výber v pruhu, vloženie na kurzor, Nastavenia → Tagy → Šablóny, uloženie
  a premenovanie v okne editora), telefón na zariadení.
