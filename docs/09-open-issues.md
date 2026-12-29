# 09 - Open issues (owner reports, not yet fixed)

Owner reports collected after **M11-B** (ATTACK `Q`, FIRE POS `T`, MOVE FAST `F` delivered), plus the
cross-check of [ui/wargame-commands.md](ui/wargame-commands.md) against the code (the "Schema cross-check" section
below and O8-O13). Each entry is the report, what the behaviour should be, where the code is today and what was
already verified in the 0.35.4 assembly, so the work does not have to re-derive it.

Status markers: **OPEN** - reported, not started. **SPIKE** - one probe answers the design question first.
The design questions these reports raised are answered in D41 ([07-decisions.md](07-decisions.md)); each issue is
scheduled in one of the M11 remaining slices of [08-implementation-plan.md](08-implementation-plan.md).

| # | Report | Area | Status |
| --- | --- | --- | --- |
| O1 | Remove the `ROAD ON` / `ROAD OFF` cell: the transport mode is implicit in the order (normal move = across country, MOVE FAST = roads) | command card, direct path | **FIXED** (M11-F) |
| O2 | Command card needs a second row below the 3x3 grid; `BUILD` lives there when a builder is selected | HUD layout, command card | **FIXED** (M11-G; revised after play-testing: a disbanding unit takes orders, the cell reads `CANCEL`) |
| O3 | FIRE POS is broken: the unit drives there and never fires; the "wheel sizes the circle" claim must go (the wheel is zoom and a size change is not supported) | order queue, target mode | **FIXED** (M11-F for the wheel, label and fixed radius; M11-K for the firing, together with M11-J) |
| O4 | New order **FAST ATTACK**: fast move (prefers roads) that stops and engages when an enemy is detected | order queue, console | **FIXED** (M11-H, `R`) |
| O5 | ATTACK move is broken: tanks clearly engaging an enemy do not stop; they must stop and hold while engaged and resume when clear | order queue | **FIXED** (M11-F) |
| O6 | Clicking an enemy issues a move order instead of an "Attack enemy" order | input, order queue | **FIXED** (M11-C) |
| O7 | The base-game AI commander takes over Commander-built artillery and makes it auto-fire; it should only fire on a player attack order | AI suppression | **FIXED** (M11-J, spike answered from the 0.35.4 sources) |
| O8 | **REVERSE `G`** (advanced order: back toward the point keeping the hull facing forward) is not implemented at all | order queue, steering | **SPIKE ANSWERED** (M11-H): no reverse steering exists in the base game, so REVERSE drives to the point with a documented limitation |
| O9 | The card marks ATTACK with `O` in game; the schema (and the code) says `Q` | command card rendering | **FIXED** (M11-G, hotkey corner badge) |
| O10 | Right-clicking the **tactical map** does not issue a move order (schema: "right click on ground or minimap = move") | map input | **FIXED** (M11-C) |
| O11 | Camera contract: arrows do not pan, middle-drag pans instead of rotating, no hover-unit-follow zoom, `Space` centres the selection instead of jumping to the last flare or unit loss | camera, input | **FIXED** (M11-C for the camera, M11-E for the `Space` jump) |
| O12 | Unit information panel `I` (full data sheet, colour bands) is not implemented | UI (M11-D) | **FIXED** (M11-D, game data only) |
| O13 | Flares are not implemented: four types, buttons under the map, smoke + map marker, message and audio alert | UI (M11-E) | **FIXED** (M11-E, protocol 14) |
| O14 | A builder that is assigned to a build order refuses every player order: one stuck on terrain could never be pulled off (the build order owns it forever) | order queue, build orders | **FIXED** (M11-L) |
| O15 | The mod throws a `NullReferenceException` every tick (`CommanderBuildOrderService.AssignWaitingOrdersFor` -> `Component.get_transform`; 1105 in one session log) | build orders, server tick | **FIXED** (M11-M: the builder scratch list was never cleared) |
| O16 | The mod throws a `NullReferenceException` on a mission end / scene change (`CommanderSelectionService.DeselectAll` -> `MapIcon.HighlightIcon` -> `Graphic.set_color`) | selection, map icons | **FIXED** (M11-M: guarded icon calls) |
| O17 | The builder CEV does not follow orders and does not build; right-clicking a planned building should be a build command the builder follows | build orders, input, repair | **FIXED** (M11-M) |
| O18 | Repair should be switchable **off** for a builder so it only builds and never drives off to repair | command card, repair | **FIXED** (M11-M: `REPAIR: PRIORITY / NEAREST / OFF`) |
| O19 | FIRE POS artillery keeps resolving a flat line of fire; artillery should lob the shell over terrain (45 degrees of gun elevation or more) when it can | artillery aim | **FIXED** (M11-M: lobbed `AimSolver` aim at 45 degrees or more) |
| O20 | A builder sometimes gets confused, spins in place inside the building zone and does not drive out and start building | build orders, steering | **FIXED** (M11-N: direct travel, stable exit point, hull turned toward the target) |
| O21 | Add the Munitions Depot, Munitions Bunker and Vehicle Depot as buildable structures; the munitions stores should start with max ammo when built | build menu, construction | **FIXED** (M11-O: `ammoDump`, `ammunitionBunker`, `VehicleDepot1`; stores filled on spawn) |
| O22 | Add a "front" indicator for the building to aid placing things with exits like the vehicle depot | placement ghost | **FIXED** (M11-P: FRONT / FRONT EXIT arrow on the footprint) |
| O23 | In the mission "Cold Front" the GUI shows no command panel and no bottom panel | feature gate | **FIXED** (M11-Q: the mission-name allowlist is gone, every mission gets the full HUD) |
| O24 | M8 resupply should have a switch like the repair: all units / only the Commander's units / off (manual only) | resupply, command card | **FIXED** (M8: `RESUPPLY: ALL / COMMANDER / OFF` cell on a logistics unit, gates the auto-dispatch) |
| O25 | The Shard Class Corvette gave no cash back on disband | disband refund | **FIXED** (M8: the debug `StartingReserve` seed priced units at 0, so the refund was 0; seeded units now carry their normal production price, plus a recycle log line) |
| O26 | The FRONT placement indicator should keep the arrow but drop the FRONT text | placement ghost | **FIXED** (M11-P revision: text tag removed, arrow only) |
| O27 | Own factories must be clickable to switch production on or off, else a built factory fills the reserve forever | selection, command card | **FIXED** (M11-R: a Commander-controlled factory is selectable and marked, so the `PAUSE` / `RESUME` cell and `P` are reachable) |
| O28 | Units brought in with the Reinforce menu should travel to the reinforcement point under a FAST ATTACK order | depot, order queue | **FIXED** (M11-S: the dispense destination is queued as FAST ATTACK, the plain destination stays as the fallback) |
| O29 | Artillery on the ATTACK command still shoots low and hits buildings instead of lobbing over them; prefer 45 degrees or more whenever possible | artillery aim | **FIXED** (M11-T: the lob elevation is solved with the game's own trajectory simulation over [45, 89] degrees, the firing cones are widened and an arrived ATTACK keeps the piece engaging) |
| O30 | Right-click with a builder on a destroyed structure should rebuild it | input, construction | **FIXED** (M11-U: the mod remembers its own lost buildings; a builder right-clicked on the ruin re-places the same structure, spot and yaw) |
| O31 | Right-click with a builder on a friendly unit should repair it slowly | input, repair | **FIXED** (M11-V: the damaged structure becomes the builder's pinned repair target and the base game's 5 s repair tick heals it) |
| O32 | The mouse schema: middle button never selects or opens menus, the wheel only scrolls and tilts with a modifier, a middle double click resets the camera to the birds-eye view, left selects, right orders | input, camera, docs | **FIXED** (M11-W: the tilt + birds-eye camera, the wheel no longer selects a unit, the base radial menu is kept shut, and the schema is documented in [ui/wargame-commands.md](ui/wargame-commands.md)) |
| O33 | The Commander camera should be more top-down, a higher angle | camera | **FIXED** (M11-W revision: the standard command perspective is 78 degrees, the tilt still goes down to 20) |
| O34 | A builder should be able to repair still-operational buildings too, like units | repair | **FIXED** (M11-V revision: the mod's own damage test decides, and the base game's repair is turned on for a prefab that never flagged itself repairable) |
| O35 | Order-panel targets react to the left mouse button instead of the right one the schema names | input, schema | **FIXED** (M12-A: right click confirms an order target, ESC cancels, the same cell/hotkey toggles the pick off; also applied to the reinforce target and the trailer RELOCATE destination) |
| O36 | The tactical map is outside the order path: right-click on the docked map never issues a move, the fullscreen map is not routed, a picked order cannot be pointed on the map, and a map right-click cannot attack an enemy icon | map, input | **FIXED** (M12-B: one map-cursor resolver fed to the pick modes, right-click routing for both maps incl. attacks on icons, the base game's map waypoints kept out) |
| O37 | Left click on a tactical-map icon does not select into the Commander selection | map, selection | **REMOVED** (M12-C shipped it, the owner asked to revert it after the play-test: selecting on the map got in the way of fast camera panning, so a map left click only moves the camera again) |
| O38 | `B` is not a global build key (card-cell hotkey only, and the card is hidden with no selection) | hotkeys | **FIXED** (M12-D: `Keybinds/BuildMenu` is a real global binding checked in the overlay tick; the cell keeps the badge) |
| O39 | The contextual row keeps three cells and silently drops the rest (DISBAND is always added before REPAIR/RESUPPLY/RELOCATE) | command card | **FIXED** (M12-D: the disabled DISBAND placeholder is gone, so REPAIR / RESUPPLY keep their slot) |
| O40 | `Space` semantics differ from the schema text (tap/hold) and the contextual hotkeys were not documented | camera, docs | **FIXED** (M12-E: the code behaviour is kept and the schema states it exactly; contextual hotkeys documented in M12-A) |
| O41 | `README.md` still advertises Air Command, Supply Heli, SAM sites, pinning, the road toggle and AI hand-back - all deleted in M6/M11 | docs | **FIXED** (M12-F: the root README was rewritten for the current mod) |
| O42 | Stale statements across the design docs (schema cross-check OPEN states, `CommanderMinimap.cs`, "LMB send", "hover + wheel follows") | docs | **FIXED** (M12-F: the cross-check table states and the stale lines in 06/08/ui docs are corrected or marked superseded) |
| O43 | Base-game mouse defaults (Rewired Map/Hold, uGUI over the HUD) not verifiable from the assemblies | verification | **VERIFY** (nothing to change in code; an in-game check with a pad/hotkey profile that binds the middle button, M12-F) |
| O49 | The middle-button double click does not reset the view (pan and rotation stay) | camera, input | **FIXED** (M12-B revision: the double click was swallowed by the rotate-drag block; it now resets yaw and pitch to the standard perspective around the centre ground point) |
| O50 | Remove selecting units on the tactical map again: it interferes with moving the camera quickly | map, selection | **FIXED** (M12-C removed: a map left click only moves the camera again; selection stays in the world and on the world markers) |
| O44 | Builder units should recycle and remove wreckage, returning 20% of the unit price to the Commander | builders, economy | **FIXED** (M13: a builder right-clicked on a wreck drives there and recycles it through the game's own `Wreckage.Disintegrate()` for 20% of the unit price) |
| O45 | Holding Shift while placing a reinforcement point should keep the reinforcement selected for rapid placement of several | quick reinforce, input | **FIXED** (M14: Shift+right click keeps the picked unit armed - ship launch points too - and the pick ends by itself when the reserve runs out) |
| O46 | REVERSE turns the vehicle right but it never gains reverse speed and stays stuck in place | order queue, steering | **FIXED** (M16-A: the job's reverse throttle/brake input is driven through `GroundVehicleFields` and the stationary kinematic latch is cleared) |
| O47 | Artillery FIRE POS still does not fire and ATTACK makes it drive into close-quarters combat (tested with the Aryx mod's Serval mortar) | order queue, artillery | **FIXED** (M16-B: indirect-fire detection by AI/turret flag/weapon data, mod fire control without the AI, and an ATTACK stand-off destination) |
| O48 | Tractors should pull trailer-like units and flatbeds load/transport container-like units, both classes from an editable YAML list; a spawned trailer/container should arrive with its hauler so the spawn point is not clogged; one extra contextual LOAD / UNLOAD cell for tractor and trailer | mobile emplacements, depots, UI | **FIXED** (M15: the YAML class catalog, class-matched haulers, paired spawns with a carry job, and the LOAD / UNLOAD cell; revised in M17/O51 to keep the payload visible and make LOAD/UNLOAD queued orders) |
| O51 | Trailer intersects the tractor and is flung by physics; the container is invisible while transported and no indicator names the payload; LOAD/UNLOAD are not shift-queueable; right-clicking an empty hauler on a matching payload should load it (fast-moving if out of reach); a loaded hauler should have an UNLOAD command clicked onto a terrain point; newly spawned/unloading tractors and flatbeds spin in place | mobile emplacements, order queue, input, UI | **FIXED** (M17: visible frozen attachment behind/on the hauler, unit-card carry note, LOAD/UNLOAD order kinds with Shift-append, direct right-click load, UNLOAD target pick onto the terrain, and the hold/self-destination spin fix) |

---

## O1 - The road toggle is gone, the order decides the transport mode

**Owner report:** "Remove the Road: On / Road: Off button, this is now handled implicitly by either normal moving
(road off) or fast moving (road on)."

**Expected:** no road cell on the command card. A plain move order drives across country; a MOVE FAST order travels by
the road network. The unit's own persistent road setting disappears with the button, so nothing has to be toggled by
hand.

**Today:** `UI/CommanderCommandCard.cs` (`BuildUnitCells`) still adds the `ROAD ON` / `ROAD OFF` cell calling
`directPathService.ToggleFocusedUnit`. `Units/CommanderDirectPathService.cs` owns the per-unit set
(`directRouteVehicles` = cut across country) and has `TrySetDirectPath` / `TryGetDirectPath` that
`CommanderOrderQueueService` uses for MOVE FAST (`pathOverrides`).

**Work:** delete the cell and the manual toggle; make the queue set the path mode **per order** - MOVE forces direct
(cross-country) and MOVE FAST forces the road network, both restored when the order finishes (the override plumbing
already exists). Also revisit the selection card's `road auto/blocked` readout, which describes the removed setting.

**Fixed in M11-F:** the cell, its tooltip and `ToggleFocusedUnit` are deleted; the queue sets the mode per order
(MOVE FAST = road network, every other ground order = across country) and clears it when the entry ends, so the
`pathOverrides` map and the "remember what the unit had" restore are gone. The selection card now reads the head
order's transport mode from the synced kind (`ORDER  MOVE FAST  |  roads`).

## O2 - A second command-card row, for BUILD

**Owner report:** "Add another line for command cards below and add the build command there if a builder is
selected."

**Expected:** the 3x3 grid stays the unit/orders grid; a second row below it carries contextual commands, with `BUILD`
there while a CEV or jackknife is selected (instead of sitting inside the 3x3 grid).

**Decided (D41):** the card becomes **3 wide by 4 tall** (twelve slots) and the fourth row holds **three contextual
commands** of the selection: `BUILD` (a builder), `RADAR ON/OFF` (a radar-equipped unit) and one merged
`DISBAND`/`DEL` button (one click = disband drive, a fast second click = destroy after a 5 s grace period; another
order or another click cancels it). `REPAIR: NEAREST` and `RELOCATE` take a free row slot when the selection offers
them.

**Fixed in M11-G:** the card is 300 px wide with the 150 px 3x3 grid unchanged and a 44 px contextual row under it
(`CommandCardGrid` + `CommandCardContextRow` in `CommanderHudLayout`); the row holds three cells in the order BUILD,
RADAR ON/OFF, DISBAND/DEL, then REPAIR: NEAREST and RELOCATE. `B` and `C` still work from the row (the grid is
checked first). The merged cell disbands on one click, destroys after a 5 s grace on a double click, and reads
`CANCEL` while the disband drive or the destroy grace runs (the cell reads `DISBAND / 2x DEL` when idle, and the
synced pending-removal entry tells the two apart; protocol 12), and the old client-side `DEL` path
(`DeleteSelectedUnits`) is deleted. **Revision after play-testing:** a disbanding unit now takes any new order (the
disband is cancelled instead of the order being refused) and STOP cancels a disband drive too.

**Today:** `UI/CommanderHudLayout.cs` computes one `CommandCard` rect (`CommandCardHeight = 150`), the group strip is
placed above it (`GroupCard`) and `ContainsScreenPoint` blocks the HUD. `UI/CommanderCommandCard.cs` draws exactly
`Columns * Rows` (3x3) cells and adds `BUILD` as a normal cell in `BuildUnitCells`.

**Work:** add a second-row rect to `CommanderHudLayout` (and grow the blocked area + move the group strip up), draw
the row in `CommanderCommandCard`, move the `BUILD` cell there (keep its `B` hotkey and the "selected/open" state).
Decide whether the row always exists (empty when there is nothing contextual) - the owner's wording ("add another
line ... and add the build command there if a builder is selected") reads as: the row exists, contents are
contextual.

## O3 - FIRE POS does not fire (and the radius is not a wheel thing)

**Owner report:** "Fire position seems bugged, the unit just drives there and never fires, it also states wheel for
size but wheel is already used for zooming and a size change is not supported."

**Expected:** the designated area is a **barrage target**: the unit shelling it, not just parking in it. The radius is
not user-sized from the mouse wheel.

**Today (fixed in M11-K):** the FIRE POS area is a barrage target - the unit shells the nearest enemy the faction
has observed inside its 80 m circle. Before M11-K it was only the hold-and-engage fallback
(`Net/CommanderState.cs` `CommanderOrderKind.FirePos`, `Core/CommanderOrderQueueService.cs` `ApplyArrival`): it
parked in the circle and, because a Commander-built artillery piece's base-game AI left its turrets stowed, never
fired at all. `Core/CommanderOrderTargetService.cs` sized the area with the mouse wheel and its ghost label said
`WHEEL size` (removed in M11-F).

**Wheel and label fixed in M11-F:** the area is a fixed 80 m - no wheel handling, no `WHEEL size` label, and the
card tooltip says so.

**Firing half fixed in M11-K** (`Core/CommanderArtilleryService.cs`): a FIRE POS head order the unit has reached
assigns the nearest hostile unit the faction's `trackingDatabase` has observed inside the circle and inside the
piece's gun range as the station target (`WeaponStation.SetStationTargets` plus `Unit.RpcSetStationTargets`), and
clears it when the area is empty or the order ends. Manual aiming cannot be the barrage: `Turret.FixedUpdate` aims
along `manualVector` and returns **before** the firing check whenever `Turret.manual` is set, and the target search
routines bail out in manual mode too, so a manual turret never shoots. See O7 below for the full spike answer and
for the fire-discipline gate that keeps the area target from being wiped every assessment interval.

**Verified in the 0.35.4 assembly (from the M11-B spike):**

- `Turret.FixedUpdate` fires only with `target != null && !target.disabled`, through
  `WeaponStation.Fire(Unit owner, Unit target)`. With `Turret.SetManual(true)` the turret aims along
  `manualVector` (`SetVector`) but `Turret_OnDetectTarget`, `DatalinkTargetSearch` and `FireSupportTargetSearch`
  return immediately, so manual mode **stops** acquisition rather than firing.
- `WeaponStation.SetStationTargets(ReadOnlySpan<PersistentID>)` (via `Turret.SetTargetFromController(Unit)` /
  `Turret.SetTarget(PersistentID, byte)` / `Unit.RpcSetStationTargets(byte, ReadOnlySpan<PersistentID>)`) is how a
  target unit is assigned to a station/turret from the network.
- `Weapon.Fire(Unit owner, Unit target, Vector3 inheritedVelocity, WeaponStation station, GlobalPosition aimpoint)`
  and `WeaponStation.LaunchMount(Unit owner, Unit target, GlobalPosition aimpoint)` take an **aimpoint**, but
  `MissileLauncher.Fire` still spawns the missile with `target` as the target unit; `Gun.SpawnBullet` fires along
  the muzzle `forward`, so a gun only needs the turret aimed.
- The base-game mobile artillery (`MobileArtilleryAI`, states `TargetSearch`, `DestinationSearch`,
  `DrivingToDestination`, `Attack`, `Reload`, `Rearm`, started server-side in `MobileArtilleryAI_OnInitialize`) does
  **not** call `Fire` itself: it stows/unstows turrets (`GroundVehicle.StowTurrets`) and moves the vehicle, and the
  turret's own fire-support / target acquisition does the shooting.

**Spike needed:** which of these gives a real barrage at a ground point without inventing a fake target:
1. aim the turret at the point (`SetManual(true)` + `SetVector(direction)`) and call `WeaponStation.Fire(owner, null)`
   / the weapons' `Fire(owner, null, velocity, station, aimpoint)` for guns - does a gun fire with a null target?
2. or assign the nearest **detected** enemy inside the area as the station target (the above network path) so the
   normal target-driven firing does the work, with the area only choosing *which* target and *where* the unit parks.
The answer decides whether FIRE POS becomes a true barrage or stays "hold in the area and engage what is there" -
but either way the unit must end up shooting when there is something to shoot at, and the wheel claim goes.

**Work:** remove the wheel sizing (fixed radius, `CommanderState.MaxOrderAreaRadius` stays as the clamp), fix the
ghost label and the tooltip, and implement the firing part from the spike result.

## O4 - New order: FAST ATTACK

**Owner report:** "Add another command: fast-attack it works like a mix of fast move (it prefers roads to move) and
attack (when an enemy is detected the unit stops and engages)."

**Expected:** a new console order that travels by road (like MOVE FAST) and behaves like ATTACK: on detecting an
enemy it stops, holds and engages, resuming the move when the enemy is no longer a contact.

**Today:** there are four order kinds (`Net/CommanderState.cs` `CommanderOrderKind`: `Move 1, Attack 2, FirePos 3,
MoveFast 4`), the console has `STOP E`, `ATTACK Q`, `FIRE POS T`, `MOVE FAST F`, and the queue applies path
overrides (MOVE FAST) and arrival holds (ATTACK, FIRE POS).

**Work:** add `FastAttack = 5` (state enum + intent kind byte, no new wire field), add the console cell with a
hotkey (`R` is the natural free letter - the schema reserves `G` for REVERSE), give it MOVE FAST's road override
plus ATTACK's stop-and-engage behaviour (O5 is the shared mechanism), draw its marker colour/label.

**Fixed in M11-H:** `CommanderOrderKind.FastAttack = 5`, cell `FAST ATTACK` on `R`, road travel in
`ApplyTransportMode` and stop-and-engage through `IsEngagementOrder` (the M11-F mechanism), olive-gold marker and
the `FAST ATTACK  |  roads` card line; the schema table now lists it (D41).

## O5 - ATTACK must stop while engaging, then resume

**Owner report:** "Attack move seems bugged: the tanks are clearly engaging an enemy but are not stopping."

**Expected:** while an enemy is detected/engaged the unit stops and holds; when the area is clear again it resumes
to the ordered point. Today ATTACK only holds **on arrival** (`ApplyArrival` in `CommanderOrderQueueService`), so a
unit driving through a contact keeps driving and shoots on the move.

**Today:** `CommanderOrderQueueService.Tick` -> `Advance` only checks distance/timeout to the waypoint; there is no
"is the unit engaging?" test.

**Fixed in M11-F:** `CommanderGameAccess.IsEngaging` reads `WeaponStation.GetStationTarget()` and the base game's
`Unit.RecentlyFired`; an ATTACK head pauses (stop + hold) while it reports engaged, suspends the 240 s entry timeout
for the duration, and resumes to the waypoint 3 s after the last contact, getting the travel time back. The same
mechanism is what FAST ATTACK (M11-H) and the attack-an-enemy order (M11-C) reuse.

**Work:** add an engagement check per queued ATTACK (and FAST ATTACK) unit - a non-disabled target on any weapon
station (`WeaponStation.GetStationTarget()`), or `Unit.RecentlyFired` as a fallback - and when it is true stop the
unit (hold position, stop destination), remembering that the order is paused; when no target is reported for a
short grace period, resume the move to the waypoint. Must not fight the arrival hold or the queue's own
`issuingForUnitId` guard.

## O6 - Right-click an enemy is an attack order, not a move

**Owner report:** "Clicking on enemies does not issue the 'Attack enemy' order, just a move order, that is also to
fix."

**Expected:** the wargame schema's mouse order ([ui/wargame-commands.md](ui/wargame-commands.md)): RMB on the ground
= move, RMB on an enemy = attack.

**Today:** `Core/CommanderInputController.cs` `HandleSecondaryClick` only calls
`moveService.TryIssueMoveOrder(mousePosition)`; `Units/CommanderMoveService.cs` `TryIssueMoveOrder` raycasts the
world and the water plane, never a unit. `CommanderGameAccess.TryRaycastSelectableUnit` exists (the selection
path); a hostile-unit raycast is needed for this.

**Work:** on a secondary click, hit-test for a hostile unit first; if one is hit, issue an attack order naming it -
which needs a **target unit id** on the queued order (`CommanderOrderQueueEntry` and `CommanderIntentMessage` carry
kind + point + radius today, no target id). The queue can then treat that order as "attack this unit": stop and
engage it (the O5 machinery), and drop the order when the target is gone.

**Fixed in M11-C:** `CommanderOrderQueueEntry.TargetUnitId` (protocol 13) carries the target; `TryRaycastHostileUnit`
runs before the ground raycast in the secondary click; `CommanderMoveService.TryIssueAttackUnitOrder` queues the
order for the commandable ground selection. `TickTargetOrder` follows the named unit (re-issuing the destination
when it moves more than 25 m), holds the unit where it is while `IsEngaging`, resumes when the contact drops, never
times out while the target lives, and is consumed when the target dies. The synced marker position moves with the
target (re-synced past 2 m), so the ATTACK marker sits on the attacked unit for as long as it is alive and visible.

## O7 - Base-game artillery AI auto-fires Commander-built artillery

**Owner report:** "Also the standard AI commander overtakes the artillery and makes it auto shoot, prevent that, a
player commander build artillery should only fire on a player issued attack command."

**Expected:** artillery the Commander built is the Commander's: the base-game AI must not move it or make it fire on
its own; it only fires when the player gives an attack order (ATTACK, FIRE POS, FAST ATTACK or the O6 attack).

**Today (fixed in M11-J):** the base-game artillery AI is parked for Commander-owned artillery and the piece only
fires under a player's attack order. `CommanderOwnershipService` tracks ownership (used for kill rewards, caps and
colours); the artillery rule reads it through `CommanderArtilleryService`.

**Verified (0.35.4):**

- `MobileArtilleryAI` is a self-starting component on artillery prefabs (nothing in `Assembly-CSharp.dll`
  references the type externally): server-side `MobileArtilleryAI_OnInitialize` runs `StowTurrets(true)` and starts
  `TargetSearch`, from which the state machine drives the vehicle (`DestinationSearch`, `DrivingToDestination`) and
  the attack cycle (`Attack`, `Reload`, `Rearm`). `Attack` and `DriveToDestination` unstow the turrets
  (`StowTurrets(false)`), after which the turret's own fire-support target search engages what it finds.
- The firing itself is `Turret.FixedUpdate` -> `WeaponStation.Fire(attachedUnit, target)` once the turret has a
  target; the same turret targeting the FIRE POS spike uses.

**Spike answered (0.35.4 sources, not a probe - the decompiled game code answers all three):**

- **(a) `MobileArtilleryAI` on the unit is the mover**: `Awake` hooks `Unit.onInitialize`; the server-side
  `MobileArtilleryAI_OnInitialize` calls `vehicle.StowTurrets(true)` and starts `TargetSearch`. `TargetSearch` waits
  5-6 s, then goes to `Attack` when the vehicle holds position (unstowing the turrets and calling `StopImmediately`
  in its loop) or to `DestinationSearch` -> `TryFindNewDestination` -> `vehicle.ReturnToRoad(destination)`, which is
  a plain `UnitCommand.SetDestination`. `Reload` re-stows and `SeekRearm` drives to a rearmer. **No faction-level AI
  issues destinations to these vehicles** (option b is empty: the only external `UnitCommand.SetDestination` callers
  in the assembly are the unit AI components themselves, the repairer, the wreck collector, the tactical map and the
  base-game mission objectives).
- **(c) is the shooter**: the AI never calls `Fire`. With the turrets unstowed, `Turret.ChooseTarget` (fed by
  `FireSupportTargetSearch`, `DatalinkTargetSearch` or the unit's target detectors) picks a target the faction
  tracks inside the firing cone and `Turret.FixedUpdate` fires at it once `timeOnTarget > lockTime`, the station is
  ready and the target is in range. So *stowing* is why an artillery piece does not shoot and *unstowing* is what
  makes it auto-fire - which is exactly the owner's report.
- **Fixed in M11-J** (`Core/CommanderArtilleryService.cs`, `Units/CommanderArtilleryPatches.cs`): a
  `MobileArtilleryAI_OnInitialize` prefix skips the base-game start for an owned unit, and a 0.25 s server pass parks
  `MobileArtilleryAI.currentState` on a value (99) no state-machine loop matches and calls `StowTurrets(false)` - the
  pass is what actually stops the AI, because a freshly spawned unit is registered *after* the game has already
  started it. A `Turret.ChooseTarget` prefix blocks the base game's target search (and the `RpcSetStationTargets` it
  broadcasts) unless the unit's head order is an engage order (`CommanderOrderQueueService.HasEngageOrder`: ATTACK,
  FAST ATTACK or an attack on a named unit), and `Turret.SetTargetFromController` (the `FireControl` distribution
  path) is gated the same way; with no order the station targets are cleared so the piece holds fire,
  and a parked piece with no queued order holds its position. FIRE POS assigns its own area target instead (O3,
  M11-K), which is why the base game's search also stays blocked for that order.
- **Risk retired:** the turrets are never left stowed - `StowTurrets(false)` runs on the prefix path and on every
  pass - so a piece ordered to ATTACK or FIRE POS can actually shoot. Unowned base-game artillery never matches the
  ownership check and keeps behaving as the game intends.

---

## Schema cross-check - [ui/wargame-commands.md](ui/wargame-commands.md) vs the code

Owner request: "cross check with docs/ui/wargame-commands.md, several commands are either unimplemented (like G for
retreat backwards driving) or on the wrong hotkey (Attack-Move should be on Q but its marked as O ingame), add those
open points to the open issues list too."

Every item of the schema, with its state in the code today. `done` means implemented in M11-A/M11-B and built;
otherwise the open-issue number is given.

| Schema item | Input | State | Where / note |
| --- | --- | --- | --- |
| Select unit | LMB | **done** | `CommanderInputController.HandlePrimaryClick`, `CommanderSelectionService.SelectUnit` |
| Box-select | L-drag | **done** | `HandleBoxSelection` + `SelectUnitsInScreenRect` |
| Add / remove from selection | Shift+LMB | **done** (M11-A) | `SelectUnit(unit, additive)` toggles through `DynamicMap.DeselectIcon` |
| Select all of same type | Ctrl+LMB | **done** (M11-A), **screen-scoped** | `SelectUnitsOfTypeOnScreen`; the schema is ambiguous about the screen - confirm in play |
| Cycle selection by type | TAB | **done** (M11-A) | `CycleSelectionByType` |
| Create control group | Ctrl+1-0 | **done** (M11-A) | ten slots, slot 0 = key `1` ... slot 9 = key `0` |
| Recall control group | 1-0, Shift+Ctrl adds | **done** (M11-A) | `HandleControlGroups`, `AssignControlGroup(index, add)` |
| RMB ground = move | RMB | **done** | `CommanderMoveService.TryIssueMoveOrder` -> `QueueOrder` |
| **RMB on an enemy = attack** | RMB | **done** (M11-C) | `TryRaycastHostileUnit` -> target order naming the unit; the queue follows and engages it |
| **RMB on the minimap = move** | RMB on map | **done** (M11-C; docked and fullscreen map routed in M12-B, enemy icons attack) | `HandleMapSecondaryClick` projects the cursor and issues the move or attack order |
| **Right-drag = set facing** | right-drag | **done** (M11-C) | no base-game facing hook, so `CommanderFacingService` turns the hull itself |
| **Hover an enemy = line of fire** | hover | **done** (M11-C) | `CommanderLineOfFireService`: weapon range + terrain raycast, four schema states |
| ATTACK | `Q` | **done** (M11-B; behaviour fixed in M11-F, O5; target set with a right click since M12-A) | `CommanderOrderQueueService`, `CommanderOrderTargetService`; the card is labelled `Q` (O9 fixed in M11-G) |
| STOP | `E` | **done** | `StopSelectedUnits` clears the queue (M11-A) |
| FIRE POS | `T` | **done** (M11-B; firing fixed in M11-K, O3; steep arc in M11-T) | a fixed 80 m area whose nearest observed enemy becomes the barrage target |
| MOVE FAST | `F` | **done** (M11-B) | road override in `CommanderOrderQueueService.pathOverrides`; with O1 this becomes the only way to travel by road |
| **REVERSE** | `G` | **done** (M11-H; the base game has no reverse steering, so the mod backs the unit up, O8) | `CommanderReverseService` - open follow-up report O46 in M16 |
| Queue behind current orders | Shift | **done** | `CommanderIntentFlags.Append` |
| STOP clears the whole queue | - | **done** | `RequestClearOrders` |
| Camera: WASD pan | WASD | **done** | `CameraForward/Backward/Left/Right` |
| **Camera: arrows pan** | arrows | **done** (M11-C) | `CameraForwardAlt`/... default to the arrow keys and pan alongside WASD |
| Camera: wheel zoom | wheel | **done**; with the tilt modifier it tilts (M11-W, D50) | `CommanderCameraPatches` |
| **Camera: middle-drag rotates** | M2-drag | **done** (M11-C); a middle double click resets the view (M11-W, O49) | `CameraRotateDrag`; drag-pan deleted |
| ~~Camera: hover unit + wheel = follow zoom~~ | wheel over unit | **removed in M11-W (D50)** | the wheel never selects a unit; the FOLLOW cell under the map enters the follow camera |
| **Camera: Space jumps to last flare or unit loss** | Space | **done** (M11-E; exact tap/hold semantics in M12-E) | jumps to the newest alert or flare; centres the selection when nothing newer |
| **Unit information panel** | `I` | **done** (M11-D) | `CommanderUnitPanel`: weapons, platform, colour bands, game data only |
| **Flares (4 types, smoke, map marker, message, audio)** | buttons under the map | **done** (M11-E) | four buttons under the map, synced flares, map ring + world beacon, game smoke and ping |

Camera and schema: D40 says the schema supersedes a conflicting earlier binding and an existing hotkey that collides
is unbound rather than double-bound, so O11 is a decision-and-change item, not just a feature: middle-drag has to
switch from panning to rotating (dragging then needs another binding or stays on `CameraDragPan` in Settings only).

## O8 - REVERSE (`G`) is not implemented

**Owner report (cross-check):** "several commands are either unimplemented (like G for retreat backwards driving)".

**Expected (schema):** "Back toward the point while keeping the hull/front facing forward (crucial for retreating
tanks, avoids slow turning)."

**Today:** no `Reverse` order kind (`Net/CommanderState.cs` `CommanderOrderKind` has `Move, Attack, FirePos,
MoveFast`), no console cell, `G` is unbound on a unit selection (it is the depot rally key on a depot selection).
Ground steering lives in the job layer (`NuclearOption.Jobs.GroundVehicleFields`), and the M11-A spike already noted
there is **no reverse entry point** found in `GroundVehicle`/`GroundVehicleFields`.

**Spike first:** whether the job-layer steering can be driven backwards (negative throttle without the vehicle
turning) from the mod, or whether the honest fallback is a facing waypoint plus a documented limitation (the unit
turns and drives, and the hull ends up facing the direction of travel).

**Spike answered in M11-H, and the order was fixed after play-testing.** The 0.35.4 assembly has no reverse entry
point:
`GroundVehicleFields.reverseTimer` is a stuck-recovery manoeuvre (the Burst job forces `inputs.throttle = -1` and
wiggles the steering while it runs - see `GroundVehicleJob_Math1.Inputs`), steering always aims the hull at the next
waypoint (`PathfindingAgent.GetSteerpoint` called from `GroundVehicle.UpdateJobFields_Pathfinder`), and
`UnitCommand.SetDestination` carries only a point and a `playerCommand` flag. `CommanderOrderKind.Reverse = 6` is
therefore first shipped as a retreat point. **Owner report: "the reverse command still drives the unit forwards" -
so the mod now drives the hull backwards itself.** `Units/CommanderReverseService.cs` holds the unit where it is
(`SetHoldPosition(true)` + a destination of its own position, so the game's job applies no drive force) and sets the
rigidbody's velocity backwards along the hull at 10 m/s, easing off over the last 12 m, with a clamped yaw rate that
only swings the tail toward the point - the nose never turns round, which is the point of the order. It runs on the
simulating machine (`Unit.LocalSim`) from the server tick, and ends with the queue's normal arrival check. The cell
is `REVERSE` on `G` (still the depot rally key on a depot selection) with a pale blue marker. The order is real
now; a facing order (right-drag facing, M11-C) would let it use the game's own steering instead of a velocity
write.

**Work:** `CommanderOrderKind.Reverse = 6`, console cell on `G` (and decide the D40 collision question for the depot
rally key - different selection context, so double-binding across contexts is likely acceptable, but it has to be a
recorded decision), marker label/colour, arrival = facing the original direction.

## O9 - The card marks ATTACK with `O` in game

**Owner report (cross-check):** "Attack-Move should be on Q but its marked as O ingame".

**Today:** the code's ATTACK cell is `Add("ATTACK", "Q", ...)` in `UI/CommanderCommandCard.cs`
(`BuildUnitCells`) and the tooltip also says `(Q)`; the card fires cell hotkeys through
`KeyCodeFor(hotkey)`. Nothing in the mod binds `O` (`grep` for a `"O"` cell hotkey finds none).

**To verify in game:** whether the drawn corner letter is actually clipped/ambiguous (the hotkey is drawn in a
12 px `MutedLabel` in a 14 px-tall rect over the centred button text, at `HudScale` 2), or whether the letter the
owner read belongs to another cell (the STOP cell sits next to ATTACK and its letter is `E`). If the glyph is simply
hard to read, the fix is presentation (draw the hotkey in a corner badge instead of overlapping the button text).

**Fixed in M11-G:** the hotkey letter is drawn in its own 15x13 corner badge (`CommanderUiTheme.HotkeyBadge`, an
accent-on-dark bold 11 px glyph) instead of a muted label across the whole top of the cell, so `Q` on ATTACK and `E`
on STOP cannot be confused at 2x UI scale.

## O10 - Right-clicking the map does not order a move

**Expected (schema):** "Right click on ground **or minimap** = move".

**Today:** `Core/CommanderInputController.HandleSecondaryClick` handles the world only; the tactical map is skipped
by `CommanderInputController.Tick` (`tacticalMapService.ContainsScreenPoint` returns early) and the map's own
`CommanderMapClickTracker` tracks the **primary** button for camera jumps (`CommanderTacticalMapService`), naval
rally (`CommanderNavalPurchaseService`) and depot rally (`CommanderSpawnService`). So a right-click on the map does
nothing.

**Work:** in the map rect, a secondary click that is not consumed by a pick mode should project the cursor to a
ground/water point (`DynamicMap.TryGetCursorCoordinates`) and issue a `QueueOrder` for the current selection, the
same way the world click does (Shift appends). Same raycast path as O6 for an enemy icon if the map icon is hostile.

**Fixed in M11-C:** `CommanderInputController.HandleMapSecondaryClick` runs in the tactical-map rect (after the
pick modes that consume map clicks have returned) and calls `CommanderMoveService.TryIssueMapMoveOrder` with the
projected point - the same ground/water move order the world click issues, Shift appending. An enemy icon on the map
is not raycast yet: the map pixel has no unit attached, so a map right-click is always a move.

## O11 - Camera contract differs from the schema

**Expected (schema):** "WASD/arrows to pan, mouse wheel to zoom, middle-drag to rotate, and hovering a unit + wheel
zooms into a follow cam. **Space** jumps the camera to the last flare or friendly unit loss."

**Today:**
- `CameraForward/Backward/Left/Right` default to `W/A/S/D`; the arrow defaults were migrated away in the 0.35
  migration (`CommanderSettings.Initialize` `ReplaceShortcut(... UpArrow -> W ...)`), so arrows do nothing.
- Middle-drag **pans** (`CameraDragPan = Mouse2`), Ctrl+middle rotates (`CommanderCameraPatches`), Alt+middle free
  looks (`CameraFreeLook`). The schema says middle-drag **rotates**.
- There is no hover-a-unit follow zoom; the wheel always zooms the RTS camera (`CameraZoomStep`).
- `Space` is `CameraCenterFollow` (tap = centre the selection, hold = follow), not the flare/unit-loss jump - the
  jump target only exists once flares (O13) and a unit-loss feed are addressable.

**Work / decision:** per D40 the schema wins, and D41 has settled the three open choices: the arrows are **bound in
addition to** WASD (a second shortcut per direction, because `KeyboardShortcut` carries one main key), middle-drag
**rotates** and drag-pan is **deleted** rather than re-bound (keys and the screen border pan already; Alt+middle free
look does not conflict and stays), the hover-a-unit + wheel enters the existing follow camera, and `Space` becomes
the "jump to the last alert" key once flares exist - which ties O11 to O13 (the alert feed is already
`Core/CommanderAlertService.cs`). The camera half is M11-C, the `Space` half M11-E.

## O12 - Unit information panel (`I`) is not implemented (M11-D)

The schema's "Unit Information Panel": press `I` on a selected (or enemy) unit for the full data sheet (weapons with
ground/helicopter/plane ranges, accuracy, AP/HE, suppression, rate of fire, armour, strength, size, optics, road and
off-road speed, stealth, fuel, autonomy, stabiliser, year, type) with red/orange/green/blue colour bands. Nothing of
it exists; `UI/CommanderSelectionCard.cs` shows only health, ammo, category, road state and the order line.

**Decided (D41):** the panel shows **only what the unit's own game data exposes**. A field the game does not have is
not drawn - no curated table, no estimates, no invented values. The schema's list is a wish list, and the slice
spends its effort on finding out which of those fields exist at all.

## O13 - Flares are not implemented (M11-E)

The schema's four flare types (ATTACK, DEFENCE, HELP, custom message) fired from buttons under the map, popping a
smoke flare with a message on the map and audio-alerting all teammates. Nothing exists: no flare state, no map
button, no smoke prefab or network event. Also the prerequisite for the `Space` jump in O11.

**Fixed in M11-E:** `Core/CommanderFlareService.cs` (emit, display, placement, markers, audio), a flare strip under
the tactical map with the four buttons plus a message field, `CommanderFlareEntry` in the synced state (protocol
**14**), a coloured map ring and a world beacon, the base game's own `contactSmoke` prefab and `hitMarkerSound`, and
`Space` jumping the camera to the newest alert or flare (unit-lost alerts now carry the point of the loss).

## O14 - A builder on a build order refuses player orders

**Owner report:** "Player should be able to issue new commands to builder that is trying to autobuild, I had a
builder stuck on terrain refusing to take any order because it got assigned to building."

**Expected:** the player can always take a builder back. An order given to a builder that is driving to (or working
on) a site releases that build assignment: the builder obeys the player, and the site goes back to waiting for a
free builder - the money stays spent and nothing is refunded (U17), exactly like a site that never got a builder at
all.

**Today:**

- `Core/CommanderOrderQueueService.cs` `TryQueueOrders` **skips** any unit that
  `CommanderBuildOrderService.IsBuilderAssigned(unit)` (or `CommanderDisbandService.IsDisbanding`) reports as
  tasked, so the whole selection fails with "No unit in the selection can take that order."
- `Core/CommanderBuildOrderService.cs` re-issues the builder's move order every 4 s (`IssueMove` /
  `ReissueIntervalSeconds`) until it touches the footprint, so even an order that got through would be overwritten
  on the next tick - and the destination patch would read the player's destination as a foreign order and drop the
  queue.
