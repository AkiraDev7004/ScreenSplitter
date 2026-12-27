<p align="center">
  <img src="src/ScreenSplitter.App/Assets/ScreenSplitter.png" width="96" alt="ScreenSplitter logo" />
</p>

<h1 align="center">ScreenSplitter</h1>

<p align="center">
  <b>Ein physischer Bildschirm – mehrere echte Windows-Monitore.</b><br/>
  <i>One physical screen – several real Windows monitors.</i>
</p>

<p align="center">
  <a href="#deutsch">Deutsch</a> ·
  <a href="#english">English</a> ·
  <a href="docs/USAGE.md">Bedienungsanleitung</a> ·
  <a href="CHANGELOG.md">Changelog</a> ·
  <a href="LICENSE">MIT License</a>
</p>

<p align="center">
  <img alt="Version" src="https://img.shields.io/badge/version-1.4.0-blue" />
  <img alt="Platform" src="https://img.shields.io/badge/platform-Windows%20%7C%20macOS%20(experimental)%20%7C%20Linux%20X11%20(partial)-0078D6" />
  <img alt="License" src="https://img.shields.io/badge/license-MIT-green" />
</p>

<p align="center">
  <img src="docs/screenshots/editor.png" width="860" alt="ScreenSplitter Layout-Editor" />
</p>

---

<a id="deutsch"></a>

## 🇩🇪 Deutsch

### Was ist ScreenSplitter?

Du hast einen großen Bildschirm – etwa einen **4K-Fernseher** – und möchtest ihn wie **mehrere Monitore**
nutzen? ScreenSplitter teilt ihn in frei gezeichnete Bereiche auf, die Windows als **echte Monitore** erkennt:

- sichtbar in **Einstellungen › System › Anzeige** (Anordnung, Hauptbildschirm, Skalierung pro Monitor)
- **maximierte Fenster** füllen nur ihren Bereich, Fenster rasten an den Bereichsgrenzen ein
- **Win + Pfeiltasten**, Taskleiste und Vollbild-Apps verhalten sich wie bei mehreren Monitoren
- funktioniert schon auf dem **Anmelde- und Sperrbildschirm** und bei **UAC-Abfragen**

Kostenlos, Open Source, ohne Konto, ohne Cloud. Die einzige Verbindung ins Internet ist die abschaltbare Update-Suche
bei GitHub.

### Welche Systeme?

| System | Stand | Anleitung |
|---|---|---|
| **Windows 10 / 11** (64 Bit) | ✅ vollständig, im Alltag erprobt | hier und in der [Bedienungsanleitung](docs/USAGE.md) |
| **macOS** (empfohlen ab 15) | 🧪 läuft auf GitHubs Macs (Apple-Chip und Intel) durch alle automatischen Tests, **aber noch ohne echten Bildschirm und Alltag** | [docs/MACOS.md](docs/MACOS.md) |
| **Linux mit X11** und Openbox, i3 oder Metacity | ✅ auf virtuellen Bildschirmen getestet | [docs/LINUX.md](docs/LINUX.md) |
| Linux mit GNOME, KDE, XFCE, Cinnamon oder Wayland | ❌ geht noch nicht, das Programm sagt es dir | [warum?](docs/LINUX.md) |

Der Rest dieser Seite beschreibt die Windows-Version. Unter macOS und Linux sieht der Editor so aus:

<p align="center"><img src="docs/screenshots/editor-mac-linux.png" width="700" alt="Editor unter macOS und Linux" /></p>

### Features

