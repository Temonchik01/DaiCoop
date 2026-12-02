using System;
using DaiCoop.Core;
using Daisen.Level;
using Daisen.Level.Builder;
using Daisen.Level.MoveTool;
using Daisen.Services;
using Daisen.ToolPanel.Core;
using Daisen.ToolPanel.Settings;
using Daisen.ToolPanel.SpawnMenu.Data;
using Daisen.ToolPanel.SpawnMenu.UI;
using Daisen.UI;
using Daisen.Weapon;
using HarmonyLib;
using UnityEngine;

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

[HarmonyPatch(typeof(BaseInteractDetect), nameof(BaseInteractDetect.OnInteract))]
public static class CoopDroppedItemPickupPatch
{
    public static void Prefix(BaseInteractDetect __instance, out string __state)
    {
        __state = null;
        try { CoopManager.Instance?.SandboxSpawn.BeginItemInteract(__instance, out __state); }
        catch (Exception ex) { Plugin.Log.LogWarning($"[COOP SANDBOX] Pickup prefix: {ex.Message}"); }
    }

    public static void Postfix(BaseInteractDetect __instance, bool __runOriginal, string __state)
    {
        try { CoopManager.Instance?.SandboxSpawn.EndItemInteract(__instance, __runOriginal, __state); }
        catch (Exception ex) { Plugin.Log.LogWarning($"[COOP SANDBOX] Pickup sync: {ex.Message}"); }
    }
}

[HarmonyPatch(typeof(MoveTool), nameof(MoveTool.TryGrab))]
public static class CoopMoveToolGrabPatch
{
    public static void Postfix(MoveTool __instance)
    {
        try { CoopManager.Instance?.MoveToolSync.OnLocalGrab(__instance); }
        catch (Exception ex) { Plugin.Log.LogWarning($"[COOP SANDBOX] MoveTool grab sync: {ex.Message}"); }
    }
}

[HarmonyPatch(typeof(MoveTool), nameof(MoveTool.FreezeAndRelease))]
public static class CoopMoveToolFreezePatch
{
    public static void Prefix(MoveTool __instance, out Rigidbody __state) =>
        __state = __instance != null ? __instance._grabbedRb : null;

    public static void Postfix(Rigidbody __state)
    {
        if (__state == null) return;
        try { CoopManager.Instance?.MoveToolSync.OnLocalFreeze(__state); }
        catch (Exception ex) { Plugin.Log.LogWarning($"[COOP SANDBOX] MoveTool freeze sync: {ex.Message}"); }
    }
}

[HarmonyPatch(typeof(BuilderTool), nameof(BuilderTool.OnShoot))]
public static class CoopBuilderShootPatch
{
    public struct State
    {
        public int BeforeSpawnCount;
        public int DeleteTargetId;
    }

    public static void Prefix(BuilderTool __instance, out State __state)
    {
        __state = new State { DeleteTargetId = -1 };
        try { CoopManager.Instance?.BuilderSync.BeginLocalShoot(__instance, out __state.BeforeSpawnCount, out __state.DeleteTargetId); }
        catch (Exception ex) { Plugin.Log.LogWarning($"[COOP SANDBOX] Builder shoot prefix: {ex.Message}"); }
    }

    public static void Postfix(BuilderTool __instance, State __state)
    {
        try { CoopManager.Instance?.BuilderSync.EndLocalShoot(__instance, __state.BeforeSpawnCount, __state.DeleteTargetId); }
        catch (Exception ex) { Plugin.Log.LogWarning($"[COOP SANDBOX] Builder shoot postfix: {ex.Message}"); }
    }
}

[HarmonyPatch(typeof(EditableBlock), nameof(EditableBlock.Awake))]
public static class CoopEditableBlockAwakePatch
{
    public static void Postfix(EditableBlock __instance)
    {
        try { CoopManager.Instance?.BuilderSync.OnEditableBlockAwake(__instance); }
        catch (Exception ex) { Plugin.Log.LogWarning($"[COOP SANDBOX] EditableBlock awake: {ex.Message}"); }
    }
}

[HarmonyPatch(typeof(EditableBlock), nameof(EditableBlock.ExtrudeFace))]
public static class CoopEditableBlockExtrudePatch
{
    public static void Postfix(EditableBlock __instance, int triangleIndex, float delta)
    {
        try { CoopManager.Instance?.BuilderSync.OnLocalExtrude(__instance, triangleIndex, delta); }
        catch (Exception ex) { Plugin.Log.LogWarning($"[COOP SANDBOX] EditableBlock extrude: {ex.Message}"); }
    }
}

[HarmonyPatch(typeof(BuilderTool), nameof(BuilderTool.StopDragging))]
public static class CoopBuilderStopDragPatch
{
    public static void Postfix()
    {
        try { CoopManager.Instance?.BuilderSync.OnLocalStopDragging(); }
        catch (Exception ex) { Plugin.Log.LogWarning($"[COOP SANDBOX] Builder stop drag: {ex.Message}"); }
    }
}

[HarmonyPatch(typeof(ToolPanelManager), nameof(ToolPanelManager.SetPanelActive))]
public static class CoopToolPanelSetActivePatch
{
    public static void Postfix(ToolPanelManager __instance, bool isActive)
    {
        try { CoopManager.Instance?.ToolPanelSync.ApplyPanelPermissions(__instance, isActive); }
        catch (Exception ex) { Plugin.Log.LogWarning($"[COOP SANDBOX] ToolPanel permissions: {ex.Message}"); }
    }
}

