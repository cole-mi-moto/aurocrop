using System.Collections;
using UnityEngine;

/// <summary>
/// Main orchestrator for AuroCrop Quest 3.
/// Wires components, handles input, manages state.
/// Analysis ONLY triggers on explicit trigger press, never automatically.
///
/// STATE MACHINE:
///   Splash → Ready (scan boxes visible) → Analyzing → Results → Ready
/// </summary>
public class AuroCropManager : MonoBehaviour
{
    [Header("Component References")]
    public CameraCapture cameraCapture;
    public APIClient     apiClient;
    public UIManager     uiManager;

    [Header("Controller Anchors — drag from OVRCameraRig/TrackingSpace")]
    [Tooltip("OVRCameraRig > TrackingSpace > RightHandAnchor")]
    public Transform rightHandAnchor;
    [Tooltip("OVRCameraRig > TrackingSpace > LeftHandAnchor")]
    public Transform leftHandAnchor;

    [Tooltip("How far ahead of the controller the scan box floats (metres)")]
    public float scanDistance = 1.0f;

    [Header("Input Settings")]
    public float cooldownSeconds = 3f;

    [Header("Splash Settings")]
    public float splashDuration = 8f;

    private enum AppState { Splash, Ready, Analyzing }
    private AppState _state = AppState.Splash;

    private float   _lastAnalyzeTime  = -999f;
    private float   _analyzeStartTime = 0f;

    private bool      _lastTriggerWasRight = true;
    private Vector3   _rightAimPoint;
    private Vector3   _leftAimPoint;

    // Resolved controller anchors (children of hand anchors, better aim direction)
    private Transform _rightControllerAnchor;
    private Transform _leftControllerAnchor;
    private bool      _anchorsResolved = false;

    // ─────────────────────────────────────────────────────────────

    private void Start()
    {
        if (cameraCapture != null)
        {
            cameraCapture.OnStatusChanged += s  => uiManager?.SetStatus(s);
            cameraCapture.OnCaptureFailed += HandleCaptureFailed;
        }

        if (apiClient != null)
        {
            apiClient.OnPredictionComplete += OnPredictionSuccess;
            apiClient.OnPredictionFailed   += OnPredictionFailed;
        }

        // Hide scan boxes during splash
        uiManager?.HideScanBoxes();

        StartCoroutine(StartupSequence());
    }

    // ── Anchor Resolution ─────────────────────────────────────────

    private void TryResolveAnchors()
    {
        if (_anchorsResolved) return;

        // Find hand anchors if not wired via Inspector
        if (rightHandAnchor == null)
            rightHandAnchor = FindDeep("RightHandAnchor");
        if (leftHandAnchor == null)
            leftHandAnchor = FindDeep("LeftHandAnchor");

        // Use ControllerAnchor children for better aim direction.
        // RightControllerAnchor is a child of RightHandAnchor in OVRCameraRig.
        if (rightHandAnchor != null && _rightControllerAnchor == null)
        {
            _rightControllerAnchor = rightHandAnchor.Find("RightControllerAnchor");
            if (_rightControllerAnchor == null)
                _rightControllerAnchor = rightHandAnchor; // fallback to hand
        }

        if (leftHandAnchor != null && _leftControllerAnchor == null)
        {
            _leftControllerAnchor = leftHandAnchor.Find("LeftControllerAnchor");
            if (_leftControllerAnchor == null)
                _leftControllerAnchor = leftHandAnchor;
        }

        _anchorsResolved = (_rightControllerAnchor != null || _leftControllerAnchor != null);

        if (_anchorsResolved)
            Debug.Log($"[AuroCropManager] Anchors resolved! Right={_rightControllerAnchor?.name}, Left={_leftControllerAnchor?.name}");
        else
            Debug.Log($"[AuroCropManager] Anchors NOT resolved. rightHand={rightHandAnchor != null}, leftHand={leftHandAnchor != null}");
    }

    private static Transform FindDeep(string name)
    {
        foreach (var root in UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects())
        {
            Transform found = FindRecursive(root.transform, name);
            if (found != null) return found;
        }
        return null;
    }

    private static Transform FindRecursive(Transform parent, string name)
    {
        if (parent.name == name) return parent;
        foreach (Transform child in parent)
        {
            Transform result = FindRecursive(child, name);
            if (result != null) return result;
        }
        return null;
    }

    // ── Startup ───────────────────────────────────────────────────

