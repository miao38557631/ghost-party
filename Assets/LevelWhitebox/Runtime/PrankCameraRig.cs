using UnityEngine;

namespace GhostParty.LevelWhitebox
{
    /// <summary>Reusable map follow, edge turn and prank close-up camera.</summary>
    [RequireComponent(typeof(Camera))]
    [DisallowMultipleComponent]
    public sealed class PrankCameraRig : MonoBehaviour
    {
        const string LeftTurnMarkerName = "Left_Point";
        const string RightTurnMarkerName = "Right_Point";
        const string StorageFloorName = "1_Floor_za";
        const string StorageDoorName = "Door_1_67ce667e";
        const float StorageDoorApproach = 0.75f;
        const float EdgeStart = 0.4f;
        const float DefaultEdgeTurnDuration = 2.4f;

        Camera view;
        Transform player;
        Transform closeupAnchor;
        Transform doorCloseupAnchor;
        Quaternion doorCloseupRotation;
        float doorCloseupSize;
        float doorCloseupSeconds;
        Vector2 doorCloseupOffset;
        Transform mapAnchor;
        Transform leftTurnMarker;
        Transform rightTurnMarker;
        Renderer storageFloor;
        Vector3 storageDoorPosition;
        float storageDoorHalfWidth;
        bool hasStorageDoor;
        WhiteboxCamera settings;
        Quaternion mapRotation;
        Vector3 velocity;
        float leftX;
        float rightX;
        int edgeSide;
        int transitioningSide;
        float edgeTurnElapsed;
        float activeTurnDuration;
        Quaternion edgeTurnFrom;
        bool edgeTurnInitialized;
        bool storageIntroLocked;
        bool storageExitToFront;
        float storageExitReleaseX;
        float storageRoomSide;
        float impactStartedAt = -1f;
        float impactStrength;

        public void Initialize(Transform followedPlayer, WhiteboxCamera cameraSettings, float floorLeft, float floorRight, Transform fixedMapAnchor = null)
        {
            view = GetComponent<Camera>();
            player = followedPlayer;
            mapAnchor = fixedMapAnchor;
            settings = cameraSettings;
            leftX = floorLeft;
            rightX = floorRight;
            leftTurnMarker = FindTurnMarker(LeftTurnMarkerName);
            rightTurnMarker = FindTurnMarker(RightTurnMarkerName);
            Transform storageFloorRoot = FindTurnMarker(StorageFloorName);
            storageFloor = storageFloorRoot != null ? storageFloorRoot.GetComponentInChildren<Renderer>() : null;
            Transform storageDoor = FindTurnMarker(StorageDoorName);
            hasStorageDoor = storageFloor != null && storageDoor != null;
            if (hasStorageDoor)
            {
                storageDoorPosition = storageDoor.position;
                Collider doorCollider = storageDoor.GetComponentInChildren<Collider>();
                storageDoorHalfWidth = doorCollider != null ? doorCollider.bounds.extents.z + 0.4f : 1.7f;
                storageRoomSide = storageFloor.bounds.center.x >= storageDoorPosition.x ? 1f : -1f;
            }
            if (leftTurnMarker != null || rightTurnMarker != null)
            {
                if (leftTurnMarker == null || rightTurnMarker == null ||
                    HorizontalOffset(rightTurnMarker.position, leftTurnMarker.position).sqrMagnitude < 0.01f)
                    Debug.LogWarning("Camera turn needs separate Left_Point and Right_Point markers. Using floor bounds until corrected.", this);
                else
                {
                    HideRuntimeMarker(leftTurnMarker);
                    HideRuntimeMarker(rightTurnMarker);
                    Debug.Log("Camera turn uses Left_Point and Right_Point instead of floor bounds.", this);
                }
            }
            edgeSide = 0;
            edgeTurnInitialized = false;
            storageIntroLocked = false;
            storageExitToFront = false;
            mapRotation = transform.rotation;
            view.orthographic = true;
            view.orthographicSize = 3.8f;
            transform.position = (mapAnchor != null ? mapAnchor.position : player.position) - transform.forward * 19.5f;
        }

        public void SetStorageIntroLocked(bool locked)
        {
            storageIntroLocked = locked;
            if (!locked || player == null || view == null) return;
            storageExitToFront = false;
            edgeSide = -1;
            transitioningSide = -1;
            activeTurnDuration = settings != null && settings.edgeTurnDuration > 0.05f
                ? settings.edgeTurnDuration : DefaultEdgeTurnDuration;
            edgeTurnElapsed = activeTurnDuration;
            edgeTurnInitialized = true;
            transform.rotation = Quaternion.Euler(0f, -(settings != null ? settings.leftTurnDegrees : 30f), 0f) * mapRotation;
            edgeTurnFrom = transform.rotation;
            transform.position = player.position - transform.forward * 19.5f;
            velocity = Vector3.zero;
        }

