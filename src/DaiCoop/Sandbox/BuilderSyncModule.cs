using System;
using System.Collections.Generic;
using System.IO;
using DaiCoop.Assets;
using DaiCoop.Core;
using DaiCoop.Networking;
using DaiCoop.Player;
using Daisen.Level.Builder;
using Daisen.ToolPanel.SpawnMenu.Data;
using Steamworks;
using UnityEngine;

namespace DaiCoop.Sandbox;

// Synchronizes BuilderTool / EditableBlock creation, face extrusion, deletion, and late-join state.
internal sealed class BuilderSyncModule : ICoopModule
{
    private sealed class TrackedBlock
    {
        public int BlockId;
        public string PrefabName;
        public GameObject Root;
        public EditableBlock Editable;
        public Vector3 SpawnPos;
        public Quaternion SpawnRot;
        public readonly List<(int TriangleIndex, float Delta)> Extrusions = new();
    }

    private readonly CoopSession _session;
    private readonly LocalPlayerTracker _local;
    private readonly AssetManager _assets;

    private readonly Dictionary<int, TrackedBlock> _blocks = new();
    private readonly Dictionary<IntPtr, int> _rootToBlockId = new();
    private readonly Dictionary<string, GameObject> _prefabCache = new(StringComparer.Ordinal);
    private int _nextBlockId = 1;

    private bool _applyingRemote;
    private bool _inLocalShoot;
    private GameObject _spawnedDuringShoot;
    private string _syncedGuestScene;

    private int _pendingExtrudeBlockId = -1;
    private int _pendingExtrudeTri = -1;
    private float _pendingExtrudeDelta;
    private float _extrudeFlushTimer;

    public BuilderSyncModule(CoopSession session, LocalPlayerTracker local, AssetManager assets)
    {
        _session = session;
        _local = local;
        _assets = assets;
    }

    public void RegisterPackets(PacketRouter router)
    {
        router.Register(CoopMessage.BlockSpawn, (sender, _, r) => HandleBlockSpawn(sender, r));
        router.Register(CoopMessage.BlockUpdate, (sender, _, r) => HandleBlockUpdate(sender, r));
        router.Register(CoopMessage.BlockDelete, (sender, _, r) => HandleBlockDelete(sender, r));
    }

    public void OnPeerConnected(PeerState peer)
    {
        if (!_session.IsHost || peer == null || !SandboxSpawnModule.IsSandboxScene(_session.CurrentSceneName)) return;
        SendFullStateToPeer(peer);
    }

    public void SendFullStateToPeer(PeerState peer)
    {
        if (!_session.IsHost || peer == null || _blocks.Count == 0) return;
        string scene = _session.CurrentSceneName;
        int sent = 0;
        foreach (var block in _blocks.Values)
        {
            if (block.Root == null) continue;
            _session.SendToPeer(peer, CoopMessage.BlockSpawn, true, w =>
            {
                w.Write(scene);
                w.Write(block.BlockId);
                w.Write(block.PrefabName);
                w.Write(block.SpawnPos.x); w.Write(block.SpawnPos.y); w.Write(block.SpawnPos.z);
                w.Write(block.SpawnRot.x); w.Write(block.SpawnRot.y); w.Write(block.SpawnRot.z); w.Write(block.SpawnRot.w);
            });
            for (int i = 0; i < block.Extrusions.Count; i++)
            {
                var (tri, delta) = block.Extrusions[i];
                _session.SendToPeer(peer, CoopMessage.BlockUpdate, true, w =>
                {
                    w.Write(scene);
                    w.Write(block.BlockId);
                    w.Write(tri);
                    w.Write(delta);
                });
            }
            sent++;
        }
        if (sent > 0)
            CoopLog.Info("SANDBOX", $"Synced {sent} BuilderTool block(s) to {peer.Name}");
    }

    public void BeginLocalShoot(BuilderTool tool, out int beforeSpawnCount, out int deleteTargetId)
    {
        beforeSpawnCount = SpawnedObjectsTracker._spawnedObjects != null ? SpawnedObjectsTracker._spawnedObjects.Count : 0;
        deleteTargetId = -1;
        if (tool == null || !SandboxSpawnModule.IsSandboxScene(_session.CurrentSceneName) || _session.BloodstormManager != null)
            return;

        _inLocalShoot = true;
        _spawnedDuringShoot = null;

        if (tool.CurrentState == BuilderToolState.Delete && tool.RaycastFromCamera(out RaycastHit hit) && hit.collider != null)
        {
            var block = FindBlockForTransform(hit.collider.transform);
            if (block != null) deleteTargetId = block.BlockId;
        }
    }

    public void OnEditableBlockAwake(EditableBlock block)
    {
        if (_inLocalShoot && block != null)
            _spawnedDuringShoot = block.gameObject;
    }

