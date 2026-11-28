using DaiCoop.Core;
using Daisen.Player;
using HarmonyLib;

namespace DaiCoop.Patches;

[HarmonyPatch(typeof(PlayerController), nameof(PlayerController.Awake))]
public static class PlayerAwakePatch
{
    public static void Postfix(PlayerController __instance) =>
        CoopManager.Instance?.RegisterLocalPlayer(__instance);
}

[HarmonyPatch(typeof(PlayerHealth), nameof(PlayerHealth.OnDie))]
public static class CoopPlayerDeathPatch
{
    public static void Postfix(PlayerHealth __instance) =>
        CoopManager.Instance?.PlayerSync.OnLocalPlayerDeath(__instance);
}
