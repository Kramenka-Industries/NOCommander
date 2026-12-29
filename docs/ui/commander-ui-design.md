# Commander UI design (decided)

The target for the Commander HUD after M6. The two reference documents in this folder
([`rts-rtt-ui-&-command-schema.md`](rts-rtt-ui-&-command-schema.md) and
[`rts-user-experience-interface-commands-feedback-and-camera.md`](rts-user-experience-interface-commands-feedback-and-camera.md))
set the standards; this file records what the mod will actually do, with the owner's answers. Goal: a
**wargame / Command & Conquer style** command experience.

Decision IDs are `U1`, `U2`, ... and are referenced from the milestone slices in
[`../08-implementation-plan.md`](../08-implementation-plan.md).

## U1 - Fixed edge layout, no more floating windows

**DECIDED.** The HUD is a fixed set of docked regions. The draggable-window system (CMD panel, reserve window, depot
window, radar window, pinned window) is retired; only SETTINGS stays a floating window.

```
+---------------------------------------------------------------------------+
| CASH 1 250  +2.5/30s   SCORE 340 | RESERVE 3/20  UNITS 7/150  BLD 1/100 | ! |
+---------------------------------------------------------------------------+
|                                                                           |
|                       BATTLEFIELD  (kept clear)                           |
|                                                                           |
|  +--------+   +-------------------------------------+   +---------------+  |
|  +--------------------------+                    +------+-------------+  |
|  | SELECTION / STAT CARD    |                    |GROUP |1 2 3 4 5 ...|  |
|  | [MBT] Linebreaker        |                    +------+-------------+  |
|  | HP ####.... 62%  AMMO ## |                    | COMMAND CARD         |  |
|  | 3x MBT  2x AFV6-AA 1xCEV |                    | STOP  AI    HOLD     |  |
|  +--------------------------+                    | BUILD RADAR DISB/DEL |  |
+---------------------------------------------------------------------------+
```

| Region | Anchor | Contents |
| --- | --- | --- |
| Top bar | top, full width, 34 px | cash + income preview, Commander score, the three caps, alert badges, cash-flow ticker |
| Selection card | bottom-left | identity, hold state, health, ammo, order (with the transport mode it implies), per-type counts for a multi-selection |
| Group strip | above the command card | nine control-group slots with live unit counts, click to recall |
| Command card | bottom-right, 3 wide by 4 tall (M11-G) | the 3×3 grid of unit/order cells plus one contextual row of three slots (BUILD, RADAR ON/OFF, merged DISBAND/DEL), hotkeys in corner badges |

The **tactical map is not part of this layout**: the existing movable, zoomable, camera-following tactical map
window stays at the top right (see U5).

Rules taken from the reference docs and adopted here:

- The battlefield centre stays clear; every persistent element is at an edge (R2, R3).
- Every panel is a fixed rectangle computed by one layout class, so nothing drifts and muscle memory works.
- The base game's own HUD is **kept**; the top bar docks above it. Only the screenshot tier (`H` cycle) hides
  everything, as today.

## U2 - Command card: contextual 3×3 grid

**DECIDED.** Same grid position always; contents depend on the selection (C&C-style contextual commands, wargame
clarity). Every button carries a tooltip that says what it costs and what happens.

**Superseded by U15 / D40.** The authoritative wargame command schema is
[`wargame-commands.md`](wargame-commands.md). Per-unit order hotkeys are `Q` ATTACK, `E` STOP, `T` FIRE POS,
`F` MOVE FAST, `G` REVERSE; earlier conflicting unit hotkeys are unbound when M11 lands. `R` is no longer reserved
for a separate retreat command (REVERSE is `G`). RADAR, REPAIR mode and RELOCATE remain mouse actions unless they
conflict with the wargame schema. **ROAD on/off is gone (M11-F, D41):** the transport mode is part of the order -
a plain move crosses country, MOVE FAST takes the road network - so there is nothing to toggle. **The card grew a
fourth row (M11-G, D41):** the 3×3 grid holds the unit/order commands and the row below it holds three contextual
cells (BUILD for a builder, RADAR ON/OFF, the merged DISBAND/DEL), hotkeys drawn in corner badges.

