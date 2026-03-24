using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;
using TMPro;

/// <summary>
/// Programmatically builds the entire AuroCrop scene: OVR camera rig, passthrough,
/// manager GameObject, and full results UI panel with all references wired.
/// Usage: Unity.exe -batchmode -executeMethod SceneBuilder.BuildScene -projectPath <path> -quit
/// </summary>
public static class SceneBuilder
{
    [MenuItem("AuroCrop/Build Scene")]
    public static void BuildScene()
    {
        Debug.Log("[SceneBuilder] Starting scene construction...");

        // Create a new empty scene
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        // Add a directional light (without default camera)
        var lightGo = new GameObject("Directional Light");
        var light = lightGo.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 1f;
        lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

        // ═══════════════════════════════════════════
        // Step 9: OVR Camera Rig
        // ═══════════════════════════════════════════
        GameObject ovrCameraRig = CreateOVRCameraRig();

        // ═══════════════════════════════════════════
        // Step 11: Manager GameObject
        // ═══════════════════════════════════════════
        var managerGo = new GameObject("AuroCropManager");
        var auroCropManager = managerGo.AddComponent<AuroCropManager>();
        var apiClient = managerGo.AddComponent<APIClient>();
        var cameraCapture = managerGo.AddComponent<CameraCapture>();

        // ═══════════════════════════════════════════
        // Steps 12-13: Results UI Panel
        // ═══════════════════════════════════════════
        UIManager uiManager = CreateResultsUI();

        // ═══════════════════════════════════════════
        // Wire all references (Step 13-14)
        // ═══════════════════════════════════════════
        WireReferences(auroCropManager, apiClient, cameraCapture, uiManager);

        // ═══════════════════════════════════════════
        // Save the scene
        // ═══════════════════════════════════════════
        string scenePath = "Assets/Scenes/AuroCropMain.unity";
        if (!AssetDatabase.IsValidFolder("Assets/Scenes"))
            AssetDatabase.CreateFolder("Assets", "Scenes");

        EditorSceneManager.SaveScene(scene, scenePath);
        Debug.Log($"[SceneBuilder] ✅ Scene saved to {scenePath}");

        // Add scene to Build Settings
        var sceneList = new EditorBuildSettingsScene[]
        {
            new EditorBuildSettingsScene(scenePath, true)
        };
        EditorBuildSettings.scenes = sceneList;
        Debug.Log("[SceneBuilder] ✅ Scene added to Build Settings.");
    }

    // ─────────────────────────────────────────────────────────
    // OVR Camera Rig setup (Steps 9-10)
    // ─────────────────────────────────────────────────────────
    private static GameObject CreateOVRCameraRig()
    {
        // Try to find and instantiate the OVRCameraRig prefab from Meta XR SDK
        GameObject ovrRig = null;
        string[] guids = AssetDatabase.FindAssets("OVRCameraRig t:Prefab");

        if (guids.Length > 0)
        {
            string prefabPath = AssetDatabase.GUIDToAssetPath(guids[0]);
            Debug.Log($"[SceneBuilder] Found OVRCameraRig prefab at: {prefabPath}");
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            ovrRig = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        }
        else
        {
            // Fallback: create a basic camera rig manually
            Debug.LogWarning("[SceneBuilder] OVRCameraRig prefab not found. " +
                             "Creating basic camera setup. Install Meta XR SDK and re-run.");
            ovrRig = new GameObject("OVRCameraRig");

            // Create tracking space hierarchy
            var trackingSpace = new GameObject("TrackingSpace");
            trackingSpace.transform.SetParent(ovrRig.transform);

            var centerEye = new GameObject("CenterEyeAnchor");
            centerEye.transform.SetParent(trackingSpace.transform);
            var cam = centerEye.AddComponent<Camera>();
            cam.tag = "MainCamera";
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0, 0, 0, 0);

            var leftEye = new GameObject("LeftEyeAnchor");
            leftEye.transform.SetParent(trackingSpace.transform);

            var rightEye = new GameObject("RightEyeAnchor");
            rightEye.transform.SetParent(trackingSpace.transform);

            var leftHand = new GameObject("LeftHandAnchor");
            leftHand.transform.SetParent(trackingSpace.transform);

            var rightHand = new GameObject("RightHandAnchor");
            rightHand.transform.SetParent(trackingSpace.transform);

            return ovrRig;
        }