- A builder that never reaches the site (stuck on terrain) never sets `Constructing`, so the order never completes,
  the assignment never clears, and `AssignWaitingOrders` never hands that site to another builder. The unit is
  pinned for the rest of the match.

**Work:** when a player order is queued for a unit that has a pending build order, release the assignment first
(the order's `BuilderId` goes back to 0 and it re-enters the waiting list, then `AssignWaitingOrders` picks the
closest free builder - possibly the same one again once the player's order finishes, which is fine); make
`CommanderBuildOrderService` stop re-issuing a move to a builder the player has retasked, and have the queue's
`TryClearOrders` (STOP) do the same release; add a stuck-builder timeout so a builder that has not reached the site
after a long time hands the site back to the waiting list instead of being pinned forever. No protocol change.

**Risk:** releasing on every order must not fight `CommanderBuildOrderService.Tick`, which reads the builder from
the order each tick; the release has to happen through one function both sides call
(`CommanderBuildOrderService.ReleaseBuilder(orderId)`), and the manual-assignment pin (a builder the player sent
with `BUILD HERE` stays on that site) is unchanged - this is about the *player giving that unit a different order*,
not about reassigning the site.

**Fixed in M11-L:** `TryQueueOrders` releases the assignment (`ReleaseBuilderForUnit`) instead of skipping the unit,
so any order takes the builder off the site; STOP releases the same way but pins the unit out of the automatic pick
for 20 s (`PlayerHoldSeconds`) so the next tick does not hand it straight back; `IsBuilderAvailable` also refuses a
builder that is executing a player order (`CommanderOrderQueueService.HasOrders`), so the assignment pass never
takes it back mid-order; and a builder that has not reached its site within `[Balance.Construction]
BuilderTravelTimeoutSeconds` (default 240 s, 0 disables) is released by `Tick` and the order returns to the waiting
list with its money still spent (U17).

---

## O15 - Per-tick NullReferenceException in the build-order assignment pass

**Owner report:** "Errors are thrown by the mod, check the logs."

**Log (Player.log, 1105 copies in one session):** `NullReferenceException ... at UnityEngine.Component.get_transform
... at NuclearOptionCommander.CommanderBuildOrderService.AssignWaitingOrdersFor (FactionHQ hq) [0x000fc] ...
CommanderBuildOrderService.AssignWaitingOrders ... CommanderBuildOrderService.Tick ... CommanderStateService.Tick`.

**Cause:** `CommanderConstructionService.CollectFreeBuilders(hq, into)` **appended** to the caller's list and never
cleared it. `CommanderBuildOrderService.freeBuilderScratch` is a static list, so it kept every builder it had ever
collected; once one of them was destroyed, `freeBuilderScratch[j].transform` (the pair-distance measurement) threw,
and the exception escaped `CommanderBuildOrderService.Tick` - aborting the rest of `CommanderStateService.Tick` on
that frame (naval, order queue, artillery, reverse, facing, the snapshot flush, alerts and the net tick).

**Fixed in M11-M:** `CollectFreeBuilders` clears its buffer and skips a destroyed unit (the convention the other
`Collect*`/`Copy*` helpers already follow); the pairing loop also skips a null builder before touching its transform;
`CommanderOwnershipService.CopyOwnedUnitIds` clears its buffer as well.

---

## O16 - NullReferenceException in the selection reset on a scene change

**Log (Player.log, 3 copies per session):** `NullReferenceException ... at UnityEngine.EventSystems.UIBehaviour.IsActive
... at UnityEngine.UI.Graphic.SetVerticesDirty ... at MapIcon.HighlightIcon ... at UnitMapIcon.UpdateColor ... at
MapIcon.DeselectIcon ... at DynamicMap.DeselectAllIcons ... at NuclearOptionCommander.CommanderSelectionService.DeselectAll`.

**Cause:** the game's own `DynamicMap.DeselectAllIcons` / `DeselectIcon` touch each icon's UI graphic, which is
already destroyed while a mission unloads (`CommanderSelectionService.ResetSession` and `Deactivate` are called from
the scene-change path).

**Fixed in M11-M:** the icon calls go through `DeselectAllMapIcons` / `DeselectMapIcon` / `SelectMapIcon`, which skip
while `NetworkManagerNuclearOption.IsLoadingScene` and catch-and-log (one warning per 10 s) a failure from the game's
icon code. The selection itself is the mod's own state, so a cosmetic icon cannot abort it.

---

## O17 - The builder CEV does not follow orders and does not build; right-clicking a planned building is the build command

**Owner report:** "Also the builder CEV does not follow orders and does not build, make right clicking on a planned
building a build command that the builder follows."

**Causes (all real, and they compounded):**

- the O15 exception aborted the server tick every 0.5 s, taking the order queue and the snapshot flush with it;
- the base game's `Repairer.SearchForRepair` (every 30 s) sends the builder to a damaged structure: its
  `SetDestination` overwrote the build move, so a builder that had been given a site drove off to repair instead;
- `CommanderRepairPatches.IsRepairingOrder` counted a mere repair **target** as a repair order. The vanilla search
  sets that target for any damaged structure within a kilometre, so a builder was almost never `IsBuilderAvailable`
  and no build order was ever assigned to it;
- a right-click on the planned footprint only did something when a builder was selected.

**Fixed in M11-M:**

- the repair search is skipped while the builder is assigned to a build order (`IsBuilderAssigned`) **and** while
  it is executing a queued player order (`CommanderOrderQueueService.HasOrders`), and
  `CommanderRepairPatches.ClearRepairTarget` drops a repair that was already running (the order takes the builder
  over);
- `IsRepairingOrder` now means a repair actually **in progress** (`repairInProgress`), not a picked target, so an
  idle builder is always available for the auto-assignment - and a builder actively repairing still keeps its job;
- `CommanderBuildOrderService.IssueMove` clears the repair job before sending the builder to the site;
- `CommanderInputController.HandleSecondaryClick` treats a right-click on a planned footprint as the build command
  whether or not a builder is selected: the selected builder takes the order, or the closest free builder
  (builder id 0, the same call the selection card's `BUILD HERE` makes).

---

## O18 - Repair priority should be switchable off so a builder only builds

**Owner report:** "Make repair priority disable as an option for the builder to only focus on building and not
repairing."

**Fixed in M11-M:** `CommanderRepairService` keeps one of three modes per unit - **PRIORITY** (the base game's
weighting), **NEAREST** (the closest damaged structure) and **OFF** (no repairing at all) - cycled from the same
command-card cell (`REPAIR: PRIORITY` -> `REPAIR: NEAREST` -> `REPAIR: OFF`). With OFF the base game's repair search
is skipped and a running repair is dropped (`ClearRepairTarget`), so the builder stays on its orders and builds; it
also counts as available for a build order because it no longer counts as repairing.

---

## O19 - FIRE POS artillery keeps resolving a flat line of fire

**Owner report:** "Artillery fire position tries to resolve a direct line of fire, make artillery try to shoot high
over terrain if possible (45 degree of gun elevation or more)."

**Cause:** the base game's `AimSolver.GetAimVector` uses its lobbed branch only when the prefab's own `artillery`
flag and the alternating `allowHighTrajectory` switch (a sine of mission time over the fire interval) line up;
otherwise it aims flat. `Turret.FixedUpdate` then refuses to fire while a terrain linecast from the barrel is closer
than the target, so a piece behind a hill or a ridge never shot at all.

**Fixed in M11-M:** a Harmony prefix on `AimSolver.GetAimVector` (`CommanderArtilleryService.TryGetHighAngleAim`) for
a Commander-owned artillery piece that is firing at its FIRE POS area target (or under an engage order): it computes
the **high root** of the same artillery ballistics the base game's own artillery branch uses (`muzzleVelocity` or
`GetMaxSpeed`, `gravMult`, `artilleryDragCoef`, the range fraction for drag compensation), i.e. elevation
`90 - low`, and uses it while it stays at or above **45 degrees** and the turret can reach it. The turret's own
`maxElevation` is raised to 85 degrees on a Commander artillery piece whose prefab stops flatter, so the steep arc is
reachable; a high arc that still does not fit is not clamped (a clamped lob overshoots) and the base game's own aim is
left to it. Slewing, lock time, the firing check and the replicated shot stay the base game's own. One log line per
piece and target reports the angle.

---

## O20 - The builder spins in place inside the building zone instead of driving out and building

**Owner report:** "Builder gets sometimes confused and spins in place inside the building zone instead of driving
out and starting building."

**Cause (three base-game steering rules the build order tripped over):**

- `PathfindingAgent.Pathfind` **ignores a destination within 10 m of the previous one** (`FastMath.InRange(...,
  10f)` early return). The build order recomputes its approach point from the builder's current position and
  re-issues it, so a re-issue a few metres from the last one never reached the pathfinder.
- `PathfindingAgent.GetSteerpoint` **throws away a lone waypoint that sits behind the hull inside 60 m**
  (`Vector3.Dot(direction, forward) < 0`). A builder that had overshot into the footprint - the exit point now
  behind it - lost its waypoint and stopped, and the swallowed re-issue (first point) never restored it.
- The exit point was recomputed **every tick from the moving builder**, and `GetFootprintApproachPoint` picks the
  *nearest* edge: near a corner or the middle of an edge the choice flipped between two edges, so the target jumped
  and the vehicle turned back and forth on the spot (the spin). The builder was also routed over the road network
  (`TrySetDestination` without the mod's direct route), which for a site off the roads adds its own detours.

**Fixed in M11-N (`Core/CommanderBuildOrderService.cs`, `Units/CommanderDirectPathService.cs`):**

- **straight at the site**: a builder on a build order travels on the mod's direct route
  (`CommanderDirectPathService.TrySetCrossCountry(builder, order.Hq, true)`), which replaces the waypoint on every
  issue instead of being swallowed by the 10 m threshold, and puts it back to road travel when the order ends
  (complete, cancel, release, stuck timeout);
- **turn toward the destination**: when the destination is behind the hull inside the 60 m drop window, the mod's
  `CommanderFacingService` pivots the hull toward it first (`FaceDestination`), so the game's steering accepts the
  waypoint and drives off instead of dropping it;
- **one exit point while inside**: the exit target is chosen once and kept on the order (`HasExitTarget`,
  `ExitTarget`) until the builder is out, so the chosen edge cannot flip; it is aimed 10 m outside the outline
  (`ExitStandoffMeters`) so that stopping 5 m short of it still ends clearly outside, and it is re-issued every tick
  while the builder is inside so a dropped waypoint comes straight back;
- **wider outline tolerance**: `OutlineTouchToleranceMeters` is 15 m (was 10) because the steering drops the
  waypoint 5 m short of the 6 m standoff point and the vehicle brakes a few metres more - the builder rests clearly
  outside the footprint and still counts as touching the outline.

---

## O21 - Munitions depot, munitions bunker and vehicle depot as buildable structures

**Owner report:** "Also add Munitions Depot, Munitions Bunker and Vehicle Depot as buildable structure. The
munitions depots/bunkers should start with max ammo when built."

**Game keys (from the mission data / definition strings in 0.35.4):** `ammoDump` ("Ammo Dump" - the open munitions
depot, "An open stockpile for storing conventional ammunition. Can resupply units within 300m"), `ammunitionBunker`
("Munitions Bunker" - "Reinforced bunker for storing ammunition and nuclear warheads. Can resupply units within
300m") and `VehicleDepot1` ("Vehicle Depot").

**Fixed in M11-O:** all three are in the catalog's `SupplyKeys`, in the build menu's `SUPPLY` section (cost 60 / 90 /
150, build time from the cost) and go through the existing builder flow and `Spawner.SpawnBuilding`
(`Core/CommanderFactoryCatalog.cs`, `UI/CommanderBuildMenu.cs`). Right after the spawn
`CommanderSupplyService.FillOnBuild` sets every `Rearmer` to `GetMaxCapacity()` (broadcast through
`Unit.RpcUpdateRearmerCapacity`) and every `WarheadStorage` to the prefab's saved warhead count through its synced
`Networknumber`, so a munitions depot or bunker arrives fully stocked on host and client. A built vehicle depot
registers with the faction through the base game's own `VehicleDepot.OnStartServer`, so the depot / reinforce /
disband flows use it at once. No protocol change (14). See D44.

---

## O22 - A "front" indicator for the building while placing it

**Owner report:** "Add a 'front' indicator for the building to aid the player in placing things with exits like the
vehicle depot."

**Fixed in M11-P:** the placement ghost and the amber pending-order footprints now draw a **FRONT** arrow from the
footprint centre out through the front edge, with a `FRONT` tag at its tip. A building whose prefab has its own exit
- a vehicle depot's `spawnTransform`, the rail the base game pushes a freshly spawned vehicle along
(`VehicleDepot.MoveVehicleFromDepot`) - uses that transform's direction and position instead, and the tag reads
`FRONT  EXIT`, so the arrow shows exactly where units will come out. The wheel rotation turns the arrow with the
building. `CommanderConstructionService.GetFrontMarker` computes the marker (prefab-relative, so the placement yaw
turns it exactly like the spawn rotation does) and `CommanderBuildMenu.DrawFrontMarker` draws it in the footprint's
colour (green legal, red illegal, cyan selected/amber pending).

---

## O23 - No command panel or bottom panel in the mission "Cold Front"

**Owner report:** "The gui does not show the command panel and bottom panel when in the mission 'Cold front', why?"

**Cause:** the mod's mission-name allowlist. `CommanderFeatureGate` enabled the advanced features only when the
mission name contained `Altercation`, `Confrontation`, `Domination`, `Escalation` or `Terminal Control`; every other
mission - the single-player campaign missions such as **Cold Front**, or a savegame of one - fell back to "core
mode". In core mode `CommanderOverlayUi.Draw` drew the `CORE MODE | <mission>` top bar with a SETTINGS button and
returned before the docked HUD, so there was no command card, no selection card, no bottom group strip, no tactical
map, no build menu, no radar/spawn/naval service and no CMD launcher showing seat state. The log line proves it:
`Commander mode enabled: mission=Cold Front, features=core.` (BepInEx `LogOutput.log`, 2026-12-29).

**Fixed in M11-Q:** the allowlist is deleted (`Core/CommanderFeatureGate.cs`): `AdvancedFeaturesEnabled` is now
always true unless `[General] CoreModeOnly` (default `false`) is turned on in the config, which restores the old
restriction for anyone who wants it. The unused `UnlockAdvancedFeatures` path in `CommanderModeController` went with
it. `MissionName` is still read for the log line and the core-mode bar.

---

## O24 - Ground logistics resupply policy switch (M8)

**Owner request:** "For M8 the resupply probably should have a switch like the repair (All units, only commanders
units, off [manual only])."

**Built in M8** (`Core/CommanderResupplyService.cs`, `Units/CommanderResupplyPatches.cs`,
`UI/CommanderCommandCard.cs`): a faction-wide three-state policy, cycled from a contextual command-card cell shown
on any unit that carries a base-game `Rearmer` (ammo truck, ammo dump, munitions bunker):

- `RESUPPLY: ALL` - base game: any friendly ground unit that calls for rearm gets an ammo truck (default);
- `RESUPPLY: COMMANDER` - only Commander-owned ground units do; others are left to manual supply;
- `RESUPPLY: OFF` - nothing is dispatched automatically (manual only).

The gate is a Harmony prefix on `RearmMissionController.RegisterNeedsRearm` (no mission created for a unit the
policy does not serve) plus one on `RearmMissionController.ManageRearmMissions` that prunes missions created before
the switch got stricter. The base game's proximity rearm (a unit parked within `Rearmer.Range` of a truck, dump or
bunker refills itself) is a separate code path and keeps working in all three modes - that is the manual supply.
Ships and aircraft keep the base-game behaviour in every mode (the Commander's remit is ground, D8). See D48.

---

## O25 - The Shard Class Corvette gave no cash back on disband

**Owner report:** "The shard class corvette gave me no cash back on disband, check if that is a bug and fix it if
it is."

**Cause:** the debug `[Debug] StartingReserve = Corvette1:2,MBT1:2` seed added its reserve entries with a **paid
price of 0**. D35 refunds 50% of the price actually paid, so launching a seeded ship and disbanding it credited
`0 * 50% = 0` - the recycle itself worked (the ship sailed to the sea spawn point and was despawned). The log
confirmed the two launched Corvettes came from the seeded reserve right after Commander mode enabled in the
Escalation mission.

**Fixed in M8:** `CommanderEconomyService.SeedStartingReserve` now adds the seeded units at their normal production
price (`CommanderProductionRules.GetCost`), so a seeded ship refunds half its price exactly like a produced one.
A log line per recycle was added as well (`Commander disband: <label> recycled for <x> (paid <y>)`) so a refund
question is answerable from the log.

---

## O26 - The FRONT placement indicator shows an extra text tag

**Owner request:** "For the front indication of the buildings, keep the arrow but remove the FRONT-Text, the arrow
itself is enough."

**Fixed (M11-P revision):** `CommanderBuildMenu.DrawFrontMarker` draws only the arrow (shaft + head) in the
footprint's colour; the `FRONT` / `FRONT  EXIT` label panel is gone.

---

## O27 - Own factories are not clickable, so production cannot be switched off

**Owner request:** "Make own factories clickable to control if it produces units on a timer or is disabled for the
moment, else a once built factory will fill the reserve indefinitely."

**Cause:** the pause/resume switch already existed (`CommanderProductionService.SetPaused`, the `PAUSE` / `RESUME`
cell and the `P` hotkey in `UI/CommanderCommandCard.BuildFactoryCells`), but a factory building could never be
selected: `CommanderGameAccess.IsCommanderMarkerUnit` rejected every building with a `Factory` component and
`ShouldTrackUnit` had its own early-out for them, so neither a world click (`TryRaycastSelectableUnit`) nor a world
marker (`CommanderMarkerService.TryGetMarkerUnitAt`) could ever reach a factory.

**Fixed in M11-R:**

- `CommanderGameAccess.IsCommanderControlledFactory` - a building with a `Factory` component whose id is in the
  synced `CommanderState.Factories` list (his own constructed factory or a tasked mission factory). Read from the
  synced state, so a client selects the same factories as the host; a factory nobody controls (a mission factory
  nobody tasked, an enemy one) stays unselectable and unmarked.
- `IsCommanderMarkerUnit` now returns that test for factory buildings instead of a flat `false`, and the
  `ShouldTrackUnit` early-out is gone, so a controlled factory gets a world marker like any other owned structure
  and is clickable through the marker as well as through the building collider.
- With the factory selected the existing card is reachable: the product and the state (`PAUSED BY YOU`,
  `OUT OF CASH`, `RESERVE FULL`, or the production percentage), then `PAUSE` / `RESUME` on `P` for an own factory
  and `RELEASE` for a tasked one. A manual pause holds the factory indefinitely regardless of the wallet and the
  reserve; resuming restarts the unit in the works.
- The same selection makes a mission factory's `TASK FACTORY` cell reachable for the first time: the card had the
  task/release switch since M5, but no factory building could ever be selected to show it.

---

## O28 - Reinforcements should travel under a FAST ATTACK order

**Owner request:** "Units brought in with the Reinforce-Menu should move in the Fast-Attack command to the
designated reinforcement point."

**Fixed in M11-S:** `CommanderDepotService.Tick` no longer writes a bare destination onto the freshly dispensed
unit; it hands the point to the order queue as a `FastAttack` order (`CommanderDepotService.IssueReinforceOrder`),
so the unit travels by the base game's road network and stops to fight whatever it meets on the way, with the same
marker, the same synced queue entry and the same STOP handling as a hand-issued order. The plain
`TrySetDestination` remains as the fallback for a unit the queue refuses (no unit command yet, a hauler the
mobile-emplacement service has reserved), so a reinforce never leaves its unit standing at the depot.

---

## O29 - Artillery on ATTACK shoots low instead of lobbing

**Owner report:** "Artillery on attack command still shoots low instead of a high trajectory slamming the rounds
into buildings and other obstacles instead of over them, make them prefer 45 degree plus elevation whenever
possible."

**Cause:** three limits, all of them in the way of a steep arc:
- the lob was computed from the base game's *heuristic* effective range (M11-M) and silently gave up outside a
  narrow band - a target close enough to need more than the 85 degree ceiling, or one where the heuristic's
  `sin >= 1` test fired, fell back to the base game's flat shot;
- the turret's **firing cones** clamp an aim vector that leaves the cone back to the cone edge, and the turret only
  fires within one degree of the aim vector, so a cone built for flat fire turned the lob into a flat shot;
- an ATTACK waypoint is consumed on arrival, so a piece that had arrived no longer counted as "under an attack
  order" (M11-J) and stopped acquiring targets at all.

**Fixed in M11-T** (`Core/CommanderArtilleryService.cs`, `Core/CommanderOrderQueueService.cs`):
- the elevation is solved with the base game's own `Kinematics.TrajectorySim` (the same muzzle speed, drag and
  gravity the shell obeys): a coarse grid from 45 degrees to the ceiling and a golden-section refine pick the
  elevation with the smallest predicted miss, accepted when it lands within the target's radius; the base game's
  analytic high root stays as the fallback when the simulation cannot be run. Solved once per target and range band
  (cached for 2 s or 25 m of movement);
- the elevation ceiling is 89 degrees (was 85) and the turret's non-exclusion firing cones are widened to it, so
  the arc is laid and the piece fires;
- an arrived ATTACK / FAST ATTACK keeps the unit under an engage order until it is given another order, STOP or a
  foreign destination, so the piece keeps fighting from where it stands.

---

## O30 - Right-click a builder on a destroyed structure rebuilds it

**Owner request:** "When the player right clicks with a builder onto a destroyed structure make it a repair command
to rebuild that strucutre."

**Fixed in M11-U** (`Core/CommanderRuinService.cs`, `Core/CommanderStateService.cs`,
`Core/CommanderInputController.cs`, `Core/CommanderConstructionService.cs`):
- every peer derives a ruin list from the synced owned buildings (position, yaw and the factory product are cached
  while the building stands; when the entry disappears and the unit is gone, that becomes a ruin) - host and client
  agree with no wire change, and only the Commander's own buildings are tracked;
- a builder right-clicked on a ruin's footprint sends the `RebuildStructure` intent, which is a normal build order
  at the ruin's position and yaw with the selected builder (full price again, D16; the usual build time and the
  usual waiting list when no builder is free).

