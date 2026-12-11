// Headless Android APK builder for CI / command-line use.
// Usage:
//   Unity -batchmode -quit -projectPath <repo> -buildTarget Android \
//         -executeMethod CliAndroidBuilder.BuildAndroidApk -logFile <repo>/unity_android_build.log
// Runs the project's existing scene auto-builder (so the scene exists and is registered in
// EditorBuildSettings), applies emulator-friendly Android settings (IL2CPP + ARM64), then builds a
// Development APK to Build/Android/<RepoFolderName>.apk.
// Optional env vars: QA_ANDROID_SDK, QA_JDK (used only when Unity has no valid SDK/JDK configured).
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

public static class CliAndroidBuilder
{
    // Known scene-builder entry points (Type.FullName.Method). The first one found in the project runs.
    static readonly string[] SceneBuilders =
    {
        "SwarmGate.EditorTools.SwarmSceneBuilder.BuildCompleteGameScene",
        "CargoCascade.EditorTools.SceneAutoBuilder.BuildCompleteGameScene",
        "DominoSpark.EditorTools.DominoSceneBuilder.BuildCompleteScene",
        "SliceAndCrate.EditorTools.SliceSceneBuilder.BuildPlayableScene",
    };

    [MenuItem("Tools/CLI/Build Android APK (Development)")]
    public static void BuildAndroidApk()
    {
        int exitCode = 1;
        try
        {
            ConfigureExternalTools();
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
                EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Android, BuildTarget.Android);

            RunSceneBuilder();
            ConfigureAndroidPlayer();
            AssetDatabase.SaveAssets();

            string[] scenes = EditorBuildSettings.scenes
                .Where(s => s.enabled && File.Exists(s.path))
                .Select(s => s.path).ToArray();
            if (scenes.Length == 0)
                throw new InvalidOperationException("No enabled scenes in EditorBuildSettings after the scene builder ran.");

            string projectFolder = new DirectoryInfo(Path.GetDirectoryName(Application.dataPath)).Name;
            string output = Path.Combine("Build", "Android", projectFolder + ".apk");
            Directory.CreateDirectory(Path.GetDirectoryName(output));

            // Over-the-air levels and themes need the network. Plain http is allowed only in
            // Development builds (local test servers); release builds are https-only.
            PlayerSettings.Android.forceInternetPermission = true;
            PlayerSettings.insecureHttpOption = InsecureHttpOption.DevelopmentOnly;

            Debug.Log($"[CliAndroidBuilder] Building {output} with scenes: {string.Join(", ", scenes)}");
            BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = scenes,
                target = BuildTarget.Android,
                targetGroup = BuildTargetGroup.Android,
                locationPathName = output,
                options = BuildOptions.Development,
            });
            BuildSummary sum = report.summary;
            Debug.Log($"[CliAndroidBuilder] Result={sum.result} errors={sum.totalErrors} size={sum.totalSize} time={sum.totalTime}");
            exitCode = sum.result == BuildResult.Succeeded && File.Exists(output) ? 0 : 1;
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            exitCode = 1;
        }
        Debug.Log($"[CliAndroidBuilder] EXIT {exitCode}");
        if (Application.isBatchMode) EditorApplication.Exit(exitCode);
    }

    static void RunSceneBuilder()
    {
        foreach (string entry in SceneBuilders)
        {
            int dot = entry.LastIndexOf('.');
            string typeName = entry.Substring(0, dot), methodName = entry.Substring(dot + 1);
            Type type = AppDomain.CurrentDomain.GetAssemblies()
                .Select(a => a.GetType(typeName, false)).FirstOrDefault(t => t != null);
            if (type == null) continue;
            MethodInfo m = type.GetMethod(methodName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (m == null) continue;
            Debug.Log($"[CliAndroidBuilder] Running scene builder {entry}");
            m.Invoke(null, null);
            return;
        }
        Debug.LogWarning("[CliAndroidBuilder] No known scene builder found; using existing EditorBuildSettings scenes.");
    }

    static void ConfigureAndroidPlayer()
    {
        var android = NamedBuildTarget.Android;
        PlayerSettings.SetScriptingBackend(android, ScriptingImplementation.IL2CPP);
        PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64; // Apple Silicon emulators are arm64
        if ((int)PlayerSettings.Android.minSdkVersion < 25)
            PlayerSettings.Android.minSdkVersion = (AndroidSdkVersions)25;
        PlayerSettings.Android.targetSdkVersion = (AndroidSdkVersions)35;

        string id = PlayerSettings.GetApplicationIdentifier(android);
        if (string.IsNullOrEmpty(id) || id.StartsWith("com.DefaultCompany", StringComparison.Ordinal)
            || id.StartsWith("com.Unity", StringComparison.Ordinal) || id.Contains("-"))
        {
            string folder = new DirectoryInfo(Path.GetDirectoryName(Application.dataPath)).Name;
            string slug = new string(folder.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
            PlayerSettings.SetApplicationIdentifier(android, "in.co.sssss." + slug);
        }
        EditorUserBuildSettings.development = true;
        EditorUserBuildSettings.buildAppBundle = false;
        Debug.Log($"[CliAndroidBuilder] id={PlayerSettings.GetApplicationIdentifier(android)} backend=IL2CPP arch={PlayerSettings.Android.targetArchitectures} min={PlayerSettings.Android.minSdkVersion} target={PlayerSettings.Android.targetSdkVersion}");
    }

    // Unity's Android module on this machine ships the NDK but not the SDK/JDK, so point Unity at
    // the local Android SDK and a JDK when the configured paths are missing.
    static void ConfigureExternalTools()
    {
        Type t = Type.GetType("UnityEditor.Android.AndroidExternalToolsSettings, UnityEditor.Android.Extensions");
        if (t == null) { Debug.LogWarning("[CliAndroidBuilder] Android module API not found."); return; }
        SetPathIfInvalid(t, "sdkRootPath", Environment.GetEnvironmentVariable("QA_ANDROID_SDK"), "platform-tools");
        SetPathIfInvalid(t, "jdkRootPath", Environment.GetEnvironmentVariable("QA_JDK"), "bin/java");
        foreach (string p in new[] { "sdkRootPath", "jdkRootPath", "ndkRootPath", "gradlePath" })
        {
            PropertyInfo pi = t.GetProperty(p, BindingFlags.Public | BindingFlags.Static);
            if (pi != null) Debug.Log($"[CliAndroidBuilder] {p} = {pi.GetValue(null)}");
        }
    }

    static void SetPathIfInvalid(Type t, string prop, string fallback, string probe)
    {
        PropertyInfo pi = t.GetProperty(prop, BindingFlags.Public | BindingFlags.Static);
        if (pi == null || !pi.CanWrite) return;
        string current = pi.GetValue(null) as string;
        bool valid = !string.IsNullOrEmpty(current) && File.Exists(Path.Combine(current, probe)) || Directory.Exists(Path.Combine(current ?? "", probe));
        if (!valid && !string.IsNullOrEmpty(fallback))
        {
            Debug.Log($"[CliAndroidBuilder] {prop} '{current}' invalid -> {fallback}");
            pi.SetValue(null, fallback);
        }
    }
}
