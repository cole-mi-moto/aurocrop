using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Rendering;
using TMPro;

/// <summary>
/// Manages all in-world UI for AuroCrop Quest 3.
///
/// CRITICAL PASSTHROUGH RULE:
/// The Quest compositor uses rendered alpha to blend with passthrough.
///   alpha = 0 → fully transparent, shows passthrough (room)
///   alpha = 1 → fully opaque, shows rendered content
/// Therefore:
///   - ALL colors must have alpha = 1.0
///   - NEVER use CanvasGroup.alpha for fading (it multiplies all child alphas)
///   - Visual fades must use RGB dimming or scale animation
///   - All materials need ZTest Always + ZWrite On + renderQueue 3100
/// </summary>
public class UIManager : MonoBehaviour
{
    // ── Inspector refs (wired by SceneBuilder) ────────────────────────────
    [Header("UI Panel References")]
    public Canvas     resultsCanvas;
    public GameObject resultsPanel;

    [Header("Text Fields")]
    public TextMeshProUGUI statusText;
    public TextMeshProUGUI titleText;
    public TextMeshProUGUI stageText;
    public TextMeshProUGUI healthText;
    public TextMeshProUGUI confidenceText;
    public TextMeshProUGUI shelfLifeText;
    public TextMeshProUGUI recommendText;
    public TextMeshProUGUI summaryText;

    [Header("Visual Feedback")]
    public Image panelBackground;
    public Image stageIndicator;

    [Header("Placement")]
    public float panelDistance = 1.5f;
    public float heightOffset  = -0.1f;

    // ── Colours — ALL alpha=1.0 ───────────────────────────────────────────
    private static readonly Color ColourGreen    = new Color(0.52f, 0.80f, 0.09f, 1f);
    private static readonly Color ColourAmber    = new Color(0.98f, 0.75f, 0.15f, 1f);
    private static readonly Color ColourRed      = new Color(0.94f, 0.27f, 0.27f, 1f);
    private static readonly Color ColourDarkBg   = new Color(0.05f, 0.07f, 0.10f, 1f);
    private static readonly Color ColourCardBg   = new Color(0.09f, 0.12f, 0.16f, 1f);
    private static readonly Color ColourWhite    = Color.white;
    private static readonly Color ColourGrey     = new Color(0.65f, 0.65f, 0.65f, 1f);
    private static readonly Color ColourDimGreen = new Color(0.26f, 0.40f, 0.05f, 1f);

    // ── Runtime objects ───────────────────────────────────────────────────
    private Transform _playerCamera;

    // Scan boxes + lasers
    private ScanBoxRenderer _rightBox;
    private ScanBoxRenderer _leftBox;
    private LineRenderer    _rightLaser;
    private LineRenderer    _leftLaser;
    private bool            _scanBoxesVisible = false;

    // Preview
    private GameObject _previewQuad;
    private Material   _previewMat;
    private Texture2D  _lastPreviewTex;

    // Processing overlay
    private GameObject      _processingOverlay;
    private TextMeshProUGUI _processingText;
    private float           _processingDots = 0f;

    // Splash
    private GameObject      _splashRoot;
    private TextMeshProUGUI _splashConnText;
    private Image           _splashConnDot;
    private ParticleSystem  _ambientParticles;
    private Coroutine       _splashAnimCoroutine;

    // ══════════════════════════════════════════════════════════════════════
    // INIT
    // ══════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Creates a material that renders ON TOP of passthrough.
    /// alpha=1, ZTest Always, ZWrite On, renderQueue 3100.
    /// </summary>
    private static Material CreatePassthroughMaterial(Color color)
    {
        color.a = 1f;
        var mat = new Material(Shader.Find("Sprites/Default"));
        mat.color = color;
        mat.SetInt("_ZWrite", 1);
        mat.SetInt("_ZTest", (int)CompareFunction.Always);
        mat.renderQueue = 3100;
        return mat;
    }

    private void EnsureCamera()
    {
        if (_playerCamera != null) return;

        // Try Camera.main first
        _playerCamera = Camera.main?.transform;

        // OVRCameraRig may not tag its camera as MainCamera immediately
        if (_playerCamera == null)
        {
            var centerEye = GameObject.Find("CenterEyeAnchor");
            if (centerEye != null)
            {
                var cam = centerEye.GetComponent<Camera>();
                if (cam != null) _playerCamera = cam.transform;
                else _playerCamera = centerEye.transform;
            }
        }

        if (_playerCamera != null)
            Debug.Log($"[UIManager] Camera found: {_playerCamera.name}");
    }

    private void Start()
    {
        EnsureCamera();

        if (resultsCanvas != null) resultsCanvas.sortingOrder = 100;
        if (resultsPanel  != null) resultsPanel.SetActive(false);
        SetStatus("");

        // Create scan boxes — hidden until splash finishes
        _rightBox = new ScanBoxRenderer("ScanBox_Right", ColourGreen);
        _leftBox  = new ScanBoxRenderer("ScanBox_Left",  ColourGreen);
        _rightBox.SetVisible(false);
        _leftBox.SetVisible(false);

        CreateLaserPointers();
        CreatePreviewQuad();
        BuildSplashScreen();

        Debug.Log("[UIManager] Initialization complete.");
    }

