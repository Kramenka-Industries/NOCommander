# 08 - Implementation plan

Both question rounds are answered ([07-decisions.md](07-decisions.md), D1-D42). This document turns them into an
ordered implementation plan and defines the **next step** in enough detail to start on it.

The ordering follows the dependency the decisions created: D2 (client and server from day one) means the
synced state model and its transport come first, because every later service is a reader or writer of it.

## Milestones

| # | Milestone | Status | Why it is in this order | Decisions |
| --- | --- | --- | --- | --- |
| M1 | State model + net layer | **done** | Nothing else can be written without the synced snapshot and the RPC intents | D2, D23, D24 |
| M2 | Economy core | **done** | Wallet, income, kill redirect, transactions | D1, D4, D5, D18, D21, D30 |
| M3 | Ownership, caps, reserve | **done** | The bookkeeping every later feature asks about | D12, D25, D32, D37 |
| M4 | Depot dispensing + disband | **done** | Turns the reserve into units and back; no production yet | D16, D35, D36 |
| M5 | Factory construction + production | **done** | The core gameplay: build factory, produce into the reserve | D6, D7, D10, D11 (instant), D26, D27, D31 |
| M6 | Delete the aircraft and SAM-site stacks | **done** | Lean slate once the replacements exist | D33, D17 |
| UI-1 | HUD shell (fixed layout, top bar, minimap, selection card, command card) | **done** | [ui/commander-ui-design.md](ui/commander-ui-design.md) U1, U2, U5, U6, U7 | D21, D25 |
| UI-2 | Build flow + production panel (build menu, ghost placement, progress/pause) | **done** | U3, U4 | D7, D11 |
| UI-3 | Feedback + command ergonomics: under-attack ping, unit-lost alert, order markers, select-type, Tab cycle, group jump, quick-reinforce panel, **planned-build selection (cancel / build here / right-click reassign)** | **done** | U8, U14 | - |
| UI-4 | Camera + order hotkeys (WASD pan, wheel zoom, edge scroll, drag pan, rotation; Q/E/R/T/F/G orders, R reserved retreat) | **done** | U8 | - |
| M7 | Naval production and launch | **done** | Shipyard production, naval reserve, launch intent and panel are in, and ships disband/recycle by sailing back to the faction's sea spawn point (M7 remainder) | D9, D26, D29, D47 |
| M8 | Ground logistics resupply | **done** | The resupply policy switch (ALL units / COMMANDER's units only / OFF = manual only) gates the base game's automatic ammo-truck dispatch; the proximity rearm (drive a truck next to a unit, an ammo dump or a bunker) stays (see M8 delivered) | D8, D48 |
| M9 | Builder-built construction | **done** | Build time proportional to cost, emplacements, the 5 km builder-assignment range with closest-site preference and the per-builder `Repairer` rate as build speed (see the M9 remainder delivered) | D11 (goal), D15, D28 |
| M10 | Persistence | pending | Needs the finished state model and the `nocampaign` extension point | D20, D34 |
| M11 | Wargame command schema ([ui/wargame-commands.md](ui/wargame-commands.md)): console ATTACK/STOP/FIRE POS/MOVE FAST/FAST ATTACK/REVERSE, shift-queue, enemy attack, right-drag facing, line-of-fire, `I` unit panel, four flare types; supersedes conflicting UI-4 bindings | **done** | Every schema feature is delivered (M11-A, B, C, D, E, F, G, H, L) plus the two owner reports outside the schema: artillery ownership (M11-J) and the FIRE POS barrage (M11-K) | D8, D40, D41, D42 |
| M11-A | Order queue foundation + input cleanup (**M11-A1** input contract, **M11-A2** order queue) | **done** | Every other M11 order is a queued sequence, and the UI-4 unit hotkeys collided with the schema | D40, U15 |
| M11-B | Basic console orders: ATTACK `Q`, FIRE POS `T`, MOVE FAST `F` (FIRE POS shipped as the hold-and-engage area fallback) | **done** | The three basic orders ride on the M11-A queue | D40, U15 |
| M9 remainder | Builder assignment range (5 km, closest site) + per-builder `Repairer` build speed | **done** | Closed M9 before the order-behaviour slice | D11, D28 |
| M11-F | Order behaviour: ATTACK holds while engaged and resumes when clear; the road toggle is deleted and the transport mode is set per order (O5, O1); FIRE POS radius fixed (O3 part) | **done** | The pause/resume mechanism every later order reuses, and it frees the grid slot the console layout needs | D40, D41 |
| M11-G | Console layout: 3 wide by 4 tall card, contextual row (BUILD, RADAR ON/OFF, merged DISBAND/DEL with a 5 s destroy grace), hotkey badge (O2, O9); protocol **12** with the `CANCEL` cancel window | **done** | FAST ATTACK and REVERSE have no slot in a 3x3 grid once the console holds six orders | D40, D41 |
| M11-H | Advanced console orders: FAST ATTACK `R`, REVERSE `G` (O4, O8) - the last two console orders | **done** | Reuses M11-F's pause/resume and the road override; REVERSE's steering spike found no reverse entry point | D40, D41 |
| M11-C | Mouse targeting + camera: RMB enemy attack, RMB minimap move, right-drag facing, hover line-of-fire, arrows pan, middle-drag rotate, hover follow zoom (O6, O10, O11); protocol **13** | **done** | The order target unit id is the piece O6 and O10 share and the wire piece of the slice; the camera contract landed with it | D40, D41 |
| M11-D | `I` unit information panel, colour-banded and **game data only** (O12) | **done** | Independent UI slice; it promoted the M11-C weapon reader to a shared one | D40, D41 |
| M11-E | Flares: four types, synced events, map buttons, smoke + marker, message and audio alert, and `Space` jumps to the last alert (O13, O11); protocol **14** | **done** | The last schema feature; it also finishes O11 by giving `Space` something to jump to | D40, D41 |
| M11-J | Commander artillery ownership: the base-game artillery AI must not move or auto-fire Commander-built artillery (O7) | **done** | The spike answered who drives and who fires the piece, which is what M11-K then reused | D40, D42 |
| M11-K | FIRE POS as a real barrage (O3) | **done** | Built with M11-J: the area assigns the nearest observed enemy inside the circle as the station target | D40, D41, D42 |
| M11-M | Fix pass after M11-K: the builder-tick and map-icon exceptions, the builder take-over (right-click a planned footprint, repairer no longer steals a builder), REPAIR: OFF, and the 45-degree lobbed FIRE POS shot (O15-O19) | **done** | The play-test after M11-J/M11-K reported errors and a builder that would not build | D42, D43 |
| M11-N | Builder steering: straight at the site on the mod's direct route, one stable exit point while inside the footprint, turn the hull toward a destination behind it, wider outline touch tolerance (O20) | **done** | The play-test after M11-M reported a builder spinning inside the building zone | D43 |
| M11-O | Buildable supply structures: munitions depot (`ammoDump`), munitions bunker (`ammunitionBunker`) and vehicle depot (`VehicleDepot1`); the munitions stores arrive fully stocked (O21) | **done** | The owner asked for the base game's supply buildings to be constructible | D44 |
| M11-P | A FRONT / FRONT EXIT arrow on the placement ghost and the pending-order footprints, following the prefab's own exit transform for a vehicle depot (O22) | **done** | The owner asked for a front indicator to place buildings with exits | D45 |
| M11-Q | Drop the mission-name feature gate: every mission (campaign missions such as Cold Front included) gets the full HUD and the advanced services; `[General] CoreModeOnly` restores the old restriction by hand (O23) | **done** | "Cold Front" showed no command panel and no bottom panel because the allowlist demoted it to core mode | D46 |
| M11-L | A player order releases a builder from its build order, plus a stuck-builder timeout (O14) | **done** | Small and independent, and the owner was blocked by it in play | D40 |
| M11-R | Own factories clickable: a Commander-controlled factory (built or tasked) is selectable and marked, so the existing `PAUSE` / `RESUME` cell stops a factory from filling the reserve forever (O27) | **done** | The pause switch existed but no factory could be selected to reach it | D49 |
| M11-S | Reinforcements travel by FAST ATTACK: a unit dispensed by the reinforce menu is queued to its point as a FAST ATTACK order instead of a bare destination (O28) | **done** | The owner wanted the reinforcements to use the order they would give by hand | D49 |
| M11-T | Artillery lobs 45 degrees or more on ATTACK too: the elevation is solved with the base game's trajectory simulation, the firing cones are widened and an arrived ATTACK keeps the piece engaging (O29) | **done** | The owner reported ATTACK rounds still hitting buildings instead of clearing them | D50 |
| M11-U | Right-click a builder on a destroyed structure rebuilds it: the ruin list derived from the synced owned buildings, the `RebuildStructure` intent and a build order with the selected builder (O30) | **done** | Owner request; a destroyed structure had no identity left in the world | D50 |
| M11-V | Right-click a builder on a damaged friendly structure repairs it: a pinned repair target driven by the base game's own repair tick (O31) | **done** | Owner request; a builder with a move order no longer repaired anything | D50 |
| M11-W | The mouse contract: left selects and navigates, right orders, the middle button is camera only (drag rotates, double click = birds-eye), the wheel zooms and tilts with a modifier and never selects; the radial menu is kept shut (O32) | **done** | Owner request to standardize and document the mouse schema | D50 |
| M12-A | Order pick modes on the right button: console orders, quick reinforce and trailer RELOCATE confirm with a right click, ESC cancels, the same cell/hotkey toggles the pick off (O35); schema and D50 reworded, contextual hotkeys documented | **done** | The owner reported the order panel still confirming on the left button | D50 |
| M12-B | Tactical-map order routing: right-click move and attack from the docked and the fullscreen map, picked orders pointable on the map, base-game map waypoints kept out (O36) | **done** | The map was outside the order path (`Tick` returned before the map branch) | D50 |
| M12-C | Tactical-map selection (left click an icon selects it) | **removed** | Shipped and then reverted at the owner's request: it got in the way of fast camera panning on the map (O50) | D50 |
| M12-D | Hotkey fixes: `B` as a global build key, contextual row overflow (no silently dropped cell), card hotkey audit (O38, O39) | **done** | Docs promise a global `B` and the row drops a fourth cell | D41 |
| M12-E | `Space` semantics decided and aligned (follow vs alert jump), camera doc pass (O40) | **done** | Code and schema text disagreed; the code behaviour (alert jump first) is kept and documented | D41, D50 |
| M12-F | Doc sweep: root README rewritten for the current mod, stale statements in 06/08/09/ui docs removed (O41, O42), in-game check of the base-game mouse defaults (O43) | **done** (O43 left as an in-game verify) | Several documents still described deleted systems | - |
| M13 | Wreckage recycling: builder units recycle and remove a wreck they are sent to, returning 20% of the wreck's unit price to the Commander (O44) | **done** | The builder right-clicks and the economy exist; base-game wreckage has no Commander use yet | D16, D28, D51 |
| M14 | Rapid reinforcement: holding Shift while placing a reinforcement point keeps the same reserve unit selected so the next right click places another one (O45) | **done** | Reinforcement placement works; placing several units at once costs a panel re-pick per unit | D50, U16, D52 |
| M15 | Trailer towing and container transport: a tractor pulls trailer-like units, a flatbed loads and carries container-like units; both classes come from an editable YAML list, and a spawned trailer/container arrives paired with its hauler so the depot apron stays clear (O48) | **done** | The RELOCATE/trailer flow existed; it only knew the `manpower == 0` trailer heuristic and accepted either hauler | D8, D28, D53 |
| M16 | Fix pass: REVERSE backs a unit toward the point instead of spinning in place (O46), and owned artillery FIRE POS / ATTACK work from stand-off range without depending on `MobileArtilleryAI` (O47) | **done** | The play-test after M14/M15 reported both; they block core wargame orders on artillery and every vehicle | D54, D55 |
| M17 | Visible payload transport: trailers ride behind the tractor, containers on the flatbed, frozen and collision-free while attached; LOAD and UNLOAD become shift-queueable orders with a unit-card status note (protocol 17); no spin on spawn/unload (O51) | **done** | The M15 carry despawned the payload (invisible, no indication) and the placement still intersected the hauler, so physics flung it; LOAD/UNLOAD were contextual side actions, not queueable | D53, D56 |

M1-M2 are the first working slice: a Commander who claims the role, has a wallet that ticks up, and a cash-flow
feed. It validates the riskiest decision (D2) before nine services are built on it.

## M11-A delivered - order queue foundation and input cleanup

The wargame schema (D40, [ui/wargame-commands.md](ui/wargame-commands.md)) is the largest gameplay gap left, and its
first slice is the one that unblocks the rest: every later order in the schema - ATTACK, FIRE POS, MOVE FAST,
REVERSE, right-drag facing - is an *ordered sequence* of commands, and the base game keeps exactly one
`UnitCommand.Command` per unit. The input cleanup rode along because the UI-4 per-unit hotkeys (`Q` STOP, `E` HOLD,
`F` AI) collided with the schema and had to be unbound, not double-bound.

| Piece | Where | Note |
| --- | --- | --- |
| Queue service | `Core/CommanderOrderQueueService.cs` | server-side, per unit id: an ordered list of `(Kind, Position)`. Only the head is handed to the game; the next entry is applied when the unit arrives (45 m ground, 160 m ship) or the entry times out (240 s). Entry kind is `CommanderOrderKind` - `Move` only so far, the shape ATTACK / FIRE POS / MOVE FAST / REVERSE fit without new state |
| Queue intents | `Net/CommanderMessages.cs`, `Net/CommanderNet.cs`, `Core/CommanderStateService.cs` | `QueueOrder` (unit-id list, a ground point, a water point, flags `Append` / `Ground` / `Water`) and `ClearOrders` (unit-id list). Two points because one click over sea hits both a seabed and the water plane, and ships and ground vehicles must each get their own - the same split the pre-queue code did. The intent carries a bounded unit-id array (`CommanderState.MaxSelectionIds`, 160) so a 150-unit selection is one intent, not 150 |
| Synced queues | `Net/CommanderState.cs`, `Net/CommanderNet.cs` | `OrderQueues`: flat entries of unit id, kind and position (consecutive entries with the same id are that unit's queue), sanity-checked on receipt; protocol **9** |
| Move orders through the queue | `Units/CommanderMoveService.cs` | `TryIssueMoveOrder` no longer writes a destination: it builds the unit-id list and sends `RequestQueueOrder`. `ResolveMoveDestinations` (formation + ground/water split) moved to a static so the **server** resolves the same destinations a client would have |
| Foreign destinations clear the queue | `Units/CommanderMovePatches.cs`, `Core/CommanderOrderQueueService.cs` | the existing `UnitCommand.ServerSetDestination` postfix now also calls `NotifyDestinationApplied`: a destination the queue did not issue (base game AI, build order, disband drive) drops that unit's queue, and re-applying the same waypoint (the ROAD toggle) is recognised and keeps it |
| STOP clears the queue | `Units/CommanderMoveService.cs` | STOP (`E`) cancels the current order **and the whole queue** (an order's `ClearOrders` intent plus the local stop); HOLD stops without the clear; handing a unit back to the AI drops its queue too |
| Queue markers | `Units/CommanderWorldMarkerRenderer.cs` | the head is the existing MOVE marker (or drawn as MOVE on a client, which has no local destination map); entries behind it are a numbered chain of waypoints from the head. Read from the synced state, so host and client draw the same plan |
| Selection card | `UI/CommanderSelectionCard.cs` | single selection adds `ORDERS <n>` to the order line; a group adds `ORDERS <total>  |  <k> of <n> units have a plan` |
| Hotkey cleanup | `UI/CommanderCommandCard.cs` | `STOP` moved `Q` -> `E`; HOLD and AI lost their hotkeys (mouse-only cells) so `Q`, `T`, `F` and `G` are free for M11-B. Contextual cells keep their keys: `T` task factory, `C` radar, `B` build, `G` depot rally |
| Selection contract | `Units/CommanderSelectionService.cs`, `Core/CommanderInputController.cs` | Shift+LMB **toggles** a unit (adds or removes, via `DynamicMap.DeselectIcon`); Ctrl+LMB selects every friendly unit of that type on screen; `Tab` cycles the selection by unit type (`CycleSelectionByType`) instead of idle units; control groups are **0-9** (ten slots, `List<Unit>[10]`) with Shift+Ctrl+digit **adding** to the group |
| Group strip | `UI/CommanderGroupCard.cs` | ten slots labelled 1-9 then 0, tooltips explain Ctrl reassign / Shift+Ctrl add / double-tap jump |

Decisions taken while building it:

- **The server owns the queue loop** (D2). A client-side loop would break when the issuing player leaves and would put
  order sequencing outside the server's authority. The cost is that a single move order also travels as an intent;
  that buys one source of truth for STOP, for the markers and for a late joiner.
- **The advance hook is the patch that was already there.** `UnitCommand.ServerSetDestination` is where the server
  applies a destination, and `Units/CommanderMovePatches.cs` already postfixes it. No new patch, and it fires for
  host and client alike because the command is always applied on the server.
- **Arrival is a light poll**, not a per-unit event: horizontal distance to the head waypoint with a per-entry
  timeout (the same shape `CommanderDisbandService` and `CommanderBuildOrderService` use). A unit that never gets
  there (blocked, unreachable) skips that waypoint instead of stalling the queue forever.
- **Recursion is blocked with one flag.** While the service applies its own head it sets `issuingForUnitId`, so the
  destination patch can tell "the queue did this" from "somebody else moved this unit".
- **Ordering a builder or a disbanding unit is refused**, because `CommanderBuildOrderService` re-issues its move
  order every 4 s and `CommanderDisbandService` watches for a changed destination: a queued move would fight either.
- **`ShouldAllowCommanderMove` gained an explicit-faction overload**: a server-side service acts for the faction
  that sent the order, not for the machine's own player (a dedicated server has no local player).
- **Ctrl+LMB "all of same type" is scoped to the screen**, matching the double-click it now shares code with.
- **Ten slots read 1-9 then 0** so the keyboard order matches the strip order.

### M11-A acceptance (in-game check)

1. Right-click a point: one order, the unit drives there (unchanged behaviour), MOVE marker drawn.
2. Shift+right-click two more points: the unit drives all three in order, the queued points are drawn as a numbered
   chain and the selection card reads `ORDERS 3`. STOP in the middle ends the whole list.
3. A unit that is destroyed, or handed back to the AI (`AI` cell), drops its queue.
4. Shift+click a selected unit: it leaves the selection; Shift+click an unselected one: it joins. Ctrl+click selects
   every friendly unit of that type on screen; `Tab` jumps the selection to the next unit type.
5. Ctrl+0 binds group 0 and `0` recalls it; Shift+Ctrl+1 adds the selection to group 1 instead of replacing it; the
   group strip shows ten slots labelled 1-9 and 0.
6. On a unit selection `Q`, `T`, `F`, `G` do nothing and `E` stops; on a factory `T` still tasks and on a depot `G`
   still sets the rally point.
7. Host and client: both can queue and stop, both see the same queue and markers, and a late joiner receives the
   current queue in the snapshot.

## M11-B delivered - basic console orders (ATTACK, FIRE POS, MOVE FAST)

M11-A made an order a queued thing with a kind. M11-B gives the console the three basic orders the freed hotkeys
were for, riding on that queue: `Q` ATTACK, `T` FIRE POS, `F` MOVE FAST (`E` STOP was already there).

| Piece | Where | Note |
| --- | --- | --- |
| Order kinds | `Net/CommanderState.cs`, `Net/CommanderNet.cs` | `CommanderOrderKind` is now `Move 1, Attack 2, FirePos 3, MoveFast 4`; a queue entry also carries an area `Radius`; an intent carries the kind (`OrderKind`) and the radius (`Amount`). Protocol **10** |
| Kind semantics | `Core/CommanderOrderQueueService.cs` | `TryQueueOrders` takes the kind and filters the selection: ATTACK / FIRE POS / MOVE FAST are **ground** orders (ships are skipped), MOVE still splits ground and ships by the point kind. Arrival: a FIRE POS area is reached when the unit is inside the circle (`max(tolerance, radius)`), the rest keep the 45 m / 160 m tolerance |
| Arrival effects | same | an ATTACK or FIRE POS order ends with the unit **holding position** and fighting from where it stopped (`SetUnitHoldPosition(true)` + a stop at its own position, under the `issuingForUnitId` guard so the foreign-order check ignores it); the next queued order or STOP releases the hold. A MOVE just stops |
| MOVE FAST | `Core/CommanderOrderQueueService.cs`, `Units/CommanderDirectPathService.cs` | road-based travel: `CommanderDirectPathService.TrySetDirectPath` / `TryGetDirectPath` let the queue switch the unit's direct-path setting off for the duration of the order, and `pathOverrides` gives the unit its own setting back when the order finishes, is replaced, is cleared, or the unit leaves the queue |
| Target-click mode | `Core/CommanderOrderTargetService.cs` | pressing the order's key (or its card cell) starts a target pick: a fresh ~~left click~~ **right click** sends (M12-A, D50), ESC cancels, the mouse wheel sizes a FIRE POS circle (20-400 m, default 80 m - **removed in M11-F, the area is a fixed 80 m**), Shift+click queues behind the current orders. **Superseded:** the confirm button is the right button since M12-A (O35) and the pick is on the ground or on a map since M12-B |
| Ghost | same | a point label for ATTACK / MOVE FAST and a projected ground circle with its radius for FIRE POS |
| Console cells | `UI/CommanderCommandCard.cs` | `ATTACK Q`, `FIRE POS T`, `MOVE FAST F` on a unit selection, enabled when the selection has a commandable ground vehicle; the cell stays lit while its target mode is active. HOLD and AI stay mouse-only |
| Queue markers | `Units/CommanderWorldMarkerRenderer.cs` | the head is labelled and coloured by its kind (`MOVE` cyan, `ATTACK` orange, `FIRE POS` amber, `MOVE FAST` green) - the host's own destination marker is only used for MOVE so it cannot double-draw - entries behind it stay a numbered chain, and a FIRE POS entry draws its area circle |
| Selection card | `UI/CommanderSelectionCard.cs` | the order line names the head kind (`ORDER  ATTACK  |  ORDERS 3`) for a single unit |

### The two spikes M11-B needed, and what they found

1. **FIRE POS - direct ground fire is not reachable, the documented fallback is what shipped.**
   `Turret.SetManual(bool)` and `Turret.SetVector(Vector3)` are public, and `Turret.FixedUpdate` does aim the turret
   along `manualVector` when it is manual (in an aircraft that vector is the cockpit camera forward). But manual mode
   is an *aiming* mode, not a firing one: `Turret.Turret_OnDetectTarget`, `DatalinkTargetSearch` and
   `FireSupportTargetSearch` all return immediately while `manual` is set, so switching it on stops the unit from
   detecting and engaging anything. Firing itself goes through `WeaponStation.Fire(Unit owner, Unit target)`, which
   needs a target `Unit` - there is no base-game "barrage this point" primitive (fire support still picks from
   detected units). Driving `Weapon.Fire` with a null target to fake a barrage is out of scope for this slice, so
   FIRE POS is the **hold-and-engage area order** the plan named as the fallback: move into the circle and hold
   ground there, engaging whatever is in range. The area circle is drawn and the radius is the player's.
2. **MOVE FAST - the road toggle is the mechanism.** `CommanderDirectPathService` already owns the per-unit road
   behaviour: a vehicle in its `directRouteVehicles` set cuts straight across country (`PathfindingAgent.Pathfind` is
   skipped and `Shortcut(target)` runs), and everything else uses the base game's road network. MOVE FAST therefore
   means "force the road network for this order and give the unit its own setting back afterwards", which is
   exactly what the queue's `pathOverrides` does. A unit that already travels by road sees no change - which is
   honest, because it is already doing it.

### M11-B acceptance (in-game check)

1. Select ground units, press `Q`, click a point: the units drive there, engage what they meet on the way and
   **hold position** on arrival (the plan's hold state shows on the selection card).
2. Press `T`, move the cursor: a circle follows the ground; the wheel changes its radius; left click sends it. The
   units drive into the circle and hold there; the area is drawn on the ground afterwards. **Superseded:** the area is
   a fixed 80 m (M11-F) and a right click sends it (M12-A).
3. Press `F`, click a point with a unit whose ROAD cell reads `ROAD OFF`: the unit switches to the road network for
   the trip and its `ROAD OFF` state comes back afterwards.
4. Shift+`Q`/`T`/`F` appends the order behind the current ones; the queue markers chain and the card shows the
   head's kind and the count.
5. Select ships only: ATTACK / FIRE POS / MOVE FAST are greyed out and `Q`/`T`/`F` do nothing.
6. On a factory selection `T` still tasks the factory; on a depot selection `G` still sets the rally point.
7. Host and client: both see the same order kinds, colours, area circle and count.

## M9 remainder delivered - builder assignment range and per-builder build speed

M9 has been the smallest open slice since the builder-assignment report ("they are driving over the whole map
instead of focusing on build sites close by"), and it is two self-contained changes. Closing it brings the partial
milestones down to M7 (ship recycle) and M11.

| Piece | Where | Note |
| --- | --- | --- |
| Assignment range | `Core/CommanderSettings.cs`, `Core/CommanderConstructionService.cs` | new `[Balance.Construction] BuilderAssignRangeMeters` (default **5000**, 0 or less = no limit). `TryFindNearestBuilder` is the **automatic** pick and now skips any builder further than that; every automatic caller inherits the cap (placement-time pick, `TryAssignBuilder` with no builder named, the waiting-order pass). A builder named by the player (right-click a footprint, `BUILD HERE` with a builder selected) is validated but never distance-limited |
| Closest site first | `Core/CommanderBuildOrderService.cs` | `AssignWaitingOrders` replaces the old one-order-at-a-time `Reassign`: it measures every waiting order against every free builder of its faction once, drops the pairs outside the range, sorts the rest by distance and takes them closest-first, so a site next to a free builder is served before an older one across the map and no two orders can claim the same unit |
| Waiting is visible, nothing is refunded | `Core/CommanderBuildOrderService.cs` | a waiting order keeps its paid entry in the pending list (U17) and the player is told once ("Waiting for a CEV or jackknife within 5000 m of a planned building") instead of an idling build looking like a bug. `BUILD HERE` with no builder named reports the range in its refusal ("No free CEV or jackknife within 5000 m to build") |
| Per-builder build speed | `Core/CommanderConstructionService.cs`, `Core/CommanderBuildOrderService.cs` | the build rate is the assigned builder's own `Repairer.repairRate` (D28) - a private field, read through `AccessTools.Field` - divided by the new `[Balance.Construction] BuilderReferenceRepairRate` (default **5**, the base game's `Repairer` default, the rate that builds at the tuned `ConstructionSecondsPerCash` speed). That factor multiplies the progress accumulated in `Tick`, clamped to 0.1-10, and falls back to 1 when no rate can be read |

Acceptance (in game): two pending orders, one far (placed first) and one 500 m away (placed later), with one free
builder near both - the builder takes the near one first; a builder 8 km away is not sent and the order stays
pending with its waiting message; bringing a builder within 5 km starts the waiting order; a manual assignment of a
far builder still works; changing `BuilderAssignRangeMeters` moves the limit; a jackknife and a CEV finish the same
building in visibly different times, and changing `BuilderReferenceRepairRate` scales both.

## M11-F delivered - order behaviour: stop and engage, transport mode per order

Two owner reports that turned out to be one mechanism (O5, O1): an attack-move that never stopped for a contact, and
a road toggle that had no business being a per-unit setting once the order itself says how the unit travels. The
FIRE POS wheel claim (O3) went with them because it was the same kind of thing - the wheel is the camera zoom.

| Piece | Where | Note |
| --- | --- | --- |
| Engagement test | `Core/CommanderGameAccess.cs` | `IsEngaging(unit)`: any weapon station of the unit reports a non-disabled `GetStationTarget()`, or the base game's own `Unit.RecentlyFired` window (its weapon-state mask or a shot in the last 3 s) says it is fighting. Public game API only - no new reflection |
| Stop and engage | `Core/CommanderOrderQueueService.cs` | `Advance` hands an ATTACK head to `TickEngagement` first: while the unit is engaging it **stops and holds position**, and while it is paused neither the arrival test nor the 240 s entry timeout runs, so a long fight cannot drop the order. After 3 s with no target reported (`EngagementGraceSeconds`, longer than a reload so a tank does not creep between shots) the hold is released, the waypoint is re-applied and the entry gets its travel time back. A paused entry never reaches `ApplyArrival`, so the pause hold and the arrival hold cannot fight |
| Transport mode per order | `Core/CommanderOrderQueueService.cs`, `Units/CommanderDirectPathService.cs` | the mode is applied when a head is handed to the unit and cleared when the entry ends: MOVE FAST travels by the base game's road network, every other ground order cuts across country. The `pathOverrides` map and the "remember what the unit had" restore are gone - the queue is the only writer and the unit keeps no setting of its own |
| Road toggle deleted | `UI/CommanderCommandCard.cs`, `Units/CommanderDirectPathService.cs` | the `ROAD ON/OFF` cell, its tooltip and `ToggleFocusedUnit` are deleted (D33); `CommanderDirectPathService` loses its selection dependency and its re-apply helper, keeping only the per-order set and the `PathfindingAgent.Pathfind` patch |
| Transport mode on the card | `UI/CommanderSelectionCard.cs` | the `road auto/blocked` segment describes the removed setting, so it is replaced: the order line reads `ORDER  MOVE FAST  |  roads` or `ORDER  ATTACK  |  cross-country`, derived from the synced head kind so host and client agree |
| FIRE POS radius fixed | `Core/CommanderOrderTargetService.cs`, `UI/CommanderCommandCard.cs` | the wheel sizing (and the camera-zoom conflict), the `WHEEL size` ghost label and the tooltip sentence are gone; the area is a fixed 80 m, the ghost reads `RMB send  ESC cancel  SHIFT queues` (M12-A). The firing half of O3 landed in M11-K |
| Order write guard | `Core/CommanderOrderQueueService.cs` | `WithIssueGuard(unit, ...)` wraps every destination write this service owns (head apply, pause stop, arrival stop), so the `ServerSetDestination` patch never reads one of ours as a foreign order |

Acceptance (in game): attack-move a tank column through an enemy - the tanks stop, hold and shoot for as long as
the contact lasts and resume to the ordered point on their own, and the selection card still names the order
throughout. No ROAD cell on any card; a plain move drives across country, MOVE FAST uses the roads, and after the
order finishes the unit is back on the base game's own travel. Pressing `T` shows a fixed 80 m circle and the mouse
wheel zooms the camera instead of resizing it.

## M11-G delivered - the 3x4 command card, contextual row and merged DISBAND/DEL

The console had outgrown its 3x3 grid: with STOP, ATTACK, FIRE POS, MOVE FAST, HOLD and AI the grid was full, and
FAST ATTACK and REVERSE (M11-H) still had no slot. The owner asked for a second line of cells for the contextual
commands and one merged DISBAND/DEL button (O2, O9, D41).

| Piece | Where | Note |
| --- | --- | --- |
| 3 wide by 4 tall | `UI/CommanderHudLayout.cs`, `UI/CommanderCommandCard.cs` | the card keeps its 300 px width and 150 px 3x3 grid and gains a 44 px contextual row below it (`CommandCardHeight` 150 -> 198, `CommandCardGrid` + `CommandCardContextRow` rects); the group strip and `ContainsScreenPoint` follow the card rect, so nothing else had to move. `DrawCells` draws one block of cells into its own rect, the grid first, then the row |
| Contextual row | `UI/CommanderCommandCard.cs` | three slots (`ContextSlots`), filled in the owner's order: BUILD (a CEV/jackknife is selected, or the build menu is open), RADAR ON/OFF (a radar-equipped unit), the merged DISBAND/DEL cell, then REPAIR: NEAREST and RELOCATE when the selection offers them and a slot is free. Hotkeys still fire: the grid is checked before the row, `B` and `C` keep working |
| DISBAND/DEL merged | `UI/CommanderCommandCard.cs`, `Core/CommanderDisbandService.cs`, `Core/CommanderStateService.cs`, `Net/CommanderMessages.cs` | one cell for a Commander-owned ground vehicle: one click sends it to the nearest depot for half its price (D16, unchanged); two clicks inside 0.4 s mark it for outright destruction. The server applies that after a **5 s grace period** with no refund, and any other command cancels it - a queued order (`QueueOrder`), STOP (`ClearOrders`) and the disband drive all call `CancelDestroy`. While the grace runs the cell reads `CANCEL DEL  n` and a click cancels it (`DestroyUnit` / `CancelDestroy` intents) |
| Synced removal state | `Net/CommanderState.cs`, `Net/CommanderNet.cs` | `PendingRemovals` (unit id, `Kind` = disband drive or destroy grace, seconds left, `MaxPendingRemovals` 32) is mirrored so host and client show the same state; **protocol 12**. The old local `DEL` cell and the client-side `DeleteSelectedUnits` cheat path are deleted (D33) - deletion is now a server-side, ownership-checked, no-refund destroy |
| Hotkey badge | `UI/CommanderCommandCard.cs`, `UI/CommanderUiTheme.cs` | the hotkey letter moved out of the overlapping `MutedLabel` into a 15x13 corner badge (`CommanderUiTheme.HotkeyBadge`) so `Q` on the ATTACK cell cannot be read as `O` at 2x UI scale (O9) |

Acceptance (in game): a CEV selection shows `BUILD [B]` in the row under the grid and `B` still opens the build
menu; a radar unit shows `RADAR ON`/`RADAR OFF` there; a Commander tank shows `DISBAND / DEL` (the row is otherwise
empty and the 3x3 grid is unchanged). One click sends the tank driving to the depot; a fast double click shows
`CANCEL DEL  5` counting down, and clicking it or ordering the tank anywhere cancels the destroy; a disband drive
followed by a fast second click destroys instead (nothing refunded). Every hotkey letter is readable at 2x UI scale,
and host and client see the same countdown.

### M11-G revision after play-testing - a disbanding unit takes orders, and the cell reads CANCEL

Owner report: "disband seems to block move commands so only escalating to delete and then pressing it again to
cancel works - a unit in disband command should allow other commands to override the disband just like canceling it.
Reflect current status in the button text too (normal text: Disband / 2x Del, text when disbanding or deleting:
Cancel)."

| Piece | Change |
| --- | --- |
| Orders override a disband | `CommanderOrderQueueService.TryQueueOrders` no longer skips a unit that is driving to a depot (the disband half of the old guard; the builder half stays until M11-L/O14). It calls `CommanderDisbandService.CancelDisband` and queues the order, so MOVE / ATTACK / STOP all pull the unit back; the disband service's own retask check stays as a safety net |
| CANCEL for both states | the synced `PendingRemovals` entry carries a `Kind`, so the card can tell "driving to the depot" from "about to be destroyed". The cell reads `DISBAND / 2x DEL` normally and `CANCEL` while either runs; a click cancels the destroy (M11-G) or the disband drive (new `CancelDisband` intent, the unit stops where it is) |
| 0.8 s decision window | the first click no longer sends the disband at once (that flipped the cell straight to `CANCEL`, so the second click cancelled and a destroy could never be issued - owner report): the click is held for `DestroyDecisionSeconds` (0.8 s), a second click inside the window turns it into the destroy (with its 5 s grace), and the disband is sent when the window runs out with no second click. The pending click is dropped if the unit is gone, already being removed, or was given another order meanwhile (its queue count changed) |
| STOP cancels too | `TryClearOrders` clears a pending destroy **and** a disband drive, because STOP is a command like any other |

Acceptance: disband a tank and right-click elsewhere mid-drive - it stops going to the depot and goes where it was
told; the cell reads `CANCEL` while the drive runs and a click on it stops the unit; a pending destroy is still
cancelled by another order or by the same click.

## M11-H delivered - FAST ATTACK `R` and REVERSE `G`

The last two console orders (O4, O8). FAST ATTACK is the owner's WARNO addition and rides on the M11-F mechanism;
REVERSE's spike (below) found that the base game has no reverse steering, so it ships as the documented fallback.

| Piece | Where | Note |
| --- | --- | --- |
| Order kinds | `Net/CommanderState.cs` | `CommanderOrderKind.FastAttack = 5`, `Reverse = 6`; no new wire field (**protocol 12** already carried them from M11-G). `AcceptsKind` takes both for ground vehicles with a ground point |
| FAST ATTACK | `Core/CommanderOrderQueueService.cs` | MOVE FAST's road travel (`ApplyTransportMode` also sets the road network) plus ATTACK's stop-and-engage (`IsEngagementOrder` now covers it), so it stops and holds on contact and resumes when clear; arrival holds position like ATTACK. Marker colour olive-gold, label `FAST ATTACK`; the selection card reads `ORDER  FAST ATTACK  |  roads` |
| REVERSE | `Core/CommanderOrderQueueService.cs`, `Units/CommanderReverseService.cs`, `UI/CommanderCommandCard.cs` | cell `REVERSE` on `G`, marker colour pale blue, label `REVERSE`. **Revised after play-testing:** a plain point order drove the unit forward, so the mod now backs the hull up itself - the unit is stopped and holds where it is (its own steering never drives it), and `CommanderReverseService` turns only the hull's tail toward the point (limited yaw rate, nose never swings round) and sets the rigidbody's velocity backwards at reverse speed (10 m/s, easing off over the last metres), on the simulating machine (`Unit.LocalSim`) |
| Console cells | `UI/CommanderCommandCard.cs` | `FAST ATTACK R` and `REVERSE G` join the 3x3 grid, which now holds eight cells (STOP, ATTACK, FIRE POS, MOVE FAST, FAST ATTACK, REVERSE, HOLD, AI); `G` is still the depot rally key on a depot selection (a different card, D41) |
| Ghost and markers | `Core/CommanderOrderTargetService.cs`, `Units/CommanderWorldMarkerRenderer.cs`, `UI/CommanderSelectionCard.cs` | one colour/label entry per kind in the target ghost, the queue markers and the transport readout |

### The REVERSE spike, and what it found

`NuclearOption.Jobs.GroundVehicleFields` (verified in the 0.35.4 assembly) has a `reverseTimer`, but it is **not**
an order: `GroundVehicleJob_Math1.Inputs` spends it as a stuck-recovery manoeuvre (while it is above zero the job
forces `inputs.throttle = -1` and wiggles the steering). Steering itself is produced by
`PathfindingAgent.GetSteerpoint(position, forward, speed, useLane)` inside `GroundVehicle.UpdateJobFields_Pathfinder`
and always points the hull at the next waypoint, so a negative throttle drives a vehicle backwards only while it is
turning to face the waypoint anyway. `UnitCommand` has no facing or reverse field either - `SetDestination` takes a
point and a `playerCommand` flag, nothing more, and `GroundVehicleFields` is a Burst job field written every frame.

So a true "back up while keeping the hull forward" is not reachable through the game's own steering - the unit
always drives nose-first at its waypoint. REVERSE first shipped as an ordered retreat point with that limitation,
and the owner's play-testing report ("the reverse command still drives the unit forwards") showed the limitation is
not acceptable: **the mod drives the rigidbody itself instead**. `CommanderReverseService` (server tick, every
frame) holds the unit where it is - `SetHoldPosition(true)` plus a destination of its own position, so the base
game's job applies no drive force - then sets the horizontal velocity backwards along the hull at 10 m/s (ramping
down over the last 12 m) and a clamped yaw rate that only swings the *tail* toward the order point, so the nose
never flips round. The order ends through the queue's normal arrival check, which also ends the drive. A proper
facing order (right-drag facing, M11-C) would let REVERSE use the game's own steering instead of a velocity write.

## M11-L delivered - a player order releases a builder from its build order (O14)

The owner's report: "Player should be able to issue new commands to builder that is trying to autobuild, I had a
builder stuck on terrain refusing to take any order because it got assigned to building." The builder half of the
guard M11-G relaxed for disbanding units.

| Piece | Where | Note |
| --- | --- | --- |
| Release on a player order | `Core/CommanderOrderQueueService.cs`, `Core/CommanderBuildOrderService.cs` | `TryQueueOrders` no longer skips a build-assigned unit: it calls `ReleaseBuilderForUnit(unitId)` and queues the order. The order's `BuilderId` goes back to 0, `Constructing` clears (the elapsed build time is kept, so a builder pulled off a half-built site loses no progress), the hold is released, the site re-enters the waiting list and the player's order proceeds. STOP (`TryClearOrders`) releases the same way |
| Auto-assign never takes a player's unit | `Core/CommanderBuildOrderService.cs` | `IsBuilderAvailable` now also requires `!CommanderOrderQueueService.HasOrders(unitId)`: a builder executing a player order is not a free builder, so the assignment pass cannot hand it back to a site while the player is using it. Once the order finishes the queue is empty and the site may pick it up again - the same unit or another, closest first |
| STOP keeps the unit | `Core/CommanderBuildOrderService.cs` | `ReleaseBuilderForUnit(unitId, holdForPlayer: true)` leaves a STOPped builder out of the automatic pick for 20 s (`PlayerHoldSeconds`); without that, STOP would release the assignment and the next tick would send the unit straight back, making the command useless on a builder |
| Stuck-builder timeout | `Core/CommanderBuildOrderService.cs`, `Core/CommanderSettings.cs` | a builder that has not **reached** the site `[Balance.Construction] BuilderTravelTimeoutSeconds` (default **240**, 0 disables) after being assigned is released and the order returns to the waiting list with its money still spent (U17) - the owner's builder was pinned for the rest of the match. `BuilderAssignedAt` is set on every assignment (`TryAdd`, `TryAssignBuilder`, the waiting-order pass) and cleared on release |

Acceptance (in game): a CEV driving to a site disappears from the job when right-clicked elsewhere - it goes where it
was told, the pending footprint goes back to waiting, and nothing is refunded; STOP on such a CEV leaves it stopped
for ~20 s instead of being re-tasked immediately; when the player's order finishes the site picks a free builder
again (possibly the same one). A builder that cannot reach its site (blocked, terrain) is released after
`BuilderTravelTimeoutSeconds` and another free builder takes the order; changing the setting moves the timeout.

## M11-C delivered - mouse targeting and the camera contract

The mouse half of the schema and the camera contract it states (O6, O10, O11), plus the two pieces that had no
verified base-game hook: right-drag facing and the hover line of fire. Protocol **13** carries the order target unit
id.

| Piece | Where | Note |
| --- | --- | --- |
| Target unit on the order | `Net/CommanderState.cs`, `Net/CommanderNet.cs`, `Core/CommanderStateService.cs`, `Core/CommanderOrderQueueService.cs` | `CommanderOrderQueueEntry.TargetUnitId` (0 = point order) travels in the snapshot; the `QueueOrder` intent carries it in the existing `TargetId`; the queue validates that it names a live **hostile** unit, and `IsSane` rejects an entry that names itself |
| Attack this unit | `Core/CommanderOrderQueueService.cs` | a target order is followed, not arrived at: `TickTargetOrder` re-issues the destination when the target has moved more than 25 m, stops and holds the unit while it is engaging (`IsEngaging`), resumes when the contact drops, and has **no timeout** while the target lives. When the target dies or disappears the entry is consumed and the next order applied |
| The marker follows the target | `Core/CommanderOrderQueueService.cs` | the synced queue entry's position **is** the attacked unit's position (`FollowTargetMarker`, re-synced whenever the target moves more than 2 m), so host and client both draw the ATTACK marker on the enemy and it tags along while the unit is alive and visible instead of staying on the point where the order was given. The re-issue threshold and the marker threshold are separate (`TargetDestination` holds the last point the unit was sent to), so a target that walks is marked smoothly without a destination write every tick |
| RMB an enemy = attack (O6) | `Core/CommanderGameAccess.cs`, `Units/CommanderMoveService.cs`, `Core/CommanderInputController.cs` | `TryRaycastHostileUnit` (distance-sorted like the selection raycast) runs before the ground move in the secondary click; a hit issues the target order for the commandable ground part of the selection, Shift appends |
| RMB on the tactical map = move (O10) | `Core/CommanderInputController.cs`, `Units/CommanderMoveService.cs` | `HandleMapSecondaryClick`: inside the tactical-map rect a secondary click projects the cursor (`DynamicMap.TryGetCursorCoordinates`) and issues the same move order as the world click. The pick modes that consume map clicks (rally, naval spawn, quick reinforce) return earlier, so they are untouched |
| Right-drag = set facing | `Units/CommanderFacingService.cs`, `Commands/CommanderStateService.cs`, `Core/CommanderInputController.cs` | the right button is now press-and-release: a release within 8 px is the old move/attack click, a drag is a facing order. The heading is the ground direction of the drag; a new `FaceUnits` intent carries the unit ids and the yaw. `CommanderFacingService` pivots the hull itself (rigidbody yaw, `Unit.LocalSim` only), the same way REVERSE backs a hull up |
| Hover an enemy = line of fire | `Units/CommanderLineOfFireService.cs` | while the cursor is over a hostile unit and the selection holds a commandable ground unit: the unit's own weapon range (`WeaponStation.WeaponInfo.targetRequirements.maxRange` / `minRange`) and a `Physics.Linecast` against the statics decide one of the four schema states, drawn as a solid / transparent / dotted line plus a reason label (`OUT OF RANGE - 320 m, max 250 m`, `LINE OF SIGHT BLOCKED`, `CANNOT SHOOT`). Informational only |
| Camera contract (O11) | `Core/CommanderSettings.cs`, `Camera/CommanderCameraPatches.cs`, `Camera/CommanderCameraFollowService.cs` | the arrows pan **in addition to** WASD (`CameraForwardAlt`/`BackwardAlt`/`LeftAlt`/`RightAlt`, `PanAxis` reads both); middle-drag **rotates** via the new `CameraRotateDrag` and `CameraDragPan` is **deleted** (D33) with its config key migrated away; hovering a friendly unit + wheel selects it and enters the follow camera (`FollowFocusedUnit`, the unit is selected because the follow service tracks the focused selection) |

**Spike answer - facing has no base-game hook either.** `UnitCommand.SetDestination` carries a point and a
`playerCommand` flag, and `GroundVehicle`'s steering always aims the nose at the next waypoint (the M11-H finding),
so `CommanderFacingService` drives the rigidbody's yaw itself: a proportional yaw rate capped at 90°/s, dropped when
the hull is within 3° of the heading, on the machine that simulates the unit. A unit that is driving keeps driving;
the turn is applied on top of its own steering. That also gives REVERSE's limitation a way out later - facing and
reverse are the same primitive.

**`Space`** still centred the selection when M11-C landed; M11-E made it the jump to the last alert or flare.

## M11-D delivered - the `I` unit information panel (game data only)

Press `I` for the data sheet of the selected unit (or of the enemy under the cursor when nothing is selected). The
slice started with the **field inventory** the plan asked for, because D41 says a field the game does not have is
not drawn - and that inventory decided what the panel could contain.

### The field inventory, and what the game actually has

| Schema asked for | 0.35.4 exposes | Where |
| --- | --- | --- |
| Weapons with ranges against ground / helicopters / planes | one `targetRequirements.maxRange`/`minRange` plus an altitude band (`minAltitude`/`maxAltitude`), `lineOfSight` - **no per-target-class ranges** | `WeaponInfo.targetRequirements` |
| Accuracy | `pK` (hit probability) | `WeaponInfo.pK` |
| AP / HE power | `pierceDamage`, `blastDamage`, `armorTierEffectiveness` | `WeaponInfo` |
| Rate of fire | `fireInterval` (seconds between shots) | `WeaponInfo.fireInterval` |
| Suppression | **not exposed** | - |
| Armour, strength, size | `armorTier`, `damageTolerance`, `impactTolerance`, `manpower`, `mass`; `length`/`width`/`height` | `UnitDefinition` |
| Optics | `visibleRange`, `iconRange`, `radarSize`; `RCS` | `UnitDefinition`, `Unit.RCS` |
| Off-road and road speed | `topSpeedOnroad`/`topSpeedOffroad` (private fields on the vehicle), `GetTopSpeed()`, live `speed` | `GroundVehicle`, `Unit` |
| Stealth | `RCS`, `visibleRange` (the nearest real fields) | `Unit`, `UnitDefinition` |
| Fuel capacity, autonomy | **not exposed** (the only `fuelLevel` in the assembly is the aircraft one) | - |
| Stabiliser quality, year | **not exposed** | - |
| Type | `VehicleDefinition.vehicleType` plus the existing category label, `value`, `code`, `description` | `VehicleDefinition` |

So the sheet shows the weapons block and the platform block for the fields above, and stays silent about
suppression, fuel, autonomy, stabiliser, year and per-target-class ranges rather than inventing them.

### What was built

| Piece | Where | Note |
| --- | --- | --- |
| Shared weapon reader | `Units/CommanderWeaponReader.cs` | one `CollectWeapons` (one row per distinct `WeaponInfo`, deduplicated by name) and `TryGetWeaponRange` (shortest/longest range) used by **both** the hover line of fire (M11-C) and the panel, so the two can never disagree; `CommanderLineOfFireService` now calls it |
| The panel | `UI/CommanderUnitPanel.cs` | header (label, category, code, `value`, live health and ammo), **WEAPONS** (per weapon: range or min-max, altitude band, LOS requirement, ROF in shots/s, AP, HE, Pk) and **PLATFORM** (armour tier, damage/impact tolerance, manpower, mass, size, visible range, radar size, RCS, road and off-road speed in km/h, current speed) |
| Colour bands | same | each stat row draws a band from the normalised position of the value between the low and the high of the faction's own vehicle roster (`CommanderGameAccess.CollectFactionVehicleDefinitions`; speeds read from the roster prefabs) - red below 25 %, orange below 50 %, green below 75 %, blue above; relative, not a hard-coded threshold |
| Target and toggling | same, `UI/CommanderOverlayUi.cs`, `Core/CommanderSettings.cs` | `[Keybinds] UnitPanel` (default `I`, also in the settings window's binding list and reset): toggles the sheet, `ESC` closes it, it closes with the mode and when the unit dies. The target is the focused selection, else `CommanderLineOfFireService.HoveredHostile` |
| Placement | same | left column under the top bar (`CommanderHudLayout.Margin`), stepping right of the build sidebar while that is open, so the tactical map keeps the right corner and the selection card the bottom-left |

No protocol change: the panel reads the local game objects, so host and client show the same sheet. Read-only - it
never consumes input, so every order and camera binding keeps working while it is open.

**Acceptance (in game).** Select a tank, press `I`: the sheet lists its weapons with real ranges/ROF/AP/HE, the
platform block and colour bands; press `I` again to close. Hover an enemy with nothing selected, press `I`: the same
sheet for that enemy. A stat the game does not have (suppression, fuel, autonomy, stabiliser, year) is absent. Open
the build menu: the sheet steps right of the sidebar instead of overlapping it.

## M11-E delivered - flares and the `Space` jump (protocol 14)

The last schema feature (O13) and the last piece of O11: four flare types fired from buttons under the tactical map,
seen by every teammate, and `Space` jumping the camera to the last flare or friendly unit loss.

| Piece | Where | Note |
| --- | --- | --- |
| Flare data on the wire | `Net/CommanderState.cs`, `Net/CommanderNet.cs`, `Net/CommanderMessages.cs` | `CommanderFlareKind` (Attack 1, Defence 2, Help 3, Message 4) and `CommanderFlareEntry` (id, kind, position, message) in `CommanderState.Flares` (`MaxFlares` 8, message clamped to 64, `IsSane` rejects an unknown kind or a non-finite position); the `Flare` intent (kind in `OrderKind`, position, text in `Text`); **protocol 14** |
| Emit and display | `Core/CommanderFlareService.cs` | the server adds the entry; each peer turns a new id into a timed local flare once (30 s), plays the alert and drops the smoke. A late joiner seeds the active flares from the snapshot **without** re-firing the alert for each |
| Buttons | `Map/CommanderTacticalMapService.cs` | a flare strip under the camera strip with ATTACK / DEFENCE / HELP / MESSAGE; a press arms the placement, the armed button stays lit, the MESSAGE button opens a one-line text field with SEND; the strip is part of `ContainsScreenPoint`, so a click there is never a map click |
| Placement | `Core/CommanderFlareService.cs` | while armed, a left click on the tactical map projects through `DynamicMap.TryGetCursorCoordinates`, a left click on the world uses the ground raycast; RMB or ESC cancels, and the map's own camera jump is suppressed while armed so the click goes to the flare |
| Markers | `Core/CommanderFlareService.cs` | a coloured ping ring on the tactical map (`DrawMapPings`, same style as the under-attack ping) and a beacon line with a label in the world (`DrawWorld`, called from the overlay) - both fade with the 30 s lifetime, one colour per type |
| Smoke and audio | same | the **base game's own** assets, per the spike: `GameAssets.contactSmoke` instantiated at the point (12 s) and `GameAssets.hitMarkerSound` played flat so every teammate hears it. 0.35.4 has no dedicated signal-flare prefab, so the contact smoke is used rather than invented art; the `UnityEngine.AudioModule` reference was added to the csproj for the clip |
| `Space` jump (O11) | `Camera/CommanderCameraFollowService.cs`, `Core/CommanderAlertService.cs`, `Core/CommanderKillRewardPatch.cs` | every new alert with a position - and every flare - registers a `Space` jump candidate; `Space` jumps there through `CommanderTacticalMapService.JumpCameraToPosition`, and only falls back to the old centre-the-selection (tap) / follow (hold) behaviour when nothing has been registered. Unit-lost alerts now carry the position of the loss (`NotifyUnitLost(..., __instance.transform.position)`), so a lost unit is a jump target too |

**Acceptance (in game).** Press ATTACK under the map and click the map: a red ring appears there for host and
client, a beacon with `ATTACK  ATTACK` in the world, a smoke puff and the alert ping; DEFENCE, HELP and the custom
message do the same in their own colour and text; a teammate sees all of it. `Space` jumps the camera to the newest
flare or unit loss, and still centres the selection when nothing newer exists. A late joiner sees the active flares
from the snapshot.

## M11-J and M11-K delivered - Commander artillery ownership and the FIRE POS barrage (O7, O3)

The last two owner reports, and the last slices of M11. Both were answered by one reading of the 0.35.4 sources
(`MobileArtilleryAI.cs`, `Turret.cs`, `WeaponStation.cs`, `Unit.cs`); the wire protocol is unchanged, so it stays at
**14**.

### The spike answer (O7, and the FIRE POS question)

| Question | Answer in 0.35.4 |
| --- | --- |
| Who moves the artillery? | **`MobileArtilleryAI` on the unit itself** (option a). `Awake` hooks `Unit.onInitialize`; the server-side `MobileArtilleryAI_OnInitialize` calls `vehicle.StowTurrets(true)` and starts `TargetSearch`, whose state machine drives the vehicle (`DestinationSearch` -> `TryFindNewDestination` -> `vehicle.ReturnToRoad`), unstows the turrets in `Attack`/`DriveToDestination` and stows them again in `Reload`. Nothing else in the assembly issues destinations to these vehicles: no faction-level AI (option b is empty). |
| Who fires it? | **Not the AI** - the turret's own target search (option c). With the turrets unstowed, `Turret.ChooseTarget` (fed by `FireSupportTargetSearch` / `DatalinkTargetSearch` / detector scans) picks the best target the faction tracks inside the firing cone and `Turret.FixedUpdate` fires at it once `timeOnTarget > lockTime`, the station is ready and the target is in range. |
| Can a FIRE POS barrage be a manual aim? | **No.** `Turret.FixedUpdate` aims along `manualVector` when `manual` is set and then returns **before** the firing check, and `FireSupportTargetSearch` / `DatalinkTargetSearch` / `Turret_OnDetectTarget` / `Turret_OnCompleteScan` all bail out in manual mode. Manual aiming stops acquisition; it can never shoot. |
| Can a gun fire with a null target? | Not through the turret: the firing check needs a live `target` (`target != null && !target.disabled`). The only supported way to make a piece shoot at an area is to **assign a target unit** as the station target: `WeaponStation.SetStationTargets(ReadOnlySpan<PersistentID>)` (which is `Turret.SetTarget(id, stationIndex)` + `Weapon.SetTarget(unit)`), broadcast by `Unit.RpcSetStationTargets`. |
| Is the server's own RPC applied locally? | No. `Unit.RpcSetStationTargets` is a `[ClientRpc]` sent with `includeServer: false`, so on a dedicated server the call does not reach the server's own turret. `Turret.ChooseTarget` therefore sets its own `target` field directly and only broadcasts the choice - the mod does the same: `SetStationTargets` locally plus the RPC for the clients. |

### What was built

| Piece | Where | Note |
| --- | --- | --- |
| AI parked, never stowed | `Core/CommanderArtilleryService.cs`, `Units/CommanderArtilleryPatches.cs` | `MobileArtilleryAI_OnInitialize` prefix for owned units (skips `StowTurrets(true)` and the state machine), plus a 0.25 s server pass that parks `MobileArtilleryAI.currentState` on a value (99) no state-machine loop matches and calls `StowTurrets(false)` every pass - a freshly spawned unit is registered *after* the game has already started its AI, so the pass is what actually stops it. Nothing reads `MobileArtilleryAI` from outside, so parking the state is the whole suppression. |
| Fire discipline | `Units/CommanderArtilleryPatches.cs`, `Core/CommanderOrderQueueService.cs` | `Turret.ChooseTarget` prefix: for a Commander-owned artillery piece the base game's target search (and the `RpcSetStationTargets` it broadcasts) only runs while the head order is an engage order (`HasEngageOrder`: ATTACK, FAST ATTACK or an attack on a named unit); the `FireControl` path (`Turret.SetTargetFromController`) is gated by the same rule. The candidate list is cleared while the search is blocked, so detector contacts do not accumulate. With no order the station targets are cleared and the turret holds fire. Unowned base-game artillery is never touched. |
| FIRE POS barrage (M11-K) | `Core/CommanderArtilleryService.cs` | when the unit has reached a FIRE POS head order (`TryGetHeadOrder`, inside its 80 m circle) the service picks the nearest hostile unit the faction's `trackingDatabase` has **observed** inside the circle and inside the piece's gun range, and pushes it onto every weapon station (`WeaponStation.SetStationTargets` + `Unit.RpcSetStationTargets`). Re-picked as the area changes; cleared when the order ends or nothing is left in the circle. The `ChooseTarget` block is what makes this stick: the base game's search would otherwise broadcast "no target" every 2 s and wipe the area target. |
| Holding position | `Core/CommanderArtilleryService.cs` | a parked piece with no queued order holds its position (the base game's `SetHoldPosition`, which the order queue clears again when it applies the next head), so the piece stays where the player put it. |
| Ownership read | `Core/CommanderOwnershipService.cs` | `CopyOwnedUnitIds` exposes the server registry so the artillery pass can iterate owned units by type. |

**Acceptance (in game).** A Commander-built artillery piece stays where it is, never drives off on its own and does
not fire until the player gives it an ATTACK or FIRE POS order; an unowned base-game artillery unit still behaves as
the game intends. FIRE POS sends the piece into its circle and it shells the nearest detected enemy inside it (and
stops when the circle is empty or the order ends); STOP or a MOVE ends the fire. A client sees the same turret
targets.

**Next.** With M11, M7 and M8 closed, the milestone table resumes at M10 persistence (D20, D34). The temporary
F6-F11 debug harness stays until the last cleanup.

## M8 delivered - ground logistics resupply policy

Ground logistics (D8) uses the base game's own truck families: ammo trucks carry a `Rearmer` + `RearmVehicleAI` and
are dispatched by `FactionHQ.RearmMissionController` to requesting units. The owner asked for a switch like the repair
one: **ALL units / only the Commander's units / OFF (manual only)**.

| Piece | Where | Note |
| --- | --- | --- |
| Policy state + switch | `Core/CommanderResupplyService.cs` | `CommanderResupplyMode` AllUnits / CommanderUnits / Off, one session-wide policy (reset to AllUnits on a scene change) with `CycleMode`, `IsLogisticsUnit` (a unit carrying a base-game `Rearmer`: ammo truck, ammo dump, munitions bunker) and `AllowsAutomaticResupply(requester)` |
| Dispatch gate | `Units/CommanderResupplyPatches.cs` | `RearmMissionController.RegisterNeedsRearm` prefix: a ground vehicle that the policy does not serve never creates a rearm mission (so no ammo truck is dispatched). `RearmMissionController.ManageRearmMissions` prefix prunes missions created before the switch got stricter, so the change takes effect within the 10 s mission tick. Ships and aircraft are left to the base game in every mode (ground remit, D8) |
| Manual supply stays | base game | the proximity rearm (`Unit.SearchForRearm` -> `RearmMissionController.TryGetRearmer` within `Rearmer.Range`, `Rearmer.ProcessRearmRequest`) is a separate path and works in all three modes: with OFF the player drives an ammo truck next to a unit, or parks a unit by an ammo dump / munitions bunker / truck |
| Command card cell | `UI/CommanderCommandCard.cs` | `RESUPPLY: ALL` / `RESUPPLY: COMMANDER` / `RESUPPLY: OFF` contextual cell (the third slot, after REPAIR, before RELOCATE), shown when the focused unit carries a `Rearmer` - the same pattern as the repair cell |
| Seed price fix (O25) | `Core/CommanderEconomyService.cs` | the debug `[Debug] StartingReserve` seed now adds its units at their normal production price instead of `0f` (`CommanderProductionRules.GetCost`), so a disbanded seeded ship refunds half its price like a produced one (owner report: a seeded Shard Class Corvette gave no cash back on disband) |
| Recycle log | `Core/CommanderDisbandService.cs` | one log line per recycle (`Commander disband: <label> recycled for <x> (paid <y>)`) so a refund question is answerable from the log |

No protocol change (14). **Acceptance (in game).** Select an ammo truck (or an ammo dump / munitions bunker): the
command card shows `RESUPPLY: ALL`; click it to cycle to `RESUPPLY: COMMANDER` and `RESUPPLY: OFF`. With COMMANDER
only the Commander's units get an ammo truck automatically; with OFF nothing is dispatched automatically and a unit
is refilled only when it is parked by an ammo source. Flip the switch back to ALL and an eligible unit's request is
served again.

## M7 remainder delivered - ship disband/recycle (M7 complete)

The last open piece of M7: a Commander-owned ship can be disbanded like a ground unit. There is no land depot a
ship can drive to and the base game has no naval depot either, so the mod's own **sea spawn point** (the point a
launched ship enters the map from, D9/D29) is the naval depot.

| Piece | Where | Note |
| --- | --- | --- |
| Ship disband drive | `Core/CommanderDisbandService.cs` | `TryOrder` now hands a `Ship` to `TryOrderShip`: it resolves the faction's sea spawn point (`CommanderNavalService.EnsureSeaSpawnPoint`), releases the ship's hold (a holding ship ignores a bare destination) and orders it there at sea level. The order carries `ArrivalTolerance` / `CancelTolerance` per order: 60 m for a depot apron, 400 m for a ship (ships steer in arcs and their steering snaps waypoints to navigable water) |
| Arrival and cancel | same | the arrival point of an order is the depot (ground) or the sea spawn point (ship); the cancel test (a new order replaced the destination) uses the order's own tolerance |
| Command card | `UI/CommanderCommandCard.cs` | the merged DISBAND/DEL cell is enabled for a ship too (it was ground vehicles only); tips explain that a ship sails to the sea spawn point instead of driving to a depot |
| Recycle marker | `Core/CommanderStateService.cs` | the local RECYCLE marker is placed at the sea spawn point for a ship, at the depot gate for a ground unit; the status line says "Ship is sailing back to the sea spawn point to be recycled." |

The recycle itself is unchanged (D16, D35): the ship is despawned on arrival, its field-cap slot is freed and the
Commander wallet receives 50% of what was paid for it; dying on the way pays nothing. Destroy (the DEL half of the
cell) already worked for any owned unit. No protocol change (14).

**Acceptance (in game).** Select a Commander ship, click DISBAND/DEL once: it turns and sails for the map edge
(the faction's sea spawn point, marked RECYCLE), and on arrival it disappears and the wallet gains half its price.
A right-click move order or STOP before it arrives cancels the disband. Double-click destroys it after 5 s with no
refund. A ground unit still drives to the nearest depot as before.

## M11-Q delivered - the mission-name feature gate is gone (O23)

The owner reported that the mission "Cold Front" showed no command panel and no bottom panel. The cause was not a
drawing bug: `CommanderFeatureGate` only enabled the advanced features when the mission name contained one of five
names (Altercation, Confrontation, Domination, Escalation, Terminal Control). Any other mission - the single-player
campaign missions, or a savegame of one - ran in **core mode**: `CommanderOverlayUi.Draw` drew the
`CORE MODE | <mission>` bar and returned before the docked HUD, so there was no command card, selection card, group
strip, tactical map, build menu, radar/spawn/naval service, and the CMD launcher did not show the seat state.

| Piece | Where | Note |
| --- | --- | --- |
| Gate simplified | `Core/CommanderFeatureGate.cs` | allowlist and the `initialized` / `manuallyUnlocked` state deleted; `AdvancedFeaturesEnabled` is `!CommanderSettings.CoreModeOnly`, i.e. true on every mission by default; `MissionName` is still read (log line, core-mode bar) |
| Opt-out setting | `Core/CommanderSettings.cs` | `[General] CoreModeOnly` (default `false`) restores the old restriction: only the top bar and the CMD launcher |
| Dead path removed | `Core/CommanderModeController.cs` | `UnlockAdvancedFeatures` (the manual unlock of the old gate) and its log line are deleted (D33) |

No protocol change (14). **Acceptance (in game).** Enter Commander mode in Cold Front: the top bar with cash, caps
and the feed, the selection card and the command card (on a selection), the bottom group strip, the tactical map and
the build menu all show as they do in Escalation.

## M12 planned - command-schema alignment (audit O35-O43)

The M12 audit (O35-O43 in [09-open-issues.md](09-open-issues.md)) compared the authoritative schema
([ui/wargame-commands.md](ui/wargame-commands.md)) and the D50 mouse contract with the code. M12-A is delivered; the
rest is planned in the order below. Each slice is small and independent.

### M12-A delivered - order pick modes on the right button (O35)

| Piece | Where | Note |
| --- | --- | --- |
| Order target | `Core/CommanderOrderTargetService.cs`, `Core/CommanderInputController.cs` | arms on a fresh right press, confirms on its release, ESC cancels, left clicks never confirm; `Toggle` on the card cell/hotkey takes the pick back |
| Reinforce target | `Core/CommanderReinforceService.cs`, `UI/CommanderReinforceMenu.cs` | same right-click confirm, ESC cancel, ghost text updated |
| RELOCATE destination | `Units/CommanderMobileEmplacementService.cs`, `Core/CommanderInputController.cs` | its own pick branch: fresh right click places the trailer, ESC cancels (it had no right-click cancel at all and a right click issued a move) |
| Ghost texts | `Core/CommanderOrderTargetService.cs` | `RMB send  ESC cancel  SHIFT queues` |
| Schema | `docs/ui/wargame-commands.md` | pick-mode table (placement = left, order target = right), contextual-row hotkeys, the O34 repair wording |

No protocol change. **Acceptance (in game).** Select tanks, press `Q` (or click ATTACK): the ghost says
`RMB send  ESC cancel  SHIFT queues`; a left click does nothing; a right click sends the order; pressing `Q` again or
ESC cancels. Pick a reserve unit in the reinforce panel and right-click the ground: the unit dispenses and drives
there. Select a trailer, `RELOCATE`, right-click the spot; ESC cancels the pick.

### M12-B delivered - the tactical map joins the order path (O36)

| Piece | Where | Note |
| --- | --- | --- |
| Map cursor | `Map/CommanderTacticalMapService.cs` | `IsCursorOnMap` (docked map rectangle or the fullscreen map) and `TryGetMapCursorPoint` (projects the map cursor to a world point, one point for ground and naval orders) |
| Order point resolver | `Core/CommanderGameAccess.cs` | `TryResolveOrderPoint`: the map point when the cursor is on a map, the ground raycast otherwise - read by the console order target, the quick-reinforce target and the trailer RELOCATE destination (the ghosts follow the map cursor too) |
| Pick modes first | `Core/CommanderInputController.cs` | the pick branches run **before** the HUD/map guards, so a picked order owns the mouse on the world and on the map; a confirm is still blocked over the HUD panels (the map rectangle excepted); the map left-click camera jump is suppressed while a pick is armed |
| Map right-click | `Core/CommanderInputController.cs`, `Core/CommanderGameAccess.cs` | `HandleMapSecondaryClick` handles the docked **and** the fullscreen map: `TryGetHostileAtMapCursor` (visible map icons of hostile units, nearest first) -> attack order, else the projected point -> move order |
| Base waypoints | `Map/CommanderTacticalMapPatches.cs` | in Commander mode the base `MapControls` waypoint block is skipped on a right click and leftover base waypoint chains are cleared (they wrote destinations over the order queue) |
| Fullscreen flares | `Core/CommanderFlareService.cs` | flare placement goes through `IsCursorOnMap` too, so the fullscreen map works for flares as well |

No protocol change. **Acceptance (in game).** With the docked map open: select tanks, right-click open ground on the
map -> they move; right-click a red icon -> attack; press `Q` then right-click the map -> the attack-move target is
set and the ghost follows the map cursor; `M` (fullscreen) behaves the same and no blue base-game waypoint chain
appears.

### M12-C removed - map selection (O50)

M12-C added icon-click selection on the tactical map and was reverted after the play-test: the owner reported that it
interferes with moving the camera quickly across the map. The code is deleted again (`TryGetSelectableAtMapCursor`,
`SelectUnitsOfTypeOnMap`, the icon click branch in `CommanderTacticalMapService.Tick`, the two base-select skip
patches); the tactical map's left click is the camera jump only, selection happens in the world, and the right click
keeps issuing orders (M12-B).

### M12-D delivered - hotkeys (O38, O39)

| Piece | Where | Note |
| --- | --- | --- |
| Global build key | `Core/CommanderSettings.cs`, `UI/CommanderOverlayUi.cs` | `Keybinds/BuildMenu` (default `B`, in the bindings panel and RESET ACTIONS) toggles the build menu from `CommanderOverlayUi.Tick`, so it works with no selection and closes the reinforce sidebar when it opens the build one; it is ignored while the settings window or a text field has the focus |
| One owner per press | `UI/CommanderCommandCard.cs` | the BUILD cell shows the binding letter as a badge but does not fire it (`Cell.HotkeyFires`), so one press never toggles twice |
| Contextual row overflow | `UI/CommanderCommandCard.cs` | no disabled DISBAND placeholder any more: the cell is only added when the focused unit can actually be disbanded, so REPAIR and RESUPPLY are not pushed out of the three slots |
| Hotkey audit | `docs/ui/wargame-commands.md` | the card's letters (`E`, `Q`, `T`, `F`, `R`, `G` in the grid; `B`, `C`, `P`, `T`, `G` in the contextual row) are recorded with the selection context that owns them; no letter collides with a settings binding (`Space`, `I`, `U`, `B` are global) |

**Acceptance (in game).** With nothing selected press `B`: the build sidebar opens and closes. Select a builder: the
BUILD cell shows the `B` badge and one press toggles once. Select a unit that cannot be disband (a mission-placed
vehicle): the DISBAND cell is gone and REPAIR / RESUPPLY are visible in the row.

### M12-E delivered - `Space` (O40)

The code's behaviour is kept and the schema now states it exactly (`CommanderCameraFollowService.HandleSpaceShortcut`):

- **tap**: jump the camera to the newest alert (the last flare or friendly unit loss); with no alert, centre on the
  selection;
- **hold (0.45 s or more)**: the same alert jump, and with no alert it also switches the follow camera on and centres
  on the selection.

There is no separate birds-eye or zoom on `Space`; the camera keys are the pan bindings, the wheel (zoom, tilt with
the modifier), the middle drag (rotate) and the middle double click (reset the view, O49).

### M12-F delivered - documents (O41, O42, O43)

- the root `README.md` was rewritten for the current mod (the Commander role and wallet, factories and production,
  depots/reserve/reinforcement, builders, the order console, supply, the camera/map contract, multiplayer,
  requirements, the debug-harness note); Air Command, Supply Heli, the SAM-site tool, pinning, the road toggle, AI
  hand-back, radar coverage and the aircraft reserve are gone from it;
- the stale statements in O42 are fixed or marked superseded: the schema cross-check table in `09` (ATTACK/FIRE
  POS/REVERSE/MOVE FAST done, the wheel-follow row marked removed in M11-W), the old left-click confirm / wheel-sized
  FIRE POS / `CommanderMinimap.cs` lines in `08`, and the U15 camera bullet in `ui/commander-ui-design.md`;
- **O43** cannot be decided from the assemblies (`ExtraUiInput` polls Rewired actions only, nothing binds Mouse2 to
  them) and stays **VERIFY**: an in-game check with a profile that binds the middle button should confirm that a
  middle click in the world and over the HUD opens nothing and the base map/hold bindings do not react to it.

## M13 delivered - builder wreckage recycling (O44)

The owner asked for a salvage sink: "builder units can recycle and remove wreckage and return 20% of the unit price
to the commander by doing so." It is the same right-click-on-the-thing builder order as the M11-U/M11-V rebuild and
repair right-clicks, with a wallet payout instead of a build or repair.

| Piece | Where | Note |
| --- | --- | --- |
| Wreck registry | `Core/CommanderWreckService.cs` (new), `Units/CommanderWreckPatches.cs` (new) | a `GroundVehicle.SpawnWreckage` postfix notes the destroyed vehicle's definition and price (the paid price remembered for a Commander unit from the synced owned list, D35, otherwise `CommanderProductionRules.GetCost`); the wreck-list sweep registers every `Wreckage` in `MissionManager.listWrecks` and matches it to that note by position (the wreck appears a moment after the spawn call). Records drop when a wreck decays or is collected |
| Salvage order | `Core/CommanderWreckService.cs`, `Core/CommanderInputController.cs`, `Core/CommanderStateService.cs`, `Net/CommanderMessages.cs` | right click with a builder on a wreck (`CommanderGameAccess.TryRaycastWreck`) sends the `SalvageWreck` intent: builder id + the clicked wreck's world position (a `Wreckage` has no network id, so the server matches its own wreck nearest to that point within 12 m). The server clears what the builder was doing and drives it to the wreck, re-issued every 6 s; arrival is `WreckSalvageRangeMeters` (60 m). Any other order or STOP cancels the salvage (`CommanderOrderQueueService`), and a salvaging builder is not free for a build order (`CommanderBuildOrderService.IsBuilderAvailable`) |
| Recycle and payout | `Core/CommanderWreckService.cs`, `Net/CommanderState.cs`, `Net/CommanderNet.cs` | on arrival the server credits `WreckSalvageRefundPercent` (0.20) of the wreck's price through `CommanderEconomyService.Credit` (`salvage: <label>` feed line + `Commander salvage:` log line) and adds a synced `CommanderSalvageEntry` at the wreck's position. Every peer clears its local wreck copy near that position with `Wreckage.Disintegrate()` (colliders, `BattlefieldGrid` obstacle, wreck list entry, debris puff) - the wreckage object is spawned locally on each peer and is not networked, so a server-only call would leave the client's wreck behind. One payout per wreck; a wreck with no known price is removed for nothing |
| Base-game collector | `Units/CommanderWreckPatches.cs` | the base game's `WreckCollector.UpdateState` is parked for Commander-owned units (the M11-J pattern): it no longer drives a builder off on its own nor consumes a wreck before the player's order |
| Settings | `Core/CommanderSettings.cs` | `[Balance.Caps] WreckSalvageRefundPercent` (default 0.20, 0 or less disables salvage) and `[Balance.Construction] WreckSalvageRangeMeters` (interaction range, default 60 m) |
| Feedback and schema | `Core/CommanderStateService.cs` (`RequestSalvageWreck` adds the `SALVAGE` order marker), `docs/ui/wargame-commands.md` | a SALVAGE marker at the click, a status line on completion, and "on a wreck = recycle it" in the builder right-click list |

**Deviation from the plan above:** no synced *active* wreck list was added - the click position travels in the
intent and the server matches its wreck by proximity - and the client's local wreck copy is cleared through the
synced salvage entries instead of a wreck id. Protocol **16** (the intent and the `SalvagedWrecks` entries).

Decisions and risks:

- **Scope**: player and enemy vehicle wrecks first; building wreckage follows if it is the same `Wreckage` object,
  otherwise the registry has no price for it and it is only removed. Ordinary scenery is never a target.
- **The price is remembered, not guessed from the wreck mesh**: a Commander unit uses the price paid recorded under
  D35/D16; anything else falls back to the unit definition's `value`.
- **It is not a kill**: salvaging a wreck does not touch the kill-reward hook, caps, ownership or score; the
  destroyed unit left those when it died.
- **No double salvage**: the registry entry is consumed when the order starts or the wreck disappears, and only the
  server pays.
- **A builder right-click on a wreck is not a move**: it must win over the move order exactly as the ruin/repair
  right-clicks do, while a normal right-click elsewhere still moves.
- **Protocol**: a new `SalvageWreck` intent and the synced salvage entries; protocol **16** (as built).
- **Risks to watch**: the wreck has no stable id in the base game (match by the mod's registry id, not transform
  equality alone); a wreck can decay through `MissionManager.wrecksDecayTime` or be collected by a base-game
  collector mid-drive; a client can see a wreck the server has already removed.

Acceptance (in game): select a CEV, right-click a vehicle wreck: it drives there, the wreck is removed and the
wallet gains 20% of the wreck's price with a `salvage` feed line and log line; a second click on the same spot pays
nothing; the obstacle is gone from the path afterwards; a new move order cancels the salvage; host and client agree.
A base-game `WreckCollector` no longer sends a Commander builder off on its own.

## M14 delivered - rapid reinforcement placement (O45)

The owner asked for a repeat placement: "holding shift while placing a reinforcement point keeps the current
reinforcement selected and allows placing another one on a new point with a new click, this allows rapid placement of
multiple reinforcements." Today the quick-reinforce target mode clears the picked unit on its first confirm, so every
reinforcement needs a fresh pick in the panel.

| Piece | Where | Note |
| --- | --- | --- |
| Shift keeps the pick | `Core/CommanderReinforceService.cs` | `TryConfirmFromScreen` reads `CommanderSettings.AddToSelection.IsPressed()` (the same Shift the order queue uses, D40): with Shift held the intent is sent and `unitKey` is kept (only `clickArmed` resets, so a held button never places twice); without Shift the mode ends after the placement |
| Ships too | same | the ship launch point follows the same rule, so several ships can be launched on separate water points |
| Ghost and hint text | `UI/CommanderReinforceMenu.cs`, `Core/CommanderReinforceService.cs` | the ghost reads `RMB send  SHIFT keeps  ESC cancel` and the panel hint and the targeting status mention Shift |
| Out of stock | `Core/CommanderReinforceService.cs` (`HasReserveLeft`) | the kept pick stays armed only while the reserve holds stock beyond the queued dispenses (`CommanderState.DispenseQueues`); `Tick` ends the mode with a status line once it runs out, so it never sits armed on a unit that cannot come. The server still decides (U17) |

Decisions and risks:

- **Shift is the existing queue modifier** (D40, `AddToSelection` = LeftShift), so the repeat rule adds no new binding
  and matches "Shift+right click queues" on console orders.
- **A fresh click is still required per placement**: the confirm resets `clickArmed`, so holding the right button
  cannot place several reinforcements on one press, and the click that picked the panel row still cannot confirm.
- **ESC still cancels** the repeat mode (and any other order or closing the mode drops the kept pick).
- **No protocol change**: this is client-side target-mode state only; the intents and the server dispense/launch
  logic are unchanged.
- **Risks to watch**: a kept pick must not survive a scene change or the reserve emptying; the ghost must keep
  telling the player which unit is still armed after each placement.

Acceptance (in game): open QUICK REINFORCE, pick a unit, hold Shift and right-click a point: the unit is dispensed
and drives there, the ghost still shows that unit, a second Shift+right click sends another to a new point; releasing
Shift and right-clicking ends the mode; ESC cancels at any time; the same works for a ship on water; reserve stock
decrements per placement and an empty reserve ends the mode with the status message.

## M15 delivered - trailer towing, container transport and paired spawns (O48)

The owner asked for the base game's immobile payloads to be moveable by the right hauler and for the ownership of
the two classes to be data-driven: "a tractor should be able to pull an otherwise immobile trailer like the
\"hlt-cram\", \"stratolance r9 launcher\", \"hlt-hel\". A flatbed should be able to load and transport a container like
vehicle like the \"slmmr-a3 sam\", \"ram45 sam launcher\", \"sky sentry aaa\", \"radar container\", \"r9 stratolance
sam launcher\". Make a yaml list to customize what is trailer like and what is container like. make trailers spawn with
a tractor that pulls them. make containers spawn with a flatbed that transports them. This prevents them from just
clogging up the spawnpoint."

Today `CommanderMobileEmplacementService` already relocates a trailer: `CommanderGameAccess.IsTrailerVehicleDefinition`
finds it by the `manpower == 0` heuristic, `TryFindTractor` accepts **any** hauler (tractor or flatbed) within 300 m,
and the trailer is removed/restored around a 10 s load and unload. There is no container path, no data file, and a
spawned trailer is left standing immobile on the depot apron.

| Piece | Where | Note |
| --- | --- | --- |
| Unit class catalog | `Core/CommanderUnitClassCatalog.cs` (new) | reads `BepInEx/config/NuclearOptionCommander.classes.yml` (`trailers:` / `containers:`, `- item` lines, comments and quotes) and matches case-insensitively against `jsonKey`, `code`, `unitName` and the label; writes the defaults when the file is missing, re-reads on a timestamp change, logs an entry that matches no vehicle once (checked from the state tick), and treats a definition in both lists as a trailer (overlap logged) |
| Class-matched hauler | `Units/CommanderMobileEmplacementService.cs` | `CommanderUnitClassCatalog.CanHaul`: a tractor (`HLT-T`/`Truck2-T`) pulls a trailer, a flatbed (`HLT-L`/`Truck2-L`) carries a container. `TryFindTractor` picks only the matching family; RELOCATE brings in the nearest matching hauler **anywhere** (no 300 m limit - the manual LOAD keeps it), and the RELOCATE tip names the hauler class |
| Paired spawn | `Core/CommanderPairedSpawnService.cs` (new), `Core/CommanderDepotService.cs`, `Core/CommanderStartingForceService.cs` | `TryPairSpawnedUnit` runs for the dispense / quick reinforce and the starting force: a trailer-like payload spawns a tractor, a container-like one a flatbed, **in front of the depot** (`ComputeHaulerSpawn`: the depot gate transform, 36 m along the exit rail or beyond the payload, depot yaw, ground-snapped). The hauler definition comes from the faction roster first and every loaded `VehicleDefinition` as a fallback. The payload is **put on the hauler at once** (`StartLoadedCarryJob`), driven to the clicked point or 90 m along the depot's exit rail (`ComputeClearApronPoint` - the old "away from the map centre" direction could point into water and lose the payload) and **set down behind the hauler** (`RelocationJob.BehindTractor`: half of each body's length + 6 m, facing the hauler's heading - never intersecting it). The depot gives a paired payload no order of its own; the hauler is Commander-owned, uncharged and **commandable** (`ReleaseForPlayerOrder`). A carry that cannot reach its destination times out (240 s) and sets the payload down where the hauler stands |
| Carry model | `Units/CommanderMobileEmplacementService.cs` | the relocation job's destination became optional and gained a `Carried` stage: after the 10 s load the hauler holds the payload with no destination until `UNLOAD` sets it down; a hauler waiting with a payload is not a reserved hauler for the move-order filter, so the player drives it with normal move orders (`IsWaitingWithPayload`). The payload is removed while carried and restored with its ammo, rearmer capacities and radar state |
| LOAD / UNLOAD cell | `UI/CommanderCommandCard.cs`, `Units/CommanderMobileEmplacementService.cs` | one contextual cell on a selected hauler: `LOAD` when a payload of its class stands within 300 m (`BeginLoad`), `UNLOAD` while carrying (`BeginUnload`, 10 s, sets it down on the spot). Both are host-only like RELOCATE |
| Category label | `Core/CommanderGameAccess.cs` | `GetVehicleCategoryLabel` reads the catalog first (`Trailer` / `Container`), the `manpower == 0` heuristic only for a unit the lists do not name |

As built: the payload's road/direct-path handling while carried needed no change (the payload is removed while
carried, so only the hauler travels), and the reserve panel adds no extra class marker beyond the selection card's
category label. No protocol change.

YAML example (written as `BepInEx/config/NuclearOptionCommander.classes.yml`):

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

Decisions and risks:

- **The YAML list is authoritative for the two classes** (D53): with the file present only its entries are towable or
  carryable; the defaults are the starting file so a player can add modded units (for example Aryx's Serval family)
  without a rebuild. A definition can only be in one class; if it appears in both, `trailers` wins and the overlap is
  logged.
- **Pairing is at spawn, not at production**: the factory still produces only the payload into the reserve; the hauler
  appears when the payload is dispensed (or seeded as a starting unit), so the reserve cap and the price stay per
  payload.
- **The hauler is not free money**: it is owned and commandable, counts against the field cap, and stays in the world
  if the payload is destroyed; the pair needs two free slots or the dispense waits (U17).
- **No base-game trailer mechanic exists**: all of it remains mod-driven; the base game's convoy/AI must not order a
  reserved hauler (the existing destination-block patch covers it).
- **LOAD / UNLOAD is a manual contextual cell** beside RELOCATE (owner request): `LOAD` on a hauler with a matching
  payload in range, `UNLOAD` while it carries one, mouse-only like REPAIR and RESUPPLY, and it is the reason the
  contextual row needs the M12-D overflow rule rather than dropping a fourth cell.
- **Risks to watch**: modded payload prefabs may have their own `UnitCommand` or collider layout; a warp/remove during
  load must restore the payload if the hauler dies (the existing `RestoreTrailer` path); the payload's `manpower == 0`
  heuristic does not catch a container with crew, which is exactly why the YAML list replaces it; a YAML typo is
  reported in the log and that entry is ignored.

Acceptance (in game): edit the YAML, reload the session: a listed trailer shows `RELOCATE` and is pulled only by a
tractor, a listed container is loaded and carried only by a flatbed, an unlisted vehicle is refused with the reason;
right-click `RELOCATE` with the matching hauler within 300 m: the payload is loaded, driven to the point and restored;
select the tractor or the trailer/container and use the contextual `LOAD` / `UNLOAD` cell: the payload is picked up,
the hauler can be moved anywhere and the cell reads `UNLOAD` to set it down; dispense a trailer/container from a depot:
the tractor/flatbed spawns with it and drives it away from the apron; host and client see the same payload and hauler,
and the spawn point is free for the next dispense.

## M17 delivered - visible payload transport and queued LOAD / UNLOAD (O51, D56)

The owner's play-test after M15 reported that the trailer still intersected the tractor and was flung around by
physics, the container was invisible while transported, and LOAD / UNLOAD were not queueable commands; newly
spawned or unloading tractors/flatbeds also spun in place.

| Piece | Where | Note |
| --- | --- | --- |
| Visible attachment | `Units/CommanderCarryVisualService.cs` (new) | a trailer is placed behind the tractor from the two prefabs' local renderer bounds plus a 2 m gap; a container sits on the flatbed deck. While attached the payload's colliders are disabled and its rigidbody frozen (`isKinematic`, no gravity, zero velocity), so it can never intersect the hauler or be thrown by physics; every peer places it from the synced carry entry |
| Carry state | `Net/CommanderState.cs`, `Net/CommanderNet.cs` | protocol **17**: `CommanderCarryEntry` (hauler id, payload id, mode, stage, progress, payload name) in `CommanderState.Carries`, plus the order kinds `Load` (7) and `Unload` (8) |
| Carry service | `Units/CommanderMobileEmplacementService.cs` | keeps the attachment records, the 10 s load/unload timers, the server-side payload hold/release and the carry sync. The old remove/restore job is gone: the payload stays alive with its ammo, radar and ownership. `BeginLoadOrder`, `TryStartLoading`, `TryStartUnloading`, `AttachPayloadNow`, `CancelHandlingForOrder` and `SetDownPayloadSafely` are the queue's hooks |
| Queue integration | `Core/CommanderOrderQueueService.cs`, `Core/CommanderOrderTargetService.cs`, `Units/CommanderMoveService.cs`, `Core/CommanderInputController.cs` | `LOAD` and `UNLOAD` are normal queue heads (Shift appends). `LOAD` fast-moves on roads to the payload when out of reach, handles 10 s and attaches; `UNLOAD` drives past the drop point by the body separation, handles 10 s and sets the payload on the clicked spot. Right-clicking a matching payload with an empty hauler queues `LOAD` directly; the ninth grid cell is `LOAD`/`UNLOAD` (`L`) and uses the order-target pick. RELOCATE queues `LOAD` + `UNLOAD`; a paired spawn attaches at once and queues `UNLOAD` only when a reinforcement target was clicked (a plain depot dispense stays loaded and idle) |
| Indicators | `UI/CommanderSelectionCard.cs`, `UI/CommanderCommandCard.cs` | a `TRANSPORT` line on the unit card (`LOADING 42%` / `TOWING name` / `CARRYING name` / `UNLOADING 42%`); the grid cell keeps only `LOAD` / `UNLOAD` plus a progress bar while handling (no stage text), the visible attached payload is the world indication, and no 3D label is drawn over the hauler |
| Spin fix | `Core/CommanderPairedSpawnService.cs`, `Units/CommanderMobileEmplacementService.cs`, `Core/CommanderOrderQueueService.cs` | a spawned hauler is no longer held at spawn; handling calls `SetHoldPosition(true)` (`StopImmediately`) and never writes a destination equal to its own position; driving releases hold before writing the destination |

Design decisions and risks: the payload stays a live object instead of being despawned (D56), so its identity and
equipment survive the trip and the HUD can always name it; the cost is that clients must render the attachment
themselves from the synced carry entry (they do, in `CommanderCarryVisualService`) and the payload is invulnerable
while attached because its colliders are off. A carry whose hauler is lost releases the payload where it stands; a
LOAD or UNLOAD that cannot reach its point within the queue timeout (240 s) is released/set down instead of trapping
the payload. Tests are the in-game acceptance below; no automated tests exist for scene objects.

Acceptance (in game): right-click a trailer with an empty tractor selected from far away: the tractor fast-moves by
road to it, shows `LOADING` with progress on its unit card, attaches it visibly behind itself and the unit card
reads `TOWING <name>`; the trailer never intersects or gets flung. The same with a flatbed and a container shows the
container on the flatbed and `CARRYING <name>` on the card. Select the loaded tractor, press `UNLOAD` (`L`),
right-click a terrain point: the tractor drives past the point, shows `UNLOADING` progress and leaves the trailer on
the spot; Shift+right click queues it behind a MOVE. Dispense a trailer/container at a depot: the hauler spawns
without spinning, stays loaded and idle (no automatic unload); quick-reinforce it to a point: the hauler drives
there and unloads. Host and client see the same attached payload and card note.

## M16 delivered - fix pass: REVERSE and artillery fire control (O46, O47)

Two play-test reports after M14/M15, each with a concrete code path.

**As built (M16):**

- **M16-A - REVERSE** (`Units/CommanderReverseService.cs`, `Units/CommanderReversePatches.cs`): the cause was the
  ground-vehicle job itself. A held unit has no steering path, so the job's input pass resets throttle to 0 and then
  sets `brake = 1 - |throttle|`; the full brake cancelled the rigidbody velocity the old drive wrote, and a
  stationary vehicle's rigidbody is also parked kinematic. The patch runs as a postfix on
  `GroundVehicle.UpdateJobFields` (main thread, before the job is scheduled) and writes the native
  `GroundVehicleFields` block through `PtrAllocation<GroundVehicleFields>`: `reverseTimer` is held above zero so the
  job itself sets throttle -1 (and brake 0), and the stationary latch is cleared so the body stays dynamic. The
  service still clamps the hull yaw (tail toward the point) and the backing speed (10 m/s, easing off over the last
  metres). One log line at the start names the body state, hold flag and simulation side.
- **M16-B - artillery fire control** (`Core/CommanderArtilleryService.cs`, `Core/CommanderOrderQueueService.cs`):
  an owned piece is classified as indirect fire by `MobileArtilleryAI`, then the prefab's `AimSolver.artillery` flag,
  then weapon data (a non-missile/bomb/energy gun with at least 2 km range and at most 700 m/s muzzle velocity);
  the path is logged once per piece. A no-AI piece now gets the same parked behaviour (turrets unstowed, held when
  idle, elevation ceiling and firing cones widened), the mod's own station target for FIRE POS and for ATTACK (the
  nearest observed hostile inside gun range, since the base-game search is blocked for it), and the lobbed aim
  solver. ATTACK / FAST ATTACK destinations are replaced by a stand-off point at 85% of the gun's range along the
  line from the clicked target to the piece (or the piece's current position when it is already inside that
  envelope), used by the initial apply, the arrival check and the resume/reissue paths, so the piece stops at range
  instead of driving into close quarters. Unowned base-game artillery is untouched.

The original plan follows:

### M16-A - REVERSE turns but does not back up (O46)

The owner reported the reverse order turns the vehicle right but it never gains reverse speed and stays in place.
`CommanderReverseService.Drive` (M11-H, O8) writes `Rigidbody.angularVelocity` for the yaw and
`Rigidbody.linearVelocity` for the backing speed, while `CommanderOrderQueueService.ApplyHead` has already set
`HoldPosition = true` and stopped the unit. The yaw is visible, so the angular write reaches the body; the linear
write does not move it. Likely causes to fix in order: the base game's `GroundVehicle` job physics (`JobFields` /
`GroundVehicleFields.velocity`, hold/brake inputs) overwrites or cancels the rigidbody linear velocity each fixed
step; `rb.isKinematic` or a zero-mass/constraint setup on some vehicles; and the target-facing yaw sign letting the
hull keep turning to the right. Work: drive the body through the game's own ground-vehicle input/velocity fields (or
release hold/brakes while reversing) as `CommanderDirectPathService`/`CommanderFacingService` do, verify on a CEV,
flatbed and tank that the unit backs toward the point and stops within tolerance, and add one log line with the
applied velocity and body flags when a reverse order starts. Acceptance: select a tank, press `G`, right-click a point
behind it: it turns its tail to the point, backs up at reverse speed and stops there.

### M16-B - artillery FIRE POS and ATTACK on modded indirect-fire units (O47)

The owner reported FIRE POS still does not work and ATTACK also does not: the piece tries to go into close-quarters
combat, tested with the Aryx mod's Serval mortar. In the current code `CommanderArtilleryService.Tick` only handles a
Commander-owned unit when `FindAi(unit)` finds a `MobileArtilleryAI`; a modded mortar without that component is
skipped before `UpdateFireControl` can push a FIRE POS station target, before `Park` can hold it, and before
`EnsureIndirectFireCapability` raises the elevation ceiling. `UpdateFireControl` also leaves an ATTACK to the base
game's target search, and the order queue's ATTACK destination is the clicked point, so with no stand-off rule the
mortar drives all the way there. Work: identify an owned indirect-fire piece by its weapon data (`WeaponInfo` range,
artillery category or the new YAML class list) rather than `MobileArtilleryAI` alone; run the mod's own station
target and lob solver for FIRE POS without the AI component; give ATTACK a stand-off point at the gun's max range
(or the last firing position) instead of the exact click; hold position and keep the turret unstowed; log which path
a piece took. Acceptance: an owned Serval (and a base-game artillery piece) on FIRE POS drives into the circle, stops
and shells observed enemies inside it with a lobbed arc; on ATTACK it stops at range and engages instead of driving
into close combat; without an order it holds fire.

## M11-T..M11-W delivered - the artillery arc, the builder right-clicks and the mouse contract (O29-O32)

The owner's pass after M11-R/M11-S.

| Piece | Where | Note |
| --- | --- | --- |
| Lob solver | `Core/CommanderArtilleryService.cs` | the launch elevation in [45 degrees, the ceiling] is found with the base game's own `Kinematics.TrajectorySim` (a coarse grid, then a golden-section refine), accepted when it lands within the target's radius, and cached per target for 2 s or 25 m of movement; the base game's analytic high root stays as the fallback when the simulation cannot run |
| Indirect-fire capability | `Core/CommanderArtilleryService.cs` | the turret's elevation ceiling is raised to 89 degrees and its non-exclusion firing cones are widened to it (a cone built for flat fire clamped the lob vector back down and the turret then never fired) |
| Arrived attackers | `Core/CommanderOrderQueueService.cs` | an ATTACK / FAST ATTACK that has arrived keeps the unit under an engage order (cleared by the next order, STOP or a foreign destination), so a Commander artillery piece keeps fighting and lobbing from where it stands |
| Ruin list | `Core/CommanderRuinService.cs` | every peer derives the ruins of the Commander's own buildings from the synced owned-buildings and factory lists (position, yaw and product cached while they stand), so host and client agree without a wire change |
| Rebuild order | `Core/CommanderStateService.cs`, `Core/CommanderConstructionService.cs`, `Core/CommanderInputController.cs` | right-click a builder on a ruin sends `RebuildStructure`; the server places a normal build order on the ruin's spot and yaw, charged at full price, with the selected builder |
| Repair order | `Core/CommanderRepairOrderService.cs`, `Units/CommanderRepairPatches.cs` | right-click a builder on a damaged friendly structure sends `RepairUnit`; the server pins the structure as the builder's repair target, drops what the builder was doing, drives it there and lets the base game's own 5 s repair tick heal it. The damage test is the mod's own (`IsDamagedStructure`: any part below full health) and the base game's repair is enabled for a prefab that never flagged itself repairable (O34) |
| Mouse contract | `Camera/CommanderCameraPatches.cs`, `Camera/CommanderRtsCamera.cs`, `Core/CommanderRadialMenuPatch.cs`, `Core/CommanderSettings.cs` | the wheel no longer selects a unit and enters the follow camera; the wheel + tilt modifier (`CameraTiltModifier`, Alt by default) tilts between 20 degrees and the birds-eye view; a middle double click resets the view to the standard perspective (78 degrees after the play-test, O33; pan and rotation, O49); the base game's radial menu is kept shut in Commander mode |
| Schema docs | `docs/ui/wargame-commands.md` | the mouse contract table is the authoritative schema (D50) |

Protocol **15** adds the two intents (`RebuildStructure`, `RepairUnit`). **Acceptance (in game).** Give a Commander
artillery piece an ATTACK on a target behind buildings: the barrel climbs past 45 degrees and the rounds clear the
obstacle. Destroy an own factory, select a CEV and right-click the ruin: the factory is ordered again for its price.
Damage a friendly structure, right-click it with a CEV: the CEV drives there and the structure slowly repairs.
Turn the wheel over a friendly unit: the camera zooms, nothing is selected. Alt+wheel tilts, a middle double click
flips to the birds-eye view, and a middle click over the world opens nothing. The default view is the steep 78 degree
command perspective (O33).

## M11-R and M11-S delivered - clickable factories and FAST ATTACK reinforcements (O27, O28)

Two owner requests from the play-test after M11-Q.

| Piece | Where | Note |
| --- | --- | --- |
| Factory control test | `Core/CommanderGameAccess.cs` | `IsCommanderControlledFactory` - a building with a `Factory` component whose id is in the synced `CommanderState.Factories` list: the Commander's own constructed factory or a mission factory he tasked. Read from the synced state so host and client select the same buildings |
| Selection and marker | `Core/CommanderGameAccess.cs` | `IsCommanderMarkerUnit` returns that test for factory buildings (it used to return a flat `false`) and the factory early-out in `ShouldTrackUnit` is gone, so a controlled factory gets a world marker and is clickable through the building collider or the marker. Every other factory stays unselectable and unmarked |
| Pause switch | `UI/CommanderCommandCard.cs` | unchanged and now reachable: with a factory selected the card shows the product and state (`PAUSED BY YOU`, `OUT OF CASH`, `RESERVE FULL` or the percentage), `PAUSE` / `RESUME` on `P` for an own factory, `RELEASE` for a tasked one. A manual pause holds the factory indefinitely, independent of wallet and reserve |
| Reinforce order | `Core/CommanderDepotService.cs` | `IssueReinforceOrder` sends the freshly dispensed unit to the reinforce target as a `FastAttack` queue order (roads + stop-and-engage, marker and synced queue entry included) instead of `TrySetDestination`; the plain destination is kept as the fallback for a unit the queue refuses |

No protocol change (the pause state and the order queue are already synced, 14 and 13). **Acceptance (in game).**
Build a factory, click the building: the card shows the product and `PAUSE`; `P` or a click on `PAUSE` reads
`PAUSED BY YOU` and the reserve stops filling. Open the reinforce menu, pick a unit and click a point: the unit
appears with a FAST ATTACK marker and drives there by road.

## M11-P delivered - the FRONT indicator on placement (O22)

The owner asked for a "front" indicator on the building while placing it, to help with buildings that have an exit
like the vehicle depot.

| Piece | Where | Note |
| --- | --- | --- |
| Front marker geometry | `Core/CommanderConstructionService.cs` | `GetFrontMarker(groundCentre, yaw, buildingKey, out frontPoint, out isExit)`: the footprint's forward edge (6 m outside) by default; when the prefab carries a `VehicleDepot` with a `spawnTransform`, that transform's position and direction relative to the prefab root are used, so the marker follows the real exit rail and the placement yaw turns it exactly as the spawn rotation turns the building |
| Drawing | `UI/CommanderBuildMenu.cs` | `DrawFrontMarker` draws an arrow (shaft + two head strokes) from the footprint centre to the tip in the footprint's own colour (green legal, red illegal, cyan selected, amber pending); it is called from `DrawFootprint`, so the placement ghost and the amber pending-order footprints both show it and the wheel rotation turns it with the building. **The text tag was removed on the owner's request**: the arrow alone is enough |

No protocol change (14). **Acceptance (in game).** Pick Vehicle Depot in BUILD: the footprint shows the front arrow
pointing at the side the vehicles will spawn from; scroll the wheel - the arrow turns with the footprint.
Pick a factory: the arrow sits at the forward edge. After placing, the amber footprint keeps its arrow.

## M11-O delivered - buildable supply structures (O21)

The owner asked for the base game's supply buildings to be constructible: "Munitions Depot, Munitions Bunker and
Vehicle Depot", with the munitions stores starting full.

| Piece | Where | Note |
| --- | --- | --- |
| Catalog | `Core/CommanderFactoryCatalog.cs` | `SupplyKeys` (`ammoDump`, `ammunitionBunker`, `VehicleDepot1`), `IsSupplyKey`, `GetAvailableSupplyKeys`, `IsAllowedBuildable` accepts them as `Building` prefabs (same spawn path as a factory: destructible, repairable, counted against the building cap), `GetBuildCost` cases |
| Costs | `Core/CommanderSettings.cs` | `StructureCostAmmoDump` 60, `StructureCostMunitionsBunker` 90, `StructureCostVehicleDepot` 150 (build time follows the cost through `ConstructionSecondsPerCash`, 30 / 45 / 75 s) |
| Stocking | `Core/CommanderSupplyService.cs`, `Core/CommanderConstructionService.cs` | right after `Spawner.SpawnBuilding` a supply structure is filled: every `Rearmer` set to `GetMaxCapacity()` and broadcast with `Unit.RpcUpdateRearmerCapacity`; every `WarheadStorage` set to the prefab's saved warhead count through its synced `Networknumber` |
| Build menu | `UI/CommanderBuildMenu.cs` | a SUPPLY section under FORTIFICATIONS with the same cost + build-seconds rows; the pending-build cards read "supply structure" instead of "fortification" |

**Base game names:** `ammoDump` is the game's "Ammo Dump" (an open stockpile that resupplies units within 300 m -
the owner's "Munitions Depot"), `ammunitionBunker` the "Munitions Bunker" (ammunition and nuclear warheads, 300 m)
and `VehicleDepot1` the "Vehicle Depot". A built vehicle depot registers itself with the faction through the base
game's own `VehicleDepot.OnStartServer`, so depot dispensing, reinforce and disband pick it up without any extra
bookkeeping. No protocol change (14).

**Acceptance (in game).** Open BUILD: the SUPPLY section lists Ammo Dump, Munitions Bunker and Vehicle Depot with
cost and build seconds; placing one sends a CEV, which drives there and raises it; the munitions stores come up with
a full ammo capacity (the log prints `Commander supply: <name> stocked - <ammo> ammo capacity, <n> warhead
storage(s)`), units can resupply from them, and the built vehicle depot appears in the reserve/reinforce flow as a
dispense point.

## M11-N delivered - the builder drives out of the footprint and builds (O20)

The play-test after M11-M reported a builder that "gets sometimes confused and spins in place inside the building
zone instead of driving out and starting building". Three base-game steering rules the build order tripped over,
and what the mod does about them now:

| Rule in `PathfindingAgent` | What it did to a build order | Fix |
| --- | --- | --- |
| `Pathfind` ignores a destination within **10 m** of the previous one | the build order recomputes its approach point from the builder's current position, so a re-issue a few metres away never reached the pathfinder and a dropped waypoint stayed dropped | the build order travels on the mod's direct route (`CommanderDirectPathService.TrySetCrossCountry(builder, order.Hq, true)`), whose `Shortcut` replaces the waypoint on every issue; the mode is cleared when the order ends (complete, cancel, release, stuck timeout) |
| `GetSteerpoint` drops a lone waypoint that is **behind the hull inside 60 m** (the steering has no reverse) | a builder that overshot into the footprint - the exit point behind it - lost its waypoint and stopped there for good | `FaceDestination` pivots the hull toward the destination with `CommanderFacingService` before the move is issued, so the waypoint is accepted and the vehicle drives off |
| `GetFootprintApproachPoint` picks the **nearest** edge | recomputing the exit from the moving builder every tick flipped the chosen edge between the two nearest ones and turned the builder back and forth on the spot (the spin) | the exit point is chosen once and kept on the order (`HasExitTarget` / `ExitTarget` / `ExitBuilderId`) until the builder is out; it is aimed `ExitStandoffMeters` (10 m) outside the outline, so stopping the game's 5 m short still ends outside, and it is re-issued every tick while inside |

`OutlineTouchToleranceMeters` went from 10 m to 15 m: the steering drops the waypoint 5 m short of the 6 m standoff
point and the vehicle then brakes a few metres more, so the builder comes to rest clearly outside the footprint and
still counts as touching the outline.

**Acceptance (in game).** Place a building, let the CEV drive at it, and put the footprint over the CEV so it ends
up inside: it turns, drives out through the nearest edge and starts building; the build progress starts as soon as it
is out. A CEV approaching a site that is behind it turns toward it instead of standing still. No protocol change (14).

## M11-M delivered - fix pass after M11-K (O15-O19)

The play-test after M11-J/M11-K reported errors in the mod's log, a builder that would not build or follow orders,
and a FIRE POS barrage that kept trying a flat line of fire. Every point is fixed; **no protocol change** (14).

| Report | Root cause | Fix |
| --- | --- | --- |
| The mod throws a `NullReferenceException` every 0.5 s (1105 times in the session log, `CommanderBuildOrderService.AssignWaitingOrdersFor` -> `Component.get_transform`) | `CommanderConstructionService.CollectFreeBuilders` **appended** to the caller's scratch list and never cleared it, so the list kept every builder it had ever seen; a builder destroyed since then threw on its `transform` access, and the exception aborted the rest of the server tick (order queue, artillery, snapshots) | the collector clears its buffer (the convention the other `Collect*`/`Copy*` helpers follow) and skips null entries; the pairing loop also skips a builder that is gone (`O15`) |
| The mod throws a `NullReferenceException` with `MapIcon.HighlightIcon` / `Graphic.set_color` on a mission end or scene change (`CommanderSelectionService.DeselectAll`) | the game's own `DynamicMap.DeselectAllIcons` / `DeselectIcon` / `SelectIcon` touch the icon UI graphics, which are already destroyed while the scene is unloading | the icon calls go through guarded helpers that skip while a scene is loading and catch-and-log a failure (throttled), so a cosmetic icon can never abort a selection reset (`O16`) |
| The builder CEV does not follow orders and does not build; right-clicking a planned building should be the build command | three causes on top of the tick exception: the base game's `Repairer.SearchForRepair` re-tasks any builder to a damaged structure every 30 s, a builder with a mere repair *target* counted as "repairing" and was never picked for a build order, and a right-click on the footprint only did something with a builder selected | the repair search is skipped while the builder has a Commander order (a planned building or a queued order) and `ClearRepairTarget` drops a running repair, `IsRepairingOrder` now means a repair actually in progress, `IssueMove` drops the repair job, and a right-click on a planned footprint always assigns - the selected builder, or the closest free one (`O17`) |
| Repair should be switchable off for a builder so it only builds | the repair cell only toggled priority <-> nearest | `CommanderRepairService` has three modes - **REPAIR: PRIORITY / NEAREST / OFF** - cycled from the command-card cell; OFF skips the repair search and drops the running repair (`O18`) |
| FIRE POS artillery keeps resolving a flat line of fire and never shoots over terrain | the base game's `AimSolver.GetAimVector` uses its lobbed branch only when the prefab's artillery flag and the alternating high-trajectory switch line up; the turret's firing check refuses to shoot while terrain blocks the line of fire, so a piece behind a hill never fired | `AimSolver.GetAimVector` prefix for Commander artillery (its FIRE POS area target or an engage order): the high root of the base game's own artillery ballistics (`90 - low`), used while it is at or above **45 degrees**; the turret's `maxElevation` is raised to 85 degrees when the prefab stops flatter, and the base game's aiming, slew, lock, firing check and replicated shot stay as they are (`O19`) |

### M11-M, the details

| Piece | Where | Note |
| --- | --- | --- |
| Builder list collector | `Core/CommanderConstructionService.cs`, `Core/CommanderBuildOrderService.cs` | `CollectFreeBuilders` clears `into` and skips a destroyed unit; the pair loop skips a null builder before touching its transform. `CopyOwnedUnitIds` clears its buffer too (same convention) |
| Map icon guards | `Units/CommanderSelectionService.cs` | `DeselectAllMapIcons` / `DeselectMapIcon` / `SelectMapIcon`: skip when `NetworkManagerNuclearOption.IsLoadingScene`, catch and log (one warning per 10 s) |
| Repair modes | `Units/CommanderRepairService.cs`, `Units/CommanderRepairPatches.cs`, `UI/CommanderCommandCard.cs` | `CommanderRepairMode` Priority/Nearest/Off per unit id; `SearchForRepairPrefix` returns early for OFF and for a builder on a build order (clearing the target); `ClearRepairTarget` drops `unitToRepair`/`repairInProgress`; `IsRepairingOrder` counts an actual repair in progress only; the card cell cycles the three modes |
| Builder take-over | `Core/CommanderBuildOrderService.cs`, `Core/CommanderInputController.cs` | `IssueMove` clears the repair job before sending the builder to the site; `HandleSecondaryClick` treats a right-click on a planned footprint as the build command with or without a builder selected (id 0 = closest free builder, the same call the selection card's BUILD HERE makes) |
| High-angle artillery | `Core/CommanderArtilleryService.cs`, `Units/CommanderArtilleryPatches.cs` | `TryGetHighAngleAim` computes the lobbed direction from the base game's artillery formula (`muzzleVelocity`/`GetMaxSpeed`, `gravMult`, `artilleryDragCoef`, range fraction), takes the high root, requires >= 45 degrees and a turret ceiling that reaches it, and logs one line per piece/target; `EnsureElevationCeiling` raises `Turret.maxElevation` to 85 degrees on an owned piece; the `AimSolver.GetAimVector` prefix applies it only to owned artillery while its FIRE POS area target or an engage order allows fire |

**Acceptance (in game).** The log has no per-tick `NullReferenceException` from the build pass and no icon exception on
a mission end. Place a building and right-click its amber footprint with or without a CEV selected: the CEV drives to
the site and builds it, and it does not drive off to repair a structure on the way. The REPAIR cell on a CEV cycles
PRIORITY -> NEAREST -> OFF; with OFF the CEV stays on its orders and never drives to a damaged structure. FIRE POS on an
artillery piece behind terrain: the log shows `Commander artillery: ... lobs at <angle> degrees`, the barrel elevates
45 degrees or more and the shell lands on the target inside the circle.

### M11-D, M11-E, M11-J, M11-K

| Slice | Content | Note |
| --- | --- | --- |
| M11-D | `I` unit information panel with colour bands | **delivered**, see the M11-D section at the top (the field inventory is there too) |
| M11-E | Four flare types from buttons under the map, synced flare events, smoke + map marker, message and audio alert; `Space` jumps to the last flare or unit loss | **delivered**, see the M11-E section at the top |
| M11-J | The base-game artillery AI must not move or auto-fire Commander-built artillery | **delivered**, see the M11-J/M11-K section above |
| M11-K | FIRE POS as a real barrage | **delivered** with M11-J: the area assigns the nearest detected enemy inside the circle as the station target |


## M1 delivered

Built as planned, with these concrete choices now in the code:

| Piece | Where | Note |
| --- | --- | --- |
| State DTO | `Net/CommanderState.cs` | Plain data, definition names only, ceilings on every list, `IsSane` for a received copy |
| Wire structs | `Net/CommanderMessages.cs` | `CommanderHelloMessage`, `CommanderIntentMessage`, `CommanderSnapshotMessage` |
| Transport | `Net/CommanderNet.cs` | Message ids, writer/reader delegates, send/receive; one JSON-free snapshot per change |
| Handshake | `Net/CommanderHandshake.cs` | `/nocommander` server command descriptor + client hello, `nocampaign` pattern (D24) |
| Authority | `Core/CommanderStateService.cs` | Server owns state per faction, applies intents, heartbeats; client keeps a received copy |
| Harness | `Core/CommanderDebugPatch.cs` | Temporary: F9 claim/release, F10 +1000 cash, corner label |
| Wiring | `CommanderPlugin`, `CommanderModeController` | Registration at plugin load, tick every frame, reset on scene change |

Details worth remembering when M2 starts:

- **Protocol** is `CommanderState.CurrentProtocol` (1). A hello, intent or snapshot on another version is dropped.
- **Owner identity** is `Player.PlayerIndex` (the game numbers players from 1, and 0 means "unassigned" in its own
  save data, so 0 is a safe "role unclaimed"). The claimant's display name travels alongside for the UI only.
- **Intents carry no faction.** The server derives the faction from the sending connection's `Player.HQ`, so a
  client cannot address another faction's state.
- **The role belongs to the faction** (D23): `VerifyOwner` runs on the 10 s server heartbeat and, if the claimant
  is no longer among `FactionHQ.GetPlayers(false)`, only clears the owner - the wallet, reserve and everything
  else survive and the role becomes claimable again.
- **Snapshots** go to modded peers in that faction only. Spectators get nothing (they cannot act on it; this is
  not a display feature).
- **Heartbeat** re-sends the whole snapshot every 10 s, which doubles as the late-joiner recovery.
- **A build dependency was added**: `Mirage.SocketLayer.dll` is required by Mirage's `Send`/`INetworkPlayer`
  overloads, so `NuclearOptionCommander.csproj` now references it next to `Mirage.dll`.
- **The csproj needs a rebuild after a game update** only for that one extra assembly, nothing else changed.

### M1 acceptance (in-game check, not yet run here)

1. Host and one modded client, same faction: F9 on the host claims; both labels show the same owner, cash and
   revision.
2. F10 on either side changes the cash identically on both, revision increases.
3. F9 on the client releases; both labels show `owner none`, cash retained.
4. Client claims first, host tries: the host is refused with "already commands this faction" in the log, and both
   labels show the client as owner.
5. A **vanilla** client in the same session: no disconnect, no error points in the host log.
6. Dedicated server: same as 1-3, driven from a modded client.
7. Client leaves the faction: within 10 s the host label shows `owner none` again, cash unchanged.

### Still missing from M1 by design

No wallet logic, no income, no kill hook, no reserve, no UI beyond the debug label. `CommanderDebugPatch.cs` is
temporary and goes away with the real Commander UI in M2+.

## M2 delivered

| Piece | Where | Note |
| --- | --- | --- |
| Wallet moves | `Core/CommanderEconomyService.cs` | `Credit`, `TrySpend`, `AddScore` are the only doors; every one emits a feed line (D21) |
| Periodic payout | same | `0.5 * regularIncome * IncomeMultiplier` every `IncomeIntervalSeconds`, no faction funds touched |
| Starting grant | same | `StartingCash` granted on the first claim of the faction's role |
| Starting force | `Core/CommanderStartingForceService.cs` | D30: `HLT-E`, `Truck2-L`, `6x6_1_AA`, `6x6_1_AT` out of a friendly depot, one per spawn cooldown |
| Ownership registry | `Core/CommanderOwnershipService.cs` | `PersistentID.Id` -> faction, synced as `CommanderState.OwnedUnits`; feeds the field count |
| Kill redirect | `Core/CommanderKillRewardPatch.cs` | Postfix on `Unit.ReportKilled(KillCause)`; takes back the faction's cut and credits 100% to the Commander |
| Feed | `Net/CommanderState.cs` | `Transactions` (newest 8) replaces the single `LastTransactionText`, rides in the snapshot |
| Settings | `Core/CommanderSettings.cs` | `[Balance.CommanderEconomy]` section, six keys |

Decisions taken while building, worth knowing before M3:

- **The economy starts on the first claim, not at mission start.** Before a claim there is no Commander, no
  faction to pay and no wallet; starting on claim also avoids the "which faction is the player in at t=0" and
  depot-not-ready races. Once started it is the faction's and survives a release (D23).
- **Income is the `regularIncome` half of the base formula only.** The `excess` term needs `factionFunds` (D1
  forbids reading it) and `bonusIncome` is private. `IncomeFallbackRegular` covers missions with income at 0.
  Observed scale: missions commonly set `regularIncome` to 5, i.e. 2.5 per payout - `IncomeMultiplier` is the
  knob to make that playable.
- **The faction's war-effort score is kept, only money is redirected.** `FactionHQ.AddScore` feeds
  `MissionManager.currentEscalation`, which is monotone, so it cannot be reversed. See
  [05-basegame-reference.md](05-basegame-reference.md#what-a-kill-actually-pays-as-implemented-in-m2).
- **The base cut is reversed exactly** with `AddFunds(-funds * playerTaxRate)`. A Commander unit that somehow
  has a human player owner is left to the base game (logged once); Commander units are spawned without a player.
- **Starting-force units are registered with price 0**, so disbanding one refunds nothing (D16) - they were a
  gift. They do count against the 150 cap and they do earn kill income.
- **`ActiveUnitCount` is now the size of the ownership registry** (pruned of dead units), which is exactly what
  the D25 field cap counts - M3 only has to enforce the number.
- **Snapshot cadence changed**: a faction whose state changed is sent every frame it changed (dirty set), plus
  the existing 10 s heartbeat, instead of "only on claim/cash".

### M2 acceptance (in-game check)

1. Claim the role: `cash` jumps by `StartingCash`, feed shows `+100 start grant`.
2. Wait one interval: `cash` rises by `income <value>`, feed shows `+<value> income`, cadence matches
   `IncomeIntervalSeconds`.
3. Four vehicles appear at a friendly depot, `units` shows 4, `reserve 0`, and they are yours to command.
4. Kill an enemy with one of those four: `cash` rises by the full reward, `score` rises, no change in the
   faction's funds (compare the base game's player HUD `allocation` stays flat) and the feed shows `kill: <name>`.
5. Kill an enemy with a **mission-placed** friendly unit: no Commander cash, no feed line (D13).
6. F9 to release and F9 to reclaim: the grant is **not** paid twice, cash carries over.
7. Client and host show identical cash/score/feed lines.

### Known gaps after M2 (on purpose)

- Caps are counted but not enforced (M3), so 150 units can be exceeded for now.
- The old faction-funded depot shop was removed in M4; the legacy hold/production tabs it lived in are replaced in
  M5-M6.
- No spend path exists yet, so `TrySpend` has no caller until M5.

## M3 delivered

| Piece | Where | Note |
| --- | --- | --- |
| Cap checks | `Core/CommanderCapService.cs` | `CanAddToReserve`, `CanAddFieldUnit`, `CanAddBuilding`, `Describe`; reads the cap settings, returns UI-ready reasons |
| Reserve | `Core/CommanderReserveService.cs` | `TryAdd` / `TryTake` / `CountOf` / `Clear`, per-definition counts, one total cap of 20 |
| Building registry | `Core/CommanderOwnershipService.cs` | `TryRegisterBuilding` / `UnregisterBuilding`; the synced list is now `CommanderState.OwnedBuildings` (id + key + paid) |
| Unit cap enforcement | same | `TryRegister` now refuses a unit when the field cap is full; `Register` kept as the ignore-the-answer wrapper for the starting force |
| Production rules | `Core/CommanderProductionRules.cs` | D32: cost = `definition.value * CostMultiplier`; seconds per category (60/90/120/150/180/300) x `TimeMultiplier` |
| Settings | `Core/CommanderSettings.cs` | `[Balance.Caps]` (20 / 150 / 100) and `[Balance.Production]` (cost + per-category times) |
| Debug harness | `Core/CommanderDebugPatch.cs` | F11 adds one unit to the reserve, F12 takes one out, label shows `used/cap` for all three caps |
| Wire | `Net/CommanderState.cs`, `CommanderNet.cs` | protocol **2**; the building list is now structured and the reserve is sanity-checked |

Decisions taken while building:

- **Protocol bumped to 2.** The snapshot's building list changed shape (from definition names to id + key + paid)
  and the reserve is validated on receipt, so a peer on protocol 1 is now ignored rather than misparsed - which is
  exactly what the protocol byte is for.
- **The caps are enforced where the object is created, not by a separate census.** A unit is added to the
  registry only if `CanAddFieldUnit` passes; a building likewise; the reserve refuses an entry past 20. So the
  three synced counters are always the truth and there is nothing to reconcile.
- **`ReserveTotal` is recomputed from the entries on every change** rather than incremented, so it cannot drift
  from the list it summarises.
- **The field cap counts the registry, and the registry is pruned of dead units every 2 s** (a kill also
  unregisters immediately through the M2 hook), so a destroyed unit frees its slot within a tick.
- **Starting -force units count** (four units, price 0), consistent with D25 ("the starting force is paid for by
  the grant"). Map-placed, captured and AI-deployed units remain outside every registry (D37).
- **`OwnedBuildings` keeps what was paid** even though a destroyed building never refunds (D16) - it is the only
  record of construction spend for the log and for future statistics.
- **`CommanderProductionRules` has no caller yet.** It lands now because D32 is a M3 decision and because M4's
  disband refund and M5's production both read the same numbers.

### M3 acceptance (in-game check)

1. F11 four times: `reserve 4/20` and the reserve list shows `6x6_1_ATx4`.
2. F11 until the cap: the 21st attempt is refused, the log says "Reserve is full (20/20)" and the count stays 20.
3. F12 takes one back each time; at 0 the list shows `empty`.
4. `units 4/150` from the starting force, `buildings 0/100`.
5. Client and host show the same reserve list and the same three counters.
6. Nothing changes for a **mission-placed** unit: `units` stays at the Commander's own four.

### Known gaps after M3 (on purpose)

- Nothing produces into the reserve yet (M5) and no depot dispenses from it yet (M4); the debug keys are the
  only way in.
- The building cap cannot be reached in game until M5 can construct buildings; `TryRegisterBuilding` is ready.
- The old faction-funded depot shop still exists and is untouched until M4-M6.

## M4 delivered

| Piece | Where | Note |
| --- | --- | --- |
| Depot dispensing | `Core/CommanderDepotService.cs` | `TryDispense`: reserve -> `VehicleDepot.TrySpawnVehicle`, no price, no money; the new unit is detected and registered Commander-owned |
| Disband | `Core/CommanderDisbandService.cs` | `TryOrder`: order from the selection bar, unit drives to the nearest friendly depot, recycled on arrival for 50% of what was paid (D16, D35, D36) |
| Reserve entries | `Net/CommanderState.cs` | `CommanderReserveEntry.Paid` (the unit price at production) so the refund is exact |
| Intents | `Net/CommanderMessages.cs` | `Dispense` (definition key + depot owner id) and `Disband` (unit id); protocol **3** |
| Legacy shop removed | `Depot/CommanderFactionVehicleService.cs` | the faction-funds `CanAcquire`/`CommitAcquisition` path is deleted (D1) |
| Legacy depot panel | `Depot/CommanderSpawnService.cs` | lists only reserve contents, no price, and dispenses through the new service; shares the same purchase queue UI temporarily |
| Settings | `Core/CommanderSettings.cs` | `[Balance.Caps] DisbandRefundPercent = 0.5`; the obsolete `[Balance.VehicleSpawn]` spawn-cost keys are deleted |
| Debug harness | `Core/CommanderDebugPatch.cs` | Shift+F10 dispense, Shift+F9 disband; F12 no longer used (Steam screenshot key) |

Decisions taken while building:

- **The depot is named by its owner unit id**, not by position: the `Dispense` intent carries the key plus the
  depot owner's `PersistentID`, so a client can say "this depot" and the server resolves it (a null depot falls
  back to the closest friendly one). This is the shape the real depot panel will use.
- **A failed spawn puts the unit back in the reserve** instead of deleting it: the depot's cooldown or a blocked
  spawn must not cost the Commander a unit. The same recovery runs if the unit does not appear within 20 s.
- **Disband is ground vehicles only.** Ships cannot reach a land depot; naval recycling arrives with the naval
  pipeline (M7). The order is a real move order, so the trip is visible, and a new destination cancels the order
  instead of dragging the unit on. Cancel tolerance 60 m.
- **The refund is 50% of the entry's `Paid`**, not of `definition.value`: price multipliers, discounts or a
  starting-force unit (price 0) all refund correctly.
- **The unit is despawned, not disabled.** `Unit.DisableUnit()` runs `GroundVehicle.WreckAndRemove`, which after
  5 s instantiates a wreck prefab *and* registers it as an obstacle in the `BattlefieldGrid` - and a unit recycled
  at a depot would leave that wreck right across the depot exit. Recycling instead calls
  `ServerObjectManager.Destroy(identity, true)`: the game object is destroyed at once, `Unit.OnDestroy` takes it
  out of the faction list and the unit registry, and because the object is gone the pending `WreckAndRemove` is
  cancelled on its `destroyCancellationToken` before it can spawn anything. A recycle leaves nothing behind.
  If the manager is not available the code falls back to `DisableUnit()`.
- **The unit is sent to the apron in front of the gate, not into the depot.** The destination is
  `spawnTransform.position + forward * 30 m` - the same direction `VehicleDepot.MoveVehicleFromDepot` pushes a
  freshly spawned vehicle, and the base game calls a vehicle clear of the depot past 25 m. The arrival test is a
  horizontal 60 m radius around the depot (doubled from 30 m): a unit only has to get close to the gate, which the
  ground pathfinder can actually manage, and a unit recycled there never stands inside the depot blocking the next
  spawn.
- **F12 is gone from the harness** (Steam screenshot); F9-F11 keep their meanings and take a Shift variant.
- **The old depot panel now reads the reserve**, so the mod no longer has any path that buys a ground unit with
  faction money. `[Balance.VehicleSpawn]` (spawn cost/multiplier/override) is deleted with it.

### M4 acceptance (in-game check)

1. `+F10` with an empty reserve: nothing spawns, status says "not in the reserve".
2. `F11` a few units in, then `+F10`: one unit appears at a friendly depot, `reserve` drops by one, `units` rises
   by one, no cash change and no feed line (dispensing is free - the money was spent in production).
3. Select that unit, `+F9`: it drives to a point just outside the nearest friendly depot's gate and is recycled
   once it is within 60 m; it vanishes instantly, `units` drops, the feed shows `disband: <name> (50%)` and the
   cash rises by half the price paid. **No wreck is left** and the depot can spawn again immediately.
4. Select a **mission-placed** unit and press `+F9`: refused, "not yours to disband".
5. `+F9` a unit and then give it a new move order: the disband is cancelled and the unit stays.
6. `+F9` a unit that is destroyed on the way: it disappears, no refund, `units` drops.
7. Client and host agree on reserve/units/cash after each step.

### Known gaps after M4 (on purpose)

- Nothing produces into the reserve yet (M5), so the reserve still fills only through the debug key.
- The legacy `CommanderSpawnService` still carries the old factory/hold UI; M5-M6 replace it.
- Disband does not apply to ships (M7).

## M5 delivered

| Piece | Where | Note |
| --- | --- | --- |
| Catalog | `Core/CommanderFactoryCatalog.cs` | `factory_tall` / `factory_large` resolved by `JsonKey`, factory cost, faction product list, **nuclear launcher detection** from the prefab's weapon stations |
| Production | `Core/CommanderProductionService.cs` | one product per factory (D7), per-category seconds (D32), charge-on-completion, pause when broke or reserve full, completion into the reserve with the price paid |
| Base-game interception | `Core/CommanderFactoryPatches.cs` | prefix on `Factory.Produce` keyed by factory id, so only Commander-controlled factories skip the faction supply |
| Construction | `Core/CommanderConstructionService.cs` | placement validation (ground, slope, spacing), `Spawner.SpawnBuilding`, cost, building registration, starts production (D11 instant) |
| Tasking | `CommanderProductionService.TryTask` / `TryRelease` | D10/D27: a mission factory's output is diverted and paid for by the Commander; release restores its interval |
| Nuclear launchers | `Core/CommanderDepotService.cs` | D31: dispense needs a friendly airbase in range holding the warheads; warheads are taken when the launcher appears |
| State / wire | `Net/CommanderState.cs`, `CommanderMessages.cs`, `CommanderNet.cs` | `Factories` list (id, product, tasked, paused); intent payload for build (two keys + position + yaw); protocol **4** |
| Settings | `Core/CommanderSettings.cs` | `[Balance.Construction] FactoryCostTall = 120`, `FactoryCostLarge = 200` |
| Debug harness | `Core/CommanderDebugPatch.cs` | F6 factory type, F7 product, Shift+F7 task/release the nearest factory, F8 build at the crosshair |

Decisions taken while building:

- **The price is charged when a unit completes, not when it is ordered.** This matches the base game's continuous
  factory model (a factory produces on its interval, there is no order queue), it makes a destroyed factory's lost
  in-progress unit need no refund logic (D16), and it means the reserve entry always carries the exact price paid
  for a disband refund (D35). If the Commander cannot pay - or the reserve is full (D25) - production **pauses**
  instead of producing for free; the pause is visible in the synced state.
- **Only Commander-controlled factories are intercepted**, by `PersistentID`, so faction and AI factories keep
  their own output (D39). The interception is a prefix on the private `Factory.Produce` (named as a string).
- **A factory has one product for life** (D7): the product is chosen in the construction order and the factory
  builds only that. Retooling would be a new order.
- **A tasked mission factory keeps its own product** and gets the Commander's category time while tasked; its
  original `productionInterval` is stored and restored on release. Only `FactoryType.Vehicles` factories can be
  tasked - an aircraft or warhead factory is refused (D17).
- **Nuclear launchers are recognised from the prefab**, not by name: any `WeaponInfo.nuclear` weapon contributes its
  full ammo as warhead cost (D31: 2 for the base ballistic launcher, 1 for the modded hypersonic launcher). The
  warhead is only deducted once the launcher actually appears, and the range rule reuses the base game's own
  `FactionHQ.AnyNearAirbase`, the same test the base game applies when loading nuclear rounds.
- **Placement is validated** (dry ground, slope `normal.y >= 0.93`, spacing from buildings/units, `spawnOffset.y`
  applied like the mission editor does). Capturable is set to false: a capturable Commander building would change
  hands with the ownership registry unaware; enemy capture is a later feature.
- **A factory that fails to spawn refunds the full cost** and a failed registration logs rather than silently
  keeping the money.

### M5 acceptance (in-game check)

1. F6/F7 to pick `factory_tall` and a product, then F8 aiming at open ground: the building appears, the cash drops
   by the factory cost, `buildings 1/100`, and the line shows the factory with its product.
2. Wait the product's interval: the cost appears in the feed (`-<cost> production: <name>`), `reserve` rises by one,
   and the unit can be dispensed at a depot with Shift+F10.
3. Empty the wallet (or set `StartingCash` low) and let a unit finish: production pauses, the line shows
   `(paused)`, no free unit; add cash and it completes.
4. Fill the reserve to 20: production pauses with the reserve message.
5. Aim Shift+F7 at a friendly mission factory: the line shows it as `(tasked)` and its output starts arriving in
   the Commander reserve at the Commander's price; Shift+F7 again releases it and the faction supply resumes.
6. Destroy a Commander factory: `buildings` drops, the factory leaves the line, no refund (D16).
7. Build with the reserve at the reserve cap or the building cap at 100: refused with a reason.
8. A mission factory that makes aircraft cannot be tasked.
9. Host and client show the same factories, products and pause state.

### Known gaps after M5 (on purpose)

- No real UI: the construction list and factory panel are still the debug keys; the panels come with the UI work
  and after M6 removes the legacy ones.
- Build time is money only (D11 first iteration); the builder unit version is M9.
- The shipyard (`factory_large` producing ships) is M7.
- Retooling a factory, forward depots and airbases are later (D14).

## M6 delivered - the lean slate

Deleted 40 files and ~16.8k lines; the mod went from ~22k to ~15.4k lines of C#.

| Deleted | Lines | What it was |
| --- | --- | --- |
| `AirCommand/` (5 files) | ~3.4k | Air Command missions, loadouts, UI, map overlay, patches (D17) |
| `Supply/` (8 files) | ~5.4k | supply helicopter, its catalog/mission/UI/demand, naval supply by UH-90K, SAM ammo by air |
| `SamSites/` (6 files) | ~5.4k | SAM site analyzer, layout, construction and logistics (D15, D33) |
| `Terrain/CommanderTerrainFlightPlanner.cs` | 284 | helicopter flight planning, only used by the supply heli |
| `Core/CommanderLoadoutUtility.cs` | ~150 | aircraft loadout helpers |

Trimming that fell out of it:

- `CommanderModeController` / `CommanderPersistentOperations` / `CommanderInputController`: 5 services and 2 UI
  objects removed from the wiring.
- `CommanderOverlayUi`: the Air Command and supply panels, the SAM analyzer panel, the SAM site tab in the pinned
  window, mission tabs (nothing pins mission aircraft any more), the SAM logistics panel and the radar-coverage
  overlay button are gone; the UI-visibility settings for the removed panels are gone with them. **1124 lines**
  left (was 1628).
- `CommanderSelectionService`: mission pins, SAM site pins and their labels removed; **pins are manual only** now.
- `CommanderTacticalMapService`: the coverage-overlay layer (it only ever drew the SAM analyzer's texture).
- `CommanderWorldMarkerRenderer`: only unit move markers and depot rally markers remain.
- `CommanderRadarService`: aircraft radar toggles removed (D17) - it controls ground and naval radars only.
- `CommanderGameAccess.IsCommanderMarkerUnit`: `Aircraft` removed, so aircraft are no longer selectable or
  commandable; they stay visible through the base game's own intel and markers (D17).
- `CommanderSettings`: the `[Air Command]`, `Balance.AirCommand`, `Balance.Supply`, `Balance.SAMConstruction`
  sections and the UI toggles for the deleted panels are deleted.

Also fixed while here (reported in play): the temporary **F8 build key now places at the cursor** instead of the
screen centre - aiming with the cursor is what a player expects, and the crosshair placement was confusing.

### What is still legacy after M6

- `Depot/CommanderSpawnService.cs` + `CommanderDepotUi` + the overlay's reserve window: the old factory-output
  panel (category/unit HOLD lists). The data behind it now reads the Commander reserve (M4), but the panel itself
  is the pre-pivot one and is the main thing the UI pass replaces.
- `Naval/CommanderNavalPurchaseService.cs`: still buys ships with faction funds (D1 violation); M7 rewrites it to
  the mod-owned shipyard pipeline.
- `CommanderFactoryCatalog.GetProducts()` / `CommanderProductionRules` are ready but have no UI; M5 is driven by
  debug keys.

### M6 acceptance (in-game check)

1. Commander mode still opens, selects, moves, pins, stops and deletes ground units and ships.
2. Selecting an aircraft does nothing (no marker, no order); the base game still shows it.
3. Pins list shows manual pins only; no tabs.
4. Settings window has no Supply / Air Command / SAM analyzer toggles.
5. Radar toggle works on a ground radar; no aircraft radar control.
6. F8 builds at the cursor.

## UI-1 delivered - the docked HUD

Design: [ui/commander-ui-design.md](ui/commander-ui-design.md).

| Piece | Where | Note |
| --- | --- | --- |
| Layout | `UI/CommanderHudLayout.cs` | the one place computing every HUD rect: top bar, minimap, selection card, command card; `ContainsScreenPoint` blocks world clicks over the HUD |
| Top bar | `UI/CommanderTopBar.cs` | cash + income countdown, score, the three caps, two feed lines, **RESERVE FULL** / **OUT OF CASH** badges (U7), SETTINGS and EXIT |
| Minimap | `UI/CommanderMinimap.cs` | the map's own sprite as background, friendly dots, camera marker, ping ring list; LMB jumps the camera, RMB orders a move (U5). **The file was deleted in U5** - the docked tactical map (`Map/CommanderTacticalMapService.cs`) replaced the separate minimap |
| Selection card | `UI/CommanderSelectionCard.cs` | single: name, HOLD, HP and AMMO bars, category, road state, current order; multi: per-type counts + combined HP (U6) |
| Command card | `UI/CommanderCommandCard.cs` | 3x3 contextual grid with hotkeys and tooltips: units (STOP X, AI V, ROAD R, PIN I, DISBAND, RADAR C, REPAIR, RELOCATE), depot (DISPENSE rows, SET/CLEAR RALLY Y), owned factory (PAUSE/RESUME P), taskable factory (TASK T / RELEASE) |
| Retired | - | CMD panel, FACTION RESERVE window, legacy depot window (`CommanderDepotUi` deleted), pins window, unit-systems/radar window, selection bar, `FACTION FUNDS` box |

Decisions taken while building:

- **Hotkeys avoid the camera keys (UI-1 state).** `S` was camera-backward and `D` camera-right then, so the card
  used `X` (stop), `V` (AI), `R` (road), `I` (pin), `C` (radar), `P` (pause), `T` (task/release), `Y` (rally).
  UI-4 keeps WASD for camera pan and puts the order hotkeys on Q/E/R/T/F/G (Q stop, E hold, R retreat reserved for
  M11, T task/release, F AI, G rally).
- **The unit-systems window became card actions.** Radar toggle, repair mode and trailer relocation are contextual
  commands on the selected unit now, which is the C&C shape and removed a whole floating window.
- **Pins lost their window.** `PIN` still pins a unit and control groups (Ctrl+1-9 / 1-9) still recall; a pinned
  *list* panel is deferred to UI-3.
- **Health** is the average of the unit parts' hit points clamped to 100 (parts start at 100 and only lose), because
  the game exposes no max; **ammo** is the game's own `GetAmmoLevel()`. The ship hold flag has no accessor, so HOLD
  shows for ground vehicles only.
- **Manual pause** on an owned factory (`PAUSE`/`RESUME`, intent `PauseFactory`): a `ManualPause` flag on the
  production order so a full wallet cannot resume it, distinct from the automatic pause on no cash/reserve.
- **Naval purchase is still reachable** (top-bar SETTINGS keeps its `Naval panel` toggle) until M7 replaces it with
  the shipyard panel; it is the one legacy panel left.
- **F6-F8 debug keys remain** as the only build path until UI-2 adds the build flow; the harness label moved under
  the top bar so it no longer sits on the HUD.

### UI-1 acceptance (in-game check)

1. Top bar: cash, income countdown, score, `RESERVE x/20 UNITS x/150 BLD x/100`; badges light up when the reserve
   is full and when a factory is paused with no cash. The whole HUD (text included) scales with `UI/HudScale`.
2. One map only: the movable tactical map at the top right (zoomable, camera-following); no bottom-left minimap.
3. Select one unit: card shows name, HP/AMMO bars, category, road state, order; the command card shows STOP, AI,
   ROAD, PIN, DISBAND and (when relevant) RADAR / REPAIR / RELOCATE.
4. Select several: `N UNITS SELECTED`, per-type counts, combined HP.
5. Select a depot: DISPENSE rows for what the reserve holds, plus SET/CLEAR RALLY.
6. Select an owned factory: `PRODUCING <product>` + PAUSE/RESUME; a mission factory: TASK; a tasked one: RELEASE.
7. Only `X` (stop) has a hotkey on a selection; `P` (pause) and `T` (task/release) on factories, `Y` (rally) on a
   depot. Hovering a button shows its explanation.
8. Group strip: select units, Ctrl+1, the strip shows `1 / N`; click it or press 1 to recall.
9. CMD button (outside Commander mode) claims the seat and drops into a top-down view; it reads `TAKEN` and is
   greyed when another player holds the seat.
8. No floating CMD panel, no reserve window, no depot window; SETTINGS (top bar) is the only window.

### UI-1 revisions after play-testing

| Change | Why |
| --- | --- |
| `UI/HudScale` multiplier (default **2**) on top of the resolution preset, scaling panels and text together (U12) | the first build was too small and the text barely readable |
| the tactical map keeps the preset scale (`MapScale`, no `HudScale`), drawn in its own matrix block and offset below the scaled top bar | it was sized for the preset; scaling it swallowed the screen |
| bottom-left minimap **removed**; the movable, zoomable, camera-following tactical map at the top right is the one map (U5) | two maps at once was confusing |
| group strip above the command card with live counts, click to recall (U11) | control groups needed a visible home; it replaces the pinned list |
| PIN removed everywhere (selection service, settings, bindings) | dead code once groups exist |
| hotkeys only on action commands: `X` stop; AI/ROAD/RADAR/REPAIR/RELOCATE have none; `R` reserved for retreat (U2) | state toggles are not commands |
| CMD button claims the seat and snaps the camera to a top-down RTS view; greyed when the seat is held (U13) | one press should put the player in the commander's chair and view |
| debug harness docked bottom-left in the HUD theme and scale, shown only while Commander mode is active | it sat on the base game's chat and kill feed |
| tactical map fixed at the top right (re-docked every frame, no dragging) | a floating window can be lost or end up under the top bar |

### Still legacy after UI-1

- Building a factory is still the F6-F8 debug keys (UI-2).
- `Depot/CommanderSpawnService.cs` keeps only the depot selection and rally-point plumbing now; the rest of the
  pre-pivot depot code in it is dead weight for the next cleanup.

## UI-2 delivered - build flow and production readout

| Piece | Where | Note |
| --- | --- | --- |
| Build menu | `UI/CommanderBuildMenu.cs` | right-hand sidebar above the group strip: factory (`factory_tall`/`factory_large`, with cost) then product (cost + build time), scrollable, tooltips |
| Placement | `Core/CommanderBuildService.cs` | ghost follows the cursor, mouse wheel rotates 15 deg/notch, LMB confirms through the existing `BuildFactory` intent, RMB cancels; legality from `CommanderConstructionService.TryValidatePlacementFor` |
| Ghost | `CommanderBuildMenu.DrawPlacementGhost` | marker at the cursor, green when legal, red with the reason when not, labels the factory + product and the controls |
| BUILD cell | `UI/CommanderCommandCard.cs` | `BUILD` (hotkey `B`) on a unit selection or with nothing selected; toggles the sidebar |
| Production readout | `CommanderState` + `CommanderProductionService` | new synced fields `Progress` (0..1) and `PauseReason` (`Manual`/`NoCash`/`ReserveFull`), published twice a second while producing (protocol **5**) |
| Factory cells | `UI/CommanderCommandCard.cs` | the product cell shows a progress fill behind the label and the pause reason in place of the percentage; `PAUSE`/`RESUME` and `TASK`/`RELEASE` unchanged |

Decisions taken while building:

- **The ghost only repeats the server's own rules**: `TryValidatePlacementFor` wraps the same private validation the
  order runs, so a green ghost is an accepted order. The server still validates and charges - the client cannot
  skip either.
- **Placement owns the mouse while active**: LMB confirms, RMB cancels, box-select and move orders are suppressed;
  clicking the HUD never confirms. Deactivating Commander mode or opening the menu again cancels placement.
- **Progress is synced state, not a local guess**: the client may be a non-host, and `Factory` syncvars would give
  a stale/wrong picture for tasked factories; two publishes a second is cheap and always correct.
- **Dispense tweaks from play-testing**: the base game's per-depot `spawnCooldown` is halved once per depot
  (reflected, logged) and the dispense detection radius halved (220 m -> 110 m); the depot buttons now read just
  `<unit> x<n>` instead of `DISPENSE <unit> x<n>`.

### UI-2 acceptance (in-game check)

1. `B` (or the BUILD cell): the right-hand sidebar opens with the two factory types and their cost.
2. Pick a factory -> product list with cost and build time; click a product -> sidebar closes, ghost follows the
   cursor.
3. Ghost is green on open ground and red with a reason over water / a slope / an existing building; wheel turns it.
4. LMB places the factory (cash drops, `buildings 1/100`); RMB cancels and nothing is charged.
5. Select the new factory: the product cell shows a filling progress bar and a percentage; on completion the feed
   shows the charge and the reserve rises.
6. Drain the wallet: the cell shows `OUT OF CASH`; fill the reserve to 20: `RESERVE FULL`; press `P`: `PAUSED BY YOU`.
7. Dispense at a depot: buttons read `<unit> x<n>`, and a second dispense is possible noticeably sooner than before.

### UI-2 revisions after play-testing

| Change | Why |
| --- | --- |
| placement ghost draws the **building footprint** (projected outline + centre cross) and a small label | only the text box was visible |
| building requires a **CEV / jackknife within `BuilderRangeMeters` (250 m)** | building, like repairing, is the builder's job (U14) |
| command card **hidden with no selection**; group strip drops to the bottom edge and hides when unused | (U14) |
| `B` is a global build key | the card is gone with no selection |
| producible units = the whole ground-vehicle encyclopedia + faction roster | only ~7 convoy types were offered; radar and R9 launchers were absent |
| build sidebar moved to the **left edge** | it overlapped the top-right tactical map |
| tactical-map header removed; camera strip moved under the map; `CENTER` fixed (syncs free-cam pan/tilt) | header was chrome; the button appeared to do nothing |
| depot dispense buttons read `<unit> x<n>`; depot cooldown halved once; dispense detection radius 110 m | less text, less waiting |
| BUILD only with a CEV/jackknife selected (card cell + `B`); no builder-distance rule - the closest builder **drives to the site** and the factory rises on arrival (`Core/CommanderBuildOrderService.cs`), reassigning or refunding if it dies; amber pending-build footprint while it travels | the builder travels (U14; build-up time is M9) |
| obstruction check counts ground vehicles/ships only (containers, scenery, pilots were blocking) | open desert was reported as occupied |
| ESC cancels placement | one way out of placement mode |
| placement needs a fresh click after choosing the product (debounce) | the product click fell through and placed the factory |
| planned-build footprints clickable: cancel (refund) + send any builder to it; right-click one with a builder selected reassigns that builder | **UI-3** (needs pending builds synced) |
| "Ignoring invalid matrix ... Did you scale by 0 on Z-axis?" flood fixed: a screen point behind the camera produced a NaN rotation in the footprint / move-line drawing, and the composed `GUI.matrix` was assigned unchecked. Every `GUI.matrix` write now goes through a finiteness + non-zero-Z-scale guard (`CommanderUiScale.AssignScaled` / `IsFinite`), and the scale itself is sanitized against NaN | a bad matrix is a Unity error flood, and a non-finite `HudScale` would do the same |
| placement slowdown fixed: definition lookups (`TryResolveVehicleDefinition`, `TryGetFactoryDefinition`, `GetProducts`) are **cached per session** instead of a `Resources.FindObjectsOfTypeAll` asset scan every frame/OnGUI event, and the world obstruction scan is **throttled to 0.15 s** | the ghost and the HUD ran a full asset scan per frame per event |
| pause menu resume: the base game re-maximizes the map, the docked tactical map takes it back | the map stayed fullscreen after ESC |

### Still legacy after UI-2

- The debug harness keeps only the counter/cash/reserve keys (`F10`, `F11`) and can go with the last cleanup.
- The **quick reinforce panel** (reserve unit -> nearest depot -> drives to the clicked point) is deferred to UI-3
  (U8, anti-tedium).
- `Depot/CommanderSpawnService.cs` is now only depot selection + rally plumbing.
- The naval purchase panel is still the pre-pivot panel until M7.

## UI-3 delivered - feedback, ergonomics and planned-build selection

| Piece | Where | Note |
| --- | --- | --- |
| Builder approach bug | `Core/CommanderConstructionService.cs`, `Core/CommanderBuildOrderService.cs` | the builder is sent to the outside of the planned ground footprint (`GetFootprintApproachPoint`) and starts building only when it touches the outline from outside; overshooting into the footprint sends it back out instead of stranding it. Ghost, pending marker and builder all read the same `GetFootprint` |
| Pending builds synced | `Net/CommanderState.cs`, `CommanderNet.cs`, `Core/CommanderBuildOrderService.cs` | `PendingBuilds` (order id, building key, product key, site, yaw, cost, builder id); protocol **6** |
| Planned-build card | `Units/CommanderSelectionService.cs`, `Core/CommanderInputController.cs`, `UI/CommanderSelectionCard.cs`, `UI/CommanderCommandCard.cs` | click the amber footprint to select the order; `CANCEL` refunds the full cost, `BUILD HERE` sends the selected/closest CEV or jackknife; right-click a footprint with a builder selected reassigns that builder. Intents `CancelBuildOrder` and `AssignBuilderToOrder` |
| Under-attack ping | `Core/CommanderDamageAlertPatch.cs`, `Core/CommanderAlertService.cs`, `Map/CommanderTacticalMapService.cs` | postfix on `UnitPart.ApplyDamage` for owned units/buildings, throttled per object (8 s); ping drawn on the tactical map from the synced alert list |
| Unit-lost alert | `Core/CommanderKillRewardPatch.cs`, `UI/CommanderTopBar.cs` | the kill hook queues a unit-lost alert for an owned unit and the top bar shows `UNIT LOST: <name>` for 5 s |
| Quick reinforce | `UI/CommanderReinforceMenu.cs`, `Core/CommanderReinforceService.cs`, `Core/CommanderDepotService.cs`, `UI/CommanderTopBar.cs` | top-bar `REINFORCE` opens the reserve list; pick a unit then click a ground point; the nearest friendly depot dispenses it and the spawned unit is ordered there (intent `QuickReinforce`) |
| Ergonomics | `Units/CommanderSelectionService.cs`, `Core/CommanderInputController.cs` | double-click selects all friendly units of that type on screen; `Tab` cycles idle units and centres on them; double-tap a control group jumps the camera; `Core/CommanderOrderMarkerService.cs` + `UI/CommanderWorldMarkerRenderer.cs` draw short-lived RECYCLE / REINFORCE order markers |

Decisions taken while building:

- **Footprint geometry has one source.** `CommanderConstructionService.GetFootprint` resolves the building definition's
  length/width (12 m minimum, 60 x 40 fallback) and is shared by the placement ghost, the pending marker, the builder
  approach and the click hit-test. The builder targets a point 6 m outside the outline on its own side and counts as
  arrived within 10 m; being inside the footprint never completes the build, it re-issues the move outward.
- **Pending builds are ordinary synced state.** A client sees every order and its builder, so the amber footprint and
  the card work on a client exactly as on the host. The server still owns the money: cancel refunds the recorded
  `Cost`, assign only accepts a friendly repair-capable vehicle (or picks the closest).
- **Alerts are state entries, not time-stamped events.** `CommanderAlertEntry` carries a monotonic id, kind, world
  position and short text; the client shows an id once and expires it locally (6 s ping, 5 s unit lost). That keeps
  the wire independent of either machine's clock and survives a late snapshot without replaying old alerts.
- **Under attack is scoped to what the Commander paid for.** The damage hook tests the unit/building ownership
  registries, so mission-placed units fighting on their own do not spam pings, and a per-object 8 s cooldown keeps a
  burst of part hits to one ping.
- **Quick reinforce reuses the dispense pipeline.** `CommanderDepotService` records the target point on the pending
  dispense and issues the move order when the unit actually appears, so caps, reserve bookkeeping, depot cooldown and
  the nuclear warhead rule all apply unchanged.
- **Projection for map pings** is the inverse of `DynamicMap.GetCursorCoordinates` (`mapImage` position, `mapDimension`
  and the image's lossy scale), so pings land where the base game's own map icons are.
- **Order markers are local** (`CommanderOrderMarkerService`): they confirm the local player's own click and expire on
  their own, so they need no synced state. MOVE and RALLY keep their existing renderer paths.

### UI-3 acceptance (in-game check)

1. Place a factory: the CEV drives to the outside of the amber footprint, stops at its edge and the factory rises
   there; it never has to drive through the planned building footprint. On a large factory this now works too.
2. Click a pending footprint: the selection card shows `PLANNED <factory>` and the command card shows `CANCEL` and
   `BUILD HERE`; `CANCEL` refunds the full cost and the amber outline disappears.
3. Select a CEV, right-click another pending footprint: the status says that CEV takes over the build and it drives
   to that site. `BUILD HERE` with no unit selected sends the closest CEV.
4. Let an enemy hit a Commander unit: a red ping rings on the tactical map for a few seconds; hits on the same unit
   within 8 s do not repeat it. Kill an owned unit: `UNIT LOST: <name>` appears in the top bar for 5 s.
5. Open `REINFORCE`, pick a reserve unit, click the desert: the nearest friendly depot dispenses it and it drives to
   the clicked point; the reserve count drops by one and `REINFORCE <unit>` marks the target.
6. Double-click a unit: every friendly unit of that type on screen is selected. `Tab` selects the next idle unit and
   centres the camera on it. Double-tap a control group: the camera jumps to the group.
7. A client sees the same pending footprints, can select/cancel/assign them, and receives the same pings and
   unit-lost alerts as the host.

### Still after UI-3

- `UI-4` is delivered; **M11 is complete** (M11-A, B, C, D, E, F, G, H, J, K, L and the M11-M/N/O/P/Q follow-ups),
  **M7 is complete** (the ship disband/recycle remainder is delivered) and **M8 is delivered** (the ground resupply
  policy switch) - see the sections at the top of this document; M9 is closed, then M10 persistence.
- The temporary `F6-F11` debug harness remains until the last cleanup.

## UI-4 delivered - fixed-perspective RTS camera and order hotkeys

| Piece | Where | Note |
| --- | --- | --- |
| Fixed-perspective camera | `Camera/CommanderRtsCamera.cs`, `Camera/CommanderCameraPatches.cs` | WASD pan, pan speed scales with zoom distance, altitude clamped between `CameraMinAltitude`/`CameraMaxAltitude` with terrain clearance, wheel zoom along the cursor ray, Ctrl+middle drag orbit around the ground point in the screen centre (optional keyboard rotation bindings default unbound) |
| Edge scroll | `Camera/CommanderCameraPatches.cs`, `Core/CommanderSettings.cs` | cursor in the outer `EdgeScrollMarginPixels` band pans (corners on both axes); off when the window is unfocused; still works over the bottom HUD edge; toggle in Settings > UI / HIDE |
| Drag pan | `Camera/CommanderCameraPatches.cs` | hold middle mouse (`CameraDragPan`) and drag; scales to ground distance, suppressed over HUD/map and in text fields |
| Rotation and keybinds | `Core/CommanderSettings.cs`, `UI/CommanderOverlayUi.cs` | WASD pan, middle drag pans, Ctrl+middle drag rotates (keyboard rotate bindings default unbound), free look = Alt+middle; old defaults migrated once |
| Order hotkeys | `UI/CommanderCommandCard.cs`, `Units/CommanderMoveService.cs` | UI-4: Q = STOP, E = HOLD, T = task/release, F = AI, G = depot rally; UI cycle moved to U. **Superseded on unit selections by M11/D40 (Q ATTACK, E STOP, T FIRE POS, F MOVE FAST, G REVERSE; conflicting old bindings unbound)** |
| Centre action | `Camera/CommanderCameraFollowService.cs` | CENTER keeps the RTS pitch, yaw and zoom and slides the camera horizontally instead of changing distance per unit |
| Builder availability | `Core/CommanderBuildOrderService.cs`, `Core/CommanderConstructionService.cs`, `Units/CommanderRepairPatches.cs` | a builder already tasked to a pending order or with a repair target is not picked up or reassigned; he becomes free again when the build finishes or he is idle, so multiple build orders no longer steal one builder |
| First CMD view | `Core/CommanderModeController.cs`, `Camera/CommanderCameraController.cs` | the first CMD entry of a mission centres the RTS camera on the friendly depot that spawns the starting force |
| Purple owned icons | `Core/CommanderGameAccess.cs`, `Units/CommanderMarkerView.cs`, `Map/CommanderTacticalMapPatches.cs` | Commander-owned units/buildings use purple on world markers and tactical-map icons (lighter purple when selected), synced to clients via the ownership lists; the starting force, dispensed units and constructed buildings are registered Commander-owned; unit and building registration retries until the spawn has a usable persistent id or finishes its spawn frame (large prefabs like the T9K41 Boltstrike, emplaced ATGMs), pending registrations already read as owned, world markers resolve friendly/sprite/depot/colour per frame, and owned tactical-map icons force a colour refresh when ownership arrives |

## M7 partial delivered - naval production and launch

| Piece | Where | Note |
| --- | --- | --- |
| Ship catalog | `Core/CommanderFactoryCatalog.cs`, `Core/CommanderGameAccess.cs` | `GetShipProducts` from the encyclopedia; `TryResolveProducibleDefinition` covers ground vehicles and ships; ships are only allowed as the product of `factory_large` (shipyard, D26) |
| Shipyard production | `Core/CommanderProductionService.cs`, `UI/CommanderBuildMenu.cs` | `factory_large` product list now includes the ship section; ship cost is definition value, ship time uses `Balance.Production/TimeShipSeconds` (300 s); ship production feeds the same synced reserve (`CommanderReserveEntry`), charged on completion |
| Naval launch | `Core/CommanderNavalService.cs`, `Core/CommanderStateService.cs`, `Net/CommanderMessages.cs` | server-only `LaunchShip` intent takes one reserve ship, resolves the faction's sea spawn point, spawns via `Spawner.SpawnShip`, registers ownership, and moves it to the clicked water rally; no faction funds |
| Naval panel | `Naval/CommanderNavalPurchaseService.cs`, `Naval/CommanderNavalPurchaseUi.cs` | now reads the naval reserve only, shows reserve counts (no price), and sends `LaunchShip`; existing fullscreen-map rally selection stays |
| Quick reinforce ships + debounce | `UI/CommanderReinforceMenu.cs`, `Core/CommanderReinforceService.cs`, `Core/CommanderInputController.cs` | reinforce panel lists naval reserve ships too and targets a water point (launch via the sea spawn point); unit/ship targeting now needs a fresh primary press after the panel click, so one click selects and a second click places the target, RMB/ESC cancels (U16) |
| Reinforce/dispense queue cornerstone | `Core/CommanderDepotService.cs`, `UI/CommanderReinforceMenu.cs` | quick reinforce and depot dispense queue when the depot is busy/capped/warhead-blocked instead of refusing; queued reinforce keeps its destination and runs when possible; reinforce panel shows `(queued n)`; depot queues stay synced and clearable (U17) |
| Naval/build wait queueing | `Core/CommanderNavalService.cs`, `Core/CommanderConstructionService.cs`, `Core/CommanderBuildOrderService.cs` | naval launch queues on field cap or an occupied spawn point and retries every server tick, keeping the rally point; construction no longer refuses at the building cap and a finished build waits for a building slot before spawning (U17) |
| Test-build starting reserve | `Core/CommanderSettings.cs`, `Core/CommanderEconomyService.cs` | `[Debug] StartingReserve = Corvette1:2,MBT1:2` seeds two ships and two MBTs into the reserve on the first claim so reinforce/naval launch can be tested immediately; set empty to disable |
| Land depot filter | `UI/CommanderCommandCard.cs`, `UI/CommanderReinforceMenu.cs`, `Core/CommanderDepotService.cs` | ships cannot be dispensed at a land depot; they launch from the naval panel |
| Naval launch/icon fixes | `Core/CommanderNavalService.cs`, `Core/CommanderGameAccess.cs`, `Map/CommanderTacticalMapPatches.cs` | at first Commander start the faction's sea spawn point is chosen farthest from enemy anchors, cached for the match and given a move order to the selected rally (an occupied point falls back to the nearest clear map-edge water candidate on the same edge); shipped map-icon size/sprite fallbacks make ships visible and clickable; reinforce depot detection matches any newly spawned unit near the depot so tanks register Commander-owned and turn purple |

Remaining after this slice: ship disband/recycle, a dedicated shipyard/dock panel beyond the naval reserve list, and
in-game validation of the sea spawn point on maps where the map edge is land for long stretches.

### Fix pass: dispensed units stayed blue, ships spawned in the air, sea spawn point rebuilt

| Bug | Cause | Fix |
| --- | --- | --- |
| A unit dispensed from the reserve (reinforce panel or depot card) stayed friendly blue instead of Commander purple | `CommanderDepotService.TryDispenseNow` took the "known unit ids" snapshot **after** `VehicleDepot.TrySpawnVehicle`, which calls `Spawner.SpawnVehicle` synchronously. The snapshot therefore already contained the new unit, `FindNewUnit` never recognised it, so `CommanderOwnershipService.Register` never ran - and 20 s later the timeout handed the reserve entry back on top of the unit that was already in the world | the snapshot is taken before the spawn call, the order `CommanderStartingForceService.StartNext` already used |
| A launched ship dropped out of the air onto the sea | a ship was spawned at global `y = 0`. The water surface is `y = 0`, but a ship's **pivot** has to sit `UnitDefinition.spawnOffset.y` above it (Corvette 7.5 m, Frigate 6.0, Destroyer 7.1, carriers 5.5, patrol boat 2.5 m) - what `VehicleDepot.TrySpawnVehicle` and `EncyclopediaBrowser.SpawnUnit` do, and the depth `Ship.CheckShipBuoyancy` treats as afloat. At `y = 0` the hull spawns 7.5 m under water, buoyancy throws it out and it falls back | `ShipSpawnPosition` = sea surface + `spawnOffset.y`; `CorrectFloatHeight` re-checks the pivot against `Datum.LocalSeaY + spawnOffset.y` after the spawn |
| A launched ship appeared next to the clicked rally point instead of at a map edge | the entry was picked out of the game's `LevelInfo.seaLanes` road network. That network is the NPC navigation graph: it holds inland channel waypoints and waypoints outside the map bounds (level 6 has points 1.4 km outside its own `MapSize`), so the "nearest clear sea-lane point to the fixed entry" walk could leave the edge band entirely and land beside the rally | the **sea spawn point** is now computed by the mod from the map border itself (see below); the game's sea-lane network is only used to snap the clicked rally to navigable water, which is what it is for |

A second pass, after the ship still appeared away from the map edge:

| Bug | Cause | Fix |
| --- | --- | --- |
| The launched ship was not at the map edge at all | the first rebuild of the sea spawn point sampled the map border in a grid and accepted a point when the terrain probe found *no* ground under it ("open sea"). On level 6 that picked `(-15565, 40141)` - a point **1594 m from any navigable water**, over unmodelled ground beyond the terrain mesh - so the ship was spawned over nothing, popped out and fell | candidates are now the map's **navigable-water waypoints** inside the map and inside the edge band (the game's ship navigation graph is the only complete list of sailable water, and ships steer along it, so a point off it strands the launched ship); a candidate must also pass the terrain probe (at least 8 m of water under the keel). The border grid is only a fallback when a map has no navigable waypoint in the band, and a launch-time fallback may only move along the same edge, inside the band |

A third pass, after a launch watch proved the spawn position was right and the ship was being moved afterwards:

| Bug | Cause | Fix |
| --- | --- | --- |
| The ship spawned correctly and then appeared at the floating origin (where the camera is) and fell | `Spawner.SpawnShip` sets only the **Transform** and never touches the `Rigidbody` (`Spawner.SpawnVehicle` does: `rb.MovePosition`/`rb.MoveRotation`, 5 body calls vs **0** in `SpawnShip`). On the host nothing else places the body, so on the next physics step the body - still at the prefab's local `(0, 0, 0)` - overwrites the Transform. Local zero is the floating-origin origin, i.e. the camera, so the ship appeared "over the camera" and free-fell | `PlaceShipBody` sets `rb.position`, `rb.rotation` and zeroes both velocities right after the spawn - the host-side equivalent of `NuclearOptionSpawnValuesHandler.ApplySpawnValues` (which is what a client gets on spawn) |

The launch watch now logs the ship's global position, local position, rigidbody position, speed, kinematic flag and
`disabled` state, so a spawn problem and an afterwards-moved ship are told apart in one line.

Diagnostics kept for this class of report (cheap: only after a launch): the sea spawn point log prints the number
of candidates, how many were rejected as land/shallow or unreachable, the water depth at the chosen point and its
distance to the nearest navigable waypoint; the launch log prints the requested spawn position, the position the
ship reports back, its pivot height above the sea and the datum origin; and a launch watch follows the ship for
about 7 s logging its global position, speed and disabled state, so "the ship is not where we asked" can always be
told apart from "we asked for the wrong place".

The sea spawn point rule itself (D29 refresh): the mod samples the whole map border in the edge band
(`max(2000 m, 8 % of the shorter map side)`), keeps only deep water (a downward sample from above the sea rejects
land and shallow seabed) and picks the candidate farthest from the nearest enemy anchor, tie-broken towards a
friendly airbase and towards the border. It is cached per faction, recomputed when the map changes, and an
occupied or blocked point falls back to the nearest clear map-edge candidate on the same edge. The chosen point,
its inset from the border and the enemy/airbase distances are logged, as is the spawn position with the float
height actually used.

## M11 - Wargame command schema (supersedes earlier order plans)

Source of truth: [ui/wargame-commands.md](ui/wargame-commands.md), recorded as D40/U15. This replaces the old M11
"richer orders" list. Any earlier control, camera or hotkey decision that conflicts is superseded; an existing
hotkey that collides with a new wargame hotkey is unbound rather than double-bound.

### Input contract

- **Selection**: LMB, box-select drag, Shift+LMB add/remove, Ctrl+LMB select same type, Tab cycle by type,
  Ctrl+1-0 create group, 1-0 recall, Shift+Ctrl+number add to group.
- **Mouse orders**: RMB ground/minimap move, RMB enemy attack, right-drag set facing, hover enemy line-of-fire:
  red icon + reason invalid, solid white effective, transparent white out-of-range, dotted blocked LOS.
- **Console hotkeys (unit selection)**: `Q` ATTACK (attack-move), `E` STOP (cancels current + queue), `T` FIRE
  POS, `F` MOVE FAST (road-based), `G` REVERSE (back up keeping hull facing), `R` FAST ATTACK (road-based
  attack-move; owner addition, D41).
- **Queueing**: Shift appends behind current orders; STOP clears the whole queue.
- **Camera**: WASD/arrows pan (both bound, D41), wheel zoom (**the hover unit + wheel follow zoom was removed in
  M11-W, D50** - the wheel tilts with its modifier and never selects), middle-drag rotates (drag-pan deleted), a
  middle double click resets the view (M11-W), Space jumps to the newest alert or centres on the selection (M12-E).
- **Unit information panel (`I`)**: full data sheet for selected or tracked enemy unit, colour-coded red/orange/
  green/blue. Only fields present in game data are shown (D41).
- **Flares**: ATTACK, DEFENCE, HELP, custom message under the map; smoke/map marker + message + audio alert.

### Slices

| Slice | Content |
| --- | --- |
| M11-A | Order queue foundation + input cleanup: `CommanderOrderQueueService`, Shift modifier, queue markers, STOP clears queue; unbind conflicting old unit hotkeys; group 0-9 and Shift+Ctrl add; Tab by type; Ctrl+click same type | **delivered**, see the M11-A section at the top |
| M11-B | Basic orders: ATTACK `Q`, STOP `E`, MOVE FAST `F`, FIRE POS `T` (spike direct ground fire; fallback hold-and-engage circle) | **delivered**, see the M11-B section at the top |
| M11-F | Order behaviour: ATTACK stops and holds while engaged, then resumes; the road toggle deleted, transport mode per order (O5, O1) | **delivered**, see the M11-F section at the top |
| M11-G | Console layout: 3x4 grid with the contextual row (BUILD, RADAR ON/OFF, merged DISBAND/DEL) and a hotkey badge (O2, O9) | **delivered**, see the M11-G section at the top |
| M11-H | Advanced orders: FAST ATTACK `R`, REVERSE `G` (O4, O8) | **delivered**, see the M11-H section at the top |
| M11-C | Mouse targeting: RMB enemy attack, RMB minimap move, right-drag facing, hover line-of-fire with reason text; camera arrows + WASD pan, middle-drag rotate (drag-pan deleted), hover follow zoom (O6, O10, O11); protocol 13 | **delivered**, see the M11-C section at the top |
| M11-D | `I` unit information panel: colour bands, **game data only** - no curated or invented fields (O12) | **delivered**, see the M11-D section at the top |
| M11-E | Flares: four types, synced flare events, map buttons, smoke + marker, teammate message/audio alert, `Space` jump to the last alert; acceptance pass and docs cleanup (O13, O11); protocol 14 | **delivered**, see the M11-E section at the top |
| M11-J | Commander artillery ownership: suppress the base-game artillery AI for Commander-built artillery (O7) | **delivered**, see the M11-J/M11-K section at the top |
| M11-K | FIRE POS as a real barrage (O3) | **delivered** with M11-J |

### Spikes (all answered)

1. **FIRE POS** (M11-K): manual aiming cannot fire at all - `Turret.FixedUpdate` returns before the firing check in
   manual mode - so the area assigns the nearest *observed* enemy inside the circle as the station target. See the
   M11-J/M11-K section at the top.
2. **REVERSE / right-drag facing** (M11-H, M11-C): the base game has no reverse/facing entry point, so the mod drives
   the hull itself (`CommanderReverseService`, `CommanderFacingService`).
3. **Flare visuals** (M11-E): 0.35.4 has no signal-flare prefab, so the base game's own contact smoke and hit-marker
   sound are used.
4. **Unit info data** (M11-D): no curated table - the panel shows only the fields the game data has.

## M9 partial delivered - builder construction time and earthworks

| Piece | Where | Note |
| --- | --- | --- |
| Build time proportional to cost | `Core/CommanderSettings.cs`, `Core/CommanderConstructionService.cs`, `Core/CommanderBuildOrderService.cs` | `max(MinimumConstructionSeconds, cost * ConstructionSecondsPerCash)`; builder parks at the outline and accumulates progress, leaving the site pauses it |
| Buildable emplacements | `Core/CommanderFactoryCatalog.cs`, `Core/CommanderConstructionService.cs` | `Emplacement1_MG`, `Emplacement1_23mm`, `Emplacement1_ATGM`, `Emplacement1_MANPADS`; spawned through `Spawner.SpawnBuilding` with no product, registered against the building cap |
| Busy builders pinned | `Core/CommanderBuildOrderService.cs`, `Core/CommanderConstructionService.cs`, `Units/CommanderRepairPatches.cs` | only free builders are picked for new orders/reassignment; a builder on a pending order or with a repair job keeps it, a builder the player assigned by hand stays pinned until the build completes; with no free builder the paid order waits in the pending list and starts as soon as one is free |
| Depot dispense queue | `Core/CommanderDepotService.cs`, `Net/CommanderState.cs`, `Net/CommanderNet.cs`, `UI/CommanderCommandCard.cs` | clicking a depot dispense card while the depot is busy queues the unit; the card shows the queued count, right-click clears that queue; queue entries are synced (protocol 8) |
| Faster camera pan | `Core/CommanderSettings.cs`, `Camera/CommanderCameraPatches.cs` | `CameraPanSpeedMultiplier` default 15 scales WASD and edge-scroll pan; boost still multiplies on top |
| Synced construction progress | `Net/CommanderState.cs`, `Net/CommanderNet.cs` | pending build entries carry `Progress` (-1 travelling, 0..1 constructing); protocol **7** |
| Build menu and pending markers | `UI/CommanderBuildMenu.cs`, `UI/CommanderSelectionCard.cs`, `UI/CommanderCommandCard.cs` | fortification rows in the same sidebar, cost and build seconds on every row, `PLANNED`/`BUILDING <percent>` labels |
| Starting cash | `Core/CommanderSettings.cs` | `StartingCash` default is 350 so a first factory (120/200) is affordable |

## M1: where the build differs from the plan

Kept short, so the next milestone does not have to reconstruct it:

| Planned | Built |
| --- | --- |
| Messages: hello, snapshot, intent, transaction event | Hello, snapshot, intent only. The newest cash-flow line travels inside the snapshot as `LastTransactionText` (D21); a dedicated event stream is a M2 decision once the feed exists |
| "heartbeat and deltas" in `CommanderNet` | One full snapshot per change plus a 10 s heartbeat. No deltas yet |
| `Protocol` inside `CommanderState` | Protocol lives on each message (`CommanderState.CurrentProtocol`); the state stays pure data |
| `SendIntent` only | Also a server-side shortcut on `CommanderStateService.Request*` so a host applies its own action directly and only a client goes over the wire |
| No `ExecuteCommandLocal` call | The client sends the hello straight after seeing the command descriptor, so the chat command exists only as the discovery signal (running `/nocommander` by hand still registers the peer) |
| `Net/CommanderNet.cs` and the csproj untouched | Added a `Mirage.SocketLayer.dll` reference (needed by Mirage's `Send` overloads) |

## Residual questions

These are small and do not block M1; they are answered in code with the stated default and revisited after the
slice runs:

1. **Starting force against the cap** - D25 counts Commander-produced units; the starting force is spawned by the
   Commander, so it counts. Default: count it (four units).
2. **`6x6_1_AA` / `6x6_1_AT` lookup** - resolve by the same names the mission data uses, with a fallback by
   `VehicleType` (`AAA` / `AFV`) if a name is missing on a map.
3. **Faction vehicle roster source** - the mod already collects it from `Faction.ConvoyGroup` constituents
   (`CommanderGameAccess.CollectFactionVehicleDefinitions`); use that first, and fall back to the full
   `VehicleDefinition` list when the faction has no convoy groups.
4. **`enrichmentPlant1` / `refinery_main`** - not in the Commander's construction list for now (D26). Candidate
   later: airbase/helipad/refinery/enrichment buildings as the D14 "later" construction list.
5. **Warhead deduction timing** - deduct from the airbase's `WarheadStorage` when the launcher order is accepted
   at the depot (recommended: refund on failed spawn), rather than at production, so the warhead is locked to a
   real spawn attempt.
6. **Multiple airbases with warheads in range** - pick the nearest with enough warheads.
7. **Disband cancel** - a unit already driving to a depot may be re-tasked; treat a new move order as a cancel of
   the disband order (recommended).
8. **`ProductionTimeMultiplier` scope** - applies to every Commander factory, including tasked mission factories
   (recommended: yes, to keep one tuning surface).

## Standing rules for all milestones

- No `FactionHQ.factionFunds` reads or writes outside the D1-mandated economy read of the income fields.
- No unit spawn that is not preceded by a production order and a reserve entry.
- Every commander mutation goes through an intent RPC and is applied on the server only.
- Delete rather than comment out (D33); the git history is the archive.
- Every wallet change emits a transaction line (D21).
