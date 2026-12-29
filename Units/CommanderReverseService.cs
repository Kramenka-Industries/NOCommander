using System.Collections.Generic;
using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// REVERSE (O8, schema `G`, D41): back toward a point keeping the hull facing forward.
///
/// <para>The base game has no reverse steering (M11-H spike: the job never throttles backwards by order, and
/// <c>PathfindingAgent.GetSteerpoint</c> always turns the nose toward the next waypoint), so the unit is stopped
/// where it is and the mod drives its rigidbody itself: the hull turns only as far as it takes to point its tail at
/// the target, and the vehicle backs along its own forward axis at <see cref="ReverseSpeedMetersPerSecond"/>, slowing
/// over the last metres so it stops on the point. The hull never flips round, which is the point of the order.</para>
///
/// <para>Server only, like the order queue that starts it: the queue calls <see cref="Begin"/> when a REVERSE head
/// is applied and <see cref="Stop"/> when that head ends or is replaced. Only the machine simulating the unit
/// (<c>Unit.LocalSim</c>) moves the body.</para>
/// </summary>
internal static class CommanderReverseService
{
    /// <summary>Backing speed: about a third of a tank's forward speed, so a retreat reads as slow and deliberate.</summary>
    private const float ReverseSpeedMetersPerSecond = 10f;

    /// <summary>How fast the reverse speed can change, in m/s².</summary>
    private const float Acceleration = 4f;

    /// <summary>Where the unit stops short of the point: the queue's own arrival tolerance does the rest.</summary>
    private const float StopDistanceMeters = 12f;

    /// <summary>Yaw authority while reversing: the hull turns slowly so the nose stays near its heading.</summary>
    private const float YawGain = 2f;
    private const float MaxYawRateDegrees = 40f;

    /// <summary>How quickly sideways drift from a collision or a slope is bled off, per second.</summary>
    private const float LateralDamping = 4f;

    private sealed class ReverseOrder
    {
        internal uint UnitId;
        internal GlobalPosition Target;
    }

    private static readonly Dictionary<uint, ReverseOrder> orders = new();
    private static readonly List<uint> staleScratch = new();

    internal static int Count => orders.Count;

    internal static bool IsReversing(uint unitId)
    {
        return unitId != 0u && orders.ContainsKey(unitId);
    }

    /// <summary>Starts (or retargets) a reverse drive for one unit. Called when a REVERSE head is handed over.</summary>
    internal static void Begin(Unit unit, GlobalPosition target)
    {
        if (unit == null || unit.disabled || unit.persistentID.Id == 0u)
        {
            return;
        }

        orders[unit.persistentID.Id] = new ReverseOrder { UnitId = unit.persistentID.Id, Target = target };
    }

    /// <summary>Ends a reverse drive: the entry finished, was replaced, was cleared or the unit is gone.</summary>
    internal static void Stop(uint unitId)
    {
        if (unitId != 0u)
        {
            orders.Remove(unitId);
        }
    }

    internal static void ResetSession()
    {
        orders.Clear();
        staleScratch.Clear();
    }

    /// <summary>Server tick, every frame: backs each reversing unit toward its point until it gets there.</summary>
    internal static void Tick()
    {
        if (orders.Count == 0)
        {
            return;
        }

        staleScratch.Clear();
        float deltaTime = Mathf.Max(0.0001f, Time.deltaTime);
        foreach (KeyValuePair<uint, ReverseOrder> pair in orders)
        {
            if (!new PersistentID { Id = pair.Key }.TryGetUnit(out Unit unit)
                || unit == null
                || unit.disabled
                || unit is not GroundVehicle vehicle)
            {
                staleScratch.Add(pair.Key);
                continue;
            }

            if (!Drive(pair.Value, vehicle, deltaTime))
            {
                staleScratch.Add(pair.Key);
            }
        }

        for (int i = 0; i < staleScratch.Count; i++)
        {
            orders.Remove(staleScratch[i]);
        }
    }

    /// <summary>
    /// One frame of the reverse drive. Returns false when the unit is already on the point (the queue's arrival
    /// check then pops the order and calls <see cref="Stop"/>).
    /// </summary>
    private static bool Drive(ReverseOrder order, GroundVehicle vehicle, float deltaTime)
    {
        Vector3 position = vehicle.transform.position;
        Vector3 target = order.Target.ToLocalPosition();
        Vector3 toTarget = target - position;
        toTarget.y = 0f;
        float distance = toTarget.magnitude;
        if (distance <= StopDistanceMeters)
        {
            return false;
        }

        if (!vehicle.LocalSim)
        {
            // Another machine simulates this unit's physics; it drives it there.
            return true;
        }

        Rigidbody? rb = vehicle.rb;
        if (rb == null)
        {
            return false;
        }

        Vector3 forward = vehicle.transform.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.0001f)
        {
            return true;
        }

        forward.Normalize();
        Vector3 back = -forward;
        Vector3 headingToPoint = toTarget / distance;

        // Yaw: turn the hull just enough that its tail points at the point. The angle is measured from "backwards"
        // to the point, so the nose never swings round toward the target the way a forward move would.
        float angle = Vector3.SignedAngle(back, headingToPoint, Vector3.up);
        float yawRate = Mathf.Clamp(angle * YawGain, -MaxYawRateDegrees, MaxYawRateDegrees) * Mathf.Deg2Rad;
        Vector3 angular = rb.angularVelocity;
        rb.angularVelocity = new Vector3(angular.x, yawRate, angular.z);

        // Speed: full reverse speed, easing off over the last metres so it parks on the point.
        float remaining = Mathf.Max(0f, distance - StopDistanceMeters);
        float desired = Mathf.Min(ReverseSpeedMetersPerSecond, Mathf.Sqrt(2f * Acceleration * remaining));
        Vector3 velocity = rb.linearVelocity;
        Vector3 horizontal = new(velocity.x, 0f, velocity.z);
        float current = Vector3.Dot(horizontal, back);
        float next = Mathf.MoveTowards(current, desired, Acceleration * deltaTime);

        // Bleed off any sideways slide so the unit backs straight instead of skating.
        Vector3 lateral = horizontal - back * current;
        lateral *= Mathf.Clamp01(1f - LateralDamping * deltaTime);
        horizontal = back * next + lateral;

        rb.linearVelocity = new Vector3(horizontal.x, velocity.y, horizontal.z);
        return true;
    }
}
