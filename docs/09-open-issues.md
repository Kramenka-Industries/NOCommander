# 09 - Open issues (owner reports, not yet fixed)

Owner reports collected after **M11-B** (ATTACK `Q`, FIRE POS `T`, MOVE FAST `F` delivered). Each entry is the
report, what the behaviour should be, where the code is today and what was already verified in the 0.35.4 assembly,
so the work does not have to re-derive it.

Status markers: **OPEN** - reported, not started. **SPIKE** - one probe answers the design question first.

| # | Report | Area | Status |
| --- | --- | --- | --- |
| O1 | Remove the `ROAD ON` / `ROAD OFF` cell: the transport mode is implicit in the order (normal move = across country, MOVE FAST = roads) | command card, direct path | **OPEN** |
| O2 | Command card needs a second row below the 3x3 grid; `BUILD` lives there when a builder is selected | HUD layout, command card | **OPEN** |
| O3 | FIRE POS is broken: the unit drives there and never fires; the "wheel sizes the circle" claim must go (the wheel is zoom and a size change is not supported) | order queue, target mode | **OPEN** (+ **SPIKE** how a unit fires at an area) |
| O4 | New order **FAST ATTACK**: fast move (prefers roads) that stops and engages when an enemy is detected | order queue, console | **OPEN** |
| O5 | ATTACK move is broken: tanks clearly engaging an enemy do not stop; they must stop and hold while engaged and resume when clear | order queue | **OPEN** |
| O6 | Clicking an enemy issues a move order instead of an "Attack enemy" order | input, order queue | **OPEN** |
| O7 | The base-game AI commander takes over Commander-built artillery and makes it auto-fire; it should only fire on a player attack order | AI suppression | **OPEN** (+ **SPIKE**) |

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

## O2 - A second command-card row, for BUILD

**Owner report:** "Add another line for command cards below and add the build command there if a builder is
selected."

**Expected:** the 3x3 grid stays the unit/orders grid; a second row below it carries contextual commands, with `BUILD`
there while a CEV or jackknife is selected (instead of sitting inside the 3x3 grid).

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

**Today:** FIRE POS is the hold-and-engage fallback (`Net/CommanderState.cs` `CommanderOrderKind.FirePos`,
`Core/CommanderOrderQueueService.cs` `ApplyArrival` sets hold position on arrival, the area is reached when the unit
is inside the radius). `Core/CommanderOrderTargetService.cs` sizes the area with the mouse wheel and its ghost label
says `WHEEL size`; the wheel is also the camera zoom binding, so both compete.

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

## O5 - ATTACK must stop while engaging, then resume

**Owner report:** "Attack move seems bugged: the tanks are clearly engaging an enemy but are not stopping."

**Expected:** while an enemy is detected/engaged the unit stops and holds; when the area is clear again it resumes
to the ordered point. Today ATTACK only holds **on arrival** (`ApplyArrival` in `CommanderOrderQueueService`), so a
unit driving through a contact keeps driving and shoots on the move.

**Today:** `CommanderOrderQueueService.Tick` -> `Advance` only checks distance/timeout to the waypoint; there is no
"is the unit engaging?" test.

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

## O7 - Base-game artillery AI auto-fires Commander-built artillery

**Owner report:** "Also the standard AI commander overtakes the artillery and makes it auto shoot, prevent that, a
player commander build artillery should only fire on a player issued attack command."

**Expected:** artillery the Commander built is the Commander's: the base-game AI must not move it or make it fire on
its own; it only fires when the player gives an attack order (ATTACK, FIRE POS, FAST ATTACK or the O6 attack).

**Today:** nothing suppresses the base-game AI for Commander-owned units. `CommanderOwnershipService` tracks ownership
(used for kill rewards, caps and colours) but no AI service checks it.

**Verified (0.35.4):**

- `MobileArtilleryAI` is a self-starting component on artillery prefabs (nothing in `Assembly-CSharp.dll`
  references the type externally): server-side `MobileArtilleryAI_OnInitialize` runs `StowTurrets(true)` and starts
  `TargetSearch`, from which the state machine drives the vehicle (`DestinationSearch`, `DrivingToDestination`) and
  the attack cycle (`Attack`, `Reload`, `Rearm`). `Attack` and `DriveToDestination` unstow the turrets
  (`StowTurrets(false)`), after which the turret's own fire-support target search engages what it finds.
- The firing itself is `Turret.FixedUpdate` -> `WeaponStation.Fire(attachedUnit, target)` once the turret has a
  target; the same turret targeting the FIRE POS spike uses.

**Spike needed:** where "the standard AI commander overtakes" comes from - which of (a) `MobileArtilleryAI` on the
unit, (b) a faction-level AI issuing destinations (which would also show as a foreign destination clearing our
queue through `CommanderOrderQueueService.NotifyDestinationApplied`), (c) turret fire-support acquisition with no Commander order.
Then suppress it for Commander-owned artillery only: likely a Harmony prefix that disables `MobileArtilleryAI` for
Commander-owned units (`CommanderOwnershipService` / `CommanderGameAccess.IsCommanderOwned`), and leaving the
turret's normal targeting to be driven by the Commander's attack orders.

**Risk:** suppressing the component must not leave the turret stowed (`StowTurrets(true)` in `OnInitialize`) - the
unit has to be able to fire once the player orders it.

---

## Suggested order

O5 (the stop-and-engage mechanism) first, because O4 and O6 reuse it; then O1 (small, removes a confusing button),
O2 (layout), O3 (needs its spike), O6 (needs the target id on the wire, which O5/O4 benefit from), O7 (needs its
spike). Protocol changes (order target id) are protocol **11**.
