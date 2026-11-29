using System.Collections.Generic;
using System.IO;
using Daisen.Enemy;
using Daisen.Services;
using UnityEngine;

namespace DaiCoop.Sync.Aspects;

// Auto-discovers standard Daisen combat components (ProjectileShoot, RaycastShoot, AreaRaycastShoot)
// on any NetworkEntity so new enemies get attack/projectile sync automatically.
internal sealed class CombatSyncAspect : ISyncAspect
{
    public List<ProjectileShoot> ProjectileShooters { get; }
    public List<RaycastShoot> RaycastShooters { get; }
    public AreaRaycastShoot[] AreaShooters { get; }

    public int MeleeSwingGeneration;
    public int MeleeLastAppliedGeneration = -1;
    public float MeleeLastHitAt = -1000f;

    public SyncAspectMask Mask => SyncAspectMask.Combat;

    public CombatSyncAspect(GameObject root)
    {
        ProjectileShooters = CollectProjectileShooters(root);
        RaycastShooters = CollectRaycastShooters(root);
        AreaShooters = root.GetComponentsInChildren<AreaRaycastShoot>(true);
    }

    public bool HasAnyShooters => ProjectileShooters.Count > 0 || RaycastShooters.Count > 0 || (AreaShooters != null && AreaShooters.Length > 0);

    public void ReturnHeldProjectiles()
    {
        for (int i = 0; i < ProjectileShooters.Count; i++)
            if (ProjectileShooters[i] != null) ProjectileShooters[i].ReturnAllProjectiles();
    }

    private static List<ProjectileShoot> CollectProjectileShooters(GameObject enemy)
    {
        var list = new List<ProjectileShoot>();
        void Add(ProjectileShoot s)
        {
            if (s == null) return;
            for (int i = 0; i < list.Count; i++) if (list[i].Pointer == s.Pointer) return;
            list.Add(s);
        }
        foreach (var s in enemy.GetComponentsInChildren<ProjectileShoot>(true)) Add(s);
        Add(enemy.GetComponentInChildren<Infantryman>(true)?.projectileShoot);
        Add(enemy.GetComponentInChildren<ArcDronePatamorph>(true)?.ProjectileShoot);
        Add(enemy.GetComponentInChildren<LineDronePatamorph>(true)?.deathProjectileShoot);
        return list;
    }

    private static List<RaycastShoot> CollectRaycastShooters(GameObject enemy)
    {
        var list = new List<RaycastShoot>();
        void Add(RaycastShoot s)
        {
            if (s == null) return;
            for (int i = 0; i < list.Count; i++) if (list[i].Pointer == s.Pointer) return;
            list.Add(s);
        }
        foreach (var s in enemy.GetComponentsInChildren<RaycastShoot>(true)) Add(s);
        Add(enemy.GetComponentInChildren<LineDronePatamorph>(true)?.RaycastShoot);
        return list;
    }

    public void OnAttached(NetworkEntity entity, bool isLocalAuthoritative) { }
    public void OnAuthorityChanged(NetworkEntity entity, bool isLocalAuthoritative) { }
    public void OnDetached(NetworkEntity entity) { }
    public bool HasDirtyState(NetworkEntity entity, bool forceFull) => false;
    public void WriteState(NetworkEntity entity, BinaryWriter writer) { }
    public void ReadState(NetworkEntity entity, BinaryReader reader) { }
    public void TickLocal(NetworkEntity entity, float dt) { }
    public void TickRemote(NetworkEntity entity, float dt) { }
}
