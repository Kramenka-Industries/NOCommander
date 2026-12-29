# 07 - Decision log

Every question that was open in the two question rounds is answered here. The owner's answer is quoted verbatim,
followed by what it commits us to. Round 2 answers (D23-D39) are sectioned at the bottom, and each round-1 entry
links to the round-2 entry that closed its open point. The ordered work plan is
[08-implementation-plan.md](08-implementation-plan.md).

## Summary table

| # | Topic | Decision |
| --- | --- | --- |
| D1 | Commander wallet | Mod-owned wallet, not `Player.Allocation` |
| D2 | Multiplayer | Must work as client and server from day one |
| D3 | Commander role ownership | One Commander per faction |
| D4 | Starting resources | Small cash grant plus starting units, including a builder |
| D5 | Kill rewards | 100% of the reward to the Commander, nothing to faction or player |
| D6 | Factory prefabs | `factory_tall` (Vertical Factory) and `factory_large` (Large Factory) |
| D7 | Production model | One fixed product per factory; a factory produces only that unit type |
| D8 | Resupply | Ground logistics with the base game's trucks; no aircraft |
| D9 | Naval production | Naval reserve, launched from the faction's sea spawn point (the map edge farthest from the enemy) |
| D10 | Existing mission factories | Usable, but the Commander pays full price into his own reserve |
| D11 | Factory construction | Instant placement first, builder-built over time is the goal |
| D12 | Caps | 20 in reserve, 150 active units, 100 buildings, with disband to free slots |
| D13 | Mission-placed units | Free, earn no kill income |
| D14 | Extra infrastructure | Forward depots, helipads and airbases later |
| D15 | SAM sites | Produced as units and driven to the area; jackknife builds only emplacements and hull-down |
| D16 | Losses and refunds | Destroyed refunds nothing; disband/recycle returns 50% |
| D17 | Air picture | Air units are visible, never commandable |
| D18 | Score | Separate Commander score |
| D19 | Enemy AI | Keep base-game AI; parity later if needed |
| D20 | Persistence | Commander progress must save/load with the `nocampaign` save mod |
| D21 | Cash-flow HUD | Yes, styled like the base game's credit/kill feed |
| D22 | Infrastructure-scaled limits | Considered, deferred |
| D40 | Wargame command schema | [ui/wargame-commands.md](ui/wargame-commands.md) supersedes earlier controls, hotkeys and order decisions where they conflict; conflicting existing hotkeys are unbound |
| D41 | M11 open-issue rulings | FAST ATTACK `R` added to the schema; the unit panel shows only game data; the card is 3 wide by 4 tall with three contextual commands and one merged DISBAND/DEL button (the first click waits 0.8 s for a second one; double click destroys after 5 s, the cell reads `CANCEL` while a disband drive or destroy grace runs); WASD and arrows both pan, middle-drag rotates, drag-pan deleted; protocol 11/12/13/14 |
| D49 | Own factories are clickable, reinforcements travel by FAST ATTACK | A Commander-controlled factory (own or tasked) is selectable and marked so its `PAUSE` / `RESUME` switch is reachable; a unit dispensed by the reinforce menu is sent to its point with a FAST ATTACK order, a plain destination only as the fallback |
| D50 | The mouse contract | Left selects, deselects and works the menus; right issues orders to units on the map; the middle button is camera only (drag rotates, double click resets to the birds-eye view) and never selects or opens a menu; the wheel scrolls, and with the tilt modifier tilts the camera - it never selects a unit. Builder right-clicks: a ruin rebuilds it, a damaged structure repairs it. Artillery lobs 45 degrees or more on ATTACK too |
| D51 | Wreckage salvage | Builder units can recycle a wreck they are ordered to, removing it and returning 20% of the unit's price to the Commander |
| D52 | Rapid reinforcement placement | Holding Shift while placing a reinforcement keeps the picked unit armed for the next point, so several reinforcements can be placed with successive right clicks |
| D53 | Trailer and container classes | A YAML list (`trailers:`, `containers:`) decides what a tractor pulls and what a flatbed carries; a spawned payload arrives with its hauler; `LOAD` / `UNLOAD` are queueable orders on the ninth grid cell (revised in D56/M17) |
| D54 | REVERSE drives the body | REVERSE must actually move the unit backwards at reverse speed (the M11-H rigidbody drive reported as stuck) |
| D55 | Artillery fires without the base AI | An owned indirect-fire piece is recognised by its weapon data and fires FIRE POS / ATTACK from stand-off range even without `MobileArtilleryAI` |
| D56 | Visible payload transport and queued LOAD / UNLOAD | Trailers ride behind the tractor and containers on the flatbed, frozen and collision-free while attached; LOAD and UNLOAD are shift-queueable orders with a unit-card status note (no 3D label - the attached payload is the indication), and the attached payload is never despawned |

## Decisions in detail

### D1 - Commander wallet is mod-owned

> "B is good."

The Commander's money is a mod-owned wallet, not `Player.Allocation`. See [02-economy.md](02-economy.md) for the
data model and the reason (a shared wallet lets the Commander fund airframes, and the base wallet API is
server-only).

### D2 - Works as client and server from day one

> "Make it client or server from day 0."

This is the single most expensive decision in the whole design, so it shapes everything:

- **Authority stays on the host.** Every state-changing action is an RPC to the server: construct, produce,
  disband, spawn from reserve, launch ship, claim Commander.
- **All Commander state is server-authoritative and synced**: wallet, reserve counts, production queues and
  progress, construction progress, owned factories, owned units, caps, Commander score.
- **The client only sends intents and renders state.** No client-side spawning, no client-side money.
- **Base-game APIs are server-only** (`Spawner.SpawnBuilding`, `Spawner.SpawnShip`, `AddFunds`,
  `AddSupplyUnit`, `AddAllocation`, `Factory` state writes) so any code path that touches them must run on the
  host and be triggered by an RPC.
- **Use the existing in-house pattern for custom messages**: the `nocampaign` mod already implements a modded
  handshake (server chat command descriptor + hello message) plus `Mirage` custom messages that are only sent to
  peers that announced themselves. Reuse that shape instead of inventing a new one; sending an unregistered
  message id to a vanilla client makes Mirage disconnect them. See
  [05-basegame-reference.md](05-basegame-reference.md#mod-message-pattern-needed-for-d2).
- **An unmodded client in the session must not break**: it simply never sends intents and never receives
  Commander state.

The role's claim and disconnect mechanics were settled in round 2 (D23); the transport pattern in D24. The
detailed first step is in [08-implementation-plan.md](08-implementation-plan.md).

### D3 - One Commander per faction

> "One commander per faction only."

Faction-scoped role, server-side ownership of the slot. No shared wallets, no second Commander UI in the same
faction.

### D4 - Starting grant and starting units

> "Yes he gets a small starting grant, maybe even some units (like a CEV [combat engineering vehicle, the
> builder) to get started with building factories."

At mission start the Commander gets:

