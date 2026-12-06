using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// The Cinematic look's violet night sky (RealLight/Sky pass 4, RealLight/Lighting/NightSkyOverlay.cs) in Unity 5.6, in
/// numbers: tools\test-sky-shader.ps1 writes night-test-input.txt (the knots and the gate as NightSkyOverlay.Set
/// writes them, a real sky's uniforms as SkyOverlay's, directions) and runs
///   Unity.exe -batchmode -quit -projectPath . -executeMethod NightSkyShaderTest.Run
/// The pass drawn as the mod draws it (a command buffer at AfterImageEffectsOpaque, legacy deferred, HDR, linear),
/// the centre pixel read back for each direction:
///   night  -- the glow alone over a black sky (no model under it);
///   floor  -- over the real sky's pass 0 at AfterSkybox (the model x its weight): the floor by luminance;
///   box    -- a black box over the lower half: no glow on what was drawn (the depth mask);
///   layer  -- a premultiplied see-through layer (as Volumetric Weather's clouds) over the glow at alpha 0.5 and 1;
///   dr     -- Dynamic Resolution's way: the camera's target swapped at onPreCull for one smaller and one larger than
///             its own, put back after the render; the same camera twice in a frame; a size change between frames;
///   roof   -- a dark roof (2.5 km off) under the skyline through the glare's composite with its night air, with the
///             glow and without: the roof's light below the skyline and the sky's above it.
/// Writes night-test-output.txt.
/// </summary>
public static class NightSkyShaderTest
{
    private const int Size = 65;
    private const int RoofWidth = 512, RoofHeight = 288, Levels = 6;
    private const float Scatter = 0.7f;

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
            var night = new Material(shader);

            var directions = new List<Vector3>();
            float weight = 1f, gate = 1f, roofGrey = 0.112f, glareStrength = 0.06f, nightAir = 0.24f;
            Vector4 parameters = Vector4.zero;
            foreach (string raw in File.ReadAllLines(Path.Combine(dir, "night-test-input.txt")))
            {
                string[] p = raw.Split(' ');
                if (p.Length == 5 && p[0].StartsWith("_RLNight"))
                    night.SetVector(p[0], new Vector4(F(p[1]), F(p[2]), F(p[3]), F(p[4])));
                else if (p.Length == 5 && p[0].StartsWith("_RL"))
                {
                    // The real sky's uniforms: globals in the mod, read by pass 0 and by pass 4's floor alike.
                    sky.SetVector(p[0], new Vector4(F(p[1]), F(p[2]), F(p[3]), F(p[4])));
                    night.SetVector(p[0], new Vector4(F(p[1]), F(p[2]), F(p[3]), F(p[4])));
                }
                else if (p.Length >= 4 && p[0] == "dir")
                    directions.Add(new Vector3(F(p[1]), F(p[2]), F(p[3])));
                else if (p.Length == 2 && p[0] == "weight")
                    weight = F(p[1]);
                else if (p.Length == 2 && p[0] == "gate")
                    gate = F(p[1]);
                else if (p.Length == 2 && p[0] == "roof")
                    roofGrey = F(p[1]);
                else if (p.Length == 2 && p[0] == "glare")
                    glareStrength = F(p[1]);
                else if (p.Length == 2 && p[0] == "air")
                    nightAir = F(p[1]);
            }

            parameters = night.GetVector("_RLNightParams");
            Mesh cube = Cube();

            var cameraObject = new GameObject("night camera");
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.renderingPath = RenderingPath.DeferredLighting;
            camera.allowHDR = true;
            camera.allowMSAA = false;
            camera.fieldOfView = 30f;
            camera.nearClipPlane = 1f;
            camera.farClipPlane = 40000f;
            camera.depthTextureMode = DepthTextureMode.Depth;
            var target = new RenderTexture(Size, Size, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            camera.targetTexture = target;
            cameraObject.transform.position = new Vector3(0f, 50f, 0f);

            var nightBuffer = new CommandBuffer { name = "RealLight night sky (test)" };
            nightBuffer.DrawMesh(cube, Matrix4x4.identity, night, 0, 4);
            var skyBuffer = new CommandBuffer { name = "RealLight sky (test)" };
            skyBuffer.DrawMesh(cube, Matrix4x4.identity, sky, 0, 0);

            // NIGHT: the glow alone, over black (no model: weight 0).
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0f, 0f, 0f, 0f);
            night.SetVector("_RLNightParams", new Vector4(gate, 0f, parameters.z, parameters.w));
            camera.AddCommandBuffer(CameraEvent.AfterImageEffectsOpaque, nightBuffer);
            foreach (Vector3 d in directions)
            {
                Look(cameraObject, d);
                Color c = Grab(camera, target, Size);
                output.AppendLine("night " + V(d) + " got " + C(c));
            }

