# ScreenSplitter – Bedienungsanleitung

> English summary: see the [README](../README.md#english).

## Inhalt

1. [Installation](#1-installation)
2. [Erster Start](#2-erster-start)
3. [Monitore zeichnen](#3-monitore-zeichnen)
4. [Layout übernehmen](#4-layout-übernehmen)
5. [Layouts speichern, laden, wechseln](#5-layouts-speichern-laden-wechseln)
6. [Tray-Icon](#6-tray-icon)
7. [Autostart](#7-autostart)
8. [Sicherheitsnetze und Notfall](#8-sicherheitsnetze-und-notfall)
9. [Tastenkürzel](#9-tastenkürzel)
10. [Tipps für Fernseher](#10-tipps-für-fernseher)
11. [Fehlerbehebung](#11-fehlerbehebung)
12. [Für Administratoren](#12-für-administratoren)

---

## 1. Installation

1. `ScreenSplitter-Setup-1.4.0.exe` ausführen und die UAC-Abfrage bestätigen.
2. Option **„Mit Windows starten“** angehakt lassen, wenn das Layout nach jedem PC-Start automatisch aktiv sein soll.
3. Das Setup installiert:
   - das Programm nach `C:\Program Files\ScreenSplitter`,
   - den Windows-Dienst **ScreenSplitter** (startet automatisch),
   - den virtuellen Anzeigetreiber „ScreenSplitter Virtual Display Adapter“ (Geräte-Manager › Grafikkarten).

Mehr zum Treiber und zu Spielen mit Anti-Cheat: [README › Treibersignatur](../README.md#treibersignatur-und-anti-cheat).

## 2. Erster Start

Startmenü › **ScreenSplitter**. Das Fenster besteht aus drei Bereichen:

| Bereich | Inhalt |
|---|---|
| **Links** | physische Bildschirme, Liste der virtuellen Monitore, Eigenschaften, Editor-Einstellungen |
| **Mitte** | Vorschau des gewählten Bildschirms mit den gezeichneten Monitoren |
| **Oben** | Vorlagen, Neu, Zurücksetzen, Laden, Speichern, **Deaktivieren**, **Übernehmen** |
| **Unten** | Hinweise zum Layout und Status des Dienstes (grün = aktiv) |

![Editor](screenshots/editor.png)

**Schritt 1 – Bildschirm wählen:** Oben links in der Miniatur auf den Bildschirm klicken, der geteilt werden
soll (z. B. den Fernseher). Mit **Vorschau** wird ein aktuelles Bild des Bildschirms aufgenommen, damit du siehst,
wo was liegt. Graue Kästchen in der Miniatur sind bereits virtuelle Monitore und nicht auswählbar.

## 3. Monitore zeichnen

| Aktion | So geht's |
|---|---|
| Neuer Monitor | Auf **freier Fläche** mit gedrückter linker Maustaste ein Rechteck aufziehen |
| Verschieben | Rechteck anklicken und ziehen |
| Größe ändern | an einem der **8 weißen Griffe** oder an der Kante ziehen |
| Exakte Werte | links unter „Ausgewählter Monitor“ X, Y, B (Breite), H (Höhe) eintippen, Enter |
| Hauptbildschirm | **Doppelklick** auf das Rechteck oder Button „★ Hauptbildschirm“ |
| Löschen | Rechteck wählen, **Entf** oder Button „Löschen“ |
| Lücke füllen | Rechtsklick › „Freie Breite / Höhe / Bereich ausfüllen“ |
| Vorlage | oben „Vorlage wählen…“ (2 oder 3 nebeneinander, 2 übereinander, 2×2, groß + 2 …) |

- Die Monitore werden automatisch **nummeriert** (1, 2, 3 …) – so erscheinen sie auch in Windows.
- Rechtecke **rasten** am Raster und an den Kanten anderer Monitore bzw. des Bildschirms ein.
  Rastergröße links unter „Editor“ einstellbar; **Alt** gedrückt halten = frei positionieren.
- **Rot gestrichelt** = Monitore überlappen sich (muss behoben werden).
- Mindestgröße eines Monitors: 320 × 320 Pixel, maximal 16 Monitore.
- Nicht belegte Flächen bleiben im Betrieb **schwarz**.

## 4. Layout übernehmen

1. **✓ Übernehmen** klicken.
2. Windows erhält die virtuellen Monitore; der Bildschirm wird kurz schwarz und zeigt dann die neue Aufteilung.
3. Es erscheint der Dialog **„Layout behalten?“** – innerhalb von **15 Sekunden** auf
   **„Änderungen behalten“** klicken. Ohne Klick wird automatisch der vorherige Zustand wiederhergestellt
   (wie bei Windows' eigener Auflösungsänderung).

Danach gilt:

- In **Einstellungen › System › Anzeige** stehen die virtuellen Monitore („ScreenSplit 1“, „ScreenSplit 2“ …)
  in genau der gezeichneten Anordnung. Die Skalierung (z. B. 150 %) kann pro Monitor eingestellt werden und
  wird gemerkt. Die Auflösung ist fest – sie ändert man im Editor.
- **Maximieren** füllt nur den jeweiligen Monitor, **Win + Pfeiltasten** und **Win + Umschalt + Pfeil**
  verschieben Fenster zwischen den Monitoren, die Taskleiste erscheint wie bei echten Monitoren.
- Fenster, die noch auf dem „echten“ (jetzt verdeckten) Bildschirm lagen, werden automatisch auf den
  Hauptmonitor geholt.

**Deaktivieren** (oben rechts oder im Tray-Menü) entfernt die virtuellen Monitore und stellt die ursprüngliche
Anzeige wieder her.

## 5. Layouts speichern, laden, wechseln

- **Speichern…** legt das Layout als JSON-Datei ab (Standardordner `C:\ProgramData\ScreenSplitter\Layouts`).
  Beim Übernehmen wird ein noch ungespeichertes Layout automatisch dort gespeichert.
- **Laden…** öffnet eine Layout-Datei. Passt die Auflösung nicht zum gewählten Bildschirm, wird das Layout
  proportional skaliert.
- **Zurücksetzen** verwirft Änderungen und lädt den zuletzt gespeicherten Stand.
- **Layout wechseln** geht auch direkt über das Tray-Menü (Liste aller gespeicherten Layouts).

Beispiel einer Layout-Datei:

```json
{
  "schemaVersion": 1,
  "name": "Wohnzimmer-TV",
  "target": { "devicePath": "\\\\?\\DISPLAY#...", "friendlyName": "4K TV", "width": 3840, "height": 2160, "refreshHz": 60 },
  "monitors": [
    { "x": 0,    "y": 0,    "width": 2560, "height": 2160, "isPrimary": true  },
    { "x": 2560, "y": 0,    "width": 1280, "height": 1080, "isPrimary": false },
    { "x": 2560, "y": 1080, "width": 1280, "height": 1080, "isPrimary": false }
  ]
}
```

## 6. Tray-Icon

Das ScreenSplitter-Symbol im Infobereich (rechts unten, ggf. unter „^“):

| Menüpunkt | Funktion |
|---|---|
| Status (grau) | aktives Layout bzw. „Inaktiv“ |
| Editor öffnen | Hauptfenster anzeigen (auch per Doppelklick aufs Symbol) |
| Layout aktivieren / deaktivieren | letztes Layout ein- bzw. ausschalten |
| Layout wechseln › | gespeichertes Layout direkt übernehmen |
| Beenden | beendet nur die Oberfläche – ein aktives Layout bleibt aktiv (der Dienst läuft weiter) |

Das Schließen des Fensters (X) minimiert ScreenSplitter in den Infobereich.

## 7. Autostart

„**Mit Windows starten**“ (links unter Einstellungen, standardmäßig an):

- Der **Dienst** aktiviert beim PC-Start automatisch das zuletzt bestätigte Layout – schon **vor der Anmeldung**,
  d. h. Anmeldebildschirm, Sperrbildschirm und UAC-Abfragen erscheinen bereits auf den virtuellen Monitoren.
- Nach der Anmeldung startet das **Tray-Icon**.
- Wurde das Layout vor dem Herunterfahren deaktiviert, bleibt es auch nach dem Neustart aus.

### Maus in Spielen

Greift ein Spiel selbst nach der Maus (es versteckt den Zeiger, während du dich umsiehst), bleibt der Zeiger im Spiel:

- **Vollbild:** ab dann die ganze Zeit. Mit **Alt+Tab** oder der Windows-Taste kommst du heraus.
- **Fenster:** nur, während das Spiel den Zeiger versteckt. Im Menü kannst du das Fenster normal verlassen.

Steam, andere Launcher, Browser und normale Programme halten die Maus nie fest.

Manche Spiele zeichnen einen eigenen Zeiger und verstecken den von Windows. Dann hilft auch im Fenster nur Alt+Tab.

Abschalten: **Einstellungen › Maus in Spielen festhalten**. Die Änderung gilt sofort.

### Bild: Gamma, Helligkeit, Kontrast, Farbe

Die Farbregler der NVIDIA-Systemsteuerung zeigen bei aktivem Layout keine Wirkung. Nimm stattdessen die Regler
links im Editor unter **Bild**. Sie wirken sofort und auf alle Monitore gleichzeitig. Ein höheres Gamma macht dunkle
Stellen heller. **Zurücksetzen** stellt das normale Bild wieder her. Zuschauer eines Streams und Screenshots einzelner
Monitore sehen die Änderung nicht.

### Updates

ScreenSplitter sucht beim Start und danach alle 30 Minuten nach einer neuen Version. Gibt es eine, erscheint unten rechts
ein kleines Fenster mit den Knöpfen **Jetzt aktualisieren** und **Später**. In Spielen und Vollbild-Videos wartet es, bis du
fertig bist. Erst nach dem Klick auf **Jetzt aktualisieren** wird die neue Version geladen und installiert:

- Von allein wird nie etwas geladen oder installiert, denn die geteilten Monitore gehen dabei für etwa eine halbe Minute aus.
- Windows fragt einmal nach Administratorrechten.
- Danach kommen Tray-Icon und Layout von selbst zurück.
- Nach **Später** erreichst du das Update weiter über das Tray-Menü oder links im Editor unter *Einstellungen*.

Jedes Update ist signiert. Eine veränderte oder unvollständige Datei wird nicht installiert. Abschalten:
**Einstellungen › Automatisch nach Updates suchen**. Übertragen wird dabei nichts außer der Anfrage an GitHub.
Die portable Version meldet neue Versionen nur und öffnet die Download-Seite.

## 8. Sicherheitsnetze und Notfall

ScreenSplitter ist so gebaut, dass du **nie ohne Bild** dastehst:

| Situation | Was passiert |
|---|---|
| Neues Layout nicht bestätigt | nach 15 s automatische Rückkehr zum vorherigen Zustand |
| **Strg + Alt + Umschalt + F12** | Layout wird sofort deaktiviert (funktioniert auch auf dem Anmeldebildschirm) |
| Compositor stürzt ab | Dienst startet ihn neu; nach 3 Abstürzen in 2 Minuten wird das Layout deaktiviert |
| Compositor hängt (> 20 s) | wird beendet und neu gestartet |
| Dienst stürzt ab / wird beendet | der Treiber entfernt die virtuellen Monitore nach ca. 6 s selbstständig (Watchdog) |

Letzter Ausweg: Abgesicherter Modus oder in einer Admin-Konsole `sc stop ScreenSplitter`.

## 9. Tastenkürzel

| Kürzel | Wo | Funktion |
|---|---|---|
| Strg + Alt + Umschalt + F12 | überall | Notfall: Layout deaktivieren |
| Doppelklick | Editor | Hauptbildschirm festlegen |
| Entf / Rücktaste | Editor | Monitor löschen |
| Pfeiltasten | Editor | Monitor um 1 px verschieben |
| Umschalt + Pfeiltasten | Editor | um einen Rasterschritt verschieben |
| Strg + Pfeiltasten | Editor | Größe ändern |
| Alt beim Ziehen | Editor | Raster ignorieren |
| Esc | Editor | Auswahl aufheben |
| Win + Pfeiltasten | Windows | Fenster an Monitorrand / maximieren |
| Win + Umschalt + ← / → | Windows | Fenster auf den nächsten Monitor |

## 10. Tipps für Fernseher

- Am Fernseher den **PC-/Spielemodus** aktivieren (kein Overscan, geringe Latenz) – sonst fehlen Ränder.
- Auf dem PC die **native Auflösung** (z. B. 3840 × 2160) einstellen, **bevor** du das Layout zeichnest.
- Bewährte Aufteilungen für 4K:
  - 2 × 1920 × 2160 (zwei hohe Hälften),
  - 2560 × 2160 + 2 × 1280 × 1080 („groß + 2 klein“),
  - 4 × 1920 × 1080 (2 × 2 – vier Full-HD-Monitore).
- Für scharfe Schrift die Skalierung pro virtuellem Monitor in den Windows-Anzeigeeinstellungen anpassen.

## 11. Fehlerbehebung

| Problem | Lösung |
|---|---|
| Statusleiste: „Dienst nicht erreichbar“ | `services.msc` › ScreenSplitter starten, sonst Setup erneut ausführen |
| „Treiber nicht gefunden“ | Setup erneut ausführen; Geräte-Manager › Grafikkarten prüfen |
| Bildschirm nach Übernehmen schwarz | 15 s warten oder Strg+Alt+Umschalt+F12; Log prüfen (unten) |
| `sstool status`: „Rendering: software“ | GPU-Treiber verweigert das Grafikgerät im Treiberprozess; ScreenSplitter nutzt automatisch den Software-Renderer. Funktioniert, kostet etwas CPU. GPU-Treiber aktualisieren hilft ggf. |
| Geschützte Videos schwarz | DRM-Inhalte lassen sich nicht übertragen (Windows-Einschränkung) |
| Mauszeiger springt | der Zeiger wird aus dem verdeckten physischen Bereich ferngehalten – Monitore so anordnen, dass sie sich berühren |
| Mauszeiger verlässt ein Spiel | im Log `C:\ProgramData\ScreenSplitter\Logs\Compositor.log` nach „Pointer stays in“ suchen; fehlt das Spiel dort, bitte mit Namen melden |
| Firefox zeigt im Vollbild wieder „… ist jetzt im Vollbildmodus“, wenn du anderswo ein Fenster minimierst | ab 1.3.0 verschiebt ScreenSplitter Firefox nicht mehr unnötig. Kommt der Hinweis trotzdem, zeigt Firefox ihn selbst, weil Windows nach dem Minimieren das nächste Fenster aktiviert. Abschalten: `about:config` → `full-screen-api.warning.timeout` → `0` |
| Layout nach Neustart nicht aktiv | „Mit Windows starten“ prüfen und Layout einmal übernehmen **und bestätigen** |

**Logs:** `C:\ProgramData\ScreenSplitter\Logs\` – `Service.log`, `Compositor.log`, `App.log`.
**Treiberstatus:** Eingabeaufforderung im Programmordner:

```bat
"C:\Program Files\ScreenSplitter\sstool.exe" status
```

## 12. Für Administratoren

Setup-Parameter (Inno Setup):

| Parameter | Bedeutung |
|---|---|
| `/VERYSILENT /SUPPRESSMSGBOXES /NORESTART` | unbeaufsichtigte Installation |
| `/TASKS="autostart"` bzw. `/TASKS=""` | Autostart ein / aus |
| `/NOCERT` | Treiberzertifikat **nicht** importieren (z. B. wenn es per Gruppenrichtlinie verteilt wird) |
| `/DIR="D:\Programme\ScreenSplitter"` | anderes Installationsverzeichnis |
| `/LOG="C:\temp\setup.log"` | Installationsprotokoll |

Das Setup importiert das Zertifikat nur in die Speicher, in denen es noch fehlt.

Dateien und Ordner:

| Pfad | Inhalt |
|---|---|
| `C:\Program Files\ScreenSplitter\` | Programm, Dienst, Compositor, `sstool.exe`, Treiberpaket, Skripte |
| `C:\ProgramData\ScreenSplitter\settings.json` | Einstellungen (Autostart, letztes Layout) |
| `C:\ProgramData\ScreenSplitter\Layouts\` | gespeicherte Layouts (für Benutzer beschreibbar) |
| `C:\ProgramData\ScreenSplitter\active-layout.json` | zuletzt bestätigtes Layout (für den Autostart) |
| `C:\ProgramData\ScreenSplitter\display-snapshot.bin` | gesicherte Original-Anzeigekonfiguration |
| `C:\ProgramData\ScreenSplitter\Logs\` | Protokolle |

Dienst: Name `ScreenSplitter`, Konto LocalSystem, Starttyp automatisch, Neustart bei Fehlern.
