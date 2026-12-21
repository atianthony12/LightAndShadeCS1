// tools\test-cube-faces.ps1: Light and Shade's camera-free cube faces (RealLight/Lighting/CubeFaces.cs, copied in by the
// runner) against Camera.RenderToCubemap of the same skybox material, as the sky cubes drew before (2026-12-12): every
// face, mips 0 and 2, for a busy test shader and the two real sky shaders (with a few of their globals set).
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class CubeFacesTest
{
    // CubeInputs (2026-12-18): with nothing changed a cube is kept; any one input moved, the cube is due.
    private static void Inputs(StringBuilder output)
    {
        var all = new System.Collections.Generic.List<string>(RealLight.Lighting.CubeInputs.Sky);
        all.AddRange(RealLight.Lighting.CubeInputs.Reflection);
        output.AppendLine("inputs listed " + string.Join(" ", all.ToArray()) + " " + RealLight.Lighting.CubeInputs.Sun + " " +
                          string.Join(" ", RealLight.Lighting.CubeInputs.Tables));
        var was = new System.Collections.Generic.Dictionary<string, Vector4>();
        foreach (string n in all) was[n] = Shader.GetGlobalVector(n);
        Vector4 sunWas = Shader.GetGlobalVector(RealLight.Lighting.CubeInputs.Sun);

        var inputs = new RealLight.Lighting.CubeInputs(RealLight.Lighting.CubeInputs.Reflection);
        var v = new Vector4(0.5f, 0.02f, 1.5f, 0.0005f);
        foreach (string n in all) Shader.SetGlobalVector(n, v);
        Sun(40f, 0f);
        output.AppendLine("inputs never-drawn same " + inputs.Same(100f));
        inputs.Drawn(100f);
        output.AppendLine("inputs still same " + inputs.Same(100.25f) + " " + inputs.Same(103.9f));
        output.AppendLine("inputs heartbeat same " + inputs.Same(104f));
        foreach (string n in all)
        {
            for (int c = 0; c < 4; c++)
            {
                Vector4 moved = v;
                moved[c] = v[c] * 1.01f;
                Shader.SetGlobalVector(n, moved);
                bool due = !inputs.Same(100.25f);
                moved[c] = v[c] * 1.002f;
                Shader.SetGlobalVector(n, moved);
                output.AppendLine("inputs moved " + n + "." + "xyzw"[c] + " due " + due + " kept " + inputs.Same(100.25f));
            }
            Shader.SetGlobalVector(n, v);
        }
        foreach (string n in RealLight.Lighting.CubeInputs.Tables)
        {
            Texture t = Shader.GetGlobalTexture(n);
            Shader.SetGlobalTexture(n, Texture2D.whiteTexture);
            output.AppendLine("inputs moved " + n + " due " + !inputs.Same(100.25f) + " kept True");
            Shader.SetGlobalTexture(n, t);
        }
        foreach (float height in new[] { 40f, 5f, -4f })
        {
            Sun(height, 0f);
            inputs.Drawn(100f);
            var line = new StringBuilder("inputs sun " + height.ToString(CultureInfo.InvariantCulture));
            foreach (float turn in new[] { 0f, 0.08f, 0.3f, 0.4f })
            {
                Sun(height + turn, 0f);
                line.Append(" " + turn.ToString(CultureInfo.InvariantCulture) + " " + inputs.Same(100.25f));
            }
            output.AppendLine(line.ToString());
        }
        Sun(40f, 0f);
        inputs.Drawn(100f);
        inputs.Forget();
        output.AppendLine("inputs forgotten same " + inputs.Same(100.25f));
        foreach (string n in all) Shader.SetGlobalVector(n, was[n]);
        Shader.SetGlobalVector(RealLight.Lighting.CubeInputs.Sun, sunWas);
    }

    private static void Sun(float height, float cover)
    {
        float h = height * Mathf.Deg2Rad;
        Shader.SetGlobalVector(RealLight.Lighting.CubeInputs.Sun, new Vector4(Mathf.Cos(h), Mathf.Sin(h), 0f, cover));
    }

    public static void Run()
    {
        string dir = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        var output = new StringBuilder();
        try
        {
            Inputs(output);
            Shader.SetGlobalVector("_RLReflSky", new Vector4(0.6f, 0.8f, 1.1f, 0.0f));
            Shader.SetGlobalVector("_RLReflCity", new Vector4(0.3f, 0.25f, 0.2f, 0f));
            Shader.SetGlobalVector("_RLReflGain", new Vector4(1.2f, 1.1f, 1.0f, 0f));
            Shader.SetGlobalVector("_RLSeaCloud", new Vector4(0.5f, 0.5f, 0.55f, 0.3f));
            {
                // Which direction each face's corners and centre show, in Unity's capture and in ours (decoded from the plain shader).
                var plain = new Material(AssetDatabase.LoadAssetAtPath<Shader>("Assets/Editor/CubeDirPlain.shader"));
                const int s = 16;
                var r = new RenderTexture(s, s, 16, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { dimension = UnityEngine.Rendering.TextureDimension.Cube, useMipMap = true, autoGenerateMips = true };
                r.Create();
                var g = new GameObject("probe");
                Camera c = g.AddComponent<Camera>();
                c.enabled = false; c.clearFlags = CameraClearFlags.Skybox; c.cullingMask = 0; c.allowHDR = true; c.renderingPath = RenderingPath.Forward;
                g.AddComponent<Skybox>().material = plain;
                c.RenderToCubemap(r);
                RenderTexture o2 = RealLight.Lighting.CubeFaces.Make("o", s);
                RealLight.Lighting.CubeFaces.Draw(plain, o2);
                int[][] at = { new[] { 0, 0 }, new[] { s - 1, 0 }, new[] { 0, s - 1 }, new[] { s / 2, s / 2 } };
                for (int f = 0; f < 6; f++)
                {
                    Color[] a = Face(r, f, 0), b = Face(o2, f, 0);
                    var line = new StringBuilder("probe face " + f);
                    foreach (int[] p in at)
                    {
                        Color x = a[p[1] * s + p[0]], y = b[p[1] * s + p[0]];
                        line.Append(" | (" + p[0] + "," + p[1] + ") ref " + D(x) + " ours " + D(y));
                    }
                    output.AppendLine(line.ToString());
                }
                Object.DestroyImmediate(g);
            }
            string[] names = { "Assets/Editor/CubeDirTest.shader", "Assets/RealLight/SkyReflection.shader", "Assets/RealLight/SkyLightCube.shader" };
            foreach (string name in names)
            {
                Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(name);
                if (shader == null) { output.AppendLine("missing " + name); continue; }
                var material = new Material(shader);
                foreach (int size in new[] { 128, 64 })
                {
                    var reference = new RenderTexture(size, size, 16, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
                    { dimension = UnityEngine.Rendering.TextureDimension.Cube, useMipMap = true, autoGenerateMips = true, filterMode = FilterMode.Trilinear };
                    reference.Create();
                    var go = new GameObject("capture");
                    Camera cam = go.AddComponent<Camera>();
                    cam.enabled = false;
                    cam.clearFlags = CameraClearFlags.Skybox;
                    cam.cullingMask = 0;
                    cam.allowHDR = true;
                    cam.allowMSAA = false;
                    cam.renderingPath = RenderingPath.Forward;
                    cam.nearClipPlane = 0.3f;
                    cam.farClipPlane = 1000f;
                    go.AddComponent<Skybox>().material = material;
                    bool refDrawn = cam.RenderToCubemap(reference);

                    RenderTexture ours = RealLight.Lighting.CubeFaces.Make("ours", size);
                    // Something else bound before, to see that it comes back.
                    var other = new RenderTexture(8, 8, 0);
                    RenderTexture.active = other;
                    bool drawn = RealLight.Lighting.CubeFaces.Draw(material, ours);
                    bool restored = RenderTexture.active == other;
                    // Twice: a redraw over the first.
                    drawn &= RealLight.Lighting.CubeFaces.Draw(material, ours);

                    double worst = 0.0, spread = 0.0;
                    int over = 0, total = 0;
                    for (int mip = 0; mip <= 2; mip += 2)
                    {
                        for (int f = 0; f < 6; f++)
                        {
                            Color[] a = Face(reference, f, mip), b = Face(ours, f, mip);
                            for (int i = 0; i < a.Length; i++)
                            {
                                total++;
                                double m = 0.0;
                                for (int c = 0; c < 3; c++)
                                {
                                    m = System.Math.Max(m, System.Math.Abs(a[i][c] - b[i][c]));
                                    spread = System.Math.Max(spread, System.Math.Abs(a[i][c] - a[0][c]));
                                }
                                worst = System.Math.Max(worst, m);
                                if (m > 1.0 / 255.0) over++;
                            }
                        }
                    }
                    output.AppendLine("cube " + Path.GetFileNameWithoutExtension(name) + " " + size + " refDrawn " + refDrawn + " drawn " + drawn + " restored " + restored +
                                      " worst " + worst.ToString("G4", CultureInfo.InvariantCulture) + " over " + over + " of " + total +
                                      " spread " + spread.ToString("G4", CultureInfo.InvariantCulture));
                    Object.DestroyImmediate(go);
                    reference.Release();
                    ours.Release();
                    other.Release();
                }
            }
        }
        catch (System.Exception e)
        {
            output.AppendLine("error " + e);
        }
        File.WriteAllText(Path.Combine(dir, "cube-faces-output.txt"), output.ToString());
    }

    private static string D(Color c)
    {
        return (2f * c.r - 1f).ToString("F2", CultureInfo.InvariantCulture) + "," + (2f * c.g - 1f).ToString("F2", CultureInfo.InvariantCulture) + "," +
               (2f * c.b - 1f).ToString("F2", CultureInfo.InvariantCulture);
    }

    private static Color[] Face(RenderTexture cube, int face, int mip)
    {
        int s = Mathf.Max(1, cube.width >> mip);
        var flat = new RenderTexture(s, s, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        flat.Create();
        Graphics.CopyTexture(cube, face, mip, flat, 0, 0);
        RenderTexture.active = flat;
        var read = new Texture2D(s, s, TextureFormat.RGBAFloat, false, true);
        read.ReadPixels(new Rect(0, 0, s, s), 0, 0);
        read.Apply();
        RenderTexture.active = null;
        Color[] px = read.GetPixels();
        Object.DestroyImmediate(read);
        flat.Release();
        return px;
    }
}
