using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

/// <summary>
/// 2026-12-09 (the 0.1.2 release sweep): does a projection jitter set in OnPreRender land on THIS render? Light and Shade's
/// TemporalAA moved its jitter from OnPreCull to OnPreRender (the paused shadow flicker); Unity's documentation says
/// viewing parameters changed in OnPreRender "only take effect the next frame". A white wall fills the left half of the
/// view against black, its edge at the centre; each render's edge is found to a pixel (the white pixels counted along
/// the middle rows). The jitter alternates +2 / -2 px a render (a whole number: a hard edge moves by exactly that):
///   none        no jitter (the reference edge)
///   precull     set in OnPreCull, put back in OnPostRender (0.1.1's way)
///   prerender   set in OnPreRender, put back in OnPostRender (0.1.2's way)
///   keep        set in OnPreRender, never put back (shows a one-render lag if there is one)
/// On the game's path (legacy deferred lighting, HDR), deferred shading and forward. Writes jitter-timing-output.txt.
///   Unity.exe -batchmode -quit -projectPath . -executeMethod JitterTimingProbe.Run
/// </summary>
public static class JitterTimingProbe
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private const int W = 640, H = 360, Frames = 6;

    public static void Run()
    {
        var o = new StringBuilder();
        string outPath = Path.Combine(Directory.GetCurrentDirectory(), "jitter-timing-output.txt");
        var made = new List<UnityEngine.Object>();
        try
        {
            Material white = new Material(Shader.Find("Legacy Shaders/Diffuse"));
            white.color = Color.white;
            made.Add(white);

            // The wall: its face toward the camera at z 9.5, its right edge at x 0 (the view's centre).
            GameObject wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wall.transform.position = new Vector3(-20f, 0f, 10f);
            wall.transform.localScale = new Vector3(40f, 40f, 1f);
            wall.GetComponent<Renderer>().sharedMaterial = white;
            made.Add(wall);

            var sunObject = new GameObject("sun");
            made.Add(sunObject);
            Light sun = sunObject.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 1f;
            sun.shadows = LightShadows.None;
            sunObject.transform.rotation = Quaternion.identity; // along +z: lights the face toward the camera
            RenderSettings.ambientLight = Color.black;

            var camObject = new GameObject("camera");
            made.Add(camObject);
            Camera cam = camObject.AddComponent<Camera>();
            cam.fieldOfView = 45f;
            cam.nearClipPlane = 0.5f;
            cam.farClipPlane = 1000f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.allowMSAA = false;
            camObject.transform.position = Vector3.zero;
            camObject.transform.rotation = Quaternion.identity;
            JitterProbeJitter jitterer = camObject.AddComponent<JitterProbeJitter>();

            var target = new RenderTexture(W, H, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            made.Add(target);
            cam.targetTexture = target;
            var read = new Texture2D(W, H, TextureFormat.RGBAFloat, false, true);
            made.Add(read);

            o.AppendLine("device " + SystemInfo.graphicsDeviceType + "; jitter +2/-2 px alternating; edge = white pixels per middle row (reference: none)");
            foreach (bool enabled in new[] { true, false })
            foreach (var path in new[]
            {
                new { Name = "deferred-lighting-hdr", Path = RenderingPath.DeferredLighting, Hdr = true },
                new { Name = "deferred-shading-hdr", Path = RenderingPath.DeferredShading, Hdr = true },
                new { Name = "forward-ldr", Path = RenderingPath.Forward, Hdr = false },
            })
            {
                // Disabled: drawn by hand only, as Dynamic Resolution and Lumina draw the game's camera.
                cam.enabled = enabled;
                cam.renderingPath = path.Path;
                cam.allowHDR = path.Hdr;
                double reference = double.NaN;
                foreach (var mode in new[] { new { Name = "none", Mode = 0 }, new { Name = "precull", Mode = 1 }, new { Name = "prerender", Mode = 2 }, new { Name = "keep", Mode = 3 } })
                {
                    cam.ResetProjectionMatrix();
                    jitterer.Mode = mode.Mode;
                    jitterer.PreCulls = jitterer.PreRenders = jitterer.PostRenders = 0;
                    var line = new StringBuilder();
                    var moves = new List<double>();
                    for (int f = 0; f < Frames; f++)
                    {
                        jitterer.Pixels = new Vector2(f % 2 == 0 ? 2f : -2f, 0f);
                        cam.Render();
                        double edge = Edge(target, read);
                        if (mode.Mode == 0 && f == 0)
                            reference = edge;
                        double moved = edge - reference;
                        moves.Add(moved);
                        line.Append(" ").Append(jitterer.Pixels.x.ToString("+0;-0", Inv)).Append(":").Append(moved.ToString("+0.00;-0.00;0.00", Inv));
                    }

                    cam.ResetProjectionMatrix();
                    o.AppendLine((enabled ? "" : "disabled-camera ") + path.Name + " " + mode.Name + " callbacks cull/render/post " + jitterer.PreCulls + "/" + jitterer.PreRenders + "/" + jitterer.PostRenders +
                                 " | jitter:moved" + line + " | " + Verdict(mode.Mode, moves));
                }
            }

            o.AppendLine("done");
        }
        catch (Exception e)
        {
            o.AppendLine("ERROR " + e);
        }
        finally
        {
            foreach (UnityEngine.Object m in made)
            {
                if (m != null)
                    UnityEngine.Object.DestroyImmediate(m);
            }

            File.WriteAllText(outPath, o.ToString());
        }
    }

    /// <summary>
    /// Which jitter each render shows: "this render's" (moves follow +2/-2 with one sign, as precull's), "the last render's",
    /// or "none" (no move).
    /// </summary>
    private static string Verdict(int mode, List<double> moves)
    {
        if (mode == 0)
            return "reference";

        int same = 0, none = 0;
        for (int f = 0; f < moves.Count; f++)
        {
            double m = Math.Abs(moves[f]);
            if (m < 0.25)
                none++;
            if (f > 0 && Math.Abs(moves[f] - (-moves[f - 1])) < 0.25 && m > 1.75)
                same++;
        }

        if (none == moves.Count)
            return "NO JITTER APPLIED";
        if (Math.Abs(moves[0]) < 0.25 && none < moves.Count)
            return "the first render unmoved, later ones alternate: A ONE-RENDER LAG (first " + moves[0].ToString("0.00", Inv) + ")";
        return same == moves.Count - 1 ? "each render moved by a jitter (first " + moves[0].ToString("+0.00;-0.00", Inv) + "): compare its sign with precull's" : "MIXED";
    }

    /// <summary>The white pixels counted along the middle rows, per row (the wall's edge's x, to a pixel).</summary>
    private static double Edge(RenderTexture target, Texture2D read)
    {
        RenderTexture was = RenderTexture.active;
        RenderTexture.active = target;
        read.ReadPixels(new Rect(0, 0, W, H), 0, 0, false);
        read.Apply(false);
        RenderTexture.active = was;

        Color[] px = read.GetPixels();
        double white = 0;
        int whiteN = 0;
        for (int y = H / 2 - 20; y < H / 2 + 20; y++)
        {
            for (int x = 10; x < W / 4; x++)
            {
                white += px[y * W + x].g;
                whiteN++;
            }
        }

        white /= Math.Max(1, whiteN);
        if (white <= 1e-6)
            return double.NaN;

        double sum = 0;
        int rows = 0;
        for (int y = H / 2 - 20; y < H / 2 + 20; y++)
        {
            double row = 0;
            for (int x = 0; x < W; x++)
                row += Math.Min(1.0, px[y * W + x].g / white);
            sum += row;
            rows++;
        }

        return sum / rows;
    }
}
