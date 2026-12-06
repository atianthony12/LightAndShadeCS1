using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// RealLight/Glare (step 11e) in Unity 5.6 itself, driven as RealLight/Lighting/GlarePass.cs builds it:
/// a camera's HDR picture (black, a dim ground over the lower half, a bright 4 x 4 spot), the pyramid
/// at CameraEvent.BeforeImageEffects -- six levels down from half size, each mixed with the wider one
/// by the scatter on the way up, onto the picture by the strength -- and the picture read back:
/// glare-test-output.txt (the sums of light before and after, the spot's centre, the light at
/// distances from it, a uniform picture's spread, alpha).
///
///   Unity.exe -batchmode -quit -projectPath . -executeMethod GlareShaderTest.Run
/// </summary>
public static class GlareShaderTest
{
    private const int Width = 512, Height = 288, Levels = 6;
    private const float Scatter = 0.7f;

    public static void Run()
    {
        var output = new StringBuilder();
        string dir = Directory.GetCurrentDirectory();
        try
        {
            PlayerSettings.colorSpace = ColorSpace.Linear;
            Shader glare = AssetDatabase.LoadAssetAtPath<Shader>("Assets/RealLight/Glare.shader");
            output.AppendLine("shader " + (glare != null ? glare.name + " supported=" + glare.isSupported + " passes=" + new Material(glare).passCount : "MISSING"));
            float strength = 0.04f;
            foreach (string raw in File.ReadAllLines(Path.Combine(dir, "glare-test-input.txt")))
            {
                string[] p = raw.Split(' ');
                if (p.Length == 2 && p[0] == "strength")
                    strength = F(p[1]);
            }

            var material = new Material(glare);
            CommandBuffer buffer = Pyramid(material);

            var cameraObject = new GameObject("glare camera");
            Camera cam = cameraObject.AddComponent<Camera>();
            cam.renderingPath = RenderingPath.Forward;
            cam.allowHDR = true;
            cam.allowMSAA = false;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0f, 0f, 0f, 0.5f);
            cam.orthographic = true;
            cam.orthographicSize = Height * 0.5f;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 100f;
            cameraObject.transform.position = new Vector3(Width * 0.5f, Height * 0.5f, -10f);
            var target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            cam.targetTexture = target;

            // The scene: unlit quads in HDR colours (a pixel a unit).
            GameObject ground = Quad(new Vector3(Width * 0.5f, Height * 0.25f, 0f), new Vector2(Width, Height * 0.5f), new Color(0.1f, 0.1f, 0.1f, 1f));
            GameObject spot = Quad(new Vector3(Width * 0.5f, Height * 0.5f, -1f), new Vector2(4f, 4f), new Color(1000f, 800f, 600f, 1f));

            foreach (float k in new[] { strength, 0f })
            {
                Shader.SetGlobalVector("_RLGlare", new Vector4(Scatter, k, 0f, 0f));
                Color[] before = Draw(cam, target, null);
                Color[] after = Draw(cam, target, buffer);
                Report(output, "spot" + (k > 0f ? "" : "0"), before, after);
            }

            // Pixels that are no number (a NaN and an infinity, as any shader may leave one): the
            // glare must not spread them; the picture's own two stay as they were.
            Shader.SetGlobalVector("_RLGlare", new Vector4(Scatter, strength, 0f, 0f));
            GameObject bad = BadQuad(new Vector3(Width * 0.25f + 1f, Height * 0.75f, -1f));
            Color[] n0 = Draw(cam, target, null);
            Color[] n1 = Draw(cam, target, buffer);
            UnityEngine.Object.DestroyImmediate(bad);
            Color[] n2 = Draw(cam, target, buffer);
            float nanWorst = 0f;
            for (int i = 0; i < n1.Length; i++)
                if (Finite(n0[i]))
                    nanWorst = Mathf.Max(nanWorst, Mathf.Abs(n1[i].r - n2[i].r) / Mathf.Max(n2[i].r, 1e-3f));
            output.AppendLine("nan before " + Bad(n0) + " after " + Bad(n1) + " worst " + S(nanWorst));

            // A uniform picture: the ground over all of it.
            UnityEngine.Object.DestroyImmediate(spot);
            ground.transform.localScale = new Vector3(Width * 2f, Height * 2f, 1f);
            ground.transform.position = new Vector3(Width * 0.5f, Height * 0.5f, 0f);
            Shader.SetGlobalVector("_RLGlare", new Vector4(Scatter, strength, 0f, 0f));
            Color[] u0 = Draw(cam, target, null);
            Color[] u1 = Draw(cam, target, buffer);
            float worst = 0f;
            for (int i = 0; i < u1.Length; i++)
                worst = Mathf.Max(worst, Mathf.Abs(u1[i].r - u0[i].r) / Mathf.Max(u0[i].r, 1e-6f));
            output.AppendLine("uniform worst " + S(worst) + " alpha " + S(u1[0].a) + " was " + S(u0[0].a));

            // The night air (GlarePass.Night): the widest level x the share added where the depth is the
            // sky's (this camera draws none: all of it) -- light added, about the share of the picture's
            // sum (the level is a normalised blur), every pixel a number; strength 0 so it is all the air.
            const float air = 0.12f;
            Shader.SetGlobalVector("_RLGlare", new Vector4(Scatter, 0f, 0f, 0f));
            Shader.SetGlobalVector("_RLNightAir", new Vector4(air, 2500f, 0f, 0f));
            ground.transform.localScale = new Vector3(Width, Height * 0.5f, 1f);
            ground.transform.position = new Vector3(Width * 0.5f, Height * 0.25f, 0f);
            cam.depthTextureMode = DepthTextureMode.Depth;
            Color[] a0 = Draw(cam, target, null);
            Color[] a1 = Draw(cam, target, buffer);
            cam.depthTextureMode = DepthTextureMode.None;
            Shader.SetGlobalVector("_RLNightAir", Vector4.zero);
            double sum0 = 0.0, added = 0.0;
            bool finite = true;
            for (int i = 0; i < a1.Length; i++)
            {
                sum0 += a0[i].r;
                added += a1[i].r - a0[i].r;
                finite &= Finite(a1[i]);
            }
            float aboveNear = a1[(Height / 2 + 4) * Width + Width / 2].r, aboveFar = a1[(Height - 2) * Width + Width / 2].r;
            output.AppendLine("nightair share " + S((float)(added / Math.Max(sum0, 1e-9))) + " want " + S(air) + " finite " + finite +
                              " near " + S(aboveNear) + " far " + S(aboveFar));

            // The night air round one bright lamp alone over the sky: round, not the widest level's
            // texels (64 px here) drawn as squares. At 1 and 1.5 texels out: the diagonals' mean over
            // the axes' (1 = round; a bilinear read of a lamp in one texel leaves the axes far darker).
            UnityEngine.Object.DestroyImmediate(ground);
            Shader.SetGlobalVector("_RLNightAir", new Vector4(air, 2500f, 0f, 0f));
            int lx = Width / 2 + 13, ly = Height / 2 + 7;
            GameObject lamp = Quad(new Vector3(lx, ly, -1f), new Vector2(2f, 2f), new Color(5000f, 4000f, 3000f, 1f));
            cam.depthTextureMode = DepthTextureMode.Depth;
            Color[] l0 = Draw(cam, target, null);
            Color[] l1 = Draw(cam, target, buffer);
            cam.depthTextureMode = DepthTextureMode.None;
            Shader.SetGlobalVector("_RLNightAir", Vector4.zero);
            UnityEngine.Object.DestroyImmediate(lamp);
            var round = new StringBuilder("nightlamp");
            foreach (float r in new[] { 64f, 96f })
            {
                float d = r / Mathf.Sqrt(2f);
                Func<float, float, float> at = (x, y) =>
                {
                    int i = Mathf.RoundToInt(ly + y) * Width + Mathf.RoundToInt(lx + x);
                    return l1[i].r - l0[i].r;
                };
                float axes = (at(r, 0f) + at(-r, 0f) + at(0f, r) + at(0f, -r)) * 0.25f;
                float diagonals = (at(d, d) + at(-d, d) + at(d, -d) + at(-d, -d)) * 0.25f;
                round.Append(" r" + (int)r + " " + S(diagonals / Mathf.Max(axes, 1e-9f)) + " " + S(axes));
            }
            output.AppendLine(round.ToString());
        }
        catch (Exception e)
        {
            output.AppendLine("EXCEPTION " + e);
        }

