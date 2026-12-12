using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using UnityEngine.InputSystem;
using TMPro;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

/// Simple Simon Says gesture game with 3 TV screens using Render Textures
public class GestureRoundManager : MonoBehaviour
{
    // Gesture enum - matches gesture_model_mine_classes.txt exactly
    public enum Gesture
    {
        palm,
        l,
        fist,
        fist_moved,
        thumb,
        index,
        ok,
        palm_moved,
        c,
        down
    }

    public enum GameMode
    {
        Classic,      // Original Simon Says: watch sequence, repeat
        Survival      // 3 lives, endless rounds, speed increases
    }

    [Header("Refs")]
    public GestureRecognizer recognizer;
    public NpcExecutioner executioner;
    public PlayerRef player;
    public Ambiance ambiance;
    [Tooltip("Global Volume for post-processing (black & white filter on game over).")]
    public Volume postProcessVolume;

    [Header("Render Cameras (your cameras that render each canvas into a Render Texture)")]
    [Tooltip("Leave empty to auto-use the Render Camera of the Timer Text's canvas.")]
    public Camera timerCamera;
    [Tooltip("Leave empty to auto-use the Render Camera of the Gesture Image's canvas.")]
    public Camera gestureCamera;
    [Tooltip("Leave empty to auto-use the Render Camera of the State Text's canvas.")]
    public Camera stateCamera;
    [Tooltip("Leave empty to auto-use the Render Camera of the Score Text's canvas.")]
    public Camera scoreCamera;
    [Tooltip("Leave empty to auto-use the Render Camera of the Time Survived Text's canvas.")]
    public Camera timeSurvivedCamera;
    [Tooltip("Force the render cameras to a solid background and render only their canvas layer.")]
    public bool cleanRenderCameras = true;
    public Color renderCameraBackground = Color.black;

    [Header("Render Textures (optional - taken from the cameras' Target Texture if set)")]
    public RenderTexture timerRT;       // shows countdown time
    public RenderTexture gestureRT;     // shows gesture sprite
    public RenderTexture stateRT;       // shows round / pass / fail
    public RenderTexture scoreRT;       // shows score
    public RenderTexture timeSurvivedRT; // shows time survived

    [Header("TV Screen Meshes (drag the 5 screen meshes here)")]
    public MeshRenderer timerScreen;        // mesh to display timerRT
    public MeshRenderer gestureScreen;      // mesh to display gestureRT
    public MeshRenderer stateScreen;        // mesh to display stateRT
    public MeshRenderer scoreScreen;        // mesh to display scoreRT
    public MeshRenderer timeSurvivedScreen; // mesh to display timeSurvivedRT

    [Header("Screen Display (tweak live in Play mode)")]
    [Tooltip("Optional. Material used for the TV screens (texture is put in _BaseMap/_MainTex/_EmissionMap). Leave empty to auto-use an Unlit shader (URP / HDRP / Built-in).")]
    public Material screenMaterialTemplate;
    public ScreenSettings timerScreenSettings = new ScreenSettings();
    public ScreenSettings gestureScreenSettings = new ScreenSettings();
    public ScreenSettings stateScreenSettings = new ScreenSettings();
    public ScreenSettings scoreScreenSettings = new ScreenSettings();
    public ScreenSettings timeSurvivedScreenSettings = new ScreenSettings();

    [Header("Optional: Custom UI Components (assign to skip auto-creation)")]
    [Tooltip("Optional: Assign your own TMP_Text for timer. Must be on a ScreenSpaceCamera canvas with the correct target texture.")]
    public TMP_Text timerText;
    [Tooltip("Optional: Assign your own TMP_Text for state/round. Must be on a ScreenSpaceCamera canvas with the correct target texture.")]
    public TMP_Text stateText;
    [Tooltip("Optional: Assign your own RawImage for gesture sprites. Must be on a ScreenSpaceCamera canvas with the correct target texture.")]
    public RawImage gestureImage;
    [Tooltip("Optional: Assign your own TMP_Text for score. Must be on a ScreenSpaceCamera canvas with the correct target texture.")]
    public TMP_Text scoreText;
    [Tooltip("Optional: Assign your own TMP_Text for time survived. Must be on a ScreenSpaceCamera canvas with the correct target texture.")]
    public TMP_Text timeSurvivedText;

    [Header("Gesture Sprites (add sprite + select gesture from dropdown)")]
    public List<GestureSprite> gestureSprites = new List<GestureSprite>();

    [Header("Game Settings")]
    public List<Gesture> gesturePool = new List<Gesture>
    {
        Gesture.palm, Gesture.fist, Gesture.index, Gesture.thumb, Gesture.ok, Gesture.c
    };

    public int startLength = 2;
    public int lengthIncrement = 1;
    public int maxLength = 8;
    public float showDuration = 1.5f;
    public float showGap = 0.3f;
    public float recallTimeStart = 30f;
    public float recallTimeEnd = 15f;
    public float recallTimePerGesture = 1.2f;
    public float countdownSeconds = 3f;
    public float betweenRounds = 1f;
    public float resultDisplaySeconds = 2f;
    public bool startOnPlay = true;
    public bool restartAfterGameOver = false;

    [Header("Game Mode")]
    public GameMode selectedMode = GameMode.Classic;
    public bool showModeMenuOnStart = true;

    [Header("Survival Mode Settings")]
    public int survivalStartingLives = 3;
    public float survivalInitialTime = 30f;
    public float survivalTimeDecreasePerRound = 1.5f;
    public float survivalMinTime = 5f;

    [Header("Scoring")]
    public int baseScorePerRound = 100;
    public int timeBonusMultiplier = 10;

    [Header("Detection (lenient)")]
    [Range(0f, 1f)] public float minConfidence = 0.35f;
    public float holdThreshold = 0.2f;
    public bool debounceRepeats = true;

    [Header("Events")]
    public UnityEvent onGameStart;
    public UnityEvent onRoundStart;
    public UnityEvent onGameOver;
    public UnityEvent onVictory;

    // Internal
    readonly List<Gesture> _sequence = new List<Gesture>();
    readonly Dictionary<Gesture, Sprite> _sprites = new Dictionary<Gesture, Sprite>();
    Coroutine _loop;
    int _round;
    int _recallIndex;
    float _recallTimer;
    string _held = "";
    float _heldTime;
    string _lastAccepted = "";
    string _lastProcessedGesture = "";
    float _lastProcessedTime = -1f;

