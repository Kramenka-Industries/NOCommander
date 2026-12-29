# 06 - Code impact map

What happens to each part of the current mod under the new design. Line counts are from the current tree and
convey the size of the change. Decisions referenced (D1..D22) are in [07-decisions.md](07-decisions.md).

## Cross-cutting consequences of the decisions

| Decision | What it forces on the code |
| --- | --- |
| D2 client and server from day 0 | Every state change is a server-side method behind an RPC; all Commander state is a synced snapshot. Build the state model + net layer **first**; the game services then sit under it. Reuse the `nocampaign` handshake/message pattern ([05](05-basegame-reference.md#mod-message-pattern-needed-for-d2)). |
| D1 mod-owned wallet | New `CommanderWallet`, no `hq.factionFunds`/`AddFunds` anywhere. |
| D5 kill rewards suppressed | The kill hook must suppress the base `AddFunds` + `RewardPlayer` for Commander-owned damage share, not just add a payout. |
| D12 caps + D25 scope + D16 disband | Caps count only Commander-owned units/buildings, so the cap is a live count of the ownership registry - no friendly census needed. Plus the disband/recycle flow (order from selection bar, drive to depot, 50% of price paid). |
| D11 builder construction (goal) | The existing build-task/worker plumbing from `CommanderSamSiteConstruction` is repurposed for factories. |
| D15 + D33 lean slate | `SamSites/` is deleted outright; the D28 build-speed input is the per-vehicle `Repairer` rate, read at runtime when the construction service lands (M9). |
| D20 + D34 persistence | `nocampaign` gets an opaque per-mod section; this mod resolves it by reflection and no-ops when absent. |
| D21 cash-flow feed | Every wallet change emits a transaction event, synced to the client. |

## Delete

| Path | Lines | Reason |
| --- | --- | --- |
| `AirCommand/CommanderAirCommandService.cs` | 1756 | Aircraft tasking and purchases - out of scope |
| `AirCommand/CommanderAirCommandLoadout.cs` | 820 | Aircraft loadouts |
| `AirCommand/CommanderAirCommandUi.cs` | 584 | Aircraft mission UI |
| `AirCommand/CommanderAirCommandMapOverlay.cs` | 165 | Mission radius overlays |
| `AirCommand/CommanderAirCommandPatches.cs` | 101 | Mission hooks |
| `Supply/CommanderSupplyHeliService.cs` | 1332 | Dispatches cargo helicopters |
| `Supply/CommanderSupplyHeliMission.cs` | 1762 | Cargo helicopter mission behaviour |
| `Supply/CommanderSupplyHeliCatalog.cs` | 749 | Cargo loadouts |
| `Supply/CommanderSupplyHeliUi.cs` | 488 | Supply UI |
| `Supply/CommanderSupplyHeliPatches.cs` | 169 | Supply hooks |
| `Supply/CommanderNavalSupply.cs` | 253 | Naval rearm via UH-90K |
| `Supply/CommanderSamSiteSupply.cs` | 425 | SAM ammunition delivery by aircraft |
| `Supply/CommanderSupplyDemandService.cs` | 258 | Automatic resupply demand for the supply helicopter |
| `Terrain/CommanderTerrainFlightPlanner.cs` | 284 | Helicopter flight planning; only used by the supply helicopter |
| `SamSites/Analysis/CommanderSamSiteAnalyzerService.cs` | ~2600 | D15: SAM sites become produced units; site analysis/assembly is superseded |
| `SamSites/Analysis/CommanderSamSiteAnalyzerUi.cs` | ~500 | Same |
| `SamSites/Construction/CommanderSamSiteConstruction.cs` | ~1700 | Site assembly; keep only the worker/build plumbing if reused for factories (extract first) |
| `SamSites/Construction/CommanderSamSiteLogistics.cs` | ~520 | Helicopter logistics for site ammunition |
| `SamSites/Construction/CommanderSamSiteCoreRegistry.cs` | ~70 | Only referenced by the analyzer |

The aircraft half plus the SAM-site assembly system is the majority of the mod's code, which is why removing it is
the largest simplification in the pivot. D33 settles the scope: delete aggressively, keep only what is provably
reused.

## Rewrite

| Path | From | To |
| --- | --- | --- |
| `Depot/CommanderFactionVehicleService.cs` | Reads/writes `hq.factionFunds` and the shared reserve to price spawns | Becomes the **Commander reserve** and ownership bookkeeping (wallet moves to its own service) |
| `Depot/CommanderSpawnService.cs` | Depot shop: prices a definition, checks faction funds, spawns, charges | **Depot dispenser**: lists reserve contents, decrements the reserve, spawns; keeps rally/queue/detection logic; adds the disband/recycle order |
| `Depot/CommanderDepotUi.cs` | Category browser with prices and FACTION FUNDS header | Reserve list with counts, no prices, disband action |
| `Depot/CommanderFactionVehiclePatches.cs` | Blocks selected categories from base auto-deploy | Blocks base auto-deploy for Commander-controlled depots; adds the `Factory.Produce` interception |
| `Naval/CommanderNavalPurchaseService.cs` | Buys a ship with faction funds and spawns it at a sea lane | **Naval production + launch**: shipyard order, naval reserve, launch at the sea spawn point |
| `Naval/CommanderNavalPurchaseUi.cs` | Purchase list with prices | Shipyard production list + launch order |
| `UI/CommanderOverlayUi.cs` | `FACTION FUNDS`, depot/air/supply/naval tabs | `COMMANDER CASH`, cash-flow feed, reserve/caps summary, construction list, production panel, shipyard panel; air/supply tabs removed |
| `Core/CommanderGameAccess.cs` | `IsCommanderMarkerUnit` includes `Aircraft`; helpers for faction supply | Aircraft excluded from orders (still visible); add wallet/reserve/ownership accessors |
| `Core/CommanderModeController.cs` | Wires 17 services, several of them aircraft based | Wires the reduced service set, the net layer and the economy tick |
| `Core/CommanderSettings.cs` | `Balance.VehicleSpawn`, `Balance.AirCommand`, `Balance.Supply` sections | `Balance.CommanderEconomy`, `Balance.Production`, `Balance.Construction`, `Balance.Caps`; air/supply sections removed |
| `Units/CommanderRadarService.cs` | Includes aircraft radar branches | Ground and naval radars only |
| `Units/CommanderSelectionService.cs` | Selects any tracked unit | Reject aircraft as command targets (visible, not selectable for orders) |
| `Core/CommanderPersistentOperations.cs` | Ticks spawn, supply, air command, SAM services | Ticks the services that remain |

## Add

| Component | Purpose |
| --- | --- |
| `Net/CommanderState.cs` (done, M1) | The single synced snapshot: wallet, reserve, caps, owned units/factories, Commander score, slot owner (D2) |
| `Net/CommanderNet.cs` + `Net/CommanderHandshake.cs` + `Net/CommanderMessages.cs` (done, M1) | Handshake and custom Mirage messages in the `nocampaign` pattern; intents up, snapshot down (D2) |
| `Core/CommanderStateService.cs` (done, M1) | Authoritative state per faction, intents, heartbeat, client copy (D2, D23) |
| `Core/CommanderDebugPatch.cs` (temporary, M1) | F9 claim/release, F10 +1000 cash, corner label; delete with the real UI |
| `Core/CommanderEconomyService.cs` (done, M2) | Wallet, starting grant, periodic payout, transactions (D1, D4, D21) |
| `Core/CommanderKillRewardPatch.cs` (done, M2) | Postfix on `Unit.ReportKilled` redirecting 100% of a kill to the Commander wallet (D5) |
| `Core/CommanderReserveService.cs` (done, M3) | Per-definition reserve counts, one total cap of 20 (D12, D25) |
| `Core/CommanderOwnershipService.cs` (done, M2/M3) | Owned units and buildings by `PersistentID`; tasked mission factories still to come (M5) |
| `Core/CommanderCapService.cs` (done, M3) | The 20 / 150 / 100 checks with UI-ready reasons (D12, D25); the disband slot release comes with M4 |
| `Core/CommanderProductionRules.cs` (done, M3) | Cost and per-category production time for a definition (D7, D32) |
| `Core/CommanderProductionService.cs` (done, M5) | Per-factory single product, charge on completion, pause, completion into the reserve (D7, D10, D32) |
| `Core/CommanderFactoryPatches.cs` (done, M5) | Prefix on `Factory.Produce` for Commander-owned and tasked factories (D39) |
| `Core/CommanderConstructionService.cs` (done, M5 instant; M9 adds the builder and build time) | Placement validity, factory + product order, `Spawner.SpawnBuilding` (D11) |
| `Units/CommanderCarryVisualService.cs` (done, M17) | Keeps a transported trailer/container visible and frozen behind / on its hauler from the synced carry entries (O51, D56) |
| `Core/CommanderDisbandService.cs` (done, M4) | Drive to depot, recycle, 50% of the price paid, cap slot release (D16) |
| `CommanderNavalService` | Mod-owned ship production, naval reserve, sea spawn point launch (D9) |
| `Core/CommanderDepotService.cs` (done, M4) | Reserve -> `VehicleDepot.TrySpawnVehicle`, ownership registration, failed-spawn recovery (D25) |
| `Core/CommanderFactoryCatalog.cs` (done, M5) | Factory prefabs, factory cost, faction product list, nuclear launcher warhead cost (D26, D31) |
| `CommanderPersistence` | Serialize/restore Commander state through the save mod when present, no-op otherwise (D20) |
| `CommanderCashFlowFeed` | The scrolling transaction feed, `MessageFeed`-style (D21) |
| `UI/CommanderHudLayout.cs` + `CommanderTopBar.cs` + `CommanderMinimap.cs` + `CommanderSelectionCard.cs` + `CommanderCommandCard.cs` (done, UI-1; `CommanderMinimap.cs` was deleted in U5, the docked tactical map replaced it) | The docked HUD: fixed layout, info bar with alerts, selection card, contextual command card |
| `UI/CommanderBuildMenu.cs` + `Core/CommanderBuildService.cs` (done, UI-2) | Build sidebar, ghost placement, progress and pause reason on the factory card |

## Keep unchanged

| Path | Why |
| --- | --- |
| `Camera/*` | RTS and follow cameras are unaffected |
| `Units/CommanderMoveService.cs`, `CommanderMarkerService.cs`, `CommanderDestinationFormation.cs`, `CommanderDirectPathService.cs` | Ground/naval movement; reject aircraft targets |
| `Units/CommanderMobileEmplacementService.cs` | Trailer/tractor relocation is ground-only already; becomes the base of ground logistics (D8) |
| `Units/CommanderRepairService.cs`, `CommanderRepairPatches.cs` | Ground repair behaviour |
| `Map/*` | Tactical map and click tracking |
| `SamSites/Construction/CommanderSamSiteService.cs` | Only if the earthworks role (D15) keeps a site service; otherwise delete with the rest of `SamSites/` |
| `Core/CommanderInputController.cs`, `CommanderFeatureGate.cs`, `CommanderPlugin.cs`, `CommanderScheduler.cs`, `CommanderShortcutInput.cs` | Infrastructure |
| `UI/CommanderUiTheme.cs`, `CommanderUiScale.cs` | Theme and scaling |
| `Terrain/CommanderLocalHeightMapBaker.cs`, `CommanderStrategicHeightMap.cs` | Terrain queries for placement and movement |

`Core/CommanderLoadoutUtility.cs` becomes unused once the aircraft features are gone.

## Sequencing

The ordered milestones (M1-M10 with acceptance criteria) are in
[08-implementation-plan.md](08-implementation-plan.md).
