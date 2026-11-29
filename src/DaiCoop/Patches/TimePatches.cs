using DaiCoop.Core;
using Daisen.Managers;
using HarmonyLib;
using UnityEngine;

namespace DaiCoop.Patches;

internal static class CoopTimeGate
{
    public static bool IsCoopActive
    {
        get
        {
            var manager = CoopManager.Instance;
            return manager != null && manager.Session != null && manager.Session.HasPartner;
        }
    }
}

// In co-op the pause menu stays local: Daisen still pauses input and pausables, but world time keeps running.
[HarmonyPatch(typeof(PauseManager), nameof(PauseManager.Pause))]
public static class CoopPauseTimePatch
{
    public static void Prefix(out float __state) => __state = Time.timeScale;

    public static void Postfix(PauseManager __instance, float __state)
    {
        if (CoopTimeGate.IsCoopActive && __instance.IsPaused) Time.timeScale = __state;
    }
}

// Hit-stop would slow only this peer's simulation and timers.
[HarmonyPatch(typeof(TimeManager), nameof(TimeManager.SlowDownTime))]
public static class CoopHitStopPatch
{
    public static bool Prefix() => !CoopTimeGate.IsCoopActive;
}
