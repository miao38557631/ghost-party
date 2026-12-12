using System;
using System.Collections.Generic;
using GhostParty.LevelWhitebox;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Keeps the first-floor storage room separate until its door is opened.</summary>
[DefaultExecutionOrder(1000)]
public sealed class StorageRoomIntro : MonoBehaviour
{
    const string FloorName = "1_Floor_za";
    const string DoorName = "Door_1_67ce667e";
    const string HandleName = "Door_1_Handle_0bd46a45";
    const float InteractionRange = 1.85f;
    const float OpenSeconds = 0.7f;
    const float OpenDegrees = 95f;
    const float VisualMargin = 0.35f;

    readonly Dictionary<Renderer, bool> hiddenRenderers = new Dictionary<Renderer, bool>();
    Transform player;
    Transform floor;
    Transform door;
    Transform handle;
    Transform handlePivot;
    Transform handleCameraAnchor;
    Transform hinge;
    PrankCameraRig cameraRig;
    Collider floorCollider;
    Collider doorCollider;
    Renderer handleRenderer;
    Bounds floorBounds;
    Vector3 closedDoorPosition;
    float roomSideOfDoor;
    float doorPassHalfWidth;
    Quaternion closedHingeRotation;
    Quaternion closedHandleRotation;
    float closeupSize = 1.35f;
    float closeupSeconds = 0.42f;
    float closeupYawDegrees = -15f;
    Vector2 closeupOffset = new Vector2(0.2f, 0f);
    Vector2 interactPromptOffset = new Vector2(15f, 55f);
    Vector2 hintScreenOffset = new Vector2(165f, 20f);
    float handlePivotFraction = 0.2f;
    float handleTurnDegrees = -90f;
    float dragDistancePixels = 120f;
    float gamepadHoldSeconds = 0.85f;
    float beatTolerance = 0.34f;
    double targetBeat = double.NaN;
    int doorClockRevision;
    bool inBeatWindow;
    GameObject hintCanvas;
    GameObject interactCanvas;
    Image interactBubble;
    Text interactCaption;
    Font interactFont;
    Sprite interactKeyboard, interactGamepad;
    RectTransform hintRoot;
    CanvasGroup hintGroup;
    Image hintGhost, hintRing, hintMouse, hintWord, hintArrow;
    Text hintInstruction;
    Sprite mouseIdle, mousePressed, holdChinese, holdEnglish;
    Vector3 dragStart;
    float handleProgress;
    float closeupReadyAt;
    bool dragging;
    bool doorCloseupActive;
    float openedAt;
    float nextVisualScan;
    bool initialized;
    bool opening;
    bool opened;
    bool worldRevealed;
    bool cameraExitTriggered;
    bool restorePlayerVisibilityOnExit;

    public bool IsLocked { get { return initialized && !cameraExitTriggered; } }
    public bool BlocksPlayer { get { return doorCloseupActive || opening; } }
    public Transform Door { get { return door; } }

    public void ConfigureDoorInteraction(float size, float transitionSeconds, float yawDegrees,
        Vector2 cameraOffset, Vector2 promptOffset, Vector2 uiOffset,
        float pivotFraction, float turnDegrees, float dragPixels, float padHoldSeconds,
        float handleBeatTolerance)
    {
        closeupSize = Mathf.Max(0.2f, size);
        closeupSeconds = Mathf.Max(0.05f, transitionSeconds);
        closeupYawDegrees = yawDegrees;
        closeupOffset = cameraOffset;
        interactPromptOffset = promptOffset;
        hintScreenOffset = uiOffset;
        handlePivotFraction = Mathf.Clamp01(pivotFraction);
        handleTurnDegrees = turnDegrees;
        dragDistancePixels = Mathf.Max(20f, dragPixels);
        gamepadHoldSeconds = Mathf.Max(0.15f, padHoldSeconds);
        beatTolerance = Mathf.Clamp(handleBeatTolerance, 0.08f, 0.49f);
    }

