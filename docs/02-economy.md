# 02 - Commander cash reserve

Decisions referenced here (D1, D4, D5, D12, D16, D18, D21, D25, D32, D35) are recorded in [07-decisions.md](07-decisions.md).

## Principle

**DECIDED** (D1) - The Commander has one wallet: the Commander cash reserve. It is *his*, not the faction's.

- It never reads or writes `FactionHQ.factionFunds`.
- It is fed by a starting grant, periodic income on the base game's cadence, and kill rewards for the
  Commander's own units.
- It is only spent on installations (factories) and on production orders.

The faction money pool keeps its base-game purpose: paying `playerJoinAllowance` to players joining the faction.

## Where the wallet lives

**DECIDED** (D1) - Option **B**: a mod-owned `CommanderWallet`, server-authoritative, per faction, reset per
session, synced to the owning client (D2).

Rejected alternative: `Player.Allocation`. It is server-only API, and sharing the player's wallet means the same
money buys airframes, which is exactly the exploit this pivot removes.

Because the role is client-capable (D2), the wallet is part of the synced Commander state snapshot; a client
only displays it and never computes it.

## Income

### 1. Starting grant and starting force (D4, D30)

The first time a faction's Commander role is claimed, the faction receives `StartingCash` plus this starting
force, spawned from a friendly depot:

| Unit | Role |
| --- | --- |
| CEV (`HLT-E`, builder) | Builds factories, depots and structures |
| Flatbed truck (`HLT-L`/`Truck2-L`) | Logistics |
| `6x6_1_AA` | Anti-air AFV |
| `6x6_1_AT` | Anti-tank AFV |

The force is paid for by the grant, so those units are Commander-owned: they earn kill income and count against
the field cap (D25). Their recorded price is 0, so disbanding one refunds nothing (D16).

**As built:** the grant and the starting force are triggered by the first claim, not by mission start. Before
anyone claims the role there is no Commander, so there is no wallet to pay into and no faction to pay; starting on
claim also removes the "which faction is the player in at t=0" question and the depot-not-yet-ready race. Once
started, the economy and the units are the faction's and survive a release (D23). The force is delivered one unit
at a time as the depot's spawn cooldown allows, and the delivery is retried for up to two minutes while the
faction has no usable depot.

### 2. Periodic payout

The base game distributes income every **30 seconds** (`FactionHQ.ServerSetup` starts
`StartSlowUpdateDelayed(this, 30f, DistributeFunds)`), dividing a per-player share among the faction's players.

**DECIDED** - The Commander receives the same per-player share, credited to his own wallet and **without
deducting anything from faction funds**.

**As built** - the payout uses the `regularIncome` half of the base formula only:

```
perPlayerShare = 0.5 * regularIncome            // the player-count factor cancels out
income         = perPlayerShare * IncomeMultiplier
```

Why the other two terms are not reproduced:

- `excess` (the surplus-drain term) needs `factionFunds`, and the Commander neither reads nor drains faction
  money (D1).
- `bonusIncome` is a private field of `FactionHQ`, so it cannot be read at all.

`regularIncome` comes from the mission's faction settings and is **0** or small in many missions (5.0 is common,
0.0 also occurs), so two knobs exist: `IncomeFallbackRegular` (default 5) is used when the mission's value is 0,
and `IncomeMultiplier` scales the result - this is the main tuning lever, because 0.5 * 5 = 2.5 per payout is a
trickle next to unit prices. `IncomeIntervalSeconds` (default 30) matches the base cadence.

Design notes:

- The faction's own players keep their full base-game income, because the money is not taken out of
  `factionFunds`. The Commander is an *additional* participant.
- Only one payout per faction: the role is faction-scoped (D3), not per player.
- Payouts continue while Commander mode is closed and while the role is unclaimed after a release; the wallet
  belongs to the faction, not to the UI state.

### 3. Kill rewards (D5)

**DECIDED** - Kill rewards are paid only for kills scored by units the Commander produced, and **100%** of the
reward goes to the Commander.

Bookkeeping rule:

- When a unit leaves a Commander factory into the reserve, is spawned out of the reserve, or is part of the
  starting force, record its `PersistentID` in `CommanderOwnedUnits`.
- Units that exist on the map at mission start are **not** in that set, ever. Neither are units deployed from
  the base-game faction reserve, units captured from the enemy, or base-game AI reinforcements (D13).