        // Configure OVRManager if it exists
        var ovrManager = ovrRig.GetComponent("OVRManager");
        if (ovrManager != null)
        {
            var so = new SerializedObject(ovrManager);

            // Tracking Origin Type → Floor Level
            var trackingProp = so.FindProperty("_trackingOriginType");
            if (trackingProp != null)
                trackingProp.enumValueIndex = 1; // FloorLevel

            // Passthrough Support → Required
            var passthroughProp = so.FindProperty("requestPassthroughSupport");
            if (passthroughProp != null)
                passthroughProp.enumValueIndex = 1; // Required

            // Insight Passthrough → Enabled
            var insightProp = so.FindProperty("isInsightPassthroughEnabled");
            if (insightProp != null)
                insightProp.boolValue = true;

            so.ApplyModifiedProperties();
            Debug.Log("[SceneBuilder] ✅ OVRManager configured.");
        }

        // Step 10: Add OVRPassthroughLayer
        var passthroughLayerType = System.Type.GetType("OVRPassthroughLayer, Assembly-CSharp");
        if (passthroughLayerType == null)
            passthroughLayerType = FindTypeInAllAssemblies("OVRPassthroughLayer");

        if (passthroughLayerType != null)
        {
            var ptLayer = ovrRig.GetComponent(passthroughLayerType);
            if (ptLayer == null)
                ptLayer = ovrRig.AddComponent(passthroughLayerType);

            var ptSo = new SerializedObject(ptLayer);

            // Placement → Underlay (enum index 0 is usually Underlay)
            var placementProp = ptSo.FindProperty("overlayType");
            if (placementProp != null)
                placementProp.enumValueIndex = 0; // Underlay

            ptSo.ApplyModifiedProperties();
            Debug.Log("[SceneBuilder] ✅ OVRPassthroughLayer added (Underlay).");
        }
        else
        {
            Debug.LogWarning("[SceneBuilder] OVRPassthroughLayer type not found. " +
                             "Install Meta XR SDK and re-run.");
        }

