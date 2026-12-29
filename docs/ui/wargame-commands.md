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

### Mouse orders

- **Right click** on ground or minimap = move; **right click on an enemy** = attack.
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
- **Camera**: WASD/arrows to pan, mouse wheel to zoom, middle-drag to rotate, and hovering a unit + wheel zooms into a follow cam. **Space** jumps the camera to the last flare or friendly unit loss.
- **Flares**: four types (ATTACK, DEFENCE, HELP, custom message) fired from buttons under the minimap; they pop a smoke flare with a message on the map and audio-alert all teammates.