    public static void PrepareFloor()
    {
        GameObject roomFloor = GameObject.Find(FloorName);
        if (roomFloor == null) return;
        if (roomFloor.GetComponent<GhostFloorSurface>() == null)
            roomFloor.AddComponent<GhostFloorSurface>();
        if (roomFloor.GetComponentInChildren<Collider>() == null)
        {
            MeshFilter filter = roomFloor.GetComponentInChildren<MeshFilter>();
            if (filter != null && filter.sharedMesh != null)
            {
                MeshCollider floorMeshCollider = filter.gameObject.AddComponent<MeshCollider>();
                floorMeshCollider.sharedMesh = filter.sharedMesh;
            }
        }
        Physics.SyncTransforms();
        GhostFloorProbe.Invalidate();
    }

    public bool Begin(Transform openingPlayer, PrankCameraRig rig)
    {
        if (initialized || openingPlayer == null) return false;
        PrepareFloor();
        GameObject floorObject = GameObject.Find(FloorName);
        GameObject doorObject = GameObject.Find(DoorName);
        if (floorObject == null || doorObject == null)
        {
            Debug.LogWarning("Storage intro needs " + FloorName + " and " + DoorName + ".", this);
            return false;
        }
        Renderer floorRenderer = floorObject.GetComponentInChildren<Renderer>();
        if (floorRenderer == null) return false;
        player = openingPlayer;
        cameraRig = rig;
        floor = floorObject.transform;
        door = doorObject.transform;
        GameObject handleObject = GameObject.Find(HandleName);
        handle = handleObject != null ? handleObject.transform : null;
        handleRenderer = handle != null ? handle.GetComponentInChildren<Renderer>() : null;
        if (handle == null || !handle.IsChildOf(door))
            Debug.LogWarning("Storage door handle is missing or is not a child of the door.", this);
        closedDoorPosition = door.position;
        roomSideOfDoor = Mathf.Sign(player.position.x - closedDoorPosition.x);
        if (roomSideOfDoor == 0f) roomSideOfDoor = 1f;
        floorBounds = floorRenderer.bounds;
        floorCollider = floorObject.GetComponentInChildren<Collider>();
        if (floorCollider != null && !InsideFloor(player.position))
        {
            Debug.LogWarning("Storage floor collider does not cover the opening spawn; using its bounds for the temporary room limit.", this);
            floorCollider = null;
        }
        doorCollider = door.GetComponent<Collider>();
        doorPassHalfWidth = doorCollider != null ? doorCollider.bounds.extents.z + 0.4f : 1.7f;
        initialized = true;
        CreateDoorPrompt();
        HideOutsideRoom();
        if (cameraRig != null) cameraRig.SetStorageIntroLocked(true);
        return true;
    }

    public bool CanInteract(Transform actor)
    {
        if (!IsLocked || doorCloseupActive || opening || opened || door == null || handle == null || actor == null) return false;
        Vector2 a = new Vector2(actor.position.x, actor.position.z);
        Vector2 b = new Vector2(door.position.x, door.position.z);
        return Vector2.Distance(a, b) <= InteractionRange;
    }

    public bool Open(Transform actor)
    {
        if (!CanInteract(actor) || cameraRig == null) return false;
        PrepareHandlePivot();
        handleCameraAnchor = new GameObject("Storage handle closeup anchor").transform;
        handleCameraAnchor.position = handlePivot.position;
        GhostInput.BeginPossession();
        GhostPlayerVisibility visibility = actor.GetComponent<GhostPlayerVisibility>();
        restorePlayerVisibilityOnExit = visibility == null || visibility.IsVisible;
        GhostPlayerAvatar.SetVisible(actor, false);
        cameraRig.EnterDoorCloseup(handleCameraAnchor, closeupSize, closeupSeconds,
            closeupYawDegrees, closeupOffset);
        closeupReadyAt = Time.time + closeupSeconds;
        targetBeat = RhythmAccent.TryGetBeat(out double currentBeat, out double secondsPerBeat)
            ? Math.Ceiling(currentBeat + closeupSeconds / secondsPerBeat + 0.5) : double.NaN;
        doorClockRevision = RhythmAccent.ClockRevision;
        inBeatWindow = false;
        doorCloseupActive = true;
        ShowHandleHint();
        return true;
    }

