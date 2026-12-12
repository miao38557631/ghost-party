using System;
using UnityEngine;
using UnityEngine.UI;

/// <summary>First-floor opening: three on-beat lid clicks release the hidden ghost.</summary>
[DefaultExecutionOrder(250)]
public sealed class CoffinOpeningSequence : MonoBehaviour
{
    static readonly Vector3 OpeningSpawn = new Vector3(12.8800001f, 0.805999994f, 8.18999958f);
    const string LidName = "Coffin_Lid_813f61fb";
    const int RequiredHits = 3;
    const float ShakeSeconds = 0.18f;
    const float ShakeDistance = 0.035f;
    const float FlightSeconds = 0.68f;
    const float RevealSeconds = 0.65f;

    [Header("Coffin beat input")]
    [SerializeField, Range(0.08f, 0.49f)] float beatTolerance = 0.34f;
    [SerializeField, Tooltip("Optional sound played on each accepted lid hit. Leave empty for silence.")]
    AudioClip knockSound;
    [SerializeField, Range(0f, 1f)] float knockVolume = 0.8f;
    [SerializeField, Range(0f, 1.5f)] float cameraImpactStrength = 0.75f;

    enum Phase { Inactive, WaitingForClicks, Flying, Revealing, Complete }
    Phase phase;
    Transform player;
    Transform lid;
    Transform lidVisual;
    Renderer lidRenderer;
    Camera view;
    GhostPlayerVisual ghostVisual;
    Light[] ghostLights;
    float[] lightIntensities;
    FaceCameraBillboard lidBillboard;
    Collider[] lidColliders;
    Image clickHint;
    Image timingRing;
    Image mouseIcon;
    Image tapWord;
    GameObject hintVisual;
    GameObject hintCanvas;
    CanvasGroup hintVisibility;
    Sprite mouseIdleSprite;
    Sprite mousePressedSprite;
    Sprite tapChineseSprite;
    Sprite tapEnglishSprite;
    AudioSource knockAudio;
    Vector3 appliedShake;
    Vector3 flightOrigin;
    Vector3 flightDestination;
    Quaternion flightRotation;
    float shakeStartedAt = float.NegativeInfinity;
    float phaseStartedAt;
    long lastWholeBeat = long.MinValue;
    long lastAcceptedBeat = long.MinValue;
    int beatsWithoutClick;
    int hitCount;
    int shakeSide = 1;
    bool inBeatWindow;
    float pressedUntil;

    public bool BlocksPlayer { get { return isActiveAndEnabled && phase != Phase.Inactive && phase != Phase.Complete; } }

    public void Configure(float tolerance, AudioClip sound, float volume, float impactStrength)
    {
        beatTolerance = Mathf.Clamp(tolerance, 0.08f, 0.49f);
        knockSound = sound;
        knockVolume = Mathf.Clamp01(volume);
        cameraImpactStrength = Mathf.Clamp(impactStrength, 0f, 1.5f);
    }

    public bool Begin(Transform openingPlayer)
    {
        if (phase != Phase.Inactive || openingPlayer == null) return false;
        player = openingPlayer;
        GameObject lidObject = GameObject.Find(LidName);
        if (lidObject == null) lidObject = GameObject.Find("coffin_Lid");
        if (lidObject == null)
        {
            Debug.LogWarning("Coffin opening skipped: " + LidName + " is missing from the first floor.", this);
            phase = Phase.Complete;
            return false;
        }
        lid = lidObject.transform;
        lidVisual = lid.Find("Visual");
        if (lidVisual == null) lidVisual = lid;
        lidRenderer = lidVisual.GetComponent<Renderer>();
        lidBillboard = lid.GetComponent<FaceCameraBillboard>();
        lidColliders = lid.GetComponentsInChildren<Collider>(true);
        view = Camera.main;

        GhostPlayerMotor motor = player.GetComponent<GhostPlayerMotor>();
        if (motor != null) motor.TeleportMatchingFloorHeight(OpeningSpawn);
        else player.position = OpeningSpawn;
        GhostPlayerAvatar.SetMovement(player, Vector3.zero);
        phase = Phase.WaitingForClicks;
        return true;
    }

    void Start()
    {
        if (phase != Phase.WaitingForClicks || player == null) return;
        // All player visuals have finished Awake by Start, including the generated Spine renderer.
        ghostVisual = player.GetComponentInChildren<GhostPlayerVisual>(true);
        if (ghostVisual != null) ghostVisual.SetOpacity(0f);
        ghostLights = player.GetComponentsInChildren<Light>(true);
        lightIntensities = new float[ghostLights.Length];
        for (int i = 0; i < ghostLights.Length; i++) lightIntensities[i] = ghostLights[i].intensity;
        GhostPlayerAvatar.SetVisible(player, false);
    }