    public void EndLocalShoot(BuilderTool tool, int beforeSpawnCount, int deleteTargetId)
    {
        bool wasShooting = _inLocalShoot;
        var spawned = _spawnedDuringShoot;
        _inLocalShoot = false;
        _spawnedDuringShoot = null;

        if (!wasShooting || tool == null || !SandboxSpawnModule.IsSandboxScene(_session.CurrentSceneName) || _session.BloodstormManager != null)
            return;

        string scene = _session.CurrentSceneName;

        if (tool.CurrentState == BuilderToolState.Spawn)
        {
            if (spawned == null)
            {
                var list = SpawnedObjectsTracker._spawnedObjects;
                if (list != null && list.Count > beforeSpawnCount)
                    spawned = list[list.Count - 1];
            }
            if (spawned == null) return;

            string prefabName = tool.SelectedObject?.Prefab?.name;
            if (string.IsNullOrEmpty(prefabName)) return;

            Vector3 pos = spawned.transform.position;
            Quaternion rot = spawned.transform.rotation;

            if (!_session.PeerReady || _session.IsHost)
            {
                int id = _nextBlockId++;
                TrackBlock(id, prefabName, spawned, pos, rot);
                if (_session.PeerReady)
                {
                    BroadcastBlockSpawn(scene, id, prefabName, pos, rot);
                    CoopLog.Info("SANDBOX", $"Host built block #{id} ({prefabName})");
                }
            }
            else
            {
                // Guest destroys local un-ID'd block and lets host spawn authoritatively with a shared blockId.
                RemoveFromSpawnTracker(spawned);
                UnityEngine.Object.Destroy(spawned);
                _session.SendToHost(CoopMessage.BlockSpawn, true, w =>
                {
                    w.Write(scene);
                    w.Write(-1);
                    w.Write(prefabName);
                    w.Write(pos.x); w.Write(pos.y); w.Write(pos.z);
                    w.Write(rot.x); w.Write(rot.y); w.Write(rot.z); w.Write(rot.w);
                });
                CoopLog.Info("SANDBOX", $"Guest requested block spawn ({prefabName})");
            }
        }
        else if (tool.CurrentState == BuilderToolState.Delete && deleteTargetId >= 0)
        {
            if (_blocks.TryGetValue(deleteTargetId, out var existing))
            {
                if (existing.Root != null) _rootToBlockId.Remove(existing.Root.Pointer);
                _blocks.Remove(deleteTargetId);
            }
            if (_session.PeerReady)
            {
                if (_session.IsHost)
                    BroadcastBlockDelete(scene, deleteTargetId);
                else
                    _session.SendToHost(CoopMessage.BlockDelete, true, w => { w.Write(scene); w.Write(deleteTargetId); });
                CoopLog.Info("SANDBOX", $"Deleted block #{deleteTargetId}");
            }
        }
    }

    public void OnLocalExtrude(EditableBlock block, int triangleIndex, float delta)
    {
        if (_applyingRemote || block == null || Mathf.Abs(delta) < 0.0001f) return;
        if (!SandboxSpawnModule.IsSandboxScene(_session.CurrentSceneName) || _session.BloodstormManager != null) return;

        var tracked = FindBlockForTransform(block.transform);
        if (tracked == null) return;

        if (!_session.PeerReady || _session.IsHost)
            RecordExtrusion(tracked, triangleIndex, delta);

        if (!_session.PeerReady) return;

        if (_pendingExtrudeBlockId == tracked.BlockId && _pendingExtrudeTri == triangleIndex)
        {
            _pendingExtrudeDelta += delta;
        }
        else
        {
            FlushPendingExtrusion();
            _pendingExtrudeBlockId = tracked.BlockId;
            _pendingExtrudeTri = triangleIndex;
            _pendingExtrudeDelta = delta;
        }
    }

    public void OnLocalStopDragging() => FlushPendingExtrusion();

    public void ClearTrackedBlocks()
    {
        _blocks.Clear();
        _rootToBlockId.Clear();
        _pendingExtrudeBlockId = -1;
        _pendingExtrudeTri = -1;
        _pendingExtrudeDelta = 0f;
    }

    private void FlushPendingExtrusion()
    {
        if (_pendingExtrudeBlockId < 0 || Mathf.Abs(_pendingExtrudeDelta) < 0.0001f)
        {
            _pendingExtrudeBlockId = -1;
            _pendingExtrudeTri = -1;
            _pendingExtrudeDelta = 0f;
            return;
        }

        string scene = _session.CurrentSceneName;
        int blockId = _pendingExtrudeBlockId;
        int tri = _pendingExtrudeTri;
        float delta = _pendingExtrudeDelta;
        _pendingExtrudeBlockId = -1;
        _pendingExtrudeTri = -1;
        _pendingExtrudeDelta = 0f;

        if (!_session.PeerReady || !SandboxSpawnModule.IsSandboxScene(scene)) return;
        if (_session.IsHost)
            BroadcastBlockUpdate(scene, blockId, tri, delta, exclude: CSteamID.Nil);
        else
            _session.SendToHost(CoopMessage.BlockUpdate, true, w => { w.Write(scene); w.Write(blockId); w.Write(tri); w.Write(delta); });
    }

