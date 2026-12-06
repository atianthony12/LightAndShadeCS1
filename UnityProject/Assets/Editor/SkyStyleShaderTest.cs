using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Cinematic's sky (RealLight/Lighting/SkyStyle.cs, 2026-11-20) in Unity 5.6, in numbers: tools\test-sky-shader.ps1 writes
/// skystyle-test-input.txt (a real sky's uniforms as SkyOverlay's, the grade's _RLSkyStyle, the night base's knots and the
/// game's three night globals, directions) and runs
///   Unity.exe -batchmode -quit -projectPath . -executeMethod SkyStyleShaderTest.Run
/// Drawn as the mod draws them (command buffers at AfterSkybox, legacy deferred, HDR, linear), the centre pixel read back:
///   graded -- RealLight/Sky pass 0 with _RLSkyStyle set (the sky drawn through RLSkyStyled), over its own skybox (cover 1);
///   off    -- the same with _RLSkyStyle all 0 (the model);
///   base   -- pass 5 over a one-colour skybox (Hidden/RealLightTest/SkyConst): the skybox + share x (base - the game's glow),
///             no model under it (at night);
///   floor  -- as the mod orders them: pass 0 (cover 0.4) then pass 5 at share 0.6 with the graded model's weight given
///             (the base a floor under the sky drawn);
///   dome   -- the base case with the city's glow dome read (two panoramas eased: CityDome.Sample), kept on below;
///   box    -- a black box over the lower half: pass 5 adds (or takes) nothing there (the depth test);
///   dr     -- Dynamic Resolution's way: the target swapped at onPreCull for one smaller and one larger, twice a frame,
///             resized between frames: the same by direction.
///   seam   -- eye level in deep twilight: pass 0, pass 5 and the Horizon pass (the sky below eye level) as the mod orders
///             them, 0.15 deg over and under eye level, with the floor's globals (RealSky.cginc's RLSkyFloorAdded) and
///             without; the first also with the target swapped smaller and larger.
/// Writes skystyle-test-output.txt.
/// </summary>
public static class SkyStyleShaderTest
{
    private const int Size = 65;

