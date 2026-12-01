# ⚡ FlashNotes

**Schnelle Notizen für Windows – ein Tastendruck, tippen, Esc. Fertig.**

FlashNotes wohnt im System-Tray und erscheint auf Knopfdruck (`Ctrl+Shift+Space`) als
schwebendes Panel über jeder anderen App – ähnlich wie Spotlight oder Alfred, nur für
Notizen. Gespeichert wird automatisch, ohne „Speichern“-Klick. Jede Notiz ist ein Tab, und
der Editor stellt Markdown direkt beim Tippen formatiert dar, wie in Bear oder Notion.

- **Global erreichbar** – Hotkey funktioniert aus jeder App, auch wenn FlashNotes im Hintergrund ist
- **Nie wieder speichern** – Autosave nach jedem Tastendruck, absturzsicher geschrieben
- **Live-Markdown** – Überschriften, Listen, Checklisten, Code, Links, farbige Textmarker
- **Slash-Menü & Kürzel** – `/` am Zeilenanfang, `Ctrl+B`, `Ctrl+1` …, Rechtsklick-Formatmenü
- **Erinnerungen** – Windows-Benachrichtigung zu einer Notiz, mit „Später erinnern“
- **Stoppuhr** – läuft auch weiter, wenn das Fenster zu ist oder der PC im Standby war
- **Hell, dunkel oder wie Windows** – Design umschaltbar ohne Neustart
- **Deutsch & Englisch** – weitere Sprachen per JSON-Datei, ohne Code anzufassen
- **Deine Daten bleiben lesbar** – jede Notiz ist eine einfache JSON-Datei auf deinem PC

> Entwickler-Infos (Architektur, Aufbau, Erweitern): siehe [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md).

---

## Voraussetzungen

