using System;
using System.Collections;
using UnityEngine;
using Meta.XR;

/// <summary>
/// Captures and crops the passthrough frame to the region defined by the scan box aim point.
/// Falls back to a center crop if PassthroughCameraAccess is unavailable.
/// </summary>
public class CameraCapture : MonoBehaviour
{
    [Header("Component References")]
    public AuroCropManager auroCropManager;

    [Tooltip("PassthroughCameraAccess component (on OVRCameraRig)")]
    public PassthroughCameraAccess cameraAccess;

    [Header("Capture Settings")]
    public Vector2Int captureResolution = new Vector2Int(1280, 960);

    [Tooltip("How long to wait for the camera to begin streaming before falling back")]
    public float cameraReadyTimeout = 8f;

    [Tooltip("Physical size of the scan box in world-space metres (width x height)")]
    public Vector2 scanBoxWorldSize = new Vector2(0.3f, 0.3f);

    /// <summary>Fired when the cropped frame is ready — use this to show a preview before results arrive.</summary>
    public event Action<Texture2D> OnPreviewReady;
    public event Action<string>   OnStatusChanged;
    public event Action<string>   OnCaptureFailed;

    private Transform _camera;

    // Set by AuroCropManager before calling CaptureAndSendFrame()
    [HideInInspector] public Vector3    AimPoint;
    [HideInInspector] public Transform  AimSource; // the hand anchor transform

    private void Start()
    {
        _camera = Camera.main?.transform;

        if (auroCropManager == null)
            auroCropManager = FindFirstObjectByType<AuroCropManager>();

        if (cameraAccess == null)
            cameraAccess = FindFirstObjectByType<PassthroughCameraAccess>();

        if (cameraAccess == null)
        {
            Debug.LogWarning("[CameraCapture] PassthroughCameraAccess not found — render fallback will be used.");
        }
        else
        {
            // Make sure the component is enabled so it can start streaming
            cameraAccess.enabled = true;
            Debug.Log($"[CameraCapture] PassthroughCameraAccess found. " +
                      $"enabled={cameraAccess.enabled} IsPlaying={cameraAccess.IsPlaying}");
        }
    }

    public void CaptureAndSendFrame()
    {
        StartCoroutine(CaptureRoutine());
    }

    private IEnumerator CaptureRoutine()
    {
        OnStatusChanged?.Invoke("Preparing camera...");

        Texture2D fullTex = null;

        // ── Attempt 1: PassthroughCameraAccess ──────────────────────────
        if (cameraAccess != null)
        {
            // Log camera state to help diagnose on-device
            Debug.Log($"[CameraCapture] Start capture — enabled={cameraAccess.enabled} IsPlaying={cameraAccess.IsPlaying}");
            OnStatusChanged?.Invoke($"Camera: enabled={cameraAccess.enabled} playing={cameraAccess.IsPlaying}");
            yield return null; // let status update render

            float waited = 0f;
            while (!cameraAccess.IsPlaying && waited < cameraReadyTimeout)
            {
                waited += Time.deltaTime;
                yield return null;
            }

            Debug.Log($"[CameraCapture] After wait ({waited:F1}s): IsPlaying={cameraAccess.IsPlaying}");
            if (!cameraAccess.IsPlaying)
                OnStatusChanged?.Invoke($"Camera not ready after {waited:F1}s — using fallback");

            if (cameraAccess.IsPlaying)
            {
                // Wait until the GPU texture has been written for this frame
                yield return new WaitForEndOfFrame();

                Texture passthroughTex = null;
                try   { passthroughTex = cameraAccess.GetTexture(); }
                catch (Exception e) { Debug.LogError($"[CameraCapture] GetTexture threw: {e.Message}"); }

                if (passthroughTex != null)
                    fullTex = BlitToTexture2D(passthroughTex, captureResolution);
                else
                    Debug.LogWarning("[CameraCapture] GetTexture() returned null — falling back.");
            }
            else
            {
                Debug.LogWarning($"[CameraCapture] Camera not playing after {cameraReadyTimeout}s — falling back.");
            }
        }

        // ── Attempt 2: Render camera fallback ───────────────────────────
        if (fullTex == null)
        {
            yield return new WaitForEndOfFrame();
            fullTex = CaptureFromRenderCamera();
        }

        if (fullTex == null)
        {
            OnCaptureFailed?.Invoke("Could not capture any camera frame.");
            yield break;
        }

        // ── Crop to scan box ─────────────────────────────────────────────
        OnStatusChanged?.Invoke("Cropping image...");
        Texture2D croppedTex = CropToScanBox(fullTex);
        Destroy(fullTex);

        // ── Fire preview so UIManager can show it immediately ────────────
        OnPreviewReady?.Invoke(croppedTex);
        OnStatusChanged?.Invoke("Sending to AI model...");

        // ── Encode and send ──────────────────────────────────────────────
        byte[] jpgBytes = croppedTex.EncodeToJPG(85);
        // croppedTex ownership passes to UIManager via OnPreviewReady — don't Destroy here

        if (jpgBytes != null && jpgBytes.Length > 0)
        {
            Debug.Log($"[CameraCapture] Sending {jpgBytes.Length} bytes (cropped).");
            auroCropManager?.SendImageToBackend(jpgBytes);
        }
        else
        {
            OnCaptureFailed?.Invoke("JPEG encoding failed.");
        }
    }

