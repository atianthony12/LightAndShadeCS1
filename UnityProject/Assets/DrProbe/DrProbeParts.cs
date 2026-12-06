using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Dynamic Resolution's and Lumina's own camera (Workshop 812713438 CameraRenderer, 2983036781
/// DynamicResolutionCamera; decompiled 2026-12-02): culling mask 0, depth -3, tagged MainCamera, and in its
/// OnRenderImage the game's camera (DISABLED, still tagged MainCamera) is given rect (0,0,1,1) and a target
/// (ARGBHalf, 24-bit depth, the screen x a factor) BEFORE Render(), rendered, given its null target back, and
/// the result scaled to the screen. Several targets: one render each, in order (both mods at once).
/// For Editor/DrCameraProbe.cs.
/// </summary>
[ExecuteInEditMode]
public sealed class DrProbeDummy : MonoBehaviour
{
    public Camera Game;
    public RenderTexture[] Targets = new RenderTexture[0];
    public Action<int> AfterRender;
    public int Ran;

    private void OnRenderImage(RenderTexture source, RenderTexture destination)
    {
        Ran++;
        if (Game == null || Targets.Length == 0)
        {
            Graphics.Blit(source, destination);
            return;
        }

        for (int i = 0; i < Targets.Length; i++)
        {
            Rect rect = Game.rect;
            Game.rect = new Rect(0f, 0f, 1f, 1f);
            Game.targetTexture = Targets[i];
            Game.Render();
            Game.targetTexture = null;
            Game.rect = rect;
            if (AfterRender != null)
                AfterRender(i);
        }

        Graphics.Blit(Targets[Targets.Length - 1], destination);
    }
}

/// <summary>What a script on the game's camera sees in each of its callbacks (as Light and Shade's TAA, tone and air effects).</summary>
[ExecuteInEditMode]
public sealed class DrProbeWatcher : MonoBehaviour
{
    public readonly List<string> Seen = new List<string>();
    private Camera _camera;

    private Camera Cam
    {
        get { return _camera != null ? _camera : (_camera = GetComponent<Camera>()); }
    }

    private void OnPreCull()
    {
        Seen.Add("OnPreCull " + Cam.pixelWidth + "x" + Cam.pixelHeight);
    }

    private void OnPreRender()
    {
        Seen.Add("OnPreRender " + Cam.pixelWidth + "x" + Cam.pixelHeight);
    }

    private void OnPostRender()
    {
        Seen.Add("OnPostRender");
    }
}

/// <summary>An image effect on the game's camera: what it is handed (as Light and Shade's TAA, tone and air effects).</summary>
[ExecuteInEditMode]
public sealed class DrProbeEffect : MonoBehaviour
{
    public readonly List<string> Seen = new List<string>();

    private void OnRenderImage(RenderTexture source, RenderTexture destination)
    {
        Camera cam = GetComponent<Camera>();
        Texture depth = Shader.GetGlobalTexture("_CameraDepthTexture");
        Seen.Add("OnRenderImage source " + source.width + "x" + source.height +
                 " dest " + (destination == null ? "null" : destination.width + "x" + destination.height + (destination == cam.targetTexture ? " (=target)" : "")) +
                 " depth " + (depth == null ? "null" : depth.width + "x" + depth.height));
        Graphics.Blit(source, destination);
    }
}

/// <summary>Copies the motion vectors Unity made for this render into <see cref="Out"/> (Editor/MotionVectorProbe.cs).</summary>
[ExecuteInEditMode]
public sealed class DrProbeMotion : MonoBehaviour
{
    public RenderTexture Out;
    public string Seen = "";

    private void OnRenderImage(RenderTexture source, RenderTexture destination)
    {
        Texture mv = Shader.GetGlobalTexture("_CameraMotionVectorsTexture");
        Seen = mv == null ? "none" : mv.width + "x" + mv.height;
        if (mv != null && Out != null)
            Graphics.Blit(mv, Out);
        Graphics.Blit(source, destination);
    }
}
