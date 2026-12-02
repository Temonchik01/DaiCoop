using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using DaiCoop.Core;
using DaiCoop.Networking;
using DaiCoop.Visuals;
using HarmonyLib;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;

namespace DaiCoop;

[BepInPlugin("inter360.daisen.coop", "Daisen Coop", Version)]
public class Plugin : BasePlugin
{
    internal const string Version = "0.20.0";
    internal static new ManualLogSource Log;

    public override void Load()
    {
        Log = base.Log;
        CoopLog.Initialize(Log);
        CoopLog.Info("SESSION", $"DaiCoop v{Version} завантажено (proto v{CoopTransport.Version}). Хоткеї: F1 Створити | F2 Знайти | F3 Вийти | F4 Тест | F5 Буфер | F9 Дамп стану | F10 HUD");
        if (CoopLog.PreviousSessionCrashed)
            CoopLog.Warn("CRASH", "Попередня сесія завершилась аварійно! Лог попереднього запуску збережено у BepInEx/DaiCoop_session.prev.log");
        if (!string.IsNullOrEmpty(CoopLog.SessionLogPath))
            CoopLog.Info("SESSION", $"Файл логу сесії: {CoopLog.SessionLogPath}");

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
