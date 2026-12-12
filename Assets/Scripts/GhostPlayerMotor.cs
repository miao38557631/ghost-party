using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Floating 2.5D player motor. The ghost passes through scene props and walls,
/// while marked floors and GhostAirWall barriers remain solid.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(CharacterController))]
public sealed class GhostPlayerMotor : MonoBehaviour
{
    [Header("Movement")]
    [SerializeField, Min(0f)] float moveSpeed = 4.5f;
    [Tooltip("Extra walking distance beyond the marked floor's horizontal bounds, in world units.")]
    [SerializeField, Min(0f)] float walkBoundaryPadding = 10f;

    [Header("Floating floor follow")]
    [Tooltip("Player root height above the floor. Raise this to make the ghost float higher; also gives the controller more clearance over stair edges.")]
    [SerializeField, Min(0f)] float hoverHeight = 0.9f;
    [Tooltip("How far above the root the downward floor probe starts. Must clear the highest nearby ledge the ghost may leave.")]
    [SerializeField, Min(0.2f)] float probeAbove = 2.5f;
    [SerializeField, Min(0.5f)] float probeDepth = 6f;
    [Tooltip("Highest surface the ghost rises onto, relative to the root. Anything higher is treated as a wall instead of a floor.")]
    [SerializeField, Min(0f)] float maxStepUp = 2.2f;
    [SerializeField, Range(0.1f, 1f)] float minFloorNormalY = 0.7f;
    [Tooltip("Seconds used to ease into a new floor height. Increase for a softer rise and descent on stairs.")]
    [SerializeField, Min(0.02f)] float followSmoothTime = 0.12f;
    [Tooltip("Maximum speed when following floor height, in world units per second.")]
    [SerializeField, Min(0f)] float maxVerticalSpeed = 5f;
    [Tooltip("Height error beyond this (e.g. after a teleport) snaps instead of gliding.")]
    [SerializeField, Min(0f)] float snapDistance = 2.5f;
    [Tooltip("Optional floor roots. Empty: uses GhostFloorSurface markers, then the legacy generated/imported root names.")]
    [SerializeField] Transform[] floorRoots = null;

    [Header("Creative flight")]
    [Tooltip("World-space height of this scene's hight marker is the flight ceiling. Automatically found by name when unassigned.")]
    [SerializeField] Transform flightCeiling;
    [Tooltip("Distance moved instantly when a short press is released.")]
    [SerializeField, Min(0.05f)] float flightTapStep = 0.65f;
    [Tooltip("Continuous flight speed while a key is held, in world units per second.")]
    [SerializeField, Min(0.1f)] float flightHoldSpeed = 3.2f;
    [SerializeField, Min(0f)] float flightHoldDelay = 0.16f;

    CharacterController controller;
    readonly HashSet<Collider> floorColliders = new HashSet<Collider>();
    readonly HashSet<Collider> ignoredColliders = new HashSet<Collider>();
    readonly RaycastHit[] probeHits = new RaycastHit[24];
    const float CollisionRefreshInterval = 0.25f;
    float nextCollisionRefresh;
    float verticalVelocity;
    float nextScanAt;
    float nextCeilingScanAt;
    bool hasFloor;
    bool hasWalkBounds;
    Bounds walkBounds;
    float surfaceHeight;
    float flightTargetY;
    float flightHeldTime;
    int lastFlightInputFrame = -1;
    int flightInputDirection;
    bool flightActive;
    bool continuousFlight;
    bool warnedMissingCeiling;

    public float MoveSpeed { get { return moveSpeed; } }
    public CharacterController Controller { get { if (controller == null) controller = GetComponent<CharacterController>(); return controller; } }
    /// <summary>True when a floor root with probe colliders was found in the current scene.</summary>
    public bool HasFloor { get { return hasFloor; } }
    /// <summary>Last floor surface height sampled under the root.</summary>
    public float FloorSurfaceHeight { get { return surfaceHeight; } }
    public float HoverHeight { get { return hoverHeight; } }
    public int FloorColliderCount { get { return floorColliders.Count; } }
    public float MaxStepUp { get { return maxStepUp; } }

    void Awake()
    {
        if (controller == null) controller = GetComponent<CharacterController>();
    }

