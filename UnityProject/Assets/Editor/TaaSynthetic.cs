using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using UnityEngine;

/// <summary>
/// The anti-aliasing's checks on made-up frames (2026-12-13, tools\test-taa-shader.ps1 after TaaShaderTest's camera cases):
/// SMAA 1x alone on the aliased edge (and at two other render sizes, and two sizes in one frame), SMAA on HDR values and on
/// values that are not finite, the solver fed a NaN and an infinity, the solver on white noise redrawn every frame (the lamp
/// shadows', the soft shadows' and the contact rays' stipple lean on the history: none of the new paths may average it
/// worse), and the cost at 1080p and 4K. One line each, read by the .ps1.
/// </summary>
public static class TaaSynthetic
{
    private const int Size = 64;

    public static void LoadSmaaTextures(StringBuilder output, out Texture2D area, out Texture2D search)
    {
        string dir = Path.Combine(Directory.GetCurrentDirectory(), Path.Combine("..", Path.Combine("RealLight", Path.Combine("Resources", "Smaa"))));
        area = Lookup(Path.Combine(dir, "SmaaArea.bytes"), 160, 560, 2, FilterMode.Bilinear);
        search = Lookup(Path.Combine(dir, "SmaaSearch.bytes"), 64, 16, 1, FilterMode.Point);
        output.AppendLine("smaa textures " + (area != null ? "area " + area.width + "x" + area.height : "area MISSING") + " " +
                          (search != null ? "search " + search.width + "x" + search.height : "search MISSING"));
    }

    /// <summary>As the mod's TemporalAA.Lookup: raw texels into RGBA32, linear, no mips.</summary>
    private static Texture2D Lookup(string path, int width, int height, int channels, FilterMode filter)
    {
        if (!File.Exists(path))
            return null;
        byte[] raw = File.ReadAllBytes(path);
        if (raw.Length != width * height * channels)
            return null;
        var rgba = new byte[width * height * 4];
        for (int i = 0; i < width * height; i++)
        {
            rgba[i * 4] = raw[i * channels];
            rgba[i * 4 + 1] = channels > 1 ? raw[i * channels + 1] : (byte)0;
            rgba[i * 4 + 3] = 255;
        }

        var t = new Texture2D(width, height, TextureFormat.RGBA32, false, true) { filterMode = filter, wrapMode = TextureWrapMode.Clamp, anisoLevel = 0 };
        t.LoadRawTextureData(rgba);
        t.Apply(false, false);
        return t;
    }

    /// <summary>The mod's TaaEffect.SmaaFrame, call for call.</summary>
    public static RenderTexture SmaaFrame(Material material, RenderTexture source, Texture2D area, Texture2D search)
    {
        int w = source.width, h = source.height;
        material.SetVector("_SmaaMetrics", new Vector4(1f / w, 1f / h, w, h));
        material.SetTexture("_SmaaArea", area);
        material.SetTexture("_SmaaSearch", search);
        RenderTexture edges = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
        edges.filterMode = FilterMode.Bilinear;
        Graphics.Blit(source, edges, material, 7);
        RenderTexture weights = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
        weights.filterMode = FilterMode.Bilinear;
        Graphics.Blit(edges, weights, material, 8);
        RenderTexture.ReleaseTemporary(edges);
        RenderTexture smoothed = RenderTexture.GetTemporary(w, h, 0, source.format);
        smoothed.filterMode = FilterMode.Bilinear;
        material.SetTexture("_SmaaBlend", weights);
        Graphics.Blit(source, smoothed, material, 9);
        RenderTexture.ReleaseTemporary(weights);
        return smoothed;
    }

