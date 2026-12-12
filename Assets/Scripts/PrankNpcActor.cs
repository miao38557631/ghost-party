using UnityEngine;

/// <summary>Reusable NPC presentation: placeholder body/head plus Spine idle animation.</summary>
[DisallowMultipleComponent]
public sealed class PrankNpcActor : MonoBehaviour
{
    public Transform Head { get; private set; }
    [Tooltip("Creates the placeholder sphere head until the Spine artwork loads. Turn off for spawned NPCs.")]
    [SerializeField] bool createPlaceholderBody = true;
    Transform artwork;
    Spine.Unity.SkeletonAnimation spineIdle;
    Spine.Slot faceSlot;
    Spine.RegionAttachment faceSourceAttachment;
    Spine.RegionAttachment faceAnimatedAttachment;
    Spine.TrackEntry idleTrack;
    Spine.TrackEntry walkTrack;
    int syncedWalkClockRevision = -1;
    bool walking;
    bool initialized;
    float artworkScaleX;
    Vector3 artworkHomeLocalPosition;
    float spinDegrees;
    SpriteRenderer[] dizzyStars;
    bool dizzyStarsVisible;
    float dizzyStarsStartedAt;
    float dizzyStarSpeed;
    float dizzyStarRadius;
    float dizzyStarHeight;
    readonly float[] faceVertices = new float[8];
    static Sprite fallbackStarSprite;
    Camera viewCamera;
    long lastAccentCycle = long.MinValue;
    int syncedIdleClockRevision = -1;
    float faceFlipStartedAt = -1f;
    int faceFlipDirection;
    const float FaceFlipDuration = 0.42f;

    public bool CreatePlaceholderBody { get { return createPlaceholderBody; } set { createPlaceholderBody = value; } }
    public Transform Artwork { get { return artwork; } }

    void OnEnable()
    {
        Camera.onPreCull += AlignBeforeRender;
        if (spineIdle != null && faceSlot != null) spineIdle.UpdateLocal += ApplySlapFacePose;
    }

    void OnDisable()
    {
        Camera.onPreCull -= AlignBeforeRender;
        StopSlapFaceFlip();
        StopDizzyStars();
        if (spineIdle != null) spineIdle.UpdateLocal -= ApplySlapFacePose;
    }
    void Start() { EnsureInitialized(Camera.main); }

    public void EnsureInitialized(Camera viewCamera)
    {
        EnsureInitialized(viewCamera, createPlaceholderBody);
    }

    /// <summary>usePlaceholder = false skips the primitive sphere body/head entirely (spawned NPCs).</summary>
    public void EnsureInitialized(Camera viewCamera, bool usePlaceholder)
    {
        this.viewCamera = viewCamera;
        if (initialized) return;
        initialized = true;

        var headRenderer = (MeshRenderer)null;
        if (usePlaceholder)
        {
            var headObject = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            headObject.name = name + "Head";
            Head = headObject.transform;
            Head.position = transform.position + Vector3.up * 0.88f;
            Head.localScale = Vector3.one * 0.84f;
            headRenderer = headObject.GetComponent<MeshRenderer>();
        }
        var bodyRenderer = GetComponent<MeshRenderer>();
        var spinePrefab = Resources.Load<GameObject>("NPC1/NPC1_SpineIdle");
        if (spinePrefab == null)
        {
            Debug.LogWarning("NPC1 Spine idle prefab is missing; showing the NPC placeholders.");
            return;
        }
        var art = Instantiate(spinePrefab, transform);
        art.name = "NPC1_SpineIdle_Artwork";
        artwork = art.transform;
        artwork.localPosition = new Vector3(0f, -0.35f, 0f);
        artworkHomeLocalPosition = artwork.localPosition;
        artwork.localScale = Vector3.one * (100f / 750f);
        artworkScaleX = Mathf.Abs(artwork.localScale.x);
        spineIdle = art.GetComponent<Spine.Unity.SkeletonAnimation>();
        if (spineIdle == null || !spineIdle.IsValid)
        {
            Debug.LogError("NPC1 Spine idle failed to initialize; showing the NPC placeholders.");
            Destroy(art);
            artwork = null;
            return;
        }
        idleTrack = spineIdle.AnimationState.SetAnimation(0, "idle", true);
        faceSlot = spineIdle.Skeleton.FindSlot("images-face");
        if (faceSlot != null && isActiveAndEnabled) spineIdle.UpdateLocal += ApplySlapFacePose;
        if (bodyRenderer != null) bodyRenderer.enabled = false;
        if (headRenderer != null) headRenderer.enabled = false;
        FaceCamera();
    }

