# FlashNotes – Entwicklerdokumentation

Diese Doku erklärt, wie FlashNotes intern aufgebaut ist, wie die Teile zusammenspielen und wo
man ansetzt, um etwas zu ändern oder zu erweitern. Für Bedienung und Funktionsumfang siehe die
[README](../README.md).

**Inhalt**

1. [Schnellstart](#schnellstart)
2. [Technologie](#technologie)
3. [Projektstruktur](#projektstruktur)
4. [Architektur im Überblick](#architektur-im-überblick)
5. [Start und Lebenszyklus](#start-und-lebenszyklus)
6. [Datenhaltung](#datenhaltung)
7. [Globaler Hotkey und Fensteraktivierung](#globaler-hotkey-und-fensteraktivierung)
8. [Hauptfenster](#hauptfenster)
9. [Markdown-Editor](#markdown-editor)
10. [Erinnerungen](#erinnerungen)
11. [Stoppuhr](#stoppuhr)
12. [Einstellungen und Autostart](#einstellungen-und-autostart)
13. [Lokalisierung](#lokalisierung)
14. [Designs (Hell/Dunkel)](#designs-helldunkel)
15. [Threading-Regeln](#threading-regeln)
16. [Testen](#testen)
17. [Typische Erweiterungen – Kochrezepte](#typische-erweiterungen--kochrezepte)
18. [Konventionen](#konventionen)

---

## Schnellstart

```powershell
dotnet build                     # Debug-Build nach bin\Debug\net9.0\
dotnet run                       # starten
dotnet build -c Release          # Release-Build nach bin\Release\net9.0\
dotnet publish -c Release -r win-x64 --self-contained -o publish
```

Voraussetzungen: Windows 10 2004+ (Build 19041) und das .NET SDK 9 oder neuer. Entwickelt wird mit
JetBrains Rider (Solution `FlashNotes.sln`), Visual Studio oder VS Code funktionieren ebenso.

> Läuft bereits eine Instanz (z. B. aus dem Autostart), aktiviert ein zweiter Start nur diese –
> vor dem Debuggen die laufende Instanz über das Tray-Menü beenden.

Das Ausgabeverzeichnis ist bewusst `bin\<Configuration>\net9.0\` und nicht nach dem langen
Windows-TFM benannt (`AppendTargetFrameworkToOutputPath=false` in der `.csproj`), weil
Run-Konfigurationen und `tools/smoke-test.ps1` darauf zeigen.

## Technologie

| Baustein | Wofür |
| --- | --- |
| .NET 9, C# mit `Nullable` | Laufzeit und Sprache. TFM `net9.0-windows10.0.19041.0` – die Windows-SDK-Version wird für die WinRT-Toast-API gebraucht. |
| Avalonia 11.3 (+ Fluent-Theme, Inter-Font) | UI-Framework; Compiled Bindings sind standardmäßig an. |
| `OneWare.AvaloniaEdit` | Editor-Control mit Syntax-Rendering (aktiv gepflegter Avalonia-11-Fork von AvalonEdit). Eine `TextBox` kann keine Formatierung im Text. |
| `CommunityToolkit.Mvvm` | `ObservableObject`, `[ObservableProperty]`, `[RelayCommand]` (Source Generators). |
| `Microsoft.Toolkit.Uwp.Notifications` | Windows-Benachrichtigungen ohne Installer/MSIX, inkl. Rückleitung von Klicks. |
| Win32 per P/Invoke | `RegisterHotKey`, Message-Only-Window, Vordergrund-Aktivierung. |
| `Avalonia.Diagnostics` | DevTools nur im Debug-Build (in Release ausgeschlossen). |

## Projektstruktur

```
FlashNotes/
├─ Program.cs                     Einstiegspunkt: Single-Instance-Prüfung, Avalonia starten
├─ App.axaml / App.axaml.cs       Farbressourcen je Design; Komposition aller Teile, Tray, Shutdown
├─ app.manifest                   Windows-Manifest (DPI, Kompatibilität)
├─ FlashNotes.csproj
│
├─ Models/                        reine Daten, ohne Logik (→ stabiles Dateiformat)
│  ├─ NoteRecord.cs               eine Notiz auf der Platte
│  ├─ AppSettings.cs              Inhalt von settings.json
│  └─ AppTheme.cs                 Light / Dark / System
│
├─ Services/                      alles ohne UI
│  ├─ AppPaths.cs                 Speicherorte unter %LOCALAPPDATA%\FlashNotes
│  ├─ JsonFile.cs                 gemeinsames JSON-Format + atomares Schreiben
│  ├─ NoteStore.cs                Autosave (Entprellung, Retry, Papierkorb)
│  ├─ SettingsStore.cs            settings.json laden/speichern
│  ├─ ActivationHotKey.cs         Hotkey parsen, registrieren, bei Fehler zurückrollen
│  ├─ HotKeyGesture.cs            "Ctrl+Shift+Space" ⇄ Modifier + Virtual-Key
│  ├─ IGlobalHotKeyService.cs     Abstraktion + NullGlobalHotKeyService (Nicht-Windows)
│  ├─ AutoStart.cs                Run-Key in der Registry
│  ├─ AppThemes.cs                Design umschalten
│  ├─ ShellLauncher.cs            Ordner/Dateien/URLs öffnen (URL-Whitelist)
│  ├─ SingleInstanceGate.cs       Mutex + Event für Zweitstarts
│  ├─ Localization/
│  │  ├─ Loc.cs                   Texttabellen, Sprachwechsel, Fallback
│  │  └─ TrExtension.cs           {l:Tr Key} für XAML
│  ├─ Markdown/
│  │  ├─ MarkdownSyntax.cs        zeilenbasierter Parser + Cache pro Dokumentversion
│  │  ├─ MarkdownColorizer.cs     Schrift, Größe, Farbe, Dekorationen
│  │  ├─ MarkdownElementGenerator.cs  Marker ausblenden/ersetzen, Checkbox, Bullets, Nummern
│  │  ├─ MarkdownBlockBackground.cs   Code-Block-Fläche, Zitatbalken, Trennlinie
│  │  ├─ MarkdownCommands.cs      Editierbefehle (Enter, Tab, Ctrl+B, Slash-Befehle …)
│  │  ├─ MarkdownTheme.cs         Pinsel/Fonts aus den Design-Ressourcen
│  │  └─ TextStats.cs             Wörter/Zeichen des sichtbaren Texts (Statuszeile)
│  ├─ Reminders/
│  │  ├─ ReminderService.cs       prüft alle 5 s, ob etwas fällig ist
│  │  ├─ ToastNotifier.cs         Windows-Benachrichtigung bauen, Klicks auswerten
│  │  └─ ReminderTime.cs          Freitext-Zeiteingabe parsen, Zeiten formatieren
│  └─ Win32/
│     ├─ NativeMethods.cs         P/Invoke-Deklarationen
│     ├─ Win32GlobalHotKeyService.cs  Hotkey-Thread mit Message-Only-Window
│     └─ ForegroundWindowHelper.cs    Fenster zuverlässig in den Vordergrund holen
│
├─ ViewModels/
│  ├─ MainWindowViewModel.cs      Tabs, Status, Hilfe, Warnungen; besitzt die Unter-VMs
│  ├─ NoteViewModel.cs            eine Notiz: TextDocument, Titel, Erinnerung
│  ├─ SettingsViewModel.cs        Einstellungs-Overlay
│  ├─ ReminderViewModel.cs        Glocken-Menü
│  ├─ StopwatchViewModel.cs       Uhr-Menü
│  └─ IHeaderMenuViewModel.cs     gemeinsamer Vertrag der Kopfzeilen-Menüs
│
├─ Views/
│  ├─ MainWindow.axaml(.cs)       Kopfzeile, Tab-Leiste, Editor, Overlays; Ein-/Ausblenden
│  ├─ TabDragController.cs        Tabs per Ziehen umsortieren
│  ├─ MarkdownEditorController.cs verdrahtet Markdown-Rendering + Tastatur/Maus am Editor
│  ├─ SlashMenu.cs                Blockmenü bei "/"
│  ├─ FormatMenu.axaml(.cs)       Rechtsklick-Formatmenü
│  ├─ HeaderMenuView.cs           Basis für Button + Flyout in der Kopfzeile
│  ├─ ReminderView.axaml(.cs)     Glocke
│  ├─ StopwatchView.axaml(.cs)    Uhr
│  ├─ OverlayPanel.cs             Basis für Vollfenster-Overlays (übernimmt Fokus)
│  ├─ HelpPanel.axaml(.cs)        Markdown-Übersicht
│  ├─ SettingsPanel.axaml(.cs)    Einstellungen
│  └─ HotKeyRecorder.cs           Button, der die nächste Tastenkombination aufzeichnet
│
├─ Assets/
│  ├─ flashnotes.ico              App- und Tray-Icon
│  └─ Lang/en.json, de.json       Sprachdateien (als AvaloniaResource eingebettet)
│
├─ tools/
│  ├─ make-icon.ps1               erzeugt Assets\flashnotes.ico
│  └─ smoke-test.ps1              Ende-zu-Ende-Test mit echten Tastendrücken
└─ docs/
   └─ DEVELOPMENT.md              diese Datei
```

## Architektur im Überblick

FlashNotes folgt MVVM, ohne DI-Container: **`App.Compose()` ist die einzige Stelle, an der
Objekte erzeugt und verdrahtet werden** (Composition Root). Wer wissen will, was womit
verbunden ist, liest diese eine Methode.

```
                         ┌──────────────┐
  Program.Main ─────────▶│ SingleInstance│── Zweitstart ──▶ Event ──▶ App.ShowWindow
                         │     Gate      │
                         └──────┬───────┘
                                ▼
                         ┌──────────────┐   Tray-Icon / Menü
                         │     App      │────────────────────────────┐
                         │  Compose()   │                            │
                         └──┬───┬───┬───┘                            ▼
            ┌───────────────┘   │   └───────────────┐         ┌────────────┐
            ▼                   ▼                   ▼         │ MainWindow │ (View)
     ┌────────────┐   ┌──────────────────┐  ┌───────────────┐ └─────┬──────┘
     │ NoteStore  │◀──│MainWindowViewModel│─▶│SettingsVM     │       │ DataContext
     │ Settings-  │   │  Notes[]  ───────┼──▶ NoteViewModel  │◀──────┘
     │   Store    │   │  Reminder/Stopw. │  └───────────────┘
     └─────┬──────┘   └────────▲─────────┘
           │ JSON              │ Pressed
           ▼                   │
   %LOCALAPPDATA%       ┌──────┴────────────┐       ┌────────────────┐
   \FlashNotes          │ ActivationHotKey  │──────▶│Win32GlobalHotKey│ (eigener Thread)
                        └───────────────────┘       └────────────────┘
     ReminderService ──(alle 5 s)──▶ NoteViewModel.Reminder ──▶ ToastNotifier ──▶ Windows
```

Grundsätze:

- **Models** sind reine Datencontainer und das Dateiformat. Logik gehört nicht hinein, damit
  alte und neue Versionen dieselben Dateien lesen können.
- **Services** kennen keine Views. Sie melden Zustandsänderungen über .NET-Events.
- **ViewModels** kennen keine Controls. Wenn ein VM etwas im View auslösen muss (Editor
  fokussieren, Text an der Cursorposition einfügen, Menü schließen), feuert es ein Event
  (`EditorFocusRequested`, `InsertRequested`, `CloseRequested`) und der View reagiert.
- **Views** halten nur Darstellung und Control-spezifisches Verhalten. Was den Editor betrifft,
  liegt in `MarkdownEditorController`, damit `MainWindow` übersichtlich bleibt.

## Start und Lebenszyklus

1. **`Program.Main`** erstellt das `SingleInstanceGate` (benannter Mutex
   `Local\FlashNotes.Instance`). Ist schon eine Instanz da, setzt der Zweitstart das Event
   `Local\FlashNotes.Activate` und beendet sich. Die erste Instanz lauscht darauf in einem
   Hintergrund-Thread und blendet ihr Fenster ein.
2. **`App.OnFrameworkInitializationCompleted`** setzt `ShutdownMode.OnExplicitShutdown` –
   das Schließen des Fensters beendet den Prozess nicht (Tray-App).
3. **`App.Compose()`** in dieser Reihenfolge:
   1. `SettingsStore` laden, Design anwenden.
   2. Sprache setzen (vor allem anderen, weil alles danach schon Texte liest) und die
      Textmarker-Farbnamen an den Parser geben.
   3. `NoteStore`, `ActivationHotKey` (mit `Win32GlobalHotKeyService` oder
      `NullGlobalHotKeyService`), `MainWindowViewModel`, Tray-Icon, `MainWindow`.
   4. `ToastNotifier` initialisieren (muss früh passieren, sonst kommen Toast-Klicks nicht an),
      `ReminderService` erzeugen.
   5. Hotkey aus den Einstellungen registrieren. Schlägt das fehl, startet die App trotzdem
      und zeigt eine Warnung.
   6. `AutoStart.UpgradeEntry()` aktualisiert Registry-Einträge alter Versionen.
   7. Fenster zeigen – **außer** bei Start durch Autostart (`--autostart`) oder durch einen
      Toast-Klick.
   8. `ReminderService.Start()` als Letztes, damit verpasste Erinnerungen sofort kommen.
4. **Beenden** geht nur über `App.Quit()` (Tray-Menü oder ✕ mit Einstellung
   *✕ beendet FlashNotes*). `Teardown()` räumt in fester Reihenfolge auf: Tray ausblenden,
   Erinnerungen stoppen, Hotkey abmelden, `NoteStore.Dispose()` (schreibt Ausstehendes),
   Instance-Gate freigeben. Zusätzlich ruft `AppDomain.ProcessExit` `NoteStore.Flush()` auf,
   falls der Prozess ohne regulären Shutdown endet (z. B. Windows-Neustart).

## Datenhaltung

### Speicherorte (`AppPaths`)

```
%LOCALAPPDATA%\FlashNotes\
├─ notes\<id>.json      eine Datei pro Notiz (id = GUID ohne Bindestriche)
├─ trash\<zeit>-<id>.json  geschlossene Notizen
└─ settings.json
```

### Format (`JsonFile`)

Alle Dateien nutzen dieselben `JsonSerializerOptions`: eingerückt, camelCase, Umlaute
unescaped, Kommentare und nachgestellte Kommas beim Lesen erlaubt, Enums als Namen
(`"theme": "dark"`). Ziel: Jede Datei soll sich notfalls mit einem Texteditor retten oder
bearbeiten lassen.

```json
{
  "id": "3f2c…",
  "text": "# Einkauf\n- [ ] Milch",
  "createdUtc": "2026-11-16T08:00:00+00:00",
  "modifiedUtc": "2026-11-16T08:05:12+00:00",
  "reminderUtc": null,
  "pinned": false
}
```

**Atomares Schreiben:** `JsonFile.WriteAtomic` schreibt in `<datei>.tmp` und tauscht dann per
`File.Replace` (bzw. `File.Move` bei neuer Datei). Ein Absturz mitten im Schreiben hinterlässt
nie eine halbe Datei.

### Autosave (`NoteStore`)

- `NoteViewModel` hängt am `TextChanged` seines `TextDocument`, schreibt den Text in den
  `NoteRecord` und ruft über einen Callback `NoteStore.Touch(record)`.
- `Touch` legt die Notiz in ein `ConcurrentDictionary` „dirty“ und (re)startet einen
  `System.Threading.Timer` auf **500 ms** – geschrieben wird also erst nach einer Tipp-Pause.
- `Flush()` schreibt alle dirty-Notizen unter einem Lock. Schlägt ein Schreibvorgang mit
  `IOException` fehl (z. B. Virenscanner hält die Datei), wandert die Notiz zurück in die
  Queue und es gibt einen neuen Versuch nach **2 s**.
- Zusätzlich wird synchron geflusht beim **Ausblenden** (`MainWindow.HideToTray`), beim
  **Beenden** und bei `ProcessExit`.
- `PendingChanged` meldet den Zustand für die Statuszeile („Speichert…“ / „Gespeichert“) –
  aus dem Timer-Thread, das ViewModel postet deshalb auf den UI-Thread.
- **Laden:** Unlesbare Dateien werden übersprungen, nie gelöscht. Der Dateiname ist die
  Quelle der Wahrheit für die Id – eine kopierte Datei kann so keine andere überschreiben.
- **Löschen** verschiebt nach `trash\` mit Zeitstempel. Klappt das nicht, wird gelöscht; klappt
  auch das nicht, taucht die Notiz beim nächsten Start wieder auf (das kleinere Übel).

### Einstellungen (`SettingsStore`, `AppSettings`)

Eine einzige `AppSettings`-Instanz für die ganze App. Wer etwas ändert, setzt die Property und
ruft `SettingsStore.Save()`. Fehlt die Datei, wird sie mit Standardwerten angelegt; ist sie
kaputt, startet die App mit Standardwerten. Schreibfehler werden geschluckt (Einstellungen sind
Komfort, keine Daten).

Neben den sichtbaren Optionen stehen dort: `windowWidth/Height`, `lastNoteId`, `tabOrder` und der Zustand
der Stoppuhr (`stopwatchStartedUtc`, `stopwatchElapsedMs`). **Autostart steht bewusst nicht
darin** (siehe [Autostart](#einstellungen-und-autostart)).

## Globaler Hotkey und Fensteraktivierung

### Schichten

| Klasse | Aufgabe |
| --- | --- |
| `HotKeyGesture` | Parst `"Ctrl+Shift+Space"` (auch `Strg`, `Umschalt`, `Win` …) in `HotKeyModifiers` + Virtual-Key-Code. Die Enum-Werte entsprechen 1:1 den `MOD_*`-Konstanten. Verlangt mindestens einen Modifier. `Format(Key, KeyModifiers)` macht aus einem Avalonia-Tastendruck den Settings-String. |
| `IGlobalHotKeyService` | Plattform-Abstraktion: `TryBind`, `Current`, `Pressed`. |
| `Win32GlobalHotKeyService` | Windows-Implementierung (s. u.). |
| `NullGlobalHotKeyService` | Fallback ohne Funktion – App bleibt über das Tray bedienbar. |
| `ActivationHotKey` | Einzige Stelle, die Hotkeys aktiviert: parsen → binden → bei Fehler alten Hotkey wiederherstellen → `Changed` feuern. App, Einstellungen und Fußzeile hören nur auf `Changed`. |

### Warum ein eigener Thread?

`WM_HOTKEY` wird nur an den Thread zugestellt, der `RegisterHotKey` aufgerufen hat.
`Win32GlobalHotKeyService` startet deshalb einen Hintergrund-Thread mit einem unsichtbaren
**Message-Only-Window** (`HWND_MESSAGE`) und eigener `GetMessage`-Schleife – unabhängig davon,
ob Avalonias Fenster existiert oder versteckt ist.

- Neu binden: `TryBind` legt die Geste ab, postet `WM_APP+1` an das Fenster und wartet (max. 5 s)
  auf das Ergebnis. `RegisterHotKey` läuft so immer auf dem richtigen Thread.
- `MOD_NOREPEAT` verhindert, dass gedrückt gehaltene Tasten das Fenster im Wiederholtakt
  umschalten.
- `ERROR_HOTKEY_ALREADY_REGISTERED` wird als verständliche Meldung („schon belegt“) gemeldet.
- Der `WndProc`-Delegate liegt in einem Feld, damit der GC ihn nicht einsammelt, solange
  Windows den Funktionszeiger hält.
- `Pressed` wird über den übergebenen `dispatchToUi`-Callback auf den UI-Thread gepostet.

### Ein- oder ausblenden?

`App.ToggleWindow()` fragt `MainWindow.IsInForeground`. Das prüft **nicht** Avalonias
`IsActive` (bleibt gelegentlich auf `true` hängen, wenn ein anderer Prozess den Vordergrund
übernimmt), sondern `GetForegroundWindow` – und zwar auf **Prozessebene**, damit eigene
Popups (Kontextmenü, Tooltip, Slash-Menü) als „vorne“ zählen.

- Fenster vorne → ausblenden.
- Fenster offen, aber verdeckt → nach vorne holen.
- Fenster versteckt → einblenden.

### In den Vordergrund kommen

Windows ignoriert `SetForegroundWindow` von Prozessen ohne Eingabefokus (das Fenster blinkt
nur in der Taskleiste). `ForegroundWindowHelper.Activate` hängt sich deshalb per
`AttachThreadInput` kurz an die Eingabewarteschlange des aktuellen Vordergrundfensters,
aktiviert und löst sich wieder.

Während in den Einstellungen ein neuer Hotkey aufgezeichnet wird, fängt Windows den aktuellen
Hotkey vor dem Fenster ab. `SettingsViewModel.InterceptHotKeyPress()` beendet dann nur die
Aufzeichnung, statt das Fenster auszublenden.

## Hauptfenster

### Eigene Titelleiste

```xml
SystemDecorations="BorderOnly"
ExtendClientAreaToDecorationsHint="True"
ExtendClientAreaChromeHints="NoChrome"
ExtendClientAreaTitleBarHeightHint="-1"
```

- `BorderOnly` entfernt Titel/Icon/Buttons, behält aber den nativen Rahmen (Größe ziehen geht).
- `ExtendClientAreaToDecorationsHint` ist nötig, damit Klicks auf die eigene Kopfzeile
  überhaupt bei Avalonia ankommen statt von Windows als Titelleisten-Geste verschluckt zu werden.
- `NoChrome` verhindert, dass Windows blasse Min/Max/Schließen-Symbole über die Oberfläche
  zeichnet.
- Die Kopfzeile ruft bei `PointerPressed` `BeginMoveDrag` auf, Doppelklick maximiert. Minimieren,
  Maximieren und ✕ sind eigene Buttons.

### Ausblenden statt Schließen

- **Minimieren = Ausblenden:** Ein minimiertes Overlay ergibt keinen Sinn. `OnPropertyChanged`
  erkennt `WindowState.Minimized` und ruft `HideToTray()`; das Flag `hiding` verhindert eine
  Schleife. Der vorherige Zustand (z. B. maximiert) wird beim Einblenden wiederhergestellt.
- **✕ / Alt+F4** laufen durch `OnClosing`. Solange `AllowClose` nicht gesetzt ist, wird das
  Schließen abgebrochen und entweder ausgeblendet oder – mit `CloseButtonExits` – `QuitRequested`
  gefeuert (gepostet, damit `Quit` nicht innerhalb des Closing-Events läuft).
- `HideToTray()` schließt alle Popups, merkt sich die Fenstergröße (nur im Zustand *Normal*,
  sonst würde der nächste Start bildschirmfüllend), flusht den `NoteStore` und blendet aus.
- Die Fenstergröße wird absichtlich nicht bei `SizeChanged` gespeichert (feuert pro Pixel).

### Esc von innen nach außen

`OnPreviewKeyDown` hängt im **Tunnel**-Pass am Fenster, weil AvaloniaEdits `TextArea` Escape
sonst intern verschluckt. Reihenfolge: Kopfzeilen-Menüs → Slash-/Formatmenü/Suchleiste →
Overlay (Einstellungen/Hilfe) → Fenster ausblenden. Während der Hotkey-Aufzeichnung gehört
Esc dem `HotKeyRecorder`.

### Tabs und Editor-Dokumente

Jede Notiz besitzt ein eigenes `TextDocument` (`NoteViewModel.Document`). Beim Tab-Wechsel
tauscht `MainWindow.SyncEditorDocument()` nur `Editor.Document` aus, statt Text zu kopieren –
so behält jede Notiz ihre eigene Undo-Historie. AvaloniaEdit unterstützt kein einfaches
Text-Binding wie `TextBox`, deshalb geschieht das im Code-Behind.

`FocusEditor()` fokussiert direkt `Editor.TextArea` (nicht `Editor`) und postet das auf den
nächsten Dispatcher-Tick – `TextEditor.Focus()` reicht den Fokus erst verzögert weiter, beim
programmatischen Einblenden landete der Cursor sonst nicht zuverlässig im Editor.

Weitere Tab-Regeln (`MainWindowViewModel`):

- `NewNote()` öffnet keine zweite leere Notiz, sondern wechselt zu einer vorhandenen leeren.
- Es bleibt immer mindestens ein Tab offen.
- `Ctrl+Tab` (`SelectNextNote`) wechselt zyklisch einen Tab nach rechts. Abgefangen wird das im
  Tunnel-Handler `MainWindow.OnPreviewKeyDown`, nicht per `KeyBinding` – so kommt er vor der
  Tab-Behandlung des Editors und vor Avalonias Fokus-Navigation, die den Fokus sonst aus dem
  Editor schieben würde. Solange ein Overlay
  offen ist, passiert nichts.
- **Angeheftete Notizen** (`NoteRecord.Pinned`) stehen links: beim Laden zuerst sortiert, beim
  Umschalten (`TogglePin`: Stern auf dem Tab, Rechtsklick-Menü oder `Ctrl+Shift+P`) per `Notes.Move` an
  die Grenze beider Gruppen: ans Ende der angehefteten bzw. an den Anfang der übrigen. Sie haben kein
  `✕`, `Ctrl+W` und `CloseTab` greifen nicht. Weil die ListBox beim Verschieben die Auswahl kurz
  auf `null` setzen kann, tauscht `MainWindow` das Editor-Dokument bei `null` erst auf dem
  nächsten Dispatcher-Tick – sonst sprünge der Cursor der gerade bearbeiteten Notiz an den Anfang.
  Das Tab-Menü hängt in `CloseHeaderMenus` (Esc, Ausblenden). Der leere Stern nicht angehefteter
  Tabs wird per `Opacity` statt `IsVisible` versteckt, damit der Tab beim Hovern nicht breiter
  wird und die Nachbarn verschiebt.
- **Tab-Optik ohne Farbübergänge:** Auswahl wechselt sofort; nur die Hover-Ebene
  (`Border.tabHover`) blendet per Opacity. Eine `BrushTransition` von `Transparent` (transparentes
  *Weiß*) zur Kartenfarbe läuft über einen helleren Zwischenton – jeder Wechsel per `Ctrl+Tab`
  ließ die Tabs aufblitzen. Inaktive Tabs tragen dauerhaft den halbtransparenten Hover-Ton
  (`FlashHover`) als eigene Karte – sonst wirkte der für den Stern freigehaltene Platz wie eine
  Lücke zwischen den Tabs. Beim Hovern liegt derselbe Ton ein zweites Mal darüber.
- **Umsortieren per Drag & Drop** (`Views/TabDragController.cs`): Nach 5 px Bewegung wird aus dem
  Klick ein Ziehen; der Tab wandert live mit (`MainWindowViewModel.MoveNote`, nur innerhalb seiner
  Gruppe – angeheftete bleiben vorn), beim Loslassen speichert `SaveTabOrder` die Reihenfolge
  einmal als `TabOrder` (Liste von Ids) in `settings.json`. Bewusst dort statt als Feld in jeder
  Notizdatei: ein Ziehen schreibt eine Datei statt aller Notizen. Beim Laden: angeheftete zuerst,
  dann nach `TabOrder`, nicht gelistete Notizen (alte Einstellungen, neue Notizen) nach
  Erstellungsdatum dahinter. Eigene Pointer-Events statt Avalonias `DragDrop` – das startet unter
  Windows eine OLE-Drag-Schleife (fremder Cursor, andere Apps als Ziel). Der Zielplatz wird aus den
  Breiten der übrigen Tabs berechnet, nicht aus „welcher Tab liegt unter dem Cursor“ – sonst
  pendelt ein schmaler Tab über einem breiten hin und her. Gedrückt auf Stern/✕ startet kein
  Ziehen; der Pointer wird auf der ListBox gefangen, weil `Notes.Move` den Tab-Container neu
  erzeugen kann.
- `LastNoteId` wird bei jedem Tab-Wechsel gespeichert, damit der nächste Start dort weitermacht.
- Der Tab-Titel ist die erste Zeile mit Text ohne Markdown-Zeichen
  (`MarkdownSyntax.ToPlainText`), gekürzt auf 54 Zeichen.

### Overlays und Kopfzeilen-Menüs

- **`OverlayPanel`** (Basis von Hilfe und Einstellungen) zieht beim Einblenden den Tastaturfokus
  auf sich. Sonst bliebe der Fokus im Editor dahinter und Getipptes würde unsichtbar in der
  Notiz landen.
- **`HeaderMenuView`** (Basis von Glocke und Uhr) ist ein Button mit `Flyout` und ergänzt:
  `IHeaderMenuViewModel.OnMenuOpening()` vor dem Öffnen, Schließen auf Wunsch des VMs
  (`CloseRequested`), Esc schließt nur das Menü, und Klicks auf leere Stellen im Menü werden
  abgefangen (sonst würden sie zur Kopfzeile bubbeln und das Fenster verschieben).

## Markdown-Editor

### Prinzip: „Live Preview“ im Text

Gespeichert wird immer reiner Markdown-Text. Die Darstellung ersetzt Steuerzeichen nur auf dem
Bildschirm – das Dokument selbst wird nie umgeschrieben. Dafür nutzt FlashNotes drei
Erweiterungspunkte von AvaloniaEdit, die sich alle einen Parser teilen:

```
                       ┌─────────────────────────┐
  TextDocument ───────▶│ MarkdownSyntax.ParseLine │  (pro Dokumentversion gecacht)
                       └────────────┬────────────┘
             ┌──────────────────────┼───────────────────────┐
             ▼                      ▼                       ▼
  MarkdownColorizer       MarkdownElementGenerator   MarkdownBlockBackground
  (LineTransformer)       (VisualLineElementGenerator) (IBackgroundRenderer)
  Schrift, Größe, Farbe,  Marker ausblenden, Bullet-   Code-Block-Fläche,
  Unterstreichung, Mark-  Glyphen, Nummern "1.2",      Zitatbalken, Trennlinie
  ierung                  Checkbox als Control
             ▲
             │                      MarkdownCommands (Enter, Tab, Ctrl+B, Slash …)
             └──────────── MarkdownEditorController verdrahtet alles am TextEditor
```

### `MarkdownSyntax` – der Parser

- **Zeilenbasiert**, kein vollständiger CommonMark-Parser: Er erkennt genau das, was der Editor
  darstellt, und liefert Positionen innerhalb der Zeile.
- `Parse(text, context)` → `MdLine` mit
  - `Block` (`Paragraph`, `Heading`, `Quote`, `Bullet`, `Ordered`, `Task`, `Rule`, `Fence`, `Code`,
    `TableHeader`, `TableDelimiter`, `TableRow`),
  - Marker-Position/Länge (`"# "`, `"- [ ] "` …), Einrückung, Nummer, Checkbox-Zustand,
  - `Spans` (Bereiche mit `MdStyle`-Flags und ggf. `MdColor`),
  - `HiddenMarkers` (Inline-Steuerzeichen, die außerhalb der Cursorzeile verschwinden),
  - `Links` (für Ctrl+Klick),
  - bei Tabellenzeilen `Cells` (Inhalt ohne umgebenden Leerraum) und `Separators` (Leerraum +
    `|` + Leerraum zwischen den Zellen; `\|` trennt nicht).
- **Inline-Reihenfolge:** Code → Links → nackte URLs → Textmarker → Fett/Durchgestrichen/Kursiv.
  Erkannte Bereiche werden in einer Arbeitskopie mit `'\0'` maskiert, damit z. B. ein `*` in
  `` `code` `` oder in einer URL kein Kursiv auslöst. `**` wird vor `*` geprüft.
- **Code-Blöcke und Tabellen** sind die einzigen mehrzeiligen Strukturen. `GetBlockMap` berechnet
  einmal pro Dokumentversion für jede Zeile, ob sie Fence, Code, Tabellenkopf, Trennzeile,
  Tabellenzeile oder normal ist. Ein offener Code-Block reicht bis zum Ende, wie auf GitHub. Eine
  Tabelle beginnt mit einer `|`-Zeile, auf die direkt eine Trennzeile (`| --- | --- |`) folgt, und
  endet vor der ersten Zeile ohne führendes `|`. Anders als auf GitHub ist das führende `|`
  Pflicht – sonst würde jeder Absatz mit einem `|` beim Tippen zur Tabelle. Ausrichtung per `:`
  wird erkannt, aber nicht dargestellt (alles linksbündig).
- **Cache:** `ParseLine(document, line)` hält pro `TextDocument` (über
  `ConditionalWeakTable`) eine Block-Map und geparste Zeilen für die aktuelle
  `ITextSourceVersion`. Colorizer, Generator und Renderer fragen beim Zeichnen jede sichtbare
  Zeile mehrfach ab – geparst wird trotzdem nur einmal.
- **Textmarker-Farben:** `=={name}…==`. Die akzeptierten Namen kommen aus allen Sprachdateien
  (`Markdown.Color.*`), geschrieben wird in der aktiven Sprache – `=={grün}` und `=={green}` sind
  beide gültig. Gesetzt über `SetColorNames` beim Start (siehe `App.ApplyMarkdownColorNames`).
- `OrderedPath` liefert die hierarchische Anzeige-Nummer (`1.2`); der Markdown-Text selbst
  bleibt Standard (verschachtelte Liste beginnt bei `1.`).

### Darstellung

- **`MarkdownColorizer`** (`DocumentColorizingTransformer`): Schriftgröße/-gewicht für
  Überschriften, Kursiv, Monospace, Farben, Text-Dekorationen. Ein Line-Transformer statt
  XSHD-Highlighting, weil XSHD keine Schriftgrößen kennt. Dekorationen werden addiert, damit
  verschachtelte Formate (`[~~x~~](url)`) beide Linien behalten.
- **`MarkdownElementGenerator`** (`VisualLineElementGenerator`): ersetzt Zeichenbereiche durch
  nullbreite Elemente (ausgeblendet), Ersatztext (`•`, `◦`, `▪`, `1.2.`) oder ein Control
  (Checkbox, klickbar). Das ist derselbe Mechanismus, den AvaloniaEdit für eingeklappte Faltungen
  nutzt. `CaretLine` bestimmt, in welcher Zeile die Inline-Marker sichtbar bleiben.
  Blockmarker (Bullet, Checkbox, Zitat) werden immer gerendert.
- **Tabellen** zeichnet ebenfalls der Generator: Jeder Separator (Leerraum + `|` + Leerraum) wird
  durch ein `TableGridElement` ersetzt, das so breit ist, dass die Spalten bündig stehen, und die
  senkrechte Gitterlinie zeichnet. Die Spaltenbreiten (`GetTableLayout`) misst er pro Tabelle aus
  dem *dargestellten* Zellinhalt (versteckte Marker weggelassen, fett/kursiv/Code in eigener
  Schrift, Kopfzeile fett) und cacht sie pro Dokumentversion, Cursorzeile und Schriftgröße – die
  Cursorzeile zeigt ihre Marker und ist deshalb breiter. Das Gitter ist ein Blockmarker und steht
  auch in der Cursorzeile; nur die Trennzeile wird dort wieder zu Text (wie `---`), sonst ist
  sie eine waagerechte Linie. Die Elemente haben, wie alle anderen, visuelle Länge =
  Dokumentlänge, Klicks landen also richtig; der Cursor springt über einen Separator hinweg.
- **`MarkdownBlockBackground`** (`IBackgroundRenderer`): durchgehende Fläche hinter
  Code-Blöcken, Balken links bei Zitaten, Trennlinie über die volle Breite (außer in der
  Cursorzeile, dort steht `---` als Text).
- **`MarkdownTheme`**: liest Pinsel bei jedem Zeichnen aus den Design-Ressourcen
  (`MdText`, `MdHighlightRed` …). Ein Design-Wechsel braucht daher nur `TextView.Redraw()`.

### `MarkdownEditorController`

Verbindet alles mit dem `TextEditor`:

- registriert Generator, Colorizer und Background-Renderer, schaltet AvaloniaEdits eigene
  Hyperlinks ab;
- **Cursorzeile:** zeigt deren Marker an, aber nur bei Tastatureingabe
  (`revealFollowsCaret`). Nach einem Mausklick bleibt die Zeile unverändert, sonst würde sich
  der Text zwischen den Klicks eines Doppelklicks oder beim Markieren verschieben;
- **Neuzeichnen:** AvaloniaEdit zeichnet nach einer Änderung nur die bearbeitete Zeile neu.
  Ändert sich die Block-Map oder wird eine Listen- oder Tabellenzeile bearbeitet (Nummern
  darunter ändern sich bzw. die Spaltenbreite aller Zeilen), erzwingt der Controller `Redraw()`;
- **Tastatur** (Tunnel-Handler): Enter, Ctrl+Enter, Tab/Shift+Tab, Ctrl+B/I/E/K,
  Ctrl+Shift+S, Ctrl+0–3 → `MarkdownCommands`;
- **Maus:** Rechtsklick öffnet `FormatMenu` (innerhalb der Auswahl bleibt sie erhalten, außerhalb
  wandert der Cursor dorthin, wie in Word), Ctrl+Klick öffnet Links über
  `ShellLauncher.TryOpenUrl`;
- **Slash-Menü:** `/` am Zeilenanfang öffnet `SlashMenu`, der Text zwischen `/` und Cursor
  filtert; das Menü schließt, sobald das `/` weg ist oder der Cursor die Zeile verlässt.
- **Wort-/Zeichenzähler:** Nach Text- oder Auswahländerung zählt ein `DispatcherTimer` (200 ms
  nach der letzten Änderung, nicht pro Tastendruck) über `TextStats.Count` und meldet per
  `CountChanged` an `MainWindowViewModel.SetTextCount` (Statuszeile). Gezählt wird der sichtbare
  Text (`MarkdownSyntax.ToPlainText`, Code-Block-Zeilen roh, ```` ``` ````-Zeilen gar nicht); ein
  Wort ist eine Folge ohne Leerraum mit mindestens einem Buchstaben oder einer Ziffer.

### `MarkdownCommands`

Alle Editierbefehle arbeiten direkt auf dem Markdown-Text, jede Aktion ist **ein Undo-Schritt**.
Rückgabe `false` heißt „nicht zuständig“ – dann greift das Standardverhalten des Editors.

| Methode | Verhalten |
| --- | --- |
| `ContinueBlock` | Enter in Liste/Zitat: nächsten Punkt beginnen (Nummer +1), leerer Punkt beendet die Liste. |
| `Indent` | Tab/Shift+Tab auf Listenpunkten; nummeriert danach neu. |
| `ToggleWrap` | Auswahl (oder Wort unter dem Cursor) in `**`, `*`, `` ` ``, `~~` einschließen bzw. entfernen. |
| `SetHighlight` | Textmarker setzen, Farbe wechseln oder entfernen. |
| `StylesAt` | aktive Formate an der Auswahl – für hervorgehobene Buttons im Formatmenü. |
| `InsertLink` | Ctrl+K: `[Auswahl](…)`, Cursor dorthin, wo noch etwas fehlt. |
| `ToggleTask` | Ctrl+Enter: abhaken oder Zeile zur Checkliste machen. |
| `ToggleHeading` / `SetBlock` | Ctrl+1–3/0 und Slash-Befehle: Blockmarker ersetzen. |
| `InsertAtCaret` | Text einfügen (z. B. `⏱ 12:34` der Stoppuhr), mit Leerzeichen davor, falls nötig. |
| `InsertTable` | `/tabelle`: Tabelle mit zwei Spalten (Titel in der aktiven Sprache, erster markiert) und einer leeren Zeile. |
| `TableTab` | Tab: nächste Zelle der Zeile; in der letzten Spalte bekommt jede Zeile der Tabelle eine neue Zelle (Trennzeile ` --- `), zu kurze Zeilen werden aufgefüllt – ein Undo-Schritt. Shift+Tab: vorige Zelle, von der ersten ans Ende der Zeile darüber (Trennzeile übersprungen). Neue Zeilen entstehen nur per Enter. |
| `TableEnter` | Enter in einer Tabelle: neue leere Zeile darunter (unter dem Kopf: unter der Trennzeile); Enter in leerer letzter Zeile beendet die Tabelle. |
| `TableBackspace` / `TableDelete` | Backspace am Zellanfang / Entf am Zellende: Der Separator zwischen zwei Zellen ist für den Editor *ein* Element und würde komplett gelöscht – die Zeile wäre dann keine Tabellenzeile mehr. Stattdessen springt Backspace in die vorige Zelle (leere Zeile: Zeile entfernen), Entf tut nichts. |

### Menüs

`SlashMenu` und `FormatMenu` sind eigene Popups statt `CompletionWindow`/`ContextMenu`: Der
Fokus bleibt im Editor (Auswahl bleibt sichtbar) und die Optik passt zum Rest. Einträge werden
per `PointerPressed` ausgelöst, weil ein `Button` den Fokus nehmen und erst beim Loslassen
feuern würde. Die Slash-Einträge haben Labels (`Slash.<Befehl>`) und Suchwörter
(`Slash.<Befehl>.Keywords`) aus **allen** Sprachen – `/todo` und `/aufgabe` finden beide die
Checkliste.

## Erinnerungen

```
ReminderViewModel ──setzt──▶ NoteViewModel.Reminder ──▶ NoteRecord.ReminderUtc (gespeichert)
                                       ▲
ReminderService (DispatcherTimer 5 s) ─┘ fällig? → Reminder = null → ToastNotifier.Show
                                                                          │
              Windows-Toast ──Klick──▶ ToastNotifier.OnActivated (Hintergrund-Thread)
                                         ├─ OpenRequested  → MainWindow.ShowNote
                                         └─ SnoozeRequested → MainWindowViewModel.SnoozeReminder
```

- **Polling statt Timer pro Erinnerung:** Alle 5 s wird gegen die Uhr geprüft. Standby,
  Zeitumstellung oder geänderte Systemzeit können so nichts verschlucken – nach dem Aufwachen
  holt der nächste Tick alles nach.
- **Einmalig:** Die Erinnerung wird *vor* dem Anzeigen gelöscht. Ein Snooze setzt eine neue.
- **Verpasst:** Ist eine Erinnerung mehr als 2 Minuten überfällig (z. B. weil die App nicht
  lief), sagt der Text „Verpasste Erinnerung“ mit ursprünglicher Zeit.
- **Anzeige aktualisieren:** Einmal pro Minute bzw. beim Datumswechsel ruft der Service
  `RefreshReminder()` auf, damit „morgen 09:00“ um Mitternacht zu „heute 09:00“ wird.
- **`ToastNotifier`:** Szenario `Reminder` (bleibt stehen, bis man reagiert), Auswahlbox für
  Snooze-Minuten (5/10/30/60), Buttons *Später erinnern* (Hintergrund-Aktivierung), *Öffnen*,
  *Schließen*. `Tag = noteId` ersetzt eine noch sichtbare ältere Erinnerung derselben Notiz.
  `ToastNotificationManagerCompat` registriert die App unter HKCU ohne Installer.
- **Start durch Toast-Klick:** Läuft FlashNotes nicht, startet Windows die App.
  `ToastNotifier.LaunchedByToast` verhindert, dass dann automatisch das Fenster aufgeht – das
  macht nur *Öffnen*.
- **`ReminderTime`:** Parser für die Freitext-Eingabe (Deutsch und Englisch, unabhängig von der
  UI-Sprache) und Formatierer („heute 14:30“, „Fr 10:00“). Datumsformate folgen der App-Sprache
  (`Loc.Instance.Culture`), nicht der Windows-Einstellung. Die Methode ist rein und nimmt `now`
  als Parameter – gut testbar.

## Stoppuhr

`StopwatchViewModel` speichert statt eines Zählers den **Startzeitpunkt** des laufenden
Abschnitts (`StopwatchStartedUtc`, `null` = pausiert) plus die Summe früherer Abschnitte
(`StopwatchElapsedMs`) in `settings.json`. Dadurch läuft die Zeit über Ausblenden, Neustarts
und Standby korrekt weiter. Es gibt eine Stoppuhr für die ganze App, nicht pro Notiz.
*In Notiz einfügen* feuert `InsertRequested`; `MainWindow` schreibt den Text über
`MarkdownCommands.InsertAtCaret` in den Editor.

## Einstellungen und Autostart

`SettingsViewModel` schreibt jede Änderung sofort in `AppSettings` und speichert. Design und
Sprache werden sofort angewendet (`AppThemes.Apply`, `Loc.SetLanguage`). ComboBoxen schreiben
beim Neuaufbau ihrer Items kurz `null` zurück – die `On…Changed`-Handler ignorieren das.

**Hotkey aufzeichnen:** `HotKeyRecorder` (ein `Button`) übersetzt nur den nächsten Tastendruck
in einen String wie `"Ctrl+Alt+N"`; ob der gültig ist, entscheidet das ViewModel über
`HotKeyGesture.TryParse` und `ActivationHotKey.TryApply`. Ungültige Eingaben lassen die
Aufzeichnung offen.

**Autostart (`AutoStart`)** liegt ausschließlich in der Registry:
`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`, Wert `FlashNotes`,
Inhalt `"<Pfad zur Exe>" --autostart`.

- Keine Kopie in `settings.json`: Deaktiviert jemand FlashNotes im Task-Manager, soll der
  Schalter in der App das auch zeigen. `IsEnabled()` liest dafür zusätzlich
  `…\Explorer\StartupApproved\Run` (erstes Byte ungerade = im Task-Manager deaktiviert).
- `SetEnabled` löscht diesen Approved-Wert, damit eine frühere Deaktivierung den neuen Eintrag
  nicht stumm schaltet.
- `--autostart` sorgt dafür, dass die App bei der Anmeldung unsichtbar im Tray startet.
  `UpgradeEntry()` ergänzt das Argument bei Einträgen älterer Versionen.
- Eingetragen wird der Pfad der laufenden Exe – nach dem Verschieben einmal aus- und
  wieder einschalten.

## Lokalisierung

- Jede Sprache ist eine flache JSON-Datei `Assets/Lang/<code>.json` (`"Schlüssel": "Text"`),
  eingebettet als `AvaloniaResource`. `Loc` findet beim Start alle Dateien selbst.
- `"_language"` ist der Anzeigename in der Sprachauswahl.
- Platzhalter `{0}`, `{1}` wie bei `string.Format` (formatiert mit der Kultur der App-Sprache).
  Ein Tippfehler in einem Platzhalter führt nicht zum Absturz, es wird der Rohtext gezeigt.
- Fehlende Schlüssel fallen auf Englisch zurück, fehlt er auch dort, erscheint der Schlüssel
  selbst – sichtbar, aber nichts bricht.

**Im Code:**

```csharp
Loc.T("Status.Saved");                    // einfacher Text
Loc.T("Warning.HotKey", error);           // mit Platzhalter
Loc.Instance.LanguageChanged += Refresh;  // für selbst zusammengebaute Texte
```

**In XAML:**

```xml
<UserControl xmlns:l="using:FlashNotes.Services.Localization">
    <TextBlock Text="{l:Tr Settings.Title}" />
```

`TrExtension` liefert ein Binding, das einem Sprachwechsel sofort folgt.

**Neue Sprache:** `en.json` kopieren → `<code>.json` (möglichst ein gültiger Kulturcode wie
`fr`, damit Datums-/Zahlenformate passen) → `_language` setzen → übersetzen. Beim nächsten
Build ist sie auswählbar.

**Neuer Text:** immer zuerst in `en.json` eintragen, dann in den anderen Sprachen.

## Designs (Hell/Dunkel)

Alle Farben sind Ressourcen in `App.axaml` unter `ResourceDictionary.ThemeDictionaries`
(`Light` und `Dark`). Zwei Präfixe:

- `Flash*` – Oberfläche (`FlashBg`, `FlashText`, `FlashAccent`, `FlashBorder` …)
- `Md*` – Markdown-Darstellung (`MdText`, `MdMuted`, `MdCodeBackground`, `MdHighlight<Farbe>` …)

`AppThemes.Apply` setzt nur `Application.RequestedThemeVariant` (`System` = `ThemeVariant.Default`,
folgt also auch späteren Windows-Änderungen). XAML nutzt `{DynamicResource …}`, der Editor liest
über `MarkdownTheme` beim Zeichnen und wird bei `ActualThemeVariantChanged` neu gezeichnet.
**Keine festen Farben in XAML oder Code** – sonst passt das Dunkel-Design nicht mehr.

## Threading-Regeln

| Quelle | Thread | Weg zurück auf den UI-Thread |
| --- | --- | --- |
| Hotkey (`WM_HOTKEY`) | Hotkey-Thread | `dispatchToUi` → `Dispatcher.UIThread.Post` |
| Zweitstart (`SingleInstanceGate`) | Listener-Thread | `Dispatcher.UIThread.Post(ShowWindow)` |
| `NoteStore.PendingChanged` | Timer-Thread | `Dispatcher.UIThread.Post` im ViewModel |
| Toast-Klicks (`ToastNotifier`) | Hintergrund-Thread | `Dispatcher.UIThread.Post` in `App.Compose` |
| `ReminderService` | UI-Thread (`DispatcherTimer`) | – |

`NoteStore.Flush()` ist thread-sicher (Lock + `ConcurrentDictionary`) und wird sowohl vom Timer
als auch synchron vom UI-Thread aufgerufen. Alles, was ViewModels oder Controls anfasst, muss auf
dem UI-Thread laufen.

## Testen

Es gibt derzeit keine Unit-Test-Projekte. Vorhanden ist ein Ende-zu-Ende-Smoke-Test:

```powershell
dotnet build
powershell -ExecutionPolicy Bypass -File tools\smoke-test.ps1
```

Der Test startet `bin\Debug\net9.0\FlashNotes.exe` und schickt **echte Tastendrücke** an die
Desktop-Session – währenddessen nicht tippen und keine andere FlashNotes-Instanz laufen lassen.
Geprüft werden: Fenster beim ersten Start, Hotkey ein/aus, Vordergrundfokus, Autosave ohne
Speichern-Klick, Fenster bleibt bei Fokusverlust offen, Hotkey holt das verdeckte Fenster nach
vorne, Esc blendet aus, Verhalten beim Zweitstart. Ein Screenshot landet unter
`%TEMP%\flashnotes-shot.png`.

Gute Kandidaten für Unit-Tests, weil rein und ohne UI: `MarkdownSyntax.Parse`,
`ReminderTime.TryParse` (nimmt `now` als Parameter), `HotKeyGesture.TryParse`.

**Manuelle Checkliste vor einem Release:**

- Hotkey aus einer anderen App (auch Vollbild) ein- und ausblenden
- Tippen, sofort Esc, App über Tray beenden, neu starten → Text da?
- Hell/Dunkel/System und Sprache umschalten, ohne Neustart
- Erinnerung in 1 Minute setzen, App beenden, nach 2 Minuten starten → „verpasst“
- Autostart an, im Task-Manager deaktivieren, Einstellungen öffnen → Schalter aus?

## Typische Erweiterungen – Kochrezepte

### Neue Einstellung

1. Property in `Models/AppSettings.cs` mit sinnvollem Standardwert (alte `settings.json` ohne
   das Feld müssen weiter funktionieren).
2. `[ObservableProperty]` in `SettingsViewModel`, im Konstruktor aus `store.Settings` lesen,
   in `partial void On<Name>Changed` zurückschreiben + `store.Save()`.
3. Steuerelement in `Views/SettingsPanel.axaml`, Texte in alle `Assets/Lang/*.json`.
4. Die Stelle, die die Einstellung nutzt, liest `settingsStore.Settings.<Name>` bzw.
   `viewModel.Settings.<Name>`.

### Neue Markdown-Syntax (inline)

1. Ggf. neues Flag in `MdStyle` (`MarkdownSyntax.cs`).
2. Regex + Eintrag in `ParseInline` – Reihenfolge und Maskierung beachten.
3. Darstellung in `MarkdownColorizer` (und ggf. `MarkdownTheme` + Ressource in `App.axaml`
   für beide Designs).
4. Kürzel in `MarkdownEditorController.OnKeyDown` → `MarkdownCommands.ToggleWrap`.
5. Zeile in der Hilfe (`HelpPanel`) und Texte in den Sprachdateien.

### Neuer Block-Typ / Slash-Befehl

1. `MdBlock` bzw. `MdBlockCommand` erweitern, Erkennung in `MarkdownSyntax.Parse`
   (und `BlockPrefixRx` in `MarkdownCommands`).
2. Marker-Ersatz in `MarkdownElementGenerator`, ggf. Hintergrund in `MarkdownBlockBackground`.
3. Eintrag in der Liste in `SlashMenu` + `Slash.<Befehl>` / `Slash.<Befehl>.Keywords` in den
   Sprachdateien, Umsetzung in `MarkdownCommands.SetBlock`.

### Neue Textmarker-Farbe

Nur drei Stellen: Wert in `MdColor`, Pinsel `MdHighlight<Name>` je Design in `App.axaml`,
Namen `Markdown.Color.<Name>` in allen Sprachdateien. Ressourcenschlüssel und Farbnamen werden
aus dem Enum-Namen abgeleitet.

### Neues Kopfzeilen-Menü (wie Glocke/Uhr)

ViewModel implementiert `IHeaderMenuViewModel`, View erbt von `HeaderMenuView` und ruft nach
`InitializeComponent` die Basis-Initialisierung mit dem Flyout-Button auf. In `MainWindow`
die Instanz in `CloseHeaderMenus()` aufnehmen, damit Esc und Ausblenden sie schließen.

### Andere Plattformen

Die UI ist Avalonia und damit grundsätzlich plattformübergreifend. Windows-spezifisch sind:
`Win32GlobalHotKeyService` (Alternative: neue `IGlobalHotKeyService`-Implementierung),
`ForegroundWindowHelper`, `AutoStart` (Registry), `ToastNotifier` und das Windows-TFM in der
`.csproj`. Die Aufrufer prüfen bereits `OperatingSystem.IsWindows()` bzw. nutzen den
`NullGlobalHotKeyService`.

## Konventionen

- **Sprache:** Code, Bezeichner und Kommentare auf Englisch; UI-Texte ausschließlich über die
  Sprachdateien – keine Strings im Code oder XAML.
- **Kommentare** erklären das *Warum* (Windows-Eigenheiten, AvaloniaEdit-Verhalten), nicht das
  *Was*. XML-Doc-Kommentare an öffentlichen Membern.
- **Fehler:** Nur konkrete Ausnahmetypen fangen (`IOException`, `UnauthorizedAccessException`,
  `JsonException` …). Grundregel: Datenverlust verhindern, App nicht wegen Komfortfunktionen
  abstürzen lassen; Fehler für den Nutzer als Text über `Warning`/`Error` im ViewModel.
- **Daten:** Nie Nutzerdaten löschen – kaputte Dateien überspringen, gelöschte Notizen in den
  Papierkorb. Dateiformat abwärtskompatibel halten (neue Felder mit Standardwert).
- **Sicherheit:** Links aus Notizen nur über `ShellLauncher.TryOpenUrl` öffnen (erlaubt nur
  `http`, `https`, `mailto`) – ein Link darf nie ein Programm oder eine lokale Datei starten.
- **MVVM:** `CommunityToolkit.Mvvm`-Generatoren (`[ObservableProperty]`, `[RelayCommand]`),
  Compiled Bindings; ViewModels referenzieren keine Avalonia-Controls.
