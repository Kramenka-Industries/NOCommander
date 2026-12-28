# 01 - Commander role and authority

## Why this pivot

The current iteration lets the Commander buy ground vehicles, buy ships and dispatch aircraft directly from
faction money/reserve, with no cost curve, no build time and no dependency on infrastructure. In practice this
is a cheat mod: infinite units, instant spawns, and no reason to protect anything on the map.

The target state turns the Commander into a normal RTS player inside Nuclear Option:

- He owns a **budget** (his own cash reserve), not a printing press.
- He owns **assets** that take time to build and can be destroyed.
- His army comes out of **infrastructure he built**, not out of a menu.

Decisions referenced below (D1, D2, ...) are recorded in [07-decisions.md](07-decisions.md). The implementation
order is in [08-implementation-plan.md](08-implementation-plan.md).

## Responsibility scope

**DECIDED** - The Commander manages surface and naval forces only.

In scope:

- Ground vehicles of every kind (trucks, AFVs, MBTs, artillery, AAA, SAM, radar, UGV, trailers/haulers).
- Buildings he constructs: factories, depots, emplacements, hull-down fortifications, and later helipads and
  airbases.
- Naval units (surface ships).
- The infrastructure that produces them: ground factories, shipyards, the vehicle depots that dispense ground
  units, and the mod's own **sea spawn point** where launched ships enter the map.

**DECIDED** (D17) - The Commander has no authority over aircraft, but he **sees** them.

Aircraft are visible through the base game's own intel and tracking, exactly like any other player's view. What
does not exist is a command path: no buying, spawning, rearming, tasking, rerouting, no air mission system, no
aircraft-based logistics, no aircraft radar control. See [04-aircraft-exclusion.md](04-aircraft-exclusion.md).

## Role ownership

**DECIDED** (D3, D23) - One Commander per faction. The role is claimed explicitly with a button, server-authorised,
and can be released voluntarily. All Commander state belongs to the **faction**, not the player: if the Commander
disconnects, income, production and timers keep running and the role is free to be claimed again.

**DECIDED** (D2) - The mod must work with a client/server split from day one: the host owns all Commander state
and executes every state change; a client sends intents and renders synced state.

## Money authority

**DECIDED** (D1) - The Commander has his own mod-owned cash wallet and must never read or write the faction funds
(`FactionHQ.factionFunds`).

Faction funds exist to pay `playerJoinAllowance` to players joining the faction. They are a join bonus pool, not
a war chest. Every place the mod currently does `hq.AddFunds(...)` or reads `hq.factionFunds` for pricing,
affordability, purchase or refunds must be replaced.

**DECIDED** (D4, D5, D30) - The wallet is fed by:

1. A starting grant at mission start, plus a starting force at a friendly depot: one CEV (builder), one flatbed
   truck, one `6x6_1_AA` and one `6x6_1_AT`.
2. Periodic income on the base game's cadence (every 30 s).
3. **100%** of the kill reward for kills scored by Commander-owned units - nothing to faction funds, nothing to
   the player's own wallet.

Kills scored by units that were already on the map at mission start (mission-placed defenders, base-game AI
units) pay nothing. This is the anti-degeneracy rule: the Commander cannot park pre-placed units on a kill zone
to farm income. Full rules in [02-economy.md](02-economy.md).

## Spawning authority

**DECIDED** - The Commander cannot conjure units from a menu.

- Units are produced by **factories the Commander constructs** (D7, D11). A factory has a cost, occupies map
  space, produces **one fixed unit type**, and takes time. `factory_tall` and `factory_large` produce ground
  units; a `factory_large` is also the shipyard (D26).
- Finished units enter the **Commander reserve** (a private stockpile owned by the Commander), not the world.
- A **vehicle depot can only take units from that reserve**. Depots are delivery points, not shops: interacting
  with a depot must never show a price, never spend money, and never spawn a unit that is not already in the
  reserve.
- Factories that already exist at mission start may be tasked, but the Commander pays full price and the output
  goes to his own reserve; the faction gets nothing from that factory while it is tasked (D10, D27).
- Nuclear ballistic launchers are produced like any unit but also consume warheads from an airbase the depot sits
  inside the radius of (D31).
- Ships are produced into a **naval reserve** and launched on order at the faction's **sea spawn point** (D9):
  the deep water on the map edge farthest from the enemy, determined by the mod itself.

The base game's shared faction vehicle reserve (`FactionHQ.VehicleSupply`) and its automatic deployment
(`FactionHQ.DeployVehicles`) must not feed Commander-owned depots, otherwise units would appear out of thin air
from the mission's own factories. See [03-production.md](03-production.md) for the exact hand-off rules.

## Force limits

**DECIDED** (D12, D25) - Hard, configurable caps. They count **only what the Commander paid for**:

| Limit | Default | Counts |
| --- | --- | --- |
| Units in the Commander reserve | 20 | One total across all definitions |
| Active units on the field | 150 | Commander-produced units plus the starting force |
| Buildings | 100 | Commander-constructed structures |

Units placed by the map, captured units and base-game AI-deployed faction units do not count against any cap
(D25, D37).

Because they are hard caps, **disband** is a first-class action: a unit is driven back to a depot and recycled
for 50% of what it cost to produce (D16), freeing its slot. Destroyed units and factories refund nothing.

## Score

**DECIDED** (D18, D38) - The Commander has his own score, separate from the player's `PlayerScore`, displayed in the
Commander UI and with no gameplay effect for now. The player's score keeps reflecting their flying.

## What the Commander keeps

Unchanged RTS quality-of-life that defines the mod's identity and is not a balance problem:

- RTS camera, free camera, 3D unit selection, box selection.
- Movement orders, formations, facing, hold position, road usage toggle, pinning, stopping, deleting.
- Returning control to the AI and taking control back.
- Tactical map, ground radar toggles and coverage overlays, fog-of-war intel handling.
- Container/trailer relocation, trailer hauling, mobile emplacement handling, repair behaviour.
- Ground resupply logistics with the base game's ammo and fuel trucks (D8).
- Earthworks: emplacements and hull-down fortifications (D15).
- Factory construction by a builder unit over time (D11); every builder can build everything, at different rates
  taken from its existing `Repairer` rate (D28).

## Non-goals

- The Commander is not a second faction. He does not add score to the faction, cannot capture objectives by
  himself, and does not change how the base game resolves missions.
- No new combat units, no new weapons. Only the base game's own unit definitions.
- No AI economy changes for now (D19); the enemy AI stays as the base game drives it.

## Balance intent (summary)

| Lever | Intent | State |
| --- | --- | --- |
| Income rate | Same per-player share formula as a player, multiplier configurable | DECIDED (D1) |
| Starting resources | Small cash grant + starting force with a builder | DECIDED (D4) |
| Kill payout | 100% to the Commander, own units only, damage-share attribution | DECIDED (D5) |
| Factory cost | Large one-off capital investment per factory | OPEN (values) |
| Unit cost | Full price (`definition.value`), multiplier available for tuning | DECIDED (D10) |
| Production list | The faction's vehicle roster (D31) | DECIDED |
| Production time | Per-category times + global multiplier (D32) | DECIDED |
| Reserve cap | 20 total | DECIDED (D12) |
| Field cap | 150 units | DECIDED (D12) |
| Building cap | 100 | DECIDED (D12) |
| Upkeep | Not decided; `Rank/limit tied to infrastructure` deferred (D22) | OPEN |
