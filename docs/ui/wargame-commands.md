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
| **Left** | Select and deselect (world and minimap), box-select, navigate every menu, confirm a placement or a target | issue an order to a unit |
| **Right** | Issue orders to the selected units on the map, cancel a pick mode | select or deselect anything |
| **Middle** | Camera only: hold and drag to rotate, double click to reset to the birds-eye view | select a unit, open a menu (the base game's radial menu / weapon wheel is kept shut in Commander mode) |
| **Wheel** | Scroll (zoom the camera); held with the **tilt modifier** (Alt by default) it tilts the camera between the flat view and the birds-eye one; over a placement ghost it turns the building | select a unit (the old hover-a-unit-and-turn-the-wheel follow cam is gone) |

### Selection

| Action | Input |
|---|---|
| Select unit | Left click |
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

- **Right click** on ground or minimap = move; **right click on an enemy** = attack.
- **Right click on a planned footprint** with a builder = that builder takes the build order.
- **Right click with a builder on a destroyed friendly structure** = rebuild it: the same structure, the same spot
  and yaw, for its full price again (a destroyed building refunds nothing, D16). The mod remembers the Commander's
  own buildings where they stood (O30).
- **Right click with a builder on a damaged friendly structure** = repair it: the builder drives there and the base
  game's own repair tick (one pass every five seconds) repairs it slowly (O31). A building hit in the last 30
  seconds cannot be repaired yet.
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
| **ATTACK** | Q | Attack-move: advance to the point and engage any enemy spotted |
| **STOP** | E | Cancel all current and queued orders |
| **FIRE POS** | T | Designate an area: a circle appears and the unit barrages that zone |

#### Advanced orders

| Order | Key | Behavior |
|---|---|---|
| **MOVE FAST** | F | Road-based fast movement to the clicked point. A normal move will move across terrain. |
| **REVERSE** | G | Back toward the point while keeping the hull/front facing forward (crucial for retreating tanks, avoids slow turning). The base game has no reverse steering, so the mod backs the unit up itself at reverse speed and only swings its tail toward the point (O8, M11-H) |
| **FAST ATTACK** | R | Fast move that prefers roads; stops and engages when an enemy is detected, then resumes (owner addition, D41) |

### Queueing and other input

- **Shift** while issuing an order queues it behind current orders (e.g., move → fire pos → move again); STOP clears the whole queue.
- **Camera**: WASD/arrows pan, the wheel zooms (modifier + wheel tilts), middle-drag rotates, a **double middle click**
  resets the camera to the birds-eye view (a second double click returns to the standard perspective), the FOLLOW cell
  under the minimap or holding **Space** enters the follow camera. **Space** jumps the camera to the last flare or
  friendly unit loss.
- **Flares**: four types (ATTACK, DEFENCE, HELP, custom message) fired from buttons under the minimap; they pop a smoke flare with a message on the map and audio-alert all teammates.
- **Artillery** fires a lobbed arc (45 degrees or more) whenever a steep solution exists, on ATTACK as well as on
  FIRE POS, so rounds climb over buildings and terrain instead of hitting them (O29).

