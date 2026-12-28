using System.Collections.Generic;
using Mirage;
using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// Turns factories into units for the Commander reserve (D7, D10, D27, D32). Two kinds of factory are controlled:
/// <list type="bullet">
/// <item><b>owned</b> - a building the Commander constructed (M5, D11);</item>
/// <item><b>tasked</b> - a mission factory the Commander took over; its output is diverted to the Commander's own
/// reserve while tasked, it cannot produce for the faction at the same time, and releasing it hands it back to the
/// base game's faction supply (D10, D27).</item>
/// </list>
/// A factory has exactly one product, like the base game's <c>productionUnit</c> field (D7). Production is
/// continuous on the per-category interval from <see cref="CommanderProductionRules"/> (D32); the price is charged
/// when a unit completes, and the unit enters the reserve carrying that price so a later disband refunds half of it
/// (D35). If the Commander cannot pay or the reserve is full, production pauses instead of producing for free.
/// The base <see cref="Factory.Produce"/> call is intercepted for these factories (<see cref="CommanderFactoryPatches"/>)
/// so nothing reaches the shared faction supply (D39); the base syncvars are still written so the game's own
/// progress bar and factory label show the right thing.
/// Server only.
/// </summary>
internal static class CommanderProductionService
{
    private const float TickIntervalSeconds = 0.25f;

    private sealed class Order
    {
        internal FactionHQ? Hq;
        internal uint FactoryId;
        internal string ProductKey = string.Empty;
        internal UnitDefinition? Product;
        internal float Seconds;
        internal float Elapsed;
        internal bool Tasked;
        internal bool Paused;

        /// <summary>Held by the player through the command card, so a full wallet or empty reserve cannot resume it.</summary>
        internal bool ManualPause;
        internal float RestoreInterval;

        /// <summary>Why the order is paused, for the UI (<see cref="CommanderFactoryPauseReason"/>).</summary>
        internal byte PauseReason;
    }

    private static readonly Dictionary<uint, Order> orders = new();
    private static readonly List<uint> scratch = new();
    private static float nextTickAt;
    private static float lastTickAt;
    private static float nextProgressPublishAt;
    private static float statusUntil;
    private static string statusText = string.Empty;

    internal static string StatusText => Time.unscaledTime <= statusUntil ? statusText : string.Empty;

    internal static bool IsControlled(uint factoryId)
    {
        return factoryId != 0u && orders.ContainsKey(factoryId);
    }


    internal static bool IsTasked(uint factoryId)
    {
        return orders.TryGetValue(factoryId, out Order? order) && order.Tasked;
    }

    /// <summary>Server: start production on a factory the Commander just built (D7, D32).</summary>
    internal static bool TryStartOwned(FactionHQ hq, Unit factoryUnit, string productKey, out string error)
    {
        if (hq == null || factoryUnit == null || factoryUnit.disabled)
        {
            error = "That factory is not available.";
            return false;
        }

        if (!CommanderGameAccess.TryResolveProducibleDefinition(productKey, out UnitDefinition product))
        {
            error = "Unknown product.";
            return false;
        }

        Factory? factory = factoryUnit.GetComponent<Factory>();
        if (factory == null)
        {
            error = "That building is not a factory.";
            return false;
        }

        var order = new Order
        {
            Hq = hq,
            FactoryId = factoryUnit.persistentID.Id,
            ProductKey = productKey,
            Product = product,
            Seconds = CommanderProductionRules.GetSeconds(product),
            Tasked = false,
        };

        orders[order.FactoryId] = order;
        ApplyToFactory(factory, order, resetProgress: true);
        Publish(hq);
        error = string.Empty;
        return true;
    }

    /// <summary>
    /// Server: take over a mission factory (D10, D27). Its current product becomes the Commander's product, its
    /// output is paid for by the Commander and lands in the Commander reserve, and the faction gets nothing from it
    /// while it is tasked. A factory that makes aircraft or warheads cannot be tasked (D17).
    /// </summary>
    internal static bool TryTask(FactionHQ hq, Factory factory, out string error)
    {
        if (hq == null || factory == null || factory.attachedUnit == null)
        {
            error = "That factory is not available.";
            return false;
        }

        Unit unit = factory.attachedUnit;
        uint factoryId = unit.persistentID.Id;
        if (orders.ContainsKey(factoryId))
        {
            error = "That factory is already yours.";
            return false;
        }

        if (!CommanderGameAccess.IsFriendlyUnit(unit, hq))
        {
            error = "That factory is not friendly.";
            return false;
        }

        if (factory.factoryType != Factory.FactoryType.Vehicles || factory.productionUnit is not VehicleDefinition product)
        {
            error = "Only a factory that builds ground vehicles can be tasked.";
            return false;
        }

        string productKey = CommanderGameAccess.GetDefinitionKey(product);
        if (productKey.Length == 0)
        {
            error = "That factory has no product set.";
            return false;
        }

        var order = new Order
        {
            Hq = hq,
            FactoryId = factoryId,
            ProductKey = productKey,
            Product = product,
            Seconds = CommanderProductionRules.GetSeconds(product),
            Tasked = true,
            RestoreInterval = factory.productionInterval,
        };

        orders[factoryId] = order;
        ApplyToFactory(factory, order, resetProgress: true);
        Publish(hq);
        error = string.Empty;
        return true;
    }

