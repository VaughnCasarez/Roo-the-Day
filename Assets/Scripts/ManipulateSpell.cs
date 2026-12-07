
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Serialization;

public class ManipulateSpell : MonoBehaviour
{
    [Header("Hand References")]
    [FormerlySerializedAs("leftHandForcePoint")]
    [SerializeField] private Transform wandTip;

    [FormerlySerializedAs("rightHandForcePoint")]
    [SerializeField] private Transform offHandPoint;

    [Header("Gesture and Projectile")]
    [SerializeField] private MovementRecognizer movementRecognizer;
    [SerializeField] private GameObject projectilePrefab;
    [SerializeField] private float launchSpeed = 12f;
    [SerializeField] private float projectileLifetime = 5f;

    [Header("Input")]
    [FormerlySerializedAs("leftGripAction")]
    [SerializeField] private InputActionReference wandGripAction;

    [FormerlySerializedAs("rightGripAction")]
    [SerializeField] private InputActionReference offHandGripAction;

    [FormerlySerializedAs("leftTriggerAction")]
    [SerializeField] private InputActionReference wandTriggerAction;

    [Header("Manipulation")]
    [SerializeField] private float followSpeed = 18f;
    [SerializeField] private float depthMovementMultiplier = 3f;
    [SerializeField] private float minDistance = 0.5f;
    [SerializeField] private float maxDistance = 6f;

    private Rigidbody targetBody;
    private GameObject activeProjectile;

    private bool originalIsKinematic;
    private bool originalUseGravity;

    private float followDistance;

    private bool previousOffHandGrip;
    private Vector3 previousOffHandPosition;

    private Quaternion previousWandRotation;

    // Rotation mode
    private bool isRotating = false;
    private Vector3 lockedRotationPosition;

    private bool triggerReadyToExit;

    private void OnEnable()
    {
        Debug.Log("MANIPULATE SPELL ACTIVATED");
        if (wandGripAction != null)
            wandGripAction.action.Enable();

        if (offHandGripAction != null)
            offHandGripAction.action.Enable();

        if (wandTriggerAction != null)
            wandTriggerAction.action.Enable();

        triggerReadyToExit = false;
        previousOffHandGrip = false;
        isRotating = false;

        FireProjectile();
    }

    private void OnDisable()
    {
        ReleaseTarget();

        if (activeProjectile != null)
        {
            Destroy(activeProjectile);
            activeProjectile = null;
        }
    }

    private void FireProjectile()
    {
        if (projectilePrefab == null ||
            movementRecognizer == null)
        {
            Debug.LogWarning(
                "ManipulateSpell is missing projectile references.",
                this
            );
            return;
        }

        Vector3 spawnPosition =
            movementRecognizer.GetGestureCenter();

        Quaternion spawnRotation =
            movementRecognizer.GetGestureLaunchRotation();

        activeProjectile = Instantiate(
            projectilePrefab,
            spawnPosition,
            spawnRotation
        );

        ManipulateProjectile detector =
            activeProjectile.GetComponent<ManipulateProjectile>();

        Rigidbody body =
            activeProjectile.GetComponent<Rigidbody>();

        if (detector == null || body == null)
        {
            Debug.LogError(
                "ManipulateProjectile needs its script and Rigidbody."
            );

            Destroy(activeProjectile);
            activeProjectile = null;
            return;
        }

        detector.Initialize(this);

        body.isKinematic = false;
        body.useGravity = false;
        body.detectCollisions = true;

        body.linearVelocity =
            spawnRotation * Vector3.forward * launchSpeed;

        body.WakeUp();

        Destroy(activeProjectile, projectileLifetime);

        Debug.Log("Manipulate projectile fired!");
    }

