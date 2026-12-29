# 05 - Base-game reference (Nuclear Option 0.35.4)

Facts verified from the installed assemblies and assets: `Assembly-CSharp.dll` read with the repository's
`tools/AssemblyInspector` (Cecil metadata + IL), the decompiled 0.35.4 source, and the game's own
`resources.assets` strings for prefab names. The mod targets Nuclear Option 0.35.4 and compiles and runs
against the installed 0.35.4 build. This is the substrate the design depends on, written down so it does
not have to be re-derived.

## Money

### `FactionHQ.factionFunds`

- Server-authoritative float. `AddFunds(float)`, `SetFunds(float)`, `AddBonusFunds(float)`.
- Its designed purpose is the **join allowance**: `FactionHQ.AddPlayer` pays `playerJoinAllowance` out of
  `factionFunds` into the joining player's `Player.Allocation`.
- That is why the Commander must not treat it as a war chest (D1).

### `DistributeFunds` (every 30 s)

Started in `FactionHQ.ServerSetup` as `StartSlowUpdateDelayed(this, 30f, DistributeFunds)`. Effective logic:

```
excess    = max(0, factionFunds - excessFundsThreshold) * clamp01(excessFundsDistributePercent)
total     = bonusIncome + (regularIncome + excess) * factionPlayers.Count * 0.5
if (total <= 0) return
total     = min(total, factionFunds)
perPlayer = total / max(1, factionPlayers.Count)
foreach player in GetPlayers(false): player.AddAllocation(perPlayer)
AddFunds(-total)
bonusIncome = 0
```

Relevant fields: `regularIncome`, `excessFundsThreshold`, `excessFundsDistributePercent`, `bonusIncome`,
`killReward`, `playerTaxRate`, `playerJoinAllowance`, `reserveVehicles`.

### `Player` wallet

- `Player.Allocation` float with `AddAllocation(float)` / `SetAllocation(float)`; both throw unless the caller
  is the server (`[Server]` guard). It is the personal wallet used for airframes, fuel and weapons.
- `Player.HQ` links the player to a `FactionHQ`.
- `Player.PlayerScore` / `AddScore` is the player's own score, kept separate from the Commander score (D18).

### Kill rewards

`Unit.ReportKilled(KillCause)` (server side):

```
hq = persistentUnit.GetHQ()
total = sum(damageCredit values)
foreach (attackerId, credit) in damageCredit:
    share = credit / total
    if share < 0.01: continue
    attackerHQ = attackerPersistentUnit.GetHQ()
    if attackerHQ == null || attackerHQ == hq: continue
    rewardScore = sqrt(definition.value) * share
    funds       = rewardScore * attackerHQ.killReward
    attackerHQ.AddScore(rewardScore)
    attackerHQ.AddFunds(funds * attackerHQ.playerTaxRate)
    if attackerPersistentUnit.player != null:
        attackerHQ.RewardPlayer(player, target, funds, rewardScore, RewardType.Kill)
```

and `FactionHQ.RewardPlayer(player, target, rewardAllocation, rewardScore, missionType)`:

```
player.AddAllocation(rewardAllocation * (1 - playerTaxRate))
player.AddScore(rewardScore)
# plus a credit message and sortie score on the player's aircraft
```

`FactionHQ.ReportKillAction(player, target, factor)` is the direct-player variant:

```
value       = target.definition.value + target.GetAmmoValue().Current
              + (rearmer != null ? rearmer.Capacity / 1000 : 0)
rewardScore = factor * sqrt(value)
rewardFunds = killReward * factor * sqrt(value)
RewardPlayer(player, target, rewardFunds, rewardScore, RewardType.Kill)
```

Attribution is by **damage share** against a `PersistentID`, which is what makes D5 implementable as an
ownership filter on the same numbers. Note the base flow pays the faction (`AddFunds`) and the player
(`RewardPlayer`), so suppressing those two for Commander kills is part of the patch, not just adding a wallet
credit.

## Production

### `Factory` component

- `NetworkBehaviour` on a `Building`'s `attachedUnit`.
- Fields: `attachedUnit`, `productionUnit` (synced `UnitDefinition`), `productionInterval` (synced float,
  **default 900 s**), `lastProductionTime`, `factoryType`
  (`None=0, Vehicles=1, Aircraft=2, Ships=3, Missiles=4, Nukes=5`), `isProducing`, `cumulatedProduction`.
- `SetFactory(SavedBuilding.FactoryOptions)` -> `ChangeProductionType(productionType)` +
  `ChangeProductionTime(productionTime)` + `StartSlowUpdateDelayed(this, 1f, Produce)`.
