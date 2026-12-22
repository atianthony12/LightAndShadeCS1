using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// FSR 3.1 (RealLight/Lighting/Fsr.cs) against the mod's own anti-aliasing and against supersampling, in numbers
/// (tools/fsr/run.sh). The scene is TaaShaderTest's -- a white shape on black, judged on a 64 x 64 crop against the same view
/// drawn 8 x 8 supersampled -- but drawn at a true display size: FSR judges motion in 4K pixels, so a 64 px picture would be a
/// storm to it. A pixel at the shape is as wide as in TaaShaderTest, so its cases are the same cases.
/// FSRT_SOLVERS, FSRT_CASES: comma lists (all by default). FSRT_SIZE: the display, 1920x1080 by default.
/// </summary>
public static class FsrTest
{
    private const int Crop = 64, Super = 8;
    private static int _frames = 300;
    private static int _w = 1920, _h = 1080;
    private static float _pixel;
    private static readonly StringBuilder Out = new StringBuilder();
    private static Material _taa, _shapeMaterial;
    private static GameObject _shape, _backdrop, _camObject, _truthObject;
    private static readonly List<GameObject> Wires = new List<GameObject>();
    private static Camera _cam, _truthCam;
    private static readonly Vector3 Home = new Vector3(0.6f, 0.3f, 10f);

    /// <summary>One way to make the picture. Scale: the render over the display.</summary>
    private sealed class Solver
    {
        public string Name;
        public float Scale = 1f;
        public bool Taa, Smaa, Fsr, Hdr, Mask;

        /// <summary>The mod's own TaaEffect and the bundle it ships, as the game would run them; Vectors: the motion vectors a camera
        /// that draws itself gets, not the camera's own motion (a camera another mod renders).</summary>
        public bool Mod, Vectors;

        /// <summary>FSR's composition mask, the same everywhere: the kept history held nearer to the frame, no thin locks.</summary>
        public float Narrow;

        /// <summary>The sliders' numbers: a new frame's weight, the history's floor in motion.</summary>
        public float NewFrame = 1f, Floor = 0.15f;

        /// <summary>The mod's three sliders, as the panel gives them (its own effect only).</summary>
        public double Strength = 0.5, Motion = 0.5, Trails;

        /// <summary>The car's own motion in the vectors, as if the mod drew it there (the game draws none).</summary>
        public bool Own;

        /// <summary>The car marked only where it is now: what a vehicle shader could write for nothing.</summary>
        public bool Mark;

        /// <summary>The car told to the mod as the game's vehicles are (VehicleMotion); two renders a frame.</summary>
        public bool Cars, Twice;
    }

    private static readonly Solver[] Solvers =
    {
        new Solver { Name = "aliased" },
        new Solver { Name = "temporal", Taa = true },
        new Solver { Name = "smaa+t", Taa = true, Smaa = true },
        new Solver { Name = "fsr", Fsr = true },
        new Solver { Name = "fsr-hdr", Fsr = true, Hdr = true },
        new Solver { Name = "fsr+mask", Fsr = true, Mask = true },
        new Solver { Name = "smaa+fsr", Fsr = true, Smaa = true },
        new Solver { Name = "smaa+fsr+mask", Fsr = true, Smaa = true, Mask = true },
        new Solver { Name = "smaa", Smaa = true },
        new Solver { Name = "smaa+t+mark", Taa = true, Smaa = true, Mark = true },
        new Solver { Name = "fsr+mark", Fsr = true, Mark = true },
        new Solver { Name = "smaa+fsr+mark", Fsr = true, Smaa = true, Mark = true },
        new Solver { Name = "temporal+own", Taa = true, Own = true },
        new Solver { Name = "smaa+t+own", Taa = true, Smaa = true, Own = true },
        new Solver { Name = "fsr+own", Fsr = true, Own = true },
        new Solver { Name = "smaa+fsr+own", Fsr = true, Smaa = true, Own = true },
        new Solver { Name = "fsr-1.5x+own", Fsr = true, Own = true, Scale = 1f / 1.5f },
        new Solver { Name = "smaa+fsr+n10", Fsr = true, Smaa = true, Narrow = 0.1f },
        new Solver { Name = "smaa+fsr+n30", Fsr = true, Smaa = true, Narrow = 0.3f },
        new Solver { Name = "smaa+fsr+n100", Fsr = true, Smaa = true, Narrow = 1f },
        new Solver { Name = "w12", Fsr = true, Smaa = true, NewFrame = 0.125f },
        new Solver { Name = "w25", Fsr = true, Smaa = true, NewFrame = 0.25f },
        new Solver { Name = "w50", Fsr = true, Smaa = true, NewFrame = 0.5f },
        new Solver { Name = "w200", Fsr = true, Smaa = true, NewFrame = 2f },
        new Solver { Name = "w400", Fsr = true, Smaa = true, NewFrame = 4f },
        new Solver { Name = "w800", Fsr = true, Smaa = true, NewFrame = 8f },
        new Solver { Name = "f100", Fsr = true, Smaa = true, Floor = 1f },
        new Solver { Name = "f58", Fsr = true, Smaa = true, Floor = 0.58f },
        new Solver { Name = "f30", Fsr = true, Smaa = true, Floor = 0.3f },
        new Solver { Name = "f7", Fsr = true, Smaa = true, Floor = 0.07f },
        new Solver { Name = "smaa+fsr-1.5x", Fsr = true, Smaa = true, Scale = 1f / 1.5f },
        new Solver { Name = "fsr-1.5x", Fsr = true, Scale = 1f / 1.5f },
        new Solver { Name = "mod-fsr", Mod = true, Fsr = true, Smaa = true },
        new Solver { Name = "mod-fsr-vectors", Mod = true, Fsr = true, Smaa = true, Vectors = true },
        new Solver { Name = "mod-fsr-cars", Mod = true, Fsr = true, Smaa = true, Cars = true },
        new Solver { Name = "mod-fsr-cars-twice", Mod = true, Fsr = true, Smaa = true, Cars = true, Twice = true },
        new Solver { Name = "mod-s0", Mod = true, Fsr = true, Smaa = true, Strength = 0 },
        new Solver { Name = "mod-s100", Mod = true, Fsr = true, Smaa = true, Strength = 1 },
        new Solver { Name = "mod-m0", Mod = true, Fsr = true, Smaa = true, Motion = 0 },
        new Solver { Name = "mod-m100", Mod = true, Fsr = true, Smaa = true, Motion = 1 },
        new Solver { Name = "mod-t50", Mod = true, Fsr = true, Smaa = true, Trails = 0.5 },
        new Solver { Name = "mod-t100", Mod = true, Fsr = true, Smaa = true, Trails = 1 },
        new Solver { Name = "mod-crisp", Mod = true, Fsr = true, Smaa = true, Strength = 0, Motion = 1, Trails = 1 },
        new Solver { Name = "mod-calm", Mod = true, Fsr = true, Smaa = true, Strength = 1, Motion = 0 },
        new Solver { Name = "mod-smaa+t", Mod = true, Smaa = true },
        new Solver { Name = "dr75+smaa+t", Taa = true, Smaa = true, Scale = 0.75f },
        new Solver { Name = "dr200", Scale = 2f },
        new Solver { Name = "dr200+smaa+t", Taa = true, Smaa = true, Scale = 2f },
    };

    private static readonly string[] Cases =
        { "still", "pan-slow", "pan-fast", "wires-still", "wires-pan", "car-slow", "car-fast", "car-slow-far", "wrong-vectors", "noise-full", "noise-soft", "nonfinite", "car-jump", "car-still", "car-turn", "car-pan", "flash", "pan-up", "bright" };

