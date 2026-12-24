using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// One screen-space objective indicator. The controller projects the world objective and
/// this component only owns presentation (ring, directional arrow, name and distance).
/// All geometry is built once, so the per-frame path allocates nothing.
/// </summary>
[DisallowMultipleComponent]
public sealed class ObjectiveMarkerUI : MonoBehaviour
{
    private static Sprite circleSprite;
    private static Sprite arrowSprite;

    [SerializeField] private float markerSize = 64f;
    [SerializeField] private Color markerColor = new Color(1f, 0.82f, 0.25f, 1f);
    [SerializeField] private float labelFontSize = 20f;
    [SerializeField] private float distanceFontSize = 18f;
    private Sprite markerSpriteOverride;
    private Sprite arrowSpriteOverride;

    private RectTransform root;
    private CanvasGroup group;
    private Image ring;
    private Image arrow;
    private TMP_Text distanceText;
    private bool built;
    private int lastDistanceMeters = -1;

    public float MarkerSize => markerSize;
    public Color MarkerColor => markerColor;
    public bool IsBuilt => built;

    public void Configure(float size, Color color, float labelSize, float distanceSize)
    {
        Configure(size, color, labelSize, distanceSize, null, null);
    }

    public void Configure(float size, Color color, float labelSize, float distanceSize,
        Sprite markerSprite, Sprite arrowSprite)
    {
        markerSize = Mathf.Max(16f, size);
        markerColor = color;
        labelFontSize = Mathf.Max(8f, labelSize);
        distanceFontSize = Mathf.Max(8f, distanceSize);
        markerSpriteOverride = markerSprite;
        arrowSpriteOverride = arrowSprite;
        if (built)
        {
            if (ring != null)
                ring.sprite = markerSpriteOverride != null ? markerSpriteOverride : GetCircleSprite();
            if (arrow != null)
                arrow.sprite = arrowSpriteOverride != null ? arrowSpriteOverride : GetArrowSprite();
            ApplyStyle();
        }
    }

    public void Build(RectTransform parent)
    {
        if (built)
            return;

        root = gameObject.GetComponent<RectTransform>();
        if (root == null)
            root = gameObject.AddComponent<RectTransform>();
        root.SetParent(parent, false);
        root.anchorMin = new Vector2(0.5f, 0.5f);
        root.anchorMax = new Vector2(0.5f, 0.5f);
        root.pivot = new Vector2(0.5f, 0.5f);
        root.sizeDelta = new Vector2(markerSize, markerSize);

        group = gameObject.AddComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        group.interactable = false;
        group.alpha = 0f;

        ring = CreateImage("Marker", root,
            markerSpriteOverride != null ? markerSpriteOverride : GetCircleSprite());
        Stretch(ring.rectTransform);

        arrow = CreateImage("Arrow", root,
            arrowSpriteOverride != null ? arrowSpriteOverride : GetArrowSprite());
        RectTransform arrowRect = arrow.rectTransform;
        arrowRect.anchorMin = new Vector2(0.5f, 0.5f);
        arrowRect.anchorMax = new Vector2(0.5f, 0.5f);
        arrowRect.pivot = new Vector2(0.5f, 0.5f);
        arrowRect.sizeDelta = new Vector2(markerSize * 0.55f, markerSize * 0.55f);

        distanceText = CreateText("Distance", root, distanceFontSize, TextAlignmentOptions.Center);
        RectTransform distanceRect = distanceText.rectTransform;
        distanceRect.anchorMin = new Vector2(0.5f, 0f);
        distanceRect.anchorMax = new Vector2(0.5f, 0f);
        distanceRect.pivot = new Vector2(0.5f, 1f);
        distanceRect.anchoredPosition = new Vector2(0f, -markerSize * 0.6f - 26f);
        distanceRect.sizeDelta = new Vector2(180f, 26f);

        built = true;
        ApplyStyle();
    }

    public void SetLabel(string displayName)
    {
        // Checkpoint markers are intentionally icon-only.
    }

