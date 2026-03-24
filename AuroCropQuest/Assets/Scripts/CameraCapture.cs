using System;
using System.Collections;
using UnityEngine;

/// <summary>
/// Camera capture for Quest 3.
/// Primary (Android): WebCamTexture targeting the headset passthrough cameras.
/// Editor: Generates a test texture for API pipeline testing.
///
/// Note: PassthroughCameraAccess requires Meta XR SDK v74+ and is not available
/// in v69. WebCamTexture is the supported approach for v69 on Quest 3.
///
/// This script does NOT send data to the API — that is the manager's job.
/// </summary>
public class CameraCapture : MonoBehaviour
{
    [Header("Capture Settings")]
    public Vector2Int captureResolution = new Vector2Int(1280, 960);

    [Tooltip("How long to wait for the camera to begin streaming")]
    public float cameraReadyTimeout = 8f;

    [Tooltip("Physical size of the scan box in world-space metres (width x height)")]
    public Vector2 scanBoxWorldSize = new Vector2(0.3f, 0.3f);

    public event Action<string>    OnStatusChanged;
    public event Action<Texture2D> OnPreviewReady;
    public event Action<string>    OnCaptureFailed;

    public bool IsReady { get; private set; }

    private WebCamTexture _webCamTexture;
    private bool _useWebCam;

    private void Start()
    {
        StartCoroutine(InitializeCamera());
    }

    private IEnumerator InitializeCamera()
    {
        OnStatusChanged?.Invoke("Initializing camera...");

#if UNITY_ANDROID && !UNITY_EDITOR
        // On Quest 3, WebCamTexture accesses the headset passthrough cameras.
        // Requires horizonos.permission.HEADSET_CAMERA in AndroidManifest.xml.
        yield return StartCoroutine(InitWebCamTexture());
        if (_useWebCam)
        {
            IsReady = true;
            OnStatusChanged?.Invoke("Camera ready");
            yield break;
        }

        // If no webcam devices found, still mark as ready but warn —
        // CaptureFrameAsTexture will fall back to a test texture.
        IsReady = true;
        OnStatusChanged?.Invoke("WARNING: No camera found — using fallback");
        Debug.LogWarning("[CameraCapture] No camera source available on device. Will use test texture.");
#else
        // Editor: always ready with test texture fallback
        IsReady = true;
        OnStatusChanged?.Invoke("Camera ready (Editor test mode)");
        Debug.Log("[CameraCapture] Editor mode — will use test texture.");
#endif
        yield break;
    }

    private IEnumerator InitWebCamTexture()
    {
        WebCamDevice[] devices = WebCamTexture.devices;
        if (devices.Length == 0)
        {
            Debug.LogWarning("[CameraCapture] No WebCamTexture devices found.");
            yield break;
        }

        // Log all available devices for debugging
        for (int i = 0; i < devices.Length; i++)
            Debug.Log($"[CameraCapture] Device [{i}]: {devices[i].name} (front={devices[i].isFrontFacing})");

        string deviceName = devices[0].name;
        Debug.Log($"[CameraCapture] Using WebCamTexture device: {deviceName}");

        _webCamTexture = new WebCamTexture(deviceName, captureResolution.x, captureResolution.y, 30);
        _webCamTexture.Play();

        float waited = 0f;
        while (!_webCamTexture.didUpdateThisFrame && waited < cameraReadyTimeout)
        {
            waited += Time.deltaTime;
            yield return null;
        }

        if (_webCamTexture.isPlaying && _webCamTexture.width > 16)
        {
            _useWebCam = true;
            Debug.Log($"[CameraCapture] WebCamTexture streaming: {_webCamTexture.width}x{_webCamTexture.height}");
        }
        else
        {
            Debug.LogWarning("[CameraCapture] WebCamTexture failed to produce frames.");
            _webCamTexture.Stop();
            Destroy(_webCamTexture);
            _webCamTexture = null;
        }
    }

    /// <summary>
    /// Capture a frame and return JPEG-encoded bytes.
    /// Call from a coroutine AFTER WaitForEndOfFrame.
    /// Returns null on failure (also fires OnCaptureFailed).
    /// </summary>
    public byte[] CaptureFrame()
    {
        Texture2D tex = CaptureFrameAsTexture();
        if (tex == null)
        {
            OnCaptureFailed?.Invoke("Could not capture camera frame.");
            return null;
        }

        byte[] bytes = tex.EncodeToJPG(85);
        Destroy(tex);

        if (bytes == null || bytes.Length == 0)
        {
            OnCaptureFailed?.Invoke("JPEG encoding failed.");
            return null;
        }

        Debug.Log($"[CameraCapture] Captured {bytes.Length} bytes JPEG.");
        return bytes;
    }

    /// <summary>
    /// Capture a frame and return a Texture2D (caller owns it and must Destroy it).
    /// Call from a coroutine AFTER WaitForEndOfFrame.
    /// </summary>
    public Texture2D CaptureFrameAsTexture()
    {
        // WebCamTexture — works on Quest 3 with HEADSET_CAMERA permission
        if (_useWebCam && _webCamTexture != null && _webCamTexture.isPlaying)
        {
            return WebCamToTexture2D();
        }

        // Fallback: test texture (Editor or if no camera available)
        return CreateTestTexture();
    }

    // ── Helpers ───────────────────────────────────────────────────────────

    private Texture2D WebCamToTexture2D()
    {
        Texture2D tex = new Texture2D(_webCamTexture.width, _webCamTexture.height, TextureFormat.RGB24, false);
        tex.SetPixels(_webCamTexture.GetPixels());
        tex.Apply();
        return tex;
    }

    private Texture2D CreateTestTexture()
    {
        int w = captureResolution.x;
        int h = captureResolution.y;
        Texture2D tex = new Texture2D(w, h, TextureFormat.RGB24, false);
        Color[] pixels = new Color[w * h];

        // Green gradient to make it obvious this is a test image
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                float u = (float)x / w;
                float v = (float)y / h;
                pixels[y * w + x] = new Color(u * 0.2f, 0.3f + v * 0.4f, u * 0.1f);
            }
        }

        tex.SetPixels(pixels);
        tex.Apply();
        return tex;
    }

    private void OnDestroy()
    {
        if (_webCamTexture != null)
        {
            _webCamTexture.Stop();
            Destroy(_webCamTexture);
        }
    }
}
