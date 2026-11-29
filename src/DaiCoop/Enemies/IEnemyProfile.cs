using Daisen.AI;
using HonamiAnimationSystem.Runtime.Core;
using Il2CppInterop.Runtime.InteropTypes;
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
    void ReadAnimation(HonamiAnimator animator, out float speed);
    void ApplyAnimation(HonamiAnimator animator, float speed);
    EnemyVisionWithSuspicion GetVision(GameObject root);
    int GetMeleeDamage(GameObject root);
    bool TryUpdateCustomTarget(GameObject root, Transform host, Transform guest, out bool targetGuest);

    // The EnemyBase<T> component whose state machine AiStateSyncAspect replicates.
    Component GetBrain(GameObject root) => null;

    // Presentation Daisen runs from state Update, LateUpdate or hit handlers, none of which a paused remote copy reaches.
    void TickRemote(Component brain, Il2CppObjectBase state, float stateTime) { }
    void OnRemoteRepeat(Component brain, Il2CppObjectBase state) { }
    void OnRemoteRaycast(Component brain, Vector3 origin, Quaternion rotation) { }
    void OnRemoteProjectileLaunched(Component brain, Il2CppObjectBase state) { }
}
