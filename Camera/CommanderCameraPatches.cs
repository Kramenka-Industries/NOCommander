using HarmonyLib;
using NuclearOption.MissionEditorScripts;
using System.Reflection;
using UnityEngine;

namespace NuclearOptionCommander;

[HarmonyPatch(typeof(CameraStateManager), nameof(CameraStateManager.SetFollowingUnit))]
internal static class CommanderCameraFollowingPatch
{
    private static bool Prefix(Unit unit)
    {
        if (CommanderPlugin.Instance?.IsCommanderModeActive != true || !DynamicMap.mapMaximized)
        {
            return true;
        }

        if (CommanderTacticalMapService.Instance?.SuppressMapFollow == true)
        {
            return false;
        }

        return !CommanderGameAccess.ShouldAllowCommanderSelection(unit, CommanderGameAccess.GetLocalHq());
    }
}

[HarmonyPatch(typeof(SonicBoomManager), nameof(SonicBoomManager.ManageSonicBooms))]
internal static class CommanderFollowSonicBoomPatch
{
    private static void Prefix(ref Vector3 __state)
    {
        CameraStateManager? camera = SceneSingleton<CameraStateManager>.i;
        __state = camera != null ? camera.cameraVelocity : Vector3.zero;
        Aircraft? followed = CommanderCameraFollowService.Instance?.FollowedAircraft;
        if (camera != null && followed?.rb != null)
        {
            // SonicBoomManager only needs the listener velocity during this call.
            // Restoring it immediately avoids feeding aircraft speed into FreeCam.
            camera.cameraVelocity = followed.rb.linearVelocity;
        }
    }

    private static void Postfix(Vector3 __state)
    {
        CameraStateManager? camera = SceneSingleton<CameraStateManager>.i;
        if (camera != null)
        {
            camera.cameraVelocity = __state;
        }
    }
}

[HarmonyPatch(typeof(CameraFreeState), nameof(CameraFreeState.UpdateState))]
internal static class CommanderFreeCameraInputPatch
{
    private const float MovementSpeed = 300f;
    private const float BoostMultiplier = 10f;
    private const float PovMovementSpeed = 2f;
    private const float PovBoostedMovementSpeed = 10f;
    private const float AccelerationResponse = 5f;
    private const float DecelerationResponse = 7f;
    private const float RotationDegreesPerSecond = 90f;
    private const float RotationDegreesPerMousePixel = 0.25f;
    private const float MouseLookScale = 2f;
    private static readonly FieldInfo? PanViewField = AccessTools.Field(typeof(CameraFreeState), "panView");
    private static readonly FieldInfo? TiltViewField = AccessTools.Field(typeof(CameraFreeState), "tiltView");
    private static Vector3 customVelocity;
    private static bool dragPanning;
    private static Vector2 dragPanLastMouse;

    /// <summary>How fast two middle-button presses have to follow each other to count as the birds-eye double click.</summary>
    private const float MiddleDoubleClickSeconds = 0.35f;
    private static float lastMiddleClickAt;

    /// <summary>True while the middle press that completed a double click is still held, so it does not rotate.</summary>
    private static bool middlePressConsumed;

    private struct CameraInputState
    {
        internal bool Active;
        internal bool AllowInputs;
        internal float Pan;
        internal float Tilt;
        internal Quaternion Rotation;
        internal Vector3 ReportedVelocity;
    }