- A cash grant (`StartingCash`).
- A small starting force, spawned at a friendly depot, which must include at least one builder (CEV: `HLT-E`,
  optionally the modded `Aryx_HeavyCEV`; the Jackknife `UGVDozer1` is the second builder, see D15).

These starting units are paid for by the grant, so they count as Commander-owned for kill income (unlike
mission-placed units, D13). The composition is settled in D30.

The composition is settled in D30.

### D5 - Commander kills pay 100% to the Commander

> "Yes a kill from a Commander unit should get 100% of the reward to the commander."

The base game splits a kill reward into a faction share (`reward * playerTaxRate`) and a player share
(`reward * (1 - playerTaxRate)`). For a kill made by a Commander-owned unit, the entire reward goes to the
Commander wallet, nothing to `factionFunds`, nothing to the player's `Allocation`.

Consequence for implementation: the kill-reward hook can no longer merely post-process the base payout; it must
**suppress** the base payout for the Commander's damage share and pay the wallet instead. See
[02-economy.md](02-economy.md#3-kill-rewards-d5).

### D6 - Factory prefabs

> "Yes, Vertical Factory (factory_tall) and Large Factory (factory_large) should be used for production."

Both prefabs exist in the game's resources and are used by missions with `factoryOptions`
(`productionType`, `productionTime`). What each may produce, and that `factory_large` doubles as the shipyard, is
settled in D26.

### D7 - One fixed product per factory

> "Yes A, the commander will task the builder with 'Build Linebreaker Tank Factory' and this factory then
> produces only tanks."

The base-game model is confirmed: a factory has a single `productionUnit`. The construction order therefore
carries two choices: the factory prefab (D6) and the product (the unit it will build). A factory can be retooled
later only by an explicit new order, not by a free-switching queue.

This also means the number of factories is the number of distinct unit types the Commander can build at once,
which makes factories meaningful targets (already the intent of idea 3 in the brainstorm list).

### D8 - Ground logistics for resupply

> "Yes B. There are already ammo trucks (HLT-M, Truck2-M), fuel trucks (HLT-FT, Truck2-FT), flatbed trucks
> (HLT-L, Truck2-L) and pulling tractor for pulling trailers (HLT-T, Truck2-T) (but no trailer pulling mechanic
> exists yet) in the game. Also the engineering and repair vehicles Jackknife (UGVDozer1) and the way bigger
> HLT CEV (HLT-E) and optional the modded armored CEV (Aryx_HeavyCEV)."

Resupply is ground logistics using the base game's own truck families (amphibious `HLT-*` and wheeled
`Truck2-*`):

| Role | Units |
| --- | --- |
| Ammunition | `HLT-M`, `Truck2-M` |
| Fuel | `HLT-FT`, `Truck2-FT` |
| Flatbed / cargo | `HLT-L`, `Truck2-L` |
| Tractor (trailer pulling) | `HLT-T`, `Truck2-T` (no base-game trailer pulling; the mod already implements trailer relocation) |
| Engineering / repair / build | `UGVDozer1` (Jackknife), `HLT-E` (HLT CEV), optional modded `Aryx_HeavyCEV` |

Useful base-game support found while checking this: ammo trucks carry a `Rearmer` plus `RearmVehicleAI` and are
dispatched by `FactionHQ.RearmMissionController` to requesting units within range, so "ammo truck drives to the
front and rearms the unit" is largely base-game behaviour the Commander only has to own and task. See
[05-basegame-reference.md](05-basegame-reference.md#ground-logistics).

Trailer pulling stays a mod responsibility (current `CommanderMobileEmplacementService`).

### D9 - Naval reserve and sea spawn point

> "Yes it goes into the naval reserve and is then called in from the sea-lane entry point of the faction (to be
> defined where this is)."

The pipeline is: shipyard produces → naval reserve → Commander orders launch → ship spawns at the faction's
**sea spawn point** → ordered to the selected rally point.

The **sea spawn point** is defined by the mod and is unrelated to the game's own `LevelInfo.seaLanes` network
(that is the NPC ship navigation graph). It is the deep water on the map edge farthest from the enemy, computed by
the mod itself (D29). The base game has **no naval factory at
all** (`FactoryType.Ships` is declared but never used and `ShipDefinition` cannot enter the faction vehicle
supply), so naval production is 100% mod-owned.

### D10 - Existing mission factories are usable at full price

> "Yes he can use them but pays full price for the units produced into his own reserve instead of the faction
> reserve."

A factory placed by the mission can be tasked by the Commander: production is redirected into the Commander
reserve and charged at full price. Note this **diverts** the faction's own output (the unit goes to the
Commander, not to the faction reserve), which is what "instead of the faction reserve" says. Confirmed in D27.

### D11 - Construction: instant first, builder-built as the goal

> "Yes, start with A but B is the goal, like any good RTS the builder will build the factory up over time,
> gives the enemy time to react and the commander something to protect and worry about."

First iteration: instant factory placement, money is the cost, unit production is the time cost.
Goal: the builder (CEV / Jackknife) must physically construct the factory over a build time, and the site is
vulnerable while it rises. The mod already has the scaffold for this (work phases, travel time, terrain
difficulty, worker inventory in `CommanderSamSiteConstruction`), so the machinery exists — it only has to be
retargeted from SAM sites to factories (D15).

### D12 - Caps

> "Lets use a cap of max 20 units in reserve and max 150 unit active on the field, max 100 buildings. This also
> means we need an option to dispand a unit to get the slot back."

Hard caps, all three configurable:

| Limit | Value |
| --- | --- |
| Reserve | 20 units |
| Active units on the field | 150 |
| Buildings | 100 |

Because the caps are hard, "disband" is a first-class action, not a convenience: the player must be able to
free a slot. Disband is the recycle flow from D16 (drive a unit back into a depot, get 50% of production cost
back). What counts against each cap is settled in D25: Commander-constructed units and buildings only.

### D13 - Mission-placed units are free

> "Yes they are free and earn no income."

They still obey orders, still occupy a slot against the active-unit cap, and never earn kill income.

### D14 - Extra infrastructure comes later

> "Big Yes later, lets build the core first. Also helo and airbases should be possible at a later time to reuse
> a piece of road as runway."

Later construction list: forward depots, repair/ammo points, helipads, airbases (road as runway). These are
faction infrastructure that the base game AI also uses — building an airbase is not "aircraft command" and does
not conflict with [04-aircraft-exclusion.md](04-aircraft-exclusion.md).

### D15 - SAM sites are produced units; jackknife builds emplacements and hull-down

> "SAM sites are built as units and then driven from the vehicle depot to the area. Jackknife can only build
> Emplacements and Hull Down fortifications."

This **replaces** the current SAM site construction feature. Today the mod has jackknifes assemble a whole site
(control tower, radars, launchers) at a chosen spot. Under the new design:

- A SAM site is a *unit* (or a small group of units) produced by a factory, taken from the reserve at a depot,
  and driven to the area under its own power — like any other ground unit.
