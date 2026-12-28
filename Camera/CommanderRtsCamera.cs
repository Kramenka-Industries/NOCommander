using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// Shared geometry for the fixed-perspective RTS camera (UI-4): the camera keeps a fixed pitch, pans across the
/// ground, zooms along the ray to the ground point under the cursor, and rotates around the ground point in the
/// middle of the screen. Used by the input patch, the top-down snap and the centre action so all three agree.
/// </summary>
internal static class CommanderRtsCamera
{
    internal const float FixedPitchDegrees = 62f;
    internal const float DefaultAltitudeMeters = 1400f;
    internal const float MinGroundClearanceMeters = 30f;

    internal static bool TryGetGroundPoint(Camera? camera, Vector3 screenPoint, out Vector3 point, out float distance)
    {
        point = default;
        distance = 0f;
        if (camera == null)
        {
            return false;
        }

        return TryGetGroundPoint(camera.ScreenPointToRay(screenPoint), out point, out distance);
    }

    internal static bool TryGetGroundPoint(Ray ray, out Vector3 point, out float distance)
    {
        point = default;
        distance = 0f;
        if (Physics.Raycast(ray, out RaycastHit hit, 500000f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
        {
            point = hit.point;
            distance = hit.distance;
            return true;
        }

        if (Datum.WaterPlane().Raycast(ray, out float waterDistance) && waterDistance > 0f && waterDistance < 500000f)
        {
            point = ray.GetPoint(waterDistance);
            distance = waterDistance;
            return true;
        }

        return false;
    }

    /// <summary>Distance from the camera to the ground under the middle of the screen; drives pan and zoom scale.</summary>
    internal static float GetViewDistance(Camera? camera, Vector3 fallbackPosition, Vector3 fallbackForward)
    {
        if (camera != null
            && TryGetGroundPoint(camera, new Vector3(Screen.width * 0.5f, Screen.height * 0.5f), out _, out float distance)
            && distance > 1f)
        {
            return distance;
        }

        if (Physics.Raycast(new Ray(fallbackPosition, fallbackForward), out RaycastHit hit, 500000f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
        {
            return Mathf.Max(50f, hit.distance);
        }

        return Mathf.Max(100f, fallbackPosition.y);
    }

    internal static float GetGroundHeightBelow(Vector3 position, float fallbackY)
    {
        Ray down = new(new Vector3(position.x, position.y + 200f, position.z), Vector3.down);
        if (Physics.Raycast(down, out RaycastHit hit, 20000f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
        {
            return hit.point.y;
        }

        return fallbackY;
    }
}
