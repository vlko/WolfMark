# Generates src/WolfMark.App/Strings/*/Resources.resw, R.cs + the English fallback in src/WolfMark.Presentation
# and the Slovak table of src/WolfMark.Desktop.
# Usage: python3 tools/gen-strings.py src/WolfMark.App/Strings
# key: (en, sk)
S = {
 "AppTitle": ("WolfMark", "WolfMark"),
 "Search_Placeholder": ("Search…   #tag   @2026-10", "Hľadať…   #tag   @2026-10"),
 "Search_NoResults": ("No results", "Žiadne výsledky"),
 "Search_Semantic": ("similar", "podobné"),
 "Search_Hint": ("↑↓ to move · Enter to open · Esc to close", "↑↓ výber · Enter otvoriť · Esc zavrieť"),
 "Toolbar_NewNote": ("New note (Ctrl+N)", "Nová poznámka (Ctrl+N)"),
 "Toolbar_Calendar": ("Calendar (Ctrl+Shift+C)", "Kalendár (Ctrl+Shift+C)"),
 "Toolbar_Search": ("Search (Ctrl+K)", "Hľadať (Ctrl+K)"),
 "Toolbar_Settings": ("Settings", "Nastavenia"),
 "Toolbar_PreviousWeek": ("Previous week", "Predchádzajúci týždeň"),
 "Toolbar_NextWeek": ("Next week", "Nasledujúci týždeň"),
 "Mode_Raw": ("Raw", "Raw"),
 "Mode_Formatted": ("Formatted", "Formát"),
 "Mode_Tooltip": ("Switch editor mode (Ctrl+E)", "Prepnúť režim editora (Ctrl+E)"),
 "Tag_None": ("No tag", "Bez tagu"),
 "Tag_NewPlaceholder": ("Tag name, Enter to apply", "Názov tagu, Enter potvrdí"),
 "Tag_Invalid": ("Letters, digits and '-' only", "Len písmená, číslice a '-'"),
 "Tag_Color": ("Tag colour", "Farba tagu"),
 "Tag_ShowLabels": ("Show titles in calendar", "Zobraziť titulky v kalendári"),
 "Save_Saved": ("Saved", "Uložené"),
 "Save_Saving": ("Saving…", "Ukladá sa…"),
 "Save_Pending": ("Edited", "Upravené"),
 "Save_Error": ("Save failed", "Chyba ukladania"),
 "Save_New": ("New – created on first keystroke", "Nová – vznikne prvým znakom"),
 "Save_ReadOnly": ("Read only", "Len na čítanie"),
 "Save_CloudPending": ("Saved · waiting for OneDrive", "Uložené · čaká na OneDrive"),
 "Save_CloudSynced": ("Saved · in OneDrive", "Uložené · v OneDrive"),
 "Editor_Placeholder": ("Start writing…", "Začni písať…"),
 "Editor_AutomationName": ("Note text", "Text poznámky"),
 "ReadOnly_ClaudeTitle": ("Imported from Claude Code", "Importované z Claude Code"),
 "ReadOnly_ClaudeMessage": ("The sync regenerates this note, so it is read-only.", "Poznámku prepisuje synchronizácia, preto je len na čítanie."),
 "ReadOnly_CopyButton": ("Copy to my note", "Skopírovať do vlastnej poznámky"),
 "External_Title": ("Changed outside the app", "Zmenené mimo aplikácie"),
 "External_Message": ("The file changed on disk while you were editing.", "Súbor sa zmenil na disku počas tvojich úprav."),
 "External_Reload": ("Load from disk", "Načítať z disku"),
 "External_Keep": ("Keep mine", "Ponechať moje"),
 "External_Diff": ("Show difference", "Zobraziť rozdiel"),
 "Diff_Title": ("Changed outside the app", "Zmenené mimo aplikácie"),
 "Diff_Legend": ("− only here   + only in the file", "− len tu   + len v súbore"),
 "Diff_Gap": ("… {0} unchanged lines", "… nezmenené riadky: {0}"),
 "Diff_KeepMine": ("Keep mine", "Ponechať moju"),
 "Diff_TakeTheirs": ("Take the newer", "Vziať novšiu"),
 "Diff_SaveAsNew": ("Save mine as a new note", "Uložiť moju ako novú"),
 "Diff_Merge": ("Edit by hand", "Upraviť ručne"),
 "Diff_Close": ("Decide later", "Rozhodnúť neskôr"),
 "Diff_MineLabel": ("this computer", "tento počítač"),
 "Diff_TheirsLabel": ("file", "súbor"),
 "Merging_Title": ("Both versions are in the text", "V texte sú obe verzie"),
 "Merging_Message": ("The note is saved once the conflict markers (<<<<<<<, =======, >>>>>>>) are gone.", "Poznámka sa uloží, keď z nej zmiznú značky konfliktu (<<<<<<<, =======, >>>>>>>)."),
 "Status_Reloaded": ("Newer version loaded", "Načítaná novšia verzia"),
 "Deleted_Title": ("Note was deleted", "Poznámka bola zmazaná"),
 "Deleted_Message": ("The file no longer exists. Typing will create it again.", "Súbor už neexistuje. Ďalšou úpravou sa vytvorí znova."),
 "Conflict_Title": ("OneDrive conflict copy", "Konfliktná kópia OneDrive"),
 "Conflict_Message": ("This is a conflicting copy of {0}.", "Toto je konfliktná kópia súboru {0}."),
 "Conflict_OpenOriginal": ("Open original", "Otvoriť originál"),
 "Conflict_Discard": ("Move copy to Recycle Bin", "Presunúť kópiu do koša"),
 "Conflicts_Count": ("OneDrive conflicts: {0}", "Konflikty OneDrive: {0}"),
 "NonStandard_Title": ("Non-standard file name", "Neštandardný názov súboru"),
 "NonStandard_Message": ("Time is taken from the file; tag cannot be changed.", "Čas je podľa súboru; tag sa nedá zmeniť."),
 "History_Title": ("HISTORY", "HISTÓRIA"),
 "History_Today": ("TODAY", "DNES"),
 "History_Yesterday": ("YESTERDAY", "VČERA"),
 "History_Empty": ("No notes here yet", "Zatiaľ tu nie sú poznámky"),
 "History_OpenTasks": ("Open tasks", "Nedokončené"),
 "History_NoOpenTasks": ("No open tasks", "Žiadne nedokončené úlohy"),
 "Tasks_One": ("{0} open task", "{0} nedokončená úloha"),
 "Tasks_Few": ("{0} open tasks", "{0} nedokončené úlohy"),
 "Tasks_Many": ("{0} open tasks", "{0} nedokončených úloh"),
 "Task_Complete": ("Mark as done", "Označiť ako hotové"),
 "Task_CompleteFailed": ("The task could not be ticked off – the note has changed.", "Úlohu sa nepodarilo odškrtnúť – poznámka sa zmenila."),
 "History_ClearFilter": ("Clear filter", "Zrušiť filter"),
 "Menu_ChangeTag": ("Change tag", "Zmeniť tag"),
 "Menu_OpenInExplorer": ("Show in Explorer", "Zobraziť v Prieskumníkovi"),
 "Menu_CopyLink": ("Copy link", "Kopírovať odkaz"),
 "Menu_Delete": ("Move to trash", "Presunúť do koša"),
 "Delete_ConfirmTitle": ("Move this note to the trash?", "Presunúť poznámku do koša?"),
 "Find_Placeholder": ("Find in the note", "Hľadať v poznámke"),
 "Find_ReplacePlaceholder": ("Replace with", "Nahradiť čím"),
 "Find_Next": ("Next (Enter)", "Ďalší (Enter)"),
 "Find_Previous": ("Previous (Shift+Enter)", "Predchádzajúci (Shift+Enter)"),
 "Find_Replace": ("Replace", "Nahradiť"),
 "Find_ReplaceAll": ("Replace all", "Nahradiť všetky"),
 "Find_MatchCase": ("Match case", "Rozlišovať veľkosť písmen"),
 "Find_NoResults": ("No results", "Nič sa nenašlo"),
 "Find_Count": ("{0} of {1}", "{0} z {1}"),
 "Find_Replaced": ("{0} replaced", "Nahradené: {0}"),
 "Settings_Trash": ("Trash", "Kôš"),
 "Trash_Intro": ("Deleted notes stay here, in a folder next to your notes (.wolfmark/trash), until you restore or remove them.", "Zmazané poznámky ostávajú tu, v priečinku pri poznámkach (.wolfmark/trash), kým ich neobnovíš alebo neodstrániš."),
 "Trash_Empty": ("The trash is empty.", "Kôš je prázdny."),
 "Trash_Summary": ("{0} in the trash, {1}", "V koši: {0}, {1}"),
 "Trash_Untitled": ("(no text)", "(bez textu)"),
 "Trash_Details": ("{0} · deleted {1}", "{0} · zmazané {1}"),
 "Trash_Restore": ("Restore", "Obnoviť"),
 "Trash_Restored": ("Restored: {0}", "Obnovené: {0}"),
 "Trash_Remove": ("Remove", "Odstrániť"),
 "Trash_RemoveConfirm": ("Remove for good?", "Odstrániť natrvalo?"),
 "Trash_EmptyAll": ("Empty the trash", "Vyprázdniť kôš"),
 "Trash_EmptyConfirm": ("Remove all {0}?", "Odstrániť všetky ({0})?"),
 "Trash_ToSystemBin": ("Removed notes go to the Windows Recycle Bin.", "Odstránené poznámky idú do Koša Windows."),
 "Trash_ForGood": ("Removed notes are deleted for good – there is no recycle bin for this folder.", "Odstránené poznámky sa zmažú natrvalo – pre tento priečinok systém kôš nemá."),
 "Trash_Retention": ("Remove notes from the trash automatically", "Automaticky odstraňovať poznámky z koša"),
 "Trash_RetentionNever": ("Never", "Nikdy"),
 "Trash_RetentionDays": ("After {0} days", "Po {0} dňoch"),
 "Trash_Failed": ("That did not work: {0}", "Nepodarilo sa: {0}"),
 "Common_Cancel": ("Cancel", "Zrušiť"),
 "Common_Save": ("Save", "Uložiť"),
 "Common_Close": ("Close", "Zavrieť"),
 "Common_Today": ("Today", "Dnes"),
 "Common_Yes": ("Yes", "Áno"),
 "Calendar_Year": ("Year", "Rok"),
 "Calendar_Month": ("Month", "Mesiac"),
 "Calendar_Close": ("Close calendar (Esc)", "Zavrieť kalendár (Esc)"),
 "Calendar_AllTags": ("All tags", "Všetky tagy"),
 "Calendar_Previous": ("Previous", "Predchádzajúci"),
 "Calendar_Next": ("Next", "Nasledujúci"),
 "Notes_One": ("{0} note", "{0} poznámka"),
 "Notes_Few": ("{0} notes", "{0} poznámky"),
 "Notes_Many": ("{0} notes", "{0} poznámok"),
 "Notes_None": ("no notes", "bez poznámok"),
 "Untagged": ("untagged", "bez tagu"),
 "Indexing_Progress": ("Indexing {0}/{1}", "Indexujem {0}/{1}"),
 "Index_Ready": ("Index ready", "Index pripravený"),
 "Claude_CleanupTitle": ("Claude Code deletes old transcripts", "Claude Code maže staré prepisy"),
 "Claude_CleanupMessage": ("cleanupPeriodDays is {0}; older prompts cannot be imported.", "cleanupPeriodDays je {0}; staršie prompty sa nedajú naimportovať."),
 "Claude_CleanupFix": ("Keep 365 days", "Uchovávať 365 dní"),
 "Claude_FormatTitle": ("The Claude Code import does not understand some transcripts", "Import z Claude Code nerozumie niektorým transkriptom"),
 "Claude_FormatMessage": ("Transcripts: {0} (Claude Code {1}). Their notes may be incomplete or missing – check for a WolfMark update.", "Transkripty: {0} (Claude Code {1}). Ich poznámky môžu byť neúplné alebo chýbať – pozrite, či nie je nová verzia WolfMarku."),
 "Claude_TurnInterrupted": ("interrupted", "prerušené"),
 "Claude_TurnUnfinished": ("unfinished", "nedokončené"),
 "Claude_FormatWarning": ("The import does not understand this transcript (Claude Code {0}): {1}. Something may be missing here – WolfMark needs an update.", "Import tomuto transkriptu nerozumie (Claude Code {0}): {1}. Niečo tu môže chýbať – WolfMark treba aktualizovať."),
 "Claude_FormatUnreadable": ("records without a time", "záznamy bez času"),
 "Claude_FormatNoPrompts": ("no prompts found", "nenašli sa prompty"),
 "Claude_FormatNoTurnEnd": ("no end of a turn found", "nenašiel sa koniec ťahu"),
 "Claude_FormatNoContent": ("answers without readable content", "odpovede bez čitateľného obsahu"),
 "Claude_TraceFiles": ("files", "súbory"),
 "Claude_TraceCommands": ("commands", "príkazy"),
 "Claude_TraceTests": ("tests", "testy"),
 "Claude_TraceCommit": ("commit", "commit"),
 "Claude_TraceAgents": ("subagents", "podagenti"),
 "Claude_TraceWeb": ("web", "web"),
 "Claude_Compacted": ("context compacted", "kontext zhustený"),
 "Claude_CompactManual": ("by hand", "ručne"),
 "Claude_CompactAuto": ("automatically", "automaticky"),
 "Settings_Title": ("Settings", "Nastavenia"),
 "Settings_Notes": ("Notes folder", "Priečinok poznámok"),
 "Settings_Browse": ("Change…", "Zmeniť…"),
 "Settings_MoveTitle": ("Change notes folder", "Zmena priečinka poznámok"),
 "Settings_MoveMessage": ("Move existing notes to the new folder, or just switch to it?", "Presunúť existujúce poznámky do nového priečinka, alebo len prepnúť?"),
 "Settings_Move": ("Move notes", "Presunúť poznámky"),
 "Settings_Switch": ("Just switch", "Len prepnúť"),
 "Settings_RestartRequired": ("Restart the app to apply this change.", "Zmena sa prejaví po reštarte aplikácie."),
 "Settings_Restart": ("Restart now", "Reštartovať"),
 "Common_Ok": ("OK", "OK"),
 "Settings_MoveFailed": ("The notes could not be moved, the original folder was kept: {0}", "Poznámky sa nepodarilo presunúť, pôvodný priečinok ostal: {0}"),
 "Settings_Appearance": ("Appearance", "Vzhľad"),
 "Settings_Theme": ("Theme", "Téma"),
 "Settings_ThemeSystem": ("System", "Systém"),
 "Settings_ThemeLight": ("Light", "Svetlá"),
 "Settings_ThemeDark": ("Dark", "Tmavá"),
 "Settings_Language": ("Language", "Jazyk"),
 "Settings_LanguageSystem": ("System", "Podľa systému"),
 "Settings_Editor": ("Editor", "Editor"),
 "Settings_FontFamily": ("Font", "Písmo"),
 "Editor_DropImage": ("Insert image", "Vložiť obrázok"),
 "Editor_OpenImage": ("Double-click to open", "Dvojklikom otvoríte"),
 "Editor_FoldMore": ("Show all (+{0})", "Zobraziť všetko (+{0})"),
 "Editor_FoldLess": ("Show less", "Zobraziť menej"),
 "Settings_Monospace": ("Monospaced font for all text", "Písmo s pevnou šírkou pre celý text"),
 "Settings_LineNumbers": ("Line numbers", "Čísla riadkov"),
 "Settings_MonoFont": ("Monospaced font", "Písmo s pevnou šírkou"),
 "MonoFont_Filter": ("Filter fonts", "Filtrovať písma"),
 "MonoFont_Loading": ("Loading installed fonts…", "Načítavam nainštalované písma…"),
 "Settings_FontSize": ("Font size (Ctrl + / Ctrl −)", "Veľkosť písma (Ctrl + / Ctrl −)"),
 "Settings_ColorEmoji": ("Colour emoji", "Farebné emotikony"),
 "Settings_TextWidth": ("Text width", "Šírka textu"),
 "Settings_TextWidthFull": ("Whole window", "Celé okno"),
 "Settings_TextWidthChars": ("About {0} characters", "Približne {0} znakov"),
 "Settings_TextWidthHint": ("For wide monitors: long lines wrap at the chosen length and the text sits centred in the window, which is easier to read.", "Pre široké monitory: dlhé riadky sa zalomia na zvolenú dĺžku a text sa vycentruje v okne, takže sa ľahšie číta."),
 "Settings_DefaultMode": ("Default mode", "Predvolený režim"),
 "Settings_ClaudeCode": ("Claude Code import", "Import z Claude Code"),
 "Settings_ClaudeEnabled": ("Import prompts", "Importovať prompty"),
 "Settings_ClaudePath": (".claude folder (empty = default)", "Priečinok .claude (prázdne = predvolený)"),
 "Settings_ClaudeExcluded": ("Excluded projects – one path prefix per line", "Vylúčené projekty – jedna cesta na riadok"),
 "Settings_ClaudeRedact": ("Redact secrets (API keys, passwords)", "Skryť citlivé údaje (API kľúče, heslá)"),
 "Settings_ClaudeAnswers": ("Import Claude's final answer under each prompt", "Importovať Claudovu záverečnú odpoveď pod každý prompt"),
 "Settings_ClaudeCompact": ("Import the summary written when the context is compacted (/compact)", "Importovať zhrnutie zapísané pri zhustení kontextu (/compact)"),
 "Settings_ClaudeInterval": ("Sync interval (minutes)", "Interval synchronizácie (minúty)"),
 "Settings_ClaudeWatch": ("Watch transcripts in real time", "Sledovať prepisy v reálnom čase"),
 "Settings_ClaudeSyncNow": ("Sync now", "Synchronizovať teraz"),
 "Share_NoticeTitle": ("Shared from the phone", "Zdieľané z telefónu"),
 "Share_NoticeMany": ("{0} new shares; the latest: {1}", "{0} nových zdieľaní; posledné: {1}"),
 "Share_NoticeOpen": ("Open", "Otvoriť"),
 "Settings_Share": ("Sharing from the phone", "Zdieľanie z telefónu"),
 "Settings_ShareEnabled": ("Receive shares over the local network", "Prijímať zdieľania cez lokálnu sieť"),
 "Settings_ShareHint": ("The Android app sends what you share straight to this computer when both are on the same network, and through OneDrive otherwise. The phone finds this computer through a file in the notes folder (.wolfmark/share), so the notes must be in OneDrive. Windows may ask to allow WolfMark through the firewall – allow private networks.", "Aplikácia pre Android pošle zdieľaný obsah priamo tomuto počítaču, keď sú oba v tej istej sieti, inak cez OneDrive. Telefón nájde tento počítač podľa súboru v priečinku poznámok (.wolfmark/share), poznámky preto musia byť v OneDrive. Windows sa môže opýtať, či WolfMarku povoliť prístup cez bránu firewall – povoľte súkromné siete."),
 "Settings_SharePort": ("Port", "Port"),
 "Settings_ShareNewKey": ("Replace the encryption key (disconnects devices that have the old one)", "Vymeniť šifrovací kľúč (odpojí zariadenia so starým)"),
 "Settings_ShareNewKeyHint": ("Only needed when a device should no longer be able to send here – a lost phone, for example. The key is made on its own when receiving is first switched on. Your phone picks the new one up through OneDrive at its next refresh; until then its shares arrive through OneDrive.", "Treba len vtedy, keď niektoré zariadenie už nemá mať možnosť sem posielať – napríklad stratený telefón. Kľúč sa vytvorí sám pri prvom zapnutí príjmu. Váš telefón si nový prevezme cez OneDrive pri najbližšom obnovení; dovtedy jeho zdieľania prichádzajú cez OneDrive."),
 "Settings_Index": ("Index", "Index"),
 "Settings_IndexRebuild": ("Rebuild index", "Znovu postaviť index"),
 "Settings_OneDrive": ("OneDrive", "OneDrive"),
 "Settings_OneDrivePersonal": ("Personal OneDrive: {0}", "Osobný OneDrive: {0}"),
 "Settings_OneDriveBusiness": ("Work or school OneDrive: {0}", "Pracovný alebo školský OneDrive: {0}"),
 "Settings_OneDriveNotes": ("Notes: {0}, online only: {1}", "Poznámky: {0}, z toho len online: {1}"),
 "Settings_OneDriveConflicts": ("Conflict copies: {0}", "Konfliktné kópie: {0}"),
 "Settings_OneDriveKept": ("The notes folder is always kept on this device.", "Priečinok poznámok je vždy ponechaný na tomto zariadení."),
 "Settings_OneDriveOnDemand": ("Files On-Demand: OneDrive may keep notes online only.", "Súbory na požiadanie: OneDrive môže nechať poznámky len online."),
 "Settings_OneDriveFullScan": ("Whole folder checked: {0}", "Celý priečinok skontrolovaný: {0}"),
 "Settings_OneDriveRecentScan": ("Last days checked: {0}", "Posledné dni skontrolované: {0}"),
 "Settings_OneDriveNever": ("not yet", "zatiaľ nie"),
 "Settings_OneDriveCheck": ("Check the folder", "Skontrolovať priečinok"),
 "Settings_OneDriveCheckHint": ("Compares every note in the folder with the index – for when something OneDrive brought does not show up. The last days are checked on their own whenever you return to the window.", "Porovná všetky poznámky v priečinku s indexom – keď sa neukázalo niečo, čo priniesol OneDrive. Posledné dni sa kontrolujú samy pri každom návrate do okna."),
 "Settings_IndexSemanticOn": ("Semantic search: on", "Sémantické vyhľadávanie: zapnuté"),
 "Settings_IndexSemanticOff": ("Semantic search: off – no embedding model installed", "Sémantické vyhľadávanie: vypnuté – chýba embedding model"),
 "Settings_Tags": ("Tags", "Tagy"),
 "Settings_Saved": ("Settings saved", "Nastavenia uložené"),
 "Status_Synced": ("Claude Code: {0} new, {1} updated", "Claude Code: {0} nových, {1} aktualizovaných"),
 "Week_Label": ("Week {0}", "Týždeň {0}"),
 "Calendar_Expand": ("Show the whole month (Ctrl+Shift+C)", "Zobraziť celý mesiac (Ctrl+Shift+C)"),
 "Calendar_Collapse": ("Show the week (Ctrl+Shift+C)", "Zobraziť týždeň (Ctrl+Shift+C)"),
 "Rail_All": ("All", "Všetko"),
 "Rail_Show": ("Show all tags", "Zobraziť všetky tagy"),
 "Editor_Modified": ("edited {0}", "upravené {0}"),
 "Day_Open": ("Day page: the whole day on one page (Ctrl+Shift+D)", "Stránka dňa: celý deň na jednej stránke (Ctrl+Shift+D)"),
 "Day_Close": ("Close the day page (Ctrl+Shift+D, Esc)", "Zavrieť stránku dňa (Ctrl+Shift+D, Esc)"),
 "Day_Button": ("Day", "Deň"),
 "Day_Title": ("Day page", "Stránka dňa"),
 "Day_Notes": ("notes", "poznámky"),
 "Day_OpenNote": ("Open", "Otvoriť"),
 "Settings_WorkHours": ("Working hours", "Pracovný čas"),
 "Settings_WorkHoursEnabled": ("Shade the time outside working hours on the day page", "Vyznačiť čas mimo pracovných hodín na stránke dňa"),
 "Settings_WorkFrom": ("From", "Od"),
 "Settings_WorkTo": ("To", "Do"),
 "Settings_WorkDays": ("Working days", "Pracovné dni"),
 "Day_Finished": ("finished", "dokončené"),
 "Day_Edited": ("edited", "upravené"),
 "Day_Empty": ("No notes on this day", "Na tento deň nie sú poznámky"),
 "Day_Previous": ("Previous day with notes", "Predchádzajúci deň s poznámkami"),
 "Day_Next": ("Next day with notes", "Nasledujúci deň s poznámkami"),
 "FullView_Enter": ("Full view (F11)", "Celé okno (F11)"),
 "FullView_Exit": ("Leave full view (F11, Esc)", "Ukončiť celé okno (F11, Esc)"),
 "FullView_EnterMac": ("Full view (⌃⌘F)", "Celé okno (⌃⌘F)"),
 "FullView_ExitMac": ("Leave full view (⌃⌘F, Esc)", "Ukončiť celé okno (⌃⌘F, Esc)"),
 "FullView_Title": ("Full view", "Celé okno"),
 "FullView_Created": ("created {0}", "vytvorené {0}"),
 "Editor_Continues": ("continues", "pokračuje"),
 "Toolbar_NewNoteShort": ("New", "Nová"),
 "Menu_Cut": ("Cut", "Vystrihnúť"),
 "Menu_Copy": ("Copy", "Kopírovať"),
 "Menu_Paste": ("Paste", "Prilepiť"),
 "Menu_SelectAll": ("Select all", "Vybrať všetko"),
 "Format_Bold": ("Bold (Ctrl+B)", "Tučné (Ctrl+B)"),
 "Format_Italic": ("Italic (Ctrl+I)", "Kurzíva (Ctrl+I)"),
 "Format_Strike": ("Strikethrough", "Prečiarknuté"),
 "Format_Code": ("Code", "Kód"),
 "Format_Link": ("Link (select text + Ctrl+K)", "Odkaz (označ text + Ctrl+K)"),
 "Format_Task": ("Task (Ctrl+Shift+L)", "Úloha (Ctrl+Shift+L)"),
 "Format_Paragraph": ("Paragraph", "Odsek"),
 "Format_H1": ("Heading 1", "Nadpis 1"),
 "Format_H2": ("Heading 2", "Nadpis 2"),
 "Format_H3": ("Heading 3", "Nadpis 3"),
 "Format_Quote": ("Quote", "Citácia"),
 "Format_Bullet": ("Bulleted list", "Odrážkový zoznam"),
 "Format_Numbered": ("Numbered list", "Číslovaný zoznam"),
 "Proofing_Toggle": ("Spell check", "Kontrola pravopisu"),
 "Spell_AddToDictionary": ("Add to dictionary", "Pridať do slovníka"),
 "Spell_Ignore": ("Ignore", "Ignorovať"),
 "Spell_NoSuggestions": ("No suggestions", "Žiadne návrhy"),
 "History_Created": ("created {0}", "vznik {0}"),
 "Copy_Plain": ("Copy as plain text", "Kopírovať ako text"),
 "Copy_Html": ("Copy as HTML", "Kopírovať ako HTML"),
 "Status_ClaudeOff": ("Claude Code: off", "Claude Code: vypnuté"),
 "Status_ClaudeMissing": ("Claude Code: .claude folder not found", "Claude Code: priečinok .claude neexistuje"),
 "Status_ClaudeWaiting": ("Claude Code: waiting for the first sync", "Claude Code: čaká na prvú synchronizáciu"),
 "Status_ClaudeSynced": ("Claude Code · {0}", "Claude Code · {0}"),
 "Status_ClaudeChanges": ("{0} new, {1} updated", "{0} nových, {1} aktualizovaných"),
 "Status_ClaudeFailed": ("Claude Code: sync failed at {0}", "Claude Code: synchronizácia zlyhala o {0}"),
 "Status_ClaudeSyncNow": ("Sync now", "Synchronizovať teraz"),
 "Status_NotesFolder": ("Notes folder", "Priečinok poznámok"),
 "Settings_Diagnostics": ("Diagnostics", "Diagnostika"),
 "Settings_CopyDiagnostics": ("Copy diagnostic info", "Kopírovať diagnostické údaje"),
 "Settings_TestNotice": ("Show test notice", "Zobraziť testovacie upozornenie"),
 "TestNotice_Title": ("Test notice", "Testovacie upozornenie"),
 "TestNotice_Message": ("Notices appear here, above the status bar. Close it with ✕.", "Upozornenia sa zobrazujú tu, nad stavovou lištou. Zavrieš ho cez ✕."),
 "TestNotice_Action": ("Action", "Akcia"),
 "Settings_AppIcon": ("App icon", "Ikona aplikácie"),
 "Icon_RisoWhite": ("WolfMark W (light)", "WolfMark W (svetlá)"),
 "Icon_RisoBlue": ("WolfMark W", "WolfMark W"),
 "Icon_TagStrokes": ("W in tag colours", "W vo farbách tagov"),
 "Icon_CalendarW": ("Calendar with W", "Kalendár s W"),
 "Icon_PencilW": ("Pencil writing W", "Ceruzka píše W"),
 "Icon_Wolf": ("Wolf", "Vlk"),
 "Icon_WolfPencil": ("Wolf with pencil", "Vlk s ceruzkou"),
 "Icon_WeekBand": ("Week band", "Týždenný pás"),
 "Icon_NotebookCalendar": ("Notebook with calendar", "Zápisník s kalendárom"),
 "Icon_CalendarPage": ("Tear-off calendar", "Trhací kalendár"),
 "Icon_CalendarPencil": ("Calendar with pencil", "Kalendár s ceruzkou"),
 "Icon_WolfInk": ("Wolf mark", "Znak vlka"),
 "Icon_WolfCheck": ("Checkbox with ears", "Zaškrtávacie políčko s ušami"),
 "Error_Title": ("Something went wrong", "Niečo sa pokazilo"),
 "Error_Settings": ("Settings could not be opened: {0}", "Nastavenia sa nepodarilo otvoriť: {0}"),
 "Error_SettingsInvalid": ("The settings file was damaged, so the defaults are used – check the notes folder in Settings. The old file was kept as {0}", "Súbor nastavení bol poškodený, platia predvolené hodnoty – skontroluj priečinok poznámok v Nastaveniach. Pôvodný súbor ostal ako {0}"),
 "Error_Startup": ("The notes could not be loaded – history, calendar and search stay empty: {0}", "Poznámky sa nepodarilo načítať – história, kalendár a hľadanie ostanú prázdne: {0}"),
 "Week_NoTag": ("No tag", "Bez tagu"),
 "Settings_System": ("Windows", "Windows"),
 "Settings_StartWithWindows": ("Start with Windows", "Spustiť pri štarte Windows"),
 "Settings_CloseToTray": ("Closing the window keeps WolfMark running in the notification area", "Zatvorenie okna nechá WolfMark bežať v oblasti oznámení"),
 "Settings_StartAtLogin": ("Start when I sign in", "Spustiť po prihlásení"),
 "Settings_StartAtLoginFailed": ("Start at sign-in could not be changed: {0}", "Spúšťanie po prihlásení sa nepodarilo zmeniť: {0}"),
 "Settings_StartupFailed": ("Start with Windows could not be changed: {0}", "Spúšťanie pri štarte Windows sa nepodarilo zmeniť: {0}"),
 "Tray_Show": ("Show WolfMark", "Zobraziť WolfMark"),
 "Tray_Settings": ("Settings…", "Nastavenia…"),
 "Tray_Exit": ("Exit", "Ukončiť"),
 "QuickNote_Title": ("Quick note", "Rýchla poznámka"),
 "QuickNote_Hint": ("Saved as you type · Esc or Ctrl+Enter closes", "Ukladá sa priebežne · Esc alebo Ctrl+Enter zavrie"),
 "QuickNote_HintMac": ("Saved as you type · Esc or ⌘↩ closes", "Ukladá sa priebežne · Esc alebo ⌘↩ zavrie"),
 "QuickNote_OpenInMain": ("Continue in the main window", "Pokračovať v hlavnom okne"),
 "Settings_QuickNote": ("Quick note", "Rýchla poznámka"),
 "Settings_QuickNoteHotkey": ("Global shortcut opens a quick note", "Globálna skratka otvorí rýchlu poznámku"),
 "Settings_QuickNoteHotkeyHint": ("Click the box and press the shortcut: Ctrl, Alt or Win with a letter, digit, F1–F24 or Space. It works while WolfMark runs, also hidden in the notification area.", "Klikni do poľa a stlač skratku: Ctrl, Alt alebo Win s písmenom, číslicou, F1–F24 alebo medzerníkom. Funguje, kým WolfMark beží, aj skrytý v oblasti oznámení."),
 "Settings_QuickNoteRecording": ("Press the shortcut…", "Stlač skratku…"),
 "Settings_QuickNoteTaken": ("The shortcut {0} is used by another app – choose another one in Settings → General.", "Skratku {0} používa iná aplikácia – zvoľ inú v Nastaveniach → Všeobecné."),
 "Settings_QuickNoteCommand": ("Assign this command to a keyboard shortcut in the system settings (GNOME, KDE: Keyboard → Custom shortcuts; macOS: the Shortcuts app). It opens a quick note in the running WolfMark, or starts it.", "Priraď tento príkaz klávesovej skratke v nastaveniach systému (GNOME, KDE: Klávesnica → Vlastné skratky; macOS: aplikácia Skratky). Otvorí rýchlu poznámku v bežiacom WolfMarku alebo ho spustí."),
 "Settings_QuickNoteCopy": ("Copy command", "Kopírovať príkaz"),
 "Link_New": ("New note", "Nová poznámka"),
 "Link_Today": ("Today", "Dnes"),
 "Link_Search": ("Search", "Hľadať"),
 "Backlinks_Button": ("Linked from {0}", "Odkazuje sem: {0}"),
 "Backlinks_Tooltip": ("Notes that link to this one", "Poznámky, ktoré odkazujú na túto"),
 "Menu_OpenNoteLink": ("Open linked note", "Otvoriť odkazovanú poznámku"),
 "Link_NoteMissing": ("The linked note does not exist: {0}", "Odkazovaná poznámka neexistuje: {0}"),
 "Link_Invalid": ("This is not a WolfMark link: {0}", "Toto nie je odkaz WolfMarku: {0}"),
 "Menu_CopyAppLink": ("Copy wolfmark:// link", "Kopírovať odkaz wolfmark://"),
 "Settings_LinkProtocol": ("wolfmark:// links open WolfMark", "Odkazy wolfmark:// otvárajú WolfMark"),
 "Settings_LinkProtocolHint": ("Links to a day or a note from other apps – a browser, Outlook, OneNote. Copy one from the history's menu. Only one copy of WolfMark can own them: the one switched on last.", "Odkazy na deň alebo poznámku z iných aplikácií – prehliadača, Outlooku, OneNote. Skopíruješ ho z ponuky v histórii. Patriť môžu len jednej kópii WolfMarku: tej, ktorá ich zapla posledná."),
 "Settings_LinkProtocolMac": ("On macOS the app registers wolfmark:// links itself.", "Na macOS odkazy wolfmark:// registruje aplikácia sama."),
 "Settings_LinkProtocolFailed": ("wolfmark:// links could not be changed: {0}", "Odkazy wolfmark:// sa nepodarilo zmeniť: {0}"),
 "History_External": ("external", "externý"),
 "Menu_Open": ("Open", "Otvoriť"),
 "Menu_OpenLink": ("Open link in browser", "Otvoriť odkaz v prehliadači"),
 "Menu_OpenFolder": ("Open folder", "Otvoriť priečinok"),
 "Settings_Use24HourTime": ("24-hour time", "24-hodinový čas"),
 "Settings_DateFormatsFromLanguage": ("Dates and times in the app's language (off: system region)", "Dátumy a čas v jazyku aplikácie (vypnuté: podľa regiónu systému)"),
 "Menu_RemoveFromHistory": ("Remove from history", "Odstrániť z histórie"),
 "ExtFile_Created": ("Created {0}", "Vytvorený {0}"),
 "ExtFile_Modified": ("Modified {0}", "Zmenený {0}"),
 "ExtFile_Words": ("{0} words", "{0} slov"),
 "ExtFile_OpenFailed": ("{0} could not be opened", "Súbor {0} sa nepodarilo otvoriť"),
 "ExtFile_SaveFailed": ("{0} could not be saved", "Súbor {0} sa nepodarilo uložiť"),
 "ExtFile_Missing": ("The file {0} does not exist", "Súbor {0} neexistuje"),
 "ExtFile_Save": ("Save (Ctrl+S)", "Uložiť (Ctrl+S)"),
 "ExtFile_SaveMac": ("Save (⌘S)", "Uložiť (⌘S)"),
 "ExtFile_Badge": ("External file · not saved on its own", "Externý súbor · neukladá sa sám"),
 "ExtFile_CopyMessage": ("This file is outside your notes folder. A copy in today's notes keeps the file's name and behaves like every note: it saves on its own and shows in the calendar. The original file stays as it is.", "Tento súbor je mimo priečinka poznámok. Kópia v dnešných poznámkach si nechá meno súboru a správa sa ako každá poznámka: ukladá sa sama a je v kalendári. Pôvodný súbor zostane tak, ako je."),
 "ExtFile_CopyButton": ("Copy to my notes", "Skopírovať do mojich poznámok"),
 "ExtFile_CloseTitle": ("Save changes to {0}?", "Uložiť zmeny v súbore {0}?"),
 "ExtFile_DontSave": ("Don't save", "Neuložiť"),
 "ExtFile_DeletedTitle": ("The file was deleted or moved", "Súbor bol zmazaný alebo presunutý"),
 "ExtFile_DeletedMessage": ("Save writes it again to the same place.", "Uložením sa zapíše znova na to isté miesto."),
 "Settings_Files": ("Markdown files", "Markdown súbory"),
 "Settings_General": ("General", "Všeobecné"),
 "Settings_IndexDiagnostics": ("Index & diagnostics", "Index a diagnostika"),
 "Settings_FileAssociation": ("Open .md files in WolfMark", "Otvárať .md súbory vo WolfMark"),
 "Settings_FileAssociationHint": ("Windows asks you to confirm: choose WolfMark for .md in Default apps.", "Windows chce voľbu potvrdiť: v Predvolených aplikáciách vyber pre .md WolfMark."),
 "Settings_FileAssociationHintDesktop": ("WolfMark becomes the default app for Markdown files.", "WolfMark sa stane predvolenou aplikáciou pre Markdown súbory."),
 "Settings_FileAssociationDefault": ("Default apps…", "Predvolené aplikácie…"),
 "Settings_FileAssociationFailed": ("The .md file association could not be changed: {0}", "Priradenie .md súborov sa nepodarilo zmeniť: {0}"),
 "Settings_Portable": ("Portable mode", "Prenosný režim"),
 "Settings_PortableTitle": ("Portable", "Prenosná verzia"),
 "Settings_PortableOff": ("Off – the data is stored in your user profile.", "Vypnutý – dáta sú uložené v profile používateľa."),
 "Settings_PortableOn": ("On – all data is in {0}", "Zapnutý – všetky dáta sú v {0}"),
 "Settings_PortableEnable": ("Switch to portable mode…", "Prepnúť na prenosný režim…"),
 "Settings_PortableDisable": ("Leave portable mode…", "Ukončiť prenosný režim…"),
 "Settings_PortableEnableWarning": (
  "Notes, settings and the search index are copied next to the app:\n{0}\n\n"
  "• From then on the app reads and writes only there. With Copy the original notes stay where they are but are no longer updated – you will have two diverging copies.\n"
  "• With Move the original notes folder goes to the Recycle Bin once the copy is verified. The settings in your user profile stay.\n"
  "• Notes in the portable folder are not synchronised by OneDrive.\n"
  "• Start at sign-in and the .md file association are removed – they are not available in portable mode.\n"
  "• Deleted notes go to .wolfmark/trash in the portable folder, not to the system Recycle Bin.\n"
  "• Deleting WolfMark.portable.json next to the app returns to the previous data, without the changes made in portable mode.\n\n"
  "The app restarts afterwards.",
  "Poznámky, nastavenia a index vyhľadávania sa skopírujú vedľa aplikácie:\n{0}\n\n"
  "• Odvtedy aplikácia číta a zapisuje len tam. Pri Kopírovať pôvodné poznámky ostanú na mieste, ale už sa nebudú aktualizovať – vzniknú dve rozbiehajúce sa kópie.\n"
  "• Pri Presunúť pôjde pôvodný priečinok poznámok po overení kópie do koša. Nastavenia v profile používateľa ostanú.\n"
  "• Poznámky v prenosnom priečinku nesynchronizuje OneDrive.\n"
  "• Spúšťanie po prihlásení a priradenie .md súborov sa zrušia – v prenosnom režime nie sú dostupné.\n"
  "• Zmazané poznámky idú do .wolfmark/trash v prenosnom priečinku, nie do systémového koša.\n"
  "• Zmazaním WolfMark.portable.json vedľa aplikácie sa vrátiš k pôvodným dátam, bez zmien z prenosného režimu.\n\n"
  "Aplikácia sa potom reštartuje."),
 "Settings_PortableDisableWarning": (
  "Notes, settings and the search index are copied back to this computer. Notes:\n{0}\n\n"
  "• A note that differs in that folder goes to the Recycle Bin and the portable version takes its place. Notes deleted in portable mode stay there.\n"
  "• The portable folder {1} is kept – delete it yourself when you no longer need it.\n"
  "• Start at sign-in and the .md file association stay off; you can switch them on again.\n\n"
  "The app restarts afterwards.",
  "Poznámky, nastavenia a index vyhľadávania sa skopírujú späť do tohto počítača. Poznámky:\n{0}\n\n"
  "• Poznámka, ktorá sa v tom priečinku líši, pôjde do koša a nahradí ju verzia z prenosného režimu. Poznámky zmazané v prenosnom režime tam ostanú.\n"
  "• Prenosný priečinok {1} ostane – zmaž ho sám, keď ho už nebudeš potrebovať.\n"
  "• Spúšťanie po prihlásení a priradenie .md súborov ostanú vypnuté; môžeš ich znova zapnúť.\n\n"
  "Aplikácia sa potom reštartuje."),
 "Settings_PortableCopy": ("Copy", "Kopírovať"),
 "Settings_PortableMove": ("Move", "Presunúť"),
 "Settings_PortableCopyBack": ("Copy back", "Skopírovať späť"),
 "Settings_PortableProgress": ("Copying… {0} files", "Kopíruje sa… {0} súborov"),
 "Settings_PortableFailed": ("Portable mode could not be switched: {0}", "Prenosný režim sa nepodarilo prepnúť: {0}"),
 "Settings_PortableCleanupFailed": ("Portable mode is on, but the original notes could not be moved to the Recycle Bin: {0}", "Prenosný režim je zapnutý, ale pôvodné poznámky sa nepodarilo presunúť do koša: {0}"),
 "Settings_PortableNotWritable": ("Not available: the app folder {0} is not writable. Copy the app to a folder you can write to, e.g. a USB drive.", "Nedostupné: do priečinka aplikácie {0} sa nedá zapisovať. Skopíruj aplikáciu do zapisovateľného priečinka, napr. na USB kľúč."),
 "Settings_PortableAppBundle": ("Not available for an app installed in Applications.", "Nedostupné pre aplikáciu nainštalovanú v Applications."),
 "Settings_PortableUnavailable": ("Not available in portable mode – it writes to this computer's system settings.", "V prenosnom režime nie je dostupné – zapisuje do systému tohto počítača."),
 "Settings_TagsIntro": ("A note's tag is in its file name. Renaming a tag renames the files of all its notes; the text of the notes is not changed.", "Tag poznámky je v názve jej súboru. Premenovanie tagu premenuje súbory všetkých jeho poznámok; text poznámok sa nemení."),
 "Settings_TagsNone": ("No tags yet.", "Zatiaľ žiadne tagy."),
 "Settings_TagsRename": ("Rename", "Premenovať"),
 "Settings_TagsSame": ("The new name is the same as the old one.", "Nový názov je rovnaký ako pôvodný."),
 "Settings_TagsReserved": ("#ClaudeCode belongs to the Claude Code sync and cannot be renamed.", "#ClaudeCode patrí synchronizácii Claude Code, nedá sa premenovať."),
 "Settings_TagsRenameWarning": ("Notes with #{0} ({2}) will be renamed to #{1}, e.g. {0}_1403.md → {1}_1403.md. The colour stays. If a file cannot be renamed, the notes already renamed go back.", "Poznámky s #{0} ({2}) sa premenujú na #{1}, napr. {0}_1403.md → {1}_1403.md. Farba ostane. Ak sa niektorý súbor nedá premenovať, už premenované poznámky sa vrátia späť."),
 "Settings_TagsMergeWarning": ("#{1} already exists ({3}). The notes with #{0} ({2}) will join it and take its colour; #{0} disappears. If a file cannot be renamed, the notes already renamed go back.", "#{1} už existuje ({3}). Poznámky s #{0} ({2}) sa k nemu pridajú a dostanú jeho farbu; #{0} zmizne. Ak sa niektorý súbor nedá premenovať, už premenované poznámky sa vrátia späť."),
 "Settings_TagsNewPlaceholder": ("New tag", "Nový tag"),
 "Settings_TagsAdd": ("Add", "Pridať"),
 "Settings_TagsExists": ("#{0} already exists.", "#{0} už existuje."),
 "Settings_TagsAdded": ("#{0} added – pick it for a note in the tag picker.", "#{0} je pridaný – poznámke ho priradíš vo výbere tagu."),
 "Settings_TagsUnused": ("no notes", "bez poznámok"),
 "Settings_TagsMergeNote": ("Renaming a tag to one that already exists merges them: the notes get its name and colour.", "Premenovanie tagu na tag, ktorý už existuje, ich zlúči: poznámky dostanú jeho názov a farbu."),
 "Settings_TagsMenu": ("Colour and rename", "Farba a premenovanie"),
 "Settings_TagsRenameAction": ("Rename…", "Premenovať…"),
 "Settings_TagsShowNotes": ("Show notes", "Zobraziť poznámky"),
 "Settings_TagsDelete": ("Remove tag…", "Odstrániť tag…"),
 "Settings_TagsDeleteWarning": ("The notes with #{0} ({1}) stay, they only lose the tag ({0}_1403.md → 1403.md). Its colour is forgotten. If a file cannot be renamed, the notes already renamed go back.", "Poznámky s #{0} ({1}) ostanú, len stratia tag ({0}_1403.md → 1403.md). Farba tagu sa zabudne. Ak sa niektorý súbor nedá premenovať, už premenované poznámky sa vrátia späť."),
 "Settings_TagsDeleteUnused": ("#{0} has no notes; it disappears from the list and its colour is forgotten.", "#{0} nemá žiadne poznámky; zmizne zo zoznamu a jeho farba sa zabudne."),
 "Settings_TagsConfirmDelete": ("Remove", "Odstrániť"),
 "Settings_TagsDeleted": ("#{0} removed. Notes that lost the tag: {1}.", "#{0} je odstránený. Poznámky, ktoré stratili tag: {1}."),
 "Settings_TagsConfirmRename": ("Rename", "Premenovať"),
 "Settings_TagsConfirmMerge": ("Merge", "Zlúčiť"),
 "Settings_TagsProgress": ("Renamed: {0}", "Premenované: {0}"),
 "Settings_TagsDone": ("#{0} is now #{1}. Notes renamed: {2}.", "#{0} je teraz #{1}. Premenované poznámky: {2}."),
 "Settings_TagsFailed": ("Renaming failed: {0} The notes were renamed back.", "Premenovanie zlyhalo: {0} Poznámky sa vrátili späť."),
 "Settings_TagsRollbackFailed": ("Renaming failed: {0} Notes that could not be renamed back and keep #{2}: {1}. Details are in the log.", "Premenovanie zlyhalo: {0} Poznámky, ktoré sa nepodarilo vrátiť a majú #{2}: {1}. Podrobnosti sú v logu."),
}

