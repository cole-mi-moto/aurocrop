using System.Collections;
using UnityEngine;

/// <summary>
/// Main controller for AuroCrop Quest 3.
/// Supports both controllers for aiming and triggering.
/// Includes failsafe reset for stuck analysis state and
/// continuous retry for finding camera/controller anchors.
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
    public float splashDuration = 6f;

    private bool    _isAnalyzing     = false;
    private float   _lastAnalyzeTime = -999f;
    private float   _analyzeStartTime = 0f; // For failsafe timeout

    private bool      _lastTriggerWasRight = true;
    private Vector3   _rightAimPoint;
    private Vector3   _leftAimPoint;

    private Transform _trackingSpace;
    private bool      _anchorsResolved = false;
    private bool      _splashDismissed = false;

    // ─────────────────────────────────────────────────────────────

    private void Start()
    {
        TryResolveAnchors();

        if (cameraCapture != null)
        {
            cameraCapture.OnStatusChanged += s  => uiManager?.SetStatus(s);
            cameraCapture.OnCaptureFailed += HandleCaptureFailed;
            cameraCapture.OnPreviewReady  += tex => uiManager?.ShowPreview(tex);
        }

        if (apiClient != null)
        {
            apiClient.OnPredictionComplete += OnPredictionSuccess;
            apiClient.OnPredictionFailed   += OnPredictionFailed;
        }

        StartCoroutine(StartupSequence());
    }

    /// <summary>
    /// Try to find hand anchors and tracking space. Called at start and retried
    /// in Update if not yet resolved (OVRCameraRig may initialize late).
    /// </summary>
    private void TryResolveAnchors()
    {
        if (rightHandAnchor == null)
            rightHandAnchor = FindHandAnchor("RightHandAnchor");
        if (leftHandAnchor == null)
            leftHandAnchor = FindHandAnchor("LeftHandAnchor");

        if (rightHandAnchor != null && rightHandAnchor.parent != null)
            _trackingSpace = rightHandAnchor.parent;
        else if (leftHandAnchor != null && leftHandAnchor.parent != null)
            _trackingSpace = leftHandAnchor.parent;
        else
        {
            foreach (var root in UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects())
            {
                _trackingSpace = DeepFind(root.transform, "TrackingSpace");
                if (_trackingSpace != null) break;
            }
        }

        _anchorsResolved = (rightHandAnchor != null || leftHandAnchor != null) && _trackingSpace != null;

        if (_anchorsResolved)
            Debug.Log($"[AuroCropManager] Anchors resolved. TrackingSpace: {_trackingSpace.name}, " +
                      $"Right: {rightHandAnchor != null}, Left: {leftHandAnchor != null}");
        else
            Debug.Log("[AuroCropManager] Anchors not yet resolved, will retry...");
    }

    private static Transform FindHandAnchor(string anchorName)
    {
        foreach (var root in UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects())
        {
            Transform found = root.transform.Find("TrackingSpace/" + anchorName);
            if (found != null) return found;
            found = DeepFind(root.transform, anchorName);
            if (found != null) return found;
        }
        return null;
    }

    private static Transform DeepFind(Transform parent, string name)
    {
        foreach (Transform child in parent)
        {
            if (child.name == name) return child;
            Transform result = DeepFind(child, name);
            if (result != null) return result;
        }
        return null;
    }

    private IEnumerator StartupSequence()
    {
        uiManager?.ShowSplash();

        if (apiClient != null)
        {
            yield return apiClient.TestConnection((success, msg) =>
            {
                Debug.Log($"[AuroCropManager] Backend: {msg}");
                uiManager?.UpdateSplashConnectionStatus(success, success
                    ? "Connected to backend!"
                    : "WARNING: Cannot reach backend. Check API URL.");
                uiManager?.SetStatus(success
                    ? "Ready - point at a plant and pull the trigger"
                    : "WARNING: Cannot reach backend. Check API URL.");
            });
        }

        // Wait for splash duration, but allow early dismissal via trigger
        float waited = 0f;
        while (waited < splashDuration && !_splashDismissed)
        {
            waited += Time.deltaTime;
            yield return null;
        }

        uiManager?.HideSplash();
        uiManager?.SetStatus("Ready - point at a plant and pull the trigger");
    }

    // ─────────────────────────────────────────────────────────────

    private void Update()
    {
        // Retry finding anchors if not yet resolved
        if (!_anchorsResolved)
            TryResolveAnchors();

        UpdateAimPoints();
        UpdateScanBox();
        HandleInput();

        // Failsafe: reset stuck analysis state after 45 seconds
        if (_isAnalyzing && Time.time - _analyzeStartTime > 45f)
        {
            Debug.LogWarning("[AuroCropManager] Failsafe: resetting stuck analysis state after 45s.");
            _isAnalyzing = false;
            uiManager?.ShowError("Request timed out. Is the backend running?");
        }
    }

    private void UpdateAimPoints()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        if (_trackingSpace != null)
        {
            var rPos = OVRInput.GetLocalControllerPosition(OVRInput.Controller.RTouch);
            var rRot = OVRInput.GetLocalControllerRotation(OVRInput.Controller.RTouch);
            _rightAimPoint = _trackingSpace.TransformPoint(rPos)
                           + (_trackingSpace.rotation * rRot * Vector3.forward) * scanDistance;

            var lPos = OVRInput.GetLocalControllerPosition(OVRInput.Controller.LTouch);
            var lRot = OVRInput.GetLocalControllerRotation(OVRInput.Controller.LTouch);
            _leftAimPoint  = _trackingSpace.TransformPoint(lPos)
                           + (_trackingSpace.rotation * lRot * Vector3.forward) * scanDistance;
            return;
        }
        if (rightHandAnchor != null)
            _rightAimPoint = rightHandAnchor.position + rightHandAnchor.forward * scanDistance;
        if (leftHandAnchor != null)
            _leftAimPoint  = leftHandAnchor.position  + leftHandAnchor.forward  * scanDistance;