- Windows 10 (Version 2004 / Build 19041) oder neuer
- Zum Bauen: [.NET SDK 9](https://dotnet.microsoft.com/download) oder neuer

## Installation

Es gibt (noch) keinen Installer. Aus dem Quellcode bauen:

```powershell
git clone https://github.com/TimLemx/FlashNotes.git
cd FlashNotes
dotnet build -c Release
```

Die Exe liegt danach unter `bin\Release\net9.0\FlashNotes.exe`. Für eine eigenständige Version,
die auch ohne installiertes .NET läuft:

```powershell
dotnet publish -c Release -r win-x64 --self-contained -o publish
```

Starten, fertig. Wer FlashNotes bei jeder Anmeldung dabei haben will, schaltet in den
Einstellungen *Mit Windows starten* ein – dann startet es unsichtbar im Tray.

---

## Bedienung

| Aktion | Wie |
| --- | --- |
| Fenster ein-/ausblenden | `Ctrl+Shift+Space` (global). Liegt das Fenster offen hinter einer anderen App, holt der Hotkey es nach vorne. |
| Neue Notiz (neuer Tab) | `Ctrl+N` oder `＋` neben der Tab-Leiste |
| Zur nächsten Notiz wechseln | `Ctrl+Tab` – ein Tab nach rechts, nach dem letzten wieder zum ersten |
| Notiz anheften / lösen | Stern auf dem Tab (erscheint beim Drüberfahren), `Ctrl+Shift+P` oder Rechtsklick auf den Tab. Angeheftete Notizen stehen immer links, tragen einen gefüllten Stern und lassen sich erst nach dem Lösen schließen. |
| Tabs umsortieren | Tab mit der Maus an eine andere Stelle ziehen. Angeheftete Tabs bleiben vor den übrigen; die Reihenfolge bleibt über Neustarts erhalten. |
| Notiz schließen | `Ctrl+W` oder `✕` auf dem Tab (die Notiz wandert in den Papierkorb-Ordner, siehe unten) |
| Ausblenden | `Esc`, Minimieren-Button oder Klick auf das Tray-Symbol |
| Fenster verschieben / maximieren | Kopfzeile ziehen / doppelklicken |
| Einstellungen | Zahnrad oben rechts, `Ctrl+,` oder Tray-Menü |
| Markdown-Hilfe | `?` oben rechts |
| Wörter und Zeichen zählen | steht unten in der Statuszeile – ist Text markiert, nur für die Auswahl. Gezählt wird der sichtbare Text, ohne Markdown-Zeichen wie `**` oder `#`. |
| Beenden | Tray-Menü → *Beenden* (das `✕` des Fensters blendet standardmäßig nur aus) |

Ein Klick in eine andere App blendet FlashNotes bewusst **nicht** aus – so kannst du in Ruhe
zwischen FlashNotes und einer anderen App hin- und herkopieren. `Esc` schließt immer von innen
nach außen: erst offene Menüs, dann Overlays, zuletzt das Fenster.

### Markdown

Der Editor rendert beim Tippen direkt: `# Überschrift` erscheint sofort groß, die Raute
verschwindet. Keine Vorschau, kein Umschalten. Gespeichert wird trotzdem reiner Markdown-Text.

| Syntax | Wirkung | Kürzel |
| --- | --- | --- |
| `# Überschrift` (`##`, `###`) | groß und fett, je Ebene kleiner | `Ctrl+1/2/3` (`Ctrl+0` = Text) |
| `**fett**`, `*kursiv*` | fett / kursiv | `Ctrl+B`, `Ctrl+I` |
| `~~durchgestrichen~~` | durchgestrichen | `Ctrl+Shift+S` |
| `==markiert==` | gelber Textmarker | Rechtsklick |
| `=={rot}markiert==` | farbiger Textmarker: `orange`, `rot`, `grün`, `blau`, `lila` | Rechtsklick |
| `` `code` `` | Monospace, grau hinterlegt | `Ctrl+E` |
| `[Text](url)`, `https://…` | Link; **Ctrl+Klick** öffnet im Browser | `Ctrl+K` |
| `- [ ] Aufgabe`, `- [x] erledigt` | anklickbare Checkbox | `Ctrl+Enter` |
| `- Punkt` | Aufzählung (`•`, verschachtelt `◦`, `▪`) | |
| `1. Punkt` | nummerierte Liste (verschachtelt `1.1`, `1.2`) | |
| `> Zitat` | Balken links, kursiv | |
| ```` ``` ```` … ```` ``` ```` | Code-Block | |
| `---` | Trennlinie | |
| `\| a \| b \|` + Zeile `\| --- \| --- \|` | Tabelle mit fetter Kopfzeile, Spalten bündig | `/tabelle` |

Dazu wie in Bear/Notion:

- **`/` am Zeilenanfang** öffnet ein Blockmenü. Weitertippen filtert (`/che` → Checkliste),
  Pfeiltasten + Enter wählen.
- **Enter** in einer Liste beginnt den nächsten Punkt, Enter in einem *leeren* Punkt beendet sie.
- **Tab / Shift+Tab** rückt Listenpunkte ein und aus.
- **In Tabellen** springt Tab zur nächsten Zelle der Zeile, in der letzten Zelle fügt Tab rechts eine
  neue Spalte an (Tab = nach rechts, Enter = nach unten). Shift+Tab geht eine Zelle zurück. Enter
  fügt eine leere Zeile darunter ein, Enter in einer leeren letzten Zeile beendet die Tabelle.
  Backspace am Zellanfang springt in die vorige Zelle, in einer leeren Zeile entfernt es die Zeile. Jede Tabellenzeile muss mit `|` beginnen; gespeichert wird normales
  Markdown, wie es auch GitHub versteht.
- **`Ctrl+B` & Co. ohne Auswahl** formatieren das Wort unter dem Cursor; nochmal drücken entfernt es.
- **Rechtsklick** öffnet ein Formatmenü mit Textmarker-Farben und Zwischenablage.
- **`Ctrl+F` / `Ctrl+H`** suchen bzw. ersetzen.

In der Zeile mit dem Cursor bleiben die Steuerzeichen gedämpft sichtbar, damit man beim
Tippen sieht, ob man sich noch „in“ einer Formatierung befindet.

### Erinnerungen

Die **Glocke** in der Kopfzeile stellt eine Erinnerung für die offene Notiz – per Schnellwahl
(10/30 Min., 1/3 Std., heute Abend, morgen früh, nächste Woche) oder als Freitext:

| Eingabe | Bedeutung |
| --- | --- |
| `20`, `20m`, `1,5h`, `in 2 std`, `2d` | relativ ab jetzt |
| `14:30`, `14 uhr`, `2pm` | heute – oder morgen, wenn die Zeit schon vorbei ist |
| `morgen 9`, `tomorrow 9:30`, `übermorgen`, `fr 10` | Tag (ohne Uhrzeit: 9:00) |
| `5.11. 14:00`, `05.11.2026 8:15`, `2026-11-05 14:00` | festes Datum |

Zur fälligen Zeit erscheint eine Windows-Benachrichtigung mit *Öffnen*, *Später erinnern*
(5/10/30/60 Min.) und *Schließen*. Lief FlashNotes zu dem Zeitpunkt nicht, kommt sie beim
nächsten Start als „verpasste Erinnerung“.

### Stoppuhr

Die **Uhr** neben der Glocke: Start/Pause, Zurücksetzen und *Zeit in Notiz einfügen*
(schreibt z. B. `⏱ 12:34` an die Cursorposition). Sie läuft weiter, auch wenn das Fenster
ausgeblendet ist, FlashNotes neu startet oder der PC schläft.

---

## Einstellungen

Alle Änderungen greifen sofort, ohne Neustart.

| Einstellung | Bedeutung |
| --- | --- |
| Tastenkürzel | Feld anklicken, neue Kombination drücken (Esc bricht ab). Ist sie belegt, bleibt die alte aktiv. |
| Sprache | Englisch (Standard) oder Deutsch |
| Design | Hell, Dunkel oder wie Windows |
| Mit Windows starten | Startet nach der Anmeldung unsichtbar im Tray |
| In der Taskleiste anzeigen | Solange das Fenster offen ist, inkl. Alt+Tab |
| Beim Einblenden neue Notiz | Statt mit der zuletzt offenen Notiz weiterzumachen |
| ✕ beendet FlashNotes | Standard: ✕ blendet nur aus, FlashNotes läuft im Tray weiter |

## Wo liegen meine Daten?

Alles liegt lokal unter `%LOCALAPPDATA%\FlashNotes` – es wird nichts ins Internet geschickt.

```
notes\<id>.json     eine Datei pro Notiz
trash\              geschlossene Notizen (werden nie endgültig gelöscht)
settings.json       Einstellungen, Fenstergröße, Tab-Reihenfolge, Stoppuhr
```

Eine Notiz ist schlichtes JSON mit dem Markdown-Text darin. Selbst wenn die App einmal nicht
startet, kommst du mit jedem Texteditor an deine Notizen. Eine geschlossene Notiz lässt sich
wiederherstellen, indem man ihre Datei aus `trash\` zurück nach `notes\` verschiebt (den
Zeitstempel-Präfix im Dateinamen dabei entfernen).

`settings.json` darf auch von Hand bearbeitet werden (Button *settings.json öffnen* in den
Einstellungen); Änderungen greifen beim nächsten Start.

## Weitere Sprache hinzufügen

`Assets/Lang/en.json` kopieren, als `<code>.json` speichern (z. B. `fr.json`), `"_language"` auf
den Namen der Sprache setzen (`"Français"`) und die Texte übersetzen. Nach dem nächsten Build
steht die Sprache in den Einstellungen zur Auswahl – Code muss dafür nicht geändert werden.
Details in der [Entwicklerdokumentation](docs/DEVELOPMENT.md#lokalisierung).

## Bekannte Einschränkungen

- Nur Windows (globaler Hotkey, Vordergrund-Aktivierung, Autostart und Benachrichtigungen
  nutzen Windows-APIs).
- `Pos1` springt bei einer Überschrift an den sichtbaren Textanfang, nicht vor die ausgeblendete
  Raute. Um eine Überschrift zurück in Text zu verwandeln: `Ctrl+0`.

## Technik

C# / .NET 9 · [Avalonia UI 11](https://avaloniaui.net/) · [AvaloniaEdit](https://github.com/AvaloniaUI/AvaloniaEdit)
(`OneWare.AvaloniaEdit`) · CommunityToolkit.Mvvm · Microsoft.Toolkit.Uwp.Notifications

## Lizenz

© 2026 TimLemx. Alle Rechte vorbehalten.

Der Quellcode ist zur Ansicht öffentlich (z. B. als Arbeitsprobe). Er steht unter keiner
Open-Source-Lizenz: Kopieren, Weiterverbreiten, Verändern oder Weiterverwenden – ganz oder in
Teilen – ist ohne ausdrückliche schriftliche Genehmigung nicht gestattet. Beiträge (Pull Requests,
Issues) werden nicht angenommen.