    /// <summary>Locks one idle loop to the BGM's two-beat clap/snare accent.</summary>
    public void SyncIdleToBeat(double beatIndex, double secondsPerBeat)
    {
        if (walking || spineIdle == null || idleTrack == null || secondsPerBeat <= 0.0) return;
        float duration = idleTrack.Animation.Duration;
        spineIdle.timeScale = (float)(duration / (RhythmAccent.BeatsPerCycle * secondsPerBeat));
        long cycle = RhythmAccent.CycleAtBeat(beatIndex);
        if (cycle == lastAccentCycle && syncedIdleClockRevision == RhythmAccent.ClockRevision) return;
        lastAccentCycle = cycle;
        syncedIdleClockRevision = RhythmAccent.ClockRevision;
        double phase = RhythmAccent.PhaseInCycle(beatIndex);
        idleTrack.TrackTime = (float)(phase * duration);
    }

    public void SetWalking(bool value)
    {
        if (spineIdle == null || !spineIdle.IsValid || walking == value) return;
        if (value && spineIdle.Skeleton.Data.FindAnimation("walk") == null) return;
        walking = value;
        if (walking)
        {
            spineIdle.timeScale = 1f;
            walkTrack = spineIdle.AnimationState.SetAnimation(0, "walk", true);
            syncedWalkClockRevision = -1;
            AlignWalkToBeat();
        }
        else
        {
            walkTrack = null;
            idleTrack = spineIdle.AnimationState.SetAnimation(0, "idle", true);
            lastAccentCycle = long.MinValue;
        }
    }

    void AlignWalkToBeat()
    {
        if (walkTrack == null ||
            !RhythmAccent.TryGetLoopTime(walkTrack.Animation.Duration, out float trackTime)) return;
        walkTrack.TrackTime = trackTime;
        syncedWalkClockRevision = RhythmAccent.ClockRevision;
    }

    public void SetFacingLeft(bool facingLeft)
    {
        if (artwork == null) return;
        Vector3 scale = artwork.localScale;
        scale.x = artworkScaleX * (facingLeft ? -1f : 1f);
        artwork.localScale = scale;
    }

    public bool SetSkin(string skinName)
    {
        if (spineIdle == null || !spineIdle.IsValid ||
            spineIdle.Skeleton.Data.FindSkin(skinName) == null) return false;
        if (spineIdle.Skeleton.Skin != null && spineIdle.Skeleton.Skin.Name == skinName) return true;
        StopSlapFaceFlip();
        spineIdle.Skeleton.SetSkin(skinName);
        spineIdle.Skeleton.SetupPoseSlots();
        spineIdle.AnimationState.Apply(spineIdle.Skeleton);
        return true;
    }

    public void BeginCurtainSpin()
    {
        if (artwork == null) return;
        spinDegrees = 0f;
        FaceCamera();
    }

    public void SetCurtainSpin(float degrees) { spinDegrees = degrees; }