            // FLOOR: over the real sky (pass 0 at AfterSkybox, its cover 1 over the skybox) x its weight.
            camera.clearFlags = CameraClearFlags.Skybox;
            RenderSettings.skybox = new Material(Shader.Find("Skybox/Procedural"));
            camera.AddCommandBuffer(CameraEvent.AfterSkybox, skyBuffer);
            night.SetVector("_RLNightParams", new Vector4(1f, weight, parameters.z, parameters.w));
            foreach (Vector3 d in directions)
            {
                Look(cameraObject, d);
                Color c = Grab(camera, target, Size);
                output.AppendLine("floor " + V(d) + " got " + C(c));
            }

            // The sky alone (for the same directions): the existing pass 0 untouched by pass 4's presence.
            camera.RemoveCommandBuffer(CameraEvent.AfterImageEffectsOpaque, nightBuffer);
            foreach (Vector3 d in directions)
            {
                Look(cameraObject, d);
                Color c = Grab(camera, target, Size);
                output.AppendLine("model " + V(d) + " got " + C(c));
            }

            camera.RemoveCommandBuffer(CameraEvent.AfterSkybox, skyBuffer);
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.AddCommandBuffer(CameraEvent.AfterImageEffectsOpaque, nightBuffer);
            night.SetVector("_RLNightParams", new Vector4(gate, 0f, parameters.z, parameters.w));

