# DEV History — Phantombite Mining

## 2026-09-19 — Reparatur des GitHub-Stands (nicht im Spiel getestet)
- **Erz wurde nie erzeugt:** `Enqueue` hatte eine verstümmelte Schleife (`foreach ... if (Count == 0)`) und reihte den
  Auftrag nie ein.
- Die Session hatte `RequestDetonateNow` verloren (Button „Sprengung“ ohne Wirkung), `DebugEnabled` fehlte.
- Fehlende Typen/`using`-Zeilen für die Erz-Beutel ergänzt, der Mod kompiliert wieder (vorher 16 Fehler).
- Der Server prüft bei Zündbefehlen von Clients den Zugriff auf die Ladung (vorher konnte jeder Client jede Ladung zünden).
- Nur ein Terminal-Handler für alle Ladungen (vorher einer pro Ladung).
- Voxel-Abtastung entlastet: `HEAVY`-Signale an den Core, gröberes Raster je Performance-Level, nur beteiligte
  Voxel-Karten, ein Lesepuffer pro Auftrag statt einer Neuanlage pro Messpunkt.
- Doku angelegt, `.gitignore` ergänzt
