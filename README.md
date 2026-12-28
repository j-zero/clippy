<img src="packaging/org.clippy.App.svg" alt="Clippy-Logo: Klemmbrett mit Pixel-Sonnenbrille" width="128">

# Clippy

Werkzeug für die Zwischenablage: Text umwandeln, Screenshots bearbeiten, Vorlagen und Makros einfügen.
Läuft im Systemabschnitt der Kontrollleiste. Für Linux mit KDE Plasma 6 oder GNOME unter Wayland und für Windows.

## Installation

Benötigt das .NET-11-SDK und `wl-clipboard` (unter GNOME stattdessen `xclip`), für die Texterkennung außerdem `tesseract`.
Sprachdaten für Deutsch und Englisch liegen bei (`third_party/tessdata`), weitere stellt man nach der
Installation mit `OcrLanguages` ein, z. B. `"deu+fra"`.

    packaging/install.sh

Unter Windows installiert das Setup Clippy samt Tesseract für den angemeldeten Benutzer, ohne Administratorrechte.

Beim ersten Start fragt der Desktop nach den globalen Kurzbefehlen, beim ersten automatischen Einfügen nach der
Erlaubnis, Tastendrücke zu senden.

Besonderheiten unter GNOME (getestet mit Version 51):

- Ein Symbol in der Leiste gibt es nur mit der Erweiterung „AppIndicator“. Ohne sie öffnet Meta+Einfg oder ein weiterer
  Start von Clippy das Schnellmenü, das alle Funktionen enthält.
- Welches Programm gerade aktiv ist, verrät GNOME nur einer Erweiterung. Clippy bringt sie mit, einzuschalten unter
  „Alle Einstellungen… → Allgemein → Aktives Programm erkennen“. Nötig für ausgeschlossene Programme und Bedingungen in Aktionen.
- Die Zwischenablage liest Clippy über XWayland, weil GNOME sie Hintergrundprogrammen unter Wayland nicht zeigt.

| Kurzbefehl | Funktion |
|---|---|
| Meta+Einfg | Schnellmenü: tippen zum Suchen, Enter zum Ausführen und Einfügen |
| Strg+P im Schnellmenü | Verlaufseintrag anpinnen oder lösen |
| Meta+Entf | Ohne Formatierung einfügen |
| Meta+Umschalt+Einfg | Magic Paste: Text als Tastatureingabe tippen |

`clippy BILD…` öffnet Bilder im Editor, `clippy --menu` das Schnellmenü, `clippy --edit` das Bild der Zwischenablage.

## Konfiguration

Alles liegt in `~/.config/clippy` und wird nach dem Speichern automatisch neu geladen. Beispiele stehen in `examples/`.

- `Clippy.settings`: Einstellungen, besser im Fenster unter „Einstellungen → Alle Einstellungen…“ zu ändern
- `*.actions`: laufen automatisch, wenn Programm, Fenstertitel und Inhalt passen.
  Das Debugfenster zeigt die Werte für `ProcessName` und `WindowTitle` an.
- `*.macros`: Umwandlungen zum Aufrufen aus dem Menü
- `Clippy.text.templates` und `templates/`: Text-, HTML- und Bildvorlagen mit den Platzhaltern
  `${{DATA}}`, `${{NOW;Format}}`, `${{NOW_ADD;Zeitspanne;Format}}` und `${{DTPICKER;Format}}`

Aktionen und Makros lassen sich auch unter „Einstellungen“ mit Vorschau bearbeiten. Dabei wird die Datei neu geschrieben,
eigene Kommentare darin stehen danach nur noch in der `.bak`-Datei. Die Funktion `Script` gibt den Text an ein eigenes
Programm und übernimmt dessen Ausgabe: `{"Script": {"Command": "sort", "Arguments": "-u"}}`.

### Texteditor und String Collector

Der Texteditor bearbeitet die Zwischenablage oder Textdateien. Funktionen wie „Zeilen sortieren“ wirken auf die Markierung,
ohne Markierung auf den ganzen Text. Strg+F sucht, Strg+H ersetzt, Strg+Enter kopiert alles und schließt das Fenster.

Der String Collector sammelt, solange er offen ist, jeden kopierten Text und gibt alles zusammen aus, zum Beispiel als
SQL- oder JSON-Liste. Gesammeltes bleibt beim Schließen des Fensters erhalten, bis Clippy beendet wird.

### Hochladen

In den Einstellungen unter „Hochladen“ entweder ein SFTP-Ziel oder ein eigenes Skript eintragen. In `Clippy.settings` heißt das:

    "UploadTarget": "benutzer@server:/var/www/bilder",
    "UploadUrl": "https://example.org/bilder"

    "UploadScript": "/home/ich/bin/hochladen"

SFTP nutzt das Programm `sftp` des Systems mit den Schlüsseln und Servern aus `~/.ssh`, Passwörter fragt Clippy nicht ab.
Das Skript bekommt den Dateinamen als Argument, die letzte Zeile seiner Ausgabe ist der Link für die Zwischenablage.

Screenshots werden in `Bilder/Clippy` gespeichert. Als vertraulich markierte Inhalte aus Passwortmanagern
kommen weder in den Verlauf noch werden sie verarbeitet. Dasselbe gilt für alles aus den Programmen, die in den
Einstellungen unter „Verlauf“ eingetragen sind. Unter Wayland zählt dafür das aktive Fenster. Eindeutige Zugangsdaten
wie API-Schlüssel, private Schlüssel und Tokens lässt der Verlauf ebenfalls weg, erkennt aber nur bekannte Formate.

Der Verlauf liegt nur im Arbeitsspeicher, bis „Verlauf verschlüsselt speichern“ eingeschaltet wird. Der Schlüssel liegt
dann in der KDE-Brieftasche (über `secret-tool` aus libsecret) oder unter Windows im Benutzerkonto. Beim Ausschalten werden
Datei und Schlüssel gelöscht.

## Updates

Clippy sucht einmal am Tag auf GitHub nach einer neuen Version und meldet sie. Installiert wird erst nach
Bestätigung und nur mit gültiger Signatur, die vorige Version bleibt als `clippy.old` erhalten. Abschalten lässt
sich das unter „Einstellungen“. Bei Installation über einen Paketmanager gibt es nur den Hinweis.

## Geplant

- **Aufnahme**: Bereich direkt aufnehmen, mit Verzögerung für Menüs, scrollende Fenster zusammensetzen
- **Technik**: Pakete für AUR und Flatpak

## Entwicklung

    dotnet test tests/Clippy.Core.Tests
    dotnet test tests/Clippy.App.Tests

- `src/Clippy.Core`: Logik ohne Oberfläche und Betriebssystem
- `src/Clippy.App`: Oberfläche (Avalonia) und Systemanbindung in `Platform/`

Das Logo liegt als `packaging/org.clippy.App.svg` vor. Nach einer Änderung das PNG neu erzeugen:

    rsvg-convert -w 256 -h 256 packaging/org.clippy.App.svg -o packaging/org.clippy.App.png

## Lizenz

[MIT](LICENSE). Ausgenommen sind die Sprachdaten von Tesseract in `third_party/tessdata`, für sie gilt die
Apache-Lizenz 2.0, ebenso für die mitgelieferte QR-Code-Bibliothek [ZXing.Net](https://github.com/micjahn/ZXing.Net). Das Windows-Setup enthält außerdem
[Tesseract](https://github.com/tesseract-ocr/tesseract) mit seinen Bibliotheken, deren Lizenzen stehen in `tesseract/sbom.spdx.json`.