    public static void Run()
    {
        try
        {
            PlayerSettings.colorSpace = ColorSpace.Linear;
            RealLight.Lighting.Fsr.Portable |= Environment.GetEnvironmentVariable("FSRT_PORTABLE") == "1";
            Out.AppendLine("device " + SystemInfo.graphicsDeviceVersion + (RealLight.Lighting.Fsr.Portable ? ", the Mac and Linux passes" : ""));
            string size = Environment.GetEnvironmentVariable("FSRT_SIZE");
            if (!string.IsNullOrEmpty(size))
            {
                _w = int.Parse(size.Split('x')[0]);
                _h = int.Parse(size.Split('x')[1]);
            }

            string sign = Environment.GetEnvironmentVariable("FSRT_SIGN");
            if (!string.IsNullOrEmpty(sign))
                FsrTestEffect.Sign = new Vector2(int.Parse(sign.Split(',')[0]), int.Parse(sign.Split(',')[1]));
            string frames = Environment.GetEnvironmentVariable("FSRT_FRAMES");
            if (!string.IsNullOrEmpty(frames))
                _frames = int.Parse(frames);
            _taa = new Material(AssetDatabase.LoadAssetAtPath<Shader>("Assets/RealLight/Taa.shader"));
            TaaSynthetic.LoadSmaaTextures(Out, out TaaShaderTest.SmaaArea, out TaaShaderTest.SmaaSearch);
            Scene();
            if (Environment.GetEnvironmentVariable("FSRT_COST") == "1")
            {
                Cost(1920, 1080, 1920, 1080);
                Cost(1280, 720, 1920, 1080);
                Cost(3840, 2160, 3840, 2160);
                Cost(2560, 1440, 3840, 2160);
                Out.AppendLine("done");
                File.WriteAllText("fsr-test-output.txt", Out.ToString());
                EditorApplication.Exit(0);
                return;
            }

            if (Environment.GetEnvironmentVariable("FSRT_MOD") == "cars")
            {
                Motions();
                Out.AppendLine("done");
                File.WriteAllText("fsr-test-output.txt", Out.ToString());
                EditorApplication.Exit(0);
                return;
            }

            if (Environment.GetEnvironmentVariable("FSRT_MOD") == "1")
            {
                Sizes();
                Out.AppendLine("done");
                File.WriteAllText("fsr-test-output.txt", Out.ToString());
                EditorApplication.Exit(0);
                return;
            }

            string solvers = Environment.GetEnvironmentVariable("FSRT_SOLVERS"), cases = Environment.GetEnvironmentVariable("FSRT_CASES");
            foreach (string c in Cases)
            {
                if (!Wanted(cases, c))
                    continue;
                foreach (Solver s in Solvers)
                {
                    if (Wanted(solvers, s.Name))
                        Case(c, s);
                }
            }

            Out.AppendLine("done");
        }
        catch (Exception e)
        {
            Out.AppendLine("EXCEPTION " + e);
        }

        File.WriteAllText("fsr-test-output.txt", Out.ToString());
        EditorApplication.Exit(0);
    }

    private static bool Wanted(string list, string name)
    {
        return string.IsNullOrEmpty(list) || Array.IndexOf(list.Split(','), name) >= 0;
    }

    internal static ComputeShader Load(string name)
    {
        return AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/Fsr/" + name + ".compute");
    }

    private static void Scene()
    {
        _pixel = 2f * 10f * Mathf.Tan(15f * Mathf.Deg2Rad) / Crop;
        _shapeMaterial = new Material(AssetDatabase.LoadAssetAtPath<Shader>("Assets/Editor/FsrTestUnlit.shader")) { color = Color.white };
        _shape = Quad(_shapeMaterial);
        for (int i = 0; i < 6; i++)
        {
            GameObject wire = Quad(_shapeMaterial);
            wire.transform.localScale = new Vector3(0.5f * _pixel, 100f * _pixel, 1f); // half a pixel wide: a power line, a fence
            Wires.Add(wire);
        }

        _backdrop = Quad(new Material(Shader.Find("Legacy Shaders/Diffuse")) { color = Color.black });
        _backdrop.transform.localScale = new Vector3(400f, 400f, 1f);

        _camObject = new GameObject("test camera");
        _cam = Cam(_camObject, 2f * Mathf.Atan(Mathf.Tan(15f * Mathf.Deg2Rad) * _h / Crop) * Mathf.Rad2Deg);
        _truthObject = new GameObject("truth camera");
        _truthCam = Cam(_truthObject, 30f);
    }

    private static GameObject Quad(Material m)
    {
        GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
        q.GetComponent<Renderer>().sharedMaterial = m;
        return q;
    }

    private static Camera Cam(GameObject o, float fov)
    {
        var c = o.AddComponent<Camera>();
        c.clearFlags = CameraClearFlags.SolidColor;
        c.backgroundColor = Color.black;
        c.fieldOfView = fov;
        c.nearClipPlane = 1f;
        c.farClipPlane = 1000f;
        c.allowHDR = true;
        c.renderingPath = RenderingPath.DeferredLighting;
        c.enabled = false;
        return c;
    }

    private static float _carMove;
    private static int _told = 1;
    private static Texture2D _noise;
    private static readonly System.Random Random = new System.Random(1977);

    /// <summary>The crop's every pixel redrawn 50/50 at mid grey +- half the amount, the same for every solver.</summary>
    private static void Noise(float amount)
    {
        if (_noise == null)
            _noise = new Texture2D(2 * Crop, 2 * Crop, TextureFormat.RGBAFloat, false, true) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        var c = new Color[4 * Crop * Crop];
        for (int i = 0; i < c.Length; i++)
        {
            float v = 0.5f + (Random.NextDouble() < 0.5 ? -0.5f : 0.5f) * amount;
            c[i] = new Color(v, v, v, 1f);
        }

        _noise.SetPixels(c);
        _noise.Apply();
    }

    /// <summary>The noise over the render's centre, a texel a pixel, before any anti-aliasing (OnRenderImage's order).</summary>
    internal static void DrawNoise(RenderTexture frame)
    {
        if (_noise != null && NoiseOn)
            Graphics.CopyTexture(_noiseRt, 0, 0, 0, 0, 2 * Crop, 2 * Crop, frame, 0, 0, frame.width / 2 - Crop, frame.height / 2 - Crop);
    }

    /// <summary>The check on the check: how many pixels of the frame are not finite as it goes into the solver.</summary>
    internal static void Injected(RenderTexture frame)
    {
        int n = 0;
        foreach (float v in Centre(frame, Crop))
            n += float.IsNaN(v) || float.IsInfinity(v) ? 1 : 0;
        Out.AppendLine("injected " + n + " not finite");
    }

    internal static Renderer Shape { get { return _shape.GetComponent<Renderer>(); } }

    internal static bool NoiseOn;
    private static RenderTexture _noiseRt;

