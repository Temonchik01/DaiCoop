using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using BepInEx;
using BepInEx.Logging;
using UnityEngine;

namespace DaiCoop.Core;

internal static class CoopLog
{
    private const int RingCapacity = 120;
    private const string CleanExitMarker = "=== DAICOOP CLEAN EXIT ===";

    private sealed class ThrottleEntry
    {
        public float LastLoggedAt;
        public int Suppressed;
    }

    private static readonly object Sync = new();
    private static readonly string[] Ring = new string[RingCapacity];
    private static readonly Dictionary<string, ThrottleEntry> Throttles = new(StringComparer.Ordinal);

    private static ManualLogSource _source;
    private static StreamWriter _fileWriter;
    private static string _logPath;
    private static int _ringHead;
    private static int _ringCount;
    private static bool _initialized;
    private static bool _hooksInstalled;
    private static bool _insideUnityLog;

    private static Func<string> _roleProvider;
    private static Func<string> _sceneProvider;
    private static Func<string> _crashStateProvider;

    public static string SessionLogPath => _logPath;
    public static bool PreviousSessionCrashed { get; private set; }

    public static void Initialize(ManualLogSource source)
    {
        lock (Sync)
        {
            _source = source;
            if (_initialized) return;
            _initialized = true;
            OpenSessionFile();
        }
        InstallGlobalHooks();
    }

    public static void BindContext(Func<string> roleProvider, Func<string> sceneProvider, Func<string> crashStateProvider)
    {
        lock (Sync)
        {
            _roleProvider = roleProvider;
            _sceneProvider = sceneProvider;
            _crashStateProvider = crashStateProvider;
        }
    }

    public static void Info(string category, string message) => Write(LogLevel.Info, category, message);
    public static void Warn(string category, string message) => Write(LogLevel.Warning, category, message);
    public static void Error(string category, string message) => Write(LogLevel.Error, category, message);

    public static void Exception(string category, string context, Exception ex)
    {
        if (ex == null) return;
        string key = $"{category}:{context}:{ex.GetType().Name}:{ex.Message}";
        Throttled(LogLevel.Error, category, key, 5f, $"{context}: {ex}");
    }

    public static void ThrottledInfo(string category, string key, float intervalSec, string message) =>
        Throttled(LogLevel.Info, category, key, intervalSec, message);

    public static void ThrottledWarn(string category, string key, float intervalSec, string message) =>
        Throttled(LogLevel.Warning, category, key, intervalSec, message);

    public static void ThrottledError(string category, string key, float intervalSec, string message) =>
        Throttled(LogLevel.Error, category, key, intervalSec, message);

    public static void Throttled(LogLevel level, string category, string key, float intervalSec, string message)
    {
        float now = SafeRealtime();
        int suppressed = 0;
        lock (Sync)
        {
            if (Throttles.TryGetValue(key, out var entry))
            {
                if (now - entry.LastLoggedAt < intervalSec)
                {
                    entry.Suppressed++;
                    return;
                }
                suppressed = entry.Suppressed;
                entry.Suppressed = 0;
                entry.LastLoggedAt = now;
            }
            else
            {
                if (Throttles.Count > 512) Throttles.Clear();
                Throttles[key] = new ThrottleEntry { LastLoggedAt = now };
            }
        }

        string finalMsg = suppressed > 0 ? $"{message} (+{suppressed} similar)" : message;
        Write(level, category, finalMsg);
    }

    public static void DumpBreadcrumbs(string reason, int maxLines = 40)
    {
        var sb = new StringBuilder(2048);
        sb.AppendLine($"=== DAICOOP DIAGNOSTIC DUMP ({reason}) ===");
        string state = SafeInvoke(_crashStateProvider);
        if (!string.IsNullOrEmpty(state))
            sb.AppendLine(state);

        sb.AppendLine("--- Recent Events ---");
        lock (Sync)
        {
            int count = Math.Min(_ringCount, maxLines);
            int start = (_ringHead - count + RingCapacity) % RingCapacity;
            for (int i = 0; i < count; i++)
            {
                string line = Ring[(start + i) % RingCapacity];
                if (!string.IsNullOrEmpty(line))
                    sb.AppendLine(line);
            }
        }
        sb.Append("=== END DIAGNOSTIC DUMP ===");

        string dump = sb.ToString();
        WriteRaw(LogLevel.Info, dump);
    }

    private static void Write(LogLevel level, string category, string message)
    {
        string role = SafeInvoke(_roleProvider) ?? "SOLO";
        string scene = SafeInvoke(_sceneProvider);
        string header = string.IsNullOrEmpty(scene) ? $"[{role}][{category}]" : $"[{role}|{scene}][{category}]";
        string formatted = $"{header} {message}";
        WriteRaw(level, formatted);
    }

    private static void WriteRaw(LogLevel level, string formatted)
    {
        string timestamped = $"[{DateTime.Now:HH:mm:ss.fff}][{ShortLevel(level)}] {formatted}";
        lock (Sync)
        {
            Ring[_ringHead] = timestamped;
            _ringHead = (_ringHead + 1) % RingCapacity;
            if (_ringCount < RingCapacity) _ringCount++;

            if (_fileWriter != null)
            {
                try { _fileWriter.WriteLine(timestamped); }
                catch { }
            }
        }

        if (_source == null) return;
        switch (level)
        {
            case LogLevel.Fatal:
            case LogLevel.Error:
                _source.LogError(formatted);
                break;
            case LogLevel.Warning:
                _source.LogWarning(formatted);
                break;
            default:
                _source.LogInfo(formatted);
                break;
        }
    }

