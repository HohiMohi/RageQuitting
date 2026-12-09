using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

[DisallowMultipleComponent]
[RequireComponent(typeof(Rigidbody), typeof(SphereCollider), typeof(NetworkObject))]
public sealed class TumbleweedMovement : NetworkBehaviour
{
    [Header("World movement")]
    [SerializeField, Min(0.1f)] private float movementRadius = 0.65f;
    [SerializeField, Min(0f)] private float acceleration = 2.2f;
    [SerializeField, Min(0.1f)] private float maximumSpeed = 2.4f;
    private Bounds worldBounds;
    private bool hasWorldBounds;

    [Header("Rolling and hopping")]
    [SerializeField, Min(0f)] private float rollingTorque = 1.8f;
    [SerializeField, Min(0f)] private float hopImpulse = 0.56f;
    [SerializeField, Range(0f, 0.5f), Tooltip("Random impulse variation as a fraction of Hop Impulse. 0.10 means ±10%; 0 means identical hops.")]
    private float hopImpulseVariation = 0.1f;
    [SerializeField, Range(0.05f, 1f), Tooltip("Fraction of built-in gravity applied while airborne.")]
    private float airGravityScale = 0.14f;
    [SerializeField, Min(0f), Tooltip("Visual rolling speed at maximum planar speed (degrees per second).")]
    private float maximumVisualRollSpeed = 75f;

    [Header("Water surface")]
    [SerializeField, Min(0f)] private float waterFloatHeight = 0.26f;
    [SerializeField, Min(0f)] private float waterFloatStrength = 20f;
    [SerializeField, Min(0f)] private float waterVerticalDamping = 9f;

    [Header("Collision safety")]
    [SerializeField, Min(0f)] private float collisionFilterExtraRadius = 1.4f;

    [SerializeField] private Rigidbody body;
    [SerializeField] private SphereCollider movementCollider;
    [SerializeField] private TumbleweedCaptureSurface captureSurface;
    [SerializeField] private Transform visualRoot;