- The Jackknife's build capability is limited to **emplacements** (`Emplacement1_23mm`-style objects) and
  **hull-down fortifications** (`HullDown2`-style objects), both of which exist in the base game's mission
  assets.
- Therefore the SAM site analyzer/construction system (`SamSites/`) is not "kept with the aircraft ammunition
  removed" any more — most of it is superseded. It should be reduced to whatever is still needed for the
  jackknife's earthworks role.

### D16 - Refunds: nothing on destruction, 50% on disband

> "Destroyed factories and units refund nothing. A dispanded unit (returning to a vehicle depot and getting
> 'recycled') should return 50% of its production cost."

Recycle flow: unit drives to a friendly depot → player orders disband → unit is removed from the world, the
active-unit slot is freed, and the Commander wallet receives 50% of the cost paid to produce it. Nothing is
refunded for destruction, and a destroyed factory loses its in-progress unit.

### D17 - Air picture is read-only

> "Yes he sees the air units but can not order them."

Base-game intel visibility for aircraft stays; no Commander orders, missions, purchases, or rearm paths for
aircraft. See [04-aircraft-exclusion.md](04-aircraft-exclusion.md).

### D18 - Separate Commander score

> "Yes do a separate commander score."

A Commander score tracked by the mod (fed by the same reward-score values the base game computes for kills, and
optionally by construction/production milestones), displayed in the Commander UI. It must not be written into
`Player.PlayerScore`, which stays a record of the player's flying. Effect scope is settled in D38: display only.

### D19 - Keep the base-game AI for now

> "Yes keep base game AI for now, we might have to add some 'feature parity' later to keep the AI commander
> competitve and challenging."

No AI-side economy. Flag: a factory-driven human commander with hard caps may eventually out-produce or
under-produce the base AI; parity work is a later milestone.

### D20 - Persistence with the `nocampaign` save mod

> "Yes, and there is a separate Save/Load mod here: '/home/rafael/Documents/dotnet/nocampaign' that we have to
> take into account that our commander progress can be saved and loaded neatly (but if the mod is not present
> nothing of that sort has to be done)"

Commander state that must survive a save/load: wallet cash, reserve counts, owned-unit and owned-factory
registries, production queues and progress, construction progress, Commander score, caps state, the Commander
slot owner.

How `nocampaign` saves: a mission JSON snapshot plus a `savegame_state.json` DTO (`SaveGameState`, version 1)
with per-unit `UnitState` entries keyed by `UniqueName` (including a `FactoryState` for buildings) and per-player
`PlayerState`. It has **no extension point for other mods' state yet**, so one has to be agreed: the cleanest is
an opaque `Dictionary<string, string>` section keyed by mod id that other mods read and write through a small
shared contract (NOCommander must not hard-reference the assembly — resolve it by reflection and no-op when
absent).

The contract is settled in D34: `nocampaign` gets the per-mod extension point, this mod resolves it by
reflection.

### D21 - Cash-flow HUD

> "Yes, like the kill tracker of the base game."

A scrolling feed in the Commander UI (the base game's `MessageFeed` is the reference for behaviour) with lines
like `+1200 income`, `-4200 production: MBT`, `+380 kill: MBT`, `+2100 disband: MBT (50%)`.

### D22 - Infrastructure-scaled limits

> "Worth a consideration at a later date."

Not in scope, but noted: D12 sets hard caps; an infrastructure-driven soft cap is a later refinement.

## Brainstorm items that were not answered

These remain as ideas only, neither confirmed nor rejected:

1. **Factory as a strategic target** - implied yes by D11 ("the commander something to protect and worry about").
2. **Damage-based kill credit** - still the natural implementation for D5.
3. **Production as a signal** - recon can see a factory rising; consistent with D11.
4. **Capture mechanics** - capturing an enemy factory and producing their vehicles.
5. **Emergency measures** - a free emergency factory if the Commander is ever completely dead.

---

# Round 2 decisions (D23 - D39)

These answer the round-2 questions. They are grouped by area and keep the owner's wording.

## Role and networking

### D23 - The Commander role is claimed, not assigned

> "Yes as recommended."

A player claims the role explicitly with a button; the server authorises it. The wallet, reserve and all other
Commander state belong to the **faction**, not to the player: if the Commander disconnects, everything keeps
running (income, production, timers) and the role is free to be claimed again. The role can also be released
voluntarily.

Consequence for the state model: the Commander state is keyed by faction, with a separate `CommanderPlayerId`
(the claimant) that can be empty.

### D24 - Own handshake and messages, copying the `nocampaign` pattern

> "Yes keep it separate but reuse the nocampaign pattern."

NOCommander registers its own server chat command descriptor plus its own Mirage message types. No dependency on
`nocampaign` for networking; the only thing the two mods share is the persistence contract (D33).

The pattern to copy is documented in [05-basegame-reference.md](05-basegame-reference.md#mod-message-pattern-needed-for-d2):
`ChatCommands.RegisterServerCommand` as the discovery signal, a hello message from modded clients only, message
ids registered through `MessagePacker.RegisterMessage<T>()` with writer/reader delegates, and a hard rule that a
message is never sent to a peer that has not announced itself (Mirage disconnects a player whose error bucket
overflows on unknown ids).

## Caps

### D25 - Caps count Commander-constructed units only

> "The 150 are only the commander constructed units we do not count preset units by the map as this is wildly
> different per map. Reserve is a single total. Buildings count only commander constructed."

The three caps (D12) therefore bound one bookkeeping set: the units and buildings the Commander paid for.

| Cap | Counts |
| --- | --- |
| 150 active units | Commander-produced units (and the starting force, see below) |
| 20 reserve | One total across all definitions |
| 100 buildings | Commander-constructed structures only |

Excluded from every cap: units placed by the map at mission start, captured units, and base-game AI-deployed
faction units (D37).

Because the field cap now tracks the same set as the ownership registry (D5), the "live friendly census" risk from
round 1 disappears: the cap is a count of `CommanderOwnedUnits` that are still alive.

One clarification to settle in code: the starting force (D4) is spawned by the Commander, so it counts; it is only
four units.

## Factories

### D26 - Factory prefabs: `factory_large` is also the shipyard

> "Neither produces ships by default (only ground units, airframes and nuclear warheads (but those should be
> produced in the enrichment plant enrichmentPlant1)), there also exists the refinery refinery_main. Use the
> factory_large to produce ships."

- `factory_tall` and `factory_large` both produce ground units (and, in the base game, airframes and warheads) -
  the Commander only ever uses the ground path.
- **The shipyard is `factory_large` with mod-owned ship production** (D9), since the base game has no ship
  factory and `FactoryType.Ships` is unused.
- Warheads belong to the base game's `enrichmentPlant1`, not to a Commander factory. `refinery_main` also exists.
  Neither is in the Commander's construction list for now (see
  [08-implementation-plan.md](08-implementation-plan.md#residual-questions)).

### D27 - One product per factory, taken over factories divert their output

> "Yes the output is diverted while tasked, no double production."

Tasking a mission factory (D10) redirects everything it produces into the Commander reserve at full price. The
faction receives nothing from it while tasked; it cannot serve both. It can be released again, which returns it to
the base game's faction supply.

### D28 - Every builder can build everything, at different rates

> "Start with they all can build all kinds of buildings but at different rates (their current repair rates are
> build rates) for later."

