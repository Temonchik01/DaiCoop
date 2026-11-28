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
    public static void AttachDefaultAspects(NetworkEntity entity, bool isLocalAuthoritative)
    {
        var root = entity.Root;
        if (root == null) return;

        var profile = EnemyProfileRegistry.FindFor(root);

        // 1. Transform is always synced
        entity.AddAspect(new TransformSyncAspect(), isLocalAuthoritative);

        // 2. Rigidbody (props, ragdolls, MoveTool physics) — skip for AI enemies whose NavAgent drives position
        var health = root.GetComponentInParent<Health>() ?? root.GetComponentInChildren<Health>();
        bool isEnemyHealth = health != null && health.TryCast<PlayerHealth>() == null;
        bool hasAI = profile != null || root.GetComponentInChildren<PhysicalNavAgent>() != null;

        if (!hasAI)
        {
            var rb = root.GetComponent<Rigidbody>() ?? root.GetComponentInChildren<Rigidbody>();
            if (rb != null)
                entity.AddAspect(new RigidbodySyncAspect(rb), isLocalAuthoritative);
        }

        // 3. Health (any enemy or destructible with Health)
        if (isEnemyHealth)
            entity.AddAspect(new HealthSyncAspect(health), isLocalAuthoritative);

        // 4. HonamiAnimator (any enemy, HumanMannequin, or Hub NPC like Maria)
        var animator = profile?.GetAnimator(root) ?? root.GetComponentInChildren<HonamiAnimator>(true);
        var npcAction = root.GetComponentInChildren<HonamiNPCStaticAction>(true);
        if (animator != null)
            entity.AddAspect(new HonamiAnimatorSyncAspect(animator, profile, npcAction), isLocalAuthoritative);

        // 5. Combat (any entity with ProjectileShoot / RaycastShoot / AreaRaycastShoot)
        var combat = new CombatSyncAspect(root);
        if (combat.HasAnyShooters)
            entity.AddAspect(combat, isLocalAuthoritative);

        // 6. AI control (pause on guest, target host vs guest on host)
        if (hasAI)
            entity.AddAspect(new AIControlAspect(profile), isLocalAuthoritative);
    }
}
