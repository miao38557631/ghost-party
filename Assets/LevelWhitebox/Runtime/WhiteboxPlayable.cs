using UnityEngine;
using UnityEngine.SceneManagement;

namespace GhostParty.LevelWhitebox
{
    /// <summary>Shared ghost, floor links and the Level01 curtain prank.</summary>
    public sealed class WhiteboxPlayable : MonoBehaviour
    {
        const string FirstFloor = "Assets/LevelWhitebox/Scenes/Level01_FirstFloor.unity";
        const string SecondFloor = "Assets/LevelWhitebox/Scenes/Level02_SecondFloor.unity";
        const float InteractionRange = 1.35f;
        // Spawn offset from the Level01 curtain: in front of it, slightly to the right.
        // Horizontal distance ~2.06 m so the player starts with some breathing room.
        static readonly Vector3 CurtainSpawnOffset = new Vector3(1.9f, 0f, -0.8f);

        static bool arriveAtStair;
        [SerializeField] Transform player;
        [SerializeField] Transform stair;
        [SerializeField] Transform curtainSpot;
        [SerializeField] LevelCurtainEncounter curtainPrank;
        [SerializeField] Camera followCamera;
        [SerializeField] Transform floorBoundsSource;
        [Header("Wall Transparency - Level 01")]
        [Tooltip("Master switch for the two selected first-floor walls.")]
        [SerializeField] bool enableWallTransparency = false;
        [Header("1_Wal_02 (2)")]
        [SerializeField] bool fadeWall02Copy = true;
        [Tooltip("Constant transparency: 0 opaque, 1 invisible.")]
        [InspectorName("透明度（1=完全透明）")]
        [SerializeField, Range(0f, 1f)] float wall02CopyTransparency = 0.5f;
        [Header("1_Wal_za")]
        [SerializeField] bool fadeWallZa = true;
        [Tooltip("Constant transparency: 0 opaque, 1 invisible.")]
        [InspectorName("透明度（1=完全透明）")]
        [SerializeField, Range(0f, 1f)] float wallZaTransparency = 0.5f;
        [Header("Coffin opening")]
        [SerializeField, Range(0.08f, 0.49f)] float coffinBeatTolerance = 0.34f;
        [SerializeField, Tooltip("Optional sound for each successful coffin click. Leave empty for silence.")]
        AudioClip coffinKnockSound;
        [SerializeField, Range(0f, 1f)] float coffinKnockVolume = 0.8f;
        [SerializeField, Range(0f, 1.5f)] float coffinCameraImpactStrength = 0.75f;
        [Header("Storage door handle closeup")]
        [Tooltip("Orthographic camera size during the handle closeup. Smaller means closer.")]
        [SerializeField, Min(0.2f)] float doorCloseupSize = 1.35f;
        [Tooltip("Time used to move and zoom into the handle.")]
        [SerializeField, Min(0.05f)] float doorCloseupSeconds = 0.42f;
        [Tooltip("Extra horizontal camera rotation in degrees while examining the handle.")]
        [SerializeField, Range(-90f, 90f)] float doorCloseupYawDegrees = -15f;
        [Tooltip("Camera-right and camera-up offset in world units. Positive X leaves room for the hint on the right.")]
        [SerializeField] Vector2 doorCloseupCameraOffset = new Vector2(0.2f, 0f);
        [Tooltip("Offset of the E/A prompt from the handle, in screen pixels.")]
        [SerializeField] Vector2 doorInteractPromptOffset = new Vector2(15f, 55f);
        [Tooltip("Hint position relative to the handle, in screen pixels.")]
        [SerializeField] Vector2 doorHandleUiOffset = new Vector2(165f, 20f);
        [Tooltip("Handle axle across its image: 0 is left edge, 1 is right edge.")]
        [SerializeField, Range(0f, 1f)] float doorHandlePivotFraction = 0.2f;
        [SerializeField, Range(-180f, 180f)] float doorHandleTurnDegrees = -90f;
        [Tooltip("Mouse drag distance diagonally down-left to finish turning the handle.")]
        [SerializeField, Min(20f)] float doorHandleDragPixels = 120f;
        [SerializeField, Min(0.15f)] float doorHandleGamepadHoldSeconds = 0.85f;
        [Tooltip("Allowed beat timing error for finishing the handle push, in beats.")]
        [SerializeField, Range(0.08f, 0.49f)] float doorHandleBeatTolerance = 0.34f;
        WhiteboxCamera cameraSettings;
        float floorLeftX;
        float floorRightX;
        bool secondFloor;
        bool resumeTutorialCurtain;
        CoffinOpeningSequence coffinOpening;
        StorageRoomIntro storageRoom;

        // Both the prompt and E/A resolve this same target, including stair priority.
        public Transform CurrentInteractionTarget
        {
            get
            {
                if (!isActiveAndEnabled || player == null || GhostInput.Suspended ||
                    (coffinOpening != null && coffinOpening.BlocksPlayer) ||
                    (curtainPrank != null && curtainPrank.IsActive)) return null;
                if (storageRoom != null && storageRoom.IsLocked)
                    return storageRoom.CanInteract(player) ? storageRoom.Door : null;
                if (Near(stair)) return stair;
                if (!secondFloor && curtainPrank != null && curtainPrank.CanStart && Near(curtainSpot)) return curtainSpot;
                return null;
            }
        }