    public bool TryAcquireTarget(Rigidbody body)
    {
        if (!isActiveAndEnabled ||
            body == null ||
            targetBody != null ||
            wandTip == null)
        {
            return false;
        }

        // Ignore objects belonging to the player rig.
        if (body.transform.IsChildOf(wandTip.root))
            return false;

        // Planets already attached to an orbit are locked.
        PlanetSlot attachedSlot = body.GetComponentInParent<PlanetSlot>();

        if (attachedSlot != null)
        {
            // Correctly placed planets cannot be removed.
            if (attachedSlot.IsFilled)
                return false;

            // Wrongly placed planets detach and can be moved.
            attachedSlot.DetachWrongPlanet(body);
        }


        targetBody = body;

        originalIsKinematic = body.isKinematic;
        originalUseGravity = body.useGravity;

        if (!body.isKinematic)
        {
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
        }

        // Suspend normal physics while levitating.
        body.useGravity = false;
        body.isKinematic = true;

        followDistance = Mathf.Clamp(
            Vector3.Distance(
                wandTip.position,
                body.position
            ),
            minDistance,
            maxDistance
        );

        previousWandRotation = wandTip.rotation;
        previousOffHandGrip = false;
        isRotating = false;

        Debug.Log("Now levitating: " + body.name);

        return true;
    }

    private void Update()
    {
        // Prevent the casting trigger from
        // immediately ending the spell.
        if (wandTriggerAction != null)
        {
            bool triggerHeld =
                wandTriggerAction.action.IsPressed();

            if (!triggerHeld)
            {
                triggerReadyToExit = true;
            }
            else if (triggerReadyToExit &&
                wandTriggerAction.action.WasPressedThisFrame())
            {
                gameObject.SetActive(false);
                return;
            }
        }

        if (targetBody == null ||
            wandTip == null ||
            offHandPoint == null)
        {
            return;
        }

        bool offHandGripHeld =
            offHandGripAction != null &&
            offHandGripAction.action.IsPressed();

        // Left grip + hand movement adjusts distance.
        if (offHandGripHeld)
        {
            if (previousOffHandGrip)
            {
                Vector3 handMovement =
                    offHandPoint.position -
                    previousOffHandPosition;

                float depthChange = Vector3.Dot(
                    handMovement,
                    wandTip.forward
                );

                followDistance = Mathf.Clamp(
                    followDistance +
                    depthChange * depthMovementMultiplier,
                    minDistance,
                    maxDistance
                );
            }

            previousOffHandPosition =
                offHandPoint.position;
        }

        previousOffHandGrip = offHandGripHeld;
    }

    private void FixedUpdate()
    {
        if (targetBody == null || wandTip == null)
            return;

        bool wandGripHeld =
            wandGripAction != null &&
            wandGripAction.action.IsPressed();

        if (wandGripHeld)
        {
            // Enter rotation mode.
            if (!isRotating)
            {
                isRotating = true;

                // Lock the object in its current location.
                lockedRotationPosition =
                    targetBody.position;

                previousWandRotation =
                    wandTip.rotation;
            }

            // Keep the object in the same position.
            targetBody.MovePosition(
                lockedRotationPosition
            );

            // Calculate full controller rotation.
            Quaternion rotationDelta =
                wandTip.rotation *
                Quaternion.Inverse(previousWandRotation);

            // Rotate in all three axes:
            // left/right, up/down, and tilt.
            targetBody.MoveRotation(
                rotationDelta * targetBody.rotation
            );

            previousWandRotation = wandTip.rotation;
        }
        else
        {
            // Exit rotation mode.
            isRotating = false;

            // Resume normal levitation.
            Vector3 desiredPosition =
                wandTip.position +
                wandTip.forward * followDistance;

            Vector3 nextPosition = Vector3.Lerp(
                targetBody.position,
                desiredPosition,
                Mathf.Clamp01(
                    followSpeed * Time.fixedDeltaTime
                )
            );

            targetBody.MovePosition(nextPosition);
        }
    }

    private void ReleaseTarget()
    {
        if (targetBody == null)
            return;

        // Restore the original physics settings.
        targetBody.isKinematic =
            originalIsKinematic;

        targetBody.useGravity =
            originalUseGravity;

        // Allow this planet to enter a slot after release.
        if (!targetBody.isKinematic)
        {
            PlanetSlot.MarkReleased(targetBody);
        }

        targetBody = null;
        isRotating = false;
        previousOffHandGrip = false;

        Debug.Log("Manipulate target released.");
    }
}
