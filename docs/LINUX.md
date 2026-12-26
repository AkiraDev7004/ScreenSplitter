# ScreenSplitter unter Linux

*English summary at the end.*

## Funktioniert es bei mir?

Es kommt nicht auf die Distribution an, sondern auf die **grafische Oberfläche**. ScreenSplitter lässt den
X-Server den Bildschirm selbst aufteilen (RandR-Monitore). Dabei wird nichts kopiert oder umgerechnet, ein
geteilter Bildschirm ist also genauso schnell wie ein ungeteilter. Die Oberfläche muss die Aufteilung aber beachten.

| Oberfläche | Ergebnis | Geprüft mit |
|---|---|---|
| **Openbox** | ✅ funktioniert | Ubuntu 24.04, Alpine 3.25 |
| **i3** | ✅ funktioniert | Ubuntu 24.04, Alpine 3.25 |
| **Metacity** (GNOME Flashback) | ✅ funktioniert | Ubuntu 24.04 |
| KDE Plasma (KWin, X11) | ❌ ignoriert die Aufteilung ([von KDE so gewollt](https://bugs.kde.org/show_bug.cgi?id=477732)) | Ubuntu 24.04 |
| XFCE (Xfwm4) | ❌ ignoriert die Aufteilung | Ubuntu 24.04 |
| Cinnamon (Muffin) | ❌ ignoriert die Aufteilung | Ubuntu 24.04 |
| GNOME Shell | ❌ nicht unterstützt | – |
| **Wayland** (Standard bei GNOME und KDE) | ❌ noch nicht unterstützt | – |
| Andere X11-Fenstermanager | ⚠️ ungetestet, ausprobieren schadet nicht | – |

Getestet wurde mit einem unsichtbaren 3840×2160-Bildschirm: aufteilen, ein Fenster maximieren, Größe messen.
Mit echter Grafikkarte und echtem Fernseher wurde unter Linux noch nicht getestet.

ScreenSplitter erkennt die Oberfläche und sagt dir, ob es geht:

```sh
./app/ScreenSplitter --check
```

## Installieren

Das Paket passend zu deinem System aus dem [neuesten Release](https://github.com/AkiraDev7004/ScreenSplitter/releases/latest) laden, entpacken und installieren. Root-Rechte sind nicht nötig.

| Paket | Für |
|---|---|
| `linux-x64` | normale PCs: Debian, Ubuntu, Mint, Fedora, Arch, openSUSE … |
| `linux-arm64` | ARM-Geräte, z. B. Raspberry Pi mit 64-Bit-System (gebaut, nicht getestet) |
| `linux-musl-x64` | Alpine und andere Distributionen mit musl |

```sh
tar xzf ScreenSplitter-1.3.2-linux-x64.tar.gz
cd ScreenSplitter-1.3.2-linux-x64
./install.sh
```

.NET muss nicht installiert sein. Gebraucht werden nur Pakete, die auf fast jedem Desktop schon da sind:

| | |
|---|---|
| Debian, Ubuntu, Mint | `sudo apt install x11-xserver-utils x11-utils libice6 libsm6 fontconfig` |
| Fedora | `sudo dnf install xrandr xprop libICE libSM fontconfig` |
| Arch | `sudo pacman -S xorg-xrandr xorg-xprop libice libsm fontconfig` |
| Alpine | `sudo apk add xrandr xprop libice libsm fontconfig ttf-dejavu libstdc++` |

Entfernen: `./install.sh --uninstall`

## Benutzen

Editor öffnen, Rechtecke ziehen, **Übernehmen**. Die Aufteilung bleibt bis zum Abmelden bestehen, das Programm
muss nicht weiterlaufen. Mit „Beim Anmelden automatisch aktivieren“ kommt sie beim nächsten Mal von selbst wieder.

```sh
screensplitter            # Editor
screensplitter --off      # Aufteilung sofort entfernen
screensplitter --restore  # letztes Layout wieder aktivieren
```

**Updates:** Solange der Editor offen ist, sucht ScreenSplitter beim Start und alle 30 Minuten nach einer neuen Version.
Mit `./install.sh` installierte Programme aktualisieren sich auf Klick selbst, die Aufteilung bleibt dabei bestehen.

Ganz ohne ScreenSplitter lässt sich die Aufteilung mit `xrandr --listmonitors` ansehen und mit
`xrandr --delmonitor ScreenSplit-1` (`-2`, `-3` …) entfernen.

## English summary

ScreenSplitter uses RandR 1.5 monitors on X11: the X server splits the output itself, without any capture or copy.
What matters is the window manager, not the distribution. Verified: Openbox, i3, Metacity. KWin, Xfwm4 and Muffin
ignore such monitors; GNOME Shell and all Wayland sessions are not supported yet. Run `ScreenSplitter --check` to see
whether your system works. Tested on virtual X servers on Ubuntu 24.04 and Alpine 3.25, not yet on real hardware.
Unpack the archive and run `./install.sh` (no root needed).