    // ══════════════════════════════════════════════════════════════════════
    // LASER POINTERS
    // ══════════════════════════════════════════════════════════════════════

    private void CreateLaserPointers()
    {
        _rightLaser = CreateLaserLR("Laser_Right");
        _leftLaser  = CreateLaserLR("Laser_Left");
    }

    private LineRenderer CreateLaserLR(string name)
    {
        var go = new GameObject(name);
        var lr = go.AddComponent<LineRenderer>();
        lr.useWorldSpace = true;
        lr.material = CreatePassthroughMaterial(ColourGreen);
        lr.positionCount = 2;
        lr.startWidth = 0.003f;
        lr.endWidth   = 0.001f;
        // RGB dimming for fade, NOT alpha
        lr.startColor = new Color(ColourGreen.r, ColourGreen.g, ColourGreen.b, 1f);
        lr.endColor   = new Color(ColourGreen.r * 0.25f, ColourGreen.g * 0.25f, ColourGreen.b * 0.25f, 1f);
        lr.gameObject.SetActive(false);
        return lr;
    }

    private void UpdateLaser(LineRenderer laser, Transform source, Vector3 aimPoint, bool active)
    {
        if (laser == null) return;
        if (!active || source == null) { laser.gameObject.SetActive(false); return; }
        laser.gameObject.SetActive(true);
        laser.SetPosition(0, source.position);
        laser.SetPosition(1, aimPoint);
    }

    // ══════════════════════════════════════════════════════════════════════
    // SCAN BOXES
    // ══════════════════════════════════════════════════════════════════════

    public void UpdateScanBox(Vector3 rightAim, Vector3 leftAim,
                              Transform rightSource, Transform leftSource,
                              Vector2 worldSize)
    {
        if (!_scanBoxesVisible) return;
        EnsureCamera();
        if (_playerCamera == null) return;

        bool rightActive = rightSource != null;
        bool leftActive  = leftSource  != null;

        _rightBox.Update(rightAim, worldSize, _playerCamera, rightActive);
        _leftBox .Update(leftAim,  worldSize, _playerCamera, leftActive);

        UpdateLaser(_rightLaser, rightSource, rightAim, rightActive);
        UpdateLaser(_leftLaser,  leftSource,  leftAim,  leftActive);
    }

    public void ShowScanBoxes()
    {
        _scanBoxesVisible = true;
        _rightBox?.SetVisible(true);
        _leftBox?.SetVisible(true);
        Debug.Log("[UIManager] Scan boxes shown.");
    }

    public void HideScanBoxes()
    {
        _scanBoxesVisible = false;
        _rightBox?.SetVisible(false);
        _leftBox?.SetVisible(false);
        if (_rightLaser != null) _rightLaser.gameObject.SetActive(false);
        if (_leftLaser  != null) _leftLaser.gameObject.SetActive(false);
    }

    // ══════════════════════════════════════════════════════════════════════
    // PREVIEW QUAD + PROCESSING OVERLAY
    // ══════════════════════════════════════════════════════════════════════

    private void CreatePreviewQuad()
    {
        _previewQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        _previewQuad.name = "AuroCropPreview";
        Object.Destroy(_previewQuad.GetComponent<MeshCollider>());

        // Use passthrough-safe material for the preview too
        _previewMat = CreatePassthroughMaterial(Color.white);
        _previewQuad.GetComponent<Renderer>().material = _previewMat;
        _previewQuad.SetActive(false);

        // Processing overlay
        _processingOverlay = new GameObject("ProcessingOverlay");
        var backdrop = GameObject.CreatePrimitive(PrimitiveType.Quad);
        backdrop.name = "Backdrop";
        backdrop.transform.SetParent(_processingOverlay.transform, false);
        Object.Destroy(backdrop.GetComponent<MeshCollider>());
        backdrop.GetComponent<Renderer>().material = CreatePassthroughMaterial(new Color(0.03f, 0.03f, 0.03f));

        var canvasGO = new GameObject("OverlayCanvas");
        canvasGO.transform.SetParent(_processingOverlay.transform, false);
        var canvas = canvasGO.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = 110;
        canvasGO.AddComponent<CanvasScaler>();
        var canvasRT = canvasGO.GetComponent<RectTransform>();
        canvasRT.sizeDelta = new Vector2(400, 100);
        canvasRT.localScale = Vector3.one * 0.001f;
        canvasRT.localPosition = Vector3.zero;

        var textGO = new GameObject("Text");
        textGO.transform.SetParent(canvasGO.transform, false);
        _processingText = textGO.AddComponent<TextMeshProUGUI>();
        _processingText.text = "Analyzing...";
        _processingText.fontSize = 48;
        _processingText.fontStyle = FontStyles.Bold;
        _processingText.color = ColourGreen;
        _processingText.alignment = TextAlignmentOptions.Center;
        var textRT = _processingText.GetComponent<RectTransform>();
        textRT.anchorMin = Vector2.zero; textRT.anchorMax = Vector2.one;
        textRT.sizeDelta = Vector2.zero;

        _processingOverlay.SetActive(false);
    }

