using System;
using DaiCoop.Core;
using Daisen.Enemy;
using Daisen.Service;
using Daisen.Services;
using HarmonyLib;
using UnityEngine;

namespace DaiCoop.Patches;

[HarmonyPatch(typeof(Health), nameof(Health.ApplyDamage))]
public static class CoopEnemyActualHitPatch
{
    public static void Prefix(Health __instance, int value, GameObject damagedBy,
        Vector3 hitPoint, Vector3 hitNormal, bool hasHitData)
    {
        try { CoopManager.Instance?.Entities.OnGuestActualEnemyHit(__instance, value, damagedBy, hitPoint, hitNormal, hasHitData); }
        catch (Exception ex) { Plugin.Log.LogWarning($"[COOP HIT] Capture: {ex.Message}"); }
    }
}

[HarmonyPatch(typeof(CorpseAnimation), nameof(CorpseAnimation.LateUpdate))]
public static class CoopCorpseAnimationPatch
{
    public static void Postfix(CorpseAnimation __instance) =>
        CoopManager.Instance?.Entities.OnGuestAnimationLateUpdate(__instance);
}

[HarmonyPatch(typeof(InfantrymanAnimation), nameof(InfantrymanAnimation.LateUpdate))]
public static class CoopInfantryAnimationPatch
{
    public static void Postfix(InfantrymanAnimation __instance) =>
        CoopManager.Instance?.Entities.OnGuestAnimationLateUpdate(__instance);
}

[HarmonyPatch(typeof(HumanMannequinAnimation), nameof(HumanMannequinAnimation.LateUpdate))]
public static class CoopMannequinAnimationPatch
{
    public static void Postfix(HumanMannequinAnimation __instance) =>
        CoopManager.Instance?.Entities.OnGuestAnimationLateUpdate(__instance);
}

[HarmonyPatch(typeof(RaycastShoot), nameof(RaycastShoot.UseRaycast))]
public static class CoopEnemyRaycastPatch
{
    public static void Postfix(RaycastShoot __instance) =>
        CoopManager.Instance?.Entities.OnHostRaycast(__instance);
}

[HarmonyPatch(typeof(BaseProjectTile), nameof(BaseProjectTile.OnLaunch))]
public static class CoopProjectileLaunchPatch
{
    public static void Postfix(BaseProjectTile __instance) =>
        CoopManager.Instance?.Entities.OnHostProjectileLaunched(__instance);
}

[HarmonyPatch(typeof(ProjectileShoot), nameof(ProjectileShoot.PrepareProjectile))]
public static class CoopProjectilePreparePatch
{
    public static void Postfix(ProjectileShoot __instance, GameObject projectileObj, ObjectPool pool) =>
        CoopManager.Instance?.Entities.OnProjectilePrepared(__instance, projectileObj, pool);
}

[HarmonyPatch(typeof(AreaRaycastShoot), nameof(AreaRaycastShoot.UseAreaAttack))]
public static class CoopAreaAttackPatch
{
    public static void Postfix(AreaRaycastShoot __instance) =>
        CoopManager.Instance?.Entities.OnHostAreaAttack(__instance);
}

[HarmonyPatch(typeof(CorpsePunchState), nameof(CorpsePunchState.Enter))]
public static class CoopCorpseSwingPatch
{
    public static void Postfix(CorpsePunchState __instance) =>
        CoopManager.Instance?.Entities.OnHostMeleeStateEntered(__instance.Owner);
}

[HarmonyPatch(typeof(InfantrymanPunchState), nameof(InfantrymanPunchState.Enter))]
public static class CoopInfantrySwingPatch
{
    public static void Postfix(InfantrymanPunchState __instance) =>
        CoopManager.Instance?.Entities.OnHostMeleeStateEntered(__instance.Owner);
}
