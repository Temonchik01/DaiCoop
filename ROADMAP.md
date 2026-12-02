# DaiCoop Roadmap

This document outlines the development roadmap for **DaiCoop**, the co-op multiplayer mod for **Daisen** (BepInEx 6 / Unity IL2CPP / Steamworks P2P).

---

## Recently Completed (`v0.19.0` and `main`)

- [x] **3+ Player Multiplayer Foundation** (`PeerState`, multi-peer `CoopSession`, `CoopTransport.SendBatch`, sender-aware `PacketRouter`, multi-peer wave & target tracking)
- [x] **Native In-Game UI & Partner HUD** (`CoopHud`, `CoopUiFactory`, `PartnerNativeHud` with world-space nameplates, lobby ID input, clipboard copy/paste)
- [x] **Unity Input System Migration** (`Keyboard.current` for hotkeys and numeric lobby ID input, isolated `Win32Clipboard`)
- [x] **Automatic Host Scene Sync on Join** (`HostScene` packet, `daicoop_scene` lobby metadata, automatic save-profile selection via `EnsureProfileForScene`)
- [x] **Network Sync Performance Optimizations** (reusable entity/peer/packet buffers, change-driven `WaveProgress`, idle transform skip, `StickyTarget` visibility caching)
- [x] **Diagnostics & Crash-Safe Logging** (`CoopLog`, auto-flushed `BepInEx/DaiCoop_session.log`, Unity/AppDomain crash hooks, `F9` state dump, periodic sync heartbeat, PR CI & `CODEOWNERS`)
- [x] **Enemy AI State Machine Replication & Smooth Motion** (`AiStateSyncAspect`, `RemoteBodyAspect`, buffered timestamped `TransformSyncAspect`, multi-layer hash-based `HonamiAnimatorSyncAspect`, immediate hit feedback & authoritative death, protocol `v28`)
- [x] **Sandbox Dropped-Item Pickup Despawn** (`CoopDroppedItemPickupPatch` for `DroppedItemInteract`, see #6)
- [x] **Weapon Reset on Scene Transitions** (clears arena weapons when returning to `BloodstormHUB`, see #16)

---

## Milestone 1: `v0.20.0` - Combat Stability, Bloodstorm Sync & Protocol v28

Focus: lock in a rock-solid release on top of protocol `v28` and eliminate remaining core combat and wave desyncs.

- [x] **Protocol v28 Release Hardening**
  - Update `CoopSession.LobbyFilterKey` to match `CoopTransport.Version` (`daicoop_v28`) so incompatible builds cannot join each other's lobbies.
  - Reset `TransformSyncAspect` sample buffer and clock offset (`_count`, `_hasClockOffset`) whenever entity ownership changes (`LastSnapshotSender`).
  - Wrap `HealthSyncAspect.PlayRemoteHit`, `GuestHit` damage application, and `AiStateSyncAspect.ApplyRemote` in `try/finally` guards so exceptions cannot leave entities stuck in blocked/unlocked states.
- [x] **Fix Sandbox Enemy Double-Registration**
  - Prevent `SceneEnemyScanner.CollectFreeSceneEnemies` from re-registering enemies already tracked by `SandboxSpawnModule`.
- [x] **Time Scale, Pause & Hit-Stop Isolation**
  - Patch `PauseManager` and `TimeManager.SlowDownTime` in active co-op sessions so local pause or hit-stop does not freeze or drift network simulation and timers.
- [x] **Bloodstorm Wave Determinism & Early Binding**
  - Pause guest enemy AI as soon as enemies spawn (rather than waiting for `_isSpawning` / `_pendingSpawns` to finish) and clean up unbound phantom enemies so waves can never softlock.
- [x] **Verify & Close Resolved Issues**
  - Re-test and close #6 (pickup despawn across all spawnable pickup types) and #16 (Office weapon visibility).

---

## Milestone 2: `v0.21.0` - Full Sandbox Co-op

Focus: resolve all remaining Sandbox synchronization issues (#9, #3, #4).

- [ ] **Full `MoveTool` Synchronization (#9)**
  - Track and replicate grabbed child `Rigidbody` transforms (fixing ragdolls like `Maria_Ragdoll` and multi-body props).
  - Set non-authoritative `Rigidbody` components kinematic immediately in `RigidbodySyncAspect.OnAttached` so local physics never fights remote snapshots.
  - Sync `FreezeAndRelease` (`AltShoot`) frozen states and transfer ownership by `OwnerSteamId` for 3-4 player lobbies.
  - Register deterministic pre-existing Sandbox scene props so `MoveTool` works on map objects as well as spawned items.
- [ ] **`BuilderTool` (`EditableBlock`) Synchronization (#3)**
  - Add `BuilderSyncModule` with Harmony patches on `BuilderTool` / `EditableBlock` creation, face extrusion, and deletion.
  - Introduce reliable `BlockSpawn`, `BlockUpdate`, and `BlockDelete` packets with host-assigned IDs and full block-state sync for late-joining peers.
- [ ] **`ToolPanel` Permissions & World Settings Sync (#4)**
  - Restrict `ToolPanelManager` access for guests to prevent local-only world desyncs.
  - Broadcast host world-level actions (`TimeScaleModule`, `AIToggleModule`, `BlockAIMovementModule`, `KillEnemiesModule`, `KillSpawnedObjectsModule`, `RebuildNavMeshModule`) to all peers.
- [ ] **Player Respawn Instead of Scene Restart**
  - Sandbox has no `CheckpointSystem`: on death `CombatPlayer`'s `DeathScreen` opens, and "Try Again" (`ChangeSceneGameOverUI.LoadScene` + `DeathTransition` -> `LoadSceneUI.LoadSceneByString("SceneLoader")`) reloads the whole scene, wiping spawned props and desyncing the lobby. In a co-op Sandbox session, intercept "Try Again" and respawn only the dead player in place.
  - Revive locally the way `CheckpointSystem.RevivePlayer` does (`PlayerHealth.ResetDeathState`, `PlayerController.RemoveBlocker` / `FullEnable`, re-enable `CharacterController`, `Slide`, `PlayerJump`, `FPSCamera`, `PauseManager.UnblockPause`), restore health, re-equip the weapon disabled by `PlayerHealth.OnDie`, hide the `DeathScreen`, and move the player to the Sandbox spawn pose recorded on scene load.
  - Broadcast the respawn so peers revive the remote player visual at the new position (today they only see the `dead` flag in `PlayerState`).

---

## Milestone 3: `v0.22.0` - Full Training Spheres Co-op Integration

Focus: make all Training Sphere levels (`Tutorial`, `Ignis`, `Lumen`, `Arx`, `TheBulk`) fully playable and synchronized in co-op.

- [ ] **Shared Server Charging & Objective Progress**
  - Synchronize server charging progress, active/paused state, and completion across all players in the lobby.
- [ ] **All-Players-Present Elevators & Transition Gates**
  - Require all players to be inside the elevator / exit zone before the elevator departs or transition buttons and triggers (`TrainingLevelCompleteTrigger`, `TrainingSphereEndSequenceTrigger`) activate, with a clear HUD indicator showing waiting players.
- [ ] **Shared Enemies & Level Interactions**
  - Fully synchronize enemies, scripted encounter spawns, doors, buttons, and triggers across all Training Sphere levels without duplicate or unbound AI.
- [ ] **Host-Authoritative Completion, Cutscenes & Checkpoints**
  - Synchronize `TrainingSphereEndScreen`, `HonamiDirector` completion sequences, the `TheBulk` redirect roll, and co-op death / checkpoint respawn rules.

---

## Milestone 4: `v0.23.0` - Gameplay Features & UX Polish

Focus: deliver community-requested features (#17, #7, #8).

- [ ] **Friendly Fire Toggle (#17)**
  - Add a host-controlled Friendly Fire setting synced via lobby metadata / session state.
  - Enable hit detection on remote player visuals and forward player-vs-player damage when enabled.
- [ ] **Integrated Multiplayer Settings & Lobby Browser (#7)**
  - Add a dedicated Multiplayer section inside Daisen's native Settings menu.
  - Allow configuring lobby player cap (2-4 players) and lobby visibility (Public / Friends Only / Private).
  - Replace single-lobby auto-join (`F2`) with a selectable lobby list showing host name, scene, player count, and protocol compatibility.
- [ ] **Full Multi-Language Localization (#8)**
  - Integrate DaiCoop UI strings (HUD, status messages, toasts, menus) with all languages supported by Daisen, automatically following the active game locale.

---

## Milestone 5: `v0.24.0` - Full Mechanics Parity & Resilience

Focus: cover remaining combat edge cases and long-session reliability.

- [ ] **Player Projectiles, Melee & Destructibles**
  - Replicate physical player projectiles (such as `Yota` grenades), `Kaishakunin` melee/parry interactions, explosions, and destructible environment objects.
- [ ] **Session Resilience & Reconnect**
  - Gracefully recover from short P2P stalls and allow rejoining an in-progress run without losing entity state.
- [ ] **Release & Compatibility Tooling**
  - Standardize the release checklist (`Plugin.Version`, `CoopTransport.Version`, `CoopSession.LobbyFilterKey`, `README.md`, and `ci-deps` interop updates after Daisen patches).
