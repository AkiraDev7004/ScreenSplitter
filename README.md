<p align="center">
  <img src="src/ScreenSplitter.App/Assets/ScreenSplitter.png" width="96" alt="ScreenSplitter logo" />
</p>

<h1 align="center">ScreenSplitter</h1>

<p align="center">
  Split one physical screen (e.g. a 4K TV) into several <b>real</b> Windows monitors.<br/>
  Ein physischer Bildschirm – mehrere <b>echte</b> Windows-Monitore.
</p>

<p align="center">
  <a href="#deutsch">Deutsch</a> · <a href="#english">English</a> · MIT License · Version 1.0.0
</p>

---

<a id="deutsch"></a>

## 🇩🇪 Deutsch

### Was ist ScreenSplitter?

ScreenSplitter teilt einen großen physischen Bildschirm – zum Beispiel einen 4K-Fernseher –
in mehrere **virtuelle Monitore** auf, die Windows wie echte Monitore behandelt:

- sichtbar in **Einstellungen › System › Anzeige** (inkl. Anordnung und Hauptbildschirm)
- **maximierte Fenster** füllen nur ihren Bereich
- Fenster lassen sich mit **Win + Pfeiltasten** und per Maus zwischen den Bereichen verschieben
- die **Taskleiste** verhält sich wie bei mehreren Monitoren
- Spiele/Apps im Vollbild nutzen nur ihren Bereich

### Features

| | |
|---|---|
| 🖥️ Echte Monitore | Eigener Indirect Display Driver (IddCx) erzeugt bis zu 16 Monitore mit frei wählbarer Auflösung |
| ✏️ Grafischer Editor | Rechtecke auf der Vorschau des Bildschirms zeichnen, verschieben, skalieren – mit Raster und magnetischen Kanten |
| 🎯 Pixelgenau | Jeder virtuelle Monitor hat exakt die Pixelgröße seines Rechtecks → keine Skalierung, kein Verwischen |
| ⚡ GPU-beschleunigt | Compositor mit DXGI Desktop Duplication und Direct3D 11, Darstellung mit Vsync |
| ★ Hauptbildschirm | per Doppelklick festlegen; Anordnung wird über `SetDisplayConfig` exakt übernommen |
| 💾 Layouts | speichern/laden als JSON, Vorlagen (2/3 Spalten, 2×2, groß + 2 klein …) |
| 🔁 Autostart | Dienst aktiviert das letzte Layout beim PC-Start – schon auf dem Anmeldebildschirm |
| 🛟 Sicherheitsnetz | Bestätigungsdialog mit automatischem Zurücksetzen, Notfall-Hotkey **Strg+Alt+Umschalt+F12**, Treiber-Watchdog |
| 🧭 Tray-Icon | Layout an/aus, Layout wechseln, Editor öffnen, Beenden |

### Screenshots

> _Platzhalter – Screenshots folgen._
>
> `docs/screenshots/editor.png` – Layout-Editor
> `docs/screenshots/settings.png` – Windows-Anzeigeeinstellungen mit virtuellen Monitoren
> `docs/screenshots/tv.png` – geteilter 4K-Fernseher

### Systemanforderungen

- Windows 11 oder Windows 10 Version 1903 (oder neuer), 64 Bit
- Grafikkarte mit DirectX 11 (WDDM 2.x Treiber)
- Administratorrechte für die Installation
- Empfohlen: großer Bildschirm (≥ 1440p), z. B. 4K-TV

### Installation

1. `ScreenSplitter-Setup-1.0.0.exe` aus den [Releases](../../releases) herunterladen und ausführen.
2. Das Setup installiert Programm, Windows-Dienst und virtuellen Anzeigetreiber.
3. Option **„Mit Windows starten“** (standardmäßig an): das zuletzt verwendete Layout wird beim
   PC-Start automatisch aktiviert.

#### Hinweis zur Treibersignatur / Testsigning

