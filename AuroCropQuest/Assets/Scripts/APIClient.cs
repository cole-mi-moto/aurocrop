using System;
using System.Collections;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>
/// Handles HTTP communication with the FastAPI /predict backend.
/// Sends JPEG image bytes and parses the JSON response.
/// </summary>
public class APIClient : MonoBehaviour
{
    [Header("Backend Configuration")]
    [Tooltip("Full URL to your FastAPI /predict endpoint.\nExamples:\n- LocalTunnel: https://aurocrop-backend-10123.loca.lt/predict\n- Local network: http://192.168.1.100:8001/predict")]
    public string apiUrl = "https://aurocrop-backend-10123.loca.lt/predict";

    [Tooltip("Set to true if using LocalTunnel (adds Bypass-Tunnel-Reminder header)")]
    public bool usingLocalTunnel = true;

    /// <summary>
    /// Callback fired when prediction completes successfully.
    /// </summary>
    public event Action<PredictResult> OnPredictionComplete;

    /// <summary>
    /// Callback fired when prediction fails.
    /// </summary>
    public event Action<string> OnPredictionFailed;

    private bool _isBusy = false;
    public bool IsBusy => _isBusy;

    /// <summary>
    /// Send image bytes to the /predict endpoint.
    /// </summary>
    /// <param name="jpegBytes">JPEG-encoded image data</param>
    public void SendPrediction(byte[] jpegBytes)
    {
        if (_isBusy)
        {
            Debug.LogWarning("[APIClient] Already processing a request.");
            return;
        }
        StartCoroutine(SendPredictionCoroutine(jpegBytes));
    }

    private IEnumerator SendPredictionCoroutine(byte[] jpegBytes)
    {
        _isBusy = true;
        Debug.Log($"[APIClient] Sending {jpegBytes.Length} bytes to {apiUrl}");

        // Build multipart form data (same format as the HTML frontend)
        WWWForm form = new WWWForm();
        form.AddBinaryData("file", jpegBytes, "snapshot.jpg", "image/jpeg");

        using (UnityWebRequest request = UnityWebRequest.Post(apiUrl, form))
        {
            // LocalTunnel requires this header to bypass the reminder page
            if (usingLocalTunnel)
            {
                request.SetRequestHeader("Bypass-Tunnel-Reminder", "true");
            }

            // Set a reasonable timeout (30 seconds)
            request.timeout = 30;

            yield return request.SendWebRequest();

            if (request.result == UnityWebRequest.Result.Success)
            {
                string json = request.downloadHandler.text;
                Debug.Log($"[APIClient] Response: {json}");

                try
                {
                    PredictResult result = ParseResponse(json);
                    OnPredictionComplete?.Invoke(result);
                }
                catch (Exception e)
                {
                    Debug.LogError($"[APIClient] JSON parse error: {e.Message}");
                    OnPredictionFailed?.Invoke("Failed to parse server response.");
                }
            }
            else
            {
                string error = $"HTTP {request.responseCode}: {request.error}";
                Debug.LogError($"[APIClient] Request failed: {error}");
                OnPredictionFailed?.Invoke(error);
            }
        }

        _isBusy = false;
    }

    /// <summary>
    /// Parse JSON response. Handles the recommendations array manually
    /// since JsonUtility struggles with string arrays in some Unity versions.
    /// </summary>
    private PredictResult ParseResponse(string json)
    {
        // Parse the basic fields
        PredictResultRaw raw = JsonUtility.FromJson<PredictResultRaw>(json);

        PredictResult result = new PredictResult
        {
            isPlant = raw.isPlant,
            isTomato = raw.isTomato,
            developmentStage = raw.developmentStage,
            harvestReady = raw.harvestReady,
            healthStatus = raw.healthStatus,
            shelfLifeDays = raw.shelfLifeDays,
            bestByProduct = raw.bestByProduct,
            pestOrDisease = raw.pestOrDisease,
            confidence = raw.confidence,
            summary = raw.summary,
            ripenessLabel = raw.ripenessLabel
        };

        // Manually extract recommendations array
        try
        {
            // Simple regex to extract strings from the "recommendations" JSON array
            Match match = Regex.Match(json, @"""recommendations""\s*:\s*\[(.*?)\]", RegexOptions.Singleline);
            if (match.Success)
            {
                string arrayContent = match.Groups[1].Value;
                MatchCollection items = Regex.Matches(arrayContent, @"""((?:[^""\\]|\\.)*)""");
                result.recommendations = new string[items.Count];
                for (int i = 0; i < items.Count; i++)
                {
                    result.recommendations[i] = items[i].Groups[1].Value
                        .Replace("\\\"", "\"")
                        .Replace("\\n", "\n");
                }
            }
            else
            {
                result.recommendations = new string[] { result.summary };
            }
        }
        catch
        {
            result.recommendations = new string[] { result.summary };
        }

        return result;
    }

    /// <summary>
    /// Quick connectivity test - hits the root "/" endpoint.
    /// </summary>
    public IEnumerator TestConnection(Action<bool, string> callback)
    {
        string rootUrl = apiUrl.Replace("/predict", "/");
        using (UnityWebRequest request = UnityWebRequest.Get(rootUrl))
        {
            if (usingLocalTunnel)
                request.SetRequestHeader("Bypass-Tunnel-Reminder", "true");

            request.timeout = 10;
            yield return request.SendWebRequest();

            if (request.result == UnityWebRequest.Result.Success)
                callback(true, "Connected to backend!");
            else
                callback(false, $"Cannot reach backend: {request.error}");
        }
    }
}