    public void StartDizzyStars(Sprite first, Sprite second, float revolutionsPerSecond, float radius, float height)
    {
        if (artwork == null) return;
        if (dizzyStars == null)
        {
            dizzyStars = new SpriteRenderer[4];
            Renderer npcRenderer = spineIdle != null ? spineIdle.GetComponent<Renderer>() : null;
            for (int i = 0; i < dizzyStars.Length; i++)
            {
                var star = new GameObject("DizzyStar_" + (i + 1));
                star.transform.SetParent(transform, false);
                dizzyStars[i] = star.AddComponent<SpriteRenderer>();
                if (npcRenderer != null)
                {
                    dizzyStars[i].sortingLayerID = npcRenderer.sortingLayerID;
                    dizzyStars[i].sortingOrder = npcRenderer.sortingOrder + 2;
                }
            }
        }
        Sprite fallback = GetFallbackStarSprite();
        for (int i = 0; i < dizzyStars.Length; i++)
        {
            dizzyStars[i].sprite = (i & 1) == 0 ? (first != null ? first : fallback)
                : (second != null ? second : (first != null ? first : fallback));
            dizzyStars[i].color = first == null && second == null && (i & 1) != 0
                ? new Color(1f, 0.72f, 0.24f) : Color.white;
            dizzyStars[i].gameObject.SetActive(true);
        }
        dizzyStarSpeed = Mathf.Max(0.1f, revolutionsPerSecond);
        dizzyStarRadius = Mathf.Max(0.05f, radius);
        dizzyStarHeight = height;
        dizzyStarsStartedAt = Time.time;
        dizzyStarsVisible = true;
        FaceCamera();
    }

    public void StopDizzyStars()
    {
        dizzyStarsVisible = false;
        if (dizzyStars == null) return;
        for (int i = 0; i < dizzyStars.Length; i++)
            if (dizzyStars[i] != null) dizzyStars[i].gameObject.SetActive(false);
    }