- `ChangeProductionType(string name)` resolves the name through `Encyclopedia.Lookup`, which the game keys by
  `IHasJsonKey.JsonKey` - the same string a mission JSON uses as `"type"` (`6x6_1_AA`, `factory_large`, `HLT-E`).
  That key (not the display name) is what belongs on the wire and in a savegame:
  - `VehicleDefinition` -> `factoryType = Vehicles`
  - `AircraftDefinition` -> `factoryType = Aircraft`
  - unknown name + `"Nuclear Warhead"` -> `factoryType = Nukes`, no production unit
  - otherwise -> `factoryType = None`, production unit cleared, `isProducing = false`
  - sets `productionUnit`, `isProducing = true`, resets `cumulatedProduction`, stamps `lastProductionTime`.
  - Note: a `ShipDefinition` is neither a `VehicleDefinition` nor an `AircraftDefinition`, so it is assigned as
    `productionUnit` but leaves `factoryType` unchanged.
- `Produce()` runs once per second: `cumulatedProduction += 1`; on reaching `productionInterval` it resets and:
  - `factoryType != None && productionUnit != null` -> `hq.AddSupplyUnit(productionUnit, 1)`
  - `factoryType == Nukes` -> `hq.AddWarheadStockpile(1)`
- `Produce` needs no crew, power or ammunition input; only a live `attachedUnit` with a `NetworkHQ`.

### Factory prefabs in the game assets

- `factory_tall` (Vertical Factory) and `factory_large` (Large Factory) exist as prefabs and appear in mission
  JSON with `factoryOptions { productionType, productionTime }` (D6). Which one can produce what is still an
  in-game inventory item.
- `FactoryType.Ships` is declared in the enum but **never used anywhere** in the base game, and no shipyard
  prefab was found in the assets. Naval production is therefore mod-owned (D9).

### Faction reserve (`VehicleSupply` / `AircraftSupply`)

- `FactionHQ.ModifyUnitSupply(UnitDefinition, int)` writes the shared faction stockpile:
  - `AircraftDefinition` -> `AircraftSupply`
  - `VehicleDefinition` -> `VehicleSupply`
  - anything else (**including `ShipDefinition`**) -> throws `ArgumentException`
- `AddSupplyUnit(UnitDefinition, int)` is the server-side wrapper with extra reserve/notification handling for
  aircraft. `GetUnitSupply(UnitDefinition)` reads the count.
- `FactionHQ.DeployUnits` (every 5 s) calls `DeployVehicles`, which for each definition with
  `count > reserveVehicles` walks the faction's sorted depots and spawns one unit at the first non-disabled
  depot via `VehicleDepot.TrySpawnVehicle`, then decrements the supply by one.
- So today any factory output automatically appears at a depot once it exceeds `reserveVehicles`: this is the
  exact shortcut the redesign removes for Commander depots.

### `VehicleDepot`

- `TrySpawnVehicle(VehicleDefinition)` checks `Disabled` and `spawnCooldown` since `lastSpawnedTime`, then
  `Spawner.SpawnVehicle(prefab, spawnTransform + spawnOffset, rotation, zero velocity, hq, ...)` and moves the
  vehicle out of the depot (`MoveVehicleFromDepot`, `MoveFromDepot`).
- It does **not** check stock or money: the caller is responsible for both.
- `Repair()` exists on the depot (relevant for the recycle/disband flow).

### `Spawner` (network scene singleton)

Relevant entry points:

- `SpawnVehicle(prefab, position, rotation, velocity, hq, uniqueName, skill, holdPosition, player)`
- `SpawnShip(prefab, position, rotation, hq, uniqueName, skill, holdPosition)`
- `SpawnBuilding(prefab, position, rotation, hq, airbase, uniqueName, capturable, SavedBuilding.FactoryOptions)`
- `SpawnFromUnitDefinitionInEditor(definition, position, rotation, hq, uniqueName)` (already used by the mod's
  SAM site construction)
- All server-side. `SpawnAircraft`, `SpawnMissile`, `SpawnContainer` are out of scope after the pivot.

## Water, ship placement and the sea-lane network

Verified in the 0.35.4 assemblies and asset data:

- **The water surface is the global plane `y = 0`** (`Datum.SeaLevel`, `Datum.WaterPlane()` is a plane at
  `Datum.origin`; `Datum.LocalSeaY` is that height in local space).
