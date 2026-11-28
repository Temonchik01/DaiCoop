using System;
using DaiCoop.Core;
using Daisen.Services;
using HarmonyLib;

namespace DaiCoop.Patches;

[HarmonyPatch(typeof(BaseInteractDetect), nameof(BaseInteractDetect.OnInteract))]
public static class CoopHubComputerInteractPatch
{
    public static bool Prefix(BaseInteractDetect __instance)
    {
        try { return CoopManager.Instance?.Hub.CanUseHubComputer(__instance) ?? true; }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[COOP HUB] Computer access check: {ex.Message}");
            return true;
        }
    }
}