    public static void Run()
    {
        var output = new StringBuilder();
        string dir = Directory.GetCurrentDirectory();
        try
        {
            PlayerSettings.colorSpace = ColorSpace.Linear;
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/RealLight/Sky.shader");
            output.AppendLine("shader " + (shader != null ? shader.name + " supported=" + shader.isSupported + " passes=" + new Material(shader).passCount : "MISSING"));
            var sky = new Material(shader);
            var skyOff = new Material(shader);
            var night = new Material(shader);
            var directions = new List<Vector3>();
            Vector4 style = Vector4.zero, under = Vector4.zero, dome = Vector4.zero;
            var domeOld = new Color[65 * 16];
            var domeNew = new Color[65 * 16];
            foreach (string raw in File.ReadAllLines(Path.Combine(dir, "skystyle-test-input.txt")))
            {
                string[] p = raw.Split(' ');
                if (p.Length == 5 && p[0] == "_RLSkyStyle")
                    style = new Vector4(F(p[1]), F(p[2]), F(p[3]), F(p[4]));
                else if (p.Length == 5 && p[0] == "under")
                    under = new Vector4(F(p[1]), F(p[2]), F(p[3]), F(p[4]));
                else if (p.Length == 5 && (p[0].StartsWith("_RLBase") || p[0].StartsWith("_Night") || p[0] == "_ColorCorrection"))
                    night.SetVector(p[0], new Vector4(F(p[1]), F(p[2]), F(p[3]), F(p[4])));
                else if (p.Length == 5 && p[0].StartsWith("_RL"))
                {
                    // The real sky's uniforms: globals in the mod, read by pass 0 and by pass 5's floor alike.
                    sky.SetVector(p[0], new Vector4(F(p[1]), F(p[2]), F(p[3]), F(p[4])));
                    skyOff.SetVector(p[0], new Vector4(F(p[1]), F(p[2]), F(p[3]), F(p[4])));
                    night.SetVector(p[0], new Vector4(F(p[1]), F(p[2]), F(p[3]), F(p[4])));
                }
                else if (p.Length >= 4 && p[0] == "dir")
                    directions.Add(new Vector3(F(p[1]), F(p[2]), F(p[3])));
                else if (p.Length == 5 && (p[0] == "domeold" || p[0] == "domenew"))
                    (p[0] == "domeold" ? domeOld : domeNew)[int.Parse(p[1], CultureInfo.InvariantCulture)] = new Color(F(p[2]), F(p[3]), F(p[4]), 1f);
                else if (p.Length == 5 && p[0] == "dome")
                    dome = new Vector4(F(p[1]), F(p[2]), F(p[3]), F(p[4]));
            }

            sky.SetVector("_RLSkyStyle", style);
            night.SetVector("_RLSkyStyle", style);
            skyOff.SetVector("_RLSkyStyle", Vector4.zero);
            Mesh cube = Cube();

            var cameraObject = new GameObject("skystyle camera");
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.renderingPath = RenderingPath.DeferredLighting;
            camera.allowHDR = true;
            camera.allowMSAA = false;
            camera.fieldOfView = 30f;
            camera.nearClipPlane = 1f;
            camera.farClipPlane = 40000f;
            camera.clearFlags = CameraClearFlags.Skybox;
            var target = new RenderTexture(Size, Size, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            camera.targetTexture = target;
            cameraObject.transform.position = new Vector3(0f, 50f, 0f);

            var skyBuffer = new CommandBuffer { name = "RealLight sky (test)" };
            skyBuffer.DrawMesh(cube, Matrix4x4.identity, sky, 0, 0);
            var offBuffer = new CommandBuffer { name = "RealLight sky off (test)" };
            offBuffer.DrawMesh(cube, Matrix4x4.identity, skyOff, 0, 0);
            var baseBuffer = new CommandBuffer { name = "RealLight night base (test)" };
            baseBuffer.DrawMesh(cube, Matrix4x4.identity, night, 0, 5);

            // GRADED / OFF: pass 0 over the procedural skybox, its cover 1.
            RenderSettings.skybox = new Material(Shader.Find("Skybox/Procedural"));
            foreach (var pair in new[] { new KeyValuePair<string, CommandBuffer>("graded", skyBuffer), new KeyValuePair<string, CommandBuffer>("off", offBuffer) })
            {
                camera.AddCommandBuffer(CameraEvent.AfterSkybox, pair.Value);
                foreach (Vector3 d in directions)
                {
                    Look(cameraObject, d);
                    output.AppendLine(pair.Key + " " + V(d) + " got " + C(Grab(camera, target, Size)));
                }

                camera.RemoveCommandBuffer(CameraEvent.AfterSkybox, pair.Value);
            }

            // BASE: pass 5 over a one-colour skybox, no model under it.
            var constant = new Material(Shader.Find("Hidden/RealLightTest/SkyConst"));
            constant.SetVector("_Const", under);
            RenderSettings.skybox = constant;
            night.SetVector("_RLBaseModel", Vector4.zero);
            camera.AddCommandBuffer(CameraEvent.AfterSkybox, baseBuffer);
            foreach (Vector3 d in directions)
            {
                Look(cameraObject, d);
                output.AppendLine("base " + V(d) + " got " + C(Grab(camera, target, Size)));
            }

            // FLOOR: as the mod orders them (NightBaseOverlay.KeepAfterSky): pass 0 first, its cover 0.4 (the skybox x 0.6
            // left), then pass 5 at share 0.6 with the graded model's weight 1 (the base a floor under it).
            camera.RemoveCommandBuffer(CameraEvent.AfterSkybox, baseBuffer);
            Vector4 parameters = night.GetVector("_RLBaseParams");
            night.SetVector("_RLBaseParams", new Vector4(0.6f, parameters.y, parameters.z, parameters.w));
            night.SetVector("_RLBaseModel", new Vector4(1f, 0f, 0f, 0f));
            Vector4 sunDir = sky.GetVector("_RLSunDir");
            sky.SetVector("_RLSunDir", new Vector4(sunDir.x, sunDir.y, sunDir.z, 0.4f));
            camera.AddCommandBuffer(CameraEvent.AfterSkybox, skyBuffer);
            camera.AddCommandBuffer(CameraEvent.AfterSkybox, baseBuffer);
            foreach (Vector3 d in directions)
            {
                Look(cameraObject, d);
                output.AppendLine("floor " + V(d) + " got " + C(Grab(camera, target, Size)));
            }

            camera.RemoveCommandBuffer(CameraEvent.AfterSkybox, skyBuffer);
            sky.SetVector("_RLSunDir", sunDir);
            night.SetVector("_RLBaseParams", parameters);
            night.SetVector("_RLBaseModel", Vector4.zero);

            // DOME: the base case again with the city's glow dome read (two panoramas, eased), as CityGlowDome uploads them;
            // kept on for the box and Dynamic Resolution's cases below.
            camera.RemoveCommandBuffer(CameraEvent.AfterSkybox, baseBuffer);
            camera.AddCommandBuffer(CameraEvent.AfterSkybox, baseBuffer);
            var domeTextures = new Dictionary<string, Texture2D>();
            foreach (var pair in new[] { new KeyValuePair<string, Color[]>("_RLDomeOld", domeOld), new KeyValuePair<string, Color[]>("_RLDomeNew", domeNew) })
            {
                var tex = new Texture2D(65, 16, TextureFormat.RGBAFloat, false, true) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
                tex.SetPixels(pair.Value);
                tex.Apply(false);
                night.SetTexture(pair.Key, tex);
                domeTextures[pair.Key] = tex;
            }

            night.SetVector("_RLDomeParams", dome);
            foreach (Vector3 d in directions)
            {
                Look(cameraObject, d);
                output.AppendLine("dome " + V(d) + " got " + C(Grab(camera, target, Size)));
            }

            // BOX: a black box over the lower half (looking 5 deg up): nothing of pass 5 on it.
            GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.GetComponent<Renderer>().sharedMaterial = new Material(Shader.Find("Standard")) { color = Color.black };
            Look(cameraObject, new Vector3(0f, Mathf.Sin(5f * Mathf.Deg2Rad), Mathf.Cos(5f * Mathf.Deg2Rad)));
            box.transform.position = cameraObject.transform.position + new Vector3(0f, -55f, 400f);
            box.transform.localScale = new Vector3(2000f, 110f, 10f);
            Color[] framed = GrabAll(camera, target, Size);
            float onBox = 0f;
            for (int y = 0; y < 20; y++)
                for (int x = 0; x < Size; x++)
                    onBox = Mathf.Max(onBox, Mathf.Abs(framed[y * Size + x].r) + Mathf.Abs(framed[y * Size + x].g) + Mathf.Abs(framed[y * Size + x].b));
            output.AppendLine("box most on it " + S(onBox) + " above " + C(framed[50 * Size + 32]));

            // DR: the target swapped at onPreCull, twice a frame, resized between frames (the box still there).
            var small = new RenderTexture(33, 33, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            var large = new RenderTexture(129, 129, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            RenderTexture swap = null;
            Camera.CameraCallback pre = c => { if (c == camera && swap != null) c.targetTexture = swap; };
            Camera.CameraCallback post = c => { if (c == camera && swap != null) c.targetTexture = target; };
            Camera.onPreCull += pre;
            Camera.onPostRender += post;
            foreach (RenderTexture rt in new[] { small, large })
            {
                swap = rt;
                Color[] all = GrabAllFrom(camera, rt);
                int n = rt.width;
                float most = 0f;
                for (int y = 0; y < n * 20 / Size; y++)
                    for (int x = 0; x < n; x++)
                        most = Mathf.Max(most, Mathf.Abs(all[y * n + x].r) + Mathf.Abs(all[y * n + x].g) + Mathf.Abs(all[y * n + x].b));
                output.AppendLine("drbox " + n + " most on it " + S(most) + " above " + C(all[(n * 50 / Size) * n + n / 2]));
            }

            UnityEngine.Object.DestroyImmediate(box);
            foreach (Vector3 d in directions)
            {
                Look(cameraObject, d);
                swap = null;
                Color plain = Grab(camera, target, Size);
                swap = small;
                Color s1 = GrabFrom(camera, small);
                Color s2 = GrabFrom(camera, small);
                swap = large;
                Color l1 = GrabFrom(camera, large);
                swap = small;
                Color s3 = GrabFrom(camera, small);
                swap = null;
                output.AppendLine("dr " + V(d) + " plain " + C(plain) + " small " + C(s1) + " twice " + C(s2) + " large " + C(l1) + " resized " + C(s3) +
                                  " target back " + (camera.targetTexture == target));
            }

            Camera.onPreCull -= pre;
            Camera.onPostRender -= post;
            camera.RemoveCommandBuffer(CameraEvent.AfterSkybox, baseBuffer);

            // SEAM (2026-11-21): eye level in deep twilight, as the mod draws it -- pass 0 (cover 1, the model's weight 1, the
            // grade holding the band far under the base), pass 5 (share 1, the game's glow 0, the dome on), then the Horizon
            // pass (the sky below eye level, opacity 1) at AfterImageEffectsOpaque -- read 0.15 deg over and under eye level
            // (the camera 50 m up: the true horizon's dip 0.23 deg, no ground) at four azimuths, with the floor's globals as
            // NightBaseOverlay publishes them and with them all 0 (the old Horizon pass: the line).
            Shader horizonShader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/RealLight/Horizon.shader");
            var horizon = new Material(horizonShader);
            // The real sky's uniforms (globals in the mod) as pass 0 got them.
            foreach (string raw in File.ReadAllLines(Path.Combine(dir, "skystyle-test-input.txt")))
            {
                string[] p = raw.Split(' ');
                if (p.Length == 5 && p[0].StartsWith("_RL") && !p[0].StartsWith("_RLBase") && p[0] != "_RLSkyStyle")
                    horizon.SetVector(p[0], new Vector4(F(p[1]), F(p[2]), F(p[3]), F(p[4])));
            }

            Vector4 deep = new Vector4(1f, style.y, style.y * 1e-3f, 0f);
            sky.SetVector("_RLSkyStyle", deep);
            night.SetVector("_RLSkyStyle", deep);
            horizon.SetVector("_RLSkyStyle", deep);
            horizon.SetVector("_RLHorizonGeom", new Vector4(50f, 1e6f, 1000f, 6371000f));
            horizon.SetVector("_RLHorizonLook", new Vector4(0f, 1f, 0f, 0f));
            horizon.SetVector("_RLHorizonGround", Vector4.zero);
            horizon.SetVector("_RLHorizonAir", new Vector4(1e-5f, 1e-5f, 1f / 1200f, 1f / 8000f));
            sky.SetVector("_RLSunDir", new Vector4(sunDir.x, sunDir.y, sunDir.z, 1f));
            Vector4 nightHorizon = night.GetVector("_NightHorizonColor");
            night.SetVector("_NightHorizonColor", Vector4.zero);
            night.SetVector("_RLBaseParams", new Vector4(1f, parameters.y, parameters.z, parameters.w));
            night.SetVector("_RLBaseModel", new Vector4(1f, 0f, 0f, 0f));
            var horizonBuffer = new CommandBuffer { name = "RealLight horizon (test)" };
            horizonBuffer.DrawMesh(cube, Matrix4x4.identity, horizon, 0, 0);
            camera.AddCommandBuffer(CameraEvent.AfterSkybox, skyBuffer);
            camera.AddCommandBuffer(CameraEvent.AfterSkybox, baseBuffer);
            camera.AddCommandBuffer(CameraEvent.AfterImageEffectsOpaque, horizonBuffer);
            float s15 = Mathf.Sin(0.15f * Mathf.Deg2Rad), c15 = Mathf.Cos(0.15f * Mathf.Deg2Rad);
            foreach (bool on in new[] { true, false })
            {
                if (on)
                {
                    Shader.SetGlobalVector("_RLSkyFloor", new Vector4(1f, 1f, parameters.w, parameters.z));
                    Vector4 h = night.GetVector("_RLBaseHorizon"), m = night.GetVector("_RLBaseMid"), t = night.GetVector("_RLBaseHigh");
                    Shader.SetGlobalVector("_RLSkyFloorH", new Vector4(h.x, h.y, h.z, dome.x));
                    Shader.SetGlobalVector("_RLSkyFloorM", new Vector4(m.x, m.y, m.z, dome.y));
                    Shader.SetGlobalVector("_RLSkyFloorT", new Vector4(t.x, t.y, t.z, 0f));
                    Shader.SetGlobalTexture("_RLSkyDomeOld", domeTextures["_RLDomeOld"]);
                    Shader.SetGlobalTexture("_RLSkyDomeNew", domeTextures["_RLDomeNew"]);
                }
                else
                {
                    Shader.SetGlobalVector("_RLSkyFloor", Vector4.zero);
                    Shader.SetGlobalVector("_RLSkyFloorH", Vector4.zero);
                }

                foreach (float az in new[] { 0f, 90f, 180f, 270f })
                {
                    float sa = Mathf.Sin(az * Mathf.Deg2Rad), ca = Mathf.Cos(az * Mathf.Deg2Rad);
                    foreach (float sign in new[] { 1f, -1f })
                    {
                        Look(cameraObject, new Vector3(c15 * sa, sign * s15, c15 * ca));
                        swap = null;
                        Color plain = Grab(camera, target, Size);
                        string line = "seam " + (on ? "on " : "off ") + S(az) + " " + (sign > 0f ? "over" : "under") + " got " + C(plain);
                        if (on)
                        {
                            Camera.onPreCull += pre;
                            Camera.onPostRender += post;
                            swap = small;
                            Color sm = GrabFrom(camera, small);
                            swap = large;
                            Color lg = GrabFrom(camera, large);
                            swap = null;
                            Camera.onPreCull -= pre;
                            Camera.onPostRender -= post;
                            line += " small " + C(sm) + " large " + C(lg);
                        }

                        output.AppendLine(line);
                    }
                }
            }

            Shader.SetGlobalVector("_RLSkyFloor", Vector4.zero);
            Shader.SetGlobalVector("_RLSkyFloorH", Vector4.zero);
            camera.RemoveCommandBuffer(CameraEvent.AfterSkybox, skyBuffer);
            camera.RemoveCommandBuffer(CameraEvent.AfterSkybox, baseBuffer);
            camera.RemoveCommandBuffer(CameraEvent.AfterImageEffectsOpaque, horizonBuffer);
            night.SetVector("_NightHorizonColor", nightHorizon);
        }
        catch (Exception e)
        {
            output.AppendLine("EXCEPTION " + e);
        }

        File.WriteAllText(Path.Combine(dir, "skystyle-test-output.txt"), output.ToString());
    }

    private static Mesh Cube()
    {
        var cube = new Mesh();
        cube.vertices = new[]
        {
            new Vector3(-1, -1, -1), new Vector3(1, -1, -1), new Vector3(1, 1, -1), new Vector3(-1, 1, -1),
            new Vector3(-1, -1, 1), new Vector3(1, -1, 1), new Vector3(1, 1, 1), new Vector3(-1, 1, 1),
        };
        cube.triangles = new[] { 0, 2, 1, 0, 3, 2, 4, 5, 6, 4, 6, 7, 0, 1, 5, 0, 5, 4, 3, 7, 6, 3, 6, 2, 0, 4, 7, 0, 7, 3, 1, 2, 6, 1, 6, 5 };
        cube.bounds = new Bounds(Vector3.zero, Vector3.one * 1e6f);
        return cube;
    }

    private static void Look(GameObject cameraObject, Vector3 d)
    {
        cameraObject.transform.rotation = Quaternion.LookRotation(d.normalized, Mathf.Abs(d.normalized.y) > 0.99f ? Vector3.forward : Vector3.up);
    }

    private static Color Grab(Camera camera, RenderTexture target, int size)
    {
        return GrabAll(camera, target, size)[(size / 2) * size + size / 2];
    }

    private static Color[] GrabAll(Camera camera, RenderTexture target, int size)
    {
        camera.Render();
        return Read(target, size, size);
    }

    private static Color GrabFrom(Camera camera, RenderTexture swapped)
    {
        Color[] all = GrabAllFrom(camera, swapped);
        return all[(swapped.height / 2) * swapped.width + swapped.width / 2];
    }

    private static Color[] GrabAllFrom(Camera camera, RenderTexture swapped)
    {
        camera.Render();
        return Read(swapped, swapped.width, swapped.height);
    }

    private static Color[] Read(RenderTexture target, int width, int height)
    {
        RenderTexture.active = target;
        var texture = new Texture2D(width, height, TextureFormat.RGBAFloat, false, true);
        texture.ReadPixels(new Rect(0, 0, width, height), 0, 0);
        RenderTexture.active = null;
        return texture.GetPixels();
    }

    private static float F(string s)
    {
        return float.Parse(s, CultureInfo.InvariantCulture);
    }

    private static string S(float v)
    {
        return v.ToString("R", CultureInfo.InvariantCulture);
    }

    private static string V(Vector3 d)
    {
        return S(d.x) + " " + S(d.y) + " " + S(d.z);
    }

    private static string C(Color c)
    {
        return S(c.r) + " " + S(c.g) + " " + S(c.b);
    }
}
