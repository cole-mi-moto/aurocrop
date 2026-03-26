using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Rendering;
using TMPro;

/// <summary>
/// Manages all in-world UI for AuroCrop Quest 3.
///
/// Scan boxes   — two independent world-space LineRenderer rectangles,
///                one per hand, always visible while idle.
/// Preview      — a world-space Quad that floats beside the results panel
///                showing the actual cropped photo sent to the model.
/// Splash       — programmatically built inside the existing resultsCanvas.
/// Results panel — uses the existing Inspector-assigned GameObjects/texts.
///
/// NOTE: All world-space materials use ZTest Always + ZWrite On so they
///       render on top of Quest 3 passthrough (which composites as an underlay).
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

    // ── Colours ───────────────────────────────────────────────────────────
    private static readonly Color ColourGreen  = new Color(0.52f, 0.80f, 0.09f);
    private static readonly Color ColourAmber  = new Color(0.98f, 0.75f, 0.15f);
    private static readonly Color ColourRed    = new Color(0.94f, 0.27f, 0.27f);
    private static readonly Color ColourDarkBg = new Color(0.07f, 0.11f, 0.15f, 0.95f);

    // ── Runtime objects ───────────────────────────────────────────────────
    private Transform  _playerCamera;
    private GameObject _splashPanel;

    // One scan box per hand (world-space LineRenderer rectangles)
    private ScanBoxRenderer _rightBox;
    private ScanBoxRenderer _leftBox;

    // Laser pointer rays from controller to scan box
    private LineRenderer _rightLaser;
    private LineRenderer _leftLaser;

    // Preview: a world-space Quad floating beside the results panel
    private GameObject _previewQuad;
    private Material   _previewMat;
    private Texture2D  _lastPreviewTex;

    // Processing overlay on preview
    private GameObject      _processingOverlay;
    private TextMeshProUGUI _processingText;
    private float           _processingDots = 0f;

    // ─────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Creates a material that renders ON TOP of Quest 3 passthrough.
    /// Standard Sprites/Default uses ZWrite Off + Transparent queue which
    /// gets composited behind or invisible over the passthrough underlay.
    /// This forces ZWrite On + ZTest Always so it always draws in front.
    /// </summary>
    private static Material CreatePassthroughMaterial(Color color)
    {
        var mat = new Material(Shader.Find("Sprites/Default"));
        mat.color = color;
        mat.SetInt("_ZWrite", 1);
        mat.SetInt("_ZTest", (int)CompareFunction.Always);
        mat.renderQueue = 3100; // After standard transparent, over passthrough
        return mat;
    }

    private void Start()
    {
        _playerCamera = Camera.main?.transform;

        if (resultsPanel != null) resultsPanel.SetActive(false);
        SetStatus("Initializing...");

        _rightBox = new ScanBoxRenderer("ScanBox_Right", ColourGreen);
        _leftBox  = new ScanBoxRenderer("ScanBox_Left",  ColourGreen);

        CreateLaserPointers();
        CreatePreviewQuad();
        CreateSplashPanel();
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
        // Fade laser from bright at controller to subtle at scan box
        lr.startColor = new Color(ColourGreen.r, ColourGreen.g, ColourGreen.b, 0.8f);
        lr.endColor   = new Color(ColourGreen.r, ColourGreen.g, ColourGreen.b, 0.2f);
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
        if (_playerCamera == null) return;

        bool rightActive = rightSource != null;
        bool leftActive  = leftSource  != null;

        _rightBox.Update(rightAim, worldSize, _playerCamera, rightActive);
        _leftBox .Update(leftAim,  worldSize, _playerCamera, leftActive);

        // Update laser pointers from controller to scan box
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

        // Unlit/Texture with ZTest Always so it renders over passthrough
        _previewMat = new Material(Shader.Find("Unlit/Texture"));
        _previewMat.SetInt("_ZWrite", 1);
        _previewMat.SetInt("_ZTest", (int)CompareFunction.Always);
        _previewMat.renderQueue = 3100;
        _previewQuad.GetComponent<Renderer>().material = _previewMat;
        _previewQuad.SetActive(false);

        // Create processing overlay — a semi-transparent quad with "Analyzing..." text
        CreateProcessingOverlay();
    }

    private void CreateProcessingOverlay()
    {
        _processingOverlay = new GameObject("ProcessingOverlay");

        // Semi-transparent dark backdrop quad — passthrough-compatible
        var backdrop = GameObject.CreatePrimitive(PrimitiveType.Quad);
        backdrop.name = "Backdrop";
        backdrop.transform.SetParent(_processingOverlay.transform, false);
        Object.Destroy(backdrop.GetComponent<MeshCollider>());
        backdrop.GetComponent<Renderer>().material = CreatePassthroughMaterial(new Color(0f, 0f, 0f, 0.5f));

        // "Analyzing..." text via world-space Canvas
        var canvasGO = new GameObject("OverlayCanvas");
        canvasGO.transform.SetParent(_processingOverlay.transform, false);
        var canvas = canvasGO.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        // Add CanvasScaler + GraphicRaycaster so TMP renders in world space on Quest
        canvasGO.AddComponent<CanvasScaler>();
        var canvasRT = canvasGO.GetComponent<RectTransform>();
        canvasRT.sizeDelta = new Vector2(400, 100);
        canvasRT.localScale = Vector3.one * 0.001f; // world-space scale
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

    /// <summary>
    /// Display the cropped photo beside the results panel.
    /// Called by CameraCapture via OnPreviewReady before the API response arrives.
    /// Shows the image prominently so the user knows what is being analyzed.
    /// </summary>
    public void ShowPreview(Texture2D tex)
    {
        if (tex == null || _previewQuad == null) return;

        if (_lastPreviewTex != null) Object.Destroy(_lastPreviewTex);
        _lastPreviewTex = tex;

        _previewMat.mainTexture = tex;

        // Size the quad proportionally to the texture
        float aspect = (float)tex.width / tex.height;
        float height = 0.35f; // 35 cm tall — slightly larger for visibility
        _previewQuad.transform.localScale = new Vector3(height * aspect, height, 0.001f);

        // Position it to the left of the results panel, same facing direction
        PlacePreviewBesidePanel();
        _previewQuad.SetActive(true);

        // Show processing overlay on the preview
        ShowProcessingOverlay(true);
    }

    private void PlacePreviewBesidePanel()
    {
        if (_previewQuad == null) return;
        if (_playerCamera == null) { _playerCamera = Camera.main?.transform; if (_playerCamera == null) return; }

        if (resultsPanel != null && resultsPanel.activeSelf)
        {
            // Place beside the results panel
            Transform p = resultsPanel.transform;
            _previewQuad.transform.position = p.position - p.right * 0.50f;
            _previewQuad.transform.rotation = p.rotation;
        }
        else
        {
            // No results panel visible yet — place directly in front of the user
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

        // Position processing overlay to match preview quad
        if (_processingOverlay != null)
        {
            _processingOverlay.transform.position = _previewQuad.transform.position
                - _previewQuad.transform.forward * 0.002f; // slightly in front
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

    // ── Splash Screen ─────────────────────────────────────────────────────

    private void CreateSplashPanel()
    {
        if (resultsCanvas == null) return;

        _splashPanel = new GameObject("SplashPanel");
        _splashPanel.transform.SetParent(resultsCanvas.transform, false);

        Image bg = _splashPanel.AddComponent<Image>();
        bg.color = ColourDarkBg;
        StretchToFill(_splashPanel.GetComponent<RectTransform>());

        // Border tint
        var bdr = MakeChild<Image>(_splashPanel, "Border");
        bdr.color = new Color(ColourGreen.r, ColourGreen.g, ColourGreen.b, 0.45f);
        var bdrRT = bdr.GetComponent<RectTransform>();
        bdrRT.anchorMin = Vector2.zero; bdrRT.anchorMax = Vector2.one;
        bdrRT.sizeDelta = new Vector2(-8f, -8f); bdrRT.localScale = Vector3.one;

        AddTMP(_splashPanel, "Title",   "AuroCrop",
               72, FontStyles.Bold,   ColourGreen, TextAlignmentOptions.Center,
               new Vector2(0f, 0.52f),    new Vector2(1f, 0.92f));
        AddTMP(_splashPanel, "Tag",     "AI-Powered Crop Analysis",
               28, FontStyles.Normal, Color.white, TextAlignmentOptions.Center,
               new Vector2(0.05f, 0.34f), new Vector2(0.95f, 0.55f));
        AddTMP(_splashPanel, "Instr",   "Point at a plant — pull either trigger to analyze",
               20, FontStyles.Normal, new Color(0.75f,0.75f,0.75f), TextAlignmentOptions.Center,
               new Vector2(0.08f, 0.14f), new Vector2(0.92f, 0.36f));
        AddTMP(_splashPanel, "Conn",    "Connecting to backend...",
               17, FontStyles.Normal, ColourAmber, TextAlignmentOptions.Center,
               new Vector2(0.1f, 0.01f),  new Vector2(0.9f, 0.14f));

        _splashPanel.SetActive(false);
    }

    public void ShowSplash()
    {
        if (_splashPanel == null) return;
        _splashPanel.SetActive(true);
        PlaceInFront(_splashPanel.transform);
    }

    public void HideSplash() { if (_splashPanel != null) _splashPanel.SetActive(false); }

    // ── Status & Results ──────────────────────────────────────────────────

    public void SetStatus(string message)
    {
        if (statusText != null) statusText.text = message;
    }

    public void ShowLoading()
    {
        HideScanBoxes();
        // NOTE: Do NOT hide the preview here — it will be shown by OnPreviewReady
        // so the user can see what image is being analyzed while waiting

        if (resultsPanel != null) resultsPanel.SetActive(true);
        PlaceInFront(resultsPanel?.transform);

        SetTMP(titleText,      "Analyzing Plant...");
        SetTMP(stageText,      "Processing image...");
        SetTMP(healthText,     "Please wait...");
        SetTMP(confidenceText, "");
        SetTMP(shelfLifeText,  "");
        SetTMP(recommendText,  "Sending image to AI model...\nCaptured image shown on the left.");
        SetTMP(summaryText,    "");
        if (stageIndicator != null) stageIndicator.color = ColourAmber;

        SetStatus("Analyzing...");
    }

    public void ShowResults(PredictResult result)
    {
        ShowScanBoxes();
        // Hide the processing overlay, keep preview visible alongside results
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

        SetStatus("Done — press B or Y to dismiss, trigger to scan again");
    }

    public void ShowError(string error)
    {
        ShowScanBoxes();
        if (resultsPanel != null) resultsPanel.SetActive(true);

        SetTMP(titleText,      "Error");
        SetTMP(stageText,      "");
        SetTMP(healthText,     error);
        SetTMP(confidenceText, "");
        SetTMP(shelfLifeText,  "");
        SetTMP(recommendText,  "Check backend connection and try again.");
        if (stageIndicator != null) stageIndicator.color = ColourRed;

        SetStatus("Analysis failed — pull trigger to retry");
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
        if (_playerCamera == null) { _playerCamera = Camera.main?.transform; if (_playerCamera == null) return; }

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
        var tmp = MakeChild<TextMeshProUGUI>(parent, name);
        tmp.text = text; tmp.fontSize = size; tmp.fontStyle = style;
        tmp.color = color; tmp.alignment = align;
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
        // Animate the processing overlay text dots
        if (_processingOverlay != null && _processingOverlay.activeSelf && _processingText != null)
        {
            _processingDots += Time.deltaTime * 2f;
            int dots = ((int)_processingDots % 4);
            _processingText.text = "Analyzing" + new string('.', dots);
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
    }

    // ─────────────────────────────────────────────────────────────────────
    // Inner class — one scan box (rectangle + corner brackets)
    // ─────────────────────────────────────────────────────────────────────

    private class ScanBoxRenderer
    {
        private readonly GameObject   _root;
        private readonly LineRenderer _outline;
        private readonly LineRenderer[] _corners = new LineRenderer[4];
        private readonly LineRenderer _crosshairH; // horizontal crosshair line
        private readonly LineRenderer _crosshairV; // vertical crosshair line
        private readonly LineRenderer _centerDot;  // center dot
        private readonly Color        _baseColor;
        private readonly Material     _mat;

        public ScanBoxRenderer(string name, Color color)
        {
            _root = new GameObject(name);
            _baseColor = color;

            // Use passthrough-compatible material (ZTest Always + ZWrite On)
            _mat = CreatePassthroughMaterial(color);

            _outline = MakeLR(_root, "Outline", 0.004f, _mat);
            _outline.loop = true;
            _outline.positionCount = 4;

            for (int i = 0; i < 4; i++)
            {
                _corners[i] = MakeLR(_root, "Corner" + i, 0.005f, _mat);
                _corners[i].positionCount = 3; // L-shape
            }

            // Center crosshair — small cross in the middle of the scan box
            var crossMat = CreatePassthroughMaterial(new Color(color.r, color.g, color.b, 0.6f));
            _crosshairH = MakeLR(_root, "CrosshairH", 0.002f, crossMat);
            _crosshairH.positionCount = 2;
            _crosshairV = MakeLR(_root, "CrosshairV", 0.002f, crossMat);
            _crosshairV.positionCount = 2;

            // Center dot
            _centerDot = MakeLR(_root, "CenterDot", 0.008f, _mat);
            _centerDot.positionCount = 2;
        }

        public void Update(Vector3 aimPoint, Vector2 worldSize,
                           Transform camera, bool hasSource)
        {
            // If no hand source was found, don't show this box
            if (!hasSource) { SetVisible(false); return; }
            SetVisible(true);

            // Subtle breathing pulse on the corner brackets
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

            // Corner L-brackets with pulse (22% * pulse of side length)
            float ch = worldSize.x * 0.22f * pulse;
            float cv = worldSize.y * 0.22f * pulse;
            Vector3 rh = right * ch, uv = up * cv;

            SetL(_corners[0], tl,  rh, -uv);  // top-left
            SetL(_corners[1], tr, -rh, -uv);  // top-right
            SetL(_corners[2], bl,  rh,  uv);  // bottom-left
            SetL(_corners[3], br, -rh,  uv);  // bottom-right

            // Pulse corner bracket width
            float cornerWidth = 0.005f * pulse;
            for (int i = 0; i < 4; i++)
            {
                _corners[i].startWidth = cornerWidth;
                _corners[i].endWidth   = cornerWidth;
            }

            // Center crosshair — small cross (8% of box size)
            float crossLen = worldSize.x * 0.08f;
            _crosshairH.SetPosition(0, aimPoint - right * crossLen);
            _crosshairH.SetPosition(1, aimPoint + right * crossLen);
            _crosshairV.SetPosition(0, aimPoint - up * crossLen);
            _crosshairV.SetPosition(1, aimPoint + up * crossLen);

            // Center dot — a tiny line segment at the aim point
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
            lr.startColor = mat.color; lr.endColor = mat.color;
            return lr;
        }
    }
}
