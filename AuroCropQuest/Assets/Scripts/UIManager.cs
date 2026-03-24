using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Rendering;
using TMPro;

/// <summary>
/// Manages all in-world UI for AuroCrop Quest 3.
///
/// PASSTHROUGH FIX: All colors use alpha=1.0 because the Quest compositor uses
/// the rendered alpha channel to blend with passthrough. Alpha=0 shows passthrough,
/// alpha=1 shows rendered content. Any alpha < 1 causes passthrough bleed-through.
///
/// Scan boxes   — two independent world-space LineRenderer rectangles, one per hand.
/// Preview      — a world-space Quad floating beside the results panel.
/// Splash       — immersive welcome screen with particle effects and animations.
/// Results      — uses the existing Inspector-assigned GameObjects/texts.
/// </summary>
public class UIManager : MonoBehaviour
{
    // ── Inspector refs ────────────────────────────────────────────────────
    [Header("UI Panel References (assign in Inspector)")]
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
    public float heightOffset  = -0.2f;

    // ── Colours — ALL alpha=1.0 for passthrough compositor ───────────────
    private static readonly Color ColourGreen    = new Color(0.52f, 0.80f, 0.09f, 1f);
    private static readonly Color ColourAmber    = new Color(0.98f, 0.75f, 0.15f, 1f);
    private static readonly Color ColourRed      = new Color(0.94f, 0.27f, 0.27f, 1f);
    private static readonly Color ColourDarkBg   = new Color(0.06f, 0.09f, 0.12f, 1f);
    private static readonly Color ColourCardBg   = new Color(0.10f, 0.14f, 0.18f, 1f);
    private static readonly Color ColourWhite    = Color.white;
    private static readonly Color ColourGrey     = new Color(0.70f, 0.70f, 0.70f, 1f);

    // ── Runtime objects ───────────────────────────────────────────────────
    private Transform  _playerCamera;

    // Scan boxes
    private ScanBoxRenderer _rightBox;
    private ScanBoxRenderer _leftBox;

    // Laser pointers
    private LineRenderer _rightLaser;
    private LineRenderer _leftLaser;

    // Preview
    private GameObject _previewQuad;
    private Material   _previewMat;
    private Texture2D  _lastPreviewTex;

    // Processing overlay
    private GameObject      _processingOverlay;
    private TextMeshProUGUI _processingText;
    private float           _processingDots = 0f;

    // Splash — dedicated world-space Canvas for immersive welcome
    private GameObject      _splashRoot;
    private CanvasGroup     _splashCanvasGroup;
    private TextMeshProUGUI _splashConnText;
    private ParticleSystem  _ambientParticles;
    private Coroutine       _splashAnimCoroutine;

    // ─────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Creates a material that renders ON TOP of Quest 3 passthrough.
    /// Forces alpha=1.0 so the compositor shows rendered content, not passthrough.
    /// </summary>
    private static Material CreatePassthroughMaterial(Color color)
    {
        color.a = 1f; // Critical: alpha=1 for passthrough visibility
        var mat = new Material(Shader.Find("Sprites/Default"));
        mat.color = color;
        mat.SetInt("_ZWrite", 1);
        mat.SetInt("_ZTest", (int)CompareFunction.Always);
        mat.renderQueue = 3100;
        return mat;
    }

    /// <summary>Retry finding Camera.main every frame if not yet found.</summary>
    private void EnsureCamera()
    {
        if (_playerCamera == null)
            _playerCamera = Camera.main?.transform;
    }

    private void Start()
    {
        EnsureCamera();

        // Configure canvas for passthrough rendering
        if (resultsCanvas != null)
        {
            resultsCanvas.sortingOrder = 100;
        }

        if (resultsPanel != null) resultsPanel.SetActive(false);
        SetStatus("Initializing...");

        _rightBox = new ScanBoxRenderer("ScanBox_Right", ColourGreen);
        _leftBox  = new ScanBoxRenderer("ScanBox_Left",  ColourGreen);

        CreateLaserPointers();
        CreatePreviewQuad();
        CreateImmersiveSplash();
    }