    private static void Prefix(CameraFreeState __instance, CameraStateManager cam, out CameraInputState __state)
    {
        __state = default;
        if (!CommanderCameraController.CustomInputActive)
        {
            return;
        }

        __state.Active = true;
        __state.AllowInputs = cam.allowInputs;
        __state.Rotation = cam.transform.rotation;
        __state.Pan = GetAngle(PanViewField, __instance, cam.transform.eulerAngles.y);
        __state.Tilt = GetAngle(TiltViewField, __instance, cam.transform.eulerAngles.x);

        // Keep the Basegame FreeCam update for movement integration, damping, terrain
        // collision and FOV, but prevent Rewired's aircraft bindings from moving it.
        cam.allowInputs = false;
        cam.cameraVelocity = Vector3.zero;
        bool povActive = CommanderCameraFollowService.IsPovActive;
        if (CommanderTacticalMapService.Instance?.IsFullscreenOpen == true
            || InputFieldChecker.InsideInputField)
        {
            customVelocity = Vector3.zero;
            dragPanning = false;
            __state.ReportedVelocity = Vector3.zero;
            return;
        }

        if (povActive)
        {
            UpdatePovMovement(cam, __state);
            return;
        }

        UpdateRtsCamera(cam, __instance, ref __state);
    }

    /// <summary>POV crew view keeps its slow free movement; position is normally driven by the follow service.</summary>
    private static void UpdatePovMovement(CameraStateManager cam, CameraInputState state)
    {
        float longitudinal = Axis(CommanderSettings.CameraForward, CommanderSettings.CameraBackward);
        float lateral = Axis(CommanderSettings.CameraRight, CommanderSettings.CameraLeft);
        Vector3 direction = cam.transform.forward * longitudinal + cam.transform.right * lateral;
        if (direction.sqrMagnitude > 1f)
        {
            direction.Normalize();
        }

        bool boost = CommanderShortcutInput.IsPressed(CommanderSettings.CameraBoost);
        customVelocity = direction * (boost ? PovBoostedMovementSpeed : PovMovementSpeed);
        cam.transform.position += customVelocity * Time.unscaledDeltaTime;
        dragPanning = false;
        state.ReportedVelocity = Vector3.zero;
    }

