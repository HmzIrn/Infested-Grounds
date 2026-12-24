using System;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// Horror/blood themed start menu shown before the game begins.
///
/// The menu UI uses the Dark UI Kit sprite sheet texture (dark-Buttons.png)
/// loaded at runtime — no solid-color UI primitives are generated. The game is
/// paused while the menu is open. Pressing Xbox controller A, clicking the
/// START GAME button, or pressing Space/Return resumes the game. Background
/// music plays on a DontDestroyOnLoad AudioSource so it keeps playing across
/// the menu and into the game. No existing game code is modified.
/// </summary>
[DisallowMultipleComponent]
public sealed class StartMenuManager : MonoBehaviour
{
    private static StartMenuManager instance;

    [Header("Dark UI Kit Texture")]
    [Tooltip("Assign the dark-Buttons.png texture from the Dark UI Kit. " +
             "If left unassigned, the script attempts to load it from disk.")]
    [SerializeField] private Texture2D darkButtonsTexture;

    [Header("Background Music")]
    [SerializeField] private bool playBackgroundMusic = true;
    [SerializeField, Range(0f, 1f)] private float musicVolume = 0.5f;
    [SerializeField] private AudioClip musicClip;

    [Header("Layout")]
    [SerializeField, Min(0f)] private float boxWidth = 540f;
    [SerializeField, Min(0f)] private float boxHeight = 200f;
    [SerializeField] private Color bloodTint = new Color(0.5f, 0f, 0f, 1f);

    private GameObject menuCanvasInstance;
    private GameObject startButtonInstance;
    private AudioSource musicSource;
    private bool gameStarted;

    private const string DarkButtonsRelativePath =
        "kΩsmaragd/Dark Buttons/dark-Buttons.png";

    // Sprite rects from the dark-Buttons.png sprite sheet (.meta file).
    private static readonly Rect ButtonSpriteRect = new Rect(31f, 105f, 699f, 414f);
    private static readonly Rect BoxSpriteRect = new Rect(1020f, 180f, 854f, 312f);

