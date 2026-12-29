using System.Collections.Generic;

namespace NuclearOptionCommander;

/// <summary>One line of the Commander reserve: a produced definition waiting there and how many are left.</summary>
internal struct CommanderReserveEntry
{
    /// <summary>Definition key as the game looks units up (<c>IHasJsonKey.JsonKey</c>); never a scene reference.</summary>
    internal string Definition;

    internal int Count;

    /// <summary>Cash actually paid for one of these, so a disband after dispensing refunds half of it (D35).</summary>
    internal float Paid;
}

/// <summary>One unit the Commander paid to produce, carrying the price actually paid so a disband refunds half of it (D35).</summary>
internal struct CommanderOwnedUnitEntry
{
    /// <summary><c>PersistentID.Id</c> of the live unit; the kill-reward hook attributes by this id (D5).</summary>
    internal uint UnitId;

    /// <summary>Definition key (<c>IHasJsonKey.JsonKey</c>) of the unit.</summary>
    internal string Definition;

    /// <summary>The cash actually charged for this unit, multipliers included (D35).</summary>
    internal float Paid;
}

/// <summary>One building the Commander paid for (D25 building cap, D11 factories and future structures).</summary>
internal struct CommanderOwnedBuildingEntry
{
    /// <summary><c>PersistentID.Id</c> of the live building.</summary>
    internal uint BuildingId;

    /// <summary>Definition key (<c>IHasJsonKey.JsonKey</c>) of the building.</summary>
    internal string Definition;

    /// <summary>The cash actually charged for it; a destroyed building never refunds (D16), it is kept for the log.</summary>
    internal float Paid;
}

/// <summary>One factory under Commander control: built by him (D11) or a mission factory he tasked (D10, D27).</summary>
internal struct CommanderFactoryEntry
{
    /// <summary><c>PersistentID.Id</c> of the factory building.</summary>
    internal uint FactoryId;

    /// <summary>Definition key of the single product this factory makes (D7).</summary>
    internal string ProductKey;

    /// <summary>True when the factory belongs to the mission and was tasked, not built (D27).</summary>
    internal bool IsTasked;

    /// <summary>True when production is held: not enough cash, or the reserve is full.</summary>
    internal bool IsPaused;

    /// <summary>Why production is held, for the UI (see <see cref="CommanderFactoryPauseReason"/>).</summary>
    internal byte PauseReason;

    /// <summary>Production progress of the unit in the works, 0..1. Updated every half second while it runs.</summary>
    internal float Progress;
}

/// <summary>
/// One wreck the Commander's builder recycled (M13, D51): the position is a world point, because a base game
/// <c>Wreckage</c> has no network identity. The server adds an entry when the payout happens; every peer uses it to
/// clear its own local wreck copy (the wreckage object is spawned locally on each peer and is not networked).
/// </summary>
internal struct CommanderSalvageEntry
{
    internal uint SalvageId;
    internal float X;
    internal float Y;
    internal float Z;
}

/// <summary>Why a Commander factory is paused. Mirrored on the wire as a byte.</summary>
internal static class CommanderFactoryPauseReason
{
    internal const byte None = 0;
    internal const byte Manual = 1;
    internal const byte NoCash = 2;
    internal const byte ReserveFull = 3;

    internal static string Describe(byte reason)
    {
        switch (reason)
        {
            case Manual:
                return "PAUSED BY YOU";
            case NoCash:
                return "OUT OF CASH";
            case ReserveFull:
                return "RESERVE FULL";
            default:
                return string.Empty;
        }
    }
}

/// <summary>One cash-flow feed line: what happened and how much it moved the wallet (D21).</summary>
internal struct CommanderTransactionEntry
{
    /// <summary>Short label, e.g. <c>income</c>, <c>kill: MBT</c>, <c>start grant</c>.</summary>
    internal string Text;

    /// <summary>Signed amount added to the wallet; negative for a spend.</summary>
    internal float Amount;
}

/// <summary>
/// A paid factory order whose builder is still travelling (UI-3). Mirrored into the synced state so a client can draw
/// the amber footprint, click it to select the order and send the cancel/assign intents.
/// </summary>
internal struct CommanderPendingBuildEntry
{
    /// <summary>Server-assigned order id, unique for the session; the cancel/assign intents name the order by this.</summary>
    internal uint OrderId;

    /// <summary>Definition key of the building that will be raised.</summary>
    internal string BuildingKey;