    void Start()
    {
        // One scan per scene load; a failed scan (floor streamed in later) is retried lazily.
        if (ScanFloor()) SnapToFloor();
        else nextScanAt = Time.time + 1f;
        ResolveFlightCeiling();
        RefreshCollisionPairs();
    }

    void OnDisable()
    {
        if (controller == null) return;
        foreach (Collider collider in ignoredColliders)
            if (collider != null) Physics.IgnoreCollision(controller, collider, false);
        ignoredColliders.Clear();
        nextCollisionRefresh = 0f;
    }

    public CollisionFlags Move(Vector3 direction, float deltaTime)
    {
        direction.y = 0f;
        CollisionFlags flags = Sweep(Vector3.ClampMagnitude(direction, 1f) * moveSpeed * Mathf.Max(0f, deltaTime));
        FollowFloor(deltaTime);
        return flags;
    }

    public CollisionFlags MoveDisplacement(Vector3 displacement)
    {
        displacement.y = 0f; // The root never falls under gravity; only the floor follow may change its height.
        CollisionFlags flags = Sweep(displacement);
        FollowFloor(Time.deltaTime);
        return flags;
    }

    /// <summary>A short press steps on release; a held key moves continuously after the delay.</summary>
    public void SetFlightInput(bool ascend, bool descend, float deltaTime)
    {
        if (lastFlightInputFrame != Time.frameCount - 1)
        {
            flightInputDirection = 0;
            flightHeldTime = 0f;
            continuousFlight = false;
        }
        lastFlightInputFrame = Time.frameCount;
        int direction = ascend == descend ? 0 : ascend ? 1 : -1;
        if (direction != flightInputDirection)
        {
            if (flightInputDirection != 0 && !continuousFlight)
                ApplyFlightTap(flightInputDirection);
            flightHeldTime = 0f;
            continuousFlight = false;
        }
        flightInputDirection = direction;
        if (direction == 0) return;

        float previousHeldTime = flightHeldTime;
        flightHeldTime += Mathf.Max(0f, deltaTime);
        if (flightHeldTime < flightHoldDelay) return;
        continuousFlight = true;
        float movingTime = flightHeldTime - Mathf.Max(previousHeldTime, flightHoldDelay);
        SetFlightTarget(direction, flightHoldSpeed * movingTime);
    }

    void ApplyFlightTap(int direction)
    {
        if (!TryGetFlightLimits(direction, out float minimum, out float maximum)) return;
        float target = Mathf.Clamp(transform.position.y + direction * flightTapStep, minimum, maximum);
        verticalVelocity = 0f;
        MoveVertical(target - transform.position.y);
        flightTargetY = transform.position.y;
        flightActive = flightTargetY > minimum + 0.02f;
    }

    void SetFlightTarget(int direction, float distance)
    {
        if (!TryGetFlightLimits(direction, out float minimum, out float maximum)) return;
        flightTargetY = Mathf.Clamp(transform.position.y + direction * distance, minimum, maximum);
        flightActive = flightTargetY > minimum + 0.001f || transform.position.y > minimum + 0.02f;
    }

    bool TryGetFlightLimits(int direction, out float minimum, out float maximum)
    {
        minimum = hasFloor ? surfaceHeight + hoverHeight : transform.position.y;
        if (flightCeiling == null) ResolveFlightCeiling();
        if (flightCeiling == null && direction > 0)
        {
            if (!warnedMissingCeiling)
            {
                Debug.LogWarning("Flight needs a scene object named hight to set its maximum height.", this);
                warnedMissingCeiling = true;
            }
            maximum = minimum;
            return false;
        }
        maximum = flightCeiling == null ? Mathf.Max(minimum, transform.position.y)
            : Mathf.Max(minimum, flightCeiling.position.y);
        return true;
    }

    /// <summary>Explicit scene arrival/return only. Ordinary movement must always use Move.</summary>
    public void Teleport(Vector3 destination)
    {
        flightActive = false;
        flightTargetY = destination.y;
        bool wasEnabled = Controller.enabled;
        Controller.enabled = false;
        transform.position = destination;
        Controller.enabled = wasEnabled;
        verticalVelocity = 0f;
        Physics.SyncTransforms();
        SnapToFloor();
        RefreshCollisionPairs();
    }

    /// <summary>Place an authored opening pose exactly, then keep that height above the local floor during movement.</summary>
    public void TeleportMatchingFloorHeight(Vector3 destination)
    {
        if (floorColliders.Count == 0) ScanFloor();
        if (TryProbeSurface(destination, out float floor))
            hoverHeight = Mathf.Max(0.01f, destination.y - floor);
        Teleport(destination);
    }