        public void BeginStorageExit(float doorX, float roomSide)
        {
            storageIntroLocked = false;
            storageExitToFront = true;
            storageRoomSide = roomSide >= 0f ? 1f : -1f;
            // Stay on the front view until safely past the nearby right-side marker.
            storageExitReleaseX = doorX - storageRoomSide * StorageDoorApproach;
        }

        Transform FindTurnMarker(string markerName)
        {
            foreach (GameObject root in gameObject.scene.GetRootGameObjects())
                foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
                    if (child.name == markerName) return child;
            return null;
        }

        static Vector2 HorizontalOffset(Vector3 a, Vector3 b)
        {
            return new Vector2(a.x - b.x, a.z - b.z);
        }

        static void HideRuntimeMarker(Transform marker)
        {
            foreach (Renderer renderer in marker.GetComponentsInChildren<Renderer>(true)) renderer.enabled = false;
            foreach (Collider collider in marker.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
        }

        public void EnterCloseup(Transform anchor)
        {
            closeupAnchor = anchor;
            velocity = Vector3.zero;
        }

        public void ExitCloseup()
        {
            closeupAnchor = null;
            velocity = Vector3.zero;
        }

        public void EnterDoorCloseup(Transform anchor, float size, float transitionSeconds,
            float yawDegrees, Vector2 screenOffset)
        {
            if (anchor == null) return;
            doorCloseupAnchor = anchor;
            Quaternion roomRotation = storageIntroLocked
                ? Quaternion.Euler(0f, -(settings != null ? settings.leftTurnDegrees : 30f), 0f) * mapRotation
                : transform.rotation;
            doorCloseupRotation = Quaternion.AngleAxis(yawDegrees, Vector3.up) * roomRotation;
            doorCloseupSize = Mathf.Max(0.2f, size);
            doorCloseupSeconds = Mathf.Max(0.05f, transitionSeconds);
            doorCloseupOffset = screenOffset;
            velocity = Vector3.zero;
        }

        public void ExitDoorCloseup()
        {
            doorCloseupAnchor = null;
            velocity = Vector3.zero;
        }

        public void PulseImpact(float strength)
        {
            impactStartedAt = Time.time;
            impactStrength = strength;
        }

        void LateUpdate()
        {
            if (player == null || view == null) return;
            bool inStorageRoom = IsInStorageRoom(player.position);
            bool nearStorageDoor = IsNearStorageDoor(player.position);
            if (inStorageRoom) storageExitToFront = false;
            if (storageExitToFront && storageRoomSide * (player.position.x - storageExitReleaseX) <= 0f)
                storageExitToFront = false;
            Vector3 targetPosition;
            Quaternion targetRotation;
            float targetSize;
            float speed;
            if (doorCloseupAnchor != null)
            {
                targetRotation = doorCloseupRotation;
                targetPosition = doorCloseupAnchor.position - targetRotation * Vector3.forward * 19.5f
                    + targetRotation * new Vector3(doorCloseupOffset.x, doorCloseupOffset.y, 0f);
                targetSize = doorCloseupSize;
                speed = 4f / doorCloseupSeconds;
            }
            else if (closeupAnchor != null)
            {
                Vector3 focus = closeupAnchor.position + new Vector3(0.85f, -0.75f, 0f);
                targetPosition = focus + new Vector3(5f, 4.2f, -5.2f);
                targetRotation = Quaternion.LookRotation(focus - targetPosition, Vector3.up);
                targetSize = 2.9f;
                speed = 8f;
            }
            else if (storageIntroLocked || inStorageRoom)
            {
                edgeSide = -1;
                targetRotation = Quaternion.Euler(0f, -(settings != null ? settings.leftTurnDegrees : 30f), 0f) * mapRotation;
                targetPosition = player.position - targetRotation * Vector3.forward * 19.5f;
                targetSize = 3.8f;
                speed = 3.5f;
            }
            else if (storageExitToFront || nearStorageDoor)
            {
                edgeSide = 0;
                targetRotation = mapRotation;
                targetPosition = player.position - targetRotation * Vector3.forward * 19.5f;
                targetSize = 3.8f;
                speed = 3.5f;
            }
            else if (mapAnchor != null)
            {
                targetRotation = mapRotation;
                targetPosition = mapAnchor.position - mapRotation * Vector3.forward * 19.5f;
                targetSize = 3.8f;
                speed = 3.5f;
            }
            else
            {
                float halfWidth = Mathf.Max(0.01f, (rightX - leftX) * 0.5f);
                float middle = (leftX + rightX) * 0.5f;
                float leftTrigger = middle - halfWidth * EdgeStart;
                float rightTrigger = middle + halfWidth * EdgeStart;
                float playerAlong = player.position.x;
                if (leftTurnMarker != null && rightTurnMarker != null)
                {
                    Vector2 markerAxis = HorizontalOffset(rightTurnMarker.position, leftTurnMarker.position);
                    float markerDistance = markerAxis.magnitude;
                    if (markerDistance > 0.1f)
                    {
                        playerAlong = Vector2.Dot(HorizontalOffset(player.position, leftTurnMarker.position),
                                                   markerAxis / markerDistance);
                        leftTrigger = 0f;
                        rightTrigger = markerDistance;
                    }
                }
                float hysteresis = Mathf.Min(Mathf.Max(0.3f, halfWidth * 0.04f),
                                              (rightTrigger - leftTrigger) * 0.3f);
                if (edgeSide < 0 && playerAlong > leftTrigger + hysteresis) edgeSide = 0;
                if (edgeSide > 0 && playerAlong < rightTrigger - hysteresis) edgeSide = 0;
                if (edgeSide == 0)
                {
                    if (playerAlong <= leftTrigger) edgeSide = -1;
                    else if (playerAlong >= rightTrigger) edgeSide = 1;
                }
                float degrees = settings == null ? 30f : edgeSide < 0f ? settings.leftTurnDegrees : settings.rightTurnDegrees;
                targetRotation = Quaternion.Euler(0f, edgeSide * degrees, 0f) * mapRotation;
                targetPosition = player.position - targetRotation * Vector3.forward * 19.5f;
                targetSize = 3.8f;
                speed = 3.5f;
            }
            float blend = 1f - Mathf.Exp(-speed * Time.deltaTime);
            if (closeupAnchor == null && doorCloseupAnchor == null && mapAnchor == null)
            {
                float duration = settings != null && settings.edgeTurnDuration > 0.05f
                    ? settings.edgeTurnDuration : DefaultEdgeTurnDuration;
                if (!edgeTurnInitialized || transitioningSide != edgeSide)
                {
                    edgeTurnFrom = transform.rotation;
                    edgeTurnElapsed = 0f;
                    activeTurnDuration = duration;
                    transitioningSide = edgeSide;
                    edgeTurnInitialized = true;
                }
                else if (!Mathf.Approximately(duration, activeTurnDuration))
                {
                    edgeTurnElapsed *= duration / activeTurnDuration;
                    activeTurnDuration = duration;
                }
                edgeTurnElapsed = Mathf.Min(duration, edgeTurnElapsed + Time.deltaTime);
                float progress = edgeTurnElapsed / duration;
                float eased = progress * progress * (3f - 2f * progress);
                transform.rotation = Quaternion.Slerp(edgeTurnFrom, targetRotation, eased);
                targetPosition = player.position - transform.forward * 19.5f;
            }
            else
            {
                edgeTurnInitialized = false;
                transform.rotation = Quaternion.Slerp(transform.rotation, targetRotation, blend);
            }
            float positionSmoothTime = doorCloseupAnchor != null
                ? Mathf.Max(0.04f, doorCloseupSeconds * 0.3f) : closeupAnchor != null ? 0.12f : 0.18f;
            Vector3 position = Vector3.SmoothDamp(transform.position, targetPosition, ref velocity, positionSmoothTime);
            float impact = impactStartedAt < 0f ? 0f : Mathf.Clamp01(1f - (Time.time - impactStartedAt) / 0.28f);
            position += transform.right * (Mathf.Sin(impact * 12f) * 0.09f * impactStrength * impact);
            transform.position = position;
            view.orthographicSize = Mathf.Lerp(view.orthographicSize, targetSize, blend)
                - impact * 0.18f * impactStrength;
        }

        bool IsInStorageRoom(Vector3 point)
        {
            if (!hasStorageDoor || storageRoomSide * (point.x - storageDoorPosition.x) < 0f) return false;
            Bounds bounds = storageFloor.bounds;
            bool onStorageFloor = point.x >= bounds.min.x - 0.15f && point.x <= bounds.max.x + 0.15f &&
                                  point.z >= bounds.min.z - 0.15f && point.z <= bounds.max.z + 0.15f;
            bool throughDoor = storageRoomSide * (point.x - storageDoorPosition.x) <= 1.2f &&
                               Mathf.Abs(point.z - storageDoorPosition.z) <= storageDoorHalfWidth;
            return onStorageFloor || throughDoor;
        }

        bool IsNearStorageDoor(Vector3 point)
        {
            if (!hasStorageDoor) return false;
            float distanceFromDoor = storageRoomSide * (point.x - storageDoorPosition.x);
            return distanceFromDoor >= -StorageDoorApproach && distanceFromDoor < 0f &&
                   Mathf.Abs(point.z - storageDoorPosition.z) <= storageDoorHalfWidth;
        }
    }
}
