using UnityEditor;
using UnityEditor.Build;
using UnityEngine;
using UnityEngine.XR.Management;

#if UNITY_2020_1_OR_NEWER
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
#endif

/// <summary>
/// CLI-callable editor script that configures all project settings for Quest 3.
/// Usage: Unity.exe -batchmode -executeMethod ProjectSetup.Configure -projectPath <path> -quit
/// </summary>
public static class ProjectSetup
{
    [MenuItem("AuroCrop/Setup Project Settings")]
    public static void Configure()
    {
        Debug.Log("[ProjectSetup] Starting AuroCrop project configuration...");

        SwitchToAndroid();
        ConfigurePlayerSettings();
        ConfigureXRPlugin();
        ImportTMPEssentials();

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        Debug.Log("[ProjectSetup] ✅ Project configuration complete!");
    }

    // ─────────────────────────────────────────────
    // Switch build target to Android
    // ─────────────────────────────────────────────
    private static void SwitchToAndroid()
    {
        if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
        {
            Debug.Log("[ProjectSetup] Switching platform to Android...");
            EditorUserBuildSettings.SwitchActiveBuildTarget(
                BuildTargetGroup.Android, BuildTarget.Android);
        }
        else
        {
            Debug.Log("[ProjectSetup] Already on Android platform.");
        }
    }

    // ─────────────────────────────────────────────
    // Player Settings (Step 6 of SETUP_GUIDE)
    // ─────────────────────────────────────────────
    private static void ConfigurePlayerSettings()
    {
        Debug.Log("[ProjectSetup] Configuring Player Settings...");

        // Package name
        PlayerSettings.SetApplicationIdentifier(
            NamedBuildTarget.Android, "com.aurocrop.questapp");

        // Minimum API Level: Android 10 (API 29)
        PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel29;

        // Target API Level: Automatic (highest installed)
        PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevelAuto;

        // Scripting Backend: IL2CPP
        PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);

        // Target Architecture: ARM64 only
        PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;

        // Default Orientation: Landscape Left
        PlayerSettings.defaultInterfaceOrientation = UIOrientation.LandscapeLeft;

        // Product / Company names
        PlayerSettings.productName = "AuroCrop";
        PlayerSettings.companyName = "AuroCrop";

        Debug.Log("[ProjectSetup] ✅ Player Settings configured.");
    }

    // ─────────────────────────────────────────────
    // XR Plug-in Management (Step 5 of SETUP_GUIDE)
    // ─────────────────────────────────────────────
    private static void ConfigureXRPlugin()
    {
        Debug.Log("[ProjectSetup] Configuring XR Plug-in Management...");

#if UNITY_2020_1_OR_NEWER
        // Get or create XR general settings
        var generalSettings = XRGeneralSettingsPerBuildTarget.XRGeneralSettingsForBuildTarget(
            BuildTargetGroup.Android);

        if (generalSettings == null)
        {
            // Create settings assets if they don't exist
            Debug.Log("[ProjectSetup] Creating XR General Settings...");

            var settingsPath = "Assets/XR/Settings";
            if (!AssetDatabase.IsValidFolder("Assets/XR"))
                AssetDatabase.CreateFolder("Assets", "XR");
            if (!AssetDatabase.IsValidFolder(settingsPath))
                AssetDatabase.CreateFolder("Assets/XR", "Settings");

            var xrGeneralSettings = ScriptableObject.CreateInstance<XRGeneralSettings>();
            var managerSettings = ScriptableObject.CreateInstance<XRManagerSettings>();
            xrGeneralSettings.Manager = managerSettings;

            AssetDatabase.CreateAsset(xrGeneralSettings,
                settingsPath + "/XRGeneralSettings_Android.asset");
            AssetDatabase.CreateAsset(managerSettings,
                settingsPath + "/XRManagerSettings_Android.asset");

            // Assign to per-build-target settings
            var buildTargetSettings = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
            buildTargetSettings.SetSettingsForBuildTarget(BuildTargetGroup.Android, xrGeneralSettings);
            AssetDatabase.CreateAsset(buildTargetSettings,
                settingsPath + "/XRGeneralSettingsPerBuildTarget.asset");

            generalSettings = xrGeneralSettings;
        }

        // For Unity 6 + Meta XR SDK v74+: uses OpenXR instead of legacy Oculus plugin
        // The Meta XR SDK provides the OpenXR interaction profile for Quest
        if (generalSettings.Manager != null)
        {
            var loaders = generalSettings.Manager.activeLoaders;
            bool oculusAlreadyEnabled = false;
            foreach (var loader in loaders)
            {
                if (loader.GetType().Name.Contains("Oculus"))
                {
                    oculusAlreadyEnabled = true;
                    break;
                }
            }

            if (!oculusAlreadyEnabled)
            {
                // Unity 6 + Meta XR SDK v74+: use OpenXR loader instead of legacy Oculus
                Debug.Log("[ProjectSetup] Enabling OpenXR Loader (for Meta Quest)...");
                XRPackageMetadataStore.AssignLoader(
                    generalSettings.Manager,
                    "UnityEngine.XR.OpenXR.OpenXRLoader",
                    BuildTargetGroup.Android);
            }
        }
#else
        Debug.LogWarning("[ProjectSetup] XR Management API requires Unity 2020.1+. " +
                         "Please enable Oculus XR loader manually in Project Settings.");
#endif

        Debug.Log("[ProjectSetup] ✅ XR Plug-in Management configured.");
    }

    // ─────────────────────────────────────────────
    // Import TMP Essentials (Step 4 of SETUP_GUIDE)
    // ─────────────────────────────────────────────
    private static void ImportTMPEssentials()
    {
        // Check if TMP essentials are already imported by looking for the shader
        string tmpShaderPath = "Assets/TextMesh Pro/Resources/Shaders";
        if (AssetDatabase.IsValidFolder(tmpShaderPath))
        {
            Debug.Log("[ProjectSetup] TMP Essentials already imported.");
            return;
        }

        // Find the TMP essentials unitypackage
        string[] guids = AssetDatabase.FindAssets("TMP Essential Resources");
        if (guids.Length > 0)
        {
            string packagePath = AssetDatabase.GUIDToAssetPath(guids[0]);
            Debug.Log($"[ProjectSetup] Importing TMP Essentials from: {packagePath}");
            AssetDatabase.ImportPackage(packagePath, false); // false = no interactive dialog
        }
        else
        {
            Debug.LogWarning("[ProjectSetup] Could not find TMP Essential Resources package. " +
                             "You may need to import it manually via Window > TextMeshPro > Import TMP Essential Resources.");
        }

        Debug.Log("[ProjectSetup] ✅ TMP Essentials handled.");
    }
}
