using System;
using DaiCoop.Core;
using Daisen.ToolPanel.SpawnMenu.Data;
using Daisen.ToolPanel.SpawnMenu.UI;
using HarmonyLib;

namespace DaiCoop.Patches;

[HarmonyPatch(typeof(SpawnItemButton), nameof(SpawnItemButton.OnItemClicked))]
public static class CoopSandboxSpawnPatch
{
    public static void Prefix(out int __state) =>
        __state = SpawnedObjectsTracker._spawnedObjects != null ? SpawnedObjectsTracker._spawnedObjects.Count : 0;

    public static void Postfix(SpawnItemButton __instance, int __state)
    {
        try { CoopManager.Instance?.SandboxSpawn.OnSandboxItemSpawned(__instance, __state); }
        catch (Exception ex) { Plugin.Log.LogWarning($"[COOP SANDBOX] Spawn sync: {ex.Message}"); }
    }
}
