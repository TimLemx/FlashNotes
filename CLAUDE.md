# CLAUDE.md – Richtlinien für die Weiterentwicklung von FlashNotes

FlashNotes ist eine Tray-Notiz-App für Windows (C# / .NET 9 / Avalonia 11 / AvaloniaEdit).
Globaler Hotkey → schwebendes Panel → tippen → Esc. Autosave, Tabs, Live-Markdown.

Ausführliche Architektur: `docs/DEVELOPMENT.md`. Nutzerdoku: `README.md`.
**Diese Datei hat Vorrang**: Sie hält fest, *wie* entschieden wird. Bei Änderungen an Verhalten oder
Aufbau die beiden Dokus mitpflegen.

---

## Befehle

```powershell
dotnet build                                               # muss mit 0 Warnungen, 0 Fehlern durchlaufen
dotnet run
powershell -ExecutionPolicy Bypass -File tools\smoke-test.ps1   # E2E, sendet echte Tastendrücke
```

- Vor dem Bauen/Testen eine laufende FlashNotes-Instanz beenden (Single-Instance: ein Zweitstart
  aktiviert nur die alte Instanz, die Exe ist dann außerdem gesperrt).
- Den Smoke-Test **nicht** ungefragt ausführen – er übernimmt Tastatur und Desktop des Nutzers.
- Ausgabepfad ist fest `bin\<Config>\net9.0\` (`AppendTargetFrameworkToOutputPath=false`) – nicht ändern,
  der Smoke-Test zeigt darauf.
- Shell ist Windows PowerShell 5.1.

## Produktprinzipien (nicht verhandelbar ohne Rückfrage)

1. **Schnell da, schnell weg.** Hotkey → Cursor steht im Editor, sofort tippbar. Esc blendet aus.
   Nichts darf diesen Weg verlangsamen oder einen Klick dazwischen schieben (keine Dialoge,
   kein Splash, keine Nachfragen beim Ausblenden).
2. **Kein „Speichern“.** Alles wird automatisch gesichert. Es gibt keinen Speichern-Button und
   keinen „ungespeicherte Änderungen“-Dialog.
3. **Nutzerdaten gehen nie verloren.** Nie löschen, was der Nutzer geschrieben hat: kaputte Dateien
   überspringen statt entfernen, geschlossene Notizen in `trash\`, atomar schreiben. Im Zweifel
   lieber eine Notiz doppelt zeigen als eine verlieren.
4. **Lesbare Daten.** Notizen bleiben reines Markdown in einfachem JSON, das man mit jedem Texteditor
   retten kann. Keine Datenbank, kein Binärformat, keine Verschlüsselung, keine Cloud.
5. **Minimalistisch.** Schwarz/weiß (bzw. dunkel), ruhig, wenig Chrome. Neue Funktionen verstecken
   sich hinter Kürzeln, Slash-Menü, Rechtsklick oder einem Kopfzeilen-Icon – nicht hinter neuen
   Leisten, Panels oder Dialogen.
6. **Tray-App.** Schließen/Minimieren blendet aus; beendet wird über das Tray-Menü (oder ✕, wenn
   *✕ beendet FlashNotes* aktiv ist). Ein Fokusverlust blendet **nicht** aus (Hin- und Herkopieren).
7. **Lokal und offline.** Keine Netzwerkzugriffe, keine Telemetrie, keine Update-Checks.

## Architekturregeln

- **MVVM ohne DI-Container.** Einzige Composition Root ist `App.Compose()`. Neue Services dort
  erzeugen und verdrahten – keine statischen Singletons dazubauen (Ausnahme: das bestehende
  `Loc.Instance`).
- **Models** (`Models/`) sind reine Daten = Dateiformat. Keine Logik, keine Avalonia-Typen.
- **Services** (`Services/`) kennen keine Views/ViewModels-Controls; sie melden über .NET-Events.
  (Bestehende Ausnahme: `ReminderService` arbeitet auf `NoteViewModel`.)
- **ViewModels** referenzieren keine Controls. Muss der View etwas tun (fokussieren, einfügen,
  Menü schließen), feuert das VM ein Event (`EditorFocusRequested`, `InsertRequested`,
  `CloseRequested`). CommunityToolkit.Mvvm verwenden: `[ObservableProperty]`, `[RelayCommand]`,
  `partial void On<X>Changed`.
- **Views**: Darstellung + control-spezifisches Verhalten. Alles Editor-Spezifische gehört in
  `MarkdownEditorController`, nicht in `MainWindow`.
- **Compiled Bindings** sind Standard – `x:DataType` setzen.
- **Plattformcode** nur in `Services/Win32/` bzw. hinter `OperatingSystem.IsWindows()`; Plattform-
  abhängiges über Abstraktionen (`IGlobalHotKeyService`) anbinden.
- **Bestehende Bausteine wiederverwenden:** `JsonFile` für jede Datei, `AppPaths` für jeden Pfad,
  `ShellLauncher` zum Öffnen, `OverlayPanel` für Vollfenster-Overlays, `HeaderMenuView` +
  `IHeaderMenuViewModel` für Kopfzeilen-Menüs, `MarkdownSyntax` für jedes Markdown-Verständnis
  (auch Tab-Titel, Vorschau). Keinen zweiten Parser, keine zweite JSON-Konfiguration.

## Datenhaltung

- Speicherort ausschließlich `%LOCALAPPDATA%\FlashNotes` über `AppPaths`.
- Schreiben **immer** über `JsonFile.WriteAtomic` (tmp + Replace).
- Notizänderungen über `NoteStore.Touch` melden – nie direkt schreiben. Vor Ausblenden/Beenden wird
  geflusht; neue Wege zum Ausblenden/Beenden müssen ebenfalls `FlushPending()` auslösen.
- **Abwärtskompatibel**: Neue Felder in `NoteRecord`/`AppSettings` brauchen einen sinnvollen Standard,
  alte Dateien ohne das Feld müssen funktionieren. Felder nicht umbenennen oder Bedeutung ändern.
  Enums werden als Name gespeichert – Enum-Werte nicht umbenennen.
- Der Dateiname ist die Notiz-Id (Quelle der Wahrheit), nicht das `id`-Feld.
- Autostart **nur** in der Registry (Run-Key), nie zusätzlich in `settings.json`.
- Zustände, die über Neustart/Standby korrekt bleiben müssen, als **Zeitpunkt** speichern, nicht als
  Zähler (vgl. Stoppuhr, Erinnerungen) und gegen die Uhr prüfen statt lange Timer zu setzen.

## Markdown-Editor

- Das Dokument enthält immer reinen Markdown-Text. Formatierung ist **nur Darstellung**
  (Colorizer / ElementGenerator / BackgroundRenderer) – Text beim Rendern nie umschreiben.
- Ein Parser für alles: `MarkdownSyntax` (zeilenbasiert, gecacht pro Dokumentversion). Neue Syntax
  dort ergänzen; Reihenfolge und `'\0'`-Maskierung in `ParseInline` beachten.
- Kein vollständiges CommonMark anstreben – nur, was live sinnvoll darstellbar ist.
- Inline-Marker sind in der Cursorzeile sichtbar (gedämpft), sonst ausgeblendet; Blockmarker immer
  gerendert. Mausaktionen ändern das Erscheinungsbild der Zeile nicht (`revealFollowsCaret`).
- Editierbefehle in `MarkdownCommands`: arbeiten auf dem Text, **ein Undo-Schritt pro Aktion**,
  `false` zurückgeben = Standardverhalten des Editors.
- Jedes Dokument hat sein eigenes `TextDocument` (eigene Undo-Historie); beim Tab-Wechsel nur
  `Editor.Document` tauschen.
- Popups am Editor (Slash-/Formatmenü) sind eigene Popups, die den Fokus im Editor lassen;
  Auslösen per `PointerPressed`. Kein `ContextMenu`/`CompletionWindow`.
- Links nur über `ShellLauncher.TryOpenUrl` (http/https/mailto) – niemals lokale Dateien/Programme
  aus Notizinhalt starten.
- Neue Syntax/Kürzel auch in `HelpPanel`, README-Tabelle und Sprachdateien nachtragen.

## UI und Design

- **Keine festen Farben** in XAML oder Code. Jede Farbe ist eine Ressource in `App.axaml` unter
  `ThemeDictionaries` – **für Light und Dark** anlegen. Präfix `Flash*` für Oberfläche, `Md*` für
  Markdown. In XAML `{DynamicResource}`, im Editor über `MarkdownTheme`.
- Neue Ressourcen-/Farbnamen folgen der bestehenden Benennung (`MdHighlight<MdColor>` wird aus dem
  Enum abgeleitet).
- Design ist bewusst monochrom; Farbe nur dort, wo sie Bedeutung trägt (Textmarker, aktive Stoppuhr,
  Warnungen).
- Keine native Titelleiste (`SystemDecorations="BorderOnly"` + `ExtendClientArea…`-Hints). Diese
  Kombination nicht anfassen – sie ist nötig, damit Kopfzeilen-Klicks bei Avalonia ankommen.
- Neue Overlays erben von `OverlayPanel` (übernimmt Fokus, sonst tippt man unsichtbar in die Notiz).
- **Esc schließt von innen nach außen**: Kopfzeilen-Menü → Editor-Popup → Overlay → Fenster.
  Neue Popups/Menüs in diese Kette (`MainWindow.OnPreviewKeyDown`, `CloseHeaderMenus`,
  `MarkdownEditorController.CloseTopPopup/CloseAllPopups`) einhängen.
- Nach Schließen eines Menüs/Overlays geht der Fokus zurück in den Editor.
- Keine `BrushTransition` von/zu `Transparent`: `Transparent` ist transparentes Weiß, der Übergang
  blitzt hell auf (besonders im Dark-Design). Für weiche Übergänge eine Ebene in der Zielfarbe per
  `Opacity` ein-/ausblenden (vgl. `Border.tabHover`).
- Hover-Elemente, die nur beim Drüberfahren erscheinen, per `Opacity` verstecken statt `IsVisible`,
  damit sich das Layout beim Hovern nicht verschiebt.
- Jede Einstellung wirkt **sofort**, ohne Neustart und ohne „Übernehmen“-Button.
- Tastenkürzel orientieren sich an Bear/Notion/Word; keine Kollision mit bestehenden Kürzeln
  (Liste in README).

## Lokalisierung

- **Keine sichtbaren Strings im Code oder XAML.** Code: `Loc.T("Key")` / `Loc.T("Key", arg)`.
  XAML: `{l:Tr Key}` mit `xmlns:l="using:FlashNotes.Services.Localization"`.
- Neue Schlüssel immer in **`en.json` und `de.json`** eintragen (Englisch ist Fallback und Standard).
- Schlüssel hierarchisch benennen wie bestehend: `Bereich.Element[.Unterelement]`
  (`Settings.Theme.Dark`, `HotKey.Error.Taken`, `Slash.Task.Keywords`).
- Selbst zusammengebaute Texte auf `Loc.Instance.LanguageChanged` aktualisieren.
- Datums-/Zahlenformate über `Loc.Instance.Culture` (App-Sprache), nicht über die Windows-Kultur.
- Eingaben, die der Nutzer tippt (Farbnamen, Slash-Suchwörter, Zeiteingaben), verstehen **alle**
  Sprachen gleichzeitig, unabhängig von der UI-Sprache.

## Threading

- UI-Objekte (ViewModels, Controls) nur auf dem UI-Thread anfassen.
- Callbacks aus Hotkey-Thread, Instance-Gate-Listener, `NoteStore`-Timer und Toast-Aktivierung
  kommen von Hintergrund-Threads → `Dispatcher.UIThread.Post`.
- Win32-Hotkey-Aufrufe (`RegisterHotKey`/`UnregisterHotKey`) nur auf dem Hotkey-Thread (per
  Window-Message). Delegates für native Callbacks in Feldern halten (GC).
- Periodische UI-Arbeit über `DispatcherTimer`.

## Fehlerbehandlung

- Nur konkrete Ausnahmetypen fangen (`IOException`, `UnauthorizedAccessException`, `JsonException`,
  `SecurityException` …). Ausnahme: WinRT/Toast-Aufrufe, dort `Exception` mit Kommentar.
- Komfortfunktionen (Einstellungen speichern, Autostart, Hotkey, Toasts, Shell-Öffnen) dürfen nie
  den Start verhindern oder die App abstürzen lassen – fehlschlagen, Warnung zeigen, weiterlaufen.
- Fehler für den Nutzer als lokalisierter Text über `MainWindowViewModel.Warning` bzw.
  `SettingsViewModel.Error` – keine Messageboxen.
- Ein fehlgeschlagener Hotkey-Wechsel lässt den alten Hotkey aktiv (`ActivationHotKey.TryApply`).

## Code-Stil

- Code, Bezeichner, Kommentare auf **Englisch**; Doku-Dateien (`README.md`, `docs/`) auf Deutsch.
- `Nullable` ist an – keine neuen Warnungen; `!` nur mit Begründung.
- Kommentare erklären das **Warum** (Windows-/Avalonia-Eigenheiten, verworfene Alternativen), nicht
  das Was. XML-Doc (`/// <summary>`) an öffentlichen und nicht-trivialen Membern.
- Stil des Bestands übernehmen: file-scoped namespaces, `sealed` wo möglich, Pattern Matching,
  `[GeneratedRegex]` statt `new Regex`, Primary Constructors für kleine Klassen, Collection Expressions.
- Felder ohne Unterstrich-Präfix (`private readonly NoteStore store;`).
- Keine neuen NuGet-Pakete ohne Rückfrage. Kleine Hilfen selbst schreiben statt Bibliothek holen.
- Keine nicht verlangten Refactorings oder „Aufräumarbeiten“ nebenbei.

## Tests und Verifikation

- Nach jeder Änderung: `dotnet build` muss ohne Warnungen durchlaufen.
- Reine Logik (`MarkdownSyntax`, `ReminderTime`, `HotKeyGesture`) ist so gebaut, dass sie ohne UI
  testbar ist (`now` als Parameter) – diese Eigenschaft erhalten. Ein Testprojekt existiert noch
  nicht; wenn eins angelegt wird: separates Projekt `FlashNotes.Tests` (xUnit).
- Verhalten rund um Fenster, Fokus und Hotkey kann nur manuell bzw. mit dem Smoke-Test geprüft
  werden – dem Nutzer sagen, was er von Hand prüfen sollte, statt Erfolg zu behaupten.

## Bekannte Fallstricke

- `WM_HOTKEY` kommt nur beim registrierenden Thread an → eigener Thread mit Message-Only-Window.
- `SetForegroundWindow` scheitert ohne Eingabefokus → `ForegroundWindowHelper` (AttachThreadInput).
- Avalonias `IsActive` hängt manchmal auf `true` → Vordergrund per `GetForegroundWindow` auf
  Prozessebene prüfen (`MainWindow.IsInForeground`).
- AvaloniaEdit verschluckt Esc → Tastenhandler im **Tunnel**-Pass registrieren.
- `TextEditor.Focus()` ist unzuverlässig → `Editor.TextArea.Focus()` auf nächstem Dispatcher-Tick.
- AvaloniaEdit zeichnet nach Änderungen nur die betroffene Zeile neu → bei mehrzeiligen Effekten
  (Code-Fences, Listennummern, Tabellen-Spaltenbreiten) `TextView.Redraw()` auslösen.
- ComboBoxen schreiben beim Neuaufbau kurz `null` zurück → in `On…Changed` ignorieren.
- Fenstergröße nicht in `SizeChanged` speichern (feuert pro Pixel), nur im Zustand *Normal*.
- `Cursor`-Objekte sind native Handles → statisch teilen statt pro Element erzeugen.

## Doku-Pflege

Bei jeder nutzer­sichtbaren Änderung `README.md` aktualisieren (Kürzel-/Syntax-Tabellen,
Einstellungen). Bei Änderungen an Aufbau, Abläufen oder Konventionen `docs/DEVELOPMENT.md` und ggf.
diese Datei. Neue Designentscheidungen hier unter dem passenden Abschnitt festhalten – mit Begründung.
