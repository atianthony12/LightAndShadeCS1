using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// One atmosphere's precomputation (RealLight/Atmosphere, step 11c) replayed in the editor from the
/// mod's own plan: tools\test-atmosphere.ps1 writes atmosphere-input.txt from the built DLL
/// (Atmosphere.Plan, Atmosphere.Uniforms per set), this draws every step as AtmosphereTables does
/// in the game -- the same targets, slice by slice, the sums cleared then added -- reads the
/// finished tables back through the slice copy and writes them (rgb float32, GetPixels' rows) for
/// the script to check against the CPU's integrals:
///   Unity.exe -batchmode -quit -projectPath . -executeMethod AtmosphereShaderTest.Run
/// Lines in: "uniform set name x y z w", "step name pass volume clear order set target,target",
/// "dump step target" (a target read back right after that step). Out: atmosphere-test-output.txt,
/// atmo-[target].bin, atmo-dump-[step]-[target].bin.
/// </summary>
public static class AtmosphereShaderTest
{
    private static readonly StringBuilder Output = new StringBuilder();
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private sealed class Step
    {
        public string Name;
        public int Pass, Order, Set;
        public bool Volume, Clear;
        public string[] Targets;
    }

    public static void Run()
    {
        try
        {
            PlayerSettings.colorSpace = ColorSpace.Linear;
            string dir = Directory.GetCurrentDirectory();
            var uniforms = new Dictionary<int, List<KeyValuePair<string, Vector4>>>();
            var steps = new List<Step>();
            var dumps = new Dictionary<int, List<string>>();
            var globals = new List<KeyValuePair<string, Vector4>>();
            var skyDirs = new List<Vector4>();
            var styles = new List<Vector4>();
            foreach (string line in File.ReadAllLines(Path.Combine(dir, "atmosphere-input.txt")))
            {
                string[] p = line.Split(' ');
                if (p[0] == "uniform")
                {
                    int set = int.Parse(p[1], Inv);
                    if (!uniforms.ContainsKey(set))
                        uniforms[set] = new List<KeyValuePair<string, Vector4>>();
                    uniforms[set].Add(new KeyValuePair<string, Vector4>(p[2], new Vector4(F(p[3]), F(p[4]), F(p[5]), F(p[6]))));
                }
                else if (p[0] == "step")
                {
                    steps.Add(new Step
                    {
                        Name = p[1], Pass = int.Parse(p[2], Inv), Volume = p[3] == "1", Clear = p[4] == "1",
                        Order = int.Parse(p[5], Inv), Set = int.Parse(p[6], Inv), Targets = p[7].Split(',')
                    });
                }
                else if (p[0] == "dump")
                {
                    int at = int.Parse(p[1], Inv);
                    if (!dumps.ContainsKey(at))
                        dumps[at] = new List<string>();
                    dumps[at].Add(p[2]);
                }
                else if (p[0] == "global")
                {
                    globals.Add(new KeyValuePair<string, Vector4>(p[1], new Vector4(F(p[2]), F(p[3]), F(p[4]), F(p[5]))));
                }
                else if (p[0] == "skydir")
                {
                    skyDirs.Add(new Vector4(F(p[1]), F(p[2]), F(p[3]), F(p[4])));
                }
                else if (p[0] == "style")
                {
                    styles.Add(new Vector4(F(p[1]), F(p[2]), F(p[3]), F(p[4])));
                }
            }

            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/RealLight/Atmosphere.shader");
            Output.AppendLine("shader " + (shader != null ? shader.name + " supported=" + shader.isSupported + " passes=" + new Material(shader).passCount : "MISSING"));
            var mat = new Material(shader);

            var targets = new Dictionary<string, RenderTexture>
            {
                { "Transmittance", Flat(256, 64) },
                { "DeltaIrradiance", Flat(64, 16) },
                { "Irradiance", Flat(64, 16) },
                { "DeltaRayleigh", Volume() },
                { "DeltaMie", Volume() },
                { "Scattering", Volume() },
                { "SingleMie", Volume() },
                { "Density", Volume() },
            };
            mat.SetTexture("_RLAtmoT", targets["Transmittance"]);
            mat.SetTexture("_RLAtmoDI", targets["DeltaIrradiance"]);
            mat.SetTexture("_RLAtmoDR", targets["DeltaRayleigh"]);
            mat.SetTexture("_RLAtmoDM", targets["DeltaMie"]);
            mat.SetTexture("_RLAtmoDMS", targets["DeltaRayleigh"]);
            mat.SetTexture("_RLAtmoDD", targets["Density"]);

            var clock = Stopwatch.StartNew();
            int draws = 0;
            for (int i = 0; i < steps.Count; i++)
            {
                Step s = steps[i];
                foreach (KeyValuePair<string, Vector4> u in uniforms[s.Set])
                    mat.SetVector(u.Key, u.Value);
                mat.SetFloat("_RLAtmoOrder", s.Order);
                RenderTexture[] rts = Array.ConvertAll(s.Targets, t => targets[t]);
                int slices = s.Volume ? 32 : 1;
                for (int slice = 0; slice < slices; slice++)
                {
                    mat.SetFloat("_RLAtmoLayer", slice);
                    if (s.Clear)
                    {
                        foreach (RenderTexture rt in rts)
                        {
                            if (s.Volume)
                                Graphics.SetRenderTarget(rt, 0, CubemapFace.Unknown, slice);
                            else
                                Graphics.SetRenderTarget(rt);
                            GL.Clear(false, true, new Color(0f, 0f, 0f, 0f));
                        }

                        continue;
                    }

                    if (rts.Length == 1)
                    {
                        if (s.Volume)
                            Graphics.SetRenderTarget(rts[0], 0, CubemapFace.Unknown, slice);
                        else
                            Graphics.SetRenderTarget(rts[0]);
                    }
                    else
                    {
                        var colours = Array.ConvertAll(rts, rt => rt.colorBuffer);
                        Graphics.SetRenderTarget(new RenderTargetSetup(colours, rts[0].depthBuffer) { depthSlice = s.Volume ? slice : 0 });
                    }

                    Quad(mat, s.Pass);
                    draws++;
                }

                List<string> after;
                if (dumps.TryGetValue(i, out after))
                    foreach (string t in after)
                        Save(mat, targets[t], Path.Combine(dir, "atmo-dump-" + i + "-" + t + ".bin"));
            }

            ReadBack(mat, targets["Transmittance"]);
            double ms = clock.Elapsed.TotalMilliseconds;
            Output.AppendLine("precomputed " + steps.Count + " steps, " + draws + " draws in " + ms.ToString("F0", Inv) + " ms (dumps included)");

            foreach (string t in new[] { "Transmittance", "Irradiance", "Scattering", "SingleMie" })
                Save(mat, targets[t], Path.Combine(dir, "atmo-" + t + ".bin"));
            Output.AppendLine("written");

            if (skyDirs.Count > 0)
            {
                // The tables published as AtmosphereTables does, the sky's globals as SkyOverlay sets
                // them, then RealSky.cginc's sky for each direction.
                Shader.SetGlobalTexture("_RLAtmoTransmittance", targets["Transmittance"]);
                Shader.SetGlobalTexture("_RLAtmoScattering", targets["Scattering"]);
                Shader.SetGlobalTexture("_RLAtmoSingleMie", targets["SingleMie"]);
                Shader.SetGlobalTexture("_RLAtmoIrradiance", targets["Irradiance"]);
                foreach (KeyValuePair<string, Vector4> u in uniforms[uniforms.Count - 1])
                    Shader.SetGlobalVector(u.Key, u.Value);
                foreach (KeyValuePair<string, Vector4> g in globals)
                    Shader.SetGlobalVector(g.Key, g.Value);

                // Imported afresh: a change in RealSky.cginc alone leaves this shader compiled as it was.
                AssetDatabase.ImportAsset("Assets/Editor/TestAtmoSky.shader", ImportAssetOptions.ForceUpdate);
                var skyMat = new Material(AssetDatabase.LoadAssetAtPath<Shader>("Assets/Editor/TestAtmoSky.shader"));
                var dirs = new Vector4[64];
                for (int i = 0; i < skyDirs.Count && i < 64; i++)
                    dirs[i] = skyDirs[i];
                skyMat.SetVectorArray("_Dirs", dirs);
                RenderTexture row = Flat(64, 1);
                Graphics.SetRenderTarget(row);
                Quad(skyMat, 0);
                var tex = new Texture2D(64, 1, TextureFormat.RGBAFloat, false, true);
                RenderTexture.active = row;
                tex.ReadPixels(new Rect(0, 0, 64, 1), 0, 0);
                RenderTexture.active = null;
                Color[] c = tex.GetPixels();
                for (int i = 0; i < skyDirs.Count && i < 64; i++)
                    Output.AppendLine("sky " + i + " " + c[i].r.ToString("R", Inv) + " " + c[i].g.ToString("R", Inv) + " " + c[i].b.ToString("R", Inv));

                // Cinematic's grade (RLSkyStyled) on the same sky, one readback per _RLSkyStyle given (2026-11-25: the in-game path,
                // one atmosphere: the per-column read at the ramp's top is a table lookup inside the branch).
                for (int k = 0; k < styles.Count; k++)
                {
                    Shader.SetGlobalVector("_RLSkyStyle", styles[k]);
                    Graphics.SetRenderTarget(row);
                    Quad(skyMat, 0);
                    RenderTexture.active = row;
                    tex.ReadPixels(new Rect(0, 0, 64, 1), 0, 0);
                    RenderTexture.active = null;
                    Color[] s = tex.GetPixels();
                    for (int i = 0; i < skyDirs.Count && i < 64; i++)
                        Output.AppendLine("styled " + k + " " + i + " " + s[i].r.ToString("R", Inv) + " " + s[i].g.ToString("R", Inv) + " " + s[i].b.ToString("R", Inv));
                }
                Shader.SetGlobalVector("_RLSkyStyle", Vector4.zero);
            }
        }
        catch (Exception e)
        {
            Output.AppendLine("EXCEPTION " + e);
        }

        File.WriteAllText(Path.Combine(Directory.GetCurrentDirectory(), "atmosphere-test-output.txt"), Output.ToString());
    }

