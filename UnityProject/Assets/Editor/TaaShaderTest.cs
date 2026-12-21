using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Light and Shade's anti-aliasing (RealLight/Taa, the mod's TemporalAA/TaaEffect) in numbers.
/// tools\test-taa-shader.ps1 runs (no -quit: one frame per editor update, so the camera's motion
/// vectors see a previous frame -- all in one call, Unity never moves its "previous" matrices on)
///   Unity.exe -batchmode -projectPath . -executeMethod TaaShaderTest.Run
/// which draws a white quad tilted across a black background (a hard, slanted edge) through a camera
/// with the effect as the mod drives it -- the Halton jitter before culling, the projection back
/// after, the solver with the history -- many frames on: (1) still, (2) still without the motion
/// vectors, (3) panning a quarter pixel a frame. Each result is compared with the same view drawn
/// 8x8 supersampled (the edge's true coverage) and with the plain aliased frame. Then the
/// sharpening (pass 2, AMD's CAS): a picture of gradients, an edge, noise and a few values over 1
/// through it at AMD's default and strongest lobes against CAS's formula worked here, and the still
/// view in mid greys (4) as it is and (5) with the picture sharpened, against CAS worked on (4)'s
/// picture: the history stays soft. Output: taa-test-output.txt; then the editor exits.
/// </summary>
public static class TaaShaderTest
{
    private const int Size = 64;
    private const int Super = 8;
    private const int Frames = 300;

    private static readonly StringBuilder Output = new StringBuilder();
    private static Material _material;
    private static GameObject _cameraObject;
    private static Camera _cam;
    private static RenderTexture _target, _big;
    private static TaaTestEffect _effect;
    private static float[] _truth, _plain, _taa, _before, _greyTaa;
    private static Material _quadMaterial;
    private static GameObject _quad;
    private static readonly Vector3 QuadHome = new Vector3(0.6f, 0.3f, 10f);

    // AMD's default lobe (its sharpness 0) and its strongest (1).
    private const float DefaultPeak = -0.125f, StrongestPeak = -0.2f;
    private static int _phase, _frame, _startFrame;
    private static float _pixel;

    // Every case is drawn three times (2026-12-13): PPv1's reads as before 0.1.3 (no suffix: the old checks, and today's
    // numbers must equal the baseline's), the solver's filters ("-filters"), and SMAA before the filtered solver ("-smaa",
    // the default "SMAA + Temporal"). The grey still and the sharpening are drawn in the first only.
    private static readonly string[] ConfigNames = { "", "-filters", "-smaa" };
    private static readonly bool[] ConfigFilters = { false, true, true };
    private static readonly bool[] ConfigSmaa = { false, false, true };
    private static int _config;
    internal static Texture2D SmaaArea, SmaaSearch;

    /// <summary>The mod's TaaEffect.Filters as the shader reads them: the history by Catmull-Rom.</summary>
    internal static readonly Vector4 FiltersOn = new Vector4(1f, 0f, 0f, 0f);

    private static string Suffix { get { return ConfigNames[_config]; } }