---

## O31 - Right-click a builder on a friendly unit repairs it

**Owner request:** "If the player right clicks a builder onto a friendly unit the builder should repair it slowly."

**Fixed in M11-V** (`Core/CommanderRepairOrderService.cs`, `Units/CommanderRepairPatches.cs`):
- the right-click on a damaged friendly structure (any `IRepairable` that needs repair) sends the `RepairUnit`
  intent; the server pins the structure as that builder's repair target, clears what the builder was doing, makes
  the repairer pick the target at once and drives the builder to the repair position - re-issuing the drive every
  6 s while it is out of range;
- the repair itself is the base game's own: one pass every five seconds at the repairer's own rate, which is why
  it is slow. A structure hit in the last 30 seconds is refused (`Building.IsRepairable`), so a pinned builder
  cannot out-heal incoming fire;
- the pin ends when the structure is repaired or destroyed, when the builder is given another order or STOP.

---

## O32 - The mouse contract (M11-W)

**Owner request:** "Middle mouse button should not select/open menues, the scroll wheel is only for scrolling and a
modifier for tilt camera controls. Double klicking middle mouse button should reset the camera into the birds eye
perspective. Only left mouse button is for selection and deselection (and navigating menues). The right mouse
button is for issuing orders to units on the map. Standardize this command schema and document it in the docs."

