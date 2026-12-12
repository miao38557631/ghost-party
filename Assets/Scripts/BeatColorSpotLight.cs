using System;
using UnityEngine;

/// <summary>Changes a light's color on the shared music beat. Intensity stays unchanged by default.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Light))]
[AddComponentMenu("Ghost Party/Beat Color Spot Light")]
public sealed class BeatColorSpotLight : MonoBehaviour
{
    [Header("节拍换色")]
    [SerializeField] Color[] beatColors =
    {
        new Color(1f, 0.15f, 0.55f),
        new Color(0.12f, 0.85f, 1f),
        new Color(1f, 0.8f, 0.12f),
        new Color(0.45f, 0.25f, 1f),
        new Color(0.25f, 1f, 0.48f)
    };
    [SerializeField, Min(1)] int beatsPerColor = 1;
    [SerializeField, Min(0f)] float colorTransitionSeconds = 0.08f;
    [SerializeField] int colorOffset;

    [Header("亮度脉冲（默认关闭）")]
    [SerializeField] bool pulseIntensity;
    [SerializeField, Min(0f)] float intensityAtBeatMultiplier = 1.35f;
    [SerializeField, Min(0.01f)] float intensityReturnSeconds = 0.18f;

    Light targetLight;
    Color originalColor;
    float originalIntensity;
    bool touchedIntensity;

    void OnEnable()
    {
        targetLight = GetComponent<Light>();
        originalColor = targetLight.color;
        originalIntensity = targetLight.intensity;
        touchedIntensity = false;

        if (targetLight.lightmapBakeType == LightmapBakeType.Baked)
            Debug.LogWarning("Beat Color Spot Light: Baked light cannot show runtime color changes on surfaces. Set this Spot Light to Realtime.", this);
    }

    void Update()
    {
        if (targetLight == null || !RhythmAccent.TryGetBeat(out double beatIndex, out double secondsPerBeat))
        {
            RestoreOriginal();
            return;
        }

        if (beatColors != null && beatColors.Length > 0)
        {
            int interval = Mathf.Max(1, beatsPerColor);
            long wholeBeat = (long)Math.Floor(beatIndex);
            long step = wholeBeat / interval;
            Color current = ColorAt(step);
            float elapsed = (float)((beatIndex - step * interval) * secondsPerBeat);
            float blend = colorTransitionSeconds <= 0f || step == 0
                ? 1f : Mathf.Clamp01(elapsed / colorTransitionSeconds);
            targetLight.color = Color.Lerp(ColorAt(Math.Max(0, step - 1)), current, blend);
        }

        if (!pulseIntensity)
        {
            RestoreIntensity();
            return;
        }

        float sinceBeat = (float)((beatIndex - Math.Floor(beatIndex)) * secondsPerBeat);
        float returnProgress = Mathf.Clamp01(sinceBeat / Mathf.Max(0.01f, intensityReturnSeconds));
        float weight = 1f - Mathf.SmoothStep(0f, 1f, returnProgress);
        targetLight.intensity = originalIntensity * Mathf.Lerp(1f, Mathf.Max(0f, intensityAtBeatMultiplier), weight);
        touchedIntensity = true;
    }

    Color ColorAt(long step)
    {
        long index = (step + colorOffset) % beatColors.Length;
        if (index < 0) index += beatColors.Length;
        return beatColors[(int)index];
    }

    void RestoreIntensity()
    {
        if (!touchedIntensity || targetLight == null) return;
        targetLight.intensity = originalIntensity;
        touchedIntensity = false;
    }

    void RestoreOriginal()
    {
        if (targetLight == null) return;
        targetLight.color = originalColor;
        RestoreIntensity();
    }

    void OnDisable() { RestoreOriginal(); }
}
