# 04 - Aircraft exclusion and its consequences

**DECIDED** (D17) - The Commander has no control over aircraft, but he can see them.

Decisions referenced here are recorded in [07-decisions.md](07-decisions.md).

## Features that must be removed outright

| Feature | Where it lives | Reason |
| --- | --- | --- |
| Air Command (all mission types: Air Superiority, AWACS/Jammer, CAS, ARAD, Strike) | `AirCommand/` (service, UI, loadout builder, map overlay, patches) | Aircraft tasking, order editing, aircraft purchases and refunds |
| Supply helicopter missions | `Supply/CommanderSupplyHeliService.cs`, `CommanderSupplyHeliMission.cs`, `CommanderSupplyHeliCatalog.cs`, `CommanderSupplyHeliPatches.cs`, `CommanderSupplyHeliUi.cs` | Dispatches an aircraft as a delivery mechanism |
| Supply demand service | `Supply/CommanderSupplyDemandService.cs` | Exists only to feed the supply helicopter |
| Naval supply via UH-90K | `Supply/CommanderNavalSupply.cs` | Buys and dispatches a helicopter to rearm a ship |
| SAM site ammunition delivery by aircraft | `Supply/CommanderSamSiteSupply.cs` | Uses cargo aircraft to deliver ammunition |
| Aircraft radar toggles / coverage | `Units/CommanderRadarService.cs` aircraft branches | Aircraft are out of the Commander's chain of command |
| Aircraft orders from selection/markers | `Core/CommanderGameAccess.cs` (`IsCommanderMarkerUnit` includes `Aircraft`), selection and move services | The Commander must not be able to give orders to aircraft |
| Aircraft purchases in any flow | naval purchase / depot paths that buy airframes | Replaced by the economy in [02-economy.md](02-economy.md) |

Removal must also drop the associated settings (`[Air Command]` section, air cooldowns, supply helicopter
settings, air-related keybinds) and the corresponding overlay tabs, otherwise the UI keeps dead entry points.

## What replaces the removed features

### Resupply is ground logistics (D8)

The Commander resupplies with the base game's own trucks: ammo `HLT-M` / `Truck2-M`, fuel `HLT-FT` / `Truck2-FT`,
flatbed `HLT-L` / `Truck2-L`, tractor `HLT-T` / `Truck2-T`. Useful finding: the base game already gives ammo
trucks a `Rearmer` plus `RearmVehicleAI` and dispatches them through `FactionHQ.RearmMissionController` to units
that request a rearm within range - so the Commander produces, owns and tasks those trucks, and the base game
does the driving. See [05-basegame-reference.md](05-basegame-reference.md#ground-logistics).

### SAM sites become produced units (D15)

The current SAM site construction system (jackknifes assembling a site) is superseded: a SAM site is produced by
a factory and driven to the area. The Jackknife's build role is reduced to emplacements
(`Emplacement1_23mm`-style) and hull-down fortifications (`HullDown2`-style). The analyzer and site layout system goes with it, and D33 settles the scope: delete
aggressively. See [03-production.md](03-production.md#sam-sites-and-other-ground-assets-d15).

### Airbases and helipads later (D14)

Building an airbase or a helipad is faction *infrastructure* the base game AI also uses; it is not aircraft
command and does not conflict with the exclusion. It stays on the "later" list.

## What the Commander still sees (D17)

Seeing is not commanding. Kept:

- Base-game radar and tracking data, fog-of-war decay, the base game's own aircraft markers.
- Ground radar coverage overlays (from the Commander's own ground radars only).

Not kept: any Command-side selection, ordering, pinning, tasking, or purchase path for aircraft.

## Commander mode entry rule

`CommanderModeController.IsPlayerInOperationalAircraft` already disables Commander mode while the player is in
an aircraft. This stays: the player either flies or commands, never both.

## Removal checklist (done in M6)

- [x] Delete `AirCommand/` in full.
- [x] Delete the supply helicopter services, UI, catalog, patches and demand service.
- [x] Delete `Supply/CommanderNavalSupply.cs` and `Supply/CommanderSamSiteSupply.cs`.
- [x] Delete `Terrain/CommanderTerrainFlightPlanner.cs` (only used by the supply helicopter).
- [x] Strip `Aircraft` from `IsCommanderMarkerUnit`, selection and move services.
- [x] Strip aircraft branches from `CommanderRadarService`.
- [x] Remove air and supply sections from `CommanderSettings` and their UI toggles.
- [x] Remove the air and supply panels from `CommanderOverlayUi` (the naval panel stays until M7 turns it into the
      shipyard panel).

Aircraft are no longer in the Commander's selectable set at all, which is how "visible but not commandable" is
implemented: what the player sees of the air picture is the base game's own markers and intel.