        public bool IsCurrentPossessionTarget(LevelCurtainEncounter encounter)
        {
            return curtainSpot != null && encounter != null && encounter == curtainPrank && CurrentInteractionTarget == curtainSpot;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void RegisterSceneLoads()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.path != FirstFloor && scene.path != SecondFloor) return;
            if (FindObjectOfType<WhiteboxPlayable>() != null) return;
            new GameObject("WhiteboxPlayable_Runtime").AddComponent<WhiteboxPlayable>();
        }

        void Awake()
        {
            secondFloor = SceneManager.GetActiveScene().path == SecondFloor;
            if (!secondFloor) StorageRoomIntro.PrepareFloor();
            bool enteredFromStair = arriveAtStair;
            var stairObject = GameObject.Find("stair");
            if (stair == null) stair = stairObject != null ? stairObject.transform : null;
            var curtainObject = !secondFloor ? GameObject.Find("Curtain") : null;
            if (curtainSpot == null) curtainSpot = curtainObject != null ? curtainObject.transform : null;
            if (curtainPrank == null) curtainPrank = curtainObject != null ? curtainObject.GetComponent<LevelCurtainEncounter>() : null;

            Vector3 spawn;
            if (!secondFloor && !arriveAtStair && curtainSpot != null)
                spawn = curtainSpot.position + CurtainSpawnOffset;
            else if (stair != null)
                spawn = stair.position + new Vector3(0f, 0f, 1.25f);
            else
                spawn = Vector3.zero;
            spawn.y = 0.38f;
            if (player == null) player = GhostPlayerAvatar.Create(spawn);
            if (player == null) { enabled = false; return; }
            // Only floor transitions deliberately relocate; ordinary Play respects the saved scene instance.
            if (arriveAtStair) GhostPlayerAvatar.Teleport(player, spawn);
            arriveAtStair = false;

            resumeTutorialCurtain = !secondFloor && GhostPartyTutorial.ApplyFirstFloorHandoff();
            bool openingInStorageRoom = !secondFloor && !enteredFromStair && !resumeTutorialCurtain;
            if (openingInStorageRoom)
            {
                coffinOpening = GetComponent<CoffinOpeningSequence>();
                if (coffinOpening == null) coffinOpening = gameObject.AddComponent<CoffinOpeningSequence>();
                coffinOpening.Configure(coffinBeatTolerance, coffinKnockSound,
                    coffinKnockVolume, coffinCameraImpactStrength);
                if (!coffinOpening.Begin(player)) coffinOpening = null;
            }
            if (followCamera == null) followCamera = Camera.main;
            if (followCamera == null)
            {
                Debug.LogError("Whitebox floor has no MainCamera.");
                return;
            }
            cameraSettings = followCamera.GetComponent<WhiteboxCamera>();
            if (cameraSettings != null) cameraSettings.enabled = false;
            FindFloorHorizontalBounds();
            var rig = followCamera.GetComponent<PrankCameraRig>();
            if (rig == null) rig = followCamera.gameObject.AddComponent<PrankCameraRig>();
            rig.Initialize(player, cameraSettings, floorLeftX, floorRightX);
            if (openingInStorageRoom)
            {
                storageRoom = GetComponent<StorageRoomIntro>();
                if (storageRoom == null) storageRoom = gameObject.AddComponent<StorageRoomIntro>();
                storageRoom.ConfigureDoorInteraction(doorCloseupSize, doorCloseupSeconds,
                    doorCloseupYawDegrees, doorCloseupCameraOffset, doorInteractPromptOffset,
                    doorHandleUiOffset, doorHandlePivotFraction,
                    doorHandleTurnDegrees, doorHandleDragPixels, doorHandleGamepadHoldSeconds,
                    doorHandleBeatTolerance);
                if (!storageRoom.Begin(player, rig)) storageRoom = null;
            }
            if (enableWallTransparency && !secondFloor)
            {
                if (fadeWall02Copy)
                    EnablePaintedWallTransparency("1_Wal_02 (2)", wall02CopyTransparency);
                if (fadeWallZa)
                    EnablePaintedWallTransparency("1_Wal_za", wallZaTransparency);
            }
            Debug.Log("Whitebox playable ready on " + (secondFloor ? "Level02" : "Level01") +
                      ", spawned at " + player.position);
        }

        void EnablePaintedWallTransparency(string wallName, float transparency)
        {
            GameObject paintedWall = GameObject.Find(wallName);
            if (paintedWall == null)
            {
                Debug.LogWarning("Wall transparency target not found: " + wallName, this);
                return;
            }
            GhostWallCutout cutout = paintedWall.GetComponent<GhostWallCutout>();
            if (cutout == null) cutout = paintedWall.AddComponent<GhostWallCutout>();
            cutout.ConfigureWallOnly(transparency);
            cutout.enabled = true;
            cutout.Initialize(player, true);
        }