    /// <summary>Server: hand a tasked factory back to the base game's faction supply (D27).</summary>
    internal static bool TryRelease(FactionHQ hq, uint factoryId, out string error)
    {
        if (!orders.TryGetValue(factoryId, out Order? order) || order.Hq == null || !ReferenceEquals(order.Hq, hq))
        {
            error = "That factory is not tasked to you.";
            return false;
        }

        if (!order.Tasked)
        {
            error = "A factory you built cannot be released.";
            return false;
        }

        if (new PersistentID { Id = factoryId }.TryGetUnit(out Unit unit) && unit != null)
        {
            Factory? factory = unit.GetComponent<Factory>();
            if (factory != null && order.RestoreInterval > 0f)
            {
                factory.NetworkproductionInterval = order.RestoreInterval;
            }
        }

        orders.Remove(factoryId);
        Publish(hq);
        error = string.Empty;
        return true;
    }

    /// <summary>Drops a factory from the registry (its building was destroyed or removed).</summary>
    internal static void Forget(FactionHQ hq, uint factoryId)
    {
        if (orders.Remove(factoryId))
        {
            Publish(hq);
        }
    }

    /// <summary>Server tick: advances every controlled factory and completes units into the reserve.</summary>
    internal static void Tick()
    {
        if (orders.Count == 0 || Time.unscaledTime < nextTickAt)
        {
            return;
        }

        float now = Time.unscaledTime;
        float delta = lastTickAt > 0f ? now - lastTickAt : TickIntervalSeconds;
        delta = Mathf.Clamp(delta, 0.01f, 1f);
        lastTickAt = now;
        nextTickAt = now + TickIntervalSeconds;

        scratch.Clear();
        scratch.AddRange(orders.Keys);
        for (int i = 0; i < scratch.Count; i++)
        {
            uint factoryId = scratch[i];
            if (!orders.TryGetValue(factoryId, out Order order))
            {
                continue;
            }

            if (order.Hq == null || order.Hq.faction == null)
            {
                orders.Remove(factoryId);
                continue;
            }

            if (!new PersistentID { Id = factoryId }.TryGetUnit(out Unit unit) || unit == null || unit.disabled)
            {
                // The factory was destroyed: the in-progress unit is lost and nothing is refunded (D16).
                orders.Remove(factoryId);
                Publish(order.Hq);
                continue;
            }

            Advance(order, delta);
        }

        if (Time.unscaledTime >= nextProgressPublishAt)
        {
            nextProgressPublishAt = Time.unscaledTime + 0.5f;
            for (int i = 0; i < scratch.Count; i++)
            {
                if (orders.TryGetValue(scratch[i], out Order order))
                {
                    Publish(order.Hq);
                }
            }
        }
    }

    /// <summary>Forgets every factory; used on session reset.</summary>
    internal static void ResetSession()
    {
        orders.Clear();
        scratch.Clear();
        nextTickAt = 0f;
        lastTickAt = 0f;
        statusUntil = 0f;
        statusText = string.Empty;
    }

    internal static void SetStatus(string? text)
    {
        statusText = text ?? string.Empty;
        statusUntil = Time.unscaledTime + 4f;
    }