        File.WriteAllText(Path.Combine(dir, "glare-test-output.txt"), output.ToString());
    }

    /// <summary>The pyramid, as GlarePass.Build makes it.</summary>
    private static CommandBuffer Pyramid(Material material)
    {
        var cb = new CommandBuffer { name = "RealLight glare" };
        var down = new int[Levels];
        var up = new int[Levels];
        var w = new int[Levels];
        var h = new int[Levels];
        for (int i = 0; i < Levels; i++)
        {
            w[i] = Math.Max(1, Width >> (i + 1));
            h[i] = Math.Max(1, Height >> (i + 1));
            down[i] = Shader.PropertyToID("_RLGlareDown" + i);
            up[i] = Shader.PropertyToID("_RLGlareUp" + i);
            cb.GetTemporaryRT(down[i], w[i], h[i], 0, FilterMode.Bilinear, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        }

        cb.SetGlobalVector("_RLGlareTexel", new Vector4(1f / Width, 1f / Height, 0f, 0f));
        cb.Blit(BuiltinRenderTextureType.CameraTarget, down[0], material, 0);
        for (int i = 1; i < Levels; i++)
        {
            cb.SetGlobalVector("_RLGlareTexel", new Vector4(1f / w[i - 1], 1f / h[i - 1], 0f, 0f));
            cb.Blit(down[i - 1], down[i], material, 0);
        }

        int below = down[Levels - 1];
        for (int i = Levels - 2; i >= 0; i--)
        {
            cb.GetTemporaryRT(up[i], w[i], h[i], 0, FilterMode.Bilinear, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            cb.SetGlobalTexture("_RLGlareLow", below);
            cb.SetGlobalVector("_RLGlareTexel", new Vector4(1f / w[i + 1], 1f / h[i + 1], 0f, 0f));
            cb.Blit(down[i], up[i], material, 1);
            below = up[i];
        }

        cb.SetGlobalTexture("_RLGlareWide", down[Levels - 1]);
        cb.SetGlobalVector("_RLGlareWideSize", new Vector4(w[Levels - 1], h[Levels - 1], 0f, 0f));
        cb.Blit(below, BuiltinRenderTextureType.CameraTarget, material, 2);
        for (int i = 0; i < Levels; i++)
        {
            cb.ReleaseTemporaryRT(down[i]);
            if (i < Levels - 1)
                cb.ReleaseTemporaryRT(up[i]);
        }

        return cb;
    }

    private static void Report(StringBuilder output, string what, Color[] before, Color[] after)
    {
        double b = 0.0, a = 0.0;
        for (int i = 0; i < before.Length; i++)
        {
            b += before[i].r + before[i].g + before[i].b;
            a += after[i].r + after[i].g + after[i].b;
        }

        int cx = Width / 2, cy = Height / 2;
        var line = new StringBuilder(what + " sum " + S((float)b) + " " + S((float)a) + " centre " + S(before[cy * Width + cx].r) + " " + S(after[cy * Width + cx].r));
        // Above the spot (the black half: only the glare there), at distances.
        foreach (int r in new[] { 4, 8, 16, 32, 64, 100, 130 })
            line.Append(" at" + r + " " + S(after[Mathf.Min(Height - 1, cy + r) * Width + cx].r - before[Mathf.Min(Height - 1, cy + r) * Width + cx].r));
        line.Append(" alpha " + S(after[0].a) + " was " + S(before[0].a));
        output.AppendLine(line.ToString());
    }

    private static Color[] Draw(Camera cam, RenderTexture target, CommandBuffer buffer)
    {
        if (buffer != null)
            cam.AddCommandBuffer(CameraEvent.BeforeImageEffects, buffer);
        cam.Render();
        if (buffer != null)
            cam.RemoveCommandBuffer(CameraEvent.BeforeImageEffects, buffer);
        RenderTexture.active = target;
        var t = new Texture2D(Width, Height, TextureFormat.RGBAFloat, false, true);
        t.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
        RenderTexture.active = null;
        return t.GetPixels();
    }

    private static GameObject Quad(Vector3 centre, Vector2 size, Color colour)
    {
        GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
        q.transform.position = centre;
        q.transform.localScale = new Vector3(size.x, size.y, 1f);
        var m = new Material(Shader.Find("Unlit/Color"));
        // Material colours are gamma in a linear project: the quad draws this linear colour.
        m.color = colour.gamma;
        q.GetComponent<Renderer>().sharedMaterial = m;
        return q;
    }

    /// <summary>A 2 x 1 quad (a pixel a texel) showing a NaN and a +infinity, unlit, point-filtered.</summary>
    private static GameObject BadQuad(Vector3 centre)
    {
        var t = new Texture2D(2, 1, TextureFormat.RGBAFloat, false, true) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        t.SetPixels(new[] { new Color(float.NaN, float.NaN, float.NaN, 1f), new Color(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity, 1f) });
        t.Apply(false);
        GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
        q.transform.position = centre;
        q.transform.localScale = new Vector3(2f, 1f, 1f);
        var m = new Material(Shader.Find("Unlit/Texture")) { mainTexture = t };
        q.GetComponent<Renderer>().sharedMaterial = m;
        return q;
    }

    private static bool Finite(Color c)
    {
        return !(float.IsNaN(c.r) || float.IsNaN(c.g) || float.IsNaN(c.b) || float.IsInfinity(c.r) || float.IsInfinity(c.g) || float.IsInfinity(c.b));
    }

    private static int Bad(Color[] picture)
    {
        int n = 0;
        foreach (Color c in picture)
            if (!Finite(c))
                n++;
        return n;
    }

    private static float F(string s)
    {
        return float.Parse(s, CultureInfo.InvariantCulture);
    }

    private static string S(float v)
    {
        return v.ToString("R", CultureInfo.InvariantCulture);
    }
}