    void PrepareHandlePivot()
    {
        if (handlePivot != null) return;
        BoxCollider box = handle.GetComponent<BoxCollider>();
        float width = box != null ? box.size.x : 2f;
        float center = box != null ? box.center.x : 0f;
        Vector3 pivot = handle.TransformPoint(new Vector3(center + (handlePivotFraction - 0.5f) * width, 0f, 0f));
        handlePivot = new GameObject("Storage handle pivot").transform;
        handlePivot.SetParent(door, false);
        handlePivot.SetPositionAndRotation(pivot, handle.rotation);
        closedHandleRotation = handlePivot.localRotation;
        handle.SetParent(handlePivot, true);
    }

    void BeginDoorOpening()
    {
        doorCloseupActive = false;
        dragging = false;
        HideHandleHint();
        opening = true;
        openedAt = Time.time;
        float halfWidth = doorCollider is BoxCollider box ? box.size.x * 0.5f : 0.3f;
        // This door is hinged on its local +X edge (the opposite side of the artwork).
        Vector3 hingePosition = door.TransformPoint(new Vector3(halfWidth, 0f, 0f));
        hinge = new GameObject("Storage door hinge").transform;
        hinge.SetPositionAndRotation(hingePosition, door.rotation);
        closedHingeRotation = hinge.rotation;
        door.SetParent(hinge, true);
    }

    /// <summary>Stop the ghost at the authored floor outline until the door is open.</summary>
    public Vector3 ConstrainMovement(Vector3 movement, float speed, float deltaTime)
    {
        if (!IsLocked || player == null || movement.sqrMagnitude < 0.0001f) return movement;
        Vector3 start = player.position;
        Vector3 displacement = movement * (speed * deltaTime);
        if (InsideWalkArea(start + displacement)) return movement;
        Vector3 accepted = displacement * AllowedFraction(start, displacement);
        Vector3 remaining = displacement - accepted;
        Vector3 xSlide = new Vector3(remaining.x, 0f, 0f);
        accepted += xSlide * AllowedFraction(start + accepted, xSlide);
        Vector3 zSlide = new Vector3(0f, 0f, remaining.z);
        accepted += zSlide * AllowedFraction(start + accepted, zSlide);
        return speed * deltaTime > 0f ? accepted / (speed * deltaTime) : Vector3.zero;
    }

    float AllowedFraction(Vector3 start, Vector3 displacement)
    {
        if (InsideWalkArea(start + displacement)) return 1f;
        float allowed = 0f;
        float blocked = 1f;
        for (int i = 0; i < 10; i++)
        {
            float middle = (allowed + blocked) * 0.5f;
            if (InsideWalkArea(start + displacement * middle)) allowed = middle;
            else blocked = middle;
        }
        return allowed;
    }

    bool InsideFloor(Vector3 point)
    {
        if (point.x < floorBounds.min.x || point.x > floorBounds.max.x ||
            point.z < floorBounds.min.z || point.z > floorBounds.max.z) return false;
        if (floorCollider == null) return true;
        Ray ray = new Ray(new Vector3(point.x, floorBounds.max.y + 3f, point.z), Vector3.down);
        return floorCollider.Raycast(ray, out _, floorBounds.size.y + 6f);
    }

    bool InsideWalkArea(Vector3 point)
    {
        if (InsideFloor(point)) return true;
        // Bridge the short gap between the floor mesh edge and the doorway plane.
        return opened && roomSideOfDoor * (point.x - closedDoorPosition.x) <= 1.2f &&
            Mathf.Abs(point.z - closedDoorPosition.z) <= doorPassHalfWidth;
    }

    void Start()
    {
        if (IsLocked) HideOutsideRoom(); // Also catch NPCs created by other Start methods.
    }