| | |
|---|---|
| 🖥️ **Echte Monitore** | eigener Indirect-Display-Treiber (IddCx) – bis zu 16 Monitore mit frei wählbarer Auflösung |
| ✏️ **Grafischer Editor** | Rechtecke auf der Vorschau zeichnen, verschieben, skalieren – Raster, magnetische Kanten, Vorlagen |
| 🎯 **Pixelgenau** | jeder Monitor hat exakt die Pixelgröße seines Rechtecks → keine Skalierung, keine Unschärfe |
| ⚡ **Schnell** | Compositor mit DXGI Desktop Duplication + Direct3D 11, Ausgabe mit VSync (60 fps) |
| ★ **Hauptbildschirm** | per Doppelklick; die Anordnung wird über `SetDisplayConfig` exakt so übernommen wie gezeichnet |
| 💾 **Layouts** | speichern/laden als JSON, Wechsel per Tray-Menü |
| 🔁 **Autostart** | der Dienst aktiviert das letzte Layout beim PC-Start – vor der Anmeldung |
| 🛟 **Sicherheitsnetze** | 15-s-Bestätigung mit Auto-Zurücksetzen, Notfall-Hotkey **Strg+Alt+Umschalt+F12**, Treiber-Watchdog, Absturzüberwachung |
| 🧭 **Tray-Icon** | Layout an/aus, Layout wechseln, Editor öffnen |
| 🎮 **Spiele** | Der Mauszeiger bleibt in Spielen, die ihn selbst greifen – abschaltbar |
| 🔄 **Updates** | Hinweis mit Knopf, wenn es eine neue Version gibt; geladen wird erst nach dem Klick, signiert, abschaltbar |

### So funktioniert's

```mermaid
flowchart LR
    GUI["Editor + Tray<br/>(WPF)"] -- "Named Pipe" --> SVC["Windows-Dienst<br/>(SYSTEM)"]
    SVC -- "IOCTL" --> DRV["IddCx-Treiber<br/>virtuelle Monitore"]
    SVC -- "startet in der Konsolensitzung" --> CMP["Compositor<br/>(D3D11)"]
    DRV -- "Windows rendert den Desktop<br/>auf die virtuellen Monitore" --> DWM["Windows / DWM"]
    CMP -- "DXGI Desktop Duplication" --> DWM
    CMP -- "randloses Vollbild, 1:1-Kopie" --> TV["Physischer Bildschirm<br/>z. B. 4K-TV"]
```

1. Der **Treiber** meldet Windows so viele Monitore, wie du gezeichnet hast – jeder exakt so groß wie sein Rechteck.
2. Der **Dienst** ordnet sie per `SetDisplayConfig` genau wie im Editor an und rückt den echten Bildschirm beiseite.
3. Der **Compositor** liest die Bilder der virtuellen Monitore und zeichnet sie pixelgenau an ihre Position auf
   dem echten Bildschirm – inklusive Mauszeiger. Die Maus wird aus dem verdeckten Bereich ferngehalten.

### Systemanforderungen

- Windows 11 oder Windows 10 ab Version 1903, **64 Bit**
- DirectX-11-Grafikkarte (WDDM 2.x)
- Administratorrechte für die Installation
- empfohlen: großer Bildschirm ab 1440p, ideal ein 4K-TV/-Monitor

### Installation

1. **[Neueste Version herunterladen](../../releases/latest)** → `ScreenSplitter-Setup-1.4.0.exe`
2. Setup ausführen, UAC bestätigen, Option **„Mit Windows starten“** nach Wunsch.
3. Fertig – ScreenSplitter startet im Infobereich der Taskleiste.