**Fixed in M11-W** (`Camera/CommanderCameraPatches.cs`, `Camera/CommanderRtsCamera.cs`,
`Core/CommanderRadialMenuPatch.cs`, `Core/CommanderSettings.cs`, `UI/CommanderOverlayUi.cs`) and documented as the
authoritative table in [ui/wargame-commands.md](ui/wargame-commands.md), decision D50:
- the wheel over a friendly unit no longer selects it and enters the follow camera (the one place the wheel
  selected something); the wheel zooms, and with the tilt modifier (Alt by default, `Wheel tilt` in the bindings
  panel) it tilts the camera;
- a double middle click resets the camera to the birds-eye view (89 degrees); a second double click returns to the
  standard perspective;
- the base game's radial menu / weapon wheel (`RadialMenuMain`, which polls the Rewired "Radial Menu" / "Weapon
  Wheel" actions the middle button is bound to) is kept shut in Commander mode;
- left and right keep their single jobs (select/navigate and order) as before; the bindings panel text now states
  the contract.

---

## O33 - The camera should be more top-down

**Owner request:** "Make the camera more 'top down' meaning a higher angle."

**Fixed (M11-W revision):** `CommanderRtsCamera.FixedPitchDegrees` is **78 degrees** (was 62): the standard command
perspective that the CMD entry, the top-down snap, the centre-on-selection and the middle double-click toggle all
return to is steep enough to read the battlefield as a map. The tilt control keeps its 20 degree lower end, so a
flatter look is still one modifier + wheel away, and the birds-eye reset stays at 89 degrees.

