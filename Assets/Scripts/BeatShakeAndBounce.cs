using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Serialization;
using UnityEngine.UI;

/// <summary>Optional beat scale pulse and click / nearby-A bounce for an individual prop.</summary>
[DisallowMultipleComponent]
public sealed class BeatShakeAndBounce : MonoBehaviour
{
    [Header("Visual (empty = this object)")]
    [SerializeField] Transform visualTarget;

    [Header("Beat Scale (on by default)")]
    [SerializeField, FormerlySerializedAs("beatShakeEnabled")] bool beatScaleEnabled = true;
    [SerializeField, FormerlySerializedAs("shakeChancePerBeat"), Range(0f, 1f)] float scaleChancePerBeat = 0.6f;
    [SerializeField, FormerlySerializedAs("shakeAmplitude"), Min(0f)] float scaleAmount = 0.02f;
    [SerializeField, FormerlySerializedAs("shakeDuration"), Min(0.01f)] float scaleDuration = 0.12f;
    [SerializeField, Min(1f)] float fallbackBpm = 112f;

    [Header("Bounce Interaction (off by default)")]
    [SerializeField] bool bounceEnabled;
    [SerializeField, Min(0f)] float interactionDistance = 1.5f;
    [SerializeField, Min(0f)] float bounceHeight = 0.18f;
    [SerializeField, Min(0.05f)] float bounceDuration = 0.32f;
    [SerializeField] AudioClip bounceSound;
    [SerializeField, Range(0f, 1f)] float bounceVolume = 0.8f;
    [SerializeField] AudioSource soundSource;

    static readonly List<BeatShakeAndBounce> active = new List<BeatShakeAndBounce>();
    static int inputFrame = -1;
    static BeatShakeAndBounce clickedThisFrame;
    static BeatShakeAndBounce nearestThisFrame;
    static Transform ghost;

