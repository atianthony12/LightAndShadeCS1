using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// The sun's shadow edges across the cascades' splits (2026-12-02): Light and Shade's shadow collector
/// (RealLight/SunShadows) and lighting pass in Unity's place, a legacy deferred HDR camera with the game's
/// view (30 degrees, near 1.25 m), the sun's atlas 4096 in four cascades by Unity's stable fit, the shadow
/// distance and split as given. A flat ground (Assets/Bench/GameGround.shader) and a row of identical boxes
/// (GameBuilding.shader, the game's caster: bias x5, no normal offset) running away from the camera on its
/// right; the sun from the right, so each box's shadow ends in an edge parallel to the view (the box top's far
/// side), measured ACROSS it on the ground, where a screen pixel is shortest. Each run: the sun's mask
/// copied at LightEvent.AfterScreenspaceMask, read along a few lines across each edge (bilinear between the
/// pixels' centres), averaged over the lines and over _RLFrame 0..frames-1 (what the anti-aliasing shows),
/// and the first frame alone. tools\test-cascade-edges.ps1 writes the input (the mod's constants from its DLL)
/// and measures the widths.
///   Unity.exe -batchmode -quit -projectPath . -executeMethod CascadeEdgeProbe.Run -probeIn &lt;file&gt;
/// Input lines: out &lt;file&gt; | size W H | distance m | split x y z | sun elevation azimuth | bias b |
/// camera height focus | boxes first step count | box width height length | profile from to step |
/// lines n spacing | global name v | gvec name x y z w | resize W H | run name frames  (globals and sizes apply
/// to the runs after them). Each run's first frame is rendered twice and the two masks compared ("twice").
/// </summary>
public static class CascadeEdgeProbe
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static void Run()
    {
        string inPath = null;
        string[] args = Environment.GetCommandLineArgs();
        for (int k = 0; k < args.Length - 1; k++)
            if (args[k] == "-probeIn")
                inPath = args[k + 1];

        var o = new StringBuilder();
        string outPath = Path.Combine(Directory.GetCurrentDirectory(), "cascade-edge-probe-output.txt");
        ShadowQuality oldShadows = QualitySettings.shadows;
        ShadowResolution oldResolution = QualitySettings.shadowResolution;
        ShadowProjection oldProjection = QualitySettings.shadowProjection;
        float oldDistance = QualitySettings.shadowDistance;
        int oldCascades = QualitySettings.shadowCascades;
        Vector3 oldSplit = QualitySettings.shadowCascade4Split;
        BuiltinShaderType[] passTypes = { BuiltinShaderType.LegacyDeferredLighting, BuiltinShaderType.ScreenSpaceShadows };
        var oldModes = new BuiltinShaderMode[passTypes.Length];
        var oldShaders = new Shader[passTypes.Length];
        for (int k = 0; k < passTypes.Length; k++)
        {
            oldModes[k] = GraphicsSettings.GetShaderMode(passTypes[k]);
            oldShaders[k] = GraphicsSettings.GetCustomShader(passTypes[k]);
        }

        var made = new List<UnityEngine.Object>();
        try
        {
            string[] input = File.ReadAllLines(inPath);
            int w = 3840, h = 2160;
            float distance = 1857f, elevation = 40f, azimuth = 20f, bias = 0f, camHeight = 25f, focus = 100f;
            Vector3 split = new Vector3(0.064f, 0.227f, 0.498f);
            float first = 45f, step = 10f, boxW = 1f, boxH = 4f, boxL = 6f, from = -2.6f, to = 2.6f, dx = 0.02f, spacing = 0.5f;
            int count = 60, lines = 7;
            foreach (string raw in input)
            {
                string[] p = raw.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (p.Length == 0) continue;
                if (p[0] == "out") outPath = raw.Substring(raw.IndexOf(' ') + 1).Trim();
                else if (p[0] == "size") { w = (int)F(p[1]); h = (int)F(p[2]); }
                else if (p[0] == "distance") distance = F(p[1]);
                else if (p[0] == "split") split = new Vector3(F(p[1]), F(p[2]), F(p[3]));
                else if (p[0] == "sun") { elevation = F(p[1]); azimuth = F(p[2]); }
                else if (p[0] == "bias") bias = F(p[1]);
                else if (p[0] == "camera") { camHeight = F(p[1]); focus = F(p[2]); }
                else if (p[0] == "boxes") { first = F(p[1]); step = F(p[2]); count = (int)F(p[3]); }
                else if (p[0] == "box") { boxW = F(p[1]); boxH = F(p[2]); boxL = F(p[3]); }
                else if (p[0] == "profile") { from = F(p[1]); to = F(p[2]); dx = F(p[3]); }
                else if (p[0] == "lines") { lines = (int)F(p[1]); spacing = F(p[2]); }
            }

            PlayerSettings.colorSpace = ColorSpace.Linear;
            GraphicsSettings.lightsUseLinearIntensity = false;
            QualitySettings.shadows = ShadowQuality.All;
            QualitySettings.shadowResolution = ShadowResolution.VeryHigh;
            QualitySettings.shadowProjection = ShadowProjection.StableFit;
            QualitySettings.shadowCascades = 4;
            QualitySettings.shadowDistance = distance;
            QualitySettings.shadowCascade4Split = split;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.45f, 0.5f, 0.6f);
            RenderSettings.ambientEquatorColor = new Color(0.4f, 0.4f, 0.42f);
            RenderSettings.ambientGroundColor = new Color(0.3f, 0.28f, 0.25f);
            RenderSettings.fog = false;
            RenderSettings.skybox = null;
            string[] passes = { "Assets/RealLight/SunLight.shader", "Assets/RealLight/SunShadows.shader" };
            for (int k = 0; k < passTypes.Length; k++)
            {
                GraphicsSettings.SetCustomShader(passTypes[k], AssetDatabase.LoadAssetAtPath<Shader>(passes[k]));
                GraphicsSettings.SetShaderMode(passTypes[k], BuiltinShaderMode.UseCustom);
            }

            // What the lighting pass reads besides the mask (its result is not looked at).
            Shader.SetGlobalVectorArray("_RLAmb", new Vector4[9]);
            Shader.SetGlobalFloat("_RLNormalSnap", 1f);
            Shader.SetGlobalVector("_RLShine", Vector4.zero);
            Shader.SetGlobalVector("_RLLeaf", Vector4.zero);
            Shader.SetGlobalVector("_RLAureole", Vector4.zero);
            Shader.SetGlobalVector("_RLWideSun", Vector4.zero);
            Shader.SetGlobalVector("_RLGatherSun", Vector4.zero);
            Shader.SetGlobalVector("_RLAureoleShadow", Vector4.zero);
            Shader.SetGlobalVector("_RLContact", Vector4.zero);
            Shader.SetGlobalFloat("_RLShadowDebug", 0f);
            Shader.SetGlobalFloat("_RLFrame", 0f);

            Shader groundShader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Bench/GameGround.shader");
            Shader buildingShader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Bench/GameBuilding.shader");
            var grey = new Material(groundShader) { color = new Color(0.30f, 0.29f, 0.28f) };
            var wall = new Material(buildingShader) { color = new Color(0.4f, 0.38f, 0.35f) };
            made.Add(grey);
            made.Add(wall);

            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.transform.localScale = new Vector3(400f, 1f, 400f);
            ground.GetComponent<Renderer>().sharedMaterial = grey;
            made.Add(ground);

            // The sun from the right (+x), turned azimuth degrees toward the view (+z): the shadow of a box's
            // top's far side (x = boxX - width / 2) runs parallel to the view, h / tan(e) toward -x.
            float e = elevation * Mathf.Deg2Rad, az = azimuth * Mathf.Deg2Rad;
            Vector3 toSun = new Vector3(Mathf.Cos(e) * Mathf.Cos(az), Mathf.Sin(e), Mathf.Cos(e) * Mathf.Sin(az));
            const float boxX = 3f;
            float edgeX = boxX - boxW * 0.5f - boxH * toSun.x / toSun.y;
            float edgeShiftZ = -boxH * toSun.z / toSun.y;
            var boxes = new float[count];
            for (int b = 0; b < count; b++)
            {
                boxes[b] = first + b * step;
                GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
                box.transform.position = new Vector3(boxX, boxH * 0.5f, boxes[b]);
                box.transform.localScale = new Vector3(boxW, boxH, boxL);
                box.GetComponent<Renderer>().sharedMaterial = wall;
                made.Add(box);
            }

            var sunObject = new GameObject("probe sun");
            made.Add(sunObject);
            Light sun = sunObject.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = 1f;
            sun.shadowBias = bias;
            sun.shadowNormalBias = 0f;
            sun.shadowCustomResolution = 4096;
            sun.color = Color.white;
            sun.intensity = 1f;
            sunObject.transform.rotation = Quaternion.LookRotation(-toSun);

            var camObject = new GameObject("probe camera");
            made.Add(camObject);
            Camera cam = camObject.AddComponent<Camera>();
            cam.renderingPath = RenderingPath.DeferredLighting;
            cam.allowHDR = true;
            cam.allowMSAA = false;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.fieldOfView = 30f;
            cam.nearClipPlane = 1.25f;
            cam.farClipPlane = 20000f;
            camObject.transform.position = new Vector3(0f, camHeight, 0f);
            camObject.transform.LookAt(new Vector3(0f, 0f, Mathf.Sqrt(Mathf.Max(focus * focus - camHeight * camHeight, 1f))));
            // The camera's target set before Render(), as Dynamic Resolution and Lumina set theirs ("resize" makes
            // another size between runs: the collector carries nothing from one render to the next).
            RenderTexture target = null, mask = null;
            Texture2D read = null;
            CommandBuffer copy = null;
            Action<int, int> size = (sw, sh) =>
            {
                if (copy != null)
                {
                    sun.RemoveCommandBuffer(LightEvent.AfterScreenspaceMask, copy);
                    copy.Release();
                }
                cam.targetTexture = null;
                if (target != null) UnityEngine.Object.DestroyImmediate(target);
                if (mask != null) UnityEngine.Object.DestroyImmediate(mask);
                if (read != null) UnityEngine.Object.DestroyImmediate(read);
                target = new RenderTexture(sw, sh, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
                mask = new RenderTexture(sw, sh, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
                read = new Texture2D(sw, sh, TextureFormat.RGBAFloat, false, true);
                cam.targetTexture = target;
                copy = new CommandBuffer { name = "probe sun mask" };
                copy.Blit(BuiltinRenderTextureType.CurrentActive, mask);
                sun.AddCommandBuffer(LightEvent.AfterScreenspaceMask, copy);
            };
            size(w, h);

            o.AppendLine("input size " + w + " " + h + " | distance " + S(QualitySettings.shadowDistance) + " | split " + S(split.x) + " " + S(split.y) + " " + S(split.z) +
                         " | sun " + S(elevation) + " " + S(azimuth) + " | bias " + S(bias) + " | camera " + S(camHeight) + " focus " + S(focus) +
                         " | box " + S(boxW) + " " + S(boxH) + " " + S(boxL) + " | edge x " + S(edgeX) + " shift z " + S(edgeShiftZ) +
                         " | projection " + QualitySettings.shadowProjection + " cascades " + QualitySettings.shadowCascades + " atlas " + sun.shadowCustomResolution);
            int samples = Mathf.RoundToInt((to - from) / dx) + 1;
            o.AppendLine("profile " + S(from) + " " + S(dx) + " " + samples);

            // Each box: its edge's view depth and the ground a pixel spans across the edge there.
            for (int b = 0; b < count; b++)
            {
                var at = new Vector3(edgeX, 0f, boxes[b] + edgeShiftZ);
                Vector3 s0 = cam.WorldToScreenPoint(at);
                Vector3 s1 = cam.WorldToScreenPoint(at + Vector3.right * 0.1f);
                float footprint = 0.1f / Mathf.Max(Mathf.Abs(s1.x - s0.x), 1e-6f);
                o.AppendLine("box " + b + " z " + S(boxes[b]) + " depth " + S(s0.z) + " distance " + S((at - camObject.transform.position).magnitude) + " pixel " + S(footprint) +
                             " screen " + S(s0.x) + " " + S(s0.y));
            }

            foreach (string raw in input)
            {
                string[] p = raw.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (p.Length == 0) continue;
                if (p[0] == "global" && p.Length > 2) Shader.SetGlobalFloat(p[1], F(p[2]));
                else if (p[0] == "gvec" && p.Length > 5) Shader.SetGlobalVector(p[1], new Vector4(F(p[2]), F(p[3]), F(p[4]), F(p[5])));
                else if (p[0] == "resize" && p.Length > 2)
                {
                    w = (int)F(p[1]);
                    h = (int)F(p[2]);
                    size(w, h);
                    o.AppendLine("resize " + w + " " + h);
                }
                else if (p[0] == "run" && p.Length > 2)
                {
                    string name = p[1];
                    int frames = Math.Max(1, (int)F(p[2]));
                    var sum = new double[count, samples];
                    var firstFrame = new double[count, samples];
                    for (int f = 0; f < frames; f++)
                    {
                        Shader.SetGlobalFloat("_RLFrame", f & 63);
                        cam.Render();
                        RenderTexture.active = mask;
                        read.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
                        RenderTexture.active = null;
                        Color[] px = read.GetPixels();
                        if (f == 0)
                        {
                            // The same frame rendered again (both mods on: the game's camera twice a frame).
                            cam.Render();
                            RenderTexture.active = mask;
                            read.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
                            RenderTexture.active = null;
                            Color[] again = read.GetPixels();
                            int differ = 0;
                            for (int k = 0; k < px.Length; k++)
                                if (px[k].r != again[k].r)
                                    differ++;
                            o.AppendLine("twice " + name + " " + w + "x" + h + " " + differ + " of " + px.Length + " pixels differ");
                        }
                        for (int b = 0; b < count; b++)
                        {
                            for (int k = 0; k < samples; k++)
                            {
                                double acc = 0.0;
                                for (int l = 0; l < lines; l++)
                                {
                                    float z = boxes[b] + edgeShiftZ + (l - (lines - 1) * 0.5f) * spacing;
                                    Vector3 sp = cam.WorldToScreenPoint(new Vector3(edgeX + from + k * dx, 0f, z));
                                    acc += Bilinear(px, w, h, sp.x, sp.y);
                                }
                                acc /= lines;
                                sum[b, k] += acc;
                                if (f == 0) firstFrame[b, k] = acc;
                            }
                        }
                    }
                    Shader.SetGlobalFloat("_RLFrame", 0f);
                    for (int b = 0; b < count; b++)
                    {
                        var line = new StringBuilder("run " + name + " " + b + " mean");
                        for (int k = 0; k < samples; k++) line.Append(' ').Append((sum[b, k] / frames).ToString("0.######", Inv));
                        line.Append(" | first");
                        for (int k = 0; k < samples; k++) line.Append(' ').Append(firstFrame[b, k].ToString("0.######", Inv));
                        o.AppendLine(line.ToString());
                    }
                }
            }

            sun.RemoveCommandBuffer(LightEvent.AfterScreenspaceMask, copy);
            copy.Release();
            cam.targetTexture = null;
            UnityEngine.Object.DestroyImmediate(target);
            UnityEngine.Object.DestroyImmediate(mask);
            UnityEngine.Object.DestroyImmediate(read);
        }
        catch (Exception ex)
        {
            o.AppendLine("EXCEPTION " + ex);
        }
        finally
        {
            foreach (UnityEngine.Object m in made)
                if (m != null)
                    UnityEngine.Object.DestroyImmediate(m);
            QualitySettings.shadows = oldShadows;
            QualitySettings.shadowResolution = oldResolution;
            QualitySettings.shadowProjection = oldProjection;
            QualitySettings.shadowDistance = oldDistance;
            QualitySettings.shadowCascades = oldCascades;
            QualitySettings.shadowCascade4Split = oldSplit;
            for (int k = 0; k < passTypes.Length; k++)
            {
                GraphicsSettings.SetCustomShader(passTypes[k], oldShaders[k]);
                GraphicsSettings.SetShaderMode(passTypes[k], oldModes[k]);
            }
        }

        File.WriteAllText(outPath, o.ToString());
    }

    // The mask's red between the pixels' centres (x, y in pixels from the bottom left, Unity's screen space).
    private static double Bilinear(Color[] px, int w, int h, float x, float y)
    {
        float fx = Mathf.Clamp(x - 0.5f, 0f, w - 1.001f), fy = Mathf.Clamp(y - 0.5f, 0f, h - 1.001f);
        int x0 = (int)fx, y0 = (int)fy;
        float tx = fx - x0, ty = fy - y0;
        double a = px[y0 * w + x0].r, b = px[y0 * w + x0 + 1].r, c = px[(y0 + 1) * w + x0].r, d = px[(y0 + 1) * w + x0 + 1].r;
        return (a * (1 - tx) + b * tx) * (1 - ty) + (c * (1 - tx) + d * tx) * ty;
    }

    private static float F(string s)
    {
        return float.Parse(s, Inv);
    }

    private static string S(float v)
    {
        return v.ToString("R", Inv);
    }
}