**PIN is gone.** The pinned-unit list was dead code: control groups (Ctrl+1-9 assign, 1-9 recall) are the
selection persistence, and the new group strip (U11) shows them. Since M11-G the delete and disband cells are one
button: a click disbands, a fast double click destroys after a 5 s grace period, and while either runs the cell
reads `CANCEL` - another order given to the unit cancels it too (D41).

| Selection | Buttons |
| --- | --- |
| Ground/naval units | grid: `STOP`, `ATTACK`, `FIRE POS`, `MOVE FAST`, `FAST ATTACK`, `REVERSE`, `HOLD`, `AI` and the ninth `LOAD` / `UNLOAD` cell for a tractor or flatbed (M17, O51); contextual row: `BUILD` (a builder), `RADAR ON/OFF` (a radar unit), `DISBAND / DEL` (one merged cell, M11-G), `REPAIR`, `RESUPPLY` and `RELOCATE` when they fit; `ROAD` is deleted in M11-F, `PIN` is gone |
| A factory the Commander owns | product + progress + `PAUSE`/`RESUME` (M5 continuous model) |
| A mission factory that can be tasked | `TASK` / `RELEASE` (D10, D27) |
| A vehicle depot | `DISPENSE` rows from the reserve (M4), one button per definition present |
| Nothing / build context | `BUILD` -> build menu (U3) |

## U3 - Build flow (C&C placement)

**DECIDED.** Click `BUILD` -> pick `factory_tall` / `factory_large` -> pick a product from the faction roster
(`CommanderFactoryCatalog.GetProducts`) -> **placement mode**: a ghost at the cursor, tinted green/red from the
same validation `CommanderConstructionService` already runs, mouse-wheel rotates, LMB confirms (pays, orders the
build), RMB cancels. The same menu lists the buildable **fortifications** (the four `Emplacement1_*` objects)
below the factories: picking one goes straight to placement with no product step.
Replaces the F8 debug key.

While the build menu is open it takes the left-hand side as a temporary C&C-style sidebar (factories + products,
fortifications, with cost and time from `CommanderProductionRules` / `CommanderConstructionService`), and collapses
to the command card again when done. A pending footprint shows `PLANNED` while the builder travels and
`BUILDING <percent>` while it constructs (protocol 7).

## U4 - Production model stays continuous

**DECIDED.** A factory produces on its interval and pauses when it cannot pay or the reserve is full (M5). The UI
shows the progress bar and the pause reason; no order queue is added. Reason: it matches the base game's factory
rhythm, the pause state is already synced, and it needs no queue machinery (Zero-K: prefer richer commands over
new state).

## U5 - The tactical map is the map (changed after UI-1)

**DECIDED (revised).** UI-1 added a fixed bottom-left minimap, which left the player with **two** maps: that square
and the existing movable tactical-map window at the top right. The bottom-left minimap is **removed**; the
top-right tactical map is the one map, because it is zoomable and already follows the camera
(`CommanderTacticalMapService`). It keeps its LMB-select / RMB-order / jump-to-position behaviour and the base
game's fullscreen map (`M`) stays as the on-demand view.

**Revised again after play-testing:** the map is **fixed** at the top right, directly below the HUD top bar, not a
draggable window - it is re-docked every frame, so it can never be lost or pushed under the bar. The floating and
drag behaviour is gone, and so is its header bar: the panel is the map, with the FOLLOW / CENTER / POV controls on
a strip under it (see U14).

Pings: the **under-attack** ping (UI-3) is drawn on the tactical map, not on a HUD square.

## U14 - Play-testing fixes after UI-2

Owner feedback, resolved immediately:

| Fix | Rule it establishes |
| --- | --- |
| Placement ghost is the **building footprint** (projected outline + centre cross), not just a text box; the label is small and sits above it | a ghost must show *what* and *where*, not only *whether* |
| Building needs a **builder on site**: a friendly repair-capable vehicle (CEV, jackknife) within `BuilderRangeMeters` (250 m). The check lives in the shared placement validation, so the ghost turns red for the same reason the order is refused | building, like repairing, is the builder's job (D28; M9 will add build time) |
| **Command card hidden with no selection**; the group strip **drops to the bottom edge** in its place; the group strip itself hides when no group holds units | the right column only shows what can act right now |
| **BUILD is a global `B`** | the card hides with no selection, so the build key cannot live only on a card cell |
| Producible units = **the whole ground-vehicle encyclopedia**, faction convoy roster folded in | the convoy roster is a handful of types; radar, R9 launchers and most vehicles were missing (D31 revised) |
| Build sidebar moved to the **left edge** (between top bar and selection card) | the tactical map owns the right-hand corner |
| Tactical-map **header bar removed** (`MAP`, `?`, `X`); camera controls became a strip **under** the map; `CENTER` now really works | the header was chrome; the strip sits outside the map rect so a button click is never also a map click. `CENTER` failed because the free camera re-derives its rotation from the free state's pan/tilt fields, which `CenterOnSelection` did not update |