            // BOX: a black box over the lower half of the frame (looking 5 deg up): nothing on it, the glow over it.
            GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.GetComponent<Renderer>().sharedMaterial = new Material(Shader.Find("Standard")) { color = Color.black };
            Look(cameraObject, new Vector3(0f, Mathf.Sin(5f * Mathf.Deg2Rad), Mathf.Cos(5f * Mathf.Deg2Rad)));
            box.transform.position = cameraObject.transform.position + new Vector3(0f, -55f, 400f);
            box.transform.localScale = new Vector3(2000f, 110f, 10f);
            Color[] framed = GrabAll(camera, target, Size);
            float onBox = 0f, aboveBox = 0f;
            int boxPixels = 0;
            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    Color c = framed[y * Size + x];
                    if (y < 20)
                    {
                        onBox = Mathf.Max(onBox, c.r + c.g + c.b);
                        boxPixels++;
                    }
                    else if (y > 45)
                        aboveBox = Mathf.Max(aboveBox, c.r + c.g + c.b);
                }
            }
            output.AppendLine("box most on it " + S(onBox) + " over " + boxPixels + " px, most above it " + S(aboveBox) +
                              " | rows " + C(framed[5 * Size + 32]) + " / " + C(framed[50 * Size + 32]));
            UnityEngine.Object.DestroyImmediate(box);

            // LAYER: a premultiplied layer (queue 3000, no depth) 10 m in front, at alpha 0.5 and 1, looking 30 deg up.
            Shader premul = Shader.Find("Hidden/RealLightTest/Premul");
            GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            UnityEngine.Object.DestroyImmediate(quad.GetComponent<Collider>());
            var layer = new Material(premul);
            quad.GetComponent<Renderer>().sharedMaterial = layer;
            Vector3 up30 = new Vector3(0f, 0.5f, Mathf.Sqrt(0.75f));
            Look(cameraObject, up30);
            quad.transform.position = cameraObject.transform.position + up30 * 10f;
            quad.transform.rotation = Quaternion.LookRotation(up30);
            quad.transform.localScale = Vector3.one * 50f;
            foreach (float a in new[] { 0.5f, 1f })
            {
                layer.SetColor("_Colour", new Color(0.05f, 0.04f, 0.08f, a)); // a Color property: uploaded sRGB -> linear (the script decodes it)
                Color c = Grab(camera, target, Size);
                output.AppendLine("layer " + S(a) + " got " + C(c));
            }
            UnityEngine.Object.DestroyImmediate(quad);

            // DR: the target swapped at onPreCull for a smaller / larger one, put back after the render; twice a frame;
            // the size changed between frames. Each read from the swapped target, compared with the plain run.
            var small = new RenderTexture(33, 33, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            var large = new RenderTexture(129, 129, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            RenderTexture swap = null;
            Camera.CameraCallback pre = c => { if (c == camera && swap != null) c.targetTexture = swap; };
            Camera.CameraCallback post = c => { if (c == camera && swap != null) c.targetTexture = target; };
            Camera.onPreCull += pre;
            Camera.onPostRender += post;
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

            // DR with geometry: the black box at both sizes (the depth mask at the swapped size).
            box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.GetComponent<Renderer>().sharedMaterial = new Material(Shader.Find("Standard")) { color = Color.black };
            Look(cameraObject, new Vector3(0f, Mathf.Sin(5f * Mathf.Deg2Rad), Mathf.Cos(5f * Mathf.Deg2Rad)));
            box.transform.position = cameraObject.transform.position + new Vector3(0f, -55f, 400f);
            box.transform.localScale = new Vector3(2000f, 110f, 10f);
            foreach (RenderTexture rt in new[] { small, large })
            {
                swap = rt;
                Color[] all = GrabAllFrom(camera, rt);
                float most = 0f, sky1 = 0f;
                int n = rt.width;
                for (int y = 0; y < n * 20 / Size; y++)
                    for (int x = 0; x < n; x++)
                        most = Mathf.Max(most, all[y * n + x].r + all[y * n + x].g + all[y * n + x].b);
                sky1 = all[(n * 50 / Size) * n + n / 2].r;
                output.AppendLine("drbox " + n + " most on it " + S(most) + " above " + S(sky1));
            }
            swap = null;
            Camera.onPreCull -= pre;
            Camera.onPostRender -= post;
            UnityEngine.Object.DestroyImmediate(box);
            camera.RemoveCommandBuffer(CameraEvent.AfterImageEffectsOpaque, nightBuffer);

            // ROOF: a dark roof under the skyline, 2.5 km off, through the glare composite (GlarePass's pyramid and
            // night air), with the glow and without.
            Roof(output, night, cube, roofGrey, glareStrength, nightAir, gate, parameters);
        }
        catch (Exception e)
        {
            output.AppendLine("EXCEPTION " + e);
        }

        File.WriteAllText(Path.Combine(dir, "night-test-output.txt"), output.ToString());
    }

    private static void Roof(StringBuilder output, Material night, Mesh cube, float grey, float strength, float air, float gate, Vector4 parameters)
    {
        Shader glare = AssetDatabase.LoadAssetAtPath<Shader>("Assets/RealLight/Glare.shader");
        var glareMaterial = new Material(glare);
        CommandBuffer pyramid = Pyramid(glareMaterial);

        var cameraObject = new GameObject("roof camera");
        Camera cam = cameraObject.AddComponent<Camera>();
        cam.renderingPath = RenderingPath.DeferredLighting;
        cam.allowHDR = true;
        cam.allowMSAA = false;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
        cam.fieldOfView = 40f;
        cam.nearClipPlane = 1f;
        cam.farClipPlane = 40000f;
        cam.depthTextureMode = DepthTextureMode.Depth;
        var target = new RenderTexture(RoofWidth, RoofHeight, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
        cam.targetTexture = target;
        cameraObject.transform.position = new Vector3(0f, 100f, 0f);
        cameraObject.transform.rotation = Quaternion.LookRotation(Vector3.forward, Vector3.up);

        // The roof: an unlit grey wall 2.5 km off whose top is at the camera's height (the skyline at mid-frame).
        GameObject wall = GameObject.CreatePrimitive(PrimitiveType.Quad);
        UnityEngine.Object.DestroyImmediate(wall.GetComponent<Collider>());
        var unlit = new Material(Shader.Find("Unlit/Color"));
        float encoded = Mathf.LinearToGammaSpace(grey); // a Color property is uploaded sRGB -> linear: this lands on grey
        unlit.color = new Color(encoded, encoded, encoded, 1f);
        wall.GetComponent<Renderer>().sharedMaterial = unlit;
        wall.transform.position = new Vector3(0f, 100f - 2000f, 2500f);
        wall.transform.localScale = new Vector3(20000f, 4000f, 1f);

        var nightBuffer = new CommandBuffer { name = "RealLight night sky (roof test)" };
        nightBuffer.DrawMesh(cube, Matrix4x4.identity, night, 0, 4);
        night.SetVector("_RLNightParams", new Vector4(gate, 0f, parameters.z, parameters.w));
        Shader.SetGlobalVector("_RLGlare", new Vector4(Scatter, strength, 0f, 0f));
        Shader.SetGlobalVector("_RLNightAir", new Vector4(air, 2500f, 0f, 0f));
        Shader.SetGlobalVector("_RLStar", Vector4.zero);
        Shader.SetGlobalVector("_RLDirtParams", Vector4.zero);
        cam.AddCommandBuffer(CameraEvent.BeforeImageEffects, pyramid);

        Color[] without = GrabAll(cam, target, RoofWidth, RoofHeight);
        cam.AddCommandBuffer(CameraEvent.AfterImageEffectsOpaque, nightBuffer);
        Color[] with = GrabAll(cam, target, RoofWidth, RoofHeight);
        cam.RemoveCommandBuffer(CameraEvent.AfterImageEffectsOpaque, nightBuffer);
        cam.RemoveCommandBuffer(CameraEvent.BeforeImageEffects, pyramid);
        Color[] bare = GrabAll(cam, target, RoofWidth, RoofHeight);
        Shader.SetGlobalVector("_RLNightAir", Vector4.zero);
        Shader.SetGlobalVector("_RLGlare", Vector4.zero);

        // The skyline's row: the first row from the bottom whose centre pixel is no longer the wall.
        int cx = RoofWidth / 2, edge = 0;
        for (int y = 0; y < RoofHeight; y++)
        {
            if (Mathf.Abs(bare[y * RoofWidth + cx].r - bare[cx].r) > 1e-4f)
            {
                edge = y;
                break;
            }
        }

        if (edge < 41 || edge > RoofHeight - 121)
        {
            output.AppendLine("roofless: no skyline found in the frame's middle (row " + edge + ", wall " + S(bare[cx].r) + ")");
            UnityEngine.Object.DestroyImmediate(wall);
            UnityEngine.Object.DestroyImmediate(cameraObject);
            return;
        }

        var line = new StringBuilder("roof skyline row " + edge + " bare " + S(bare[(edge - 10) * RoofWidth + cx].r));
        foreach (int below in new[] { 2, 6, 16, 40 })
        {
            int i = (edge - below) * RoofWidth + cx;
            line.Append(" below" + below + " " + C(without[i]) + " / " + C(with[i]));
        }
        foreach (int above in new[] { 4, 40, 120 })
        {
            int i = Mathf.Min(RoofHeight - 1, edge + above) * RoofWidth + cx;
            line.Append(" above" + above + " " + C(without[i]) + " / " + C(with[i]));
        }
        output.AppendLine(line.ToString());
        UnityEngine.Object.DestroyImmediate(wall);
        UnityEngine.Object.DestroyImmediate(cameraObject);
    }

    /// <summary>The glare's pyramid, as GlarePass.Build makes it (GlareShaderTest's).</summary>
    private static CommandBuffer Pyramid(Material material)
    {
        var cb = new CommandBuffer { name = "RealLight glare (test)" };
        var down = new int[Levels];
        var up = new int[Levels];
        var w = new int[Levels];
        var h = new int[Levels];
        for (int i = 0; i < Levels; i++)
        {
            w[i] = Math.Max(1, RoofWidth >> (i + 1));
            h[i] = Math.Max(1, RoofHeight >> (i + 1));
            down[i] = Shader.PropertyToID("_RLGlareDown" + i);
            up[i] = Shader.PropertyToID("_RLGlareUp" + i);
            cb.GetTemporaryRT(down[i], w[i], h[i], 0, FilterMode.Bilinear, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        }

        cb.SetGlobalVector("_RLGlareTexel", new Vector4(1f / RoofWidth, 1f / RoofHeight, 0f, 0f));
        cb.Blit(BuiltinRenderTextureType.CameraTarget, down[0], material, 0);
        for (int i = 1; i < Levels; i++)
        {
            cb.SetGlobalVector("_RLGlareTexel", new Vector4(1f / w[i - 1], 1f / h[i - 1], 0f, 0f));
            cb.Blit(down[i - 1], down[i], material, 0);
        }

        int below = down[Levels - 1];
        for (int i = Levels - 2; i >= 0; i--)
        {
            cb.GetTemporaryRT(up[i], w[i], h[i], 0, FilterMode.Bilinear, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            cb.SetGlobalTexture("_RLGlareLow", below);
            cb.SetGlobalVector("_RLGlareTexel", new Vector4(1f / w[i + 1], 1f / h[i + 1], 0f, 0f));
            cb.Blit(down[i], up[i], material, 1);
            below = up[i];
        }

        cb.SetGlobalTexture("_RLGlareWide", down[Levels - 1]);
        cb.SetGlobalVector("_RLGlareWideSize", new Vector4(w[Levels - 1], h[Levels - 1], 0f, 0f));
        cb.Blit(below, BuiltinRenderTextureType.CameraTarget, material, 2);
        for (int i = 0; i < Levels; i++)
        {
            cb.ReleaseTemporaryRT(down[i]);
            if (i < Levels - 1)
                cb.ReleaseTemporaryRT(up[i]);
        }

        return cb;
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
        return GrabAll(camera, target, size, size);
    }

    private static Color[] GrabAll(Camera camera, RenderTexture target, int width, int height)
    {
        camera.Render();
        return Read(target, width, height);
    }

    /// <summary>Rendered with the target swapped at onPreCull (the callbacks), read from the swapped one.</summary>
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