    // ── Laser Pointers ────────────────────────────────────────────────────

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
        // Fade via RGB dimming, NOT alpha (alpha must stay 1.0 for passthrough)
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

    // ── Scan Boxes ────────────────────────────────────────────────────────

    /// <summary>Called every frame from AuroCropManager with both hand aim points.</summary>
    public void UpdateScanBox(Vector3 rightAim, Vector3 leftAim,
                              Transform rightSource, Transform leftSource,
                              Vector2 worldSize)
    {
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
        _rightBox?.SetVisible(true);  _leftBox?.SetVisible(true);
        if (_rightLaser != null) _rightLaser.gameObject.SetActive(true);
        if (_leftLaser  != null) _leftLaser.gameObject.SetActive(true);
    }

    public void HideScanBoxes()
    {
        _rightBox?.SetVisible(false); _leftBox?.SetVisible(false);
        if (_rightLaser != null) _rightLaser.gameObject.SetActive(false);
        if (_leftLaser  != null) _leftLaser.gameObject.SetActive(false);
    }

    // ── Preview Quad ──────────────────────────────────────────────────────

    private void CreatePreviewQuad()
    {
        _previewQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        _previewQuad.name = "AuroCropPreview";
        Object.Destroy(_previewQuad.GetComponent<MeshCollider>());

        _previewMat = new Material(Shader.Find("Unlit/Texture"));
        _previewMat.SetInt("_ZWrite", 1);
        _previewMat.SetInt("_ZTest", (int)CompareFunction.Always);
        _previewMat.renderQueue = 3100;
        _previewQuad.GetComponent<Renderer>().material = _previewMat;
        _previewQuad.SetActive(false);

        CreateProcessingOverlay();
    }

    private void CreateProcessingOverlay()
    {
        _processingOverlay = new GameObject("ProcessingOverlay");

        var backdrop = GameObject.CreatePrimitive(PrimitiveType.Quad);
        backdrop.name = "Backdrop";
        backdrop.transform.SetParent(_processingOverlay.transform, false);
        Object.Destroy(backdrop.GetComponent<MeshCollider>());
        // Dark backdrop — alpha=1.0 for passthrough
        backdrop.GetComponent<Renderer>().material = CreatePassthroughMaterial(new Color(0.05f, 0.05f, 0.05f));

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

        _previewMat.mainTexture = tex;

        float aspect = (float)tex.width / tex.height;
        float height = 0.35f;
        _previewQuad.transform.localScale = new Vector3(height * aspect, height, 0.001f);

        PlacePreviewBesidePanel();
        _previewQuad.SetActive(true);
        ShowProcessingOverlay(true);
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
            Vector3 fwd = _playerCamera.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.001f) fwd = Vector3.forward;
            fwd.Normalize();

