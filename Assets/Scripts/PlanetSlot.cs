using System.Collections.Generic;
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

    // Only planets released by Manipulate Spell
    // can be accepted into a slot.
    private static readonly HashSet<Rigidbody> releasedPlanets = new();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetReleasedPlanets()
    {
        releasedPlanets.Clear();
    }

    public static void MarkReleased(Rigidbody planet)
    {
        if (planet != null)
            releasedPlanets.Add(planet);
    }

    private void OnTriggerStay(Collider other)
    {
        if (attachedPlanet != null || puzzle == null)
            return;

        Rigidbody planet = other.attachedRigidbody;

        if (planet == null || !puzzle.IsPuzzlePlanet(planet))
            return;

        if (planet.GetComponentInParent<PlanetSlot>() != null)
            return;

        if (planet.isKinematic)
            return;

        // NEW: Ignore planets that haven't been released.
        if (!releasedPlanets.Contains(planet))
            return;

        AttachPlanet(planet);
    }

    private void AttachPlanet(Rigidbody planet)
    {
        // Require another release before another placement.
        releasedPlanets.Remove(planet);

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
            Debug.Log(planet.name + " attached to wrong orbit!");
            puzzle.PlayWrongSound();
        }
    }

    public bool DetachWrongPlanet(Rigidbody planet)
    {
        if (planet == null || attachedPlanet != planet || IsFilled)
            return false;

        attachedPlanet = null;

        planet.transform.SetParent(originalParent, true);
        originalParent = null;

        planet.isKinematic = false;
        planet.useGravity = true;
        planet.linearVelocity = Vector3.zero;
        planet.angularVelocity = Vector3.zero;

        Debug.Log(planet.name + " removed from wrong orbit!");
        return true;
    }
}