    // Menu state
    enum MenuState { Hidden, MainMenu, ModeSelect, ConfirmStart }
    MenuState _menuState = MenuState.Hidden;
    int _menuSelection = 0;
    readonly string[] _modeNames = { "CLASSIC", "SURVIVAL" };
    readonly string[] _modeDescriptions = {
        "Watch the sequence, then repeat it.\nRounds get longer. One mistake ends the game.",
        "3 lives. Endless rounds.\nTime decreases each round. Survive as long as you can."
    };
    float _menuAnimTime = 0f;

    // Screen runtime data (material + UV-remapped mesh copy per TV)
    class ScreenRuntime
    {
        public Material[] originalMats;
        public Material mat;
        public MeshFilter filter;
        public Mesh originalMesh;
        public Mesh uvMesh;
        public int index;
        public bool warnedNotReadable;
    }
    readonly Dictionary<MeshRenderer, ScreenRuntime> _screens = new Dictionary<MeshRenderer, ScreenRuntime>();
    bool _screensReady, _screensDirty;

    // UI components on the off-screen canvases
    TMP_Text _timerText, _stateText, _scoreText, _timeSurvivedText;
    RawImage _gestureImage;

    readonly Color _green = new Color(0.2f, 1f, 0.3f, 1f);
    readonly Color _red = new Color(1f, 0.2f, 0.1f, 1f);
    readonly Color _yellow = new Color(1f, 0.9f, 0.2f, 1f);
    readonly Color _white = Color.white;

    void Awake()
    {
        foreach (var gs in gestureSprites)
            if (gs != null && gs.sprite != null)
                _sprites[gs.gesture] = gs.sprite;
    }

    void Start()
    {
        if (recognizer == null) recognizer = FindFirstObjectByType<GestureRecognizer>();
        if (executioner == null) executioner = FindFirstObjectByType<NpcExecutioner>();
        if (player == null) player = FindFirstObjectByType<PlayerRef>();

        ResolveCamerasFromCanvases();
        SetupRenderTextures();
        SetupCanvases();
        ApplyRenderTexturesToScreens();
        _screensReady = true;

        // Make sure the game-over filter is off when the scene (re)loads
        if (postProcessVolume != null) postProcessVolume.weight = 0f;

        if (startOnPlay)
        {
            if (showModeMenuOnStart)
                ShowMainMenu();
            else
                StartGame();
        }
    }

    void OnValidate() { _screensDirty = true; }

    void Update()
    {
        // Live orientation tweaking from the Inspector while playing
        if (_screensReady && _screensDirty)
        {
            _screensDirty = false;
            ApplyRenderTexturesToScreens();
        }

        // Menu input handling
        if (_menuState != MenuState.Hidden && recognizer != null && recognizer.HandTracked)
        {
            HandleMenuInput();
        }

        // Animate menu
        if (_menuState != MenuState.Hidden)
        {
            _menuAnimTime += Time.deltaTime;
        }
    }

    // Use the Render Camera of your own canvases if no camera was assigned
    void ResolveCamerasFromCanvases()
    {
        Debug.Log("[GestureRoundManager] Resolving cameras from canvases...");
        if (timerCamera == null && timerText != null && timerText.canvas != null) { timerCamera = timerText.canvas.worldCamera; Debug.Log($"[GestureRoundManager] timerCamera auto-resolved from timerText canvas: {timerCamera?.name}"); }
        if (gestureCamera == null && gestureImage != null && gestureImage.canvas != null) { gestureCamera = gestureImage.canvas.worldCamera; Debug.Log($"[GestureRoundManager] gestureCamera auto-resolved from gestureImage canvas: {gestureCamera?.name}"); }
        if (stateCamera == null && stateText != null && stateText.canvas != null) { stateCamera = stateText.canvas.worldCamera; Debug.Log($"[GestureRoundManager] stateCamera auto-resolved from stateText canvas: {stateCamera?.name}"); }
        if (scoreCamera == null && scoreText != null && scoreText.canvas != null) { scoreCamera = scoreText.canvas.worldCamera; Debug.Log($"[GestureRoundManager] scoreCamera auto-resolved from scoreText canvas: {scoreCamera?.name}"); }
        if (timeSurvivedCamera == null && timeSurvivedText != null && timeSurvivedText.canvas != null) { timeSurvivedCamera = timeSurvivedText.canvas.worldCamera; Debug.Log($"[GestureRoundManager] timeSurvivedCamera auto-resolved from timeSurvivedText canvas: {timeSurvivedCamera?.name}"); }

        // Prevent camera reuse — each screen must have its own camera
        var used = new HashSet<Camera>();
        if (timerCamera != null && !used.Add(timerCamera)) { Debug.LogWarning($"[GestureRoundManager] timerCamera ({timerCamera.name}) is used by another screen; creating dedicated camera"); timerCamera = null; }
        if (gestureCamera != null && !used.Add(gestureCamera)) { Debug.LogWarning($"[GestureRoundManager] gestureCamera ({gestureCamera.name}) is used by another screen; creating dedicated camera"); gestureCamera = null; }
        if (stateCamera != null && !used.Add(stateCamera)) { Debug.LogWarning($"[GestureRoundManager] stateCamera ({stateCamera.name}) is used by another screen; creating dedicated camera"); stateCamera = null; }
        if (scoreCamera != null && !used.Add(scoreCamera)) { Debug.LogWarning($"[GestureRoundManager] scoreCamera ({scoreCamera.name}) is used by another screen; creating dedicated camera"); scoreCamera = null; }
        if (timeSurvivedCamera != null && !used.Add(timeSurvivedCamera)) { Debug.LogWarning($"[GestureRoundManager] timeSurvivedCamera ({timeSurvivedCamera.name}) is used by another screen; creating dedicated camera"); timeSurvivedCamera = null; }
    }