No per-vehicle build-role restriction for now: `UGVDozer1` (Jackknife), `HLT-E` (HLT CEV) and the optional modded
`Aryx_HeavyCEV` can all build any Commander structure, each at a speed taken from its own existing `Repairer`
rate. That makes the build speed a per-prefab property the mod reads at runtime instead of a table it invents.

This supersedes the D15 split ("jackknife only earthworks") as an *exclusive* rule: the earthworks stay a
capability, but the restriction is deferred.

### D29 - Sea spawn point: computed by the mod, one per faction

> "Yes use the current computed entry point for now, B later."

Launch ships from the faction's **sea spawn point**: the deep, unobstructed water on the map edge farthest from
the enemy, tie-broken towards a friendly airbase and towards the border. The mod determines it itself by sampling
the whole map border; the game's sea-lane network is not used for it (it holds inland and out-of-bounds waypoints).
It is computed once per faction per map and cached; a manual per-faction override is a later improvement.

## Starting force

### D30 - Starting force composition

> "One CEV, one flatbed, one AFV6 AA (6x6_1_AA) and one AFV6 AT (6x6_1_AT)."

At mission start, at a friendly depot: one CEV (builder), one flatbed truck, one `6x6_1_AA` (anti-air AFV) and one
`6x6_1_AT` (anti-tank AFV), plus the cash grant (D4). Both unit codes exist in the game's mission data.

## Production list and nuclear launchers

### D31 - Production list is the faction's vehicle list; nuclear launchers need warheads

> "Yes whole vehicle list filtered by faction. Nuclear launcher need warheads that they consume and need to be
> produced from a vehicle depot inside the range of an airbase with warheads (a nuclear ballistic missile
> launcher consumes two warheads, the mod added hypersonic nuclear missile launcher consumes one warhead)."

The factory product list is the faction's vehicle roster, not every definition in the encyclopedia.

New mechanic for nuclear-capable launchers - they are produced like any other unit but with an extra condition:

- The **depot** that dispenses the launcher must sit inside the radius of a friendly airbase that has warheads.
- The launcher consumes its warhead cost (base-game nuclear ballistic launcher: 2; the mod-added hypersonic
  nuclear missile launcher: 1) from that airbase's warhead stores on production/spawn.
- No warheads in range, no launcher.

Base-game facts behind it: warheads live in `WarheadStorage` buildings attached to an `Airbase`
(`Airbase.stores`, `GetWarheads()`, `RemoveWarheads(n)`), the faction's total is
`FactionHQ.GetWarheadStockpile()`, and the base game already applies the same "rearmer inside the airbase radius"
rule when it loads nuclear rounds (`Rearmer` checks `nearestAirbase.GetWarheads()` inside the airbase radius).

### D32 - Production times per category

> "Yes per category production time with global multiplier. Later maybe a per unit production time. Use your
> recommended times as first default to test."

Per-category defaults, with a global `ProductionTimeMultiplier`, replacing the base game's 900 s default:

| Category | Seconds |
| --- | --- |
| Truck | 60 |
| Light vehicle | 90 |
| AFV | 120 |
| Artillery / SAM | 150 |
| MBT | 180 |
| Ship | 300 |

A per-definition override is a later refinement; the data model should already allow it.

### D40 - Wargame command schema supersedes earlier control decisions

> Owner instruction: the new controls and features in [ui/wargame-commands.md](ui/wargame-commands.md) supersede all
> previous decided plans where they conflict; if a newly assigned hotkey conflicts with an existing hotkey, the
> existing hotkey is unbound.

Consequences:

- The per-unit order hotkeys are the wargame console defaults: `Q` ATTACK, `E` STOP, `T` FIRE POS, `F` MOVE FAST,
  `G` REVERSE. Earlier per-unit hotkeys that conflict (`Q` STOP, `E` HOLD, `F` AI, `G` depot rally) are unbound on a
  unit selection; contextual non-unit actions retain their own keys unless they collide.
- Order input follows the wargame schema: right-click move/attack, right-drag facing, Shift-queue, STOP clears the
  queue, Tab cycles by type, Ctrl+click selects same type, control groups 0-9 with Shift+Ctrl add.
- Camera: WASD/arrows pan, wheel zoom including hover-unit follow zoom, middle-drag rotates, Space jumps to the last
  flare or friendly unit loss. This supersedes UI-4's middle-drag pan/Alt+middle look defaults where they conflict.
- New features scheduled under M11: unit console orders, ATTACK/STOP/FIRE POS/MOVE FAST/REVERSE, queued orders,
  enemy right-click attack, right-drag facing, hover line-of-fire, `I` unit information panel, four flare types with
  map/audio alerts.
- Existing UI-4 bindings that conflict are unbound during M11 implementation, not silently double-bound.

### D41 - The M11 open-issue rulings

> "Add fast attack to the commands, it was later introduced with the game warno but the wargame-commands did not
> list it, its an important additional command to have." / "For M11-D Fields the game does not have we dont expose,
> the unit card only shows real information for the unit not invented stuff." / "Yes make it 3 width 4 height of
> slots and fill in the three contextual commands of the selected units. Build for builders. Radar on/off for radar
> equiped units." / "Make disband/delete a single button, clicking it once will initiate disbanding, clicking it
> twice fast will destroy the unit after 5 sec grace period, giving another command or clicking the button again
> cancels the order." / "Yes double bind WASD and arrows pan the camera. Middle-drag will be rotate, drag pan is
> dropped, we have keys and the screen border for that."

Consequences:

- **FAST ATTACK is a console order** (`R`, advanced tier): road travel like MOVE FAST plus ATTACK's stop-and-engage
  while a contact is held. It is the owner's WARNO addition, so it is listed in
  [ui/wargame-commands.md](ui/wargame-commands.md) even though the original table did not have it.
- **The unit information panel (M11-D) shows only what the game has**: a field the unit's own data does not expose
  is simply not drawn. No curated table, no estimates, no invented values - the schema's field list is a wish list,
  not a requirement.
- **The command card is 3 wide by 4 tall** (12 slots). The 3x3 grid stays the unit/order console; the fourth row
  carries up to **three contextual commands** of the current selection: `BUILD` for a builder, `RADAR ON/OFF` for a
  radar-equipped unit and the merged `DISBAND` button below. The remaining contextual commands (`REPAIR: NEAREST`,
  `RELOCATE`) take a free row slot when the selection offers them, in the priority BUILD, RADAR, DISBAND, REPAIR,
  RELOCATE.
- **DISBAND and DEL are one button**: one click starts the disband drive to the nearest depot (D16, half refund); a
  fast second click destroys the unit outright after a **5 s grace period**; any other order given to that unit, or
  the button clicked again, cancels the pending destruction. The grace period is the cancel window, so the delete
  half of the button cannot be a misclick.
