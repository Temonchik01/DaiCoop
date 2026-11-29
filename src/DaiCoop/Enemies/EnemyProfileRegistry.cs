using System;
using System.Collections.Generic;
using Daisen.AI;
using Daisen.Enemy;
using HonamiAnimationSystem.Runtime.Core;
using Il2CppInterop.Runtime.InteropTypes;
using UnityEngine;

namespace DaiCoop.Enemies;

internal static class EnemyProfileRegistry
{
    private static readonly List<IEnemyProfile> Profiles = new()
    {
        new CorpseProfile(),
        new InfantrymanProfile(),
        new LineDroneProfile(),
        new ArcDroneProfile(),
        new HumanMannequinProfile()
    };

    public static void Register(IEnemyProfile profile)
    {
        if (profile != null) Profiles.Add(profile);
    }

    public static IEnemyProfile FindFor(GameObject root)
    {
        if (root == null) return null;
        for (int i = 0; i < Profiles.Count; i++)
            if (Profiles[i].Matches(root)) return Profiles[i];
        return null;
    }

    public static IEnemyProfile FindByKind(string kind)
    {
        if (string.IsNullOrEmpty(kind)) return null;
        string normalized = NormalizeKind(kind);
        for (int i = 0; i < Profiles.Count; i++)
            if (Profiles[i].Kind == normalized) return Profiles[i];
        return null;
    }

    public static string NormalizeKind(string name) => name switch
    {
        "Corpse (Clone)" or "Corpse" => "Corpse",
        "Infantryman (Clone)" or "Infantryman" => "Infantryman",
        "LineDronePatamorph (Clone)" or "LineDronePatamorph" => "LineDronePatamorph",
        "DronePatamorph (Clone)" or "DronePatamorph" or "ArcDronePatamorph" => "ArcDronePatamorph",
        "HumanMannequin (Clone)" or "HumanMannequin" => "HumanMannequin",
        _ => name
    };

    private static bool Is(Il2CppObjectBase a, Il2CppObjectBase b) => a != null && b != null && a.Pointer == b.Pointer;

    private sealed class CorpseProfile : IEnemyProfile
    {
        public string Kind => "Corpse";
        public bool StickyTarget => true;
        public bool Matches(GameObject root) => root.GetComponentInChildren<Corpse>() != null;
        public void SetAIPaused(GameObject root, bool pause) => root.GetComponentInChildren<Corpse>()?.SetAIPaused(pause);
        public Component GetBrain(GameObject root) => root.GetComponentInChildren<Corpse>();
        public HonamiAnimator GetAnimator(GameObject root) => root.GetComponentInChildren<CorpseAnimation>()?.animator;
        public Component GetAnimationDriver(GameObject root) => root.GetComponentInChildren<CorpseAnimation>();
        public void ReadAnimation(HonamiAnimator a, out float speed) => speed = a.GetFloat(CorpseAnimation.VelocityHash);
        public void ApplyAnimation(HonamiAnimator a, float speed) => a.SetFloat(CorpseAnimation.VelocityHash, speed);
        public EnemyVisionWithSuspicion GetVision(GameObject root) => root.GetComponentInChildren<Corpse>()?.Vision;
        public int GetMeleeDamage(GameObject root) => root.GetComponentInChildren<Corpse>()?.Data?.PunchDamage ?? 0;
        public bool TryUpdateCustomTarget(GameObject root, Transform host, Transform guest, out bool targetGuest) { targetGuest = false; return false; }
    }

