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
/// Uses Oculus XR Plugin loader (NOT OpenXR) for Unity 2022.3 + Meta XR SDK v69.
/// Usage: Unity.exe -batchmode -executeMethod ProjectSetup.Configure -projectPath [path] -quit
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

        Debug.Log("[ProjectSetup] Project configuration complete!");
    }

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

    private static void ConfigurePlayerSettings()
    {
        Debug.Log("[ProjectSetup] Configuring Player Settings...");

        PlayerSettings.SetApplicationIdentifier(
            NamedBuildTarget.Android, "com.aurocrop.questapp");

        PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel29;
        PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevelAuto;
        PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
        PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
        PlayerSettings.defaultInterfaceOrientation = UIOrientation.LandscapeLeft;
        PlayerSettings.productName = "AuroCrop";
        PlayerSettings.companyName = "AuroCrop";

        Debug.Log("[ProjectSetup] Player Settings configured.");
    }

    private static void ConfigureXRPlugin()
    {
        Debug.Log("[ProjectSetup] Configuring XR Plug-in Management...");

#if UNITY_2020_1_OR_NEWER
        var generalSettings = XRGeneralSettingsPerBuildTarget.XRGeneralSettingsForBuildTarget(
            BuildTargetGroup.Android);

        if (generalSettings == null)
        {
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

            var buildTargetSettings = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
            buildTargetSettings.SetSettingsForBuildTarget(BuildTargetGroup.Android, xrGeneralSettings);
            AssetDatabase.CreateAsset(buildTargetSettings,
                settingsPath + "/XRGeneralSettingsPerBuildTarget.asset");

            generalSettings = xrGeneralSettings;
        }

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
                Debug.Log("[ProjectSetup] Enabling Oculus XR Plugin Loader...");
                XRPackageMetadataStore.AssignLoader(
                    generalSettings.Manager,
                    "Unity.XR.Oculus.OculusLoader",
                    BuildTargetGroup.Android);
            }
        }
#else
        Debug.LogWarning("[ProjectSetup] XR Management API requires Unity 2020.1+. " +
                         "Please enable Oculus XR loader manually in Project Settings.");
#endif

        Debug.Log("[ProjectSetup] XR Plug-in Management configured.");
    }

    private static void ImportTMPEssentials()
    {
        string tmpShaderPath = "Assets/TextMesh Pro/Resources/Shaders";
        if (AssetDatabase.IsValidFolder(tmpShaderPath))
        {
            Debug.Log("[ProjectSetup] TMP Essentials already imported.");
            return;
        }

        string[] guids = AssetDatabase.FindAssets("TMP Essential Resources");
        if (guids.Length > 0)
        {
            string packagePath = AssetDatabase.GUIDToAssetPath(guids[0]);
            Debug.Log($"[ProjectSetup] Importing TMP Essentials from: {packagePath}");
            AssetDatabase.ImportPackage(packagePath, false);
        }
        else
        {
            Debug.LogWarning("[ProjectSetup] Could not find TMP Essential Resources package. " +
                             "Import manually via Window > TextMeshPro > Import TMP Essential Resources.");
        }

        Debug.Log("[ProjectSetup] TMP Essentials handled.");
    }
}
