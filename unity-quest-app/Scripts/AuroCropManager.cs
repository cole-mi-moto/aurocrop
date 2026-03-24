using System.Collections;
using UnityEngine;

/// <summary>
/// Main controller for AuroCrop Quest 3.
/// Supports both controllers for aiming and triggering.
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
    public float splashDuration = 4f;

    private bool    _isAnalyzing     = false;
    private float   _lastAnalyzeTime = -999f;

    // Which hand last fired — drives the active aim point
    private bool      _lastTriggerWasRight = true;
    private Vector3   _rightAimPoint;
    private Vector3   _leftAimPoint;

    // TrackingSpace transform — needed to convert OVRInput local coords to world space
    private Transform _trackingSpace;

    // ─────────────────────────────────────────────────────────────

    private void Start()
    {
        // Auto-find hand anchors if not assigned in Inspector
        if (rightHandAnchor == null)
            rightHandAnchor = FindHandAnchor("RightHandAnchor");
        if (leftHandAnchor == null)
            leftHandAnchor = FindHandAnchor("LeftHandAnchor");

        if (rightHandAnchor == null && leftHandAnchor == null)
            Debug.LogWarning("[AuroCropManager] Could not find hand anchors — scan box will follow head. " +
                             "Drag RightHandAnchor and LeftHandAnchor from OVRCameraRig/TrackingSpace into the Inspector.");

        // Cache TrackingSpace (parent of the hand anchors) for OVRInput world-space conversion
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
        Debug.Log($"[AuroCropManager] TrackingSpace: {(_trackingSpace != null ? _trackingSpace.name : "NOT FOUND")}");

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

    private static Transform FindHandAnchor(string anchorName)
    {
        // Search all GameObjects including inactive ones
        foreach (var root in UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects())
        {
            Transform found = root.transform.Find("TrackingSpace/" + anchorName);
            if (found != null) return found;
            // Broader search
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
                uiManager?.SetStatus(success
                    ? "Ready — point at a plant and pull the trigger"
                    : "WARNING: Cannot reach backend. Check API URL.");
            });
        }

        yield return new WaitForSeconds(splashDuration);
        uiManager?.HideSplash();
        uiManager?.SetStatus("Ready — point at a plant and pull the trigger");
    }

    // ─────────────────────────────────────────────────────────────

    private void Update()
    {
        UpdateAimPoints();
        UpdateScanBox();
        HandleInput();
    }

    private void UpdateAimPoints()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        // On device: use OVRInput local poses transformed through TrackingSpace.
        // This is more reliable than reading the hand anchor Transform.forward
        // because it sources data directly from the tracking subsystem.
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
        // Fallback if TrackingSpace not found: try anchor transforms
        if (rightHandAnchor != null)
            _rightAimPoint = rightHandAnchor.position + rightHandAnchor.forward * scanDistance;
        if (leftHandAnchor != null)
            _leftAimPoint  = leftHandAnchor.position  + leftHandAnchor.forward  * scanDistance;
#else
        // Editor: both scan boxes follow Camera.main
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

        // Show the scan box on BOTH hands simultaneously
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

#if UNITY_ANDROID && !UNITY_EDITOR
        rightFired = OVRInput.GetDown(OVRInput.Button.PrimaryIndexTrigger, OVRInput.Controller.RTouch);
        leftFired  = OVRInput.GetDown(OVRInput.Button.PrimaryIndexTrigger, OVRInput.Controller.LTouch);

        if (OVRInput.GetDown(OVRInput.Button.Two, OVRInput.Controller.RTouch)
         || OVRInput.GetDown(OVRInput.Button.Two, OVRInput.Controller.LTouch))
            uiManager?.HidePanel();
#endif

#if UNITY_EDITOR
        rightFired = Input.GetKeyDown(KeyCode.Space);
        leftFired  = Input.GetKeyDown(KeyCode.LeftShift);
        if (Input.GetKeyDown(KeyCode.Escape)) uiManager?.HidePanel();
#endif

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
        _isAnalyzing     = true;
        _lastAnalyzeTime = Time.time;

        // Haptic feedback — short buzz on the triggering controller
#if UNITY_ANDROID && !UNITY_EDITOR
        var controller = _lastTriggerWasRight ? OVRInput.Controller.RTouch : OVRInput.Controller.LTouch;
        OVRInput.SetControllerVibration(0.3f, 0.4f, controller);
        StartCoroutine(StopVibrationAfter(0.15f, controller));
#endif

        uiManager?.ShowLoading();
        yield return new WaitForEndOfFrame();

        if (cameraCapture != null)
        {
            // Pass the aim point of whichever hand triggered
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
            timeout -= Time.deltaTime;
            yield return null;
        }
        if (timeout <= 0)
            uiManager?.ShowError("Request timed out. Is the backend running?");
        _isAnalyzing = false;
    }

    private void OnPredictionSuccess(PredictResult result)
    {
        Debug.Log($"[AuroCropManager] Result: {result.ripenessLabel} ({result.confidence}%)");

        // Success haptic — double pulse on both controllers
#if UNITY_ANDROID && !UNITY_EDITOR
        OVRInput.SetControllerVibration(0.1f, 0.2f, OVRInput.Controller.RTouch);
        OVRInput.SetControllerVibration(0.1f, 0.2f, OVRInput.Controller.LTouch);
        StartCoroutine(StopVibrationAfter(0.1f, OVRInput.Controller.RTouch));
        StartCoroutine(StopVibrationAfter(0.1f, OVRInput.Controller.LTouch));
#endif

        uiManager?.ShowResults(result);
    }

    private void OnPredictionFailed(string error)
    {
        Debug.LogError($"[AuroCropManager] API error: {error}");
        uiManager?.ShowError(error);
        _isAnalyzing = false;
    }
}