    public static void Run()
    {
        try
        {
            PlayerSettings.colorSpace = ColorSpace.Linear;

            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/RealLight/Taa.shader");
            Output.AppendLine("shader " + (shader != null ? shader.name + " supported=" + shader.isSupported + " passes=" + new Material(shader).passCount : "MISSING"));
            Output.AppendLine("engine motionVectors=" + SystemInfo.supportsMotionVectors + " targets=" + SystemInfo.supportedRenderTargetCount);
            _material = new Material(shader);
            TaaSynthetic.LoadSmaaTextures(Output, out SmaaArea, out SmaaSearch);
            Output.AppendLine(SharpenCheck(DefaultPeak));
            Output.AppendLine(SharpenCheck(StrongestPeak));

            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            _quad = quad;
            _quadMaterial = new Material(Shader.Find("Unlit/Color")) { color = Color.white };
            quad.GetComponent<Renderer>().sharedMaterial = _quadMaterial;
            quad.transform.position = QuadHome;
            quad.transform.rotation = Quaternion.Euler(0f, 0f, 27f);
            quad.transform.localScale = new Vector3(6f, 6f, 1f);

            // A black backdrop just behind it, drawn into the depth texture (Unlit/Color has no shadow
            // caster pass, so the quad is not): the camera's own motion (phase 6) reads its distance there.
            var backdrop = GameObject.CreatePrimitive(PrimitiveType.Quad);
            backdrop.GetComponent<Renderer>().sharedMaterial = new Material(Shader.Find("Legacy Shaders/Diffuse")) { color = Color.black };
            backdrop.transform.position = new Vector3(0f, 0f, 10.05f);
            backdrop.transform.localScale = new Vector3(40f, 40f, 1f);

            _cameraObject = new GameObject("test camera");
            _cam = _cameraObject.AddComponent<Camera>();
            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = Color.black;
            _cam.fieldOfView = 30f;
            _cam.nearClipPlane = 1f;
            _cam.farClipPlane = 100f;
            _cam.allowHDR = true;
            _cam.renderingPath = RenderingPath.DeferredLighting;
            _cam.enabled = false;

            _target = new RenderTexture(Size, Size, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            _big = new RenderTexture(Size * Super, Size * Super, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            _pixel = 2f * 10f * Mathf.Tan(0.5f * 30f * Mathf.Deg2Rad) / Size; // a pixel's width at the quad, world units

            _cameraObject.transform.position = Vector3.zero;
            _truth = Supersampled(_cam, _big);
            _plain = Render(_cam, _target);
            Begin(0f);
            _startFrame = Time.frameCount;
            EditorApplication.update += Tick;
        }
        catch (Exception e)
        {
            Finish("EXCEPTION " + e);
        }
    }

    private static void Begin(float noMotion, float sharpenPeak = 0f)
    {
        if (_effect != null)
            UnityEngine.Object.DestroyImmediate(_effect);
        _effect = _cameraObject.AddComponent<TaaTestEffect>();
        _effect.Material = _material;
        _effect.NoMotion = noMotion;
        _effect.SharpenPeak = sharpenPeak;
        _effect.Filters = ConfigFilters[_config] ? FiltersOn : Vector4.zero;
        _effect.Smaa = ConfigSmaa[_config];
        _frame = 0;
    }

    /// <summary>One frame of the phase at hand per editor update.</summary>
    private static void Tick()
    {
        try
        {
            if (_phase == 10)
            {
                // The same, fast: 2.3 px a frame over the last 12 frames (a car crossing the view; most of its edge pixels'
                // history now lies outside their neighbourhood and is thrown away).
                _quad.transform.localScale = new Vector3(2f, 2f, 1f);
                _quad.transform.position = QuadHome + new Vector3(2.3f * _pixel * Math.Max(_frame - Frames, -12), 0f, 0f);
                _effect.Motion = Vector2.zero;
            }
            else if (_phase == 9)
            {
                // The object moves, the camera stands still and the motion vectors say nothing moved: the game's cars,
                // citizens and trains (drawn by Graphics.DrawMesh, no motion vectors of their own). A smaller quad (24 px) at
                // rest until the last 60 frames, then 0.37 px a frame right: both its sides stay inside the picture.
                _quad.transform.localScale = new Vector3(2f, 2f, 1f);
                _quad.transform.position = QuadHome + new Vector3(0.37f * _pixel * Math.Max(_frame - Frames, -60), 0f, 0f);
                _effect.Motion = Vector2.zero;
            }
            else if (_phase == 7 || _phase == 8)
            {
                // The camera a quarter pixel further UP each frame (the vertical's sign): (7) its own
                // motion, Unity's vectors stale; (8) the history left where it was.
                _cameraObject.transform.position = new Vector3(0f, 0.25f * _pixel * (_frame - Frames), 0f);
                _effect.Motion = new Vector2(-0.002f, -0.33f);
            }
            else if (_phase == 2 || _phase == 3 || _phase == 6)
            {
                // The camera a quarter pixel further right each frame: the scene moves left on the
                // screen by a quarter pixel (in uv: -0.25 / Size). (6): the camera's own motion, Unity's
                // vectors stale as under Dynamic Resolution / Lumina (a third of the picture, as probed).
                _cameraObject.transform.position = new Vector3(0.25f * _pixel * (_frame - Frames), 0f, 0f);
                _effect.Motion = _phase == 6 ? new Vector2(-0.002f, -0.33f) : new Vector2(_frame == 0 ? 0f : -0.25f / Size, 0f);
            }

            if (_frame == Frames - 8)
                _before = Render(_cam, _target);
            else
                _taa = Render(_cam, _target);

            if (++_frame < Frames)
                return;

            if (_phase == 0)
            {
                Output.AppendLine(Compare("still" + Suffix, _truth, _plain, _taa));
                Output.AppendLine("still" + Suffix + " settled " + S(MaxDiff(_before, _taa)));
                Output.AppendLine("frames " + (Time.frameCount - _startFrame) + " editor frames for " + Frames + " drawn");
                Begin(1f);
                _phase = 1;
            }
            else if (_phase == 4)
            {
                // The still view in mid greys (CAS sharpens little against black or white), then (5)
                // the same frames with the picture sharpened.
                _greyTaa = _taa;
                Begin(0f, DefaultPeak);
                _phase = 5;
            }
            else if (_phase == 5)
            {
                // CAS on (4)'s picture: the history as (4)'s (never sharpened), so the last frame alike.
                float[] want = CasGrey(_greyTaa, Size, Size, DefaultPeak);
                if (_config == 0)
                    Output.AppendLine("sharpened-still diff " + S(MaxDiff(want, _taa)) + " from-unsharpened " + S(MaxDiff(_greyTaa, _taa)));

                // What players see (the grey still, CAS at its default lobe), against the grey scene supersampled.
                float[] sharp = _taa;
                UnityEngine.Object.DestroyImmediate(_effect);
                _effect = null;
                // Normalised by the truth's two greys (0 the background, 1 the quad) so the edge pixels are counted as above.
                float[] greyTruth = Supersampled(_cam, _big), greyPlain = Render(_cam, _target);
                float lo = float.MaxValue, hi = float.MinValue;
                foreach (float v in greyTruth) { lo = Math.Min(lo, v); hi = Math.Max(hi, v); }
                Func<float[], float[]> unit = a => { var r = new float[a.Length]; for (int i = 0; i < a.Length; i++) r[i] = (a[i] - lo) / (hi - lo); return r; };
                Output.AppendLine(Compare("grey-sharp" + Suffix, unit(greyTruth), unit(greyPlain), unit(sharp)));
                NextConfig();
            }
            else if (_phase == 1)
            {
                Output.AppendLine(Compare("nomotion" + Suffix, _truth, _plain, _taa));
                Begin(0f);
                _phase = 2;
            }
            else
            {
                // Panning: with the motion vectors (2), then the history left where it was (3).
                UnityEngine.Object.DestroyImmediate(_effect);
                _effect = null;
                float[] truth = Supersampled(_cam, _big);
                float[] plain = Render(_cam, _target);
                if (_phase == 2)
                {
                    Output.AppendLine(Compare("panning" + Suffix, truth, plain, _taa));
                    Output.AppendLine("panning" + Suffix + " worst " + Worst(truth, plain, _taa));
                    Begin(1f);
                    _phase = 3;
                }
                else if (_phase == 3)
                {
                    Output.AppendLine(Compare("panning-unfollowed" + Suffix, truth, plain, _taa));
                    Begin(0f);
                    _effect.Own = true;
                    _phase = 6;
                }
                else if (_phase == 6)
                {
                    Output.AppendLine(Compare("panning-own" + Suffix, truth, plain, _taa));
                    Begin(0f);
                    _effect.Own = true;
                    _phase = 7;
                }
                else if (_phase == 7)
                {
                    Output.AppendLine(Compare("rising-own" + Suffix, truth, plain, _taa));
                    Begin(1f);
                    _phase = 8;
                }
                else if (_phase == 8)
                {
                    Output.AppendLine(Compare("rising-unfollowed" + Suffix, truth, plain, _taa));
                    _cameraObject.transform.position = Vector3.zero;
                    Begin(0f);
                    _phase = 9;
                }
                else if (_phase == 9)
                {
                    Output.AppendLine(Compare("object" + Suffix, truth, plain, _taa));
                    Output.AppendLine("object" + Suffix + " worst " + Worst(truth, plain, _taa));
                    Begin(0f);
                    _phase = 10;
                }
                else
                {
                    Output.AppendLine(Compare("object-fast" + Suffix, truth, plain, _taa));
                    Output.AppendLine("object-fast" + Suffix + " worst " + Worst(truth, plain, _taa));
                    _quad.transform.position = QuadHome;
                    _quad.transform.localScale = new Vector3(6f, 6f, 1f);
                    _cameraObject.transform.position = Vector3.zero;
                    _cam.backgroundColor = new Color(0.25f, 0.25f, 0.25f);
                    _quadMaterial.color = new Color(0.7f, 0.7f, 0.7f);
                    Begin(0f);
                    _phase = 4;
                }
            }
        }
        catch (Exception e)
        {
            Finish("EXCEPTION " + e);
        }
    }

    /// <summary>The next configuration from the first case, or (after the last) the synthetic checks and the end.</summary>
    private static void NextConfig()
    {
        _cameraObject.transform.position = Vector3.zero;
        _cam.backgroundColor = Color.black;
        _quadMaterial.color = Color.white;
        if (++_config < ConfigNames.Length)
        {
            Begin(0f);
            _phase = 0;
            return;
        }

        UnityEngine.Object.DestroyImmediate(_effect);
        _effect = null;
        TaaSynthetic.Run(Output, _material, _cam, _target);
        Finish("done");
    }

    private static void Finish(string last)
    {
        EditorApplication.update -= Tick;
        Output.AppendLine(last);
        File.WriteAllText(Path.Combine(Directory.GetCurrentDirectory(), "taa-test-output.txt"), Output.ToString());
        EditorApplication.Exit(0);
    }

    /// <summary>Where the TAA is furthest off away from the edge (x y truth plain taa), and a row of truth / taa through it.</summary>
    private static string Worst(float[] truth, float[] plain, float[] taa)
    {
        int at = 0;
        float worst = -1f;
        for (int i = 0; i < truth.Length; i++)
        {
            float d = Math.Abs(taa[i] - truth[i]);
            if (d > worst) { worst = d; at = i; }
        }

        int x = at % Size, y = at / Size;
        var row = new StringBuilder();
        for (int i = Math.Max(0, x - 8); i < Math.Min(Size, x + 9); i++)
            row.Append(" " + truth[y * Size + i].ToString("F2", CultureInfo.InvariantCulture) + "/" + taa[y * Size + i].ToString("F2", CultureInfo.InvariantCulture));
        int bad = 0;
        for (int i = 0; i < truth.Length; i++)
            if (Math.Abs(taa[i] - truth[i]) > 0.5f) bad++;
        return x + " " + y + " " + S(truth[at]) + " " + S(plain[at]) + " " + S(taa[at]) + " off-by-half " + bad + " row" + row;
    }

    /// <summary>Edge pixels (true coverage between 2% and 98%): the mean error of the aliased frame and of TAA's; the others' worst.</summary>
    private static string Compare(string name, float[] truth, float[] plain, float[] taa)
    {
        double plainEdge = 0, taaEdge = 0, interior = 0;
        int edges = 0;
        for (int i = 0; i < truth.Length; i++)
        {
            if (truth[i] > 0.02f && truth[i] < 0.98f)
            {
                edges++;
                plainEdge += Math.Abs(plain[i] - truth[i]);
                taaEdge += Math.Abs(taa[i] - truth[i]);
            }
            else
            {
                interior = Math.Max(interior, Math.Abs(taa[i] - truth[i]));
            }
        }

        return name + " edges " + edges + " plain " + S((float)(plainEdge / Math.Max(1, edges))) + " taa " + S((float)(taaEdge / Math.Max(1, edges))) +
               " interior " + S((float)interior);
    }

    /// <summary>
    /// Pass 2 on a 48 x 40 picture -- a ramp, a hard edge, noise, a block over 1 (an HDR value CAS
    /// leaves alone) and alpha noise -- against CAS's formula worked here: the worst difference
    /// (float targets), how many pixels it changed, alpha's worst change, the values over 1 kept, and
    /// the result's range where the input lay within 0..1.
    /// </summary>
    private static string SharpenCheck(float peak)
    {
        const int w = 48, h = 40;
        var input = new Color[w * h];
        var random = new System.Random(11);
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            float ramp = x / (float)(w - 1);
            float edge = x > 30 ? 0.85f : 0.1f;
            float n = (float)random.NextDouble();
            Color c = y < 13 ? new Color(ramp, ramp * 0.8f, 1f - ramp)
                    : y < 26 ? new Color(edge, edge * 0.6f + 0.2f * n, edge * 0.3f)
                    : new Color(n, (float)random.NextDouble(), (float)random.NextDouble());
            if (x >= 40 && y >= 30)
                c = new Color(1.3f, 1.6f, 1.2f);
            // The sky round a low sun: red over 1, green under it (CAS sharpens, red must not be clipped).
            if (x >= 40 && y >= 13 && y < 20)
                c = new Color(1.35f, 0.95f, 0.6f);
            c.a = (float)random.NextDouble();
            input[y * w + x] = c;
        }

        var source = new Texture2D(w, h, TextureFormat.RGBAFloat, false, true) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        source.SetPixels(input);
        source.Apply();
        var target = new RenderTexture(w, h, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
        _material.SetFloat("_RLSharpenPeak", peak);
        Graphics.Blit(source, target, _material, 2);
        RenderTexture.active = target;
        var read = new Texture2D(w, h, TextureFormat.RGBAFloat, false, true);
        read.ReadPixels(new Rect(0, 0, w, h), 0, 0);
        RenderTexture.active = null;
        Color[] got = read.GetPixels();

        double worst = 0, alpha = 0, low = 1, high = 0;
        int changed = 0, over = 0, overKept = 0, red = 0, redKept = 0;
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int i = y * w + x;
            Color want = Cas(input, w, h, x, y, peak);
            worst = Math.Max(worst, Math.Max(Math.Abs(got[i].r - want.r), Math.Max(Math.Abs(got[i].g - want.g), Math.Abs(got[i].b - want.b))));
            alpha = Math.Max(alpha, Math.Abs(got[i].a - input[i].a));
            if (Math.Abs(got[i].g - input[i].g) > 1e-4f)
                changed++;
            if (input[i].g > 1f)
            {
                over++;
                if (got[i] == input[i])
                    overKept++;
            }
            else if (input[i].r > 1f)
            {
                // Inside the block (its cross all the same colour) red comes back as it went in.
                bool inside = x > 40 && x < w - 1 && y > 13 && y < 19;
                if (inside)
                {
                    red++;
                    if (Math.Abs(got[i].r - input[i].r) < 1e-4f)
                        redKept++;
                }
            }
            else if (input[i].maxColorComponent <= 1f)
            {
                low = Math.Min(low, Math.Min(got[i].r, Math.Min(got[i].g, got[i].b)));
                high = Math.Max(high, got[i].maxColorComponent);
            }
        }

        UnityEngine.Object.DestroyImmediate(source);
        UnityEngine.Object.DestroyImmediate(read);
        target.Release();
        return "sharpen peak " + S(peak) + " diff " + S((float)worst) + " changed " + changed + " of " + (w * h) + " alpha " + S((float)alpha) +
               " overkept " + overKept + " of " + over + " range " + S((float)low) + " " + S((float)high) + " redkept " + redKept + " of " + red;
    }

    /// <summary>AMD's CasFilter, sharpen only, as RealLight/Taa's pass 2 ports it (the edges clamped; nothing changed where its amount is 0).</summary>
    private static Color Cas(Color[] p, int w, int h, int x, int y, float peak)
    {
        Color e = p[y * w + x];
        Color b = p[Math.Max(y - 1, 0) * w + x], hh = p[Math.Min(y + 1, h - 1) * w + x];
        Color d = p[y * w + Math.Max(x - 1, 0)], f = p[y * w + Math.Min(x + 1, w - 1)];
        float mn = Math.Min(Math.Min(Math.Min(d.g, e.g), f.g), Math.Min(b.g, hh.g));
        float mx = Math.Max(Math.Max(Math.Max(d.g, e.g), f.g), Math.Max(b.g, hh.g));
        float amp = (float)Math.Sqrt(Mathf.Clamp01(Math.Min(mn, 1f - mx) / Math.Max(mx, 1e-6f)));
        if (amp <= 0f)
            return e;
        float wt = amp * peak, norm = 1f / (1f + 4f * wt);
        return new Color(Hold(((b.r + d.r + f.r + hh.r) * wt + e.r) * norm, e.r),
                         Hold(((b.g + d.g + f.g + hh.g) * wt + e.g) * norm, e.g),
                         Hold(((b.b + d.b + f.b + hh.b) * wt + e.b) * norm, e.b), e.a);
    }

    /// <summary>A sharpened channel held to 0..max(1, its own value): within 0..1 the clamp it always was.</summary>
    private static float Hold(float v, float own)
    {
        return Mathf.Clamp(v, 0f, Math.Max(own, 1f));
    }

    /// <summary>The same on a grey picture (one channel).</summary>
    private static float[] CasGrey(float[] g, int w, int h, float peak)
    {
        var p = new Color[g.Length];
        for (int i = 0; i < g.Length; i++)
            p[i] = new Color(g[i], g[i], g[i], 1f);
        var result = new float[g.Length];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
            result[y * w + x] = Cas(p, w, h, x, y, peak).g;
        return result;
    }

    private static float[] Render(Camera cam, RenderTexture target)
    {
        cam.targetTexture = target;
        cam.Render();
        return Read(target, target.width, target.height);
    }

    private static float[] Supersampled(Camera cam, RenderTexture big)
    {
        float[] full = Render(cam, big);
        var small = new float[Size * Size];
        int n = Size * Super;
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
            small[(y / Super) * Size + x / Super] += full[y * n + x] / (Super * Super);
        return small;
    }

    private static float[] Read(RenderTexture rt, int w, int h)
    {
        RenderTexture.active = rt;
        var texture = new Texture2D(w, h, TextureFormat.RGBAFloat, false, true);
        texture.ReadPixels(new Rect(0, 0, w, h), 0, 0);
        RenderTexture.active = null;
        Color[] c = texture.GetPixels();
        UnityEngine.Object.DestroyImmediate(texture);
        var v = new float[c.Length];
        for (int i = 0; i < c.Length; i++)
            v[i] = c[i].g;
        return v;
    }

    private static float[] Flip(float[] a)
    {
        var f = new float[a.Length];
        for (int y = 0; y < Size; y++)
        for (int x = 0; x < Size; x++)
            f[y * Size + x] = a[(Size - 1 - y) * Size + x];
        return f;
    }

    private static float MeanDiff(float[] a, float[] b)
    {
        double s = 0;
        for (int i = 0; i < a.Length; i++)
            s += Math.Abs(a[i] - b[i]);
        return (float)(s / a.Length);
    }

    private static float Mean(float[] a)
    {
        double s = 0;
        foreach (float v in a)
            s += v;
        return (float)(s / a.Length);
    }

    private static float MaxDiff(float[] a, float[] b)
    {
        float worst = 0f;
        for (int i = 0; i < a.Length; i++)
            worst = Math.Max(worst, Math.Abs(a[i] - b[i]));
        return worst;
    }

    private static string S(float v)
    {
        return v.ToString("R", CultureInfo.InvariantCulture);
    }
}

/// <summary>The mod's TaaEffect for the editor (where camera messages need ExecuteInEditMode): the same steps, Render It!'s settings.</summary>
[ExecuteInEditMode]
public sealed class TaaTestEffect : MonoBehaviour
{
    public Material Material;