---

## O34 - A builder should repair still-operational buildings too

**Owner request:** "Make a builder be able to repair still operational buildings too just like units."

**Cause:** the M11-V repair order trusted the base game's own <c>Building.needsRepair</c> flag (and its 30 s
`IsRepairable()` gate). That flag is only ever set by `Building_OnPartDamage`, which the game subscribes **only
when the prefab's `repairTime` is below its non-repairable sentinel** (1,000,000 - the class default). A building
whose prefab leaves that sentinel alone therefore never flagged itself, `Building.Repair` returned at its first
line, and a still-operational factory, depot or emplacement was not repairable at all - while a repairable prefab
was.

**Fixed (M11-V revision)** (`Core/CommanderRepairOrderService.cs`, `Units/CommanderRepairPatches.cs`,
`Core/CommanderGameAccess.cs`, `Core/CommanderSettings.cs`):
- `IsDamagedStructure` is now the mod's own damage test - the unit is an `IRepairable` and either the base game's
  flag is set or any `UnitPart` is below full health. The right-click raycast, the pinned order, the repair
  patch's pin branch and the `REPAIR: NEAREST` search all read it, so an operational damaged building counts;
- `EnableBaseRepair` turns the base game's own repair able to heal the structure: `needsRepair` is set, and a
  prefab at the non-repairable sentinel is given `[Balance.Construction] StructureRepairTimeSeconds` (default 1,
  i.e. `repairRate` health per 5 s repair pass) while the order runs - restored to the prefab's value when the order
  ends (in `REPAIR: NEAREST` mode it stays for the session);