    private static void Advance(Order order, float delta)
    {
        if (order.Product == null || order.ManualPause)
        {
            return;
        }

        order.Elapsed = Mathf.Min(order.Elapsed + delta, order.Seconds);
        if (order.Elapsed < order.Seconds)
        {
            return;
        }

        if (!CommanderStateService.TryGetState(order.Hq!, out CommanderState state))
        {
            return;
        }

        if (!CommanderCapService.CanAddToReserve(state, 1, out string reserveError))
        {
            Pause(order, reserveError, CommanderFactoryPauseReason.ReserveFull);
            return;
        }

        float cost = CommanderProductionRules.GetCost(order.Product);
        string label = CommanderGameAccess.GetUnitDefinitionLabel(order.Product);
        if (!CommanderEconomyService.TrySpend(order.Hq!, state, cost, $"production: {label}", out string spendError))
        {
            Pause(order, spendError, CommanderFactoryPauseReason.NoCash);
            return;
        }

        if (!CommanderReserveService.TryAdd(order.Hq!, state, order.ProductKey, 1, cost, out reserveError))
        {
            // Should not happen (the cap was checked), but never let a failed add eat the money.
            CommanderEconomyService.Credit(order.Hq!, state, cost, $"refund: {label}");
            Pause(order, reserveError, CommanderFactoryPauseReason.ReserveFull);
            return;
        }

        order.Elapsed = 0f;
        if (order.Paused)
        {
            order.Paused = false;
            order.PauseReason = CommanderFactoryPauseReason.None;
            Publish(order.Hq);
        }

        if (new PersistentID { Id = order.FactoryId }.TryGetUnit(out Unit unit) && unit != null)
        {
            Factory? factory = unit.GetComponent<Factory>();
            if (factory != null)
            {
                factory.NetworklastProductionTime = CurrentMissionTime();
            }
        }

        SetStatus($"{label} ready in reserve.");
    }

    /// <summary>Server: hold or release a Commander factory by hand (command card).</summary>
    internal static bool SetPaused(FactionHQ hq, uint factoryId, bool paused, out string error)
    {
        if (hq == null || !orders.TryGetValue(factoryId, out Order order) || !ReferenceEquals(order.Hq, hq))
        {
            error = "That factory is not yours.";
            return false;
        }

        if (order.Tasked)
        {
            error = "A tasked factory cannot be paused.";
            return false;
        }

        order.ManualPause = paused;
        order.PauseReason = paused ? CommanderFactoryPauseReason.Manual : CommanderFactoryPauseReason.None;
        if (!paused)
        {
            order.Paused = false;
            order.Elapsed = 0f;
        }

        Publish(hq);
        error = string.Empty;
        return true;
    }

    internal static bool TryGetOrder(FactionHQ? hq, uint factoryId, out string productKey, out bool paused, out bool tasked)
    {
        productKey = string.Empty;
        paused = false;
        tasked = false;
        if (hq == null || !orders.TryGetValue(factoryId, out Order order) || !ReferenceEquals(order.Hq, hq))
        {
            return false;
        }

        productKey = order.ProductKey;
        paused = order.ManualPause || order.Paused;
        tasked = order.Tasked;
        return true;
    }

    private static void Pause(Order order, string reason, byte pauseReason)
    {
        if (order.Paused)
        {
            return;
        }

        order.Paused = true;
        order.PauseReason = pauseReason;
        order.Elapsed = order.Seconds;
        Publish(order.Hq);
        SetStatus(reason);
    }

    private static void ApplyToFactory(Factory factory, Order order, bool resetProgress)
    {
        if (order.Product != null)
        {
            factory.NetworkproductionUnit = order.Product;
        }

        factory.NetworkproductionInterval = order.Seconds;
        if (resetProgress)
        {
            factory.NetworklastProductionTime = CurrentMissionTime();
        }
    }

    private static float CurrentMissionTime()
    {
        MissionManager? manager = NetworkSceneSingleton<MissionManager>.i;
        return manager != null ? manager.MissionTime : 0f;
    }

    /// <summary>Mirrors the registry into the synced state so a client can show which factories are the Commander's.</summary>
    private static void Publish(FactionHQ? hq)
    {
        if (hq == null || !CommanderStateService.TryGetState(hq, out CommanderState state))
        {
            return;
        }

        state.Factories.Clear();
        foreach (KeyValuePair<uint, Order> entry in orders)
        {
            Order order = entry.Value;
            if (!ReferenceEquals(order.Hq, hq))
            {
                continue;
            }

            state.Factories.Add(new CommanderFactoryEntry
            {
                FactoryId = order.FactoryId,
                ProductKey = order.ProductKey,
                IsTasked = order.Tasked,
                IsPaused = order.Paused || order.ManualPause,
                PauseReason = order.ManualPause ? CommanderFactoryPauseReason.Manual : order.PauseReason,
                Progress = order.Seconds > 0f ? Mathf.Clamp01(order.Elapsed / order.Seconds) : 0f,
            });
        }

        state.Revision++;
        CommanderStateService.NotifyChanged(hq);
    }
}