- Entries are removed when the unit dies, is disbanded, or when the session resets.

Payout rule - reuse the base-game reward formula so values stay in the same order of magnitude as normal play:

```
targetValue = definition.value + ammoValue.Current + (rearmer != null ? rearmer.Capacity / 1000 : 0)
reward      = killReward * sqrt(targetValue) * damageShare * CommanderKillRewardMultiplier
```

Attribution is by **damage share**, the base game's own model: `Unit.ReportKilled` builds a
`damageCredit : Dictionary<PersistentID, float>` and gives each attacker `credit / total`. The mod keeps that
split and only filters by ownership.

**As built** - the payout is `<attacker HQ>.killReward * sqrt(definition.value) * damageShare`, i.e. exactly the
`funds` the base method computed for that attacker, times `KillRewardMultiplier`:

- The base method pays the attacker's faction `funds * playerTaxRate`; that amount is taken straight back with
  `AddFunds(-funds * playerTaxRate)`, which is an exact reversal because `AddFunds` is a plain float add.
- A human owner's share (`funds * (1 - playerTaxRate)` through `RewardPlayer`) is not reversed - it also carries
  a credit message and sortie score - so a Commander unit that somehow has a player owner is left to the base
  game and logged once. Commander units are spawned without a player, so this never happens in practice.
- **The faction's war-effort score is deliberately kept.** `FactionHQ.AddScore` feeds
  `MissionManager.currentEscalation`, which only ever rises, so a kill's score cannot be undone; and enemies
  destroyed by the Commander's force should escalate the war like any other kill. The Commander's own score
  (D18, D38) is incremented separately and is what the Commander UI shows.
- The new `funds` go to the Commander wallet, never to `Player.PlayerScore` or `Player.Allocation`.

### 4. Disband refund (D16, D35)

A disbanded unit drives to the nearest friendly depot (D36), is removed on arrival, frees its cap slot, and pays
the Commander **50% of the cost actually paid** to produce it. Nothing is refunded for destroyed units or
factories, and nothing if the unit dies on the way.

The amount paid is stored per produced unit (D35), so the refund is exact even when multipliers change later.

### 5. Wreckage salvage (planned M13, D51)

A builder ordered onto a wreck recycles and removes it, crediting the Commander with **20% of the unit's price**
(`WreckSalvageRefundPercent`, default 0.20). The price is the recorded price paid when the wreck belonged to a
Commander unit, otherwise the unit definition's `value`. One payout per wreck; the credit emits a cash-flow feed
line like every other wallet change.

## Spending

| Sink | Charged when | Notes |
| --- | --- | --- |
| Factory construction | On the construction order | D11: instant at first, builder-built later |
| Unit production | On the production order | `definition.value * CommanderProductionCostMultiplier`; build time is per category (D32) |
| Mission factory production | Per unit produced into the Commander reserve | D10: full price |
| Naval production | On the production order at the shipyard | D9: goes to the naval reserve |
| Warhead cost | On launcher production (D31) | Nuclear launchers also consume warheads from an airbase in range |
| Upkeep | Not decided | Deferred with the infrastructure-scaled limits idea (D22) |

Rules:

- Nothing may be purchased **without** a prior production order: no instant spawns, no "buy and place".
- Refunds happen only for disband (50%), wreckage salvage (20%, planned M13) and game-side spawn failures (100%).
- Destroyed factories do not refund; that is the point of building them.

## Caps (D12)

| Limit | Default | Counts (D25) |
| --- | --- | --- |
| Reserve | 20 | One total across all definitions |
| Active units | 150 | Commander-produced units plus the starting force |
| Buildings | 100 | Commander-constructed structures only |

Not counted: units placed by the map, captured units, and base-game AI-deployed faction units (D25, D37).

Caps are enforced server-side. A production order that would exceed a cap is refused with a clear reason in the
UI; a depot spawn that would exceed the field cap is refused the same way. Because the caps are hard, disband is
the player's way to free a slot.

Since the field cap counts exactly the ownership registry (D5), the cap is a live count of `CommanderOwnedUnits`
that are still alive - no separate census of all friendly units is needed.