    private IEnumerator StartupSequence()
    {
        _state = AppState.Splash;

        // Give OVRCameraRig a moment to initialize
        yield return null;
        yield return null;

        TryResolveAnchors();

        // Show splash (UIManager waits for camera internally)
        uiManager?.ShowSplash();

        // Test backend connection
        if (apiClient != null)
        {
            yield return apiClient.TestConnection((success, msg) =>
            {
                Debug.Log($"[AuroCropManager] Backend: {msg}");
                uiManager?.UpdateSplashConnectionStatus(success, success
                    ? "Backend connected - ready to scan!"
                    : "Backend offline - check your connection");
            });
        }

        // Wait for splash duration, allow early dismiss via trigger
        bool dismissed = false;
        float waited = 0f;
        while (waited < splashDuration && !dismissed)
        {
            waited += Time.deltaTime;

#if UNITY_ANDROID && !UNITY_EDITOR
            if (OVRInput.GetDown(OVRInput.Button.PrimaryIndexTrigger, OVRInput.Controller.RTouch) ||
                OVRInput.GetDown(OVRInput.Button.PrimaryIndexTrigger, OVRInput.Controller.LTouch))
                dismissed = true;
#endif
#if UNITY_EDITOR
            if (Input.GetKeyDown(KeyCode.Space))
                dismissed = true;
#endif
            yield return null;
        }

        // Transition to ready state
        uiManager?.HideSplash();

        // Small delay for splash fade-out animation
        yield return new WaitForSeconds(0.5f);

        _state = AppState.Ready;
        uiManager?.ShowScanBoxes();
        uiManager?.SetStatus("Point at a plant and pull the trigger to scan");

        Debug.Log($"[AuroCropManager] STATE=Ready. anchorsResolved={_anchorsResolved}, " +
                  $"rightCtrl={_rightControllerAnchor?.name ?? "NULL"}, leftCtrl={_leftControllerAnchor?.name ?? "NULL"}, " +
                  $"Camera.main={Camera.main?.name ?? "NULL"}");
    }

    // ── Update Loop ───────────────────────────────────────────────

    private void Update()
    {
        if (!_anchorsResolved)
            TryResolveAnchors();

        if (_state == AppState.Ready || _state == AppState.Analyzing)
        {
            UpdateAimPoints();
            if (_state == AppState.Ready)
                UpdateScanBox();
        }

        HandleInput();

        // Failsafe: reset stuck analysis state after 45 seconds
        if (_state == AppState.Analyzing && Time.time - _analyzeStartTime > 45f)
        {
            Debug.LogWarning("[AuroCropManager] Failsafe: resetting stuck analysis state after 45s.");
            _state = AppState.Ready;
            uiManager?.ShowError("Request timed out. Is the backend running?");
            uiManager?.ShowScanBoxes();
        }
    }

    private void UpdateAimPoints()
    {
        // Use controller anchor transforms directly — OVRCameraRig already updates
        // them to world-space every frame. Controller anchors point where the
        // physical controller is aimed, giving natural "point and shoot" control.
        if (_rightControllerAnchor != null)
            _rightAimPoint = _rightControllerAnchor.position + _rightControllerAnchor.forward * scanDistance;
        if (_leftControllerAnchor != null)
            _leftAimPoint = _leftControllerAnchor.position + _leftControllerAnchor.forward * scanDistance;

        // Fallback: if no anchors resolved, use headset forward so scan box is at
        // least visible (better than invisible at origin). Works on device AND editor.
        if (_rightControllerAnchor == null && _leftControllerAnchor == null)
        {
            Camera cam = Camera.main;
            if (cam != null)
            {
                _rightAimPoint = cam.transform.position + cam.transform.forward * scanDistance;
                _leftAimPoint  = cam.transform.position + cam.transform.forward * scanDistance;
            }
        }
    }

    private void UpdateScanBox()
    {
        if (cameraCapture == null) return;

        // Pass source transforms for laser rendering. If controller anchors
        // aren't resolved, fall back to camera so the scan box still appears.
        Transform rightSource = _rightControllerAnchor;
        Transform leftSource  = _leftControllerAnchor;

        if (rightSource == null && leftSource == null && Camera.main != null)
            rightSource = Camera.main.transform;

        uiManager?.UpdateScanBox(
            _rightAimPoint, _leftAimPoint,
            rightSource, leftSource,
            cameraCapture.scanBoxWorldSize);
    }

    private void HandleInput()
    {
        bool rightFired = false;
        bool leftFired  = false;
        bool dismiss    = false;

#if UNITY_ANDROID && !UNITY_EDITOR
        rightFired = OVRInput.GetDown(OVRInput.Button.PrimaryIndexTrigger, OVRInput.Controller.RTouch);
        leftFired  = OVRInput.GetDown(OVRInput.Button.PrimaryIndexTrigger, OVRInput.Controller.LTouch);

        dismiss = OVRInput.GetDown(OVRInput.Button.Two, OVRInput.Controller.RTouch)
               || OVRInput.GetDown(OVRInput.Button.Two, OVRInput.Controller.LTouch);
#endif

#if UNITY_EDITOR
        rightFired = Input.GetKeyDown(KeyCode.Space);
        leftFired  = Input.GetKeyDown(KeyCode.LeftShift);
        dismiss    = Input.GetKeyDown(KeyCode.Escape);
#endif

        // Dismiss results/errors at any time
        if (dismiss && _state != AppState.Splash)
        {
            if (_state == AppState.Analyzing)
            {
                Debug.Log("[AuroCropManager] Analysis cancelled by user.");
                uiManager?.SetStatus("Cancelled - pull trigger to try again");
            }
            _state = AppState.Ready;
            uiManager?.HidePanel();
            uiManager?.ShowScanBoxes();
        }

        // Trigger analysis only in Ready state
        if (_state == AppState.Ready)
        {
            if (rightFired) { _lastTriggerWasRight = true;  TriggerAnalysis(); }
            if (leftFired)  { _lastTriggerWasRight = false; TriggerAnalysis(); }
        }
    }