    private void HandleBlockSpawn(CSteamID sender, BinaryReader reader)
    {
        string scene = reader.ReadString();
        int blockId = reader.ReadInt32();
        string prefabName = reader.ReadString();
        var pos = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        var rot = new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());

        if (scene != _session.CurrentSceneName || !SandboxSpawnModule.IsSandboxScene(scene) || _session.BloodstormManager != null) return;
        // blockId == -2 is a late-join sync request from a guest that just entered this Sandbox scene.
        if (blockId == -2)
        {
            if (_session.IsHost)
                SendFullStateToPeer(_session.GetPeer(sender));
            return;
        }
        if (string.IsNullOrEmpty(prefabName) || prefabName.Length > 128 || !float.IsFinite(pos.x) || !float.IsFinite(pos.y) || !float.IsFinite(pos.z)) return;
        if (!_session.IsHost && sender != _session.HostSteamId) return;

        if (!_session.IsHost && _blocks.ContainsKey(blockId)) return;

        var prefab = FindBuildPrefab(prefabName);
        if (prefab == null)
        {
            CoopLog.Warn("SANDBOX", $"BuilderTool prefab not found: '{prefabName}'");
            return;
        }

        var go = UnityEngine.Object.Instantiate(prefab, pos, rot);
        if (go == null) return;
        SpawnedObjectsTracker.RegisterSpawnedObject(go);

        if (_session.IsHost)
        {
            int assignedId = _nextBlockId++;
            TrackBlock(assignedId, prefabName, go, pos, rot);
            BroadcastBlockSpawn(scene, assignedId, prefabName, pos, rot);
            CoopLog.Info("SANDBOX", $"Host fulfilled guest block spawn #{assignedId} ({prefabName})");
            return;
        }

