using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Creepy story window shown in front of the player. A black panel with white
/// text appears briefly on spawn, at each checkpoint, at level completion, and
/// with a quirky insult when the player respawns after dying.
/// </summary>
[DisallowMultipleComponent]
public sealed class StoryWindow : MonoBehaviour
{
    private static StoryWindow instance;

    [Header("Story Window")]
    [SerializeField, Min(0f)] private float windowWidth = 700f;
    [SerializeField, Min(0f)] private float windowHeight = 140f;
    [SerializeField, Min(0f)] private float displaySeconds = 5f;
    [SerializeField] private Color backgroundColor = new Color(0f, 0f, 0f, 0.9f);
    [SerializeField] private Color textColor = Color.white;

    private Canvas canvas;
    private Image panel;
    private TMP_Text text;
    private string currentMessage;
    private float timer;
    private bool showing;

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }
        instance = this;
        DontDestroyOnLoad(gameObject);
        BuildWindow();
        Hide();
    }

    private void Start()
    {
        SubscribeToGameEvents();
        Show("You wake up in the dark. Something is watching...");
    }

    private void OnDestroy()
    {
        UnsubscribeFromGameEvents();
        if (instance == this)
            instance = null;
    }

    private void SubscribeToGameEvents()
    {
        CheckpointManager checkpointManager = CheckpointManager.Instance;
        if (checkpointManager != null)
            checkpointManager.PlayerRespawned += HandlePlayerRespawned;

        LevelProgressionManager progression = LevelProgressionManager.Instance;
        if (progression != null)
            progression.StateChanged += HandleProgressionChanged;
    }

    private void UnsubscribeFromGameEvents()
    {
        CheckpointManager checkpointManager = CheckpointManager.Instance;
        if (checkpointManager != null)
            checkpointManager.PlayerRespawned -= HandlePlayerRespawned;

        LevelProgressionManager progression = LevelProgressionManager.Instance;
        if (progression != null)
            progression.StateChanged -= HandleProgressionChanged;
    }

    private void Update()
    {
        if (!showing)
            return;

        timer -= Time.deltaTime;
        if (timer <= 0f)
            Hide();
    }

    private void BuildWindow()
    {
        GameObject canvasObject = new GameObject("StoryWindowCanvas");
        canvas = canvasObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 10000;
        canvasObject.AddComponent<CanvasScaler>();
        canvasObject.AddComponent<GraphicRaycaster>();

        GameObject panelObject = new GameObject("StoryPanel", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        panel = panelObject.GetComponent<Image>();
        panel.color = backgroundColor;
        panel.raycastTarget = false;
        RectTransform panelRect = panelObject.GetComponent<RectTransform>();
        panelRect.SetParent(canvasObject.transform, false);
        panelRect.anchorMin = new Vector2(0.5f, 0f);
        panelRect.anchorMax = new Vector2(0.5f, 0f);
        panelRect.pivot = new Vector2(0.5f, 0f);
        panelRect.sizeDelta = new Vector2(windowWidth, windowHeight);
        panelRect.anchoredPosition = new Vector2(0f, 120f);

        GameObject textObject = new GameObject("StoryText", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        text = textObject.GetComponent<TMP_Text>();
        text.font = TMP_Settings.defaultFontAsset;
        text.fontSize = 30f;
        text.fontStyle = FontStyles.Bold;
        text.alignment = TextAlignmentOptions.Center;
        text.color = textColor;
        text.outlineWidth = 0.3f;
        text.outlineColor = Color.black;
        text.raycastTarget = false;
        text.text = string.Empty;
        RectTransform textRect = textObject.GetComponent<RectTransform>();
        textRect.SetParent(panelRect, false);
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.pivot = new Vector2(0.5f, 0.5f);
        textRect.offsetMin = Vector2.zero;
        textRect.offsetMax = Vector2.zero;
    }

    private void Show(string message)
    {
        if (panel == null || text == null)
            return;

        currentMessage = message;
        text.text = message;
        timer = displaySeconds;
        showing = true;
        panel.gameObject.SetActive(true);
        text.gameObject.SetActive(true);
    }

    private void Hide()
    {
        showing = false;
        if (panel != null)
            panel.gameObject.SetActive(false);
        if (text != null)
            text.gameObject.SetActive(false);
    }

    private void HandleProgressionChanged(LevelProgressionManager.LevelState state)
    {
        switch (state)
        {
            case LevelProgressionManager.LevelState.Point1ToPoint2:
                Show("Checkpoint one cleared. Go to checkpoint two. Something is waiting there.");
                break;
            case LevelProgressionManager.LevelState.Point2ToPoint3:
                Show("Go to the magical orb. Collect the document from the shadows.");
                break;
            case LevelProgressionManager.LevelState.LevelCompleted:
                Show("Game finished. You survived the infested grounds.");
                break;
        }
    }

    private void HandlePlayerRespawned(CheckpointTrigger checkpoint)
    {
        Show("You are not a good player. You are a bad player. You are infected.");
    }

    /// <summary>Public entry point so other systems can force a story message.</summary>
    public static void ShowStory(string message)
    {
        if (instance != null)
            instance.Show(message);
    }
}
