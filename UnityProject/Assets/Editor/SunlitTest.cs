using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// The sunlit detail (RealLight/Sunlit) drawn as SunlitLayer.cs draws it, on a legacy deferred HDR camera with Light and Shade's
/// lighting pass and shadow collector: a street of textured surfaces (brick, plaster, asphalt, slabs, grass, glass, metal) under a
/// sun with a shadow strength of 0.8. tools\test-sunlit.ps1 writes sunlit-test-input.txt ("global <name> x y z w", "sun r g b elevation
/// azimuth", "size w h", "case <name> <what>") and reads the pictures back: each case is
/// written as raw floats to sunlit-<case>.bin (int width, int height, then r g b a from the bottom row).
///   Unity.exe -batchmode -quit -projectPath . -executeMethod SunlitTest.Run
/// </summary>
public static class SunlitTest
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static Material _sunlit;
    private static Mesh _quad;
    private static CommandBuffer _layer;
    private static Material _unknown;

    private static float F(string s) { return float.Parse(s, Inv); }

    // The engine's own gamma for a light: sRGB up to 1, a power of 2.2 above (ColourSpace.LinearToGamma).
    private static float Gamma(float v) { return v < 1f ? Mathf.LinearToGammaSpace(v) : Mathf.Pow(v, 1f / 2.2f); }

    public static void Run()
    {
        string dir = Directory.GetCurrentDirectory();
        var o = new StringBuilder();
        BuiltinShaderType[] types = { BuiltinShaderType.LegacyDeferredLighting, BuiltinShaderType.ScreenSpaceShadows };
        var modes = new BuiltinShaderMode[2];
        var shaders = new Shader[2];
        for (int k = 0; k < 2; k++)
        {
            modes[k] = GraphicsSettings.GetShaderMode(types[k]);
            shaders[k] = GraphicsSettings.GetCustomShader(types[k]);
        }

        try
        {
            PlayerSettings.colorSpace = ColorSpace.Linear;
            GraphicsSettings.lightsUseLinearIntensity = false;
            QualitySettings.shadows = ShadowQuality.All;
            QualitySettings.shadowResolution = ShadowResolution.VeryHigh;
            QualitySettings.shadowProjection = ShadowProjection.StableFit;
            QualitySettings.shadowCascades = 4;
            QualitySettings.shadowDistance = 400f;
            RenderSettings.fog = false;
            RenderSettings.skybox = null;
            string[] passes = { "Assets/RealLight/SunLight.shader", "Assets/RealLight/SunShadows.shader" };
            for (int k = 0; k < 2; k++)
            {
                GraphicsSettings.SetCustomShader(types[k], AssetDatabase.LoadAssetAtPath<Shader>(passes[k]));
                GraphicsSettings.SetShaderMode(types[k], BuiltinShaderMode.UseCustom);
            }

            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/RealLight/Sunlit.shader");
            o.AppendLine("shader " + (shader != null ? shader.name + " supported=" + shader.isSupported + " passes=" + new Material(shader).passCount : "MISSING"));
            _sunlit = new Material(shader);
            _quad = new Mesh();
            _quad.vertices = new[] { new Vector3(-1f, -1f, 0f), new Vector3(1f, -1f, 0f), new Vector3(1f, 1f, 0f), new Vector3(-1f, 1f, 0f) };
            _quad.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            _quad.bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f);

            var camObject = new GameObject("camera");
            Camera cam = camObject.AddComponent<Camera>();
            cam.renderingPath = RenderingPath.DeferredLighting;
            cam.allowHDR = true;
            cam.allowMSAA = false;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.8f, 0.9f, 1f, 1f);
            cam.nearClipPlane = 0.5f;
            cam.farClipPlane = 2000f;
            cam.fieldOfView = 45f;
            var sunObject = new GameObject("sun");
            Light sun = sunObject.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = 0.8f;
            sun.shadowBias = 0f;
            sun.shadowNormalBias = 0.4f;
            Scene();

            int w = 960, h = 540;
            bool ldr = false;
            foreach (string line in File.ReadAllLines(Path.Combine(dir, "sunlit-test-input.txt")))
            {
                string[] p = line.Split(' ');
                if (p[0] == "global")
                    Shader.SetGlobalVector(p[1], new Vector4(F(p[2]), F(p[3]), F(p[4]), F(p[5])));
                else if (p[0] == "float")
                    Shader.SetGlobalFloat(p[1], F(p[2]));
                else if (p[0] == "amb")
                {
                    // L0, up and toward the sun: enough to tell the walls apart.
                    var amb = new Vector4[9];
                    amb[0] = new Vector4(F(p[1]), F(p[2]), F(p[3]), 0f);
                    amb[1] = new Vector4(F(p[4]), F(p[5]), F(p[6]), 0f);
                    Shader.SetGlobalVectorArray("_RLAmb", amb);
                }
                else if (p[0] == "sun")
                {
                    float e = F(p[4]) * Mathf.Deg2Rad, az = F(p[5]) * Mathf.Deg2Rad;
                    Vector3 to = new Vector3(Mathf.Sin(az) * Mathf.Cos(e), Mathf.Sin(e), Mathf.Cos(az) * Mathf.Cos(e));
                    sunObject.transform.rotation = Quaternion.LookRotation(-to);
                    // The engine takes (colour x intensity) to linear.
                    float top = Gamma(Mathf.Max(F(p[1]), Mathf.Max(F(p[2]), F(p[3])), 1e-4f));
                    sun.intensity = top;
                    sun.color = new Color(Gamma(F(p[1])) / top, Gamma(F(p[2])) / top, Gamma(F(p[3])) / top);
                    Shader.SetGlobalVector("_RLSunlitSun", new Vector4(F(p[1]), F(p[2]), F(p[3]), 1f - sun.shadowStrength));
                    Vector4 d = Shader.GetGlobalVector("_RLSunlitDir");
                    Shader.SetGlobalVector("_RLSunlitDir", new Vector4(to.x, to.y, to.z, d.w));
                    Shader.SetGlobalVector("_RLAureoleDir", new Vector4(to.x, to.y, to.z, 0f));
                }
                else if (p[0] == "most")
                {
                    Vector4 d = Shader.GetGlobalVector("_RLSunlitDir");
                    Shader.SetGlobalVector("_RLSunlitDir", new Vector4(d.x, d.y, d.z, F(p[1])));
                }
                else if (p[0] == "size")
                {
                    w = int.Parse(p[1], Inv);
                    h = int.Parse(p[2], Inv);
                }
                else if (p[0] == "cookie")
                {
                    // The clouds' shadow as Volumetric Weather casts it: the sun's cookie, here one value everywhere.
                    float t = F(p[1]);
                    var c = new Texture2D(4, 4, TextureFormat.RGBAHalf, false, true) { wrapMode = TextureWrapMode.Repeat };
                    var v = new Color[16];
                    for (int k = 0; k < 16; k++)
                        v[k] = new Color(t, t, t, t);
                    c.SetPixels(v);
                    c.Apply();
                    sun.cookie = t < 1f ? c : null;
                    sun.cookieSize = 1000f;
                }
                else if (p[0] == "glass")
                    _unknown.SetFloat("_Reflect", F(p[1]));
                else if (p[0] == "strength")
                    sun.shadowStrength = F(p[1]);
                else if (p[0] == "bias")
                    sun.shadowBias = F(p[1]);
                else if (p[0] == "ldr")
                    ldr = p[1] == "1";
                else if (p[0] == "view")
                {
                    camObject.transform.position = new Vector3(F(p[1]), F(p[2]), F(p[3]));
                    camObject.transform.LookAt(new Vector3(F(p[4]), F(p[5]), F(p[6])));
                    cam.fieldOfView = F(p[7]);
                }
                else if (p[0] == "jitter")
                {
                    // The anti-aliasing's shift of the picture, in pixels (0 0: none).
                    cam.ResetProjectionMatrix();
                    cam.aspect = (float)w / h;
                    if (F(p[1]) != 0f || F(p[2]) != 0f)
                    {
                        Matrix4x4 m = cam.projectionMatrix;
                        m.m02 += 2f * F(p[1]) / w;
                        m.m12 += 2f * F(p[2]) / h;
                        cam.projectionMatrix = m;
                    }
                }
                else if (p[0] == "dr")
                    o.AppendLine(Dr(cam, w, h));
                else if (p[0] == "time")
                    o.AppendLine(Time(cam, w, h));
                else if (p[0] == "case")
                {
                    cam.allowHDR = !ldr;
                    Shader.SetGlobalFloat("_RLLightLdr", ldr ? 1f : 0f);
                    Draw(cam, w, h, p[2] != "off", p[2] == "nolight", Path.Combine(dir, "sunlit-" + p[1] + ".bin"));
                    o.AppendLine("drawn " + p[1] + " " + w + " " + h);
                }
            }
        }
        catch (Exception e)
        {
            o.AppendLine("EXCEPTION " + e);
        }
        finally
        {
            for (int k = 0; k < 2; k++)
            {
                GraphicsSettings.SetCustomShader(types[k], shaders[k]);
                GraphicsSettings.SetShaderMode(types[k], modes[k]);
            }
        }

        File.WriteAllText(Path.Combine(dir, "sunlit-test-output.txt"), o.ToString());
    }

    private static void Draw(Camera cam, int w, int h, bool on, bool noCopy, string path)
    {
        var target = new RenderTexture(w, h, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        cam.targetTexture = target;
        cam.aspect = (float)w / h;
        var lightCopy = new RenderTexture(w, h, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { filterMode = FilterMode.Point };
        lightCopy.Create();
        var before = new CommandBuffer { name = "light copy" };
        before.Blit(BuiltinRenderTextureType.PrepassLight, lightCopy);
        before.SetGlobalTexture("_RLLightCopy", lightCopy);
        before.SetGlobalFloat("_RLLightKept", noCopy ? 0f : 1f);
        CommandBuffer layer = _layer ?? (_layer = Layer()); // one buffer for every size, as the mod keeps it
        cam.AddCommandBuffer(CameraEvent.BeforeFinalPass, before);
        if (on)
            cam.AddCommandBuffer(CameraEvent.AfterFinalPass, layer);
        cam.Render();
        cam.RemoveAllCommandBuffers();
        var read = new Texture2D(w, h, TextureFormat.RGBAFloat, false, true);
        RenderTexture.active = target;
        read.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
        RenderTexture.active = null;
        Color[] c = read.GetPixels();
        using (var f = new BinaryWriter(File.Create(path)))
        {
            f.Write(w);
            f.Write(h);
            var bytes = new byte[c.Length * 16];
            var v = new float[c.Length * 4];
            for (int i = 0; i < c.Length; i++)
            {
                v[i * 4] = c[i].r;
                v[i * 4 + 1] = c[i].g;
                v[i * 4 + 2] = c[i].b;
                v[i * 4 + 3] = c[i].a;
            }
            Buffer.BlockCopy(v, 0, bytes, 0, bytes.Length);
            f.Write(bytes);
        }
        cam.targetTexture = null;
        UnityEngine.Object.DestroyImmediate(target);
        UnityEngine.Object.DestroyImmediate(lightCopy);
        UnityEngine.Object.DestroyImmediate(read);
        before.Release();
    }

    // Dynamic Resolution's and Lumina's way (DrProbeDummy): the game's camera, disabled, drawn by a stand-in into targets of three
    // sizes in ONE frame, twice over, the layer's one buffer and the light copy's (the camera's own size) staying on it. Each target
    // against the camera drawn plainly at that size: the pixels that differ.
    private static string Dr(Camera cam, int w, int h)
    {
        int[] ws = { w / 2, w, w * 3 / 2 }, hs = { h / 2, h, h * 3 / 2 };
        int copy = Shader.PropertyToID("_RLLightCopy");
        var before = new CommandBuffer { name = "light copy" };
        before.GetTemporaryRT(copy, -1, -1, 0, FilterMode.Point, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        before.Blit(BuiltinRenderTextureType.PrepassLight, copy);
        before.SetGlobalFloat("_RLLightKept", 1f);
        CommandBuffer layer = _layer ?? (_layer = Layer());
        cam.AddCommandBuffer(CameraEvent.BeforeFinalPass, before);
        cam.AddCommandBuffer(CameraEvent.AfterFinalPass, layer);
        var plain = new Color[3][];
        var targets = new RenderTexture[3];
        for (int k = 0; k < 3; k++)
        {
            targets[k] = new RenderTexture(ws[k], hs[k], 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            cam.targetTexture = targets[k];
            cam.aspect = (float)w / h;
            cam.Render();
            plain[k] = Pixels(targets[k]);
        }
        cam.RemoveCommandBuffer(CameraEvent.AfterFinalPass, layer);
        cam.targetTexture = targets[1];
        cam.Render();
        int moved = Differ(plain[1], Pixels(targets[1]));
        cam.targetTexture = null;
        cam.AddCommandBuffer(CameraEvent.AfterFinalPass, layer);

        cam.enabled = false;
        var standObject = new GameObject("stand-in");
        Camera stand = standObject.AddComponent<Camera>();
        stand.cullingMask = 0;
        stand.depth = -3f;
        stand.clearFlags = CameraClearFlags.Nothing;
        var screen = new RenderTexture(w, h, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        stand.targetTexture = screen;
        DrProbeDummy dummy = standObject.AddComponent<DrProbeDummy>();
        dummy.Game = cam;
        dummy.Targets = targets;
        var s = new StringBuilder("dr");
        for (int frame = 0; frame < 2; frame++)
        {
            foreach (RenderTexture t in targets)
            {
                RenderTexture.active = t;
                GL.Clear(true, true, Color.magenta);
                RenderTexture.active = null;
            }
            stand.Render();
            for (int k = 0; k < 3; k++)
                s.Append(" " + ws[k] + "x" + hs[k] + ":" + Differ(plain[k], Pixels(targets[k])));
        }
        cam.enabled = true;
        cam.RemoveAllCommandBuffers();
        cam.targetTexture = null;
        string line = s + " ran " + dummy.Ran + " layer " + moved;
        UnityEngine.Object.DestroyImmediate(standObject);
        UnityEngine.Object.DestroyImmediate(screen);
        foreach (RenderTexture t in targets)
            UnityEngine.Object.DestroyImmediate(t);
        before.Release();
        return line;
    }

    private static Color[] Pixels(RenderTexture t)
    {
        var read = new Texture2D(t.width, t.height, TextureFormat.RGBAFloat, false, true);
        RenderTexture.active = t;
        read.ReadPixels(new Rect(0, 0, t.width, t.height), 0, 0, false);
        RenderTexture.active = null;
        Color[] c = read.GetPixels();
        UnityEngine.Object.DestroyImmediate(read);
        return c;
    }

    private static int Differ(Color[] a, Color[] b)
    {
        int n = 0;
        for (int i = 0; i < a.Length; i++)
            if (!a[i].r.Equals(b[i].r) || !a[i].g.Equals(b[i].g) || !a[i].b.Equals(b[i].b))
                n++;
        return n;
    }

    // What the layer costs: the same picture with and without it, in turns, the card made to finish each time.
    private static string Time(Camera cam, int w, int h)
    {
        var target = new RenderTexture(w, h, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        var lightCopy = new RenderTexture(w, h, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        var dot = new Texture2D(1, 1, TextureFormat.RGBAFloat, false, true);
        cam.targetTexture = target;
        var before = new CommandBuffer { name = "light copy" };
        before.Blit(BuiltinRenderTextureType.PrepassLight, lightCopy);
        before.SetGlobalTexture("_RLLightCopy", lightCopy);
        before.SetGlobalFloat("_RLLightKept", 1f);
        cam.AddCommandBuffer(CameraEvent.BeforeFinalPass, before);
        var ms = new[] { new List<double>(), new List<double>() };
        for (int k = 0; k < 400; k++)
        {
            if (k % 2 == 1)
                cam.AddCommandBuffer(CameraEvent.AfterFinalPass, _layer);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            for (int j = 0; j < 4; j++)
                cam.Render();
            RenderTexture.active = target;
            dot.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false);
            RenderTexture.active = null;
            if (k >= 40)
                ms[k % 2].Add(clock.Elapsed.TotalMilliseconds / 4.0);
            if (k % 2 == 1)
                cam.RemoveCommandBuffer(CameraEvent.AfterFinalPass, _layer);
        }
        cam.RemoveAllCommandBuffers();
        cam.targetTexture = null;
        ms[0].Sort();
        ms[1].Sort();
        double off = ms[0][ms[0].Count / 2], on = ms[1][ms[1].Count / 2];
        return string.Format(Inv, "time {0} {1} without {2:F3} with {3:F3} the layer {4:F3} ms", w, h, off, on, on - off);
    }

    // SunlitLayer.Build's buffer.
    private static CommandBuffer Layer()
    {
        int half = Shader.PropertyToID("_RLSunlitHalf"), map = Shader.PropertyToID("_RLSunlitMap");
        var cb = new CommandBuffer { name = "RealLight sunlit" };
        cb.GetTemporaryRT(half, -2, -2, 0, FilterMode.Bilinear, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        cb.Blit(BuiltinRenderTextureType.CameraTarget, half, _sunlit, 0);
        cb.GetTemporaryRT(map, -1, -1, 0, FilterMode.Point, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        cb.Blit(BuiltinRenderTextureType.CameraTarget, map, _sunlit, 1);
        cb.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
        cb.DrawMesh(_quad, Matrix4x4.identity, _sunlit, 0, 2);
        cb.ReleaseTemporaryRT(half);
        cb.ReleaseTemporaryRT(map);
        return cb;
    }

    private static Material Surface(float r, float g, float b, float pattern, float relief, float alpha, float reflect)
    {
        var m = new Material(AssetDatabase.LoadAssetAtPath<Shader>("Assets/Bench/SunlitSurface.shader"));
        m.SetColor("_Color", new Color(Mathf.LinearToGammaSpace(r), Mathf.LinearToGammaSpace(g), Mathf.LinearToGammaSpace(b)));
        m.SetFloat("_Pattern", pattern);
        m.SetFloat("_Relief", relief);
        m.SetFloat("_NormalAlpha", alpha);
        m.SetFloat("_Reflect", reflect);
        return m;
    }

    private static GameObject Box(Vector3 at, Vector3 size, Material m)
    {
        GameObject b = GameObject.CreatePrimitive(PrimitiveType.Cube);
        b.transform.position = at;
        b.transform.localScale = size;
        b.GetComponent<Renderer>().sharedMaterial = m;
        return b;
    }

    // A street running away from the camera (z): the sunny side's walls on the left (x < 0, facing +x), a tower on the right that
    // lays its shadow over the road and part of them.
    private static void Scene()
    {
        // Flat greys lying in the open, for the law in numbers (the view "swatches").
        float[] greys = { 0.05f, 0.1f, 0.2f, 0.4f, 0.8f };
        for (int k = 0; k < greys.Length; k++)
            Box(new Vector3(200f + k * 10f, 0f, 0f), new Vector3(10f, 1f, 10f), Surface(greys[k], greys[k], greys[k], 0f, 0f, 1f, 0f));
        // A highlight rising along x, 0 to 6 stops, on a grey.
        Box(new Vector3(220f, 0f, 14f), new Vector3(40f, 1f, 8f), Surface(0.15f, 0.15f, 0.15f, 6f, 0f, 1f, 1f));
        // Paint without bumps, bumps without paint.
        Box(new Vector3(212f, 0f, -14f), new Vector3(16f, 1f, 8f), Surface(0.2f, 0.2f, 0.2f, 4f, 0f, 1f, 0f));
        Box(new Vector3(230f, 0f, -14f), new Vector3(16f, 1f, 8f), Surface(0.2f, 0.2f, 0.2f, 7f, 1f, 1f, 0f));
        Material asphalt = Surface(0.06f, 0.058f, 0.055f, 3f, 0.5f, 1f, 0f);
        Material slabs = Surface(0.2f, 0.185f, 0.165f, 4f, 1f, 1f, 0f);
        Material grass = Surface(0.06f, 0.1f, 0.03f, 5f, 1f, 1f, 0f);
        Material sand = Surface(0.33f, 0.26f, 0.18f, 5f, 0.4f, 1f, 0f);
        Material brick = Surface(0.2f, 0.08f, 0.05f, 1f, 1f, 1f, 0f);
        Material plaster = Surface(0.4f, 0.35f, 0.27f, 2f, 1f, 1f, 0f);
        Material white = Surface(0.62f, 0.61f, 0.58f, 2f, 1f, 1f, 0f);
        Material blue = Surface(0.05f, 0.14f, 0.3f, 2f, 0.5f, 1f, 0f);
        Material stone = Surface(0.27f, 0.245f, 0.2f, 4f, 1f, 1f, 0f);
        Material leaves = Surface(0.05f, 0.09f, 0.025f, 5f, 3f, 0f, 0f);
        // Channel alphas (Materials.ChannelRoughness): 1 - 0.16 (1 - roughness) / 0.9 for a dielectric; a metal's a sixth lower.
        Material glass = Surface(0.03f, 0.035f, 0.04f, 0f, 0f, 1f - 0.16f * (1f - 0.12f) / 0.9f, 0.9f);
        _unknown = Surface(0.03f, 0.035f, 0.04f, 0f, 0f, 1f, 0.9f);
        Box(new Vector3(0f, -0.5f, 40f), new Vector3(9f, 1f, 160f), asphalt);
        Box(new Vector3(-6f, -0.4f, 40f), new Vector3(3f, 1.1f, 160f), slabs);
        Box(new Vector3(6f, -0.4f, 40f), new Vector3(3f, 1.1f, 160f), slabs);
        Box(new Vector3(17f, -0.5f, 10f), new Vector3(19f, 1f, 60f), grass);
        Box(new Vector3(60f, -0.6f, 40f), new Vector3(120f, 1f, 200f), sand);
        // White road paint.
        for (int k = 0; k < 20; k++)
            Box(new Vector3(0f, 0.005f, k * 6f - 10f), new Vector3(0.15f, 0.02f, 3f), white);
        Material[] fronts = { plaster, brick, white, stone, blue, plaster, brick };
        for (int k = 0; k < fronts.Length; k++)
        {
            float z = -4f + k * 9f;
            Box(new Vector3(-12.5f, 6f, z), new Vector3(10f, 12f, 8.98f), fronts[k]);
            // A cornice, sills and windows set on the front.
            Box(new Vector3(-7.3f, 11.6f, z), new Vector3(0.6f, 0.5f, 8.98f), white);
            for (int f = 0; f < 3; f++)
                for (int c = -1; c <= 1; c++)
                {
                    float y = 2.2f + f * 3.4f;
                    Box(new Vector3(-7.46f, y, z + c * 2.7f), new Vector3(0.04f, 1.8f, 1.1f), (f + c) % 2 == 0 ? glass : _unknown);
                    Box(new Vector3(-7.38f, y - 1f, z + c * 2.7f), new Vector3(0.3f, 0.15f, 1.4f), white);
                }
        }
        // A smooth face away from the sun.
        Box(new Vector3(13f, 9f, 17.98f), new Vector3(7.8f, 17.8f, 0.04f), Surface(0.27f, 0.245f, 0.2f, 0f, 0f, 1f, 0f));
        // A pixel that is no number, as any shader in the game can give one.
        Material bad = Surface(0.2f, 0.2f, 0.2f, 0f, 0f, 1f, float.NaN);
        Box(new Vector3(-3f, 0.05f, 6f), new Vector3(0.3f, 0.1f, 0.3f), bad);
        Box(new Vector3(13f, 9f, 22f), new Vector3(8f, 18f, 8f), stone);
        for (int k = 0; k < 3; k++)
        {
            GameObject tree = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            tree.transform.position = new Vector3(6.2f, 3.6f, 2f + k * 8f);
            tree.transform.localScale = new Vector3(3f, 3.4f, 3f);
            tree.GetComponent<Renderer>().sharedMaterial = leaves;
            Box(new Vector3(6.2f, 1f, 2f + k * 8f), new Vector3(0.3f, 2f, 0.3f), brick);
        }
    }
}