    public void ShowPreview(Texture2D tex)
    {
        if (tex == null || _previewQuad == null) return;

        if (_lastPreviewTex != null) Object.Destroy(_lastPreviewTex);
        _lastPreviewTex = tex;

        // Apply texture to the passthrough-safe material
        _previewMat.mainTexture = tex;

        float aspect = (float)tex.width / tex.height;
        float height = 0.35f;
        _previewQuad.transform.localScale = new Vector3(height * aspect, height, 0.001f);
        PlacePreviewBesidePanel();
        _previewQuad.SetActive(true);
        if (_processingOverlay != null) _processingOverlay.SetActive(true);
        _processingDots = 0f;

        Debug.Log($"[UIManager] Preview shown: {tex.width}x{tex.height}");
    }

    private void PlacePreviewBesidePanel()
    {
        if (_previewQuad == null) return;
        EnsureCamera();
        if (_playerCamera == null) return;

        if (resultsPanel != null && resultsPanel.activeSelf)
        {
            Transform p = resultsPanel.transform;
            _previewQuad.transform.position = p.position - p.right * 0.50f;
            _previewQuad.transform.rotation = p.rotation;
        }
        else
        {
            Vector3 fwd = _playerCamera.forward; fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.001f) fwd = Vector3.forward;
            fwd.Normalize();
            Vector3 pos = _playerCamera.position + fwd * panelDistance;
            pos.y = _playerCamera.position.y + heightOffset;
            _previewQuad.transform.position = pos;
            Vector3 lookDir = pos - _playerCamera.position;
            if (lookDir.sqrMagnitude > 0.001f)
                _previewQuad.transform.rotation = Quaternion.LookRotation(lookDir);
        }

