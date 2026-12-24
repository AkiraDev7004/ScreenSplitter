# ScreenSplitter unter macOS

*English summary at the end.*

> **Stand:** Bei jeder Änderung läuft die macOS-Version auf zwei Macs von GitHub (macOS 26 mit Apple-Chip, macOS 15 mit
> Intel). Geprüft wird dort: Bildschirm in drei Monitore teilen, Hauptmonitor, Dock und Auflösung, Bilder aufnehmen, und dass
> nach dem Beenden und nach einem Absturz alles wieder wie vorher ist. **Noch nicht geprüft:** ein echter Monitor oder
> Fernseher, Retina, der Freigabe-Dialog und stundenlange Nutzung. Bitte zuerst den [Selbsttest](#selbsttest) ausführen.

## Voraussetzungen

- macOS 15 oder neuer empfohlen, Apple-Chip oder Intel (13 und 14 sind erlaubt, werden von .NET 10 aber
  [nicht offiziell unterstützt](https://github.com/dotnet/core/blob/main/release-notes/10.0/supported-os.md))
- Freigabe **Bildschirmaufnahme** (zwingend): Nur so darf ein Programm die virtuellen Monitore auf den echten
  Bildschirm zeichnen. Es wird nichts gespeichert oder gesendet.
- Freigabe **Bedienungshilfen** (optional): Damit ziehen offene Fenster beim Aktivieren automatisch um.

Kein Treiber, keine Administratorrechte.

## Installieren

Aus dem [neuesten Release](https://github.com/AkiraDev7004/ScreenSplitter/releases/latest) die `.dmg` laden: `arm64` für Macs mit
Apple-Chip (M1 und neuer, also auch Mac Studio), `x86_64` für Intel. Öffnen und ScreenSplitter in den Ordner *Programme*
ziehen. Beim ersten Start muss die App einmal unter *Systemeinstellungen › Datenschutz & Sicherheit › Dennoch öffnen* erlaubt
werden. Die Images baut GitHub ein paar Minuten bis Stunden nach dem Release, je nachdem, wann dort ein Mac frei ist.

## Selbst bauen

Auf dem Mac werden einmalig die Xcode-Befehlszeilenwerkzeuge (`xcode-select --install`) und das
[.NET-10-SDK](https://dotnet.microsoft.com/download/dotnet/10.0) gebraucht. Dann im Projektordner:

```sh
bash macos/build.sh
open artifacts/release
```

Das Ergebnis ist `ScreenSplitter-1.2.1-macos-arm64.dmg`. Öffnen und ScreenSplitter in den Ordner *Programme* ziehen.

### Selbsttest

```sh
artifacts/macos-arm64/ScreenSplitter.app/Contents/Helpers/screensplitter-engine selftest
```

Teilt den Hauptbildschirm für einen Moment in zwei Hälften und meldet, ob macOS die virtuellen Monitore angelegt,
richtig angeordnet und die Bilder korrekt geliefert hat. Danach ist alles wieder wie vorher. Ohne die Freigabe
Bildschirmaufnahme (für das Terminal) wird nur der erste Teil geprüft.

## Benutzen

1. ScreenSplitter öffnen, auf **Freigabe öffnen** klicken und ScreenSplitter bei *Bildschirmaufnahme* einschalten.
   Verlangt macOS einen Neustart der App: beenden und wieder öffnen.
2. Rechtecke zeichnen, **Übernehmen**, innerhalb von 15 Sekunden bestätigen.
3. Das Programm bleibt in der Menüleiste. Fenster schließen ist in Ordnung, **Beenden** schaltet das Layout aus.

Die virtuellen Monitore stehen in *Systemeinstellungen › Displays* als „ScreenSplit 1“, „ScreenSplit 2“ …

**Updates:** ScreenSplitter sucht beim Start und alle 30 Minuten nach einer neuen Version und bietet dann die Download-Seite
an. Von selbst installieren kann es sich auf dem Mac nicht: Ohne Apple-Entwicklerkonto gilt jede neue Version als anderes
Programm und braucht die Freigabe Bildschirmaufnahme neu.

## Sicherheitsnetze

| Situation | Was passiert |
|---|---|
| Programm stürzt ab oder wird beendet | macOS entfernt die virtuellen Monitore und stellt die alte Anordnung her |
| **⌃⌥⇧F12** (auf Mac-Tastaturen ggf. mit fn) | Layout sofort aus |
| Mac wird gesperrt | der echte Bildschirm zeigt den Sperrbildschirm, nach dem Entsperren kommt das Layout zurück |
| Fernseher aus, abgesteckt oder im Ruhezustand | Layout pausiert und kommt zurück, sobald er wieder da ist |
| macOS vertauscht die Bilder ([bekanntes Problem](https://developer.apple.com/forums/thread/786829)) | wird beim Start über ein kurz sichtbares Streifenmuster erkannt und korrigiert |

## Grenzen

- Vor der Anmeldung und auf dem Sperrbildschirm ist der Bildschirm nicht geteilt.
- Virtuelle Monitore sind eine **nicht dokumentierte** macOS-Funktion (auch Chromium und DeskPad nutzen sie). Apple kann sie
  mit einem Update ändern; ScreenSplitter meldet das dann, statt abzustürzen.
- macOS fragt gelegentlich erneut nach der Freigabe Bildschirmaufnahme.
- HDR und kopiergeschützte Videos (Netflix, Apple TV+) erscheinen nicht bzw. schwarz.
- Ohne Apple-Entwicklerkonto ist die App nicht beglaubigt. Selbst gebaut startet sie normal. Eine heruntergeladene `.dmg`
  muss einmal unter *Systemeinstellungen › Datenschutz & Sicherheit › Dennoch öffnen* erlaubt werden, und nach jedem Update
  ist die Freigabe Bildschirmaufnahme neu zu erteilen.

Logs: `~/Library/Application Support/ScreenSplitter/Logs/App.log`

## English summary

The macOS version uses virtual displays (`CGVirtualDisplay`), ScreenCaptureKit and a borderless window on the real display;
no driver and no admin rights. **It passes the automatic tests on GitHub's Macs (macOS 26 Apple chip, macOS 15 Intel), but has not been used with a real
monitor yet.** Get the `.dmg` from the latest release or build it with `bash macos/build.sh` (Xcode command line
tools and .NET 10 SDK), then run `screensplitter-engine selftest`. Screen recording permission is required, accessibility is
optional (moves open windows). The virtual displays vanish as soon as the program ends.