    void Update()
    {
        if (!initialized) return;
        if (opened)
        {
            if (!cameraExitTriggered && cameraRig != null &&
                roomSideOfDoor * (player.position.x - closedDoorPosition.x) <= 0f &&
                Mathf.Abs(player.position.z - closedDoorPosition.z) <= doorPassHalfWidth)
            {
                cameraExitTriggered = true;
                cameraRig.BeginStorageExit(closedDoorPosition.x, roomSideOfDoor);
            }
            return;
        }
        if (doorCloseupActive)
        {
            UpdateHandleGesture();
            return;
        }
        if (opening)
        {
            float t = Mathf.Clamp01((Time.time - openedAt) / OpenSeconds);
            float eased = t * t * (3f - 2f * t);
            if (hinge != null)
                hinge.rotation = Quaternion.AngleAxis(OpenDegrees * eased, Vector3.up) * closedHingeRotation;
            if (!worldRevealed && t >= 0.4f)
            {
                RestoreOutsideRoom();
                worldRevealed = true;
            }
            if (t < 1f) return;
            if (doorCollider != null) doorCollider.enabled = false;
            opened = true;
            opening = false;
            if (cameraRig != null) cameraRig.ExitDoorCloseup();
            RestorePlayerVisibility();
            if (handleCameraAnchor != null) Destroy(handleCameraAnchor.gameObject);
            return;
        }
        if (Time.time >= nextVisualScan)
        {
            nextVisualScan = Time.time + 0.5f;
            HideOutsideRoom();
        }
    }

    void UpdateHandleGesture()
    {
        if (GhostInput.CancelPressed)
        {
            CancelHandleGesture();
            return;
        }
        if (GhostInput.Suspended) return;
        bool hasBeat = RhythmAccent.TryGetBeat(out double currentBeat, out _);
        if (doorClockRevision != RhythmAccent.ClockRevision)
        {
            doorClockRevision = RhythmAccent.ClockRevision;
            targetBeat = double.NaN;
        }
        if (hasBeat)
        {
            if (double.IsNaN(targetBeat) || currentBeat > targetBeat + beatTolerance)
                targetBeat = Math.Floor(currentBeat) + 1.0;
            inBeatWindow = Math.Abs(currentBeat - targetBeat) <= beatTolerance;
        }
        else inBeatWindow = false;
        if (Time.time < closeupReadyAt) return;
        if (GhostInput.UsingGamepad)
        {
            if (!GhostInput.GripHeld) { ResetHandleGesture(); return; }
            dragging = true;
            var pad = GhostInput.ActiveGamepad;
            Vector2 stick = pad != null ? pad.leftStick.ReadValue() : Vector2.zero;
            if (stick.x < -0.35f && stick.y < -0.35f)
                handleProgress = Mathf.Clamp01(handleProgress + Mathf.Min(-stick.x, -stick.y) *
                    Time.deltaTime / gamepadHoldSeconds);
        }
        else
        {
            if (!GhostInput.MouseHeld(0)) { ResetHandleGesture(); return; }
            if (!dragging)
            {
                dragging = true;
                dragStart = GhostInput.MousePosition;
            }
            Vector3 delta = GhostInput.MousePosition - dragStart;
            float diagonalDistance = Mathf.Min(-delta.x, -delta.y) / 0.7071068f;
            handleProgress = Mathf.Max(handleProgress, Mathf.Clamp01(diagonalDistance / dragDistancePixels));
        }
        if (handlePivot != null)
            handlePivot.localRotation = closedHandleRotation *
                Quaternion.AngleAxis(handleTurnDegrees * Mathf.SmoothStep(0f, 1f, handleProgress), Vector3.forward);
        if (handleProgress >= 1f && (!hasBeat || (inBeatWindow && currentBeat >= targetBeat)))
            BeginDoorOpening();
    }

    void ResetHandleGesture()
    {
        dragging = false;
        handleProgress = 0f;
        if (handlePivot != null) handlePivot.localRotation = closedHandleRotation;
    }

