using System;
using System.Collections.Generic;
using Daisen.ToolPanel.SpawnMenu.Data;
using UnityEngine;

namespace DaiCoop.Assets;

internal sealed class AssetManager
{
    public const string DefaultCharacterId = "emilia";

    private sealed class CachedTemplate
    {
        public GameObject Root;
        public bool IsSceneFallback;
    }

    private readonly Dictionary<string, CharacterDescriptor> _descriptors = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, CachedTemplate> _characterTemplates = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, GameObject> _spawnPrefabCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Material> _materialCache = new(StringComparer.OrdinalIgnoreCase);
    private GameObject _cacheRoot;

    public AssetManager()
    {
        RegisterBuiltInCharacters();
    }

    private void RegisterBuiltInCharacters()
    {
        RegisterCharacter(new CharacterDescriptor(
            id: DefaultCharacterId,
            resourcePaths: new[]
            {
                "Characters/Emilia",
                "Characters/MainCharacter/Emilia/Emilia",
                "Characters/MainCharacter/Emilia/Emilia_Ragdoll",
                "Emilia"
            },
            spawnItemNames: new[] { "EmiliaRagdoll", "Emilia_Ragdoll" },
            objectNames: new[] { "Emilia_Ragdoll", "Emilia_Model", "Emilia" },
            requiredChildNames: new[] { "Emilia_Vyshyvanka", "Emilia_Head" },
            partMaterialNames: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "Emilia_Head", "Emilia_Head_Material" },
                { "Emilia_Vyshyvanka", "Emilia_Vyshyvanka_Material" },
                { "Emilia_Hair", "Emilia_Hair_Material" },
                { "Emilia_Pin", "Emilia_Hair_Material" },
                { "Emilia_Shorts", "Emilia_Shorts_Material" },
                { "Emilia_Cape", "Emilia_Cape_Material" },
                { "Emilia_Butterfly", "Emilia_Cape_Material" },
                { "Emilia_Eyes", "Emilia_Eyes_Material" },
                { "Emilia_Eye_Shadow", "Emilia_Eye_Shadow" }
            },
            rejectedMaterialSubstrings: new[] { "TriangleGrid" }));

        RegisterCharacter(new CharacterDescriptor(
            id: "maria",
            resourcePaths: new[]
            {
                "Characters/Maria",
                "Characters/NPC/Maria/Maria",
                "Characters/NPC/Maria/Maria_Ragdoll",
                "Maria"
            },
            spawnItemNames: new[] { "MariaRagdoll", "Maria_Ragdoll" },
            objectNames: new[] { "Maria_Ragdoll", "Maria_NPC", "Maria" },
            requiredChildNames: Array.Empty<string>()));

        RegisterCharacter(new CharacterDescriptor(
            id: "human_mannequin",
            resourcePaths: new[]
            {
                "Characters/HumanMannequin",
                "Characters/NPC/HumanMannequin/HumanMannequin",
                "HumanMannequin"
            },
            spawnItemNames: new[] { "MannequinRagdoll", "HumanMannequin_Ragdoll" },
            objectNames: new[] { "HumanMannequin_Ragdoll", "HumanMannequin" },
            requiredChildNames: Array.Empty<string>()));
    }

    public void RegisterCharacter(CharacterDescriptor descriptor)
    {
        if (descriptor == null || string.IsNullOrWhiteSpace(descriptor.Id)) return;
        _descriptors[descriptor.Id] = descriptor;
    }

    public void PreloadKnownCharacters()
    {
        CacheDescriptorMaterials();
        EnsureCharacterTemplate(DefaultCharacterId);
    }

    public GameObject EnsureCharacterTemplate(string characterId = DefaultCharacterId)
    {
        if (string.IsNullOrWhiteSpace(characterId)) return null;
        if (!_descriptors.TryGetValue(characterId, out var descriptor)) return null;

        bool hasCached = _characterTemplates.TryGetValue(characterId, out var existing) && existing.Root != null;
        if (hasCached && !existing.IsSceneFallback)
            return existing.Root;

        GameObject source = ResolveCharacterSource(descriptor, out string sourceKind, out bool isSceneFallback);
        if (source == null) return hasCached ? existing.Root : null;

        if (hasCached && isSceneFallback)
            return existing.Root;

        if (hasCached && existing.Root != null)
            UnityEngine.Object.Destroy(existing.Root);

        EnsureCacheRoot();
        var template = UnityEngine.Object.Instantiate(source, _cacheRoot.transform, false);
        template.name = $"DaiCoop_Template_{descriptor.Id}";
        template.transform.localPosition = Vector3.zero;
        template.transform.localRotation = Quaternion.identity;
        template.transform.localScale = Vector3.one;
        SanitizeTemplate(template);
        RestoreGameMaterialsIfNeeded(template, descriptor);
        template.SetActive(false);

        _characterTemplates[characterId] = new CachedTemplate
        {
            Root = template,
            IsSceneFallback = isSceneFallback
        };
        Plugin.Log.LogInfo($"[COOP ASSETS] Cached character '{descriptor.Id}' from {sourceKind} ('{source.name}')");
        return template;
    }

    public GameObject InstantiateCharacter(string characterId, Vector3 position, float yaw, string instanceName = "RemotePartner_Visual")
    {
        var template = EnsureCharacterTemplate(characterId);
        if (template == null) return null;

        var clone = UnityEngine.Object.Instantiate(template);
        clone.name = string.IsNullOrEmpty(instanceName) ? $"DaiCoop_{characterId}" : instanceName;
        clone.transform.SetParent(null, false);
        clone.transform.position = position;
        clone.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
        clone.SetActive(true);
        return clone;
    }

    public GameObject InstantiateDefaultCharacter(Vector3 position, float yaw) =>
        InstantiateCharacter(DefaultCharacterId, position, yaw);

    public GameObject FindSpawnPrefab(string prefabName)
    {
        if (string.IsNullOrEmpty(prefabName)) return null;

        if (_spawnPrefabCache.TryGetValue(prefabName, out var cached) && cached != null)
            return cached;

        RefreshSpawnPrefabCache();
        return _spawnPrefabCache.TryGetValue(prefabName, out cached) && cached != null ? cached : null;
    }

    private void CacheDescriptorMaterials()
    {
        var needed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var descriptor in _descriptors.Values)
        {
            foreach (string matName in descriptor.PartMaterialNames.Values)
            {
                if (!string.IsNullOrEmpty(matName) && (!_materialCache.TryGetValue(matName, out var cached) || cached == null))
                    needed.Add(matName);
            }
        }

        if (needed.Count == 0) return;

        var loadedMaterials = Resources.FindObjectsOfTypeAll<Material>();
        if (loadedMaterials == null) return;

        int newlyCached = 0;
        for (int i = 0; i < loadedMaterials.Length; i++)
        {
            var mat = loadedMaterials[i];
            if (mat == null || string.IsNullOrEmpty(mat.name)) continue;
            if (!needed.Contains(mat.name)) continue;
            var persistentMat = new Material(mat)
            {
                name = mat.name,
                hideFlags = HideFlags.HideAndDontSave
            };
            _materialCache[mat.name] = persistentMat;
            needed.Remove(mat.name);
            newlyCached++;
        }

        if (newlyCached > 0)
            Plugin.Log.LogInfo($"[COOP ASSETS] Cached {newlyCached} native material(s) from scene '{UnityEngine.SceneManagement.SceneManager.GetActiveScene().name}'");
    }

    private Material FindGameMaterial(string materialName)
    {
        if (string.IsNullOrEmpty(materialName)) return null;
        if (_materialCache.TryGetValue(materialName, out var cached) && cached != null)
            return cached;

        CacheDescriptorMaterials();
        return _materialCache.TryGetValue(materialName, out cached) && cached != null ? cached : null;
    }

    private void RestoreGameMaterialsIfNeeded(GameObject root, CharacterDescriptor descriptor)
    {
        if (descriptor.PartMaterialNames.Count == 0) return;

        int restored = 0;
        foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer == null) continue;
            if (!descriptor.PartMaterialNames.TryGetValue(renderer.gameObject.name, out string expectedMatName)) continue;
            if (!HasRejectedMaterial(renderer, descriptor.RejectedMaterialSubstrings)) continue;

            var gameMat = FindGameMaterial(expectedMatName);
            if (gameMat == null) continue;

            var mats = renderer.sharedMaterials;
            int count = mats != null && mats.Length > 0 ? mats.Length : 1;
            var replacement = new Material[count];
            for (int i = 0; i < count; i++) replacement[i] = gameMat;
            renderer.sharedMaterials = replacement;
            restored++;
        }

        if (restored > 0)
            Plugin.Log.LogInfo($"[COOP ASSETS] Restored {restored} native game material(s) on '{descriptor.Id}'");
    }

    private static bool HasRejectedMaterial(Renderer renderer, string[] rejectedSubstrings)
    {
        var mats = renderer.sharedMaterials;
        if (mats == null || mats.Length == 0) return true;

        for (int i = 0; i < mats.Length; i++)
        {
            var mat = mats[i];
            if (mat == null) return true;
            for (int j = 0; j < rejectedSubstrings.Length; j++)
            {
                if (mat.name.IndexOf(rejectedSubstrings[j], StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
        }
        return false;
    }

    private void RefreshSpawnPrefabCache()
    {
        var items = Resources.FindObjectsOfTypeAll<SpawnItemData>();
        if (items == null) return;

        for (int i = 0; i < items.Length; i++)
        {
            var data = items[i];
            if (data == null || data.Prefab == null) continue;

            if (!string.IsNullOrEmpty(data.Prefab.name))
                _spawnPrefabCache[data.Prefab.name] = data.Prefab;
            if (!string.IsNullOrEmpty(data.name))
                _spawnPrefabCache[data.name] = data.Prefab;
        }
    }

    private GameObject ResolveCharacterSource(CharacterDescriptor descriptor, out string sourceKind, out bool isSceneFallback)
    {
        for (int i = 0; i < descriptor.ResourcePaths.Length; i++)
        {
            string path = descriptor.ResourcePaths[i];
            if (string.IsNullOrEmpty(path)) continue;
            var resPrefab = Resources.Load<GameObject>(path);
            if (resPrefab != null && MatchesRequiredChildren(resPrefab, descriptor.RequiredChildNames))
            {
                sourceKind = "Resources";
                isSceneFallback = false;
                return resPrefab;
            }
        }

        for (int i = 0; i < descriptor.SpawnItemNames.Length; i++)
        {
            var spawnPrefab = FindSpawnPrefab(descriptor.SpawnItemNames[i]);
            if (spawnPrefab != null && MatchesRequiredChildren(spawnPrefab, descriptor.RequiredChildNames))
            {
                sourceKind = "SpawnItemData";
                isSceneFallback = false;
                return spawnPrefab;
            }
        }

        var allObjects = Resources.FindObjectsOfTypeAll<GameObject>();
        if (allObjects == null)
        {
            sourceKind = null;
            isSceneFallback = false;
            return null;
        }

        GameObject cleanSceneCandidate = null;
        GameObject overrideSceneCandidate = null;

        for (int i = 0; i < descriptor.ObjectNames.Length; i++)
        {
            string targetName = descriptor.ObjectNames[i];
            for (int j = 0; j < allObjects.Length; j++)
            {
                var go = allObjects[j];
                if (go == null || go.name.StartsWith("DaiCoop_", StringComparison.Ordinal)) continue;
                if (!go.name.Equals(targetName, StringComparison.OrdinalIgnoreCase)) continue;
                if (!MatchesRequiredChildren(go, descriptor.RequiredChildNames)) continue;

                if (!go.scene.IsValid())
                {
                    sourceKind = "PrefabAsset";
                    isSceneFallback = false;
                    return go;
                }

                bool hasRejected = HasAnyRejectedMaterial(go, descriptor.RejectedMaterialSubstrings);
                if (!hasRejected && cleanSceneCandidate == null)
                    cleanSceneCandidate = go;
                else if (hasRejected && overrideSceneCandidate == null)
                    overrideSceneCandidate = go;
            }
        }

        if (cleanSceneCandidate != null)
        {
            sourceKind = $"SceneObject({cleanSceneCandidate.scene.name})";
            isSceneFallback = false;
            return cleanSceneCandidate;
        }

        if (overrideSceneCandidate != null)
        {
            sourceKind = $"SceneObjectFallback({overrideSceneCandidate.scene.name})";
            isSceneFallback = true;
            return overrideSceneCandidate;
        }

        sourceKind = null;
        isSceneFallback = false;
        return null;
    }

    private static bool HasAnyRejectedMaterial(GameObject root, string[] rejectedSubstrings)
    {
        if (rejectedSubstrings == null || rejectedSubstrings.Length == 0) return false;
        foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer == null) continue;
            var mats = renderer.sharedMaterials;
            if (mats == null) continue;
            for (int i = 0; i < mats.Length; i++)
            {
                var mat = mats[i];
                if (mat == null) continue;
                for (int j = 0; j < rejectedSubstrings.Length; j++)
                {
                    if (mat.name.IndexOf(rejectedSubstrings[j], StringComparison.OrdinalIgnoreCase) >= 0)
                        return true;
                }
            }
        }
        return false;
    }

    private static bool MatchesRequiredChildren(GameObject root, string[] requiredChildren)
    {
        if (requiredChildren == null || requiredChildren.Length == 0) return true;
        for (int i = 0; i < requiredChildren.Length; i++)
        {
            if (FindChildRecursive(root.transform, requiredChildren[i]) != null)
                return true;
        }
        return false;
    }

    private static Transform FindChildRecursive(Transform parent, string name)
    {
        if (parent == null || string.IsNullOrEmpty(name)) return null;
        if (parent.name.Equals(name, StringComparison.Ordinal)) return parent;
        for (int i = 0; i < parent.childCount; i++)
        {
            var match = FindChildRecursive(parent.GetChild(i), name);
            if (match != null) return match;
        }
        return null;
    }

    private void EnsureCacheRoot()
    {
        if (_cacheRoot != null) return;
        _cacheRoot = new GameObject("DaiCoop_AssetCache");
        _cacheRoot.SetActive(false);
        UnityEngine.Object.DontDestroyOnLoad(_cacheRoot);
        _cacheRoot.hideFlags = HideFlags.HideAndDontSave;
    }

    private static void SanitizeTemplate(GameObject root)
    {
        foreach (var cam in root.GetComponentsInChildren<Camera>(true))
            if (cam != null) UnityEngine.Object.Destroy(cam.gameObject);
        foreach (var listener in root.GetComponentsInChildren<AudioListener>(true))
            if (listener != null) UnityEngine.Object.Destroy(listener);
        foreach (var joint in root.GetComponentsInChildren<Joint>(true))
            if (joint != null) UnityEngine.Object.Destroy(joint);
        foreach (var rb in root.GetComponentsInChildren<Rigidbody>(true))
        {
            if (rb != null)
            {
                rb.isKinematic = true;
                UnityEngine.Object.Destroy(rb);
            }
        }
        foreach (var col in root.GetComponentsInChildren<Collider>(true))
            if (col != null) col.enabled = false;
        foreach (var anim in root.GetComponentsInChildren<Animator>(true))
            if (anim != null) anim.enabled = false;
        foreach (var mb in root.GetComponentsInChildren<MonoBehaviour>(true))
            if (mb != null) mb.enabled = false;
        foreach (var r in root.GetComponentsInChildren<Renderer>(true))
        {
            if (r != null)
            {
                r.gameObject.SetActive(true);
                r.enabled = true;
            }
        }
    }
}
