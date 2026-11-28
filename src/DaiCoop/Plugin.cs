using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using DaiCoop.Core;
using DaiCoop.Visuals;
using HarmonyLib;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;

namespace DaiCoop;

[BepInPlugin("inter360.daisen.coop", "Daisen Coop", Version)]
public class Plugin : BasePlugin
{
    internal const string Version = "0.18.0";
    internal static new ManualLogSource Log;

    public override void Load()
    {
        Log = base.Log;
        Log.LogInfo($"DaiCoop v{Version} завантажено! (F1: Створити, F2: Знайти, F3: Вийти, F4: Тест, F5: Вхід з буфера, F10: HUD)");

        ClassInjector.RegisterTypeInIl2Cpp<CoopManager>();
        ClassInjector.RegisterTypeInIl2Cpp<TracerFade>();

        var go = new GameObject("DaiCoop_Manager");
        UnityEngine.Object.DontDestroyOnLoad(go);
        go.hideFlags = HideFlags.HideAndDontSave;
        go.AddComponent<CoopManager>();

        var harmony = new Harmony("inter360.dai.coop");
        harmony.PatchAll();
    }
}