    // ── Analysis ──────────────────────────────────────────────────

    public void TriggerAnalysis()
    {
        if (_state != AppState.Ready) return;
        if (Time.time - _lastAnalyzeTime < cooldownSeconds) return;
        StartCoroutine(AnalyzeCoroutine());
    }

    private IEnumerator AnalyzeCoroutine()
    {
        _state = AppState.Analyzing;
        _lastAnalyzeTime  = Time.time;
        _analyzeStartTime = Time.time;

        // Haptic feedback
#if UNITY_ANDROID && !UNITY_EDITOR
        var controller = _lastTriggerWasRight ? OVRInput.Controller.RTouch : OVRInput.Controller.LTouch;
        OVRInput.SetControllerVibration(0.3f, 0.4f, controller);
        StartCoroutine(StopVibrationAfter(0.15f, controller));
#endif

        uiManager?.HideScanBoxes();
        uiManager?.ShowLoading();

        yield return new WaitForEndOfFrame();

        if (cameraCapture == null)
        {
            uiManager?.ShowError("CameraCapture component missing.");
            _state = AppState.Ready;
            uiManager?.ShowScanBoxes();
            yield break;
        }

        Debug.Log("[AuroCropManager] Capturing frame...");
        Texture2D captureTex = cameraCapture.CaptureFrameAsTexture();
        Debug.Log($"[AuroCropManager] CaptureFrameAsTexture returned: {(captureTex != null ? $"{captureTex.width}x{captureTex.height}" : "NULL")}");
        if (captureTex == null)
        {
            uiManager?.ShowError("Could not capture camera frame.");
            _state = AppState.Ready;
            uiManager?.ShowScanBoxes();
            yield break;
        }

        uiManager?.ShowPreview(captureTex);
        uiManager?.SetStatus("Sending to AI model...");

        byte[] jpegBytes = captureTex.EncodeToJPG(85);

        if (jpegBytes == null || jpegBytes.Length == 0)
        {
            uiManager?.ShowError("JPEG encoding failed.");
            _state = AppState.Ready;
            uiManager?.ShowScanBoxes();
            yield break;
        }

        Debug.Log($"[AuroCropManager] Sending {jpegBytes.Length} bytes to backend.");

        if (apiClient != null)
        {
            apiClient.SendPrediction(jpegBytes);
            yield return StartCoroutine(WaitForPrediction());
        }
        else
        {
            uiManager?.ShowError("APIClient component missing.");
            _state = AppState.Ready;
            uiManager?.ShowScanBoxes();
        }
    }

#if UNITY_ANDROID && !UNITY_EDITOR
    private IEnumerator StopVibrationAfter(float seconds, OVRInput.Controller controller)
    {
        yield return new WaitForSeconds(seconds);
        OVRInput.SetControllerVibration(0f, 0f, controller);
    }
#endif

    private void HandleCaptureFailed(string error)
    {
        Debug.LogError($"[AuroCropManager] Capture failed: {error}");
        uiManager?.ShowError(error);
        _state = AppState.Ready;
        uiManager?.ShowScanBoxes();
    }

    private IEnumerator WaitForPrediction()
    {
        float timeout = 35f;
        while (apiClient != null && apiClient.IsBusy && timeout > 0)
        {
            if (_state != AppState.Analyzing)
            {
                Debug.Log("[AuroCropManager] Prediction wait cancelled.");
                yield break;
            }
            timeout -= Time.deltaTime;
            yield return null;
        }
        if (timeout <= 0)
        {
            uiManager?.ShowError("Request timed out. Is the backend running?");
            _state = AppState.Ready;
            uiManager?.ShowScanBoxes();
        }
    }

    private void OnPredictionSuccess(PredictResult result)
    {
        Debug.Log($"[AuroCropManager] Result: {result.ripenessLabel} ({result.confidence}%)");

#if UNITY_ANDROID && !UNITY_EDITOR
        OVRInput.SetControllerVibration(0.1f, 0.2f, OVRInput.Controller.RTouch);
        OVRInput.SetControllerVibration(0.1f, 0.2f, OVRInput.Controller.LTouch);
        StartCoroutine(StopVibrationAfter(0.1f, OVRInput.Controller.RTouch));
        StartCoroutine(StopVibrationAfter(0.1f, OVRInput.Controller.LTouch));
#endif

        uiManager?.ShowResults(result);
        _state = AppState.Ready;
    }

    private void OnPredictionFailed(string error)
    {
        Debug.LogError($"[AuroCropManager] API error: {error}");
        uiManager?.ShowError(error);
        _state = AppState.Ready;
        uiManager?.ShowScanBoxes();
    }
}
