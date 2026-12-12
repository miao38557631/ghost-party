using UnityEngine;

/// <summary>A brief screen-space lens hit on a successful coffin beat.</summary>
[RequireComponent(typeof(Camera))]
[DisallowMultipleComponent]
public sealed class CoffinBeatDistortion : MonoBehaviour
{
    const float Duration = 0.28f;

    Material material;
    float startedAt;
    float strength;

    void Awake() { enabled = false; }

    public void Pulse(float amount)
    {
        if (amount <= 0f) return;
        strength = Mathf.Max(strength, amount);
        startedAt = Time.unscaledTime;
        enabled = true;
    }

    void OnRenderImage(RenderTexture source, RenderTexture destination)
    {
        float elapsed = Time.unscaledTime - startedAt;
        if (elapsed >= Duration)
        {
            Graphics.Blit(source, destination);
            strength = 0f;
            enabled = false;
            return;
        }
        if (material == null)
        {
            Shader shader = Resources.Load<Shader>("CoffinBeatDistortion");
            if (shader == null || !shader.isSupported)
            {
                Graphics.Blit(source, destination);
                enabled = false;
                return;
            }
            material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        }
        float fade = 1f - Mathf.Clamp01(elapsed / Duration);
        float pulse = strength * fade * fade;
        material.SetFloat("_Warp", pulse * 0.17f);
        material.SetFloat("_Chromatic", pulse * 0.012f);
        Graphics.Blit(source, destination, material);
    }

    void OnDestroy()
    {
        if (material != null) Destroy(material);
    }
}
