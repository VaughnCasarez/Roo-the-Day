
using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

public class CauldronPuzzle : MonoBehaviour
{
    [Header("Inventory Slots")]
    [SerializeField] private Transform[] previewSlots = new Transform[3];
    [SerializeField] private Image[] slotHighlights = new Image[3];

    [Header("Preview Settings")]
    [SerializeField] private float previewScale = 0.5f;

    [Header("Slot Colors")]
    [SerializeField]
    private Color correctColor =
        new Color(0.26f, 0.42f, 0.35f, 0.8f);

    [SerializeField]
    private Color wrongColor =
        new Color(0.60f, 0.35f, 0.38f, 0.8f);

    [Header("Brewing Settings")]
    [SerializeField] private AudioSource brewingAudioSource;
    [SerializeField] private AudioClip brewingClip;
    [SerializeField] private GameObject potionPrefab;
    [SerializeField] private Transform potionSpawnPoint;

    private CauldronIngredient[] ingredients =
        new CauldronIngredient[3];

    private GameObject[] previews = new GameObject[3];

    private bool isBrewing = false;
    private bool hasBrewed = false;

    private void Start()
    {
        for (int i = 0; i < 3; i++)
        {
            if (slotHighlights[i] != null)
            {
                slotHighlights[i].color = Color.clear;
                slotHighlights[i].raycastTarget = false;
            }
        }
    }

    private void OnTriggerStay(Collider other)
    {
        // Do not accept ingredients during or after brewing.
        if (isBrewing || hasBrewed)
            return;

        CauldronIngredient ingredient =
            other.GetComponentInParent<CauldronIngredient>();

        if (ingredient == null)
            return;

        // Wait until the player releases the ingredient.
        XRGrabInteractable grab =
            ingredient.GetComponent<XRGrabInteractable>();

        if (grab != null && grab.isSelected)
            return;

        // Prevent the same ingredient from entering twice.
        foreach (CauldronIngredient existing in ingredients)
        {
            if (existing == ingredient)
                return;
        }

        // Find the first empty inventory slot.
        int emptySlot = -1;

        for (int i = 0; i < 3; i++)
        {
            if (ingredients[i] == null)
            {
                emptySlot = i;
                break;
            }
        }

        if (emptySlot == -1)
            return;

        if (previewSlots[emptySlot] == null)
        {
            Debug.LogError("Missing preview slot!");
            return;
        }

        AddIngredient(ingredient, emptySlot);
    }

    private void AddIngredient(
        CauldronIngredient ingredient, int slot)
    {
        ingredients[slot] = ingredient;

        bool isWrong =
            ingredient.ingredientType ==
            CauldronIngredient.IngredientType.Wrong;

        if (isWrong)
        {
            // Wrong ingredients become real, grabbable miniatures.
            ingredient.MoveIntoWrongSlot(
                previewSlots[slot],
                previewScale,
                this
            );
        }
        else
        {
            // Correct ingredients display visual-only previews.
            if (ingredient.PreviewPrefab != null)
            {
                GameObject preview = Instantiate(
                    ingredient.PreviewPrefab,
                    previewSlots[slot]
                );

                preview.transform.localPosition = Vector3.zero;
                preview.transform.localRotation = Quaternion.identity;
                preview.transform.localScale *= previewScale;

                // Make sure previews cannot be grabbed.
                foreach (XRGrabInteractable g in
                    preview.GetComponentsInChildren<XRGrabInteractable>())
                {
                    g.enabled = false;
                }

                // Disable preview physics.
                foreach (Rigidbody rb in
                    preview.GetComponentsInChildren<Rigidbody>())
                {
                    rb.useGravity = false;
                    rb.isKinematic = true;
                }

                foreach (Collider col in
                    preview.GetComponentsInChildren<Collider>())
                {
                    col.enabled = false;
                }

                previews[slot] = preview;
            }

            // Hide the physical ingredient.
            ingredient.gameObject.SetActive(false);
        }

        // Update slot color.
        if (slotHighlights[slot] != null)
        {
            slotHighlights[slot].color =
                isWrong ? wrongColor : correctColor;
        }

        Debug.Log(
            ingredient.name + " added to slot " + slot
        );

        // Check whether the recipe is complete.
        CheckRecipe();
    }