- **A ship's pivot floats `UnitDefinition.spawnOffset.y` above the waterline**, not on it. Read from the ship
  definitions in `resources.assets`: Corvette 7.5 m, Frigate 6.0 m, Destroyer 7.1 m, small carrier 6.0 m, fleet
  carriers 5.5 m, landing craft 3.0 m, patrol boat 2.5 m. Both `VehicleDepot.TrySpawnVehicle` and
  `EncyclopediaBrowser.SpawnUnit` add `spawnOffset.y` to the global spawn position, and `Ship.CheckShipBuoyancy`
  disables and kills a ship whose pivot is more than `spawnOffset.y` below the surface - so spawning at `y = 0`
  puts the hull under water and buoyancy throws it out of the sea.
- **`Ship.CheckShipBuoyancy`** also kills a ship that is rolled/pitched past `up.y < 0.7` or `forward.y > 0.25`.
- **`LevelInfo.seaLanes` is a `RoadNetwork` used by `ShipAI.SetDestination` / `PathfindingAgent`** as the NPC ship
  navigation graph. It is not a spawning surface: its waypoints include inland channels and points outside the
  map's own bounds (level 6: 604 waypoints for an 81920 m map, 291 of them inland and some 1.4 km outside the
  border; sea-lane waypoint heights also run from 0.1 m to 131.8 m). Use it to snap a destination to navigable
  water, not to choose where a ship appears.
- **`MapSettings.MapSize`** is the full map extent, so global coordinates span `±MapSize / 2`. The shipped maps
  are 2589², 81920², 163840x81920 and 163840²; the last of those has an empty sea-lane network.

## Ground logistics

- **Ammo trucks are base-game logistics**: `Rearmer` (with `Capacity`, `Range`, `attachedUnit`) plus
  `RearmVehicleAI` (states `LeaveDepot`, `Wait`, `DrivingToRestock`, `ReloadingFromRearmer`,
  `DrivingRearmMission`) and `FactionHQ.RearmMissionController`, which matches a rearm request to the nearest
  available `Rearmer` within a computed range and assigns the vehicle AI.
- **Fuel**: `Refueler` / `IRefuelable` / `FuelTank` components exist; `FactionHQ.ReportRefuelAction` reports
  refuel rewards.
- **Repair**: `Repairer` on a unit periodically finds a unit needing repair within its radius through
  `FactionHQ.TryGetUnitNeedingRepair` and drives to it (`IRepairable.RepairPosition`).
- **Repair/engineering vehicles** in this mod's scope: `UGVDozer1` (Jackknife), `HLT-E` (HLT CEV), optional modded
  `Aryx_HeavyCEV` (D8).
- **Truck families**: `HLT-M`/`Truck2-M` (ammo), `HLT-FT`/`Truck2-FT` (fuel), `HLT-L`/`Truck2-L` (flatbed),
  `HLT-T`/`Truck2-T` (tractor). There is no base-game trailer pulling; the mod already implements trailer
  relocation (`CommanderMobileEmplacementService`).
- **Earthworks**: the assets contain `Emplacement1_23mm`-style emplacements and a `HullDown2` / `hullDown`-style
  hull-down object, which is the Jackknife's build role under D15.

## Wreckage and wreck collection

- **`Wreckage`** (`MonoBehaviour`) is a wrecked vehicle: it adds itself to `MissionManager.listWrecks` in `Start` and
  is indexed by `BattlefieldGrid.GetWrecksInRangeEnumerable(pos, range)`. It carries only `mass` and `debrisRB` (no
  unit id or price). `Wreckage.Disintegrate()` destroys its colliders, removes its `BattlefieldGrid` obstacle and its
  `MissionManager.listWrecks` entry, spawns the `GameAssets.vehicleWreckDestroyed` puff for 10 s and destroys the
  object after 1 s. `MissionManager.wrecksDecayTime` / `wrecksMaxNumber` can also despawn wrecks over time.
- **Spawning**: `GroundVehicle.SpawnWreckage()` instantiates the vehicle's `wreckage` prefab at its position and
  registers a grid `Obstacle`; `GroundVehicle.WreckAndRemove` calls it 5 s after the unit is disabled. Building
  collapses also spawn wreckage.
- **`WreckCollector`** is the base game's automatic collector component: it searches within 1000 m (`FindWreck`),
  drives the attached unit to a wreck, collects it (`CollectWreck`, +1000 kg on the carrier) and disintegrates it,
  then returns to the nearest `VehicleDepot` and calls `RewardWreckCollection` - 0.1 per wreck of **faction score**
  via `FactionHQ.AddScore`, not money. It is a per-unit component, started in `WreckCollector_OnInitialize`.

## Warheads and nuclear launchers

