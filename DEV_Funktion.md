# DEV Funktion — Phantombite Mining

Stand: 2026-09-19 · Version 1.0.0 · Workshop-ID 3719998525 · Core-Kanal 1995013 · Netzwerk-Kanal 19510

## Zweck
Sprengladungen zum Abbauen von Voxeln (Asteroiden, Planeten). Die Ladungen sind Sprengköpfe (`Warhead`), die im
Assembler (Blaupausenklasse `PB_MiningCharges`) gebaut werden. Bei der Explosion entsteht Erz aus dem entfernten
Material.

## Ladungen
| Typ | Subtypen | Radius | Besonderheit |
|---|---|---|---|
| Mining Charge | `PB_MC_MK1/2/3` | 5 / 10 / 15 m | alles wird zu Erz (auch Stein) |
| Mining Ore Charge | `PB_MOC_MK1/2/3` | 5 / 10 / 15 m | nur Erz, wenig Stein, Ausbeute ×1,2 |
| Terrain Charge | `PB_TC_MK1/2/3` | 5 / 10 / 15 m | nur Voxel entfernen, kein Erz |
Max. gleichzeitig synchronisierbare Ladungen je Frequenz: MK1 10, MK2 8, MK3 4.

## Bedienung im Terminal
Sync (Gruppenzündung), Frequenz (1–10), Main (steuert den Timer der Gruppe), Sync-Radius (10–200 m),
Timer (1–120 s), „Start Countdown“, „Entsichern“, „Sprengung“ (sofort). Toolbar-Aktionen: `Solo Detonate`, `Group Detonate`.
Die Vanilla-Steuerelemente der Sprengköpfe werden ausgeblendet.

## Ablauf der Explosion
1. Countdown läuft. Kurz vor Null (Restzeit ≤ 0,05 s) tastet der Server das Voxel-Volumen um die Ladung ab
   (`Mining_Queue.Enqueue`), **bevor** die Explosion es entfernt.
2. Nach 10 Frames Wartezeit werden aus dem gefundenen Material Erz-Beutel erzeugt (`InventoryBagEntity`,
   um das „im Voxel gelöscht“-Problem von schwebenden Objekten zu umgehen), aufgeteilt in maximal 5 Stücke.
3. Zündbefehle von Clients laufen über den gesicherten Netzwerk-Kanal 19510 zum Server. Der Server prüft, ob der
   Spieler Zugriff auf die Ladung hat.

## Core-Anbindung und Last
- Meldet sich als `mining` an (keine Commands). Empfängt `LOGLEVEL` (schaltet Debug-Ausgaben) und `PERFLEVEL`.
- Die Abtastung wird per `HEAVY_START`/`HEAVY_END` gemeldet, damit der Core Einbrüche zuordnen kann.
- **Performance-Level:** Erzmenge ×0,75/0,5/0,25, Stückzahl 3/2/1, und ein gröberes Abtast-Raster (jeder 2./3./4. Punkt
  pro Achse, Aufwand ca. 1/8, 1/27, 1/64; das Ergebnis wird ausgeglichen).
- **Bekannte Grenze:** Die Abtastung findet in einem einzigen Tick statt. Bei Gruppen aus mehreren MK3-Ladungen ist das
  eine große Lastspitze (jede Ladung ca. 14.000 Messpunkte). Voxel-Berechnungen dieser Größe können die Engine
  überfordern; deshalb soll der Core Mining drosseln können.

## Dateien
`Core/Mining session.cs` (Einstieg, Core-Anbindung), `Mining Imodule.cs`, `Mining Moduelemanager.cs`,
`Modules/Mining queue.cs` (Abtastung, Erz-Spawn, Netzwerk), `MiningChargeController.cs` (Block-Logik, Terminal, Definitionen),
`Data/CubeBlocks`, `Data/Blueprints`.

## Offene Punkte / Roadmap
- [ ] **Abtastung während des Countdowns auf viele Ticks verteilen** statt in einem Tick (der wichtigste Schritt gegen Lastspitzen). Nur mit Spieltest.
- [ ] Im Spiel prüfen: Funktioniert der Erz-Beutel (`InventoryBagEntity`) zuverlässig? Sonst zurück auf schwebende Objekte.
- [ ] **Schall-Erzdetektor** (aus der Roadmap)
- [ ] Angleichen an `0_Phantombite_MOD_TEMPLATE.md` (patch_notes, thumb.jpg, Dateinamen `Mining Imodule.cs` / `Mining Moduelemanager.cs`)
- [ ] Im Mods-Ordner liegt ein anderer Stand (Erz als `FloatingObject`, 2 Compile-Fehler). Er wurde nicht verwendet.
