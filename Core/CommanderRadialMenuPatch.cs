using HarmonyLib;

namespace NuclearOptionCommander;

/// <summary>
/// The base game opens its radial menu / weapon wheel from the middle mouse button (Rewired actions "Radial Menu"
/// and "Weapon Wheel", which <c>RadialMenuMain</c> polls itself). In Commander mode the middle button is a camera
/// control only (D50, M11-W: "middle mouse button should not select or open menus"), and the Commander never flies
/// an aircraft (D17), so the menu is kept shut.
/// </summary>
[HarmonyPatch(typeof(RadialMenuMain), "Update")]
internal static class CommanderRadialMenuBlockPatch
{
    [HarmonyPrefix]
    private static bool UpdatePrefix(RadialMenuMain __instance)
    {
        if (CommanderPlugin.Instance?.IsCommanderModeActive != true)
        {
            return true;
        }

        if (RadialMenuMain.IsInUse())
        {
            __instance.CloseMenu();
        }

        return false;
    }
}