- the hand-issued order no longer refuses a structure hit in the last 30 seconds (that gate belongs to the base
  game's automatic search, and the player asked for this repair);
- the drive waypoint is clamped to the repairer's own reach, so a large structure whose two radii exceed it no
  longer leaves the builder parked out of range.

---

## O35 - Order targets confirm on the left button instead of the right one

**Owner report:** "Orders clicked on the order panel still react to left mouse button to set the target on the 3d map
instead of right mouse as detailed in docs."

**Cause:** the D50 table said "Left ... confirm a placement or a target" and the pick modes were written to it: a
console order armed on `PrimaryAction`, confirmed on `PrimaryAction.IsUp()` and cancelled on `SecondaryAction.IsDown()`
- the opposite of the order button. Quick reinforce did the same, and the trailer RELOCATE destination was confirmed
by a left click with no right-click cancel at all.

**Fixed in M12-A** (`Core/CommanderOrderTargetService.cs`, `Core/CommanderReinforceService.cs`,
`Core/CommanderInputController.cs`, `Units/CommanderMobileEmplacementService.cs`, `UI/CommanderCommandCard.cs`,
`UI/CommanderReinforceMenu.cs`):
- an order picked on the console (cell or hotkey) now confirms with a fresh **right** click; the left click that
  picked the cell can never confirm and a left click during a pick does nothing; ESC cancels, and pressing the same
  cell (or hotkey) again takes the pick back (`CommanderOrderTargetService.Toggle`);
- the same for the quick-reinforce target (and ship launch point) and for the trailer RELOCATE destination (which
  also gains the missing ESC cancel);
- the ghost and panel texts read `RMB send  ESC cancel  SHIFT queues` (reinforce: `RMB send  ESC cancel`);
- the schema's mouse contract now separates a **placement** (left click: building ghost, flare, rally point) from an
  **order target** (right click: console orders, reinforce, relocate), with a pick-mode table;
- the contextual-row hotkeys (`B`, `C`, `P`, `T`, `G`) are documented in the schema, and the stale "a building hit in
  the last 30 seconds cannot be repaired" sentence from O31 is corrected to the O34 behaviour.

---

## O36 - The tactical map joins the order path (M12-B)

**Owner report context:** the M12 audit found the map outside the order path: the docked map right click never reached
`HandleMapSecondaryClick` (the `ContainsScreenPoint` guard returned first), the fullscreen map was not routed at all,
a picked order could not be pointed on the map, and the base game's own map waypoint path (which writes destinations
to base-selected units) was still live.

**Fixed in M12-B:**

- `CommanderTacticalMapService.IsCursorOnMap` / `TryGetMapCursorPoint` - one test for "the cursor is on a map" that
  covers the docked tactical map rectangle and the base game's fullscreen map, and projects the map cursor to a world
  point (the same single point for ground and naval orders, a map pixel carries no split);
- `CommanderGameAccess.TryResolveOrderPoint` - the map point when the cursor is on a map, the ground raycast
  otherwise; the console order target, the quick-reinforce target and the trailer RELOCATE destination all resolve
  through it, and their ghosts follow the map cursor too;
- `CommanderInputController.Tick` - the pick modes now run **before** the HUD/map guards, so a picked order owns the
  mouse wherever the cursor is, while a confirm is still blocked over the HUD panels (the map rectangle excepted);
  the map right-click routing comes next, then the rest of the world input;
- `HandleMapSecondaryClick` - a hostile map icon under the cursor is an attack order
  (`CommanderGameAccess.TryGetHostileAtMapCursor`: visible icons of units hostile to the local HQ, nearest first),
  otherwise the projected point is a move order;
- `CommanderTacticalMapControlsPatch` - in Commander mode the base game's `MapControls` waypoint block is skipped on a
  right click and any leftover base waypoint chain is cleared, so the base game never writes a destination over the
  Commander's order queue;
- the map left-click camera jump is suppressed while a pick mode is armed (the click belongs to the pick), and a
  flare can be placed on the fullscreen map as well as on the docked one.

---

## O44 - Builder wreckage recycling (M13)

**Owner request:** "builder units can recycle and remove wreckage and return 20% of the unit price to the commander
by doing so."

**Expected:** a builder ordered onto a wreck drives there, removes it and credits the Commander with 20% of that
unit's price; nothing is paid twice and no wreck or obstacle is left behind.

**Fixed in M13** (`Core/CommanderWreckService.cs`, `Units/CommanderWreckPatches.cs`,
`Core/CommanderInputController.cs`, `Core/CommanderGameAccess.cs`, `Core/CommanderStateService.cs`,
`Net/CommanderMessages.cs`, `Net/CommanderState.cs`, `Net/CommanderNet.cs`, `Core/CommanderSettings.cs`):

- **Wreck registry** - a `GroundVehicle.SpawnWreckage` postfix notes the destroyed vehicle's definition and price
  (the paid price remembered for a Commander unit, D35, otherwise the definition value through the cost rules), and
  the wreck-list sweep registers every `Wreckage` in `MissionManager.listWrecks` and matches it to that note by
  position (the wreck object appears a moment after the spawn call). Records are dropped when a wreck decays or is
  collected.
- **Salvage order** - right-click with a builder on a wreck sends the `SalvageWreck` intent (builder id + the
  clicked wreck's world position; the server matches its own wreck nearest to that point, because a `Wreckage` has
  no network id). The server clears what the builder was doing and drives it to the wreck, re-issuing the move
  every 6 s; arrival is `[Balance.Construction] WreckSalvageRangeMeters` (default 60 m).
- **Recycle and payout** - on arrival the server credits `[Balance.Caps] WreckSalvageRefundPercent` (default 0.20)
  of the wreck's price through the one credit door (`salvage: <label>` feed line plus a `Commander salvage:` log
  line) and adds a synced `CommanderSalvageEntry` at the wreck's position. Every peer, the server included, calls
  the base game's `Wreckage.Disintegrate()` on its own wreck copy near that position - the wreckage object is
  spawned locally on each peer and is not networked, so a server-only call would leave the client's wreck and its
  obstacle behind. One payout per wreck (the record is consumed before the entry is synced); a wreck with no known
  price is removed for nothing.
- **Base collector** - the base game's `WreckCollector.UpdateState` is parked for Commander-owned units (M11-J's
  pattern), so it neither drives a builder off nor collects a wreck before the player's order.
- **Protocol 16** for the intent and the synced salvage entries; a `SALVAGE` confirmation marker is drawn at the
  click; the schema lists "right click with a builder on a wreck = recycle it".

**Deviation from the M13 plan:** no synced *active* wreck list was added (the click position is sent instead and
the server matches its wreck by proximity), and the client's local wreck copy is cleared through the synced
salvage entries rather than a wreck id.

---

## O45 - Rapid reinforcement placement (M14)

**Owner request:** "holding shift while placing a reinforcement point keeps the current reinforcement selected and
allows placing another one on a new point with a new click, this allows rapid placement of multiple reinforcements."

**Fixed in M14** (`Core/CommanderReinforceService.cs`, `UI/CommanderReinforceMenu.cs`):

- in `TryConfirmFromScreen` the Shift key (`CommanderSettings.AddToSelection`, the same modifier console orders use
  to queue, D40) keeps the picked unit armed after a placement instead of clearing it; without Shift the mode ends
  after the one placement, as before. The ship launch point follows the same rule, so ships can be launched on
  separate water points with Shift held;
- the confirm still disarms the press (`clickArmed` resets), so one held right button can never place twice and the
  click that picked the panel row cannot confirm;
- ESC cancels the repeat mode at any time (the input controller cancels on the Cancel binding), and the pick is
  dropped by the overlay when Commander mode deactivates;
- **the reserve has the last word**: a kept pick only stays armed while `HasReserveLeft` finds stock beyond what is
  already queued for dispense (`CommanderState.DispenseQueues`); once the last unit is sent the pick ends by itself
  with the status line "The reserve has no more of that unit; pick another in the reinforce panel." A server refusal
  (U17) is still shown in the status line;
- the ghost reads `RMB send  SHIFT keeps  ESC cancel` and the panel hint mentions Shift, so the repeat is
  discoverable.

**Revision after the play-test (the click did not register with Shift held):** BepInEx's `KeyboardShortcut`
instance helpers (`IsDown` / `IsUp` / `IsPressed`) run a `ModifierKeyTest` that fails whenever **any other supported
key or button is held**, so `SecondaryAction.IsDown()` was false while Shift was held and the confirm press never
armed. Every shortcut test in the mod now goes through `CommanderShortcutInput` (which only requires the shortcut's
own declared modifiers): the reinforce pick, the console order picks, the trailer relocation pick, the placement
confirm, the box-select, Shift+click selection and the Shift queue modifier all work with Shift held. The
`AddToSelection.IsPressed()` helper for the Shift queue modifier stays at the release frame, where it already worked.

No protocol change (client-side target-mode state only). **Acceptance (in game).** Open QUICK REINFORCE, pick a unit,
hold Shift and right-click a point: the unit is dispensed and drives there, the ghost still names the unit, a second
Shift+right click sends another to a new point; releasing Shift and right-clicking ends the mode; ESC cancels;
the same works for a ship on water; an empty reserve ends the mode with the status message.

---

## O46 - REVERSE turns but does not back up (M16-A)

**Owner report:** "Reverse command turns right but the vehicle has no reverse speed and stays stuck in place."

**Expected:** REVERSE backs the hull toward the point while keeping the nose forward, at reverse speed, and stops on
the point.