            Vector3 pos = _playerCamera.position + fwd * panelDistance;
            pos.y = _playerCamera.position.y + heightOffset;
            _previewQuad.transform.position = pos;
            _previewQuad.transform.LookAt(_playerCamera);
            _previewQuad.transform.Rotate(0f, 180f, 0f);
        }

        if (_processingOverlay != null)
        {
            _processingOverlay.transform.position = _previewQuad.transform.position
                - _previewQuad.transform.forward * 0.002f;
            _processingOverlay.transform.rotation = _previewQuad.transform.rotation;
            _processingOverlay.transform.localScale = _previewQuad.transform.localScale;
        }
    }

    private void ShowProcessingOverlay(bool show)
    {
        if (_processingOverlay != null) _processingOverlay.SetActive(show);
        _processingDots = 0f;
    }

    private void HidePreview()
    {
        if (_previewQuad != null) _previewQuad.SetActive(false);
        ShowProcessingOverlay(false);
    }

    // ══════════════════════════════════════════════════════════════════════
    // IMMERSIVE SPLASH SCREEN
    // ══════════════════════════════════════════════════════════════════════

    private void CreateImmersiveSplash()
    {
        // Dedicated world-space Canvas for the splash (separate from results)
        _splashRoot = new GameObject("SplashScreen");

        var canvas = _splashRoot.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = 200; // Above everything

        _splashRoot.AddComponent<CanvasScaler>();
        _splashRoot.AddComponent<GraphicRaycaster>();

        _splashCanvasGroup = _splashRoot.AddComponent<CanvasGroup>();
        _splashCanvasGroup.alpha = 0f; // Start invisible for fade-in

        var canvasRT = _splashRoot.GetComponent<RectTransform>();
        canvasRT.sizeDelta = new Vector2(1000, 700);
        canvasRT.localScale = Vector3.one * 0.001f; // 1m x 0.7m in world space

        // ── Main background ──────────────────────────────────────────
        var bgGO = MakeChild<Image>(_splashRoot, "Background");
        bgGO.color = ColourDarkBg;
        StretchToFill(bgGO.GetComponent<RectTransform>());

        // ── Accent border (green glow effect) ────────────────────────
        var borderOuter = MakeChild<Image>(_splashRoot, "BorderOuter");
        borderOuter.color = new Color(ColourGreen.r, ColourGreen.g, ColourGreen.b, 1f);
        var boRT = borderOuter.GetComponent<RectTransform>();
        boRT.anchorMin = Vector2.zero; boRT.anchorMax = Vector2.one;
        boRT.offsetMin = new Vector2(-3, -3);
        boRT.offsetMax = new Vector2(3, 3);

        var borderInner = MakeChild<Image>(_splashRoot, "BorderInner");
        borderInner.color = ColourDarkBg;
        var biRT = borderInner.GetComponent<RectTransform>();
        biRT.anchorMin = Vector2.zero; biRT.anchorMax = Vector2.one;
        biRT.offsetMin = new Vector2(3, 3);
        biRT.offsetMax = new Vector2(-3, -3);

        // ── Top accent bar ───────────────────────────────────────────
        var accentBar = MakeChild<Image>(_splashRoot, "AccentBar");
        accentBar.color = ColourGreen;
        var abRT = accentBar.GetComponent<RectTransform>();
        abRT.anchorMin = new Vector2(0.15f, 0.92f);
        abRT.anchorMax = new Vector2(0.85f, 0.925f);
        abRT.offsetMin = Vector2.zero; abRT.offsetMax = Vector2.zero;

        // ── App title ────────────────────────────────────────────────
        AddTMP(_splashRoot, "Title", "AUROCROP",
            80, FontStyles.Bold, ColourGreen, TextAlignmentOptions.Center,
            new Vector2(0.05f, 0.75f), new Vector2(0.95f, 0.92f));

        // ── Subtitle ─────────────────────────────────────────────────
        AddTMP(_splashRoot, "Subtitle", "AI-Powered Digital Agronomist",
            30, FontStyles.Normal, ColourWhite, TextAlignmentOptions.Center,
            new Vector2(0.1f, 0.66f), new Vector2(0.9f, 0.76f));

        // ── Tagline ──────────────────────────────────────────────────
        AddTMP(_splashRoot, "Tagline", "Precision Crop Analysis for Tomato Farmers",
            20, FontStyles.Italic, ColourGrey, TextAlignmentOptions.Center,
            new Vector2(0.1f, 0.59f), new Vector2(0.9f, 0.67f));

        // ── Divider line ─────────────────────────────────────────────
        var divider = MakeChild<Image>(_splashRoot, "Divider");
        divider.color = new Color(ColourGreen.r * 0.5f, ColourGreen.g * 0.5f, ColourGreen.b * 0.5f, 1f);
        var divRT = divider.GetComponent<RectTransform>();
        divRT.anchorMin = new Vector2(0.2f, 0.575f);
        divRT.anchorMax = new Vector2(0.8f, 0.58f);
        divRT.offsetMin = Vector2.zero; divRT.offsetMax = Vector2.zero;

        // ── How it works label ───────────────────────────────────────
        AddTMP(_splashRoot, "HowLabel", "HOW IT WORKS",
            18, FontStyles.Bold, ColourGreen, TextAlignmentOptions.Center,
            new Vector2(0.3f, 0.51f), new Vector2(0.7f, 0.575f));

        // ── Instruction Step Cards ───────────────────────────────────
        CreateStepCard(_splashRoot, "Step1",
            new Vector2(0.04f, 0.23f), new Vector2(0.34f, 0.51f),
            "1", "AIM", "Point your controller\nat any plant nearby");

        CreateStepCard(_splashRoot, "Step2",
            new Vector2(0.35f, 0.23f), new Vector2(0.65f, 0.51f),
            "2", "SCAN", "Pull the trigger\nto capture an image");

        CreateStepCard(_splashRoot, "Step3",
            new Vector2(0.66f, 0.23f), new Vector2(0.96f, 0.51f),
            "3", "ANALYZE", "Get instant AI\ncrop analysis results");

        // ── Bottom divider ───────────────────────────────────────────
        var divider2 = MakeChild<Image>(_splashRoot, "Divider2");
        divider2.color = new Color(ColourGreen.r * 0.3f, ColourGreen.g * 0.3f, ColourGreen.b * 0.3f, 1f);
        var div2RT = divider2.GetComponent<RectTransform>();
        div2RT.anchorMin = new Vector2(0.1f, 0.21f);
        div2RT.anchorMax = new Vector2(0.9f, 0.215f);
        div2RT.offsetMin = Vector2.zero; div2RT.offsetMax = Vector2.zero;

        // ── Connection status ────────────────────────────────────────
        var connGO = new GameObject("ConnStatus");
        connGO.transform.SetParent(_splashRoot.transform, false);
        connGO.AddComponent<RectTransform>();
        _splashConnText = connGO.AddComponent<TextMeshProUGUI>();
        _splashConnText.text = "Connecting to backend...";
        _splashConnText.fontSize = 20;
        _splashConnText.fontStyle = FontStyles.Normal;
        _splashConnText.color = ColourAmber;
        _splashConnText.alignment = TextAlignmentOptions.Center;
        var connRT = _splashConnText.GetComponent<RectTransform>();
        connRT.anchorMin = new Vector2(0.1f, 0.12f);
        connRT.anchorMax = new Vector2(0.9f, 0.21f);
        connRT.offsetMin = Vector2.zero; connRT.offsetMax = Vector2.zero;

        // ── Footer ───────────────────────────────────────────────────
        AddTMP(_splashRoot, "Footer", "Press any trigger to dismiss",
            16, FontStyles.Normal, new Color(0.5f, 0.5f, 0.5f, 1f), TextAlignmentOptions.Center,
            new Vector2(0.1f, 0.02f), new Vector2(0.9f, 0.11f));

        // ── Ambient particles ────────────────────────────────────────
        CreateAmbientParticles();

        _splashRoot.SetActive(false);
    }

    private void CreateStepCard(GameObject parent, string name,
        Vector2 anchorMin, Vector2 anchorMax,
        string number, string title, string description)
    {
        // Card background
        var card = new GameObject(name);
        card.transform.SetParent(parent.transform, false);
        var cardImg = card.AddComponent<Image>();
        cardImg.color = ColourCardBg;
        var cardRT = card.GetComponent<RectTransform>();
        cardRT.anchorMin = anchorMin;
        cardRT.anchorMax = anchorMax;
        cardRT.offsetMin = new Vector2(8, 8);
        cardRT.offsetMax = new Vector2(-8, -8);

        // Number circle
        var circleGO = new GameObject("Circle");
        circleGO.transform.SetParent(card.transform, false);
        var circleImg = circleGO.AddComponent<Image>();
        circleImg.color = ColourGreen;
        var circleRT = circleGO.GetComponent<RectTransform>();
        circleRT.anchorMin = new Vector2(0.3f, 0.72f);
        circleRT.anchorMax = new Vector2(0.7f, 0.95f);
        circleRT.offsetMin = Vector2.zero; circleRT.offsetMax = Vector2.zero;

        // Number text
        var numGO = new GameObject("Number");
        numGO.transform.SetParent(circleGO.transform, false);
        var numTMP = numGO.AddComponent<TextMeshProUGUI>();
        numTMP.text = number;
        numTMP.fontSize = 36;
        numTMP.fontStyle = FontStyles.Bold;
        numTMP.color = ColourDarkBg;
        numTMP.alignment = TextAlignmentOptions.Center;
        var numRT = numGO.GetComponent<RectTransform>();
        numRT.anchorMin = Vector2.zero; numRT.anchorMax = Vector2.one;
        numRT.offsetMin = Vector2.zero; numRT.offsetMax = Vector2.zero;

        // Title
        var titleGO = new GameObject("Title");
        titleGO.transform.SetParent(card.transform, false);
        var titleTMP = titleGO.AddComponent<TextMeshProUGUI>();
        titleTMP.text = title;
        titleTMP.fontSize = 28;
        titleTMP.fontStyle = FontStyles.Bold;
        titleTMP.color = ColourGreen;
        titleTMP.alignment = TextAlignmentOptions.Center;
        var titleRT = titleGO.GetComponent<RectTransform>();
        titleRT.anchorMin = new Vector2(0.05f, 0.45f);
        titleRT.anchorMax = new Vector2(0.95f, 0.70f);
        titleRT.offsetMin = Vector2.zero; titleRT.offsetMax = Vector2.zero;

        // Description
        var descGO = new GameObject("Description");
        descGO.transform.SetParent(card.transform, false);
        var descTMP = descGO.AddComponent<TextMeshProUGUI>();
        descTMP.text = description;
        descTMP.fontSize = 17;
        descTMP.fontStyle = FontStyles.Normal;
        descTMP.color = ColourGrey;
        descTMP.alignment = TextAlignmentOptions.Center;
        descTMP.textWrappingMode = TextWrappingModes.Normal;
        var descRT = descGO.GetComponent<RectTransform>();
        descRT.anchorMin = new Vector2(0.05f, 0.05f);
        descRT.anchorMax = new Vector2(0.95f, 0.45f);
        descRT.offsetMin = Vector2.zero; descRT.offsetMax = Vector2.zero;
    }

    private void CreateAmbientParticles()
    {
        var go = new GameObject("AmbientParticles");
        _ambientParticles = go.AddComponent<ParticleSystem>();

        // Stop auto-play so we control it
        var main = _ambientParticles.main;
        main.playOnAwake = false;
        main.startLifetime = 6f;
        main.startSpeed = 0.03f;
        main.startSize = new ParticleSystem.MinMaxCurve(0.005f, 0.015f);
        main.startColor = new Color(ColourGreen.r, ColourGreen.g, ColourGreen.b, 1f);
        main.maxParticles = 80;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.gravityModifier = -0.01f; // Slight upward float

        var emission = _ambientParticles.emission;
        emission.rateOverTime = 15f;

        var shape = _ambientParticles.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 1.5f;

        // Size over lifetime — fade in and out via size
        var sizeOverLifetime = _ambientParticles.sizeOverLifetime;
        sizeOverLifetime.enabled = true;
        var sizeCurve = new AnimationCurve();
        sizeCurve.AddKey(0f, 0f);
        sizeCurve.AddKey(0.2f, 1f);
        sizeCurve.AddKey(0.8f, 1f);
        sizeCurve.AddKey(1f, 0f);
        sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, sizeCurve);

        // Renderer — opaque material for passthrough
        var psr = go.GetComponent<ParticleSystemRenderer>();
        psr.material = CreatePassthroughMaterial(ColourGreen);
        psr.renderMode = ParticleSystemRenderMode.Billboard;
        psr.minParticleSize = 0.001f;
        psr.maxParticleSize = 0.008f;

        go.SetActive(false);
    }

    public void ShowSplash()
    {
        if (_splashRoot == null) return;
        _splashRoot.SetActive(true);
        PlaceInFront(_splashRoot.transform);

        // Position particles around the user
        if (_ambientParticles != null)
        {
            EnsureCamera();
            if (_playerCamera != null)
            {
                _ambientParticles.transform.position = _playerCamera.position;
                _ambientParticles.gameObject.SetActive(true);
                _ambientParticles.Play();
            }
        }

        // Start fade-in animation
        if (_splashAnimCoroutine != null) StopCoroutine(_splashAnimCoroutine);
        _splashAnimCoroutine = StartCoroutine(AnimateSplashIn());
    }

    public void HideSplash()
    {
        if (_splashAnimCoroutine != null) StopCoroutine(_splashAnimCoroutine);
        _splashAnimCoroutine = StartCoroutine(AnimateSplashOut());
    }

    public void UpdateSplashConnectionStatus(bool connected, string message)
    {
        if (_splashConnText != null)
        {
            _splashConnText.text = message;
            _splashConnText.color = connected ? ColourGreen : ColourAmber;
        }
    }

    private IEnumerator AnimateSplashIn()
    {
        if (_splashCanvasGroup == null) yield break;

        // Scale from small + fade in
        _splashRoot.transform.localScale = Vector3.one * 0.0007f;
        _splashCanvasGroup.alpha = 0f;

        float duration = 0.6f;
        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            // Ease-out cubic
            float ease = 1f - Mathf.Pow(1f - t, 3f);

            _splashCanvasGroup.alpha = ease;
            float scale = Mathf.Lerp(0.0007f, 0.001f, ease);
            _splashRoot.transform.localScale = Vector3.one * scale;
            yield return null;
        }

        _splashCanvasGroup.alpha = 1f;
        _splashRoot.transform.localScale = Vector3.one * 0.001f;
    }

    private IEnumerator AnimateSplashOut()
    {
        if (_splashCanvasGroup == null) yield break;

        float duration = 0.4f;
        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            // Ease-in
            float ease = t * t;
            _splashCanvasGroup.alpha = 1f - ease;
            float scale = Mathf.Lerp(0.001f, 0.0012f, ease);
            _splashRoot.transform.localScale = Vector3.one * scale;
            yield return null;
        }

        _splashCanvasGroup.alpha = 0f;
        _splashRoot.SetActive(false);

        // Stop particles
        if (_ambientParticles != null)
        {
            _ambientParticles.Stop();
            _ambientParticles.gameObject.SetActive(false);
        }
    }

    // ── Status & Results ──────────────────────────────────────────────────

    public void SetStatus(string message)
    {
        if (statusText != null) statusText.text = message;
    }

    public void ShowLoading()
    {
        HideScanBoxes();

        if (resultsPanel != null) resultsPanel.SetActive(true);
        PlaceInFront(resultsPanel?.transform);

        SetTMP(titleText,      "Analyzing Plant...");
        SetTMP(stageText,      "Processing image...");
        SetTMP(healthText,     "Please wait...");
        SetTMP(confidenceText, "");
        SetTMP(shelfLifeText,  "");
        SetTMP(recommendText,  "Sending image to AI model...\nCaptured image shown on the left.\n\nPress B or Y to cancel.");
        SetTMP(summaryText,    "");
        if (stageIndicator != null) stageIndicator.color = ColourAmber;

        SetStatus("Analyzing...");
    }

    public void ShowResults(PredictResult result)
    {
        ShowScanBoxes();
        ShowProcessingOverlay(false);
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
            string statusIcon = isRipe ? "RIPE" : "UNRIPE";
            SetTMP(titleText,      $"Result: {statusIcon}");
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
        ShowProcessingOverlay(false);
        if (resultsPanel != null) resultsPanel.SetActive(true);

        SetTMP(titleText,      "Error");
        SetTMP(stageText,      "");
        SetTMP(healthText,     error);
        SetTMP(confidenceText, "");
        SetTMP(shelfLifeText,  "");
        SetTMP(recommendText,  "Check backend connection and try again.\nPull trigger to retry.");
        if (stageIndicator != null) stageIndicator.color = ColourRed;

        SetStatus("Analysis failed - pull trigger to retry");
    }

    public void HidePanel()
    {
        ShowScanBoxes();
        HidePreview();
        if (resultsPanel != null) resultsPanel.SetActive(false);
    }

    // ── Helpers ───────────────────────────────────────────────────────────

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
        target.LookAt(_playerCamera);
        target.Rotate(0f, 180f, 0f);
    }

    private static void StretchToFill(RectTransform rt)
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

        // Animate processing overlay dots
        if (_processingOverlay != null && _processingOverlay.activeSelf && _processingText != null)
        {
            _processingDots += Time.deltaTime * 2f;
            int dots = ((int)_processingDots % 4);
            _processingText.text = "Analyzing" + new string('.', dots);
        }

        // Keep particles following the user during splash
        if (_ambientParticles != null && _ambientParticles.gameObject.activeSelf && _playerCamera != null)
        {
            _ambientParticles.transform.position = _playerCamera.position;
        }
    }

    private void OnDestroy()
    {
        if (_lastPreviewTex != null) Object.Destroy(_lastPreviewTex);
        _rightBox?.Destroy();
        _leftBox?.Destroy();
        if (_rightLaser != null) Object.Destroy(_rightLaser.gameObject);
        if (_leftLaser  != null) Object.Destroy(_leftLaser.gameObject);
        if (_processingOverlay != null) Object.Destroy(_processingOverlay);
        if (_splashRoot != null) Object.Destroy(_splashRoot);
        if (_ambientParticles != null) Object.Destroy(_ambientParticles.gameObject);
    }

    // ─────────────────────────────────────────────────────────────────────
    // Inner class — one scan box (rectangle + corner brackets)
    // ALL colors use alpha=1.0 for passthrough visibility
    // ─────────────────────────────────────────────────────────────────────

    private class ScanBoxRenderer
    {
        private readonly GameObject    _root;
        private readonly LineRenderer  _outline;
        private readonly LineRenderer[] _corners = new LineRenderer[4];
        private readonly LineRenderer  _crosshairH;
        private readonly LineRenderer  _crosshairV;
        private readonly LineRenderer  _centerDot;
        private readonly Color         _baseColor;
        private readonly Material      _mat;

        public ScanBoxRenderer(string name, Color color)
        {
            _root = new GameObject(name);
            _baseColor = color;

            _mat = CreatePassthroughMaterial(color);

            _outline = MakeLR(_root, "Outline", 0.004f, _mat);
            _outline.loop = true;
            _outline.positionCount = 4;

            for (int i = 0; i < 4; i++)
            {
                _corners[i] = MakeLR(_root, "Corner" + i, 0.005f, _mat);
                _corners[i].positionCount = 3;
            }

            // Crosshair — dimmed via RGB, not alpha
            var crossColor = new Color(color.r * 0.6f, color.g * 0.6f, color.b * 0.6f, 1f);
            var crossMat = CreatePassthroughMaterial(crossColor);
            _crosshairH = MakeLR(_root, "CrosshairH", 0.002f, crossMat);
            _crosshairH.positionCount = 2;
            _crosshairV = MakeLR(_root, "CrosshairV", 0.002f, crossMat);
            _crosshairV.positionCount = 2;

            _centerDot = MakeLR(_root, "CenterDot", 0.008f, _mat);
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

            Vector3 toCam = (camera.position - aimPoint);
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

            SetL(_corners[0], tl,  rh, -uv);
            SetL(_corners[1], tr, -rh, -uv);
            SetL(_corners[2], bl,  rh,  uv);
            SetL(_corners[3], br, -rh,  uv);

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

        private static void SetL(LineRenderer lr, Vector3 corner, Vector3 h, Vector3 v)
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
            // Force alpha=1 on vertex colors for passthrough
            lr.startColor = new Color(mat.color.r, mat.color.g, mat.color.b, 1f);
            lr.endColor   = new Color(mat.color.r, mat.color.g, mat.color.b, 1f);
            return lr;
        }
    }
}