    /// <summary>
    /// UI-4 fixed-perspective RTS camera: WASD, edge scroll and middle-mouse drag pan across the ground, the wheel
    /// zooms along the ray to the ground point under the cursor, keyboard rotate bindings or Ctrl+middle-mouse drag
    /// orbit the ground point in the middle of the screen, and the pitch stays fixed. Pans scale with zoom distance
    /// so zoomed-out traversal stays manageable, and the camera is clamped between a minimum and maximum altitude
    /// (and above the terrain).
    /// </summary>
    private static void UpdateRtsCamera(CameraStateManager cam, CameraFreeState freeState, ref CameraInputState state)
    {
        float deltaTime = Time.unscaledDeltaTime;
        Camera? viewCamera = cam.mainCamera;
        Vector2 mouse = Input.mousePosition;
        bool overUi = CommanderOverlayUi.Instance?.ContainsScreenPoint(mouse) == true;
        bool overMap = CommanderTacticalMapService.Instance?.ContainsScreenPoint(mouse) == true;
        bool placing = CommanderBuildService.Instance?.IsPlacing == true;
        float yaw = state.Pan;
        Quaternion yawRotation = Quaternion.Euler(0f, yaw, 0f);
        Vector3 flatForward = yawRotation * Vector3.forward;
        Vector3 flatRight = yawRotation * Vector3.right;

        float viewDistance = CommanderRtsCamera.GetViewDistance(viewCamera, cam.transform.position, cam.transform.forward);
        float zoomScale = Mathf.Clamp(viewDistance / CommanderRtsCamera.DefaultAltitudeMeters, 0.35f, 4f);

        // Optional keyboard rotation (unbound by default; Ctrl+middle drag also rotates) around the ground point in
        // the middle of the screen, preserving pitch and altitude.
        float rotateInput = Axis(CommanderSettings.CameraRotateRight, CommanderSettings.CameraRotateLeft);
        if (Mathf.Abs(rotateInput) > 0.001f)
        {
            RotateAroundCentre(cam, viewCamera, ref state, rotateInput * RotationDegreesPerSecond * deltaTime, viewDistance, flatForward);
            yawRotation = Quaternion.Euler(0f, state.Pan, 0f);
            flatForward = yawRotation * Vector3.forward;
            flatRight = yawRotation * Vector3.right;
        }

        // Keyboard, edge scroll and middle-mouse drag all feed the same ground-plane pan.
        float longitudinal = PanAxis(
            CommanderSettings.CameraForward,
            CommanderSettings.CameraForwardAlt,
            CommanderSettings.CameraBackward,
            CommanderSettings.CameraBackwardAlt);
        float lateral = PanAxis(
            CommanderSettings.CameraRight,
            CommanderSettings.CameraRightAlt,
            CommanderSettings.CameraLeft,
            CommanderSettings.CameraLeftAlt);
        if (CommanderSettings.EdgeScrollEnabled && Application.isFocused && !overMap)
        {
            float margin = Mathf.Max(1f, CommanderSettings.EdgeScrollMarginPixels);
            if (mouse.x <= margin)
            {
                lateral -= 1f;
            }
            else if (mouse.x >= Screen.width - margin)
            {
                lateral += 1f;
            }

            if (mouse.y <= margin)
            {
                longitudinal -= 1f;
            }
            else if (mouse.y >= Screen.height - margin)
            {
                longitudinal += 1f;
            }
        }

        bool freeLookHeld = CommanderShortcutInput.IsPressed(CommanderSettings.CameraFreeLook);

        // A double click of the middle button resets the view (M12-B revision, O44): pan (yaw) and rotation (pitch)
        // return to the standard perspective around the ground point in the middle of the screen. It is detected on
        // the button DOWN, before the drag block below can claim the press, and the press that completed the double
        // click is consumed so it does not immediately rotate the view it just reset.
        bool middleFree = !freeLookHeld
            && Application.isFocused
            && !overUi
            && !overMap
            && !InputFieldChecker.InsideInputField;
        if (middleFree && CommanderShortcutInput.IsDown(CommanderSettings.CameraRotateDrag))
        {
            float now = Time.unscaledTime;
            if (now - lastMiddleClickAt <= MiddleDoubleClickSeconds)
            {
                lastMiddleClickAt = 0f;
                ResetViewAroundCentre(cam, viewCamera, ref state);
                middlePressConsumed = true;
            }
            else
            {
                lastMiddleClickAt = now;
                middlePressConsumed = false;
            }
        }

        // Middle drag rotates (M11-C, D41: the schema supersedes UI-4's drag pan). There is no drag pan any more -
        // WASD, the arrows and the screen border pan, and the middle button belongs to the rotation.
        bool rotateDragHeld = middleFree
            && !middlePressConsumed
            && CommanderShortcutInput.IsPressed(CommanderSettings.CameraRotateDrag);
        if (rotateDragHeld)
        {
            if (!dragPanning)
            {
                dragPanning = true;
                dragPanLastMouse = mouse;
            }
            else
            {
                Vector2 mouseDelta = mouse - dragPanLastMouse;
                dragPanLastMouse = mouse;
                if (mouseDelta.sqrMagnitude > 0.0001f)
                {
                    RotateAroundCentre(cam, viewCamera, ref state, mouseDelta.x * RotationDegreesPerMousePixel, viewDistance, flatForward);
                    yawRotation = Quaternion.Euler(0f, state.Pan, 0f);
                    flatForward = yawRotation * Vector3.forward;
                    flatRight = yawRotation * Vector3.right;
                }
            }
        }
        else
        {
            dragPanning = false;
            if (!CommanderShortcutInput.IsPressed(CommanderSettings.CameraRotateDrag))
            {
                middlePressConsumed = false;
            }
        }

        Vector3 direction = flatForward * longitudinal + flatRight * lateral;
        if (direction.sqrMagnitude > 1f)
        {
            direction.Normalize();
        }

        bool hasMovementInput = direction.sqrMagnitude > 0.001f;
        bool boost = CommanderShortcutInput.IsPressed(CommanderSettings.CameraBoost);
        float panMultiplier = Mathf.Max(0.1f, CommanderSettings.CameraPanSpeedMultiplier);
        float speed = MovementSpeed * panMultiplier * zoomScale * (boost ? BoostMultiplier : 1f);
        Vector3 targetVelocity = direction * speed;
        float response = hasMovementInput ? AccelerationResponse : DecelerationResponse;
        float blend = 1f - Mathf.Exp(-response * deltaTime);
        customVelocity = Vector3.Lerp(customVelocity, targetVelocity, blend);
        if (!hasMovementInput && customVelocity.sqrMagnitude < 0.01f)
        {
            customVelocity = Vector3.zero;
        }

        cam.transform.position += customVelocity * deltaTime;

        // The wheel never selects anything (M11-W, D50): held with the tilt modifier it tilts the camera, on its own
        // it scrolls (zooms) along the ray to the ground point under the cursor, clamping the altitude. Suppressed
        // while placing a building (the wheel rotates the ghost there) and over the HUD or the tactical map.
        if (!placing && !overUi && !overMap && viewCamera != null)
        {
            float scroll = Input.mouseScrollDelta.y;
            if (Mathf.Abs(scroll) > 0.01f && CommanderShortcutInput.IsPressed(CommanderSettings.CameraTiltModifier))
            {
                TiltAroundCentre(cam, viewCamera, ref state, scroll);
            }
            else if (Mathf.Abs(scroll) > 0.01f)
            {
                if (!CommanderRtsCamera.TryGetGroundPoint(viewCamera, mouse, out Vector3 focus, out _))
                {
                    focus = cam.transform.position + cam.transform.forward * Mathf.Max(100f, viewDistance);
                }

                Vector3 offset = cam.transform.position - focus;
                float factor = Mathf.Exp(-Mathf.Clamp(scroll, -5f, 5f) * Mathf.Max(0.01f, CommanderSettings.CameraZoomStep));
                Vector3 candidateOffset = offset * factor;
                float minAltitude = Mathf.Max(CommanderRtsCamera.MinGroundClearanceMeters, CommanderSettings.CameraMinAltitude);
                float maxAltitude = Mathf.Max(
                    minAltitude + 1f,
                    Mathf.Min(CommanderSettings.CameraMaxAltitude, CommanderSettings.MaxFreeCameraAltitude));
                if (offset.y > 0.001f)
                {
                    float candidateAltitude = candidateOffset.y;
                    if (candidateAltitude < minAltitude)
                    {
                        candidateOffset *= minAltitude / offset.y;
                    }
                    else if (candidateAltitude > maxAltitude)
                    {
                        candidateOffset *= maxAltitude / offset.y;
                    }
                }

                cam.transform.position = focus + candidateOffset;
            }
        }

        ClampCamera(cam, minAltitudeOverride: null);
        state.ReportedVelocity = customVelocity;

        if (freeLookHeld)
        {
            float fovScale = Mathf.Min(cam.mainCamera.fieldOfView / 20f, 1f);
            float pitchDirection = PlayerSettings.viewInvertPitch ? 1f : -1f;
            state.Tilt += pitchDirection
                * fovScale
                * Input.GetAxisRaw("Mouse Y")
                * MouseLookScale
                * PlayerSettings.viewSensitivity;
            state.Pan += fovScale
                * Input.GetAxisRaw("Mouse X")
                * MouseLookScale
                * PlayerSettings.viewSensitivity;
        }
        else
        {
            // The tilt is part of the perspective now (M11-W): the wheel + modifier tilts the camera and a double
            // middle click resets it to the birds-eye view, so the pitch is only clamped, never snapped back.
            state.Tilt = ClampPitch(state.Tilt);
        }

    }

