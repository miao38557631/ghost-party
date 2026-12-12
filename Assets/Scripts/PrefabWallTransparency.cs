using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Gives selected decoration prefabs the same whole-object fade as the first-floor walls.</summary>
[DisallowMultipleComponent]
[AddComponentMenu("Ghost Party/Prefab Wall Transparency")]
public sealed class PrefabWallTransparency : MonoBehaviour
{
    public enum TransparencySource { ThisPrefab, Wall02Copy, WallZa }

    [Tooltip("Use this prefab's slider, or follow one of the two authored wall transparency settings.")]
    [InspectorName("透明度来源")]
    [SerializeField] TransparencySource source = TransparencySource.ThisPrefab;
    [Tooltip("0 = opaque, 1 = invisible. Used when Source is This Prefab.")]
    [InspectorName("透明度（1=完全透明）")]
    [SerializeField, Range(0f, 1f)] float transparency = 0.5f;

    const string FadeShaderName = "GhostParty/WallOcclusionTransparent";
    const string Wall02Name = "1_Wal_02 (2)";
    const string WallZaName = "1_Wal_za";
    static readonly int ColorId = Shader.PropertyToID("_Color");
    static readonly int MainTexId = Shader.PropertyToID("_MainTex");

    sealed class Target
    {
        public MeshRenderer renderer;
        public Material[] original;
        public Material[] faded;
    }

    readonly List<Target> targets = new List<Target>();
    readonly List<Material> ownedMaterials = new List<Material>();
    GhostWallCutout linkedWall;
    TransparencySource linkedSource = (TransparencySource)(-1);
    float appliedTransparency = -1f;
    bool collected;

    void OnEnable()
    {
        if (!Application.isPlaying) return;
        if (!collected) Collect();
        foreach (Target target in targets)
            if (target.renderer != null) target.renderer.sharedMaterials = target.faded;
        appliedTransparency = -1f;
        UpdateFade();
    }

    void LateUpdate()
    {
        if (!Application.isPlaying) return;
        if (!collected) Collect();
        UpdateFade();
    }

    void Collect()
    {
        Shader fadeShader = Shader.Find(FadeShaderName);
        if (fadeShader == null)
        {
            Debug.LogError("Prefab Wall Transparency needs " + FadeShaderName + ".", this);
            enabled = false;
            return;
        }
        collected = true;
        foreach (MeshRenderer renderer in GetComponentsInChildren<MeshRenderer>(true))
        {
            Material[] originals = renderer.sharedMaterials;
            Material[] faded = (Material[])originals.Clone();
            bool hasPaintedMaterial = false;
            for (int i = 0; i < originals.Length; i++)
            {
                Material original = originals[i];
                if (original == null || !original.HasProperty(MainTexId)) continue;
                Material copy = new Material(original)
                {
                    shader = fadeShader,
                    name = original.name + " (prefab wall fade)",
                    renderQueue = (int)RenderQueue.Transparent + 100
                };
                faded[i] = copy;
                ownedMaterials.Add(copy);
                hasPaintedMaterial = true;
            }
            if (hasPaintedMaterial)
                targets.Add(new Target { renderer = renderer, original = originals, faded = faded });
        }
        if (targets.Count == 0)
            Debug.LogWarning("Prefab Wall Transparency found no textured MeshRenderer in this prefab.", this);
    }

    void UpdateFade()
    {
        float value = ResolveTransparency();
        if (Mathf.Approximately(value, appliedTransparency)) return;
        Color tint;
        foreach (Material material in ownedMaterials)
        {
            if (material == null) continue;
            tint = material.GetColor(ColorId);
            tint.a = 1f - value;
            material.SetColor(ColorId, tint);
        }
        appliedTransparency = value;
    }

    float ResolveTransparency()
    {
        if (source == TransparencySource.ThisPrefab) return Mathf.Clamp01(transparency);
        if (source != linkedSource)
        {
            linkedSource = source;
            linkedWall = null;
        }
        if (linkedWall == null)
        {
            string wallName = source == TransparencySource.Wall02Copy ? Wall02Name : WallZaName;
            GameObject wall = GameObject.Find(wallName);
            if (wall != null) linkedWall = wall.GetComponent<GhostWallCutout>();
        }
        // When that wall's fade is off, its decorations remain opaque as well.
        return linkedWall != null && linkedWall.isActiveAndEnabled
            ? 1f - linkedWall.OccludedOpacity : 0f;
    }

    void OnDisable()
    {
        foreach (Target target in targets)
            if (target.renderer != null && UsingFade(target)) target.renderer.sharedMaterials = target.original;
    }

    static bool UsingFade(Target target)
    {
        Material[] current = target.renderer.sharedMaterials;
        if (current.Length != target.faded.Length) return false;
        for (int i = 0; i < current.Length; i++) if (current[i] != target.faded[i]) return false;
        return true;
    }

    void OnDestroy()
    {
        OnDisable();
        foreach (Material material in ownedMaterials) if (material != null) Destroy(material);
    }
}