    /// <summary>Instantly places the root at hover height over the floor beneath it. No-op when no floor is under it.</summary>
    public bool SnapToFloor()
    {
        float surface;
        if (!TryProbeSurface(transform.position, out surface)) return false;
        surfaceHeight = surface;
        SetRootHeight(surface + hoverHeight);
        flightActive = false;
        flightTargetY = surface + hoverHeight;
        return true;
    }

    void ResolveFlightCeiling()
    {
        if (flightCeiling != null || Time.time < nextCeilingScanAt) return;
        nextCeilingScanAt = Time.time + 1f;
        foreach (GameObject root in gameObject.scene.GetRootGameObjects())
            foreach (Transform candidate in root.GetComponentsInChildren<Transform>(true))
                if (string.Equals(candidate.name, "hight", StringComparison.OrdinalIgnoreCase))
                {
                    flightCeiling = candidate;
                    warnedMissingCeiling = false;
                    // The cube is a height marker, so keep it visible in the editor but not during play.
                    foreach (Renderer renderer in candidate.GetComponentsInChildren<Renderer>(true))
                        renderer.enabled = false;
                    foreach (Collider collider in candidate.GetComponentsInChildren<Collider>(true))
                        collider.enabled = false;
                    return;
                }
    }

    /// <summary>Floor surface under an arbitrary point, using the same probe and filters as the follow.</summary>
    public bool TryGetSurfaceAt(Vector3 worldPosition, out float surface)
    {
        return TryProbeSurface(worldPosition, out surface);
    }

    CollisionFlags Sweep(Vector3 displacement)
    {
        if (!isActiveAndEnabled || !Controller.enabled) return CollisionFlags.None;
        if (Time.time >= nextCollisionRefresh) RefreshCollisionPairs();
        // Bounded sweeps handle long frames and thin marked air walls; CharacterController handles sliding.
        int steps = Mathf.Max(1, Mathf.CeilToInt(displacement.magnitude / 0.2f));
        Vector3 step = displacement / steps;
        CollisionFlags flags = CollisionFlags.None;
        for (int i = 0; i < steps; i++)
        {
            Vector3 allowedStep = step;
            if (hasWalkBounds)
            {
                Vector3 position = transform.position;
                allowedStep.x = ClampWalkStep(position.x, step.x,
                    walkBounds.min.x - walkBoundaryPadding, walkBounds.max.x + walkBoundaryPadding);
                allowedStep.z = ClampWalkStep(position.z, step.z,
                    walkBounds.min.z - walkBoundaryPadding, walkBounds.max.z + walkBoundaryPadding);
            }
            flags |= Controller.Move(allowedStep);
        }
        return flags;
    }

    static float ClampWalkStep(float position, float step, float minimum, float maximum)
    {
        // A teleport may start outside the bounds; let the player walk back in without snapping.
        if (position < minimum) return Mathf.Max(0f, step);
        if (position > maximum) return Mathf.Min(0f, step);
        return Mathf.Clamp(position + step, minimum, maximum) - position;
    }

    void FollowFloor(float deltaTime)
    {
        if (!hasFloor)
        {
            if (Time.time >= nextScanAt && ScanFloor()) nextScanAt = Time.time;
            return;
        }
        if (deltaTime <= 0f) return;
        float surface;
        Vector3 probePosition = transform.position;
        if (flightActive || transform.position.y > surfaceHeight + hoverHeight + 0.02f)
            probePosition.y = surfaceHeight + hoverHeight;
        if (!TryProbeSurface(probePosition, out surface)) return;
        surfaceHeight = surface;

        float minimum = surface + hoverHeight;
        if (!flightActive) flightTargetY = minimum;
        else
        {
            float maximum = flightCeiling == null ? minimum : Mathf.Max(minimum, flightCeiling.position.y);
            flightTargetY = Mathf.Clamp(flightTargetY, minimum, maximum);
            if (flightTargetY <= minimum + 0.001f && transform.position.y <= minimum + 0.02f)
                flightActive = false;
        }
        float target = flightActive ? flightTargetY : minimum;
        float current = transform.position.y;
        if (!flightActive && Mathf.Abs(target - current) > snapDistance) { SetRootHeight(target); return; }
        float next = flightActive
            ? Mathf.MoveTowards(current, target, flightHoldSpeed * deltaTime)
            : Mathf.SmoothDamp(current, target, ref verticalVelocity, followSmoothTime, maxVerticalSpeed, deltaTime);
        MoveVertical(next - current);
    }