    /// <summary>The camera's own motion (the mod's TemporalAA.OwnMotion), Unity's vectors ignored.</summary>
    public bool Own;
    private Matrix4x4 _lastView;
    private Vector2 _lastProj;
    private bool _lastValid;

    /// <summary>1: the motion vectors left out (the diagnosis' case).</summary>
    public float NoMotion;

    /// <summary>
    /// The camera's motion vectors as the game's frames have them (uv now - uv the frame before):
    /// the editor in batch mode never moves its frame on, so Unity's own see no previous frame.
    /// </summary>
    public Vector2 Motion;

    /// <summary>CAS's lobe for the picture (pass 2), as the mod's TaaEffect; 0: not sharpened.</summary>
    public float SharpenPeak;

    /// <summary>The solver's filters (_RLTaaFilters) and SMAA before it, as the mod's TaaEffect.</summary>
    public Vector4 Filters;
    public bool Smaa;
    private Texture2D _motion;

    /// <summary>The motion vectors drawn by somebody else (a moving thing's own: FsrTest), in place of Motion.</summary>
    public Texture MotionTexture;

    /// <summary>Called with the frame, the solved picture and the history to keep, before they are used (FsrTest's car mask).</summary>
    public System.Action<RenderTexture, RenderTexture, RenderTexture> Solved;
    private Vector2 _motionIn = new Vector2(float.NaN, float.NaN);

