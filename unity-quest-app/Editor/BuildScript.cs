using UnityEditor;
using UnityEngine;

/// <summary>
/// CLI-callable build script for producing the Android APK.
/// Usage: Unity.exe -batchmode -executeMethod BuildScript.Build -projectPath <path> -quit
/// </summary>
public static class BuildScript
{
    [MenuItem("AuroCrop/Build APK")]
    public static void Build()
    {
        Debug.Log("[BuildScript] Starting APK build...");

        // Ensure we have scenes to build
        var scenes = EditorBuildSettings.scenes;
        if (scenes.Length == 0)
        {
            Debug.LogError("[BuildScript] No scenes in Build Settings! Run SceneBuilder.BuildScene first.");
            EditorApplication.Exit(1);
            return;
        }

        string[] scenePaths = new string[scenes.Length];
        for (int i = 0; i < scenes.Length; i++)
        {
            scenePaths[i] = scenes[i].path;
            Debug.Log($"[BuildScript] Including scene: {scenePaths[i]}");
        }

        // Configure build options
        var buildOptions = new BuildPlayerOptions
        {
            scenes = scenePaths,
            locationPathName = "Builds/AuroCrop.apk",
            target = BuildTarget.Android,
            options = BuildOptions.None
        };

        // Create Builds directory
        if (!System.IO.Directory.Exists("Builds"))
            System.IO.Directory.CreateDirectory("Builds");

        // Execute build
        var report = BuildPipeline.BuildPlayer(buildOptions);

        if (report.summary.result == UnityEditor.Build.Reporting.BuildResult.Succeeded)
        {
            Debug.Log($"[BuildScript] ✅ Build succeeded! APK: Builds/AuroCrop.apk " +
                      $"({report.summary.totalSize / (1024 * 1024)} MB)");
        }
        else
        {
            Debug.LogError($"[BuildScript] ❌ Build failed: {report.summary.result}");
            foreach (var step in report.steps)
            {
                foreach (var msg in step.messages)
                {
                    if (msg.type == UnityEngine.LogType.Error)
                        Debug.LogError($"  {msg.content}");
                }
            }
            EditorApplication.Exit(1);
        }
    }
}
