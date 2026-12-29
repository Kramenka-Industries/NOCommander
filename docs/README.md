# Commander redesign documentation

This folder describes the **target state** for the NOCommander mod after the balance pivot: the Commander becomes
a ground-and-sea force commander with a real economy instead of a cheat-style unit dispenser.

The redesign is mostly built. Both question rounds are answered and recorded as D1-D39, plus D40 (wargame command
schema), D41 (the M11 open-issue rulings) and D42 (artillery ownership and the FIRE POS barrage). Milestones M1
(synced state model and network layer), M2 (economy core), M3 (caps, reserve, building registry, production
cost/time rules), M4 (depot dispensing from the reserve, disband/recycle), M5 (factory construction, single-product
production into the reserve, tasking mission factories, nuclear launcher warheads) and M6 (the aircraft and
SAM-site stacks and their UI are deleted: -40 files, -16.8k lines) are built, with a temporary F6-F11 debug harness
(Shift for the second action on each key; F12 is avoided because Steam uses it for screenshots). The UI pass is built: **UI-1** (fixed docked HUD - top bar with alerts, selection card, contextual
command card, group strip), **UI-2** (build flow with ghost placement and the production readout), **UI-3**
(feedback, quick reinforce, planned-build selection and command ergonomics) and **UI-4** (fixed-perspective RTS
camera and the Q/E/T/F/G order hotkeys, superseded on unit selections by M11). **M7 is delivered**: shipyard ship
production, naval reserve launch and ship disband/recycle (a ship sails back to the faction's sea spawn point to be
recycled, D47). **M9 is delivered**: builders construct
factories and the base game's emplacements over a build time proportional to the cost, at their own `Repairer` rate,
and a free builder is only sent to a site within 5 km (closest site first). **M11-A is delivered**: the order queue
foundation and the input cleanup for the wargame command schema (queued waypoints with Shift-append, STOP clears the
queue, ten control groups 0-9, Shift toggle / Ctrl same-type selection, Tab by type, and the UI-4 unit hotkeys
unbound so `Q`, `T` and `F` are free). **M11-B is delivered** too: the basic console orders ATTACK `Q`, FIRE POS
`T` and MOVE FAST `F` on the queue (FIRE POS is the hold-and-engage area order the plan named as the fallback).
**M11-F is delivered** as well: an ATTACK now stops and holds while it is engaging and resumes when the area is
clear, and the transport mode is part of the order (MOVE crosses country, MOVE FAST uses the roads) so the ROAD
toggle is gone. **M11-G is delivered**: the command card is 3 wide by 4 tall with a contextual row (BUILD, RADAR
ON/OFF, one merged DISBAND/DEL cell that disbands on a click and destroys after a 5 s grace on a double click) and
hotkeys drawn in corner badges. **M11-H is delivered**: FAST ATTACK `R` (road travel + stop-and-engage) and
REVERSE `G` (a retreat point - the base game has no reverse steering, documented), so the whole console order set is
in. **M11-L is delivered**: a player order takes a builder off its build order (the site waits for another
builder, nothing refunded) and a builder that never reaches its site is released after a timeout. **M11-C is
delivered** too: right-click an enemy is an attack order, right-click the map is a move, right-drag sets facing, a
hovered enemy shows the line of fire, the arrows pan with WASD, middle-drag rotates and hovering a unit + wheel
enters the follow camera. **M11-D is delivered**: the `I` unit information panel - weapons, platform, colour bands,
game data only. **M11-E is delivered**: four flare types from buttons under the map (map ring, world beacon, game
smoke, audio alert) and `Space` jumping the camera to the last flare or unit loss. **M11-J and M11-K are delivered**:
Commander-built artillery no longer has the base game's `MobileArtilleryAI` drive it or its turret auto-fire - it
fires only under a player's attack order - and FIRE POS is a real barrage that assigns the nearest observed enemy
inside its circle as the station target. That closes M11 and the whole owner-report list. **M11-M is the fix pass
after the play-test**: the per-tick build-pass and map-icon `NullReferenceException`s are gone, a builder takes a
build order from a right-click on the planned footprint and is no longer sent off to repair by the base game's
`Repairer`, the repair cell cycles `PRIORITY / NEAREST / OFF` so a builder can be told to only build, and an artillery
piece lobs its FIRE POS shot at 45 degrees or more over terrain. **M11-N** is the builder-steering pass after that:
a builder on a build order drives straight at its site on the mod's direct route, turns toward a destination that is
behind it, and keeps one exit point while it is inside the footprint - so it drives out and builds instead of
spinning in place. **M11-O** adds the base game's supply buildings to the build menu (munitions depot, munitions
bunker, vehicle depot); the munitions stores arrive fully stocked. **M11-P** draws a FRONT / FRONT EXIT arrow on the
placement footprint, so a building with an exit can be turned the right way. **M11-Q** drops the mission-name
feature gate: every mission, campaign missions such as Cold Front included, gets the full HUD (the old restriction
is an opt-in `[General] CoreModeOnly` setting). **M11-R** makes a Commander-controlled factory clickable, so the
existing `PAUSE` / `RESUME` switch can stop it filling the reserve forever, and **M11-S** sends the units bought
through the reinforce menu to their point under a FAST ATTACK order. **M11-T** solves the artillery lob with the
base game's own trajectory simulation (45 degrees or more, on ATTACK as well as FIRE POS), **M11-U** rebuilds a
destroyed Commander building when a builder is right-clicked on its ruin and **M11-V** repairs a damaged friendly
structure the same way; **M11-W** is the mouse contract (left selects and works the menus, right orders, the middle
button is camera-only with a double-click birds-eye reset, the wheel scrolls and tilts with a modifier and never
selects) - the authoritative table is [ui/wargame-commands.md](ui/wargame-commands.md), decision D50; the standard
view is the steep 78 degree command perspective. **M7 and M8 are delivered** too: ships disband/recycle by sailing
back to the faction's sea spawn point, and the ground resupply policy switch (`RESUPPLY: ALL / COMMANDER / OFF` on
a logistics unit) gates the base game's automatic ammo-truck dispatch. Owner reports collected
after M11-B (the road button, the second command-card row, FIRE POS, FAST ATTACK, ATTACK stopping, right-click
attack, artillery auto-fire) and the schema cross-check (REVERSE `G`, the ATTACK/`Q` card label, map right-click,
the camera contract, the unit panel, the flares) are tracked in [09-open-issues.md](09-open-issues.md) and answered
in D41/D42. The UI target and its decisions are in [ui/commander-ui-design.md](ui/commander-ui-design.md).
**M12-D is delivered**: `B` is a real global build key and the contextual row no longer drops a cell (M12-C, map
selection, shipped and was removed again at the owner's request, O50). **M13 is delivered**: a builder right-clicked on
a wreck drives there, recycles and removes it (base game's own `Disintegrate`, obstacle included) and returns 20% of
that unit's price to the Commander; the base game's automatic `WreckCollector` is parked for Commander builders
(O44, D51, protocol 16).
**M14 is delivered**: holding Shift while placing a reinforcement point keeps that unit selected for rapid placement of
several (O45, D52).
**M12-F (the document sweep) delivered**: the root README now describes the current mod and the stale doc lines were
fixed (O41, O42). **M15 is delivered**: a tractor pulls a listed trailer and a flatbed carries a listed container from the editable
`classes.yml` list, and payloads spawn with their hauler (O48, D53). **M17 is delivered**: the carried payload stays
visible and frozen behind the tractor / on the flatbed (never intersecting or flung), `LOAD` / `UNLOAD` are
shift-queueable orders with a synced status note on the unit card (no 3D label over the hauler), right-clicking an empty hauler on a matching payload loads it
(fast-moving by road when out of reach), and spawned/unloading haulers no longer spin in place (O51, D56, protocol 17).
**M16 is delivered**: REVERSE drives through the ground-vehicle job's own reverse input and clears the stationary
kinematic latch (O46, D54); artillery without `MobileArtilleryAI` is detected by turret flag or weapon data, gets
the mod's FIRE POS/ATTACK fire control and an ATTACK stand-off point at range (O47, D55).

| Document | Purpose |
| --- | --- |
| [01-commander-role.md](01-commander-role.md) | What the Commander is responsible for, and what he must never touch. |
| [02-economy.md](02-economy.md) | Commander cash reserve: income sources, sinks, caps, disband refunds. |
| [03-production.md](03-production.md) | Factories, single-product production, the reserve, depots, naval launch, disband. |
| [04-aircraft-exclusion.md](04-aircraft-exclusion.md) | What removing aircraft command deletes or reworks. |
| [05-basegame-reference.md](05-basegame-reference.md) | Verified Nuclear Option 0.35.4 mechanics the design depends on. |
| [06-code-impact-map.md](06-code-impact-map.md) | Which mod files are deleted, rewritten, added or kept. |
| [07-decisions.md](07-decisions.md) | Decision log D1-D39 with the owner's answers and their consequences. |
| [08-implementation-plan.md](08-implementation-plan.md) | Milestones, what M1 delivered, and the remaining work. |
| [09-open-issues.md](09-open-issues.md) | Owner-reported bugs and changes collected after M11-B, the cross-check of the wargame command schema against the code, with the code locations and the verified base-game facts (O1-O34, all fixed). |
| [ui/wargame-commands.md](ui/wargame-commands.md) | Authoritative wargame command schema (supersedes earlier control/hotkey decisions where they conflict). |

Status markers used across the documents:

- **DECIDED** - recorded in [07-decisions.md](07-decisions.md) with its D-number; not open for redesign.
- **PROPOSED** - our recommendation, not yet confirmed.
- **OPEN** - not decided yet, tracked in [08-implementation-plan.md](08-implementation-plan.md#residual-questions).