[HarmonyPatch(typeof(TimeScaleModule), nameof(TimeScaleModule.SetTimeScale))]
public static class CoopToolPanelTimeScalePatch
{
    public static bool Prefix() => CoopManager.Instance?.ToolPanelSync.AllowLocalWorldAction() ?? true;

    public static void Postfix(float scale, bool __runOriginal)
    {
        if (!__runOriginal) return;
        try { CoopManager.Instance?.ToolPanelSync.OnHostTimeScaleChanged(scale); }
        catch (Exception ex) { Plugin.Log.LogWarning($"[COOP SANDBOX] TimeScale sync: {ex.Message}"); }
    }
}

[HarmonyPatch(typeof(TimeScaleModule), nameof(TimeScaleModule.ResetTimeScale))]
public static class CoopToolPanelResetTimeScalePatch
{
    public static bool Prefix() => CoopManager.Instance?.ToolPanelSync.AllowLocalWorldAction() ?? true;

    public static void Postfix(bool __runOriginal)
    {
        if (!__runOriginal) return;
        try { CoopManager.Instance?.ToolPanelSync.OnHostTimeScaleChanged(1f); }
        catch (Exception ex) { Plugin.Log.LogWarning($"[COOP SANDBOX] ResetTimeScale sync: {ex.Message}"); }
    }
}

[HarmonyPatch(typeof(AIToggleModule), nameof(AIToggleModule.SetAIActive))]
public static class CoopToolPanelAITogglePatch
{
    public static bool Prefix() => CoopManager.Instance?.ToolPanelSync.AllowLocalWorldAction() ?? true;

    public static void Postfix(bool isAIActive, bool __runOriginal)
    {
        if (!__runOriginal) return;
        try { CoopManager.Instance?.ToolPanelSync.OnHostAIActiveChanged(isAIActive); }
        catch (Exception ex) { Plugin.Log.LogWarning($"[COOP SANDBOX] AIToggle sync: {ex.Message}"); }
    }
}

[HarmonyPatch(typeof(BlockAIMovementModule), nameof(BlockAIMovementModule.SetMovementBlocked))]
public static class CoopToolPanelBlockAIMovePatch
{
    public static bool Prefix() => CoopManager.Instance?.ToolPanelSync.AllowLocalWorldAction() ?? true;

    public static void Postfix(bool isBlocked, bool __runOriginal)
    {
        if (!__runOriginal) return;
        try { CoopManager.Instance?.ToolPanelSync.OnHostAIMovementBlockedChanged(isBlocked); }
        catch (Exception ex) { Plugin.Log.LogWarning($"[COOP SANDBOX] BlockAIMovement sync: {ex.Message}"); }
    }
}

[HarmonyPatch(typeof(KillEnemiesModule), nameof(KillEnemiesModule.KillAllEnemies))]
public static class CoopToolPanelKillEnemiesPatch
{
    public static bool Prefix() => CoopManager.Instance?.ToolPanelSync.AllowLocalWorldAction() ?? true;

    public static void Postfix(bool __runOriginal)
    {
        if (!__runOriginal) return;
        try { CoopManager.Instance?.ToolPanelSync.OnHostKillAllEnemies(); }
        catch (Exception ex) { Plugin.Log.LogWarning($"[COOP SANDBOX] KillEnemies sync: {ex.Message}"); }
    }
}

[HarmonyPatch(typeof(KillSpawnedObjectsModule), nameof(KillSpawnedObjectsModule.KillAllSpawnedObjects))]
public static class CoopToolPanelKillSpawnedPatch
{
    public static bool Prefix() => CoopManager.Instance?.ToolPanelSync.AllowLocalWorldAction() ?? true;

    public static void Postfix(bool __runOriginal)
    {
        if (!__runOriginal) return;
        try { CoopManager.Instance?.ToolPanelSync.OnHostKillAllSpawnedObjects(); }
        catch (Exception ex) { Plugin.Log.LogWarning($"[COOP SANDBOX] KillSpawnedObjects sync: {ex.Message}"); }
    }
}

[HarmonyPatch(typeof(RebuildNavMeshModule), nameof(RebuildNavMeshModule.RebuildNavMesh))]
public static class CoopToolPanelRebuildNavMeshPatch
{
    public static bool Prefix() => CoopManager.Instance?.ToolPanelSync.AllowLocalWorldAction() ?? true;

    public static void Postfix(bool __runOriginal)
    {
        if (!__runOriginal) return;
        try { CoopManager.Instance?.ToolPanelSync.OnHostRebuildNavMesh(); }
        catch (Exception ex) { Plugin.Log.LogWarning($"[COOP SANDBOX] RebuildNavMesh sync: {ex.Message}"); }
    }
}

[HarmonyPatch(typeof(ChangeSceneGameOverUI), nameof(ChangeSceneGameOverUI.LoadScene))]
public static class CoopSandboxGameOverPatch
{
    public static bool Prefix(ChangeSceneGameOverUI __instance)
    {
        try
        {
            if (CoopManager.Instance?.SandboxRespawn.TryInterceptGameOver(__instance) == true)
                return false;
        }
        catch (Exception ex) { Plugin.Log.LogWarning($"[COOP SANDBOX] Respawn intercept: {ex.Message}"); }
        return true;
    }
}