    private static float ClampPitch(float pitchDegrees)
    {
        return Mathf.Clamp(
            pitchDegrees <= 0f ? CommanderRtsCamera.FixedPitchDegrees : pitchDegrees,
            CommanderRtsCamera.MinPitchDegrees,
            CommanderRtsCamera.BirdsEyePitchDegrees);
    }

    /// <summary>
    /// The middle-button double click (M11-W, D50; revised by O44): resets the view to its default - the standard
    /// perspective pitch (<see cref="CommanderRtsCamera.FixedPitchDegrees"/>) and the default heading
    /// (<see cref="CommanderRtsCamera.DefaultYawDegrees"/>, north-up) - around the ground point in the middle of the
    /// screen. The altitude and that centre point are kept, so the reset turns and tilts the view without moving it.
    /// The middle button is camera-only: it never selects a unit and never opens a menu.
    /// </summary>
    private static void ResetViewAroundCentre(CameraStateManager cam, Camera? viewCamera, ref CameraInputState state)
    {
        Vector3 position = cam.transform.position;
        Vector3 centreGround = position;
        if (viewCamera != null
            && CommanderRtsCamera.TryGetGroundPoint(
                viewCamera,
                new Vector3(Screen.width * 0.5f, Screen.height * 0.5f),
                out Vector3 hitGround,
                out _))
        {
            centreGround = hitGround;
        }

        float pitch = CommanderRtsCamera.FixedPitchDegrees;
        float yaw = CommanderRtsCamera.DefaultYawDegrees;
        float altitude = Mathf.Max(CommanderRtsCamera.MinGroundClearanceMeters, position.y - centreGround.y);
        Vector3 forward = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
        float backOff = altitude / Mathf.Max(0.02f, Mathf.Tan(pitch * Mathf.Deg2Rad));
        cam.transform.position = centreGround + Vector3.up * altitude - forward * backOff;
        state.Pan = yaw;
        state.Tilt = pitch;
        customVelocity = Vector3.zero;
    }

