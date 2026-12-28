using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;

/// <summary>
/// CloudCover.DarkenHaze (2026-12-28) of the mod's own DLL on a renderer drawn with Volumetric Weather's own cloud shader
/// (its Windows bundle): with the haze darkened by the property block set in Camera.onPreCull, the picture is the one its
/// material would give with that light, in that very render; taken off, the picture from before; the material untouched.
/// Three target sizes, two renders in a row at two sizes, the camera disabled (as Dynamic Resolution and Lumina draw it).
/// Run by tools\test-haze-night.ps1.
/// </summary>
public static class HazeNightTest
{
    private const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly List<string> Out = new List<string>();
    private static int _wrong;
    private static Camera _camera;

    public static void Run()
    {
        try { Go(); }
        catch (Exception e) { Out.Add("EXCEPTION " + e.ToString().Replace("\r", "").Replace("\n", " | ")); }
        File.WriteAllLines("haze-output.txt", Out.ToArray());
    }

    private static void Go()
    {
        string managed = Environment.GetEnvironmentVariable("HAZE_GAME"), ls = Environment.GetEnvironmentVariable("HAZE_LS");
        var dirs = new[] { managed, Path.GetDirectoryName(ls) };
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
        {
            foreach (string d in dirs)
            {
                string f = Path.Combine(d, new AssemblyName(e.Name).Name + ".dll");
                if (File.Exists(f))
                    return Assembly.LoadFrom(f);
            }
            return null;
        };
        Assembly us = Assembly.LoadFrom(ls);
        // Never the game's own log.
        us.GetType("RealLight.Log").GetField("_path", All).SetValue(null, Path.GetFullPath("ls.log"));

        AssetBundle bundle = AssetBundle.LoadFromFile(Environment.GetEnvironmentVariable("HAZE_BUNDLE"));
        Shader shader = null;
        foreach (Shader s in bundle.LoadAllAssets<Shader>())
            if (s.name == "VolumetricClouds/CloudRaymarch")
                shader = s;
        Check("Volumetric Weather's cloud shader loads and runs here", shader != null && shader.isSupported, shader != null ? shader.name : "none");

        var m = new Material(shader);
        m.SetFloat("_CloudBottom", 1500f);
        m.SetFloat("_CloudTop", 2300f);
        m.SetFloat("_MaxDistance", 30000f);
        m.SetFloat("_UseDepth", 1f);
        m.SetFloat("_Steps", 16f);
        m.SetVector("_SunDir", new Vector4(0f, 0.6f, 0.8f, 0f));
        m.SetVector("_SunColor", new Vector4(0.10f, 0.11f, 0.13f, 0f));
        m.SetVector("_AmbientColor", new Vector4(0.02f, 0.02f, 0.03f, 0f));
        Vector4 haze = new Vector4(0.844f, 0f, 0.15f, 1.5f);
        m.SetVector("_HorizonHaze", haze);

        GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        box.transform.localScale = Vector3.one * 9000f;
        box.transform.position = new Vector3(0f, 100f, 0f);
        MeshRenderer renderer = box.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = m;
        // Something for the depth texture, out of the way.
        GameObject thing = GameObject.CreatePrimitive(PrimitiveType.Cube);
        thing.transform.position = new Vector3(-9f, 90f, 20f);
        thing.GetComponent<MeshRenderer>().sharedMaterial = new Material(Shader.Find("Legacy Shaders/Diffuse"));

        var eye = new GameObject("game camera");
        _camera = eye.AddComponent<Camera>();
        _camera.enabled = false;
        _camera.renderingPath = RenderingPath.DeferredLighting;
        _camera.allowHDR = true;
        _camera.nearClipPlane = 1f;
        _camera.farClipPlane = 20000f;
        _camera.fieldOfView = 40f;
        _camera.clearFlags = CameraClearFlags.SolidColor;
        _camera.backgroundColor = Color.black;
        _camera.depthTextureMode = DepthTextureMode.Depth;
        eye.transform.position = new Vector3(0f, 100f, 0f);
        eye.transform.rotation = Quaternion.Euler(-4f, 0f, 0f);

        Type coverType = us.GetType("RealLight.Lighting.CloudCover");
        object cover = Activator.CreateInstance(coverType);
        coverType.GetField("_vwRunning", All).SetValue(cover, true);
        coverType.GetField("_volume", All).SetValue(cover, renderer);
        MethodInfo darken = coverType.GetMethod("DarkenHaze"), leave = coverType.GetMethod("LeaveHaze"), read = coverType.GetMethod("ReadHaze");
        MethodInfo left = us.GetType("RealLight.Lighting.Horizon").GetMethod("NightHazeLeft");

        int[][] sizes = { new[] { 640, 360 }, new[] { 400, 224 }, new[] { 960, 540 } };
        foreach (double at in new[] { 0.15, 0.62, 0.9 })
        {
            float share = (float)(double)left.Invoke(null, new object[] { at, -40.0, 0.0, 1400.0 });
            foreach (int[] size in sizes)
            {
                string name = (at * 100).ToString("F0") + "% cover at " + size[0] + "x" + size[1];
                leave.Invoke(cover, null);
                Color[] before = Draw(size);
                m.SetVector("_HorizonHaze", new Vector4(haze.x, haze.y, haze.z, haze.w * share));
                Color[] wanted = Draw(size);
                m.SetVector("_HorizonHaze", haze);
                darken.Invoke(cover, new object[] { _camera, at, -40.0, 0.0 });
                // The first render after the switch, and one more at once.
                Color[] now = Draw(size), again = Draw(size);
                double off = Most(now, wanted), off2 = Most(again, wanted), change = Most(before, wanted);
                Check(name + ": the haze at " + (share * 100).ToString("F0") + "% of its light, in that render", off < 1e-4 && off2 < 1e-4 && (share > 0.999f ? change == 0 : change > 0.01),
                      "off by " + off.ToString("E1") + " / " + off2.ToString("E1") + ", the change itself " + change.ToString("F4") + "; brightest line " + Line(before).ToString("F4") + " -> " + Line(now).ToString("F4"));
                Check("  its material untouched", m.GetVector("_HorizonHaze") == haze, m.GetVector("_HorizonHaze").ToString("F3"));
                leave.Invoke(cover, null);
                Check("  taken off: as before, to the bit", Most(Draw(size), before) == 0.0, "");
            }
        }

        // Two renders in a row at two sizes (both of those mods at once), and what the sea is given is as dark.
        darken.Invoke(cover, new object[] { _camera, 0.15, -40.0, 0.0 });
        Color[] small = Draw(sizes[1]), large = Draw(sizes[2]);
        var sea = (Vector4)read.Invoke(cover, new object[] { 100f });
        Check("two sizes in a row: dark in both", Line(small) < 1e-4 && Line(large) < 1e-4, Line(small).ToString("E1") + " " + Line(large).ToString("E1"));
        Check("what the sea is given is as dark, its share kept", sea.x < 1e-6f && Math.Abs(sea.w - 0.844f * 0.35f) < 1e-4f, sea.ToString("F4"));

        // Nothing of ours: by day, at sunset and in twilight, under Cinematic, another camera, from the clouds' height.
        Color[] own = null;
        leave.Invoke(cover, null);
        own = Draw(sizes[0]);
        foreach (double[] c in new[] { new[] { 0.15, 40.0, 0.0 }, new[] { 0.15, -2.0, 0.0 }, new[] { 0.15, -9.0, 0.0 }, new[] { 0.15, -40.0, 1.0 }, new[] { 0.85, -40.0, 0.0 } })
        {
            darken.Invoke(cover, new object[] { _camera, c[0], c[1], c[2] });
            Check("as it is at " + (c[0] * 100).ToString("F0") + "% cover, the sun at " + c[1].ToString("F0") + ", Cinematic " + c[2].ToString("F0"), Most(Draw(sizes[0]), own) == 0.0, "");
        }
        darken.Invoke(cover, new object[] { _camera, 0.15, -40.0, 0.0 });
        Draw(sizes[0]);
        eye.transform.position = new Vector3(0f, 1600f, 0f);
        box.transform.position = eye.transform.position;
        Color[] high = Draw(sizes[0]);
        leave.Invoke(cover, null);
        Check("from the clouds' height up: as it is", Most(high, Draw(sizes[0])) == 0.0, "");
        Out.Add("wrong " + _wrong);
    }