    void SetupRenderTextures()
    {
        Debug.Log("[GestureRoundManager] Setting up Render Textures...");
        timerRT = ResolveRT(timerCamera, timerRT, 512, 256, "TimerRT", timerText != null ? timerText.gameObject.layer : -1);
        gestureRT = ResolveRT(gestureCamera, gestureRT, 512, 512, "GestureRT", gestureImage != null ? gestureImage.gameObject.layer : -1);
        stateRT = ResolveRT(stateCamera, stateRT, 512, 256, "StateRT", stateText != null ? stateText.gameObject.layer : -1);
        scoreRT = ResolveRT(scoreCamera, scoreRT, 512, 256, "ScoreRT", scoreText != null ? scoreText.gameObject.layer : -1);
        timeSurvivedRT = ResolveRT(timeSurvivedCamera, timeSurvivedRT, 512, 256, "TimeSurvivedRT", timeSurvivedText != null ? timeSurvivedText.gameObject.layer : -1);
        Debug.Log($"[GestureRoundManager] TimerCam={timerCamera?.name}, GestureCam={gestureCamera?.name}, StateCam={stateCamera?.name}, ScoreCam={scoreCamera?.name}, TimeSurvivedCam={timeSurvivedCamera?.name}");
    }

    // Camera's Target Texture wins; otherwise the assigned RT is given to the camera; otherwise one is created
    RenderTexture ResolveRT(Camera cam, RenderTexture rt, int w, int h, string name, int uiLayer)
    {
        if (cam != null && cam.targetTexture != null) rt = cam.targetTexture;
        if (rt == null) rt = new RenderTexture(w, h, 16, RenderTextureFormat.ARGB32) { name = name };
        if (!rt.IsCreated()) rt.Create();

        if (cam != null)
        {
            cam.targetTexture = rt;
            var listener = cam.GetComponent<AudioListener>();
            if (listener != null) listener.enabled = false; // RT cameras shouldn't hear

            if (cleanRenderCameras)
            {
                // Black background + only the UI, so the room / skybox doesn't bleed into the TV
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = renderCameraBackground;
                if (uiLayer >= 0) cam.cullingMask = 1 << uiLayer;
            }
        }
        return rt;
    }

    void SetupCanvases()
    {
        // Timer
        if (timerText != null)
        {
            _timerText = timerText;
            _timerCamera = timerText.canvas.worldCamera;
            _autoTimer = false;
        }
        else
        {
            _timerText = CreateCanvasWithCamera("TimerCanvas", timerRT, 80, _white, out _timerCamera);
            _autoTimer = true;
        }

        // Gesture
        if (gestureImage != null)
        {
            _gestureImage = gestureImage;
            _gestureCamera = gestureImage.canvas.worldCamera;
            _autoGesture = false;
        }
        else
        {
            _gestureImage = CreateRawImageCanvasWithCamera("GestureCanvas", gestureRT, out _gestureCamera);
            _autoGesture = true;
        }

        // State
        if (stateText != null)
        {
            _stateText = stateText;
            _stateCamera = stateText.canvas.worldCamera;
            _autoState = false;
        }
        else
        {
            _stateText = CreateCanvasWithCamera("StateCanvas", stateRT, 72, _white, out _stateCamera);
            _autoState = true;
        }

        // Score
        if (scoreText != null)
        {
            _scoreText = scoreText;
            _scoreCamera = scoreText.canvas.worldCamera;
            _autoScore = false;
        }
        else
        {
            _scoreText = CreateCanvasWithCamera("ScoreCanvas", scoreRT, 60, _white, out _scoreCamera);
            _autoScore = true;
        }

        // Time Survived
        if (timeSurvivedText != null)
        {
            _timeSurvivedText = timeSurvivedText;
            _timeSurvivedCamera = timeSurvivedText.canvas.worldCamera;
            _autoTimeSurvived = false;
        }
        else
        {
            _timeSurvivedText = CreateCanvasWithCamera("TimeSurvivedCanvas", timeSurvivedRT, 60, _white, out _timeSurvivedCamera);
            _autoTimeSurvived = true;
        }
    }

    Camera _timerCamera, _gestureCamera, _stateCamera, _scoreCamera, _timeSurvivedCamera;
    bool _autoTimer, _autoGesture, _autoState, _autoScore, _autoTimeSurvived;