    private static void OpenSessionFile()
    {
        try
        {
            string root = Paths.BepInExRootPath;
            if (string.IsNullOrEmpty(root)) return;
            _logPath = Path.Combine(root, "DaiCoop_session.log");
            string prevPath = Path.Combine(root, "DaiCoop_session.prev.log");

            if (File.Exists(_logPath))
            {
                PreviousSessionCrashed = !FileContainsCleanExit(_logPath);
                try { File.Copy(_logPath, prevPath, true); }
                catch { }
            }

            // AutoFlush guarantees the latest lines reach disk even on a hard native crash.
            _fileWriter = new StreamWriter(_logPath, false, new UTF8Encoding(false))
            {
                AutoFlush = true
            };
            _fileWriter.WriteLine($"=== DAICOOP v{Plugin.Version} SESSION START {DateTime.Now:yyyy-MM-dd HH:mm:ss} ===");
            if (PreviousSessionCrashed)
                _fileWriter.WriteLine($"[WARN] Previous session did not exit cleanly. See: {prevPath}");
        }
        catch (Exception ex)
        {
            _source?.LogWarning($"[COOP LOG] Failed to open session log file: {ex.Message}");
        }
    }

    private static bool FileContainsCleanExit(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            long tailSize = Math.Min(fs.Length, 512);
            fs.Seek(-tailSize, SeekOrigin.End);
            using var reader = new StreamReader(fs, Encoding.UTF8);
            return reader.ReadToEnd().Contains(CleanExitMarker, StringComparison.Ordinal);
        }
        catch
        {
            return true;
        }
    }

    private static void InstallGlobalHooks()
    {
        if (_hooksInstalled) return;
        _hooksInstalled = true;

        try
        {
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            {
                string exText = e.ExceptionObject?.ToString() ?? "<null>";
                Write(LogLevel.Fatal, "CRASH", $"UnhandledException (terminating={e.IsTerminating}): {exText}");
                DumpBreadcrumbs("UnhandledException", 60);
            };
        }
        catch (Exception ex) { Warn("CRASH", $"Failed to hook AppDomain.UnhandledException: {ex.Message}"); }

        try
        {
            TaskScheduler.UnobservedTaskException += (_, e) =>
            {
                ThrottledError("CRASH", "unobserved_task:" + e.Exception?.GetType().Name, 5f,
                    $"UnobservedTaskException: {e.Exception}");
            };
        }
        catch (Exception ex) { Warn("CRASH", $"Failed to hook UnobservedTaskException: {ex.Message}"); }

        try
        {
            Application.add_logMessageReceived(new Action<string, string, LogType>(OnUnityLog));
        }
        catch (Exception ex) { Warn("CRASH", $"Failed to hook Application.logMessageReceived: {ex.Message}"); }

        try
        {
            Application.add_quitting(new Action(OnApplicationQuitting));
        }
        catch (Exception ex) { Warn("CRASH", $"Failed to hook Application.quitting: {ex.Message}"); }
    }

    private static void OnUnityLog(string condition, string stackTrace, LogType type)
    {
        if (_insideUnityLog) return;
        if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
        if (string.IsNullOrEmpty(condition)) return;

        _insideUnityLog = true;
        try
        {
            string trimmedStack = FormatCompactStack(stackTrace);
            string msg = string.IsNullOrEmpty(trimmedStack)
                ? $"[{type}] {condition}"
                : $"[{type}] {condition}\n{trimmedStack}";
            string key = $"unity:{type}:{(condition.Length > 80 ? condition.Substring(0, 80) : condition)}";
            Throttled(LogLevel.Error, "UNITY", key, 4f, msg);
        }
        finally
        {
            _insideUnityLog = false;
        }
    }

    private static void OnApplicationQuitting()
    {
        lock (Sync)
        {
            if (_fileWriter != null)
            {
                try
                {
                    _fileWriter.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}][INFO] {CleanExitMarker}");
                    _fileWriter.Flush();
                    _fileWriter.Dispose();
                    _fileWriter = null;
                }
                catch { }
            }
        }
    }

    private static string FormatCompactStack(string stackTrace)
    {
        if (string.IsNullOrWhiteSpace(stackTrace)) return string.Empty;
        string[] lines = stackTrace.Split('\n');
        int take = Math.Min(lines.Length, 4);
        var sb = new StringBuilder(256);
        for (int i = 0; i < take; i++)
        {
            string line = lines[i].Trim();
            if (line.Length == 0) continue;
            if (sb.Length > 0) sb.Append('\n');
            sb.Append("  at ").Append(line);
        }
        return sb.ToString();
    }

    private static string ShortLevel(LogLevel level) => level switch
    {
        LogLevel.Fatal => "FTL",
        LogLevel.Error => "ERR",
        LogLevel.Warning => "WRN",
        _ => "INF"
    };

    private static float SafeRealtime()
    {
        try { return Time.realtimeSinceStartup; }
        catch { return (float)(Environment.TickCount64 * 0.001); }
    }

    private static string SafeInvoke(Func<string> fn)
    {
        if (fn == null) return null;
        try { return fn(); }
        catch { return null; }
    }
}