    private readonly NetworkVariable<Quaternion> replicatedVisualRotation = new(
        Quaternion.identity, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    private Quaternion visualWorldRotation = Quaternion.identity;

    private readonly Collider[] nearbyColliders = new Collider[64];
    private readonly List<Collider> ignoredColliders = new List<Collider>(16);
    private Vector3 recoveryPosition;
    private Quaternion recoveryRotation;
    private Vector3 heading;
    private Vector3 strongestBlockingNormal;
    private float strongestBlockingDot = -0.05f;
    private bool hasBlockingContact;
    private bool hopContactLatched;
    private bool hasFreshGroundContact;
    private bool hasFreshSolidSupportContact;
    private bool offlinePhysicsInitialized;

    public SphereCollider CaptureCollider => captureSurface != null ? captureSurface.Collider : null;
    public Vector3 CapturePosition => transform.position;
    public float CaptureRadius => captureSurface != null ? captureSurface.WorldRadius : movementRadius;
    public bool HasServerAuthority => !IsSpawned || IsServer;
    public bool CanBeCaptured => isActiveAndEnabled && HasServerAuthority;
    internal Quaternion CaptureRotation => visualWorldRotation;

    private void Awake()
    {
        if (body == null) body = GetComponent<Rigidbody>();
        if (movementCollider == null) movementCollider = GetComponent<SphereCollider>();
        recoveryPosition = transform.position;
        recoveryRotation = transform.rotation;
        visualWorldRotation = visualRoot != null ? visualRoot.rotation : transform.rotation;
        ResolveWorldBoundsFromScene();
        Vector3 planarForward = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
        heading = planarForward.sqrMagnitude < 0.001f ? Vector3.forward : planarForward.normalized;
    }

    public override void OnNetworkSpawn()
    {
        if (IsServer)
        {
            NetworkObject.DestroyWithScene = true;
            recoveryPosition = body.position;
            recoveryRotation = body.rotation;
            RefreshIgnoredCollisions();
            replicatedVisualRotation.Value = visualWorldRotation;
        }
        else
        {
            visualWorldRotation = replicatedVisualRotation.Value;
        }
    }

    private void FixedUpdate()
    {
        if (body == null)
        {
            return;
        }

        if (!offlinePhysicsInitialized)
        {
            offlinePhysicsInitialized = true;
            // NGO keeps NetworkRigidbodies kinematic before NetworkObject.Spawn. In a local/offline
            // round the existing NPCSpawner intentionally does not spawn NetworkObjects, so restore
            // dynamic physics for that unspawned offline case after all component Awake calls.
            if (!IsSpawned && (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsListening))
            {
                body.isKinematic = false;
            }
        }

        RefreshIgnoredCollisions();
        if (!HasServerAuthority || body.isKinematic)
        {
            ResetHopContacts();
            return;
        }

        ApplyPendingBlockingBounce();
        if (OutsideWorldBounds(body.position))
        {
            ReflectHeadingAtExceededBounds(body.position);
            RecoverToLastSafePosition();
            return;
        }

        ReflectHeadingAtPredictiveBounds(body.position);

        WaterBody water = null;
        Vector3 waterProbe = body.position - Vector3.up * movementRadius * 0.75f;
        bool onWater = WaterBody.TryGetContaining(waterProbe, out water);
        RaycastHit groundSupportHit = default;
        bool hasGroundSupport = !onWater && HasGroundSupport(body.position, out groundSupportHit);
        bool hasRollingContact = !onWater && hasFreshGroundContact;
        bool hasSolidSupportContact = !onWater && hasFreshSolidSupportContact;
        hasFreshGroundContact = false;
        hasFreshSolidSupportContact = false;
        if (onWater || hasGroundSupport)
        {
            recoveryPosition = body.position;
            recoveryRotation = body.rotation;
        }

        ConstrainPlanarVelocityToHeading();
        Vector3 planarVelocity = Vector3.ProjectOnPlane(body.linearVelocity, Vector3.up);
        bool launchThisTick = false;
        if (onWater && water != null)
        {
            ResetHopContacts();
        }
        else if (!hasRollingContact)
        {
            hopContactLatched = false;
        }
        else if (planarVelocity.sqrMagnitude > 0.04f && hopImpulse > 0f && !hopContactLatched)
        {
            launchThisTick = true;
            hopContactLatched = true;
        }

        float gravityScale = Mathf.Clamp(airGravityScale, 0.05f, 1f);
        bool useAirGravityThisTick = !onWater && (launchThisTick || !hasSolidSupportContact);
        Vector3 effectiveGravity = Physics.gravity;
        if (useAirGravityThisTick) effectiveGravity.y *= gravityScale;

        Vector3 movementAcceleration = heading * acceleration;
        if (hasGroundSupport)
        {
            movementAcceleration = GetLandAcceleration(heading, groundSupportHit, effectiveGravity);
        }
        body.AddForce(movementAcceleration, ForceMode.Acceleration);

        if (onWater && water != null)
        {
            ApplyWaterFloat(water, heading);
        }
        else if (launchThisTick)
        {
            float variation = Mathf.Clamp(hopImpulseVariation, 0f, 0.5f);
            float impulse = variation > 0f
                ? hopImpulse * Random.Range(1f - variation, 1f + variation)
                : hopImpulse;
            body.AddForce(Vector3.up * impulse, ForceMode.Impulse);
        }

        if (body.useGravity && useAirGravityThisTick)
            body.AddForce(Vector3.up * (effectiveGravity.y - Physics.gravity.y), ForceMode.Acceleration);

        if (planarVelocity.sqrMagnitude > 0.04f)
        {
            Vector3 rollingAxis = Vector3.Cross(Vector3.up, planarVelocity.normalized);
            body.AddTorque(rollingAxis * rollingTorque, ForceMode.Acceleration);
        }

        if (planarVelocity.sqrMagnitude > 0.0001f)
        {
            float speedFraction = Mathf.Clamp01(planarVelocity.magnitude / maximumSpeed);
            Vector3 axis = Vector3.Cross(Vector3.up, planarVelocity.normalized).normalized;
            visualWorldRotation = Quaternion.AngleAxis(maximumVisualRollSpeed * speedFraction * Time.fixedDeltaTime,
                axis) * visualWorldRotation;
            visualWorldRotation = Quaternion.Normalize(visualWorldRotation);
        }
        if (IsSpawned && IsServer) replicatedVisualRotation.Value = visualWorldRotation;
    }

    private void Update()
    {
        if (IsSpawned && !IsServer)
            visualWorldRotation = Quaternion.Slerp(visualWorldRotation, replicatedVisualRotation.Value,
                1f - Mathf.Exp(-Time.deltaTime / 0.06f));
    }

    private void LateUpdate()
    {
        if (visualRoot != null) visualRoot.rotation = visualWorldRotation;
    }



    private void ApplyWaterFloat(WaterBody water, Vector3 steeringDirection)
    {
        float targetHeight = GetWaterFloatTarget(water, steeringDirection);
        float verticalAcceleration = -Physics.gravity.y
            + (targetHeight - body.position.y) * waterFloatStrength
            - body.linearVelocity.y * waterVerticalDamping;
        body.AddForce(Vector3.up * verticalAcceleration, ForceMode.Acceleration);
    }

    private float GetWaterFloatTarget(WaterBody water, Vector3 steeringDirection)
    {
        float normalFloatHeight = water.SurfaceHeight + waterFloatHeight;
        if (!TryFindWaterBankSupport(water, steeringDirection, out RaycastHit ground)) return normalFloatHeight;

        float bankFloatHeight = Mathf.Max(ground.point.y, water.SurfaceHeight) + movementRadius + 0.03f;
        return Mathf.Max(normalFloatHeight, bankFloatHeight);
    }

    private bool TryFindWaterBankSupport(WaterBody water, Vector3 direction, out RaycastHit ground)
    {
        ground = default;
        direction = Vector3.ProjectOnPlane(direction, Vector3.up).normalized;
        if (direction.sqrMagnitude < 0.001f) return false;

        Vector3 bankSample = body.position + direction * (movementRadius * 2f);
        bankSample.y = water.SurfaceHeight;
        if (water.Contains(bankSample) || OutsideWorldBounds(bankSample)) return false;

        float maximumBankRise = movementRadius;
        const float maximumBankDrop = 0.25f;
        float rayStartHeight = maximumBankRise + 0.25f;
        Vector3 rayOrigin = bankSample + Vector3.up * rayStartHeight;
        float rayDistance = rayStartHeight + maximumBankDrop;
        if (!Physics.Raycast(rayOrigin, Vector3.down, out ground, rayDistance,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
            || !(ground.collider is TerrainCollider)
            || ground.collider.gameObject.scene != gameObject.scene
            || ground.normal.y < 0.7f)
        {
            return false;
        }

        return ground.point.y >= water.SurfaceHeight - maximumBankDrop
            && ground.point.y <= water.SurfaceHeight + maximumBankRise;
    }

    private bool IsEligibleShorelineTerrain(Collider candidate)
    {
        if (!(candidate is TerrainCollider)
            || candidate.gameObject.scene != gameObject.scene)
        {
            return false;
        }

        Vector3 waterProbe = body.position - Vector3.up * movementRadius * 0.75f;
        return WaterBody.TryGetContaining(waterProbe, out WaterBody water)
            && TryFindWaterBankSupport(water, heading, out RaycastHit support)
            && support.collider == candidate;
    }

    private void ConstrainPlanarVelocityToHeading()
    {
        Vector3 velocity = body.linearVelocity;
        float forwardSpeed = Mathf.Clamp(
            Vector3.Dot(Vector3.ProjectOnPlane(velocity, Vector3.up), heading), 0f, maximumSpeed);
        body.linearVelocity = heading * forwardSpeed + Vector3.up * velocity.y;
    }

    private void ApplyPendingBlockingBounce()
    {
        Vector3 normal = strongestBlockingNormal;
        bool shouldBounce = hasBlockingContact;
        strongestBlockingNormal = Vector3.zero;
        strongestBlockingDot = -0.05f;
        hasBlockingContact = false;

        if (shouldBounce) ReflectFromPlanarNormal(normal);
    }

    private void ReflectFromPlanarNormal(Vector3 normal)
    {
        normal = Vector3.ProjectOnPlane(normal, Vector3.up).normalized;
        if (normal.sqrMagnitude < 0.001f) return;

        heading = Vector3.ProjectOnPlane(Vector3.Reflect(heading, normal), Vector3.up).normalized;
        Vector3 velocity = body.linearVelocity;
        Vector3 planarVelocity = Vector3.ProjectOnPlane(velocity, Vector3.up);
        if (Vector3.Dot(planarVelocity, normal) < 0f)
        {
            planarVelocity = Vector3.Reflect(planarVelocity, normal);
        }
        body.linearVelocity = planarVelocity + Vector3.up * velocity.y;
        ConstrainPlanarVelocityToHeading();
    }

    private void ReflectHeadingAtPredictiveBounds(Vector3 position)
    {
        if (!hasWorldBounds) return;
        float predictionDistance = maximumSpeed * Time.fixedDeltaTime + 0.01f;
        Vector3 predicted = position + heading * predictionDistance;
        float minimumX = worldBounds.min.x + movementRadius;
        float maximumX = worldBounds.max.x - movementRadius;
        float minimumZ = worldBounds.min.z + movementRadius;
        float maximumZ = worldBounds.max.z - movementRadius;

        if (heading.x < 0f && predicted.x < minimumX) ReflectFromPlanarNormal(Vector3.right);
        else if (heading.x > 0f && predicted.x > maximumX) ReflectFromPlanarNormal(Vector3.left);
        if (heading.z < 0f && predicted.z < minimumZ) ReflectFromPlanarNormal(Vector3.forward);
        else if (heading.z > 0f && predicted.z > maximumZ) ReflectFromPlanarNormal(Vector3.back);
    }

    private void ReflectHeadingAtExceededBounds(Vector3 position)
    {
        if (!hasWorldBounds) return;
        float minimumX = worldBounds.min.x + movementRadius;
        float maximumX = worldBounds.max.x - movementRadius;
        float minimumZ = worldBounds.min.z + movementRadius;
        float maximumZ = worldBounds.max.z - movementRadius;

        if (position.x < minimumX)
        {
            if (heading.x < 0f) ReflectFromPlanarNormal(Vector3.right);
            else if (heading.x == 0f) SetHeadingInwardAtBoundary(Vector3.right);
        }
        else if (position.x > maximumX)
        {
            if (heading.x > 0f) ReflectFromPlanarNormal(Vector3.left);
            else if (heading.x == 0f) SetHeadingInwardAtBoundary(Vector3.left);
        }

        if (position.z < minimumZ)
        {
            if (heading.z < 0f) ReflectFromPlanarNormal(Vector3.forward);
            else if (heading.z == 0f) SetHeadingInwardAtBoundary(Vector3.forward);
        }
        else if (position.z > maximumZ)
        {
            if (heading.z > 0f) ReflectFromPlanarNormal(Vector3.back);
            else if (heading.z == 0f) SetHeadingInwardAtBoundary(Vector3.back);
        }
    }

    private void SetHeadingInwardAtBoundary(Vector3 inward)
    {
        heading = (heading + inward * 0.1f).normalized;
    }

    private Vector3 GetLandAcceleration(Vector3 desiredDirection, RaycastHit groundSupport, Vector3 effectiveGravity)
    {
        Collider support = groundSupport.collider;
        Vector3 normal = groundSupport.normal;
        if (acceleration <= 0f
            || !body.useGravity
            || !(support is TerrainCollider)
            || support.gameObject.scene != gameObject.scene
            || normal.y < 0.7f)
        {
            return desiredDirection * acceleration;
        }

        Vector3 slopeDirection = Vector3.ProjectOnPlane(desiredDirection, normal);
        if (slopeDirection.sqrMagnitude < 0.001f)
        {
            return desiredDirection * acceleration;
        }

        slopeDirection.Normalize();
        float opposingGravity = -Vector3.Dot(effectiveGravity, slopeDirection);
        if (opposingGravity <= 0f)
        {
            return desiredDirection * acceleration;
        }

        return slopeDirection * (acceleration + opposingGravity);
    }

    private bool HasGroundSupport(Vector3 position, out RaycastHit groundSupport)
    {
        float castRadius = Mathf.Max(0.05f, movementRadius * 0.85f);
        float castDistance = Mathf.Max(0.12f, movementRadius - castRadius + 0.12f);
        return Physics.SphereCast(
            position + Vector3.up * 0.05f,
            castRadius,
            Vector3.down,
            out groundSupport,
            castDistance,
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);
    }

    private bool OutsideWorldBounds(Vector3 position)
    {
        return hasWorldBounds
            && (position.x - movementRadius < worldBounds.min.x
                || position.x + movementRadius > worldBounds.max.x
                || position.z - movementRadius < worldBounds.min.z
                || position.z + movementRadius > worldBounds.max.z
                || position.y < worldBounds.min.y - 2f);
    }

    private void RecoverToLastSafePosition()
    {
        body.position = recoveryPosition;
        body.rotation = recoveryRotation;
        body.linearVelocity = Vector3.zero;
        body.angularVelocity = Vector3.zero;
        transform.SetPositionAndRotation(recoveryPosition, recoveryRotation);
        if (IsSpawned && IsServer && TryGetComponent(out Unity.Netcode.Components.NetworkTransform networkTransform))
        {
            networkTransform.Teleport(recoveryPosition, recoveryRotation, transform.localScale);
        }

        Physics.SyncTransforms();
        ResetHopContacts();
        // Keep this NetworkObject alive so future capture state and references survive recovery.
    }

    private void RefreshIgnoredCollisions()
    {
        if (movementCollider == null)
        {
            return;
        }

        float queryRadius = movementRadius + maximumSpeed * Time.fixedDeltaTime
            + collisionFilterExtraRadius;
        int count = Physics.OverlapSphereNonAlloc(
            body.position,
            queryRadius,
            nearbyColliders,
            Physics.AllLayers,
            QueryTriggerInteraction.Ignore);

        for (int i = 0; i < count; i++)
        {
            IgnoreIfPlayerOrTool(nearbyColliders[i]);
        }

        if (count == nearbyColliders.Length)
        {
            Collider[] overflow = Physics.OverlapSphere(
                body.position,
                queryRadius,
                Physics.AllLayers,
                QueryTriggerInteraction.Ignore);
            for (int i = 0; i < overflow.Length; i++) IgnoreIfPlayerOrTool(overflow[i]);
        }
    }

    private void IgnoreIfPlayerOrTool(Collider candidate)
    {
        if (candidate == null || candidate == movementCollider || candidate.attachedRigidbody == body)
        {
            return;
        }

        if (candidate.GetComponentInParent<PlayerNew>() != null
            || candidate.GetComponentInParent<EquippableItem>() != null)
        {
            IgnoreMovementCollision(candidate);
        }
    }

    private void IgnoreMovementCollision(Collider other)
    {
        if (other == null)
        {
            return;
        }

        if (!Physics.GetIgnoreCollision(movementCollider, other))
        {
            Physics.IgnoreCollision(movementCollider, other, true);
        }
        if (!ignoredColliders.Contains(other)) ignoredColliders.Add(other);
    }

    private void ResolveWorldBoundsFromScene()
    {
        Scene ownerScene = gameObject.scene;
        if (!ownerScene.IsValid() || !ownerScene.isLoaded)
        {
            return;
        }

        foreach (GameObject root in ownerScene.GetRootGameObjects())
        {
            Terrain terrain = root.GetComponentInChildren<Terrain>(true);
            if (terrain == null || terrain.terrainData == null)
            {
                continue;
            }

            Vector3 size = terrain.terrainData.size;
            Vector3 origin = terrain.transform.position;
            Vector3 min = terrain.transform.TransformPoint(Vector3.zero);
            Vector3 max = terrain.transform.TransformPoint(size);
            worldBounds = new Bounds((min + max) * 0.5f, new Vector3(
                Mathf.Abs(max.x - min.x),
                Mathf.Abs(max.y - min.y),
                Mathf.Abs(max.z - min.z)));
            worldBounds.Encapsulate(origin);
            hasWorldBounds = true;
            return;
        }
    }

    private void ResetHopContacts()
    {
        hopContactLatched = false;
        hasFreshGroundContact = false;
        hasFreshSolidSupportContact = false;
    }

    private void OnCollisionEnter(Collision collision)
    {
        CollectBlockingContact(collision);
    }

    private void OnCollisionStay(Collision collision)
    {
        CollectBlockingContact(collision);
    }

    private void CollectBlockingContact(Collision collision)
    {
        if (!isActiveAndEnabled || !HasServerAuthority
            || collision.contactCount == 0
            || collision.collider == null
            || collision.collider.GetComponentInParent<PlayerNew>() != null
            || collision.collider.GetComponentInParent<EquippableItem>() != null)
        {
            return;
        }

        Vector3 blockingNormal = Vector3.zero;
        float blockingDot = -0.05f;
        bool hasEligibleStaticSupport = collision.collider != null
            && !collision.collider.isTrigger
            && (collision.rigidbody == null || collision.rigidbody.isKinematic);
        for (int i = 0; i < collision.contactCount; i++)
        {
            ContactPoint contact = collision.GetContact(i);
            if (contact.thisCollider == movementCollider
                && contact.separation <= 0.02f
                && contact.normal.y >= 0.7f)
            {
                Vector3 supportVelocity = collision.rigidbody != null
                    ? collision.rigidbody.GetPointVelocity(contact.point)
                    : Vector3.zero;
                float relativeNormalSpeed = Vector3.Dot(body.linearVelocity - supportVelocity, contact.normal);
                bool separating = relativeNormalSpeed > 0.05f;
                if (!separating)
                {
                    hasFreshSolidSupportContact = true;
                    if (hasEligibleStaticSupport && relativeNormalSpeed >= -0.05f)
                        hasFreshGroundContact = true;
                }
            }

            Vector3 contactNormal = contact.normal;
            if (contactNormal.y >= 0.7f) continue;

            Vector3 planarNormal = Vector3.ProjectOnPlane(contactNormal, Vector3.up);
            if (planarNormal.sqrMagnitude < 0.001f) continue;
            planarNormal.Normalize();

            float headingIntoFace = Vector3.Dot(heading, planarNormal);
            if (headingIntoFace >= blockingDot) continue;

            blockingNormal = planarNormal;
            blockingDot = headingIntoFace;
        }

        if (blockingDot >= -0.05f || IsEligibleShorelineTerrain(collision.collider)
            || blockingDot >= strongestBlockingDot) return;

        strongestBlockingNormal = blockingNormal;
        strongestBlockingDot = blockingDot;
        hasBlockingContact = true;
    }

    private void OnDisable()
    {
        ResetHopContacts();
        hasBlockingContact = false;
        strongestBlockingNormal = Vector3.zero;
        strongestBlockingDot = -0.05f;
        if (movementCollider == null)
        {
            ignoredColliders.Clear();
            return;
        }

        for (int i = 0; i < ignoredColliders.Count; i++)
        {
            if (ignoredColliders[i] != null)
            {
                Physics.IgnoreCollision(movementCollider, ignoredColliders[i], false);
            }
        }

        ignoredColliders.Clear();
    }

    private void OnEnable()
    {
        ResetHopContacts();
    }
}