    void CancelHandleGesture()
    {
        ResetHandleGesture();
        inBeatWindow = false;
        doorCloseupActive = false;
        HideHandleHint();
        if (cameraRig != null) cameraRig.ExitDoorCloseup();
        RestorePlayerVisibility();
        if (handleCameraAnchor != null) Destroy(handleCameraAnchor.gameObject);
    }

    void RestorePlayerVisibility()
    {
        if (!restorePlayerVisibilityOnExit) return;
        restorePlayerVisibilityOnExit = false;
        GhostPlayerAvatar.SetVisible(player, true);
    }

    void CreateDoorPrompt()
    {
        interactKeyboard = Resources.Load<Sprite>("UI/Possess_E");
        interactGamepad = Resources.Load<Sprite>("UI/Possess_A");
        if (interactKeyboard == null || interactGamepad == null)
        {
            Debug.LogWarning("Storage door E/A prompt artwork is missing.", this);
            return;
        }
        interactCanvas = new GameObject("Storage door E prompt", typeof(RectTransform), typeof(Canvas));
        Canvas canvas = interactCanvas.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 79;
        var bubbleObject = new GameObject("Open door prompt", typeof(RectTransform), typeof(Image));
        bubbleObject.transform.SetParent(interactCanvas.transform, false);
        interactBubble = bubbleObject.GetComponent<Image>();
        interactBubble.raycastTarget = false;
        interactBubble.preserveAspect = true;
        interactBubble.rectTransform.pivot = new Vector2(0.019f, 0.5f);
        interactBubble.rectTransform.sizeDelta = new Vector2(216f, 64f);
        var captionBack = new GameObject("Replace possession word", typeof(RectTransform), typeof(Image));
        captionBack.transform.SetParent(bubbleObject.transform, false);
        RectTransform captionRect = (RectTransform)captionBack.transform;
        captionRect.anchorMin = new Vector2(0.37f, 0.28f);
        captionRect.anchorMax = new Vector2(0.95f, 0.76f);
        captionRect.offsetMin = captionRect.offsetMax = Vector2.zero;
        Image fill = captionBack.GetComponent<Image>();
        fill.color = Color.white;
        fill.raycastTarget = false;
        // Keep the label as a later Canvas sibling so it always renders over
        // the white patch that hides the PNG's baked "Possess" lettering.
        var word = new GameObject("Open word", typeof(RectTransform), typeof(Text));
        word.transform.SetParent(interactCanvas.transform, false);
        interactCaption = word.GetComponent<Text>();
        interactFont = Font.CreateDynamicFontFromOSFont(
            new[] { "Microsoft YaHei", "PingFang SC", "Noto Sans CJK SC", "Arial" }, 28);
        interactCaption.font = interactFont != null ? interactFont : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        interactCaption.fontSize = 26;
        interactCaption.fontStyle = FontStyle.Bold;
        interactCaption.alignment = TextAnchor.MiddleCenter;
        interactCaption.color = new Color(0.08f, 0.09f, 0.1f);
        interactCaption.raycastTarget = false;
        interactCaption.horizontalOverflow = HorizontalWrapMode.Overflow;
        interactCaption.verticalOverflow = VerticalWrapMode.Overflow;
        interactCaption.rectTransform.sizeDelta = new Vector2(124f, 42f);
        interactCaption.text = GhostLanguage.English ? "OPEN" : "开门";
        interactBubble.gameObject.SetActive(false);
        interactCaption.gameObject.SetActive(false);
    }

    void UpdateDoorPrompt()
    {
        if (interactBubble == null) return;
        bool eligible = player != null && handle != null && cameraRig != null &&
            !GhostInput.Suspended && CanInteract(player);
        if (!eligible) { HideDoorPrompt(); return; }
        Camera view = cameraRig.GetComponent<Camera>();
        Vector3 anchor = handleRenderer != null ? handleRenderer.bounds.center : handle.position;
        Vector3 point = view.WorldToScreenPoint(anchor);
        if (point.z <= 0f || !view.pixelRect.Contains(new Vector2(point.x, point.y)))
        { HideDoorPrompt(); return; }
        interactBubble.sprite = GhostInput.UsingGamepad ? interactGamepad : interactKeyboard;
        interactBubble.rectTransform.position = point + (Vector3)interactPromptOffset;
        interactCaption.rectTransform.position = interactBubble.rectTransform.position + new Vector3(138f, 0f, 0f);
        interactCaption.text = GhostLanguage.English ? "OPEN" : "开门";
        interactBubble.gameObject.SetActive(true);
        interactCaption.gameObject.SetActive(true);
    }