        TrackBlock(blockId, prefabName, go, pos, rot);
        CoopLog.Info("SANDBOX", $"Guest spawned block #{blockId} ({prefabName})");
    }

    private void HandleBlockUpdate(CSteamID sender, BinaryReader reader)
    {
        string scene = reader.ReadString();
        int blockId = reader.ReadInt32();
        int tri = reader.ReadInt32();
        float delta = reader.ReadSingle();

        if (scene != _session.CurrentSceneName || !SandboxSpawnModule.IsSandboxScene(scene) || _session.BloodstormManager != null) return;
        if (!float.IsFinite(delta) || Mathf.Abs(delta) > 500f) return;
        if (!_session.IsHost && sender != _session.HostSteamId) return;
        if (!_blocks.TryGetValue(blockId, out var block) || block.Editable == null) return;

        _applyingRemote = true;
        try { block.Editable.ExtrudeFace(tri, delta); }
        finally { _applyingRemote = false; }

        if (_session.IsHost)
        {
            RecordExtrusion(block, tri, delta);
            BroadcastBlockUpdate(scene, blockId, tri, delta, exclude: sender);
        }
    }

    private void HandleBlockDelete(CSteamID sender, BinaryReader reader)
    {
        string scene = reader.ReadString();
        int blockId = reader.ReadInt32();

        if (scene != _session.CurrentSceneName || !SandboxSpawnModule.IsSandboxScene(scene) || _session.BloodstormManager != null) return;
        if (!_session.IsHost && sender != _session.HostSteamId) return;

        if (_blocks.TryGetValue(blockId, out var block))
        {
            var go = block.Root;
            if (go != null) _rootToBlockId.Remove(go.Pointer);
            _blocks.Remove(blockId);
            if (go != null)
            {
                RemoveFromSpawnTracker(go);
                UnityEngine.Object.Destroy(go);
            }
        }

        if (_session.IsHost)
            BroadcastBlockDelete(scene, blockId, exclude: sender);
    }

    private void TrackBlock(int id, string prefabName, GameObject root, Vector3 pos, Quaternion rot)
    {
        var tracked = new TrackedBlock
        {
            BlockId = id,
            PrefabName = prefabName,
            Root = root,
            Editable = root.GetComponentInChildren<EditableBlock>(true),
            SpawnPos = pos,
            SpawnRot = rot
        };
        _blocks[id] = tracked;
        _rootToBlockId[root.Pointer] = id;
    }

    private TrackedBlock FindBlockForTransform(Transform t)
    {
        for (var cur = t; cur != null; cur = cur.parent)
            if (_rootToBlockId.TryGetValue(cur.gameObject.Pointer, out int id) && _blocks.TryGetValue(id, out var block))
                return block;
        return null;
    }

    private static void RecordExtrusion(TrackedBlock block, int tri, float delta)
    {
        int count = block.Extrusions.Count;
        if (count > 0 && block.Extrusions[count - 1].TriangleIndex == tri)
        {
            block.Extrusions[count - 1] = (tri, block.Extrusions[count - 1].Delta + delta);
            return;
        }
        block.Extrusions.Add((tri, delta));
    }

    private void BroadcastBlockSpawn(string scene, int id, string prefabName, Vector3 pos, Quaternion rot)
    {
        _session.SendPeer(CoopMessage.BlockSpawn, true, w =>
        {
            w.Write(scene);
            w.Write(id);
            w.Write(prefabName);
            w.Write(pos.x); w.Write(pos.y); w.Write(pos.z);
            w.Write(rot.x); w.Write(rot.y); w.Write(rot.z); w.Write(rot.w);
        });
    }

    private void BroadcastBlockUpdate(string scene, int id, int tri, float delta, CSteamID exclude)
    {
        for (int i = 0; i < _session.PeerList.Count; i++)
        {
            var peer = _session.PeerList[i];
            if (peer == null || peer.SteamId == exclude) continue;
            _session.SendToPeer(peer, CoopMessage.BlockUpdate, true, w =>
            {
                w.Write(scene);
                w.Write(id);
                w.Write(tri);
                w.Write(delta);
            });
        }
    }

    private void BroadcastBlockDelete(string scene, int id, CSteamID exclude = default)
    {
        for (int i = 0; i < _session.PeerList.Count; i++)
        {
            var peer = _session.PeerList[i];
            if (peer == null || peer.SteamId == exclude) continue;
            _session.SendToPeer(peer, CoopMessage.BlockDelete, true, w =>
            {
                w.Write(scene);
                w.Write(id);
            });
        }
    }

    private GameObject FindBuildPrefab(string prefabName)
    {
        if (_prefabCache.TryGetValue(prefabName, out var cached) && cached != null)
            return cached;

        var tool = (_local.LocalPlayer != null ? _local.LocalPlayer.GetComponentInChildren<BuilderTool>(true) : null)
            ?? UnityEngine.Object.FindObjectOfType<BuilderTool>(true);
        if (tool != null && tool.categories != null)
        {
            for (int c = 0; c < tool.categories.Length; c++)
            {
                var cat = tool.categories[c];
                if (cat == null || cat.items == null) continue;
                for (int i = 0; i < cat.items.Length; i++)
                {
                    var item = cat.items[i];
                    var p = item?.Prefab;
                    if (p != null) _prefabCache[p.name] = p;
                }
            }
            if (_prefabCache.TryGetValue(prefabName, out cached) && cached != null)
                return cached;
        }

        return _assets.FindSpawnPrefab(prefabName);
    }

    private static void RemoveFromSpawnTracker(GameObject go)
    {
        var list = SpawnedObjectsTracker._spawnedObjects;
        if (list == null || go == null) return;
        for (int i = list.Count - 1; i >= 0; i--)
        {
            if (list[i] != null && list[i].Pointer == go.Pointer)
            {
                list.RemoveAt(i);
                break;
            }
        }
    }

    public void OnTick(float dt)
    {
        if (!_session.IsHost && _session.PeerReady && _local.LocalPlayer != null
            && SandboxSpawnModule.IsSandboxScene(_session.CurrentSceneName) && _session.BloodstormManager == null
            && _syncedGuestScene != _session.CurrentSceneName)
        {
            _syncedGuestScene = _session.CurrentSceneName;
            _session.SendToHost(CoopMessage.BlockSpawn, true, w =>
            {
                w.Write(_syncedGuestScene);
                w.Write(-2);
                w.Write("");
                w.Write(0f); w.Write(0f); w.Write(0f);
                w.Write(0f); w.Write(0f); w.Write(0f); w.Write(1f);
            });
        }

        if (_pendingExtrudeBlockId < 0) return;
        _extrudeFlushTimer += Time.unscaledDeltaTime;
        if (_extrudeFlushTimer >= 0.05f)
        {
            _extrudeFlushTimer = 0f;
            FlushPendingExtrusion();
        }
    }

    public void OnLateTick(float dt) { }

    public void OnSceneChanged(string oldScene, string newScene)
    {
        ClearTrackedBlocks();
        _prefabCache.Clear();
        _nextBlockId = 1;
        _syncedGuestScene = null;
    }

    public void OnSessionReset()
    {
        // Keep _blocks intact across lobby resets in the same Sandbox scene so solo structures sync to future peers.
        _pendingExtrudeBlockId = -1;
        _pendingExtrudeTri = -1;
        _pendingExtrudeDelta = 0f;
        _syncedGuestScene = null;
    }
}
