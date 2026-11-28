using DaiCoop.Core;
using Daisen.Level;
using Daisen.Services;
using Daisen.UI;
using HarmonyLib;
using UnityEngine.SceneManagement;

namespace DaiCoop.Patches;

[HarmonyPatch(typeof(BloodstormArenaUI), nameof(BloodstormArenaUI.SetScene), new[] { typeof(SceneLoadData) })]
public static class CoopArenaSelectionPatch
{
    public static void Postfix(SceneLoadData scene) =>
        Plugin.Log.LogInfo($"[COOP TRACE] Bloodstorm arena selected: {scene?.SceneName ?? "<null>"}");
}

[HarmonyPatch(typeof(BloodstormManager), nameof(BloodstormManager.StartNextWave))]
public static class CoopWaveStartPatch
{
    public static bool Prefix(BloodstormManager __instance)
    {
        bool allowed = CoopManager.Instance?.Waves.MayStartWave(__instance) ?? true;
        if (allowed)
            Plugin.Log.LogInfo($"[COOP TRACE] StartNextWave: {SceneManager.GetActiveScene().name}, wave={__instance.CurrentWave}");
        return allowed;
    }
}

[HarmonyPatch(typeof(BloodstormManager), nameof(BloodstormManager.Awake))]
public static class CoopWaveSeedPatch
{
    public static void Prefix(BloodstormManager __instance) =>
        CoopManager.Instance?.Waves.ConfigureSeed(__instance);
}

[HarmonyPatch(typeof(BloodstormManager), nameof(BloodstormManager.GetEnemyTargetForWave))]
public static class CoopEnemyTargetPatch
{
    public static void Postfix(BloodstormManager __instance, int wave, ref int __result) =>
        CoopManager.Instance?.Waves.OverrideEnemyTarget(__instance, wave, ref __result);
}

[HarmonyPatch(typeof(BloodstormEventManager), nameof(BloodstormEventManager.ActivateScheduledEvent))]
public static class CoopEventStartPatch
{
    public static bool Prefix(BloodstormEventManager __instance) =>
        CoopManager.Instance?.Events.MayActivateEvent(__instance) ?? true;
}

[HarmonyPatch(typeof(BloodstormEventManager), nameof(BloodstormEventManager.StopCurrentEvent))]
public static class CoopEventStopPatch
{
    public static bool Prefix(BloodstormEventManager __instance) =>
        CoopManager.Instance?.Events.MayStopEvent(__instance) ?? true;
}