    TMP_Text CreateCanvasWithCamera(string name, RenderTexture targetRT, int fontSize, Color color, out Camera cam)
    {
        var canvasGO = new GameObject(name + "_Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasGO.transform.SetParent(transform, false);
        canvasGO.hideFlags = HideFlags.HideInHierarchy;
        canvasGO.layer = 5; // Unity's default UI layer

        var canvas = canvasGO.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceCamera;
        canvas.worldCamera = null; // will set after camera created
        canvas.planeDistance = 1f;

        var scaler = canvasGO.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
        scaler.scaleFactor = 1f;
        scaler.referencePixelsPerUnit = 100f;

        var rt = canvasGO.GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(targetRT.width, targetRT.height);

        // Camera for this canvas
        var camGO = new GameObject(name + "_Cam", typeof(Camera));
        camGO.transform.SetParent(transform, false);
        camGO.hideFlags = HideFlags.HideInHierarchy;
        cam = camGO.GetComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = Color.black; // opaque, so the screen is solid black behind the content
        cam.cullingMask = 1 << canvasGO.layer;
        cam.targetTexture = targetRT;
        cam.orthographic = true;
        cam.orthographicSize = targetRT.height * 0.5f * 0.01f; // adjust for 100 pixels per unit
        cam.nearClipPlane = 0.01f;
        cam.farClipPlane = 10f;
        cam.transform.position = new Vector3(0, 0, -1f);
        cam.transform.rotation = Quaternion.identity;

        canvas.worldCamera = cam;

        // Text
        var txtGO = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
        txtGO.transform.SetParent(canvasGO.transform, false);
        txtGO.layer = canvasGO.layer;
        var txtRT = txtGO.GetComponent<RectTransform>();
        txtRT.anchorMin = Vector2.zero; txtRT.anchorMax = Vector2.one;
        txtRT.offsetMin = new Vector2(50, 50); txtRT.offsetMax = new Vector2(-50, -50);

        var tmp = txtGO.GetComponent<TextMeshProUGUI>();
        tmp.fontSize = fontSize;
        tmp.color = color;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.enableAutoSizing = true;
        tmp.fontSizeMin = 12; tmp.fontSizeMax = fontSize * 2;
        tmp.raycastTarget = false;

        return tmp;
    }

    RawImage CreateRawImageCanvasWithCamera(string name, RenderTexture targetRT, out Camera cam)
    {
        var canvasGO = new GameObject(name + "_Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasGO.transform.SetParent(transform, false);
        canvasGO.hideFlags = HideFlags.HideInHierarchy;
        canvasGO.layer = 5; // Unity's default UI layer

        var canvas = canvasGO.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceCamera;
        canvas.planeDistance = 1f;

        var scaler = canvasGO.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
        scaler.scaleFactor = 1f;
        scaler.referencePixelsPerUnit = 100f;

        var rt = canvasGO.GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(targetRT.width, targetRT.height);

        var camGO = new GameObject(name + "_Cam", typeof(Camera));
        camGO.transform.SetParent(transform, false);
        camGO.hideFlags = HideFlags.HideInHierarchy;
        cam = camGO.GetComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = Color.black; // opaque, so the screen is solid black behind the content
        cam.cullingMask = 1 << canvasGO.layer;
        cam.targetTexture = targetRT;
        cam.orthographic = true;
        cam.orthographicSize = targetRT.height * 0.5f * 0.01f;
        cam.nearClipPlane = 0.01f;
        cam.farClipPlane = 10f;
        cam.transform.position = new Vector3(0, 0, -1f);
        cam.transform.rotation = Quaternion.identity;

        canvas.worldCamera = cam;

        var imgGO = new GameObject("RawImage", typeof(RectTransform), typeof(RawImage));
        imgGO.transform.SetParent(canvasGO.transform, false);
        imgGO.layer = canvasGO.layer;
        var imgRT = imgGO.GetComponent<RectTransform>();
        imgRT.anchorMin = Vector2.zero; imgRT.anchorMax = Vector2.one;
        imgRT.offsetMin = Vector2.zero; imgRT.offsetMax = Vector2.zero;

        var img = imgGO.GetComponent<RawImage>();
        img.raycastTarget = false;
        return img;
    }

    void ApplyRenderTexturesToScreens()
    {
        // Prevent duplicate mesh assignments
        var usedMeshes = new HashSet<MeshRenderer>();
        void TryApply(MeshRenderer screen, RenderTexture rt, ScreenSettings s, string label)
        {
            if (screen == null)
            {
                Debug.Log($"[GestureRoundManager] {label} screen is null — skipping");
                return;
            }
            if (!usedMeshes.Add(screen))
            {
                Debug.LogError($"[GestureRoundManager] {label} screen ({screen.name}) is already used by another screen! Check inspector assignments.");
                return;
            }
            Debug.Log($"[GestureRoundManager] Applying {label} RT ({rt?.name}) to {screen.name} (mat index {ResolveMaterialIndex(screen.sharedMaterials, s?.materialIndex ?? -1)})");
            ApplyScreen(screen, rt, s);
        }

        TryApply(timerScreen, timerRT, timerScreenSettings, "Timer");
        TryApply(gestureScreen, gestureRT, gestureScreenSettings, "Gesture");
        TryApply(stateScreen, stateRT, stateScreenSettings, "State");
        TryApply(scoreScreen, scoreRT, scoreScreenSettings, "Score");
        TryApply(timeSurvivedScreen, timeSurvivedRT, timeSurvivedScreenSettings, "TimeSurvived");
    }

    // Puts the RT on the screen slot with a clean unlit material, then remaps the
    // screen's UVs so the whole RT fills the glass (centered) with your orientation.
    void ApplyScreen(MeshRenderer screen, RenderTexture rt, ScreenSettings s)
    {
        if (screen == null || rt == null || s == null) return;

        if (!_screens.TryGetValue(screen, out var r))
        {
            r = new ScreenRuntime();
            r.originalMats = screen.sharedMaterials;
            if (r.originalMats == null || r.originalMats.Length == 0) r.originalMats = new Material[1];
            r.filter = screen.GetComponent<MeshFilter>();
            if (r.filter != null) r.originalMesh = r.filter.sharedMesh;
            _screens[screen] = r;
        }

        r.index = ResolveMaterialIndex(r.originalMats, s.materialIndex);

        if (r.mat == null) r.mat = CreateScreenMaterial(rt.name);
        if (r.mat == null) return;

        // Orientation: mesh UV remap (full control); falls back to texture tiling if mesh isn't readable
        Vector2 tScale = Vector2.one, tOffset = Vector2.zero;
        if (!ApplyScreenUVs(r, s, screen.name))
        {
            Vector2 z = new Vector2(Mathf.Max(0.01f, s.zoom * s.stretch.x), Mathf.Max(0.01f, s.zoom * s.stretch.y));
            tScale = new Vector2((s.flipX ? -1f : 1f) / z.x, (s.flipY ? -1f : 1f) / z.y);
            tOffset = new Vector2(0.5f - 0.5f * tScale.x, 0.5f - 0.5f * tScale.y) - s.offset;
        }
        SetScreenTexture(r.mat, rt, tScale, tOffset);

        var mats = (Material[])r.originalMats.Clone();
        mats[r.index] = r.mat;
        screen.sharedMaterials = mats;
    }

    bool ApplyScreenUVs(ScreenRuntime r, ScreenSettings s, string screenName)
    {
        if (r.filter == null || r.originalMesh == null) return false;
        if (!r.originalMesh.isReadable)
        {
            if (!r.warnedNotReadable)
            {
                Debug.LogWarning($"[GestureRoundManager] '{screenName}' mesh isn't Read/Write enabled. Enable it in the model's import settings for Rotation + Auto Fit. Using tiling fallback (flip/zoom/offset only).");
                r.warnedNotReadable = true;
            }
            return false;
        }

        var uvs = new List<Vector2>();
        r.originalMesh.GetUVs(0, uvs);
        if (uvs.Count == 0) return false;

        if (r.uvMesh == null)
        {
            r.uvMesh = Instantiate(r.originalMesh);
            r.uvMesh.name = r.originalMesh.name + "_ScreenUV";
            r.filter.sharedMesh = r.uvMesh;
        }

        // Vertices belonging to the screen submesh (or the whole mesh if it's a single submesh)
        var used = new HashSet<int>();
        if (r.originalMesh.subMeshCount > 1 && r.index < r.originalMesh.subMeshCount)
            foreach (int t in r.originalMesh.GetTriangles(r.index)) used.Add(t);
        if (used.Count == 0)
            for (int i = 0; i < uvs.Count; i++) used.Add(i);

        // Bounds of the screen's UV island -> normalized to 0..1 so the RT fills it centered
        Vector2 min = Vector2.zero, max = Vector2.one;
        if (s.autoFitUVs)
        {
            min = new Vector2(float.MaxValue, float.MaxValue);
            max = new Vector2(float.MinValue, float.MinValue);
            foreach (int i in used) { min = Vector2.Min(min, uvs[i]); max = Vector2.Max(max, uvs[i]); }
        }
        Vector2 size = max - min;
        if (size.x < 1e-6f) size.x = 1f;
        if (size.y < 1e-6f) size.y = 1f;

        Vector2 zoom = new Vector2(Mathf.Max(0.01f, s.zoom * s.stretch.x), Mathf.Max(0.01f, s.zoom * s.stretch.y));
        int steps = (int)s.rotation;

        foreach (int i in used)
        {
            Vector2 p = new Vector2((uvs[i].x - min.x) / size.x, (uvs[i].y - min.y) / size.y) - new Vector2(0.5f, 0.5f);
            if (s.flipX) p.x = -p.x;
            if (s.flipY) p.y = -p.y;
            for (int k = 0; k < steps; k++) p = new Vector2(p.y, -p.x); // 90° per step
            p = new Vector2(p.x / zoom.x, p.y / zoom.y);
            uvs[i] = p + new Vector2(0.5f, 0.5f) - s.offset;
        }

        r.uvMesh.SetUVs(0, uvs);
        return true;
    }

    int ResolveMaterialIndex(Material[] mats, int requested)
    {
        if (requested >= 0 && requested < mats.Length) return requested;
        for (int i = 0; i < mats.Length; i++)
            if (mats[i] != null && mats[i].name.ToLower().Contains("screen"))
                return i;
        return 0;
    }

    Material CreateScreenMaterial(string rtName)
    {
        Material m;
        if (screenMaterialTemplate != null)
        {
            m = new Material(screenMaterialTemplate);
        }
        else
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
            if (sh == null) sh = Shader.Find("HDRP/Unlit");
            if (sh == null) sh = Shader.Find("Unlit/Texture");
            if (sh == null)
            {
                Debug.LogWarning("[GestureRoundManager] No unlit shader found. Assign 'Screen Material Template'.");
                return null;
            }
            m = new Material(sh);
        }
        m.name = rtName + "_ScreenMat";
        foreach (var c in new[] { "_BaseColor", "_Color", "_UnlitColor" })
            if (m.HasProperty(c)) m.SetColor(c, Color.white);
        return m;
    }

    void SetScreenTexture(Material m, RenderTexture rt, Vector2 scale, Vector2 offset)
    {
        foreach (var p in new[] { "_BaseMap", "_MainTex", "_UnlitColorMap", "_EmissionMap" })
        {
            if (!m.HasProperty(p)) continue;
            m.SetTexture(p, rt);
            m.SetTextureScale(p, scale);
            m.SetTextureOffset(p, offset);
        }
    }

    void OnDestroy()
    {
        StopGame();
        if (_autoTimer && _timerCamera != null) Destroy(_timerCamera.gameObject);
        if (_autoGesture && _gestureCamera != null) Destroy(_gestureCamera.gameObject);
        if (_autoState && _stateCamera != null) Destroy(_stateCamera.gameObject);
        if (_autoScore && _scoreCamera != null) Destroy(_scoreCamera.gameObject);
        if (_autoTimeSurvived && _timeSurvivedCamera != null) Destroy(_timeSurvivedCamera.gameObject);

        foreach (var kv in _screens)
        {
            var r = kv.Value;
            if (r.filter != null && r.originalMesh != null) r.filter.sharedMesh = r.originalMesh;
            if (kv.Key != null && r.originalMats != null) kv.Key.sharedMaterials = r.originalMats;
            if (r.uvMesh != null) Destroy(r.uvMesh);
            if (r.mat != null) Destroy(r.mat);
        }
        _screens.Clear();
    }

    public void StartGame()
    {
        StopGame();
        _round = 0;
        _loop = StartCoroutine(GameLoop());
    }

    public void StopGame()
    {
        if (_loop != null) StopCoroutine(_loop);
        _loop = null;
        ClearScreens();
        HideMenu();
    }

    // ─── Menu System ───

    void ShowMainMenu()
    {
        _menuState = MenuState.MainMenu;
        _menuSelection = (int)selectedMode;
        _menuAnimTime = 0f;
        _menuSelection = Mathf.Clamp(_menuSelection, 0, _modeNames.Length - 1);
        UpdateMenuDisplay();
        if (ambiance != null) ambiance.PlayNormal();
    }

    void HideMenu()
    {
        _menuState = MenuState.Hidden;
    }

    void UpdateMenuDisplay()
    {
        if (_menuState == MenuState.Hidden) return;

        // State screen: main menu
        string title = _menuState == MenuState.MainMenu ? "PICK A GAME MODE" : "CONFIRM START";
        SetState(title, _yellow);

        // Gesture screen: show current mode preview
        if (_menuState == MenuState.MainMenu)
        {
            string desc = _modeDescriptions[_menuSelection];
            SetGesture((Gesture)(-1)); // Clear gesture image
            // We'll use state text for description too
        }
        else if (_menuState == MenuState.ConfirmStart)
        {
            SetState($"START {_modeNames[_menuSelection]}?", _yellow);
        }

        // Timer screen: animated hint
        SetTimer(_menuState == MenuState.MainMenu
            ? "PALM = SELECT   FIST = BACK"
            : "PALM = CONFIRM   FIST = CANCEL");

        // Score screen: mode info
        if (_menuState == MenuState.MainMenu)
        {
            string info = _menuSelection == 0
                ? "CLASSIC\nSimon Says memory game\nRounds get longer"
                : "SURVIVAL\n3 lives, endless rounds\nTime speeds up";
            SetScore(info);
        }
        else
        {
            SetScore(""); // Clear during confirm
        }

        // Time Survived screen: decorative
        SetTimeSurvived("HAND TRACKING VR");
    }

    void HandleMenuInput()
    {
        string detected = ReadGesture();
        if (string.IsNullOrEmpty(detected)) return;

        // Debounce
        if (Time.time - _lastProcessedTime < 0.4f && detected.Equals(_lastProcessedGesture, StringComparison.OrdinalIgnoreCase))
            return;

        if (_menuState == MenuState.MainMenu)
        {
            if (detected.Equals("palm", StringComparison.OrdinalIgnoreCase))
            {
                // Select current mode and go to confirm
                selectedMode = (GameMode)_menuSelection;
                _menuState = MenuState.ConfirmStart;
                _lastProcessedGesture = detected;
                _lastProcessedTime = Time.time;
                UpdateMenuDisplay();
            }
            else if (detected.Equals("fist", StringComparison.OrdinalIgnoreCase))
            {
                // Fist does nothing in main menu (no back)
            }
            else if (detected.Equals("thumb", StringComparison.OrdinalIgnoreCase) ||
                     detected.Equals("index", StringComparison.OrdinalIgnoreCase))
            {
                // Cycle selection up/down
                int dir = detected.Equals("thumb", StringComparison.OrdinalIgnoreCase) ? 1 : -1;
                _menuSelection = (_menuSelection + dir + _modeNames.Length) % _modeNames.Length;
                _lastProcessedGesture = detected;
                _lastProcessedTime = Time.time;
                UpdateMenuDisplay();
            }
        }
        else if (_menuState == MenuState.ConfirmStart)
        {
            if (detected.Equals("palm", StringComparison.OrdinalIgnoreCase))
            {
                // Confirm and start game
                _lastProcessedGesture = detected;
                _lastProcessedTime = Time.time;
                HideMenu();
                StartGameMode(selectedMode);
            }
            else if (detected.Equals("fist", StringComparison.OrdinalIgnoreCase))
            {
                // Cancel, back to menu
                _menuState = MenuState.MainMenu;
                _lastProcessedGesture = detected;
                _lastProcessedTime = Time.time;
                UpdateMenuDisplay();
            }
        }
    }

    void StartGameMode(GameMode mode)
    {
        selectedMode = mode;
        StopGame();
        _round = 0;
        _loop = StartCoroutine(GameLoop());
    }

    IEnumerator GameLoop()
    {
        onGameStart?.Invoke();
        player?.ResetRun();
        if (ambiance != null) ambiance.PlayNormal();

        yield return Countdown();

        // Survival mode state
        int lives = survivalStartingLives;
        float currentRecallTime = survivalInitialTime;

        while (true)
        {
            _round++;
            int len;

            if (selectedMode == GameMode.Classic)
            {
                len = Mathf.Min(startLength + (_round - 1) * lengthIncrement, maxLength);
            }
            else // Survival
            {
                len = Mathf.Min(2 + (_round - 1), 6); // 2 to 6 gestures
            }

            GenerateSequence(len);

            onRoundStart?.Invoke();
            if (ambiance != null) ambiance.OnRoundStart();

            yield return ShowPhase();

            bool passed = false;
            yield return RecallPhase(result => passed = result);

            if (passed)
            {
                if (ambiance != null) ambiance.OnRoundWin();
                yield return ShowResult(true);

                if (player != null)
                {
                    player.UpdateRunTime();
                    SetScore($"Score: {player.Score}");
                    SetTimeSurvived($"Time: {player.CurrentRunTime:F1}s");
                }
                yield return new WaitForSeconds(1.5f);

                if (selectedMode == GameMode.Classic)
                {
                    if (len >= maxLength)
                    {
                        onVictory?.Invoke();
                        yield return ShowVictory();
                        if (restartAfterGameOver) { yield return new WaitForSeconds(betweenRounds); player?.ResetRun(); _round = 0; continue; }
                        break;
                    }
                }
                else // Survival: decrease time, continue
                {
                    currentRecallTime = Mathf.Max(survivalMinTime, currentRecallTime - survivalTimeDecreasePerRound);
                }
            }
            else
            {
                if (ambiance != null) ambiance.OnRoundFail();
                yield return ShowResult(false);

                if (selectedMode == GameMode.Classic)
                {
                    onGameOver?.Invoke();
                    if (ambiance != null) ambiance.OnGameOverSting();
                    yield return GameOverSequence();
                    if (restartAfterGameOver) { yield return new WaitForSeconds(betweenRounds); player?.ResetRun(); _round = 0; continue; }
                    break;
                }
                else // Survival: lose a life
                {
                    lives--;
                    if (lives <= 0)
                    {
                        onGameOver?.Invoke();
                        if (ambiance != null) ambiance.OnGameOverSting();
                        yield return GameOverSequence();
                        if (restartAfterGameOver) { yield return new WaitForSeconds(betweenRounds); player?.ResetRun(); _round = 0; continue; }
                        break;
                    }
                    else
                    {
                        // Show lives remaining
                        SetState($"LIVES LEFT: {lives}", _red);
                        yield return new WaitForSeconds(2f);
                    }
                }
            }

            yield return new WaitForSeconds(betweenRounds);
        }
        _loop = null;
    }

    IEnumerator Countdown()
    {
        ClearScreens();
        SetState("GET READY", _yellow);
        for (int i = Mathf.CeilToInt(countdownSeconds); i > 0; i--)
        {
            SetTimer(i.ToString());
            yield return new WaitForSeconds(1f);
        }
        SetTimer("");
        SetState("", _white);
    }

    IEnumerator ShowPhase()
    {
        SetState("WATCH", _yellow);

        foreach (Gesture g in _sequence)
        {
            SetGesture(g);
            SetState(g.ToString().ToUpper(), _yellow);
            yield return new WaitForSeconds(showDuration);

            ClearGesture();
            SetState("", _yellow);
            yield return new WaitForSeconds(showGap);
        }
        ClearGesture();
    }

    IEnumerator RecallPhase(System.Action<bool> done)
    {
        _recallIndex = 0;
        _held = "";
        _heldTime = 0f;
        _lastAccepted = "";

        // Calculate recall time based on game mode
        float currentRecallTime;
        if (selectedMode == GameMode.Classic)
        {
            float progress = maxLength > 1 ? Mathf.Clamp01((float)(_round - 1) / (maxLength - 1)) : 0f;
            currentRecallTime = Mathf.Lerp(recallTimeStart, recallTimeEnd, progress);
        }
        else // Survival
        {
            currentRecallTime = Mathf.Max(survivalMinTime, survivalInitialTime - (_round - 1) * survivalTimeDecreasePerRound);
        }

        _recallTimer = currentRecallTime + _sequence.Count * recallTimePerGesture;
        float roundStartTime = _recallTimer;

        string modePrefix = selectedMode == GameMode.Survival ? "SURVIVAL " : "";
        SetState($"{modePrefix}ROUND {_round} — YOUR TURN", _yellow);

        while (true)
        {
            _recallTimer -= Time.deltaTime;
            SetTimer(_recallTimer.ToString("0.0"));

            // Update score/time survived display
            if (player != null)
            {
                player.UpdateRunTime();
                SetScore($"Score: {player.Score}");
                SetTimeSurvived($"Time: {player.CurrentRunTime:F1}s");
            }

            // Check for low-time music transition
            if (ambiance != null) ambiance.CheckLowTime(_recallTimer);

            if (_recallTimer <= 0f) { done(false); yield break; }

            string detected = ReadGesture();

            if (!string.IsNullOrEmpty(detected))
            {
                // Debounce the last processed gesture (correct OR wrong) for 0.3s
                // so user must release/change gesture before next detection
                if (Time.time - _lastProcessedTime < 0.3f && detected.Equals(_lastProcessedGesture, System.StringComparison.OrdinalIgnoreCase))
                {
                    // Ignore - same gesture too soon after processing
                }
                else if (debounceRepeats && detected.Equals(_lastAccepted, System.StringComparison.OrdinalIgnoreCase))
                {
                    // Ignore - same as last accepted correct gesture
                }
                else
                {
                    if (!detected.Equals(_held, System.StringComparison.OrdinalIgnoreCase))
                    {
                        _held = detected;
                        _heldTime = 0f;
                    }
                    else
                    {
                        _heldTime += Time.deltaTime;
                    }

                    if (_heldTime >= holdThreshold)
                    {
                        Gesture expected = _sequence[_recallIndex];
                        _held = "";
                        _heldTime = 0f;

                        if (detected.Equals(expected.ToString(), System.StringComparison.OrdinalIgnoreCase))
                        {
                            // CORRECT - award score based on time remaining
                            _lastAccepted = detected;
                            _lastProcessedGesture = detected;
                            _lastProcessedTime = Time.time;
                            _recallIndex++;

                            if (player != null)
                            {
                                float timeLeft = Mathf.Max(0f, _recallTimer);
                                int timeBonus = Mathf.RoundToInt(timeLeft * timeBonusMultiplier);
                                int roundScore = baseScorePerRound + timeBonus;
                                player.AddScore(roundScore);
                                SetScore($"Score: {player.Score}");
                            }

                            SetState("Correct " + detected.ToUpper(), _green);

                            if (_recallIndex >= _sequence.Count) { done(true); yield break; }
                        }
                        else
                        {
                            // WRONG - flash and penalize time
                            _lastProcessedGesture = detected;
                            _lastProcessedTime = Time.time;
                            SetState("Wrong " + detected.ToUpper(), _red);
                            _recallTimer = Mathf.Max(0f, _recallTimer - 0.5f);
                        }
                    }
                }
            }
            else
            {
                // Neutral pose detected - clear held gesture so next gesture starts fresh
                _held = "";
                _heldTime = 0f;
            }

            yield return null;
        }
    }

    IEnumerator ShowResult(bool passed)
    {
        SetState(passed ? "PASS" : "FAIL", passed ? _green : _red);
        yield return new WaitForSeconds(resultDisplaySeconds);
    }

    IEnumerator ShowVictory()
    {
        SetState("VICTORY!", _green);
        yield return new WaitForSeconds(3f);
    }

    IEnumerator GameOverSequence()
    {
        // 1. Show GAME OVER briefly
        SetState("GAME OVER", _red);
        ClearGesture();
        SetTimer("");
        yield return new WaitForSeconds(1.5f);

        // 2. Run executioner (walk -> aim -> shoot -> red post-process on the shot)
        if (executioner != null)
        {
            bool shotFired = false;
            System.Action onShot = () => { shotFired = true; ApplyBloodFilter(); };
            executioner.onShot += onShot;
            yield return executioner.Execute(player);
            executioner.onShot -= onShot;

            if (!shotFired) yield return ApplyBloodFilterRoutine(); // safety net: only after the sequence finishes
            else yield return ApplyBloodFilterRoutine(); // wait for the fade-in to finish
        }
        else
        {
            yield return new WaitForSeconds(0.6f);
            yield return ApplyBloodFilterRoutine();
        }

        // 4. Show final message with score and time survived
        if (player != null)
        {
            player.UpdateRunTime();
            bool newHighScore = player.EndRun(_round - 1);
            SetState("Thank you for playing", _white);
            SetScore($"Final Score: {player.Score}\nRounds: {player.RoundsCleared}\nBest: {player.HighScore} (Rounds: {player.BestRounds})");
            SetTimeSurvived($"Time: {player.CurrentRunTime:F1}s\nBest Time: {player.BestTime:F1}s");
        }
        else
        {
            SetState("Thank you for playing", _white);
        }
        ClearGesture();
        SetTimer("Press any button or show Thumbs Up to replay");

        // 5. Wait for input to restart (keyboard/mouse OR thumbs up gesture)
        while (true)
        {
            bool keyPressed = Keyboard.current.anyKey.wasPressedThisFrame || Mouse.current.leftButton.wasPressedThisFrame || Mouse.current.rightButton.wasPressedThisFrame || Mouse.current.middleButton.wasPressedThisFrame;
            bool thumbsUp = recognizer != null && recognizer.CurrentGesture != null && recognizer.CurrentGesture.Equals("thumb", System.StringComparison.OrdinalIgnoreCase) && recognizer.Confidence >= minConfidence;
            if (keyPressed || thumbsUp)
                break;
            yield return null;
        }

        // 6. Restart: reload the whole scene (everything back to the start state)
        RemoveBloodFilter();
        if (ambiance != null) ambiance.OnGameRestart();
        ReloadScene();
    }

    // --- Helpers ---

    void GenerateSequence(int len)
    {
        _sequence.Clear();
        Gesture prev = Gesture.palm; // dummy
        for (int i = 0; i < len; i++)
        {
            Gesture g;
            int guard = 0;
            do { g = gesturePool[UnityEngine.Random.Range(0, gesturePool.Count)]; }
            while (gesturePool.Count > 1 && g == prev && ++guard < 50);
            _sequence.Add(g);
            prev = g;
        }
    }

    string ReadGesture()
    {
        if (recognizer == null || !recognizer.HandTracked || recognizer.Confidence < minConfidence) return "";
        return recognizer.CurrentGesture ?? "";
    }

    void SetTimer(string text) { if (_timerText != null) _timerText.text = text; }
    void SetScore(string text) { if (_scoreText != null) _scoreText.text = text; }
    void SetTimeSurvived(string text) { if (_timeSurvivedText != null) _timeSurvivedText.text = text; }
    void SetState(string text, Color color) { if (_stateText != null) { _stateText.text = text; _stateText.color = color; } }
    void SetGesture(Gesture gesture)
    {
        if (_gestureImage != null && _sprites.TryGetValue(gesture, out var sp) && sp.texture != null)
        {
            _gestureImage.texture = sp.texture;
            _gestureImage.enabled = true;
        }
    }
    void ClearGesture() { if (_gestureImage != null) { _gestureImage.texture = null; _gestureImage.enabled = false; } }
    void ClearScreens() { SetTimer(""); SetState("", _white); ClearGesture(); SetScore(""); SetTimeSurvived(""); }

    /// <summary>Fade in the post-process volume weight (0 -> 1) over a short duration.</summary>
    IEnumerator FadeInBloodFilter(float duration = 0.3f)
    {
        if (postProcessVolume == null)
        {
            Debug.LogWarning("GestureRoundManager: no Post Process Volume assigned — the red game-over filter can't be applied.");
            yield break;
        }

        // Ensure the Volume component itself is enabled
        if (!postProcessVolume.enabled)
            postProcessVolume.enabled = true;

        // Ensure overrides are set
        if (postProcessVolume.profile.TryGet<ColorAdjustments>(out var colorAdj))
        {
            colorAdj.postExposure.Override(0.6f);
            colorAdj.contrast.Override(15f);
            colorAdj.saturation.Override(-20f);
            colorAdj.colorFilter.Override(new Color(1f, 0.12f, 0.12f, 1f));
        }
        if (postProcessVolume.profile.TryGet<Vignette>(out var vignette))
        {
            vignette.intensity.Override(0.92f);
            vignette.smoothness.Override(0.15f);
            vignette.rounded.Override(false);
            vignette.color.Override(new Color(0.45f, 0f, 0f, 1f));
        }

        // Fade weight 0 -> 1
        float t = 0f;
        postProcessVolume.weight = 0f;
        while (t < duration)
        {
            t += Time.unscaledDeltaTime;
            postProcessVolume.weight = Mathf.Clamp01(t / duration);
            yield return null;
        }
        postProcessVolume.weight = 1f;
    }

    /// <summary>Fade out the post-process volume weight (1 -> 0) over a short duration.</summary>
    IEnumerator FadeOutBloodFilter(float duration = 0.3f)
    {
        if (postProcessVolume == null) yield break;

        float t = 0f;
        float startWeight = postProcessVolume.weight;
        while (t < duration)
        {
            t += Time.unscaledDeltaTime;
            postProcessVolume.weight = Mathf.Lerp(startWeight, 0f, Mathf.Clamp01(t / duration));
            yield return null;
        }
        postProcessVolume.weight = 0f;

        // Reset overrides so they don't persist
        if (postProcessVolume.profile.TryGet<ColorAdjustments>(out var colorAdj))
        {
            colorAdj.postExposure.Override(0f);
            colorAdj.contrast.Override(0f);
            colorAdj.saturation.Override(0f);
            colorAdj.colorFilter.Override(Color.white);
        }
        if (postProcessVolume.profile.TryGet<Vignette>(out var vignette))
        {
            vignette.intensity.Override(0f);
            vignette.color.Override(Color.black);
        }
    }

    void ApplyBloodFilter()
    {
        StartCoroutine(FadeInBloodFilter(0.25f)); // quick fade-in
    }

    /// <summary>Fade in and wait for completion — use with 'yield return' in GameOverSequence.</summary>
    IEnumerator ApplyBloodFilterRoutine(float duration = 0.25f)
    {
        yield return FadeInBloodFilter(duration);
    }

    void RemoveBloodFilter()
    {
        StartCoroutine(FadeOutBloodFilter(0.25f));
    }

    /// <summary>Full scene reload — used by "press any button to replay".</summary>
    void ReloadScene()
    {
        RemoveBloodFilter();
        StopAllCoroutines();
        var scene = SceneManager.GetActiveScene();
        if (scene.buildIndex >= 0) SceneManager.LoadScene(scene.buildIndex);
        else SceneManager.LoadScene(scene.name);
    }
}

[System.Serializable]
public class GestureSprite
{
    public GestureRoundManager.Gesture gesture;  // Dropdown in Inspector
    public Sprite sprite;
}

public enum ScreenRotation
{
    [InspectorName("0°")] Deg0 = 0,
    [InspectorName("90°")] Deg90 = 1,
    [InspectorName("180°")] Deg180 = 2,
    [InspectorName("270°")] Deg270 = 3
}

[System.Serializable]
public class ScreenSettings
{
    [Tooltip("Which material slot on the mesh is the glass. -1 = auto (slot whose name contains 'screen', else 0).")]
    public int materialIndex = -1;
    [Tooltip("Stretch the render texture to exactly fill the screen's UV area (fixes off-center / cropped content).")]
    public bool autoFitUVs = true;
    public ScreenRotation rotation = ScreenRotation.Deg0;
    public bool flipX = false;
    public bool flipY = false;
    [Tooltip("1 = fill screen. >1 zooms in, <1 shrinks (shows black border).")]
    [Min(0.01f)] public float zoom = 1f;
    [Tooltip("Per-axis zoom, to fix aspect-ratio stretching.")]
    public Vector2 stretch = Vector2.one;
    [Tooltip("Slide the content on the screen.")]
    public Vector2 offset = Vector2.zero;
}
