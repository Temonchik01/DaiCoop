using DaiCoop.Core;
using Daisen.Services;
using Daisen.UI;
using HarmonyLib;

namespace DaiCoop.Patches;

[HarmonyPatch(typeof(LoadSceneUI), nameof(LoadSceneUI.LoadSceneData))]
public static class CoopSceneLoadPatch
{
    public static bool Prefix(LoadSceneUI __instance)
    {
        Plugin.Log.LogInfo($"[COOP TRACE] LoadSceneData: {__instance.sceneLoadData?.SceneName ?? "<null>"}");
        return true;
    }
}

[HarmonyPatch(typeof(LoadSceneUI), nameof(LoadSceneUI.LoadSceneByString))]
public static class CoopSceneLoadByNamePatch
{
    public static bool Prefix(LoadSceneUI __instance, string sceneName) =>
        CoopManager.Instance?.SceneSync.OnSceneLoaderRequested(sceneName) ?? true;
}

[HarmonyPatch(typeof(BasicSceneLoader), nameof(BasicSceneLoader.StartScene))]
public static class CoopStartScenePatch
{
    public static bool Prefix(BasicSceneLoader __instance)
    {
        Plugin.Log.LogInfo($"[COOP TRACE] StartScene: {SceneLoading.sceneToLoad ?? "<null>"}");
        return CoopManager.Instance?.SceneSync.MayStartScene(__instance) ?? true;
    }
}