    /// <summary>
    /// Tilts the camera by a wheel notch around the ground point in the middle of the screen: the pitch moves toward
    /// the birds-eye view on wheel up and toward the flat view on wheel down, the yaw is kept.
    /// </summary>
    private static void TiltAroundCentre(CameraStateManager cam, Camera? viewCamera, ref CameraInputState state, float scroll)
    {
        float step = Mathf.Max(0.1f, CommanderSettings.CameraTiltStepDegrees);
        float target = ClampPitch(state.Tilt + Mathf.Clamp(scroll, -5f, 5f) * step);
        SetPitchAroundCentre(cam, viewCamera, ref state, target);
    }

    /// <summary>
    /// Sets the pitch while keeping the ground point in the middle of the screen where it is: the camera keeps its
    /// height above that point and backs off along the new viewing direction (the same framing the top-down snap
    /// uses, <c>CommanderCameraController.ApplyTopDownView</c>).
    /// </summary>
    private static void SetPitchAroundCentre(CameraStateManager cam, Camera? viewCamera, ref CameraInputState state, float pitchDegrees)
    {
        float pitch = ClampPitch(pitchDegrees);
        Vector3 position = cam.transform.position;

        Vector3 centreGround = position;
        if (viewCamera != null
            && CommanderRtsCamera.TryGetGroundPoint(
                viewCamera,
                new Vector3(Screen.width * 0.5f, Screen.height * 0.5f),
                out Vector3 hitGround,
                out _))
        {
            centreGround = hitGround;
        }

        float altitude = Mathf.Max(CommanderRtsCamera.MinGroundClearanceMeters, position.y - centreGround.y);
        Vector3 forward = Quaternion.Euler(0f, state.Pan, 0f) * Vector3.forward;
        float backOff = altitude / Mathf.Max(0.02f, Mathf.Tan(pitch * Mathf.Deg2Rad));
        cam.transform.position = centreGround + Vector3.up * altitude - forward * backOff;
        state.Tilt = pitch;
    }