- **Camera per the schema**: WASD **and** the arrows pan - both bound, because the owner wants the arrows live and
  `KeyboardShortcut` carries one main key per binding. Middle-drag **rotates**. Drag-pan is deleted rather than
  re-bound: keys and the screen border already pan. Alt+middle free look does not conflict, so it stays.
- **Wire protocol**: **11** = the `DestroyUnit` / `CancelDestroy` intents (M11-G), **12** = the synced
  pending-removal entry with its `Kind`, the `CancelDisband` intent and the `FastAttack 5` / `Reverse 6` order kinds
  (M11-G revision, M11-H), **13** = the order target unit id and the `FaceUnits` intent (M11-C), **14** = the flare
  entries and the `Flare` intent (M11-E).
- **`G` stays double-bound across contexts**: `G` is REVERSE on a unit selection and the depot rally key on a depot
  selection. D40 unbinds colliding hotkeys *within one context*; the two selections never show both cells.
- **The open issues are scheduled as the M11 remaining slices** in
  [08-implementation-plan.md](08-implementation-plan.md): M11-F order behaviour (O5, O1), M11-G console layout (O2,
  O9), M11-H advanced orders (O4, O8), M11-C mouse targeting and camera (O6, O10, O11), M11-D unit panel (O12),
  M11-E flares and the `Space` jump (O13, O11), M11-J artillery ownership (O7), M11-K FIRE POS (O3) and M11-L the
  builder release (O14), with the M9 remainder closing M9 before them. M11-F, M11-G and the M9 remainder are built;
  M11-J and M11-K (D42) are built, so M11 and the whole open-issue list are closed; M11-M (D43) is the fix pass after
  the play-test of those two, M11-N (O20) the builder-steering pass after M11-M, M11-O (D44) the buildable supply
  structures, M11-P (D45) the FRONT indicator on placement, M11-Q (D46) the removal of the mission-name feature
  gate and D48 the M8 resupply policy.

### D42 - Commander artillery fires only on a player's order

> "Also the standard AI commander overtakes the artillery and makes it auto shoot, prevent that, a player commander
> build artillery should only fire on a player issued attack command." / "Fire position seems bugged, the unit just
> drives there and never fires, it also states wheel for size but wheel is already used for zooming and a size
> change is not supported."

Consequences:

- **A Commander-built artillery piece belongs to the Commander.** The base game's `MobileArtilleryAI` is parked for
  it (`currentState` on a value no state-machine loop matches) and its turrets are never left stowed - the stow is
  what stops a piece from firing at all. Unowned base-game artillery keeps its AI.
- **Fire only on a player-issued attack order.** The turret's own target search (`Turret.ChooseTarget`, which is
  what fires a piece) may only pick a target while the unit's head order is ATTACK, FAST ATTACK or an attack on a
  named unit; without one the station targets are cleared and the piece holds fire. A parked piece with no queued
  order holds its position.
- **FIRE POS is a barrage, not a manual aim.** `Turret.FixedUpdate` never fires in manual mode, so the area is a
  *station target*: the nearest enemy the faction has observed inside the circle and inside the piece's gun range is
  assigned to the weapon stations (`WeaponStation.SetStationTargets` plus the game's own
  `Unit.RpcSetStationTargets`), and cleared when the area is empty or the order ends.
- **No wire change**: the station targets travel through the base game's own RPC, so the protocol stays at **14**.

### D43 - A builder builds, repairs only when asked, and artillery lobs

> "Also the builder CEV does not follow orders and does not build, make right clicking on a planned building a build
> command that the builder follows. Make repair priority disable as an option for the builder to only focus on
> building and not repairing. Artillery fire position tries to resolve a direct line of fire, make artillery try to
> shoot high over terrain if possible (45 degree of gun elevation or more)."

Consequences:

- **A build order owns its builder.** The base game's `Repairer` may not send a builder that is tasked to a planned
  building off to repair a structure, and a running repair is dropped when the build order takes over. A builder is
  only considered "repairing" while a repair is actually in progress, so an idle builder is always available for the
  automatic build assignment; a builder at work keeps its repair job.
- **Repair is a three-state control**: `REPAIR: PRIORITY` (the base game's weighting), `REPAIR: NEAREST` (the closest
  damaged structure) and `REPAIR: OFF` (no repairing at all - the builder only builds and follows orders), cycled from
  the command-card cell (O18).
- **Right-clicking a planned building is the build command**: the selected builder takes the order, or the closest
  free builder when nothing is selected (O17).
- **Artillery lobs when it can.** A Commander artillery piece firing at its FIRE POS area target (or under an engage
  order) aims along the steep ballistic arc of the base game's own artillery ballistics, at 45 degrees of elevation or
  more (O19). Its turret's `maxElevation` is raised to 85 degrees when the prefab stops flatter; a high arc that
  still does not fit is not clamped to a wrong angle - the base game's own aim is left to it.
- **A builder drives straight at its site and turns toward it.** The base game's pathfinder ignores a destination
  within 10 m of the previous one and drops a waypoint that is behind the hull inside 60 m, so a build order travels
  on the mod's direct route, turns the hull toward the destination when it is behind, and keeps one exit point while
  the builder is inside the footprint instead of recomputing it every tick (O20).
- **No wire change**: all of it is local aiming and server-side bookkeeping, so the protocol stays at **14**.

### D44 - Munitions depot, munitions bunker and vehicle depot are buildable supply structures

> "Also add Munitions Depot, Munitions Bunker and Vehicle Depot as buildable structure. The munitions depots/bunkers
> should start with max ammo when built."

Consequences:

- **Three supply structures join the build menu** (`SUPPLY` section, built by the same CEV/jackknife flow as a
  fortification): the munitions depot (`ammoDump` - the base game's "Ammo Dump", an open stockpile that resupplies
  within 300 m), the munitions bunker (`ammunitionBunker` - ammunition and nuclear warheads, reinforced) and the
  vehicle depot (`VehicleDepot1`). Costs: 60 / 90 / 150 cash; build time follows the cost as for every building.
- **Munitions stores arrive fully stocked**: after the spawn every `Rearmer` is set to its own maximum capacity
  (broadcast with the game's `RpcUpdateRearmerCapacity`) and every `WarheadStorage` to the prefab's saved warhead
  count, so neither the host nor a client ever sees a half-empty store the mod just paid for.
- **A built vehicle depot is a real depot**: the base game's `VehicleDepot` registers with the faction on spawn, so
  the Commander's depot dispensing, quick reinforce and disband flows treat it like any other friendly depot.
- No wire change: the filling uses the base game's own synced fields and RPC, so the protocol stays at **14**.

### D45 - The placement ghost shows the building's front (and a depot's exit)

> "Add a "front" indicator for the building to aid the player in placing things with exits like the vehicle depot."

Consequences:

- **Every placement footprint carries a FRONT arrow** from its centre out through the forward edge, with a `FRONT`
  tag at the tip; the wheel rotation turns it with the building, and the amber pending-order footprint keeps it.
- **A prefab's own exit wins**: a building whose prefab carries a `VehicleDepot` with a `spawnTransform` (the rail the
  base game pushes a spawned vehicle along) draws the arrow at that transform's position and direction, tagged
  `FRONT  EXIT`, so the player orients a depot by where its units will actually come out.