Alternativ gibt es ein **portables ZIP** (Treiber und Dienst müssen dann mit den Skripten in `scripts\`
eingerichtet werden).

#### Treibersignatur und Anti-Cheat

ScreenSplitter ist ein freies Projekt ohne kostenpflichtiges Microsoft-Signaturzertifikat. Der Treiber ist mit einem
**selbst erstellten Zertifikat** signiert, das das Setup in die Zertifikatspeicher *Vertrauenswürdige
Stammzertifizierungsstellen* und *Vertrauenswürdige Herausgeber* des Computers importiert (nur wenn es dort noch
fehlt). Da es ein **User-Mode-Treiber (UMDF)** ist, genügt das: Secure Boot
bleibt an, und der **Testmodus von Windows wird nicht gebraucht**.

**Spiele mit Anti-Cheat (Easy Anti-Cheat, BattlEye, Vanguard …):** ScreenSplitter lädt **keine Datei in den Windows-Kernel**
und greift nicht in andere Programme ein. Der Treiber läuft als normaler Prozess (`WUDFHost.exe`). Es nimmt aber den
Bildschirm auf und legt ein Fenster darüber. Mit Anti-Cheat-Spielen **wurde es noch nicht getestet**, und kein
Anti-Cheat-Hersteller hat es freigegeben. Im Zweifel das Layout vor dem Spielen ausschalten.

Den **Testmodus nicht einschalten**: Rust und andere Spiele mit Easy Anti-Cheat starten dann nicht. Die Skripte dafür sind
nur für die Entwicklung am Treiber gedacht.

| Skript (`scripts\`) | Zweck |
|---|---|
| `Install-Driver.ps1` / `Uninstall-Driver.ps1` | Treiber manuell installieren / entfernen |
| `Enable-TestSigning.ps1` / `Disable-TestSigning.ps1` | Testsignatur-Modus an / aus |
| `Test-Driver.ps1` | Treibertest mit 3 festen Monitoren |

### Bedienung in 60 Sekunden

1. ScreenSplitter öffnen (Startmenü oder Tray-Icon).
2. Links den **Bildschirm wählen**, der geteilt werden soll.
3. Auf der Vorschau **Rechtecke aufziehen** – oder oben eine **Vorlage** wählen.
   Ziehen = verschieben, Griffe = Größe, **Doppelklick** = Hauptbildschirm, **Entf** = löschen.
4. **✓ Übernehmen** → im Dialog **„Änderungen behalten“** klicken (sonst nach 15 s automatisches Zurücksetzen).
5. **Deaktivieren** oder **Strg+Alt+Umschalt+F12** stellt den Originalzustand wieder her.

📖 Ausführlich: **[Bedienungsanleitung](docs/USAGE.md)** – Tastenkürzel, Tray-Menü, Autostart, Tipps für Fernseher,
Fehlerbehebung, Setup-Parameter für Administratoren.

### FAQ

<details>
<summary><b>Warum sind Bereiche schwarz?</b></summary>
Flächen, die keinem Rechteck zugeordnet sind, gehören zu keinem Monitor und bleiben schwarz.
</details>

<details>
<summary><b>Kann ich die Auflösung in den Windows-Einstellungen ändern?</b></summary>
Nein – jeder virtuelle Monitor hat genau eine Auflösung (sein Rechteck); ändere sie im Editor.
Die <b>Skalierung</b> (z. B. 150 %) lässt sich in Windows pro Monitor einstellen und bleibt erhalten.
</details>

<details>
<summary><b>Ich habe mehrere physische Monitore – geht das?</b></summary>
Ja. Nur der gewählte Bildschirm wird geteilt, die anderen bleiben unverändert nutzbar.
</details>

<details>
<summary><b>Geschützte Videos (Netflix, DRM) sind schwarz.</b></summary>
Kopiergeschützte Inhalte (HDCP/PlayReady) dürfen nicht übertragen werden – eine Windows-Einschränkung.
</details>

<details>
<summary><b>Die Farbregler der NVIDIA-Systemsteuerung ändern nichts. Wie stelle ich Gamma ein?</b></summary>
Links im Editor unter <b>Bild</b>: Gamma, Helligkeit, Kontrast und Farbe wirken sofort auf alle Monitore.
</details>

<details>
<summary><b>HDR, Bildwiederholrate, Touch?</b></summary>
Virtuelle Monitore übernehmen die Bildwiederholrate des Bildschirms. HDR (SDR 8 Bit in 1.0) und
Touch-Eingaben werden in Version 1.0 nicht unterstützt; Maus und Tastatur funktionieren normal.
</details>

<details>
<summary><b><code>sstool status</code> zeigt „Rendering: software“?</b></summary>
Manche Grafiktreiber (beobachtet: NVIDIA auf einer Windows-Insider-Version) verweigern das Grafikgerät im
Treiberprozess. ScreenSplitter erkennt das und lässt die virtuellen Monitore dann automatisch vom
Microsoft-Softwarerenderer (WARP) zeichnen. Alles funktioniert, kostet aber etwas CPU-Leistung.
Die Ausgabe auf den Bildschirm läuft weiter über die GPU.
</details>

<details>
<summary><b>Wo sind die Logs?</b></summary>
<code>C:\ProgramData\ScreenSplitter\Logs\</code> (<code>Service.log</code>, <code>Compositor.log</code>, <code>App.log</code>).
Treiberstatus: <code>"C:\Program Files\ScreenSplitter\sstool.exe" status</code>.
</details>

### Deinstallation

*Einstellungen › Apps › ScreenSplitter › Deinstallieren*. Dienst, Treiber, Zertifikat und Autostart werden entfernt,
auf Wunsch auch alle Layouts.

### Selbst bauen

Voraussetzungen:

- Visual Studio 2022 oder Build Tools 2022 mit **C++-Desktopentwicklung** (Toolset v143) und Windows SDK 10.0.26100
- .NET SDK 10 (für die Tests zusätzlich die .NET-8-Laufzeit)
- Inno Setup 6 – `winget install JRSoftware.InnoSetup`
- Das **WDK muss nicht installiert sein**: es wird automatisch als NuGet-Paket geladen.

```powershell
git clone https://github.com/AkiraDev7004/ScreenSplitter.git
cd ScreenSplitter
powershell -ExecutionPolicy Bypass -File build\Build-All.ps1 -OutputDir .\artifacts\release
```

Ergebnis: `ScreenSplitter-Setup-1.4.0.exe`, `ScreenSplitter-1.4.0-portable-x64.zip`, `SHA256SUMS.txt`.
macOS: `bash macos/build.sh` (auf einem Mac), Linux: `sh linux/build.sh`.
Beim ersten Build wird ein selbstsigniertes Code-Signing-Zertifikat im Benutzerspeicher angelegt; für eigene Releases
eigenes Zertifikat verwenden. GitHub Actions baut bei jedem Push automatisch (`.github/workflows/build.yml`).

```
src/Driver/ScreenSplitterIdd   IddCx-Treiber (C++, UMDF 2)
src/DriverTool                 sstool.exe – Treiberinstallation/-diagnose (C++)
src/Compositor                 ScreenSplitterCompositor.exe (C++, D3D11, DXGI Desktop Duplication)
src/ScreenSplitter.Core        gemeinsame Bibliothek (Layouts, IPC, Treiber-Client)
src/ScreenSplitter.Service     Windows-Dienst (C#)
src/ScreenSplitter.App         Editor + Tray für Windows (C#, WPF)
src/ScreenSplitter.Desktop     Editor + Tray für macOS und Linux (C#, Avalonia)
macos/                         macOS-Komponente (Swift) und App-Paket
linux/                         Linux-Pakete, Installation, Test mit virtuellem Bildschirm
tests/                         Unit-Tests
installer/                     Inno-Setup-Skript
scripts/                       Treiber-, Testsigning- und Entwickler-Testskripte
build/                         Build-, Signatur- und Paketierungsskripte
docs/                          Bedienungsanleitung, Testablauf, Veröffentlichen, Screenshots
```

### Mitmachen

Fehler und Ideen bitte als [Issue](../../issues) melden – mit Windows-Version, Grafikkarte, Treiberversion und
den Logs aus `C:\ProgramData\ScreenSplitter\Logs\`. Pull Requests sind willkommen; bitte vorher
`build\Build-All.ps1` laufen lassen (Build + Tests).

---

<a id="english"></a>

## 🇬🇧 English

### What is ScreenSplitter?

ScreenSplitter splits one large display – e.g. a **4K TV** – into freely drawn areas that Windows treats as
**real monitors**: listed in *Settings › System › Display* (arrangement, main display, per-monitor scaling),
maximized windows only fill their area, *Win + arrow keys*, taskbar and full-screen apps behave like with
multiple monitors – even on the login and lock screen and for UAC prompts. Free and open source.

### Platforms

| Platform | State | Guide |
|---|---|---|
| **Windows 10 / 11** (64-bit) | ✅ complete, in daily use | below |
| **macOS** (15+ recommended) | 🧪 passes all automatic tests on GitHub's Macs (Apple chip and Intel), **but not yet used with a real monitor** | [docs/MACOS.md](docs/MACOS.md#english-summary) |
| **Linux on X11** with Openbox, i3 or Metacity | ✅ tested on virtual screens | [docs/LINUX.md](docs/LINUX.md#english-summary) |
| Linux with GNOME, KDE, XFCE, Cinnamon or Wayland | ❌ not supported yet, the program tells you | [docs/LINUX.md](docs/LINUX.md#english-summary) |

The rest of this page describes the Windows version.

### Features

- Own **Indirect Display Driver (IddCx)** – up to 16 monitors, any resolution
- **Graphical editor** – draw, move and resize on a live preview, grid & edge snapping, presets
- **Pixel exact** – each virtual monitor has exactly the size of its rectangle (no scaling)
- **Fast** compositor (DXGI Desktop Duplication + Direct3D 11, vsync)
- **Main display** by double click; arrangement applied exactly via `SetDisplayConfig`
- **Layouts** as JSON, switch from the tray menu
- **Autostart** – the service restores the last layout at boot, before logon
- **Updates** – a message with a button when there is a new version, downloaded only after the click, signed, can be switched off
- **Colours** – gamma, brightness, contrast and vibrance for the whole screen (Windows)
- **Games** – the mouse pointer stays in the game that has the focus
- **Safety net** – 15 s confirmation with automatic revert, emergency hotkey **Ctrl+Alt+Shift+F12**,
  driver watchdog, crash supervision

### Requirements

Windows 11 or Windows 10 1903+ (64-bit), DirectX 11 GPU, administrator rights for installation.

### Installation

Download `ScreenSplitter-Setup-1.4.0.exe` from the [latest release](../../releases/latest) and run it.
The driver is signed with a **self-signed certificate** which the setup imports into the machine's
*Trusted Root* and *Trusted Publishers* stores (only where missing). For this user-mode driver that is normally
enough – **test signing is usually not required**. If Windows still rejects the driver, the setup offers to enable
test signing (Secure Boot must be off; keep your BitLocker recovery key at hand; reboot required).
Unattended: `/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /TASKS="autostart"`, `/NOCERT` skips the certificate import.

### Usage

1. Open ScreenSplitter, pick the display to split.
2. Drag rectangles on the preview (or choose a preset). Drag = move, handles = resize, double-click = main display,
   *Del* = delete, arrow keys = nudge, *Alt* = no snapping.
3. **Apply** and confirm **"Keep changes"** within 15 seconds.
4. **Disable** or **Ctrl+Alt+Shift+F12** restores the original configuration.

Details (German): [docs/USAGE.md](docs/USAGE.md).

### FAQ

- **Black areas** – unassigned areas belong to no monitor.
- **Resolution in Windows settings** – fixed per monitor (its rectangle); scaling (DPI) is adjustable and remembered.
- **Multiple physical displays** – supported; only the selected one is split.
- **DRM video is black** – protected content cannot be captured (Windows restriction).
- **HDR / touch** – not supported.
- **"Rendering: software"** – the GPU driver refused a device inside the driver host; ScreenSplitter falls back to
  WARP automatically (works, costs some CPU).
- **Logs** – `C:\ProgramData\ScreenSplitter\Logs\`; driver status: `sstool status`.

### Uninstall

*Settings › Apps › ScreenSplitter › Uninstall* removes service, driver, certificate and autostart (optionally layouts).

### Build from source

Visual Studio 2022 / Build Tools 2022 with C++ (v143) and Windows SDK 10.0.26100, .NET SDK 10 (plus the .NET 8 runtime for the tests), Inno Setup 6.
The WDK is restored automatically from NuGet.

```powershell
powershell -ExecutionPolicy Bypass -File build\Build-All.ps1 -OutputDir .\artifacts\release
```

### License

[MIT](LICENSE) · Third-party notices: [NOTICE.md](NOTICE.md)
