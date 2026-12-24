# Neue Version veröffentlichen

Installierte Programme suchen beim Start und alle 30 Minuten nach `update.json` im neuesten
[Release](https://github.com/AkiraDev7004/ScreenSplitter/releases/latest). So kommt eine neue Version dorthin:

1. Version in `Directory.Build.props`, `build/Build-All.ps1` und `installer/ScreenSplitter.iss` erhöhen und in
   `CHANGELOG.md` einen Abschnitt `## [x.y.z] – Datum` schreiben. Er wird zum Text des Releases.
2. Windows bauen: `powershell -ExecutionPolicy Bypass -File build\Build-All.ps1`
3. Linux bauen (unter Linux oder WSL): `sh linux/build.sh /mnt/d/Windowarrangement/Build`
4. Alles committen und hochladen (`git push`), auf grüne Builds unter *Actions* warten.
5. Veröffentlichen: `powershell -ExecutionPolicy Bypass -File build\Publish-Release.ps1`
   (mit `-Prepare` wird nur vorbereitet und nichts hochgeladen)

Die macOS-Images baut GitHub dazu. Nach ein paar Minuten ist das Release sichtbar.

## Der Schlüssel

`update.json` ist mit dem privaten Schlüssel des Zertifikats **CN=ScreenSplitter Driver Signing** signiert, der nur auf
dem Release-PC liegt (Zertifikatspeicher des Benutzers, *Eigene Zertifikate*). Im Programm steckt nur der öffentliche Teil.
Deshalb kann niemand ein falsches Update verteilen, auch nicht mit Zugriff auf das GitHub-Konto.

**Ohne diesen Schlüssel nehmen installierte Programme keine Updates mehr an.** Darum einmalig sichern:

1. `certmgr.msc` öffnen → *Eigene Zertifikate* → *Zertifikate* → **ScreenSplitter Driver Signing**
2. Rechtsklick → *Alle Aufgaben* → *Exportieren* → **Ja, privaten Schlüssel exportieren** → Passwort vergeben
3. Die `.pfx`-Datei auf einem USB-Stick oder im Passwortmanager aufbewahren, **niemals ins Repository** oder zu anderen geben.

Auf einem neuen PC die `.pfx` per Doppelklick importieren (*Aktueller Benutzer*).
