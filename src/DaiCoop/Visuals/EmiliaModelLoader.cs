using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx;
using UnityEngine;

namespace DaiCoop.Visuals;

internal sealed class EmiliaModelLoader
{
    private GameObject _cachedTemplate;
    private readonly Dictionary<string, Texture2D> _loadedTextures = new();

    public GameObject EnsureTemplate()
    {
        if (_cachedTemplate != null) return _cachedTemplate;

        string[] targetNames = { "Emilia_Model", "Emilia_Ragdoll" };
        var allObjects = Resources.FindObjectsOfTypeAll<GameObject>();
        GameObject found = null;

        foreach (string name in targetNames)
        {
            foreach (var go in allObjects)
            {
                if (go != null && go.name.Equals(name, StringComparison.OrdinalIgnoreCase)
                    && (go.transform.Find("Emilia_Vyshyvanka") != null || go.transform.Find("Emilia_Head") != null))
                {
                    found = go;
                    break;
                }
            }
            if (found != null) break;
        }

        if (found != null)
        {
            _cachedTemplate = UnityEngine.Object.Instantiate(found);
            _cachedTemplate.name = "DaiCoop_EmiliaTemplate";
            _cachedTemplate.transform.SetParent(null);
            _cachedTemplate.transform.localPosition = Vector3.zero;
            _cachedTemplate.transform.localRotation = Quaternion.identity;
            _cachedTemplate.transform.localScale = Vector3.one;
            _cachedTemplate.SetActive(false);
            UnityEngine.Object.DontDestroyOnLoad(_cachedTemplate);
            Plugin.Log.LogInfo($"[COOP] Модель Емілії миттєво закешована з '{found.name}'!");
        }
        return _cachedTemplate;
    }

    public GameObject InstantiateSanitizedClone(Vector3 position, float yaw)
    {
        var template = EnsureTemplate();
        if (template == null) return null;

        var clone = UnityEngine.Object.Instantiate(template);
        clone.name = "RemotePartner_Visual";
        clone.SetActive(true);

        foreach (var cam in clone.GetComponentsInChildren<Camera>(true))
            if (cam != null) UnityEngine.Object.Destroy(cam.gameObject);
        foreach (var listener in clone.GetComponentsInChildren<AudioListener>(true))
            if (listener != null) UnityEngine.Object.Destroy(listener);
        foreach (var joint in clone.GetComponentsInChildren<Joint>(true))
            if (joint != null) UnityEngine.Object.Destroy(joint);
        foreach (var rb in clone.GetComponentsInChildren<Rigidbody>(true))
            if (rb != null) { rb.isKinematic = true; UnityEngine.Object.Destroy(rb); }
        foreach (var col in clone.GetComponentsInChildren<Collider>(true))
            if (col != null) col.enabled = false;
        foreach (var anim in clone.GetComponentsInChildren<Animator>(true))
            if (anim != null) anim.enabled = false;
        foreach (var mb in clone.GetComponentsInChildren<MonoBehaviour>(true))
            if (mb != null) mb.enabled = false;
        foreach (var r in clone.GetComponentsInChildren<Renderer>(true))
            if (r != null) { r.gameObject.SetActive(true); r.enabled = true; }

        ApplyTextures(clone);
        clone.transform.position = position;
        clone.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
        return clone;
    }

