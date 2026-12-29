using System.Collections.Generic;
using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// Set facing (M11-C, schema right-drag, O11/right-drag): units pivot in place to a compass heading. The base game
/// has no facing order (M11-H spike: <c>UnitCommand.SetDestination</c> carries a point and a <c>playerCommand</c>
/// flag only, and the steering always aims the nose at the next waypoint), so the mod turns the hull itself: the
/// rigidbody's yaw is driven to the heading and stopped on it, exactly the way <see cref="CommanderReverseService"/>
/// turns a hull for the retreat.
///
/// <para>Server only, driven from the server tick on the machine simulating the unit (<c>Unit.LocalSim</c>). The
/// heading is stored as a world yaw in degrees; a unit that is driving keeps driving, the turn is applied on top
/// of its own steering until it has come round.</para>
/// </summary>
internal static class CommanderFacingService
{
    /// <summary>Yaw response: proportional to the remaining angle, capped so a big turn is brisk but readable.</summary>
    private const float YawGain = 3f;
    private const float MaxYawRateDegrees = 90f;

    /// <summary>How close to the ordered heading counts as facing it.</summary>
    private const float AlignedDegrees = 3f;

    private static readonly Dictionary<uint, float> headings = new();
    private static readonly List<uint> staleScratch = new();

    internal static int Count => headings.Count;

    internal static bool IsFacing(uint unitId)
    {
        return unitId != 0u && headings.ContainsKey(unitId);
    }

    /// <summary>Starts (or retargets) a pivot to a world heading, in degrees (0 = north, clockwise).</summary>
    internal static void Begin(Unit unit, float headingDegrees)
    {
        if (unit == null || unit.disabled || unit.persistentID.Id == 0u)
        {
            return;
        }

        headings[unit.persistentID.Id] = Mathf.Repeat(headingDegrees, 360f);
    }

    internal static void Stop(uint unitId)
    {
        if (unitId != 0u)
        {
            headings.Remove(unitId);
        }
    }

    internal static void ResetSession()
    {
        headings.Clear();
        staleScratch.Clear();
    }

    /// <summary>Server tick, every frame: turns each facing unit toward its heading and drops it on arrival.</summary>
    internal static void Tick()
    {
        if (headings.Count == 0)
        {
            return;
        }

        staleScratch.Clear();
        float deltaTime = Mathf.Max(0.0001f, Time.deltaTime);
        foreach (KeyValuePair<uint, float> pair in headings)
        {
            if (!new PersistentID { Id = pair.Key }.TryGetUnit(out Unit unit)
                || unit == null
                || unit.disabled
                || unit is not GroundVehicle vehicle)
            {
                staleScratch.Add(pair.Key);
                continue;
            }

            if (Turn(vehicle, pair.Value, deltaTime))
            {
                staleScratch.Add(pair.Key);
            }
        }

        for (int i = 0; i < staleScratch.Count; i++)
        {
            headings.Remove(staleScratch[i]);
        }
    }

    /// <summary>One frame of the pivot. Returns true when the unit has come round (the entry is dropped).</summary>
    private static bool Turn(GroundVehicle vehicle, float headingDegrees, float deltaTime)
    {
        Vector3 forward = vehicle.transform.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.0001f)
        {
            return true;
        }

        float current = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
        float remaining = Mathf.DeltaAngle(current, headingDegrees);
        if (Mathf.Abs(remaining) <= AlignedDegrees)
        {
            if (vehicle.LocalSim && vehicle.rb != null)
            {
                Vector3 angular = vehicle.rb.angularVelocity;
                vehicle.rb.angularVelocity = new Vector3(angular.x, 0f, angular.z);
            }

            return true;
        }

        if (!vehicle.LocalSim || vehicle.rb == null)
        {
            // Another machine simulates this hull; it turns it.
            return true;
        }

        float yawRate = Mathf.Clamp(remaining * YawGain, -MaxYawRateDegrees, MaxYawRateDegrees) * Mathf.Deg2Rad;
        Vector3 velocity = vehicle.rb.angularVelocity;
        vehicle.rb.angularVelocity = new Vector3(velocity.x, yawRate, velocity.z);
        return false;
    }
}
