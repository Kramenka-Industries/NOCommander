# 03 - Production, reserve and depots

This document defines the only legal path from "Commander has cash" to "a new friendly unit exists in the
world". It replaces the current depot shop, the naval purchase menu, and the faction-reserve shortcut.

Decisions referenced here (D6, D7, D9, D10, D11, D12, D15, D16, D25, D26, D27, D28, D31, D32) are recorded in [07-decisions.md](07-decisions.md).

## The pipeline

```
cash --(build order)--> FACTORY --(production order + time)--> COMMANDER RESERVE --(depot / sea spawn point)--> WORLD
                              ^                                        |
                          builder (D11)                    disband/recycle (50%)
```

**DECIDED** - No stage may be skipped:

- No unit spawns directly from cash.
- A vehicle depot never shows a price and never spawns anything that is not already in the Commander reserve.
- The base-game faction vehicle reserve (`FactionHQ.VehicleSupply`) is not part of this pipeline.

## Stage 1 - Constructing factories (D11)

**DECIDED** - The Commander must build the factories that produce his units. First iteration is instant
placement; the goal is that a builder constructs the factory over a build time, so the enemy can react to it and
the Commander has something to protect.

Target behaviour (goal state):

1. The Commander opens the construction list and picks a **factory + product** pair (D7): e.g. "Linebreaker Tank
   Factory".
2. Placement happens in the 3D world like the existing SAM site placement flow (position, rotation, validity
   checks against terrain and friendly territory).
3. The order deducts the factory cost and tasks a builder vehicle.
4. The builder drives over and builds the structure over a build time. The site is vulnerable while it rises;
   if it is destroyed mid-build, the money and the progress are lost (D16).
5. On completion the building is a real `Building` with a `Factory` component owned by the Commander's faction,
   spawned through the base game's own spawner (`Spawner.SpawnBuilding`), so it behaves like any other
   structure: destructible, capturable, repairable, visible in the base game's intel.
6. Its `productionUnit` is set to the chosen product, and only that product can be produced there (D7).

First-iteration shortcut: the factory appears immediately on placement; money is the cost and unit production
is the time cost.

Factory prefabs (D6, D26): `factory_tall` (Vertical Factory) and `factory_large` (Large Factory). In the base game
they produce ground units, airframes and nuclear warheads; the Commander uses only the ground path. A
`factory_large` is also the **shipyard** (D26). Warheads belong to the base game's `enrichmentPlant1`, not to a
Commander factory.

Builders (D8, D15, D28): every builder can build every structure, at a speed taken from its own existing
`Repairer` rate - `HLT-E` (HLT CEV), the modded `Aryx_HeavyCEV` and the Jackknife (`UGVDozer1`). The D15
earthworks role (emplacements, hull-downs) stays a capability, but the exclusive split is deferred.

**As built (M9):** the builder drives to the footprint outline, parks and constructs the building over
`max(MinimumConstructionSeconds, cost * ConstructionSecondsPerCash)` seconds, scaled by the builder's own
`Repairer` rate against `BuilderReferenceRepairRate` (so a CEV and a jackknife differ); the synced pending-build
entry carries 0..1 `Progress` (protocol 7), and leaving the site pauses the work (the progress is kept). An
automatically assigned builder only takes a site within `BuilderAssignRangeMeters` (5 km) and the closest site goes
first; a manual assignment stays unlimited. Buildable earthworks are
the game's four static emplacements (`Emplacement1_MG`, `Emplacement1_23mm`, `Emplacement1_ATGM`,
`Emplacement1_MANPADS`); they spawn through `Spawner.SpawnBuilding` like a factory but with no product and no
`FactoryOptions`. The Aircraft Revetment (`revetment1`) is a parking shelter, not a ground fortification, so it is
not buildable. Hull-downs, gabion walls and the pillbox are scenery, not `Building` prefabs, and are not in the list
yet.

