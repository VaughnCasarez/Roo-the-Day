
using UnityEngine;
using UnityEngine.Events;

public class PlanetPuzzle : MonoBehaviour
{
    [Header("Planet Slots")]
    [SerializeField]
    private PlanetSlot[] slots =
        new PlanetSlot[3];

    [Header("Sound Effects")]
    [SerializeField] private AudioSource audioSource;
    [SerializeField] private AudioClip correctSound;
    [SerializeField] private AudioClip wrongSound;

    [Range(0f, 1f)]
    [SerializeField] private float correctVolume = 1f;

    [Range(0f, 1f)]
    [SerializeField] private float wrongVolume = 0.5f;

    [Header("Puzzle Completion")]
    [SerializeField] private UnityEvent onCompleted;

    private bool puzzleCompleted = false;

    public bool IsPuzzlePlanet(Rigidbody body)
    {
        if (body == null)
            return false;

        foreach (PlanetSlot slot in slots)
        {
            if (slot != null && slot.ExpectedPlanet == body)
                return true;
        }

        return false;
    }

    public void PlayWrongSound()
    {
        if (audioSource != null && wrongSound != null)
        {
            audioSource.PlayOneShot(wrongSound, wrongVolume);
        }

        Debug.Log("Incorrect planet placement!");
    }

    public void NotifyCorrectPlacement()
    {
        if (audioSource != null && correctSound != null)
        {
            audioSource.PlayOneShot(correctSound, correctVolume);
        }

        if (puzzleCompleted)
            return;

        foreach (PlanetSlot slot in slots)
        {
            if (slot == null || !slot.IsFilled)
                return;
        }

        puzzleCompleted = true;

        Debug.Log("Planet Cradle Puzzle Completed!");
        onCompleted?.Invoke();
    }
}