    void MoveVertical(float delta)
    {
        if (Mathf.Abs(delta) < 1e-5f) return;
        if (!isActiveAndEnabled || !Controller.enabled) return;
        Controller.Move(new Vector3(0f, delta, 0f));
    }

    void SetRootHeight(float y)
    {
        Vector3 position = transform.position;
        position.y = y;
        bool wasEnabled = Controller.enabled;
        Controller.enabled = false;
        transform.position = position;
        Controller.enabled = wasEnabled;
        verticalVelocity = 0f;
        Physics.SyncTransforms();
        RefreshCollisionPairs();
    }

    void RefreshCollisionPairs()
    {
        if (!isActiveAndEnabled || !Controller.enabled) return;
        nextCollisionRefresh = Time.time + CollisionRefreshInterval;
        // Pair-specific ignores leave NPC, prop and floor physics unchanged.
        // Reapply after controller re-enabling (Teleport/SetRootHeight reset ignore pairs).
        Collider[] sceneColliders = FindObjectsOfType<Collider>();
        for (int i = 0; i < sceneColliders.Length; i++)
        {
            Collider other = sceneColliders[i];
            if (other == null || other == controller || other.transform.IsChildOf(transform)) continue;
            bool solid = floorColliders.Contains(other) || other.GetComponentInParent<GhostAirWall>() != null;
            if (solid)
            {
                if (ignoredColliders.Remove(other)) Physics.IgnoreCollision(controller, other, false);
            }
            else
            {
                Physics.IgnoreCollision(controller, other, true);
                ignoredColliders.Add(other);
            }
        }
        ignoredColliders.RemoveWhere(collider => collider == null);
    }

    bool TryProbeSurface(Vector3 rootPosition, out float surface)
    {
        surface = 0f;
        if (floorColliders.Count == 0) return false;
        Vector3 origin = rootPosition + Vector3.up * probeAbove;
        int count = Physics.RaycastNonAlloc(origin, Vector3.down, probeHits, probeAbove + probeDepth,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide);
        float limit = rootPosition.y + maxStepUp;
        bool found = false;
        float best = float.NegativeInfinity;
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = probeHits[i];
            if (hit.normal.y < minFloorNormalY) continue;   // vertical ledges / walls are not floors
            if (hit.point.y > limit) continue;              // wall tops and ceilings sit above the hop range
            if (!floorColliders.Contains(hit.collider)) continue;
            if (hit.point.y <= best) continue;
            best = hit.point.y;
            found = true;
        }
        if (!found) return false;
        surface = best;
        return true;
    }

    bool ScanFloor()
    {
        floorColliders.Clear();
        hasWalkBounds = false;
        // Floor is declared, never guessed per-collider: inspector references, then GhostFloorSurface
        // markers, then the legacy generated/imported root names. Walls are simply not part of it.
        List<Transform> roots = GhostFloorSurface.ResolveRoots(gameObject.scene, floorRoots);
        for (int i = 0; i < roots.Count; i++)
        {
            Transform root = roots[i];
            if (root == null || root == transform || root.IsChildOf(transform)) continue;
            Collider[] colliders = root.GetComponentsInChildren<Collider>(true);
            for (int c = 0; c < colliders.Length; c++)
            {
                Collider collider = colliders[c];
                if (collider == null || !collider.enabled || !collider.gameObject.activeInHierarchy) continue;
                if (collider.transform.IsChildOf(transform)) continue;
                floorColliders.Add(collider);
                if (hasWalkBounds) walkBounds.Encapsulate(collider.bounds);
                else
                {
                    walkBounds = collider.bounds;
                    hasWalkBounds = true;
                }
            }
        }
        hasFloor = floorColliders.Count > 0;
        if (!hasFloor)
            Debug.LogWarning("GhostPlayerMotor found no floor surface. Add a GhostFloorSurface component to the floor " +
                             "object (Ghost Party > Level > Mark Selection As Floor Surface) or assign Floor Roots.", this);
        return hasFloor;
    }

}