ScreenSplitter ist ein freies Projekt ohne kostenpflichtiges Microsoft-Signaturzertifikat.
Der Treiber ist mit einem **selbst erstellten Zertifikat** signiert, das das Setup in die
Zertifikatspeicher *Vertrauenswürdige Stammzertifizierungsstellen* und *Vertrauenswürdige
Herausgeber* des Computers importiert. Da es ein User-Mode-Treiber (UMDF) ist, reicht das
auf den meisten Systemen aus – **Testsigning ist normalerweise nicht nötig**.

Falls Windows den Treiber trotzdem ablehnt, bietet das Setup an, den **Testsignatur-Modus**
zu aktivieren (`bcdedit /set testsigning on`). Dafür gilt:

- **Secure Boot** muss im UEFI/BIOS deaktiviert sein.
- Ist **BitLocker/Geräteverschlüsselung** aktiv, kann das Ändern von Secure Boot eine
  Wiederherstellungsabfrage auslösen – Wiederherstellungsschlüssel bereithalten!
- Danach ist ein **Neustart** nötig; Windows zeigt unten rechts „Testmodus“.
- Rückgängig machen: `scripts\Disable-TestSigning.ps1`

Manuelle Skripte (alle im Programmordner unter `scripts\`):

| Skript | Zweck |
|---|---|
| `Install-Driver.ps1` | Zertifikat importieren + Treiber installieren |
| `Uninstall-Driver.ps1 [-RemoveCertificate]` | Treiber entfernen |
| `Enable-TestSigning.ps1` / `Disable-TestSigning.ps1` | Testsignatur-Modus an/aus |
| `Test-Driver.ps1` | Treibertest mit 3 festen Monitoren |

### Bedienung

1. **ScreenSplitter** starten (Startmenü oder Tray-Icon).
2. Links den **physischen Bildschirm** wählen, der geteilt werden soll. Rechts erscheint eine Vorschau.
3. Auf der Vorschau **Rechtecke aufziehen** – jedes Rechteck wird ein Monitor (1, 2, 3 …).
   - Ziehen im Rechteck: verschieben · Griffe: Größe ändern
   - **Doppelklick**: Hauptbildschirm · **Entf**: löschen
   - Pfeiltasten: 1 px verschieben, **Umschalt**: Rasterschritt, **Strg**: Größe ändern
   - **Alt** beim Ziehen: Raster ignorieren · Rechtsklick: „Freien Bereich ausfüllen“
   - Oder oben eine **Vorlage** wählen.
4. **Übernehmen** klicken. Die Monitore werden aktiviert; bestätige im Dialog innerhalb von
   15 Sekunden mit **„Änderungen behalten“** – sonst wird automatisch zurückgesetzt.
5. **Deaktivieren** (oder Tray-Menü) stellt den Originalzustand wieder her.

**Notfall:** `Strg + Alt + Umschalt + F12` deaktiviert das Layout sofort – auch wenn der
Editor nicht läuft. Stürzt der Dienst ab, entfernt der Treiber-Watchdog die virtuellen
Monitore nach wenigen Sekunden, und Windows kehrt zum normalen Bildschirm zurück.

### FAQ

**Warum ist der Bildschirmbereich schwarz, der keinem Rechteck zugeordnet ist?**
Nicht zugeordnete Flächen gehören zu keinem Monitor und bleiben schwarz.

**Kann ich die Auflösung eines virtuellen Monitors in den Windows-Einstellungen ändern?**
Nein – jeder virtuelle Monitor bietet genau eine Auflösung (die Größe seines Rechtecks).
Ändere die Größe im Editor. Die **Skalierung (DPI)** kann pro Monitor in den Windows-Einstellungen
angepasst werden und bleibt erhalten.

**Ich habe mehrere physische Monitore – funktionieren die weiter?**
Ja. Nur der gewählte Bildschirm wird geteilt; die Maus wird von seiner (verdeckten)
physischen Fläche ferngehalten.

**Geschützte Videos (Netflix, DRM) sind schwarz.**
Inhalte mit Kopierschutz (HDCP/PlayReady) dürfen nicht abgegriffen werden und erscheinen
auf virtuellen Monitoren schwarz. Das ist eine Windows-Einschränkung.

**HDR / hohe Bildwiederholraten?**
Virtuelle Monitore übernehmen die Bildwiederholrate des physischen Bildschirms. HDR wird in
Version 1.0 nicht unterstützt (SDR, 8 Bit).

**Funktioniert es auf dem Anmeldebildschirm und bei UAC-Abfragen?**
Ja. Der Dienst startet den Compositor als SYSTEM in der Konsolensitzung; er folgt dem
Wechsel zwischen Anmelde-, Sperr- und UAC-Desktop.

**`sstool status` zeigt „Rendering: software“ – was bedeutet das?**
Manche Grafiktreiber (beobachtet: NVIDIA unter einer Windows-Insider-Version) verweigern das
Anlegen eines Grafikgeräts im Treiberprozess. ScreenSplitter erkennt das und lässt Windows die
virtuellen Monitore dann automatisch mit dem Microsoft-Softwarerenderer (WARP) zeichnen. Alles
funktioniert weiter; nur die Desktop-Komposition der virtuellen Monitore kostet etwas CPU-Leistung.
Die Ausgabe auf den physischen Bildschirm erfolgt weiterhin über die GPU.

**Wo finde ich Logs?**
`%ProgramData%\ScreenSplitter\Logs\` (`Service.log`, `Compositor.log`, `App.log`).
Treiberstatus: `sstool status` im Programmordner.

**Touchscreen-Eingaben?**
Version 1.0 bildet Maus und Tastatur ab; Touch-Eingaben auf dem physischen Bildschirm werden
nicht auf die virtuellen Monitore umgerechnet.

### Deinstallation

*Einstellungen › Apps › ScreenSplitter › Deinstallieren*. Dienst, Treiber, Zertifikat und
Autostart werden entfernt; auf Wunsch auch alle Layouts. Wurde Testsigning aktiviert, kann es
mit `bcdedit /set testsigning off` (oder `Disable-TestSigning.ps1`) wieder abgeschaltet werden.

### Selbst bauen

Voraussetzungen:
- Visual Studio 2022 oder Build Tools 2022 mit **Desktopentwicklung mit C++** (Toolset v143) und Windows SDK 10.0.26100
- .NET SDK 8 oder neuer
- Inno Setup 6 (`winget install JRSoftware.InnoSetup`)
- Das **WDK muss nicht installiert sein** – es wird automatisch als NuGet-Paket geladen.

```powershell
git clone https://github.com/<user>/ScreenSplitter.git
cd ScreenSplitter
powershell -ExecutionPolicy Bypass -File build\Build-All.ps1 -OutputDir .\artifacts\release
```

Ergebnis: `ScreenSplitter-Setup-1.0.0.exe`, portables ZIP und `SHA256SUMS.txt`.
Die Solution `ScreenSplitter.sln` lässt sich auch direkt in Visual Studio öffnen.

Projektstruktur:

```
src/Driver/ScreenSplitterIdd   IddCx-Treiber (C++, UMDF 2)
src/DriverTool                 sstool.exe – Treiberinstallation/-diagnose (C++)
src/Compositor                 ScreenSplitterCompositor.exe (C++, D3D11, DXGI DDA)
src/ScreenSplitter.Core        gemeinsame Bibliothek (Layouts, IPC, Treiber-Client)
src/ScreenSplitter.Service     Windows-Dienst (C#)
src/ScreenSplitter.App         Editor + Tray (C#, WPF)
installer/                     Inno-Setup-Skript
scripts/                       Treiber-/Testsigning-Skripte
build/                         Build-, Signatur- und Paketierungsskripte
```

---

<a id="english"></a>

## 🇬🇧 English

### What is ScreenSplitter?

ScreenSplitter splits one large physical display – for example a 4K TV – into several
**virtual monitors** that Windows treats as real monitors:

- listed in **Settings › System › Display** (arrangement and main display included)
- **maximized windows** only fill their area
- move windows between areas with the mouse or **Win + arrow keys**
- the **taskbar** behaves exactly like with multiple monitors

### Features

- Own **Indirect Display Driver (IddCx)** – up to 16 monitors, any resolution
- **Graphical editor** – draw, move and resize rectangles on a live preview, grid & edge snapping
- **Pixel exact** – each virtual monitor has exactly the pixel size of its rectangle (no scaling)
- **GPU accelerated** compositor (DXGI Desktop Duplication + Direct3D 11, vsync)
- **Main display** by double click; arrangement applied exactly via `SetDisplayConfig`
- **Layouts** saved/loaded as JSON, presets
- **Autostart** – the service restores the last layout at boot, even on the login screen
- **Safety net** – confirmation dialog with automatic revert, emergency hotkey
  **Ctrl+Alt+Shift+F12**, driver watchdog
- **Tray icon** – toggle layout, switch layout, open editor, exit

### Screenshots

> _Placeholders – screenshots coming soon._

### System requirements

- Windows 11 or Windows 10 version 1903+, 64-bit
- DirectX 11 GPU (WDDM 2.x driver)
- Administrator rights for installation

### Installation

Run `ScreenSplitter-Setup-1.0.0.exe` from the [releases](../../releases). The setup installs the
application, the Windows service and the virtual display driver. **"Start with Windows"** (on by
default) re-activates the last layout automatically at boot.

#### Driver signing / test signing

The driver is signed with a **self-signed certificate** that the setup imports into the machine's
*Trusted Root Certification Authorities* and *Trusted Publishers* stores. As a user-mode (UMDF)
driver this is sufficient on most systems – **test signing is normally not required**.
If Windows still rejects the driver, the setup offers to enable **test signing mode**
(`bcdedit /set testsigning on`): Secure Boot must be disabled in the firmware, keep your BitLocker
recovery key at hand, and reboot afterwards. Undo with `scripts\Disable-TestSigning.ps1`.

### Usage

1. Start **ScreenSplitter**, pick the physical display on the left.
2. **Drag rectangles** on the preview – every rectangle becomes a monitor (1, 2, 3 …).
   Drag inside to move, use the handles to resize, double-click for the main display,
   *Del* to delete, arrow keys to nudge (*Shift* = grid step, *Ctrl* = resize), *Alt* = no snapping.
3. Click **Apply** and confirm with **"Keep changes"** within 15 seconds.
4. **Disable** (or the tray menu) restores the original configuration.

**Emergency:** `Ctrl + Alt + Shift + F12` disables the layout immediately.

### FAQ

- **Unassigned screen areas are black** – they belong to no monitor.
- **Resolution in Windows settings** – each virtual monitor offers exactly one mode (its rectangle);
  per-monitor **scaling (DPI)** can be changed in Windows and is remembered.
- **Multiple physical monitors** – supported; only the selected display is split.
- **DRM protected video is black** – protected content cannot be captured (Windows restriction).
- **HDR** – not supported in 1.0 (SDR, 8-bit). Refresh rate follows the physical display.
- **Logs** – `%ProgramData%\ScreenSplitter\Logs\`; driver status: `sstool status`.

### Uninstall

*Settings › Apps › ScreenSplitter › Uninstall* removes service, driver, certificate and autostart
(optionally all layouts).

### Building from source

Requirements: Visual Studio 2022 / Build Tools 2022 with C++ (v143) and Windows SDK 10.0.26100,
.NET SDK 8+, Inno Setup 6. The WDK is pulled automatically from NuGet.

```powershell
powershell -ExecutionPolicy Bypass -File build\Build-All.ps1 -OutputDir .\artifacts\release
```

### License

[MIT](LICENSE). Third-party notices: [NOTICE.md](NOTICE.md).
