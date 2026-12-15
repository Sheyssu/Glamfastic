# Glamfastic

Ein Dalamud-Plugin für Final Fantasy XIV. Du speicherst **Outfits** als Einträge, und jeder Eintrag verbindet:

- eine **Penumbra-Collection** (welche Mods aktiv sind),
- ein **Glamourer-Design** (Kleidung, Aussehen),
- ein **Vorschaubild**, das du direkt im Plugin mit der Kamera-Funktion aufnimmst.

Ein Klick auf „Outfit anwenden“ (oder Doppelklick auf das Bild) aktiviert Collection und Design auf dem Charakter, mit dem du gerade eingeloggt bist. Die Einträge sind nicht an einen Charakter gebunden.

**Benötigt:** [Penumbra](https://github.com/xivdev/Penumbra) und [Glamourer](https://github.com/Ottermandias/Glamourer).

## Installation

1. Im Spiel `/xlsettings` eingeben.
2. Reiter **Experimentell** öffnen (englisch: *Experimental*).
3. Unter **Custom Plugin Repositories** (benutzerdefinierte Plugin-Repositories) diese Adresse in das leere Feld einfügen:
   ```
   https://raw.githubusercontent.com/Sheyssu/Glamfastic/main/repo.json
   ```
4. Auf das **+** klicken, dann unten auf **Speichern**.
5. `/xlplugins` öffnen, nach **Glamfastic** suchen und **Installieren** klicken.

Updates kommen danach automatisch über Dalamud.

## Benutzung

- `/glamfastic` oder `/gf` öffnet das Fenster.
- `/glamfastic <Name>` wendet ein Outfit direkt an, z. B. `/gf Sommerkleid`. Das geht auch in Makros.
- **Neues Outfit** anlegen, Name, Collection und Design auswählen. Mit dem Pfeil-Knopf neben der Collection übernimmst du die Collection, die gerade auf deinem Charakter aktiv ist.
- **Foto aufnehmen**: Ein Rahmen erscheint auf dem Bildschirm. Richte die Kamera mit der Maus aus und klicke auf **Auslösen**. Nach dem Countdown wird das Spiel-UI kurz ausgeblendet und das Bild gespeichert. Plugin-Fenster sind auf dem Foto nie zu sehen.
- Rechtsklick auf ein Outfit öffnet ein kleines Menü. Löschen geht mit **Strg + Klick**, damit nichts aus Versehen verschwindet.

Die Fotos liegen als PNG im Plugin-Ordner (Einstellungen → „Foto-Ordner öffnen“).

## Einstellungen

- **Collection setzen für „Your Character“** (Standard): gilt für jeden Charakter, mit dem du eingeloggt bist.
- **Nur aktueller Charakter**: legt in Penumbra eine individuelle Zuweisung für den eingeloggten Charakter an. Das brauchst du, wenn dein Charakter in Penumbra schon eine eigene Zuweisung hat, denn die hat Vorrang vor „Your Character“.

## Für Entwickler

Bei jedem Push auf `main` baut GitHub Actions das Plugin, erstellt ein Release und aktualisiert `repo.json`.
Lokal bauen: .NET 10 SDK installieren, dann `dotnet build -c Release` (Dalamud muss über XIVLauncher installiert sein oder `DALAMUD_HOME` auf einen Dalamud-Ordner zeigen).