    /// <summary>Definition key of the vehicle the finished factory will produce; empty for a fortification or supply structure.</summary>
    internal string ProductKey;

    /// <summary>Site ground position in global coordinates and the building's yaw.</summary>
    internal float X;
    internal float Y;
    internal float Z;
    internal float Yaw;

    /// <summary>Cash already paid for the order; a cancel refunds exactly this.</summary>
    internal float Cost;

    /// <summary><c>PersistentID.Id</c> of the builder currently tasked, 0 when none.</summary>
    internal uint BuilderId;

    /// <summary>Build progress 0..1 while the builder is constructing; negative while it is still travelling.</summary>
    internal float Progress;
}

/// <summary>
/// A queued depot dispense: the definition and how many more of it should be dispensed at that depot once the
/// previous spawn has cleared. Mirrored into the synced state so the depot card can show the queue count.
/// </summary>
internal struct CommanderDispenseQueueEntry
{
    /// <summary>Owner unit id of the depot this queue belongs to.</summary>
    internal uint DepotOwnerUnitId;

    /// <summary>Definition key of the reserve unit to dispense.</summary>
    internal string Definition;

    /// <summary>How many more of this definition are queued (at least 1).</summary>
    internal int Count;
}

/// <summary>What a pending removal of a unit is (M11-G, D41): a disband drive or the destroy grace period.</summary>
internal static class CommanderPendingRemovalKind
{
    /// <summary>The unit is driving to a depot to be recycled (D16); another order or a cancel stops it.</summary>
    internal const byte Disband = 1;

    /// <summary>The unit dies when <c>SecondsRemaining</c> runs out unless something cancels it (D41).</summary>
    internal const byte Destroy = 2;
}

/// <summary>
/// A unit that is on its way out but can still be pulled back (M11-G, D41): a disband drive to a depot, or the
/// grace period of an outright destroy. Mirrored into the synced state so the card on host and client shows the
/// same state - `CANCEL` while either runs, and the destroy countdown.
/// </summary>
internal struct CommanderPendingRemovalEntry
{
    /// <summary><c>PersistentID.Id</c> of the unit being removed.</summary>
    internal uint UnitId;

    /// <summary>See <see cref="CommanderPendingRemovalKind"/>.</summary>
    internal byte Kind;

    /// <summary>Grace left to run for <see cref="CommanderPendingRemovalKind.Destroy"/>; 0 for a disband drive.</summary>
    internal float SecondsRemaining;
}

/// <summary>
/// The four flare types (M11-E, O13, schema): fired from buttons under the map, shown as a marker on the map and in
/// the world, with a message and an audio alert for every teammate.
/// </summary>
internal static class CommanderFlareKind
{
    internal const byte Attack = 1;
    internal const byte Defence = 2;
    internal const byte Help = 3;
    internal const byte Message = 4;

    internal static string Describe(byte kind)
    {
        return kind switch
        {
            Attack => "ATTACK",
            Defence => "DEFENCE",
            Help => "HELP",
            Message => "MESSAGE",
            _ => "FLARE",
        };
    }
}

/// <summary>
/// One flare in the synced state (M11-E): its type, the world point it was fired at and its message. The server
/// emits it, every peer draws the marker and plays the alert.
/// </summary>
internal struct CommanderFlareEntry
{
    /// <summary>Monotonic id, so a client shows each flare once.</summary>
    internal uint FlareId;

    /// <summary>See <see cref="CommanderFlareKind"/>.</summary>
    internal byte Kind;

    internal float X;
    internal float Y;
    internal float Z;

    /// <summary>Message carried by the flare (the custom type's text, or the type's own label).</summary>
    internal string Text;
}

/// <summary>Kinds of transient Commander alert carried in the synced state for the HUD and the tactical map.</summary>
internal static class CommanderAlertKind
{
    internal const byte UnderAttack = 1;
    internal const byte UnitLost = 2;
}

/// <summary>
/// One transient alert (under-attack ping or unit-lost message). Alerts are pushed by the server and expire on the
/// client a few seconds after they are first seen, so no time value has to cross the wire.
/// </summary>
internal struct CommanderAlertEntry
{
    /// <summary>Monotonic id for the session; a client shows an alert once when it first sees its id.</summary>
    internal uint AlertId;

    /// <summary>See <see cref="CommanderAlertKind"/>.</summary>
    internal byte Kind;

    /// <summary>World position for map pings; unused for unit-lost text alerts.</summary>
    internal float X;
    internal float Y;
    internal float Z;