    public static void Run(StringBuilder output, Material material, Camera cam, RenderTexture target)
    {
        try
        {
            Texture2D area = TaaShaderTest.SmaaArea, search = TaaShaderTest.SmaaSearch;
            SmaaOnTheEdge(output, material, cam, area, search);
            SmaaHdrAndNonFinite(output, material, area, search);
            SolverNonFinite(output, material, area, search);
            Noise(output, material, area, search);
            Cost(output, material, area, search);
        }
        catch (Exception e)
        {
            output.AppendLine("EXCEPTION synthetic " + e);
        }
    }

    // ---- SMAA on the camera's aliased edge, at 64, 48 and 96 px, and two sizes in one frame -----------------------------

    private static void SmaaOnTheEdge(StringBuilder output, Material material, Camera cam, Texture2D area, Texture2D search)
    {
        var results = new System.Collections.Generic.Dictionary<int, float[]>();
        var targets = new System.Collections.Generic.Dictionary<int, RenderTexture>();
        foreach (int size in new[] { 64, 48, 96 })
        {
            var rt = new RenderTexture(size, size, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            float[] truth = Truth(cam, size);
            float[] plain = Render(cam, rt);
            RenderTexture smoothed = SmaaFrame(material, rt, area, search);
            float[] smaa = Green(Read(smoothed));
            RenderTexture.ReleaseTemporary(smoothed);
            output.AppendLine(EdgeLine("smaa-size " + size, truth, plain, smaa));
            results[size] = smaa;
            targets[size] = rt;
        }

        // Dynamic Resolution / Lumina draw the camera twice a frame at two sizes: SMAA at 48 then 96 must give what each gives alone.
        RenderTexture a = SmaaFrame(material, targets[48], area, search);
        RenderTexture b = SmaaFrame(material, targets[96], area, search);
        output.AppendLine("smaa-twice diff48 " + S(MaxDiff(Green(Read(a)), results[48])) + " diff96 " + S(MaxDiff(Green(Read(b)), results[96])));
        RenderTexture.ReleaseTemporary(a);
        RenderTexture.ReleaseTemporary(b);
        foreach (RenderTexture rt in targets.Values)
            UnityEngine.Object.DestroyImmediate(rt);
    }

    // ---- SMAA on HDR values and on a NaN and an infinity ------------------------------------------------------------------

    private static void SmaaHdrAndNonFinite(StringBuilder output, Material material, Texture2D area, Texture2D search)
    {
        // A flat 2.5: no edge, every value must come out as it went in (the frame's own format kept: over 1 kept).
        float[] flat = Fill(Size, (x, y) => 2.5f);
        float[] outFlat = Through(material, flat, area, search, true);
        output.AppendLine("smaa-flat maxdiff " + S(MaxDiff(outFlat, flat)));

        // A 3.0 block on 0.2: everything within 0.2..3.0, and the block's inside and the far background untouched.
        float[] block = Fill(Size, (x, y) => x >= 20 && x < 44 && y >= 20 && y < 44 ? 3f : 0.2f);
        float[] outBlock = Through(material, block, area, search, true);
        float low = float.MaxValue, high = float.MinValue, away = 0f;
        for (int y = 0; y < Size; y++)
        for (int x = 0; x < Size; x++)
        {
            float v = outBlock[y * Size + x];
            low = Math.Min(low, v);
            high = Math.Max(high, v);
            bool near = x >= 17 && x < 47 && y >= 17 && y < 47 && !(x >= 23 && x < 41 && y >= 23 && y < 41);
            if (!near)
                away = Math.Max(away, Math.Abs(v - block[y * Size + x]));
        }

        output.AppendLine("smaa-hdr range " + S(low) + " " + S(high) + " away " + S(away));

        // A NaN and an infinity in a flat 0.5: nothing that is not finite out.
        float[] poisoned = Fill(Size, (x, y) => x == 10 && y == 10 ? float.NaN : x == 40 && y == 40 ? float.PositiveInfinity : 0.5f);
        float[] outPoisoned = Through(material, poisoned, area, search, true);
        output.AppendLine("smaa-nonfinite out " + NonFinite(outPoisoned) + " of " + outPoisoned.Length);
    }

    // ---- The solver fed a NaN and an infinity once, then a clean frame for 99 frames --------------------------------------

    private static void SolverNonFinite(StringBuilder output, Material material, Texture2D area, Texture2D search)
    {
        float[] poisoned = Fill(Size, (x, y) => x == 10 && y == 10 ? float.NaN : x == 40 && y == 40 ? float.PositiveInfinity : 0.5f);
        float[] clean = Fill(Size, (x, y) => 0.5f);
        foreach (int config in new[] { 0, 1, 2 })
        {
            float[] last = null;
            Solve(material, area, search, config, 100, i => i == 0 ? poisoned : clean, (i, o) => { if (i == 99) last = Green(o); });
            int off = 0;
            foreach (float v in last)
            {
                if (!(Math.Abs(v - 0.5f) <= 1f / 255f))
                    off++;
            }

            output.AppendLine("solver-nonfinite " + Name(config) + " nonfinite " + NonFinite(last) + " off " + off + " of " + last.Length);
        }
    }

    // ---- White noise redrawn every frame (the stipple of the mod's noisy passes) ------------------------------------------

    private static void Noise(StringBuilder output, Material material, Texture2D area, Texture2D search)
    {
        const int frames = 260, kept = 64;
        foreach (int config in new[] { 0, 1, 2 })
        {
            var random = new System.Random(1977);
            var frameValues = new float[frames][];
            for (int i = 0; i < frames; i++)
            {
                var f = new float[Size * Size];
                for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                    f[y * Size + x] = x < 32 ? (random.NextDouble() < 0.5 ? 1f : 0f) : 0.5f;
                frameValues[i] = f;
            }

            var history = new float[kept][];
            Solve(material, area, search, config, frames, i => frameValues[i], (i, o) => { if (i >= frames - kept) history[i - (frames - kept)] = Green(o); });

            // Per pixel and per block (14 x 15 px), the spread over the last 64 frames; the region's mean.
            double pixelSpread = 0, mean = 0;
            int pixels = 0;
            for (int y = 2; y < 62; y++)
            for (int x = 2; x < 30; x++)
            {
                double s = 0, s2 = 0;
                for (int k = 0; k < kept; k++)
                {
                    double v = history[k][y * Size + x];
                    s += v;
                    s2 += v * v;
                }

                double m = s / kept;
                pixelSpread += Math.Sqrt(Math.Max(0.0, s2 / kept - m * m));
                mean += m;
                pixels++;
            }

            double blockSpread = 0;
            int blocks = 0;
            for (int by = 0; by < 4; by++)
            for (int bx = 0; bx < 2; bx++)
            {
                double s = 0, s2 = 0;
                for (int k = 0; k < kept; k++)
                {
                    double b = 0;
                    for (int y = 2 + by * 15; y < 2 + (by + 1) * 15; y++)
                    for (int x = 2 + bx * 14; x < 2 + (bx + 1) * 14; x++)
                        b += history[k][y * Size + x];
                    b /= 15 * 14;
                    s += b;
                    s2 += b * b;
                }

                double m = s / kept;
                blockSpread += Math.Sqrt(Math.Max(0.0, s2 / kept - m * m));
                blocks++;
            }

            output.AppendLine("noise " + Name(config) + " pixel " + S((float)(pixelSpread / pixels)) + " block " + S((float)(blockSpread / blocks)) +
                              " mean " + S((float)(mean / pixels)));
        }
    }

    // ---- The cost at 1080p and 4K: the solver as PPv1's, with its filters, and SMAA's three passes ------------------------

    private static void Cost(StringBuilder output, Material material, Texture2D area, Texture2D search)
    {
        foreach (int[] wh in new[] { new[] { 1920, 1080 }, new[] { 3840, 2160 } })
        {
            int w = wh[0], h = wh[1];
            // Blocks of 8 px in random greys: an edge at nearly every block border (SMAA's worst kind of picture).
            var random = new System.Random(5);
            var small = new Texture2D(w / 8, h / 8, TextureFormat.RGBAFloat, false, true) { filterMode = FilterMode.Point };
            var px = new Color[small.width * small.height];
            for (int i = 0; i < px.Length; i++)
            {
                float g = (float)random.NextDouble();
                px[i] = new Color(g, g, g, 1f);
            }

            small.SetPixels(px);
            small.Apply();
            var frame = new RenderTexture(w, h, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            Graphics.Blit(small, frame);
            var history = new RenderTexture(w, h, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            var next = new RenderTexture(w, h, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            var outRt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            Graphics.Blit(frame, history);
            Globals(w, h);

            Func<int, double> solver = config =>
            {
                SolverUniforms(material, config, new Vector2(0.3f / w, 0.6f / h));
                return Time(() => { material.SetTexture("_MainTex", frame); material.SetTexture("_HistoryTex", history); Draw(material, outRt, next); }, outRt);
            };
            double ppv1 = solver(0), filters = solver(1);
            double smaa = Time(() => RenderTexture.ReleaseTemporary(SmaaFrame(material, frame, area, search)), outRt);
            output.AppendLine("cost " + w + "x" + h + " ppv1 " + S((float)ppv1) + " filters " + S((float)filters) + " smaa " + S((float)smaa));

            UnityEngine.Object.DestroyImmediate(small);
            foreach (RenderTexture rt in new[] { frame, history, next, outRt })
                UnityEngine.Object.DestroyImmediate(rt);
        }
    }

    /// <summary>Milliseconds a call, over 40 calls after 5 to warm up, the GPU waited for by a 1 x 1 read-back.</summary>
    private static double Time(Action call, RenderTexture sync)
    {
        var probe = new Texture2D(1, 1, TextureFormat.RGBAFloat, false, true);
        for (int i = 0; i < 5; i++)
            call();
        Sync(sync, probe);
        var watch = Stopwatch.StartNew();
        const int n = 40;
        for (int i = 0; i < n; i++)
            call();
        Sync(sync, probe);
        watch.Stop();
        UnityEngine.Object.DestroyImmediate(probe);
        return watch.Elapsed.TotalMilliseconds / n;
    }

    private static void Sync(RenderTexture rt, Texture2D probe)
    {
        RenderTexture.active = rt;
        probe.ReadPixels(new Rect(0, 0, 1, 1), 0, 0);
        probe.Apply();
        RenderTexture.active = null;
        probe.GetPixel(0, 0);
    }

    // ---- The solver on made-up frames ------------------------------------------------------------------------------------

    private static string Name(int config)
    {
        return config == 0 ? "ppv1" : config == 1 ? "filters" : "smaa";
    }

    private static Texture2D _zeroMotion, _depth;

    private static void Globals(int w, int h)
    {
        if (_zeroMotion == null)
        {
            _zeroMotion = new Texture2D(4, 4, TextureFormat.RGBAHalf, false, true) { filterMode = FilterMode.Point };
            var c = new Color[16];
            _zeroMotion.SetPixels(c);
            _zeroMotion.Apply();
            _depth = new Texture2D(4, 4, TextureFormat.RGBAFloat, false, true) { filterMode = FilterMode.Point };
            _depth.SetPixels(c);
            _depth.Apply();
        }

        Shader.SetGlobalTexture("_CameraMotionVectorsTexture", _zeroMotion);
        Shader.SetGlobalTexture("_CameraDepthTexture", _depth);
    }

    private static void SolverUniforms(Material material, int config, Vector2 jitter)
    {
        material.SetVector("_Jitter", jitter);
        material.SetVector("_SharpenParameters", Vector4.zero);
        material.SetVector("_FinalBlendParameters", new Vector4(0.98999995f, 0.98999995f, 6000f, 0f));
        material.SetVector("_RLTaaOwn", Vector4.zero);
        material.SetVector("_RLTaaFilters", config == 0 ? Vector4.zero : TaaShaderTest.FiltersOn);
    }

    /// <summary>The solver (pass 0) for this many frames on the frames given, jittered as the mod jitters; after() gets each output.</summary>
    private static void Solve(Material material, Texture2D area, Texture2D search, int config, int frames, Func<int, float[]> frameAt, Action<int, Color[]> after)
    {
        Globals(Size, Size);
        var tex = new Texture2D(Size, Size, TextureFormat.RGBAFloat, false, true) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        var frame = new RenderTexture(Size, Size, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { filterMode = FilterMode.Bilinear };
        RenderTexture history = null;
        for (int i = 0; i < frames; i++)
        {
            Upload(tex, frameAt(i));
            Graphics.Blit(tex, frame);
            Vector2 jitter = new Vector2(Halton(i % 8, 2) / Size, Halton(i % 8, 3) / Size);
            RenderTexture smoothed = config == 2 ? SmaaFrame(material, frame, area, search) : null;
            RenderTexture input = smoothed != null ? smoothed : frame;
            SolverUniforms(material, config, jitter);
            if (history == null)
            {
                history = RenderTexture.GetTemporary(Size, Size, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
                Graphics.Blit(input, history, material, 1);
            }

            RenderTexture next = RenderTexture.GetTemporary(Size, Size, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            RenderTexture output = RenderTexture.GetTemporary(Size, Size, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            material.SetTexture("_MainTex", input);
            material.SetTexture("_HistoryTex", history);
            Draw(material, output, next);
            after(i, Read(output));
            RenderTexture.ReleaseTemporary(output);
            RenderTexture.ReleaseTemporary(history);
            history = next;
            if (smoothed != null)
                RenderTexture.ReleaseTemporary(smoothed);
        }

        RenderTexture.ReleaseTemporary(history);
        UnityEngine.Object.DestroyImmediate(tex);
        UnityEngine.Object.DestroyImmediate(frame);
    }

    private static readonly RenderBuffer[] Targets = new RenderBuffer[2];

    private static void Draw(Material material, RenderTexture output, RenderTexture next)
    {
        Targets[0] = output.colorBuffer;
        Targets[1] = next.colorBuffer;
        Graphics.SetRenderTarget(Targets, output.depthBuffer);
        GL.PushMatrix();
        GL.LoadOrtho();
        material.SetPass(0);
        GL.Begin(GL.TRIANGLE_STRIP);
        GL.TexCoord2(0f, 0f); GL.Vertex3(0f, 0f, 0.1f);
        GL.TexCoord2(1f, 0f); GL.Vertex3(1f, 0f, 0.1f);
        GL.TexCoord2(0f, 1f); GL.Vertex3(0f, 1f, 0.1f);
        GL.TexCoord2(1f, 1f); GL.Vertex3(1f, 1f, 0.1f);
        GL.End();
        GL.PopMatrix();
        RenderTexture.active = null;
    }

    private static float Halton(int index, int radix)
    {
        float result = 0f, fraction = 1f / radix;
        while (index > 0)
        {
            result += (index % radix) * fraction;
            index /= radix;
            fraction /= radix;
        }

        return result;
    }

    // ---- Helpers ---------------------------------------------------------------------------------------------------------

    /// <summary>A made-up frame through SMAA alone (grey: every channel the value), its green read back.</summary>
    private static float[] Through(Material material, float[] values, Texture2D area, Texture2D search, bool smaa)
    {
        var tex = new Texture2D(Size, Size, TextureFormat.RGBAFloat, false, true) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        Upload(tex, values);
        var frame = new RenderTexture(Size, Size, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { filterMode = FilterMode.Bilinear };
        Graphics.Blit(tex, frame);
        float[] result;
        if (smaa)
        {
            RenderTexture smoothed = SmaaFrame(material, frame, area, search);
            result = Green(Read(smoothed));
            RenderTexture.ReleaseTemporary(smoothed);
        }
        else
        {
            result = Green(Read(frame));
        }

        UnityEngine.Object.DestroyImmediate(tex);
        UnityEngine.Object.DestroyImmediate(frame);
        return result;
    }

    private static void Upload(Texture2D tex, float[] values)
    {
        var c = new Color[values.Length];
        for (int i = 0; i < values.Length; i++)
            c[i] = new Color(values[i], values[i], values[i], 0f);
        tex.SetPixels(c);
        tex.Apply();
    }

    private static float[] Fill(int size, Func<int, int, float> at)
    {
        var v = new float[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
            v[y * size + x] = at(x, y);
        return v;
    }

    private static float[] Render(Camera cam, RenderTexture target)
    {
        cam.targetTexture = target;
        cam.Render();
        cam.targetTexture = null;
        return Green(Read(target));
    }

    private static float[] Truth(Camera cam, int size)
    {
        const int super = 8;
        var big = new RenderTexture(size * super, size * super, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        float[] full = Render(cam, big);
        UnityEngine.Object.DestroyImmediate(big);
        var small = new float[size * size];
        int n = size * super;
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
            small[(y / super) * size + x / super] += full[y * n + x] / (super * super);
        return small;
    }

    private static Color[] Read(RenderTexture rt)
    {
        RenderTexture.active = rt;
        var texture = new Texture2D(rt.width, rt.height, TextureFormat.RGBAFloat, false, true);
        texture.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        RenderTexture.active = null;
        Color[] c = texture.GetPixels();
        UnityEngine.Object.DestroyImmediate(texture);
        return c;
    }

    private static float[] Green(Color[] c)
    {
        var v = new float[c.Length];
        for (int i = 0; i < c.Length; i++)
            v[i] = c[i].g;
        return v;
    }

    private static int NonFinite(float[] v)
    {
        int n = 0;
        foreach (float f in v)
        {
            if (float.IsNaN(f) || float.IsInfinity(f))
                n++;
        }

        return n;
    }

    private static string EdgeLine(string name, float[] truth, float[] plain, float[] got)
    {
        int size = (int)Math.Sqrt(truth.Length);
        double plainEdge = 0, gotEdge = 0, interior = 0, border = 0;
        int edges = 0, at = 0;
        for (int i = 0; i < truth.Length; i++)
        {
            if (truth[i] > 0.02f && truth[i] < 0.98f)
            {
                edges++;
                plainEdge += Math.Abs(plain[i] - truth[i]);
                gotEdge += Math.Abs(got[i] - truth[i]);
            }
            else if (i % size == 0 || i / size == 0 || i % size == size - 1 || i / size == size - 1)
            {
                // The picture's outer pixels apart: SMAA's searches read clamped there (an edge that leaves the frame).
                border = Math.Max(border, Math.Abs(got[i] - truth[i]));
            }
            else if (Math.Abs(got[i] - truth[i]) > interior)
            {
                interior = Math.Abs(got[i] - truth[i]);
                at = i;
            }
        }

        return name + " edges " + edges + " plain " + S((float)(plainEdge / Math.Max(1, edges))) + " smaa " + S((float)(gotEdge / Math.Max(1, edges))) +
               " interior " + S((float)interior) + " at " + (at % size) + " " + (at / size) + " border " + S((float)border);
    }

    private static float MaxDiff(float[] a, float[] b)
    {
        float worst = 0f;
        for (int i = 0; i < a.Length; i++)
        {
            float d = Math.Abs(a[i] - b[i]);
            if (float.IsNaN(d))
                return float.NaN;
            worst = Math.Max(worst, d);
        }

        return worst;
    }

    private static string S(float v)
    {
        return v.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
    }
}