    private readonly RenderBuffer[] _targets = new RenderBuffer[2];
    private Camera _camera;
    private RenderTexture _history;
    private int _sample;
    private bool _jittered;

    private void OnPreCull()
    {
        if (_camera == null)
            _camera = GetComponent<Camera>();
        _camera.depthTextureMode |= DepthTextureMode.Depth | DepthTextureMode.MotionVectors;

        Vector2 jitter = new Vector2(Halton(_sample & 1023, 2), Halton(_sample & 1023, 3));
        if (++_sample >= 8)
            _sample = 0;

        _camera.nonJitteredProjectionMatrix = _camera.projectionMatrix;

        // The mod's TemporalAA.OwnMotion (there: on while the camera is disabled; here, where the test's
        // camera is always disabled, by the phase).
        Transform t = _camera.transform;
        Matrix4x4 view = Matrix4x4.TRS(t.position, t.rotation, Vector3.one).inverse;
        var proj = new Vector2(_camera.projectionMatrix.m00, _camera.projectionMatrix.m11);
        if (Own && _lastValid)
        {
            Material.SetMatrix("_RLTaaReproject", _lastView * view.inverse);
            Material.SetVector("_RLTaaOwn", new Vector4(1f, proj.x, proj.y, 0f));
            Material.SetVector("_RLTaaOwnPrev", new Vector4(_lastProj.x, _lastProj.y, 0f, 0f));
        }
        else
        {
            Material.SetVector("_RLTaaOwn", Vector4.zero);
        }

        _lastView = view;
        _lastProj = proj;
        _lastValid = true;
        _camera.projectionMatrix = Perspective(_camera, jitter);
        _camera.useJitteredProjectionMatrixForTransparentRendering = false;
        _jittered = true;

        jitter.x /= _camera.pixelWidth;
        jitter.y /= _camera.pixelHeight;
        Material.SetVector("_Jitter", jitter);
    }