A second round of feedback, also resolved:

| Fix | Rule it establishes |
| --- | --- |
| **BUILD only with a builder selected** (CEV or jackknife, i.e. a repair-capable vehicle); the card's BUILD cell and its `B` key appear only then | building is the builder's job (D28) |
| **No builder-distance rule at placement.** The order is taken, *the closest builder drives to the site*, and the factory is **raised on arrival** (`CommanderBuildOrderService`). If the builder dies, the next one is tasked; with none left the order is dropped and refunded. A re-issued move order keeps a drifted builder on course | the builder travels; build-up time is the later M9 milestone. **Refined in M9:** placement is still unrestricted, but an *automatically* assigned builder only takes a site within `BuilderAssignRangeMeters` (5 km) and prefers the closest pending order, so builders stop crossing the whole map; a manual assignment stays unlimited (see `../08-implementation-plan.md`, M9 remainder delivered) |
| **Pending-build marker**: an amber footprint + `BUILDING <name>` at the site while the builder is on the way; the placement ghost adds `NO CEV OR JACKKNIFE AVAILABLE TO BUILD` when there is nobody to send | the delay must be visible |
| **Obstruction check counts ground vehicles and ships only.** Containers, scenery and dismounted pilots are `Unit`s too, but they are not something to make room for | open desert was marked "a unit is standing there" |
| **ESC cancels placement** and removes the ghost, like RMB | one way out of every mode |
| **Returning from the pause menu** no longer leaves the map fullscreen: the base game re-maximizes it on resume and the tactical map takes it back to its docked top-right panel (a deliberate fullscreen has `activeMap` set, so the `M` key and the naval rally pick still work) | Commander mode keeps its own layout |

And a third small fix, with a planned follow-up:

| Item | State |
| --- | --- |
| **Placement click debounce**: the product click in the build menu used to fall through as the placement click. `CommanderBuildService` now needs a **fresh primary press after placement began** (`clickArmed`) before `Confirm` acts | fixed |
| **Planned buildings are clickable** (owner, future option): click a pending-build footprint to open its command card, where `CANCEL` refunds the order and `BUILD HERE` sends a chosen builder to raise it - even if that builder did not place the order | **done in UI-3** (pending builds are in the synced state, protocol 6) |

Planned-building interaction, design notes for UI-3:

- pending build orders become part of `CommanderState` (site, yaw, building key, product key, cost, builder id), so a
  client can draw and hit-test the amber footprint;
- clicking a footprint selects the *pending order* (a third selection kind beside units and buildings) and the
  command card shows `CANCEL` (refund the full cost, drop the order) and `BUILD HERE` (reassign to the selected
  CEV/jackknife, or the closest one if none is selected);
- **right-click a planned building with a builder selected = `BUILD HERE` for that builder** (owner): the builder
  you have selected is sent to raise that order, even if a different builder placed it. It falls out of the normal
  order model - right-click already means "do the contextual thing here" - so a builder right-clicked onto a
  footprint reassigns, while every other unit right-clicked onto it still just moves;
- the server side already reassigns when a builder dies (`CommanderBuildOrderService.Reassign`), so this only adds
  the two player-triggered intents (`CancelBuildOrder`, `AssignBuilderToOrder`) plus the right-click shortcut calling
  the same assign intent.

Built in **UI-3** (see `../08-implementation-plan.md`):

- **Quick reinforce panel** (anti-tedium): pick a unit from the reserve, click a map/world point, and the nearest
  depot dispenses it and drives it there - no need to hunt for a depot and move the unit yourself. It is a
  dispense plus a move order, so it belongs with the other command-feedback work.
