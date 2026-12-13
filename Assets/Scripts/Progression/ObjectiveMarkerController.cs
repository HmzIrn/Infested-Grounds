using System;
using System.Collections;
using InfimaGames.LowPolyShooterPack;
using UnityEngine;

/// <summary>
/// Projects the current objective into screen space and drives an <see cref="ObjectiveMarkerUI"/>.
/// The marker follows the objective while it is visible, and clamps to the screen edge with a
/// directional arrow when it is off-screen or behind the camera. The controller owns no player
/// logic, so the player controller stays untouched.
/// </summary>
[DisallowMultipleComponent]
public sealed class ObjectiveMarkerController : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private Canvas targetCanvas;
    [SerializeField] private Camera worldCamera;
    [SerializeField] private Transform player;

    [Header("Layout")]
    [SerializeField, Min(0f)] private float edgeMargin = 72f;
    [SerializeField, Min(0f)] private float worldHeightOffset = 1.5f;
    [SerializeField, Min(6f)] private float markerSize = 64f;
    [SerializeField] private Color markerColor = new Color(1f, 0.82f, 0.25f, 1f);
    [SerializeField] private Sprite markerSprite;
    [SerializeField] private Sprite offscreenArrowSprite;
    [SerializeField] private bool showDistance = true;
    [SerializeField, Min(0f)] private float labelFontSize = 20f;
    [SerializeField, Min(8f)] private float distanceFontSize = 18f;

    [Header("Motion")]
    [SerializeField] private bool smoothTransitions = true;
    [SerializeField, Min(0.1f)] private float smoothSpeed = 16f;
    [SerializeField, Min(0.1f)] private float fadeSpeed = 10f;

    private RectTransform markerRoot;
    private ObjectiveMarkerUI markerUI;
    private Transform objective;
    private string objectiveLabel;
    private bool hasObjective;
    private Vector2 currentAnchoredPosition;
    private float currentAlpha;
    private int lastDistanceMeters = -1;
    private bool initialized;
    private bool transitioning;
    private Coroutine markerTransitionRoutine;

    private const int TransitionBlinkCount = 6;
    private const float TransitionBlinkInterval = 0.06f;

    public Transform ActiveObjective => objective;
    public bool HasObjective => hasObjective;
    public Canvas TargetCanvas => targetCanvas;
    public ObjectiveMarkerUI MarkerUI => markerUI;
    public float ScreenMargin => edgeMargin;
    public bool ShowDistance => showDistance;

    private void Start()
    {
        EnsureInitialized();
        if (hasObjective)
            SnapToObjective();
    }

    private void OnDestroy()
    {
        if (markerRoot != null)
            Destroy(markerRoot.gameObject);
    }

    private void EnsureInitialized()
    {
        if (initialized)
            return;

        if (targetCanvas == null)
            targetCanvas = FindMarkerCanvas();
        if (targetCanvas == null)
            return;

        player = ResolvePlayer();
        worldCamera = ResolveCamera(player);

        GameObject rootObject = new GameObject("Objective Markers", typeof(RectTransform));
        markerRoot = rootObject.GetComponent<RectTransform>();
        markerRoot.SetParent(targetCanvas.transform, false);
        markerRoot.anchorMin = Vector2.zero;
        markerRoot.anchorMax = Vector2.one;
        markerRoot.offsetMin = Vector2.zero;
        markerRoot.offsetMax = Vector2.zero;
        markerRoot.pivot = new Vector2(0.5f, 0.5f);
        markerRoot.SetAsLastSibling();

        GameObject markerObject = new GameObject("Objective Marker", typeof(RectTransform));
        markerUI = markerObject.AddComponent<ObjectiveMarkerUI>();
        markerUI.Configure(markerSize, markerColor, labelFontSize, distanceFontSize,
            markerSprite, offscreenArrowSprite);
        markerUI.Build(markerRoot);
        markerUI.gameObject.SetActive(false);

        currentAnchoredPosition = Vector2.zero;
        currentAlpha = 0f;
        initialized = true;
    }

    /// <summary>Shows a single objective and updates the distance/label of the marker.</summary>
    public void SetObjective(Transform worldTarget, string displayName)
    {
        EnsureInitialized();
        if (worldTarget == null)
        {
            ClearObjective();
            return;
        }

        if (hasObjective && objective != null && objective != worldTarget)
        {
            if (markerTransitionRoutine != null)
                StopCoroutine(markerTransitionRoutine);
            markerTransitionRoutine = StartCoroutine(BlinkBeforeChangingObjective(worldTarget, displayName));
            return;
        }

        bool wasVisible = hasObjective;
        ApplyObjective(worldTarget, displayName);

        if (!wasVisible)
            SnapToObjective();
    }

    /// <summary>Hides the marker (used when the level is complete or the objective is gone).</summary>
    public void ClearObjective()
    {
        if (markerTransitionRoutine != null)
        {
            StopCoroutine(markerTransitionRoutine);
            markerTransitionRoutine = null;
        }
        transitioning = false;
        hasObjective = false;
        objective = null;
        objectiveLabel = null;
        lastDistanceMeters = -1;
    }

    private void ApplyObjective(Transform worldTarget, string displayName)
    {
        objective = worldTarget;
        objectiveLabel = displayName;
        hasObjective = true;
        lastDistanceMeters = -1;

        if (markerUI != null)
        {
            markerUI.gameObject.SetActive(true);
            markerUI.SetLabel(objectiveLabel);
        }
    }

    private IEnumerator BlinkBeforeChangingObjective(Transform worldTarget, string displayName)
    {
        transitioning = true;
        markerUI?.gameObject.SetActive(true);

        for (int i = 0; i < TransitionBlinkCount; i++)
        {
            float alpha = i % 2 == 0 ? 1f : 0f;
            markerUI?.Present(currentAnchoredPosition, true, 0f, showDistance, alpha);
            yield return new WaitForSeconds(TransitionBlinkInterval);
        }

        ApplyObjective(worldTarget, displayName);
        currentAlpha = 0f;
        transitioning = false;
        markerTransitionRoutine = null;
    }

    public void Configure(float size, Color color, float screenMargin, bool distanceVisible)
    {
        markerSize = Mathf.Max(16f, size);
        markerColor = color;
        edgeMargin = Mathf.Max(0f, screenMargin);
        showDistance = distanceVisible;
        if (markerUI != null)
            markerUI.Configure(markerSize, markerColor, labelFontSize, distanceFontSize,
                markerSprite, offscreenArrowSprite);
    }

    private void LateUpdate()
    {
        EnsureInitialized();
        if (transitioning)
            return;
        if (targetCanvas == null || markerUI == null)
            return;

        if (objective == null)
        {
            if (hasObjective)
                ClearObjective();
            FadeOut();
            return;
        }

        if (worldCamera == null)
            worldCamera = ResolveCamera(player);
        if (worldCamera == null || player == null)
        {
            FadeOut();
            return;
        }

        Vector3 worldPosition = objective.position + Vector3.up * worldHeightOffset;
        Vector3 screenPoint = worldCamera.WorldToScreenPoint(worldPosition);
        bool behind = screenPoint.z < 0f;

        // WorldToScreenPoint mirrors x/y for points behind the camera. Mirror them back
        // around the screen center so the arrow points to the true relative direction.
        Vector2 pixelPoint = new Vector2(screenPoint.x, screenPoint.y);
        if (behind)
            pixelPoint = new Vector2(Screen.width - pixelPoint.x, Screen.height - pixelPoint.y);

        RectTransform canvasRect = targetCanvas.transform as RectTransform;
        if (canvasRect == null)
        {
            FadeOut();
            return;
        }

        Camera uiCamera = targetCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : worldCamera;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                canvasRect, pixelPoint, uiCamera, out Vector2 localPoint))
        {
            FadeOut();
            return;
        }

        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                canvasRect, new Vector2(edgeMargin, edgeMargin), uiCamera, out Vector2 localMin) ||
            !RectTransformUtility.ScreenPointToLocalPointInRectangle(
                canvasRect, new Vector2(Screen.width - edgeMargin, Screen.height - edgeMargin),
                uiCamera, out Vector2 localMax))
        {
            FadeOut();
            return;
        }

        Vector2 center = (localMin + localMax) * 0.5f;
        Vector2 halfSize = new Vector2(Mathf.Abs(localMax.x - localMin.x), Mathf.Abs(localMax.y - localMin.y)) * 0.5f;

        bool onScreen = !behind &&
            pixelPoint.x >= edgeMargin && pixelPoint.x <= Screen.width - edgeMargin &&
            pixelPoint.y >= edgeMargin && pixelPoint.y <= Screen.height - edgeMargin;

        Vector2 targetPosition = localPoint;
        float arrowAngle = 0f;

        if (behind || !onScreen)
        {
            Vector2 direction = localPoint - center;
            if (direction.sqrMagnitude < 0.0001f)
                direction = behind ? Vector2.down : Vector2.up;

            // Intersect the direction ray with the inner screen rectangle.
            float scaleX = Mathf.Abs(direction.x) > 0.0001f ? halfSize.x / Mathf.Abs(direction.x) : float.PositiveInfinity;
            float scaleY = Mathf.Abs(direction.y) > 0.0001f ? halfSize.y / Mathf.Abs(direction.y) : float.PositiveInfinity;
            float scale = Mathf.Min(scaleX, scaleY);
            if (float.IsInfinity(scale) || scale <= 0f)
                scale = 1f;

            targetPosition = center + direction * scale;
            arrowAngle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg - 90f;
        }

        targetPosition.x = Mathf.Clamp(targetPosition.x, center.x - halfSize.x, center.x + halfSize.x);
        targetPosition.y = Mathf.Clamp(targetPosition.y, center.y - halfSize.y, center.y + halfSize.y);

        if (smoothTransitions && currentAlpha > 0.01f)
        {
            float blend = 1f - Mathf.Exp(-smoothSpeed * Time.deltaTime);
            currentAnchoredPosition = Vector2.Lerp(currentAnchoredPosition, targetPosition, blend);
        }
        else
        {
            currentAnchoredPosition = targetPosition;
        }

        float targetAlpha = 1f;
        currentAlpha = Mathf.MoveTowards(currentAlpha, targetAlpha, fadeSpeed * Time.deltaTime);

        int distanceMeters = Mathf.RoundToInt(Vector3.Distance(player.position, objective.position));
        if (distanceMeters != lastDistanceMeters)
        {
            lastDistanceMeters = distanceMeters;
            markerUI.SetDistance(distanceMeters);
        }

        markerUI.Present(currentAnchoredPosition, onScreen && !behind, arrowAngle, showDistance, currentAlpha);
    }

    private void FadeOut()
    {
        if (markerUI == null)
            return;

        currentAlpha = Mathf.MoveTowards(currentAlpha, 0f, fadeSpeed * Time.deltaTime);
        if (currentAlpha <= 0.001f)
        {
            markerUI.gameObject.SetActive(false);
            return;
        }

        markerUI.Present(currentAnchoredPosition, false, 0f, showDistance, currentAlpha);
    }

    private void SnapToObjective()
    {
        if (markerUI == null || objective == null)
            return;

        currentAlpha = 1f;
        currentAnchoredPosition = Vector2.zero;
        markerUI.gameObject.SetActive(true);
        markerUI.SetLabel(objectiveLabel);
    }

    private static Canvas FindMarkerCanvas()
    {
        Canvas[] canvases = FindObjectsByType<Canvas>(FindObjectsSortMode.None);
        for (int i = 0; i < canvases.Length; i++)
            if (canvases[i] != null && canvases[i].renderMode == RenderMode.ScreenSpaceOverlay &&
                canvases[i].isActiveAndEnabled)
                return canvases[i];
        return null;
    }

    private static Transform ResolvePlayer()
    {
        CharacterBehaviour character = FindFirstObjectByType<CharacterBehaviour>();
        if (character != null)
            return character.transform;

        CharController_Motor motor = FindFirstObjectByType<CharController_Motor>();
        if (motor != null)
            return motor.transform;

        GameObject tagged = GameObject.FindGameObjectWithTag("Player");
        return tagged != null ? tagged.transform : null;
    }

    private static Camera ResolveCamera(Transform playerTransform)
    {
        if (playerTransform != null)
        {
            CharacterBehaviour character = playerTransform.GetComponent<CharacterBehaviour>();
            if (character != null && character.GetCameraWorld() != null)
                return character.GetCameraWorld();
            Camera nested = playerTransform.GetComponentInChildren<Camera>(true);
            if (nested != null)
                return nested;
        }
        return Camera.main;
    }
}
