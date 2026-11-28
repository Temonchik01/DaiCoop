using System;
using System.Collections.Generic;
using Daisen.Player;
using Daisen.ToolPanel.SpawnMenu.Data;
using Daisen.Weapon;
using HonamiAnimationSystem.Runtime.Core;
using HonamiAnimationSystem.Runtime.Riggings;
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

    private sealed class CachedWeaponTemplate
    {
        public GameObject Root;
        public HonamiRuntimeController HandController;
        public Vector3 LocalPositionOffset;
        public Vector3 LocalEulerAnglesOffset;
    }

    private readonly Dictionary<string, CharacterDescriptor> _descriptors = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, CachedTemplate> _characterTemplates = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, GameObject> _spawnPrefabCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, GameObject> _weaponPrefabCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, CachedWeaponTemplate> _weaponTemplates = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Material> _materialCache = new(StringComparer.OrdinalIgnoreCase);
    private GameObject _cacheRoot;
    private GameObject _handsRigTemplate;
    private string _weaponAttachPath;

    public HonamiAvatar HandsAvatar { get; private set; }
    public HonamiRuntimeController DefaultHandController { get; private set; }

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
        CacheFpsHandsRig();
    }

    public void CacheFpsHandsRig()
    {
        var handManager = FPSHandManager.Instance;
        if (handManager == null) return;

        if (handManager.DefaultHandController != null && DefaultHandController == null)
            DefaultHandController = handManager.DefaultHandController;

        var sourceAnimator = handManager.HandProfile != null ? handManager.HandProfile.Animator : null;
        if (sourceAnimator == null) return;

        if (sourceAnimator.Avatar != null && HandsAvatar == null)
            HandsAvatar = sourceAnimator.Avatar;

        if (_handsRigTemplate != null) return;

        EnsureCacheRoot();
        var rig = UnityEngine.Object.Instantiate(sourceAnimator.gameObject, _cacheRoot.transform, false);
        rig.name = "DaiCoop_FpsHandsRigTemplate";
        rig.SetActive(false);

        foreach (var weapon in rig.GetComponentsInChildren<BaseWeapon>(true))
            if (weapon != null) UnityEngine.Object.DestroyImmediate(weapon.gameObject);
        foreach (var smr in rig.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            if (smr != null) UnityEngine.Object.DestroyImmediate(smr);
        foreach (var mr in rig.GetComponentsInChildren<MeshRenderer>(true))
            if (mr != null) UnityEngine.Object.DestroyImmediate(mr);
        foreach (var mf in rig.GetComponentsInChildren<MeshFilter>(true))
            if (mf != null) UnityEngine.Object.DestroyImmediate(mf);

        foreach (var mb in rig.GetComponentsInChildren<MonoBehaviour>(true))
        {
            if (mb == null) continue;
            if (mb.TryCast<HonamiAnimator>() != null) continue;
            if (mb.TryCast<HonamiRiggingProcessor>() != null) continue;
            if (mb.TryCast<HonamiPivotFixer>() != null) continue;
            UnityEngine.Object.DestroyImmediate(mb);
        }

        _weaponAttachPath = ResolveRelativePath(sourceAnimator.transform, handManager.WeaponAttachPoint);
        _handsRigTemplate = rig;
        Plugin.Log.LogInfo($"[COOP ASSETS] Cached FPS hands rig template (attachPath='{_weaponAttachPath}')");
    }

    public GameObject InstantiateFpsHandsRig(Transform parent, out HonamiAnimator handsAnimator, out Transform weaponAttachPoint)
    {
        CacheFpsHandsRig();
        handsAnimator = null;
        weaponAttachPoint = null;
        if (_handsRigTemplate == null) return null;

        var rig = UnityEngine.Object.Instantiate(_handsRigTemplate, parent, false);
        rig.name = "RemoteFpsHandsRig";
        rig.transform.localPosition = Vector3.zero;
        rig.transform.localRotation = Quaternion.identity;
        rig.transform.localScale = Vector3.one;

        var unityAnimator = rig.GetComponent<Animator>();
        if (unityAnimator != null)
        {
            unityAnimator.enabled = true;
            unityAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            unityAnimator.applyRootMotion = false;
        }

        handsAnimator = rig.GetComponent<HonamiAnimator>();
        if (handsAnimator != null)
        {
            handsAnimator.enabled = true;
            if (HandsAvatar != null) handsAnimator.avatar = HandsAvatar;
            if (DefaultHandController != null) handsAnimator.controller = DefaultHandController;
        }

        weaponAttachPoint = !string.IsNullOrEmpty(_weaponAttachPath)
            ? rig.transform.Find(_weaponAttachPath)
            : rig.transform;
        if (weaponAttachPoint == null) weaponAttachPoint = rig.transform;
        return rig;
    }

    public static string NormalizeAssetName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return string.Empty;
        string trimmed = name.Trim();
        const string cloneSuffix = "(Clone)";
        if (trimmed.EndsWith(cloneSuffix, StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed.Substring(0, trimmed.Length - cloneSuffix.Length).Trim();
        return trimmed;
    }

    public GameObject FindWeaponPrefab(string weaponName)
    {
        string normalized = NormalizeAssetName(weaponName);
        if (string.IsNullOrEmpty(normalized)) return null;

        if (_weaponPrefabCache.TryGetValue(normalized, out var cached) && cached != null)
            return cached;

        var resWeapon = Resources.Load<GameObject>($"Weapons/{normalized}") ?? Resources.Load<GameObject>(normalized);
        if (resWeapon != null)
        {
            _weaponPrefabCache[normalized] = resWeapon;
            return resWeapon;
        }

        RefreshWeaponPrefabCache();
        return _weaponPrefabCache.TryGetValue(normalized, out cached) && cached != null ? cached : null;
    }

    public GameObject InstantiateRemoteWeapon(
        string weaponName,
        Transform attachPoint,
        out HonamiRuntimeController handController,
        out HonamiAnimator weaponAnimator)
    {
        handController = null;
        weaponAnimator = null;
        if (attachPoint == null) return null;

        string normalized = NormalizeAssetName(weaponName);
        if (string.IsNullOrEmpty(normalized)) return null;

        var template = EnsureRemoteWeaponTemplate(normalized);
        if (template == null || template.Root == null)
        {
            Plugin.Log.LogWarning($"[COOP ASSETS] Weapon model not found: '{weaponName}'");
            return null;
        }

        var instance = UnityEngine.Object.Instantiate(template.Root, attachPoint, false);
        instance.name = $"RemoteWeapon_{normalized}";
        instance.transform.localPosition = template.LocalPositionOffset;
        instance.transform.localEulerAngles = template.LocalEulerAnglesOffset;
        instance.transform.localScale = Vector3.one;

        handController = template.HandController;
        weaponAnimator = instance.GetComponentInChildren<HonamiAnimator>(true);
        instance.SetActive(true);
        return instance;
    }

    private CachedWeaponTemplate EnsureRemoteWeaponTemplate(string normalizedName)
    {
        if (_weaponTemplates.TryGetValue(normalizedName, out var cached) && cached != null && cached.Root != null)
            return cached;

        var source = FindWeaponPrefab(normalizedName);
        if (source == null) return null;

        EnsureCacheRoot();

        var setup = source.GetComponentInChildren<WeaponHandSetup>(true);
        GameObject modelSource = ResolveWeaponModelSource(source, setup);
        if (modelSource == null) return null;

        var root = new GameObject($"DaiCoop_3PWeapon_{normalizedName}");
        root.transform.SetParent(_cacheRoot.transform, false);
        root.SetActive(false);

        var modelClone = UnityEngine.Object.Instantiate(modelSource, root.transform, false);
        modelClone.name = NormalizeAssetName(modelSource.name);
        if (modelSource != source)
        {
            modelClone.transform.localPosition = modelSource.transform.localPosition;
            modelClone.transform.localRotation = modelSource.transform.localRotation;
            modelClone.transform.localScale = modelSource.transform.localScale;
        }
        else
        {
            modelClone.transform.localPosition = Vector3.zero;
            modelClone.transform.localRotation = Quaternion.identity;
            modelClone.transform.localScale = Vector3.one;
        }

        SanitizeWeaponModel(modelClone);
        SetLayerRecursive(root, 0);

        var template = new CachedWeaponTemplate
        {
            Root = root,
            HandController = setup != null ? setup.HandController : null,
            LocalPositionOffset = setup != null ? setup.LocalPositionOffset : Vector3.zero,
            LocalEulerAnglesOffset = setup != null ? setup.LocalEulerAnglesOffset : Vector3.zero
        };
        _weaponTemplates[normalizedName] = template;
        Plugin.Log.LogInfo($"[COOP ASSETS] Built 3P weapon template '{normalizedName}' from model '{modelClone.name}'");
        return template;
    }

    private static GameObject ResolveWeaponModelSource(GameObject weaponRoot, WeaponHandSetup setup)
    {
        if (setup != null && setup.WeaponAnimator != null)
        {
            if (setup.WeaponAnimator.Animator != null)
                return setup.WeaponAnimator.Animator.gameObject;
            return setup.WeaponAnimator.gameObject;
        }

        var honami = weaponRoot.GetComponentInChildren<HonamiAnimator>(true);
        return honami != null ? honami.gameObject : weaponRoot;
    }

    private void RefreshWeaponPrefabCache()
    {
        var weapons = Resources.FindObjectsOfTypeAll<BaseWeapon>();
        if (weapons == null) return;

        for (int i = 0; i < weapons.Length; i++)
        {
            var weapon = weapons[i];
            if (weapon == null) continue;
            var go = weapon.gameObject;
            string key = NormalizeAssetName(go.name);
            if (string.IsNullOrEmpty(key)) continue;

            if (!go.scene.IsValid() || !_weaponPrefabCache.TryGetValue(key, out var existing) || existing == null)
                _weaponPrefabCache[key] = go;
        }
    }

    private static void SanitizeWeaponModel(GameObject root)
    {
        // Strip FPS-only cameras (e.g. Tiara scope camera) and VFX/particle hierarchies before stripping scripts.
        foreach (var cam in root.GetComponentsInChildren<Camera>(true))
            if (cam != null) UnityEngine.Object.DestroyImmediate(cam.gameObject);
        foreach (var listener in root.GetComponentsInChildren<AudioListener>(true))
            if (listener != null) UnityEngine.Object.DestroyImmediate(listener);
        foreach (var ps in root.GetComponentsInChildren<ParticleSystem>(true))
        {
            if (ps == null) continue;
            if (ps.GetComponent<MeshRenderer>() == null && ps.GetComponent<SkinnedMeshRenderer>() == null)
            {
                UnityEngine.Object.DestroyImmediate(ps.gameObject);
            }
            else
            {
                var psr = ps.GetComponent<ParticleSystemRenderer>();
                if (psr != null) UnityEngine.Object.DestroyImmediate(psr);
                UnityEngine.Object.DestroyImmediate(ps);
            }
        }

        foreach (var joint in root.GetComponentsInChildren<Joint>(true))
            if (joint != null) UnityEngine.Object.DestroyImmediate(joint);
        foreach (var rb in root.GetComponentsInChildren<Rigidbody>(true))
            if (rb != null) UnityEngine.Object.DestroyImmediate(rb);
        foreach (var col in root.GetComponentsInChildren<Collider>(true))
            if (col != null) UnityEngine.Object.DestroyImmediate(col);
        foreach (var audio in root.GetComponentsInChildren<AudioSource>(true))
            if (audio != null) UnityEngine.Object.DestroyImmediate(audio);
        foreach (var light in root.GetComponentsInChildren<Light>(true))
            if (light != null) UnityEngine.Object.DestroyImmediate(light);

        for (int pass = 0; pass < 3; pass++)
        {
            bool removedAny = false;
            foreach (var mb in root.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (mb == null) continue;
                if (mb.TryCast<HonamiAnimator>() != null) continue;
                if (mb.TryCast<HonamiRiggingProcessor>() != null) continue;
                if (mb.TryCast<HonamiPivotFixer>() != null) continue;
                if (pass < 2)
                {
                    UnityEngine.Object.DestroyImmediate(mb);
                    removedAny = true;
                }
                else
                {
                    mb.enabled = false;
                }
            }
            if (!removedAny) break;
        }
    }

    private static void SetLayerRecursive(GameObject root, int layer)
    {
        if (root == null) return;
        root.layer = layer;
        var t = root.transform;
        for (int i = 0; i < t.childCount; i++)
            SetLayerRecursive(t.GetChild(i).gameObject, layer);
    }

    private static string ResolveRelativePath(Transform root, Transform target)
    {
        if (root == null || target == null || target == root) return string.Empty;
        var parts = new List<string>();
        Transform current = target;
        while (current != null && current != root)
        {
            parts.Add(current.name);
            current = current.parent;
        }
        if (current != root) return string.Empty;
        parts.Reverse();
        return string.Join("/", parts);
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
        {
            RestoreGameMaterialsIfNeeded(existing.Root, descriptor);
            return existing.Root;
        }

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
            if (!NeedsMaterialRestore(renderer, expectedMatName, descriptor.RejectedMaterialSubstrings)) continue;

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

    private static bool NeedsMaterialRestore(Renderer renderer, string expectedMatName, string[] rejectedSubstrings)
    {
        var mats = renderer.sharedMaterials;
        if (mats == null || mats.Length == 0) return true;

        for (int i = 0; i < mats.Length; i++)
        {
            var mat = mats[i];
            if (mat == null) return true;
            if (!string.Equals(mat.name, expectedMatName, StringComparison.OrdinalIgnoreCase))
                return true;
            for (int j = 0; j < rejectedSubstrings.Length; j++)
            {
                if (!string.IsNullOrEmpty(mat.name) && mat.name.IndexOf(rejectedSubstrings[j], StringComparison.OrdinalIgnoreCase) >= 0)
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
            isSceneFallback = true;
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
                if (mat == null || string.IsNullOrEmpty(mat.name)) continue;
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