    /// <summary>Short label for unit-lost alerts, empty for pings.</summary>
    internal string Text;
}

/// <summary>
/// What a queued order does when the unit reaches it (M11-A, M11-B, D40/U15).
/// </summary>
internal enum CommanderOrderKind : byte
{
    /// <summary>Drive to the point and stop there.</summary>
    Move = 1,

    /// <summary>Attack-move: advance to the point and engage anything spotted; hold position on arrival.</summary>
    Attack = 2,

    /// <summary>Designate an area (point + radius): move into it, hold position and engage.</summary>
    FirePos = 3,

    /// <summary>Road-based move: travel by the road network, restoring the unit's own road setting afterwards.</summary>
    MoveFast = 4,

    /// <summary>Road-based attack-move (M11-H, D41): MOVE FAST's travel with ATTACK's stop-and-engage (O4).</summary>
    FastAttack = 5,

    /// <summary>
    /// Back toward the point keeping the hull forward (M11-H, D41 - schema `G`). The base game has no reverse
    /// steering, so the unit drives there and ends up facing its direction of travel: the documented limitation,
    /// to be lifted when a facing order exists (O8, M11-C).
    /// </summary>
    Reverse = 6,

    /// <summary>
    /// Load a matching payload (M17, O51): <see cref="CommanderOrderQueueEntry.TargetUnitId"/> names the trailer or
    /// container. A hauler out of reach fast-moves to it on the road network, handles it for 10 s and attaches it.
    /// </summary>
    Load = 7,

    /// <summary>
    /// Drive the carried payload to the clicked terrain point and set it down there (M17, O51): the hauler stops
    /// clear of the spot and the 10 s unload puts the payload on it.
    /// </summary>
    Unload = 8,
}

/// <summary>Which attachment a transported payload uses (M17, O51). Mirrored on the wire as a byte.</summary>
internal enum CommanderCarryMode : byte
{
    /// <summary>A listed trailer: brought along behind the tractor on the ground.</summary>
    Trailer = 0,

    /// <summary>A listed container: carried on top of the flatbed.</summary>
    Container = 1,
}

/// <summary>What a hauler is doing with the payload it is tied to (M17, O51): drives the load/unload indicator.</summary>
internal enum CommanderCarryStage : byte
{
    /// <summary>Driving to the payload (an out-of-reach LOAD order).</summary>
    Approaching = 1,

    /// <summary>Standing still while the 10 s load runs.</summary>
    Loading = 2,

    /// <summary>The payload is physically attached (towed behind or carried on top).</summary>
    Carried = 3,

    /// <summary>Standing clear of the drop point while the 10 s unload runs.</summary>
    Unloading = 4,
}

/// <summary>
/// One active payload attachment for the HUD and for every peer's carry visual (M17, O51): the local pointer in
/// this mod keeps the payload visible on its hauler while the synced entry lets a client draw the same indicator
/// and follow the same hauler.
/// </summary>
internal struct CommanderCarryEntry
{
    /// <summary><c>PersistentID.Id</c> of the hauler (tractor or flatbed).</summary>
    internal uint HaulerUnitId;

    /// <summary><c>PersistentID.Id</c> of the attached trailer or container.</summary>
    internal uint PayloadUnitId;

    /// <summary>See <see cref="CommanderCarryMode"/>.</summary>
    internal byte Mode;

    /// <summary>See <see cref="CommanderCarryStage"/>.</summary>
    internal byte Stage;

    /// <summary>0..1 while loading/unloading, otherwise 0.</summary>
    internal float Progress;

    /// <summary>Display name of the payload for the indicator (e.g. "HLT-HEL").</summary>
    internal string PayloadName;
}

/// <summary>
/// One waypoint in a unit's order queue (M11-A, D40/U15). Consecutive entries with the same <see cref="UnitId"/>
/// are that unit's queue in order; the first one for a unit is the order it is executing now.
/// </summary>
internal struct CommanderOrderQueueEntry
{
    /// <summary><c>PersistentID.Id</c> of the unit the order belongs to.</summary>
    internal uint UnitId;

    /// <summary>See <see cref="CommanderOrderKind"/>.</summary>
    internal byte Kind;

    /// <summary>Target point in global coordinates.</summary>
    internal float X;
    internal float Y;
    internal float Z;

    /// <summary>Area radius in metres for <see cref="CommanderOrderKind.FirePos"/>; 0 for a point order.</summary>
    internal float Radius;

