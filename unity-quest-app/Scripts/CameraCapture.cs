using System;
using System.Collections;
using UnityEngine;

/// <summary>
/// Handles camera frame capture on Meta Quest 3.
/// Uses Unity's WebCamTexture to access the Quest passthrough cameras.
/// Falls back to the main camera render if WebCamTexture is unavailable.
/// </summary>
public class CameraCapture : MonoBehaviour
{
    [Header("Capture Settings")]
    [Tooltip("Target resolution width for captured images")]
    public int captureWidth = 640;

    [Tooltip("Target resolution height for captured images")]
    public int captureHeight = 480;

    [Tooltip("JPEG compression quality (0-100)")]
    [Range(0, 100)]
    public int jpegQuality = 85;

    private WebCamTexture _webCamTexture;
    private Texture2D _captureTexture;
    private bool _cameraReady = false;
    private string _cameraStatus = "Initializing...";

    public bool IsCameraReady => _cameraReady;
    public string CameraStatus => _cameraStatus;

    /// <summary>
    /// Event fired when camera status changes (for UI updates).
    /// </summary>
    public event Action<string> OnStatusChanged;

    private void Start()
    {
        _captureTexture = new Texture2D(captureWidth, captureHeight, TextureFormat.RGB24, false);
        StartCoroutine(InitializeCamera());
    }

    private IEnumerator InitializeCamera()
    {
        // First, request Android camera permission at runtime
        // (also needs to be in AndroidManifest.xml)
#if UNITY_ANDROID && !UNITY_EDITOR
        if (!UnityEngine.Android.Permission.HasUserAuthorizedPermission(UnityEngine.Android.Permission.Camera))
        {
            UnityEngine.Android.Permission.RequestUserPermission(UnityEngine.Android.Permission.Camera);
            
            // Wait for user to respond to permission dialog
            float timeout = 30f;
            while (!UnityEngine.Android.Permission.HasUserAuthorizedPermission(UnityEngine.Android.Permission.Camera) 
                   && timeout > 0)
            {
                timeout -= Time.deltaTime;
                yield return null;
            }

            if (!UnityEngine.Android.Permission.HasUserAuthorizedPermission(UnityEngine.Android.Permission.Camera))
            {
                SetStatus("Camera permission denied. Please grant camera access in Settings.");
                yield break;
            }
        }
#endif

        // Wait a frame for permissions to propagate
        yield return new WaitForSeconds(0.5f);

        // Enumerate available cameras
        WebCamDevice[] devices = WebCamTexture.devices;
        Debug.Log($"[CameraCapture] Found {devices.Length} camera devices:");
        for (int i = 0; i < devices.Length; i++)
        {
            Debug.Log($"  [{i}] {devices[i].name} (front: {devices[i].isFrontFacing})");
        }

        if (devices.Length > 0)
        {
            // Prefer a non-front-facing camera (environment/rear camera)
            string selectedCamera = devices[0].name;
            for (int i = 0; i < devices.Length; i++)
            {
                if (!devices[i].isFrontFacing)
                {
                    selectedCamera = devices[i].name;
                    break;
                }
            }

            Debug.Log($"[CameraCapture] Using camera: {selectedCamera}");
            _webCamTexture = new WebCamTexture(selectedCamera, captureWidth, captureHeight, 30);
            _webCamTexture.Play();

            // Wait for camera to start producing frames
            float waitTime = 5f;
            while (!_webCamTexture.didUpdateThisFrame && waitTime > 0)
            {
                waitTime -= Time.deltaTime;
                yield return null;
            }

            if (_webCamTexture.isPlaying)
            {
                _cameraReady = true;
                SetStatus("Camera ready - Press trigger to analyze");
                Debug.Log($"[CameraCapture] Camera active: {_webCamTexture.width}x{_webCamTexture.height}");
            }
            else
            {
                SetStatus("Camera failed to start. Using render capture fallback.");
                Debug.LogWarning("[CameraCapture] WebCamTexture failed to start");
            }
        }
        else
        {
            SetStatus("No cameras found. Using render capture fallback.");
            Debug.LogWarning("[CameraCapture] No WebCamTexture devices available");
        }
    }

    /// <summary>
    /// Capture the current camera frame as JPEG bytes.
    /// </summary>
    public byte[] CaptureFrame()
    {
        if (_cameraReady && _webCamTexture != null && _webCamTexture.isPlaying)
        {
            return CaptureFromWebCam();
        }
        else
        {
            return CaptureFromRenderCamera();
        }
    }

    /// <summary>
    /// Capture from WebCamTexture (primary method on Quest 3).
    /// </summary>
    private byte[] CaptureFromWebCam()
    {
        // Resize the capture texture if the webcam resolution is different
        if (_captureTexture.width != _webCamTexture.width || _captureTexture.height != _webCamTexture.height)
        {
            _captureTexture.Reinitialize(_webCamTexture.width, _webCamTexture.height);
        }

        // Copy pixels from WebCamTexture to Texture2D
        _captureTexture.SetPixels(_webCamTexture.GetPixels());
        _captureTexture.Apply();

        // Encode to JPEG
        byte[] bytes = _captureTexture.EncodeToJPG(jpegQuality);
        Debug.Log($"[CameraCapture] Captured WebCam frame: {_captureTexture.width}x{_captureTexture.height}, {bytes.Length} bytes");
        return bytes;
    }

    /// <summary>
    /// Fallback: capture from Unity's main camera render.
    /// This captures the rendered view but may not include passthrough in all configurations.
    /// </summary>
    private byte[] CaptureFromRenderCamera()
    {
        Camera cam = Camera.main;
        if (cam == null)
        {
            Debug.LogError("[CameraCapture] No main camera found for fallback capture");
            return null;
        }

        RenderTexture rt = new RenderTexture(captureWidth, captureHeight, 24);
        cam.targetTexture = rt;
        cam.Render();

        RenderTexture.active = rt;
        _captureTexture.Reinitialize(captureWidth, captureHeight);
        _captureTexture.ReadPixels(new Rect(0, 0, captureWidth, captureHeight), 0, 0);
        _captureTexture.Apply();

        cam.targetTexture = null;
        RenderTexture.active = null;
        Destroy(rt);

        byte[] bytes = _captureTexture.EncodeToJPG(jpegQuality);
        Debug.Log($"[CameraCapture] Captured render frame: {captureWidth}x{captureHeight}, {bytes.Length} bytes");
        return bytes;
    }

    private void SetStatus(string status)
    {
        _cameraStatus = status;
        OnStatusChanged?.Invoke(status);
    }

    private void OnDestroy()
    {
        if (_webCamTexture != null && _webCamTexture.isPlaying)
        {
            _webCamTexture.Stop();
        }
        if (_captureTexture != null)
        {
            Destroy(_captureTexture);
        }
    }
}