- **Builder approach rule**: the builder only has to touch the outside of the planned ground footprint, not drive
  into the middle of the future building.

## U11 - Control-group strip

**DECIDED.** A nine-slot strip directly above the command card, same width: `1..9` with the live unit count per
group, click to recall, hover tooltip explaining Ctrl+N to bind. It replaces the pinned-unit list and is the
visible half of the highest-leverage RTS feature from the reference docs.

## U12 - The map is one map, the HUD scales as a whole

**DECIDED.** Two supporting decisions:

- **HUD scale** is a single config multiplier, `UI/HudScale` (default **2**), on top of the automatic resolution
  preset. Everything - panels *and* text - is drawn through one `GUI.matrix`, so text scales with the panels and a
  player who cannot read the HUD only has to raise that one number. (Owner: the first UI-1 build was too small and
  the text barely readable at default.) **The tactical map is excluded from `HudScale`**: it keeps the resolution
  preset (`MapScale`), because it was sized for that and scaling it swallowed the screen. It is drawn in its own
  matrix block and its top edge is offset below the (scaled) top bar.
- **The debug harness is HUD, not an overlay**: it draws through the same scale matrix and theme, docked
  bottom-left above the selection card, so it stops sitting on the base game's chat and kill feed. It is shown
  **only while Commander mode is active**, like the rest of the Commander HUD.

## U13 - The CMD button claims the seat and takes the RTS view

**DECIDED.** Pressing the CMD launcher outside Commander mode does three things in one action:

1. **Claims the Commander seat** for the local player if it is free (`CommanderStateService.RequestClaim`).
2. **Snaps the camera to a top-down RTS view**: 78° pitch (62° before the M11-W play-test, O33), a fixed starting altitude and, on the first entry of a
   mission, centred on the friendly vehicle depot that spawns the starting force so the initial units are easy to
   find. Later entries keep the player's current view position.
3. **Is greyed out when another player holds the faction's seat** (D3, one Commander per faction): it reads
   `CMD / TAKEN` and hovering says who commands.

## U6 - Selection card

**DECIDED.** One unit: name, hold state, road state, health %, ammo level, current order. Multi-selection: count
per type plus combined health, and the shared order buttons (the intersection). No portraits - the mod has no unit
art, and a blank box is worse than none.

**M11-F:** the per-unit road state is gone with the ROAD toggle, so the selection card shows the transport mode the
head order implies instead (`ORDER  MOVE FAST  |  roads` / `ORDER  ATTACK  |  cross-country`).

## U7 - Alerts

**DECIDED (scope).** Only two alerts for now, as badges in the top bar:

- `RESERVE FULL` - the reserve hit its cap (production is pausing on it).
- `OUT OF CASH` - the wallet cannot pay the next unit (production is pausing on it).

Deferred (see below): "unit lost" (the base game already prints unit-killed messages, enhancing them is a separate
job) and "under attack", which is a **ping on the tactical map** rather than a top-bar badge.

## U8 - Deferred work, kept on purpose

Recorded so nothing is forgotten. Each maps to a later milestone in `08-implementation-plan.md`.

