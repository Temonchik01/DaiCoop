using System;
using System.IO;
using Daisen.Services;
using UnityEngine;

namespace DaiCoop.Sync.Aspects;

internal sealed class HealthSyncAspect : ISyncAspect
{
    public Health Health { get; }
    public bool DamageUnblocked { get; private set; }
    private int _lastSentHp = -1;
    private bool _lastSentAlive = true;
    private bool _restoreBlockDamage;
    private bool _restoreBlockDie;

    public SyncAspectMask Mask => SyncAspectMask.Health;

    public HealthSyncAspect(Health health)
    {
        Health = health;
    }

    public bool IsAlive => Health != null && Health.gameObject.activeInHierarchy && Health.CurrentHealth > 0;

    public void OnAttached(NetworkEntity entity, bool isLocalAuthoritative)
    {
        if (!isLocalAuthoritative && Health != null)
        {
            Health.BlockDamage();
            DamageUnblocked = false;
        }
    }

    public void OnAuthorityChanged(NetworkEntity entity, bool isLocalAuthoritative) { }

    public void OnDetached(NetworkEntity entity)
    {
        if (!entity.Dead && !DamageUnblocked && Health != null)
        {
            try { Health.UnblockDamage(); DamageUnblocked = true; }
            catch (Exception ex) { Core.CoopLog.ThrottledWarn("SYNC", "unblock_dmg", 5f, $"Health.UnblockDamage failed on #{entity.NetId}: {ex.Message}"); }
        }
    }

    public bool HasDirtyState(NetworkEntity entity, bool forceFull)
    {
        bool alive = IsAlive;
        int hp = alive ? Health.CurrentHealth : 0;
        return forceFull || alive != _lastSentAlive || hp != _lastSentHp;
    }

    public void WriteState(NetworkEntity entity, BinaryWriter writer)
    {
        bool alive = IsAlive;
        int hp = alive ? Health.CurrentHealth : 0;
        _lastSentAlive = alive;
        _lastSentHp = hp;
        writer.Write(alive);
        writer.Write(hp);
        if (!alive && !entity.Dead)
        {
            entity.Dead = true;
            Plugin.Log.LogInfo($"[COOP SYNC] Host entity {entity.NetId} ({entity.Kind}) died");
        }
    }

    public void ReadState(NetworkEntity entity, BinaryReader reader)
    {
        bool alive = reader.ReadBoolean();
        int hp = reader.ReadInt32();
        if (Health == null || entity.Dead) return;
        if (!alive)
        {
            ApplyRemoteDeath(entity);
            return;
        }
        if (hp > 0) Health.currentHealth = hp;
    }

    // Runs Daisen's own hit pipeline (blood, reactions, hit markers, essence) on a copy this peer does not own.
    // Death belongs to the owner, so it stays blocked and the copy is kept alive until the owner's Death event.
    public void BeginLocalHit()
    {
        _restoreBlockDamage = Health._isBlockDamage;
        _restoreBlockDie = Health._isBlockDie;
        Health.UnblockDamage();
        Health.BlockDie();
    }

    public void EndLocalHit()
    {
        if (_restoreBlockDamage) Health.BlockDamage();
        if (!_restoreBlockDie) Health.UnblockDie();
        if (Health.currentHealth <= 0) Health.currentHealth = 1;
    }

    public void PlayRemoteHit(NetworkEntity entity, int damage, GameObject attacker, Vector3 hitPoint, Vector3 hitNormal, bool hasHitData)
    {
        if (Health == null || entity.Dead || !Health.IsAlive) return;
        BeginLocalHit();
        try
        {
            if (hasHitData) Health.Damage(damage, attacker, hitPoint, hitNormal);
            else Health.Damage(damage, attacker);
        }
        finally { EndLocalHit(); }
    }

    public void ApplyRemoteDeath(NetworkEntity entity)
    {
        if (Health == null || entity.Dead) return;
        if (!DamageUnblocked) { Health.UnblockDamage(); DamageUnblocked = true; }
        Health.UnblockDie();
        // The killing blow's Hit event lands just before Death and starts Daisen's damage cooldown, which would reject this.
        Health._nextDamageTime = 0f;
        Health.Damage(Math.Max(10000, Health.CurrentHealth + 1000), null);
        if (Health.CurrentHealth <= 0)
        {
            entity.Dead = true;
            // The owner's brain returns held projectiles in OnDisable on death (Infantryman.CleanupProjectiles), but this
            // paused copy is already disabled; its death shot was replayed from the held ones before the Death event arrived.
            entity.GetAspect<CombatSyncAspect>()?.ReturnHeldProjectiles();
            Plugin.Log.LogInfo($"[COOP SYNC] Guest entity {entity.NetId} ({entity.Kind}) died with host");
        }
    }

    public void TickLocal(NetworkEntity entity, float dt) { }
    public void TickRemote(NetworkEntity entity, float dt) { }
}