    void Update()
    {
        if (phase == Phase.WaitingForClicks)
        {
            if (!RhythmAccent.TryGetBeat(out double beatIndex, out _))
            {
                inBeatWindow = false;
                return;
            }
            long wholeBeat = (long)Math.Floor(beatIndex);
            if (wholeBeat != lastWholeBeat)
            {
                if (lastWholeBeat != long.MinValue)
                {
                    shakeSide = -shakeSide;
                    shakeStartedAt = Time.time;
                    beatsWithoutClick += (int)Math.Min(wholeBeat - lastWholeBeat, 2L);
                    if (beatsWithoutClick >= 2 && hitCount == 0) ShowClickHint();
                }
                lastWholeBeat = wholeBeat;
            }
            if (GhostInput.Suspended)
            {
                inBeatWindow = false;
                return;
            }
            long hitBeat = (long)Math.Round(beatIndex);
            inBeatWindow = hitBeat != lastAcceptedBeat && Math.Abs(beatIndex - hitBeat) <= beatTolerance;
            bool clicked = GhostInput.MouseDown(0) && ClickedLid();
            if (!clicked && !GhostInput.GamepadTapPressed) return;
            if (!inBeatWindow) return;
            lastAcceptedBeat = hitBeat;
            inBeatWindow = false;
            beatsWithoutClick = 0;
            hitCount++;
            pressedUntil = Time.time + 0.12f;
            shakeSide = -shakeSide;
            shakeStartedAt = Time.time;
            if (view != null)
            {
                var rig = view.GetComponent<GhostParty.LevelWhitebox.PrankCameraRig>();
                if (rig != null) rig.PulseImpact(cameraImpactStrength);
                var distortion = view.GetComponent<CoffinBeatDistortion>();
                if (distortion == null) distortion = view.gameObject.AddComponent<CoffinBeatDistortion>();
                distortion.Pulse(cameraImpactStrength);
            }
            if (knockSound != null)
            {
                if (knockAudio == null)
                {
                    knockAudio = gameObject.AddComponent<AudioSource>();
                    knockAudio.playOnAwake = false;
                    knockAudio.spatialBlend = 0f;
                }
                knockAudio.PlayOneShot(knockSound, knockVolume);
            }
            if (hitCount >= RequiredHits) BeginFlight();
        }
        else if (phase == Phase.Flying) UpdateFlight();
        else if (phase == Phase.Revealing) UpdateReveal();
    }

    bool ClickedLid()
    {
        if (lid == null || view == null) return false;
        Ray ray = view.ScreenPointToRay(GhostInput.MousePosition);
        RaycastHit[] hits = Physics.RaycastAll(ray, 1000f, ~0, QueryTriggerInteraction.Collide);
        for (int i = 0; i < hits.Length; i++)
            if (hits[i].collider != null &&
                (hits[i].collider.transform == lid || hits[i].collider.transform.IsChildOf(lid))) return true;
        return false;
    }

    void LateUpdate()
    {
        if (phase == Phase.WaitingForClicks && lidVisual != null)
        {
            float progress = (Time.time - shakeStartedAt) / ShakeSeconds;
            float offset = progress >= 0f && progress < 1f
                ? Mathf.Sin(progress * Mathf.PI * 4f) * (1f - progress) * ShakeDistance * shakeSide : 0f;
            Vector3 nextShake = new Vector3(offset, Mathf.Abs(offset) * 0.25f, 0f);
            lidVisual.localPosition = lidVisual.localPosition - appliedShake + nextShake;
            appliedShake = nextShake;
        }
        if (clickHint == null || hintVisual == null || !hintVisual.activeSelf || lid == null || view == null) return;
        Vector3 anchor = lidRenderer != null ? lidRenderer.bounds.center : lid.position;
        Vector3 screen = view.WorldToScreenPoint(anchor);
        hintVisibility.alpha = screen.z > 0f ? 1f : 0f;
        if (screen.z <= 0f) return;
        hintVisual.transform.position = screen;
        float pulseScale = RhythmAccent.TryGetBeat(out double beatIndex, out double secondsPerBeat)
            ? RhythmAccent.CuePopScale(beatIndex, secondsPerBeat) : 1f;
        hintVisual.transform.localScale = Vector3.one * pulseScale;
        Color tint = inBeatWindow ? RhythmAccent.CueWindowColor : Color.white;
        tint.a = 0.75f + 0.25f * Mathf.Sin(Time.time * 7f) * Mathf.Sin(Time.time * 7f);
        clickHint.color = tint;
        timingRing.color = tint;
        mouseIcon.color = tint;
        tapWord.color = tint;
        mouseIcon.sprite = Time.time < pressedUntil ? mousePressedSprite : mouseIdleSprite;
        tapWord.sprite = GhostLanguage.English ? tapEnglishSprite : tapChineseSprite;
        tapWord.rectTransform.sizeDelta = GhostLanguage.English ? new Vector2(64f, 30f) : new Vector2(30f, 30f);
    }

