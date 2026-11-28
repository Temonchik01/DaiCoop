## Summary
<!-- Describe what this PR changes and why. -->

Closes #

## Subsystem(s) Affected
- [ ] `Assets/` (character/weapon/material caching)
- [ ] `Sync/` (universal `NetworkEntity` & `ISyncAspect`)
- [ ] `Player/` & `Visuals/` (movement, flashlight, weapons, 3P rig)
- [ ] `Enemies/` (profiles & scene scanning)
- [ ] `Bloodstorm/` (waves & events)
- [ ] `Hub/` (CarletOS & Maria NPC)
- [ ] `Training/` (Training Spheres)
- [ ] `Sandbox/` (Spawn Menu & MoveTool)
- [ ] `Networking/` & `Core/` (Steam P2P, lobby, scene sync)
- [ ] `UI/` & `Patches/`
- [ ] `scripts/` or `.github/` (build / CI / docs)

## Protocol Compatibility
- [ ] No packet format changes
- [ ] Backward-compatible packet extension (older peers safely ignore new fields/messages)
- [ ] Breaking protocol change (`CoopTransport.Version` and `CoopSession.LobbyFilterKey` bumped)

## Testing Checklist
- [ ] Built cleanly locally (`./scripts/build.sh` or `scripts/build.bat`) with 0 errors
- [ ] Tested in-game (`F4` dummy mode and/or Host + Guest session)
- [ ] No per-frame `FindObjectsOfType` / `GetComponentInChildren` scans or log spam on missing assets