    private void OnPostRender()
    {
        if (_jittered)
        {
            _camera.ResetProjectionMatrix();
            _jittered = false;
        }
    }

    private void OnRenderImage(RenderTexture source, RenderTexture destination)
    {
        if (_motion == null || _motion.width != source.width || Motion != _motionIn)
        {
            if (_motion == null || _motion.width != source.width)
                _motion = new Texture2D(source.width, source.height, TextureFormat.RGBAHalf, false, true) { filterMode = FilterMode.Point };
            var fill = new Color[source.width * source.height];
            for (int i = 0; i < fill.Length; i++)
                fill[i] = new Color(Motion.x, Motion.y, 0f, 0f);
            _motion.SetPixels(fill);
            _motion.Apply();
            _motionIn = Motion;
        }

        Shader.SetGlobalTexture("_CameraMotionVectorsTexture", MotionTexture != null ? MotionTexture : _motion);

        RenderTexture smoothed = Smaa ? TaaSynthetic.SmaaFrame(Material, source, TaaShaderTest.SmaaArea, TaaShaderTest.SmaaSearch) : null;
        RenderTexture frame = smoothed != null ? smoothed : source;
        Material.SetVector("_RLTaaFilters", Filters);

        if (_history == null || _history.width != source.width || _history.height != source.height)
        {
            if (_history != null)
                RenderTexture.ReleaseTemporary(_history);
            _history = RenderTexture.GetTemporary(source.width, source.height, 0, source.format);
            Graphics.Blit(frame, _history, Material, 1);
        }

        Material.SetVector("_SharpenParameters", new Vector4(0f, 0f, 0f, 0f));
        Material.SetVector("_FinalBlendParameters", new Vector4(0.98999995f, 0.98999995f, 6000f, NoMotion));
        Material.SetTexture("_MainTex", frame);
        Material.SetTexture("_HistoryTex", _history);

        bool sharpen = SharpenPeak < 0f;
        RenderTexture next = RenderTexture.GetTemporary(source.width, source.height, 0, source.format);
        RenderTexture output = destination != null && !sharpen ? destination : RenderTexture.GetTemporary(source.width, source.height, 0, source.format);
        _targets[0] = output.colorBuffer;
        _targets[1] = next.colorBuffer;
        Graphics.SetRenderTarget(_targets, source.depthBuffer);
        GL.PushMatrix();
        GL.LoadOrtho();
        Material.SetPass(0);
        GL.Begin(GL.TRIANGLE_STRIP);
        GL.TexCoord2(0f, 0f); GL.Vertex3(0f, 0f, 0.1f);
        GL.TexCoord2(1f, 0f); GL.Vertex3(1f, 0f, 0.1f);
        GL.TexCoord2(0f, 1f); GL.Vertex3(0f, 1f, 0.1f);
        GL.TexCoord2(1f, 1f); GL.Vertex3(1f, 1f, 0.1f);
        GL.End();
        GL.PopMatrix();
        if (Solved != null)
            Solved(frame, output, next);

        if (sharpen)
        {
            Material.SetFloat("_RLSharpenPeak", SharpenPeak);
            Graphics.Blit(output, destination, Material, 2);
            RenderTexture.ReleaseTemporary(output);
        }
        else if (destination == null)
        {
            Graphics.Blit(output, (RenderTexture)null);
            RenderTexture.ReleaseTemporary(output);
        }

        RenderTexture.ReleaseTemporary(_history);
        _history = next;
        if (smoothed != null)
            RenderTexture.ReleaseTemporary(smoothed);
    }