    /// <summary>
    /// The hostile unit an "attack this unit" order names (M11-C, O6), 0 for a point order. The order follows that
    /// unit instead of a fixed point and is consumed when it dies.
    /// </summary>
    internal uint TargetUnitId;
}

/// <summary>
/// The Commander's state for one faction: the single synced snapshot the rest of the redesign reads and writes
/// (D2, D23). The server is the only writer; a modded client receives a copy, renders it and sends intents
/// instead of mutating anything (see <see cref="CommanderNet"/> and <see cref="CommanderStateService"/>).
/// Plain data with no Unity types on purpose, and every rule reference is a definition *name*, so the same shape
/// can later be written into a savegame (D20) and the wire format never carries a scene object.
/// </summary>
internal sealed class CommanderState
{
    /// <summary>Wire protocol version. A peer on a different version is ignored instead of misread.</summary>
    // 10: queued orders carry their kind and an area radius (M11-B).
    // 11: pending-destroy entries for the DISBAND/DEL grace period (M11-G) and the new order kinds (M11-H).
    // 12: those entries carry a Kind (disband drive or destroy grace) so the card can show CANCEL for both (M11-G),
    //     and the order kinds FAST ATTACK 5 and REVERSE 6 (M11-H).
    // 13: queued orders carry the target unit id of an "attack this unit" order (M11-C).
    // 14: flares in the snapshot and their intent (M11-E).
    // 15: the rebuild/repair intents (M11-U, M11-V).
    // 16: the salvage intent and the salvaged-wreck entries a client uses to clear its local wreck copy (M13).
    // 17: the LOAD / UNLOAD order kinds and the carried-payload entries (M17, O51).
    internal const byte CurrentProtocol = 17;

    internal const int MaxFactionName = 64;
    internal const int MaxOwnerName = 48;
    internal const int MaxDefinitionName = 96;

    /// <summary>Ceilings on what one snapshot may carry, so a malformed message cannot allocate unbounded lists.</summary>
    internal const int MaxReserveEntries = 64;
    internal const int MaxFactoryEntries = 128;
    internal const int MaxOwnedUnits = 512;
    internal const int MaxOwnedBuildings = 128;
    internal const int MaxTransactions = 8;
    internal const int MaxTransactionTextLength = 64;
    internal const int MaxPendingBuilds = 32;
    internal const int MaxDispenseQueues = 32;
    internal const int MaxAlerts = 8;
    internal const int MaxFlares = 8;
    internal const int MaxFlareTextLength = 64;
    internal const int MaxPendingRemovals = 32;
    internal const int MaxSalvagedWrecks = 16;
    internal const int MaxCarryEntries = 128;
    internal const int MaxAlertTextLength = 64;
    internal const int MaxOrderQueueEntries = 512;
    internal const int MaxOrdersPerUnit = 16;

    /// <summary>Largest area radius a FIRE POS order may carry, in metres.</summary>
    internal const float MaxOrderAreaRadius = 600f;

    /// <summary>Ceiling on the unit-id list one selection-wide intent may carry (the field cap is 150).</summary>
    internal const int MaxSelectionIds = 160;

    /// <summary><c>Player.PlayerIndex</c> of the claimant; 0 means the role is free to be claimed (D23).</summary>
    internal uint OwnerPlayerId;

    /// <summary>Display name of the claimant, for the UI only; never used to identify the owner.</summary>
    internal string OwnerName = string.Empty;

    /// <summary>The Commander's own wallet (D1). Never faction funds, never <c>Player.Allocation</c>.</summary>
    internal float Cash;

    /// <summary>Separate from the player's own score, display only (D18, D38).</summary>
    internal float CommanderScore;

    /// <summary>Units waiting in the reserve against the cap (D12, D25).</summary>
    internal int ReserveTotal;

    /// <summary>Commander-produced units alive on the field against the cap (D25: preset units do not count).</summary>
    internal int ActiveUnitCount;

    /// <summary>Commander-constructed buildings against the cap (D25).</summary>
    internal int BuildingCount;

    /// <summary>Newest cash-flow feed lines, newest first (D21).</summary>
    internal List<CommanderTransactionEntry> Transactions = new();

    /// <summary>Increases on every server-side change; a client drops anything older than what it already has.</summary>
    internal int Revision;

    internal List<CommanderReserveEntry> Reserve = new();

