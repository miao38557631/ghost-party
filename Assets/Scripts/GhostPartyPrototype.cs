using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using GhostParty.LevelWhitebox;

/// <summary>
/// First playable prototype for "别在这儿蹦跶": exploration -> curtain prank close-up -> guest exit.
/// Scene-authored world-space canvases are shared by the sample and whitebox prototypes.
/// </summary>
public sealed class GhostPartyPrototype : MonoBehaviour
{
    public enum Mode { Explore, Closeup }
    public enum PrankStage { CurtainSequence, Complete, Escaped }
    public enum Language { Chinese, English }
    public enum Difficulty { Normal, Easy }
    enum CurtainAction { Tap, AutoLift, AutoApproach, AutoWrapComplete, DragRight, DragDown, SwipeLeft, SwipeRight, WindLeft, Hold, ThrowRightRelease }

    [Serializable]
    sealed class CurtainStepConfig
    {
        public CurtainAction action;
        [Min(1)] public int durationBeats = 1;

        public CurtainStepConfig(CurtainAction action, int durationBeats = 1)
        {
            this.action = action;
            this.durationBeats = Mathf.Max(1, durationBeats);
        }
    }

    // The curtain sequence is data: operation, direction, and occupied beats
    // are kept together so timing, cue icons and performance can be changed in
    // one place. The guest approach is an unmetered transition after two taps.
    [SerializeField] List<CurtainStepConfig> curtainPlan = BuildDefaultCurtainPlan();

    static List<CurtainStepConfig> BuildDefaultCurtainPlan()
    {
        return new List<CurtainStepConfig>
        {
            new CurtainStepConfig(CurtainAction.Tap),
            new CurtainStepConfig(CurtainAction.Tap),
            new CurtainStepConfig(CurtainAction.AutoApproach),
            new CurtainStepConfig(CurtainAction.DragRight),
            new CurtainStepConfig(CurtainAction.DragDown),
            new CurtainStepConfig(CurtainAction.AutoWrapComplete),
            new CurtainStepConfig(CurtainAction.SwipeLeft),
            new CurtainStepConfig(CurtainAction.SwipeRight),
            new CurtainStepConfig(CurtainAction.SwipeLeft),
            new CurtainStepConfig(CurtainAction.SwipeRight),
            new CurtainStepConfig(CurtainAction.SwipeLeft),
            new CurtainStepConfig(CurtainAction.SwipeRight),
            new CurtainStepConfig(CurtainAction.SwipeLeft),
            new CurtainStepConfig(CurtainAction.SwipeRight),
            new CurtainStepConfig(CurtainAction.WindLeft),
            new CurtainStepConfig(CurtainAction.Hold),
            new CurtainStepConfig(CurtainAction.ThrowRightRelease)
        };
    }

    int PlanCount { get { return curtainPlan == null ? 0 : curtainPlan.Count; } }
    CurtainAction PlanAction(int index) { return curtainPlan[index].action; }
    int PlanDuration(int index) { return PlanAction(index) == CurtainAction.AutoApproach ? 0 : Mathf.Max(1, curtainPlan[index].durationBeats); }
    int CurrentPlanBeatNumber()
    {
        int beat = 1;
        for (int i = 0; i < curtainStep && i < PlanCount; i++) beat += PlanDuration(i);
        return Mathf.Min(beat, TotalPlanBeats);
    }
    int TotalPlanBeats
    {
        get
        {
            int total = 0;
            for (int i = 0; i < PlanCount; i++) total += PlanDuration(i);
            return Mathf.Max(1, total);
        }
    }
    int CurrentStepDuration { get { return curtainStep < PlanCount ? Mathf.Max(1, PlanDuration(curtainStep)) : 1; } }
    CurtainAction CurrentAction { get { return curtainStep < PlanCount ? PlanAction(curtainStep) : CurtainAction.Tap; } }
    bool IsAutomaticAction(CurtainAction action)
    {
        return action == CurtainAction.AutoLift || action == CurtainAction.AutoApproach || action == CurtainAction.AutoWrapComplete;
    }

    [Serializable]
    public class HudLayoutSettings
    {
        [Header("Panel")]
        public Vector2 panelAnchor = new Vector2(0.19f, 0.79f);
        public Vector2 panelSize = new Vector2(0.36f, 0.38f);
        [Header("Rows: normalized screen anchor / size / font")]
        public Vector2 titleAnchor = new Vector2(0.19f, 0.945f);
        public Vector2 titleSize = new Vector2(0.32f, 0.05f);
        [Range(10, 40)] public int titleFontSize = 16;
        public Vector2 actionAnchor = new Vector2(0.19f, 0.855f);
        public Vector2 actionSize = new Vector2(0.32f, 0.11f);
        [Range(8, 32)] public int actionFontSize = 12;
        public Vector2 progressAnchor = new Vector2(0.19f, 0.745f);
        public Vector2 progressSize = new Vector2(0.32f, 0.045f);
        [Range(8, 32)] public int progressFontSize = 12;
        public Vector2 promptAnchor = new Vector2(0.19f, 0.675f);
        public Vector2 promptSize = new Vector2(0.32f, 0.06f);
        [Range(8, 36)] public int promptFontSize = 13;
        public Vector2 statusAnchor = new Vector2(0.19f, 0.605f);
        public Vector2 statusSize = new Vector2(0.32f, 0.055f);
        [Range(8, 28)] public int statusFontSize = 11;
        public Vector2 feedbackAnchor = new Vector2(0.19f, 0.515f);
        public Vector2 feedbackSize = new Vector2(0.32f, 0.05f);
        [Range(10, 40)] public int feedbackFontSize = 15;
    }

    [Header("HUD Layout (edit in Inspector)")]
    [SerializeField] HudLayoutSettings hudLayout = new HudLayoutSettings();
    [Tooltip("F8 toggles the original diagnostic panel. Player prompts are shown separately.")]
    [SerializeField] bool developerHudVisible = false;

    [Header("Language")]
    [SerializeField] Language language = Language.Chinese;
    [SerializeField] Difficulty difficulty = Difficulty.Normal;
    [SerializeField] bool beatAssistEnabled = false;

    [Header("Tuning")]
    [SerializeField] float interactionRange = 2.0f;
    [SerializeField] float beatBpm = 112f;
    [SerializeField, Range(0.05f, 1f)] float bgmVolume = 0.34f;
    [Header("Slap sound")]
    [SerializeField, Tooltip("Optional recorded slap. Empty uses a generated placeholder sound.")] AudioClip slapSound;
    [SerializeField, Range(0f, 1f)] float slapVolume = 0.7f;
    [Header("Dizzy stars")]
    [SerializeField, Tooltip("Optional first star PNG imported as Sprite. A generated star is used until assigned.")] Sprite dizzyStarA;
    [SerializeField, Tooltip("Optional second star PNG imported as Sprite.")] Sprite dizzyStarB;
    [SerializeField, Range(0.2f, 2f)] float dizzyStarRevolutionsPerSecond = 0.85f;
    [SerializeField, Range(0.05f, 0.6f)] float dizzyStarRadius = 0.28f;
    [SerializeField, Range(0f, 0.8f)] float dizzyStarHeight = 0.34f;
    [SerializeField, Range(0.08f, 0.40f)] float beatTolerance = 0.34f;
    [SerializeField, Range(0.30f, 0.49f)] float easyBeatTolerance = 0.46f;
    [SerializeField, Min(1)] int normalMissesPerEscapeSegment = 2;
    [SerializeField, Min(1)] int easyMissesPerEscapeSegment = 3;
    [SerializeField, Range(-0.15f, 0.15f)] float rhythmCalibrationSeconds = 0f;
    [SerializeField, Range(0.5f, 2f)] float firstInputLeadBeats = 1f;
    [SerializeField, Range(0.05f, 0.50f)] float gestureStartLeadBeats = 0.30f;
    [SerializeField, Range(0.02f, 0.20f)] float curtainGestureThreshold = 0.035f;
    [SerializeField, Range(0.02f, 0.20f)] float easyGestureThreshold = 0.022f;

    Gamepad gestureGamepad;
    int observedInputRevision = -1;
    bool inputWasSuspended;

    Mode mode = Mode.Explore;
    PrankStage stage = PrankStage.CurtainSequence;
    [Header("Scene curtain visual")]
    [SerializeField, Tooltip("Level01 white Spine curtain; retain the interaction, collision and camera anchor.")]
    SpineCurtainDragIK curtainVisual;
    [SerializeField] bool tutorialFirstTapOnly;
    [SerializeField, Min(0.1f)] float npcAttractionRadius = 8f;
    [SerializeField, Tooltip("Offset used only by the standalone tutorial scene.")]
    float guestSpotXOffset = 2f;
    [SerializeField, Tooltip("X/Z are world-axis offsets from the Curtain position. Y adjusts the NPC's current standing height.")]
    Vector3 curtainGuestOffset = new Vector3(0.5f, 0f, -0.5f);
    public SpineCurtainDragIK CurtainVisual => curtainVisual;
    [SerializeField] Transform ghost;
    Transform curtain, guest, guestHead;
    PrankNpcActor guestActor;
    NpcNavMover guestNavigator;
    Camera cam;
    Canvas canvas;
    GameObject embeddedHudContent;
    CurtainPossessionPrompt possessionPrompt;
    Text prompt, inputCueIcon, status, title, actionHint, progressText, feedback, difficultyButtonText;
    Button difficultyButton;
    Text beatAssistButtonText;
    Image vignette, beatFlash, topHudPanel, bottomHudPanel;
    Canvas worldCueCanvas;
    CurtainGameplayUI gameplayUI;
    Text worldCueText;
    Canvas nextWorldCueCanvas;
    Text nextWorldCueText;
    Canvas escapeGaugeCanvas;
    Image escapeGaugeFill;
    Text escapeGaugeText;
    RectTransform gestureGuideRoot;
    CanvasGroup gestureGuideGroup;
    Image gestureGuideLine;
    Image gestureGuideStart;
    Image gestureGuideTarget;
    Text gestureGuideArrow;
    Text gestureGuideStartText;
    Text gestureGuideTargetText;
    int escapeProgress;
    int displayedEscapeProgress;
    int consecutiveEmptyBeats;
    long lastGaugeAccentCycle = long.MinValue;
    [SerializeField] float escapeZoomPerSegment = 0.12f;
    double lastEscapeCountedBeat = double.NaN;
    float feedbackUntil;
    AudioSource music;
    AudioSource slapAudio;
    AudioClip generatedSlapSound;
    BeatClock beatClock;
    Vector3 exploreGhostPos = new Vector3(-4.6f, 0.38f, -1.5f);
    Vector3 guestHome = new Vector3(2.6f, 0.62f, 1.2f);
    Vector3 curtainHome;
    Quaternion curtainRotationHome;
    bool embeddedInLevel;
    bool embeddedReady;
    public bool TutorialTapConfirmed => tutorialFirstTapOnly && IsEmbeddedPrankActive && curtainStep > 0;

    public void SetTutorialMusicBlend(float blend)
    {
        if (tutorialFirstTapOnly && music != null) music.volume = bgmVolume * Mathf.Clamp01(blend);
    }
    Vector3 embeddedGhostReturnPosition;
    public event Action EmbeddedPrankFinished;
    Vector3 curtainScaleHome;
    Vector3 guestHeadHome;
    Vector3 guestHeadScaleHome;
    Vector3 guestScaleHome = Vector3.one;
    Vector3 guestLaunchOrigin;
    Quaternion guestLaunchRotation;
    Vector3 guestLaunchScale;
    Vector3 curtainLaunchOrigin;
    Quaternion curtainLaunchRotation;
    Vector3 curtainLaunchScale;
    double curtainTargetBeat;
    int curtainStep;
    bool curtainHeld;
    bool gestureArmed;
    bool gestureStartCaptured;
    bool gestureRetryPending;
    float gestureRetryReadyAt;
    CurtainAction lastPerformedAction;
    float actionImpactUntil;
    Vector3 curtainGuestSpot = new Vector3(2.6f, 0.62f, 2.9f);
    float approachStartedAt = -1f;
    bool guestReachedCurtain;
    const float ApproachDurationSeconds = 1.15f;
    float stageStartedAt;
    Vector3 gestureStart;
    float closeupPulse;
    float guestLeaveAt = -1f;
    // Camera feedback stays separate from game judgement: a failed gesture only
    // previews its direction, while a successful beat is what earns the punch.
    int renderedHudStep = -1;
    int renderedCueStep = -1;
    double renderedTargetBeat = double.NaN;
    bool renderedGestureArmed;
    string renderedRetryMessage;
    Language renderedHudLanguage;
    Language renderedCueLanguage;
    PrankStage renderedHudStage;
    CurtainAction cameraImpactAction;
    float cameraImpactStartedAt = -1f;
    float cameraZoomStartOffset;
    float appliedCameraZoomOffset;
    float appliedPressureZoomOffset;
    float pressureZoomTarget;
    float pressureZoomStart;
    float pressureZoomStartedAt = -1f;
    CurtainAction cameraPanAction;
    float cameraPanStartedAt = -1f;
    Vector3 cameraPanVelocity;
    bool cameraGestureStarted;
    float cameraReboundStartedAt = -1f;
    Vector3 cameraReboundOffset;
    Vector3 appliedCameraActionOffset;
    float worldCueCloseupBlend;
    string retryMessage = "";
    // Temporary diagnostics: fixed-size sampling, no per-frame strings or logging.
    [SerializeField] bool motionDiagnosticsEnabled = true;
    readonly MotionSample[] motionSamples = new MotionSample[8192];
    int motionWriteIndex, motionSampleCount, motionEvents;
    bool motionSessionActive, motionFinishPending;
    float motionSessionStartedAt;
    string motionSessionId;
    int motionPart;
    Vector3 previousDiagnosticMouse;
    bool diagnosticMouseInitialized;
    double gameplayCpuMs, cameraCpuMs;
    Task<string> motionExportTask;

    [Flags]
    enum MotionEvent { Press = 1, Release = 2, PanStart = 4, Armed = 8, Success = 16, Failure = 32, SessionStart = 64, SessionEnd = 128 }

    struct MotionSample
    {
        public int frame, step, action, events;
        public bool held, armed, closeup, edge;
        public float time, frameMs, scaledMs, zoom;
        public double beat, target, gameplayMs, cameraMs;
        public Vector3 mouse, mouseDelta, camera, offset, guest, curtain;
        public Vector2 mouseAxes;
    }

