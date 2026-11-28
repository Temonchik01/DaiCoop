using Daisen.AI;
using HonamiAnimationSystem.Runtime.Core;
using UnityEngine;

namespace DaiCoop.Enemies;

// Optional specialization profile for enemies with non-standard animation parameters,
// melee damage, or targeting rules. Any enemy without a profile still works via generic aspects.
internal interface IEnemyProfile
{
    string Kind { get; }
    bool StickyTarget => false;
    bool PrefersFarTarget => false;
    bool Matches(GameObject root);
    void SetAIPaused(GameObject root, bool pause);
    HonamiAnimator GetAnimator(GameObject root);
    Component GetAnimationDriver(GameObject root);
    void ReadAnimation(HonamiAnimator animator, out float speed, out bool flag);
    void ApplyAnimation(HonamiAnimator animator, float speed, bool flag);
    EnemyVisionWithSuspicion GetVision(GameObject root);
    int GetMeleeDamage(GameObject root);
    bool TryUpdateCustomTarget(GameObject root, Transform host, Transform guest, out bool targetGuest);
}
