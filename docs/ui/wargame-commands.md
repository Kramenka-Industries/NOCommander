### Ground View (tactical 3D view)

- **Unit Commands Panel ("the console")**: the order buttons, usually bottom-right.
- **Unit Information Panel**: press **I** on a selected (or even enemy) unit for the full data sheet:
  - Weapons with ranges against ground / helicopters / planes
  - Accuracy, AP/HE power, suppression, rate of fire
  - Armor, strength, size, optics
  - Off-road and road speed, stealth
  - Fuel capacity, autonomy, stabilizer quality, year, type
  - Stats are color-coded: red = poor, orange = average, green = good, blue = excellent
  - Only fields the game's own unit data exposes are shown; a stat the game does not have is simply not drawn
    (D41)

---

## 2. The unit command schema

### The mouse contract (D50, M11-W)

The three buttons have exactly one job each. This is the standard for every screen of the mod:

| Button | Meaning | Never does |
|---|---|---|
| **Left** | Select and deselect (world and minimap), box-select, navigate every menu, confirm a **placement** (building ghost, flare, rally point); on the tactical map it moves the camera | issue an order to a unit |
| **Right** | Issue orders to the selected units on the map, **set the target of an order picked on the command panel**, cancel a placement | select or deselect anything |
| **Middle** | Camera only: hold and drag to rotate, double click to reset to the birds-eye view | select a unit, open a menu (the base game's radial menu / weapon wheel is kept shut in Commander mode) |
| **Wheel** | Scroll (zoom the camera); held with the **tilt modifier** (Alt by default) it tilts the camera between the flat view and the birds-eye one; over a placement ghost it turns the building | select a unit (the old hover-a-unit-and-turn-the-wheel follow cam is gone) |

**Pick modes (M12-A).** A *pick mode* is a mode that waits for one click on the map. There are two kinds, and the
button follows from what the click means:

| Pick mode | Armed by | Confirm | Cancel |
|---|---|---|---|
| Order target: ATTACK, FIRE POS, MOVE FAST, FAST ATTACK, REVERSE, UNLOAD | the order's cell or hotkey on the console | **Right click** the ground point | ESC, or the same cell / hotkey again |
| Load target: LOAD | the `LOAD` cell (`L`) on a selected empty hauler, or simply right-click a payload with the hauler selected | **Right click** the trailer/container | ESC, or the `LOAD` cell / `L` again |
| Quick reinforce target, ship launch point | a row in the reinforce panel | **Right click** the ground (or water) point (hold **Shift** to keep the same unit armed and place another next, M14, O45) | ESC |
| Trailer RELOCATE destination | the RELOCATE cell on a trailer | **Right click** the ground point | ESC |
| Building placement ghost | a row in the build menu / `B` | **Left click** the ground point | ESC or right click |
| Flare placement | a flare button under the map | **Left click** the map or the ground | ESC or right click |
| Depot rally point, naval rally point | the depot / naval cell | **Left click** the map point | ESC |

The click that armed a mode can never confirm it: a confirm needs a fresh press of the confirming button *after*
the mode began.

### Selection

| Action | Input |
|---|---|
| Select unit | Left click (in the 3D world; the tactical map's left click moves the camera, O50) |
| Box-select multiple | Left-drag |
| Add / remove from selection | Shift + left click |
| Select all of same type | Ctrl + left click |
| Cycle selection by type | TAB |
| Create control group | Ctrl + 1–0 |
| Recall control group | 1–0 (Shift+Ctrl+number adds to group) |

A Commander-controlled factory (one he built, or a mission factory he tasked) is selectable like a unit: its card
carries the product, the pause state and the `PAUSE` / `RESUME` switch (`P`) that stops it filling the reserve, and a
mission factory's `TASK FACTORY` / `RELEASE` switch (O27).

### Mouse orders (right button)

- **Right click** on ground, on the docked tactical map or on the fullscreen map = move; **right click on an enemy**
  (in the world or on its map icon) = attack.
- **Right click** while a console order is picked on the card (or a unit is picked in the reinforce panel, or a
  trailer is being relocated) = set that order's target point, in the world or on a map (M12-A, M12-B). Left click
  does not confirm a picked order.
- **Right click with an empty tractor on a trailer** (or an empty flatbed on a container) = a `LOAD` order: the
  hauler fast-moves there by road when out of reach, loads it over 10 s and then drives with it attached (M17, O51).
  Shift queues the load behind the current orders.
- **Right click on a planned footprint** with a builder = that builder takes the build order.
- **Right click with a builder on a destroyed friendly structure** = rebuild it: the same structure, the same spot
  and yaw, for its full price again (a destroyed building refunds nothing, D16). The mod remembers the Commander's
  own buildings where they stood (O30).
- **Right click with a builder on a damaged friendly structure** = repair it: the builder drives there and the base
  game's own repair tick (one pass every five seconds) repairs it slowly (O31, O34). Any friendly structure that still
  stands counts, whether or not the base game marks its prefab repairable.
- **Right click with a builder on a wreckage** = recycle it: the builder drives to the wreck, removes it with the
  base game's own `Wreckage.Disintegrate()` (colliders and terrain obstacle included) and returns 20% of that unit's
  price to the Commander (M13, O44, D51). One payout per wreck; a builder ordered elsewhere cancels the salvage.
- **Right-drag** = set facing ; units pivot around the drag origin.
- **Hovering an enemy** with the cursor shows the **line of fire**:
  - Red targeting icon = you *cannot* shoot (invalid target / out of range / no line of sight / ineffective penetration), with text explaining why.
  - Solid white line = in effective range
  - Transparent white line = spotted but out of range
  - Dotted line = view blocked

### The console orders (with default hotkeys)

Orders fall into two tiers.

#### Basic orders

| Order | Key | Behavior |
|---|---|---|
| **ATTACK** | Q | Attack-move: advance to the point and engage any enemy spotted. An owned artillery piece stops at stand-off range (85% of its gun range) and engages from there (M16-B) |
| **STOP** | E | Cancel all current and queued orders |
| **FIRE POS** | T | Designate an area: a circle appears and the unit barrages that zone |

#### Advanced orders

| Order | Key | Behavior |
|---|---|---|
| **MOVE FAST** | F | Road-based fast movement to the clicked point. A normal move will move across terrain. |
| **REVERSE** | G | Back toward the point while keeping the hull/front facing forward (crucial for retreating tanks, avoids slow turning). The base game has no reverse steering, so the mod backs the unit up itself at reverse speed and only swings its tail toward the point (O8, M11-H) |
| **FAST ATTACK** | R | Fast move that prefers roads; stops and engages when an enemy is detected, then resumes (owner addition, D41) |
| **LOAD** | L | Empty tractor/flatbed only: pick a matching trailer/container (right-click it, or simply right-click the payload with the hauler selected). Out of reach the hauler fast-moves there by road; the 10 s load attaches the payload visibly behind the tractor / on the flatbed (M17, O51) |
| **UNLOAD** | L | Loaded tractor/flatbed only: right-click the terrain drop point. The hauler drives clear past the spot and sets the payload down on it over 10 s (M17, O51) |

### Queueing and other input

- **Shift** while issuing an order queues it behind current orders (e.g., move → fire pos → move again, load → unload); STOP clears the whole queue.
- **Shift** while placing a reinforcement point (or ship launch point) keeps the picked unit armed, so a second right
  click places another reinforcement on a new point (M14, O45); the pick ends by itself when the reserve runs out of
  that unit, and ESC cancels it at any time.
- **Order target**: pick the order on the console (cell or hotkey), then **right click** the point; Shift+right click
  queues it behind the current orders; ESC or the same cell/hotkey again takes the pick back (M12-A).
- **Contextual row hotkeys** (the row under the 3x3 grid): `B` BUILD (a global binding, see below), `C` RADAR ON/OFF
  (a radar unit), `P` PAUSE / RESUME (a Commander factory), `T` TASK FACTORY / RELEASE (a mission factory - the grid
  is empty for a factory, so it never collides with FIRE POS), `G` SET RALLY / CLEAR RALLY (a depot). The merged
  DISBAND/DEL, REPAIR and RESUPPLY cells are mouse-only; the ninth grid cell `LOAD` / `UNLOAD` uses `L`. Letters are
  only ever live inside the selection that shows them: `T` is FIRE POS on a unit and TASK/RELEASE on a factory, `G`
  is REVERSE on a unit and SET RALLY on a depot, `L` is LOAD/UNLOAD on a tractor or flatbed.
- **Global keys** (independent of the selection): `B` opens and closes the build menu (`Keybinds/BuildMenu`), `I` the
  unit information panel, `U` cycles the UI, `Space` jumps to the newest alert or centres on the selection, `Tab`
  cycles the selection by type, `Ctrl+1-0` / `1-0` the control groups.
- **The contextual row holds three cells** (M12-D): BUILD, RADAR ON/OFF and the merged DISBAND/DEL are filled first,
  then REPAIR, RESUPPLY and RELOCATE while a slot is free; a cell that could not act is never added (a disabled
  DISBAND placeholder is gone), and anything beyond the three slots is simply not drawn.
- **The ninth grid cell carries the hauler command** (M17, O51): on a selected tractor/flatbed it reads `LOAD` while
  empty and `UNLOAD` while carrying, uses the same right-click target pick as the other console orders and is
  Shift-queueable; while the 10 s load/unload runs the cell keeps its `LOAD` / `UNLOAD` label and a progress bar
  (no stage text). The unit card shows the transport note on a `TRANSPORT` line (`LOADING <name> 42%`, `TOWING
  <name>`, `CARRYING <name>` or `UNLOADING <name> 42%`); no 3D label is drawn over the hauler, the attached payload
  itself is the world indication.
- **Payload classes** (M15/M17, O48/O51): a tractor handles a listed trailer and a flatbed a listed container; the
  lists are the `trailers:` and `containers:` entries of `BepInEx/config/NuclearOptionCommander.classes.yml`. A
  payload dispensed from a depot arrives **already attached** to its hauler and stays loaded and idle (no automatic
  unloading); a quick reinforcement to a clicked point drives the pair there and unloads automatically. The payload stays visible while transported - a trailer behind the tractor, a
  container on the flatbed - and is frozen/collisionless while attached so it never intersects the hauler or gets
  flung. `RELOCATE` on a payload queues `LOAD` + `UNLOAD` with the nearest idle hauler of the matching class from
  anywhere on the map.
- **Camera**: WASD/arrows pan, the wheel zooms (modifier + wheel tilts), middle-drag rotates, a **double middle click**
  **resets the view** (pan and rotation back to the standard 78 degree perspective, north-up, around the ground
  point in the middle of the screen), and the FOLLOW / CENTER / POV cells on the strip under the tactical map enter
  the follow camera. **Space** jumps to the newest alert (the last flare or friendly unit loss) and otherwise centres
  on the selection; holding it for 0.45 s or more does the same and, with no alert, also switches the follow camera
  on.
- **Flares**: four types (ATTACK, DEFENCE, HELP, custom message) fired from buttons under the minimap; they pop a smoke flare with a message on the map and audio-alert all teammates.
- **Artillery** fires a lobbed arc (45 degrees or more) whenever a steep solution exists, on ATTACK as well as on
  FIRE POS, so rounds climb over buildings and terrain instead of hitting them (O29).

### Known schema drift (M12 audit)

The full list of places where the code and this schema disagree is tracked as O35-O43 in
[../09-open-issues.md](../09-open-issues.md), with the implementation plan in
[../08-implementation-plan.md](../08-implementation-plan.md) (M12-A..M12-F). The open ones are:

- the top-level README and some older sections of the other documents still describe deleted systems (O41, O42).