    private Sprite buttonSprite;
    private Sprite boxSprite;

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }
        instance = this;
        DontDestroyOnLoad(gameObject);
    }

    private void Start()
    {
        if (playBackgroundMusic)
            StartBackgroundMusic();

        EnsureSpritesLoaded();
        BuildMenu();

        if (gameStarted)
            return;

        Time.timeScale = 0f;
    }

    private void StartBackgroundMusic()
    {
        musicSource = gameObject.AddComponent<AudioSource>();
        musicSource.loop = true;
        musicSource.volume = musicVolume;
        musicSource.spatialBlend = 0f;
        musicSource.playOnAwake = false;

        if (musicClip != null)
        {
            musicSource.clip = musicClip;
            musicSource.Play();
        }
        else
        {
            AudioClip clip = Resources.Load<AudioClip>("InfestedGrounds/Audio/Env_sound");
            if (clip != null)
            {
                musicSource.clip = clip;
                musicSource.Play();
            }
            else
            {
                Debug.LogWarning("StartMenuManager: no background music clip assigned and Resources/InfestedGrounds/Audio/Env_sound not found.");
            }
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void EnsureSpawned()
    {
        if (instance != null)
            return;
        GameObject go = new GameObject("StartMenuManager");
        go.AddComponent<StartMenuManager>();
    }

    private void EnsureSpritesLoaded()
    {
        if (buttonSprite != null && boxSprite != null)
            return;

        Texture2D tex = darkButtonsTexture;
        if (tex == null)
            tex = LoadTextureFromDisk(Path.Combine(Application.dataPath, DarkButtonsRelativePath));

        if (tex != null)
        {
            buttonSprite = Sprite.Create(tex, ButtonSpriteRect, new Vector2(0.5f, 0.5f), 100f);
            boxSprite = Sprite.Create(tex, BoxSpriteRect, new Vector2(0.5f, 0.5f), 100f);
        }
        else
        {
            Debug.LogWarning("StartMenuManager: Dark UI Kit texture not found. Assign dark-Buttons.png in the Inspector.");
        }
    }

    private static Texture2D LoadTextureFromDisk(string absoluteProjectPath)
    {
        try
        {
            if (!File.Exists(absoluteProjectPath))
                return null;

            byte[] bytes = File.ReadAllBytes(absoluteProjectPath);
            Texture2D tex = new Texture2D(2, 2);
            if (tex.LoadImage(bytes))
                return tex;
            Destroy(tex);
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"StartMenuManager: failed to load texture from {absoluteProjectPath}: {ex.Message}");
        }
        return null;
    }

    private void BuildMenu()
    {
        if (menuCanvasInstance != null)
            return;

        GameObject canvasObject = new GameObject("StartMenuCanvas");
        Canvas canvas = canvasObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 1000;
        canvasObject.AddComponent<CanvasScaler>();
        canvasObject.AddComponent<GraphicRaycaster>();
        menuCanvasInstance = canvasObject;

        // Full-screen dark background.
        Image bg = CreateImage("Background", canvasObject.transform, Color.black);
        Stretch(bg.rectTransform);
        bg.raycastTarget = true;

        // Title text.
        TMP_Text title = CreateText("Title", canvasObject.transform, "INFESTED GROUNDS", 44f, Color.white, TextAlignmentOptions.Center);
        RectTransform titleRect = title.rectTransform;
        titleRect.anchorMin = new Vector2(0.5f, 0.5f);
        titleRect.anchorMax = new Vector2(0.5f, 0.5f);
        titleRect.pivot = new Vector2(0.5f, 0.5f);
        titleRect.anchoredPosition = new Vector2(0f, 180f);
        titleRect.sizeDelta = new Vector2(1200f, 80f);

        // Rectangular box using Dark UI Kit box sprite.
        GameObject boxObject = new GameObject("StartBox", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        Image boxImage = boxObject.GetComponent<Image>();
        boxImage.sprite = boxSprite;
        boxImage.color = bloodTint;
        boxImage.raycastTarget = true;
        boxImage.type = Image.Type.Sliced;
        RectTransform boxRect = boxObject.GetComponent<RectTransform>();
        boxRect.SetParent(canvasObject.transform, false);
        boxRect.anchorMin = new Vector2(0.5f, 0.5f);
        boxRect.anchorMax = new Vector2(0.5f, 0.5f);
        boxRect.pivot = new Vector2(0.5f, 0.5f);
        boxRect.sizeDelta = new Vector2(boxWidth, boxHeight);
        boxRect.anchoredPosition = Vector2.zero;

        // START GAME button using Dark UI Kit button sprite.
        GameObject buttonObject = new GameObject("StartGameButton", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
        Image buttonImage = buttonObject.GetComponent<Image>();
        buttonImage.sprite = buttonSprite;
        buttonImage.color = bloodTint;
        buttonImage.raycastTarget = true;
        buttonImage.type = Image.Type.Sliced;
        Button button = buttonObject.GetComponent<Button>();
        ColorBlock colors = button.colors;
        colors.normalColor = bloodTint;
        colors.highlightedColor = new Color(0.8f, 0.1f, 0.1f, 1f);
        colors.pressedColor = new Color(0.2f, 0f, 0f, 1f);
        colors.colorMultiplier = 1f;
        colors.fadeDuration = 0.1f;
        button.colors = colors;
        button.onClick.AddListener(StartGame);

        RectTransform buttonRect = buttonObject.GetComponent<RectTransform>();
        buttonRect.SetParent(boxRect, false);
        buttonRect.anchorMin = new Vector2(0.5f, 0.5f);
        buttonRect.anchorMax = new Vector2(0.5f, 0.5f);
        buttonRect.pivot = new Vector2(0.5f, 0.5f);
        buttonRect.sizeDelta = new Vector2(boxWidth * 0.8f, boxHeight * 0.45f);
        buttonRect.anchoredPosition = Vector2.zero;

        TMP_Text buttonText = CreateText("StartGameText", buttonRect, "START GAME", 32f, Color.white, TextAlignmentOptions.Center);
        RectTransform textRect = buttonText.rectTransform;
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.pivot = new Vector2(0.5f, 0.5f);
        textRect.offsetMin = Vector2.zero;
        textRect.offsetMax = Vector2.zero;
    }

    private void Update()
    {
        if (gameStarted || menuCanvasInstance == null)
            return;

        bool aPressed = Gamepad.current != null && Gamepad.current.aButton.wasPressedThisFrame;
        bool spaceOrReturn = Keyboard.current != null &&
            (Keyboard.current.spaceKey.wasPressedThisFrame || Keyboard.current.enterKey.wasPressedThisFrame);

        if (aPressed || spaceOrReturn)
            StartGame();
    }

    public void StartGame()
    {
        gameStarted = true;
        Time.timeScale = 1f;

        if (menuCanvasInstance != null)
        {
            menuCanvasInstance.SetActive(false);
            Destroy(menuCanvasInstance);
            menuCanvasInstance = null;
        }
        if (startButtonInstance != null)
        {
            Destroy(startButtonInstance);
            startButtonInstance = null;
        }
    }

    private static Image CreateImage(string name, Transform parent, Color color)
    {
        GameObject imageObject = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        imageObject.transform.SetParent(parent, false);
        Image image = imageObject.GetComponent<Image>();
        image.sprite = Sprite.Create(Texture2D.whiteTexture, new Rect(0f, 0f, 1f, 1f), new Vector2(0.5f, 0.5f), 1f);
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    private static TMP_Text CreateText(string name, Transform parent, string text, float size, Color color, TextAlignmentOptions alignment)
    {
        GameObject textObject = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        textObject.transform.SetParent(parent, false);
        TextMeshProUGUI tmp = textObject.GetComponent<TextMeshProUGUI>();
        tmp.font = TMP_Settings.defaultFontAsset;
        tmp.fontSize = size;
        tmp.fontStyle = FontStyles.Bold;
        tmp.alignment = alignment;
        tmp.color = color;
        tmp.outlineWidth = 0.3f;
        tmp.outlineColor = Color.black;
        tmp.raycastTarget = false;
        tmp.text = text;
        return tmp;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        rect.pivot = new Vector2(0.5f, 0.5f);
    }
}