        if (_processingOverlay != null)
        {
            _processingOverlay.transform.position = _previewQuad.transform.position
                - _previewQuad.transform.forward * 0.002f;
            _processingOverlay.transform.rotation = _previewQuad.transform.rotation;
            _processingOverlay.transform.localScale = _previewQuad.transform.localScale;
        }
    }

    private void HidePreview()
    {
        if (_previewQuad != null) _previewQuad.SetActive(false);
        if (_processingOverlay != null) _processingOverlay.SetActive(false);
    }

    // ══════════════════════════════════════════════════════════════════════
    // IMMERSIVE SPLASH SCREEN
    //
    // IMPORTANT: No CanvasGroup.alpha! On Quest passthrough, CanvasGroup
    // alpha multiplies rendered alpha of all children. alpha < 1 means
    // "show passthrough here" — the entire splash becomes transparent.
    // We use scale animation + SetActive instead.
    // ══════════════════════════════════════════════════════════════════════

    private void BuildSplashScreen()
    {
        _splashRoot = new GameObject("SplashScreen");

        var canvas = _splashRoot.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = 200;
        _splashRoot.AddComponent<CanvasScaler>();

        var canvasRT = _splashRoot.GetComponent<RectTransform>();
        canvasRT.sizeDelta = new Vector2(1200, 800);
        canvasRT.localScale = Vector3.one * 0.001f;

        // ── Full background ───────────────────────────────────────────
        var bg = MakeChild<Image>(_splashRoot, "Background");
        bg.color = ColourDarkBg;
        Stretch(bg.GetComponent<RectTransform>());

        // ── Green accent border ───────────────────────────────────────
        var borderOut = MakeChild<Image>(_splashRoot, "BorderOuter");
        borderOut.color = ColourGreen;
        var boRT = borderOut.GetComponent<RectTransform>();
        boRT.anchorMin = Vector2.zero; boRT.anchorMax = Vector2.one;
        boRT.offsetMin = new Vector2(-4, -4); boRT.offsetMax = new Vector2(4, 4);

        var borderIn = MakeChild<Image>(_splashRoot, "BorderInner");
        borderIn.color = ColourDarkBg;
        var biRT = borderIn.GetComponent<RectTransform>();
        biRT.anchorMin = Vector2.zero; biRT.anchorMax = Vector2.one;
        biRT.offsetMin = new Vector2(4, 4); biRT.offsetMax = new Vector2(-4, -4);

        // ── Top accent bar ────────────────────────────────────────────
        MakeBar(_splashRoot, "TopBar", ColourGreen,
            new Vector2(0.10f, 0.93f), new Vector2(0.90f, 0.935f));

        // ── App title ─────────────────────────────────────────────────
        AddTMP(_splashRoot, "Title", "AUROCROP",
            90, FontStyles.Bold, ColourGreen, TextAlignmentOptions.Center,
            new Vector2(0.05f, 0.78f), new Vector2(0.95f, 0.93f));

        // ── Subtitle ──────────────────────────────────────────────────
        AddTMP(_splashRoot, "Subtitle", "AI-Powered Digital Agronomist",
            32, FontStyles.Normal, ColourWhite, TextAlignmentOptions.Center,
            new Vector2(0.10f, 0.70f), new Vector2(0.90f, 0.79f));

        // ── Tagline ───────────────────────────────────────────────────
        AddTMP(_splashRoot, "Tagline", "Precision Crop Analysis for Ugandan Tomato Farmers",
            22, FontStyles.Italic, ColourGrey, TextAlignmentOptions.Center,
            new Vector2(0.10f, 0.63f), new Vector2(0.90f, 0.71f));

        // ── Divider ───────────────────────────────────────────────────
        MakeBar(_splashRoot, "Divider1", ColourDimGreen,
            new Vector2(0.15f, 0.615f), new Vector2(0.85f, 0.62f));

        // ── "HOW IT WORKS" ────────────────────────────────────────────
        AddTMP(_splashRoot, "HowLabel", "HOW IT WORKS",
            20, FontStyles.Bold, ColourGreen, TextAlignmentOptions.Center,
            new Vector2(0.30f, 0.56f), new Vector2(0.70f, 0.615f));

        // ── Step cards ────────────────────────────────────────────────
        CreateStepCard(_splashRoot,
            new Vector2(0.04f, 0.27f), new Vector2(0.34f, 0.56f),
            "1", "AIM", "Point your controller\nat any tomato plant");

        CreateStepCard(_splashRoot,
            new Vector2(0.35f, 0.27f), new Vector2(0.65f, 0.56f),
            "2", "SCAN", "Pull the trigger\nto capture an image");

        CreateStepCard(_splashRoot,
            new Vector2(0.66f, 0.27f), new Vector2(0.96f, 0.56f),
            "3", "RESULTS", "Get instant AI\ncrop analysis");

        // ── Lower divider ─────────────────────────────────────────────
        MakeBar(_splashRoot, "Divider2",
            new Color(ColourGreen.r * 0.3f, ColourGreen.g * 0.3f, ColourGreen.b * 0.3f, 1f),
            new Vector2(0.10f, 0.245f), new Vector2(0.90f, 0.25f));

        // ── Connection status ─────────────────────────────────────────
        var connRow = new GameObject("ConnStatus");
        connRow.transform.SetParent(_splashRoot.transform, false);
        var connRowRT = connRow.AddComponent<RectTransform>();
        connRowRT.anchorMin = new Vector2(0.15f, 0.15f);
        connRowRT.anchorMax = new Vector2(0.85f, 0.245f);
        connRowRT.offsetMin = Vector2.zero; connRowRT.offsetMax = Vector2.zero;

        var dotGO = new GameObject("Dot");
        dotGO.transform.SetParent(connRow.transform, false);
        _splashConnDot = dotGO.AddComponent<Image>();
        _splashConnDot.color = ColourAmber;
        var dotRT = dotGO.GetComponent<RectTransform>();
        dotRT.anchorMin = new Vector2(0.35f, 0.35f);
        dotRT.anchorMax = new Vector2(0.38f, 0.65f);
        dotRT.offsetMin = Vector2.zero; dotRT.offsetMax = Vector2.zero;

        var connTextGO = new GameObject("Text");
        connTextGO.transform.SetParent(connRow.transform, false);
        _splashConnText = connTextGO.AddComponent<TextMeshProUGUI>();
        _splashConnText.text = "  Connecting to backend...";
        _splashConnText.fontSize = 22;
        _splashConnText.color = ColourAmber;
        _splashConnText.alignment = TextAlignmentOptions.Left;
        var ctRT = connTextGO.GetComponent<RectTransform>();
        ctRT.anchorMin = new Vector2(0.39f, 0f);
        ctRT.anchorMax = new Vector2(0.95f, 1f);
        ctRT.offsetMin = Vector2.zero; ctRT.offsetMax = Vector2.zero;

        // ── Footer ────────────────────────────────────────────────────
        AddTMP(_splashRoot, "Footer", "Pull either trigger to start scanning",
            18, FontStyles.Normal, new Color(0.45f, 0.45f, 0.45f, 1f),
            TextAlignmentOptions.Center,
            new Vector2(0.10f, 0.03f), new Vector2(0.90f, 0.13f));

        MakeBar(_splashRoot, "BottomBar", ColourDimGreen,
            new Vector2(0.10f, 0.02f), new Vector2(0.90f, 0.025f));

        // ── Ambient particles ─────────────────────────────────────────
        CreateAmbientParticles();

        _splashRoot.SetActive(false);
        Debug.Log("[UIManager] Splash screen built.");
    }

    private void CreateStepCard(GameObject parent,
        Vector2 anchorMin, Vector2 anchorMax,
        string number, string title, string description)
    {
        var card = new GameObject("Step" + number);
        card.transform.SetParent(parent.transform, false);
        var cardImg = card.AddComponent<Image>();
        cardImg.color = ColourCardBg;
        var cardRT = card.GetComponent<RectTransform>();
        cardRT.anchorMin = anchorMin; cardRT.anchorMax = anchorMax;
        cardRT.offsetMin = new Vector2(8, 8); cardRT.offsetMax = new Vector2(-8, -8);

        var circleGO = new GameObject("Circle");
        circleGO.transform.SetParent(card.transform, false);
        var circleImg = circleGO.AddComponent<Image>();
        circleImg.color = ColourGreen;
        var circleRT = circleGO.GetComponent<RectTransform>();
        circleRT.anchorMin = new Vector2(0.30f, 0.72f);
        circleRT.anchorMax = new Vector2(0.70f, 0.95f);
        circleRT.offsetMin = Vector2.zero; circleRT.offsetMax = Vector2.zero;

        var numGO = new GameObject("Num");
        numGO.transform.SetParent(circleGO.transform, false);
        var numTMP = numGO.AddComponent<TextMeshProUGUI>();
        numTMP.text = number; numTMP.fontSize = 38;
        numTMP.fontStyle = FontStyles.Bold; numTMP.color = ColourDarkBg;
        numTMP.alignment = TextAlignmentOptions.Center;
        var numRT = numGO.GetComponent<RectTransform>();
        numRT.anchorMin = Vector2.zero; numRT.anchorMax = Vector2.one;
        numRT.offsetMin = Vector2.zero; numRT.offsetMax = Vector2.zero;

        var tGO = new GameObject("Title");
        tGO.transform.SetParent(card.transform, false);
        var tTMP = tGO.AddComponent<TextMeshProUGUI>();
        tTMP.text = title; tTMP.fontSize = 30;
        tTMP.fontStyle = FontStyles.Bold; tTMP.color = ColourGreen;
        tTMP.alignment = TextAlignmentOptions.Center;
        var tRT = tGO.GetComponent<RectTransform>();
        tRT.anchorMin = new Vector2(0.05f, 0.45f);
        tRT.anchorMax = new Vector2(0.95f, 0.72f);
        tRT.offsetMin = Vector2.zero; tRT.offsetMax = Vector2.zero;

        var dGO = new GameObject("Desc");
        dGO.transform.SetParent(card.transform, false);
        var dTMP = dGO.AddComponent<TextMeshProUGUI>();
        dTMP.text = description; dTMP.fontSize = 18;
        dTMP.color = ColourGrey; dTMP.alignment = TextAlignmentOptions.Center;
        dTMP.textWrappingMode = TextWrappingModes.Normal;
        var dRT = dGO.GetComponent<RectTransform>();
        dRT.anchorMin = new Vector2(0.05f, 0.05f);
        dRT.anchorMax = new Vector2(0.95f, 0.45f);
        dRT.offsetMin = Vector2.zero; dRT.offsetMax = Vector2.zero;
    }

    private void CreateAmbientParticles()
    {
        var go = new GameObject("AmbientParticles");
        _ambientParticles = go.AddComponent<ParticleSystem>();

        var main = _ambientParticles.main;
        main.playOnAwake = false;
        main.startLifetime = 8f;
        main.startSpeed = 0.02f;
        main.startSize = new ParticleSystem.MinMaxCurve(0.004f, 0.012f);
        main.startColor = new Color(ColourGreen.r, ColourGreen.g, ColourGreen.b, 1f);
        main.maxParticles = 100;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.gravityModifier = -0.008f;

        var emission = _ambientParticles.emission;
        emission.rateOverTime = 12f;

        var shape = _ambientParticles.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 2.0f;

        var sol = _ambientParticles.sizeOverLifetime;
        sol.enabled = true;
        var curve = new AnimationCurve();
        curve.AddKey(0f, 0f); curve.AddKey(0.15f, 1f);
        curve.AddKey(0.85f, 1f); curve.AddKey(1f, 0f);
        sol.size = new ParticleSystem.MinMaxCurve(1f, curve);

        var psr = go.GetComponent<ParticleSystemRenderer>();
        psr.material = CreatePassthroughMaterial(ColourGreen);
        psr.renderMode = ParticleSystemRenderMode.Billboard;
        psr.minParticleSize = 0.001f;
        psr.maxParticleSize = 0.006f;

        go.SetActive(false);
    }

    // ── Splash Public API ─────────────────────────────────────────────────

    public void ShowSplash()
    {
        if (_splashRoot == null) return;

        if (_splashAnimCoroutine != null) StopCoroutine(_splashAnimCoroutine);
        _splashAnimCoroutine = StartCoroutine(SplashShowCoroutine());
    }

    public void HideSplash()
    {
        if (_splashAnimCoroutine != null) StopCoroutine(_splashAnimCoroutine);
        _splashAnimCoroutine = StartCoroutine(SplashHideCoroutine());
    }

    public void UpdateSplashConnectionStatus(bool connected, string message)
    {
        if (_splashConnText != null)
        {
            _splashConnText.text = "  " + message;
            _splashConnText.color = connected ? ColourGreen : ColourAmber;
        }
        if (_splashConnDot != null)
            _splashConnDot.color = connected ? ColourGreen : ColourRed;
    }

    // ── Splash Animations ─────────────────────────────────────────────────
    // NO CanvasGroup.alpha! Uses scale + SetActive instead.

    private IEnumerator SplashShowCoroutine()
    {
        Debug.Log("[UIManager] SplashShow: waiting for camera...");

        // Wait for camera (OVRCameraRig may need several frames)
        float camWait = 0f;
        while (_playerCamera == null && camWait < 5f)
        {
            EnsureCamera();
            camWait += Time.deltaTime;
            yield return null;
        }

        if (_playerCamera == null)
        {
            Debug.LogError("[UIManager] SplashShow: camera never found after 5s!");
            // Last resort: try to find ANY camera
            var anyCam = Object.FindFirstObjectByType<Camera>();
            if (anyCam != null) _playerCamera = anyCam.transform;
        }

        Debug.Log($"[UIManager] SplashShow: camera={_playerCamera?.name ?? "NULL"}, positioning splash...");

        // Position in front of user BEFORE making visible
        PlaceInFront(_splashRoot.transform);

        // Start small, then scale up (NO alpha animation)
        _splashRoot.transform.localScale = Vector3.one * 0.0001f;
        _splashRoot.SetActive(true);

        // Start particles
        if (_ambientParticles != null && _playerCamera != null)
        {
            _ambientParticles.transform.position = _playerCamera.position;
            _ambientParticles.gameObject.SetActive(true);
            _ambientParticles.Play();
        }

        // Scale up animation (no alpha!)
        float duration = 0.5f;
        float t = 0f;
        while (t < duration)
        {
            t += Time.deltaTime;
            float p = Mathf.Clamp01(t / duration);
            // Ease-out back (slight overshoot for punchy feel)
            float ease = 1f - Mathf.Pow(1f - p, 3f);
            float scale = Mathf.Lerp(0.0001f, 0.001f, ease);
            _splashRoot.transform.localScale = Vector3.one * scale;
            yield return null;
        }

        _splashRoot.transform.localScale = Vector3.one * 0.001f;
        Debug.Log("[UIManager] Splash fully visible.");
    }

    private IEnumerator SplashHideCoroutine()
    {
        if (_splashRoot == null || !_splashRoot.activeSelf) yield break;

        // Scale down (no alpha!)
        float duration = 0.3f;
        float t = 0f;
        while (t < duration)
        {
            t += Time.deltaTime;
            float p = Mathf.Clamp01(t / duration);
            float ease = p * p;
            float scale = Mathf.Lerp(0.001f, 0.0001f, ease);
            _splashRoot.transform.localScale = Vector3.one * scale;
            yield return null;
        }

        _splashRoot.SetActive(false);

        if (_ambientParticles != null)
        {
            _ambientParticles.Stop();
            _ambientParticles.gameObject.SetActive(false);
        }

        Debug.Log("[UIManager] Splash hidden.");
    }

    // ══════════════════════════════════════════════════════════════════════
    // STATUS, LOADING, RESULTS, ERRORS
    // ══════════════════════════════════════════════════════════════════════

    public void SetStatus(string message)
    {
        if (statusText != null) statusText.text = message;
    }

    public void ShowLoading()
    {
        if (resultsPanel != null) resultsPanel.SetActive(true);
        PlaceInFront(resultsPanel?.transform);

        SetTMP(titleText,      "Analyzing Plant...");
        SetTMP(stageText,      "Processing image...");
        SetTMP(healthText,     "Please wait...");
        SetTMP(confidenceText, "");
        SetTMP(shelfLifeText,  "");
        SetTMP(recommendText,  "Sending image to AI model...\nCapture shown on the left.\n\nPress B or Y to cancel.");
        SetTMP(summaryText,    "");
        if (stageIndicator != null) stageIndicator.color = ColourAmber;
        SetStatus("Analyzing...");
        Debug.Log("[UIManager] ShowLoading panel displayed.");
    }

    public void ShowResults(PredictResult result)
    {
        ShowScanBoxes();
        if (_processingOverlay != null) _processingOverlay.SetActive(false);
        PlacePreviewBesidePanel();

        if (resultsPanel != null) resultsPanel.SetActive(true);

        if (!result.isTomato)
        {
            SetTMP(titleText,      "Not a Tomato Plant");
            SetTMP(stageText,      "");
            SetTMP(healthText,     "");
            SetTMP(confidenceText, $"Confidence: {result.confidence:F1}%");
            SetTMP(shelfLifeText,  "");
            SetTMP(recommendText,  result.summary ?? "Point at a tomato plant and try again.");
            SetTMP(summaryText,    "");
            if (stageIndicator != null) stageIndicator.color = ColourRed;
        }
        else
        {
            bool isRipe = result.ripenessLabel == "ripe";
            SetTMP(titleText,      $"Result: {(isRipe ? "RIPE" : "UNRIPE")}");
            SetTMP(stageText,      $"Stage: {result.developmentStage}");
            SetTMP(healthText,     $"Health: {result.healthStatus}");
            SetTMP(confidenceText, $"Confidence: {result.confidence:F1}%");
            SetTMP(shelfLifeText,  $"Shelf Life: ~{result.shelfLifeDays} days");
            SetTMP(recommendText,
                (result.recommendations != null && result.recommendations.Length > 0)
                    ? string.Join("\n", result.recommendations)
                    : result.summary);
            SetTMP(summaryText, result.summary);
            if (stageIndicator != null)
                stageIndicator.color = isRipe ? ColourGreen : ColourAmber;
        }

        SetStatus("Done - press B or Y to dismiss, trigger to scan again");
    }

    public void ShowError(string error)
    {
        ShowScanBoxes();
        if (_processingOverlay != null) _processingOverlay.SetActive(false);
        if (resultsPanel != null) resultsPanel.SetActive(true);

        SetTMP(titleText,      "Error");
        SetTMP(stageText,      "");
        SetTMP(healthText,     error);
        SetTMP(confidenceText, "");
        SetTMP(shelfLifeText,  "");
        SetTMP(recommendText,  "Check backend connection and try again.\nPull trigger to retry.");
        SetTMP(summaryText,    "");
        if (stageIndicator != null) stageIndicator.color = ColourRed;
        SetStatus("Analysis failed - pull trigger to retry");
    }

    public void HidePanel()
    {
        HidePreview();
        if (resultsPanel != null) resultsPanel.SetActive(false);
    }

    // ══════════════════════════════════════════════════════════════════════
    // HELPERS
    // ══════════════════════════════════════════════════════════════════════

    private void PlaceInFront(Transform target)
    {
        if (target == null) return;
        EnsureCamera();
        if (_playerCamera == null) return;

        Vector3 fwd = _playerCamera.forward;
        fwd.y = 0f;
        if (fwd.sqrMagnitude < 0.001f) fwd = Vector3.forward;
        fwd.Normalize();

        Vector3 pos = _playerCamera.position + fwd * panelDistance;
        pos.y = _playerCamera.position.y + heightOffset;
        target.position = pos;

        Vector3 lookDir = pos - _playerCamera.position;
        if (lookDir.sqrMagnitude > 0.001f)
            target.rotation = Quaternion.LookRotation(lookDir);
    }

    private static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.sizeDelta = Vector2.zero; rt.localScale = Vector3.one;
    }

    private static T MakeChild<T>(GameObject parent, string name) where T : Component
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent.transform, false);
        return go.AddComponent<T>();
    }

    private static void MakeBar(GameObject parent, string name, Color color,
        Vector2 anchorMin, Vector2 anchorMax)
    {
        var bar = MakeChild<Image>(parent, name);
        bar.color = color;
        var rt = bar.GetComponent<RectTransform>();
        rt.anchorMin = anchorMin; rt.anchorMax = anchorMax;
        rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
    }

    private static void AddTMP(GameObject parent, string name, string text,
        float size, FontStyles style, Color color, TextAlignmentOptions align,
        Vector2 anchorMin, Vector2 anchorMax)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent.transform, false);
        go.AddComponent<RectTransform>();
        var tmp = go.AddComponent<TextMeshProUGUI>();
        tmp.text = text; tmp.fontSize = size; tmp.fontStyle = style;
        tmp.color = color; tmp.alignment = align;
        tmp.textWrappingMode = TextWrappingModes.Normal;
        var rt = tmp.GetComponent<RectTransform>();
        rt.anchorMin = anchorMin; rt.anchorMax = anchorMax;
        rt.sizeDelta = Vector2.zero; rt.localScale = Vector3.one;
    }

    private static void SetTMP(TextMeshProUGUI field, string text)
    {
        if (field != null) field.text = text;
    }

    private void Update()
    {
        EnsureCamera();

        if (_processingOverlay != null && _processingOverlay.activeSelf && _processingText != null)
        {
            _processingDots += Time.deltaTime * 2f;
            int dots = ((int)_processingDots % 4);
            _processingText.text = "Analyzing" + new string('.', dots);
        }

        if (_ambientParticles != null && _ambientParticles.gameObject.activeSelf && _playerCamera != null)
            _ambientParticles.transform.position = _playerCamera.position;
    }

    private void OnDestroy()
    {
        if (_lastPreviewTex    != null) Object.Destroy(_lastPreviewTex);
        _rightBox?.Destroy();
        _leftBox?.Destroy();
        if (_rightLaser        != null) Object.Destroy(_rightLaser.gameObject);
        if (_leftLaser         != null) Object.Destroy(_leftLaser.gameObject);
        if (_processingOverlay != null) Object.Destroy(_processingOverlay);
        if (_splashRoot        != null) Object.Destroy(_splashRoot);
        if (_ambientParticles  != null) Object.Destroy(_ambientParticles.gameObject);
    }

    // ══════════════════════════════════════════════════════════════════════
    // SCAN BOX RENDERER (inner class) — all alpha=1.0
    // ══════════════════════════════════════════════════════════════════════

    private class ScanBoxRenderer
    {
        private readonly GameObject     _root;
        private readonly LineRenderer   _outline;
        private readonly LineRenderer[] _corners = new LineRenderer[4];
        private readonly LineRenderer   _crosshairH;
        private readonly LineRenderer   _crosshairV;
        private readonly LineRenderer   _centerDot;

        public ScanBoxRenderer(string name, Color color)
        {
            _root = new GameObject(name);
            var mat = CreatePassthroughMaterial(color);

            _outline = MakeLR(_root, "Outline", 0.004f, mat);
            _outline.loop = true;
            _outline.positionCount = 4;

            for (int i = 0; i < 4; i++)
            {
                _corners[i] = MakeLR(_root, "Corner" + i, 0.005f, mat);
                _corners[i].positionCount = 3;
            }

            var crossColor = new Color(color.r * 0.6f, color.g * 0.6f, color.b * 0.6f, 1f);
            var crossMat = CreatePassthroughMaterial(crossColor);
            _crosshairH = MakeLR(_root, "CrosshairH", 0.002f, crossMat);
            _crosshairH.positionCount = 2;
            _crosshairV = MakeLR(_root, "CrosshairV", 0.002f, crossMat);
            _crosshairV.positionCount = 2;

            _centerDot = MakeLR(_root, "CenterDot", 0.008f, mat);
            _centerDot.positionCount = 2;
        }

        public void Update(Vector3 aimPoint, Vector2 worldSize,
                           Transform camera, bool hasSource)
        {
            if (!hasSource) { SetVisible(false); return; }
            SetVisible(true);

            float pulse = 1f + Mathf.Sin(Time.time * 2.5f) * 0.08f;
            float hw = worldSize.x * 0.5f;
            float hh = worldSize.y * 0.5f;

            Vector3 toCam = camera.position - aimPoint;
            if (toCam.sqrMagnitude < 0.0001f) return;
            toCam.Normalize();

            Vector3 right = Vector3.Cross(Vector3.up, toCam).normalized;
            Vector3 up    = Vector3.Cross(toCam, right).normalized;

            Vector3 tl = aimPoint - right * hw + up * hh;
            Vector3 tr = aimPoint + right * hw + up * hh;
            Vector3 br = aimPoint + right * hw - up * hh;
            Vector3 bl = aimPoint - right * hw - up * hh;

            _outline.SetPosition(0, tl);
            _outline.SetPosition(1, tr);
            _outline.SetPosition(2, br);
            _outline.SetPosition(3, bl);

            float ch = worldSize.x * 0.22f * pulse;
            float cv = worldSize.y * 0.22f * pulse;
            Vector3 rh = right * ch, uv = up * cv;

            SetCorner(_corners[0], tl,  rh, -uv);
            SetCorner(_corners[1], tr, -rh, -uv);
            SetCorner(_corners[2], bl,  rh,  uv);
            SetCorner(_corners[3], br, -rh,  uv);

            float cornerWidth = 0.005f * pulse;
            for (int i = 0; i < 4; i++)
            {
                _corners[i].startWidth = cornerWidth;
                _corners[i].endWidth   = cornerWidth;
            }

            float crossLen = worldSize.x * 0.08f;
            _crosshairH.SetPosition(0, aimPoint - right * crossLen);
            _crosshairH.SetPosition(1, aimPoint + right * crossLen);
            _crosshairV.SetPosition(0, aimPoint - up * crossLen);
            _crosshairV.SetPosition(1, aimPoint + up * crossLen);

            _centerDot.SetPosition(0, aimPoint - toCam * 0.001f);
            _centerDot.SetPosition(1, aimPoint + toCam * 0.001f);
        }

        public void SetVisible(bool v)
        {
            if (_root != null) _root.SetActive(v);
        }

        public void Destroy()
        {
            if (_root != null) Object.Destroy(_root);
        }

        private static void SetCorner(LineRenderer lr, Vector3 corner, Vector3 h, Vector3 v)
        {
            lr.SetPosition(0, corner + h);
            lr.SetPosition(1, corner);
            lr.SetPosition(2, corner + v);
        }

        private static LineRenderer MakeLR(GameObject parent, string childName,
                                            float width, Material mat)
        {
            var go = new GameObject(childName);
            go.transform.SetParent(parent.transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = true;
            lr.startWidth = width; lr.endWidth = width;
            lr.material = mat;
            lr.startColor = new Color(mat.color.r, mat.color.g, mat.color.b, 1f);
            lr.endColor   = new Color(mat.color.r, mat.color.g, mat.color.b, 1f);
            return lr;
        }
    }
}
