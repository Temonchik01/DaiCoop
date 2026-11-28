using System.Collections.Generic;
using Daisen.AI;
using Daisen.Enemy;
using HonamiAnimationSystem.Runtime.Core;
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

    private sealed class CorpseProfile : IEnemyProfile
    {
        public string Kind => "Corpse";
        public bool StickyTarget => true;
        public bool Matches(GameObject root) => root.GetComponentInChildren<Corpse>() != null;
        public void SetAIPaused(GameObject root, bool pause) => root.GetComponentInChildren<Corpse>()?.SetAIPaused(pause);
        public HonamiAnimator GetAnimator(GameObject root) => root.GetComponentInChildren<CorpseAnimation>()?.animator;
        public Component GetAnimationDriver(GameObject root) => root.GetComponentInChildren<CorpseAnimation>();
        public void ReadAnimation(HonamiAnimator a, out float speed, out bool flag)
        {
            speed = a.GetFloat(CorpseAnimation.VelocityHash);
            flag = a.GetBool(CorpseAnimation.IsAgressionHash);
        }
        public void ApplyAnimation(HonamiAnimator a, float speed, bool flag)
        {
            a.SetFloat(CorpseAnimation.VelocityHash, speed);
            a.SetBool(CorpseAnimation.IsAgressionHash, flag);
        }
        public EnemyVisionWithSuspicion GetVision(GameObject root) => root.GetComponentInChildren<Corpse>()?.Vision;
        public int GetMeleeDamage(GameObject root) => root.GetComponentInChildren<Corpse>()?.Data?.PunchDamage ?? 0;
        public bool TryUpdateCustomTarget(GameObject root, Transform host, Transform guest, out bool targetGuest) { targetGuest = false; return false; }
    }

    private sealed class InfantrymanProfile : IEnemyProfile
    {
        public string Kind => "Infantryman";
        public bool Matches(GameObject root) => root.GetComponentInChildren<Infantryman>() != null;
        public void SetAIPaused(GameObject root, bool pause) => root.GetComponentInChildren<Infantryman>()?.SetAIPaused(pause);
        public HonamiAnimator GetAnimator(GameObject root) => root.GetComponentInChildren<InfantrymanAnimation>()?.animator;
        public Component GetAnimationDriver(GameObject root) => root.GetComponentInChildren<InfantrymanAnimation>();
        public void ReadAnimation(HonamiAnimator a, out float speed, out bool flag)
        {
            speed = a.GetFloat(InfantrymanAnimation.VelocityHash);
            flag = a.GetBool(InfantrymanAnimation.IsShootsHash);
        }
        public void ApplyAnimation(HonamiAnimator a, float speed, bool flag)
        {
            a.SetFloat(InfantrymanAnimation.VelocityHash, speed);
            a.SetBool(InfantrymanAnimation.IsShootsHash, flag);
        }
        public EnemyVisionWithSuspicion GetVision(GameObject root) => root.GetComponentInChildren<Infantryman>()?.Vision;
        public int GetMeleeDamage(GameObject root) => root.GetComponentInChildren<Infantryman>()?.Data?.PunchDamage ?? 0;
        public bool TryUpdateCustomTarget(GameObject root, Transform host, Transform guest, out bool targetGuest) { targetGuest = false; return false; }
    }

    private sealed class LineDroneProfile : IEnemyProfile
    {
        public string Kind => "LineDronePatamorph";
        public bool PrefersFarTarget => true;
        public bool Matches(GameObject root) => root.GetComponentInChildren<LineDronePatamorph>() != null;
        public void SetAIPaused(GameObject root, bool pause) => root.GetComponentInChildren<LineDronePatamorph>()?.SetAIPaused(pause);
        public HonamiAnimator GetAnimator(GameObject root) => null;
        public Component GetAnimationDriver(GameObject root) => null;
        public void ReadAnimation(HonamiAnimator a, out float speed, out bool flag) { speed = 0f; flag = false; }
        public void ApplyAnimation(HonamiAnimator a, float speed, bool flag) { }
        public EnemyVisionWithSuspicion GetVision(GameObject root) => root.GetComponentInChildren<LineDronePatamorph>()?.Vision;
        public int GetMeleeDamage(GameObject root) => 0;
        public bool TryUpdateCustomTarget(GameObject root, Transform host, Transform guest, out bool targetGuest) { targetGuest = false; return false; }
    }

    private sealed class ArcDroneProfile : IEnemyProfile
    {
        public string Kind => "ArcDronePatamorph";
        public bool Matches(GameObject root) => root.GetComponentInChildren<ArcDronePatamorph>() != null;
        public void SetAIPaused(GameObject root, bool pause) => root.GetComponentInChildren<ArcDronePatamorph>()?.SetAIPaused(pause);
        public HonamiAnimator GetAnimator(GameObject root) => null;
        public Component GetAnimationDriver(GameObject root) => null;
        public void ReadAnimation(HonamiAnimator a, out float speed, out bool flag) { speed = 0f; flag = false; }
        public void ApplyAnimation(HonamiAnimator a, float speed, bool flag) { }
        public EnemyVisionWithSuspicion GetVision(GameObject root) => root.GetComponentInChildren<ArcDronePatamorph>()?.Vision;
        public int GetMeleeDamage(GameObject root) => 0;
        public bool TryUpdateCustomTarget(GameObject root, Transform host, Transform guest, out bool targetGuest) { targetGuest = false; return false; }
    }

    private sealed class HumanMannequinProfile : IEnemyProfile
    {
        public string Kind => "HumanMannequin";
        public bool Matches(GameObject root) => root.GetComponentInChildren<HumanMannequin>() != null;
        public void SetAIPaused(GameObject root, bool pause)
        {
            var m = root.GetComponentInChildren<HumanMannequin>();
            if (m != null) m.enabled = !pause;
            var nav = root.GetComponentInChildren<PhysicalNavAgent>();
            if (nav != null) { if (pause) nav.Stop(); nav.enabled = !pause; }
        }
        public HonamiAnimator GetAnimator(GameObject root) => root.GetComponentInChildren<HumanMannequinAnimation>()?.animator;
        public Component GetAnimationDriver(GameObject root) => root.GetComponentInChildren<HumanMannequinAnimation>();
        public void ReadAnimation(HonamiAnimator a, out float speed, out bool flag)
        {
            speed = a.GetFloat(HumanMannequinAnimation.MoveYHash);
            flag = false;
        }
        public void ApplyAnimation(HonamiAnimator a, float speed, bool flag)
        {
            a.SetFloat(HumanMannequinAnimation.MoveYHash, speed);
        }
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
