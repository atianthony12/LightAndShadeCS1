using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Real materials (RealLight/Materials) drawn as MaterialLayer.cs draws it: the sun's screen-space
/// shadow mask copied at LightEvent.AfterScreenspaceMask (white before the lights), the layer after the
/// final pass of a legacy deferred HDR camera with Light and Shade's lighting pass and shadow collector, as
/// in the game. A ground, a tall box, a tilted slab; a uniform reflection cube (every mip the same, so
/// the sky read is known exactly), a uniform open share, the sun off the axes with a shadow strength
/// of 0.8. Two views: across the scene, and low toward the sun (the forward glint). For each point the
/// pixel's colour without and with the layer, and what the shader read there (debug views: the mask,
/// the open share and n.v; the world position; the sky; the normal), so tools\test-material-shader.ps1
/// checks the colour against Materials.Layer on the CPU from the same inputs, and the inputs against
/// the scene.
///   Unity.exe -batchmode -quit -projectPath . -executeMethod MaterialShaderTest.Run
/// </summary>
public static class MaterialShaderTest
{
    private const int W = 480, H = 270;

    private struct Point
    {
        public string Name;
        public Vector3 At, Normal;

        public Point(string name, Vector3 at, Vector3 normal)
        {
            Name = name;
            At = at;
            Normal = normal.normalized;
        }
    }