    public void SetDistance(int meters)
    {
        if (distanceText == null || meters == lastDistanceMeters)
            return;
        lastDistanceMeters = meters;
        distanceText.text = $"{Mathf.Max(0, meters)} m";
    }

    public void Present(Vector2 anchoredPosition, bool onScreen, float arrowAngle,
        bool showDistance, float alpha)
    {
        if (!built)
            return;

        root.anchoredPosition = anchoredPosition;
        group.alpha = Mathf.Clamp01(alpha);
        group.blocksRaycasts = false;

        // Pointing inward at the edge; on-screen the diamond is enough.
        arrow.enabled = !onScreen;
        if (!onScreen)
            arrow.rectTransform.localRotation = Quaternion.Euler(0f, 0f, arrowAngle);

        if (distanceText != null)
            distanceText.enabled = showDistance;
    }

    private void ApplyStyle()
    {
        if (ring != null)
            ring.color = markerColor;
        if (arrow != null)
            arrow.color = markerColor;
        if (distanceText != null)
        {
            distanceText.fontSize = distanceFontSize;
            distanceText.color = new Color(1f, 1f, 1f, 0.9f);
        }
        if (root != null)
            root.sizeDelta = new Vector2(markerSize, markerSize);
    }

    private static Image CreateImage(string objectName, Transform parent, Sprite sprite)
    {
        GameObject imageObject = new GameObject(objectName, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        imageObject.transform.SetParent(parent, false);
        Image image = imageObject.GetComponent<Image>();
        image.sprite = sprite;
        image.raycastTarget = false;
        image.preserveAspect = true;
        return image;
    }

    private static TMP_Text CreateText(string objectName, Transform parent, float size,
        TextAlignmentOptions alignment)
    {
        GameObject textObject = new GameObject(objectName, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        textObject.transform.SetParent(parent, false);
        TextMeshProUGUI text = textObject.GetComponent<TextMeshProUGUI>();
        text.font = TMP_Settings.defaultFontAsset;
        text.fontSize = size;
        text.fontStyle = FontStyles.Bold;
        text.alignment = alignment;
        text.color = Color.white;
        text.outlineWidth = 0.2f;
        text.outlineColor = new Color(0f, 0f, 0f, 0.85f);
        text.raycastTarget = false;
        text.text = string.Empty;
        return text;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    private static Sprite GetCircleSprite()
    {
        if (circleSprite != null)
            return circleSprite;

        const int size = 64;
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            name = "Objective Marker Ring"
        };

        Vector2 center = new Vector2(size * 0.5f, size * 0.5f);
        float outer = size * 0.5f;
        float inner = size * 0.33f;
        Color32[] pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float distance = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), center);
                byte alpha = distance <= outer && distance >= inner ? (byte)255 : (byte)0;
                if (distance < inner && distance > inner - 1.5f)
                    alpha = 90;
                pixels[y * size + x] = new Color32(255, 255, 255, alpha);
            }
        }
        texture.SetPixels32(pixels);
        texture.Apply();
        circleSprite = Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
        circleSprite.name = "Objective Marker Ring";
        return circleSprite;
    }

    private static Sprite GetArrowSprite()
    {
        if (arrowSprite != null)
            return arrowSprite;

        const int size = 64;
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            name = "Objective Marker Arrow"
        };

        Color32[] pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            // Triangle pointing up: apex at the top, base at the bottom.
            float t = 1f - (y + 0.5f) / size;
            float halfWidth = t * 0.5f;
            for (int x = 0; x < size; x++)
            {
                float xn = (x + 0.5f) / size - 0.5f;
                bool inside = Mathf.Abs(xn) <= halfWidth;
                pixels[y * size + x] = new Color32(255, 255, 255, inside ? (byte)255 : (byte)0);
            }
        }
        texture.SetPixels32(pixels);
        texture.Apply();
        arrowSprite = Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
        arrowSprite.name = "Objective Marker Arrow";
        return arrowSprite;
    }
}