    void HideDoorPrompt()
    {
        if (interactBubble != null) interactBubble.gameObject.SetActive(false);
        if (interactCaption != null) interactCaption.gameObject.SetActive(false);
    }

    void LateUpdate()
    {
        UpdateDoorPrompt();
        if (!doorCloseupActive || hintRoot == null || cameraRig == null || handle == null) return;
        Camera view = cameraRig.GetComponent<Camera>();
        Vector3 anchor = handleRenderer != null ? handleRenderer.bounds.center : handlePivot.position;
        Vector3 point = view.WorldToScreenPoint(anchor);
        hintGroup.alpha = point.z > 0f ? 1f : 0f;
        if (point.z <= 0f) return;
        hintRoot.position = point + (Vector3)hintScreenOffset;
        Color cueColor = inBeatWindow ? RhythmAccent.CueWindowColor : Color.white;
        hintGhost.color = hintRing.color = hintMouse.color = hintWord.color = hintArrow.color = cueColor;
        hintRoot.localScale = Vector3.one * (RhythmAccent.TryGetBeat(out double beatIndex, out double secondsPerBeat)
            ? RhythmAccent.CuePopScale(beatIndex, secondsPerBeat) : 1f);
        hintMouse.enabled = !GhostInput.UsingGamepad;
        hintMouse.sprite = dragging ? mousePressed : mouseIdle;
        hintWord.sprite = GhostLanguage.English ? holdEnglish : holdChinese;
        hintInstruction.text = handleProgress >= 1f
            ? GhostLanguage.Text("保持住，等拍点亮起", "Keep holding for the beat")
            : GhostInput.UsingGamepad
                ? GhostLanguage.Text("按住 RT，左摇杆向左下推", "Hold RT + push left stick down-left")
                : GhostLanguage.Text("按住左键，向左下拖动", "Hold LMB + drag down-left");
        hintInstruction.color = cueColor;
    }

    void ShowHandleHint()
    {
        if (hintCanvas == null)
        {
            Sprite ghost = Resources.Load<Sprite>("UI/CurtainInteraction/GhostBlack");
            Sprite ring = Resources.Load<Sprite>("UI/CurtainInteraction/RingOuter");
            Sprite arrow = Resources.Load<Sprite>("UI/CurtainInteraction/ArrowWhite");
            mouseIdle = Resources.Load<Sprite>("UI/CurtainInteraction/MouseIdle");
            mousePressed = Resources.Load<Sprite>("UI/CurtainInteraction/MousePressed");
            holdChinese = Resources.Load<Sprite>("UI/CurtainInteraction/HoldChinese");
            holdEnglish = Resources.Load<Sprite>("UI/CurtainInteraction/HoldEnglish");
            if (ghost == null || ring == null || arrow == null || mouseIdle == null || mousePressed == null ||
                holdChinese == null || holdEnglish == null)
            {
                Debug.LogWarning("Storage handle UI artwork is missing.", this);
                return;
            }
            hintCanvas = new GameObject("Storage handle hint", typeof(RectTransform), typeof(Canvas));
            Canvas canvas = hintCanvas.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 81;
            var root = new GameObject("Hold and drag down-left", typeof(RectTransform), typeof(CanvasGroup));
            root.transform.SetParent(hintCanvas.transform, false);
            hintRoot = (RectTransform)root.transform;
            hintGroup = root.GetComponent<CanvasGroup>();
            hintRing = HintImage("Ring", hintRoot, ring, Vector2.zero, new Vector2(125f, 125f));
            hintGhost = HintImage("Ghost", hintRoot, ghost, Vector2.zero, new Vector2(98f, 86f));
            hintMouse = HintImage("Mouse", hintRoot, mouseIdle, new Vector2(-30f, -39f), new Vector2(23f, 28f));
            hintWord = HintImage("Hold", hintRoot, holdChinese, new Vector2(19f, -39f), new Vector2(62f, 32f));
            hintArrow = HintImage("Down-left", hintRoot, arrow, new Vector2(-55f, -75f), new Vector2(95f, 38f));
            hintArrow.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
            var instruction = new GameObject("Instruction", typeof(RectTransform), typeof(Text));
            instruction.transform.SetParent(hintRoot, false);
            hintInstruction = instruction.GetComponent<Text>();
            hintInstruction.font = interactFont != null ? interactFont :
                Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            hintInstruction.fontSize = 18;
            hintInstruction.alignment = TextAnchor.MiddleCenter;
            hintInstruction.color = Color.white;
            hintInstruction.raycastTarget = false;
            hintInstruction.rectTransform.anchoredPosition = new Vector2(0f, -110f);
            hintInstruction.rectTransform.sizeDelta = new Vector2(220f, 32f);
            Outline outline = instruction.AddComponent<Outline>();
            outline.effectColor = new Color(0.05f, 0.04f, 0.08f, 0.95f);
            outline.effectDistance = new Vector2(1.5f, -1.5f);
        }
        hintRoot.gameObject.SetActive(true);
    }