    private sealed class InfantrymanProfile : IEnemyProfile
    {
        public string Kind => "Infantryman";
        public bool Matches(GameObject root) => root.GetComponentInChildren<Infantryman>() != null;
        public void SetAIPaused(GameObject root, bool pause) => root.GetComponentInChildren<Infantryman>()?.SetAIPaused(pause);
        public Component GetBrain(GameObject root) => root.GetComponentInChildren<Infantryman>();
        public HonamiAnimator GetAnimator(GameObject root) => root.GetComponentInChildren<InfantrymanAnimation>()?.animator;
        public Component GetAnimationDriver(GameObject root) => root.GetComponentInChildren<InfantrymanAnimation>();
        public void ReadAnimation(HonamiAnimator a, out float speed) => speed = a.GetFloat(InfantrymanAnimation.VelocityHash);
        public void ApplyAnimation(HonamiAnimator a, float speed) => a.SetFloat(InfantrymanAnimation.VelocityHash, speed);
        public EnemyVisionWithSuspicion GetVision(GameObject root) => root.GetComponentInChildren<Infantryman>()?.Vision;
        public int GetMeleeDamage(GameObject root) => root.GetComponentInChildren<Infantryman>()?.Data?.PunchDamage ?? 0;
        public bool TryUpdateCustomTarget(GameObject root, Transform host, Transform guest, out bool targetGuest) { targetGuest = false; return false; }

        // Firing re-notifies the shoot state with IsShooted set, which switches the animation from aim to shot.
        public void OnRemoteRepeat(Component brain, Il2CppObjectBase state)
        {
            var man = brain.TryCast<Infantryman>();
            if (man == null || !Is(state, man.ShootState)) return;
            man.ShootState.IsShooted = true;
            man.NotifyStateEnter(man.ShootState);
        }
    }

    private sealed class LineDroneProfile : IEnemyProfile
    {
        private const float BeamRange = 100f;

        public string Kind => "LineDronePatamorph";
        public bool PrefersFarTarget => true;
        public bool Matches(GameObject root) => root.GetComponentInChildren<LineDronePatamorph>() != null;
        public void SetAIPaused(GameObject root, bool pause) => root.GetComponentInChildren<LineDronePatamorph>()?.SetAIPaused(pause);
        public Component GetBrain(GameObject root) => root.GetComponentInChildren<LineDronePatamorph>();
        public HonamiAnimator GetAnimator(GameObject root) => null;
        public Component GetAnimationDriver(GameObject root) => null;
        public void ReadAnimation(HonamiAnimator a, out float speed) => speed = 0f;
        public void ApplyAnimation(HonamiAnimator a, float speed) { }
        public EnemyVisionWithSuspicion GetVision(GameObject root) => root.GetComponentInChildren<LineDronePatamorph>()?.Vision;
        public int GetMeleeDamage(GameObject root) => 0;
        public bool TryUpdateCustomTarget(GameObject root, Transform host, Transform guest, out bool targetGuest) { targetGuest = false; return false; }

        // The aim ramp and charge cue live in the aim state's Update and the beam in the drone's LateUpdate,
        // neither of which runs while the drone is paused.
        public void TickRemote(Component brain, Il2CppObjectBase state, float stateTime)
        {
            var drone = brain.TryCast<LineDronePatamorph>();
            if (drone == null) return;
            if (Is(state, drone.ShootState) && !drone.ShootState.HasShot)
            {
                float total = drone.GetModifiedStartShoot();
                float left = Mathf.Max(0f, total - stateTime);
                drone.UpdateAimingVisual(left);
                if (drone.Sfx != null) drone.Sfx.UpdateCharge(left, total);
            }
            drone.LateUpdate();
        }

        // The shot trail is drawn by the drone's OnRayHit handler, which is unsubscribed while it is paused.
        public void OnRemoteRaycast(Component brain, Vector3 origin, Quaternion rotation)
        {
            var drone = brain.TryCast<LineDronePatamorph>();
            if (drone == null) return;
            drone.ShootState._hasShot = true;
            Vector3 forward = rotation * Vector3.forward;
            Vector3 end = Physics.Raycast(origin, forward, out RaycastHit hit, BeamRange, drone.aimingLayerMask)
                ? hit.point : origin + forward * BeamRange;
            drone.ShowShotTrail(end);
            if (drone.Sfx != null) drone.Sfx.OnShoot();
        }
    }

    private sealed class ArcDroneProfile : IEnemyProfile
    {
        private int _shotgunSfxFrame = -1;
        private IntPtr _shotgunSfxDrone;

