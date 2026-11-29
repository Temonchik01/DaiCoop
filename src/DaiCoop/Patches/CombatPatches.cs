using System.Collections.Generic;
using System.Reflection;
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
    private const int WasAlive = 1;
    private const int Forwarded = 2;

    public static void Prefix(Health __instance, int value, GameObject damagedBy,
        Vector3 hitPoint, Vector3 hitNormal, bool hasHitData, out int __state)
    {
        __state = __instance.IsAlive ? WasAlive : 0;
        var entities = CoopManager.Instance?.Entities;
        if (entities != null && entities.ForwardLocalHit(__instance, value, damagedBy, hitPoint, hitNormal, hasHitData))
            __state |= Forwarded;
    }

    public static void Postfix(Health __instance, int value, GameObject damagedBy,
        Vector3 hitPoint, Vector3 hitNormal, bool hasHitData, bool __result, int __state)
    {
        var entities = CoopManager.Instance?.Entities;
        if (entities == null) return;
        if ((__state & Forwarded) != 0) entities.EndForwardedHit(__instance);
        if (__result) entities.OnHealthDamaged(__instance, value, damagedBy, hitPoint, hitNormal, hasHitData);
        if ((__state & WasAlive) != 0 && !__instance.IsAlive) entities.OnHealthDied(__instance);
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

// State changes are polled; these are the places Daisen re-notifies a state it never left.
[HarmonyPatch(typeof(InfantrymanAnimation), nameof(InfantrymanAnimation.OnStateEnter))]
public static class CoopInfantryStateRepeatPatch
{
    public static void Postfix(InfantrymanAnimation __instance) =>
        CoopManager.Instance?.Entities.OnHostStateRepeated(__instance);
}

[HarmonyPatch(typeof(ArcDronePatamorph), nameof(ArcDronePatamorph.CreateShotgunProjectiles))]
public static class CoopArcDroneShotgunRepeatPatch
{
    public static void Postfix(ArcDronePatamorph __instance) =>
        CoopManager.Instance?.Entities.OnHostStateRepeated(__instance);
}

// Every way a ProjectileShoot can fire; a remote copy only fires through the owner's ProjectileSpawn replay.
[HarmonyPatch]
public static class CoopRemoteProjectileGatePatch
{
    public static IEnumerable<MethodBase> TargetMethods()
    {
        var t = typeof(ProjectileShoot);
        var methods = new[]
        {
            AccessTools.Method(t, nameof(ProjectileShoot.Launch), new[] { typeof(GameObject) }),
            AccessTools.Method(t, nameof(ProjectileShoot.Launch), new[] { typeof(Il2CppSystem.Collections.Generic.List<GameObject>), typeof(Vector3) }),
            AccessTools.Method(t, nameof(ProjectileShoot.ShootSingle)),
            AccessTools.Method(t, nameof(ProjectileShoot.ShootHoming)),
            AccessTools.Method(t, nameof(ProjectileShoot.ShootCircle)),
            AccessTools.Method(t, nameof(ProjectileShoot.ShootSquare)),
            AccessTools.Method(t, nameof(ProjectileShoot.ShootCircleRadial)),
            AccessTools.Method(t, nameof(ProjectileShoot.ShootSquareRadial))
        };
        // A null target fails PatchAll for the whole mod, so a renamed overload only loses its own gate.
        foreach (var m in methods)
        {
            if (m != null) yield return m;
            else Plugin.Log.LogWarning("[COOP PATCH] ProjectileShoot fire method not found; its remote gate is skipped");
        }
    }

    public static bool Prefix(ProjectileShoot __instance) =>
        CoopManager.Instance?.Entities.ShouldBlockRemoteOutput(__instance) != true;
}

// Infantryman keeps its loaded projectiles in its own list and recycles them on exit,
// which would pull the owner's replayed volley back into the pool mid-flight.
[HarmonyPatch(typeof(Infantryman), nameof(Infantryman.CreateProjectile))]
public static class CoopInfantryCreateProjectilePatch
{
    public static bool Prefix(Infantryman __instance) =>
        CoopManager.Instance?.Entities.ShouldBlockRemoteOutput(__instance) != true;
}

[HarmonyPatch(typeof(RaycastShoot), nameof(RaycastShoot.UseRaycast))]
public static class CoopEnemyRaycastPatch
{
    public static bool Prefix(RaycastShoot __instance) =>
        CoopManager.Instance?.Entities.ShouldBlockRemoteOutput(__instance) != true;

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

// Melee damage to remote players is sent by the owner as MeleePlayerDamage.
[HarmonyPatch(typeof(AreaRaycastShoot), nameof(AreaRaycastShoot.UseAreaAttack))]
public static class CoopAreaAttackPatch
{
    public static bool Prefix(AreaRaycastShoot __instance) =>
        CoopManager.Instance?.Entities.ShouldBlockRemoteOutput(__instance) != true;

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