- **No wire change**: the marker is local drawing from the definition's prefab, so the protocol stays at **14**.

### D46 - Every mission gets the full Commander feature set

The old mission-name allowlist (Escalation, Terminal Control, Altercation, Confrontation, Domination) is dropped:
the campaign missions such as "Cold Front" were silently running in core mode with no command panel and no bottom
panel. The full HUD and the advanced services (tactical map, radar, mobile emplacements, naval purchase, spawn) are
now on in every mission; `[General] CoreModeOnly` (default `false`) brings the old restriction back by hand.

### D47 - A disbanded ship sails back to the sea spawn point

> Ship disband (the M7 remainder).

A ship has no land depot to drive to and the base game has no naval depot, so the mod's own **sea spawn point**
(D9, D29) is the naval depot: a disbanded ship sails back there and is recycled on arrival for 50% of the price
paid, exactly like a ground unit at a depot apron (D16, D35). Its arrival/cancel tolerances are wider (400 m) than
a ground unit's (60 m): ships steer in arcs and their steering snaps waypoints to navigable water. The merged
DISBAND/DEL cell is enabled for ships too; no wire change (protocol stays at **14**).

### D48 - Ground logistics resupply is a three-state policy, and seeded reserve units carry a price

> "For M8 the resupply probably should have a switch like the repair (All units, only commanders units, off [manual
> only])." / "The shard class corvette gave me no cash back on disband, check if that is a bug and fix it if it is."

Consequences:

- **The resupply switch is a faction-wide three-state policy**, cycled from a command-card cell on a logistics
  unit (any unit carrying a base-game `Rearmer`): `RESUPPLY: ALL` (base game - any friendly ground unit asking for
  rearm gets an ammo truck), `RESUPPLY: COMMANDER` (only Commander-owned units), `RESUPPLY: OFF` (manual only - no
  automatic dispatch). The default is ALL.
- **Only the automatic ammo-truck dispatch is gated.** The base-game proximity rearm (drive an ammo truck next to a
  unit, or park a unit by an ammo dump, a munitions bunker or a truck) is a separate path and keeps working in
  every mode - that is the manual supply. Ships and aircraft keep the base-game behaviour in all modes (the
  Commander's remit is ground, D8).
- **A seeded debug reserve unit carries its normal production price** (not 0), so disbanding it refunds half its
  price like a produced one (D35); the Shard Class Corvette "no cash back" report was the seed's price of 0.

### D49 - Own factories are clickable, and reinforcements travel by FAST ATTACK

> "Make own factories clickable to control if it produces units on a timer or is disabled for the moment, else a
> once built factory will fill the reserve indefinitely." / "Units brought in with the Reinforce-Menu should move
> in the Fast-Attack command to the designated reinforcement point."

Consequences:

- **A Commander-controlled factory is selectable and marked.** "Controlled" means his own constructed factory or a
  mission factory he tasked, read from the synced `CommanderState.Factories` list so host and client agree; a
  mission factory nobody tasked and an enemy factory stay unselectable and unmarked, exactly as before.
- **The existing pause switch is the on/off control** (`PAUSE` / `RESUME` on `P`): a manual pause holds the factory
  for as long as the player leaves it, independent of wallet and reserve, and production resumes from the start of
  the unit in the works. No new state, no protocol change.
- **The reinforce menu's target is a FAST ATTACK order**, not a bare destination: the dispensed unit travels by the
  road network and stops to engage contacts on the way, with the same marker and synced queue entry as a
  hand-issued order. The plain destination stays as the fallback when the queue refuses the unit, so a reinforce
  never strands a unit at the depot.

### D50 - The mouse contract, the builder right-clicks and the artillery arc

> "Artillery on attack command still shoots low instead of a high trajectory slamming the rounds into buildings and
> other obstacles instead of over them, make them prefer 45 degree plus elevation whenever possible." / "When the
> player right clicks with a builder onto a destroyed structure make it a repair command to rebuild that
> strucutre." / "If the player right clicks a builder onto a friendly unit the builder should repair it slowly." /
> "Middle mouse button should not select/open menues, the scroll wheel is only for scrolling and a modifier for
> tilt camera controls. Double klicking middle mouse button should reset the camera into the birds eye perspective.
> Only left mouse button is for selection and deselection (and navigating menues). The right mouse button is for
> issuing orders to units on the map. Standardize this command schema and document it in the docs."

Consequences:

- **One job per mouse button** (the authoritative table is [ui/wargame-commands.md](ui/wargame-commands.md)): left
  selects and works the menus, right issues orders on the map, the middle button is camera-only (drag rotates,
  double click snaps to the birds-eye view), the wheel scrolls and - with the tilt modifier - tilts the camera. Two
  behaviours were dropped because they broke that rule: the wheel over a friendly unit no longer selects it and
  enters the follow camera (the FOLLOW cell and Space still do), and the base game's radial menu / weapon wheel is
  kept shut in Commander mode so a middle click can never open it. **Amended in M12-A (O35):** an *order target*
  picked on the map is confirmed with the **right** button - the left button only confirms a *placement* (building
  ghost, flare, rally point) - so a console order, a quick-reinforce target and a trailer relocation all confirm on
  right click, ESC cancels the pick, and pressing the order's cell or hotkey again takes the pick back.
- **The tilt is part of the perspective** instead of a fixed pitch that snapped back: the wheel + modifier moves the
  pitch between 20 degrees and the birds-eye view (89 degrees), and a middle double click **resets the view** - pan
  (yaw) and rotation (pitch) both return to their defaults, the standard 78 degree perspective north-up, around the
  ground point in the middle of the screen with the altitude kept (O49; before the fix the double click only toggled
  the pitch and was swallowed by the rotate-drag block). That standard perspective is **78 degrees** (revised after
  the play-test: the original 62 degrees read too much like a horizon view for an RTS camera, O33).
- **The build key is global (M12-D, O38)**: `B` (`Keybinds/BuildMenu`) opens and closes the build sidebar with no
  selection at all; the card's BUILD cell shows the binding's letter as a badge for a selected builder but does not
  fire it, so one press toggles once. The contextual row holds three cells (M12-D, O39): a cell that cannot act is
  never added (the disabled DISBAND placeholder is gone), so REPAIR and RESUPPLY keep their slot, and anything past
  the third slot is simply not drawn.
- **A builder right-click is a structure order**: on a ruin of a Commander building it rebuilds that building on the
  same spot and yaw for its full price again; on a damaged friendly structure it pins that structure as the
  builder's repair target, drives it there and lets the base game's own repair tick (one pass per five seconds)
  heal it. Any other right-click stays a move order, and a builder ordered to repair or rebuild drops what it was
  doing (a build order, a move, a disband drive). **A structure that still stands is repairable whatever its prefab
  says** (O34): the mod detects damage from the parts' own health and, for a prefab the game never marked
  repairable, turns the base game's repair on at `[Balance.Construction] StructureRepairTimeSeconds` while the order
  runs.
- **Artillery prefers the steep arc on every engage order** - ATTACK and FAST ATTACK as well as FIRE POS. The lob
  elevation is solved with the base game's own trajectory simulation over [45 degrees, the turret's ceiling], the
  turret's elevation limit is raised to 89 degrees and its firing cones are widened (exclusion cones kept) so the
  arc is actually laid and the piece still fires; a piece that arrives at the end of an ATTACK keeps engaging from
  where it stands instead of silently holding fire.