    private static float F(string s)
    {
        return float.Parse(s, Inv);
    }

    private static RenderTexture Flat(int w, int h)
    {
        var rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear)
        {
            filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp
        };
        rt.Create();
        return rt;
    }

    private static RenderTexture Volume()
    {
        var rt = new RenderTexture(256, 128, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear)
        {
            dimension = TextureDimension.Tex3D, volumeDepth = 32, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp
        };
        rt.Create();
        return rt;
    }

    private static void Quad(Material m, int pass)
    {
        GL.PushMatrix();
        GL.LoadOrtho();
        m.SetPass(pass);
        GL.Begin(GL.QUADS);
        GL.Vertex3(0f, 0f, 0f); GL.Vertex3(0f, 1f, 0f); GL.Vertex3(1f, 1f, 0f); GL.Vertex3(1f, 0f, 0f);
        GL.End();
        GL.PopMatrix();
    }

    /// <summary>A target's rgb, every slice of a volume through the copy pass (ReadPixels on a slice reads nothing).</summary>
    private static float[] ReadBack(Material mat, RenderTexture rt)
    {
        int w = rt.width, h = rt.height, d = rt.dimension == TextureDimension.Tex3D ? rt.volumeDepth : 1;
        var result = new float[w * h * d * 3];
        var tex = new Texture2D(w, h, TextureFormat.RGBAFloat, false, true);
        RenderTexture flat = d > 1 ? Flat(w, h) : null;
        for (int z = 0; z < d; z++)
        {
            if (flat != null)
            {
                mat.SetTexture("_RLAtmoCopy", rt);
                mat.SetFloat("_RLAtmoLayer", z);
                Graphics.SetRenderTarget(flat);
                Quad(mat, 9);
                RenderTexture.active = flat;
            }
            else
            {
                RenderTexture.active = rt;
            }

            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            Color[] c = tex.GetPixels();
            for (int i = 0; i < c.Length; i++)
            {
                int o = (z * w * h + i) * 3;
                result[o] = c[i].r;
                result[o + 1] = c[i].g;
                result[o + 2] = c[i].b;
            }
        }

        RenderTexture.active = null;
        UnityEngine.Object.DestroyImmediate(tex);
        if (flat != null)
            flat.Release();
        return result;
    }

    private static void Save(Material mat, RenderTexture rt, string path)
    {
        float[] values = ReadBack(mat, rt);
        using (var w = new BinaryWriter(File.Create(path)))
        {
            foreach (float v in values)
                w.Write(v);
        }
    }
}
