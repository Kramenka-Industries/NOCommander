using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace NuclearOptionCommander;

internal sealed class CommanderCameraController
{
    /// <summary>Height above the ground the RTS view starts at; the player pans and zooms from there (UI-4).</summary>
    private const float TopDownAltitudeMeters = CommanderRtsCamera.DefaultAltitudeMeters;

    private static readonly FieldInfo? FreeCameraPanField = AccessTools.Field(typeof(CameraFreeState), "panView");
    private static readonly FieldInfo? FreeCameraTiltField = AccessTools.Field(typeof(CameraFreeState), "tiltView");

    private CameraBaseState? previousState;
    private CameraStateManager? activeManager;
    private bool active;

    internal static bool CustomInputActive { get; private set; }

    internal bool TryActivate()
    {
        CameraStateManager? cameraManager = SceneSingleton<CameraStateManager>.i;
        if (cameraManager == null || cameraManager.freeState == null)
        {
            return false;
        }

        activeManager = cameraManager;
        previousState = cameraManager.currentState;
        if (cameraManager.currentState != cameraManager.freeState)
        {
            cameraManager.SwitchState(cameraManager.freeState);
        }

        active = true;
        CommanderFreeCameraInputPatch.ResetCustomMotion();
        CustomInputActive = true;
        return true;
    }

    /// <summary>
    /// Snaps the free camera to a top-down RTS view (U11): steep pitch, a fixed altitude, and the ground point the
    /// camera was looking at kept in the middle of the screen. The free state's own pan/tilt fields are written as
    /// well as the transform, because the camera input patch reads those fields on the next frame.
    /// </summary>
    internal void SnapToTopDown()
    {
        CameraStateManager? cameraManager = SceneSingleton<CameraStateManager>.i;
        if (cameraManager == null)
        {
            return;
        }

        Transform cameraTransform = cameraManager.transform;
        Vector3 origin = cameraTransform.position;

        // The ground point the player was looking down at, or the camera's own column when nothing is under it.
        Vector3 ground = origin;
        if (Physics.Linecast(origin + Vector3.up * 50f, origin - Vector3.up * 5000f, out RaycastHit hit, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore)
            || Physics.Raycast(origin, cameraTransform.forward, out hit, 40000f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
        {
            ground = hit.point;
        }

        ApplyTopDownView(cameraManager, ground, cameraTransform.eulerAngles.y, TopDownAltitudeMeters);
    }

    /// <summary>
    /// Moves the fixed-perspective camera so the given world point sits in the middle of the screen, keeping the
    /// current yaw and the RTS pitch. Used on the first CMD entry to centre the starting depot.
    /// </summary>
    internal bool FocusOn(Vector3 worldPoint)
    {
        CameraStateManager? cameraManager = SceneSingleton<CameraStateManager>.i;
        if (cameraManager == null)
        {
            return false;
        }

        Vector3 ground = worldPoint;
        if (Physics.Linecast(worldPoint + Vector3.up * 50f, worldPoint - Vector3.up * 5000f, out RaycastHit hit, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
        {
            ground = hit.point;
        }

        ApplyTopDownView(cameraManager, ground, cameraManager.transform.eulerAngles.y, TopDownAltitudeMeters);
        return true;
    }

    private static void ApplyTopDownView(CameraStateManager cameraManager, Vector3 ground, float yaw, float altitudeMeters)
    {
        Transform cameraTransform = cameraManager.transform;
        Quaternion rotation = Quaternion.Euler(CommanderRtsCamera.FixedPitchDegrees, yaw, 0f);

        // Back the camera off along its own viewing direction so the ground point lands in the screen centre.
        Vector3 forward = rotation * Vector3.forward;
        Vector3 horizontalForward = new(forward.x, 0f, forward.z);
        if (horizontalForward.sqrMagnitude < 0.001f)
        {
            horizontalForward = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
        }

        float altitude = Mathf.Clamp(altitudeMeters, 100f, Mathf.Max(200f, CommanderSettings.MaxFreeCameraAltitude));
        float backOff = altitude / Mathf.Max(0.1f, Mathf.Tan(CommanderRtsCamera.FixedPitchDegrees * Mathf.Deg2Rad));
        Vector3 position = ground + Vector3.up * altitude - horizontalForward.normalized * backOff;

        cameraTransform.SetPositionAndRotation(position, rotation);
        cameraManager.cameraVelocity = Vector3.zero;
        if (cameraManager.freeState is CameraFreeState freeState)
        {
            FreeCameraPanField?.SetValue(freeState, yaw);
            FreeCameraTiltField?.SetValue(freeState, CommanderRtsCamera.FixedPitchDegrees);
        }

        CommanderFreeCameraInputPatch.ResetCustomMotion();
    }

    internal void Deactivate(bool restorePreviousState = true)
    {
        CustomInputActive = false;
        CommanderFreeCameraInputPatch.ResetCustomMotion();
        if (activeManager != null)
        {
            activeManager.cameraVelocity = UnityEngine.Vector3.zero;
        }
        if (!active)
        {
            return;
        }

        CameraStateManager? cameraManager = SceneSingleton<CameraStateManager>.i;
        if (restorePreviousState
            && ReferenceEquals(cameraManager, activeManager)
            && cameraManager != null
            && previousState != null
            && cameraManager.currentState != previousState)
        {
            cameraManager.SwitchState(previousState);
        }

        activeManager = null;
        previousState = null;
        active = false;
    }
}