    internal List<CommanderOwnedUnitEntry> OwnedUnits = new();

    /// <summary>Buildings the Commander paid for; the building cap counts exactly this list (D25).</summary>
    internal List<CommanderOwnedBuildingEntry> OwnedBuildings = new();

    /// <summary>Factories the Commander controls, owned or tasked, with their product and pause state (D7, D27).</summary>
    internal List<CommanderFactoryEntry> Factories = new();

    /// <summary>Paid factory orders whose builder is still on the way (UI-3).</summary>
    internal List<CommanderPendingBuildEntry> PendingBuilds = new();

    /// <summary>Queued depot dispenses waiting for the depot's previous spawn to clear.</summary>
    internal List<CommanderDispenseQueueEntry> DispenseQueues = new();

    /// <summary>Newest transient alerts, newest first (under-attack pings and unit-lost messages).</summary>
    internal List<CommanderAlertEntry> Alerts = new();

    /// <summary>Active flares, newest first (M11-E, O13).</summary>
    internal List<CommanderFlareEntry> Flares = new();

    /// <summary>Queued unit orders (M11-A): the plan the player gave, synced so a client draws the same markers.</summary>
    internal List<CommanderOrderQueueEntry> OrderQueues = new();

    /// <summary>Units being disbanded or waiting out a destroy grace period (M11-G, D41).</summary>
    internal List<CommanderPendingRemovalEntry> PendingRemovals = new();

    /// <summary>Newest salvaged-wreck positions, newest first (M13): every peer clears its local wreck copy.</summary>
    internal List<CommanderSalvageEntry> SalvagedWrecks = new();

    /// <summary>Active trailer/container attachments (M17, O51), read by the HUD indicators and carry visuals.</summary>
    internal List<CommanderCarryEntry> Carries = new();

    /// <summary>The active carry of one hauler, if it is loaded, loading or unloading (M17, O51).</summary>
    internal bool TryGetCarryForHauler(uint haulerUnitId, out CommanderCarryEntry carry)
    {
        for (int i = 0; i < Carries.Count; i++)
        {
            if (Carries[i].HaulerUnitId == haulerUnitId)
            {
                carry = Carries[i];
                return true;
            }
        }

        carry = default;
        return false;
    }

    /// <summary>The active carry of one payload, if a hauler has it attached (M17, O51).</summary>
    internal bool TryGetCarryForPayload(uint payloadUnitId, out CommanderCarryEntry carry)
    {
        for (int i = 0; i < Carries.Count; i++)
        {
            if (Carries[i].PayloadUnitId == payloadUnitId)
            {
                carry = Carries[i];
                return true;
            }
        }

        carry = default;
        return false;
    }

