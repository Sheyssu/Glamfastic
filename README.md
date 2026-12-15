# Glamfastic

Ich hatte keine Lust mehr, jedes Mal in Penumbra die Collection umzustellen und dann in Glamourer das passende Design zu suchen. Deshalb gibt's jetzt Glamfastic.

Du legst dir Outfits an, und jedes Outfit merkt sich:

- welche **Penumbra-Collection** an sein soll
- welches **Glamourer-Design** dazugehört
- ein **Foto**, damit du direkt siehst, was das für ein Outfit ist

Ein Klick und beides ist auf deinem Charakter. Ist egal, mit welchem Charakter du gerade eingeloggt bist.

Du brauchst dafür [Penumbra](https://github.com/xivdev/Penumbra) und [Glamourer](https://github.com/Ottermandias/Glamourer).

## Installieren

1. Im Spiel `/xlsettings` eingeben
2. Reiter **Experimentell** (bzw. *Experimental*) aufmachen
3. Bei **Custom Plugin Repositories** das hier reinkopieren:
   ```
   https://raw.githubusercontent.com/Sheyssu/Glamfastic/main/repo.json
   ```
4. Aufs **+** klicken und unten **Speichern**
5. `/xlplugins` öffnen, nach **Glamfastic** suchen und installieren

Updates kommen dann ganz normal über Dalamud.

## So geht's

- `/gf` (oder `/glamfastic`) macht das Fenster auf
- **Neues Outfit** klicken, Namen eingeben, Collection und Design auswählen
- Der kleine Pfeil neben der Collection nimmt einfach die, die gerade bei dir aktiv ist
- Doppelklick aufs Bild oder **Outfit anwenden**, fertig
- `/gf Name` zieht dir das Outfit direkt an, z. B. `/gf Sommerkleid`. Geht auch in Makros
- Rechtsklick auf ein Outfit gibt ein kleines Menü
- Löschen nur mit **Strg + Klick**, damit nicht aus Versehen was weg ist

### Fotos

Klick auf **Foto aufnehmen**, dann kommt ein Rahmen. Kamera mit der Maus so hinschieben, wie du's haben willst, und **Auslösen** drücken. Nach dem Countdown wird das Spiel-UI kurz ausgeblendet und das Bild gespeichert. Plugin-Fenster sind nie mit drauf.

Die Bilder liegen als PNG im Plugin-Ordner, den findest du unter Einstellungen → **Foto-Ordner öffnen**.

## Gut zu wissen

Standardmäßig wird die Collection auf **Your Character** gesetzt, das gilt dann für jeden Charakter. Wenn dein Charakter in Penumbra aber schon eine eigene Zuweisung hat, gewinnt die. Dann stell in den Einstellungen auf **Nur aktueller Charakter** um.

## Selber bauen

Musst du eigentlich nicht, bei jedem Push auf `main` baut GitHub das Plugin automatisch und aktualisiert die `repo.json`.

Falls doch: .NET 10 SDK installieren und `dotnet build -c Release`. Dalamud muss über XIVLauncher installiert sein oder `DALAMUD_HOME` auf einen Dalamud-Ordner zeigen.
