using TMPro;
using UnityEngine;

public class ScrollingCreditd : MonoBehaviour
{
    [SerializeField] private TMP_Text creditsText;
    [SerializeField, Min(0f)] private float scrollSpeed = 30f;

    private RectTransform creditsRectTransform;

    private void Awake()
    {
        if (creditsText == null)
        {
            Debug.LogError("Assign a TextMeshPro UI text component to Credits Text.", this);
            enabled = false;
            return;
        }

        creditsRectTransform = creditsText.rectTransform;
    }

    private void Update()
    {
        creditsRectTransform.anchoredPosition += Vector2.up * (scrollSpeed * Time.deltaTime);
    }
}
