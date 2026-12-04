
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

public class PlanetSlot : MonoBehaviour
{
    [Header("Slot Settings")]
    [SerializeField] private Rigidbody expectedPlanet;
    [SerializeField] private PlanetPuzzle puzzle;

    public Rigidbody ExpectedPlanet => expectedPlanet;
    public bool IsFilled => attachedPlanet == expectedPlanet;

    private Rigidbody attachedPlanet;
    private Transform originalParent;

    private void OnTriggerStay(Collider other)
    {
        // An occupied slot cannot accept another planet.
        if (attachedPlanet != null || puzzle == null)
            return;

        Rigidbody planet = other.attachedRigidbody;

        if (planet == null || !puzzle.IsPuzzlePlanet(planet))
            return;

        // Ignore planets already attached elsewhere.
        if (planet.GetComponentInParent<PlanetSlot>() != null)
            return;

        // Wait for the Manipulate Spell to release it.
        if (planet.isKinematic)
            return;

        AttachPlanet(planet);
    }

    private void AttachPlanet(Rigidbody planet)
    {
        attachedPlanet = planet;
        originalParent = planet.transform.parent;

        planet.linearVelocity = Vector3.zero;
        planet.angularVelocity = Vector3.zero;
        planet.useGravity = false;
        planet.isKinematic = true;

        planet.transform.SetParent(transform, true);
        planet.transform.SetPositionAndRotation(
            transform.position,
            transform.rotation
        );

        if (IsFilled)
        {
            // Correct: Permanently lock this planet.
            foreach (XRGrabInteractable grab in
                planet.GetComponentsInChildren<XRGrabInteractable>())
            {
                grab.enabled = false;
            }

            Debug.Log(planet.name + " placed correctly!");
            puzzle.NotifyCorrectPlacement();
        }
        else
        {
            // Wrong: Attach, but allow removal later.
            Debug.Log(planet.name + " attached to wrong orbit!");
            puzzle.PlayWrongSound();
        }
    }

    // Called by Manipulate Spell when selecting
    // a planet attached to the wrong orbit.
    public bool DetachWrongPlanet(Rigidbody planet)
    {
        if (planet == null || attachedPlanet != planet || IsFilled)
            return false;

        attachedPlanet = null;

        planet.transform.SetParent(originalParent, true);
        originalParent = null;

        // Restore normal physics before manipulation.
        planet.isKinematic = false;
        planet.useGravity = true;
        planet.linearVelocity = Vector3.zero;
        planet.angularVelocity = Vector3.zero;

        Debug.Log(planet.name + " removed from wrong orbit!");
        return true;
    }
}