**As built (M3):** `CommanderCapService` holds the three numbers and the three checks
(`CanAddToReserve` / `CanAddFieldUnit` / `CanAddBuilding`), each returning a sentence the UI can show. They are
enforced where the object is created - registry insert for units and buildings, `CommanderReserveService.TryAdd`
for the reserve - so the synced counters can never disagree with what actually exists. A destroyed unit leaves
the registry within a tick (immediately on a kill, within 2 s on the sweep) and frees its slot.

## Cash-flow feed (D21)

A scrolling HUD feed, modelled on the base game's `MessageFeed` (the credit/kill tracker), with one line per
transaction:

```
+1200  income
-4200  production: MBT
+380   kill: MBT
+2100  disband: MBT (50%)
-9500  construction: Linebreaker Tank Factory
```

This feed is the player's only way to understand the economy, so every wallet change must emit a line: `Credit`
and `TrySpend` are the only doors into the wallet and both call `CommanderState.AddTransaction`.

**As built:** the state carries the newest 8 lines (`CommanderState.Transactions`, newest first), which ride
along in every snapshot. That is cheaper than a second message type and self-healing (a late joiner sees the
current feed). A dedicated event stream only becomes worthwhile if the feed ever needs to be longer than a
snapshot should carry.

## Configuration (proposed keys)

```
[Balance.CommanderEconomy]                 # as built in M2
IncomeIntervalSeconds     = 30
IncomeMultiplier          = 1.0            # main tuning lever, see the payout note above
IncomeFallbackRegular     = 5.0            # used when the mission's regularIncome is 0
StartingCash              = 350            # covers a factory plus its first production cycle
KillRewardMultiplier      = 1.0
StartingForce             = HLT-E,Truck2-L,6x6_1_AA,6x6_1_AT   # D30

# still to come with their milestones
ProductionCostMultiplier  = 1.0
ProductionTimeMultiplier  = 1.0
DisbandRefundPercent      = 0.5        # D16 (M4)
WreckSalvageRefundPercent = 0.20       # D51 (M13)
ReserveCap                = 20         # D12 (M3)
ActiveUnitCap             = 150        # D12 (M3)
BuildingCap               = 100        # D12 (M3)
FactoryCostTall           = 120        # M5
FactoryCostLarge          = 200        # M5
StructureCostEmplacementMG = 20        # M9 (D15)
StructureCostEmplacement23mm = 35      # M9 (D15)
StructureCostEmplacementATGM = 50      # M9 (D15)
StructureCostEmplacementManpads = 40   # M9 (D15)
StructureCostAmmoDump        = 60       # M11-O: munitions depot (supply)
StructureCostMunitionsBunker = 90       # M11-O: munitions bunker (supply)
StructureCostVehicleDepot    = 150      # M11-O: vehicle depot (supply)
ConstructionSecondsPerCash = 0.5       # M9: build time = cost * this
MinimumConstructionSeconds = 4.0       # M9: floor for very cheap buildings
FactoryCostNaval          = 12000      # TBD (M7)

[Balance.ProductionTimes]              # seconds, D32
Truck                     = 60
LightVehicle              = 90
Afv                       = 120
ArtillerySam              = 150
Mbt                       = 180
Ship                      = 300
```

All balance values live in `CommanderSettings` so they can be tuned without a rebuild, in line with the existing
`Balance.*` sections.

## What must disappear

- Every `hq.AddFunds(...)` and `hq.factionFunds` read used for pricing, affordability, purchase and refund
  paths: the depot spawn service, the naval purchase service, and the supply helicopter / naval supply paths
  (the latter two are being removed anyway).
- `CommanderSettings.SpawnCostEnabled` / `SpawnCostMultiplier` / `SpawnCostOverride` in their current form: the
  "spawn cost" concept is replaced by factory cost plus production cost. **Deleted in M4.**
- The `FACTION FUNDS` readout in the overlay UI; it becomes `COMMANDER CASH`.

## Anti-exploit checklist

These are the loops that must not exist after the refactor:

1. Buy a unit at a depot with faction money (today's behaviour).
2. Spend the Commander wallet on an airframe (D1 prevents it: the wallet is not `Player.Allocation`).
3. Farm income by parking mission-placed units on a kill zone (D13: they earn nothing).
4. Farm income by spawning units, disbanding them, and getting a full refund (D16: 50% only).
5. Bypass build time by tasking a mission factory for free (D10: full price, and output is diverted).
6. Get units from the base-game faction reserve into a Commander depot.
7. Produce past a cap, or disband-scum to stay under a cap while keeping value (50% refund bounds this).
