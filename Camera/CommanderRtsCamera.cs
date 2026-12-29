using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// Shared geometry for the perspective RTS camera (UI-4, M11-W): the camera pans across the ground, zooms along the
/// ray to the ground point under the cursor, rotates around the ground point in the middle of the screen and tilts
/// between <see cref="MinPitchDegrees"/> and the birds-eye view. Used by the input patch, the top-down snap and the
/// centre action so all of them agree.
/// </summary>
internal static class CommanderRtsCamera
{
    /// <summary>
    /// The standard command perspective and the two ends of the tilt control (M11-W, D50). The standard view is
    /// steep - 78 degrees, closer to the birds-eye view than to a horizon view - so the battlefield reads as a map
    /// by default (owner request after the M11-W play-test: "make the camera more top down, meaning a higher
    /// angle"); the tilt control still goes down to 20 degrees for a flatter look.
    /// </summary>
    internal const float FixedPitchDegrees = 78f;
    internal const float MinPitchDegrees = 20f;

    /// <summary>The steepest tilt the wheel modifier reaches (just short of vertical).</summary>
    internal const float BirdsEyePitchDegrees = 89f;

    /// <summary>
    /// The heading a view reset returns to (north-up), the "default pan" beside <see cref="FixedPitchDegrees"/>
    /// (owner report after the M12-B play-test: a double middle click must reset pan and rotation to default).
    /// </summary>
    internal const float DefaultYawDegrees = 0f;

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