    static Image HintImage(string label, Transform parent, Sprite sprite, Vector2 offset, Vector2 size)
    {
        var go = new GameObject(label, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        Image image = go.GetComponent<Image>();
        image.sprite = sprite;
        image.raycastTarget = false;
        image.rectTransform.anchoredPosition = offset;
        image.rectTransform.sizeDelta = size;
        return image;
    }

    void HideHandleHint()
    {
        if (hintRoot != null) hintRoot.gameObject.SetActive(false);
    }

    void HideOutsideRoom()
    {
        Renderer[] renderers = FindObjectsOfType<Renderer>();
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer renderer = renderers[i];
            if (renderer == null || renderer.gameObject.scene != gameObject.scene || !renderer.enabled ||
                renderer.forceRenderingOff ||
                IsInsideVisual(renderer.transform, renderer.bounds.center)) continue;
            hiddenRenderers[renderer] = renderer.forceRenderingOff;
            renderer.forceRenderingOff = true;
        }
    }

    bool IsInsideVisual(Transform candidate, Vector3 center)
    {
        if (candidate == null) return false;
        if (candidate == player || candidate.IsChildOf(player) || candidate == floor || candidate.IsChildOf(floor) ||
            candidate == door || candidate.IsChildOf(door)) return true;
        for (Transform parent = candidate; parent != null; parent = parent.parent)
            if (parent.name == "1_Wal_za" || parent.name == "1_Wall_Za_2") return true;
        return center.x >= floorBounds.min.x - VisualMargin && center.x <= floorBounds.max.x + VisualMargin &&
               center.z >= floorBounds.min.z - VisualMargin && center.z <= floorBounds.max.z + VisualMargin;
    }

    void RestoreOutsideRoom()
    {
        foreach (KeyValuePair<Renderer, bool> entry in hiddenRenderers)
            if (entry.Key != null) entry.Key.forceRenderingOff = entry.Value;
        hiddenRenderers.Clear();
    }

    void OnDisable()
    {
        RestoreOutsideRoom();
        RestorePlayerVisibility();
        if (cameraRig != null)
        {
            cameraRig.ExitDoorCloseup();
            cameraRig.SetStorageIntroLocked(false);
        }
        if (handleCameraAnchor != null) Destroy(handleCameraAnchor.gameObject);
        if (hintCanvas != null) Destroy(hintCanvas);
        if (interactCanvas != null) Destroy(interactCanvas);
        if (interactFont != null) Destroy(interactFont);
        hintCanvas = null;
        hintRoot = null;
        interactCanvas = null;
        interactBubble = null;
    }
}