    private static Color[] Draw(int[] size)
    {
        RenderTexture target = RenderTexture.GetTemporary(size[0], size[1], 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        _camera.targetTexture = target;
        _camera.Render();
        _camera.targetTexture = null;
        RenderTexture.active = target;
        var t = new Texture2D(size[0], size[1], TextureFormat.RGBAFloat, false, true);
        t.ReadPixels(new Rect(0, 0, size[0], size[1]), 0, 0);
        t.Apply();
        RenderTexture.active = null;
        RenderTexture.ReleaseTemporary(target);
        Color[] c = t.GetPixels();
        UnityEngine.Object.DestroyImmediate(t);
        return c;
    }

    private static double Most(Color[] a, Color[] b)
    {
        double most = 0;
        for (int i = 0; i < a.Length; i++)
        {
            double d = Math.Max(Math.Abs(a[i].r - b[i].r), Math.Max(Math.Abs(a[i].g - b[i].g), Math.Abs(a[i].b - b[i].b)));
            if (double.IsNaN(d))
                return double.NaN;
            most = Math.Max(most, d);
        }
        return most;
    }

    /// <summary>The brightest pixel (green).</summary>
    private static double Line(Color[] a)
    {
        double most = 0;
        foreach (Color c in a)
            most = Math.Max(most, c.g);
        return most;
    }

    private static void Check(string name, bool ok, string detail)
    {
        if (!ok)
            _wrong++;
        Out.Add((ok ? "ok    " : "WRONG ") + name + "  ->  " + detail);
    }
}