    public void RemoveWrongIngredient(
        CauldronIngredient ingredient)
    {
        if (isBrewing || hasBrewed)
            return;

        for (int i = 0; i < 3; i++)
        {
            if (ingredients[i] != ingredient)
                continue;

            // Correct ingredients cannot be removed.
            if (ingredient.ingredientType !=
                CauldronIngredient.IngredientType.Wrong)
                return;

            // Empty the slot immediately.
            ingredients[i] = null;

            if (slotHighlights[i] != null)
            {
                slotHighlights[i].color = Color.clear;
            }

            Debug.Log(
                "Wrong ingredient removed from slot " + i
            );

            return;
        }
    }

    private void CheckRecipe()
    {
        if (isBrewing || hasBrewed)
            return;

        bool hasA = false;
        bool hasB = false;
        bool hasC = false;

        foreach (CauldronIngredient ingredient in ingredients)
        {
            // All three slots must be occupied.
            if (ingredient == null)
                return;

            switch (ingredient.ingredientType)
            {
                case CauldronIngredient.IngredientType.A:
                    hasA = true;
                    break;

                case CauldronIngredient.IngredientType.B:
                    hasB = true;
                    break;

                case CauldronIngredient.IngredientType.C:
                    hasC = true;
                    break;

                case CauldronIngredient.IngredientType.Wrong:
                    return;
            }
        }

        // Exactly A, B, and C are required, in any order.
        if (!hasA || !hasB || !hasC)
            return;

        // Make sure the brewing references are assigned.
        if (brewingAudioSource == null ||
            brewingClip == null ||
            potionPrefab == null ||
            potionSpawnPoint == null)
        {
            Debug.LogError(
                "Missing brewing settings in CauldronPuzzle!"
            );
            return;
        }

        if (brewingClip.length <= 0f)
        {
            Debug.LogError(
                "Brewing audio clip has no duration!"
            );
            return;
        }

        isBrewing = true;

        StartCoroutine(BrewPotion());
    }

    private IEnumerator BrewPotion()
    {
        Debug.Log("Correct recipe! Brewing started.");

        // STEP 1: Play the music.
        brewingAudioSource.Stop();
        brewingAudioSource.clip = brewingClip;
        brewingAudioSource.loop = false;
        brewingAudioSource.pitch = 1f;
        brewingAudioSource.Play();

        float brewingDuration = brewingClip.length;

        Debug.Log(
            "Brewing duration: " +
            brewingDuration + " seconds"
        );

        // STEP 2: Wait for the full audio duration.
        // Nothing is removed or spawned yet.
        yield return new WaitForSeconds(brewingDuration);

        // If the audio is still playing, wait for it to finish.
        while (brewingAudioSource.isPlaying)
        {
            yield return null;
        }

        Debug.Log("Brewing finished!");

        // STEP 3: Clear the inventory.
        for (int i = 0; i < 3; i++)
        {
            // Destroy miniature previews.
            if (previews[i] != null)
            {
                Destroy(previews[i]);
                previews[i] = null;
            }

            // Consume the original ingredients.
            if (ingredients[i] != null)
            {
                Destroy(ingredients[i].gameObject);
                ingredients[i] = null;
            }

            // Remove green highlights.
            if (slotHighlights[i] != null)
            {
                slotHighlights[i].color = Color.clear;
            }
        }

        Debug.Log("Inventory cleared!");

        // STEP 4: Spawn the finished potion.
        GameObject finishedPotion = Instantiate(
            potionPrefab,
            potionSpawnPoint.position,
            potionSpawnPoint.rotation
        );

        finishedPotion.name = "FinishedPotion";

        hasBrewed = true;
        isBrewing = false;

        Debug.Log("Finished potion spawned!");
    }
}
