// Builds a 64-bit Windows player of one empty scene: AllocHookTest runs at its start (RuntimeInitializeOnLoadMethod).
// tools\test-alloc-hook.ps1 then puts the GAME's mono.dll into the player and runs it.
using UnityEditor;
using UnityEditor.SceneManagement;

public static class AllocHookBuild
{
    public static void Build()
    {
        string output = System.Environment.GetEnvironmentVariable("ALLOC_HOOK_PLAYER");
        // 5.6 shows a resolution dialog at a player's start by default: it would wait forever for a click.
        PlayerSettings.displayResolutionDialog = ResolutionDialogSetting.Disabled;
        PlayerSettings.runInBackground = true;
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        new UnityEngine.GameObject("AllocHookRunner").AddComponent<AllocHookRunner>();
        EditorSceneManager.SaveScene(scene, "Assets/AllocHookScene.unity");
        var report = BuildPipeline.BuildPlayer(new[] { "Assets/AllocHookScene.unity" }, output, BuildTarget.StandaloneWindows64, BuildOptions.None);
        System.IO.File.WriteAllText(output + ".build.txt", string.IsNullOrEmpty(report) ? "built" : report);
        EditorApplication.Exit(0);
    }
}