        public string Kind => "ArcDronePatamorph";
        public bool Matches(GameObject root) => root.GetComponentInChildren<ArcDronePatamorph>() != null;
        public void SetAIPaused(GameObject root, bool pause) => root.GetComponentInChildren<ArcDronePatamorph>()?.SetAIPaused(pause);
        public Component GetBrain(GameObject root) => root.GetComponentInChildren<ArcDronePatamorph>();
        public HonamiAnimator GetAnimator(GameObject root) => null;
        public Component GetAnimationDriver(GameObject root) => null;
        public void ReadAnimation(HonamiAnimator a, out float speed) => speed = 0f;
        public void ApplyAnimation(HonamiAnimator a, float speed) { }
        public EnemyVisionWithSuspicion GetVision(GameObject root) => root.GetComponentInChildren<ArcDronePatamorph>()?.Vision;
        public int GetMeleeDamage(GameObject root) => 0;
        public bool TryUpdateCustomTarget(GameObject root, Transform host, Transform guest, out bool targetGuest) { targetGuest = false; return false; }

        // The shotgun state refills its orbs from Update between volleys.
        public void OnRemoteRepeat(Component brain, Il2CppObjectBase state)
        {
            var drone = brain.TryCast<ArcDronePatamorph>();
            if (drone == null || !Is(state, drone.ShotgunState)) return;
            drone.ClearNormalProjectiles();
            drone.CreateShotgunProjectiles();
        }

        // Each state plays its launch cue from Update; a shotgun volley launches every orb in one frame but plays once.
        public void OnRemoteProjectileLaunched(Component brain, Il2CppObjectBase state)
        {
            var drone = brain.TryCast<ArcDronePatamorph>();
            if (drone == null || drone.Sfx == null) return;
            if (Is(state, drone.ShootState)) drone.Sfx.OnShoot();
            else if (Is(state, drone.FrustrationState)) drone.Sfx.OnFrustrationShoot();
            else if (Is(state, drone.ShotgunState) && (_shotgunSfxFrame != Time.frameCount || _shotgunSfxDrone != drone.Pointer))
            {
                _shotgunSfxFrame = Time.frameCount;
                _shotgunSfxDrone = drone.Pointer;
                drone.Sfx.OnShotgunShoot();
            }
        }
    }

    private sealed class HumanMannequinProfile : IEnemyProfile
    {
        public string Kind => "HumanMannequin";
        public bool Matches(GameObject root) => root.GetComponentInChildren<HumanMannequin>() != null;
        public void SetAIPaused(GameObject root, bool pause)
        {
            var m = root.GetComponentInChildren<HumanMannequin>();
            if (m != null) m.enabled = !pause;
        }
        public HonamiAnimator GetAnimator(GameObject root) => root.GetComponentInChildren<HumanMannequinAnimation>()?.animator;
        public Component GetAnimationDriver(GameObject root) => root.GetComponentInChildren<HumanMannequinAnimation>();
        public void ReadAnimation(HonamiAnimator a, out float speed) => speed = a.GetFloat(HumanMannequinAnimation.MoveYHash);
        public void ApplyAnimation(HonamiAnimator a, float speed) => a.SetFloat(HumanMannequinAnimation.MoveYHash, speed);
        public EnemyVisionWithSuspicion GetVision(GameObject root) => null;
        public int GetMeleeDamage(GameObject root) => 0;
        public bool TryUpdateCustomTarget(GameObject root, Transform host, Transform guest, out bool targetGuest)
        {
            targetGuest = false;
            var m = root.GetComponentInChildren<HumanMannequin>();
            if (m == null) return false;
            float hDist = (root.transform.position - host.position).sqrMagnitude;
            float gDist = (root.transform.position - guest.position).sqrMagnitude;
            targetGuest = gDist < hDist;
            Transform nearest = targetGuest ? guest : host;
            if (m.Threat != null && m.Threat.Pointer != nearest.Pointer)
                m._Threat_k__BackingField = nearest;
            return true;
        }
    }
}