#else
        if (Camera.main != null)
        {
            Transform cam = Camera.main.transform;
            _rightAimPoint = cam.position + cam.forward * scanDistance;
            _leftAimPoint  = cam.position + cam.forward * scanDistance;
        }
#endif
    }

    private void UpdateScanBox()
    {
        if (cameraCapture == null) return;

        Transform rightSource = rightHandAnchor;
        Transform leftSource  = leftHandAnchor;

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

        // Allow dismissing at any time (including during analysis)
        if (dismiss)
        {
            if (_isAnalyzing)
            {
                // Cancel analysis
                _isAnalyzing = false;
                Debug.Log("[AuroCropManager] Analysis cancelled by user.");
                uiManager?.SetStatus("Cancelled - pull trigger to try again");
            }
            uiManager?.HidePanel();
        }

        // Allow trigger to dismiss splash early
        if (!_splashDismissed && (rightFired || leftFired))
        {
            _splashDismissed = true;
            // Don't consume the trigger — let it also start analysis
        }

        if (rightFired) { _lastTriggerWasRight = true;  TriggerAnalysis(); }
        if (leftFired)  { _lastTriggerWasRight = false; TriggerAnalysis(); }
    }

    // ─────────────────────────────────────────────────────────────

    public void TriggerAnalysis()
    {
        if (_isAnalyzing)                                    return;
        if (Time.time - _lastAnalyzeTime < cooldownSeconds) return;
        StartCoroutine(AnalyzeCoroutine());
    }

    private IEnumerator AnalyzeCoroutine()
    {
        _isAnalyzing      = true;
        _lastAnalyzeTime  = Time.time;
        _analyzeStartTime = Time.time;

        // Haptic feedback
#if UNITY_ANDROID && !UNITY_EDITOR
        var controller = _lastTriggerWasRight ? OVRInput.Controller.RTouch : OVRInput.Controller.LTouch;
        OVRInput.SetControllerVibration(0.3f, 0.4f, controller);
        StartCoroutine(StopVibrationAfter(0.15f, controller));
#endif

        uiManager?.ShowLoading();
        yield return new WaitForEndOfFrame();

        if (cameraCapture != null)
        {
            cameraCapture.AimPoint  = _lastTriggerWasRight ? _rightAimPoint : _leftAimPoint;
            cameraCapture.AimSource = _lastTriggerWasRight ? rightHandAnchor : leftHandAnchor;
            cameraCapture.CaptureAndSendFrame();
        }
        else
        {
            uiManager?.ShowError("CameraCapture component missing.");
            _isAnalyzing = false;
        }
    }

#if UNITY_ANDROID && !UNITY_EDITOR
    private IEnumerator StopVibrationAfter(float seconds, OVRInput.Controller controller)
    {
        yield return new WaitForSeconds(seconds);
        OVRInput.SetControllerVibration(0f, 0f, controller);
    }
#endif

    public void SendImageToBackend(byte[] imageData)
    {
        if (imageData == null || imageData.Length == 0)
        {
            uiManager?.ShowError("Empty image data.");
            _isAnalyzing = false;
            return;
        }

        Debug.Log($"[AuroCropManager] Sending {imageData.Length} bytes.");

        if (apiClient != null)
        {
            apiClient.SendPrediction(imageData);
            StartCoroutine(WaitForPrediction());
        }
        else
        {
            uiManager?.ShowError("APIClient component missing.");
            _isAnalyzing = false;
        }
    }

    private void HandleCaptureFailed(string error)
    {
        Debug.LogError($"[AuroCropManager] Capture failed: {error}");
        uiManager?.ShowError(error);
        _isAnalyzing = false;
    }

    private IEnumerator WaitForPrediction()
    {
        float timeout = 35f;
        while (apiClient != null && apiClient.IsBusy && timeout > 0)
        {
            // Check if user cancelled
            if (!_isAnalyzing)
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
        }
        _isAnalyzing = false;
    }

    private void OnPredictionSuccess(PredictResult result)
    {
        Debug.Log($"[AuroCropManager] Result: {result.ripenessLabel} ({result.confidence}%)");

        // Success haptic
#if UNITY_ANDROID && !UNITY_EDITOR
        OVRInput.SetControllerVibration(0.1f, 0.2f, OVRInput.Controller.RTouch);
        OVRInput.SetControllerVibration(0.1f, 0.2f, OVRInput.Controller.LTouch);
        StartCoroutine(StopVibrationAfter(0.1f, OVRInput.Controller.RTouch));
        StartCoroutine(StopVibrationAfter(0.1f, OVRInput.Controller.LTouch));
#endif

        uiManager?.ShowResults(result);
        _isAnalyzing = false;
    }

    private void OnPredictionFailed(string error)
    {
        Debug.LogError($"[AuroCropManager] API error: {error}");
        uiManager?.ShowError(error);
        _isAnalyzing = false;
    }
}