    static GhostPartyPrototype instance;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        // These scenes are authored independently of the runtime prank prototype.
        string scenePath = UnityEngine.SceneManagement.SceneManager.GetActiveScene().path;
        if (scenePath == GhostPartyMainMenu.ScenePath || scenePath == GhostPartyOpening.ScenePath ||
            scenePath.StartsWith("Assets/LevelWhitebox/", StringComparison.Ordinal)) return;
        if (FindObjectOfType<GhostPartyPrototype>() != null) return;
        var go = new GameObject("GhostPartyPrototype_Runtime");
        instance = go.AddComponent<GhostPartyPrototype>();
    }

    void Awake()
    {
        if (instance != null && instance != this) { Destroy(gameObject); return; }
        instance = this;
        language = GhostLanguage.Current;
        Application.targetFrameRate = 120;
        if (curtainPlan == null || curtainPlan.Count == 0) curtainPlan = BuildDefaultCurtainPlan();
        embeddedInLevel = tutorialFirstTapOnly || UnityEngine.SceneManagement.SceneManager.GetActiveScene().path == "Assets/LevelWhitebox/Scenes/Level01_FirstFloor.unity";
        if (embeddedInLevel) return; // WhiteboxPlayable creates the shared ghost after scene Awake.
        BuildWorld();
        BuildAudio();
        BuildHud();
        SetExplorePrompt();
    }

    void OnEnable() { GhostLanguage.Changed += OnLanguageChanged; OnLanguageChanged(); }

    void Start()
    {
        if (!embeddedInLevel) return;
        cam = Camera.main;
        var player = ghost != null ? ghost.gameObject : GameObject.Find("InvisibleGhost");
        if (cam == null || player == null)
        {
            Debug.LogError("The curtain encounter needs a Main Camera and ghost player.", this);
            enabled = false;
            return;
        }
        ghost = player.transform;
        curtain = transform;
        if (curtainVisual != null)
        {
            curtainVisual.UseGameplayControl();
            curtainVisual.SetIdleBeatHint(true);
            var placeholder = curtain.GetComponent<MeshRenderer>();
            if (placeholder != null) placeholder.enabled = false;
        }
        curtainHome = curtain.position;
        curtainRotationHome = curtain.rotation;
        curtainScaleHome = curtain.localScale;
        var levelGuest = GameObject.Find("CurtainGuest");
        guestHome = levelGuest != null ? levelGuest.transform.position : curtainHome + new Vector3(3.1f, -1.37f, -0.15f);
        guestHome.y = 0.62f;
        curtainGuestSpot = curtainHome + Vector3.right * guestSpotXOffset;
        curtainGuestSpot.y = 0.62f;
        guest = levelGuest != null ? levelGuest.transform
            : MakeCircle("CurtainGuest", guestHome, 0.62f, new Color(0.84f, 0.50f, 0.38f)).transform;
        guest.position = guestHome;
        guestActor = guest.GetComponent<PrankNpcActor>();
        if (guestActor == null) guestActor = guest.gameObject.AddComponent<PrankNpcActor>();
        guestNavigator = guest.GetComponent<NpcNavMover>();
        if (guestNavigator != null && guestNavigator.enabled)
        {
            // This one authored guest guarantees a nearby candidate even when
            // the random spawner places every other NPC farther away.
            guestNavigator.SetRoamRadius(3.5f);
            guestNavigator.SetMinimumWalkDistance(1f);
        }
        guestActor.EnsureInitialized(cam);
        guestHead = guestActor.Head;
        if (guestHead != null)
        {
            guestHeadHome = guestHead.position;
            guestHeadScaleHome = guestHead.localScale;
        }
        guestScaleHome = guest.localScale;
        BuildAudio();
        if (tutorialFirstTapOnly) SetTutorialMusicBlend(0f);
        BuildHud();
        SetExplorePrompt();
        SetEmbeddedHudVisible(false);
        embeddedReady = true;
    }

    public bool IsEmbeddedPrankActive { get { return embeddedInLevel && embeddedReady && mode == Mode.Closeup; } }
    public bool CanStartEmbeddedPrank { get { return isActiveAndEnabled && embeddedInLevel && embeddedReady && mode == Mode.Explore; } }

    public void StartEmbeddedPrank(bool resumeAfterFirstTap = false)
    {
        if (!CanStartEmbeddedPrank) return;
        embeddedGhostReturnPosition = ghost.position;
        SetEmbeddedHudVisible(true);
        BeginPrank(resumeAfterFirstTap);
    }

    void Update()
    {
        if (embeddedInLevel && !embeddedReady) return;
        if (GhostInput.Suspended)
        {
            if (!inputWasSuspended) ResetGestureState();
            inputWasSuspended = true;
            return;
        }
        inputWasSuspended = false;
        if (observedInputRevision != GhostInput.DeviceRevision)
        {
            observedInputRevision = GhostInput.DeviceRevision;
            curtainHeld = gestureArmed = gestureStartCaptured = cameraGestureStarted = false;
            gestureGamepad = null;
            renderedCueStep = renderedHudStep = -1;
        }
        long diagnosticStart = System.Diagnostics.Stopwatch.GetTimestamp();
        motionEvents = 0;
        if (GhostInput.KeyDown(KeyCode.F9))
        {
            if (motionDiagnosticsEnabled) FinishMotionSession();
            motionDiagnosticsEnabled = !motionDiagnosticsEnabled;
            diagnosticMouseInitialized = false;
            Debug.Log("Motion diagnostics: " + (motionDiagnosticsEnabled ? "ON (automatic full-round capture)" : "OFF"));
        }
        if (motionExportTask != null && motionExportTask.IsCompleted)
        {
            if (motionExportTask.IsFaulted) Debug.LogWarning("Motion capture export failed: " + motionExportTask.Exception.GetBaseException().Message);
            else Debug.Log("Motion capture saved: " + motionExportTask.Result);
            motionExportTask = null;
        }
        if (motionDiagnosticsEnabled)
        {
            if (GhostInput.MouseDown(0)) motionEvents |= (int)MotionEvent.Press;
            if (GhostInput.MouseUp(0)) motionEvents |= (int)MotionEvent.Release;
        }
        if (beatClock != null) beatClock.Tick();
        UpdateFeedback();
        UpdateBeatCue();
        HandleDeveloperShortcuts();
        if (mode == Mode.Explore) { if (embeddedInLevel) UpdateEmbeddedExplore(); else UpdateExplore(); }
        else UpdateCloseup();
        UpdateCurtainDragVisual();
        gameplayCpuMs = ElapsedDiagnosticMs(diagnosticStart);
    }

    void LateUpdate()
    {
        if (embeddedInLevel && !embeddedReady) return;
        // Compose the camera once, after gameplay has finished moving the scene.
        long diagnosticStart = System.Diagnostics.Stopwatch.GetTimestamp();
        if (!embeddedInLevel) UpdateCamera();
        cameraCpuMs = ElapsedDiagnosticMs(diagnosticStart);
        UpdateWorldCue();
        UpdateGestureGuide();
        UpdateEscapeGauge();
        UpdatePlayerHud();
        SampleMotionDiagnostics();
    }

    static double ElapsedDiagnosticMs(long started)
    {
        return (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
    }

    void SampleMotionDiagnostics()
    {
        if (!motionDiagnosticsEnabled || cam == null) return;
        if (!motionSessionActive && mode == Mode.Closeup) StartMotionSession();
        if (!motionSessionActive) return;
        if (motionFinishPending) motionEvents |= (int)MotionEvent.SessionEnd;
        Vector3 mouse = GhostInput.MousePosition;
        motionSamples[motionWriteIndex] = new MotionSample
        {
            frame = Time.frameCount, time = Time.unscaledTime,
            frameMs = Time.unscaledDeltaTime * 1000f, scaledMs = Time.deltaTime * 1000f,
            step = curtainStep, action = stage == PrankStage.CurtainSequence && curtainStep < PlanCount ? (int)PlanAction(curtainStep) : -1,
            closeup = mode == Mode.Closeup, events = motionEvents, held = curtainHeld, armed = gestureArmed,
            beat = beatClock == null ? 0.0 : beatClock.BeatIndex, target = curtainTargetBeat,
            mouse = mouse, mouseDelta = diagnosticMouseInitialized ? mouse - previousDiagnosticMouse : Vector3.zero,
            mouseAxes = new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y")),
            edge = mouse.x <= 1f || mouse.y <= 1f || mouse.x >= Screen.width - 1f || mouse.y >= Screen.height - 1f,
            camera = cam.transform.position, offset = Quaternion.Inverse(cam.transform.rotation) * appliedCameraActionOffset,
            zoom = cam.orthographicSize, guest = guest == null ? Vector3.zero : guest.position,
            curtain = curtain == null ? Vector3.zero : curtain.position,
            gameplayMs = gameplayCpuMs, cameraMs = cameraCpuMs
        };
        previousDiagnosticMouse = mouse;
        diagnosticMouseInitialized = true;
        motionWriteIndex++;
        motionSampleCount++;
        // Long rounds are saved in numbered chunks, never overwritten by a ring.
        if (motionSampleCount == motionSamples.Length) ExportMotionCapture();
        if (motionFinishPending) FinishMotionSession();
    }

    void StartMotionSession()
    {
        if (!motionDiagnosticsEnabled) return;
        FinishMotionSession();
        motionSessionActive = true;
        motionFinishPending = false;
        motionSessionStartedAt = Time.unscaledTime;
        motionSessionId = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture)
            + "-" + Guid.NewGuid().ToString("N").Substring(0, 8);
        motionPart = 0;
        diagnosticMouseInitialized = false;
        motionEvents |= (int)MotionEvent.SessionStart;
    }

    void FinishMotionSession()
    {
        if (!motionSessionActive) return;
        ExportMotionCapture();
        motionSessionActive = false;
        motionFinishPending = false;
    }

    void ExportMotionCapture()
    {
        if (!motionSessionActive || motionSampleCount == 0) return;
        float sessionStart = motionSessionStartedAt;
        var snapshot = new MotionSample[motionSampleCount];
        Array.Copy(motionSamples, snapshot, motionSampleCount);
        string directory = Path.Combine(Application.dataPath, "..", "Logs", "MotionDiagnostics");
        string path = Path.Combine(directory, "round-" + motionSessionId + "-part" + (++motionPart).ToString("D3", CultureInfo.InvariantCulture) + ".csv");
        motionWriteIndex = motionSampleCount = 0;
        Task<string> previousExport = motionExportTask;
        // Formatting and disk I/O happen only after the capture, off the game thread.
        // The worker uses copied values and no Unity APIs.
        motionExportTask = Task.Run(async () =>
        {
            // Serialize background writes without blocking the next round.
            // A failed earlier write must not discard this later capture.
            if (previousExport != null)
            {
                try { await previousExport.ConfigureAwait(false); }
                catch (Exception) { /* Each part has its own file; still save this one. */ }
            }
            Directory.CreateDirectory(directory);
            var csv = new StringBuilder(65536);
            csv.AppendLine("# automatic full-round capture; numbered parts belong to the same round; relative_time_s is seconds since round start");
            csv.AppendLine("# events: 1=press,2=release,4=pan_start,8=armed,16=success,32=failure,64=round_start,128=round_end; values combine as bit flags");
            csv.AppendLine("# action: -1=none,0=tap,1=auto_lift,2=auto_approach,3=drag_right,4=drag_down,5=swipe_left,6=swipe_right,7=wind_left,8=throw_right; times in ms; positions in Unity world units");
            csv.AppendLine("frame,relative_time_s,frame_ms,scaled_ms,closeup,step,action,events,held,armed,beat,target,mouse_x,mouse_y,mouse_dx,mouse_dy,mouse_axis_x,mouse_axis_y,cursor_edge,camera_x,camera_y,camera_z,pan_x,pan_y,ortho_size,guest_x,guest_y,guest_z,curtain_x,curtain_y,curtain_z,gameplay_cpu_ms,camera_cpu_ms");
            foreach (MotionSample s in snapshot)
            {
                csv.AppendFormat(CultureInfo.InvariantCulture,
                    "{0},{1:F6},{2:F4},{3:F4},{4},{5},{6},{7},{8},{9},{10:F6},{11:F6},{12:F3},{13:F3},{14:F3},{15:F3},{16:F4},{17:F4},{18},{19:F6},{20:F6},{21:F6},{22:F6},{23:F6},{24:F6},{25:F6},{26:F6},{27:F6},{28:F6},{29:F6},{30:F6},{31:F6},{32:F6}\n",
                    s.frame, s.time - sessionStart, s.frameMs, s.scaledMs, s.closeup ? 1 : 0, s.step, s.action, s.events,
                    s.held ? 1 : 0, s.armed ? 1 : 0, s.beat, s.target, s.mouse.x, s.mouse.y, s.mouseDelta.x, s.mouseDelta.y,
                    s.mouseAxes.x, s.mouseAxes.y, s.edge ? 1 : 0, s.camera.x, s.camera.y, s.camera.z,
                    s.offset.x, s.offset.y, s.zoom, s.guest.x, s.guest.y, s.guest.z,
                    s.curtain.x, s.curtain.y, s.curtain.z, s.gameplayMs, s.cameraMs);
            }
            File.WriteAllText(path, csv.ToString(), new UTF8Encoding(false));
            return Path.GetFullPath(path);
        });
    }

    void OnDisable()
    {
        GhostLanguage.Changed -= OnLanguageChanged;
        if (curtainVisual != null)
        {
            curtainVisual.SetIdleBeatHint(false);
            curtainVisual.ReleaseGameplay();
        }
        GhostInput.StopHaptics();
        RhythmAccent.ClearClock();
        // Stopping Play mode or disabling the component preserves a partial round.
        FinishMotionSession();
        if (motionExportTask != null)
        {
            try { motionExportTask.GetAwaiter().GetResult(); }
            catch (Exception exception) { Debug.LogWarning("Motion capture export failed: " + exception.Message); }
        }
    }

    void BuildWorld()
    {
        cam = Camera.main;
        if (cam == null)
        {
            var cameraGo = new GameObject("Main Camera");
            cam = cameraGo.AddComponent<Camera>();
            cameraGo.tag = "MainCamera";
            cameraGo.AddComponent<AudioListener>();
        }
        // High, diagonal orthographic camera: a 2.5D room view inspired by isometric narrative RPGs.
        cam.orthographic = true;
        cam.orthographicSize = 6.4f;
        cam.transform.position = new Vector3(9.0f, 10.5f, -12.0f);
        cam.transform.rotation = Quaternion.LookRotation(new Vector3(0, 0.5f, 1.0f) - cam.transform.position, Vector3.up);
        cam.backgroundColor = new Color(0.055f, 0.07f, 0.12f);

        // Room plane uses X/Z for floor movement and Y for height.
        MakeRect("BackWall", new Vector3(0, 3.2f, 4.4f), new Vector3(16, 6.4f, 0.2f), new Color(0.22f, 0.16f, 0.20f));
        MakeRect("LeftWall", new Vector3(-7.9f, 3.2f, 0.4f), new Vector3(0.2f, 6.4f, 8.0f), new Color(0.18f, 0.14f, 0.18f));
        MakeRect("Floor", new Vector3(0, -0.12f, 0.4f), new Vector3(16, 0.24f, 8.2f), new Color(0.33f, 0.22f, 0.18f));
        MakeRect("Rug", new Vector3(0, 0.03f, 0.6f), new Vector3(9, 0.08f, 5.2f), new Color(0.16f, 0.21f, 0.25f));
        MakeRect("Window", new Vector3(4.0f, 3.5f, 4.25f), new Vector3(3.4f, 3.3f, 0.15f), new Color(0.08f, 0.16f, 0.26f));
        curtain = MakeRect("Curtain", new Vector3(2.6f, 3.4f, 4.05f), new Vector3(1.2f, 3.6f, 0.25f), new Color(0.54f, 0.11f, 0.22f)).transform;
        MakeRect("Sofa", new Vector3(-1.6f, 0.68f, 1.6f), new Vector3(3.2f, 1.4f, 1.6f), new Color(0.27f, 0.33f, 0.40f));
        MakeRect("Table", new Vector3(2.0f, 0.72f, -0.55f), new Vector3(2.2f, 0.18f, 1.25f), new Color(0.38f, 0.24f, 0.15f));
        MakeRect("TableLeg", new Vector3(2.0f, 0.25f, -0.55f), new Vector3(0.18f, 0.65f, 0.3f), new Color(0.25f, 0.15f, 0.10f));
        guest = MakeCircle("Guest", guestHome, 0.62f, new Color(0.84f, 0.50f, 0.38f)).transform;
        guestActor = guest.gameObject.AddComponent<PrankNpcActor>();
        guestActor.EnsureInitialized(cam);
        guestHead = guestActor.Head;
        curtainHome = curtain.position;
        curtainScaleHome = curtain.localScale;
        guestHeadHome = guestHead.position;
        guestHeadScaleHome = guestHead.localScale;
        guestScaleHome = guest.localScale;
        if (ghost == null) ghost = GhostPlayerAvatar.Create(exploreGhostPos);
    }
    void BuildAudio()
    {
        var go = new GameObject("BGM_BeatClock");
        go.transform.SetParent(transform);
        music = go.AddComponent<AudioSource>();
        music.loop = true;
        music.playOnAwake = false;
        music.spatialBlend = 0f;
        music.volume = bgmVolume;
        slapAudio = go.AddComponent<AudioSource>();
        slapAudio.playOnAwake = false;
        slapAudio.spatialBlend = 0f;
        generatedSlapSound = CreateGeneratedSlapSound();

        // 8 bars / 32 quarter notes: the clip length is an exact multiple of the same beat clock.
        const int sampleRate = 44100;
        const int beatsPerLoop = 32;
        double requestedSecondsPerBeat = 60.0 / Math.Max(1f, beatBpm);
        int samples = Mathf.RoundToInt((float)(requestedSecondsPerBeat * beatsPerLoop * sampleRate));
        // The clip must contain an integer number of samples. Drive both synthesis and
        // judging from the quantized duration so the beat grid cannot drift on loop.
        double secondsPerBeat = samples / (double)(beatsPerLoop * sampleRate);
        var clip = AudioClip.Create($"Prototype_BGM_8bar_{60.0 / secondsPerBeat:0.##}BPM", samples, 1, sampleRate, false);
        var data = new float[samples];
        float[] bassNotes = { 55f, 55f, 65.41f, 73.42f, 55f, 55f, 49f, 65.41f };
        float[] padRoots = { 110f, 130.81f, 146.83f, 123.47f };

        for (int i = 0; i < samples; i++)
        {
            float t = i / (float)sampleRate;
            float beatPosition = t / (float)secondsPerBeat;
            int beatIndex = Mathf.FloorToInt(beatPosition);
            float beatPhase = beatPosition - beatIndex;
            float beatTime = beatPhase * (float)secondsPerBeat;
            int barBeat = beatIndex % 4;
            int barIndex = (beatIndex / 4) % 8;

            // Four-on-the-floor kick. The first beat of every bar is accented.
            float kickEnv = Mathf.Exp(-beatTime * 15f);
            float kickFreq = Mathf.Lerp(58f, 38f, Mathf.Clamp01(beatTime * 9f));
            float kick = Mathf.Sin(2f * Mathf.PI * kickFreq * beatTime) * kickEnv * (barBeat == 0 ? 0.52f : 0.38f);

            // Snare/clap on beats 2 and 4.
            float snare = 0f;
            if (RhythmAccent.IsAccentBeat(beatIndex))
            {
                float snareEnv = Mathf.Exp(-beatTime * 22f);
                float noise = DeterministicNoise(i);
                snare = (noise * 0.22f + Mathf.Sin(2f * Mathf.PI * 185f * beatTime) * 0.08f) * snareEnv;
            }

            // Bright eighth-note hi-hat so the beat remains audible during close-up input.
            float eighthPosition = beatPosition * 2f;
            float eighthPhase = eighthPosition - Mathf.Floor(eighthPosition);
            float hatTime = eighthPhase * (float)secondsPerBeat * 0.5f;
            float hatEnv = Mathf.Exp(-hatTime * 55f);
            float hat = DeterministicNoise(i + Mathf.FloorToInt(eighthPosition)) * hatEnv * 0.055f;
            if (Mathf.FloorToInt(eighthPosition) % 2 == 0) hat *= 1.18f;

            // Repeating bass pulse, one note per beat.
            float bassFreq = bassNotes[beatIndex % bassNotes.Length];
            float bassEnv = 0.30f + 0.70f * Mathf.Exp(-beatTime * 5f);
            float bass = Mathf.Sin(2f * Mathf.PI * bassFreq * t) * bassEnv * 0.13f;

            // Soft four-chord pad keeps it musical without masking the transients.
            float padRoot = padRoots[barIndex % padRoots.Length];
            float pad = (Mathf.Sin(2f * Mathf.PI * padRoot * t) * 0.018f
                       + Mathf.Sin(2f * Mathf.PI * padRoot * 1.25f * t) * 0.012f
                       + Mathf.Sin(2f * Mathf.PI * padRoot * 1.5f * t) * 0.009f);

            float downbeatAccent = barBeat == 0 ? Mathf.Exp(-beatTime * 12f) * 0.055f : 0f;
            data[i] = Mathf.Clamp(kick + snare + hat + bass + pad + downbeatAccent, -0.85f, 0.85f);
        }

        clip.SetData(data, 0);
        music.clip = clip;
        double outputLatency = EstimateOutputLatencySeconds();
        double heardBeatCompensation = Math.Max(0.0, outputLatency + rhythmCalibrationSeconds);
        beatClock = new BeatClock(secondsPerBeat, heardBeatCompensation);
        double startDsp = AudioSettings.dspTime + 0.1;
        music.PlayScheduled(startDsp);
        beatClock.Start(startDsp);
        RhythmAccent.ConfigureClock(startDsp, secondsPerBeat, heardBeatCompensation);
        Debug.Log($"Rhythm grid: {60.0 / secondsPerBeat:0.##} BPM, {secondsPerBeat * 1000.0:0.0} ms/beat, " +
                  $"heard-output compensation {heardBeatCompensation * 1000.0:0.0} ms.");
    }

    static double EstimateOutputLatencySeconds()
    {
        AudioSettings.GetDSPBufferSize(out int bufferLength, out int bufferCount);
        int outputRate = Math.Max(1, AudioSettings.outputSampleRate);
        return Math.Max(0, bufferLength) * (double)Math.Max(1, bufferCount) / outputRate;
    }

    static float DeterministicNoise(int index)
    {
        float value = Mathf.Sin(index * 12.9898f) * 43758.5453f;
        return (value - Mathf.Floor(value)) * 2f - 1f;
    }

    static AudioClip CreateGeneratedSlapSound()
    {
        const int sampleRate = 44100;
        int sampleCount = Mathf.RoundToInt(sampleRate * 0.16f);
        var clip = AudioClip.Create("CurtainSlap_Placeholder", sampleCount, 1, sampleRate, false);
        var data = new float[sampleCount];
        float filteredNoise = 0f;
        for (int i = 0; i < sampleCount; i++)
        {
            float t = i / (float)sampleRate;
            float noise = DeterministicNoise(i + 19071);
            filteredNoise += (noise - filteredNoise) * 0.18f;
            float crack = (noise - filteredNoise) * Mathf.Exp(-t * 58f) * 0.72f;
            float bodyFrequency = Mathf.Lerp(180f, 95f, Mathf.Clamp01(t * 12f));
            float body = Mathf.Sin(2f * Mathf.PI * bodyFrequency * t) * Mathf.Exp(-t * 31f) * 0.32f;
            float secondTap = t > 0.018f
                ? noise * Mathf.Exp(-(t - 0.018f) * 85f) * 0.17f : 0f;
            data[i] = Mathf.Clamp((crack + body + secondTap) * Mathf.Min(1f, t * 3500f), -0.9f, 0.9f);
        }
        clip.SetData(data, 0);
        return clip;
    }

    void PlaySlapSound()
    {
        if (slapAudio == null) return;
        AudioClip clip = slapSound != null ? slapSound : generatedSlapSound;
        if (clip == null) return;
        slapAudio.pitch = UnityEngine.Random.Range(0.95f, 1.05f);
        slapAudio.PlayOneShot(clip, slapVolume);
    }

    void BuildHud()
    {
        var canvasGo = new GameObject("PrototypeHUD"); canvas = canvasGo.AddComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 50;
        var scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        canvasGo.AddComponent<GraphicRaycaster>();
        if (FindObjectOfType<EventSystem>() == null) { var es = new GameObject("EventSystem"); es.AddComponent<EventSystem>(); es.AddComponent<StandaloneInputModule>(); }
        // Compact top-left HUD: keep the play space visible and avoid covering the room.
        topHudPanel = MakePanel("TopHudPanel", hudLayout.panelAnchor, hudLayout.panelSize, new Color(0.02f, 0.03f, 0.08f, 0.78f));
        bottomHudPanel = MakePanel("BottomHudPanel", hudLayout.panelAnchor, hudLayout.panelSize, new Color(0.02f, 0.03f, 0.08f, 0.78f));
        topHudPanel.transform.SetAsFirstSibling();
        bottomHudPanel.gameObject.SetActive(false);
        title = MakeText("Title", hudLayout.titleAnchor, hudLayout.titleSize, hudLayout.titleFontSize, TextAnchor.MiddleLeft, new Color(0.9f, 0.95f, 1f));
        actionHint = MakeText("ActionHint", hudLayout.actionAnchor, hudLayout.actionSize, hudLayout.actionFontSize, TextAnchor.UpperLeft, new Color(1f, 0.86f, 0.46f));
        progressText = MakeText("Progress", hudLayout.progressAnchor, hudLayout.progressSize, hudLayout.progressFontSize, TextAnchor.MiddleLeft, new Color(0.95f, 0.95f, 1f));
        prompt = MakeText("Prompt", hudLayout.promptAnchor, hudLayout.promptSize, hudLayout.promptFontSize, TextAnchor.MiddleLeft, Color.white);
        inputCueIcon = MakeText("InputCueIcon", new Vector2(0.36f, hudLayout.promptAnchor.y), new Vector2(0.055f, 0.075f), 23, TextAnchor.MiddleCenter, new Color(1f, 0.86f, 0.46f));
        BuildWorldCue();
        BuildGestureGuide();
        status = MakeText("Status", hudLayout.statusAnchor, hudLayout.statusSize, hudLayout.statusFontSize, TextAnchor.UpperLeft, new Color(0.72f, 0.85f, 0.92f));
        feedback = MakeText("Feedback", hudLayout.feedbackAnchor, hudLayout.feedbackSize, hudLayout.feedbackFontSize, TextAnchor.MiddleLeft, Color.white);
        feedback.text = "";
        // Top-center beat response: the circle sprite is stretched into a
        // long line as the beat progresses, like an audio-reactive wallpaper.
        beatFlash = MakePanel("BeatFlash", new Vector2(0.50f, 0.915f), new Vector2(0.052f, 0.052f), new Color(1f, 0.75f, 0.18f, 0.08f));
        beatFlash.sprite = CreateCircleSprite();
        beatFlash.raycastTarget = false;
        beatFlash.transform.SetAsLastSibling();
        beatFlash.gameObject.SetActive(beatAssistEnabled);
        difficultyButton = MakeDifficultyButton();
        MakeBeatAssistButton();
        vignette = MakePanel("Vignette", new Vector2(0, 0), new Vector2(1, 1), new Color(0.05f, 0.02f, 0.12f, 0.0f));
        vignette.rectTransform.anchorMin = Vector2.zero;
        vignette.rectTransform.anchorMax = Vector2.one;
        vignette.rectTransform.offsetMin = vignette.rectTransform.offsetMax = Vector2.zero;
        vignette.transform.SetAsFirstSibling();
        SetDeveloperHudVisible(developerHudVisible);
        if (embeddedInLevel)
        {
            // Keep the existing overlay Canvas alive for exploration prompts. Only
            // its original prank content is hidden while exploring.
            embeddedHudContent = new GameObject("PrankHudContent", typeof(RectTransform));
            var contentRect = (RectTransform)embeddedHudContent.transform;
            contentRect.SetParent(canvas.transform, false);
            contentRect.anchorMin = Vector2.zero;
            contentRect.anchorMax = Vector2.one;
            contentRect.offsetMin = contentRect.offsetMax = Vector2.zero;
            for (int i = canvas.transform.childCount - 1; i >= 0; i--)
            {
                var child = canvas.transform.GetChild(i);
                if (child != contentRect) { child.SetParent(contentRect, false); child.SetAsFirstSibling(); }
            }
            possessionPrompt = GetComponent<CurtainPossessionPrompt>();
            if (possessionPrompt != null) possessionPrompt.Bind(canvas, cam);
        }
    }

    void SetEmbeddedHudVisible(bool visible)
    {
        if (embeddedHudContent != null) embeddedHudContent.SetActive(visible);
        if (visible && possessionPrompt != null) possessionPrompt.Hide();
    }

    void BuildWorldCue()
    {
        foreach (var candidate in FindObjectsOfType<CurtainGameplayUI>(true))
        {
            if (candidate.gameObject.scene != gameObject.scene) continue;
            gameplayUI = candidate;
            break;
        }
        if (gameplayUI == null)
        {
            var prefab = Resources.Load<GameObject>("UI/CurtainGameplayUI");
            if (prefab != null) gameplayUI = Instantiate(prefab).GetComponent<CurtainGameplayUI>();
        }
        if (gameplayUI == null)
        {
            // The player-facing HUD can operate without the optional world-space prefab.
            gameplayUI = canvas.gameObject.AddComponent<CurtainGameplayUI>();
        }
        gameplayUI.AttachPlayerHud(canvas, tutorialFirstTapOnly);
        gameplayUI.BindCamera(cam);
        if (!gameplayUI.IsConfigured) return;
        worldCueCanvas = gameplayUI.CurrentCueCanvas;
        worldCueText = gameplayUI.CurrentCueLabel;
        nextWorldCueCanvas = gameplayUI.NextCueCanvas;
        nextWorldCueText = gameplayUI.NextCueLabel;
        escapeGaugeCanvas = gameplayUI.EscapeCanvas;
        escapeGaugeFill = gameplayUI.EscapeFill;
        escapeGaugeText = gameplayUI.EscapeLabel;
        worldCueCanvas.enabled = nextWorldCueCanvas.enabled = escapeGaugeCanvas.enabled = false;
        SetDisplayedEscapeProgress(0);
    }

    void BuildGestureGuide()
    {
        var go = new GameObject("GestureDragGuide");
        go.transform.SetParent(canvas.transform, false);
        gestureGuideRoot = go.AddComponent<RectTransform>();
        gestureGuideRoot.anchorMin = Vector2.zero;
        gestureGuideRoot.anchorMax = Vector2.one;
        gestureGuideRoot.offsetMin = gestureGuideRoot.offsetMax = Vector2.zero;
        gestureGuideRoot.pivot = new Vector2(0.5f, 0.5f);
        gestureGuideGroup = go.AddComponent<CanvasGroup>();
        gestureGuideGroup.interactable = false;
        gestureGuideGroup.blocksRaycasts = false;

        gestureGuideLine = MakeGestureGuideImage("Path", CreateCircleSprite(), new Color(1f, 0.24f, 0.38f, 0.92f));
        gestureGuideStart = MakeGestureGuideImage("Start", CreateRingSprite(), new Color(1f, 0.55f, 0.66f, 0.98f));
        gestureGuideTarget = MakeGestureGuideImage("Target", CreateRingSprite(), new Color(1f, 0.92f, 0.42f, 1f));
        gestureGuideArrow = MakeGestureGuideText("Arrow", 34, Color.white);
        gestureGuideStartText = MakeGestureGuideText("StartLabel", 15, new Color(1f, 0.72f, 0.78f, 1f));
        gestureGuideTargetText = MakeGestureGuideText("TargetLabel", 16, new Color(1f, 0.92f, 0.42f, 1f));
        gestureGuideStartText.text = T("从这里", "START");
        gestureGuideTargetText.text = T("拖到这里", "DRAG TO");
        go.SetActive(false);
    }

    void SetDeveloperHudVisible(bool visible)
    {
        developerHudVisible = visible;
        // Keep the original diagnostic view available without asking players
        // to read beat numbers, stage counters, and configuration controls.
        Component[] diagnostics = { topHudPanel, title, actionHint, progressText,
            prompt, inputCueIcon, status, feedback, difficultyButton };
        foreach (Component item in diagnostics)
            if (item != null) item.gameObject.SetActive(visible);
        if (bottomHudPanel != null) bottomHudPanel.gameObject.SetActive(false);
        if (beatAssistButtonText != null && beatAssistButtonText.transform.parent != null)
            beatAssistButtonText.transform.parent.gameObject.SetActive(visible);
        if (!visible && gestureGuideRoot != null) gestureGuideRoot.gameObject.SetActive(false);
    }

    void UpdatePlayerHud()
    {
        if (gameplayUI == null || canvas == null) return;
        var cue = new CurtainGameplayUI.PlayerCue();
        cue.curtainVisual = curtainVisual;
        cue.usingGamepad = GhostInput.UsingGamepad;
        cue.english = language == Language.English;
        cue.beatPopScale = beatClock == null ? 1f :
            RhythmAccent.CuePopScale(beatClock.BeatIndex, beatClock.SecondsPerBeat);
        cue.exitHint = cue.usingGamepad ? T("B 退出", "B to exit") : T("Esc 退出", "Esc to exit");
        if (mode != Mode.Closeup)
        {
            cue.kind = CurtainGameplayUI.CueKind.Automatic;
            cue.instruction = GhostInput.UsingGamepad ? T("靠近窗帘，按 A 附身", "Press A near the curtain") : T("靠近窗帘，按 E 开始", "Press E near the curtain");
            cue.timing = GhostInput.UsingGamepad ? T("左摇杆移动", "Left stick to move") : T("WASD 移动", "WASD to move");
            gameplayUI.PresentPlayerCue(!embeddedInLevel, cue, cam, curtainHome);
            return;
        }
        if (TutorialTapConfirmed)
        {
            gameplayUI.PresentPlayerCue(false, cue, cam, curtainHome);
            return;
        }
        if (stage != PrankStage.CurtainSequence || curtainStep >= PlanCount)
        {
            cue.kind = CurtainGameplayUI.CueKind.Result;
            cue.instruction = stage == PrankStage.Escaped ? T("他挣脱了！", "He broke free!") : T("成功吓跑！", "Prank complete!");
            cue.timing = T("即将回到探索", "Returning to exploration");
            gameplayUI.PresentPlayerCue(true, cue, cam, curtainHome);
            return;
        }

        CurtainAction action = PlanAction(curtainStep);
        cue.beatsToTarget = beatClock == null ? 1f : (float)(curtainTargetBeat - beatClock.BeatIndex);
        cue.tolerance = BeatTolerance;
        cue.held = curtainHeld;
        cue.inputPressed = action == CurtainAction.Tap
            ? (cue.usingGamepad ? GhostInput.ActiveGamepad != null && GhostInput.ActiveGamepad.buttonSouth.isPressed
                : GhostInput.MouseHeld(0) || GhostInput.Key(KeyCode.Space))
            : curtainHeld;
        FillDesignerGestureRoute(ref cue);
        cue.armed = gestureArmed;
        cue.recovering = gestureRetryPending && Time.time < gestureRetryReadyAt;
        cue.motionReady = gestureStartCaptured;
        cue.icon = PlayerControlIcon(action);
        cue.nextLabel = T("下一步", "NEXT");
        // Only preview the adjacent operation. Never skip over an automatic stage.
        if (!IsAutomaticAction(action) && curtainStep + 1 < PlanCount && !IsAutomaticAction(PlanAction(curtainStep + 1)))
            cue.nextIcon = PlayerControlIcon(PlanAction(curtainStep + 1));

        if (IsAutomaticAction(action))
        {
            cue.kind = CurtainGameplayUI.CueKind.Automatic;
            cue.instruction = action == CurtainAction.AutoApproach ? T("等客人走近", "Let the guest approach")
                : action == CurtainAction.AutoLift ? T("窗帘正在抬起", "The curtain is lifting") : T("窗帘正在收紧", "The curtain is tightening");
            cue.timing = action == CurtainAction.AutoWrapComplete
                ? (GhostInput.UsingGamepad ? T("自动演出 · 可以松开 RT", "Automatic · release RT") : T("自动演出 · 可以松开鼠标", "Automatic · release LMB"))
                : T("自动演出 · 不用操作", "Automatic · no input needed");
        }
        else if (action == CurtainAction.Tap)
        {
            cue.kind = CurtainGameplayUI.CueKind.Tap;
            cue.instruction = GhostInput.UsingGamepad
                ? (GhostInput.TapNeedsRelease ? T("先松开 A，再点按", "Release A, then tap") : T("点按 A", "Tap A"))
                : T("点一下左键", "Tap the left mouse button");
            cue.timing = Mathf.Abs(cue.beatsToTarget) <= cue.tolerance
                ? T("现在点！", "TAP NOW!") : T("等外圈合拢", "Wait for the rings to meet");
        }
        else if (action == CurtainAction.Hold)
        {
            cue.kind = CurtainGameplayUI.CueKind.Hold;
            cue.instruction = GhostInput.UsingGamepad ? T("继续按住 RT，别松手", "Keep holding RT · do not release") : T("继续按住，别松手", "Keep holding · do not release");
            cue.timing = T("保持到下一拍", "Hold through the next beat");
        }
        else
        {
            cue.kind = CurtainGameplayUI.CueKind.Direction;
            cue.instruction = PlayerDirectionInstruction(action);
            cue.motionProgress = ReadGestureProgress(action);
            cue.timing = GhostInput.UsingGamepad
                ? (!cue.held ? T("先按住 RT", "Hold RT first")
                    : gestureArmed ? T("到位了 · 保持 RT 等拍点", "Ready · hold RT for the beat")
                    : gestureStartCaptured ? T("按箭头推动左摇杆", "Push the stick with the arrow")
                    : T("保持 RT · 等拍圈亮起再推动摇杆", "Hold RT · wait for the ring"))
                : !cue.held ? (GhostInput.MouseHeld(0)
                    ? T("先松开，再按住左键", "Release, then hold LMB")
                    : T("先按住左键", "Hold LMB first"))
                : gestureArmed ? T("到位了 · 按住等拍点", "Ready · keep holding for the beat")
                : gestureStartCaptured ? T("现在跟箭头滑动", "Swipe with the arrow now")
                : T("保持按住 · 等拍圈亮起再滑动", "Keep holding · wait for the ring");
        }
        if (action == CurtainAction.Tap && cue.usingGamepad && GhostInput.TapNeedsRelease) cue.timing = cue.instruction;
        if (cue.recovering) cue.timing = T("回位中 · 稍等一拍", "Recovering · wait one beat");
        gameplayUI.PresentPlayerCue(true, cue, cam, curtainHome);
    }

    void UpdateCurtainDragVisual()
    {
        if (curtainVisual == null) return;
        if (mode != Mode.Closeup || stage != PrankStage.CurtainSequence || curtainStep >= PlanCount)
        { curtainVisual.ReleaseGameplay(); return; }
        CurtainAction action = PlanAction(curtainStep);
        if (!IsDirectionalAction(action) && action != CurtainAction.Hold)
        { curtainVisual.ReleaseGameplay(); return; }
        var cue = new CurtainGameplayUI.PlayerCue();
        FillDesignerGestureRoute(ref cue);
        curtainVisual.DriveGameplay(curtainStep, cue.gestureTarget, ReadGestureProgress(action),
            curtainHeld, action == CurtainAction.Hold,
            gestureRetryPending && Time.time < gestureRetryReadyAt, cam);
    }

    // Presentation coordinates only. The same authored plan and current step
    // drive the preview; automatic transitions never invent a future target beat.
    void FillDesignerGestureRoute(ref CurtainGameplayUI.PlayerCue cue)
    {
        Vector2 cursor = Vector2.zero;
        for (int i = 0; i <= curtainStep && i < PlanCount; i++)
        {
            CurtainAction action = PlanAction(i);
            if (IsAutomaticAction(action) || action == CurtainAction.Tap) cursor = Vector2.zero;
            Vector2 origin = cursor;
            cursor = DesignerGestureTarget(cursor, action);
            if (i != curtainStep) continue;
            cue.gestureOrigin = origin;
            cue.gestureTarget = cursor;
            if (i + 1 < PlanCount && IsDirectionalAction(PlanAction(i + 1)))
            {
                cue.nextGestureTarget = DesignerGestureTarget(cursor, PlanAction(i + 1));
                cue.hasNextDirection = cue.nextGestureTarget != cursor;
            }
        }
    }

    static Vector2 DesignerGestureTarget(Vector2 from, CurtainAction action)
    {
        switch (action)
        {
            case CurtainAction.DragRight:
            case CurtainAction.SwipeRight: return new Vector2(1f, from.y);
            case CurtainAction.SwipeLeft: return new Vector2(-1f, from.y);
            case CurtainAction.DragDown: return new Vector2(from.x, -1f);
            case CurtainAction.WindLeft: return new Vector2(-1f, -1f);
            case CurtainAction.ThrowRightRelease: return new Vector2(1f, 1f);
            default: return from;
        }
    }

    string PlayerControlIcon(CurtainAction action)
    {
        if (!GhostInput.UsingGamepad) return action == CurtainAction.Tap ? T("点", "LMB") : CueIcon(action);
        if (action == CurtainAction.Tap) return "A";
        if (action == CurtainAction.Hold) return "RT";
        return IsDirectionalAction(action) ? "RT " + CueIcon(action) : "";
    }

    string ExploreControls()
    {
        return GhostInput.UsingGamepad ? T("移动：左摇杆\n附身：靠近窗帘后按 A", "Move: Left stick\nPossess: A near the curtain")
            : T("移动：WASD / 方向键\n互动：靠近窗帘后按 E", "Move: WASD / Arrow Keys\nInteract: press E near the curtain");
    }

    string PlayerDirectionInstruction(CurtainAction action)
    {
        if (GhostInput.UsingGamepad)
        {
            string direction = action == CurtainAction.DragDown ? T("向下", "down")
                : action == CurtainAction.SwipeLeft ? T("向左", "left")
                : action == CurtainAction.WindLeft ? T("向左下", "lower-left")
                : action == CurtainAction.ThrowRightRelease ? T("向右上", "upper-right") : T("向右", "right");
            return T("按住 RT，左摇杆", "Hold RT · left stick ") + direction;
        }
        switch (action)
        {
            case CurtainAction.DragRight:
            case CurtainAction.SwipeRight: return T("按住左键，向右滑", "Hold LMB · swipe right");
            case CurtainAction.SwipeLeft: return T("按住左键，向左滑", "Hold LMB · swipe left");
            case CurtainAction.DragDown: return T("按住左键，向下拉", "Hold LMB · pull down");
            case CurtainAction.WindLeft: return T("向左下拉，保持按住", "Pull lower-left · keep holding");
            default: return T("按住左键，向右上甩", "Hold LMB · throw upper-right");
        }
    }

    float ReadGestureProgress(CurtainAction action)
    {
        if (gestureArmed) return 1f;
        if (!curtainHeld || !gestureStartCaptured) return 0f;
        Vector3 delta = GhostInput.MousePosition - gestureStart;
        if (GhostInput.UsingGamepad)
        {
            var pad = GhostInput.ActiveGamepad;
            var stick = pad == null ? Vector2.zero : pad.leftStick.ReadValue();
            delta = new Vector3(stick.x * GestureThreshold * Screen.width / 0.55f,
                stick.y * GestureThreshold * Screen.height / 0.55f, 0f);
        }
        float x = delta.x / Mathf.Max(1f, GestureThreshold * Screen.width);
        float y = delta.y / Mathf.Max(1f, GestureThreshold * Screen.height);
        switch (action)
        {
            case CurtainAction.DragRight:
            case CurtainAction.SwipeRight: return Mathf.Clamp01(x);
            case CurtainAction.SwipeLeft: return Mathf.Clamp01(-x);
            case CurtainAction.DragDown: return Mathf.Clamp01(-y);
            case CurtainAction.WindLeft: return Mathf.Clamp01(Mathf.Min(-x, -y));
            case CurtainAction.ThrowRightRelease: return Mathf.Clamp01(Mathf.Min(x, y));
            default: return 0f;
        }
    }

    Image MakeGestureGuideImage(string name, Sprite sprite, Color color)
    {
        var child = new GameObject(name);
        child.transform.SetParent(gestureGuideRoot, false);
        var rect = child.AddComponent<RectTransform>();
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = new Vector2(76f, 76f);
        var image = child.AddComponent<Image>();
        image.sprite = sprite;
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    Text MakeGestureGuideText(string name, int fontSize, Color color)
    {
        var child = new GameObject(name);
        child.transform.SetParent(gestureGuideRoot, false);
        var rect = child.AddComponent<RectTransform>();
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = new Vector2(160f, 38f);
        var text = child.AddComponent<Text>();
        text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        text.fontSize = fontSize;
        text.fontStyle = FontStyle.Bold;
        text.alignment = TextAnchor.MiddleCenter;
        text.color = color;
        text.raycastTarget = false;
        return text;
    }

    void UpdateEscapeGauge()
    {
        if (escapeGaugeCanvas == null || guest == null || cam == null) return;
        if (beatClock != null)
        {
            // The synthesized BGM's clap/snare lands on beat indices 1, 3,
            // 5... . Both the NPC idle and the gauge use this same accent.
            long accentCycle = RhythmAccent.CycleAtBeat(beatClock.BeatIndex);
            if (lastGaugeAccentCycle == long.MinValue) lastGaugeAccentCycle = accentCycle;
            else if (accentCycle != lastGaugeAccentCycle)
            {
                lastGaugeAccentCycle = accentCycle;
                SetDisplayedEscapeProgress(escapeProgress);
            }
        }
        bool visible = mode == Mode.Closeup && (stage == PrankStage.CurtainSequence || stage == PrankStage.Escaped)
            && ((escapeProgress > 0 && displayedEscapeProgress > 0) || stage == PrankStage.Escaped);
        escapeGaugeCanvas.enabled = visible;
        if (!visible) return;
        gameplayUI.FollowGuest(guest.position, cam);
        escapeGaugeFill.fillAmount = displayedEscapeProgress / 4f;
    }

    void SetDisplayedEscapeProgress(int value)
    {
        displayedEscapeProgress = Mathf.Clamp(value, 0, 4);
        if (escapeGaugeFill != null) escapeGaugeFill.fillAmount = displayedEscapeProgress / 4f;
        if (escapeGaugeText != null) escapeGaugeText.text = displayedEscapeProgress + "/4";
    }

    void ResetEscapeProgress()
    {
        escapeProgress = 0;
        consecutiveEmptyBeats = 0;
        lastEscapeCountedBeat = double.NaN;
    }

    bool RegisterEmptyBeat()
    {
        if (tutorialFirstTapOnly || stage != PrankStage.CurtainSequence || curtainStep >= PlanCount) return true;
        CurtainAction action = PlanAction(curtainStep);
        if (IsAutomaticAction(action)) return true;
        if (lastEscapeCountedBeat == curtainTargetBeat) return true;
        lastEscapeCountedBeat = curtainTargetBeat;
        // Account for whole empty beat windows skipped by an unusually long frame.
        int missed = 1 + Math.Max(0, (int)Math.Floor(beatClock.BeatIndex - curtainTargetBeat - BeatTolerance));
        consecutiveEmptyBeats = Math.Min(MissesPerEscapeSegment * 4, consecutiveEmptyBeats + missed);
        escapeProgress = consecutiveEmptyBeats / MissesPerEscapeSegment;
        if (escapeProgress < 4) return true;
        EscapeCurtain();
        return false;
    }

    void EscapeCurtain()
    {
        GhostInput.StopHaptics();
        if (guestActor != null)
        {
            guestActor.SetCurtainSpin(0f);
            guestActor.StopDizzyStars();
        }
        guestLaunchOrigin = guest.position;
        guestLaunchRotation = guest.rotation;
        guestLaunchScale = guest.localScale;
        curtainLaunchOrigin = curtain.position;
        curtainLaunchRotation = curtain.rotation;
        curtainLaunchScale = curtain.localScale;
        ResetGestureState();
        stage = PrankStage.Escaped;
        stageStartedAt = Time.time;
        guestLeaveAt = embeddedInLevel ? -1f : Time.time + 0.6f;
        retryMessage = "";
        if (inputCueIcon != null) inputCueIcon.text = "";
        ShowFeedback(T("NPC 挣脱了！", "NPC broke free!"), new Color(1f, 0.65f, 0.3f));
        UpdateStageHud();
    }

    void UpdateWorldCue()
    {
        if (worldCueCanvas == null || curtain == null || cam == null) return;
        bool visible = false;
        string icon = "";
        if (mode == Mode.Explore && !embeddedInLevel)
        {
            Vector2 ghostFloor = new Vector2(ghost.position.x, ghost.position.z);
            Vector2 curtainFloor = new Vector2(curtain.position.x, curtain.position.z);
            visible = Vector2.Distance(ghostFloor, curtainFloor) < interactionRange;
            icon = "E";
        }
        // During a challenge, the single screen-space HUD owns every cue.
        worldCueCanvas.enabled = visible;
        if (nextWorldCueCanvas != null) nextWorldCueCanvas.enabled = false;
        if (!visible) return;
        // Keep the action readable throughout the beat; the whole badge pops
        // on the musical pulse, independently of whether the player acts.
        float beatPhase = beatClock == null ? 1f : Mathf.Repeat((float)beatClock.BeatIndex, 1f);
        float pop = beatPhase < 0.20f ? 1f - Mathf.SmoothStep(0f, 1f, beatPhase / 0.20f) : 0f;
        gameplayUI.FollowCurtain(curtainHome, cam, worldCueCloseupBlend, pop);
        if (worldCueText.text != icon) worldCueText.text = icon;
    }

    void UpdateGestureGuide()
    {
        if (gestureGuideRoot == null) return;
        bool visible = developerHudVisible && mode == Mode.Closeup && stage == PrankStage.CurtainSequence
            && curtainStep < PlanCount && IsDirectionalAction(PlanAction(curtainStep));
        if (gestureGuideRoot.gameObject.activeSelf != visible) gestureGuideRoot.gameObject.SetActive(visible);
        if (!visible) return;

        CurtainAction action = PlanAction(curtainStep);
        Vector2 desiredDelta = GestureGuideDelta(action);
        float screenWidth = Mathf.Max(1f, Screen.width);
        float screenHeight = Mathf.Max(1f, Screen.height);
        Vector2 startAnchor = GestureGuideAnchor(action);

        // Once the player presses, turn the preview into a measurement guide for
        // that exact press. This makes the target concrete without changing the
        // existing input judgement, which still reads gestureStart and delta.
        bool hasLiveStart = curtainHeld && gestureStart != Vector3.zero;
        if (hasLiveStart)
            startAnchor = new Vector2(gestureStart.x / screenWidth, gestureStart.y / screenHeight);

        Vector2 targetAnchor = startAnchor + new Vector2(
            desiredDelta.x / screenWidth, desiredDelta.y / screenHeight);
        targetAnchor.x = Mathf.Clamp(targetAnchor.x, 0.08f, 0.92f);
        targetAnchor.y = Mathf.Clamp(targetAnchor.y, 0.12f, 0.88f);
        startAnchor.x = Mathf.Clamp(startAnchor.x, 0.08f, 0.92f);
        startAnchor.y = Mathf.Clamp(startAnchor.y, 0.12f, 0.88f);

        Rect rootRect = gestureGuideRoot.rect;
        float width = Mathf.Max(1f, rootRect.width);
        float height = Mathf.Max(1f, rootRect.height);
        Vector2 start = new Vector2((startAnchor.x - 0.5f) * width, (startAnchor.y - 0.5f) * height);
        Vector2 target = new Vector2((targetAnchor.x - 0.5f) * width, (targetAnchor.y - 0.5f) * height);
        Vector2 delta = target - start;
        float distance = delta.magnitude;
        if (distance < 1f) return;

        RectTransform startRect = gestureGuideStart.rectTransform;
        RectTransform targetRect = gestureGuideTarget.rectTransform;
        startRect.anchoredPosition = start;
        targetRect.anchoredPosition = target;
        startRect.sizeDelta = new Vector2(58f, 58f);
        targetRect.sizeDelta = new Vector2(84f, 84f);

        RectTransform lineRect = gestureGuideLine.rectTransform;
        lineRect.pivot = new Vector2(0f, 0.5f);
        lineRect.anchoredPosition = start;
        lineRect.sizeDelta = new Vector2(distance, 8f);
        lineRect.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg);

        RectTransform arrowRect = gestureGuideArrow.rectTransform;
        arrowRect.anchoredPosition = target - delta.normalized * 52f;
        // The glyph already encodes the action direction (down, diagonal, or
        // horizontal), so rotating it again would point it somewhere else.
        arrowRect.localRotation = Quaternion.identity;
        gestureGuideArrow.text = GestureGuideArrow(action);
        arrowRect.sizeDelta = new Vector2(44f, 44f);
        gestureGuideStartText.text = GhostInput.UsingGamepad ? T("RT 按住", "HOLD RT") : T("左键按住", "HOLD LMB");
        gestureGuideTargetText.text = action == CurtainAction.ThrowRightRelease
            ? T("到这里松开", "RELEASE HERE") : T("拖到这里", "DRAG TO");
        // Keep labels close to their rings, while leaving the arrow corridor
        // clear so the eye reads the path from left to right.
        gestureGuideStartText.rectTransform.sizeDelta = new Vector2(112f, 30f);
        gestureGuideTargetText.rectTransform.sizeDelta = new Vector2(184f, 34f);
        gestureGuideStartText.rectTransform.anchoredPosition = start - Vector2.up * 48f;
        gestureGuideTargetText.rectTransform.anchoredPosition = target + Vector2.up * 56f;

        bool armed = gestureArmed;
        Color lineColor = armed ? new Color(0.30f, 1f, 0.58f, 0.96f) : new Color(1f, 0.24f, 0.38f, 0.92f);
        Color targetColor = armed ? new Color(0.40f, 1f, 0.58f, 1f) : new Color(1f, 0.92f, 0.42f, 1f);
        gestureGuideLine.color = lineColor;
        gestureGuideStart.color = armed ? new Color(0.52f, 1f, 0.70f, 1f) : new Color(1f, 0.55f, 0.66f, 0.98f);
        gestureGuideTarget.color = targetColor;
        float phase = beatClock == null ? 0f : Mathf.Repeat((float)beatClock.BeatIndex, 1f);
        float pulse = 0.84f + 0.16f * Mathf.Sin((phase * Mathf.PI * 2f) + Mathf.PI * 0.5f);
        gestureGuideGroup.alpha = armed ? 1f : pulse;
        gestureGuideRoot.localScale = Vector3.one * (armed ? 1.06f : 1f);
    }

    static Vector2 GestureGuideDirection(CurtainAction action)
    {
        switch (action)
        {
            case CurtainAction.DragRight:
            case CurtainAction.SwipeRight: return Vector2.right;
            case CurtainAction.DragDown: return Vector2.down;
            case CurtainAction.SwipeLeft: return Vector2.left;
            case CurtainAction.WindLeft: return new Vector2(-1f, -1f).normalized;
            case CurtainAction.ThrowRightRelease: return new Vector2(1f, 1f).normalized;
            default: return Vector2.right;
        }
    }

    Vector2 GestureGuideDelta(CurtainAction action)
    {
        // The gameplay threshold is intentionally small so the interaction is
        // forgiving. The visual example needs more separation to communicate
        // a clear A-to-B motion at a glance.
        float x = Mathf.Max(170f, GestureThreshold * Screen.width * 2.35f);
        float y = Mathf.Max(130f, GestureThreshold * Screen.height * 2.15f);
        switch (action)
        {
            case CurtainAction.DragRight:
            case CurtainAction.SwipeRight: return new Vector2(x, 0f);
            case CurtainAction.DragDown: return new Vector2(0f, -y);
            case CurtainAction.SwipeLeft: return new Vector2(-x, 0f);
            case CurtainAction.WindLeft: return new Vector2(-x, -y);
            case CurtainAction.ThrowRightRelease: return new Vector2(x, y);
            default: return GestureGuideDirection(action) * x;
        }
    }

    static Vector2 GestureGuideAnchor(CurtainAction action)
    {
        switch (action)
        {
            case CurtainAction.DragRight:
            case CurtainAction.SwipeRight: return new Vector2(0.22f, 0.30f);
            case CurtainAction.DragDown: return new Vector2(0.25f, 0.56f);
            case CurtainAction.SwipeLeft: return new Vector2(0.62f, 0.30f);
            case CurtainAction.WindLeft: return new Vector2(0.62f, 0.52f);
            case CurtainAction.ThrowRightRelease: return new Vector2(0.22f, 0.44f);
            default: return new Vector2(0.25f, 0.34f);
        }
    }

    static string GestureGuideArrow(CurtainAction action)
    {
        switch (action)
        {
            case CurtainAction.DragRight:
            case CurtainAction.SwipeRight: return "→";
            case CurtainAction.DragDown: return "↓";
            case CurtainAction.SwipeLeft: return "←";
            case CurtainAction.WindLeft: return "↙";
            case CurtainAction.ThrowRightRelease: return "↗";
            default: return "→";
        }
    }

    void UpdateExplore()
    {
        UpdateCurtainInvitation();
        Vector3 input = GhostPlayerAvatar.ReadGroundInput();
        var motor = ghost.GetComponent<GhostPlayerMotor>();
        Vector3 desired = ghost.position + input * motor.MoveSpeed * Time.deltaTime;
        desired.x = Mathf.Clamp(desired.x, -6.6f, 6.6f);
        desired.z = Mathf.Clamp(desired.z, -3.0f, 3.7f);
        motor.MoveDisplacement(desired - ghost.position);
        GhostPlayerAvatar.SetMovement(ghost, input);
        Vector2 ghostFloor = new Vector2(ghost.position.x, ghost.position.z);
        Vector2 curtainFloor = new Vector2(curtain.position.x, curtain.position.z);
        if (Vector2.Distance(ghostFloor, curtainFloor) < interactionRange && (GhostInput.InteractPressed || GameplayMousePressed())) BeginPrank();
        if (guestLeaveAt > 0 && Time.time > guestLeaveAt) { guest.position = Vector3.MoveTowards(guest.position, new Vector3(8f, guest.position.y, guest.position.z), Time.deltaTime * 2.5f); }
        if (guestHead != null) guestHead.position = guest.position + new Vector3(0, 0.88f, 0);
        if (guest.position.x > 7.5f)
        {
            guest.position = guestHome;
            guest.rotation = Quaternion.identity;
            guest.localScale = guestScaleHome;
            if (guestHead != null) guestHead.localScale = guestHeadScaleHome;
            guestLeaveAt = -1;
        }
        title.text = T("客厅 · 探索", "Living Room · Explore");
        actionHint.text = ExploreControls();
        progressText.text = T("当前目标：找到窗帘和客人", "Objective: find the curtain and guest");
        status.text = T("靠近右侧窗帘开始恶作剧", "Approach the curtain to start the prank");
    }

    void UpdateEmbeddedExplore()
    {
        // The floor controller owns movement and the map camera. NPC navigation
        // owns the guest again after the close-up; never teleport a roaming NPC home.
        UpdateCurtainInvitation();
    }

    void UpdateCurtainInvitation()
    {
        if (curtain == null || beatClock == null) return;
        float phase = Mathf.Repeat((float)beatClock.BeatIndex, 1f);
        // A small beat-synced lift suggests an interactable prank, without
        // moving its interaction origin or affecting the close-up sequence.
        float tease = phase < 0.32f ? ActionEnvelope(phase / 0.32f) : 0f;
        curtain.position = curtainHome + Vector3.up * (0.065f * tease);
        curtain.rotation = curtainRotationHome * Quaternion.Euler(0f, 0f, -2.5f * tease);
        curtain.localScale = Vector3.Scale(curtainScaleHome, new Vector3(1f, 1f - 0.015f * tease, 1f));
    }

    void BeginPrank(bool resumeAfterFirstTap = false)
    {
        if (curtainVisual != null) curtainVisual.SetIdleBeatHint(false);
        GhostInput.BeginPossession();
        if (gameplayUI != null) gameplayUI.ClearPlayerFeedback();
        StartMotionSession();
        ResetEscapeProgress();
        SetDisplayedEscapeProgress(0);
        mode = Mode.Closeup; stage = PrankStage.CurtainSequence; stageStartedAt = Time.time; retryMessage = "";
        GhostPlayerAvatar.SetMovement(ghost, Vector3.zero);
        GhostPlayerAvatar.SetVisible(ghost, false);
        bool canResume = resumeAfterFirstTap && PlanCount > 1 && PlanAction(0) == CurtainAction.Tap;
        curtainStep = canResume ? 1 : 0;
        approachStartedAt = -1f;
        renderedHudStep = -1;
        renderedCueStep = -1;
        curtainTargetBeat = beatClock.NextWholeBeat(canResume ? Mathf.Max(2f, firstInputLeadBeats) : firstInputLeadBeats);
        ResetGestureState();
        curtain.position = curtainHome;
        curtain.rotation = curtainRotationHome;
        curtain.localScale = curtainScaleHome;
        // Let nearby NPCs keep roaming through the first two taps. The nearest
        // one is chosen and locked only when the automatic approach begins.
        // The possessed ghost stays at its collision-safe exploration position while Visual is hidden.
        vignette.color = new Color(0.05f, 0.02f, 0.12f, 0f);
        title.text = T("窗帘恶作剧 · 特写", "Curtain Prank · Close-up");
        ShowFeedback(T("进入特写", "Entering close-up"), new Color(0.55f, 0.95f, 1f));
    }

    bool SelectNearestGuest()
    {
        if (embeddedInLevel)
        {
            PrankNpcActor nearest = null;
            float bestDistance = npcAttractionRadius * npcAttractionRadius;
            PrankNpcActor[] actors = FindObjectsOfType<PrankNpcActor>();
            for (int i = 0; i < actors.Length; i++)
            {
                PrankNpcActor candidate = actors[i];
                if (candidate == null || !candidate.isActiveAndEnabled) continue;
                Vector3 delta = candidate.transform.position - curtainHome;
                float distance = delta.x * delta.x + delta.z * delta.z;
                if (distance > bestDistance) continue;
                nearest = candidate;
                bestDistance = distance;
            }
            if (nearest == null) return false; // Wait until an NPC enters the attraction circle.
            NpcNavMover navigator = nearest.GetComponent<NpcNavMover>();
            if (guestNavigator != null && guestNavigator != navigator &&
                !guestReachedCurtain && !guestNavigator.Agent.enabled)
                guestNavigator.ResumeNavigation();
            if (guest != nearest.transform) guestReachedCurtain = false;
            guestActor = nearest;
            guest = nearest.transform;
            guestNavigator = navigator;
        }
        guestHome = guest.position;
        guestScaleHome = guest.localScale;
        guestActor.EnsureInitialized(cam);
        guestActor.StopDizzyStars();
        guestActor.SetSkin("npc1");
        guestHead = guestActor.Head;
        if (guestHead != null)
        {
            guestHeadHome = guestHead.position;
            guestHeadScaleHome = guestHead.localScale;
        }
        if (embeddedInLevel)
            curtainGuestSpot = new Vector3(
                curtainHome.x + curtainGuestOffset.x,
                guestHome.y + curtainGuestOffset.y,
                curtainHome.z + curtainGuestOffset.z);
        if (guestNavigator != null) guestNavigator.SuspendNavigation();
        return true;
    }

    void UpdateCloseup()
    {
        if (!TutorialTapConfirmed && GhostInput.CancelPressed) { ReturnToExplore(); return; }
        GhostPlayerAvatar.SetMovement(ghost, Vector3.zero);
        closeupPulse += Time.deltaTime;
        UpdateStageHud();
        if (stage == PrankStage.CurtainSequence && !TutorialTapConfirmed) HandleCurtainSequence();
        else if ((stage == PrankStage.Complete || stage == PrankStage.Escaped) && Time.time - stageStartedAt > 1.8f) ReturnToExplore();
        UpdatePrankVisuals();
    }

    void HandleCurtainSequence()
    {
        if (curtainStep >= PlanCount) { CompletePrank(); return; }
        CurtainAction action = PlanAction(curtainStep);
        UpdateCurtainCue(action);
        // RT release invalidates the prepared action before checking the beat.
        if (gestureGamepad != null && !GhostInput.GripHeld)
        {
            curtainHeld = gestureArmed = gestureStartCaptured = cameraGestureStarted = false;
        }

        if (action == CurtainAction.Hold)
        {
            // Hold is a real one-beat manual step. It inherits the press from
            // the successful lower-left wind-up and must remain held until the
            // next target beat; releasing starts the wind-up step over.
            if (gestureRetryPending)
            {
                if (Time.time < gestureRetryReadyAt) return;
                gestureRetryPending = false;
                curtainTargetBeat = Math.Max(curtainTargetBeat, Math.Floor(beatClock.BeatIndex) + 1.0);
            }
            bool holdInput = curtainHeld && (gestureGamepad != null ? GhostInput.GripHeld :
                (GhostInput.MouseHeld(0) || GhostInput.Key(KeyCode.Space) || GhostInput.Key(KeyCode.A) ||
                 GhostInput.Key(KeyCode.D) || GhostInput.Key(KeyCode.S) || GhostInput.Key(KeyCode.W)));
            if (!holdInput || (gestureGamepad == null && GhostInput.MouseUp(0)))
            {
                FailHoldAndRestartWind();
                return;
            }
            if (beatClock.BeatIndex >= curtainTargetBeat) TryCurtainAction(true);
            return;
        }

        if (IsAutomaticAction(action))
        {
            // Taps have already been released by the time the automatic beats run.
            // Do not let that earlier click count as the later drag's held state.
            curtainHeld = false;
            gestureArmed = false;
            if (action == CurtainAction.AutoApproach)
            {
                if (approachStartedAt < 0f)
                {
                    if (!SelectNearestGuest()) return;
                    if (guestReachedCurtain)
                    {
                        guest.position = curtainGuestSpot;
                        if (guestHead != null) guestHead.position = guest.position + new Vector3(0f, 0.88f, 0f);
                        guestActor.SetWalking(false);
                        FaceGuestTowardCurtain();
                        AdvanceCurtainStep();
                        return;
                    }
                    approachStartedAt = Time.time;
                    guestActor.SetWalking(true);
                }
                float approach = Mathf.SmoothStep(0f, 1f,
                    Mathf.Clamp01((Time.time - approachStartedAt) / ApproachDurationSeconds));
                guest.position = Vector3.Lerp(guestHome, curtainGuestSpot, approach);
                if (guestHead != null) guestHead.position = guest.position + new Vector3(0f, 0.88f, 0f);
                if (approach >= 1f)
                {
                    guestReachedCurtain = true;
                    guestActor.SetWalking(false);
                    FaceGuestTowardCurtain();
                    AdvanceCurtainStep();
                }
                return;
            }
            if (beatClock.BeatIndex >= curtainTargetBeat) AdvanceCurtainStep();
            return;
        }

        bool gamepadGesture = GhostInput.UsingGamepad;
        bool mousePressed = !gamepadGesture && GameplayMousePressed();
        if (mousePressed)
        {
            // Every gesture is measured from this press position, never from a
            // world-space curtain point or a previous mouse position.
            curtainHeld = true;
            gestureStart = GhostInput.MousePosition;
            gestureArmed = false;
            cameraGestureStarted = false;
        }
        if (gestureRetryPending)
        {
            // Only an interrupted Hold uses a recovery timer. Ordinary missed
            // directions can be prepared again for the very next beat.
            gestureArmed = false;
            gestureStartCaptured = false;
            if (Time.time < gestureRetryReadyAt) return;
            gestureRetryPending = false;
            curtainTargetBeat = Math.Max(curtainTargetBeat, Math.Floor(beatClock.BeatIndex) + 1.0);
        }
        bool directional = IsDirectionalAction(action);
        if (directional && !gestureStartCaptured &&
            beatClock.BeatIndex >= curtainTargetBeat - gestureStartLeadBeats)
        {
            gestureStart = GhostInput.MousePosition;
            gestureStartCaptured = true;
            gestureArmed = false;
        }
        bool gestureInputReady = !directional || gestureStartCaptured;
        Vector3 delta = GhostInput.MousePosition - gestureStart;
        float xThreshold = GestureThreshold * Screen.width;
        float yThreshold = GestureThreshold * Screen.height;
        bool left = GhostInput.KeyDown(KeyCode.LeftArrow) || GhostInput.KeyDown(KeyCode.A);
        bool right = GhostInput.KeyDown(KeyCode.RightArrow) || GhostInput.KeyDown(KeyCode.D);
        bool down = GhostInput.KeyDown(KeyCode.DownArrow) || GhostInput.KeyDown(KeyCode.S);
        bool leftHeld = GhostInput.Key(KeyCode.LeftArrow) || GhostInput.Key(KeyCode.A);
        bool rightHeld = GhostInput.Key(KeyCode.RightArrow) || GhostInput.Key(KeyCode.D);
        bool downHeld = GhostInput.Key(KeyCode.DownArrow) || GhostInput.Key(KeyCode.S);
        bool upHeld = GhostInput.Key(KeyCode.UpArrow) || GhostInput.Key(KeyCode.W);
        bool keyboardHeld = leftHeld || rightHeld || downHeld || upHeld || GhostInput.Key(KeyCode.Space);
        if (directional && gamepadGesture)
        {
            curtainHeld = GhostInput.GripHeld;
            gestureGamepad = GhostInput.ActiveGamepad;
            if (!curtainHeld) gestureArmed = false;
        }
        else if (directional && keyboardHeld) { curtainHeld = true; gestureGamepad = null; }
        Vector2 stickDirection;
        // The stick produces directional edges, not a virtual mouse or a second rhythm judgement.
        bool padDirection = gamepadGesture && gestureInputReady && GhostInput.TryConsumeDirection(out stickDirection) &&
            HasReachedGestureDistance(action, new Vector3(stickDirection.x, stickDirection.y, 0f), 0.55f, 0.55f);
        bool keyboardDirection = !gamepadGesture && IsKeyboardGesture(action, left, right, down, leftHeld, rightHeld, downHeld, upHeld);

        // Visual response starts with the drag, independently of rhythm judgement.
        // A tiny pixel dead zone prevents a stationary click from starting a pan.
        if (gestureInputReady && curtainHeld && IsDirectionalAction(action) && !cameraGestureStarted &&
            (padDirection || (!gamepadGesture && HasReachedGestureDistance(action, delta, 4f, 4f)) || keyboardDirection))
        {
            cameraPanAction = action;
            cameraPanStartedAt = Time.time;
            cameraReboundStartedAt = -1f;
            cameraGestureStarted = true;
            motionEvents |= (int)MotionEvent.PanStart;
        }

        bool padTap = GhostInput.GamepadTapPressed;
        if (action == CurtainAction.Tap && (padTap || mousePressed || GhostInput.KeyDown(KeyCode.Space)))
        {
            gestureGamepad = padTap ? GhostInput.ActiveGamepad : null;
            TryCurtainAction();
        }
        else if (gestureInputReady && curtainHeld && directional &&
                 (padDirection || (!gamepadGesture && HasReachedGestureDistance(action, delta, xThreshold, yThreshold)) || keyboardDirection))
        {
            // Direction and distance can be prepared before the beat. Once
            // armed, simply holding through the bright beat completes it.
            if (!gestureArmed) motionEvents |= (int)MotionEvent.Armed;
            gestureArmed = true;
        }

        // Prepared gestures land on the actual beat boundary. The old
        // symmetric window could fire up to 0.3 beat early, making a swipe
        // look like it skipped a frame before the visible beat arrived.
        if (gestureInputReady && gestureArmed && curtainHeld && beatClock.BeatIndex >= curtainTargetBeat)
            TryCurtainAction(true);

        // A late input can fill the escape ring and end the sequence above.
        // Do not process its expired beat again or overwrite the escape feedback.
        if (stage != PrankStage.CurtainSequence) return;

        if ((!gamepadGesture && GhostInput.MouseUp(0)) || (gamepadGesture && GhostInput.GripReleased))
        {
            if (cameraGestureStarted) TriggerCameraFailure();
            curtainHeld = false;
            gestureArmed = false;
            gestureStartCaptured = false;
            cameraGestureStarted = false;
        }
        if (beatClock.BeatIndex > curtainTargetBeat + BeatTolerance)
        {
            TriggerCameraFailure();
            if (!RegisterEmptyBeat()) return;
            curtainTargetBeat = Math.Floor(beatClock.BeatIndex) + 1.0;
            retryMessage = GhostInput.UsingGamepad
                ? T("漏拍了，摇杆回中后下一拍重推。", "Missed; recenter the stick and retry next beat.")
                : T("漏拍了，当前操作留到下一拍重试。", "Missed; retry this action on the next beat.");
            ShowFeedback(T("漏拍 · 下一拍重试", "MISS · Retry next beat"), new Color(1f, 0.45f, 0.35f));
        }
    }

    void FailHoldAndRestartWind()
    {
        TriggerCameraFailure();
        int windStep = curtainStep > 0 && PlanAction(curtainStep - 1) == CurtainAction.WindLeft
            ? curtainStep - 1 : curtainStep;
        curtainStep = windStep;
        curtainTargetBeat = Math.Floor(beatClock.BeatIndex) + 1.0;
        ResetGestureState();
        gestureRetryPending = true;
        gestureRetryReadyAt = Time.time + BeatDurationSeconds;
        retryMessage = T("蓄力中断，从左下重新开始。", "Wind-up interrupted; restart from lower-left.");
        ShowFeedback(T("蓄力失败 · 下一拍重来", "WIND-UP FAILED · Restart next beat"), new Color(1f, 0.45f, 0.35f));
        UpdateCurtainCue(PlanAction(curtainStep));
    }

    void TryCurtainAction(bool keepHolding = false)
    {
        double delta = beatClock.BeatIndex - curtainTargetBeat;
        if (Math.Abs(delta) <= BeatTolerance)
        {
            ResetEscapeProgress();
            motionEvents |= (int)MotionEvent.Success;
            retryMessage = "";
            ShowFeedback(T("卡点！", "ON BEAT!"), new Color(1f, 0.84f, 0.3f));
            lastPerformedAction = PlanAction(curtainStep);
            if (curtainVisual != null)
            {
                if (lastPerformedAction == CurtainAction.Tap) curtainVisual.ConfirmTap();
                else if (IsDirectionalAction(lastPerformedAction))
                {
                    var route = new CurtainGameplayUI.PlayerCue();
                    FillDesignerGestureRoute(ref route);
                    curtainVisual.CompleteGameplayDrag(route.gestureTarget, cam);
                }
            }
            bool slapHit = lastPerformedAction == CurtainAction.DragRight || lastPerformedAction == CurtainAction.DragDown ||
                lastPerformedAction == CurtainAction.SwipeLeft || lastPerformedAction == CurtainAction.SwipeRight ||
                lastPerformedAction == CurtainAction.ThrowRightRelease;
            GhostInput.RhythmCue cue = lastPerformedAction == CurtainAction.Tap ? GhostInput.RhythmCue.Tap :
                slapHit && lastPerformedAction != CurtainAction.ThrowRightRelease ? GhostInput.RhythmCue.Impact :
                lastPerformedAction == CurtainAction.Hold ? GhostInput.RhythmCue.Hold :
                lastPerformedAction == CurtainAction.ThrowRightRelease ? GhostInput.RhythmCue.Finisher : GhostInput.RhythmCue.Direction;
            GhostInput.ConfirmRhythmHit(gestureGamepad, cue);
            if (slapHit)
            {
                if (guestActor != null)
                    guestActor.PlaySlapFaceFlip(lastPerformedAction == CurtainAction.DragDown ||
                        lastPerformedAction == CurtainAction.SwipeLeft ? -1 : 1);
                PlaySlapSound();
            }
            actionImpactUntil = Time.time + 0.24f;
            TriggerCameraImpact(lastPerformedAction);
            if (keepHolding)
            {
                gestureStartCaptured = false;
                gestureStart = GhostInput.MousePosition;
            }
            gestureArmed = false;
            cameraGestureStarted = false;
            AdvanceCurtainStep();
        }
        else if (delta < 0)
        {
            TriggerCameraFailure();
            retryMessage = T("太早了，等这一拍落下。", "Too early; wait for the beat.");
            ShowFeedback(T("太早", "TOO EARLY"), new Color(1f, 0.55f, 0.32f));
        }
        else
        {
            TriggerCameraFailure();
            if (!RegisterEmptyBeat()) return;
            curtainTargetBeat = Math.Floor(beatClock.BeatIndex) + 1.0;
            retryMessage = GhostInput.UsingGamepad
                ? T("太晚了，摇杆回中后下一拍重推。", "Too late; recenter the stick and retry next beat.")
                : T("太晚了，当前操作下一拍重试。", "Too late; retry this action next beat.");
            ShowFeedback(T("太晚 · 下一拍重试", "TOO LATE · Retry next beat"), new Color(1f, 0.45f, 0.35f));
        }
    }

    static bool IsDirectionalAction(CurtainAction action)
    {
        return action == CurtainAction.DragRight || action == CurtainAction.DragDown ||
               action == CurtainAction.SwipeLeft || action == CurtainAction.SwipeRight ||
               action == CurtainAction.WindLeft || action == CurtainAction.ThrowRightRelease;
    }

    bool HasReachedGestureDistance(CurtainAction action, Vector3 delta, float xThreshold, float yThreshold)
    {
        switch (action)
        {
            case CurtainAction.DragRight:
            case CurtainAction.SwipeRight: return delta.x >= xThreshold;
            case CurtainAction.DragDown: return delta.y <= -yThreshold;
            case CurtainAction.SwipeLeft: return delta.x <= -xThreshold;
            case CurtainAction.WindLeft: return delta.x <= -xThreshold && delta.y <= -yThreshold;
            case CurtainAction.ThrowRightRelease: return delta.x >= xThreshold && delta.y >= yThreshold;
            default: return false;
        }
    }

    static bool IsKeyboardGesture(CurtainAction action, bool left, bool right, bool down,
        bool leftHeld, bool rightHeld, bool downHeld, bool upHeld)
    {
        switch (action)
        {
            case CurtainAction.DragRight:
            case CurtainAction.SwipeRight: return right;
            case CurtainAction.DragDown: return down;
            case CurtainAction.SwipeLeft: return left;
            case CurtainAction.WindLeft: return leftHeld && downHeld;
            case CurtainAction.ThrowRightRelease: return rightHeld && upHeld;
            default: return false;
        }
    }

    void AdvanceCurtainStep()
    {
        bool finishedSpin = curtainStep < PlanCount && PlanAction(curtainStep) == CurtainAction.AutoWrapComplete;
        curtainStep++;
        if (finishedSpin && guestActor != null) guestActor.SetCurtainSpin(0f);
        if (curtainStep >= PlanCount)
        {
            CompletePrank();
            UpdateStageHud();
            return;
        }
        if (PlanAction(curtainStep) == CurtainAction.AutoApproach)
            approachStartedAt = -1f; // Select and attract the nearest NPC on the next update.
        else if (PlanAction(curtainStep - 1) == CurtainAction.AutoApproach)
            curtainTargetBeat = beatClock.NextWholeBeat(1);
        else
            curtainTargetBeat += PlanDuration(curtainStep);
        if (PlanAction(curtainStep) == CurtainAction.AutoWrapComplete && guestActor != null)
        {
            guest.position = curtainGuestSpot;
            guest.rotation = Quaternion.identity;
            guest.localScale = guestScaleHome;
            guestActor.SetSkin("npc1-1");
            guestActor.BeginCurtainSpin();
            guestActor.StartDizzyStars(dizzyStarA, dizzyStarB,
                dizzyStarRevolutionsPerSecond, dizzyStarRadius, dizzyStarHeight);
        }
        // Publish the next operation before the next rendered frame. The
        // previous successful animation can finish independently of the cue.
        UpdateStageHud();
        UpdateCurtainCue(PlanAction(curtainStep));
    }

    void CompletePrank()
    {
        if (guestActor != null) guestActor.SetCurtainSpin(0f);
        stage = PrankStage.Complete; stageStartedAt = Time.time; ShowFeedback(T("成功命中！", "Perfect hit!"), new Color(0.35f, 1f, 0.52f)); prompt.text = embeddedInLevel ? T("成功！客人被抽飞", "Success! The guest was launched") : T("成功！客人被吓跑了", "Success! The guest runs away"); status.text = T("返回探索视角……", "Returning to exploration…"); guestLeaveAt = embeddedInLevel ? -1f : Time.time + 0.6f;
        if (inputCueIcon != null) inputCueIcon.text = "";
        guestLaunchOrigin = guest.position;
        guestLaunchRotation = guest.rotation;
        guestLaunchScale = guest.localScale;
        curtainLaunchOrigin = curtain.position;
        curtainLaunchRotation = curtain.rotation;
        curtainLaunchScale = curtain.localScale;
        vignette.color = new Color(0.05f, 0.02f, 0.12f, 0f);
    }

    void ReturnToExplore()
    {
        if (guestActor != null)
        {
            guestActor.StopSlapFaceFlip();
            guestActor.SetCurtainSpin(0f);
            if (stage != PrankStage.Complete) guestActor.StopDizzyStars();
        }
        GhostInput.StopHaptics();
        motionFinishPending = motionSessionActive;
        ResetGestureState();
        mode = Mode.Explore; title.text = T("客厅 · 探索", "Living Room · Explore"); prompt.text = ""; actionHint.text = ExploreControls(); vignette.color = new Color(0.05f, 0.02f, 0.12f, 0f); GhostPlayerAvatar.Teleport(ghost, embeddedInLevel ? embeddedGhostReturnPosition : exploreGhostPos);
        GhostPlayerAvatar.SetMovement(ghost, Vector3.zero);
        GhostPlayerAvatar.SetVisible(ghost, true);
        if (embeddedInLevel) SetEmbeddedHudVisible(false);
        if (embeddedInLevel && EmbeddedPrankFinished != null) EmbeddedPrankFinished();
        if (inputCueIcon != null) inputCueIcon.text = "";
        if (guestHead != null) guestHead.localScale = guestHeadScaleHome;
        if (embeddedInLevel && stage == PrankStage.Complete && guest != null)
        {
            guest.gameObject.SetActive(false);
            guestNavigator = null;
            guestReachedCurtain = false;
            guestLeaveAt = -1f;
        }
        else if (embeddedInLevel && guestReachedCurtain && guest != null)
        {
            guest.position = curtainGuestSpot;
            guest.rotation = Quaternion.identity;
            guest.localScale = guestScaleHome;
            if (guestActor != null) guestActor.SetWalking(false);
            FaceGuestTowardCurtain();
            if (guestNavigator != null && guestNavigator.enabled && guestNavigator.Agent.enabled)
                guestNavigator.SuspendNavigation();
            guestLeaveAt = -1f;
        }
        else if (embeddedInLevel && guestNavigator != null && guestNavigator.enabled)
        {
            bool returningAfterPrank = guestLeaveAt > 0f;
            guest.rotation = Quaternion.identity;
            guest.localScale = guestScaleHome;
            guestActor.SetWalking(false);
            guestNavigator.ResumeNavigation();
            if (returningAfterPrank) guestNavigator.MoveTo(guestHome);
            guestLeaveAt = -1f;
        }
        if (curtainVisual != null && embeddedInLevel) curtainVisual.SetIdleBeatHint(true);
    }

    void ResetGestureState()
    {
        if (curtainVisual != null) curtainVisual.ReleaseGameplay();
        gestureGamepad = null;
        gestureStart = Vector3.zero;
        curtainHeld = false;
        gestureArmed = false;
        gestureStartCaptured = false;
        gestureRetryPending = false;
        gestureRetryReadyAt = 0f;
        actionImpactUntil = -1f;
        cameraImpactStartedAt = -1f;
        cameraPanStartedAt = -1f;
        cameraGestureStarted = false;
        cameraReboundStartedAt = -1f;
        cameraPanVelocity = Vector3.zero;
        // Bake the current visual pose into the framing before clearing effects.
        // The framing filter then returns it smoothly instead of snapping home.
        appliedCameraActionOffset = Vector3.zero;
        appliedCameraZoomOffset = 0f;
    }

    void ResetPrank()
    {
        if (guestActor != null)
        {
            guestActor.StopSlapFaceFlip();
            guestActor.SetCurtainSpin(0f);
            guestActor.StopDizzyStars();
        }
        GhostInput.StopHaptics();
        if (gameplayUI != null) gameplayUI.ClearPlayerFeedback();
        StartMotionSession();
        ResetEscapeProgress();
        SetDisplayedEscapeProgress(0);
        mode = Mode.Closeup;
        GhostPlayerAvatar.SetMovement(ghost, Vector3.zero);
        GhostPlayerAvatar.SetVisible(ghost, false);
        stage = PrankStage.CurtainSequence;
        renderedHudStep = -1;
        renderedCueStep = -1;
        stageStartedAt = Time.time;
        retryMessage = "";
        curtainStep = 0;
        approachStartedAt = -1f;
        curtainTargetBeat = beatClock.NextWholeBeat(firstInputLeadBeats);
        ResetGestureState();
        curtain.position = curtainHome;
        curtain.rotation = curtainRotationHome;
        if (!embeddedInLevel) guest.position = guestHome;
        else if (guestReachedCurtain) guest.position = curtainGuestSpot;
        guest.rotation = Quaternion.identity;
        guest.localScale = guestScaleHome;
        guestActor.SetWalking(false);
        if (guestHead != null)
        {
            guestHead.position = embeddedInLevel && guestReachedCurtain
                ? guest.position + new Vector3(0f, 0.88f, 0f) : guestHeadHome;
            guestHead.rotation = Quaternion.identity;
            guestHead.localScale = guestHeadScaleHome;
        }
        vignette.color = new Color(0.05f, 0.02f, 0.12f, 0f);
        ShowFeedback(T("恶作剧已重置", "Prank reset"), new Color(0.55f, 0.95f, 1f));
    }

    void HandleDeveloperShortcuts()
    {
        if (GhostInput.KeyDown(KeyCode.F8)) SetDeveloperHudVisible(!developerHudVisible);
        if (mode != Mode.Closeup) return;
        if (GhostInput.KeyDown(KeyCode.R)) ResetPrank();
        if (GhostInput.KeyDown(KeyCode.F2)) { curtainStep = 3; curtainTargetBeat = beatClock.NextWholeBeat(1); ResetGestureState(); }
        if (GhostInput.KeyDown(KeyCode.F3)) { curtainStep = 6; curtainTargetBeat = beatClock.NextWholeBeat(1); ResetGestureState(); }
        if (GhostInput.KeyDown(KeyCode.F4)) { curtainStep = 14; curtainTargetBeat = beatClock.NextWholeBeat(1); ResetGestureState(); }
    }

    Vector3 GuestExitPosition()
    {
        return embeddedInLevel
            ? new Vector3(curtainHome.x + 5f, guestLaunchOrigin.y, curtainHome.z)
            : new Vector3(7.4f, guestLaunchOrigin.y, guestLaunchOrigin.z);
    }

    void FaceGuestTowardCurtain()
    {
        if (guestActor == null || guest == null) return;
        Vector3 toCurtain = curtainHome - guest.position;
        Vector3 screenRight = cam != null ? cam.transform.right : Vector3.right;
        guestActor.SetFacingLeft(Vector3.Dot(toCurtain, screenRight) < 0f);
    }

    void UpdatePrankVisuals()
    {
        if (mode != Mode.Closeup || curtain == null || guest == null) return;
        float elapsed = Time.time - stageStartedAt;
        curtain.position = curtainHome;
        curtain.rotation = curtainRotationHome;
        curtain.localScale = curtainScaleHome;

        if (stage == PrankStage.CurtainSequence && curtainStep < PlanCount)
        {
            CurtainAction action = PlanAction(curtainStep);
            if (action != CurtainAction.AutoWrapComplete && Time.time < actionImpactUntil)
                action = lastPerformedAction;
            // Manual actions use their own full rise-and-fall curve, ending at
            // rest exactly when the impact window closes. Tying this pose to
            // the looped beat phase made it snap back midway through a swipe.
            float impactProgress = Mathf.Clamp01((Time.time - (actionImpactUntil - 0.24f)) / 0.24f);
            float impactArc = ActionEnvelope(impactProgress);
            float hit = Time.time < actionImpactUntil ? impactArc : 0f;
            double stepStartBeat = curtainTargetBeat - CurrentStepDuration;
            float stepProgress = action == CurtainAction.AutoApproach
                ? (approachStartedAt < 0f ? 0f : Mathf.Clamp01((Time.time - approachStartedAt) / ApproachDurationSeconds))
                : Mathf.Clamp01((float)((beatClock.BeatIndex - stepStartBeat) / CurrentStepDuration));
            // Leave room for the preceding tap's animation before lifting.
            float pull = action == CurtainAction.AutoLift
                ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.45f, 1f, stepProgress)) : hit;
            Vector3 guestBase = curtainStep >= 3 ? curtainGuestSpot : guestHome;
            float guestTilt = 0f;
            float guestScale = 1f;
            Vector3 guestOffset = Vector3.zero;

            // The approach is driven by HandleCurtainSequence so the guest
            // actually reaches the curtain. Other steps pose around that spot.
            // The second tap's impact briefly remains visible while the
            // approach begins; it must not snap the moving guest home.
            if (curtainStep >= 2 && PlanAction(curtainStep) != CurtainAction.AutoApproach) guest.position = guestBase;

            bool automatic = IsAutomaticAction(action);
            bool confirmed = Time.time < actionImpactUntil;
            if (automatic || confirmed || action == CurtainAction.Hold) switch (action)
            {
                case CurtainAction.Tap:
                    curtain.position += new Vector3(Mathf.Sin(closeupPulse * 18f) * 0.10f * hit, 0f, 0f);
                    curtain.rotation = curtainRotationHome * Quaternion.Euler(0f, 0f, Mathf.Sin(closeupPulse * 18f) * 5f * hit);
                    break;
                case CurtainAction.AutoLift:
                    curtain.position += new Vector3(-0.12f * pull, 0.20f * pull, 0f);
                    curtain.rotation = curtainRotationHome * Quaternion.Euler(0f, 0f, -11f * pull);
                    curtain.localScale = Vector3.Scale(curtainScaleHome, new Vector3(1f, 1f - 0.10f * pull, 1f));
                    break;
                case CurtainAction.AutoApproach:
                    float liftReturn = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(stepProgress / 0.35f));
                    curtain.position += new Vector3(-0.12f, 0.20f, 0f) * liftReturn;
                    curtain.rotation = curtainRotationHome * Quaternion.Euler(0f, 0f, -11f * liftReturn);
                    curtain.localScale = Vector3.Scale(curtainScaleHome, new Vector3(1f, 1f - 0.10f * liftReturn, 1f));
                    guestTilt = Mathf.Sin(closeupPulse * 9f) * 4f * ActionEnvelope(stepProgress);
                    break;
                case CurtainAction.AutoWrapComplete:
                    curtain.position += new Vector3(-0.48f, -0.16f, 0f);
                    curtain.localScale = Vector3.Scale(curtainScaleHome, new Vector3(1.12f, 0.94f, 1f));
                    // Keep the guest root at the curtain spot and turn the artwork
                    // around its visual center over the automatic beat.
                    if (guestActor != null)
                        guestActor.SetCurtainSpin(360f * Mathf.SmoothStep(0f, 1f, stepProgress));
                    break;
                case CurtainAction.DragRight:
                    curtain.position += new Vector3(-0.48f * pull, 0.04f * pull, 0f);
                    curtain.rotation = curtainRotationHome * Quaternion.Euler(0f, 0f, -8f * pull);
                    guestOffset = new Vector3(-0.07f * pull, 0f, 0f);
                    break;
                case CurtainAction.DragDown:
                    curtain.position += new Vector3(-0.48f * pull, -0.16f * pull, 0f);
                    curtain.localScale = Vector3.Scale(curtainScaleHome, new Vector3(1f + 0.12f * pull, 1f - 0.06f * pull, 1f));
                    guestScale = 0.90f + 0.10f * (1f - pull);
                    break;
                case CurtainAction.SwipeLeft:
                case CurtainAction.SwipeRight:
                    float side = action == CurtainAction.SwipeLeft ? -1f : 1f;
                    curtain.position += new Vector3(side * 0.26f * hit, -0.10f * hit, 0f);
                    curtain.rotation = curtainRotationHome * Quaternion.Euler(0f, 0f, side * 8f * hit);
                    guestOffset = new Vector3(side * 0.18f * hit, 0.04f * hit, 0f);
                    guestTilt = side * 16f * hit;
                    guestScale = 0.93f + 0.07f * (1f - hit);
                    break;
                case CurtainAction.WindLeft:
                    curtain.position += new Vector3(-0.50f * pull, -0.18f * pull, 0f);
                    curtain.rotation = curtainRotationHome * Quaternion.Euler(0f, 0f, -15f * pull);
                    guestOffset = new Vector3(-0.20f * pull, -0.07f * pull, 0f);
                    guestTilt = -10f * pull;
                    break;
                case CurtainAction.Hold:
                    curtain.position += new Vector3(-0.50f, -0.18f, 0f);
                    curtain.rotation = curtainRotationHome * Quaternion.Euler(0f, 0f, -15f);
                    guestOffset = new Vector3(-0.20f, -0.07f, 0f);
                    guestTilt = -10f + Mathf.Sin(closeupPulse * 5f) * 2f;
                    break;
                case CurtainAction.ThrowRightRelease:
                    curtain.position += new Vector3(0.40f * pull, 0.10f * pull, 0f);
                    curtain.rotation = curtainRotationHome * Quaternion.Euler(0f, 0f, 18f * pull);
                    guestOffset = new Vector3(0.42f * pull, 0.18f * pull, 0f);
                    guestTilt = 22f * pull;
                    break;
            }

            if (curtainStep >= 2)
            {
                if (action != CurtainAction.AutoApproach) guest.position += guestOffset;
                guest.rotation = Quaternion.Euler(0f, 0f, guestTilt);
                guest.localScale = guestScaleHome * guestScale;
            }
        }
        else if (stage == PrankStage.Complete)
        {
            float launch = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / 1.15f));
            Vector3 exit = GuestExitPosition();
            guest.position = Vector3.Lerp(guestLaunchOrigin, exit, launch);
            guest.position += Vector3.up * Mathf.Sin(launch * Mathf.PI) * 1.0f;
            guest.rotation = Quaternion.Slerp(guestLaunchRotation, Quaternion.Euler(0f, 0f, 55f), launch);
            guest.localScale = Vector3.Lerp(guestLaunchScale, guestScaleHome * 0.72f, launch);
            if (embeddedInLevel && elapsed >= 1.15f && guest.gameObject.activeSelf)
                guest.gameObject.SetActive(false);
            // The final slap still plays while the guest launches, starting
            // from the actual pose instead of resetting at the stage boundary.
            float finish = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / 0.24f));
            float slap = ActionEnvelope(Mathf.Clamp01(elapsed / 0.24f));
            curtain.position = Vector3.Lerp(curtainLaunchOrigin, curtainHome, finish)
                + new Vector3(0.40f, 0.10f, 0f) * slap;
            curtain.rotation = Quaternion.Slerp(curtainLaunchRotation, curtainRotationHome, finish)
                * Quaternion.Euler(0f, 0f, 18f * slap);
            curtain.localScale = Vector3.Lerp(curtainLaunchScale, curtainScaleHome, finish);
        }
        else if (stage == PrankStage.Escaped && embeddedInLevel && guestReachedCurtain)
        {
            guest.position = curtainGuestSpot;
            guest.rotation = Quaternion.identity;
            guest.localScale = guestScaleHome;
        }
        else if (stage == PrankStage.Escaped)
        {
            float release = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / 0.24f));
            float leave = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / 1.15f));
            curtain.position = Vector3.Lerp(curtainLaunchOrigin, curtainHome, release);
            curtain.rotation = Quaternion.Slerp(curtainLaunchRotation, curtainRotationHome, release);
            curtain.localScale = Vector3.Lerp(curtainLaunchScale, curtainScaleHome, release);
            guest.position = Vector3.Lerp(guestLaunchOrigin, GuestExitPosition(), leave);
            guest.rotation = Quaternion.Slerp(guestLaunchRotation, Quaternion.identity, release);
            guest.localScale = Vector3.Lerp(guestLaunchScale, guestScaleHome, release);
        }

        // Keep the interaction/camera anchor fixed when IK owns the visual.
        // The existing guest reaction choreography still runs above.
        if (curtainVisual != null)
        {
            curtain.position = curtainHome;
            curtain.rotation = curtainRotationHome;
            curtain.localScale = curtainScaleHome;
        }
        if (guestHead != null)
        {
            guestHead.position = guest.position + new Vector3(0f, 0.88f, 0f);
            guestHead.rotation = guest.rotation;
            float headRatio = guestScaleHome.x > 0.001f ? guest.localScale.x / guestScaleHome.x : 1f;
            guestHead.localScale = guestHeadScaleHome * headRatio;
        }
    }

    static float ActionEnvelope(float progress)
    {
        // Fast attack, gentler recovery; zero velocity at start, apex and end.
        return progress < 0.38f
            ? Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(progress / 0.38f))
            : 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((progress - 0.38f) / 0.62f));
    }

    void UpdateStageHud()
    {
        if (mode != Mode.Closeup) return;
        if (renderedHudStep == curtainStep && renderedHudStage == stage && renderedHudLanguage == language) return;
        renderedHudStep = curtainStep;
        renderedHudStage = stage;
        renderedHudLanguage = language;
        switch (stage)
        {
            case PrankStage.CurtainSequence:
                title.text = T("窗帘恶作剧 · 节拍操作", "Curtain Prank · Beat Actions");
                actionHint.text = GhostInput.UsingGamepad ? T("A 点按；按住 RT 配合左摇杆；B 退出", "A: tap; RT + left stick: direction; B: exit") : T("所有手动操作都要落在亮拍；按住左键，按箭头方向滑动", "Manual actions land on the bright beat; hold LMB and swipe with the arrow");
                progressText.text = CurrentAction == CurtainAction.AutoApproach
                    ? T("过场：客人靠近（不计拍）", "Transition: guest approaches (unmetered)")
                    : T("流程拍位　", "Beat progress　") + CurrentPlanBeatNumber() + "/" + TotalPlanBeats;
                break;
            case PrankStage.Complete:
                title.text = T("窗帘恶作剧 · 完成", "Curtain Prank · Complete");
                actionHint.text = T("客人受惊离开 · 即将返回探索", "Guest is leaving · returning to exploration");
                progressText.text = T("流程进度　完成", "Progress　Complete");
                break;
            case PrankStage.Escaped:
                title.text = T("窗帘恶作剧 · 挣脱", "Curtain Prank · Escape");
                actionHint.text = T($"每漏{MissesPerEscapeSegment}拍涨一格，连续漏{MissesPerEscapeSegment * 4}拍后挣脱", $"One segment per {MissesPerEscapeSegment} empty beats; {MissesPerEscapeSegment * 4} consecutive misses break the restraint");
                progressText.text = T("挣脱进度　4/4", "Escape progress　4/4");
                prompt.text = T("客人挣脱了，可以重新开始恶作剧", "The guest broke free; try the prank again");
                status.text = T("返回探索视角……", "Returning to exploration…");
                break;
        }
    }

    void UpdateCurtainCue(CurtainAction action)
    {
        double beatDelta = beatClock.BeatIndex - curtainTargetBeat;
        Color cueColor = Math.Abs(beatDelta) <= BeatTolerance ? new Color(1f, 0.86f, 0.25f) : Color.white;
        if (prompt.color != cueColor) prompt.color = cueColor;
        if (inputCueIcon != null && inputCueIcon.color != cueColor) inputCueIcon.color = cueColor;

        bool cueLanguageChanged = renderedCueLanguage != language;
        if (renderedCueStep != curtainStep || cueLanguageChanged)
        {
            string instruction;
            string icon;
            switch (action)
            {
                case CurtainAction.Tap: icon = T("点", "L"); instruction = T("单击窗帘", "CLICK THE CURTAIN"); break;
                case CurtainAction.AutoLift: icon = ""; instruction = T("窗帘自己抬起……", "THE CURTAIN LIFTS…"); break;
                case CurtainAction.AutoApproach: icon = ""; instruction = T("客人走向窗帘……", "THE GUEST APPROACHES…"); break;
                case CurtainAction.AutoWrapComplete: icon = ""; instruction = T("包裹完成……", "WRAP COMPLETE…"); break;
                case CurtainAction.DragRight: icon = "→"; instruction = T("按住左键向右拉", "HOLD + DRAG RIGHT"); break;
                case CurtainAction.DragDown: icon = "↓"; instruction = T("保持按住，向下拉紧", "KEEP HOLDING + DRAG DOWN"); break;
                case CurtainAction.SwipeLeft: icon = "←"; instruction = T("按住左键向左挥", "HOLD + SWIPE LEFT"); break;
                case CurtainAction.SwipeRight: icon = "→"; instruction = T("保持按住向右挥", "KEEP HOLDING + SWIPE RIGHT"); break;
                case CurtainAction.WindLeft: icon = "↙"; instruction = T("保持按住，向左下蓄力", "KEEP HOLDING + WIND LOWER-LEFT"); break;
                case CurtainAction.Hold: icon = "-"; instruction = T("保持按住，维持蓄力", "KEEP HOLDING THE WIND-UP"); break;
                default: icon = "↗"; instruction = T("保持按住，向右上甩出后松开", "KEEP HOLDING + SWIPE UPPER-RIGHT, THEN RELEASE"); break;
            }
            if (GhostInput.UsingGamepad)
            {
                icon = PlayerControlIcon(action);
                if (IsDirectionalAction(action)) instruction = PlayerDirectionInstruction(action);
                else if (action == CurtainAction.Tap) instruction = T("点按 A", "TAP A");
                else if (action == CurtainAction.Hold) instruction = T("保持 RT，维持蓄力", "KEEP HOLDING RT");
            }
            if (inputCueIcon != null) inputCueIcon.text = icon;
            prompt.text = action == CurtainAction.AutoApproach ? instruction
                : T($"第 {CurrentPlanBeatNumber()}/{TotalPlanBeats} 拍　{instruction}",
                    $"Beat {CurrentPlanBeatNumber()}/{TotalPlanBeats}　{instruction}");
            renderedCueStep = curtainStep;
            renderedCueLanguage = language;
        }
        if (renderedTargetBeat != curtainTargetBeat || renderedGestureArmed != gestureArmed ||
            renderedRetryMessage != retryMessage || cueLanguageChanged)
        {
            string timingStatus = gestureArmed
                ? T("已蓄好 · 保持按住等亮拍", "ARMED · HOLD FOR THE BRIGHT BEAT")
                : T($"目标拍：{curtainTargetBeat:0}　看亮拍操作", $"Target beat: {curtainTargetBeat:0}　act on the bright beat");
            status.text = (retryMessage.Length > 0 ? retryMessage + "　" : "") + timingStatus;
            renderedTargetBeat = curtainTargetBeat;
            renderedGestureArmed = gestureArmed;
            renderedRetryMessage = retryMessage;
        }
    }

    string CueIcon(CurtainAction action)
    {
        switch (action)
        {
            case CurtainAction.Tap: return T("点", "L");
            case CurtainAction.AutoLift:
            case CurtainAction.AutoApproach:
            case CurtainAction.AutoWrapComplete: return "";
            case CurtainAction.DragRight: return "→";
            case CurtainAction.DragDown: return "↓";
            case CurtainAction.WindLeft: return "↙";
            case CurtainAction.SwipeLeft: return "←";
            case CurtainAction.SwipeRight: return "→";
            case CurtainAction.Hold: return "-";
            default: return "↗";
        }
    }

    void ShowFeedback(string message, Color color)
    {
        if (gameplayUI != null)
            gameplayUI.ShowPlayerFeedback(message, color, Mathf.Min(0.38f, BeatDurationSeconds * 0.70f));
        if (feedback == null) return;
        feedback.text = message;
        feedback.color = color;
        feedbackUntil = Time.time + 0.72f;
    }

    void UpdateBeatCue()
    {
        if (!beatAssistEnabled || beatClock == null || beatFlash == null) return;
        // Drive the pulse from the same compensated clock used for judgement.
        // This avoids a frame-triggered flash drifting away from the audible beat.
        float phase = Mathf.Repeat((float)beatClock.BeatIndex, 1f);
        // The beat marker has two clear states: a bright circle at the hit,
        // then a quiet line for the remainder of the beat. Do not squash the
        // circle gradually; that made the timing feel mushy.
        bool hitCircle = phase < 0.15f;
        float pulse = Mathf.Exp(-phase * 18f);
        int beat = Mathf.FloorToInt((float)beatClock.BeatIndex);
        Color c = beat % 4 == 0 ? new Color(1f, 0.86f, 0.25f) : new Color(0.35f, 0.75f, 1f);
        c.a = hitCircle ? Mathf.Lerp(0.72f, 1f, pulse) : 0.14f;
        beatFlash.color = c;
        // The circle has a quick scale-up beat before it cuts to a hairline.
        // The base rect is 700px wide x 34px high at a 1000px reference width;
        // matching X/Y scales below keeps the first state truly circular.
        float circleProgress = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 0.12f, phase));
        float circleScale = Mathf.Lerp(0.34f, 1f, circleProgress);
        // The base is square: scaling it uniformly keeps the circle round.
        // After the hit window it cuts to a 700px line with ~2px thickness.
        float width = hitCircle ? circleScale : 13.46f;
        float height = hitCircle ? circleScale : 0.035f;
        beatFlash.rectTransform.localScale = new Vector3(width, height, 1f);
    }

    void UpdateFeedback()
    {
        if (feedback == null) return;
        if (Time.time > feedbackUntil) feedback.text = "";
    }

    string T(string chinese, string english) { return language == Language.Chinese ? chinese : english; }

    void ToggleLanguage() { GhostLanguage.Toggle(); }

    void OnLanguageChanged()
    {
        language = GhostLanguage.Current;
        // Cached messages are in the old language. Refresh presentation only;
        // keep the current step, held gesture and audio clock untouched.
        retryMessage = "";
        renderedHudStep = renderedCueStep = -1;
        if (title == null) return;
        if (difficultyButtonText != null) difficultyButtonText.text = DifficultyLabel();
        if (beatAssistButtonText != null) beatAssistButtonText.text = BeatAssistLabel();
        if (mode == Mode.Explore)
        {
            SetExplorePrompt();
            actionHint.text = ExploreControls();
            progressText.text = T("当前目标：找到窗帘和客人", "Objective: find the curtain and guest");
            status.text = T("靠近右侧窗帘开始恶作剧", "Approach the curtain to start the prank");
        }
        else
        {
            UpdateStageHud();
            if (stage == PrankStage.CurtainSequence && curtainStep < PlanCount) UpdateCurtainCue(CurrentAction);
        }
        if (feedback != null) feedback.text = "";
        feedbackUntil = 0f;
        if (gameplayUI != null) gameplayUI.ClearPlayerFeedback();
        UpdatePlayerHud();
    }

    void ToggleDifficulty()
    {
        difficulty = difficulty == Difficulty.Normal ? Difficulty.Easy : Difficulty.Normal;
        if (difficultyButtonText != null) difficultyButtonText.text = DifficultyLabel();
        if (mode == Mode.Closeup) UpdateStageHud();
        ShowFeedback(difficulty == Difficulty.Easy ? T("简单难度：判定放宽", "Easy: wider timing window") : T("普通难度", "Normal difficulty"), new Color(0.55f, 0.95f, 1f));
    }

    string DifficultyLabel()
    {
        return difficulty == Difficulty.Easy ? T("简单", "Easy") : T("普通", "Normal");
    }

    float BeatTolerance { get { return difficulty == Difficulty.Easy ? easyBeatTolerance : beatTolerance; } }
    float GestureThreshold { get { return difficulty == Difficulty.Easy ? easyGestureThreshold : curtainGestureThreshold; } }
    int MissesPerEscapeSegment { get { return difficulty == Difficulty.Easy ? easyMissesPerEscapeSegment : normalMissesPerEscapeSegment; } }
    float BeatDurationSeconds { get { return 60f / Mathf.Max(1f, beatBpm); } }

    Button MakeDifficultyButton()
    {
        var go = new GameObject("DifficultyButton");
        go.transform.SetParent(canvas.transform, false);
        var rt = go.AddComponent<RectTransform>();
        rt.anchorMin = new Vector2(0.255f, 0.945f); rt.anchorMax = new Vector2(0.305f, 0.98f); rt.offsetMin = rt.offsetMax = Vector2.zero;
        var image = go.AddComponent<Image>(); image.color = new Color(0.15f, 0.22f, 0.32f, 0.95f);
        var button = go.AddComponent<Button>(); button.targetGraphic = image; button.onClick.AddListener(ToggleDifficulty);
        var label = new GameObject("Label"); label.transform.SetParent(go.transform, false);
        var textRt = label.AddComponent<RectTransform>(); textRt.anchorMin = Vector2.zero; textRt.anchorMax = Vector2.one; textRt.offsetMin = textRt.offsetMax = Vector2.zero;
        difficultyButtonText = label.AddComponent<Text>(); difficultyButtonText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); difficultyButtonText.fontSize = 11; difficultyButtonText.alignment = TextAnchor.MiddleCenter; difficultyButtonText.color = Color.white; difficultyButtonText.text = DifficultyLabel();
        return button;
    }

    bool GameplayMousePressed()
    {
        if (!GhostInput.MouseDown(0)) return false;
        if (EventSystem.current == null) return true;
        // Both keeps the legacy UI module. Raycast the actual Input System pointer,
        // rather than its cached legacy pointer (which may belong to another mouse).
        var pointer = new PointerEventData(EventSystem.current) { position = GhostInput.MousePosition };
        var hits = new List<RaycastResult>();
        EventSystem.current.RaycastAll(pointer, hits);
        return hits.Count == 0;
    }

    string BeatAssistLabel() { return T("节拍辅助：", "Beat assist: ") + (beatAssistEnabled ? T("开", "ON") : T("关", "OFF")); }

    void MakeBeatAssistButton()
    {
        var go = new GameObject("BeatAssistButton");
        go.transform.SetParent(canvas.transform, false);
        var rt = go.AddComponent<RectTransform>();
        rt.anchorMin = new Vector2(0.80f, 0.945f); rt.anchorMax = new Vector2(0.98f, 0.985f); rt.offsetMin = rt.offsetMax = Vector2.zero;
        var bg = go.AddComponent<Image>(); bg.color = new Color(0.15f, 0.22f, 0.32f, 0.95f);
        var button = go.AddComponent<Button>(); button.targetGraphic = bg;
        button.onClick.AddListener(() =>
        {
            beatAssistEnabled = !beatAssistEnabled;
            beatFlash.gameObject.SetActive(beatAssistEnabled);
            beatAssistButtonText.text = BeatAssistLabel();
            if (beatAssistEnabled) UpdateBeatCue();
        });
        var label = new GameObject("Label"); label.transform.SetParent(go.transform, false);
        var textRt = label.AddComponent<RectTransform>(); textRt.anchorMin = Vector2.zero; textRt.anchorMax = Vector2.one; textRt.offsetMin = textRt.offsetMax = Vector2.zero;
        beatAssistButtonText = label.AddComponent<Text>();
        beatAssistButtonText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        beatAssistButtonText.fontSize = 13; beatAssistButtonText.alignment = TextAnchor.MiddleCenter;
        beatAssistButtonText.color = Color.white; beatAssistButtonText.text = BeatAssistLabel();
        beatAssistButtonText.raycastTarget = false;
    }

    void UpdateCamera()
    {
        if (cam == null) return;
        // Escape starts the map-camera return immediately; keep the escape
        // animation and input lock running independently until it finishes.
        bool mapFraming = mode == Mode.Explore || stage == PrankStage.Escaped;
        Vector3 target;
        Vector3 position;
        float size;
        if (mapFraming)
        {
            target = new Vector3(0, 0.35f, 0.8f);
            position = new Vector3(9.0f, 10.5f, -12.0f);
            size = 6.4f;
        }
        else
        {
            target = new Vector3(1.0f, 1.0f, 2.0f);
            position = new Vector3(5.5f, 6.4f, -7.0f);
            size = 4.0f;
        }

        // Derive the view angle only from the scene framing. Panning must never
        // change this rotation, even while the camera is easing into position.
        Quaternion rotation = Quaternion.LookRotation(target - position, Vector3.up);

        // Ease only the scene framing. Apply the action curve directly so it
        // is not filtered a second time or carried into the next operation.
        float moveSpeed = mapFraming ? 3.5f : 18f;
        float moveBlend = 1f - Mathf.Exp(-moveSpeed * Time.deltaTime);
        worldCueCloseupBlend = Mathf.Lerp(worldCueCloseupBlend, mapFraming ? 0f : 1f, moveBlend);
        Vector3 basePosition = cam.transform.position - appliedCameraActionOffset;
        float rotationBlend = 1f - Mathf.Exp(-4f * Time.deltaTime);
        cam.transform.rotation = Quaternion.Slerp(cam.transform.rotation, rotation, rotationBlend);
        appliedCameraActionOffset = GetCameraActionOffset(cam.transform.rotation);
        cam.transform.position = Vector3.Lerp(basePosition, position, moveBlend) + appliedCameraActionOffset;
        float baseSize = cam.orthographicSize - appliedCameraZoomOffset - appliedPressureZoomOffset;
        appliedCameraZoomOffset = GetCameraZoomOffset();
        appliedPressureZoomOffset = GetPressureZoomOffset(mapFraming);
        float sizeBlend = 1f - Mathf.Exp(-3.5f * Time.deltaTime);
        cam.orthographicSize = Mathf.Lerp(baseSize, size, sizeBlend)
            + appliedCameraZoomOffset + appliedPressureZoomOffset;
    }

    float GetPressureZoomOffset(bool mapFraming)
    {
        float target = mapFraming ? 0f : -Mathf.Min(1.5f, displayedEscapeProgress * Mathf.Max(0f, escapeZoomPerSegment));
        if (target != pressureZoomTarget)
        {
            pressureZoomStart = appliedPressureZoomOffset;
            pressureZoomTarget = target;
            pressureZoomStartedAt = Time.time;
        }
        float age = pressureZoomStartedAt < 0f ? 1f : Time.time - pressureZoomStartedAt;
        if (pressureZoomTarget < pressureZoomStart)
        {
            // Fast 120% attack, then recover the extra 20% and hold the target.
            // Apply directly, without the slower scene-framing zoom filter.
            float peak = pressureZoomStart + (pressureZoomTarget - pressureZoomStart) * 1.2f;
            return age < 0.055f
                ? Mathf.Lerp(pressureZoomStart, peak, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(age / 0.055f)))
                : Mathf.Lerp(peak, pressureZoomTarget, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((age - 0.055f) / 0.12f)));
        }
        return Mathf.Lerp(pressureZoomStart, pressureZoomTarget,
            Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(age / 0.16f)));
    }

    float GetCameraZoomOffset()
    {
        if (mode != Mode.Closeup || cameraImpactStartedAt < 0f) return 0f;
        float duration = cameraImpactAction == CurtainAction.Tap ? 0.24f : 0.42f;
        float t = Mathf.Clamp01((Time.time - cameraImpactStartedAt) / duration);
        if (cameraImpactAction == CurtainAction.Tap)
            return t < 0.4f
                ? Mathf.Lerp(cameraZoomStartOffset, -0.28f, Mathf.SmoothStep(0f, 1f, t / 0.4f))
                : Mathf.Lerp(-0.28f, 0f, Mathf.SmoothStep(0f, 1f, (t - 0.4f) / 0.6f));
        if (t < 0.3f)
            return Mathf.Lerp(cameraZoomStartOffset, -0.52f, Mathf.SmoothStep(0f, 1f, t / 0.3f));
        if (t < 0.68f)
            return Mathf.Lerp(-0.52f, 0.20f, Mathf.SmoothStep(0f, 1f, (t - 0.3f) / 0.38f));
        return Mathf.Lerp(0.20f, 0f, Mathf.SmoothStep(0f, 1f, (t - 0.68f) / 0.32f));
    }

    Vector3 GetCameraActionOffset(Quaternion viewRotation)
    {
        if (mode != Mode.Closeup) return Vector3.zero;
        if (cameraReboundStartedAt >= 0f)
        {
            float t = (Time.time - cameraReboundStartedAt) / BeatDurationSeconds;
            if (t >= 1f)
            {
                cameraPanVelocity = Vector3.zero;
                return Vector3.zero;
            }
            // Return through centre with one small overshoot, then settle.
            float spring = (1f + 5f * t) * Mathf.Exp(-5f * t) * Mathf.Cos(3f * Mathf.PI * t);
            float settle = 1f - Mathf.SmoothStep(0f, 1f, t);
            Vector3 rebound = cameraReboundOffset * spring * settle;
            Vector3 previous = Quaternion.Inverse(viewRotation) * appliedCameraActionOffset;
            cameraPanVelocity = Time.deltaTime > 0f ? (rebound - previous) / Time.deltaTime : Vector3.zero;
            return viewRotation * rebound;
        }
        float age = Time.time - cameraPanStartedAt;
        if (cameraPanStartedAt < 0f || age < 0f)
            return Vector3.zero;
        Vector2 direction;
        // Latch the action when dragging starts; advancing the cue cannot redirect it.
        switch (cameraPanAction)
        {
            case CurtainAction.DragRight:
            case CurtainAction.SwipeRight: direction = Vector2.right; break;
            case CurtainAction.SwipeLeft: direction = Vector2.left; break;
            case CurtainAction.DragDown: direction = Vector2.down; break;
            case CurtainAction.WindLeft: direction = new Vector2(-1f, -1f).normalized; break;
            case CurtainAction.ThrowRightRelease: direction = new Vector2(1f, 1f).normalized; break;
            default: return Vector3.zero;
        }
        // Camera translation moves the visible scene in the opposite direction.
        // Negate it so the image travels with the arrow/gesture on screen.
        // Ease from the existing offset and hold there. Only failure rebounds;
        // the next gesture smoothly moves from here to its own bounded offset.
        Vector3 destination = new Vector3(-direction.x * 0.18f, -direction.y * 0.14f, 0f);
        Vector3 current = Quaternion.Inverse(viewRotation) * appliedCameraActionOffset;
        // Keep velocity when a gesture interrupts another pan or rebound.
        Vector3 offset = Vector3.SmoothDamp(current, destination, ref cameraPanVelocity,
            0.06f, Mathf.Infinity, Time.deltaTime);
        return viewRotation * offset;
    }

    void TriggerCameraFailure()
    {
        motionEvents |= (int)MotionEvent.Failure;
        bool hadCameraGesture = cameraGestureStarted;
        // Every failure path clears gameplay state, even if no camera pan started.
        gestureArmed = false;
        gestureStart = GhostInput.MousePosition;
        gestureStartCaptured = false;
        cameraGestureStarted = false;
        gestureRetryPending = false;
        gestureRetryReadyAt = 0f;
        if (!hadCameraGesture || cam == null) return;
        cameraReboundOffset = Quaternion.Inverse(cam.transform.rotation) * appliedCameraActionOffset;
        cameraReboundStartedAt = Time.time;
        cameraPanStartedAt = -1f;
    }


    void TriggerCameraImpact(CurtainAction action)
    {
        if (embeddedInLevel)
        {
            var rig = cam != null ? cam.GetComponent<PrankCameraRig>() : null;
            if (rig != null) rig.PulseImpact(action == CurtainAction.ThrowRightRelease ? 1.5f : 0.65f);
            return;
        }
        if (action != CurtainAction.Tap && action != CurtainAction.ThrowRightRelease) return;
        cameraZoomStartOffset = appliedCameraZoomOffset;
        cameraImpactAction = action;
        cameraImpactStartedAt = Time.time;
    }
    void SetExplorePrompt() { title.text = T("客厅 · 隐形鬼魂", "Living Room · Invisible Ghost"); prompt.text = T("找到窗帘和客人，靠近后开始恶作剧", "Find the curtain and guest to start the prank"); if (inputCueIcon != null) inputCueIcon.text = ""; }
    void ResetGuestScale() { if (guest != null) guest.localScale = Vector3.one; }

    GameObject MakeRect(string name, Vector3 pos, Vector3 scale, Color color) { var go = GameObject.CreatePrimitive(PrimitiveType.Cube); go.name = name; go.transform.position = pos; go.transform.localScale = scale; SetColor(go, color); return go; }
    GameObject MakeCircle(string name, Vector3 pos, float radius, Color color) { var go = GameObject.CreatePrimitive(PrimitiveType.Sphere); go.name = name; go.transform.position = pos; go.transform.localScale = Vector3.one * radius * 2f; SetColor(go, color); return go; }
    void SetColor(GameObject go, Color color) { var r = go.GetComponent<Renderer>(); r.material = new Material(Shader.Find("Unlit/Color")); r.material.color = color; }
    void SetLayerRecursive(GameObject go, int layer) { go.layer = layer; foreach (Transform child in go.transform) SetLayerRecursive(child.gameObject, layer); }
    // Ring marker used by the screen-space drag guide.
    Sprite CreateRingSprite()
    {
        const int size = 128;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        var pixels = new Color[size * size];
        float center = (size - 1) * 0.5f;
        float ringRadius = center - 5f;
        for (int y = 0; y < size; y++) for (int x = 0; x < size; x++)
        {
            float dx = x - center, dy = y - center;
            float distance = Mathf.Sqrt(dx * dx + dy * dy);
            float edge = 4.5f - Mathf.Abs(distance - ringRadius);
            float alpha = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(edge / 1.5f));
            pixels[y * size + x] = new Color(1f, 1f, 1f, alpha);
        }
        texture.SetPixels(pixels);
        texture.Apply();
        return Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
    }

    Sprite CreateCircleSprite()
    {
        const int size = 128;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        var pixels = new Color[size * size];
        float center = (size - 1) * 0.5f;
        float radius = center - 1f;
        for (int y = 0; y < size; y++) for (int x = 0; x < size; x++)
        {
            float dx = x - center, dy = y - center;
            float edge = radius - Mathf.Sqrt(dx * dx + dy * dy);
            float alpha = Mathf.SmoothStep(0f, 1f, edge / 2.0f);
            pixels[y * size + x] = new Color(1f, 1f, 1f, alpha);
        }
        texture.SetPixels(pixels);
        texture.Apply();
        return Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
    }
    Text MakeText(string name, Vector2 anchor, Vector2 size, int fontSize, TextAnchor alignment, Color color) { var go = new GameObject(name); go.transform.SetParent(canvas.transform, false); var rt = go.AddComponent<RectTransform>(); rt.anchorMin = anchor + new Vector2(-size.x / 2, -size.y / 2); rt.anchorMax = anchor + new Vector2(size.x / 2, size.y / 2); rt.offsetMin = rt.offsetMax = Vector2.zero; var t = go.AddComponent<Text>(); t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); t.fontSize = fontSize; t.alignment = alignment; t.color = color; t.horizontalOverflow = HorizontalWrapMode.Wrap; t.verticalOverflow = VerticalWrapMode.Overflow; t.raycastTarget = false; return t; }
    Image MakePanel(string name, Vector2 anchor, Vector2 size, Color color) { var go = new GameObject(name); go.transform.SetParent(canvas.transform, false); var rt = go.AddComponent<RectTransform>(); rt.anchorMin = anchor - size / 2; rt.anchorMax = anchor + size / 2; rt.offsetMin = rt.offsetMax = Vector2.zero; var image = go.AddComponent<Image>(); image.color = color; image.raycastTarget = false; return image; }

    sealed class BeatClock
    {
        readonly double secondsPerBeat;
        readonly double heardOutputCompensation;
        double start;
        public double BeatIndex { get; private set; }
        public double SecondsPerBeat { get { return secondsPerBeat; } }
        public BeatClock(double secondsPerBeat, double heardOutputCompensation)
        {
            this.secondsPerBeat = Math.Max(0.0001, secondsPerBeat);
            this.heardOutputCompensation = Math.Max(0.0, heardOutputCompensation);
        }
        public void Start(double dspStart) { start = dspStart; }
        public void Tick() { BeatIndex = Math.Max(0, (AudioSettings.dspTime - start - heardOutputCompensation) / secondsPerBeat); }
        public double NextWholeBeat(double minimumLeadBeats)
        {
            return Math.Ceiling(BeatIndex + Math.Max(0, minimumLeadBeats) - 0.000001);
        }
        public bool WithinBeat(float tolerance) { double phase = BeatIndex - Math.Round(BeatIndex); return Math.Abs(phase) <= tolerance; }
    }
}
