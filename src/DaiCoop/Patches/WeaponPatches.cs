using System;
using DaiCoop.Core;
using Daisen.Weapon;
using HarmonyLib;

namespace DaiCoop.Patches;

[HarmonyPatch(typeof(BaseWeapon), nameof(BaseWeapon.ExecuteSingleShot))]
public static class WeaponShootPatch
{
    public static void Prefix(BaseWeapon __instance)
    {
        try { CoopManager.Instance?.WeaponSync.CaptureLocalWeaponAim(__instance); }
        catch (Exception ex) { CoopLog.Exception("WEAPON", "CaptureLocalWeaponAim", ex); }
    }

    public static void Postfix(BaseWeapon __instance)
    {
        try { CoopManager.Instance?.WeaponSync.OnLocalWeaponShoot(__instance); }
        catch (Exception ex) { CoopLog.Exception("WEAPON", "OnLocalWeaponShoot", ex); }
    }
}