| Deferred | Where it lands | Why |
| --- | --- | --- |
| Under-attack **minimap ping** | **done in UI-3** | Needs a damage hook plus a ping list; the minimap exists from UI-1 |
| "Unit lost" alert (enhance the base kill message) | **done in UI-3** | The base game already prints unit-killed messages; enhancing them is a separate, small job |
| Attack-move, FIRE POS, MOVE FAST, REVERSE, enemy attack, facing drag, line-of-fire, unit info panel, flares | **M11-B..E** (wargame command schema, see U15) | Supersedes earlier order set; the queue they ride on landed in M11-A |
| Shift-queue of orders | **done in M11-A** | `CommanderOrderQueueService`: a per-unit queue the server advances on arrival; Shift appends, a plain order replaces, STOP clears it |
| Double-click "all of type on screen" | **done in UI-3** | Selection sugar, no new data needed |
| Tab cycle | **changed in M11-A** | UI-3 cycled idle units; the schema's Tab cycles the selection **by unit type**, so that is what it does now |
| Pinned-unit list | never | Removed: control groups + the group strip cover it |
| **Quick reinforce panel** (reserve unit -> nearest depot -> drive to clicked point) | **done in UI-3** | Anti-tedium; dispense + move order in one action (U14) |
| Double-tap control group -> jump camera | **done in UI-3** | Groups assign/recall; M11-A made them ten slots (Ctrl+1-9 and Ctrl+0, Shift+Ctrl adds) |
| Order hotkeys (`A`/`S`/`H`) | **Superseded by U15 wargame schema (M11)** | Q ATTACK, E STOP, T FIRE POS, F MOVE FAST, G REVERSE; older conflicting unit bindings unbound |
| **Retreat command** on `R` | **Superseded by D40** | Wargame schema uses REVERSE on G; `R` is no longer reserved |
| Wheel zoom, edge scroll, drag pan, camera rotation | **UI-4 done; M11 adds wargame camera controls** | UI-4: WASD pan, wheel zooms, edge scroll, middle drag pans, Ctrl+middle rotates, Alt+middle free look. M11 supersedes where conflicting: arrows also pan, middle-drag rotates, hover-unit wheel follow zoom, Space jumps to last flare or friendly unit loss |
| Order feedback markers beyond MOVE/RALLY | **done in UI-3** | Needs a small marker registry keyed by order kind |
| Stat-card combat stats / full `I` unit information panel | **M11 (U15)** | Colour-coded weapons, armour, mobility, optics, fuel and type data; omit unavailable fields rather than invent them |
| Portraits / veterancy chevrons | never | No art, no veterancy concept in this mod |

## U16 - Reinforce panel behaviour (standard UI/UX)

**DECIDED.** The quick-reinforce panel follows the same click discipline as building placement and sorts every
reserve entry, ground vehicles and ships alike:

- **One click picks the unit card.** That click only selects the reserve unit and starts target mode; it never
  places a target in the world (the selecting mouse-up is debounced, a fresh primary press is required).
- **A second, separate click places the target.** Ground vehicles target a ground point (nearest depot dispenses);
  ships target a water point (launch from the sea spawn point). The target ghost says whether ground or water is expected.
  Since M12-A (O35, D50) that second click is the **right** button - the target is an order to the dispensed unit.
- **ESC cancels target mode** at any time (right click confirms it).
- **Holding Shift at confirm keeps the picked unit armed** so successive right clicks place several reinforcements on
  separate points without re-picking the row (M14, O45, D52). Without Shift the mode ends after one
  placement; ESC or an empty reserve ends it either way.
- **Ships live in the reserve too.** The reinforce panel lists ships from the naval reserve alongside ground
  vehicles, and its ship rows launch through the same target flow; the separate Naval Reserve panel remains for
  fleet launch management.
- This debounce/cancel contract is the standard for every panel-to-world targeting flow: build placement, quick
  reinforce, naval launch, and any later order that picks a world point.

## U17 - Queueing instead of refusing is a UI/UX cornerstone

**DECIDED.** If a command is not possible *right now because it waits on something*, it is queued instead of refused.
The goal is to prevent unnecessary clicks and fighting the UI. Only genuinely invalid input (an unknown unit, no
reserve stock, a point with no navigable water, a placement on water/steep ground) is refused; a temporary blocker (busy
depot or sea spawn point, cooldown, field cap, building cap, warhead availability, no free builder, no free
production slot) is a wait condition and queues the command until it clears.

- **Spawn triggers**: vehicle depot dispense, quick reinforce and naval launch all accept and queue in the order
  they were given, then execute automatically when the condition clears.
- **Construction**: a paid build order waits for a free builder and a free building slot instead of refusing.
- **Production**: a factory pauses when it cannot pay or the reserve is full and resumes automatically (queue by
  another name, no click required).
- A queued order keeps its intent: quick-reinforce keeps its target point and drives the unit there when it appears;
  a queued naval launch keeps its water rally point.
- The UI shows queued counts where relevant (depot card badge, reinforce panel `(queued n)`) and right-click clears a
  queued depot dispense.
- Cancel a target mode before it is queued with RMB/ESC; once queued it is server state and runs when possible.
- This is the standard rule for every current and future spawn/build panel, not a per-panel exception.

## U15 - Wargame command schema (authoritative, supersedes earlier controls)

**DECIDED (D40).** [`wargame-commands.md`](wargame-commands.md) is the authoritative command schema. It supersedes
any earlier UI-1/UI-4 control, camera or order decision that conflicts; where a newly assigned hotkey conflicts with an
existing hotkey, the existing binding is unbound.