    private Texture2D LoadRawTexture(string fileName, bool linear = false)
    {
        if (_loadedTextures.TryGetValue(fileName, out var cached) && cached != null)
            return cached;

        try
        {
            byte[] allBytes = null;
            var asm = Assembly.GetExecutingAssembly();
            string resName = $"DaiCoop.Assets.{fileName}";
            using (Stream stream = asm.GetManifestResourceStream(resName))
            {
                if (stream != null)
                {
                    allBytes = new byte[stream.Length];
                    int offset = 0;
                    while (offset < allBytes.Length)
                    {
                        int read = stream.Read(allBytes, offset, allBytes.Length - offset);
                        if (read <= 0) break;
                        offset += read;
                    }
                }
            }
            if (allBytes == null)
            {
                string path = Path.Combine(Paths.PluginPath, "DaiCoop_Assets", fileName);
                if (File.Exists(path)) allBytes = File.ReadAllBytes(path);
            }
            if (allBytes == null || allBytes.Length <= 8)
            {
                Plugin.Log.LogWarning($"[COOP] Текстуру не знайдено ні в ресурсах DLL, ні на диску: {fileName}");
                return null;
            }

            int w = BitConverter.ToInt32(allBytes, 0);
            int h = BitConverter.ToInt32(allBytes, 4);
            byte[] pixelData = new byte[allBytes.Length - 8];
            Buffer.BlockCopy(allBytes, 8, pixelData, 0, pixelData.Length);

            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false, linear);
            tex.LoadRawTextureData(pixelData);
            tex.Apply(false, true);
            tex.hideFlags = HideFlags.HideAndDontSave;

            _loadedTextures[fileName] = tex;
            return tex;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"[COOP] Помилка завантаження текстури {fileName}: {ex.Message}");
            return null;
        }
    }

    private void ApplyTextures(GameObject clone)
    {
        Shader baseShader = Shader.Find("Universal Render Pipeline/Lit")
                         ?? Shader.Find("HDRP/Lit")
                         ?? Shader.Find("Universal Render Pipeline/Simple Lit")
                         ?? Shader.Find("Standard");

        if (baseShader == null)
        {
            foreach (var r in UnityEngine.Object.FindObjectsOfType<MeshRenderer>())
            {
                if (r?.sharedMaterial?.shader != null)
                {
                    string sName = r.sharedMaterial.shader.name;
                    if (sName.Contains("Lit") || sName.Contains("Standard") || sName.Contains("Toon"))
                    {
                        baseShader = r.sharedMaterial.shader;
                        break;
                    }
                }
            }
        }

        var partTexMap = new Dictionary<string, (string mainTex, string normalTex, Color color)>
        {
            { "Emilia_Head", ("Emilia_Head__0___MainTex__Base_Color_Emilia_Face.rgba", "Emilia_Head__0___NormalMap__Emiliya_Head_normal.rgba", Color.white) },
            { "Emilia_Vyshyvanka", ("Emilia_Vyshyvanka__0___MainTex__Base_Color_Emilia_Vyshyvanka.rgba", null, Color.white) },
            { "Emilia_Hair", ("Emilia_Hair__0___MainTex__Base_Color_Emilia_Hair.rgba", null, Color.white) },
            { "Emilia_Pin", ("Emilia_Pin__0___MainTex__Base_Color_Emilia_Hair.rgba", null, Color.white) },
            { "Emilia_Shorts", ("Emilia_Shorts__0___MainTex__Base_Color_Emilia_Shorts.rgba", "Emilia_Shorts__0___NormalMap__Emiliya_Shorts_normal.rgba", Color.white) },
            { "Emilia_Cape", ("Emilia_Cape__0___MainTex__Base_Color_Emilia_Cape.rgba", "Emilia_Cape__0___NormalMap__Emiliya_Cape_normal.rgba", Color.white) },
            { "Emilia_Butterfly", ("Emilia_Butterfly__0___MainTex__Base_Color_Emilia_Cape.rgba", "Emilia_Butterfly__0___NormalMap__Emiliya_Cape_normal.rgba", Color.white) },
            { "Emilia_Eyes", ("Emilia_Eyes__0___MainTex__Base_Color_Emilia_Eye.rgba", null, Color.white) },
            { "Emilia_Eye_Shadow", (null, null, new Color(0f, 0f, 0f, 0.5f)) }
        };

        string[] texProps = { "_BaseMap", "_MainTex", "_BaseColorMap", "_Albedo" };
        string[] colorProps = { "_BaseColor", "_Color" };

        foreach (var smr in clone.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (smr == null || !partTexMap.TryGetValue(smr.gameObject.name, out var info)) continue;
            Material mat = baseShader != null ? new Material(baseShader) : new Material(smr.sharedMaterial);
            foreach (var cp in colorProps) if (mat.HasProperty(cp)) mat.SetColor(cp, info.color);
            mat.color = info.color;
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0f);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.25f);

            if (info.mainTex != null && LoadRawTexture(info.mainTex, false) is Texture2D tex)
            {
                mat.mainTexture = tex;
                foreach (var tp in texProps) if (mat.HasProperty(tp)) mat.SetTexture(tp, tex);
            }
            if (info.normalTex != null && LoadRawTexture(info.normalTex, true) is Texture2D norm)
            {
                if (mat.HasProperty("_BumpMap")) mat.SetTexture("_BumpMap", norm);
                if (mat.HasProperty("_NormalMap")) mat.SetTexture("_NormalMap", norm);
                mat.EnableKeyword("_NORMALMAP");
            }

            int matCount = smr.sharedMaterials != null ? smr.sharedMaterials.Length : 1;
            var newMats = new Material[Math.Max(1, matCount)];
            for (int i = 0; i < newMats.Length; i++) newMats[i] = mat;
            smr.sharedMaterials = newMats;
        }
    }
}
