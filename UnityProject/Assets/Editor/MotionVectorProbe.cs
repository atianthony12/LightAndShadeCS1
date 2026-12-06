using System.IO;
using UnityEditor;

/// <summary>
/// Runs Assets/DrProbe/MotionPlayProbe.cs in play mode (real frames) and exits once it has written
/// motion-output.txt (or after 120 s). The wait is re-hooked after play mode's domain reload.
/// </summary>
[InitializeOnLoad]
public static class MotionVectorProbe
{
    private static readonly double Start;

    static MotionVectorProbe()
    {
        Start = EditorApplication.timeSinceStartup;
        if (File.Exists(Flag))
            EditorApplication.update += Wait;
    }

    private static string Flag
    {
        get { return Path.Combine(Directory.GetCurrentDirectory(), "motion-play.flag"); }
    }

    private static string Output
    {
        get { return Path.Combine(Directory.GetCurrentDirectory(), "motion-output.txt"); }
    }

    public static void Run()
    {
        File.WriteAllText(Flag, "");
        if (File.Exists(Output))
            File.Delete(Output);
        EditorApplication.update -= Wait;
        EditorApplication.update += Wait;
        EditorApplication.isPlaying = true;
    }

    private static void Wait()
    {
        if (File.Exists(Output) || EditorApplication.timeSinceStartup - Start > 120.0)
        {
            if (File.Exists(Flag))
                File.Delete(Flag);
            EditorApplication.Exit(0);
        }
    }
}
