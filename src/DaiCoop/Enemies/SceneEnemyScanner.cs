using System;
using System.Collections.Generic;
using DaiCoop.Core;
using Daisen.AI;
using Daisen.Level;
using Daisen.Player;
using Daisen.Services;
using UnityEngine;

namespace DaiCoop.Enemies;

// Discovers all enemies in Bloodstorm waves OR free-mode scenes (Training Spheres, Sandbox)
// automatically via Health + EnemyProfile/PhysicalNavAgent without hardcoding specific prefabs.
internal static class SceneEnemyScanner
{
    public readonly struct DiscoveredEnemy
    {
        public readonly int LocalIndex;
        public readonly GameObject Root;
        public readonly Health Health;
        public readonly string Kind;
        public readonly string HierarchyPath;

        public DiscoveredEnemy(int localIndex, GameObject root, Health health, string kind, string path)
        {
            LocalIndex = localIndex;
            Root = root;
            Health = health;
            Kind = kind;
            HierarchyPath = path;
        }
    }

    public static List<DiscoveredEnemy> CollectBloodstormEnemies(BloodstormManager manager)
    {
        var result = new List<DiscoveredEnemy>();
        var points = manager?.spawnPoints;
        if (points == null) return result;
        // Enemies bind one by one as Daisen activates them; a still-inactive spawn would read as dead to HealthSyncAspect.
        for (int i = 0; i < points.Length; i++)
        {
            var point = points[i];
            var enemy = point?.SpawnedEnemy;
            var health = point?.SpawnedEnemyHealth;
            if (enemy == null || health == null || !enemy.activeInHierarchy || !point.IsEnemyAlive || health.CurrentHealth <= 0) continue;
            var profile = EnemyProfileRegistry.FindFor(enemy);
            string kind = profile != null ? profile.Kind : EnemyProfileRegistry.NormalizeKind(enemy.name);
            result.Add(new DiscoveredEnemy(i, enemy, health, kind, CoopSession.HierarchyPath(enemy.transform)));
        }
        return result;
    }

    public static void CollectFreeSceneEnemies(
        string scene,
        Dictionary<int, DiscoveredEnemy> table,
        Dictionary<IntPtr, int> ids,
        ref int nextId,
        Func<Transform, bool> isTracked)
    {
        int cursor = nextId;
        foreach (var health in UnityEngine.Object.FindObjectsOfType<Health>())
        {
            if (health == null || !health.gameObject.activeInHierarchy || health.gameObject.scene.name != scene) continue;
            if (health.TryCast<PlayerHealth>() != null || health.CurrentHealth <= 0) continue;
            var root = health.gameObject;
            // Enemies spawned through SandboxSpawnModule already have a NetId of their own.
            if (ids.ContainsKey(root.Pointer) || isTracked(root.transform)) continue;

            var profile = EnemyProfileRegistry.FindFor(root);
            bool hasGenericAI = profile != null || root.GetComponentInChildren<PhysicalNavAgent>() != null;
            if (!hasGenericAI) continue;

            string kind = profile != null ? profile.Kind : EnemyProfileRegistry.NormalizeKind(root.name);
            int id = cursor++;
            ids[root.Pointer] = id;
            table[id] = new DiscoveredEnemy(id, root, health, kind, CoopSession.HierarchyPath(root.transform));
        }
        nextId = cursor;
    }
}