    public static void Run()
    {
        var o = new StringBuilder();
        string dir = Directory.GetCurrentDirectory();
        ShadowQuality oldShadows = QualitySettings.shadows;
        ShadowResolution oldResolution = QualitySettings.shadowResolution;
        ShadowProjection oldProjection = QualitySettings.shadowProjection;
        int oldCascades = QualitySettings.shadowCascades;
        float oldDistance = QualitySettings.shadowDistance;
        BuiltinShaderType[] passTypes = { BuiltinShaderType.LegacyDeferredLighting, BuiltinShaderType.ScreenSpaceShadows };
        var oldModes = new BuiltinShaderMode[passTypes.Length];
        var oldShaders = new Shader[passTypes.Length];
        for (int k = 0; k < passTypes.Length; k++)
        {
            oldModes[k] = GraphicsSettings.GetShaderMode(passTypes[k]);
            oldShaders[k] = GraphicsSettings.GetCustomShader(passTypes[k]);
        }

        try
        {
            PlayerSettings.colorSpace = ColorSpace.Linear;
            GraphicsSettings.lightsUseLinearIntensity = false;
            QualitySettings.shadows = ShadowQuality.All;
            QualitySettings.shadowResolution = ShadowResolution.VeryHigh;
            QualitySettings.shadowProjection = ShadowProjection.StableFit;
            QualitySettings.shadowCascades = 4;
            QualitySettings.shadowDistance = 600f;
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

            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/RealLight/Materials.shader");
            o.AppendLine("shader " + (shader != null ? shader.name + " supported=" + shader.isSupported : "MISSING"));
            var layerMaterial = new Material(shader);
            var grey = new Material(AssetDatabase.LoadAssetAtPath<Shader>("Assets/Bench/GameBuilding.shader")) { color = new Color(0.4f, 0.38f, 0.35f) };

            // The scene.
            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.transform.localScale = new Vector3(60f, 1f, 60f);
            ground.GetComponent<Renderer>().sharedMaterial = grey;
            GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.transform.position = new Vector3(0f, 20f, 0f);
            box.transform.localScale = new Vector3(10f, 40f, 10f);
            box.GetComponent<Renderer>().sharedMaterial = grey;
            GameObject slab = GameObject.CreatePrimitive(PrimitiveType.Cube);
            slab.transform.position = new Vector3(35f, 3f, 10f);
            slab.transform.rotation = Quaternion.Euler(25f, -40f, 0f);
            slab.transform.localScale = new Vector3(12f, 2f, 12f);
            slab.GetComponent<Renderer>().sharedMaterial = grey;
            Vector3 slabUp = slab.transform.rotation * Vector3.up;

            // The sun, 20 degrees up at azimuth 30 (off the axes), shadow strength 0.8.
            float e = 20f * Mathf.Deg2Rad, az = 30f * Mathf.Deg2Rad;
            Vector3 toSun = new Vector3(Mathf.Sin(az) * Mathf.Cos(e), Mathf.Sin(e), Mathf.Cos(az) * Mathf.Cos(e));
            var sunObject = new GameObject("test sun");
            Light sun = sunObject.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = 0.8f;
            sun.shadowBias = 0.05f;
            sun.shadowNormalBias = 0.4f;
            sun.color = new Color(1f, 0.92f, 0.8f);
            sun.intensity = 1.6f;
            sunObject.transform.rotation = Quaternion.LookRotation(-toSun);

            // The layer's inputs, as MaterialLayer.SetGlobals sets them.
            Vector4 sunLight = new Vector4(1.6f, 1.4f, 1.1f, 1f - sun.shadowStrength);
            Vector4 ungain = new Vector4(1.5f, 2f, 2.5f, 0f);
            Vector4 city = new Vector4(0.05f, 0.04f, 0.03f, 0f);
            // A uniform cube, drawn as ReflectionCube draws its own (a camera's RenderToCubemap into a
            // mipmapped ARGBHalf cube), cleared to one colour: every direction and mip the same.
            Color cubeColour = new Color(0.3f, 0.5f, 0.9f, 1f).linear;
            const float open = 0.6f;
            var cube = new RenderTexture(16, 16, 16, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
            {
                dimension = TextureDimension.Cube,
                useMipMap = true,
                autoGenerateMips = true,
                filterMode = FilterMode.Trilinear,
            };
            cube.Create();
            var cubeCamObject = new GameObject("test cube camera");
            Camera cubeCam = cubeCamObject.AddComponent<Camera>();
            cubeCam.enabled = false;
            cubeCam.clearFlags = CameraClearFlags.SolidColor;
            cubeCam.backgroundColor = new Color(0.3f, 0.5f, 0.9f, 1f);
            cubeCam.cullingMask = 0;
            cubeCam.allowHDR = true;
            cubeCam.renderingPath = RenderingPath.Forward;
            cubeCam.RenderToCubemap(cube);
            UnityEngine.Object.DestroyImmediate(cubeCamObject);
            var openTexture = new Texture2D(4, 4, TextureFormat.RGBA32, false, true);
            var opens = new Color[16];
            for (int t = 0; t < opens.Length; t++)
                opens[t] = new Color(0f, 0f, 0f, open);
            openTexture.SetPixels(opens);
            openTexture.Apply(false);

            Shader.SetGlobalVector("_RLMatSun", sunLight);
            // The back-scatter lobe off for every case but its own down-sun one (2026-12-03).
            Shader.SetGlobalVector("_RLGlintBack", Vector4.zero);
            Shader.SetGlobalVector("_RLMatSunDir", new Vector4(toSun.x, toSun.y, toSun.z, 0f));
            Shader.SetGlobalTexture("_RLMatCube", cube);
            Shader.SetGlobalVector("_RLMatUngain", ungain);
            Shader.SetGlobalVector("_RLMatCity", city);
            Shader.SetGlobalTexture("_RLIndirectRaw", openTexture);
            o.AppendLine("input sun " + V4(sunLight) + " | toward " + V3(toSun) + " | ungain " + V4(ungain) + " | city " + V4(city) +
                         " | cube " + cubeColour.r.ToString("R", CultureInfo.InvariantCulture) + " " + cubeColour.g.ToString("R", CultureInfo.InvariantCulture) +
                         " " + cubeColour.b.ToString("R", CultureInfo.InvariantCulture) + " | open " + open.ToString("R", CultureInfo.InvariantCulture));

            // The command buffers, as MaterialLayer builds them.
            var quad = new Mesh();
            quad.vertices = new[] { new Vector3(-1f, -1f, 0f), new Vector3(1f, -1f, 0f), new Vector3(1f, 1f, 0f), new Vector3(-1f, 1f, 0f) };
            quad.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            quad.bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f);
            int maskId = Shader.PropertyToID("_RLSunMaskCopy");
            var noMask = new CommandBuffer { name = "no mask" };
            noMask.SetGlobalTexture("_RLSunMask", Texture2D.whiteTexture);
            var copyMask = new CommandBuffer { name = "copy mask" };
            copyMask.GetTemporaryRT(maskId, -1, -1, 0, FilterMode.Point, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            copyMask.Blit(BuiltinRenderTextureType.CurrentActive, maskId);
            copyMask.SetGlobalTexture("_RLSunMask", maskId);
            var layer = new CommandBuffer { name = "layer" };
            layer.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
            layer.DrawMesh(quad, Matrix4x4.identity, layerMaterial, 0, 0);

            var camObject = new GameObject("test camera");
            Camera cam = camObject.AddComponent<Camera>();
            cam.renderingPath = RenderingPath.DeferredLighting;
            cam.allowHDR = true;
            cam.allowMSAA = false;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.2f, 0.3f, 0.5f, 1f);
            cam.fieldOfView = 40f;
            cam.nearClipPlane = 1f;
            cam.farClipPlane = 4000f;
            var target = new RenderTexture(W, H, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            cam.targetTexture = target;
            var read = new Texture2D(W, H, TextureFormat.RGBAFloat, false, true);

            var views = new[]
            {
                new { Name = "across", Camera = new Vector3(70f, 60f, -100f), Target = new Vector3(5f, 8f, -10f),
                      Points = new[]
                      {
                          // On the box's shadow's middle line (away from the sun's azimuth), 36 m out.
                          new Point("ground-shadow", new Vector3(-18f, 0f, -31f), Vector3.up),
                          new Point("ground-sun", new Vector3(40f, 0f, -30f), Vector3.up),
                          new Point("box-away", new Vector3(0f, 20f, -5f), Vector3.back),
                          new Point("box-east", new Vector3(5f, 22f, -1f), Vector3.right),
                          new Point("box-top", new Vector3(1f, 40f, -1f), Vector3.up),
                          new Point("slab", slab.transform.position + slabUp * 1f, slabUp),
                      } },
                new { Name = "toward-sun", Camera = new Vector3(-60f, 5f, -260f), Target = new Vector3(-40f, 0f, -150f),
                      Points = new[]
                      {
                          new Point("ground-far", new Vector3(-30f, 0f, -110f), Vector3.up),
                          new Point("ground-mid", new Vector3(-40f, 0f, -170f), Vector3.up),
                          new Point("ground-near", new Vector3(-50f, 0f, -220f), Vector3.up),
                      } },
            };

            // The layer's albedo tables, from the DLL (tools\test-material-shader.ps1): "albedo <roughness> v0 .. v31".
            var tables = new Dictionary<float, float[]>();
            foreach (string raw in File.ReadAllLines(Path.Combine(dir, "material-test-input.txt")))
            {
                string[] p = raw.Split(' ');
                if (p.Length < 3 || p[0] != "albedo")
                    continue;
                var t = new float[p.Length - 2];
                for (int k = 0; k < t.Length; k++)
                    t[k] = float.Parse(p[k + 2], CultureInfo.InvariantCulture);
                tables[float.Parse(p[1], CultureInfo.InvariantCulture)] = t;
            }

            foreach (float roughness in new[] { 0.7f, 0.4f })
            foreach (float strength in new[] { 1f, 0f })
            {
                float r = Mathf.Max(roughness, 0.045f);
                Shader.SetGlobalVector("_RLMat", new Vector4(roughness, strength, roughness * (1.7f - 0.7f * roughness) * 6f, r * r));
                Shader.SetGlobalFloatArray("_RLMatAlbedo", tables[roughness]);
                o.AppendLine("case roughness " + S(roughness) + " strength " + S(strength));
                foreach (var view in views)
                {
                    camObject.transform.position = view.Camera;
                    camObject.transform.LookAt(view.Target);
                    o.AppendLine("view " + view.Name + " " + V3(view.Camera));

                    var drawn = new Dictionary<string, Color[]>();
                    foreach (string run in new[] { "before", "after", "d1", "d2", "d3", "d4" })
                    {
                        bool on = run != "before";
                        Shader.SetGlobalFloat("_RLMatDebug", run == "d1" ? 1f : run == "d2" ? 2f : run == "d3" ? 3f : run == "d4" ? 4f : 0f);
                        if (on)
                        {
                            cam.AddCommandBuffer(CameraEvent.BeforeLighting, noMask);
                            cam.AddCommandBuffer(CameraEvent.AfterFinalPass, layer);
                            sun.AddCommandBuffer(LightEvent.AfterScreenspaceMask, copyMask);
                        }
                        cam.Render();
                        if (on)
                        {
                            cam.RemoveCommandBuffer(CameraEvent.BeforeLighting, noMask);
                            cam.RemoveCommandBuffer(CameraEvent.AfterFinalPass, layer);
                            sun.RemoveCommandBuffer(LightEvent.AfterScreenspaceMask, copyMask);
                        }
                        RenderTexture.active = target;
                        read.ReadPixels(new Rect(0, 0, W, H), 0, 0, false);
                        RenderTexture.active = null;
                        var at = new Color[view.Points.Length + 1];
                        for (int k = 0; k < view.Points.Length; k++)
                            at[k] = Pixel(read, cam.WorldToScreenPoint(view.Points[k].At));
                        // A sky pixel: the top centre.
                        at[view.Points.Length] = read.GetPixel(W / 2, H - 3);
                        drawn[run] = at;
                    }
                    Shader.SetGlobalFloat("_RLMatDebug", 0f);

                    for (int k = 0; k < view.Points.Length; k++)
                    {
                        Point pt = view.Points[k];
                        Vector3 toPoint = pt.At - view.Camera;
                        RaycastHit hit;
                        bool seen = Physics.Raycast(view.Camera, toPoint.normalized, out hit, toPoint.magnitude + 1f) && (hit.point - pt.At).magnitude < 0.5f;
                        o.AppendLine("point " + view.Name + " " + pt.Name + (seen ? "" : "-HIDDEN") + " at " + V3(pt.At) + " n " + V3(pt.Normal) +
                                     " | before " + C(drawn["before"][k]) + " | after " + C(drawn["after"][k]) + " | d1 " + C(drawn["d1"][k]) +
                                     " | d2 " + C(drawn["d2"][k]) + " | d3 " + C(drawn["d3"][k]) + " | d4 " + C(drawn["d4"][k]));
                    }
                    int s = view.Points.Length;
                    o.AppendLine("sky " + view.Name + " | before " + C(drawn["before"][s]) + " | after " + C(drawn["after"][s]));
                }
            }

            // The order after the final pass (MaterialLayer.KeepFirst): a buffer that copies the picture
            // there (as Real Glass's does: the pixel under each pane) added before the layer, as when the
            // layer comes back after it; then the layer put first by taking the others off and adding
            // them back behind it, found by name (GetCommandBuffers hands back new wrappers), the
            // wrappers collected. The copy must then hold the picture with the layer in it.
            {
                float r = 0.7f;
                Shader.SetGlobalVector("_RLMat", new Vector4(r, 1f, r * (1.7f - 0.7f * r) * 6f, r * r));
                Shader.SetGlobalFloatArray("_RLMatAlbedo", tables[r]);
                Shader.SetGlobalFloat("_RLMatDebug", 0f);
                camObject.transform.position = views[0].Camera;
                camObject.transform.LookAt(views[0].Target);
                var copied = new RenderTexture(W, H, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
                var copy = new CommandBuffer { name = "copy of the picture" };
                copy.Blit(BuiltinRenderTextureType.CameraTarget, copied);
                cam.AddCommandBuffer(CameraEvent.AfterFinalPass, copy);
                cam.AddCommandBuffer(CameraEvent.BeforeLighting, noMask);
                cam.AddCommandBuffer(CameraEvent.AfterFinalPass, layer);
                sun.AddCommandBuffer(LightEvent.AfterScreenspaceMask, copyMask);
                Vector3 at = cam.WorldToScreenPoint(views[0].Points[2].At);
                foreach (string run in new[] { "added", "moved" })
                {
                    if (run == "moved")
                    {
                        CommandBuffer[] after = cam.GetCommandBuffers(CameraEvent.AfterFinalPass);
                        cam.RemoveCommandBuffers(CameraEvent.AfterFinalPass);
                        cam.AddCommandBuffer(CameraEvent.AfterFinalPass, layer);
                        foreach (CommandBuffer b in after)
                            if (b.name != layer.name)
                                cam.AddCommandBuffer(CameraEvent.AfterFinalPass, b);
                        after = null;
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                        GC.Collect();
                    }

                    string names = "";
                    foreach (CommandBuffer b in cam.GetCommandBuffers(CameraEvent.AfterFinalPass))
                        names += (names.Length > 0 ? "," : "") + b.name.Replace(' ', '_');
                    cam.Render();
                    RenderTexture.active = target;
                    read.ReadPixels(new Rect(0, 0, W, H), 0, 0, false);
                    Color picture = Pixel(read, at);
                    RenderTexture.active = copied;
                    read.ReadPixels(new Rect(0, 0, W, H), 0, 0, false);
                    RenderTexture.active = null;
                    o.AppendLine("order " + run + " " + names + " | copy " + C(Pixel(read, at)) + " | picture " + C(picture));
                }

                cam.RemoveCommandBuffer(CameraEvent.AfterFinalPass, copy);
                cam.RemoveCommandBuffer(CameraEvent.BeforeLighting, noMask);
                cam.RemoveCommandBuffer(CameraEvent.AfterFinalPass, layer);
                sun.RemoveCommandBuffer(LightEvent.AfterScreenspaceMask, copyMask);
                o.AppendLine("order off " + cam.GetCommandBuffers(CameraEvent.AfterFinalPass).Length);
                copy.Release();
                copied.Release();
            }

            // The lacquer and metal checks below, on the scene the layer's checks set up: two panels off the
            // ground and the camera where it looks at them (the panels are not drawn for the checks' own sake).
            {
                var red = new Material(grey) { color = new Color(0.8f, 0.05f, 0.05f) };
                var green = new Material(grey) { color = new Color(0.05f, 0.8f, 0.05f) };
                GameObject redPanel = GameObject.CreatePrimitive(PrimitiveType.Cube);
                redPanel.name = "red";
                redPanel.transform.position = new Vector3(0f, 4f, -7f);
                redPanel.transform.localScale = new Vector3(14f, 8f, 1f);
                redPanel.GetComponent<Renderer>().sharedMaterial = red;
                GameObject greenPanel = GameObject.CreatePrimitive(PrimitiveType.Cube);
                greenPanel.name = "green";
                greenPanel.transform.position = new Vector3(-40f, 4f, -7f);
                greenPanel.transform.localScale = new Vector3(14f, 8f, 1f);
                greenPanel.GetComponent<Renderer>().sharedMaterial = green;

                Shader.SetGlobalVector("_RLMat", new Vector4(0.7f, 0f, 0.7f * (1.7f - 0.49f) * 6f, 0.49f));
                Shader.SetGlobalFloatArray("_RLMatAlbedo", tables[0.7f]);
                // The layer as MaterialLayer records it while dry: the layer alone (nothing dry reads a copy of the picture).
                var layerDry = new CommandBuffer { name = "dry layer" };
                layerDry.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
                layerDry.DrawMesh(quad, Matrix4x4.identity, layerMaterial, 0, 0);

                Vector3 eye = new Vector3(0f, 6f, -80f);
                camObject.transform.position = eye;
                camObject.transform.LookAt(new Vector3(0f, 4f, -20f));
                // Grass and soil patches on the grey ground (the lacquer and metal checks below see them as they
                // were), the light buffer kept as the shade by pixel keeps it (IndirectLight: _RLLightCopy +
                // _RLLightKept), the ambient probe as its mean.
                var grassMat = new Material(grey) { color = new Color(110f / 255f, 120f / 255f, 60f / 255f) };
                var soilMat = new Material(grey) { color = new Color(120f / 255f, 95f / 255f, 70f / 255f) };
                var patches = new List<GameObject>();
                var groundNames = new[] { "grass", "soil", "grey" };
                var groundPoints = new[] { new Vector3(-12f, 0.05f, -45f), new Vector3(12f, 0.05f, -55f), new Vector3(-20f, 0f, -60f) };
                for (int k = 0; k < 2; k++)
                {
                    GameObject patch = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    patch.name = groundNames[k];
                    patch.transform.position = new Vector3(groundPoints[k].x, 0.025f, groundPoints[k].z);
                    patch.transform.localScale = new Vector3(8f, 0.05f, 8f);
                    patch.GetComponent<Renderer>().sharedMaterial = k == 0 ? grassMat : soilMat;
                    patches.Add(patch);
                }

                int copyId = Shader.PropertyToID("_RLLightCopy");
                var keep = new CommandBuffer { name = "light kept" };
                keep.GetTemporaryRT(copyId, -1, -1, 0, FilterMode.Point, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
                keep.Blit(BuiltinRenderTextureType.PrepassLight, copyId);
                keep.SetGlobalFloat("_RLLightKept", 1f);
                var amb = new Vector4[9];
                Color ambMean = (RenderSettings.ambientSkyColor.linear + RenderSettings.ambientEquatorColor.linear + RenderSettings.ambientGroundColor.linear) * (1f / 3f);
                amb[0] = new Vector4(ambMean.r, ambMean.g, ambMean.b, 0f);
                Shader.SetGlobalVectorArray("_RLAmb", amb);
                Shader.SetGlobalFloat("_RLLightLdr", 0f);
                Shader.SetGlobalFloat("_RLMatDebug", 0f);
                // Metal and lacquer: a patch on the ground, as a dielectric, bare metal and lacquer.
                const float roadZ = -50f;
                var roadPoints = new[] { new Vector3(-20f, 0.05f, roadZ) };
                GameObject roadPatch = GameObject.CreatePrimitive(PrimitiveType.Cube);
                roadPatch.transform.position = new Vector3(-15f, 0.025f, roadZ);
                roadPatch.transform.localScale = new Vector3(90f, 0.05f, 6f);
                var roadPatchMaterial = new Material(grey);
                roadPatch.GetComponent<Renderer>().sharedMaterial = roadPatchMaterial;
                var flatGrid = new float[256];
                for (int k = 0; k < flatGrid.Length; k++)
                    flatGrid[k] = 0.08f;
                Shader.SetGlobalFloatArray("_RLMatGrid", flatGrid);
                Shader.SetGlobalVector("_RLMatChannel", new Vector4(1f, 1f, 0f, 0f));

                Shader.SetGlobalVector("_RLMatSunWhole", new Vector4(sunLight.x, sunLight.y, sunLight.z, 0f));
                var kinds = new[] { "plain", "dielectric", "metal", "lacquer" };
                var kindAlpha = new[] { 1f, 1f - 0.7f / 0.9f * 0.16f, 1f - 1f / 6f - 0.7f / 0.9f * 0.16f, 1f - 1f / 3f - 0.7f / 0.9f * 0.16f };
                Color[] paints = { new Color(0.75f, 0.2f, 0.15f), new Color(0.15f, 0.25f, 0.7f) };
                for (int p = 0; p < paints.Length; p++)
                {
                    roadPatchMaterial.color = paints[p];
                    var line = new StringBuilder("kind " + p);
                    for (int k = 0; k < kinds.Length; k++)
                    {
                        roadPatchMaterial.SetFloat("_NormalAlpha", kindAlpha[k]);
                        cam.AddCommandBuffer(CameraEvent.BeforeLighting, noMask);
                        cam.AddCommandBuffer(CameraEvent.BeforeFinalPass, keep);
                        cam.AddCommandBuffer(CameraEvent.AfterFinalPass, layerDry);
                        sun.AddCommandBuffer(LightEvent.AfterScreenspaceMask, copyMask);
                        cam.Render();
                        cam.RemoveCommandBuffer(CameraEvent.BeforeLighting, noMask);
                        cam.RemoveCommandBuffer(CameraEvent.BeforeFinalPass, keep);
                        cam.RemoveCommandBuffer(CameraEvent.AfterFinalPass, layerDry);
                        sun.RemoveCommandBuffer(LightEvent.AfterScreenspaceMask, copyMask);
                        RenderTexture.active = target;
                        read.ReadPixels(new Rect(0, 0, W, H), 0, 0, false);
                        RenderTexture.active = null;
                        line.Append(" | " + kinds[k] + " " + C(Pixel(read, cam.WorldToScreenPoint(roadPoints[0]))));
                    }
                    o.AppendLine(line.ToString());
                }

                // The back-scatter lobe (2026-12-03) DOWN-SUN on the material by pixel: a patch on the sun's side of the box
                // (lit, nothing between), the camera on the sun's side looking along the sun's own direction at it (v = l),
                // as a dielectric and as bare metal at the smoothest roughness (the metal's own GGX lobe then a ten-thousandth
                // of the back lobe there), the lobe off and on (rho 0.04 = the row's 100%, alpha 0.25), with what is
                // reflected (debug 5) and the mask (debug 1) for the CPU. The metal must take the lobe at its own rho, not x
                // its F0 of 1 (x25). Every line above ran with the lobe at 0.
                {
                    Vector3 backPoint = new Vector3(40f, 0.05f, 60f);
                    GameObject backPatch = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    backPatch.transform.position = new Vector3(backPoint.x, 0.025f, backPoint.z);
                    backPatch.transform.localScale = new Vector3(12f, 0.05f, 12f);
                    backPatch.GetComponent<Renderer>().sharedMaterial = roadPatchMaterial;
                    roadPatchMaterial.color = paints[0];
                    Vector3 backEye = backPoint + toSun * 60f;
                    camObject.transform.position = backEye;
                    camObject.transform.LookAt(backPoint);
                    var backUniform = new Vector4(0.04f, 0.25f, 0f, 0f);
                    o.AppendLine("backcase eye " + V3(backEye) + " at " + V3(backPoint) + " | back " + V4(backUniform) + " | sunwhole " + V4(sunLight));
                    foreach (int kind in new[] { 0, 1 })
                    {
                        float channel = KindAlpha(kind, 0.1f);
                        roadPatchMaterial.SetFloat("_NormalAlpha", channel);
                        var line = new StringBuilder("backcase " + (kind == 0 ? "dielectric" : "metal") + " channel " + S(channel));
                        foreach (string run in new[] { "base", "off", "on", "mask", "reflected" })
                        {
                            Shader.SetGlobalVector("_RLGlintBack", run == "on" ? backUniform : Vector4.zero);
                            Shader.SetGlobalFloat("_RLMatDebug", run == "mask" ? 1f : run == "reflected" ? 5f : 0f);
                            cam.AddCommandBuffer(CameraEvent.BeforeLighting, noMask);
                            cam.AddCommandBuffer(CameraEvent.BeforeFinalPass, keep);
                            if (run != "base")
                                cam.AddCommandBuffer(CameraEvent.AfterFinalPass, layerDry);
                            sun.AddCommandBuffer(LightEvent.AfterScreenspaceMask, copyMask);
                            cam.Render();
                            cam.RemoveCommandBuffer(CameraEvent.BeforeLighting, noMask);
                            cam.RemoveCommandBuffer(CameraEvent.BeforeFinalPass, keep);
                            if (run != "base")
                                cam.RemoveCommandBuffer(CameraEvent.AfterFinalPass, layerDry);
                            sun.RemoveCommandBuffer(LightEvent.AfterScreenspaceMask, copyMask);
                            RenderTexture.active = target;
                            read.ReadPixels(new Rect(0, 0, W, H), 0, 0, false);
                            RenderTexture.active = null;
                            line.Append(" | " + run + " " + C(Pixel(read, cam.WorldToScreenPoint(backPoint))));
                        }
                        o.AppendLine(line.ToString());
                    }
                    Shader.SetGlobalVector("_RLGlintBack", Vector4.zero);
                    Shader.SetGlobalFloat("_RLMatDebug", 0f);
                    UnityEngine.Object.DestroyImmediate(backPatch);
                }

                Shader.SetGlobalVector("_RLMatChannel", Vector4.zero);
                UnityEngine.Object.DestroyImmediate(roadPatch);

                Shader.SetGlobalFloat("_RLMatDebug", 0f);
                Shader.SetGlobalFloat("_RLLightKept", 0f);
                keep.Release();
                foreach (GameObject patch in patches)
                    UnityEngine.Object.DestroyImmediate(patch);

                layerDry.Release();
                UnityEngine.Object.DestroyImmediate(redPanel);
                UnityEngine.Object.DestroyImmediate(greenPanel);
            }

            // Screen-space reflections (2026-12-02): the box and the slab out of the way, the ground kept.
            box.SetActive(false);
            slab.SetActive(false);
            Ssr(o, cam, target, quad, layerMaterial, grey, sun, noMask, copyMask, sunLight);

            UnityEngine.Object.DestroyImmediate(ground);
            UnityEngine.Object.DestroyImmediate(box);
            UnityEngine.Object.DestroyImmediate(slab);
            UnityEngine.Object.DestroyImmediate(sunObject);
            UnityEngine.Object.DestroyImmediate(camObject);
        }
        catch (Exception ex)
        {
            o.AppendLine("EXCEPTION " + ex);
        }
        finally
        {
            QualitySettings.shadows = oldShadows;
            QualitySettings.shadowResolution = oldResolution;
            QualitySettings.shadowProjection = oldProjection;
            QualitySettings.shadowCascades = oldCascades;
            QualitySettings.shadowDistance = oldDistance;
            for (int k = 0; k < passTypes.Length; k++)
            {
                GraphicsSettings.SetCustomShader(passTypes[k], oldShaders[k]);
                GraphicsSettings.SetShaderMode(passTypes[k], oldModes[k]);
            }
        }

        File.WriteAllText(Path.Combine(dir, "material-test-output.txt"), o.ToString());
    }

    // ---- Screen-space reflections (2026-12-02, the row MaterialScreenReflections; Materials.shader Trace) -------------------
    //
    // The bounce history as the mod keeps it, by hand: IndirectLight.BuildHistory's buffer (the picture blitted to a
    // half-size temporary, Indirect.shader pass 3 into the history) after the layer at AfterFinalPass, and
    // IndirectLight.PreCull's rules in Camera.onPreCull -- the history half the render's size, resized in place (and NOT
    // valid for that render) when the render's size changes, valid when it was written by the render before (this frame's
    // or the last); _RLBounceHistory, _RLHistorySize, _RLPrevWorldToView (TRS(position, rotation).inverse of the render
    // before), _RLPrevProj (its projectionMatrix m00, m11), _RLBounce (valid, IndirectLight.HistoryTolerance 0.05).
    // The test's own: the history is written only by the renders that make it (Writing): the debug views read it as
    // the measuring render left it, and the frame number is the test's (one Unity frame runs the whole test).

    private const float HistoryTolerance = 0.05f;

    private sealed class TraceHistory
    {
        public Camera Camera;
        public Material Indirect;
        public Mesh Quad;
        public RenderTexture Texture;
        public CommandBuffer Buffer;
        public bool Writing, Made, Refit = true, Invalid;
        public int Frame, LastFrame = -10;
        public Matrix4x4 LastWorldToView = Matrix4x4.identity;
        public Vector4 LastProj;
        public readonly StringBuilder Seen = new StringBuilder();

        public void Create(int w, int h)
        {
            Texture = new RenderTexture(w, h, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
            {
                name = "test bounce history", filterMode = FilterMode.Bilinear
            };
            Texture.Create();
            Buffer = Build();
        }

        // IndirectLight.BuildHistory.
        private CommandBuffer Build()
        {
            int half = Shader.PropertyToID("_RLColourHalf");
            var cb = new CommandBuffer { name = "RealLight bounce history" };
            cb.GetTemporaryRT(half, Texture.width, Texture.height, 0, FilterMode.Bilinear, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            cb.Blit(BuiltinRenderTextureType.CameraTarget, half);
            cb.SetRenderTarget(Texture);
            cb.DrawMesh(Quad, Matrix4x4.identity, Indirect, 0, 3);
            cb.ReleaseTemporaryRT(half);
            return cb;
        }

        public void SetWriting(bool on)
        {
            if (on == Writing)
                return;
            if (on)
                Camera.AddCommandBuffer(CameraEvent.AfterFinalPass, Buffer);
            else
                Camera.RemoveCommandBuffer(CameraEvent.AfterFinalPass, Buffer);
            Writing = on;
        }

        // IndirectLight.PreCull's history part.
        public void PreCull(Camera c)
        {
            if (c != Camera)
                return;
            int w = Math.Max(1, c.pixelWidth / 2), h = Math.Max(1, c.pixelHeight / 2);
            bool valid = false;
            if (Refit && (Texture.width != w || Texture.height != h))
            {
                Texture.Release();
                Texture.width = w;
                Texture.height = h;
                Texture.Create();
                Made = false;
                if (Writing)
                    c.RemoveCommandBuffer(CameraEvent.AfterFinalPass, Buffer);
                Buffer.Release();
                Buffer = Build();
                if (Writing)
                    c.AddCommandBuffer(CameraEvent.AfterFinalPass, Buffer);
            }
            else
                valid = Made && (LastFrame == Frame - 1 || LastFrame == Frame);
            valid = valid && !Invalid;

            Shader.SetGlobalTexture("_RLBounceHistory", Texture);
            Shader.SetGlobalVector("_RLHistorySize", new Vector4(Texture.width, Texture.height, 1f / Texture.width, 1f / Texture.height));
            Shader.SetGlobalMatrix("_RLPrevWorldToView", LastWorldToView);
            Shader.SetGlobalVector("_RLPrevProj", LastProj);
            Shader.SetGlobalVector("_RLBounce", new Vector4(valid ? 1f : 0f, HistoryTolerance, 0f, 0f));
            Seen.Append("[" + c.pixelWidth + "x" + c.pixelHeight + " history " + Texture.width + "x" + Texture.height + (valid ? " valid]" : " not-valid]"));
            Transform t = c.transform;
            LastWorldToView = Matrix4x4.TRS(t.position, t.rotation, Vector3.one).inverse;
            Matrix4x4 p = c.projectionMatrix;
            LastProj = new Vector4(p.m00, p.m11, 0f, 0f);
            LastFrame = Frame;
            if (Writing)
                Made = true;
        }
    }

    // The normals' alpha that says this kind (0 dielectric, 1 metal, 2 lacquer) at this roughness (RLSurface.cginc).
    private static float KindAlpha(int kind, float roughness)
    {
        return 1f - kind / 6f - 0.16f * (1f - roughness) / 0.9f;
    }

    private static void SetTrace(float row, float frame)
    {
        // As MaterialLayer.SetTrace: the row, the frame (0 without Light and Shade's TAA), Materials.TraceSteps, Materials.TraceReach.
        Shader.SetGlobalVector("_RLMatTrace", new Vector4(row, frame, 32f, 300f));
    }

    private static Color[] ReadAll(RenderTexture rt)
    {
        var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGBAFloat, false, true);
        RenderTexture was = RenderTexture.active;
        RenderTexture.active = rt;
        tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0, false);
        RenderTexture.active = was;
        Color[] all = tex.GetPixels();
        UnityEngine.Object.DestroyImmediate(tex);
        return all;
    }

    private static Color At(Color[] img, int w, int h, Vector3 viewport)
    {
        int x = Mathf.Clamp(Mathf.FloorToInt(viewport.x * w), 0, w - 1), y = Mathf.Clamp(Mathf.FloorToInt(viewport.y * h), 0, h - 1);
        return img[y * w + x];
    }

    private static Color Bilinear(Color[] img, int w, int h, float u, float v)
    {
        float x = Mathf.Clamp(u * w - 0.5f, 0f, w - 1.001f), y = Mathf.Clamp(v * h - 0.5f, 0f, h - 1.001f);
        int x0 = (int)x, y0 = (int)y;
        float fx = x - x0, fy = y - y0;
        Color a = Color.Lerp(img[y0 * w + x0], img[y0 * w + x0 + 1], fx), b = Color.Lerp(img[(y0 + 1) * w + x0], img[(y0 + 1) * w + x0 + 1], fx);
        return Color.Lerp(a, b, fy);
    }

    private static float Lum(Color c)
    {
        return 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;
    }

    // Largest of the three channels' change, over the larger value (at least 0.01).
    private static float Moved(Color a, Color b)
    {
        float m = 0f;
        m = Mathf.Max(m, Mathf.Abs(a.r - b.r) / Mathf.Max(Mathf.Max(a.r, b.r), 0.01f));
        m = Mathf.Max(m, Mathf.Abs(a.g - b.g) / Mathf.Max(Mathf.Max(a.g, b.g), 0.01f));
        m = Mathf.Max(m, Mathf.Abs(a.b - b.b) / Mathf.Max(Mathf.Max(a.b, b.b), 0.01f));
        return m;
    }

    private static bool Same(Color a, Color b)
    {
        return a.r == b.r && a.g == b.g && a.b == b.b && a.a == b.a;
    }

    private static Vector3 Reflect(Vector3 i, Vector3 n)
    {
        return i - 2f * Vector3.Dot(n, i) * n;
    }

    /// <summary>
    /// A street: a smooth wall of the materials by pixel at x = 10 facing -x (out of the sun), a bright box across it turned
    /// 45 degrees so one face looks at both the wall and the camera (lit by the sun), a cylinder of the wall's material (its
    /// normal sweeps, so its rays run from straight ahead to straight back at the camera), the ground. The one material at
    /// strength 0 (only the materials by pixel draw), the grid flat 0.08, the light kept as the shade by pixel keeps it.
    /// </summary>
    private static void Ssr(StringBuilder o, Camera cam, RenderTexture target, Mesh quad, Material layerMaterial, Material grey, Light sun,
                            CommandBuffer noMask, CommandBuffer copyMask, Vector4 sunLight)
    {
        var indirect = new Material(AssetDatabase.LoadAssetAtPath<Shader>("Assets/RealLight/Indirect.shader"));
        Vector3 toSun = new Vector3(0.3f, 0.6f, -0.74f).normalized;
        sun.transform.rotation = Quaternion.LookRotation(-toSun);
        Shader.SetGlobalVector("_RLMatSunDir", new Vector4(toSun.x, toSun.y, toSun.z, 0f));
        Shader.SetGlobalVector("_RLMatSunWhole", new Vector4(sunLight.x, sunLight.y, sunLight.z, 0f));
        Shader.SetGlobalVector("_RLMat", new Vector4(0.7f, 0f, 0.7f * (1.7f - 0.49f) * 6f, 0.49f));
        var flatGrid = new float[256];
        for (int k = 0; k < flatGrid.Length; k++)
            flatGrid[k] = 0.08f;
        Shader.SetGlobalFloatArray("_RLMatGrid", flatGrid);
        Shader.SetGlobalFloat("_RLMatDebug", 0f);
        Shader.SetGlobalFloat("_RLLightLdr", 0f);

        var wallMat = new Material(grey) { color = new Color(0.45f, 0.45f, 0.45f) };
        GameObject wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
        wall.name = "wall";
        wall.transform.position = new Vector3(10.5f, 15f, 60f);
        wall.transform.localScale = new Vector3(1f, 30f, 120f);
        wall.GetComponent<Renderer>().sharedMaterial = wallMat;
        var boxMat = new Material(grey) { color = new Color(0.9f, 0.2f, 0.05f) };
        GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        box.name = "bright box";
        Vector3 boxCentre = new Vector3(-6f, 6f, 70f);
        box.transform.position = boxCentre;
        box.transform.rotation = Quaternion.Euler(0f, -45f, 0f);
        box.transform.localScale = new Vector3(8f, 12f, 8f);
        box.GetComponent<Renderer>().sharedMaterial = boxMat;
        GameObject cylinder = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        cylinder.name = "cylinder";
        cylinder.transform.position = new Vector3(-14f, 4f, 32f);
        cylinder.transform.localScale = new Vector3(6f, 4f, 6f);
        cylinder.GetComponent<Renderer>().sharedMaterial = wallMat;
        GameObject across = GameObject.CreatePrimitive(PrimitiveType.Cube);
        across.name = "wall across";
        across.transform.position = new Vector3(-20.5f, 15f, 70f);
        across.transform.localScale = new Vector3(1f, 30f, 140f);
        across.GetComponent<Renderer>().sharedMaterial = wallMat;
        across.SetActive(false);

        Vector3 eye = new Vector3(-4f, 9f, -30f);
        cam.transform.position = eye;
        cam.transform.LookAt(new Vector3(4f, 6f, 60f));
        Vector3 forward = cam.transform.forward;

        // The mirror point: where the line from the eye to the box face's image behind the wall crosses the wall.
        Vector3 faceNormal = box.transform.rotation * Vector3.back;
        Vector3 face = boxCentre + faceNormal * 4f;
        Vector3 image = new Vector3(20f - face.x, face.y, face.z);
        Vector3 mirror = eye + (image - eye) * ((10f - eye.x) / (image.x - eye.x));
        Vector3 skyPoint = new Vector3(10f, 25f, 40f);
        Vector3 wallN = Vector3.left;

        // The light kept as IndirectLight keeps it (for metal and lacquer), the layer as MaterialLayer records it while dry.
        int copyId = Shader.PropertyToID("_RLLightCopy");
        var keep = new CommandBuffer { name = "light kept" };
        keep.GetTemporaryRT(copyId, -1, -1, 0, FilterMode.Point, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        keep.Blit(BuiltinRenderTextureType.PrepassLight, copyId);
        keep.SetGlobalFloat("_RLLightKept", 1f);
        var layer = new CommandBuffer { name = "layer" };
        layer.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
        layer.DrawMesh(quad, Matrix4x4.identity, layerMaterial, 0, 0);
        cam.AddCommandBuffer(CameraEvent.BeforeLighting, noMask);
        cam.AddCommandBuffer(CameraEvent.BeforeFinalPass, keep);
        cam.AddCommandBuffer(CameraEvent.AfterFinalPass, layer);
        sun.AddCommandBuffer(LightEvent.AfterScreenspaceMask, copyMask);

        var history = new TraceHistory { Camera = cam, Indirect = indirect, Quad = quad };
        history.Create(W / 2, H / 2);
        Camera.CameraCallback pre = history.PreCull;
        Camera.onPreCull += pre;

        Func<float, Color[]> shoot = debug =>
        {
            Shader.SetGlobalFloat("_RLMatDebug", debug);
            cam.Render();
            Shader.SetGlobalFloat("_RLMatDebug", 0f);
            return ReadAll(target);
        };
        Action<int> make = frames =>
        {
            SetTrace(0f, 0f);
            history.SetWriting(true);
            for (int f = 0; f < frames; f++)
            {
                history.Frame++;
                shoot(0f);
            }
            history.SetWriting(false);
        };

        try
        {
            o.AppendLine("ssr mirror " + V3(mirror) + " sky " + V3(skyPoint) + " eye " + V3(eye));
            Shader.SetGlobalVector("_RLMatChannel", new Vector4(1f, 1f, 0f, 0f));
            Vector3 vpMirror = cam.WorldToViewportPoint(mirror), vpSky = cam.WorldToViewportPoint(skyPoint);

            // What the CPU says of a wall point's mirror ray: the surface it meets (Physics), n.r, where on the screen, how far
            // along the way (the walk's screen share: ua + du s), its camera-space z.
            Func<Vector3, Vector3, string> geo = (p, n) =>
            {
                Vector3 r = Reflect((p - eye).normalized, n);
                float z0 = Vector3.Dot(p - eye, forward);
                Vector3 a = p + n * (0.01f + 0.002f * z0);
                RaycastHit hit;
                if (!Physics.Raycast(a, r, out hit, 300f))
                    return "none 0 0 0 0 " + S(Vector3.Dot(r, forward));
                Vector3 ua = cam.WorldToViewportPoint(a), ub = cam.WorldToViewportPoint(a + r * 300f), uh = cam.WorldToViewportPoint(hit.point);
                float s = ((Vector2)(uh - ua)).magnitude / Mathf.Max(((Vector2)(ub - ua)).magnitude, 1e-6f);
                return hit.collider.gameObject.name.Replace(' ', '_') + " " + S(Vector3.Dot(hit.normal, r)) + " " + S(uh.x) + " " + S(uh.y) + " " + S(s) + " " +
                       S(Vector3.Dot(r, forward));
            };

            // 0. The history holds the picture with the layer in it (both after the final pass, the layer first).
            {
                Shader.SetGlobalVector("_RLMatChannel", new Vector4(1f, 1f, 0f, 0f));
                wallMat.SetFloat("_NormalAlpha", KindAlpha(1, 0.15f));
                make(2);
                Color with = Bilinear(ReadAll(history.Texture), history.Texture.width, history.Texture.height, vpMirror.x, vpMirror.y);
                Color picture = At(shoot(0f), W, H, vpMirror);
                cam.RemoveCommandBuffer(CameraEvent.AfterFinalPass, layer);
                make(1);
                Color without = Bilinear(ReadAll(history.Texture), history.Texture.width, history.Texture.height, vpMirror.x, vpMirror.y);
                cam.AddCommandBuffer(CameraEvent.AfterFinalPass, layer);
                o.AppendLine("ssr layer-in-history | with " + C(with) + " | without " + C(without) + " | picture " + C(picture));
            }

            // 1. The mirror point and a point whose ray meets nothing, each kind at roughness 0.15, then the roughness series
            // (a dielectric): today's (row 0) and traced (row 100%), what is reflected (debug 5), the weight / how sure /
            // roughness (debug 6), the footprint / along / steps (debug 7), the history where the CPU's ray meets the box.
            var cases = new[] { new { Kind = 0, R = 0.15f }, new { Kind = 1, R = 0.15f }, new { Kind = 2, R = 0.15f },
                                new { Kind = 0, R = 0.30f }, new { Kind = 0, R = 0.40f }, new { Kind = 0, R = 0.45f }, new { Kind = 0, R = 0.60f } };
            Color[] plainR1 = null;
            foreach (var c in cases)
            {
                wallMat.SetFloat("_NormalAlpha", KindAlpha(c.Kind, c.R));
                make(2);
                history.Frame++;
                SetTrace(0f, 0f);
                Color[] b0 = shoot(0f), r0 = shoot(5f);
                SetTrace(1f, 0f);
                Color[] b1 = shoot(0f), r1 = shoot(5f), w1 = shoot(6f), i1 = shoot(7f);
                Color[] hist = ReadAll(history.Texture);
                int hw = history.Texture.width, hh = history.Texture.height;
                if (c.Kind == 0 && c.R == 0.15f)
                    plainR1 = r1;

                foreach (var pt in new[] { new { Name = "mirror", At = mirror, Vp = vpMirror }, new { Name = "sky", At = skyPoint, Vp = vpSky } })
                {
                    string g = geo(pt.At, wallN);
                    string[] gs = g.Split(' ');
                    string histAt = "0 0 0 0";
                    if (gs[0] != "none")
                        histAt = C(Bilinear(hist, hw, hh, float.Parse(gs[2], CultureInfo.InvariantCulture), float.Parse(gs[3], CultureInfo.InvariantCulture)));
                    o.AppendLine("ssr point " + c.Kind + " " + S(c.R) + " " + pt.Name + " | b0 " + C(At(b0, W, H, pt.Vp)) + " | b1 " + C(At(b1, W, H, pt.Vp)) +
                                 " | r0 " + C(At(r0, W, H, pt.Vp)) + " | r1 " + C(At(r1, W, H, pt.Vp)) + " | w " + C(At(w1, W, H, pt.Vp)) +
                                 " | info " + C(At(i1, W, H, pt.Vp)) + " | hist " + histAt + " | geo " + g);
                }

                // The blur: along the row through the mirror point, the box's image in the wall (red over green) from its
                // plateau at the mirror point to the edge -- the pixels from 90% down to 10% of it.
                if (c.Kind == 0)
                {
                    int row = Mathf.FloorToInt(vpMirror.y * H), x0 = Mathf.FloorToInt(vpMirror.x * W);
                    float plateau = r1[row * W + x0].r - r1[row * W + x0].g;
                    int x90 = -1, x10 = -1;
                    for (int x = x0; x < W; x++)
                    {
                        Color px = r1[row * W + x];
                        float m = px.r - px.g;
                        if (x90 < 0 && m < 0.9f * plateau) x90 = x;
                        if (x10 < 0 && m < 0.1f * plateau) { x10 = x; break; }
                    }
                    o.AppendLine("ssr blur " + S(c.R) + " plateau " + S(plateau) + " edge " + (x10 >= 0 && x90 >= 0 ? (x10 - x90).ToString() : "none") +
                                 " from " + x90 + " to " + x10);
                }
            }

            // 2. Scans across the fades, a dielectric at 0.15: the cylinder's middle row (its rays from ahead -- some leaving the
            // screen at its left -- to straight back at the camera) and the wall's column through the mirror point. For each
            // pixel of the surface: the weight, the ray's camera-space z, today's and the traced colour.
            {
                wallMat.SetFloat("_NormalAlpha", KindAlpha(0, 0.15f));
                make(2);
                history.Frame++;
                SetTrace(0f, 0f);
                Color[] b0 = shoot(0f);
                SetTrace(1f, 0f);
                Color[] b1 = shoot(0f), w1 = shoot(6f), i1 = shoot(7f);
                var scans = new[]
                {
                    new { Name = "cylinder-row", Object = cylinder, Row = true, Line = Mathf.FloorToInt(cam.WorldToViewportPoint(new Vector3(-14f, 4f, 32f)).y * H) },
                    new { Name = "wall-column", Object = wall, Row = false, Line = Mathf.FloorToInt(vpMirror.x * W) },
                };
                foreach (var scan in scans)
                {
                    int count = 0, zeroW = 0, zeroSame = 0, back = 0, backSame = 0, offScreen = 0, offZero = 0;
                    // The fade's jump: the largest weight step between neighbours whose mirror rays meet the same surface (or
                    // both nothing) by the CPU -- where the surface met changes, the reflection's own content has an edge.
                    float weightJump = 0f, fadeJump = 0f, changeJump = 0f, contentJump = 0f, mostChange = 0f;
                    string at = "", fadeAt = "";
                    float lastW = float.NaN, lastChange = 0f;
                    Color lastB0 = Color.black;
                    string lastMet = "";
                    Vector3 lastNv = Vector3.zero;
                    Color lastInfo = Color.black, lastSure = Color.black;
                    int length = scan.Row ? W : H;
                    for (int k = 0; k < length; k++)
                    {
                        int x = scan.Row ? k : scan.Line, y = scan.Row ? scan.Line : k;
                        Ray ray = cam.ViewportPointToRay(new Vector3((x + 0.5f) / W, (y + 0.5f) / H, 0f));
                        RaycastHit onIt;
                        if (!Physics.Raycast(ray, out onIt, 1000f) || onIt.collider.gameObject != scan.Object)
                        {
                            lastW = float.NaN;
                            continue;
                        }
                        count++;
                        Color a0 = b0[y * W + x], a1 = b1[y * W + x];
                        float w = w1[y * W + x].r;
                        Vector3 r = Reflect(ray.direction, onIt.normal);
                        float dz = Vector3.Dot(r, forward);
                        float change = Lum(a1) - Lum(a0);
                        mostChange = Mathf.Max(mostChange, Mathf.Abs(change));
                        if (w <= 0f) { zeroW++; if (Same(a0, a1)) zeroSame++; }
                        if (dz <= -0.05f) { back++; if (Same(a0, a1)) backSame++; }
                        RaycastHit next;
                        bool meets = Physics.Raycast(onIt.point + onIt.normal * 0.05f, r, out next, 300f);
                        Vector3 nv = meets ? cam.WorldToViewportPoint(next.point) : Vector3.zero;
                        if (meets && (nv.x < 0f || nv.x > 1f || nv.y < 0f || nv.y > 1f || nv.z <= 0f)) { offScreen++; if (w <= 0f) offZero++; }
                        string met = meets ? next.collider.gameObject.name.Replace(' ', '_') : "nothing";
                        if (!float.IsNaN(lastW))
                        {
                            if (Mathf.Abs(w - lastW) > weightJump) { weightJump = Mathf.Abs(w - lastW); at = x + "," + y + " dz " + S(dz) + " met " + lastMet + ">" + met; }
                            // At the fade's jump, both neighbours: where the CPU's ray meets it (screen), the GPU's hit along
                            // the way and footprint (debug 7), how sure (debug 6 g).
                            if (met == lastMet && Mathf.Abs(w - lastW) > fadeJump)
                            {
                                fadeJump = Mathf.Abs(w - lastW);
                                Color info = i1[y * W + x];
                                fadeAt = x + "," + y + " dz " + S(dz) + " met " + met + " cpu-hit " + S(lastNv.x) + "," + S(lastNv.y) + ">" + S(nv.x) + "," + S(nv.y) +
                                         " gpu-along " + S(lastInfo.g) + ">" + S(info.g) + " sure " + S(lastSure.g) + ">" + S(w1[y * W + x].g);
                            }
                            changeJump = Mathf.Max(changeJump, Mathf.Abs(change - lastChange));
                            contentJump = Mathf.Max(contentJump, Mathf.Abs(Lum(a0) - Lum(lastB0)));
                        }
                        lastW = w;
                        lastChange = change;
                        lastB0 = a0;
                        lastMet = met;
                        lastNv = nv;
                        lastInfo = i1[y * W + x];
                        lastSure = w1[y * W + x];
                    }
                    o.AppendLine("ssr scan " + scan.Name + " pixels " + count + " | weight-jump " + S(weightJump) + " at " + at +
                                 " | fade-jump " + S(fadeJump) + " at " + fadeAt + " | change-jump " + S(changeJump) +
                                 " of most " + S(mostChange) + " | content-jump " + S(contentJump) + " | zero-weight " + zeroW + " same " + zeroSame +
                                 " | back " + back + " same " + backSame + " | off-screen " + offScreen + " weight-0 " + offZero);
                }

                // 3. The history not valid: today's picture, every pixel.
                history.Invalid = true;
                Color[] off = shoot(0f);
                history.Invalid = false;
                int differ = 0;
                for (int k = 0; k < off.Length; k++)
                    if (!Same(off[k], b0[k]))
                        differ++;
                // ... and the row at 0 against a render with no trace uniform set at all is the existing cases' (byte-identical).
                o.AppendLine("ssr invalid differ " + differ + " of " + off.Length);

                // 4. The TAA's load: the frame turned (5, then 6), the same history.
                SetTrace(1f, 5f);
                Color[] f5 = shoot(0f);
                SetTrace(1f, 6f);
                Color[] f6 = shoot(0f), w6 = shoot(6f);
                int moving = 0, traced = 0, movingTraced = 0;
                for (int k = 0; k < f5.Length; k++)
                {
                    bool m = Moved(f5[k], f6[k]) > 0.005f;
                    if (m) moving++;
                    if (w6[k].r > 0f) { traced++; if (m) movingTraced++; }
                }
                o.AppendLine("ssr taa moving " + moving + " of " + f5.Length + " traced " + traced + " moving-traced " + movingTraced);
            }

            // 5. Feedback: the wall across the street (the same smooth material) faces the first; 20 frames, each one's
            // picture the next one's history, the frame turning as under the TAA. Dielectric and metal, at 100% and 200%.
            across.SetActive(true);
            foreach (var fb in new[] { new { Kind = 0, Strength = 1f }, new { Kind = 0, Strength = 2f }, new { Kind = 1, Strength = 1f }, new { Kind = 1, Strength = 2f } })
            {
                wallMat.SetFloat("_NormalAlpha", KindAlpha(fb.Kind, 0.15f));
                Shader.SetGlobalVector("_RLMatChannel", new Vector4(1f, fb.Strength, 0f, 0f));
                make(2);
                history.SetWriting(true);
                var means = new List<float>();
                var mirrors = new List<float>();
                Color[] last = null, before = null;
                for (int f = 1; f <= 20; f++)
                {
                    history.Frame++;
                    SetTrace(1f, f & 63);
                    Color[] img = shoot(0f);
                    double sum = 0.0;
                    for (int k = 0; k < img.Length; k++)
                        sum += Lum(img[k]);
                    means.Add((float)(sum / img.Length));
                    mirrors.Add(Lum(At(img, W, H, vpMirror)));
                    before = last;
                    last = img;
                }
                history.SetWriting(false);
                // Growth between the last two frames, on pixels bright enough to measure (the darkest ones are the start's
                // noise: a few 1e-3 that move by their own size), and how many still rise by more than 0.5%.
                float growth = 0f;
                int rising = 0, falling = 0, measured = 0;
                for (int k = 0; k < last.Length; k++)
                {
                    float was = Lum(before[k]);
                    if (was < 0.02f)
                        continue;
                    measured++;
                    float g = Lum(last[k]) / was;
                    growth = Mathf.Max(growth, g);
                    if (g > 1.005f)
                        rising++;
                    if (g < 1f / 1.005f)
                        falling++;
                }
                // Rising as often as falling: the walk's start turning with the frame (noise), not light building up.
                var line = new StringBuilder("ssr feedback " + fb.Kind + " " + S(fb.Strength) + " | growth " + S(growth) + " rising " + rising + " falling " + falling +
                                             " of " + measured +
                                             " | last-over-first " + S(means[means.Count - 1] / Mathf.Max(means[0], 1e-6f)) + " | means");
                foreach (float m in means) line.Append(" " + S(m));
                line.Append(" | mirror");
                foreach (float m in mirrors) line.Append(" " + S(m));
                o.AppendLine(line.ToString());
            }
            across.SetActive(false);
            Shader.SetGlobalVector("_RLMatChannel", new Vector4(1f, 1f, 0f, 0f));

            // 6. Dynamic Resolution / Lumina, as tools\test-dr-camera.ps1 draws (Assets/DrProbe/DrProbeDummy): the game's
            // camera disabled, rendered from the stand-in's OnRenderImage with its target set BEFORE Render(). A dielectric at
            // 0.15; what is reflected at the mirror point (debug 5) and the weight (debug 6) against the plain run.
            {
                wallMat.SetFloat("_NormalAlpha", KindAlpha(0, 0.15f));
                cam.targetTexture = null;
                cam.enabled = false;
                cam.tag = "MainCamera";
                var screen = new RenderTexture(W, H, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { name = "screen" };
                screen.Create();
                var dummyObject = new GameObject("Lumina dynamic resolution");
                dummyObject.tag = "MainCamera";
                Camera dummyCamera = dummyObject.AddComponent<Camera>();
                dummyCamera.cullingMask = 0;
                dummyCamera.depth = -3f;
                dummyCamera.targetTexture = screen;
                var dummy = dummyObject.AddComponent<DrProbeDummy>();
                dummy.Game = cam;
                Func<int, int, string, RenderTexture> rt = (w, h, name) =>
                {
                    var t = new RenderTexture(w, h, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { name = name };
                    t.Create();
                    return t;
                };
                RenderTexture small = rt(W / 2, H / 2, "small"), small2 = rt(W / 2, H / 2, "small2"), large = rt(W * 2, H * 2, "large");
                // One frame of the stand-in: each target rendered in order; at each, the mirror point read.
                Func<RenderTexture[], float, Color[]> frame = (targets, debug) =>
                {
                    var seen = new Color[targets.Length];
                    dummy.Targets = targets;
                    dummy.AfterRender = i => seen[i] = At(ReadAll(targets[i]), targets[i].width, targets[i].height, vpMirror);
                    Shader.SetGlobalFloat("_RLMatDebug", debug);
                    dummyCamera.Render();
                    Shader.SetGlobalFloat("_RLMatDebug", 0f);
                    dummy.AfterRender = null;
                    return seen;
                };
                Color plainR = At(plainR1, W, H, vpMirror);
                string[] hitGeo = geo(mirror, wallN).Split(' ');
                Vector2 hitUv = new Vector2(float.Parse(hitGeo[2], CultureInfo.InvariantCulture), float.Parse(hitGeo[3], CultureInfo.InvariantCulture));
                Action<string, RenderTexture[], bool> run = (name, targets, newFrame) =>
                {
                    if (newFrame)
                        history.Frame++;
                    history.Seen.Length = 0;
                    history.SetWriting(true);
                    SetTrace(1f, 0f);
                    Color[] picture = frame(targets, 0f);
                    history.SetWriting(false);
                    string seenLine = history.Seen.ToString();
                    // What that frame reflected, read again without writing: the same frame, so these re-reads find the
                    // history this frame's render wrote, valid at its size (PreCull's rule) -- where the measured render had
                    // none (a resize), they trace and it did not. "traced" says what the MEASURED render did: its picture
                    // against today's picture (row 0, same targets); r / w are the re-reads' (what it would reflect).
                    history.Seen.Length = 0;
                    Color[] traced = frame(targets, 5f), weight = frame(targets, 6f);
                    SetTrace(0f, 0f);
                    Color[] today = frame(targets, 5f), todayPicture = frame(targets, 0f);
                    // The history itself where the CPU's mirror ray meets the box (what the trace should return, at this size).
                    Color[] hAll = ReadAll(history.Texture);
                    int hw = history.Texture.width, hh = history.Texture.height;
                    Color histHere = Bilinear(hAll, hw, hh, hitUv.x, hitUv.y);
                    // Its texels around there (luminance, 5 x 5, rows from the bottom; alpha = the depth ahead in the middle).
                    var around = new StringBuilder();
                    int cx = Mathf.FloorToInt(hitUv.x * hw), cy = Mathf.FloorToInt(hitUv.y * hh);
                    for (int yy = cy - 2; yy <= cy + 2; yy++)
                    {
                        around.Append(yy == cy - 2 ? "" : " /");
                        for (int xx = cx - 2; xx <= cx + 2; xx++)
                            around.Append(" " + (xx >= 0 && yy >= 0 && xx < hw && yy < hh ? Lum(hAll[yy * hw + xx]).ToString("F3", CultureInfo.InvariantCulture) : "-"));
                    }
                    var line = new StringBuilder("ssr dr " + name + " | history " + seenLine + " | reads " + history.Seen + " | hist " + C(histHere) +
                                                 " | around" + around + " depth " + S(hAll[cy * hw + cx].a));
                    for (int i = 0; i < targets.Length; i++)
                        line.Append(" | " + targets[i].name + " traced " + (Same(picture[i], todayPicture[i]) ? "no" : "yes") + " picture " + C(picture[i]) +
                                    " today-picture " + C(todayPicture[i]) + " r " + C(traced[i]) + " w " + S(weight[i].r) + " today " + C(today[i]));
                    line.Append(" | plain " + C(plainR));
                    o.AppendLine(line.ToString());
                };

                // The history made at each size first (two frames), then the measured one.
                history.Refit = true;
                run("small-warm", new[] { small }, true);
                run("small-warm2", new[] { small }, true);
                run("small", new[] { small }, true);
                run("large-warm", new[] { large }, true);
                run("large-warm2", new[] { large }, true);
                run("large", new[] { large }, true);
                // The history at another size than the target: made at the small render's half, read by a large render.
                run("small-made", new[] { small }, true);
                history.Refit = false;
                run("large-on-small-history", new[] { large }, true);
                history.Refit = true;
                // Two renders a frame at two sizes (both mods at once): each one resizes the history -- never valid.
                run("twice-two-sizes", new[] { small, large }, true);
                run("twice-two-sizes-again", new[] { small, large }, true);
                // Two renders a frame at one size: the second reads what the first wrote this frame.
                run("twice-one-size-warm", new[] { small, small2 }, true);
                run("twice-one-size", new[] { small, small2 }, true);
                // A size change between frames: small, then large (resized: today's), then large again (traced).
                run("change-small", new[] { small }, true);
                run("change-large", new[] { large }, true);
                run("change-large-again", new[] { large }, true);

                dummy.Targets = new RenderTexture[0];
                UnityEngine.Object.DestroyImmediate(dummyObject);
                cam.enabled = true;
                cam.targetTexture = target;
                foreach (RenderTexture t in new[] { screen, small, small2, large })
                    t.Release();
            }
        }
        finally
        {
            Camera.onPreCull -= pre;
            history.SetWriting(false);
            cam.RemoveCommandBuffer(CameraEvent.BeforeLighting, noMask);
            cam.RemoveCommandBuffer(CameraEvent.BeforeFinalPass, keep);
            cam.RemoveCommandBuffer(CameraEvent.AfterFinalPass, layer);
            sun.RemoveCommandBuffer(LightEvent.AfterScreenspaceMask, copyMask);
            SetTrace(0f, 0f);
            Shader.SetGlobalVector("_RLBounce", Vector4.zero);
            Shader.SetGlobalVector("_RLMatChannel", Vector4.zero);
            Shader.SetGlobalFloat("_RLLightKept", 0f);
            keep.Release();
            layer.Release();
            UnityEngine.Object.DestroyImmediate(wall);
            UnityEngine.Object.DestroyImmediate(box);
            UnityEngine.Object.DestroyImmediate(cylinder);
            UnityEngine.Object.DestroyImmediate(across);
        }
    }

    private static Color Pixel(Texture2D tex, Vector3 screen)
    {
        return tex.GetPixel(Mathf.Clamp(Mathf.FloorToInt(screen.x), 0, tex.width - 1), Mathf.Clamp(Mathf.FloorToInt(screen.y), 0, tex.height - 1));
    }

    private static string S(float v)
    {
        return v.ToString("R", CultureInfo.InvariantCulture);
    }

    private static string V3(Vector3 v)
    {
        return S(v.x) + " " + S(v.y) + " " + S(v.z);
    }

    private static string V4(Vector4 v)
    {
        return S(v.x) + " " + S(v.y) + " " + S(v.z) + " " + S(v.w);
    }

    private static string C(Color c)
    {
        return S(c.r) + " " + S(c.g) + " " + S(c.b) + " " + S(c.a);
    }
}