    private static void RotateAroundCentre(
        CameraStateManager cam,
        Camera? viewCamera,
        ref CameraInputState state,
        float degrees,
        float viewDistance,
        Vector3 flatForward)
    {
        if (Mathf.Abs(degrees) < 0.001f)
        {
            return;
        }

        Vector3 centreGround = cam.transform.position + flatForward * Mathf.Max(100f, viewDistance);
        if (viewCamera != null
            && CommanderRtsCamera.TryGetGroundPoint(
                viewCamera,
                new Vector3(Screen.width * 0.5f, Screen.height * 0.5f),
                out Vector3 hitGround,
                out _))
        {
            centreGround = hitGround;
        }

        Quaternion spin = Quaternion.Euler(0f, degrees, 0f);
        cam.transform.position = centreGround + spin * (cam.transform.position - centreGround);
        state.Pan = Mathf.Repeat(state.Pan + degrees, 360f);
    }

    private static void ClampCamera(CameraStateManager cam, float? minAltitudeOverride)
    {
        Vector3 position = cam.transform.position;
        float groundY = CommanderRtsCamera.GetGroundHeightBelow(position, position.y - CommanderRtsCamera.DefaultAltitudeMeters);
        float minClearance = Mathf.Max(CommanderRtsCamera.MinGroundClearanceMeters, minAltitudeOverride ?? CommanderRtsCamera.MinGroundClearanceMeters);
        if (position.y - groundY < minClearance)
        {
            position.y = groundY + minClearance;
        }

        if (CommanderSettings.FogOfWarEnabled)
        {
            float maxAlt = CommanderSettings.MaxFreeCameraAltitude;
            if (position.y > maxAlt)
            {
                position.y = maxAlt;
                customVelocity.y = Mathf.Min(customVelocity.y, 0f);
            }
        }

        cam.transform.position = position;
    }

    private static void Postfix(CameraFreeState __instance, CameraStateManager cam, CameraInputState __state)
    {
        if (!__state.Active)
        {
            return;
        }

        cam.allowInputs = __state.AllowInputs;
        cam.cameraVelocity = __state.ReportedVelocity;
        PanViewField?.SetValue(__instance, __state.Pan);
        TiltViewField?.SetValue(__instance, __state.Tilt);

        // Erase any Basegame Free Look input applied by the original method. POV
        // rebuilds its complete attached rotation in the camera LateUpdate postfix.
        if (!CommanderCameraFollowService.IsPovActive)
        {
            float smoothing = Mathf.Min(2f * Time.unscaledDeltaTime / PlayerSettings.viewSmoothing, 1f);
            cam.transform.rotation = Quaternion.Lerp(
                __state.Rotation,
                Quaternion.Euler(__state.Tilt, __state.Pan, 0f),
                smoothing);
        }
    }

    private static float Axis(BepInEx.Configuration.KeyboardShortcut positive, BepInEx.Configuration.KeyboardShortcut negative)
    {
        return (CommanderShortcutInput.IsPressed(positive) ? 1f : 0f)
            - (CommanderShortcutInput.IsPressed(negative) ? 1f : 0f);
    }

    /// <summary>
    /// One pan axis: the WASD binding and its arrow twin both count (M11-C, D41 - the schema says "WASD/arrows to
    /// pan", and a KeyboardShortcut holds one main key, so the arrows are their own bindings).
    /// </summary>
    private static float PanAxis(
        BepInEx.Configuration.KeyboardShortcut positive,
        BepInEx.Configuration.KeyboardShortcut positiveAlt,
        BepInEx.Configuration.KeyboardShortcut negative,
        BepInEx.Configuration.KeyboardShortcut negativeAlt)
    {
        return (CommanderShortcutInput.IsPressed(positive) || CommanderShortcutInput.IsPressed(positiveAlt) ? 1f : 0f)
            - (CommanderShortcutInput.IsPressed(negative) || CommanderShortcutInput.IsPressed(negativeAlt) ? 1f : 0f);
    }

    private static float GetAngle(FieldInfo? field, CameraFreeState state, float fallback)
    {
        return field?.GetValue(state) is float value ? value : fallback;
    }

    internal static void ResetCustomMotion()
    {
        customVelocity = Vector3.zero;
        dragPanning = false;
        middlePressConsumed = false;
    }
}
