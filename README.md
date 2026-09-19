# Phantombite Mining

Sprengladungen zum Abbauen von Voxeln (Asteroiden, Planeten). Die Ladungen werden im Assembler gebaut (Blaupausenklasse
`PB_MiningCharges`). Bei der Explosion entsteht **Erz** aus dem entfernten Material.

> **Stand:** in Entwicklung. Die Ladungen und der Erz-Spawn wurden zuletzt repariert und müssen im Spiel gegengeprüft werden.
> Sehr große Explosionen belasten die Engine, dafür ist eine Drosselung über den Phantombite Core vorgesehen.

## Ladungen
| Typ | Blöcke | Radius | Besonderheit |
|---|---|---|---|
| Mining Charge | `PB_MC_MK1/2/3` | 5 / 10 / 15 m | alles wird zu Erz, auch Stein |
| Mining Ore Charge | `PB_MOC_MK1/2/3` | 5 / 10 / 15 m | nur Erz, wenig Stein, Ausbeute ×1,2 |
| Terrain Charge | `PB_TC_MK1/2/3` | 5 / 10 / 15 m | entfernt nur Voxel, kein Erz |

## Funktionen
- **Sync:** Ladungen auf derselben Frequenz (1–10) zünden gemeinsam. Die „Main“-Ladung steuert den Timer, der Sync-Radius (10–200 m)
  bestimmt die Reichweite. Max. gleichzeitig: MK1 10, MK2 8, MK3 4.
- Timer 1–120 s, „Start Countdown“, „Entsichern“, „Sprengung“ (sofort)
- Toolbar-Aktionen `Solo Detonate` und `Group Detonate`
- Zünden ist nur mit Zugriff auf die Ladung erlaubt (auch auf dem Server geprüft)
- Reagiert auf die Server-Last: weniger und kleinere Erz-Stücke, gröbere Abtastung (über den Phantombite Core)

## Commands
Keine. Bedienung über das Terminal und die Toolbar der Sprengköpfe.

## Voraussetzungen
Keine. Mit dem **Phantombite Core** wirkt die Laststeuerung.

Workshop-ID: 3719998525
