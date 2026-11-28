using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// One-click local Win64 player when batchmode license is unavailable.
/// Menu: CrazyChat / Build Local Win64 (0.12.8)
/// </summary>
public static class LocalWin64BuildMenu
{
    const string OutputDir = @"E:\CrazyChat\Export\0.12.8";
    const string OutputExe = OutputDir + @"\CrazyChat.exe";

    [MenuItem("CrazyChat/Build Local Win64 (0.12.8)")]
    public static void Build()
    {
        Directory.CreateDirectory(OutputDir);
        var scenes = EditorBuildSettings.scenes;
        if (scenes == null || scenes.Length == 0)
        {
            EditorUtility.DisplayDialog("Build", "EditorBuildSettings 没有场景。", "OK");
            return;
        }

        var opts = new BuildPlayerOptions
        {
            scenes = System.Array.ConvertAll(scenes, s => s.path),
            locationPathName = OutputExe,
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.None,
        };

        var report = BuildPipeline.BuildPlayer(opts);
        var ok = report.summary.result == UnityEditor.Build.Reporting.BuildResult.Succeeded;
        Debug.Log(ok
            ? "[CrazyChat] Local build OK → " + OutputExe
            : "[CrazyChat] Local build FAILED: " + report.summary.result);
        EditorUtility.DisplayDialog(
            "Build",
            ok ? "成功：\n" + OutputExe : "失败，见 Console。",
            "OK");
    }
}