### D51 - Builder wreckage recycling returns 20% of the price

> "builder units can recycle and remove wreckage and return 20% of the unit price to the commander by doing so."

Consequences:

- **A builder right-click on a wreck is a salvage order**: the builder drives there, recycles the wreck on arrival
  and the wreck is removed with the base game's own `Wreckage.Disintegrate()`, so its obstacle leaves the
  `BattlefieldGrid` and no wreck remains.
- **The refund is 20%** of the unit price, `[Balance.Caps] WreckSalvageRefundPercent` (default 0.20): the
  recorded price paid for a Commander-owned unit where known (D35), otherwise the definition's `value`. The payout
  goes through the Commander wallet's credit door, so the cash-flow feed records it (D21) and it emits a log line.
  One payout per wreck, nothing if the wreck is already gone; destruction itself still refunds nothing (D16).
- **Only builders salvage**: CEV/jackknife, the same units the build and repair right-clicks accept (D28); the
  base-game `WreckCollector` is parked for Commander-owned builders so it does not take them off their orders or
  consume a wreck first.
- **Not a kill, not a cap event**: the destroyed unit already left the ownership registry; salvaging its wreck does
  not touch kill rewards, caps or score.
- **As built (M13):** the click's world position travels in the `SalvageWreck` intent and the server matches its own
  wreck by proximity (a `Wreckage` has no network id); the payout adds a synced salvage entry at the wreck's
  position and every peer clears its own local wreck copy with `Disintegrate()`, because wreckage is spawned
  locally on each peer. Protocol **16**. Settings: `[Balance.Caps] WreckSalvageRefundPercent` (0.20) and
  `[Balance.Construction] WreckSalvageRangeMeters` (60 m).

### D52 - Shift keeps the reinforcement pick for rapid placement

> "holding shift while placing a reinforcement point keeps the current reinforcement selected and allows placing
> another one on a new point with a new click, this allows rapid placement of multiple reinforcements."

Consequences:

- **Shift is the repeat modifier on the reinforce pick**, reusing the existing queue modifier (D40,
  `AddToSelection` = LeftShift): a Shift+right click sends the reinforcement (or launches the ship) and keeps the
  same unit armed, so the next right click places another on a new point. Without Shift the target mode ends after one
  placement, as before.
- **Every placement still needs a fresh click** (the confirm disarms the press), ESC cancels at any time, and the
  ghost keeps naming the armed unit.
- **The reserve still decides**: each placement dispenses or launches one unit from the reserve, so an empty reserve
  ends the mode with the server's refusal in the status line (U17).
- **No new binding, no protocol change**: client-side target-mode state only.
- **As built (M14):** `CommanderReinforceService.TryConfirmFromScreen` keeps `unitKey` when Shift is held and only
  resets `clickArmed`; `HasReserveLeft` ends a kept pick once the reserve has no stock beyond queued dispenses. The
  ghost reads `RMB send  SHIFT keeps  ESC cancel`. No protocol change. **Revision:** BepInEx's `KeyboardShortcut`
  instance helpers reject a shortcut while any other key is held, so every mod shortcut test now uses
  `CommanderShortcutInput` (the shortcut's own modifiers only) - that is what makes Shift+right click register at
  all.

### D53 - Trailer towing and container transport are class lists with paired spawns

> "a tractor should be able to pull an otherwise immobile trailer like the \"hlt-cram\", \"stratolance r9 launcher\",
> \"hlt-hel\". A flatbed should be able to load and transport a container like vehicle like the \"slmmr-a3 sam\",
> \"ram45 sam launcher\", \"sky sentry aaa\", \"radar container\", \"r9 stratolance sam launcher\". Make a yaml list
> to customize what is trailer like and what is container like. make trailers spawn with a tractor that pulls them.
> make containers spawn with a flatbed that transports them. This prevents them from just clogging up the spawnpoint."

Consequences:

- **Two data-driven classes** replace the `manpower == 0` trailer heuristic: `trailers:` and `containers:` in
  `BepInEx/config/NuclearOptionCommander.classes.yml` (case-insensitive against a definition's key, code, name or
  label; the owner's lists are the defaults). A tractor (`HLT-T`, `Truck2-T`) pulls a listed trailer, a flatbed
  (`HLT-L`, `Truck2-L`) loads and carries a listed container - each hauler only accepts its own class.
- **A payload spawns with its hauler**: every ground spawn path spawns a listed trailer with a tractor and a listed
  container with a flatbed, owned and uncharged (only the payload is paid for, produced into the reserve and counted in
  the reserve), and sends the pair away from the depot apron to the dispense destination so the spawn point stays free.
- **One extra contextual cell, `LOAD` / `UNLOAD`**, for the tractor and for the trailer/container: `LOAD` attaches a
  matching payload within reach, `UNLOAD` sets it down on the current spot; `RELOCATE` remains the one-click
  "load, drive to the point, unload" order.
- **Not a new base-game mechanic**: the towing stays mod-driven (the base game has no trailer pulling), so the base
  game's AI must never order a reserved hauler.
- **As built (M15):** `CommanderUnitClassCatalog` reads `BepInEx/config/NuclearOptionCommander.classes.yml`
  (defaults written when missing, reload on timestamp change, unmatched entries logged); `CanHaul` matches a tractor
  to a trailer and a flatbed to a container; `CommanderPairedSpawnService` pairs a spawned payload with its hauler
  (owned, uncharged) and starts a carry job to the dispense destination when a reinforcement point was clicked;
  gained an optional destination and a `Carried` stage behind the `LOAD` / `UNLOAD` contextual cell. No protocol
  change. **Revision after the play-test:** a paired spawn puts the payload on its hauler at once (towed / carried
  from the moment it exists, not after a load cycle on the apron), the hauler definition falls back to every loaded
  `VehicleDefinition` when the faction roster has none, RELOCATE brings in the nearest matching hauler from
  anywhere (the manual LOAD keeps its 300 m reach), the hauler spawns **in front of the depot** (not beside the
  payload, where physics flung it away and flipped it), it is commandable (a player order releases the haul and sets
  the payload down), the payload is set down **behind** the hauler at body-length separation (never intersecting it)
  and a plain dispense drives the pair along the depot's exit rail (the old direction could point into water and lose
  the payload). **Revised in M17 (D56, O51):** the payload is no longer despawned while carried; it stays visibly
  attached behind the tractor / on the flatbed, and `LOAD` / `UNLOAD` are queueable orders with a unit-card status note.

### D54 - REVERSE is a real backing drive

> "Reverse command turns right but the vehicle has no reverse speed and stays stuck in place."

The M11-H reverse drive must actually move the hull: it has to use whatever the base game's ground-vehicle physics
needs (or lift the hold/brakes while backing) instead of writing a rigidbody velocity that the vehicle job cancels,
and the tail - not always the right side - must swing toward the point. Fixed in the M16-A pass (O46): the ground
vehicle job's own reverse throttle/brake input is driven through the native `GroundVehicleFields` block and the
stationary kinematic latch is cleared; the service clamps yaw and backing speed.

### D55 - Artillery fires FIRE POS / ATTACK without the base-game AI component

> "artillery fire position still does not work and clicking attack also does not, the artillery tries to go into
> close quarters combat somehow (tested with a serval mortar from aryx mod)."

An owned indirect-fire piece is recognised by its weapon data (not by `MobileArtilleryAI` alone), so a modded mortar
gets the mod's FIRE POS target and lobbed elevation; ATTACK stops it at stand-off range and engages instead of
driving the clicked point into the enemy. Fixed in the M16-B pass (O47): an owned piece is detected by
`MobileArtilleryAI`, the prefab's `AimSolver.artillery` flag or its weapon data; a piece without the AI is run by
the mod's own station target and lob solver, and ATTACK / FAST ATTACK drive to a stand-off point at 85% of gun
range instead of the clicked target.

### D56 - Visible payload transport and queued LOAD / UNLOAD

> "Trailer and container transport is bugged ... the trailer should stay behind the tractor (like a real trailer),
> or if that is too difficult it should be despawned and the tractor should have a note that it is transporting
> something. ... either show the container on the flatbed or have at least an indication ... The load and unload
> command must be shift-queueable just like any other command ... right clicking with an empty tractor onto a trailer
> will load the trailer ... A loaded tractor and trailer will have the unload command available ... An indicator on
> loading and unloading will show the loading and unloading status ... newly spawned tractor and flatbeds are
> spinning in place, same behaviour when unloading."

Consequences (M17, O51):

- **The payload stays a live object, visible on its hauler**: a trailer is attached behind the tractor and a
  container on the flatbed deck, positioned from the two prefabs' local renderer bounds with a clear gap/margin.
  While attached the payload's colliders are disabled and its rigidbody frozen (`isKinematic`, no gravity, no
  velocity), so it never intersects the hauler and the physics engine cannot throw either vehicle around. Every peer
  runs the same placement from the synced carry entry.
