
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

public class CauldronIngredient : MonoBehaviour
{
    public enum IngredientType
    {
        A, B, C, Wrong
    }

    [Header("Ingredient Settings")]
    public IngredientType ingredientType;

    [Header("3D Preview")]
    [SerializeField] private GameObject previewPrefab;

    public GameObject PreviewPrefab => previewPrefab;

    private Transform originalParent;
    private Vector3 originalScale;
    private Rigidbody rb;
    private XRGrabInteractable grab;
    private CauldronPuzzle currentCauldron;
    private bool wasRemovedFromSlot;

    private void Awake()
    {
        originalParent = transform.parent;
        originalScale = transform.localScale;

        rb = GetComponent<Rigidbody>();
        grab = GetComponent<XRGrabInteractable>();

        if (grab != null)
        {
            grab.selectEntered.AddListener(OnGrabbed);
            grab.selectExited.AddListener(OnReleased);
        }
    }

    public void MoveIntoWrongSlot(
        Transform slot, float scale, CauldronPuzzle cauldron)
    {
        currentCauldron = cauldron;

        if (rb != null)
        {
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
            rb.useGravity = false;
            rb.isKinematic = true;
        }

        if (grab != null)
        {
            // Allows us to resize the object during a grab.
            grab.trackScale = false;

            // Prevents returning to the slot on release.
            grab.retainTransformParent = false;
        }

        transform.SetParent(slot, false);
        transform.localPosition = Vector3.zero;
        transform.localRotation = Quaternion.identity;
        transform.localScale = originalScale * scale;
    }

    private void OnGrabbed(SelectEnterEventArgs args)
    {
        if (currentCauldron == null)
            return;

        CauldronPuzzle cauldron = currentCauldron;
        currentCauldron = null;
        wasRemovedFromSlot = true;

        // Return to full size without losing the grip.
        transform.SetParent(originalParent, true);
        transform.localScale = originalScale;

        if (rb != null)
        {
            rb.isKinematic = false;
            rb.useGravity = true;
        }

        // Empty the inventory slot immediately.
        cauldron.RemoveWrongIngredient(this);
    }

    private void OnReleased(SelectExitEventArgs args)
    {
        if (!wasRemovedFromSlot)
            return;

        wasRemovedFromSlot = false;

        if (rb != null)
        {
            rb.isKinematic = false;
            rb.useGravity = true;
        }
    }

    private void OnDestroy()
    {
        if (grab != null)
        {
            grab.selectEntered.RemoveListener(OnGrabbed);
            grab.selectExited.RemoveListener(OnReleased);
        }
    }
}
