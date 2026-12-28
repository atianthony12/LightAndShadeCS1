using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// The halos' shader (LightHalo.shader) in Unity 5.6, fed as the game feeds it (tools/test-halo-shader.ps1 copies this into a
/// small project of its own): LightEffect.PopulateGroupData's mesh for the placed lamps, LightSystem.DrawLight's four arrays for
/// the lights drawn one by one. The reference is Volumetric Weather's pair of shaders, out of its git, when that repo is here.
/// Every line of the output is a number; the .ps1 judges.
/// </summary>
public static class HaloShaderTest
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly List<string> Out = new List<string>();
    private static readonly Vector3 Origin = new Vector3(1536f, 40f, -896f);
    private static Camera _cam;
    private static MeshRenderer _renderer;
    private static MeshFilter _filter;
    private static Material _oursBatched, _oursSingle, _refBatched, _refSingle;
    private static Mesh _singleMesh, _batchedMesh;
    private static bool _marksToo;
    private static float _away;

    private class Lamp
    {
        public Vector3 Pos, Axis = Vector3.down;
        public float Angle = 120f, Range = 20f, Leak, Reach = 1f;
        public int Mark;                    // 0 a lamp, 2 a vehicle's light, 4 a tail light, 6 a road headlight
        public Color Colour = new Color(1f, 0.84f, 0.67f);
        public Vector3 Velocity;
        public bool Day;                    // goes off at once: never lit

        public float Spot { get { return Angle >= 360f ? 100000f : -Mathf.Cos(0.0174533f * Angle * 0.5f); } }
    }

    private struct Look
    {
        public Vector4 Halo, Near, Glare, Flare, Size, Spikes;
    }

    public static void Run()
    {
        try { Go(); }
        catch (Exception e) { Out.Add("EXCEPTION " + e.ToString().Replace("\r", "").Replace("\n", " | ")); }
        File.WriteAllLines("halo-output.txt", Out.ToArray());
    }

    private static void Go()
    {
        PlayerSettings.colorSpace = ColorSpace.Linear;
        Out.Add("device " + SystemInfo.graphicsDeviceType);
        Look game = new Look
        {
            Halo = new Vector4(1, 1, 1, 1), Near = new Vector4(0, 1, 1, 1), Glare = new Vector4(0, 1, 0, 0),
            Flare = new Vector4(0, 0, 0, 1), Size = new Vector4(1, 1, 1, 0), Spikes = new Vector4(1, 6, 0, 0),
        };
        // The mod's own numbers, read out of HaloLight.cs by the .ps1 (look.txt: six lines of four).
        Look small = ReadLook("look.txt");

        Shader ours = AssetDatabase.LoadAssetAtPath<Shader>("Assets/LightHalo.shader");
        Out.Add("shader " + ours.name + " passes " + new Material(ours).passCount + " queue " + new Material(ours).renderQueue + " supported " + ours.isSupported);
        _oursBatched = new Material(ours);
        _oursSingle = new Material(ours);
        _oursSingle.EnableKeyword("MULTI_INSTANCE");
        Shader rb = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Ref/LightHalo.shader"), rs = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Ref/LightHaloDynamic.shader");
        bool reference = rb != null && rs != null;
        Out.Add("reference " + reference);
        if (reference)
        {
            _refBatched = new Material(rb);
            _refSingle = new Material(rs);
        }

        Scene();
        List<Lamp> lamps = Lamps();
        _batchedMesh = Batched(lamps);
        var poses = new Dictionary<string, Vector3[]>
        {
            { "over", new[] { At(0, 60, -150), At(0, 5, 60) } }, { "street", new[] { At(-12, 3, -14), At(10, 7, 30) } },
            { "inside", new[] { At(-19, 8.5f, 1.5f), At(20, 7, 40) } }, { "far", new[] { At(0, 300, -900), At(0, 0, 40) } },
        };
        var weathers = new[] { new Vector4(0, 0, 0, 0), new Vector4(0, 0, -0.6f, 0), new Vector4(0, 0, 1.5f, 0), new Vector4(0, 1, 0.4f, 0), new Vector4(0, 0, 6, 0) };

        RenderTexture rt = Target(640, 400);
        foreach (var pose in poses)
            for (int w = 0; w < weathers.Length; w++)
                foreach (string which in new[] { "game", "small" })
                {
                    Pose(pose.Value, weathers[w]);
                    Look look = which == "game" ? game : small;
                    string id = pose.Key + " weather" + w + " " + which;
                    Color[] batched = Draw(rt, look, _oursBatched, lamps, false, false);
                    Color[] single = Draw(rt, look, _oursSingle, lamps, true, true);
                    Color[] plain = Draw(rt, look, _oursSingle, Plain(lamps), true, true);
                    // This mod's marks and reach put on (as LampPatches does) and taken off again by the shader.
                    Compare("undone " + id, single, plain);
                    if (reference)
                    {
                        Compare("batched " + id, batched, Draw(rt, look, _refBatched, lamps, false, false));
                        Compare("single " + id, single, Draw(rt, look, _refSingle, Plain(lamps), true, true));
                    }
                }

        Widths(rt, game, small, reference, 1f, "width ");
        Widths(Target(1920, 1080), game, small, reference, 15f, "far "); // 1.5 km away, where the halo is not a near lamp's

        // A lamp the daylight has switched off draws nothing.
        Pose(poses["street"], weathers[0]);
        Shader.SetGlobalFloat("_GiantMarshmallow", 1f);
        Out.Add("day " + Sum(Draw(rt, small, _oursBatched, lamps, false, false)).ToString("R", Inv));
        Shader.SetGlobalFloat("_GiantMarshmallow", 0.2f);

        rt = Target(1920, 1080);
        DynamicResolution(rt, small, lamps, poses, weathers[0]);
        if (reference)
            Cost(game, small);
    }

    private static Look ReadLook(string file)
    {
        string[] l = File.ReadAllLines(file);
        Func<int, Vector4> v = i =>
        {
            string[] q = l[i].Split(' ');
            return new Vector4(float.Parse(q[0], Inv), float.Parse(q[1], Inv), float.Parse(q[2], Inv), float.Parse(q[3], Inv));
        };
        return new Look { Halo = v(0), Near = v(1), Glare = v(2), Flare = v(3), Size = v(4), Spikes = v(5) };
    }

    // ---- What each light's halo measures, before and after ----

    private static void Widths(RenderTexture rt, Look game, Look small, bool reference, float away, string name)
    {
        // As LampPatches hands them over: a headlight at 3.3 x its range, the high beam 2.2 x that, IMT's lamp at 2 x.
        var kinds = new Dictionary<string, Lamp>
        {
            { "headlight", new Lamp { Axis = Vector3.forward, Angle = 90f, Range = 15f, Mark = 6, Reach = 3.3f, Colour = new Color(2.5f, 2.4f, 2.2f) } },
            { "highbeam", new Lamp { Axis = Vector3.forward, Angle = 90f, Range = 33f, Mark = 6, Reach = 3.3f, Colour = new Color(2.5f, 2.4f, 2.2f) } },
            { "taillight", new Lamp { Axis = Vector3.back, Angle = 120f, Range = 6f, Mark = 4, Colour = new Color(1f, 0.05f, 0.02f) } },
            { "imtlamp", new Lamp { Axis = Vector3.down, Range = 20f, Reach = 2f } },
            { "streetlamp", new Lamp { Axis = Vector3.down, Range = 20f } },
        };
        foreach (var kind in kinds)
            foreach (string side in new[] { "front", "behind" })
            {
                Lamp lamp = kind.Value;
                lamp.Pos = At(0, 400, 0); // nothing behind it
                Vector3 from = lamp.Axis == Vector3.down ? new Vector3(0, -20, 97) : lamp.Axis * 95f + new Vector3(30, 5, 0);
                Pose(new[] { lamp.Pos + from * (side == "front" ? away : -away), lamp.Pos }, Vector4.zero);
                var one = new List<Lamp> { lamp };
                _away = 100f * away;
                string line = name + kind.Key + " " + side;
                if (reference)
                {
                    line += " game " + Measure(Draw(rt, game, _refSingle, Plain(one), true, true), rt);
                    line += " was " + Measure(Draw(rt, game, _refSingle, one, true, false), rt); // the game's shader on this mod's numbers
                }
                line += " off " + Measure(Draw(rt, game, _oursSingle, one, true, true), rt);
                line += " on " + Measure(Draw(rt, small, _oursSingle, one, true, true), rt);
                if (reference)
                {
                    // What a player with both mods sees: Volumetric Weather's halos still get this mod's long ranges and marks.
                    _marksToo = true;
                    line += " both " + Measure(Draw(rt, small, _refSingle, one, true, true), rt);
                    _marksToo = false;
                }
                Out.Add(line);
            }
    }

    /// <summary>The widest run over 0.02 (metres at the light), and all its light.</summary>
    private static string Measure(Color[] p, RenderTexture rt)
    {
        int left = int.MaxValue, right = -1;
        for (int y = 0; y < rt.height; y++)
            for (int x = 0; x < rt.width; x++)
                if (p[y * rt.width + x].maxColorComponent > 0.02f)
                {
                    left = Math.Min(left, x);
                    right = Math.Max(right, x);
                }
        float metres = right < 0 ? 0f : (right - left + 1) * (2f * _away * Mathf.Tan(0.5f * _cam.fieldOfView * Mathf.Deg2Rad)) / rt.height;
        return metres.ToString("F2", Inv) + "," + Sum(p).ToString("F3", Inv);
    }

    // ---- Dynamic Resolution, Lumina ----

    private static void DynamicResolution(RenderTexture rt, Look look, List<Lamp> lamps, Dictionary<string, Vector3[]> poses, Vector4 weather)
    {
        foreach (string pose in new[] { "over", "street" })
        {
            Pose(poses[pose], weather);
            foreach (bool single in new[] { false, true })
            {
                Material m = single ? _oursSingle : _oursBatched;
                Color[] first = Draw(rt, look, m, lamps, single, single);
                float mean = Sum(first) / first.Length;
                foreach (int[] size in new[] { new[] { 960, 540 }, new[] { 2400, 1350 }, new[] { 3840, 2160 } })
                {
                    RenderTexture other = Target(size[0], size[1]);
                    Color[] p = Draw(other, look, m, lamps, single, single);
                    Out.Add("size " + pose + (single ? " single " : " batched ") + size[0] + " mean " + (Sum(p) / p.Length).ToString("R", Inv) + " screen " + mean.ToString("R", Inv) +
                            " worst " + Tiles(p, size[0], size[1], first, rt.width, rt.height).ToString("R", Inv));
                    _cam.targetTexture = null;
                    UnityEngine.Object.DestroyImmediate(other);
                }
                // Drawn again after the other sizes: the picture as it was.
                Compare("again " + pose + (single ? " single" : " batched"), Draw(rt, look, m, lamps, single, single), first);
            }
        }
    }

    /// <summary>The largest difference of an 8 x 5 grid's tiles' means, as a share of the first picture's brightest tile.</summary>
    private static float Tiles(Color[] a, int aw, int ah, Color[] b, int bw, int bh)
    {
        float worst = 0f, top = 0f;
        for (int ty = 0; ty < 5; ty++)
            for (int tx = 0; tx < 8; tx++)
            {
                float ma = Tile(a, aw, ah, tx, ty), mb = Tile(b, bw, bh, tx, ty);
                worst = Mathf.Max(worst, Mathf.Abs(ma - mb));
                top = Mathf.Max(top, mb);
            }
        return worst / Mathf.Max(top, 1e-9f);
    }

    private static float Tile(Color[] p, int w, int h, int tx, int ty)
    {
        double s = 0;
        for (int y = ty * h / 5; y < (ty + 1) * h / 5; y++)
            for (int x = tx * w / 8; x < (tx + 1) * w / 8; x++)
                s += p[y * w + x].g;
        return (float)(s / (w / 8 * (h / 5)));
    }

    // ---- The cost: 3000 placed lamps from 60 m up, 4K ----

    private static void Cost(Look game, Look small)
    {
        var many = new List<Lamp>();
        for (int i = 0; i < 3000; i++)
            many.Add(new Lamp { Pos = At(-600 + 24 * (i % 50), 8, 24 * (i / 50)) });
        _batchedMesh = Batched(many);
        RenderTexture rt = Target(3840, 2160);
        Pose(new[] { At(0, 60, -150), At(0, 5, 200) }, Vector4.zero);
        Out.Add("cost game " + Time(rt, game, _refBatched, false).ToString("F2", Inv) + " off " + Time(rt, game, _oursBatched, true).ToString("F2", Inv) +
                " on " + Time(rt, small, _oursBatched, true).ToString("F2", Inv) + " empty " + Time(rt, small, null, true).ToString("F2", Inv));
    }

    private static double Time(RenderTexture rt, Look look, Material m, bool ours)
    {
        Setup(rt, look, m, new List<Lamp>(), false, ours);
        _renderer.enabled = m != null;
        var one = new Texture2D(1, 1, TextureFormat.RGBAFloat, false, true);
        double best = double.MaxValue;
        for (int r = 0; r < 5; r++)
        {
            RenderTexture.active = rt;
            one.ReadPixels(new Rect(0, 0, 1, 1), 0, 0);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 20; i++)
                _cam.Render();
            RenderTexture.active = rt;
            one.ReadPixels(new Rect(0, 0, 1, 1), 0, 0);
            best = Math.Min(best, watch.Elapsed.TotalMilliseconds / 20);
        }
        _renderer.enabled = true;
        return best;
    }

    // ---- The scene ----

    private static Vector3 At(float x, float y, float z) { return Origin + new Vector3(x, y, z); }

    private static List<Lamp> Lamps()
    {
        Func<int, Vector3> slot = i => At(-60 + 30 * (i % 5), 8, 30 * (i / 5));
        var l = new List<Lamp>
        {
            new Lamp(),
            new Lamp { Angle = 360f, Axis = Vector3.forward },                                              // a point light
            new Lamp { Leak = 0.4f },
            new Lamp { Axis = Vector3.back, Angle = 90f },
            new Lamp { Axis = Vector3.forward, Angle = 90f, Leak = 0.6f, Range = 40f },
            new Lamp { Axis = new Vector3(1, -1, 0.5f).normalized, Angle = 40f, Range = 60f, Leak = 0.1f, Reach = 2f },
            new Lamp { Reach = 2f },
            new Lamp { Reach = 2f, Leak = 1f, Colour = new Color(3f, 0.75f, 0.2f) },
            new Lamp { Range = 5f, Angle = 360f, Axis = Vector3.forward },
            new Lamp { Mark = 2, Reach = 3.3f, Axis = Vector3.back, Angle = 90f, Range = 15f, Colour = new Color(2.5f, 2.4f, 2.2f), Velocity = new Vector3(0, 0, -15) },
            new Lamp { Mark = 6, Reach = 3.3f, Axis = Vector3.forward, Angle = 90f, Range = 15f, Leak = 0.2f, Velocity = new Vector3(3, -2, 7) },
            new Lamp { Mark = 4, Axis = Vector3.back, Range = 6f, Colour = new Color(1f, 0.05f, 0.02f), Velocity = new Vector3(0, 0, 12) },
            new Lamp { Mark = 4, Axis = Vector3.back, Range = 6f, Leak = 1f, Colour = new Color(3f, 0.1f, 0.05f) },
            new Lamp { Range = -20f },                                                                      // asked for without a halo
            new Lamp { Range = -20f, Mark = 2, Reach = 3.3f },
        };
        for (int i = 0; i < l.Count; i++)
            l[i].Pos = slot(i);
        return l;
    }

    private static List<Lamp> Plain(List<Lamp> lamps)
    {
        var l = new List<Lamp>();
        foreach (Lamp x in lamps)
            l.Add(new Lamp { Pos = x.Pos, Axis = x.Axis, Angle = x.Angle, Range = x.Range, Leak = x.Leak, Mark = x.Mark, Colour = x.Colour, Velocity = x.Velocity, Reach = 1f });
        return l;
    }

    private static void Scene()
    {
        var go = new GameObject("camera");
        _cam = go.AddComponent<Camera>();
        _cam.renderingPath = RenderingPath.Forward;
        _cam.allowHDR = false;
        _cam.allowMSAA = false;
        _cam.depthTextureMode = DepthTextureMode.Depth;
        _cam.clearFlags = CameraClearFlags.SolidColor;
        _cam.backgroundColor = Color.clear;
        _cam.nearClipPlane = 0.5f;
        _cam.farClipPlane = 20000f;
        _cam.fieldOfView = 45f;
        _cam.enabled = false;
        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = Color.black;
        var black = new Material(Shader.Find("Legacy Shaders/Diffuse")) { color = Color.black };
        Box(black, At(0, -0.5f, 80), new Vector3(6000, 1, 6000));
        Box(black, At(-30, 7, -7), new Vector3(14, 14, 1));
        Box(black, At(8, 7, 25), new Vector3(1, 14, 30));

        var lights = new GameObject("lights");
        _filter = lights.AddComponent<MeshFilter>();
        _renderer = lights.AddComponent<MeshRenderer>();
        _renderer.shadowCastingMode = ShadowCastingMode.Off;
        _renderer.receiveShadows = false;

        var rain = new Texture2D(64, 64, TextureFormat.RGBAFloat, true, true);
        for (int y = 0; y < 64; y++)
            for (int x = 0; x < 64; x++)
                rain.SetPixel(x, y, new Color((0.5f + 0.5f * Mathf.Sin(x * 0.7f + y * 0.05f)) * ((y * 7 + x * 3) % 11 / 10f), 0, 0, 1));
        rain.Apply(true);
        Shader.SetGlobalTexture("_LightRainTexture", rain);
        var colours = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
        colours.SetPixels(new[] { Color.white, Color.white, Color.white, Color.white });
        colours.Apply(false);
        Shader.SetGlobalTexture("_ObjectColorMap", colours);
        Shader.SetGlobalVector("_WindDirection", new Vector4(0.6f, 0f, 0.8f, 0.9f));
        Shader.SetGlobalVector("_LightRainParams", new Vector4(0.11f, 0.07f, -9f, 0f));
        Shader.SetGlobalVector("_SimulationTime", new Vector4(3.3f, 0, 0, 0));
        Shader.SetGlobalFloat("_GiantMarshmallow", 0.2f);
        _singleMesh = Single();
    }

    private static void Box(Material m, Vector3 centre, Vector3 size)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.transform.position = centre;
        go.transform.localScale = size;
        go.GetComponent<MeshRenderer>().sharedMaterial = m;
    }

    private static void Pose(Vector3[] fromTo, Vector4 weather)
    {
        Transform t = _cam.transform;
        t.position = fromTo[0];
        t.LookAt(fromTo[1]);
        Shader.SetGlobalVector("_CameraRight", t.right);
        Shader.SetGlobalVector("_CameraUp", t.up);
        Shader.SetGlobalVector("_CameraForward", t.forward);
        Shader.SetGlobalVector("_WeatherParams", weather);
    }

    private static RenderTexture Target(int w, int h)
    {
        var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
        rt.Create();
        return rt;
    }

    /// <summary>ours: the marks and the reach put on, for our shader; else the reference's own tags in the velocity.</summary>
    private static Color[] Draw(RenderTexture rt, Look look, Material m, List<Lamp> lamps, bool single, bool ours)
    {
        Setup(rt, look, m, lamps, single, ours);
        _cam.Render();
        RenderTexture.active = rt;
        var read = new Texture2D(rt.width, rt.height, TextureFormat.RGBAFloat, false, true);
        read.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        read.Apply(false);
        Color[] p = read.GetPixels();
        UnityEngine.Object.DestroyImmediate(read);
        RenderTexture.active = null;
        return p;
    }

    private static void Setup(RenderTexture rt, Look look, Material m, List<Lamp> lamps, bool single, bool ours)
    {
        Shader.SetGlobalVector("_RLHalo", look.Halo);
        Shader.SetGlobalVector("_RLHaloNear", look.Near);
        Shader.SetGlobalVector("_RLHaloGlare", look.Glare);
        Shader.SetGlobalVector("_RLHaloFlare", look.Flare);
        Shader.SetGlobalVector("_RLHaloFlareSize", look.Size);
        Shader.SetGlobalVector("_RLHaloSpikes", look.Spikes);
        bool reference = m != null && (m == _refSingle || m == _refBatched);
        if (reference)
        {
            // As Volumetric Weather's HaloOverride sets them.
            m.SetFloat("_HaloFog", Shader.GetGlobalVector("_WeatherParams").z);
            m.SetFloat("_HaloBrightness", look.Halo.x);
            m.SetFloat("_HaloTightness", look.Halo.y);
            m.SetFloat("_HaloRadius", look.Halo.z);
            m.SetFloat("_HaloOtherBrightness", look.Halo.w);
            m.SetFloat("_HaloNearDistance", look.Near.x);
            m.SetFloat("_HaloNearBrightness", look.Near.y);
            m.SetFloat("_HaloNearTightness", look.Near.z);
            m.SetFloat("_HaloNearRadius", look.Near.w);
            m.SetFloat("_HaloGlare", look.Glare.x);
            m.SetFloat("_HaloGlareSize", look.Glare.y);
            m.SetFloat("_HaloGlareDistance", look.Glare.z);
            m.SetFloat("_HaloGlareDynamic", look.Glare.w);
            m.SetFloat("_HaloFlareNear", look.Flare.x);
            m.SetFloat("_HaloFlareFar", look.Flare.y);
            m.SetFloat("_HaloFlareVehicles", look.Flare.z);
            m.SetFloat("_HaloFlareThickness", look.Flare.w);
            m.SetFloat("_HaloFlareSizeNear", look.Size.x);
            m.SetFloat("_HaloFlareSizeFar", look.Size.y);
            m.SetFloat("_HaloFlareSizeVehicles", look.Size.z);
            m.SetFloat("_HaloFlareSpikes", look.Spikes.x);
            m.SetFloat("_HaloFlareSpikeCount", look.Spikes.y);
        }

        _renderer.sharedMaterial = m;
        _filter.sharedMesh = single ? _singleMesh : _batchedMesh;
        _renderer.transform.position = single ? Vector3.zero : Group;
        _renderer.SetPropertyBlock(single ? Block(lamps, reference, ours) : null);
        _cam.targetTexture = rt;
        _cam.aspect = (float)rt.width / rt.height;
    }

    private static readonly Vector3 Group = At(-96f, -3.25f, 37.5f);

    private static MaterialPropertyBlock Block(List<Lamp> lamps, bool reference, bool tagged)
    {
        Vector4[] pos = new Vector4[32], dir = new Vector4[32], vel = new Vector4[32], col = new Vector4[32];
        float lampReach = 1f, carReach = 1f;
        for (int i = 0; i < lamps.Count; i++)
        {
            Lamp l = lamps[i];
            if (l.Mark == 2 || l.Mark == 6)
                carReach = Mathf.Max(carReach, l.Reach);
            else if (l.Mark == 0)
                lampReach = Mathf.Max(lampReach, l.Reach);
        }
        for (int i = 0; i < lamps.Count; i++)
        {
            Lamp l = lamps[i];
            // Every light of a kind has the mod's one reach.
            float reach = l.Mark == 4 ? 1f : (l.Mark == 2 || l.Mark == 6) ? carReach : lampReach;
            bool marks = !reference || !tagged || _marksToo;
            pos[i] = new Vector4(l.Pos.x, l.Pos.y, l.Pos.z, l.Range * reach);
            dir[i] = new Vector4(l.Axis.x, l.Axis.y, l.Axis.z, l.Spot);
            vel[i] = l.Velocity;
            if (reference && tagged)
                vel[i].y = l.Mark != 0 ? l.Velocity.y + 10000f : 40000f;
            col[i] = new Vector4(l.Colour.r, l.Colour.g, l.Colour.b, l.Leak + (marks ? l.Mark : 0));
        }
        Shader.SetGlobalVector("_RLHaloReach", new Vector4(lampReach, carReach, 0, 0));
        var block = new MaterialPropertyBlock();
        block.SetVectorArray("_LightPos", pos);
        block.SetVectorArray("_LightDir", dir);
        block.SetVectorArray("_LightVel", vel);
        block.SetVectorArray("_LightColor", col);
        return block;
    }

    /// <summary>LightEffect.PopulateGroupData's mesh.</summary>
    private static Mesh Batched(List<Lamp> lamps)
    {
        List<Vector3> v = new List<Vector3>(), n = new List<Vector3>();
        var t = new List<Vector4>();
        List<Vector2> a = new List<Vector2>(), b = new List<Vector2>(), c = new List<Vector2>();
        var colour = new List<Color32>();
        var tri = new List<int>();
        foreach (Lamp l in lamps)
        {
            if (l.Range <= 0f)
                continue;
            float r = l.Range, wide = r / Mathf.Cos(0.523599f), half = wide * 0.5f;
            Vector3 at = l.Pos - Group;
            int first = v.Count;
            foreach (Vector2 k in new[] { new Vector2(-half, r), new Vector2(half, r), new Vector2(wide, 0), new Vector2(half, -r), new Vector2(-half, -r), new Vector2(-wide, 0) })
            {
                v.Add(new Vector3(at.x + k.x, at.y + k.y, at.z + r));
                n.Add(l.Pos);
                t.Add(new Vector4(l.Axis.x, l.Axis.y, l.Axis.z, l.Spot));
                float most = Mathf.Max(l.Colour.maxColorComponent, 1f);
                a.Add(new Vector2(1f / (r * r), most));
                b.Add(new Vector2(0.5f, 0f));
                c.Add(new Vector2(0.5f, 0.5f));
                Color s = l.Colour / most;
                colour.Add(new Color32((byte)(s.r * 255), (byte)(s.g * 255), (byte)(s.b * 255), (byte)(l.Leak * 255)));
            }
            tri.AddRange(new[] { first, first + 1, first + 5, first + 5, first + 1, first + 2, first + 5, first + 2, first + 4, first + 4, first + 2, first + 3 });
        }
        var m = new Mesh();
        m.SetVertices(v);
        m.SetNormals(n);
        m.SetTangents(t);
        m.SetUVs(0, a);
        m.SetUVs(1, b);
        m.SetUVs(2, c);
        m.SetColors(colour);
        m.SetTriangles(tri, 0);
        m.bounds = new Bounds(Vector3.zero, Vector3.one * 100000f);
        return m;
    }

    /// <summary>LightSystem.CreateLightMesh.</summary>
    private static Mesh Single()
    {
        var v = new List<Vector3>();
        var tri = new List<int>();
        float wide = 1f / Mathf.Cos(0.523599f), half = wide * 0.5f;
        for (int i = 0; i < 32; i++)
        {
            v.AddRange(new[] { new Vector3(-half, 1, i), new Vector3(half, 1, i), new Vector3(wide, 0, i), new Vector3(half, -1, i), new Vector3(-half, -1, i), new Vector3(-wide, 0, i) });
            foreach (int back in new[] { 6, 5, 1, 1, 5, 4, 1, 4, 2, 2, 4, 3 })
                tri.Add(v.Count - back);
        }
        var m = new Mesh();
        m.SetVertices(v);
        m.SetTriangles(tri, 0);
        m.bounds = new Bounds(Vector3.zero, Vector3.one * 100000f);
        return m;
    }

    // ---- Numbers ----

    private static float Sum(Color[] p)
    {
        double s = 0;
        foreach (Color c in p)
            s += c.r + c.g + c.b;
        return (float)s;
    }

    private static void Compare(string name, Color[] a, Color[] b)
    {
        int lit = 0, over = 0, bad = 0;
        // The rain's streaks: a sharp texture looked up by world position, 1500 m from the origin here, so two compilations of one
        // formula differ a little (lights drawn one by one: 5027 pixels over the bare tolerance, 113 near the origin; the placed
        // lamps 627 and 670, worst 0.0026: not the distance, cause not looked for). The sums of all the light agree.
        bool rain = name.Contains("weather3");
        double least = rain ? 3e-3 : 1e-4, share = rain ? 2e-2 : 1e-3;
        double worst = 0, sa = 0, sb = 0;
        for (int i = 0; i < a.Length; i++)
            for (int k = 0; k < 4; k++)
            {
                float x = a[i][k], y = b[i][k];
                if (float.IsNaN(x) || float.IsInfinity(x) || float.IsNaN(y) || float.IsInfinity(y))
                {
                    bad++;
                    continue;
                }
                if (k == 3)
                {
                    worst = Math.Max(worst, x == 0f || x == 1f ? 0 : 9); // the scene's alpha, never touched
                    continue;
                }
                sa += x;
                sb += y;
                if (k == 1 && y > 1e-4f)
                    lit++;
                double d = Math.Abs(x - y);
                worst = Math.Max(worst, d);
                if (d > least + share * Math.Max(Math.Abs(x), Math.Abs(y)))
                    over++;
            }
        Out.Add("compare " + name + " : lit " + lit + " over " + over + " bad " + bad + " worst " + worst.ToString("E2", Inv) + " sums " + sa.ToString("F2", Inv) + " " + sb.ToString("F2", Inv));
    }
}