import os, sys, html
out = sys.argv[1]
# R.cs and the fallback are shared by the Windows and the macOS/Linux app.
SHARED = os.path.join(out, "..", "..", "WolfMark.Presentation", "Infrastructure")
for lang, idx in (("en-US", 0), ("sk-SK", 1)):
    rows = "\n".join(
        f'  <data name="{k}" xml:space="preserve">\n    <value>{html.escape(v[idx], quote=False)}</value>\n  </data>' for k, v in S.items())
    xml = f'''<?xml version="1.0" encoding="utf-8"?>
<root>
  <resheader name="resmimetype">
    <value>text/microsoft-resx</value>
  </resheader>
  <resheader name="version">
    <value>2.0</value>
  </resheader>
  <resheader name="reader">
    <value>System.Resources.ResXResourceReader, System.Windows.Forms, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089</value>
  </resheader>
  <resheader name="writer">
    <value>System.Resources.ResXResourceWriter, System.Windows.Forms, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089</value>
  </resheader>
{rows}
</root>
'''
    os.makedirs(os.path.join(out, lang), exist_ok=True)
    open(os.path.join(out, lang, "Resources.resw"), "w", encoding="utf-8").write(xml)

# Keys class
keys = "\n".join(f"    public const string {k} = nameof({k});" for k in S)
cs = f'''namespace WolfMark.App.Infrastructure;

/// <summary>Resource keys of <c>Strings/*/Resources.resw</c> (generated from one table so sk/en stay in sync).</summary>
internal static class R
{{
{keys}
}}
'''
open(os.path.join(SHARED, "R.cs"), "w", encoding="utf-8").write(cs)
# English fallback (used when resources.pri is missing, e.g. tests/dev hosts)
def lit(v):
    """C# string literal body: backslash, quote and line breaks escaped."""
    return v.replace(chr(92), chr(92)*2).replace(chr(34), chr(92)+chr(34)).replace("\n", "\\n")
fallback = "\n".join(f'        [R.{k}] = "{lit(v[0])}",' for k, v in S.items())
cs2 = f'''namespace WolfMark.App.Infrastructure;

internal static partial class Strings
{{
    private static readonly Dictionary<string, string> Fallback = new(StringComparer.Ordinal)
    {{
{fallback}
    }};
}}
'''
open(os.path.join(SHARED, "Strings.Fallback.cs"), "w", encoding="utf-8").write(cs2)
# Slovak table of the macOS/Linux app (no .resw/.pri off Windows; English comes from the fallback).
desktop = os.path.join(out, "..", "..", "WolfMark.Desktop", "Infrastructure")
if os.path.isdir(desktop):
    sk = "\n".join(f'        [R.{k}] = "{lit(v[1])}",' for k, v in S.items())
    cs3 = f'''using WolfMark.App.Infrastructure;

namespace WolfMark.Desktop.Infrastructure;

internal static partial class DesktopStrings
{{
    private static readonly Dictionary<string, string> Slovak = new(StringComparer.Ordinal)
    {{
{sk}
    }};
}}
'''
    open(os.path.join(desktop, "Strings.Slovak.cs"), "w", encoding="utf-8").write(cs3)
print(len(S), "strings")