    /// <summary>How many orders are queued for one unit (0 when it has none).</summary>
    internal int QueuedOrderCount(uint unitId)
    {
        int count = 0;
        for (int i = 0; i < OrderQueues.Count; i++)
        {
            if (OrderQueues[i].UnitId == unitId)
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>True when a player currently holds the role in this faction (D23).</summary>
    internal bool HasOwner => OwnerPlayerId != 0u;

    /// <summary>True when the local player with the given index is the claimant; 0 is never the local player.</summary>
    internal bool IsOwner(uint playerIndex)
    {
        return playerIndex != 0u && OwnerPlayerId == playerIndex;
    }

    private static bool IsFinite(float value)
    {
        return !float.IsNaN(value) && !float.IsInfinity(value);
    }

    /// <summary>Clamps a text field to what the wire format can carry, so a write can never throw on length.</summary>
    internal static string Clamp(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        return value!.Length <= maxLength ? value! : value!.Substring(0, maxLength);
    }

    /// <summary>Rejects a received snapshot that would corrupt the economy (negative counts, NaN money).</summary>
    internal bool IsSane(out string reason)
    {
        if (float.IsNaN(Cash) || float.IsInfinity(Cash) || Cash < 0f)
        {
            reason = "cash is not a finite non-negative number";
            return false;
        }

        if (float.IsNaN(CommanderScore) || float.IsInfinity(CommanderScore) || CommanderScore < 0f)
        {
            reason = "commander score is not a finite non-negative number";
            return false;
        }

        if (ReserveTotal < 0 || ActiveUnitCount < 0 || BuildingCount < 0)
        {
            reason = "a unit or building count is negative";
            return false;
        }

        for (int i = 0; i < Reserve.Count; i++)
        {
            if (Reserve[i].Count <= 0)
            {
                reason = "a reserve entry has a non-positive count";
                return false;
            }
        }

        if (PendingBuilds.Count > MaxPendingBuilds
            || DispenseQueues.Count > MaxDispenseQueues
            || Alerts.Count > MaxAlerts
            || OrderQueues.Count > MaxOrderQueueEntries
            || PendingRemovals.Count > MaxPendingRemovals
            || Flares.Count > MaxFlares
            || Carries.Count > MaxCarryEntries)
        {
            reason = "a pending-build, dispense-queue, alert, order-queue, pending-removal or carry list exceeds its ceiling";
            return false;
        }

        for (int i = 0; i < Carries.Count; i++)
        {
            CommanderCarryEntry carry = Carries[i];
            if (carry.HaulerUnitId == 0u
                || carry.PayloadUnitId == 0u
                || carry.HaulerUnitId == carry.PayloadUnitId
                || carry.Mode > (byte)CommanderCarryMode.Container
                || carry.Stage < (byte)CommanderCarryStage.Approaching
                || carry.Stage > (byte)CommanderCarryStage.Unloading
                || !IsFinite(carry.Progress) || carry.Progress < 0f || carry.Progress > 1f)
            {
                reason = "a carry entry has no hauler or payload, an unknown mode/stage or a bad progress value";
                return false;
            }
        }

        for (int i = 0; i < Flares.Count; i++)
        {
            CommanderFlareEntry flare = Flares[i];
            if (flare.Kind < CommanderFlareKind.Attack || flare.Kind > CommanderFlareKind.Message
                || !IsFinite(flare.X) || !IsFinite(flare.Y) || !IsFinite(flare.Z))
            {
                reason = "a flare entry has an unknown kind or a non-finite position";
                return false;
            }
        }

        for (int i = 0; i < PendingRemovals.Count; i++)
        {
            CommanderPendingRemovalEntry removal = PendingRemovals[i];
            if (removal.UnitId == 0u
                || (removal.Kind != CommanderPendingRemovalKind.Disband && removal.Kind != CommanderPendingRemovalKind.Destroy)
                || !IsFinite(removal.SecondsRemaining) || removal.SecondsRemaining < 0f)
            {
                reason = "a pending-removal entry has no unit, an unknown kind or a bad grace countdown";
                return false;
            }
        }

        for (int i = 0; i < OrderQueues.Count; i++)
        {
            CommanderOrderQueueEntry order = OrderQueues[i];
            if (order.UnitId == 0u
                || !IsFinite(order.X) || !IsFinite(order.Y) || !IsFinite(order.Z)
                || !IsFinite(order.Radius) || order.Radius < 0f
                || (order.TargetUnitId != 0u && order.TargetUnitId == order.UnitId))
            {
                reason = "an order-queue entry has no unit, a non-finite position, a bad radius or a bad target";
                return false;
            }
        }

        for (int i = 0; i < DispenseQueues.Count; i++)
        {
            if (DispenseQueues[i].Count <= 0)
            {
                reason = "a dispense-queue entry has a non-positive count";
                return false;
            }
        }

        reason = string.Empty;
        return true;
    }

    /// <summary>Pushes a feed line, keeping only the newest <see cref="MaxTransactions"/> lines (D21).</summary>
    internal void AddTransaction(float amount, string? text)
    {
        Transactions.Insert(0, new CommanderTransactionEntry
        {
            Text = Clamp(text, MaxTransactionTextLength),
            Amount = amount,
        });

        if (Transactions.Count > MaxTransactions)
        {
            Transactions.RemoveRange(MaxTransactions, Transactions.Count - MaxTransactions);
        }
    }

    /// <summary>Pushes a flare, keeping only the newest <see cref="MaxFlares"/> entries (M11-E).</summary>
    internal void AddFlare(CommanderFlareEntry flare)
    {
        Flares.Insert(0, flare);
        if (Flares.Count > MaxFlares)
        {
            Flares.RemoveRange(MaxFlares, Flares.Count - MaxFlares);
        }
    }

    /// <summary>Pushes a transient alert, keeping only the newest <see cref="MaxAlerts"/> entries.</summary>
    internal void AddAlert(CommanderAlertEntry alert)
    {
        Alerts.Insert(0, alert);
        if (Alerts.Count > MaxAlerts)
        {
            Alerts.RemoveRange(MaxAlerts, Alerts.Count - MaxAlerts);
        }
    }
}