    Transform animatedTransform;
    Vector3 appliedOffset;
    float appliedScale = 1f;
    float scaleStart = float.NegativeInfinity;
    float bounceStart = float.NegativeInfinity;
    long lastBeat;
    int clockRevision;
    bool clockWasConfigured;
    bool beatInitialized;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        active.Clear();
        inputFrame = -1;
        clickedThisFrame = null;
        nearestThisFrame = null;
        ghost = null;
    }

    void OnEnable()
    {
        animatedTransform = visualTarget != null ? visualTarget : transform;
        appliedOffset = Vector3.zero;
        appliedScale = 1f;
        beatInitialized = false;
        active.Add(this);
    }

    void OnDisable()
    {
        active.Remove(this);
        if (animatedTransform != null)
        {
            animatedTransform.localPosition -= appliedOffset;
            animatedTransform.localScale /= appliedScale;
        }
        appliedOffset = Vector3.zero;
        appliedScale = 1f;
    }

    void Update()
    {
        UpdateBeat();
        if (!bounceEnabled || GhostInput.Suspended) return;

        ResolveInputOncePerFrame();
        if (clickedThisFrame == this || nearestThisFrame == this) Bounce();
    }

    void UpdateBeat()
    {
        bool configured = RhythmAccent.TryGetBeat(out double beatIndex, out _);
        if (!configured) beatIndex = Time.timeAsDouble * Math.Max(1f, fallbackBpm) / 60.0;
        long wholeBeat = (long)Math.Floor(beatIndex);
        int revision = RhythmAccent.ClockRevision;

        // A newly started song or fallback clock must wait for its next full beat.
        if (!beatInitialized || clockRevision != revision || clockWasConfigured != configured)
        {
            lastBeat = wholeBeat;
            clockRevision = revision;
            clockWasConfigured = configured;
            beatInitialized = true;
            return;
        }

        if (wholeBeat == lastBeat) return;
        lastBeat = wholeBeat;
        if (!beatScaleEnabled || scaleAmount <= 0f || scaleChancePerBeat <= 0f ||
            (scaleChancePerBeat < 1f && UnityEngine.Random.value >= scaleChancePerBeat)) return;

        scaleStart = Time.time;
    }

    void LateUpdate()
    {
        if (animatedTransform == null) return;

        float scaleT = (Time.time - scaleStart) / Mathf.Max(0.01f, scaleDuration);
        float scaleMultiplier = beatScaleEnabled && scaleT >= 0f && scaleT < 1f
            ? 1f + Mathf.Sin(scaleT * Mathf.PI) * scaleAmount
            : 1f;

        float bounceT = (Time.time - bounceStart) / Mathf.Max(0.05f, bounceDuration);
        Vector3 bounce = Vector3.zero;
        if (bounceT >= 0f && bounceT < 1f)
        {
            Vector3 worldRise = Vector3.up * (Mathf.Sin(bounceT * Mathf.PI) * bounceHeight);
            Transform parent = animatedTransform.parent;
            bounce = parent != null ? parent.InverseTransformVector(worldRise) : worldRise;
        }

        // Remove our previous contribution first so unrelated movement does not accumulate drift.
        animatedTransform.localPosition = animatedTransform.localPosition - appliedOffset + bounce;
        animatedTransform.localScale = animatedTransform.localScale / appliedScale * scaleMultiplier;
        appliedOffset = bounce;
        appliedScale = scaleMultiplier;
    }

    public void Bounce()
    {
        if (!isActiveAndEnabled || !bounceEnabled) return;
        bounceStart = Time.time;
        if (bounceSound == null) return;
        if (soundSource == null) soundSource = GetComponent<AudioSource>();
        if (soundSource == null)
        {
            soundSource = gameObject.AddComponent<AudioSource>();
            soundSource.playOnAwake = false;
        }
        soundSource.PlayOneShot(bounceSound, bounceVolume);
    }

    static void ResolveInputOncePerFrame()
    {
        if (inputFrame == Time.frameCount) return;
        inputFrame = Time.frameCount;
        clickedThisFrame = null;
        nearestThisFrame = null;

        if (GhostInput.MouseDown(0) && !PointerOverUi())
        {
            Camera camera = Camera.main;
            if (camera != null && Physics.Raycast(camera.ScreenPointToRay(GhostInput.MousePosition), out RaycastHit hit, 1000f, ~0, QueryTriggerInteraction.Collide))
            {
                BeatShakeAndBounce prop = hit.collider.GetComponentInParent<BeatShakeAndBounce>();
                if (prop != null && prop.bounceEnabled && prop.isActiveAndEnabled) clickedThisFrame = prop;
            }
        }

        if (!GhostInput.KeyDown(KeyCode.A)) return;
        if (ghost == null)
        {
            GameObject player = GameObject.Find("InvisibleGhost");
            if (player != null) ghost = player.transform;
        }
        if (ghost == null) return;

        float closestSqr = float.PositiveInfinity;
        for (int i = 0; i < active.Count; i++)
        {
            BeatShakeAndBounce prop = active[i];
            if (prop == null || !prop.isActiveAndEnabled || !prop.bounceEnabled) continue;
            Collider collider = prop.GetComponentInChildren<Collider>();
            Vector3 point = collider != null && collider.enabled ? collider.ClosestPoint(ghost.position) : prop.transform.position;
            float distanceSqr = (point - ghost.position).sqrMagnitude;
            if (distanceSqr > prop.interactionDistance * prop.interactionDistance || distanceSqr >= closestSqr) continue;
            closestSqr = distanceSqr;
            nearestThisFrame = prop;
        }
    }

    static bool PointerOverUi()
    {
        EventSystem eventSystem = EventSystem.current;
        if (eventSystem == null) return false;
        Vector3 mouse = GhostInput.MousePosition;
        var pointer = new PointerEventData(eventSystem) { position = new Vector2(mouse.x, mouse.y) };
        var hits = new List<RaycastResult>();
        eventSystem.RaycastAll(pointer, hits);
        for (int i = 0; i < hits.Count; i++)
            if (hits[i].module is GraphicRaycaster) return true;
        return false;
    }
}