    void ShowClickHint()
    {
        if (clickHint == null)
        {
            Sprite ghost = Resources.Load<Sprite>("UI/CurtainInteraction/GhostBlack");
            Sprite ring = Resources.Load<Sprite>("UI/CurtainInteraction/RingOuter");
            mouseIdleSprite = Resources.Load<Sprite>("UI/CurtainInteraction/MouseIdle");
            mousePressedSprite = Resources.Load<Sprite>("UI/CurtainInteraction/MousePressed");
            tapChineseSprite = Resources.Load<Sprite>("UI/CurtainInteraction/TapChinese");
            tapEnglishSprite = Resources.Load<Sprite>("UI/CurtainInteraction/TapEnglish");
            if (ghost == null || ring == null || mouseIdleSprite == null || mousePressedSprite == null ||
                tapChineseSprite == null || tapEnglishSprite == null) return;
            hintCanvas = new GameObject("Coffin click hint", typeof(RectTransform), typeof(Canvas));
            Canvas canvas = hintCanvas.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 80;
            hintVisual = new GameObject("Coffin beat cue", typeof(RectTransform), typeof(CanvasGroup));
            hintVisual.transform.SetParent(hintCanvas.transform, false);
            hintVisibility = hintVisual.GetComponent<CanvasGroup>();
            timingRing = HintImage("Beat window", hintVisual.transform, ring, Vector2.zero, new Vector2(132f, 132f));
            clickHint = HintImage("Ghost", hintVisual.transform, ghost, Vector2.zero, new Vector2(108f, 96f));
            mouseIcon = HintImage("Mouse", hintVisual.transform, mouseIdleSprite, new Vector2(-32f, -42f), new Vector2(23f, 28f));
            tapWord = HintImage("Tap", hintVisual.transform, tapChineseSprite, new Vector2(16f, -42f), new Vector2(30f, 30f));
        }
        hintVisual.SetActive(true);
    }

    static Image HintImage(string label, Transform parent, Sprite sprite, Vector2 offset, Vector2 size)
    {
        var go = new GameObject(label, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var image = go.GetComponent<Image>();
        image.sprite = sprite;
        image.raycastTarget = false;
        image.rectTransform.anchoredPosition = offset;
        image.rectTransform.sizeDelta = size;
        return image;
    }

    void HideClickHint()
    {
        if (hintVisual != null) hintVisual.SetActive(false);
    }

    void BeginFlight()
    {
        HideClickHint();
        lidVisual.localPosition -= appliedShake;
        appliedShake = Vector3.zero;
        if (lidBillboard != null) lidBillboard.enabled = false;
        for (int i = 0; i < lidColliders.Length; i++) if (lidColliders[i] != null) lidColliders[i].enabled = false;
        flightOrigin = lid.position;
        flightRotation = lid.rotation;
        Vector3 right = view != null ? view.transform.right : Vector3.right;
        Vector3 up = view != null ? view.transform.up : Vector3.up;
        float distance = view != null && view.orthographic ? view.orthographicSize : 3.8f;
        flightDestination = flightOrigin + right * (distance * 2.2f) + up * (distance * 2.7f);
        phaseStartedAt = Time.time;
        phase = Phase.Flying;
    }

    void UpdateFlight()
    {
        float t = Mathf.Clamp01((Time.time - phaseStartedAt) / FlightSeconds);
        float eased = t * t * (3f - 2f * t);
        lid.position = Vector3.LerpUnclamped(flightOrigin, flightDestination, eased);
        lid.rotation = Quaternion.AngleAxis(540f * eased, view != null ? view.transform.forward : Vector3.forward) * flightRotation;
        if (t < 1f) return;
        lid.gameObject.SetActive(false);
        GhostPlayerAvatar.SetVisible(player, true);
        if (ghostVisual != null) ghostVisual.SetOpacity(0f);
        SetGhostLightOpacity(0f);
        phaseStartedAt = Time.time;
        phase = Phase.Revealing;
    }

    void UpdateReveal()
    {
        float t = Mathf.Clamp01((Time.time - phaseStartedAt) / RevealSeconds);
        float opacity = Mathf.SmoothStep(0f, 1f, t);
        if (ghostVisual != null) ghostVisual.SetOpacity(opacity);
        SetGhostLightOpacity(opacity);
        if (t < 1f) return;
        phase = Phase.Complete;
        if (hintCanvas != null) Destroy(hintCanvas);
    }

    void SetGhostLightOpacity(float opacity)
    {
        if (ghostLights == null) return;
        for (int i = 0; i < ghostLights.Length; i++)
            if (ghostLights[i] != null) ghostLights[i].intensity = lightIntensities[i] * opacity;
    }

    void OnDisable()
    {
        if (lidVisual != null) lidVisual.localPosition -= appliedShake;
        appliedShake = Vector3.zero;
        if (hintCanvas != null) Destroy(hintCanvas);
        if (phase == Phase.Inactive || phase == Phase.Complete || player == null) return;
        GhostPlayerAvatar.SetVisible(player, true);
        if (ghostVisual != null) ghostVisual.SetOpacity(1f);
        SetGhostLightOpacity(1f);
    }
}