- **Console (unit commands panel)**: ATTACK `Q`, STOP `E`, FIRE POS `T`, MOVE FAST `F`, REVERSE `G`.
  **Built in M11-A:** STOP is `E` (and clears the queue). **Built in M11-B:** ATTACK `Q`, FIRE POS `T` and MOVE
  FAST `F` (a target-click mode per order, a fixed 80 m area for FIRE POS since M11-F - the wheel is the camera
  zoom); REVERSE `G` is still open and HOLD / AI remain mouse-only cells.
- **Selection**: LMB, box select, Shift add/remove, Ctrl+click same type, Tab cycle by type, Ctrl+1-0 create group,
  1-0 recall, Shift+Ctrl+number add to group. **All of this is built in M11-A**: Shift+LMB toggles, Ctrl+LMB selects
  the same type on screen, Tab cycles by type, and there are ten control groups (Ctrl+0 binds the tenth).
- **Queueing**: Shift while issuing queues behind current orders; STOP clears all current and queued orders.
  **Built in M11-A:** the queue is `CommanderOrderQueueService`, synced (protocol 9), drawn as a numbered chain of
  waypoints behind the MOVE marker with `ORDERS <n>` on the selection card.
- **Mouse**: RMB ground/minimap = move; RMB enemy = attack; right-drag = set facing; hover enemy shows line-of-fire
  (solid effective, transparent out of range, dotted blocked, red icon + reason invalid).
- **Queueing**: Shift while issuing queues behind current orders; STOP clears all current and queued orders.
- **Camera**: WASD/arrows pan, wheel zoom (the hover unit + wheel follow was removed in M11-W, D50 - the wheel tilts
  with its modifier and never selects; the FOLLOW cell under the map enters the follow camera), middle-drag rotates,
  a middle double click resets the view (M11-W), Space jumps to the newest alert or centres on the selection (M12-E).
- **Unit information panel (`I`)**: full data sheet for selected or hovered enemy unit with weapons/ranges,
  accuracy, damage, ROF, armour, strength, size, optics, road/off-road speed, stealth, fuel/autonomy, stabilizer,
  year/type; stats colour-coded red poor / orange average / green good / blue excellent. Only game-provided fields
  are shown.
- **Flares**: ATTACK, DEFENCE, HELP and custom message fired from buttons under the map; smoke/map marker, message
  and audio alert to teammates.

## U9 - Stay on IMGUI

**DECIDED.** Keep `OnGUI` + `CommanderUiTheme` + `CommanderUiScale`. The theme, resolution scaling, screenshot
hide-cycle and remappable bindings already exist; the reference docs' requirements (fixed layout, hotkeys,
tooltips, immediate feedback) need nothing that Unity UI/TMP would provide better here.

## U10 - Slicing

| Slice | Content |
| --- | --- |
| **UI-1** | Shell: `CommanderHudLayout`, top bar (cash, income, score, caps, feed ticker), minimap (map sprite, camera marker, friendly dots, LMB jump, RMB move), selection card, command card with the actions that exist today (STOP, AI, ROAD, PIN/DEL, DISBAND, DISPENSE, TASK/RELEASE, PAUSE/RESUME). Retires the selection bar, the money box and the legacy depot window |
| **UI-2** | Build flow: build menu, product picker, ghost placement, wheel rotate, cancel; factory production panel (progress, pause reason) |
| **UI-3** | Feedback: under-attack minimap ping, unit-lost alert, remaining order markers, double-click select type, Tab cycle, double-tap group jump |
| **UI-4** | Camera and keys: WASD pan, wheel zoom, edge scroll, drag pan, rotation; depot dispense queue badges (right-click clears). Per-unit hotkeys superseded by U15/M11 |
| **M11** | Wargame command schema (U15 / D40): console ATTACK/STOP/FIRE POS/MOVE FAST/REVERSE, Shift-queue, enemy attack, right-drag facing, hover line-of-fire, `I` unit info panel, four flare types, camera/schema supersessions |

Sequencing note: UI-1 and UI-2 come before M7 so the naval shipyard panel (M7) is built in the new shape instead of
being a second rewrite of the legacy panel.
