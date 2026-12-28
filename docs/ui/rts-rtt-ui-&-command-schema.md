# RTS / RTT UI & Command Schema

A design reference for a Command & Conquer / wargame-style real-time strategy or real-time tactics game. Covers screen layout, unit selection, order issuance, and the unit stat card.

---

## 1. Screen Layout Overview

The screen is divided into four persistent regions:

```mermaid
flowchart LR
  subgraph Screen["Game Screen"]
    direction TB
    MINIMAP["Minimap<br/>strategic overview, click to jump camera"]
    MAIN["Main Viewport<br/>battlefield, unit icons, selection rings"]
    PANEL["Command Panel<br/>selected unit portraits, order buttons"]
    INFO["Info Bar<br/>resources, game time, alerts"]
    MINIMAP --- MAIN
    MAIN --- PANEL
    PANEL --- INFO
  end
```

| Region | Contents | Interaction |
| --- | --- | --- |
| **Minimap** (corner) | Terrain, unit dots, fog of war | Left-click to move camera, right-click to order selected units to that area |
| **Main viewport** | Battlefield render, units, projectiles, selection rings, health bars | Click to select, drag-box to multi-select, right-click to order |
| **Command panel** (bottom) | Portrait grid of selected units, order button row, stance toggles | Click portrait to focus unit, click order buttons or use hotkeys |
| **Info bar** (top or bottom edge) | Credits/resources, power, game clock, objective status | Read-only, alert popups |

---

## 2. Unit Selection

### Selection methods

| Method | Input | Result |
| --- | --- | --- |
| Single click | Left-click unit | Selects one unit, opens its stat card |
| Box select | Left-drag rectangle | Selects all units of the player inside the box |
| Double-click | Double-click unit type | Selects all visible units of that type on screen |
| Control group | Ctrl + 1-9, then 1-9 | Assigns/recalls a saved group of units |
| Minimap click | Click minimap | Moves camera; units under cursor not selected |
| Tab cycling | Tab / Shift+Tab | Cycles selection through idle or nearby units |

### Selection feedback

- **Selection ring** under each selected unit (team color).
- **Portraits** of all selected units fill the command panel, newest first.
- **Stat card** of the primary (last clicked) unit expands in the panel.
- Mixed selection shows a summarized card: count per type, combined health.

---

## 3. Orders (Commands)

Orders are issued by right-clicking a target in the world, by clicking order buttons in the command panel, or by hotkeys. Orders can be **queued** by holding Shift.

### Order taxonomy

```mermaid
flowchart TD
  ORDER["Player Order"] --> MOVE["Move"]
  ORDER --> ATTACK["Attack"]
  ORDER --> SPECIAL["Special / Ability"]
  ORDER --> STANCE["Stance Change"]
  MOVE --> MOVE_POS["Move to position"]
  MOVE --> MOVE_PATROL["Patrol route"]
  MOVE --> MOVE_FORM["Formation move"]
  ATTACK --> ATK_GROUND["Attack ground target"]
  ATTACK --> ATK_UNIT["Attack unit target"]
  ATTACK --> ATK_MOVE["Attack-move"]
  ATTACK --> ATK_STOP["Stop / Hold fire"]
  SPECIAL --> ABILITY["Unit ability (e.g. capture, heal, bombard)"]
  SPECIAL --> BUILD["Build / deploy (engineers, constructors)"]
  STANCE --> STANCE_AGGRO["Aggressive"]
  STANCE --> STANCE_DEF["Defensive / Hold position"]
  STANCE --> STANCE_FIRE["Hold fire"]
```

### Order reference table

| Order | How issued | Target | Behavior |
| --- | --- | --- | --- |
| **Move** | Right-click ground | Position | Unit walks to point, then idles |
| **Attack Move** | `A` then left-click, or button | Area | Unit engages any enemy encountered en route |
| **Attack** | Right-click enemy | Unit / structure / ground | Unit pursues and destroys target |
| **Stop** | `S` or button | — | Halts current order, cancels queue |
| **Hold Position** | `H` or stance button | — | Unit stays in place, engages only in range |
| **Hold Fire** | stance button | — | Unit moves but does not attack |
| **Patrol** | button, then click waypoints | Route | Unit loops between waypoints |
| **Guard** | button, then click unit/area | Entity | Unit stays near and intercepts threats |
| **Capture** | button, then click building | Structure | Engineer captures neutral/enemy building |
| **Heal / Repair** | button, then click friendly | Unit / structure | Restores health over time |
| **Ability** | hotkey or button, then target | Various | Special: bombard, airdrop, stealth, etc. |
| **Queue** | Shift + any order | — | Appends order after current one |