    /// <summary>The scene at a frame; returns the camera's motion on the screen this frame, in display pixels.</summary>
    private static float Pose(string name, int frame)
    {
        int left = frame - _frames + 1; // 0 at the last frame
        NoiseOn = name.StartsWith("noise");
        if (NoiseOn)
        {
            Noise(name == "noise-full" ? 1f : 0.2f);
            if (_noiseRt == null)
                _noiseRt = new RenderTexture(2 * Crop, 2 * Crop, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            Graphics.Blit(_noise, _noiseRt);
        }

        bool wires = name.StartsWith("wires"), car = name.StartsWith("car");
        _shape.SetActive(!wires && !NoiseOn);
        foreach (GameObject w in Wires)
            w.SetActive(wires);
        for (int i = 0; wires && i < Wires.Count; i++)
        {
            Wires[i].transform.position = new Vector3((i * 9.3f - 23f) * _pixel, 0f, 10f);
            Wires[i].transform.rotation = Quaternion.Euler(0f, 0f, 8f + 6f * i);
        }

        _backdrop.transform.position = new Vector3(0f, 0f, name == "car-slow-far" ? 13f : 10.05f);
        _shape.transform.rotation = Quaternion.Euler(0f, 0f, 27f);
        _shape.transform.localScale = car ? new Vector3(2f, 2f, 1f) : new Vector3(6f, 6f, 1f);
        float move = 0f, pan = 0f;
        _shapeMaterial.color = name == "flash" && left > -2 ? new Color(0.3f, 0.3f, 0.3f, 1f) : name == "bright" ? new Color(4f, 4f, 4f, 1f) : Color.white;
        if (name == "car-jump")
            move = 8f * Math.Max(left, -4);
        else if (name == "car-fast")
            move = 2.3f * Math.Max(left, -12);
        else if (car)
            move = 0.37f * Math.Max(left, -60);
        else if (name == "pan-fast")
            pan = 2.3f;
        else if (name == "pan-up")
            pan = 0.25f;
        else if (name == "pan-slow" || name == "wires-pan" || name == "wrong-vectors")
            pan = 0.25f;
        float speed = name == "car-jump" ? 8f : name == "car-fast" ? 2.3f : 0.37f;
        if (name == "car-still")
            move = 0f;
        if (name == "car-turn")
            _shape.transform.rotation = Quaternion.Euler(0f, 0f, 27f + 0.8f * Math.Max(left, -60));
        if (name == "car-pan")
            pan = 0.6f;
        _carMove = name != "car-still" && car && left > (name == "car-jump" ? -4 : name == "car-fast" ? -12 : -60) ? speed : 0f;
        _shape.transform.position = Home + new Vector3(move * _pixel, 0f, 0f);
        // A pan long enough would carry the shape out of the crop: it starts 40 px before the end (the history full by then).
        int panned = Math.Max(left, pan > 1f ? -24 : -100);
        Vector3 at = name == "pan-up" ? new Vector3(0f, pan * panned * _pixel, 0f) : new Vector3(pan * panned * _pixel, 0f, 0f);
        _camObject.transform.position = at;
        _truthObject.transform.position = at;
        return panned > (pan > 1f ? -24 : -100) ? pan : 0f;
    }

    private static void Case(string name, Solver s)
    {
        int w = Mathf.RoundToInt(_w * s.Scale), h = Mathf.RoundToInt(_h * s.Scale);
        var target = new RenderTexture(w, h, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { filterMode = FilterMode.Bilinear };
        if (_camObject.GetComponent<FsrTestNoise>() == null)
            _camObject.AddComponent<FsrTestNoise>();
        var first = _camObject.GetComponent<FsrTestNoise>();
        bool own = s.Own && name.StartsWith("car"); // elsewhere the camera's motion is the whole of it
        first.Car = own ? _shape.GetComponent<Renderer>() : null;
        first.Nan = false;
        TaaTestEffect taa = null;
        FsrTestEffect fsr = null;
        RealLight.Lighting.TaaEffect mod = s.Mod ? Mod(s.Fsr) : null;
        if (mod != null)
        {
            mod.FsrStrength = s.Strength;
            mod.FsrMotion = s.Motion;
            mod.FsrTrails = s.Trails;
            first.Give = s.Vectors;
            _cam.enabled = s.Vectors; // nothing but this test renders here: the flag is what the mod goes by
        }
        else if (s.Taa)
        {
            taa = _camObject.AddComponent<TaaTestEffect>();
            taa.Material = _taa;
            taa.Filters = TaaShaderTest.FiltersOn;
            taa.Smaa = s.Smaa;
            if (s.Mark && name.StartsWith("car"))
                taa.Solved = first.Keep;
        }
        else if (s.Fsr)
        {
            fsr = _camObject.AddComponent<FsrTestEffect>();
            fsr.Narrow = s.Narrow;
            fsr.Begin(_taa, _w, _h, s.Hdr, s.Smaa, s.Mask || s.Mark ? _shape.GetComponent<Renderer>() : null);
            fsr.MarkOnly = s.Mark;
            fsr.Tune(s.NewFrame, s.Floor);
        }

        const int kept = 16;
        var last = new List<float[]>();
        for (int i = 0; i < _frames; i++)
        {
            float pan = Pose(name, i);
            first.Nan = name == "nonfinite" && i == _frames - 100;
            first.CarMotion = new Vector2(_carMove / _w, 0f);
            Vector2 motion = name == "pan-up" ? new Vector2(0f, -pan / _h) : new Vector2(name == "wrong-vectors" ? 0f : -pan / _w, 0f);
            first.Motion = motion;
            if (taa != null)
            {
                taa.Motion = motion;
                taa.MotionTexture = own ? first.Vectors : null;
            }

            if (fsr != null)
            {
                fsr.Motion = motion;
                fsr.Vectors = own ? first.Vectors : null;
            }

            if (s.Cars && name.StartsWith("car"))
            {
                // A thin box: the backdrop is 5 cm behind.
                RealLight.Lighting.VehicleMotion.Add(++_told, 7, _shape.transform.position, _shape.transform.rotation, Vector3.zero, new Vector3(1.02f, 1.02f, 0.02f));
            }

            _cam.targetTexture = target;
            _cam.Render();
            if (s.Twice)
                _cam.Render();
            if (s.Smaa && !s.Mod && !s.Taa && !s.Fsr && i >= _frames - kept)
            {
                RenderTexture one = TaaSynthetic.SmaaFrame(_taa, target, TaaShaderTest.SmaaArea, TaaShaderTest.SmaaSearch);
                Graphics.CopyTexture(one, 0, 0, target, 0, 0);
                RenderTexture.ReleaseTemporary(one);
            }

            if (i >= _frames - kept && (name.EndsWith("still") || name == "pan-slow" || name == "wires-pan" || NoiseOn || i == _frames - 1))
                last.Add(Shown(s, fsr != null ? fsr.Output : target));
        }

        float[] truth = Truth();
        float[] got = last[last.Count - 1];
        if (NoiseOn)
        {
            NoiseLine(name, s, last);
            EndMod(mod, s);
            End(target, taa, fsr);
            return;
        }

        double edge = 0, worst = 0, flicker = 0, bright = 0, wantBright = 0;
        int edges = 0, off = 0, bad = 0;
        for (int i = 0; i < truth.Length; i++)
        {
            if (float.IsNaN(got[i]) || float.IsInfinity(got[i]))
                bad++;
            double d = Math.Abs(got[i] - truth[i]);
            bright += got[i];
            wantBright += truth[i];
            if (d > 0.25)
                off++;
            if (truth[i] > 0.02f && truth[i] < 0.98f)
            {
                edges++;
                edge += d;
                double m = 0, v = 0;
                foreach (float[] f in last)
                    m += f[i];
                m /= last.Count;
                foreach (float[] f in last)
                    v += (f[i] - m) * (f[i] - m);
                flicker += Math.Sqrt(v / last.Count);
            }
            else
            {
                worst = Math.Max(worst, d);
            }
        }

        Out.AppendLine("case " + name + " solver " + s.Name + " edge " + F(edge / Math.Max(1, edges)) + " elsewhere " + F(worst) +
                       " far-off " + off + " flicker " + (name == "pan-slow" || name == "wires-pan" ? F(Shimmer(last)) : last.Count > 1 ? F(flicker / Math.Max(1, edges)) : "-") +
                       " light " + F(bright / Math.Max(1e-6, wantBright)) + " edges " + edges + " not-finite " + bad);
        EndMod(mod, s);
        if (fsr != null && Environment.GetEnvironmentVariable("FSRT_INNER") == "1")
        {
            foreach (RenderTexture t in fsr.Inner)
                Out.AppendLine("inner " + name + " " + s.Name + " " + t.name.Replace("RealLight FSR ", "").Replace(' ', '-') + " " + t.width + "x" + t.height + " " + Range(t));
        }

        if (fsr != null && name == "still")
            Out.AppendLine("depth shape " + F(fsr.DepthAt(0.5f, 0.5f)) + " corner " + F(fsr.DepthAt(0.02f, 0.02f)) + " (reversed depth of 10 m and 10.05 m: " + F(Reversed(10f)) + ", " + F(Reversed(10.05f)) + ")");
        End(target, taa, fsr);
    }

    /// <summary>The mod's own effect on the test's camera, with its shaders from the very bundle the DLL embeds.</summary>
    private static RealLight.Lighting.TaaEffect Mod(bool fsr)
    {
        Type shaders = typeof(RealLight.Lighting.FsrShaders);
        const System.Reflection.BindingFlags Hidden = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
        if (!(bool)shaders.GetField("_read", Hidden).GetValue(null))
        {
            // The Mac's and Linux's bundles do not open here: their passes are taken from the sources they are built from.
            bool sources = RealLight.Lighting.Fsr.Portable;
            AssetBundle bundle = sources ? null : AssetBundle.LoadFromFile("../RealLight/Resources/reallight-fsr-win.bundle");
            var computes = (Dictionary<string, ComputeShader>)shaders.GetField("Computes", Hidden).GetValue(null);
            var all = new List<ComputeShader>();
            if (sources)
            {
                foreach (string file in FsrBundleBuilder.PortableFiles)
                {
                    if (file.EndsWith(".compute"))
                        all.Add(AssetDatabase.LoadAssetAtPath<ComputeShader>(file));
                }
            }
            else
            {
                all.AddRange(bundle.LoadAllAssets<ComputeShader>());
            }

            foreach (ComputeShader c in all)
                computes[c.name] = c;
            shaders.GetField("_inputs", Hidden).SetValue(null, sources ? AssetDatabase.LoadAssetAtPath<Shader>("Assets/Fsr/FsrInputs.shader") : bundle.LoadAllAssets<Shader>()[0]);
            shaders.GetField("_read", Hidden).SetValue(null, true);
            if (bundle != null)
                bundle.Unload(false);
            Out.AppendLine("mod offered " + RealLight.Lighting.FsrShaders.Offered + " passes " + computes.Count);
        }

        // Its shader names looked up before the component is made: Unity 5.6 refuses that inside AddComponent in the editor.
        System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(RealLight.Lighting.TaaEffect).TypeHandle);
        RealLight.Log.Lines.Clear();
        var mod = _camObject.AddComponent<RealLight.Lighting.TaaEffect>();
        mod.Material = _taa;
        mod.Smaa = true;
        mod.SmaaArea = TaaShaderTest.SmaaArea;
        mod.SmaaSearch = TaaShaderTest.SmaaSearch;
        mod.FsrOn = fsr;
        return mod;
    }

    private static void EndMod(RealLight.Lighting.TaaEffect mod, Solver s)
    {
        if (mod == null)
            return;
        if (s.Fsr && mod.FsrFailed != null)
            Out.AppendLine("EXCEPTION the mod's FSR stood down: " + mod.FsrFailed);
        UnityEngine.Object.DestroyImmediate(mod);
        _cam.enabled = false;
        _camObject.GetComponent<FsrTestNoise>().Give = false;
        _taa.SetVector("_RLTaaOwn", Vector4.zero);
    }

    private static int FsrTextures()
    {
        int n = 0;
        foreach (RenderTexture t in Resources.FindObjectsOfTypeAll<RenderTexture>())
            n += t.name.StartsWith("RealLight FSR") ? 1 : 0;
        return n;
    }

    /// <summary>
    /// The vehicles' motion as FSR gets it, pixel by pixel against Unity's own rays: a camera tilted and turning at a map's far corner,
    /// cars of three sizes turned every way on the ground, each driving and turning; then what it costs with many.
    /// </summary>
    private static void Motions()
    {
        if (_camObject.GetComponent<FsrTestNoise>() == null)
            _camObject.AddComponent<FsrTestNoise>();
        _shape.SetActive(false);
        foreach (GameObject wire in Wires)
            wire.SetActive(false);
        _backdrop.SetActive(false);
        var origin = new Vector3(6200f, 140f, -5300f);
        GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
        ground.GetComponent<Renderer>().sharedMaterial = _shapeMaterial;
        ground.transform.position = origin + new Vector3(0f, -0.5f, 0f);
        ground.transform.localScale = new Vector3(3000f, 1f, 3000f);
        var cars = new List<GameObject>();
        var random = new System.Random(5);
        for (int i = 0; i < 60; i++)
        {
            GameObject car = GameObject.CreatePrimitive(PrimitiveType.Cube);
            car.GetComponent<Renderer>().sharedMaterial = _shapeMaterial;
            car.transform.localScale = i % 3 == 0 ? new Vector3(2.5f, 3.5f, 12f) : i % 3 == 1 ? new Vector3(1.8f, 1.5f, 4.5f) : new Vector3(3f, 4f, 24f);
            cars.Add(car);
        }

        RealLight.Lighting.TaaEffect mod = Mod(true);
        RealLight.Lighting.VehicleMotion.Wanted = true;
        float fov = _cam.fieldOfView;
        _cam.fieldOfView = 40f;
        var target = new RenderTexture(_w, _h, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        _cam.targetTexture = target;
        var at = new Vector3[cars.Count];
        var turn = new Quaternion[cars.Count];
        for (int i = 0; i < cars.Count; i++)
        {
            at[i] = origin + new Vector3((i % 10 - 4.5f) * 26f, 0f, (i / 10 - 2.5f) * 30f);
            turn[i] = Quaternion.Euler(0f, (float)random.NextDouble() * 360f, 0f);
        }

        Matrix4x4 viewBefore = Matrix4x4.identity;
        var before = new Matrix4x4[cars.Count];
        for (int frame = 0; frame < 4; frame++)
        {
            viewBefore = _camObject.transform.worldToLocalMatrix;
            _camObject.transform.position = origin + new Vector3(-60f + 0.7f * frame, 95f + 0.4f * frame, -130f + 0.3f * frame);
            _camObject.transform.rotation = Quaternion.Euler(33f + 0.15f * frame, 24f - 0.2f * frame, 3f);
            _told++;
            for (int i = 0; i < cars.Count; i++)
            {
                before[i] = cars[i].transform.worldToLocalMatrix.inverse;
                if (i % 5 != 4) // every fifth stands still
                {
                    at[i] += turn[i] * new Vector3(0f, 0f, 0.1f + 0.02f * i);
                    turn[i] *= Quaternion.Euler(0f, i % 2 == 0 ? 0f : 1.1f, 0f);
                }

                Vector3 size = cars[i].transform.localScale;
                cars[i].transform.position = at[i] + new Vector3(0f, size.y / 2f, 0f);
                cars[i].transform.rotation = turn[i];
                var box = new Bounds(new Vector3(0f, size.y / 2f, 0f), size + new Vector3(0.2f, 0.2f, 0.2f));
                box.min = new Vector3(box.min.x, 0.08f, box.min.z); // VehicleBoxes' foot
                RealLight.Lighting.VehicleMotion.Add(_told, i + 1, at[i], turn[i], box.center, box.extents);
            }

            _cam.Render();
        }

        int moving = RealLight.Lighting.VehicleMotion.Count;
        const System.Reflection.BindingFlags Own = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var motion = (RenderTexture)typeof(RealLight.Lighting.TaaEffect).GetField("_fsrMotion", Own).GetValue(mod);
        RenderTexture copy = RenderTexture.GetTemporary(_w, _h, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
        Graphics.Blit(motion, copy);
        RenderTexture.active = copy;
        var read = new Texture2D(_w, _h, TextureFormat.RGBAFloat, false, true);
        read.ReadPixels(new Rect(0, 0, _w, _h), 0, 0);
        RenderTexture.active = null;
        RenderTexture.ReleaseTemporary(copy);
        Color[] got = read.GetPixels();
        float m11 = 1f / Mathf.Tan(20f * Mathf.Deg2Rad), m00 = m11 * _h / _w;
        int onCars = 0, carsOff = 0, onGround = 0, groundOff = 0;
        double worst = 0, sum = 0, speeds = 0;
        for (int y = 3; y < _h; y += 4)
        {
            for (int x = 3; x < _w; x += 4)
            {
                var ray = new Vector3(((x + 0.5f) / _w * 2f - 1f) / m00, ((y + 0.5f) / _h * 2f - 1f) / m11, 1f);
                var world = new Ray(_camObject.transform.position, _camObject.transform.rotation * ray);
                int hit = -1;
                float nearest = float.MaxValue;
                Vector3 point = Vector3.zero;
                for (int i = 0; i < cars.Count; i++)
                {
                    // In the car's own unit cube.
                    Matrix4x4 inverse = cars[i].transform.worldToLocalMatrix;
                    Vector3 o = inverse.MultiplyPoint(world.origin), d = inverse.MultiplyVector(world.direction);
                    float t;
                    if (new Bounds(Vector3.zero, Vector3.one).IntersectRay(new Ray(o, d), out t) && t / d.magnitude < nearest)
                    {
                        nearest = t / d.magnitude;
                        hit = i;
                        point = o + d.normalized * t;
                    }
                }

                Vector3 was;
                if (hit >= 0)
                {
                    // Not the edge (the jittered frame may hold the ground there), nor the foot the box leaves out.
                    float px = 2f * nearest * ray.magnitude / (m11 * _h);
                    Vector3 size = cars[hit].transform.localScale;
                    int near = 0;
                    for (int k = 0; k < 3; k++)
                        near += (0.5f - Mathf.Abs(point[k])) * size[k] < 2f * px ? 1 : 0;
                    if (near > 1 || (point.y + 0.5f) * size.y < 0.15f + px)
                        continue;
                    was = before[hit].MultiplyPoint(point);
                }
                else
                {
                    float t = (origin.y - world.origin.y) / world.direction.y;
                    if (t <= 0f || t > 600f)
                        continue;
                    was = world.origin + world.direction * t;
                    bool close = false;
                    for (int i = 0; i < cars.Count && !close; i++)
                        close = cars[i].GetComponent<Renderer>().bounds.SqrDistance(was) < 1f;
                    // A car's silhouette in front of the ground a pixel away.
                    for (int i = 0; i < cars.Count && !close; i++)
                    {
                        Bounds b = cars[i].GetComponent<Renderer>().bounds;
                        b.Expand(1f);
                        close = b.IntersectRay(world);
                    }

                    if (close)
                        continue;
                }

                Vector3 v = viewBefore.MultiplyPoint(was);
                var want = new Vector2((x + 0.5f) / _w - (m00 * v.x / v.z * 0.5f + 0.5f), (y + 0.5f) / _h - (m11 * v.y / v.z * 0.5f + 0.5f));
                Color g = got[y * _w + x];
                double off = Math.Sqrt(Math.Pow((g.r - want.x) * _w, 2) + Math.Pow((g.g - want.y) * _h, 2));
                if (hit >= 0)
                {
                    onCars++;
                    sum += off;
                    speeds += Math.Sqrt(Math.Pow(want.x * _w, 2) + Math.Pow(want.y * _h, 2));
                    worst = Math.Max(worst, off);
                    carsOff += off > 0.1 ? 1 : 0;
                }
                else
                {
                    onGround++;
                    groundOff += off > 0.1 ? 1 : 0;
                }
            }
        }

        Out.AppendLine("motion " + moving + " of " + cars.Count + " cars moving (48 wanted): " + onCars + " pixels on cars, mean motion " + F(speeds / Math.Max(1, onCars)) + " px, off by mean " +
                       F(sum / Math.Max(1, onCars)) + " worst " + F(worst) + " px, over 0.1 px " + carsOff + "; ground " + onGround + " pixels, over 0.1 px " + groundOff);
        Out.AppendLine(moving == 48 && onCars > 500 && carsOff <= onCars / 200 && groundOff == 0 ? "motion PASS" : "motion FAIL");
        EndMod(mod, new Solver());

        // The cost: the whole effect at 4K with 1000 cars across the view, against none.
        _cam.targetTexture = null;
        UnityEngine.Object.DestroyImmediate(target);
        target = new RenderTexture(3840, 2160, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        _cam.targetTexture = target;
        mod = Mod(true);
        double cpu = double.MaxValue, with = double.MaxValue, without = double.MaxValue;
        for (int run = 0; run < 16; run++)
        {
            bool many = run % 2 == 1;
            Wait(target);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            double add = 0;
            for (int i = 0; i < 12; i++)
            {
                _told++;
                var one = System.Diagnostics.Stopwatch.StartNew();
                for (int k = 0; many && k < 1000; k++)
                    RealLight.Lighting.VehicleMotion.Add(_told, k + 1, origin + new Vector3((k % 40 - 20) * 7f + 0.05f * (_told % 2), 0f, (k / 40 - 10) * 9f), Quaternion.identity, new Vector3(0f, 1f, 0f), new Vector3(1f, 0.9f, 2.4f));
                add += one.Elapsed.TotalMilliseconds;
                _cam.Render();
            }

            Wait(target);
            double ms = watch.Elapsed.TotalMilliseconds / 12;
            if (run < 2)
                continue;
            if (many)
            {
                with = Math.Min(with, ms);
                cpu = Math.Min(cpu, add / 12);
            }
            else
            {
                without = Math.Min(without, ms);
            }
        }

        Out.AppendLine("motion cost at 3840x2160, 1000 moving cars (" + RealLight.Lighting.VehicleMotion.Count + " listed last): a frame " + F(with) + " ms, none " + F(without) + " ms; of it the list " + F(cpu) + " ms");
        EndMod(mod, new Solver());
        _cam.targetTexture = null;
        _cam.fieldOfView = fov;
        UnityEngine.Object.DestroyImmediate(target);
    }

    /// <summary>The look FSR's picture is given off Direct3D 11 (FsrCheck): what it lets pass and what it stops, by day and by night.</summary>
    private static void Checks()
    {
        foreach (float light in new[] { 1f, 0.02f })
        {
            var frame = new RenderTexture(640, 360, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            var other = new RenderTexture(640, 360, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            var made = new Texture2D(64, 36, TextureFormat.RGBAFloat, false, true);
            // A sky over a darker town.
            Func<float, float, bool, bool, Color[]> scene = (gain, noise, flip, nan) =>
            {
                var c = new Color[64 * 36];
                var r = new System.Random(5);
                for (int i = 0; i < c.Length; i++)
                {
                    int y = flip ? 35 - i / 64 : i / 64;
                    float v = light * gain * ((y > 20 ? 0.6f : 0.05f + 0.2f * ((i % 64 / 4 + y / 4) % 2)) + noise * ((float)r.NextDouble() - 0.5f));
                    c[i] = nan && i % 7 != 0 ? new Color(float.NaN, float.NaN, float.NaN) : new Color(v, v, v * 1.1f);
                }
                return c;
            };
            made.SetPixels(scene(1f, 0f, false, false));
            made.Apply();
            Graphics.Blit(made, frame);
            var cases = new[]
            {
                new KeyValuePair<string, Color[]>("same", scene(1f, 0f, false, false)), new KeyValuePair<string, Color[]>("noisy", scene(1f, 0.1f, false, false)),
                new KeyValuePair<string, Color[]>("!black", scene(0f, 0f, false, false)), new KeyValuePair<string, Color[]>("!upside down", scene(1f, 0f, true, false)),
                new KeyValuePair<string, Color[]>("!not a number", scene(1f, 0f, false, true)), new KeyValuePair<string, Color[]>("!half as bright", scene(0.4f, 0f, false, false)),
            };
            foreach (var k in cases)
            {
                made.SetPixels(k.Value);
                made.Apply();
                Graphics.Blit(made, other);
                var check = new RealLight.Lighting.FsrCheck();
                int stopped = 0;
                for (int i = 1; i <= 40 && stopped == 0; i++)
                {
                    if (!check.Good(frame, other))
                        stopped = i;
                }
                bool right = k.Key[0] == '!' ? stopped == RealLight.Lighting.FsrCheck.Tries : stopped == 0;
                Out.AppendLine("check light " + F(light) + " " + k.Key + ": off " + F(check.Off) + " stopped at " + stopped + (right ? "" : " FAIL"));
                check.Release();
            }
            // A black frame (the city not drawn yet): a black picture passes, but is not said to be checked until there is light.
            made.SetPixels(scene(0f, 0f, false, false));
            made.Apply();
            Graphics.Blit(made, other);
            var late = new RealLight.Lighting.FsrCheck();
            bool dark = late.Good(other, other) && late.Off < 0f;
            for (int i = 2; i <= 30; i++)
                dark &= late.Good(frame, frame);
            Out.AppendLine("check light " + F(light) + " black first frame: then off " + F(late.Off) + (dark && late.Off >= 0f ? "" : " FAIL"));
            late.Release();
            RenderTexture.active = null;
            frame.Release();
            other.Release();
            UnityEngine.Object.DestroyImmediate(made);
        }
    }

    /// <summary>As Dynamic Resolution and Lumina do it: renders smaller and larger than the screen, a change between frames, two a frame.</summary>
    private static void Sizes()
    {
        _frames = 64;
        if (_camObject.GetComponent<FsrTestNoise>() == null)
            _camObject.AddComponent<FsrTestNoise>();
        Checks();
        // The inputs, output and two points partway through the compute allocations. The
        // temporal solver must still draw, and choosing FSR again must start a clean history.
        foreach (string fail in new[] { "motion in", "depth in", "picture", "shading change", "unbind" })
        {
            var effect = Mod(true);
            RealLight.Allocation.Fail = fail;
            float[] pixels = Renders(1f, 16);
            RealLight.Allocation.Fail = null;
            double sum = 0;
            foreach (float value in pixels) sum += value;
            if (effect.FsrFailed == null || !effect.FsrFailed.Contains(fail) || FsrTextures() != 0 ||
                !(sum > 0) || double.IsInfinity(sum) || RealLight.Lighting.VehicleMotion.Wanted)
                throw new Exception("FSR fallback failed at " + fail);
            effect.FsrOn = false;
            Renders(1f, 8);
            effect.FsrOn = true;
            Renders(1f, 8);
            if (effect.FsrFailed != null || FsrTextures() == 0)
                throw new Exception("FSR retry failed after " + fail);
            EndMod(effect, new Solver());
            if (FsrTextures() != 0) throw new Exception("FSR leak after " + fail);
            Out.AppendLine("allocation fallback and retry passed: " + fail);
        }
        var alone = new Dictionary<float, float[]>();
        foreach (float scale in new[] { 1f, 0.75f, 2f })
        {
            RealLight.Lighting.TaaEffect mod = Mod(true);
            alone[scale] = Renders(scale, 64);
            Out.AppendLine("size " + F(scale) + " alone: failed " + (mod.FsrFailed ?? "no") + " textures " + FsrTextures() + " log " + RealLight.Log.Lines.Count);
            EndMod(mod, new Solver());
            Out.AppendLine("size " + F(scale) + " off: textures " + FsrTextures());
        }

        RealLight.Lighting.TaaEffect one = Mod(true);
        Renders(1f, 40);
        float[] changed = Renders(0.75f, 64);
        Out.AppendLine("size change 1 -> 0.75: failed " + (one.FsrFailed ?? "no") + " textures " + FsrTextures() + " off the same size alone " + F(Apart(changed, alone[0.75f])));
        changed = Renders(2f, 64);
        Out.AppendLine("size change 0.75 -> 2: failed " + (one.FsrFailed ?? "no") + " textures " + FsrTextures() + " off the same size alone " + F(Apart(changed, alone[2f])));
        // Turned off and on again in place, as the panel does.
        one.FsrOn = false;
        Renders(2f, 8); // whole turns of the jitter: every picture compared is read at the same step of it
        Out.AppendLine("switched off: textures " + FsrTextures());
        one.FsrOn = true;
        changed = Renders(2f, 64);
        Out.AppendLine("switched on: failed " + (one.FsrFailed ?? "no") + " off the same size alone " + F(Apart(changed, alone[2f])));
        for (int i = 0; i < 40; i++)
        {
            Renders(0.75f, 1);
            Renders(1f, 1);
        }

        Out.AppendLine("two sizes a frame: failed " + (one.FsrFailed ?? "no") + " textures " + FsrTextures());
        one.FsrOn = false;
        Renders(1f, 8);
        one.FsrOn = true;
        changed = Renders(1f, 64);
        Out.AppendLine("chosen again: failed " + (one.FsrFailed ?? "no") + " textures " + FsrTextures() + " off the same size alone " + F(Apart(changed, alone[1f])));
        EndMod(one, new Solver());
        // The sliders at their ends, through a size change and back to the defaults. Wires: where every one of the three shows.
        _posed = "wires-still";
        RealLight.Lighting.TaaEffect plain = Mod(true);
        float[] untouched = Renders(0.75f, 64);
        EndMod(plain, new Solver());
        RealLight.Lighting.TaaEffect tuned = Mod(true);
        Tune(tuned, 0.2, 0.8, 1);
        float[] tunedAlone = Renders(0.75f, 64);
        Out.AppendLine("size 0.75 sliders moved: off the defaults " + F(Apart(tunedAlone, untouched)) + " (must not be 0)");
        Renders(1f, 40);
        Out.AppendLine("size change 1 -> 0.75 sliders moved: failed " + (tuned.FsrFailed ?? "no") + " textures " + FsrTextures() + " off the same size alone " + F(Apart(Renders(0.75f, 64), tunedAlone)));
        Tune(tuned, 0.5, 0.5, 0);
        Renders(1f, 8);
        Out.AppendLine("size change 1 -> 0.75 sliders back: off the defaults " + F(Apart(Renders(0.75f, 64), untouched)));
        EndMod(tuned, new Solver());
        Out.AppendLine("size off: textures " + FsrTextures());
        _posed = "still";
        foreach (string line in RealLight.Log.Lines)
            Out.AppendLine("log " + line);
    }

    private static void Tune(RealLight.Lighting.TaaEffect mod, double strength, double motion, double trails)
    {
        mod.FsrStrength = strength;
        mod.FsrMotion = motion;
        mod.FsrTrails = trails;
    }

    private static double Apart(float[] a, float[] b)
    {
        double worst = 0;
        for (int i = 0; i < a.Length; i++)
            worst = Math.Max(worst, Math.Abs(a[i] - b[i]));
        return worst;
    }

    private static string _posed = "still";

    private static float[] Renders(float scale, int n)
    {
        var target = new RenderTexture(Mathf.RoundToInt(_w * scale), Mathf.RoundToInt(_h * scale), 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        for (int i = 0; i < n; i++)
        {
            Pose(_posed, i);
            _cam.targetTexture = target;
            _cam.Render();
        }

        float[] got = Centre(target, Crop);
        _cam.targetTexture = null;
        UnityEngine.Object.DestroyImmediate(target);
        return got;
    }

    private static void End(RenderTexture target, TaaTestEffect taa, FsrTestEffect fsr)
    {
        if (taa != null)
            UnityEngine.Object.DestroyImmediate(taa);
        if (fsr != null)
            UnityEngine.Object.DestroyImmediate(fsr);
        _cam.targetTexture = null;
        UnityEngine.Object.DestroyImmediate(target);
    }

    /// <summary>What is left of the noise: a pixel's spread over the last frames (crawl), one frame's spread over the crop (grain).</summary>
    private static void NoiseLine(string name, Solver s, List<float[]> last)
    {
        double crawl = 0, mean = 0, grain = 0;
        int n = Crop * Crop;
        for (int i = 0; i < n; i++)
        {
            double m = 0, v = 0;
            foreach (float[] f in last)
                m += f[i];
            m /= last.Count;
            foreach (float[] f in last)
                v += (f[i] - m) * (f[i] - m);
            crawl += Math.Sqrt(v / last.Count) / n;
            mean += last[last.Count - 1][i] / n;
        }

        foreach (float v in last[last.Count - 1])
            grain += (v - mean) * (v - mean) / n;
        Out.AppendLine("case " + name + " solver " + s.Name + " crawl " + F(crawl) + " grain " + F(Math.Sqrt(grain)) + " mean " + F(mean));
    }

    /// <summary>The display's centre crop: a bigger render averaged down, a smaller one stretched, as Dynamic Resolution shows them.</summary>
    private static float[] Shown(Solver s, RenderTexture picture)
    {
        if (picture.width == 2 * _w)
        {
            float[] big = Centre(picture, 2 * Crop);
            var r = new float[Crop * Crop];
            for (int i = 0; i < big.Length; i++)
                r[i / (2 * Crop) / 2 * Crop + i % (2 * Crop) / 2] += 0.25f * big[i];
            return r;
        }

        if (picture.width == _w)
            return Centre(picture, Crop);
        RenderTexture shown = RenderTexture.GetTemporary(_w, _h, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        Graphics.Blit(picture, shown);
        float[] got = Centre(shown, Crop);
        RenderTexture.ReleaseTemporary(shown);
        return got;
    }

    /// <summary>A pan of a quarter pixel a frame: every fourth frame is the same picture a pixel further left. How much one
    /// point of it changes from one to the next, at the edges.</summary>
    private static double Shimmer(List<float[]> last)
    {
        double sum = 0;
        int n = 0;
        for (int phase = 0; phase < 4; phase++)
        {
            for (int y = 0; y < Crop; y++)
            {
                for (int x = 0; x < Crop - 4; x++)
                {
                    double m = 0, v = 0;
                    for (int k = 0; k < 4; k++)
                        m += last[last.Count - 1 - phase - 4 * k][y * Crop + x + k] / 4;
                    for (int k = 0; k < 4; k++)
                        v += Math.Pow(last[last.Count - 1 - phase - 4 * k][y * Crop + x + k] - m, 2) / 4;
                    if (m < 0.02 || m > 0.98)
                        continue;
                    sum += Math.Sqrt(v);
                    n++;
                }
            }
        }

        return sum / Math.Max(1, n);
    }

    private static float[] Truth()
    {
        var big = new RenderTexture(Crop * Super, Crop * Super, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        _truthCam.targetTexture = big;
        _truthCam.Render();
        float[] full = Centre(big, Crop * Super);
        _truthCam.targetTexture = null;
        UnityEngine.Object.DestroyImmediate(big);
        var small = new float[Crop * Crop];
        int n = Crop * Super;
        for (int i = 0; i < full.Length; i++)
            small[i / n / Super * Crop + i % n / Super] += full[i] / (Super * Super);
        return small;
    }

    /// <summary>Over the crop's part of a texture: each of the first two channels' least, most and mean, and how much is over 0.05.</summary>
    private static string Range(RenderTexture t)
    {
        RenderTexture copy = RenderTexture.GetTemporary(t.width, t.height, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
        Graphics.Blit(t, copy);
        int size = Mathf.Min(t.height, Mathf.Max(2, Crop * t.height / _h));
        if (t.width == 1)
            size = 1;
        RenderTexture.active = copy;
        var read = new Texture2D(size, size, TextureFormat.RGBAFloat, false, true);
        read.ReadPixels(new Rect((t.width - size) / 2, (t.height - size) / 2, size, size), 0, 0);
        RenderTexture.active = null;
        RenderTexture.ReleaseTemporary(copy);
        Color[] c = read.GetPixels();
        UnityEngine.Object.DestroyImmediate(read);
        string line = "";
        for (int k = 0; k < 2; k++)
        {
            float lo = float.MaxValue, hi = float.MinValue, sum = 0f;
            int over = 0, bad = 0;
            foreach (Color p in c)
            {
                float v = p[k];
                if (float.IsNaN(v) || float.IsInfinity(v))
                    bad++;
                lo = Mathf.Min(lo, v);
                hi = Mathf.Max(hi, v);
                sum += v;
                over += Mathf.Abs(v) > 0.05f ? 1 : 0;
            }

            line += " [" + F(lo) + " .. " + F(hi) + " mean " + F(sum / c.Length) + " over " + over + "/" + c.Length + " bad " + bad + "]";
        }

        return line;
    }

    internal static float[] Centre(RenderTexture rt, int size)
    {
        RenderTexture.active = rt;
        var t = new Texture2D(size, size, TextureFormat.RGBAFloat, false, true);
        t.ReadPixels(new Rect((rt.width - size) / 2, (rt.height - size) / 2, size, size), 0, 0);
        RenderTexture.active = null;
        Color[] c = t.GetPixels();
        UnityEngine.Object.DestroyImmediate(t);
        var v = new float[c.Length];
        for (int i = 0; i < c.Length; i++)
            v[i] = c[i].g;
        return v;
    }

    /// <summary>Milliseconds a frame on this GPU: FSR and SMAA, blocks of random greys (an edge nearly everywhere). The best of 8 runs of 20.</summary>
    private static void Cost(int w, int h, int dw, int dh)
    {
        var small = new Texture2D(w / 8, h / 8, TextureFormat.RGBAFloat, false, true) { filterMode = FilterMode.Point };
        var c = new Color[small.width * small.height];
        for (int i = 0; i < c.Length; i++)
        {
            float v = (float)Random.NextDouble();
            c[i] = new Color(v, v, v, 1f);
        }

        small.SetPixels(c);
        small.Apply();
        var frame = new RenderTexture(w, h, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        var depth = new RenderTexture(w, h, 0, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear);
        var motion = new RenderTexture(w, h, 0, RenderTextureFormat.RGHalf, RenderTextureReadWrite.Linear);
        var output = new RenderTexture(dw, dh, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { enableRandomWrite = true };
        output.Create();
        Graphics.Blit(small, frame);
        Graphics.Blit(small, depth);
        Graphics.SetRenderTarget(motion);
        GL.Clear(false, true, new Color(0.5f / w, 0f, 0f, 0f));
        var fsr = new RealLight.Lighting.Fsr(Load, false);
        int n = 0;
        double full = Best(() =>
        {
            var f = new RealLight.Lighting.Fsr.Frame
            {
                Color = frame, Output = output, Depth = depth, Motion = motion, Near = 5f, Far = 16000f,
                FieldOfView = 45f, Seconds = 0.016f, Jitter = RealLight.Lighting.Fsr.JitterAt(n++, RealLight.Lighting.Fsr.JitterLength(w, dw))
            };
            fsr.Run(ref f);
        }, output);
        double smaa = Best(() => RenderTexture.ReleaseTemporary(TaaSynthetic.SmaaFrame(_taa, frame, TaaShaderTest.SmaaArea, TaaShaderTest.SmaaSearch)), output);
        Out.AppendLine("cost " + w + "x" + h + " to " + dw + "x" + dh + " fsr " + F(full) + " smaa " + F(smaa));
        fsr.Release();
        foreach (UnityEngine.Object o in new UnityEngine.Object[] { small, frame, depth, motion, output })
            UnityEngine.Object.DestroyImmediate(o);
    }

    private static double Best(Action call, RenderTexture sync)
    {
        double best = double.MaxValue;
        for (int run = 0; run < 9; run++)
        {
            Wait(sync);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 20; i++)
                call();
            Wait(sync);
            if (run > 0)
                best = Math.Min(best, watch.Elapsed.TotalMilliseconds / 20);
        }

        return best;
    }

    private static void Wait(RenderTexture rt)
    {
        RenderTexture.active = rt;
        var t = new Texture2D(1, 1, TextureFormat.RGBAFloat, false, true);
        t.ReadPixels(new Rect(0, 0, 1, 1), 0, 0);
        t.Apply();
        RenderTexture.active = null;
        UnityEngine.Object.DestroyImmediate(t);
    }

    private static double Reversed(double z)
    {
        const double near = 1, far = 1000;
        return near / (far - near) * (far / z - 1);
    }

    private static string F(double v)
    {
        return v.ToString("F5", CultureInfo.InvariantCulture);
    }
}

/// <summary>The noise into the frame, before any solver's component.</summary>
[ExecuteInEditMode]
public sealed class FsrTestNoise : MonoBehaviour
{
    public Renderer Car;
    public Vector2 CarMotion;

    /// <summary>This frame's motion handed to the mod as the camera's vectors (Unity makes none outside play mode).</summary>
    public bool Give;
    public Vector2 Motion;

    /// <summary>A NaN block and an infinity block put into this frame's crop.</summary>
    public bool Nan;

    public RenderTexture Vectors;
    private Material _draw;
    private Matrix4x4 _projection;

    /// <summary>The mod's solver with the car's pixels taken from the frame, in the picture and in the history.</summary>
    public void Keep(RenderTexture frame, RenderTexture picture, RenderTexture history)
    {
        Renderer car = FsrTest.Shape;
        var m = new Material(car.sharedMaterial);
        m.SetTexture("_FsrtFrame", frame);
        foreach (RenderTexture t in new[] { picture, history })
        {
            var cb = new CommandBuffer();
            cb.SetRenderTarget(t);
            cb.SetViewProjectionMatrices(GetComponent<Camera>().worldToCameraMatrix, _projection);
            cb.DrawMesh(car.GetComponent<MeshFilter>().sharedMesh, car.localToWorldMatrix, m, 0, 3);
            Graphics.ExecuteCommandBuffer(cb);
            cb.Release();
        }

        DestroyImmediate(m);
    }

    private void OnPreRender()
    {
        _projection = GetComponent<Camera>().projectionMatrix; // as drawn, jittered
    }

    private void OnRenderImage(RenderTexture source, RenderTexture destination)
    {
        FsrTest.DrawNoise(source);
        if (Nan)
        {
            var c = new Color[32];
            for (int i = 0; i < 32; i++)
                c[i] = i % 8 < 4 ? new Color(float.NaN, float.NaN, float.NaN, 1f) : new Color(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity, 1f);
            var half = new Texture2D(8, 4, TextureFormat.RGBAHalf, false, true);
            half.SetPixels(c);
            half.Apply();
            Graphics.CopyTexture(half, 0, 0, 0, 0, 8, 4, source, 0, 0, source.width / 2 + 4, source.height / 2 + 4);
            FsrTest.Injected(source);
            DestroyImmediate(half);
        }

        if (Vectors == null || Vectors.width != source.width)
            Vectors = new RenderTexture(source.width, source.height, 0, RenderTextureFormat.RGHalf, RenderTextureReadWrite.Linear) { filterMode = FilterMode.Point };
        if (Give)
        {
            Graphics.SetRenderTarget(Vectors);
            GL.Clear(false, true, new Color(Motion.x, Motion.y, 0f, 0f));
            Shader.SetGlobalTexture("_CameraMotionVectorsTexture", Vectors);
        }

        if (Car != null)
        {
            if (_draw == null)
                _draw = new Material(Car.sharedMaterial);
            _draw.SetVector("_Motion", new Vector4(CarMotion.x, CarMotion.y, 0f, 1f));
            var cb = new CommandBuffer();
            cb.SetRenderTarget(Vectors);
            cb.ClearRenderTarget(false, true, Color.clear);
            cb.SetViewProjectionMatrices(GetComponent<Camera>().worldToCameraMatrix, _projection);
            cb.DrawMesh(Car.GetComponent<MeshFilter>().sharedMesh, Car.localToWorldMatrix, _draw, 0, 2);
            Graphics.ExecuteCommandBuffer(cb);
            cb.Release();
        }

        Graphics.Blit(source, destination);
    }
}

/// <summary>FSR on the test's camera, as the mod would run it: the jitter in OnPreCull, the upscaler where the solver is.</summary>
[ExecuteInEditMode]
public sealed class FsrTestEffect : MonoBehaviour
{
    public Vector2 Motion;
    public float Narrow;
    public bool MarkOnly;
    public Texture Vectors;
    public RenderTexture Output;

    /// <summary>(1, 1), or what FSRT_SIGN says: the jitter told to FSR with a sign turned, which must look worse.</summary>
    internal static Vector2 Sign = Vector2.one;

    private RealLight.Lighting.Fsr _fsr;
    private Material _taa, _white, _turn;
    private bool _smaa, _ready;
    private Renderer _masked;
    private Matrix4x4 _maskedBefore;
    private RenderTexture _motion, _mask, _depth, _depthIn;
    private Vector2 _jitter;
    private int _sample;
    private Camera _camera;

    public void Begin(Material taa, int w, int h, bool hdr, bool smaa, Renderer masked)
    {
        _taa = taa;
        _smaa = smaa;
        _masked = masked;
        _camera = GetComponent<Camera>();
        _camera.depthTextureMode |= DepthTextureMode.Depth;
        _fsr = new RealLight.Lighting.Fsr(FsrTest.Load, hdr);
        Output = new RenderTexture(w, h, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { enableRandomWrite = true };
        Output.Create();
        _white = new Material(masked != null ? masked.sharedMaterial : new Material(Shader.Find("Unlit/Color")));
        _white.color = Color.white;
        if (masked != null)
            _maskedBefore = masked.localToWorldMatrix;
        _ready = true;
    }

    public void Tune(float newFrame, float floor)
    {
        _fsr.NewFrame = newFrame;
        _fsr.MotionFloor = floor;
    }

    public RenderTexture[] Inner { get { return _fsr.Inner; } }

    public float DepthAt(float u, float v)
    {
        RenderTexture.active = _depth;
        var t = new Texture2D(1, 1, TextureFormat.RGBAFloat, false, true);
        t.ReadPixels(new Rect((int)(u * _depth.width), (int)(v * _depth.height), 1, 1), 0, 0);
        RenderTexture.active = null;
        float d = t.GetPixel(0, 0).r;
        DestroyImmediate(t);
        return d;
    }

    private void OnPreCull()
    {
        if (!_ready)
            return;
        _jitter = RealLight.Lighting.Fsr.JitterAt(_sample++, RealLight.Lighting.Fsr.JitterLength(_camera.pixelWidth, Output.width));
        _camera.ResetProjectionMatrix();
        Matrix4x4 p = _camera.projectionMatrix;
        _camera.nonJitteredProjectionMatrix = p;
        // The picture moves by +jitter pixels (uv up and to the right): clip.x = m00 x + m02 z and w = -z.
        p.m02 -= 2f * _jitter.x / _camera.pixelWidth;
        p.m12 -= 2f * _jitter.y / _camera.pixelHeight;
        _camera.projectionMatrix = p;
    }

    private void OnPostRender()
    {
        _camera.ResetProjectionMatrix();
    }

    private void OnRenderImage(RenderTexture source, RenderTexture destination)
    {
        if (!_ready)
            return;
        if (_motion == null)
        {
            _motion = new RenderTexture(source.width, source.height, 0, RenderTextureFormat.RGHalf, RenderTextureReadWrite.Linear);
            _depthIn = new RenderTexture(source.width, source.height, 0, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear);
            _depth = new RenderTexture(source.width, source.height, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            _mask = new RenderTexture(source.width, source.height, 0, RenderTextureFormat.R8, RenderTextureReadWrite.Linear);
        }

        Graphics.SetRenderTarget(_motion);
        GL.Clear(false, true, new Color(Motion.x, Motion.y, 0f, 0f));
        if (SystemInfo.usesReversedZBuffer)
        {
            Graphics.Blit(Shader.GetGlobalTexture("_CameraDepthTexture"), _depthIn);
        }
        else
        {
            if (_turn == null)
                _turn = new Material(Shader.Find("Hidden/FsrTestUnlit"));
            Graphics.Blit(Shader.GetGlobalTexture("_CameraDepthTexture"), _depthIn, _turn, 4); // OpenGL's, as FsrInputs.shader gives it
        }

                if (_masked != null)
        {
            // Where the moving thing is and where it was: the best mask the game could ever give.
            var cb = new CommandBuffer();
            cb.SetRenderTarget(_mask);
            cb.ClearRenderTarget(false, true, Color.clear);
            Matrix4x4 now = _masked.localToWorldMatrix;
            if (now != _maskedBefore)
            {
                Matrix4x4 p = _camera.nonJitteredProjectionMatrix;
                p.m02 -= 2f * _jitter.x / source.width;
                p.m12 -= 2f * _jitter.y / source.height;
                cb.SetViewProjectionMatrices(_camera.worldToCameraMatrix, p);
                Mesh mesh = _masked.GetComponent<MeshFilter>().sharedMesh;
                cb.DrawMesh(mesh, now, _white, 0, 0);
                if (!MarkOnly)
                    cb.DrawMesh(mesh, _maskedBefore, _white, 0, 0);
            }

            _maskedBefore = now;
            Graphics.ExecuteCommandBuffer(cb);
            cb.Release();
        }

        if (Narrow > 0f)
        {
            Graphics.SetRenderTarget(_mask);
            GL.Clear(false, true, new Color(Narrow, 0f, 0f, 0f));
        }

        RenderTexture smoothed = _smaa ? TaaSynthetic.SmaaFrame(_taa, source, TaaShaderTest.SmaaArea, TaaShaderTest.SmaaSearch) : null;
        var f = new RealLight.Lighting.Fsr.Frame
        {
            Color = smoothed != null ? smoothed : source,
            Output = Output,
            Depth = _depthIn,
            Motion = Vectors != null ? Vectors : _motion,
            Reactive = _masked != null ? _mask : null,
            Composition = _masked != null || Narrow > 0f ? _mask : null,
            Jitter = Vector2.Scale(_jitter, Sign),
            Near = _camera.nearClipPlane,
            Far = _camera.farClipPlane,
            FieldOfView = _camera.fieldOfView,
            Seconds = 1f / 60f,
            Reset = false,
        };
        _fsr.Run(ref f);
        Graphics.Blit(_fsr.Depth, _depth);
        if (smoothed != null)
            RenderTexture.ReleaseTemporary(smoothed);
        Graphics.Blit(source, destination);
    }

    private void OnDestroy()
    {
        if (_fsr != null)
            _fsr.Release();
        foreach (RenderTexture t in new[] { Output, _motion, _mask, _depth, _depthIn })
        {
            if (t != null)
                DestroyImmediate(t);
        }
    }
}