    // ── Crop ─────────────────────────────────────────────────────────────

    private Texture2D CropToScanBox(Texture2D full)
    {
        // Try to get crop bounds via WorldToViewportPoint
        if (cameraAccess != null && cameraAccess.IsPlaying && _camera != null)
        {
            try
            {
                Pose camPose = cameraAccess.GetCameraPose();

                float hw = scanBoxWorldSize.x / 2f;
                float hh = scanBoxWorldSize.y / 2f;

                // Build scan box corners in world space (box faces the passthrough camera)
                Vector3 fwd   = (AimPoint - camPose.position).normalized;
                Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized;
                Vector3 up    = Vector3.Cross(fwd, right).normalized;

                Vector3[] corners =
                {
                    AimPoint - right * hw + up * hh,   // TL
                    AimPoint + right * hw + up * hh,   // TR
                    AimPoint + right * hw - up * hh,   // BR
                    AimPoint - right * hw - up * hh,   // BL
                };

                float uMin = 1f, uMax = 0f, vMin = 1f, vMax = 0f;
                foreach (var c in corners)
                {
                    Vector2 uv = cameraAccess.WorldToViewportPoint(c, camPose);
                    uMin = Mathf.Min(uMin, uv.x);
                    uMax = Mathf.Max(uMax, uv.x);
                    vMin = Mathf.Min(vMin, uv.y);
                    vMax = Mathf.Max(vMax, uv.y);
                }

                uMin = Mathf.Clamp01(uMin);
                uMax = Mathf.Clamp01(uMax);
                vMin = Mathf.Clamp01(vMin);
                vMax = Mathf.Clamp01(vMax);

                int x = Mathf.FloorToInt(uMin * full.width);
                int y = Mathf.FloorToInt(vMin * full.height);
                int w = Mathf.FloorToInt((uMax - uMin) * full.width);
                int h = Mathf.FloorToInt((vMax - vMin) * full.height);

                if (w >= 32 && h >= 32)
                    return ExtractRegion(full, x, y, w, h);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[CameraCapture] WorldToViewportPoint failed: {e.Message} — using center crop.");
            }
        }

        return CenterCrop(full, 0.5f);
    }

    private static Texture2D CenterCrop(Texture2D full, float fraction)
    {
        int w = Mathf.FloorToInt(full.width  * fraction);
        int h = Mathf.FloorToInt(full.height * fraction);
        int x = (full.width  - w) / 2;
        int y = (full.height - h) / 2;
        return ExtractRegion(full, x, y, w, h);
    }

    private static Texture2D ExtractRegion(Texture2D source, int x, int y, int w, int h)
    {
        Color[] pixels = source.GetPixels(x, y, w, h);
        Texture2D cropped = new Texture2D(w, h, TextureFormat.RGB24, false);
        cropped.SetPixels(pixels);
        cropped.Apply();
        return cropped;
    }

    // ── Helpers ───────────────────────────────────────────────────────────

    private static Texture2D BlitToTexture2D(Texture source, Vector2Int size)
    {
        RenderTexture rt = RenderTexture.GetTemporary(size.x, size.y, 0, RenderTextureFormat.Default);
        Graphics.Blit(source, rt);
        Texture2D tex = new Texture2D(size.x, size.y, TextureFormat.RGB24, false);
        RenderTexture.active = rt;
        tex.ReadPixels(new Rect(0, 0, size.x, size.y), 0, 0);
        tex.Apply();
        RenderTexture.active = null;
        RenderTexture.ReleaseTemporary(rt);
        return tex;
    }

    private Texture2D CaptureFromRenderCamera()
    {
        Camera cam = Camera.main;
        if (cam == null) return null;

        RenderTexture rt = new RenderTexture(captureResolution.x, captureResolution.y, 24);
        cam.targetTexture = rt;
        cam.Render();

        Texture2D tex = new Texture2D(captureResolution.x, captureResolution.y, TextureFormat.RGB24, false);
        RenderTexture.active = rt;
        tex.ReadPixels(new Rect(0, 0, captureResolution.x, captureResolution.y), 0, 0);
        tex.Apply();

        cam.targetTexture = null;
        RenderTexture.active = null;
        Destroy(rt);
        return tex;
    }
}