**Today:** `CommanderReverseService.Drive` (M11-H, O8) is the mod's own backing drive because the base game has no
reverse steering. It writes `Rigidbody.angularVelocity` for the yaw (the visible turn the report describes) and
`Rigidbody.linearVelocity` for the backing speed, while `CommanderOrderQueueService.ApplyHead` has set
`HoldPosition = true` and stopped the unit, so the ground-vehicle job physics (`GroundVehicleFields.velocity`,
hold/brake inputs) or the body's own state can override the linear write.

**Work (M16-A):** drive the reverse motion through the same ground-vehicle fields/inputs the base game uses (or
release the hold/brakes while the reverse drive runs), check the yaw sign so the hull turns its tail to the point
instead of spinning right, and log the applied velocity and body flags on the first frames of a reverse order.
**Fixed in M16-A:** the base-game ground-vehicle job input pass sets `throttle = 0` and `brake = 1` whenever a held
unit has no steering path, which cancelled the rigidbody velocity write; the body also becomes kinematic once it is
classified stationary. `CommanderReversePatch` (postfix on `GroundVehicle.UpdateJobFields`) writes the native
`GroundVehicleFields` block: it holds `reverseTimer` above zero so the job itself applies reverse throttle (-1, brake
0) and clears the stationary latch so the body stays dynamic. `CommanderReverseService` keeps the tail-to-point yaw
and speed clamp, forces `isKinematic = false` while driving, and logs the body/hold/sim state when a reverse starts.
Acceptance is in [08-implementation-plan.md](08-implementation-plan.md#m16-delivered---fix-pass-reverse-and-artillery-fire-control-o46-o47).

---

## O47 - Artillery FIRE POS and ATTACK on a modded mortar (M16-B)

**Owner report:** "artillery fire position still does not work and clicking attack also does not, the artillery
tries to go into close quarters combat somehow (tested with a serval mortar from aryx mod)."

**Expected:** FIRE POS drives the piece into the circle, stops and shells observed enemies inside it with a lobbed
arc; ATTACK stops at stand-off range and engages instead of driving into the enemy; with no order the piece holds
its fire.

**Today:** `CommanderArtilleryService.Tick` only runs for a Commander-owned unit when `FindAi(unit)` finds a
`MobileArtilleryAI` on the prefab, so a modded mortar without that component is skipped entirely - no FIRE POS
station target, no hold, no raised elevation ceiling. ATTACK is left to the base game's own target search and the
order's destination is the exact clicked point, so a piece with no stand-off rule drives right into the target.

**Work (M16-B):** classify an owned indirect-fire piece by its weapon data / the YAML class list rather than by
`MobileArtilleryAI` alone, run the mod's own target and lob solver for FIRE POS without the AI component, give ATTACK
a stand-off point at the gun's range and hold the piece there, keep the turret unstowed, and log which path each
piece took. **Fixed in M16-B:** an owned piece is detected as indirect fire by `MobileArtilleryAI`, the `AimSolver.artillery`
prefab flag, or weapon data (non-missile/bomb/energy gun, >= 2 km range, <= 700 m/s muzzle velocity), and the
chosen path is logged once. A piece without the AI gets `Park` (turrets unstowed, held when idle, lob capability
widened), the mod's own FIRE POS and ATTACK station targets (nearest observed hostile), and the lobbed aim solver;
its base-game target search is blocked so it cannot wipe the mod target. ATTACK / FAST ATTACK drive to an 85%-of-range
stand-off point instead of the clicked target (also used for arrival and resume), keeping the piece at range.
Acceptance is in [08-implementation-plan.md](08-implementation-plan.md#m16-delivered---fix-pass-reverse-and-artillery-fire-control-o46-o47).

---

## O48 - Trailer towing, container transport, YAML classes and paired spawns (M15)

**Owner request:** "a tractor should be able to pull an otherwise immobile trailer like the \"hlt-cram\",
\"stratolance r9 launcher\", \"hlt-hel\". A flatbed should be able to load and transport a container like vehicle like
the \"slmmr-a3 sam\", \"ram45 sam launcher\", \"sky sentry aaa\", \"radar container\", \"r9 stratolance sam
launcher\". Make a yaml list to customize what is trailer like and what is container like. make trailers spawn with a
tractor that pulls them. make containers spawn with a flatbed that transports them. This prevents them from just
clogging up the spawnpoint."

**Fixed in M15** (`Core/CommanderUnitClassCatalog.cs`, `Core/CommanderPairedSpawnService.cs`,
`Units/CommanderMobileEmplacementService.cs`, `UI/CommanderCommandCard.cs`, `Core/CommanderDepotService.cs`,
`Core/CommanderStartingForceService.cs`, `Core/CommanderGameAccess.cs`):

- **The class catalog** reads `BepInEx/config/NuclearOptionCommander.classes.yml` with the two lists
  `trailers:` and `containers:` (comments, quoted items, `- item` lines; anything else ignored with a log line). A
  missing file is written with the owner's lists as defaults; a present file replaces both. Items match
  case-insensitively against a definition's `jsonKey`, `code`, `unitName` or label; a definition in both lists is a
  trailer and the overlap is logged; an entry that matches no vehicle of the mission is logged once (checked every
  few seconds from the state tick). The file is re-read when its timestamp changes. The old `manpower == 0`
  heuristic is kept only for the plain "Trailer" category label of a unit the lists do not name.
- **Class-matched haulers** - `CanHaul` accepts a tractor (HLT-T / Truck2-T family) for a trailer and a flatbed
  (HLT-L / Truck2-L family) for a container. `RELOCATE` on a payload only finds the matching family and the refusal
  names it ("Requires an idle HLT/MSV Tractor/Flatbed within 300 m"); the card shows `Trailer` / `Container` and the
  RELOCATE tip names the hauler class it needs.
- **Paired spawn** - `CommanderPairedSpawnService.TryPairSpawnedUnit` runs for every ground spawn that goes through
  the depot (a dispense / quick reinforce in `CommanderDepotService.Tick` and the starting force): a trailer-like
  payload spawns a tractor beside it, a container-like payload a flatbed, from the faction's own vehicle definitions.
  The hauler is Commander-owned and uncharged (the payload's price is the one paid) and immediately gets a carry job
  (`CommanderMobileEmplacementService.StartCarryJob`) to the dispense destination, or to a point 45 m out from the
  payload when none was given - so the pair drives off the depot apron and the spawn point is free.
- **LOAD / UNLOAD cell** - the contextual row gains one cell for a selected hauler: `LOAD` when a payload of its
  class stands within 300 m (drives to it, 10 s handling, then the payload is held by the hauler with no
  destination); while carrying, the cell reads `UNLOAD` (10 s, sets the payload down on the spot, restores its ammo,
  rearmer capacity and radar state). A hauler waiting with a payload is the player's to drive - it is no longer a
  reserved hauler for the move-order filter - so the manual half is "load, drive anywhere, unload". Both cells are
  host-only like RELOCATE.
- **Carry model** - the existing relocation job gained an optional destination and a `Carried` stage; ammo, rearmer
  capacities and radar state are captured on load and restored on unload as before.

**Revision after the play-test (payloads spawned free on the apron):** the HLT-HEL trailer and the Sky Sentry
container were spawned without a hauler. Two causes, both fixed:

- the hauler definition was looked up **only in the faction's convoy roster**, and a mission whose roster carries no
  tractor/flatbed found none at all (the payload then stayed free, and the LOG warned "no ... definition found").
  `TryResolveHaulerDefinition` now falls back to **every** `VehicleDefinition` loaded in the mission (cached scan);
- even when a hauler was spawned, the payload stood on the apron while the hauler drove over and ran the 10 s load -
  immobile and useless in the meantime. A paired spawn now puts the payload on its hauler **immediately**
  (`StartLoadedCarryJob`): the payload is captured and removed in the same tick it is dispensed, the job starts in
  the transporting stage and the hauler drives off. Trailers are therefore towed and containers carried from the
  moment they exist; the payload is restored (and re-registered with its paid price, `CommanderOwnershipService.TryGetPaid`)
  at the destination, and the depot no longer gives a paired payload an order of its own (`TryPairSpawnedUnit` now
  returns whether it paired).
- **RELOCATE brings in the nearest hauler**, wherever it stands: `TryFindTractor` lost its 300 m limit for the
  RELOCATE cell (the manual LOAD cell keeps its 300 m reach), so a payload that exists without a hauler - a
  mission-placed one, or one just unloaded - can always be moved again.

**Second revision after the play-test (the spawned tractor could not be ordered and was flung away):**

- **The hauler is the player's unit from the start.** It was already Commander-owned, but `ShouldAllowCommanderMove`
  filtered a *reserved* hauler out, so any order on it was refused while the paired-spawn carry job drove it (and
  the destination patch blocked its `SetDestination`). Now a reserved hauler is commandable: a player order takes it
  over - `CommanderOrderQueueService.TryQueueOrders` calls `CommanderMobileEmplacementService.ReleaseForPlayerOrder`,
  which drops the haul, sets the payload down where the hauler stands and releases the hold, then the order is
  queued like any other. A hauler merely waiting with a payload (the manual `LOAD`'s `Carried` stage) keeps its
  payload and is driven normally.
- **The hauler spawns in front of the depot**, not beside the payload: `ComputeHaulerSpawn` uses the depot's own gate
  transform, `36 m` along the exit rail (past the 25 m the depot pushes a fresh spawn out to) or further out when the
  payload already sits that far, yawed the way the depot ejects vehicles and snapped to the ground. Spawning it next
  to the payload put it in the same spot as the trailer, so physics flung it away and flipped it.

**Third revision after the play-test (trailer intersecting the tractor, SLMMR container lost):**

- **The payload is set down behind the hauler, never on top of it.** `RestoreTrailer` was called with the job's
  destination (and the hauler parks at a staging point only 18 m away, arriving within 12 m of it), so a 10 m trailer
  was restored intersecting the tractor - and the clipping made the physics engine throw both around. The job now
  has `BehindTractor()`: the payload is restored `payloadLength/2 + haulerLength/2 + 6 m` behind the hauler, facing
  its heading (`payloadLength`/`haulerLength` from the two `UnitDefinition.length` values, 4 m minimum). It is used
  by the unload step, the release-on-player-order path and the tractor-lost path (`GetSafeRestorePosition`).
- **A plain dispense now drives the pair along the depot's exit rail**, not "away from the map centre": the old
  direction could point into the sea or a hillside, the hauler never arrived, and the payload - removed while
  carried - was lost (the SLMMR-A3 SAM report: only the flatbed spawned, without the SLMMR). `ComputeClearApronPoint`
  takes the depot, uses 90 m along its exit rail (past the 25 m eject distance and the staging point) and falls back
  to the old outward direction only when the depot has no spawn transform or the rail points into water.
- **A carry can no longer trap a payload**: if the hauler cannot reach its destination within 240 s
  (`CarryTimeoutSeconds`) the payload is set down behind it where it stands and the job ends.
- `RestoreTrailer` now logs one warning per definition when it cannot restore (`no prefab` / `no faction` /
  `no spawner` / the spawner returned no unit), and a classified payload that is not a `GroundVehicle` is logged
  instead of silently skipped.

**Deviation from the plan:** the payload's road/direct-path handling while carried was not changed (the payload is
removed while carried, so only the hauler travels), and the reserve panel does not add a class label beyond the
selection card's `Trailer` / `Container` category.

No protocol change (all of it is client-side/job state on the server plus the existing spawn path).

**Superseded in part by O51 / M17:** the payload is no longer removed while carried (it stays visibly attached and
frozen), the LOAD / UNLOAD contextual side actions became standard queueable orders on the ninth grid cell, and the
carry state is synced under protocol 17.

---

## O49 - The middle-button double click did not reset the view

**Owner report:** "Double click middle mouse to reset view does not work, the pan and rotation stays the same as
before, i expect it to reset pan and rotation back to default."

**Cause:** two things. The double-click check ran *after* the rotate-drag block, which sets `dragPanning = true` on
the very frame the button goes down - so the check bailed on `dragPanning` and never fired at all. And the reset only
touched the pitch (a birds-eye toggle), never the pan/yaw, so even when it fired the heading stayed where it was.

**Fixed (M12-B revision)** (`Camera/CommanderCameraPatches.cs`, `Camera/CommanderRtsCamera.cs`):
- the double click is detected on the middle-button **down**, before the drag block, and the press that completes it
  is consumed so it does not immediately rotate the view it just reset;
- the reset returns **both** pan (yaw) and rotation (pitch) to their defaults - `CommanderRtsCamera.DefaultYawDegrees`
  (north-up, 0) and `CommanderRtsCamera.FixedPitchDegrees` (78) - around the ground point in the middle of the
  screen, keeping the altitude, so the reset turns and tilts the view in place instead of moving the camera.

---

## O50 - Map selection removed again

**Owner report:** "Remove selecting units on the map again, it interferes with moving the camera quickly."

**Done (M12-C removed):** the tactical-map left click is the camera jump again and nothing else - the icon lookup
(`CommanderGameAccess.TryGetSelectableAtMapCursor`), the `SelectUnitsOfTypeOnMap` variant and the map-icon click
handling in `CommanderTacticalMapService.Tick` are deleted, and the base game's `DynamicMap.SelectFromMap` /
`UnitMapIcon.ClickIcon` paths are left alone as they were before M12-C (so the base game's own icon highlight still
works, the mod just does not read it). Units are selected in the 3D world (click, box-select, Shift/Ctrl, Tab, control
groups), the tactical map is a navigation and order surface: left click moves the camera, right click issues the
order (M12-B).

---

## O41/O42 - the M12-F document sweep

**Done (M12-F):**

- the root `README.md` was rewritten for the current mod: the Commander role and wallet, factories and production,
  depots/reserve/reinforcement, builders (build, rebuild, repair, salvage), the order console and the mouse contract,
  supply, the camera/map, multiplayer, requirements and the debug harness note. The deleted stacks (Air Command,
  Supply Heli, the SAM-site tool, pinning, the road toggle, AI hand-back, radar coverage, the aircraft reserve) are
  gone from it;
- the schema cross-check table in this document was brought up to date (ATTACK/FIRE POS/REVERSE/MOVE FAST done,
  the wheel-follow row marked removed in M11-W, the middle double click reset and the map routing recorded);
- historical sections in [08-implementation-plan.md](08-implementation-plan.md) that still described the old
  left-click confirm, the wheel-sized FIRE POS circle and the deleted `CommanderMinimap.cs` carry a superseded note;
- [ui/commander-ui-design.md](ui/commander-ui-design.md) U15 lists the current camera controls (no wheel-follow) and
  U16 the right-click confirm with the Shift repeat.

**O43** (base-game mouse defaults reacting to the middle button) cannot be decided from the managed assemblies: the
base input the Commander mode leaves running polls Rewired actions only, and nothing in the code binds Mouse2 to
them. It stays a **VERIFY** item for an in-game check with a profile that does bind the middle button.

---

## M12 audit - command-schema discrepancies (O35-O43)

A read of the authoritative schema ([ui/wargame-commands.md](ui/wargame-commands.md)) and the D50 mouse contract
against the code, after the M11-W mouse pass. Each row was checked in the source; the slices that fix them are
planned in [08-implementation-plan.md](08-implementation-plan.md) (M12-A..M12-F).

| # | Discrepancy | Evidence in the code | Slice |
| --- | --- | --- | --- |
| O35 | A console order picked on the card is confirmed with the **left** button and cancelled with the right one; the ghost says `LMB send RMB cancel` | `CommanderOrderTargetService.Tick` armed on `PrimaryAction`, `CommanderInputController.Tick` confirmed on `PrimaryAction.IsUp()` and cancelled on `SecondaryAction.IsDown()` | **M12-A done** |
| O35 | The quick-reinforce target is the same (left confirm, right cancel) although it sends a unit to a point | `CommanderReinforceService.Tick` / `TryConfirmFromScreen`, `CommanderReinforceMenu.DrawTargetGhost` (`LMB send RMB/ESC cancel`) | **M12-A done** |
| O35 | The trailer RELOCATE destination is confirmed by a **left** click and has no right-click cancel at all - a right click during the pick issues a move order instead | `CommanderInputController.HandlePrimaryClick` (before M12-A) called `mobileEmplacementService.TrySetDestinationFromWorld`; `TickActive` cancelled on the Cancel binding only | **M12-A done** |
| O36 | Right click on the **docked** tactical map never reached the map order handler: `Tick` returned on the `tacticalMapService.ContainsScreenPoint(mouse)` guard before the `IsCursorInMapRectangle()` branch | `CommanderInputController.Tick` (`HandleMapSecondaryClick` was unreachable while the map was open) | **M12-B done** |
| O36 | The **fullscreen** map (`M`) was not routed through the Commander order path at all: `HandleMapSecondaryClick` required `tacticalMapService.IsOpen`, and the base game's own `DynamicMap.MapControls` (select / jump / waypoint `GetMouseButtonDown(1)` path) handled the clicks instead | `CommanderTacticalMapService.IsCursorOnMap` (docked + fullscreen), `CommanderTacticalMapControlsPatch` (base waypoint path blocked) | **M12-B done** |
| O36 | A **picked order could not be pointed on the map**: the guard returned before the pick branches, and the confirms only raycast the world | pick branches now run first; `CommanderGameAccess.TryResolveOrderPoint` projects the map cursor for the order target, the reinforce target and the trailer relocation; the ghosts follow the map cursor too | **M12-B done** |
| O36 | Right click on the map only projected a **move**: a hostile icon under the map cursor could not be attacked from the map | `CommanderGameAccess.TryGetHostileAtMapCursor` (visible map icons of units hostile to the local HQ, nearest first) -> `TryIssueAttackUnitOrder`, else `TryIssueMapMoveOrder` | **M12-B done** |
| O37 | Left click on a map icon did not select; M12-C added it, then the owner asked for it to be removed again (O50) | the map left click is the camera jump only - selection happens in the world and via the world markers (FOLLOW/CENTER/POV strip under the map stays) | **M12-C removed (O50)** |
| O38 | `B` (BUILD) was not global: the hard-coded `B` badge lived on the card's BUILD cell, shown only for a selected builder, and the card is hidden with no selection (U14 says "BUILD is a global `B`") | `Keybinds/BuildMenu` (default `B`) handled in `CommanderOverlayUi.TickBuildKey`; the cell keeps the badge and does not fire it | **M12-D done** |
| O39 | The contextual row caps at three cells and `AddDisbandCell` always added one (even disabled, before REPAIR / RESUPPLY / RELOCATE), so a fourth cell was silently invisible | `AddDisbandCell` returns when the unit cannot be disbanded; the three-slot order (BUILD, RADAR, DISBAND, then REPAIR / RESUPPLY / RELOCATE while a slot is free) is documented | **M12-D done** |
| O40 | `Space` did not match the schema: a tap jumps to the last alert when one exists (else centres) and a hold >= 0.45 s jumps too (only toggling follow when there is no alert) | the code behaviour is kept; `docs/ui/wargame-commands.md` now states tap/hold exactly | **M12-E done** |
| O40 | The authoritative schema listed only the console orders; the contextual-row hotkeys (`B`, `C`, `P`, `T`, `G`) and the pick-mode buttons were undocumented | `CommanderCommandCard` badges vs `docs/ui/wargame-commands.md` | **M12-A (docs)** |
| O41 | `README.md` advertised deleted systems: Air Command (missions, loadouts, in-progress editing), Supply Heli, the SAM-site builder ("Experimental"), pinning, the road toggle, AI hand-back, radar coverage, aircraft reserve/refund | the root `README.md` is rewritten for the current mod: economy, factories/reserve, depots and reinforcement, builders, the order console, supply, the camera/map contract, multiplayer | **M12-F done** |
| O42 | Stale statements: the schema cross-check table still said ATTACK "OPEN O5", FIRE POS "broken OPEN O3", REVERSE "OPEN O8" and listed "hover unit + wheel = follow zoom" as done; `08` referenced `UI/CommanderMinimap.cs` (deleted in U5) and several "LMB send"/"left click sends" lines; `ui/commander-ui-design.md` U15 still listed the wheel-follow and U16 the left-click reinforce discipline | the cross-check table was brought to the current state, historical sections carry a superseded note (M12-A/M11-W/M12-B), the U15 camera bullet and U16 click discipline are corrected and the deleted-minimap reference is noted | **M12-F done** |
| O43 | Base-game mouse defaults that could still react to the middle button (Rewired "Map" / "ToggleHoldSelectedUnits" / "Cancel" bindings, uGUI elements drawn over the HUD) could not be verified from the assemblies | `ExtraUiInput.Update` polls Rewired actions only and the Commander input runs before the world click path; nothing in the assemblies binds Mouse2 to those actions. Left as **VERIFY** for an in-game check with a profile that does bind the middle button | M12-F (in-game) |

---

## Suggested order

Recorded as the M11 remaining slices in [08-implementation-plan.md](08-implementation-plan.md) (D41):

1. ~~**M11-F**~~ - **delivered**: O5 (the stop-and-engage pause/resume every later order reuses) and O1 (the road
   toggle and its cell deleted, transport mode per order), plus the O3 wheel/label removal.
2. ~~**M11-G**~~ - **delivered**: O2 (the 3x4 card with its contextual row and the merged DISBAND/DEL) and O9 (the
   hotkey corner badge); protocol **11** for the destroy intents, **12** for the pending-removal `Kind` and the
   `CancelDisband` intent.
3. ~~**M11-H**~~ - **delivered**: O4 (FAST ATTACK `R`) and the O8 spike (no reverse entry point; REVERSE ships as
   the documented fallback), protocol **12**.
4. ~~**M11-C**~~ - **delivered**: O6 (RMB an enemy = attack) and O10 (RMB on the map = move) share the order target
   unit id, the O11 camera contract landed with it (protocol **13**).
5. ~~**M11-D**~~ - **delivered**: O12 (the `I` unit panel, game data only).
6. ~~**M11-E**~~ - **delivered**: O13 (flares, protocol **14**) and the `Space` jump of O11.
7. ~~**M11-J**~~ - **delivered**: O7 (the artillery AI is parked for Commander-owned pieces and their turrets only
   acquire a target under an attack order). The spike was answered from the 0.35.4 sources: `MobileArtilleryAI` is
   the mover, the turret's own target search is the shooter.
8. ~~**M11-K**~~ - **delivered** with M11-J: O3's firing half, the FIRE POS area assigns the nearest observed enemy
   inside its circle as the station target.
9. ~~**M11-L**~~ - **delivered**: O14 (a player order releases a builder from its build order, plus the
   stuck-builder timeout).

Every schema item and every owner report (O1-O32) is delivered: M11 is complete, the M11-M fix pass (O15-O19),
M11-N (O20), M11-O (O21), M11-P (O22), M11-Q (O23), M8 (O24, O25), the M11-P revision (O26) and the
post-M11-Q owner passes M11-R/M11-S (O27, O28), M11-T (O29), M11-U (O30), M11-V (O31), M11-W (O32) and its
camera-angle revision (O33), the M11-V revision (O34), the schema audit M12 (O35, O36 fixed; O37 reverted as O50, O38,
O39 fixed, O40 fixed; O41/O42 fixed in the M12-F doc sweep, O43 left for an in-game check), the builder wreckage
recycling M13 (O44) and the rapid reinforcement placement M14 (O45) followed the play-tests after M11-J/M11-K. The
trailer/container towing feature (O48) is planned as M15 and the REVERSE and artillery fire-control reports (O46, O47)
as the M16 fix pass.


---

## O51 - Visible payload transport, queued LOAD / UNLOAD and the spin fix (M17)

**Owner report:** "Trailer and container transport is bugged in this mod. Trailer intersects with the tractor and
then gets flung around because of the physics engine errors, make them not intersect, the trailer should stay behind
the tractor (like a real trailer), or if that is too difficult it should be despawned and the tractor should have a
note that it is transporting something. Similar problem with the container and the flatbed, the container is
invisible when transported and no indication is shown that the flatbed is transporting something, either show the
container on the flatbed or have at least an indication that the flatbed is transporting something with its name.
The load and unload command must be shift-queueable just like any other command. Right clicking with an empty tractor
onto a trailer will load the trailer, right clicking with an empty flatbed onto an container will load the container
(if not in range in both cases the tractor / flatbed will fast-move to the destination). A loaded tractor and trailer
will have the unload command available, this can be clicked onto the target unloading point on the terrain, the
tractor will drive there and unload the loaded object onto the spot. Both loading and unloading are shift-clickable
to queue into a command queue with other orders. An indicator on loading and unloading will show the loading and
unloading status. Currently newly spawned tractor and flatbeds are spinning in place, same behaviour when unloading,
fix that too."

**Fixed in M17** (`Units/CommanderCarryVisualService.cs`, `Units/CommanderMobileEmplacementService.cs`,
`Core/CommanderOrderQueueService.cs`, `Core/CommanderOrderTargetService.cs`, `Core/CommanderInputController.cs`,
`Units/CommanderMoveService.cs`, `UI/CommanderCommandCard.cs`, `UI/CommanderSelectionCard.cs`,
`Units/CommanderWorldMarkerRenderer.cs`, `Net/CommanderState.cs`, `Net/CommanderNet.cs`, `D56`):

- **Payload visible, never intersecting**: the carried object stays alive in the world, frozen (`isKinematic`, no
  gravity, colliders disabled) and placed each frame by `CommanderCarryVisualService` - a trailer behind the tractor
  at a gap computed from the two prefabs' local renderer bounds, a container on top of the flatbed deck. The old
  destroy-and-respawn path is gone, so the payload keeps its ammo/radar/ownership and every peer renders the same
  attachment from the synced carry entry (protocol 17).
- **LOAD / UNLOAD are queued orders**: `CommanderOrderKind.Load` (7) and `Unload` (8). Right-clicking a matching
  trailer/container with an empty tractor/flatbed selected queues `LOAD`; out of reach the hauler fast-moves by road
  to it and then runs the 10 s load. The ninth order-grid cell (`LOAD`/`UNLOAD`, `L`) opens the same right-click
  target pick as the other console orders; a loaded hauler's `UNLOAD` takes a terrain drop point, drives clear past
  it by the body separation, runs the 10 s unload and leaves the payload on the clicked spot. Shift+right click
  appends both to the queue. `RELOCATE` now queues `LOAD` + `UNLOAD`; paired spawns attach immediately and queue
  `UNLOAD` only to a reinforcement target (a plain depot dispense stays loaded and idle).
- **Indicators**: the attached payload is visible in the world (no 3D label over the hauler, no loading/unloading
  stage text anywhere else); synced `CommanderState.Carries` drives a `TRANSPORT` line on the unit card
  (`LOADING 42%`, `TOWING name`, `CARRYING name`, `UNLOADING 42%`), while the command-card cell keeps only `LOAD` /
  `UNLOAD` with a progress bar while handling.
- **Spin fix**: a spawned hauler is no longer created held; load/unload hold uses `SetHoldPosition(true)` /
  `StopImmediately` and never sends the hauler a destination equal to its own position; driving explicitly releases
  hold before the destination is written.