### Targeting rules

- **Ground target**: right-click empty terrain → move; with attack order → attack-move to point.
- **Enemy target**: right-click enemy unit/structure → attack.
- **Friendly target**: right-click friendly → context order (heal, repair, follow, load into transport).
- **Invalid target**: cursor shows a rejection icon (red circle/slash); order not queued.

---

## 4. Unit Stat Card

The stat card is the detailed readout for a single selected unit (or a summarized version for multi-select). It lives in the command panel and updates live.

### Card anatomy

```
┌─────────────────────────────┐
│ [PORTRAIT]  Name      Lvl 3 │  ← identity
│             Class: Heavy Inf│
├─────────────────────────────┤
│ HEALTH  ████████░░  320/400 │  ← vitals
│ SHIELD  ██████░░░░  150/200 │
│ AMMO    ────○───  12/40     │  ← consumables
├─────────────────────────────┤
│ DMG 24  RNG 6  SPD 1.2      │  ← combat stats
│ ARM 8   ACC 85% ROF 1.5/s   │
├─────────────────────────────┤
│ Status: Attacking — GDI APC │  ← current order
│ Queue:  Move → Hold         │
├─────────────────────────────┤
│ [Move] [Attack] [Stop] [...]│  ← order buttons
│ Stance: [Aggressive ▲]      │
└─────────────────────────────┘
```

### What the card describes

| Section | Field | Description |
| --- | --- | --- |
| **Identity** | Portrait, name, level, class | Who the unit is; level shows veterancy/experience |
| **Vitals** | Health, shield, armor bar | Current vs max; color-coded (green → yellow → red) |
| **Consumables** | Ammo, energy, charges | Resource the unit spends when acting |
| **Combat stats** | Damage, range, speed, armor, accuracy, rate of fire | Derived properties; may show buffs/debuffs as ± modifiers |
| **Status line** | Current order + target | What the unit is doing right now, in plain text |
| **Queue** | Pending orders | Upcoming queued commands |
| **Order buttons** | Contextual actions | Only orders valid for this unit type are shown |
| **Stance selector** | Aggressive / Defensive / Hold Fire | Default behavioral posture when idle |

### Multi-select summary card

When several units are selected, the card collapses to:

- Grid of portraits (click to make one primary).
- Aggregate health bar (total current / total max).
- Count per unit type: `4× Rifleman, 2× Rocket Trooper`.
- Shared order buttons (intersection of all selected units' orders).

---

## 5. Unit Information On the Battlefield

Beyond the stat card, units display persistent micro-info in the viewport:

| Element | When shown | Content |
| --- | --- | --- |
| **Health bar** | When damaged or selected | Thin bar above sprite, team-colored |
| **Selection ring** | When selected | Animated ring in player color |
| **Order icon** | briefly after issuing | Small glyph confirming the order (sword, arrow, shield) |
| **Stance icon** | when not Aggressive | Shield (defensive) or crossed-out bullet (hold fire) |
| **Veterancy chevrons** | always | 1-3 stripes under the portrait/icon for elite units |
| **Status effects** | when active | Icons for burning, slowed, stealthed, shielded, etc. |
| **Carried cargo** | transports | Small icons of embarked units |
| **Production progress** | while building | Radial or bar fill on the structure/unit |
| **Alert markers** | on events | "Under attack", "unit ready", "low ammo" pings on minimap and viewport edge |

---

## 6. Hotkey Map (conventional)

| Key | Action |
| --- | --- |
| Left click / drag | Select / box select |
| Right click | Context order (move / attack / capture) |
| `A` + click | Attack-move |
| `S` | Stop |
| `H` | Hold position |
| `P` | Patrol |
| `G` | Guard |
| `Ctrl+1..9` | Assign control group |
| `1..9` | Recall control group |
| `Tab` | Cycle idle units |
| `Space` | Jump camera to last alert |
| `Shift` (held) | Queue orders |
| `Arrows / WASD` / edge pan | Move camera |
| `+/-` | Zoom |