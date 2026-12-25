# ScreenSplitter – Testablauf (erste Installation)

Dieser Ablauf prüft zuerst die **Sicherheitsnetze**, dann die Funktion.
Alle Befehle in einer **Administrator-PowerShell** ausführen.

## 0. Voraussetzung: Treiber liefert Bilder

Nach einem frischen Neustart:

```powershell
powershell -ExecutionPolicy Bypass -File D:\Windowarrangement\Src\scripts\Test-Driver.ps1
```

Zweites Fenster, nach ca. 10 Sekunden:

```powershell
D:\Windowarrangement\Src\bin\x64\Release\sstool.exe status
```

Erwartet: bei allen Monitoren `swapchain=active`, `hr=0x00000000`, kleine `assigns`-Zahl.
Steht dort `hr=0x8007000E`, bitte die Ausgabe melden – dann ist der Compositor noch blind.

Diagnose (optional): Rendern auf der Basic Render GPU erzwingen, dann erneut `status`:

```powershell
sstool.exe renderadapter 0000BD78
```

## 1. Installation

`D:\Windowarrangement\Build\ScreenSplitter-Setup-1.3.1.exe` ausführen.
Danach prüfen, dass der Dienstpfad korrekt in Anführungszeichen steht:

```powershell
sc.exe qc ScreenSplitter
```

## 2. Sicherheitsnetze (zuerst auf einem NICHT-Hauptmonitor testen!)

Für alle Tests im Editor einen **Nebenmonitor** (nicht DISPLAY1) wählen, z. B. Vorlage „2 nebeneinander“, **Übernehmen**.

| # | Aktion | Erwartet |
|---|---|---|
| 2.1 | Bestätigungsdialog **nicht** bestätigen, 15 s warten | Originalanordnung kommt zurück |
| 2.2 | Übernehmen + bestätigen, dann **Deaktivieren** | Originalanordnung kommt zurück |
| 2.3 | Übernehmen + bestätigen, dann **Strg+Alt+Umschalt+F12** | Originalanordnung kommt zurück |
| 2.4 | Übernehmen + bestätigen, dann `taskkill /F /IM ScreenSplitter.Service.exe` | virtuelle Monitore verschwinden nach ≈ 6 s |

## 3. Funktion

- Einstellungen › System › Anzeige: Anordnung + Hauptbildschirm wie gezeichnet?
- Fenster maximieren: füllt nur seinen Bereich?
- Maus zwischen den Bereichen bewegen: bleibt sie aus der verdeckten physischen Fläche heraus?
- **Doppelter Mauszeiger?** (OS-Zeiger im Bild + gezeichneter Zeiger) – bitte melden.
- UAC-Abfrage auslösen (z. B. `regedit` starten): sichtbar?

## 4. Autostart

PC neu starten: Layout muss bereits auf dem Anmeldebildschirm aktiv sein.

## Logs

`%ProgramData%\ScreenSplitter\Logs\` – `Service.log`, `Compositor.log`, `App.log`