**Buildable supply structures (M11-O, D44):** the base game's two ammunition stores and a vehicle depot, all
non-factory `Building` prefabs built by the same builder flow (in the build menu's SUPPLY section):

| Key | Base game name | Cost | Note |
| --- | --- | --- | --- |
| `ammoDump` | Ammo Dump (the owner's "Munitions Depot") | 60 | open stockpile for conventional ammunition, resupplies units within 300 m |
| `ammunitionBunker` | Munitions Bunker | 90 | reinforced store for ammunition and nuclear warheads, 300 m resupply |
| `VehicleDepot1` | Vehicle Depot | 150 | dispenses ground vehicles; the mod's reserve/dispense flow picks a newly built one up automatically |

The munitions structures arrive **fully stocked**: right after the spawn every `Rearmer` is set to its own maximum
capacity (`Rearmer.GetMaxCapacity`, broadcast with the game's own `Unit.RpcUpdateRearmerCapacity`) and every
`WarheadStorage` to the prefab's saved warhead count (`Core/CommanderSupplyService.cs`).

The Commander must never create a factory that produces aircraft, missiles or nuclear warheads - only ground
vehicles (`FactoryType.Vehicles`) and, in the mod-owned naval path below, ships.

## Stage 2 - Production orders (D7)

**DECIDED** - A factory has exactly one product, like the base game's `productionUnit` field.

1. Selecting a factory shows its single product, cost and time, with a produce button and its progress. The
   product list is the **faction's vehicle roster** (D31), not the whole encyclopedia.
2. Each completed unit is added to the **Commander reserve** (a counter per definition), not to the world.
3. Changing the product is a new construction/retool order, not a free switch.
4. If the factory is destroyed mid-production, the in-progress unit is lost and nothing is refunded (D16).

**As built (M5):** production is continuous on the base game's own factory rhythm - one unit per interval, no order
queue - and the price is charged **when a unit completes**, not when the factory is built or the product chosen.
That matches the base game, keeps D16 trivial (a destroyed factory just loses the progress) and makes the reserve
entry carry the exact price paid for a disband refund (D35). If the Commander cannot pay, or the reserve is full
(D25), production **pauses** (shown in the synced state) instead of producing for free.

Base-game mechanics that must be intercepted for Commander-owned factories:

- `Factory.Produce` runs once a second and, on completion, calls `FactionHQ.AddSupplyUnit(productionUnit, 1)`,
  which feeds the **shared** faction reserve; `FactionHQ.DeployVehicles` then auto-spawns those units at friendly
  depots every five seconds. For Commander-owned factories the production completion must instead go into the
  Commander reserve (`Factory.Produce` prefix, skip the base call).
- `Factory.productionInterval` defaults to **900 s** in the base game (`Factory.cs`), with missions overriding
  it per factory. The Commander's factories use **per-category times with a global multiplier** instead (D32):
  truck 60 s, light vehicle 90 s, AFV 120 s, artillery/SAM 150 s, MBT 180 s, ship 300 s. A per-definition
  override is a later refinement, so the data model should already allow one.
- `Factory.ChangeProductionType(string name)` looks up a definition by name through `Encyclopedia.Lookup` and
  sets `factoryType` from its type. Build production lists from `UnitDefinition` references, not names.
- The base game's `FactoryType.Ships` is declared but **never used**, and `ShipDefinition` is neither a
  `VehicleDefinition` nor an `AircraftDefinition`, so `ModifyUnitSupply` throws for it. Naval production is
  therefore entirely mod-owned.

### Mission factories you may task (D10, D27)

Factories placed by the mission can be tasked by the Commander. The output is diverted into the Commander reserve
and charged at full price; the faction receives nothing from that factory while it is tasked, and the factory
cannot produce for both. Releasing it returns it to the base game's faction supply.

## Stage 3 - The Commander reserve

**DECIDED** - Produced units go into the Commander reserve; the depot is only a dispenser. Capped at 20 total
(D12).

Data model (proposed): `Dictionary<UnitDefinition, int>` counts, owned by the faction-scoped Commander session,
reset on scene change and on mission end. Independent from `FactionHQ.VehicleSupply` and `FactionHQ.AircraftSupply`
in every respect.

Rules:

- Reserve counts are per definition, capped globally at 20 units in total (D25).
- The reserve is only visible to the Commander (in the depot UI). It must not appear in base-game menus, which
  read the faction supply.
- A unit that is deleted, destroyed, captured or disbanded after being spawned never returns to the reserve.
- Because the role is client-capable (D2), the reserve lives on the server and is synced.

## Stage 4 - Delivery to the map

### Ground: vehicle depots

**DECIDED** - A vehicle depot can only take from the reserve.

1. Selecting a friendly depot lists the reserve contents (definitions with count > 0), not the whole catalogue.
2. Ordering a spawn decrements the reserve and calls `VehicleDepot.TrySpawnVehicle(definition)`.
3. No money changes hands at the depot. Ever.
4. The existing depot spawn queue, rally point, stagger and detection logic stays, but the ownership check
   becomes "is this definition in the Commander reserve" instead of the current `CanAcquire` (which pays faction
   funds).

Notes:

- `VehicleDepot.TrySpawnVehicle` does not check or spend anything itself; it only enforces its spawn cooldown and
  calls `Spawner.SpawnVehicle`. All gating is the mod's responsibility.
- Depots that already exist on the map are the intended delivery network. Building forward depots comes later
  (D14).

### Sea: naval reserve and launch (D9)

**DECIDED** - Shipyard produces → naval reserve → launch on order at the faction's **sea spawn point** →
ordered to the rally point.

The **sea spawn point** is a mod concept and has nothing to do with the game's own `LevelInfo.seaLanes` road
network: that network is the NPC ship navigation graph (it holds inland channel waypoints and even waypoints
outside the map bounds), not a spawning surface. The mod computes its own sea spawn point as the **deep water on
the map edge farthest from the enemy**: it samples the whole map border in the edge band, keeps only deep and
unobstructed water, and picks the point with the greatest distance to the nearest enemy anchor, tie-broken
towards a friendly airbase and towards the border.

- The base game has no naval factory; `FactoryType.Ships` is unused, and `ShipDefinition` cannot pass through
  `ModifyUnitSupply`. Naval production is mod-owned from the production timer to the spawn.
- Spawning uses `Spawner.SpawnShip` at the sea spawn point, then sends the ship to the rally point the player
  picked (the rally is still snapped to navigable water through the game's own sea-lane network, which is what it
  is for).
- The sea spawn point is **fixed per faction** (D29): computed once per map, cached for the rest of the match and
  recomputed when the map changes; an occupied or shallow point falls back to the nearest clear map-edge water
  candidate on the same edge.
- **Float height** (0.35.4 build and asset data): the water surface is the global plane `y = 0` and a ship's pivot
  must sit `UnitDefinition.spawnOffset.y` above it (7.5 m for the Corvette, 6.0 Frigate, 7.1 Destroyer, 5.5
  carriers, 2.5 patrol boat) - the same rule the base game applies in `VehicleDepot.TrySpawnVehicle` and
  `EncyclopediaBrowser.SpawnUnit`, and the depth `Ship.CheckShipBuoyancy` treats as afloat. Spawning at `y = 0`
  puts the hull under water and buoyancy throws the ship into the air.
- The shipyard is a `factory_large` with mod-owned production (D26), since the base game has no ship factory.
- **As built (M7):** `factory_large` offers the ship list in the build menu, ship production completes into
  the same reserve (`CommanderReserveEntry`), and the naval panel lists those reserve ships and sends the synced
  `LaunchShip` intent. The server resolves the sea spawn point, spawns with `Spawner.SpawnShip` at the float
  height, registers ownership and drives to the selected water rally. No faction funds are touched.
- **Ship disband/recycle (M7 remainder):** a disbanded ship sails back to the faction's **sea spawn point** - the
  naval mirror of the depot apron, since ships have no land depot to reach - and is recycled there for 50% of the
  price paid on arrival (D16, D47). The recycle marker sits on the sea spawn point; a new order cancels the drive.
  The ship's arrival and cancel tolerances are wider (400 m) than a ground unit's (60 m) because ships steer in
  arcs and their steering snaps waypoints to navigable water.

### Disband and recycle (D16, D35, D36) - built in M4

**DECIDED** - The disband order is given from the selection bar anywhere. The unit drives to the nearest friendly
depot, is recycled on arrival for 50% of the price actually paid for it, and frees its cap slot. If it dies on the
way, nothing is paid.

- The depot is therefore part of the loop in both directions: it dispenses produced units and recycles disbanded
  ones.
- Disbanding must never be counted as a kill: the kill-reward hook must ignore recycled units.
- The exact paid amount is stored per unit when it is produced (D35).
- The unit is sent to the **apron in front of the gate** (30 m along the depot's own exit rail) and recycled once
  it is within **60 m** of the depot: ground pathfinding cannot reliably park a vehicle inside the building, and a
  unit recycled inside would stand across the exit.
- The recycled unit is **despawned outright** (`ServerObjectManager.Destroy`), never disabled: disabling a ground
  vehicle makes it leave a wreck plus a `BattlefieldGrid` obstacle after 5 s, which would block the depot. A
  recycle leaves nothing behind.

### Trailer towing and container transport (M15, O48, D53)

The two immobile payload classes are data-driven in `BepInEx/config/NuclearOptionCommander.classes.yml`:

```yaml
# Commander unit classes: what a tractor pulls and what a flatbed carries.
# Match is case-insensitive against the unit's jsonKey, code, name or label.
trailers:
  - hlt-cram
  - stratolance r9 launcher
  - hlt-hel
containers:
  - slmmr-a3 sam
  - ram45 sam launcher
  - sky sentry aaa
  - radar container
  - r9 stratolance sam launcher
```

- A **tractor** (`HLT-T` / `Truck2-T`) pulls a listed trailer; a **flatbed** (`HLT-L` / `Truck2-L`) loads and carries
  a listed container. Each hauler only accepts its own class, and an unlisted vehicle is refused with the reason.
- A payload **spawns with its hauler**: a listed trailer arrives with a tractor, a listed container with a flatbed.
  A quick reinforcement to a clicked point queues an automatic `UNLOAD` there; a plain depot dispense has no target
  point and the pair stays loaded and idle (no automatic unloading, so the apron is not littered with dropped
  payloads). The hauler is Commander-owned and uncharged (only the payload is paid for and held in the reserve).
- **The payload stays visible while transported (M17, O51):** a trailer is placed on the ground behind the tractor
  by the two bodies' local renderer bounds plus a 2 m gap, and a container sits on top of the flatbed's deck. The
  payload's colliders are temporarily disabled and its rigidbody frozen (`isKinematic`, no gravity) while attached, so
  it can never intersect the hauler or be flung by the physics engine; its own weapons and movement stay parked.
- **`LOAD` and `UNLOAD` are ordinary queueable orders** (protocol 17):
  - With an **empty tractor/flatbed** selected, right-click a matching trailer/container (or press the grid `LOAD`
    cell `L` and right-click it). Out of reach the hauler **fast-moves there on the road network**, then the 10 s
    load attaches the payload. Shift+right click appends the order to the queue.
  - With a **loaded hauler** selected, the grid cell reads `UNLOAD` (`L`): right-click the terrain drop point and the
    hauler drives clear of it (past it by the two bodies' separation) and sets the payload down on the clicked spot
    over 10 s. Shift+right click queues it behind the current orders.
  - A hauler that is driving or waiting with a payload keeps it through normal MOVE/ATTACK orders; a new order or
    STOP cancels an in-progress load/unload handling but never drops the attached payload by accident.
  - `RELOCATE` on a payload remains a one-click convenience: it finds the nearest idle hauler of the right class and
    queues `LOAD` + `UNLOAD` at the clicked point.
- **Indicators:** the attached payload itself is the in-world indication (no 3D label is drawn over the hauler): a
  trailer behind the tractor, a container on the flatbed. The unit card carries a `TRANSPORT` line (`LOADING <name>
  42%`, `UNLOADING <name> 42%`, `TOWING <name>` or `CARRYING <name>`); the command-card cell keeps only the `LOAD` /
  `UNLOAD` command and a progress bar while handling (no loading/unloading stage text anywhere else). The carries are
  synced (hauler id, payload id, mode, stage, progress, payload name) so host and clients show the same state and
  render the same attached payload.
- **Spinning fix:** a newly spawned or unloading tractor/flatbed is stopped with the base game's own hold/stop call
  and is never sent a destination equal to its own position; a driving hauler is explicitly released from hold before
  its destination is written.

### Quick reinforce repeat placement (M14, O45, D52)

A reserve unit picked in the reinforce panel is placed with a right click; holding **Shift** at that click keeps the
same unit armed so the next right click places another one on a new point - rapid placement of several reinforcements
without re-opening the panel. Ships follow the same rule for their launch point. Each placement still dispenses or
launches one unit from the reserve (U17: an empty reserve ends the mode with the server's refusal), and the keyboard
path is client-side only - no protocol change.

### Wreckage salvage (M13, D51)

Wreckage left by destroyed units can be recycled by a builder (CEV or jackknife): right-click a wreck with the
builder selected, it drives there and recycles it, the wreck is removed through the base game's
`Wreckage.Disintegrate()` (which also clears its `BattlefieldGrid` obstacle) and the Commander receives **20% of
that unit's price** (the recorded price paid for a Commander-owned unit, otherwise the definition's `value`). The
base game's automatic `WreckCollector` is parked for Commander builders so it does not send them off or consume a
wreck first. One payout per wreck. See O44 and M13.

## Preconditions: nuclear launchers (D31)

A nuclear-capable launcher is produced like any other unit, with one extra condition:

- The **depot** that dispenses it must sit inside the radius of a friendly airbase that has warheads.
- The launcher consumes its warhead cost from that airbase's stores - 2 for the base-game nuclear ballistic
  launcher, 1 for the mod-added hypersonic nuclear missile launcher.
- No warheads in range, no launcher.

Base-game support for this: warheads live in `WarheadStorage` buildings attached to an `Airbase`
(`Airbase.GetWarheads()` / `RemoveWarheads(n)`), the faction total is `FactionHQ.GetWarheadStockpile()`, and the
base game already puts the same "inside the airbase radius" rule on loading nuclear rounds. See
[05-basegame-reference.md](05-basegame-reference.md#warheads-and-nuclear-launchers).

## SAM sites and other ground assets (D15)

Change from the previous draft: SAM sites are **not** assembled on the spot by jackknifes.

- A SAM site is produced as a unit by a factory, taken out of the reserve at a depot and driven to its position
  under its own power, like any other ground unit.
- The Jackknife's build role is limited to emplacements (`Emplacement1_23mm`-style) and hull-down fortifications
  (`HullDown2`-style), which exist in the base game's mission assets.
- Ammunition resupply for those sites is ground logistics (D8), not aircraft.
- Consequence for code: the current `SamSites/` analyzer/construction system is deleted, not reduced (D33). See
  [06-code-impact-map.md](06-code-impact-map.md).

## Ownership tracking

Produced units must be distinguishable from mission-placed units for the rest of the session:

- `CommanderOwnedUnits : HashSet<PersistentID>` - filled on reserve spawn, starting-force spawn, or ship launch;
  pruned on death, disband or session reset.
- `CommanderFactories : HashSet<PersistentID>` - buildings the Commander paid for, so `Factory.Produce` can be
  intercepted only for those (and only for Commander factories; mission factories are intercepted per D10 while
  tasked).
- `CommanderTaskedFactories : Dictionary<PersistentID, ProductionOrder>` - mission factories the Commander took
  over, with the product and the price paid per unit.
- All of it is server state, synced to the owning client (D2), and reset with the scene like the other services.

## UI surface (replaces today's depot & naval menus)

- **Construction list**: factory + product selection, placement, cost.
- **Production panel** (per selected factory): its single product, cost, time, progress, produce button.
- **Depot panel** (per selected depot): reserve contents, spawn buttons, rally point, queue, and the disband /
  recycle action.
- **Reserve summary**: units waiting (n/20), field units (n/150), buildings (n/100).
- **Commander cash readout** and **cash-flow feed** (D21) in the top bar, where `FACTION FUNDS` is shown today.

No purchase button anywhere should exist that spawns a unit and charges money in the same click.