    static Sprite GetFallbackStarSprite()
    {
        if (fallbackStarSprite != null) return fallbackStarSprite;
        const int size = 64;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        texture.filterMode = FilterMode.Bilinear;
        texture.wrapMode = TextureWrapMode.Clamp;
        var pixels = new Color[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float px = (x + 0.5f - size * 0.5f) / size;
            float py = (y + 0.5f - size * 0.5f) / size;
            float phase = Mathf.Repeat(Mathf.Atan2(py, px) - Mathf.PI * 0.5f, Mathf.PI * 0.4f);
            float point = Mathf.Abs(phase - Mathf.PI * 0.2f) / (Mathf.PI * 0.2f);
            float edge = Mathf.Lerp(0.19f, 0.46f, point);
            float distance = Mathf.Sqrt(px * px + py * py);
            float alpha = Mathf.Clamp01((edge - distance) * size);
            pixels[y * size + x] = new Color(1f, Mathf.Lerp(0.62f, 0.94f, alpha), 0.25f, alpha);
        }
        texture.SetPixels(pixels);
        texture.Apply();
        fallbackStarSprite = Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), size);
        return fallbackStarSprite;
    }

    void UpdateDizzyStars()
    {
        if (!dizzyStarsVisible || dizzyStars == null || viewCamera == null) return;
        Vector3 faceCenter = transform.position + Vector3.up;
        if (faceSlot != null && faceSlot.AppliedPose.Attachment is Spine.RegionAttachment face)
        {
            face.ComputeWorldVertices(faceSlot, face.GetOffsets(faceSlot.AppliedPose), faceVertices, 0);
            float x = (faceVertices[0] + faceVertices[2] + faceVertices[4] + faceVertices[6]) * 0.25f;
            float y = (faceVertices[1] + faceVertices[3] + faceVertices[5] + faceVertices[7]) * 0.25f;
            faceCenter = artwork.TransformPoint(new Vector3(x, y, 0f));
        }
        Vector3 forward = Vector3.ProjectOnPlane(viewCamera.transform.forward, Vector3.up).normalized;
        if (forward.sqrMagnitude < 0.001f) forward = Vector3.forward;
        Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;
        float orbit = (Time.time - dizzyStarsStartedAt) * dizzyStarSpeed * Mathf.PI * 2f;
        for (int i = 0; i < dizzyStars.Length; i++)
        {
            SpriteRenderer star = dizzyStars[i];
            if (star == null || star.sprite == null) continue;
            float angle = orbit + i * Mathf.PI * 0.5f;
            star.transform.position = faceCenter + Vector3.up * (dizzyStarHeight + 0.04f * Mathf.Sin(angle * 2f))
                + dizzyStarRadius * (right * Mathf.Cos(angle) + forward * Mathf.Sin(angle) * 0.6f);
            star.transform.rotation = viewCamera.transform.rotation * Quaternion.Euler(0f, 0f, -angle * Mathf.Rad2Deg);
            float spriteWidth = Mathf.Max(0.001f, star.sprite.bounds.size.x);
            float parentScale = Mathf.Max(0.001f, Mathf.Abs(transform.lossyScale.x));
            star.transform.localScale = Vector3.one * (0.23f / (spriteWidth * parentScale));
        }
    }

    /// <summary>Mirror only the face on a confirmed curtain slap, then let the idle pose return.</summary>
    public void PlaySlapFaceFlip(int screenDirection)
    {
        if (faceSlot == null) return;
        StopSlapFaceFlip();
        faceFlipDirection = screenDirection < 0 ? -1 : 1;
        faceFlipStartedAt = Time.time;
    }

    public void StopSlapFaceFlip()
    {
        faceFlipStartedAt = -1f;
        if (faceSlot != null && faceSlot.Pose.Attachment == faceAnimatedAttachment)
            faceSlot.Pose.Attachment = faceSourceAttachment;
        faceSourceAttachment = null;
        faceAnimatedAttachment = null;
    }

    void ApplySlapFacePose(Spine.Unity.ISkeletonRenderer renderer)
    {
        if (faceSlot == null || faceFlipStartedAt < 0f) return;
        float elapsed = Time.time - faceFlipStartedAt;
        if (elapsed >= FaceFlipDuration) { StopSlapFaceFlip(); return; }

        // Flip the face attachment about its own center. Mirroring the head bone
        // moved the face across the entire head because its pivot is far away.
        Spine.RegionAttachment current = faceSlot.Pose.Attachment as Spine.RegionAttachment;
        if (current == null) return;
        if (faceAnimatedAttachment == null ||
            (current != faceAnimatedAttachment && current != faceSourceAttachment))
        {
            faceSourceAttachment = current;
            faceAnimatedAttachment = (Spine.RegionAttachment)current.Copy();
        }
        faceSlot.Pose.Attachment = faceAnimatedAttachment;
        float amount = elapsed < 0.07f ? Mathf.SmoothStep(0f, 1f, elapsed / 0.07f)
            : elapsed < 0.12f ? 1f
            : 1f - Mathf.SmoothStep(0f, 1f, (elapsed - 0.12f) / (FaceFlipDuration - 0.12f));
        float impactScale = 1f + 0.35f * amount;
        faceAnimatedAttachment.ScaleX = faceSourceAttachment.ScaleX * (1f - 2f * amount) * impactScale;
        faceAnimatedAttachment.ScaleY = faceSourceAttachment.ScaleY * impactScale;
        faceAnimatedAttachment.Rotation = faceSourceAttachment.Rotation + faceFlipDirection * 8f * amount;
        faceAnimatedAttachment.UpdateSequence();
    }

    void LateUpdate()
    {
        if (RhythmAccent.TryGetBeat(out double beatIndex, out double secondsPerBeat))
        {
            if (walking)
            {
                if (syncedWalkClockRevision != RhythmAccent.ClockRevision) AlignWalkToBeat();
            }
            else SyncIdleToBeat(beatIndex, secondsPerBeat);
        }
        if (Head != null) Head.position = transform.position + Vector3.up * 0.88f;
        FaceCamera();
    }

    void AlignBeforeRender(Camera renderingCamera)
    {
        if (renderingCamera == viewCamera) FaceCamera();
    }

    void FaceCamera()
    {
        if (artwork == null || viewCamera == null) return;
        // NpcGroundContact adjusts the artwork's Y after animation. Preserve it
        // while clearing only the horizontal displacement from the yaw spin.
        Vector3 localPosition = artwork.localPosition;
        localPosition.x = artworkHomeLocalPosition.x;
        localPosition.z = artworkHomeLocalPosition.z;
        artwork.localPosition = localPosition;
        // Preserve the NPC's screen-space slap tilt while following map yaw.
        GroundPlaneBillboard.Align(artwork, viewCamera, Mathf.Abs(artworkScaleX), transform.eulerAngles.z);
        if (Mathf.Abs(spinDegrees) > 0.001f)
            artwork.RotateAround(transform.position, Vector3.up, spinDegrees);
        UpdateDizzyStars();
    }
}