- A faction's warhead total is `FactionHQ.GetWarheadStockpile()` / `AddWarheadStockpile(n)` with
  `warheadsInitial` and `warheadsReserve` (the base game reserves a floor for aircraft).
- Warheads physically live in `WarheadStorage` buildings (`number`, `IsFunctional()`), attached to an `Airbase`
  through `Airbase.AddStorage`/`stores`, with `Airbase.GetWarheads()` and `RemoveWarheads(n)`.
- The base game already gates nuclear rounds on being inside an airbase radius: `Rearmer` loads nuclear rounds only
  when `TryGetNearestAirbase(...)` is inside `nearestAirbase.GetRadius()` and `nearestAirbase.GetWarheads() > 0`,
  and then calls `RemoveWarheads(n)`. `WeaponChecker.MountAllowedNuclear` does the same for aircraft loadouts.
- `Factory` with `factoryType == Nukes` adds one warhead to the faction stockpile per interval; the game's
  warhead production building is `enrichmentPlant1` (a `refinery_main` prefab also exists in the assets).
- This is the mechanism behind D31 (nuclear launchers need a depot inside an airbase radius with warheads).

### What a kill actually pays (as implemented in M2)

`FactionHQ.AddFunds(x)` is a plain `factionFunds += x`, so an unwanted payout can be taken back exactly.
`FactionHQ.AddScore(x)` is `SetScore(factionScore + x)`, and `SetScore` calls `CheckEscalation`, which raises
`MissionManager.currentEscalation` whenever the score rises and **never lowers it** - escalation is monotone.
So a kill's score contribution cannot be reversed, which is why the Commander redirect keeps the faction's
war-effort score and redirects only the money.

## Timing summary

| Loop | Interval | Source |
| --- | --- | --- |
| Factory production tick | 1 s | `Factory.SetFactory` |
| Faction vehicle auto-deploy | 5 s | `FactionHQ.ServerSetup` -> `DeployUnits` |
| Faction income distribution | 30 s | `FactionHQ.ServerSetup` -> `DistributeFunds` |

## UI helpers worth reusing

- `MessageFeed` - the base game's scrolling message widget (queue of lines with an expiry, drawn into a
  `TMP_Text`), used for credit/kill messages. This is the reference for the Commander cash-flow feed (D21).
- `MessageManager.TargetCreditMessage(...)` - how the base game tells a player about a kill credit.

## Mod message pattern (needed for D2)

`nocampaign` (`/home/rafael/Documents/dotnet/nocampaign`) implements the working pattern for a mod that must sync
its own state:

- **Discovery**: the server registers a chat command through `ChatCommands.RegisterServerCommand`; the game syncs
  the server's command descriptors to all clients, so a client seeing it knows the server runs the mod.
- **Handshake**: a modded client sends a small hello message over Mirage (`CommanderHelloMessage`); only peers
  that announced themselves are ever sent custom messages. Sending an unregistered message id to a vanilla client
  makes Mirage charge error points and eventually disconnect them.
- **Messages**: plain structs with writer/reader delegates installed on `Writer<T>` / `Reader<T>`, registered with
  `MessagePacker.RegisterMessage<T>()`; the id is a 16-bit hash of the type's full name, so a collision must be
  caught and the feature disabled for the session rather than crashing.

## Save/load (needed for D20)

`nocampaign` saves a running mission as:

```
<persistentDataPath>/Missions/Savegame - <Mission Name> - <timestamp>/
    Savegame - <Mission Name> - <timestamp>.json   # mission snapshot
    meta.json                                      # game User mission metadata
    savegame_state.json                            # runtime state
```

`SaveGameState` (version 1) holds environment, factions (funds, supplies, restrictions, income settings), airbases,
units (keyed by `UniqueName`, including a `FactoryState` for buildings), objectives and players. It has **no
extension point for other mods' state** yet; D34 settles that the extension point is added to `nocampaign`.

## Open verification items

These need an in-game check (cannot be read from metadata alone):

1. Which `UnitDefinition` prefabs carry a `Factory` component, their `factoryType`, default `productionUnit`,
   default `productionInterval`, and their footprint (for placement rules).
2. Whether `factory_tall` / `factory_large` can be spawned mid-mission with `Spawner.SpawnBuilding` and function
   (nav mesh, depot attachment, airbase reference requirements).
3. Whether every naval map has deep water along some part of its border (the mod's sea spawn point is
   sampled from the map border itself; the sea-lane network is only used to snap the rally point).
4. What the `Emplacement1_23mm` / `HullDown2` assets actually are in gameplay terms (buildable by a jackknife? or
   only mission-placed?), since D15 makes them the jackknife's job.