        void Update()
        {
            if (player == null || GhostInput.Suspended) return;
            if (coffinOpening != null && coffinOpening.BlocksPlayer)
            {
                GhostPlayerAvatar.SetMovement(player, Vector3.zero);
                return;
            }
            if (resumeTutorialCurtain)
            {
                resumeTutorialCurtain = false;
                if (curtainSpot != null && curtainPrank != null && curtainPrank.CanStart)
                {
                    GhostPlayerAvatar.Teleport(player, curtainSpot.position + CurtainSpawnOffset);
                    curtainPrank.TryStart(true);
                    return;
                }
            }
            if (curtainPrank != null && curtainPrank.IsActive)
            {
                GhostPlayerAvatar.SetMovement(player, Vector3.zero);
                return;
            }
            if (storageRoom != null && storageRoom.BlocksPlayer)
            {
                GhostPlayerAvatar.SetMovement(player, Vector3.zero);
                return;
            }
            Vector3 input = GhostPlayerAvatar.ReadGroundInput();
            Vector3 movement = CameraRelativeGroundMovement(input);
            GhostPlayerMotor motor = player.GetComponent<GhostPlayerMotor>();
            if (storageRoom != null && storageRoom.IsLocked)
                movement = storageRoom.ConstrainMovement(movement, motor != null ? motor.MoveSpeed : 4.5f, Time.deltaTime);
            if (motor != null)
                motor.SetFlightInput(GhostInput.Key(KeyCode.Space),
                    GhostInput.Key(KeyCode.LeftShift) || GhostInput.Key(KeyCode.RightShift), Time.deltaTime);
            GhostPlayerAvatar.Move(player, movement, Time.deltaTime);

            if (!GhostInput.InteractPressed) return;
            Transform target = CurrentInteractionTarget;
            if (target == null) return;
            if (storageRoom != null && target == storageRoom.Door)
                storageRoom.Open(player);
            else if (target == stair)
            {
                arriveAtStair = true;
                SceneManager.LoadScene(secondFloor ? FirstFloor : SecondFloor);
            }
            else if (target == curtainSpot)
                curtainPrank.TryStart();
        }

        Vector3 CameraRelativeGroundMovement(Vector3 input)
        {
            if (followCamera == null || input.sqrMagnitude == 0f) return input;
            Transform view = followCamera.transform;
            Vector3 right = Vector3.ProjectOnPlane(view.right, Vector3.up).normalized;
            Vector3 forward = Vector3.ProjectOnPlane(view.forward, Vector3.up).normalized;
            return Vector3.ClampMagnitude(right * input.x + forward * input.z, 1f);
        }

        void FindFloorHorizontalBounds()
        {
            // The floor source comes from GhostFloorSurface (inspector references, then markers, then the
            // legacy generated/imported names), so splitting the model into floor and wall objects needs no
            // code change here. Walls are not part of that source and never widen the camera turn range.
            var floorSources = GhostFloorSurface.ResolveRoots(SceneManager.GetActiveScene(), null);
            GameObject source = floorBoundsSource != null && floorBoundsSource.gameObject.activeInHierarchy
                ? floorBoundsSource.gameObject
                : floorSources.Count > 0 ? floorSources[0].gameObject : null;
            var renderers = source != null ? source.GetComponentsInChildren<Renderer>() : null;
            if (renderers == null || renderers.Length == 0)
            {
                Debug.LogWarning("Camera turn bounds have no active floor renderer; using a temporary range around the player.");
                floorLeftX = player.position.x - 1f;
                floorRightX = player.position.x + 1f;
                return;
            }
            Bounds bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);
            floorLeftX = bounds.min.x;
            floorRightX = bounds.max.x;
        }

        bool Near(Transform marker)
        {
            if (marker == null || !marker.gameObject.activeInHierarchy || player == null) return false;
            Vector2 a = new Vector2(player.position.x, player.position.z);
            Vector2 b = new Vector2(marker.position.x, marker.position.z);
            return Vector2.Distance(a, b) <= InteractionRange;
        }

        void OnGUI()
        {
            if (player == null) return;
            if (coffinOpening != null && coffinOpening.BlocksPlayer) return;
            if (curtainPrank != null && curtainPrank.IsActive) return;
            if (storageRoom != null && storageRoom.BlocksPlayer) return;
            bool gamepad = GhostInput.UsingGamepad;
            string action = gamepad ? "A" : "E";
            string prompt = (secondFloor ? GhostLanguage.Text("二楼", "2F") : GhostLanguage.Text("一楼", "1F"))
                + (gamepad ? GhostLanguage.Text("  |  左摇杆移动", "  |  Left stick: move") : GhostLanguage.Text("  |  WASD 移动", "  |  WASD: move"));
            if (CurrentInteractionTarget == stair && stair != null)
                prompt += "  |  " + action + (secondFloor ? GhostLanguage.Text("：下楼", ": go downstairs") : GhostLanguage.Text("：上楼", ": go upstairs"));
            var style = new GUIStyle(GUI.skin.box)
            {
                fontSize = 16,
                alignment = TextAnchor.MiddleCenter
            };
            GUI.Box(new Rect(12, 12, 460, 38), prompt, style);
        }

    }
}