- **The carried state is synced** (`CommanderState.Carries`, protocol 17): hauler id, payload id, mode
  (trailer/container), stage (approaching/loading/carried/unloading), progress and the payload's display name. The
  unit card's `TRANSPORT` line reads it, so a client sees the same `LOADING` / `UNLOADING` / `TOWING` /
  `CARRYING <name>` note as the host; the command-card cell keeps only the `LOAD` / `UNLOAD` command and a progress
  bar while handling. No 3D label is drawn over the hauler: the visible attached payload itself is the world
  indication. This also covers "container invisible with no indication": the container is rendered on the flatbed
  and named on the card.
- **`LOAD` and `UNLOAD` are order-queue kinds** (`CommanderOrderKind.Load` / `Unload`), not contextual side
  actions. `LOAD` names the payload in `TargetUnitId`; out of reach it drives on the road network (fast move) and
  attaches after a 10 s handling step. `UNLOAD` drives the hauler past the clicked drop point by the body
  separation so the payload lands on the spot, then sets it down after 10 s. Both use the standard Shift-append
  rule.
- **Direct input**: right-clicking a matching trailer/container with an empty tractor/flatbed selected issues a
  `LOAD` order (Shift queues it); the ninth order-grid cell is `LOAD`/`UNLOAD` (`L`) and opens the same right-click
  target pick as every other console order.
- **Reinforcement point vs plain dispense**: a paired spawn with a reinforcement target keeps the automatic
  `UNLOAD` to that point; a depot dispense with no target stays loaded and idle (M17 revision, owner request: no
  automatic unload that would litter the vehicle depot apron).
- **The payload is never despawned**: the old destroy-on-load / respawn-on-unload path (which lost ammo/ownership
  and hid the payload) is gone; the attached object keeps its identity, ammo, radar and paid price.
- **No spin in place**: a spawned or unloading hauler is held with the base game's own `SetHoldPosition(true)` /
  `StopImmediately` and is never given a destination equal to its own position; a driving hauler is released from
  hold before its destination is written.

## Deletion policy

### D33 - Lean slate: delete aggressively

> "Delete as much as possible of dead code to work on a lean and clean slate, only keep if absolutely necessary
> and useful."

`SamSites/` (analyzer, site layout, logistics, core registry) is deleted rather than reduced; the
`AirCommand/`, `Supply/` helicopter stack and `CommanderTerrainFlightPlanner` go with it. Only plumbing that is
provably reused (for example the `Repairer` rate lookup for build speed, if the reader needs it) is extracted
before deletion.

## Persistence

### D34 - The `nocampaign` extension point will be implemented

> "Yes, implement the addition in nocampaign."

`nocampaign` gets the opaque per-mod section in its savegame state (option A of the round-2 question), and
NOCommander resolves it by reflection so nothing fails when `nocampaign` is absent. Coordinates with D20.

### D35 - Refund is based on the price paid

> "Yes."

Each produced unit remembers the amount actually charged; disband returns 50% of that number (D16).

## Disband, score, AI

### D36 - Disband is ordered from the selection bar

> "Yes as recommended"

The disband order is given anywhere from the selection bar; the unit then drives to the nearest friendly depot,
disappears on arrival and pays out. Dying on the way = no refund.

### D37 - Base-game AI-deployed vehicles are friendly but not the Commander's

> "They are friendly, commandable (but the AI faction commander probalby reorders them), no kill income and not
> counting against cap just like the preplaced map units."

Vehicles the base game AI deploys from the faction reserve can be commanded by the player (the AI may re-order
them again), earn no kill income, and do not count against any cap. The faction's own `VehicleSupply` pipeline
stays exactly as it is (D39).

### D38 - Commander score is display-only

> "Yes as recommended"

The separate Commander score (D18) is shown in the Commander UI and has no gameplay effect. It stays a field so
it can gate later.

### D39 - The base-game faction vehicle supply is untouched

> "Yes leave it untouched its a separate pipeline to our commander."

`FactionHQ.VehicleSupply` + `DeployVehicles` keep running for the faction and its AI. The Commander's pipeline
(production -> reserve -> depot) only ever intercepts the factories and depots it owns or has tasked.