        // Configure CenterEyeAnchor camera
        var centerEyeAnchor = ovrRig.transform.Find("TrackingSpace/CenterEyeAnchor");
        if (centerEyeAnchor != null)
        {
            var camera = centerEyeAnchor.GetComponent<Camera>();
            if (camera != null)
            {
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0, 0, 0, 0); // Transparent black for passthrough
                Debug.Log("[SceneBuilder] ✅ CenterEyeAnchor camera configured.");
            }
        }

        // Add OVRControllerPrefab for controller visualization (renders controller models)
        AddControllerVisuals(ovrRig);

        return ovrRig;
    }

    // ─────────────────────────────────────────────────────────
    // Controller Visuals — OVRControllerPrefab under hand anchors
    // ─────────────────────────────────────────────────────────
    private static void AddControllerVisuals(GameObject ovrRig)
    {
        // Try to find and instantiate OVRControllerPrefab for each hand
        string[] prefabGuids = AssetDatabase.FindAssets("OVRControllerPrefab t:Prefab");
        if (prefabGuids.Length == 0)
        {
            Debug.Log("[SceneBuilder] OVRControllerPrefab not found — controller models will use SDK defaults.");
            return;
        }

        string prefabPath = AssetDatabase.GUIDToAssetPath(prefabGuids[0]);
        var controllerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (controllerPrefab == null) return;

        // Right hand controller visual
        var rightHand = ovrRig.transform.Find("TrackingSpace/RightHandAnchor");
        if (rightHand != null)
        {
            var rightCtrl = (GameObject)PrefabUtility.InstantiatePrefab(controllerPrefab);
            rightCtrl.name = "ControllerVisual_Right";
            rightCtrl.transform.SetParent(rightHand, false);
            rightCtrl.transform.localPosition = Vector3.zero;
            rightCtrl.transform.localRotation = Quaternion.identity;

            // Try to set the controller type to RTouch via serialized property
            var ctrlComp = rightCtrl.GetComponent("OVRControllerHelper");
            if (ctrlComp != null)
            {
                var so = new SerializedObject(ctrlComp);
                var controllerProp = so.FindProperty("m_controller");
                if (controllerProp != null)
                    controllerProp.enumValueIndex = 1; // RTouch
                so.ApplyModifiedProperties();
            }
            Debug.Log("[SceneBuilder] ✅ Right controller visual added.");
        }

        // Left hand controller visual
        var leftHand = ovrRig.transform.Find("TrackingSpace/LeftHandAnchor");
        if (leftHand != null)
        {
            var leftCtrl = (GameObject)PrefabUtility.InstantiatePrefab(controllerPrefab);
            leftCtrl.name = "ControllerVisual_Left";
            leftCtrl.transform.SetParent(leftHand, false);
            leftCtrl.transform.localPosition = Vector3.zero;
            leftCtrl.transform.localRotation = Quaternion.identity;

            var ctrlComp = leftCtrl.GetComponent("OVRControllerHelper");
            if (ctrlComp != null)
            {
                var so = new SerializedObject(ctrlComp);
                var controllerProp = so.FindProperty("m_controller");
                if (controllerProp != null)
                    controllerProp.enumValueIndex = 0; // LTouch
                so.ApplyModifiedProperties();
            }
            Debug.Log("[SceneBuilder] ✅ Left controller visual added.");
        }
    }

    // ─────────────────────────────────────────────────────────
    // Results UI (Steps 12-13)
    // ─────────────────────────────────────────────────────────
    private static UIManager CreateResultsUI()
    {
        // === Canvas (World Space) — sortingOrder=100 for passthrough visibility ===
        var canvasGo = new GameObject("Canvas");
        var canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = 100;
        canvasGo.AddComponent<CanvasScaler>();
        canvasGo.AddComponent<GraphicRaycaster>();

        var canvasRect = canvasGo.GetComponent<RectTransform>();
        canvasRect.sizeDelta = new Vector2(800, 600);
        canvasRect.localScale = new Vector3(0.001f, 0.001f, 0.001f);
        canvasRect.position = new Vector3(0f, 1.5f, 2f);

        // === ResultsPanel ===
        var panelGo = CreateUIElement<Image>("ResultsPanel", canvasGo.transform);
        // Alpha=1.0 (fully opaque) — critical for Quest passthrough visibility
        panelGo.GetComponent<Image>().color = new Color(31f / 255f, 41f / 255f, 55f / 255f, 1f);
        var panelRect = panelGo.GetComponent<RectTransform>();
        StretchToParent(panelRect);
        panelRect.offsetMin = new Vector2(20, 20);
        panelRect.offsetMax = new Vector2(-20, -60); // Leave space at top for StatusText

        // === TitleText ===
        var titleText = CreateTMPText("TitleText", panelGo.transform,
            "AI Analysis Complete!", 36, HexColor("#84CC16"), TextAlignmentOptions.Center);
        var titleRect = titleText.GetComponent<RectTransform>();
        SetAnchors(titleRect, 0, 0.85f, 1, 1);
        titleRect.offsetMin = new Vector2(10, 0);
        titleRect.offsetMax = new Vector2(-10, -5);

        // === StageIndicator (small color box) ===
        var indicatorGo = CreateUIElement<Image>("StageIndicator", panelGo.transform);
        var indicatorRect = indicatorGo.GetComponent<RectTransform>();
        indicatorRect.anchorMin = new Vector2(0.9f, 0.88f);
        indicatorRect.anchorMax = new Vector2(0.95f, 0.95f);
        indicatorRect.offsetMin = Vector2.zero;
        indicatorRect.offsetMax = Vector2.zero;
        indicatorGo.GetComponent<Image>().color = Color.green;

        // === StageText ===
        var stageText = CreateTMPText("StageText", panelGo.transform,
            "Stage: ...", 28, Color.white, TextAlignmentOptions.Left);
        var stageRect = stageText.GetComponent<RectTransform>();
        SetAnchors(stageRect, 0, 0.68f, 1, 0.85f);
        stageRect.offsetMin = new Vector2(20, 0);
        stageRect.offsetMax = new Vector2(-10, 0);

        // === HealthText ===
        var healthText = CreateTMPText("HealthText", panelGo.transform,
            "Health: ...", 28, Color.white, TextAlignmentOptions.Left);
        var healthRect = healthText.GetComponent<RectTransform>();
        SetAnchors(healthRect, 0, 0.53f, 1, 0.68f);
        healthRect.offsetMin = new Vector2(20, 0);
        healthRect.offsetMax = new Vector2(-10, 0);

        // === ConfidenceText ===
        var confText = CreateTMPText("ConfidenceText", panelGo.transform,
            "Confidence: ...", 24, new Color(0.7f, 0.7f, 0.7f), TextAlignmentOptions.Right);
        var confRect = confText.GetComponent<RectTransform>();
        SetAnchors(confRect, 0, 0.40f, 1, 0.53f);
        confRect.offsetMin = new Vector2(10, 0);
        confRect.offsetMax = new Vector2(-20, 0);

        // === ShelfLifeText ===
        var shelfText = CreateTMPText("ShelfLifeText", panelGo.transform,
            "Shelf Life: ...", 24, new Color(0.7f, 0.7f, 0.7f), TextAlignmentOptions.Right);
        var shelfRect = shelfText.GetComponent<RectTransform>();
        SetAnchors(shelfRect, 0, 0.28f, 1, 0.40f);
        shelfRect.offsetMin = new Vector2(10, 0);
        shelfRect.offsetMax = new Vector2(-20, 0);

        // === RecommendText (multi-line area at bottom) ===
        var recText = CreateTMPText("RecommendText", panelGo.transform,
            "", 22, new Color(0.85f, 0.85f, 0.85f), TextAlignmentOptions.Center);
        recText.textWrappingMode = TextWrappingModes.Normal;
        var recRect = recText.GetComponent<RectTransform>();
        SetAnchors(recRect, 0, 0.10f, 1, 0.28f);
        recRect.offsetMin = new Vector2(15, 5);
        recRect.offsetMax = new Vector2(-15, 0);

        // === SummaryText (below recommendations) ===
        var summaryText = CreateTMPText("SummaryText", panelGo.transform,
            "", 20, new Color(0.7f, 0.7f, 0.7f, 1f), TextAlignmentOptions.Center);
        summaryText.textWrappingMode = TextWrappingModes.Normal;
        var summaryRect = summaryText.GetComponent<RectTransform>();
        SetAnchors(summaryRect, 0, 0.02f, 1, 0.10f);
        summaryRect.offsetMin = new Vector2(15, 0);
        summaryRect.offsetMax = new Vector2(-15, 0);

        // === StatusText (outside ResultsPanel, top of canvas) ===
        var statusText = CreateTMPText("StatusText", canvasGo.transform,
            "Ready", 24, Color.white, TextAlignmentOptions.Center);
        var statusRect = statusText.GetComponent<RectTransform>();
        statusRect.anchorMin = new Vector2(0, 0.92f);
        statusRect.anchorMax = new Vector2(1, 1);
        statusRect.offsetMin = new Vector2(10, 0);
        statusRect.offsetMax = new Vector2(-10, -5);

        // === UIController (empty child with UIManager script) ===
        var uiControllerGo = new GameObject("UIController");
        uiControllerGo.transform.SetParent(canvasGo.transform, false);
        var uiManager = uiControllerGo.AddComponent<UIManager>();

        // Wire UI references into UIManager
        uiManager.resultsCanvas = canvas;
        uiManager.resultsPanel = panelGo;
        uiManager.statusText = statusText;
        uiManager.titleText = titleText;
        uiManager.stageText = stageText;
        uiManager.healthText = healthText;
        uiManager.confidenceText = confText;
        uiManager.shelfLifeText = shelfText;
        uiManager.recommendText = recText;
        uiManager.summaryText = summaryText;
        uiManager.stageIndicator = indicatorGo.GetComponent<Image>();
        uiManager.panelBackground = panelGo.GetComponent<Image>();

        Debug.Log("[SceneBuilder] ✅ Results UI created and wired.");
        return uiManager;
    }

    // ─────────────────────────────────────────────────────────
    // Wire cross-component references (Step 13-14)
    // ─────────────────────────────────────────────────────────
    private static void WireReferences(
        AuroCropManager manager,
        APIClient apiClient,
        CameraCapture cameraCapture,
        UIManager uiManager)
    {
        manager.cameraCapture = cameraCapture;
        manager.apiClient = apiClient;
        manager.uiManager = uiManager;

        Debug.Log("[SceneBuilder] ✅ All cross-component references wired.");
    }

    // ═══════════════════════════════════════════════
    // Helper Methods
    // ═══════════════════════════════════════════════

    private static GameObject CreateUIElement<T>(string name, Transform parent) where T : Component
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.AddComponent<RectTransform>();
        go.AddComponent<CanvasRenderer>();
        go.AddComponent<T>();
        return go;
    }

    private static TextMeshProUGUI CreateTMPText(
        string name, Transform parent,
        string text, float fontSize,
        Color color, TextAlignmentOptions alignment)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.AddComponent<RectTransform>();

        var tmp = go.AddComponent<TextMeshProUGUI>();
        tmp.text = text;
        tmp.fontSize = fontSize;
        tmp.color = color;
        tmp.alignment = alignment;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;

        return tmp;
    }

    private static void StretchToParent(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    private static void SetAnchors(RectTransform rect,
        float minX, float minY, float maxX, float maxY)
    {
        rect.anchorMin = new Vector2(minX, minY);
        rect.anchorMax = new Vector2(maxX, maxY);
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    private static Color HexColor(string hex)
    {
        ColorUtility.TryParseHtmlString(hex, out Color c);
        return c;
    }

    private static System.Type FindTypeInAllAssemblies(string typeName)
    {
        foreach (var assembly in System.AppDomain.CurrentDomain.GetAssemblies())
        {
            var type = assembly.GetType(typeName);
            if (type != null)
                return type;
        }
        return null;
    }
}
