using System;
using DaiCoop.Enemies;
using DaiCoop.Sync.Aspects;
using Daisen.AI;
using Daisen.NPC;
using Daisen.Player;
using Daisen.Services;
using HonamiAnimationSystem.Runtime.Core;
using UnityEngine;

namespace DaiCoop.Sync;

// Automatically inspects any GameObject and attaches all applicable ISyncAspects.
// Adding a new enemy, NPC, or prop in Daisen requires zero per-component sync boilerplate.
internal static class SyncAspectBuilder
{
    public static void AttachDefaultAspects(NetworkEntity entity, bool isLocalAuthoritative, Action<NetworkEntity, byte, bool> sendAiState)
    {
        var root = entity.Root;
        if (root == null) return;

        var profile = EnemyProfileRegistry.FindFor(root);
        entity.Profile = profile;
        var aiState = new AiStateSyncAspect(profile?.GetBrain(root), profile, sendAiState);

        // 1. Transform is always synced
        entity.AddAspect(new TransformSyncAspect(), isLocalAuthoritative);

        // 2. Rigidbody (props, ragdolls, MoveTool physics) — skip for AI enemies whose NavAgent drives position
        var health = root.GetComponentInParent<Health>() ?? root.GetComponentInChildren<Health>();
        bool isEnemyHealth = health != null && health.TryCast<PlayerHealth>() == null;
        bool hasAI = profile != null || root.GetComponentInChildren<PhysicalNavAgent>() != null;

        if (!hasAI)
        {
            var bodies = root.GetComponentsInChildren<Rigidbody>(true);
            if (bodies != null && bodies.Length > 0)
            {
                var arr = new Rigidbody[bodies.Length];
                for (int i = 0; i < bodies.Length; i++) arr[i] = bodies[i];
                entity.AddAspect(new RigidbodySyncAspect(arr, root.transform), isLocalAuthoritative);
            }
        }

        // 3. Health (any enemy or destructible with Health)
        if (isEnemyHealth)
            entity.AddAspect(new HealthSyncAspect(health), isLocalAuthoritative);

        // 4. HonamiAnimator (any enemy, HumanMannequin, or Hub NPC like Maria)
        var animator = profile?.GetAnimator(root) ?? root.GetComponentInChildren<HonamiAnimator>(true);
        var npcAction = root.GetComponentInChildren<HonamiNPCStaticAction>(true);
        if (animator != null)
            entity.AddAspect(new HonamiAnimatorSyncAspect(animator, profile, npcAction, aiState.IsValid), isLocalAuthoritative);

        // 5. Combat (any entity with ProjectileShoot / RaycastShoot / AreaRaycastShoot)
        var combat = new CombatSyncAspect(root);
        if (combat.HasAnyShooters)
            entity.AddAspect(combat, isLocalAuthoritative);

        // 6. AI control (pause on guest, target host vs guest on host)
        if (hasAI)
            entity.AddAspect(new AIControlAspect(profile), isLocalAuthoritative);

        // 7. Movers (nav agents, flying handlers) stand down on peers that do not own the entity
        var body = new RemoteBodyAspect(root);
        if (body.IsValid)
            entity.AddAspect(body, isLocalAuthoritative);

        // 8. AI state machine replication; after AI control so remote copies are already paused when locked
        if (aiState.IsValid)
            entity.AddAspect(aiState, isLocalAuthoritative);
    }
}
