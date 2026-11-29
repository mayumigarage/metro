using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// The unityroom (WebGL) build, run from the command line with the Editor closed:
/// <c>unity build . --target WebGL --execute-method WebBuild.Build</c>.
/// The output goes to <c>Builds/unityroom</c> (or <c>-buildOutput</c>), and the project is
/// switched back to Windows afterwards.
/// </summary>
public static class WebBuild
{
    private const string DefaultOutput = "Builds/unityroom";

    public static void Build()
    {
        // What unityroom serves: gzip files, no decompression in JavaScript.
        PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Gzip;
        PlayerSettings.WebGL.decompressionFallback = false;
        // The HUD and the stage are laid out for 16:9 (the template's default is 16:10).
        PlayerSettings.defaultWebScreenWidth = 960;
        PlayerSettings.defaultWebScreenHeight = 540;
        AssetDatabase.SaveAssets();

        string[] arguments = Environment.GetCommandLineArgs();
        int index = Array.IndexOf(arguments, "-buildOutput");
        string output = index >= 0 && index + 1 < arguments.Length ? arguments[index + 1] : DefaultOutput;

        BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path).ToArray(),
            locationPathName = output,
            target = BuildTarget.WebGL,
            targetGroup = BuildTargetGroup.WebGL,
        });

        BuildSummary summary = report.summary;
        Debug.Log($"WebBuild: {summary.result}, {summary.totalErrors} errors, {summary.totalSize / (1024 * 1024)} MB -> {output}");

        // Development goes on in the Windows version.
        EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Standalone, BuildTarget.StandaloneWindows64);

        if (summary.result != BuildResult.Succeeded)
        {
            throw new Exception($"WebBuild failed: {summary.result}");
        }
    }
}