    private void OnDisable()
    {
        if (_jittered && _camera != null)
            _camera.ResetProjectionMatrix();
        _jittered = false;
        if (_history != null)
            RenderTexture.ReleaseTemporary(_history);
        _history = null;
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

    private static Matrix4x4 Perspective(Camera camera, Vector2 offset)
    {
        float vertical = Mathf.Tan(0.5f * Mathf.Deg2Rad * camera.fieldOfView);
        float horizontal = vertical * camera.aspect;
        float near = camera.nearClipPlane, far = camera.farClipPlane;
        offset.x *= horizontal / (0.5f * camera.pixelWidth);
        offset.y *= vertical / (0.5f * camera.pixelHeight);
        float left = (offset.x - horizontal) * near, right = (offset.x + horizontal) * near;
        float top = (offset.y + vertical) * near, bottom = (offset.y - vertical) * near;
        var m = new Matrix4x4();
        m[0, 0] = 2f * near / (right - left);
        m[0, 2] = (right + left) / (right - left);
        m[1, 1] = 2f * near / (top - bottom);
        m[1, 2] = (top + bottom) / (top - bottom);
        m[2, 2] = -(far + near) / (far - near);
        m[2, 3] = -(2f * far * near) / (far - near);
        m[3, 2] = -1f;
        return m;
    }
}
