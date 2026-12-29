namespace NuclearOptionCommander;

/// <summary>
/// Sent by a modded client to a modded server to say it can read Commander state. The server never sends a
/// snapshot to a peer that has not said this: Mirage charges error points for a message id a peer has no handler
/// for and disconnects the player when that bucket runs dry (see <see cref="CommanderHandshake"/>).
/// </summary>
internal struct CommanderHelloMessage
{
    internal byte Protocol;
}

/// <summary>
/// What a client may ask the server to do. Intents carry no faction: the server derives it from the sending
/// connection's player, so a client cannot address another faction's state.
/// </summary>
internal enum CommanderIntentKind : byte
{
    /// <summary>Take the Commander role for the sender's faction if it is free (D23).</summary>
    Claim = 1,

    /// <summary>Give up the role the sender holds; the faction keeps its wallet and reserve (D23).</summary>
    Release = 2,

    /// <summary>Temporary M1 debug: add <see cref="CommanderIntentMessage.Amount"/> to the wallet.</summary>
    DebugAddCash = 3,

    /// <summary>Temporary M3 debug: put one of a definition into the reserve, subject to the reserve cap.</summary>
    DebugAddReserve = 4,

    /// <summary>Temporary M3 debug: take one unit back out of the reserve.</summary>
    DebugTakeReserve = 5,

    /// <summary>Dispense one reserve unit at a friendly depot (D25: a depot only takes from the reserve).</summary>
    Dispense = 6,

    /// <summary>Send one Commander-owned unit back to the nearest friendly depot to be recycled for half its price (D16).</summary>
    Disband = 7,

    /// <summary>Construct a factory and start it on one product (D11, D7).</summary>
    BuildFactory = 8,

    /// <summary>Take over a mission factory so its output goes to the Commander reserve (D10, D27).</summary>
    TaskFactory = 9,

    /// <summary>Hand a tasked mission factory back to the base game's faction supply (D27).</summary>
    ReleaseFactory = 10,

    /// <summary>Hold or release a Commander factory by hand (command card). Amount 0 = resume, 1 = pause.</summary>
    PauseFactory = 11,

    /// <summary>Cancel a pending factory order and refund its full cost (planned-build card, UI-3).</summary>
    CancelBuildOrder = 12,

    /// <summary>Send a builder to a pending factory order; UnitId names the order, TargetId the builder (0 = closest).</summary>
    AssignBuilderToOrder = 13,

    /// <summary>Dispense one reserve unit at the nearest friendly depot and drive it to the clicked point (UI-3).</summary>
    QuickReinforce = 14,

    /// <summary>Clear the queued dispenses of one definition at a depot; Text names the unit, UnitId the depot.</summary>
    ClearDispenseQueue = 15,

    /// <summary>Launch one ship from the naval reserve at a water rally point (M7); Text names the ship, X/Y/Z the rally.</summary>
    LaunchShip = 16,

    /// <summary>
    /// Queue an order for a whole selection (M11-A, M11-B, D40): UnitIds names the units, X/Y/Z the clicked point,
    /// OrderKind the kind of order, Amount the area radius for FIRE POS, and <c>Flags</c> says whether it is
    /// appended behind the current orders (Shift) or replaces them.
    /// </summary>
    QueueOrder = 17,

    /// <summary>Cancel every current and queued order of the listed units (M11-A, STOP): UnitIds names them.</summary>
    ClearOrders = 18,

    /// <summary>Destroy one Commander-owned unit outright after the grace period (M11-G, D41): UnitId names it.</summary>
    DestroyUnit = 19,

    /// <summary>Cancel a pending destruction (M11-G, D41): UnitId names the unit.</summary>
    CancelDestroy = 20,

    /// <summary>Pull a unit back out of its disband drive (M11-G, D41): UnitId names the unit.</summary>
    CancelDisband = 21,

    /// <summary>Pivot the listed units to a compass heading (M11-C, right-drag facing): UnitIds, Amount = yaw degrees.</summary>
    FaceUnits = 22,

    /// <summary>
    /// Fire a flare (M11-E, O13): <c>OrderKind</c> is the <see cref="CommanderFlareKind"/>, the position is where it
    /// goes and <c>Text</c> is its message.
    /// </summary>
    Flare = 23,

    /// <summary>
    /// Rebuild a destroyed Commander building on the spot the ruin sits on (M11-U): Text is the building key,
    /// Text2 its factory product, X/Y/Z the ruin's position, Yaw its yaw and TargetId the builder that takes the
    /// order (0 = closest free one). Charged like any other build order.
    /// </summary>
    RebuildStructure = 24,

    /// <summary>
    /// Order a builder to repair one damaged friendly structure (M11-V): UnitId names the builder, TargetId the
    /// structure.
    /// </summary>
    RepairUnit = 25,

    /// <summary>
    /// Order a builder to recycle a wreck (M13, D51): UnitId names the builder, X/Y/Z the clicked wreck's world
    /// position (the server matches its own wreck nearest to it - a `Wreckage` has no network id).
    /// </summary>
    SalvageWreck = 26,
}

/// <summary>Bit flags carried by <see cref="CommanderIntentMessage.Flags"/>.</summary>
internal static class CommanderIntentFlags
{
    /// <summary>QueueOrder: append behind the current orders instead of replacing them (Shift held).</summary>
    internal const byte Append = 1;

    /// <summary>QueueOrder: X/Y/Z is a ground point, so ground vehicles take it.</summary>
    internal const byte Ground = 2;

    /// <summary>QueueOrder: X2/Y2/Z2 is a water point, so ships take it.</summary>
    internal const byte Water = 4;
}

internal struct CommanderIntentMessage
{
    internal byte Protocol;

    internal byte Kind;

    internal float Amount;

    /// <summary>Definition key for an intent that names a unit type (dispense); empty otherwise.</summary>
    internal string Text;

    /// <summary>Second key: the product for a build order (D7); empty otherwise.</summary>
    internal string Text2;

    /// <summary>Unit id for an intent that names a live unit or building (disband, task, release); order id for cancel/assign.</summary>
    internal uint UnitId;

    /// <summary>Second id: the chosen builder for <c>AssignBuilderToOrder</c> (0 = closest); 0 otherwise.</summary>
    internal uint TargetId;

    /// <summary>Build position (global coordinates) and yaw for an intent that places a building (D11).</summary>
    internal float X;
    internal float Y;
    internal float Z;
    internal float Yaw;

    /// <summary>Second point: the water destination of a move order (a click over sea hits both a seabed and the water plane).</summary>
    internal float X2;
    internal float Y2;
    internal float Z2;

    /// <summary>
    /// QueueOrder: the <see cref="CommanderOrderKind"/> of the order (M11-B). Flare: the
    /// <see cref="CommanderFlareKind"/> (M11-E). 0 for every other intent.
    /// </summary>
    internal byte OrderKind;

    /// <summary>Selection-wide intents (M11-A): the unit ids the order applies to. Empty for every other intent.</summary>
    internal uint[] UnitIds;

    /// <summary>See <see cref="CommanderIntentFlags"/>; 0 when the intent carries no flags.</summary>
    internal byte Flags;
}

/// <summary>
/// One faction's complete Commander state. A full snapshot is a few hundred bytes at the caps in
/// <see cref="CommanderState"/>, so the design sends a whole snapshot rather than deltas until profiling says
/// otherwise (see docs/08-implementation-plan.md, M1).
/// </summary>
internal struct CommanderSnapshotMessage
{
    internal byte Protocol;

    /// <summary>Faction the state belongs to; the client keys its copy by this name.</summary>
    internal string Faction;

    internal CommanderState? State;
}
