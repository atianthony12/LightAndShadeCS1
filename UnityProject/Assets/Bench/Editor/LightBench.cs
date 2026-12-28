using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// The light bench: the game's way of lighting a city, in Unity 5.6 itself, with nothing else
/// in the picture. A camera set up as the game's (legacy deferred lighting, HDR, linear colour
/// space), the game's sun (a directional light with soft shadows) and ambient (trilight, turned
/// into the SH by Unity), and Hidden/RealLightBench/GameBuilding, the game's building shader's
/// lighting. The scene is made here: an eight-sided tower whose first wall faces the sun's
/// azimuth, open ground, and a street canyon twice as deep as it is wide, across the sun.
///
/// tools\bench.ps1 writes bench-input.txt (one line per stop: the light as the game would set it)
/// and runs
///   Unity.exe -batchmode -quit -projectPath . -executeMethod LightBench.Run
/// which points a narrow camera square at each probe (a point and its normal), draws the frame,
/// reads the centre back (linear, before any image effect: the colour the shader wrote) and
/// writes bench-output.txt. With white surfaces that colour IS the light the surface gets.
/// </summary>
public static class LightBench
{
    private const int ProbeSize = 16;

    private struct Probe
    {
        public string Name;
        public Vector3 Point, Normal;

        public Probe(string name, Vector3 point, Vector3 normal)
        {
            Name = name;
            Point = point;
            Normal = normal.normalized;
        }
    }

    public static void Run()
    {
        var output = new StringBuilder();
        string dir = Directory.GetCurrentDirectory();

        // The editor saves quality settings into the project: they are put back after.
        ShadowQuality oldShadows = QualitySettings.shadows;
        ShadowResolution oldResolution = QualitySettings.shadowResolution;
        ShadowProjection oldProjection = QualitySettings.shadowProjection;
        int oldCascades = QualitySettings.shadowCascades;
        float oldDistance = QualitySettings.shadowDistance;
        Vector3 oldSplit = QualitySettings.shadowCascade4Split;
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
            string[] input = File.ReadAllLines(Path.Combine(dir, "bench-input.txt"));
            bool hdr = true;
            Vector3 cascadeSplit = QualitySettings.shadowCascade4Split;
            float shadowDistance = 400f, lookExposure = 1f, shadowBias = 0.05f, normalBias = 0.4f;
            int shadowResolution = -1, viewWidth = 1920, viewHeight = 1080;
            string lookDir = null, indirectPath = null;
            int contactStride = 0, bounceFrames = 0, bounceNan = 0;
            bool halo = false, indirectHalf = false, indirectLight = false, facade = false, glossViews = false, swatches = false, depthMips = false;
            int noiseFrames = 0;
            string noiseDir = null;
            bool noiseMoves = false;
            int matLayerMode = 0;
            float matRoughness = 1f, matStrength = 0f;
            float[] matTable = null, matGrid = null;
            var matGlobals = new Dictionary<string, List<string[]>>();
            float unseenSunMode = 1f;
            float bounceMove = 0f;
            string cityDll = null;
            bool citySky = false, cityShadows = false;
            float cityShafts = 0f;
            Color wallAlbedo = Color.white, groundAlbedo = Color.white, sunwardAlbedo = Color.clear;
            Vector3 gloss = Vector3.zero;
            var passes = new string[passTypes.Length];
            foreach (string raw in input)
            {
                string[] p = raw.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (p.Length < 2) continue;
                if (p[0] == "hdr") hdr = p[1] == "1";
                else if (p[0] == "shadowdistance") shadowDistance = F(p[1]);
                else if (p[0] == "shadowbias") shadowBias = F(p[1]);
                else if (p[0] == "normalbias") normalBias = F(p[1]);
                // shadowresolution <texels>: the sun's shadow atlas as the game's full screen gets it
                // (Unity sizes it from the target: a 16-pixel probe would get a tiny one)
                else if (p[0] == "shadowresolution") shadowResolution = (int)F(p[1]);
                // cascadesplit <a> <b> <c>: the four cascades' ends as shares of the shadow distance
                else if (p[0] == "cascadesplit" && p.Length > 3) cascadeSplit = new Vector3(F(p[1]), F(p[2]), F(p[3]));
                // passes <lighting pass> <shadow collector>: an asset path each, or "builtin"
                else if (p[0] == "passes" && p.Length > 2) { passes[0] = p[1]; passes[1] = p[2]; }
                // global <name> <value>: a shader global (the replacement passes' switches)
                else if (p[0] == "global" && p.Length > 2) Shader.SetGlobalFloat(p[1], F(p[2]));
                // gvec <name> x y z w: a vector global
                else if (p[0] == "gvec" && p.Length > 5) Shader.SetGlobalVector(p[1], new Vector4(F(p[2]), F(p[3]), F(p[4]), F(p[5])));
                // indirect <asset path>: Light and Shade's shade by pixel, read from game-like views
                else if (p[0] == "indirect") indirectPath = p[1];
                // contact <stride>: the yard of small casters and the shadow views, the sun's mask
                // read against ray casts every <stride> pixels (contact shadows)
                else if (p[0] == "contact") contactStride = (int)F(p[1]);
                // bounce <frames>: the shade by pixel reading the last frame's picture (the bounce's
                // real colour), each view drawn that many frames on; bouncemove <m>: once more with
                // the last frame's camera that far to the side
                else if (p[0] == "bounce") bounceFrames = (int)F(p[1]);
                else if (p[0] == "bouncemove") bounceMove = F(p[1]);
                // bouncenan <frames>: then that many frames with a NaN drawn over a few pixels after
                // the final pass, the picture's NaN and infinite pixels counted each frame
                else if (p[0] == "bouncenan") bounceNan = (int)F(p[1]);
                // halo 1: a tree in the yard and views of the ground just behind it (and as far off
                // to its side), with every view point's hidden share by ray casts (truth lines)
                else if (p[0] == "halo") halo = p[1] == "1";
                // facade 1: a building with a recessed ground floor under an overhang and a sign's
                // letters standing off its wall, and a game-like view of it (FacadeViews)
                else if (p[0] == "facade") facade = p[1] == "1";
                // glossviews 1: the open ground from a low camera toward the sun and away (GlossViews)
                else if (p[0] == "glossviews") glossViews = p[1] == "1";
                // swatches 1: the same plate and wall from matte to polished, on both benches (BuildSwatches)
                else if (p[0] == "swatches") swatches = p[1] == "1";
                // matlayer <1 one material | 2 the material by pixel>: RealLight/Materials over the views,
                // matparams <roughness> <strength>, mattable / matgrid its albedos, matglobal <stop> <name>
                // <x y z w> the stop's sky, as Reflection.cs and MaterialLayer.cs set them
                else if (p[0] == "matlayer") matLayerMode = int.Parse(p[1]);
                else if (p[0] == "matparams") { matRoughness = F(p[1]); matStrength = F(p[2]); }
                else if (p[0] == "mattable") matTable = Floats(p);
                else if (p[0] == "matgrid") matGrid = Floats(p);
                else if (p[0] == "matglobal")
                {
                    if (!matGlobals.ContainsKey(p[1])) matGlobals[p[1]] = new List<string[]>();
                    matGlobals[p[1]].Add(p);
                }
                // unseensun 0|1: the sun on the faces the shade by pixel cannot see (Indirect.shader)
                else if (p[0] == "unseensun") unseenSunMode = F(p[1]);
                // indirecthalf 1: the shade by pixel's gather and blur at half size (the Medium preset)
                else if (p[0] == "indirecthalf") indirectHalf = p[1] == "1";
                // indirectlight 1: the lighter gather, half the rays (pass 6, IndirectLight.LightPass; the Medium tier)
                else if (p[0] == "indirectlight") indirectLight = p[1] == "1";
                // depthmips 1: the depth pyramid built for the gather's far steps (ShadeByPixelFast; the
                // switch itself is the global _RLDepthMips, set by a gvec line)
                else if (p[0] == "depthmips") depthMips = p[1] == "1";
                // noiseframes <n>: the gather's noise -- each view also drawn n frames with _RLNoiseFrame 0..n-1,
                // the light read at every pixel of a window round the view's centre (noise lines)
                else if (p[0] == "noiseframes") noiseFrames = (int)F(p[1]);
                else if (p[0] == "noisemoves") noiseMoves = p[1] == "1";
                else if (p[0] == "noisedir") noiseDir = raw.Substring(raw.IndexOf("noisedir", StringComparison.Ordinal) + 8).Trim();
                // city <sky 0|1> <shadows 0|1> <shafts share> <LightAndShade.dll path>: the city as a height
                // field (step 11d) from the scene, its three uses as asked
                else if (p[0] == "city" && p.Length > 4)
                {
                    citySky = p[1] == "1";
                    cityShadows = p[2] == "1";
                    cityShafts = F(p[3]);
                    cityDll = raw.Substring(raw.IndexOf(p[4], StringComparison.Ordinal)).Trim();
                }
                // albedo <wall rgb> <ground rgb>: the surfaces' colours (white: the reading IS the
                // light); sunward <rgb>: the canyon's sun-facing row in its own colour
                else if (p[0] == "albedo" && p.Length > 6)
                {
                    wallAlbedo = new Color(F(p[1]), F(p[2]), F(p[3]), 1f);
                    groundAlbedo = new Color(F(p[4]), F(p[5]), F(p[6]), 1f);
                }
                else if (p[0] == "sunward" && p.Length > 3) sunwardAlbedo = new Color(F(p[1]), F(p[2]), F(p[3]), 1f);
                // gloss <wall> <ground> <sunward>: each kind's specular map s (1 - _XYSMap.b); the
                // game's final pass takes 0.5 s of the light buffer's alpha (_SpecK)
                else if (p[0] == "gloss" && p.Length > 3) gloss = new Vector3(F(p[1]), F(p[2]), F(p[3]));
                else if (p[0] == "viewsize" && p.Length > 2) { viewWidth = (int)F(p[1]); viewHeight = (int)F(p[2]); }
                else if (p[0] == "look" && p.Length > 2)
                {
                    // look <exposure> <folder, spaces and all>
                    lookExposure = F(p[1]);
                    lookDir = raw.Substring(raw.IndexOf(p[1], 4, StringComparison.Ordinal) + p[1].Length).Trim();
                }
            }

            PlayerSettings.colorSpace = ColorSpace.Linear;
            GraphicsSettings.lightsUseLinearIntensity = false;
            QualitySettings.shadows = ShadowQuality.All;
            QualitySettings.shadowResolution = ShadowResolution.VeryHigh;
            QualitySettings.shadowProjection = ShadowProjection.StableFit;
            QualitySettings.shadowCascades = 4;
            QualitySettings.shadowDistance = shadowDistance;
            QualitySettings.shadowCascade4Split = cascadeSplit;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientIntensity = 1f;
            RenderSettings.fog = false;
            RenderSettings.skybox = null;

            // The engine's own lighting pass and shadow collector, or replacements (as the mod sets
            // them: GraphicsSettings.SetCustomShader).
            var passNames = new string[passTypes.Length];
            for (int k = 0; k < passTypes.Length; k++)
            {
                if (string.IsNullOrEmpty(passes[k]) || passes[k] == "builtin")
                {
                    GraphicsSettings.SetShaderMode(passTypes[k], BuiltinShaderMode.UseBuiltin);
                    passNames[k] = "built-in";
                    continue;
                }
                Shader custom = AssetDatabase.LoadAssetAtPath<Shader>(passes[k]);
                if (custom == null || !custom.isSupported)
                    throw new Exception("pass shader " + passes[k] + (custom == null ? " missing" : " not supported"));
                GraphicsSettings.SetCustomShader(passTypes[k], custom);
                GraphicsSettings.SetShaderMode(passTypes[k], BuiltinShaderMode.UseCustom);
                passNames[k] = custom.name;
            }

            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Bench/GameBuilding.shader");
            output.AppendLine("info shader " + (shader != null ? shader.name + " supported=" + shader.isSupported : "MISSING") +
                              " | colour space " + PlayerSettings.colorSpace + ", lights linear intensity " + GraphicsSettings.lightsUseLinearIntensity +
                              ", hdr " + hdr + ", shadows " + QualitySettings.shadows + " " + QualitySettings.shadowResolution + " " +
                              QualitySettings.shadowDistance + " m, " + QualitySettings.shadowCascades + " cascades split " + S(cascadeSplit.x) + "/" + S(cascadeSplit.y) + "/" + S(cascadeSplit.z) + ", atlas " +
                              (shadowResolution > 0 ? shadowResolution.ToString() : "by the target") + ", bias " + S(shadowBias) +
                              " normal " + S(normalBias) + " | lighting pass " + passNames[0] + ", shadow collector " + passNames[1]);
            // The albedos are linear; a material's colour is gamma (Unity linearises it in a linear project).
            var white = new Material(shader) { color = wallAlbedo.gamma };
            var groundMaterial = new Material(shader) { color = groundAlbedo.gamma };
            var sunwardMaterial = sunwardAlbedo.a > 0f || gloss.z != gloss.x
                ? new Material(shader) { color = (sunwardAlbedo.a > 0f ? sunwardAlbedo : wallAlbedo).gamma } : white;
            white.SetFloat("_SpecK", 0.5f * gloss.x);
            groundMaterial.SetFloat("_SpecK", 0.5f * gloss.y);
            sunwardMaterial.SetFloat("_SpecK", 0.5f * (sunwardMaterial == white ? gloss.x : gloss.z));
            if (gloss != Vector3.zero)
                output.AppendLine("info gloss wall " + S(gloss.x) + " ground " + S(gloss.y) + " sunward " + S(gloss.z));

            List<Probe> probes = BuildScene(white, groundMaterial, sunwardMaterial);
            if (contactStride > 0 || halo)
                BuildYard(white);
            if (facade)
                BuildFacade(white);
            if (swatches)
                BuildSwatches(shader);
            // The height field before the tree: the game's has none of its trees.
            BenchCity city = null;
            if (cityDll != null)
            {
                city = new BenchCity(cityDll, citySky, cityShadows, cityShafts);
                output.AppendLine(city.Line);
            }
            if (halo)
            {
                // The game's trees write 0 into the normals' alpha, every other surface 1.
                var treeMaterial = new Material(white);
                treeMaterial.SetFloat("_NormalAlpha", 0f);
                treeMaterial.SetFloat("_SpecK", 0f);   // their final passes never read the alpha
                BuildTree(treeMaterial);
            }

            var sunObject = new GameObject("bench sun");
            Light sun = sunObject.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.shadows = LightShadows.Soft;
            sun.shadowBias = shadowBias;
            sun.shadowNormalBias = normalBias;
            sun.shadowCustomResolution = shadowResolution;

            // The game's moon: DayNightProperties.UpdateMoon points it along sunDir (IL 10-24, with
            // m_NightSky 3), so it shines from the anti-sun -- as high at night as the sun is low.
            var moonObject = new GameObject("bench moon");
            Light moon = moonObject.AddComponent<Light>();
            moon.type = LightType.Directional;
            moon.shadows = LightShadows.Soft;
            moon.shadowBias = shadowBias;
            moon.shadowNormalBias = normalBias;
            moon.shadowCustomResolution = shadowResolution;
            moon.enabled = false;

            var cameraObject = new GameObject("bench camera");
            Camera cam = cameraObject.AddComponent<Camera>();
            cam.renderingPath = RenderingPath.DeferredLighting;
            cam.allowHDR = hdr;
            cam.allowMSAA = false;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.fieldOfView = 4f;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 5000f;
            var target = new RenderTexture(ProbeSize, ProbeSize, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            cam.targetTexture = target;
            var read = new Texture2D(ProbeSize, ProbeSize, TextureFormat.RGBAFloat, false, true);

            foreach (Probe probe in probes)
                output.AppendLine("probedef " + probe.Name + " " + V(probe.Point) + " " + V(probe.Normal));

            // The shade by pixel works on what the screen shows round each point: its probes are
            // read from views as the game's camera sees a city, each drawn without and with it.
            List<View> views = null;
            var viewHits = new Dictionary<string, RaycastHit>();
            Camera viewCam = null;
            RenderTexture viewTarget = null;
            Texture2D viewRead = null;
            CommandBuffer indirect = null, history = null, nan = null;
            if (indirectPath != null)
            {
                Shader indirectShader = AssetDatabase.LoadAssetAtPath<Shader>(indirectPath);
                if (indirectShader == null || !indirectShader.isSupported)
                    throw new Exception("indirect shader " + indirectPath + (indirectShader == null ? " missing" : " not supported"));
                var indirectMaterial = new Material(indirectShader);
                indirect = IndirectBuffer(indirectMaterial, viewWidth, viewHeight, indirectHalf, depthMips, indirectLight);
                if (bounceFrames > 0)
                    history = HistoryBuffer(indirectMaterial, viewWidth / 2, viewHeight / 2);
                if (bounceFrames > 0 && bounceNan > 0)
                {
                    Shader nanShader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Bench/BenchNan.shader");
                    if (nanShader == null || !nanShader.isSupported)
                        throw new Exception("Assets/Bench/BenchNan.shader " + (nanShader == null ? "missing" : "not supported"));
                    nan = new CommandBuffer { name = "bench NaN" };
                    nan.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
                    nan.DrawMesh(Quad(0.01f), Matrix4x4.identity, new Material(nanShader), 0, 0);
                }
                views = BuildViews();
                if (halo)
                    views.AddRange(HaloViews());
                if (facade)
                    views.AddRange(FacadeViews());
                if (glossViews)
                    views.AddRange(GlossViews());
                if (swatches)
                    views.AddRange(SwatchViews());
                var viewObject = new GameObject("bench view");
                viewCam = viewObject.AddComponent<Camera>();
                viewCam.renderingPath = RenderingPath.DeferredLighting;
                viewCam.allowHDR = hdr;
                viewCam.allowMSAA = false;
                viewCam.clearFlags = CameraClearFlags.SolidColor;
                viewCam.backgroundColor = Color.black;
                // The game's planes (CameraController.UpdateTransform, IL 10-24: near = size x 0.005,
                // far 20 km in the log) for a camera ~250 m off: the depth's precision as the game's.
                viewCam.fieldOfView = 30f;
                viewCam.nearClipPlane = 1.25f;
                viewCam.farClipPlane = 20000f;
                viewTarget = new RenderTexture(viewWidth, viewHeight, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
                viewCam.targetTexture = viewTarget;
                viewRead = new Texture2D(viewWidth, viewHeight, TextureFormat.RGBAFloat, false, true);
                if (matLayerMode > 0)
                {
                    Shader layerShader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/RealLight/Materials.shader");
                    if (layerShader == null || !layerShader.isSupported)
                        throw new Exception("Assets/RealLight/Materials.shader " + (layerShader == null ? "missing" : "not supported"));
                    var layer = new CommandBuffer { name = "bench material layer" };
                    layer.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
                    layer.DrawMesh(FullQuad(), Matrix4x4.identity, new Material(layerShader), 0, 0);
                    viewCam.AddCommandBuffer(CameraEvent.AfterFinalPass, layer);
                    Shader.SetGlobalTexture("_RLSunMask", Texture2D.whiteTexture);
                    Shader.SetGlobalTexture("_RLIndirectRaw", Texture2D.whiteTexture);
                    Shader.SetGlobalFloat("_RLMatDebug", 0f);
                    Shader.SetGlobalVector("_RLMat", new Vector4(matRoughness, matStrength,
                        matRoughness * (1.7f - 0.7f * matRoughness) * 6f, matRoughness * matRoughness));
                    Shader.SetGlobalFloatArray("_RLMatAlbedo", matTable);
                    Shader.SetGlobalFloatArray("_RLMatGrid", matGrid);
                    Shader.SetGlobalVector("_RLMatChannel", new Vector4(matLayerMode == 2 ? 1f : 0f, 1f, 0f, 0f));
                }
                foreach (View view in views)
                    for (int k = 0; k < view.Names.Length; k++)
                    {
                        // Each point seen from its camera: the first surface the ray meets is the point's.
                        Vector3 toPoint = view.Points[k] - view.Camera;
                        RaycastHit hit;
                        bool seen = Physics.Raycast(view.Camera, toPoint.normalized, out hit, toPoint.magnitude + 1f) &&
                                    (hit.point - view.Points[k]).magnitude < 0.5f;
                        output.AppendLine("viewdef " + view.Names[k] + " " + V(view.Points[k]) + " " + V(view.Camera) + (seen ? "" : " HIDDEN"));
                        // Its surface's normal and the share of the light's alpha its final pass takes
                        // (the highlight by material's expectation, tools\test-shine.ps1).
                        if (seen)
                        {
                            viewHits[view.Names[k]] = hit;
                            output.AppendLine("viewgeo " + view.Names[k] + " " + V(hit.normal) + " " + S(SpecOf(hit.collider)));
                        }
                        if (halo && seen)
                            output.AppendLine("truth " + view.Names[k] + " " + S(HiddenShare(hit.point, hit.normal, 50f)));
                        // As far as the height field looks (step 11d).
                        if (city != null && seen)
                            output.AppendLine("truthfar " + view.Names[k] + " " + S(HiddenShare(hit.point, hit.normal, 400f)));
                    }
            }

            // The sun's shadows as the screen gets them: game-like views of the yard, the tower and
            // the canyon; at each, the mask the collector wrote (copied after it) against ray casts.
            List<ShadowView> shadowViews = null;
            Camera shadowCam = null;
            RenderTexture shadowTarget = null, maskTarget = null;
            Texture2D maskRead = null;
            CommandBuffer maskCopy = null, lightCopy = null;
            if (contactStride > 0)
            {
                var shadowObject = new GameObject("bench shadow view");
                shadowCam = shadowObject.AddComponent<Camera>();
                shadowCam.renderingPath = RenderingPath.DeferredLighting;
                shadowCam.allowHDR = hdr;
                shadowCam.allowMSAA = false;
                shadowCam.clearFlags = CameraClearFlags.SolidColor;
                shadowCam.backgroundColor = Color.black;
                shadowCam.fieldOfView = 30f;
                shadowCam.nearClipPlane = 1.25f;
                shadowCam.farClipPlane = 20000f;
                shadowTarget = new RenderTexture(viewWidth, viewHeight, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
                shadowCam.targetTexture = shadowTarget;
                maskTarget = new RenderTexture(viewWidth, viewHeight, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
                maskRead = new Texture2D(viewWidth, viewHeight, TextureFormat.RGBAFloat, false, true);
                maskCopy = new CommandBuffer { name = "bench sun mask" };
                maskCopy.Blit(BuiltinRenderTextureType.CurrentActive, maskTarget);
                // With the city as a height field (step 11d, its shadows on or off) the light itself is
                // read: past the shadow distance the collector writes nothing, the lighting pass decides.
                if (cityDll != null)
                {
                    lightCopy = new CommandBuffer { name = "bench light copy" };
                    lightCopy.Blit(BuiltinRenderTextureType.PrepassLight, maskTarget);
                }
                shadowViews = ShadowViews(shadowCam, contactStride);
                foreach (ShadowView view in shadowViews)
                    output.AppendLine("cviewdef " + view.Name + " " + V(view.Camera) + " " + V(view.Target) + " points " + view.Points.Count);
            }

            foreach (string raw in input)
            {
                string[] p = raw.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (p.Length < 17 || p[0] != "stop") continue;

                // stop label elevation  sun colour (gamma) r g b  intensity  shadow strength
                //      ambient sky r g b  equator r g b  ground r g b  [sh c0 .. c26]
                //      [base c0 .. c26  env (9)]  [moon r g b intensity strength]  [aureole r g b wrap]  [look]
                // With "sh", the ambient is that probe (Custom mode, Unity's coefficient order) in the
                // trilight's place, as the mod's "Shade by direction" sets it.
                string label = p[1];
                float elevation = F(p[2]);
                sunObject.transform.rotation = Quaternion.LookRotation(-SunDirection(elevation));
                if (city != null)
                    city.Sun(SunDirection(elevation), F(p[7]));
                sun.color = new Color(F(p[3]), F(p[4]), F(p[5]), 1f);
                sun.intensity = F(p[6]);
                sun.enabled = sun.intensity > 0f;
                sun.shadowStrength = F(p[7]);
                // [moon r g b (gamma) intensity shadow strength]: the game's moon, from the anti-sun.
                int moonAt = Array.IndexOf(p, "moon");
                moon.enabled = moonAt >= 17 && p.Length >= moonAt + 6 && F(p[moonAt + 4]) > 0f;
                if (moon.enabled)
                {
                    moonObject.transform.rotation = Quaternion.LookRotation(SunDirection(elevation));
                    moon.color = new Color(F(p[moonAt + 1]), F(p[moonAt + 2]), F(p[moonAt + 3]), 1f);
                    moon.intensity = F(p[moonAt + 4]);
                    moon.shadowStrength = F(p[moonAt + 5]);
                }
                // [aureole r g b (linear) wrap]: the sky round the sun as its own light in the sun's
                // pass (SunLight.shader), from the sun's direction only.
                int aureoleAt = Array.IndexOf(p, "aureole");
                bool aureole = aureoleAt >= 17 && p.Length >= aureoleAt + 5;
                Shader.SetGlobalVector("_RLAureole", aureole ? new Vector4(F(p[aureoleAt + 1]), F(p[aureoleAt + 2]), F(p[aureoleAt + 3]), F(p[aureoleAt + 4])) : Vector4.zero);
                Shader.SetGlobalVector("_RLAureoleDir", SunDirection(elevation));
                // The sun as the lighting pass puts it in the light buffer ((colour x intensity) linear,
                // lightsUseLinearIntensity off) and its shadow's leak, for the faces the shade by pixel
                // cannot see (Indirect.shader UnseenSun; unseensun 0 leaves them the shade alone).
                Color sunLit = sun.enabled ? (sun.color * sun.intensity).linear : Color.black;
                Shader.SetGlobalVector("_RLSunLight", new Vector4(sunLit.r, sunLit.g, sunLit.b, 1f - sun.shadowStrength));
                Vector3 toSunNow = SunDirection(elevation);
                Shader.SetGlobalVector("_RLSunToward", new Vector4(toSunNow.x, toSunNow.y, toSunNow.z, unseenSunMode));
                if (matLayerMode > 0 && matGlobals.ContainsKey(p[1]))
                {
                    foreach (string[] g in matGlobals[p[1]])
                        Shader.SetGlobalVector(g[2], new Vector4(F(g[3]), F(g[4]), F(g[5]), F(g[6])));
                    Shader.SetGlobalVector("_RLMatSun", new Vector4(sunLit.r, sunLit.g, sunLit.b, 1f - sun.shadowStrength));
                    Shader.SetGlobalVector("_RLMatSunWhole", new Vector4(sunLit.r, sunLit.g, sunLit.b, 0f));
                    Shader.SetGlobalVector("_RLMatSunDir", new Vector4(toSunNow.x, toSunNow.y, toSunNow.z, 0f));
                    Shader.SetGlobalTexture("_RLMatCube", SkyCube());
                }
                RenderSettings.ambientSkyColor = new Color(F(p[8]), F(p[9]), F(p[10]), 1f);
                RenderSettings.ambientEquatorColor = new Color(F(p[11]), F(p[12]), F(p[13]), 1f);
                RenderSettings.ambientGroundColor = new Color(F(p[14]), F(p[15]), F(p[16]), 1f);
                int shAt = Array.IndexOf(p, "sh");
                if (shAt >= 17 && p.Length >= shAt + 28)
                {
                    var sh = new SphericalHarmonicsL2();
                    for (int ch = 0; ch < 3; ch++)
                    for (int i = 0; i < 9; i++)
                        sh[ch, i] = F(p[shAt + 1 + ch * 9 + i]);
                    RenderSettings.ambientMode = AmbientMode.Custom;
                    RenderSettings.ambientProbe = sh;
                    // The highlight by material divides by the light + this probe (SunLight.shader).
                    Shader.SetGlobalVectorArray("_RLAmb", ProbeVectors(p, shAt + 1));
                }
                else
                    RenderSettings.ambientMode = AmbientMode.Trilight;
                if (indirect != null)
                {
                    // The probe the surfaces get, the open land's (the light the shade by pixel starts
                    // from), and the open land's sky and ground as radiance (env: sky, its rise toward
                    // the sun, ground; rgb each).
                    int baseAt = Array.IndexOf(p, "base"), envAt = Array.IndexOf(p, "env");
                    if (shAt < 17 || baseAt < 17 || p.Length < baseAt + 28 || envAt < 17 || p.Length < envAt + 10)
                        throw new Exception("indirect needs sh, base and env at stop " + label);
                    Shader.SetGlobalVectorArray("_RLAmb", ProbeVectors(p, shAt + 1));
                    Shader.SetGlobalVectorArray("_RLBase", ProbeVectors(p, baseAt + 1));
                    Shader.SetGlobalVector("_RLSkyRadiance", new Vector4(F(p[envAt + 1]), F(p[envAt + 2]), F(p[envAt + 3]), 0f));
                    Shader.SetGlobalVector("_RLSkyToward", new Vector4(F(p[envAt + 4]), F(p[envAt + 5]), F(p[envAt + 6]), 0f));
                    Shader.SetGlobalVector("_RLGroundRadiance", new Vector4(F(p[envAt + 7]), F(p[envAt + 8]), F(p[envAt + 9]), 0f));
                }

                // Twice: without shadows ("flat": the shader's formula alone, every probe) and with
                // them ("probe": what the shadow map adds, acne and all).
                foreach (bool shadowed in new[] { false, true })
                {
                    sun.shadows = shadowed ? LightShadows.Soft : LightShadows.None;
                    moon.shadows = sun.shadows;
                    if (city != null)
                        city.Shadows(shadowed);
                    foreach (Probe probe in probes)
                    {
                        Vector3 up = Mathf.Abs(probe.Normal.y) > 0.9f ? Vector3.forward : Vector3.up;
                        cameraObject.transform.position = probe.Point + probe.Normal * 6f;
                        cameraObject.transform.rotation = Quaternion.LookRotation(-probe.Normal, up);
                        cam.Render();
                        RenderTexture.active = target;
                        read.ReadPixels(new Rect(0, 0, ProbeSize, ProbeSize), 0, 0, false);
                        RenderTexture.active = null;

                        Color sum = Color.black;
                        int n = 0;
                        for (int y = ProbeSize / 2 - 2; y < ProbeSize / 2 + 2; y++)
                        for (int x = ProbeSize / 2 - 2; x < ProbeSize / 2 + 2; x++)
                        {
                            sum += read.GetPixel(x, y);
                            n++;
                        }
                        sum /= n;
                        output.AppendLine((shadowed ? "probe " : "flat ") + label + " " + probe.Name + " " + S(sum.r) + " " + S(sum.g) + " " + S(sum.b));
                    }
                }

                if (indirect != null)
                {
                    sun.shadows = LightShadows.Soft;
                    moon.shadows = LightShadows.Soft;
                    bool look = lookDir != null && Array.IndexOf(p, "look") >= 17;
                    // Each view point's share of the sun by ray casts round it (0 or 1 away from a
                    // shadow's edge).
                    if (sun.enabled)
                        foreach (var kv in viewHits)
                            output.AppendLine("viewsun " + label + " " + kv.Key + " " + S(SunShare(kv.Value.point, kv.Value.normal, SunDirection(elevation))));
                    for (int v = 0; v < views.Count; v++)
                    {
                        View view = views[v];
                        // Without the pass (its picture kept as the history when the bounce is read:
                        // the first frame of it then reads the light before any pass), then with it,
                        // the guess alone (no history).
                        viewCam.transform.position = view.Camera;
                        viewCam.transform.LookAt(view.Target);
                        Shader.SetGlobalVector("_RLBounce", new Vector4(0f, 0.05f, 0f, 0f));
                        foreach (bool on in new[] { false, true })
                        {
                            CameraEvent at = on ? CameraEvent.BeforeFinalPass : CameraEvent.AfterFinalPass;
                            CommandBuffer cb = on ? indirect : history;
                            if (cb != null)
                                viewCam.AddCommandBuffer(at, cb);
                            viewCam.Render();
                            if (cb != null)
                                viewCam.RemoveCommandBuffer(at, cb);
                            ReadView(output, on ? "viewi " : "view ", label, view, viewCam, viewTarget, viewRead);
                            if (look)
                                SavePng(viewRead, Path.Combine(lookDir, "bench-" + label + "-view" + v + (on ? "-indirect" : "") + ".png"), lookExposure);
                        }

                        // The gather's noise: the view drawn noiseFrames times with the pattern turned by the frame
                        // (_RLNoiseFrame 0, 1, ...; no history), the light's luminance over the centre quarter of the
                        // picture (a quarter each way) kept as frame 0 alone, the first 8 averaged and all averaged.
                        if (noiseFrames > 0 && noiseDir != null)
                            NoiseFrames(output, noiseDir, label, v, noiseFrames, viewCam, indirect, viewTarget, viewRead);
                        if (history == null)
                            continue;

                        // The bounce's real colour: frame after frame with the last one's picture, the
                        // camera still (its first frame reads the picture without the pass: one bounce).
                        LastCamera(viewCam);
                        viewCam.AddCommandBuffer(CameraEvent.BeforeFinalPass, indirect);
                        viewCam.AddCommandBuffer(CameraEvent.AfterFinalPass, history);
                        for (int f = 1; f <= bounceFrames; f++)
                        {
                            // noisemoves 1: the gather's pattern turned each frame, as the mod does under its TAA.
                            if (noiseMoves)
                                Shader.SetGlobalFloat("_RLNoiseFrame", f & 63);
                            viewCam.Render();
                            if (f == 1 || f == bounceFrames - 1 || f == bounceFrames)
                                ReadView(output, f == 1 ? "viewh1 " : f == bounceFrames ? "viewhn " : "viewhp ", label, view, viewCam, viewTarget, viewRead);
                        }
                        viewCam.RemoveCommandBuffer(CameraEvent.BeforeFinalPass, indirect);
                        viewCam.RemoveCommandBuffer(CameraEvent.AfterFinalPass, history);
                        Shader.SetGlobalFloat("_RLNoiseFrame", 0f);
                        if (look)
                            SavePng(viewRead, Path.Combine(lookDir, "bench-" + label + "-view" + v + "-bounce.png"), lookExposure);

                        // A NaN over a few pixels of the picture after the final pass, before the
                        // history takes it, frame after frame: the pixels that are no number counted.
                        if (nan != null)
                        {
                            LastCamera(viewCam);
                            viewCam.AddCommandBuffer(CameraEvent.BeforeFinalPass, indirect);
                            viewCam.AddCommandBuffer(CameraEvent.AfterFinalPass, nan);
                            viewCam.AddCommandBuffer(CameraEvent.AfterFinalPass, history);
                            for (int f = 1; f <= bounceNan; f++)
                            {
                                viewCam.Render();
                                output.AppendLine("nan " + label + " " + v + " " + f + " " + NotFinite(viewTarget, viewRead));
                            }
                            viewCam.RemoveCommandBuffer(CameraEvent.BeforeFinalPass, indirect);
                            viewCam.RemoveCommandBuffer(CameraEvent.AfterFinalPass, nan);
                            viewCam.RemoveCommandBuffer(CameraEvent.AfterFinalPass, history);
                        }

                        // The last frame's camera bounceMove to the side (its picture without the pass),
                        // this view's one bounce read through it.
                        if (bounceMove > 0f)
                        {
                            Vector3 side = Vector3.Cross(Vector3.up, view.Target - view.Camera).normalized * bounceMove;
                            viewCam.transform.position = view.Camera + side;
                            viewCam.transform.LookAt(view.Target);
                            Shader.SetGlobalVector("_RLBounce", new Vector4(0f, 0.05f, 0f, 0f));
                            viewCam.AddCommandBuffer(CameraEvent.AfterFinalPass, history);
                            viewCam.Render();
                            viewCam.RemoveCommandBuffer(CameraEvent.AfterFinalPass, history);
                            LastCamera(viewCam);
                            viewCam.transform.position = view.Camera;
                            viewCam.transform.LookAt(view.Target);
                            viewCam.AddCommandBuffer(CameraEvent.BeforeFinalPass, indirect);
                            viewCam.Render();
                            viewCam.RemoveCommandBuffer(CameraEvent.BeforeFinalPass, indirect);
                            ReadView(output, "viewm1 ", label, view, viewCam, viewTarget, viewRead);
                        }
                    }
                }

                if (shadowViews != null && sun.enabled && elevation > 0.3f)
                {
                    sun.shadows = LightShadows.Soft;
                    moon.shadows = LightShadows.Soft;
                    Vector3 toSun = SunDirection(elevation);
                    foreach (ShadowView view in shadowViews)
                    {
                        shadowCam.transform.position = view.Camera;
                        shadowCam.transform.LookAt(view.Target);
                        if (lightCopy != null)
                            shadowCam.AddCommandBuffer(CameraEvent.AfterLighting, lightCopy);
                        else
                            sun.AddCommandBuffer(LightEvent.AfterScreenspaceMask, maskCopy);
                        shadowCam.Render();
                        if (lightCopy != null)
                            shadowCam.RemoveCommandBuffer(CameraEvent.AfterLighting, lightCopy);
                        else
                            sun.RemoveCommandBuffer(LightEvent.AfterScreenspaceMask, maskCopy);
                        RenderTexture.active = maskTarget;
                        maskRead.ReadPixels(new Rect(0, 0, viewWidth, viewHeight), 0, 0, false);
                        RenderTexture.active = null;
                        Color[] mask = maskRead.GetPixels();
                        if (lightCopy != null)
                        {
                            // The sun as the lighting pass added it, over what it adds unshadowed
                            // (_LightColor x N.L at each grid point): the mask it multiplied by, the
                            // fade past the shadow distance and the city's shadow there included.
                            Color linear = (sun.color * sun.intensity).linear;
                            foreach (ShadowPoint pt in view.Points)
                            {
                                float nl = Mathf.Max(Vector3.Dot(pt.Normal, toSun), 1e-3f);
                                float m = mask[pt.Index].r / (linear.r * nl);
                                mask[pt.Index] = new Color(m, m, m, 1f);
                            }
                        }
                        bool look = lookDir != null && Array.IndexOf(p, "look") >= 17;
                        ShadowStats(output, label, view, mask, viewWidth, toSun, sun.shadowStrength,
                                    look ? Path.Combine(lookDir, "bench-" + label + "-errors-" + view.Name + ".png") : null, contactStride);
                        if (look)
                        {
                            for (int k = 0; k < mask.Length; k++)
                                mask[k] = new Color(mask[k].r, mask[k].r, mask[k].r, 1f);
                            maskRead.SetPixels(mask);
                            SavePng(maskRead, Path.Combine(lookDir, "bench-" + label + "-mask-" + view.Name + ".png"), 1f);
                        }
                    }
                }

                if (lookDir != null && Array.IndexOf(p, "look") >= 17)
                    Look(lookDir, label, hdr, lookExposure);
            }
        }
        catch (Exception e)
        {
            output.AppendLine("EXCEPTION " + e);
        }
        finally
        {
            QualitySettings.shadows = oldShadows;
            QualitySettings.shadowResolution = oldResolution;
            QualitySettings.shadowProjection = oldProjection;
            QualitySettings.shadowCascades = oldCascades;
            QualitySettings.shadowDistance = oldDistance;
            QualitySettings.shadowCascade4Split = oldSplit;
            for (int k = 0; k < passTypes.Length; k++)
            {
                GraphicsSettings.SetCustomShader(passTypes[k], oldShaders[k]);
                GraphicsSettings.SetShaderMode(passTypes[k], oldModes[k]);
            }
        }

        File.WriteAllText(Path.Combine(dir, "bench-output.txt"), output.ToString());
    }

    private struct View
    {
        public Vector3 Camera, Target;
        public string[] Names;
        public Vector3[] Points;
    }

    /// <summary>
    /// Game-like cameras (30-degree field of view, 250-300 m off, 30-70 degrees down) on the places
    /// where the surfaces round a point matter: the tower's foot in its shade and in the sun, the
    /// canyon's street and both its walls low and half-way up; open ground, an open wall and the
    /// roof, which the shade by pixel should leave as they are.
    /// </summary>
    private static List<View> BuildViews()
    {
        return new List<View>
        {
            new View { Camera = new Vector3(-60f, 140f, -220f), Target = new Vector3(0f, 10f, -10f),
                Names = new[] { "v-away-low", "v-away-mid", "v-foot-shade", "v-ground-shade" },
                Points = new[] { new Vector3(0f, 3f, -10f), new Vector3(0f, 30f, -10f), new Vector3(0f, 0f, -11.5f), new Vector3(0f, 0f, -20f) } },
            new View { Camera = new Vector3(60f, 140f, 220f), Target = new Vector3(0f, 10f, 10f),
                Names = new[] { "v-sunward-low", "v-sunward-mid", "v-foot-sun" },
                Points = new[] { new Vector3(0f, 3f, 10f), new Vector3(0f, 30f, 10f), new Vector3(0f, 0f, 11.5f) } },
            new View { Camera = new Vector3(230f, 140f, -60f), Target = new Vector3(10f, 20f, 0f),
                Names = new[] { "v-side-mid", "v-roof" },
                Points = new[] { new Vector3(10f, 30f, 0f), new Vector3(0f, 60f, 0f) } },
            new View { Camera = new Vector3(-210f, 140f, -360f), Target = new Vector3(-150f, 0f, -150f),
                Names = new[] { "v-ground-open" },
                Points = new[] { new Vector3(-150f, 0f, -150f) } },
            // Down the street from beyond its end (the rows hide the floor from across), and each
            // wall from over the opposite row (steeper than the street is deep).
            new View { Camera = new Vector3(80f, 130f, 0f), Target = new Vector3(300f, 0f, 0f),
                Names = new[] { "v-street", "v-street-back", "v-street-front" },
                Points = new[] { new Vector3(300f, 0f, 0f), new Vector3(300f, 0f, 8f), new Vector3(300f, 0f, -8f) } },
            new View { Camera = new Vector3(240f, 266f, -86f), Target = new Vector3(300f, 10f, 10f),
                Names = new[] { "v-back-low", "v-back-mid" },
                Points = new[] { new Vector3(300f, 3f, 10f), new Vector3(300f, 20f, 10f) } },
            new View { Camera = new Vector3(240f, 266f, 86f), Target = new Vector3(300f, 10f, -10f),
                Names = new[] { "v-front-low", "v-front-mid" },
                Points = new[] { new Vector3(300f, 3f, -10f), new Vector3(300f, 20f, -10f) } },
        };
    }

    /// <summary>
    /// glossviews 1: the open ground seen from a camera brought down close (25 m up, 15 degrees
    /// down), toward the sun and away from it -- where a level surface shows the sun's highlight
    /// (cameras over the city see walls' highlights only from below their mirror direction).
    /// </summary>
    private static List<View> GlossViews()
    {
        return new List<View>
        {
            new View { Camera = new Vector3(-150f, 25f, -245f), Target = new Vector3(-150f, 0f, -150f),
                Names = new[] { "v-low-sun" }, Points = new[] { new Vector3(-150f, 0f, -150f) } },
            new View { Camera = new Vector3(-150f, 25f, -55f), Target = new Vector3(-150f, 0f, -150f),
                Names = new[] { "v-low-away" }, Points = new[] { new Vector3(-150f, 0f, -150f) } },
        };
    }

    // The swatches (swatches 1): one material each, roughness 0 = matte (says nothing, no highlight).
    private static readonly string[] SwatchTags = { "m", "r80", "r50", "r30", "r15" };
    private static readonly float[] SwatchRoughness = { 0f, 0.8f, 0.5f, 0.3f, 0.15f };
    private const float SwatchX = 650f, SwatchStep = 70f, SwatchPlateZ = -400f, SwatchWallZ = -700f;

    /// <summary>
    /// Five plates 30 m square (albedo 0.15) and five walls 30 x 20 m facing the sun (albedo 0.5), the
    /// same but for the roughness in the normals' alpha, far from all else: what a material adds
    /// over its matte twin, against Unreal's path tracer (tools\ue-bench.ps1 -Swatches builds the same).
    /// </summary>
    private static void BuildSwatches(Shader shader)
    {
        var parent = new GameObject("swatches").transform;
        for (int i = 0; i < SwatchTags.Length; i++)
        {
            float r = SwatchRoughness[i];
            float channel = r > 0f ? 1f - 0.16f * (1f - r) / 0.9f : 1f;
            float x = SwatchX + SwatchStep * i;
            var plate = new Material(shader) { color = new Color(0.15f, 0.15f, 0.15f).gamma };
            var wall = new Material(shader) { color = new Color(0.5f, 0.5f, 0.5f).gamma };
            plate.SetFloat("_NormalAlpha", channel);
            wall.SetFloat("_NormalAlpha", channel);
            Part(parent, plate, new Vector3(x, 0.1f, SwatchPlateZ), new Vector3(30f, 0.2f, 30f), 0f);
            Part(parent, wall, new Vector3(x, 10f, SwatchWallZ), new Vector3(30f, 20f, 1f), 0f);
        }
    }

    /// <summary>Each swatch from three cameras: the plates low toward the sun, as a city camera toward it and away; the walls from the sun's side, from the side, and from the street.</summary>
    private static List<View> SwatchViews()
    {
        var views = new List<View>();
        var plateFrom = new[] { new Vector3(0f, 25f, -93.3f), new Vector3(0f, 200f, -200f), new Vector3(0f, 200f, 200f) };
        var wallFrom = new[] { new Vector3(0f, 100f, 170f), new Vector3(150f, 100f, 100f), new Vector3(30f, -9f, 60f) };
        string[] plateNames = { "low", "city", "away" }, wallNames = { "front", "side", "street" };
        for (int i = 0; i < SwatchTags.Length; i++)
        {
            float x = SwatchX + SwatchStep * i;
            var plate = new Vector3(x, 0.2f, SwatchPlateZ);
            var wall = new Vector3(x, 12f, SwatchWallZ + 0.5f);
            for (int k = 0; k < 3; k++)
            {
                views.Add(new View { Camera = plate + plateFrom[k], Target = plate,
                    Names = new[] { "s-plate-" + SwatchTags[i] + "-" + plateNames[k] }, Points = new[] { plate } });
                views.Add(new View { Camera = wall + wallFrom[k], Target = wall,
                    Names = new[] { "s-wall-" + SwatchTags[i] + "-" + wallNames[k] }, Points = new[] { wall } });
            }
        }
        return views;
    }

    private static Material _skyMaterial;
    private static RenderTexture _skyCube;

    /// <summary>The sky as ReflectionCube.cs draws it: a 128 px cube with mips, from the globals just set.</summary>
    private static RenderTexture SkyCube()
    {
        if (_skyMaterial == null)
        {
            _skyMaterial = new Material(AssetDatabase.LoadAssetAtPath<Shader>("Assets/RealLight/SkyReflection.shader"));
            _skyCube = new RenderTexture(128, 128, 16, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
            {
                dimension = TextureDimension.Cube,
                useMipMap = true,
                autoGenerateMips = true,
            };
            _skyCube.Create();
        }
        var cameraObject = new GameObject("bench sky cube");
        Camera capture = cameraObject.AddComponent<Camera>();
        capture.enabled = false;
        capture.clearFlags = CameraClearFlags.Skybox;
        capture.cullingMask = 0;
        capture.allowHDR = true;
        capture.allowMSAA = false;
        capture.renderingPath = RenderingPath.Forward;
        capture.nearClipPlane = 0.3f;
        capture.farClipPlane = 1000f;
        cameraObject.AddComponent<Skybox>().material = _skyMaterial;
        capture.RenderToCubemap(_skyCube);
        UnityEngine.Object.DestroyImmediate(cameraObject);
        return _skyCube;
    }

    private static float[] Floats(string[] p)
    {
        var f = new float[p.Length - 1];
        for (int i = 1; i < p.Length; i++) f[i - 1] = F(p[i]);
        return f;
    }

    // The facade (facade 1): its front wall's foot at FacadeX, FacadeZ, facing the sun (+z).
    private const float FacadeX = -600f, FacadeZ = 150f;

    /// <summary>
    /// A building 30 m wide and 20 tall facing the sun, its ground floor (5 m) recessed 3 m under the
    /// floors above -- an overhang the whole width -- and five letters 0.8 x 1.2 m, 0.1 m thick, standing
    /// 0.25 m off its wall with their foot 11 m up: the shadows a sign and a recess make (the author's
    /// MALBA pair against DLSS 5, 10-27). tools\ue-bench.ps1 builds the same in Unreal.
    /// </summary>
    private static void BuildFacade(Material material)
    {
        var facade = new GameObject("facade");
        Part(facade.transform, material, new Vector3(FacadeX, 12.5f, FacadeZ - 7.5f), new Vector3(30f, 15f, 15f), 0f);
        Part(facade.transform, material, new Vector3(FacadeX, 2.5f, FacadeZ - 9f), new Vector3(30f, 5f, 12f), 0f);
        for (int i = 0; i < 5; i++)
            Part(facade.transform, material, new Vector3(FacadeX + (i - 2) * 1.0f, 11.6f, FacadeZ + 0.3f), new Vector3(0.8f, 1.2f, 0.1f), 0f);
    }

    /// <summary>
    /// The facade from 73 m in front, low (10 m up, as a close game camera): the wall in the open, the
    /// wall 5, 15, 30 and 60 cm under the middle letter, the recessed wall from 0.5 to 4.5 m up under
    /// the overhang (5 m), and the floor under it.
    /// </summary>
    private static List<View> FacadeViews()
    {
        var x = FacadeX;
        var z = FacadeZ;
        return new List<View>
        {
            new View { Camera = new Vector3(x + 25f, 10f, z + 70f), Target = new Vector3(x + 2f, 6f, z),
                Names = new[] { "f-wall-open", "f-wall-low", "f-letter-05", "f-letter-15", "f-letter-30", "f-letter-60",
                                "f-recess-05", "f-recess-15", "f-recess-25", "f-recess-35", "f-recess-45", "f-recess-floor" },
                Points = new[] { new Vector3(x + 6f, 16f, z), new Vector3(x + 6f, 8f, z), new Vector3(x, 10.95f, z), new Vector3(x, 10.85f, z),
                                 new Vector3(x, 10.7f, z), new Vector3(x, 10.4f, z),
                                 new Vector3(x + 6f, 0.5f, z - 3f), new Vector3(x + 6f, 1.5f, z - 3f), new Vector3(x + 6f, 2.5f, z - 3f),
                                 new Vector3(x + 6f, 3.5f, z - 3f), new Vector3(x + 6f, 4.5f, z - 3f), new Vector3(x + 6f, 0f, z - 1.5f) } },
        };
    }

    /// <summary>A tree in the yard, 92 m from the house: a 0.4 m trunk 5 m tall under a canopy 3 m round its centre at 7 m.</summary>
    private static void BuildTree(Material material)
    {
        var tree = new GameObject("tree");
        Part(tree.transform, material, new Vector3(-330f, 2.5f, 340f), new Vector3(0.4f, 5f, 0.4f), 0f);
        GameObject canopy = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        canopy.transform.SetParent(tree.transform, false);
        canopy.transform.position = new Vector3(-330f, 7f, 340f);
        canopy.transform.localScale = Vector3.one * 6f;
        canopy.GetComponent<Renderer>().sharedMaterial = material;
    }

    /// <summary>
    /// The ground behind the tree as a camera 70 m off sees it -- just under or beside the canopy on
    /// the screen, 10, 20 and 35 m behind it -- and the same distances 25 m to the side (nothing
    /// round them): a thin thing standing in front makes the shade by pixel take the sky off what
    /// is behind it (a halo), where only the little it really hides should go.
    /// </summary>
    private static List<View> HaloViews()
    {
        var tree = new Vector3(-330f, 0f, 340f);
        var canopy = new Vector3(-330f, 7f, 340f);
        var camera = new Vector3(-400f, 18f, 330f);
        Vector3 ahead = new Vector3(tree.x - camera.x, 0f, tree.z - camera.z).normalized;
        Vector3 side = Vector3.Cross(Vector3.up, ahead).normalized;
        return new List<View>
        {
            new View { Camera = camera, Target = tree + Vector3.up * 4f,
                Names = new[] { "h-behind-10", "h-behind-20", "h-behind-35", "h-side-10", "h-side-20", "h-side-35" },
                Points = new[] { tree + ahead * 10f + side * 1.5f, tree + ahead * 20f + side * 1.5f, tree + ahead * 35f + side * 5f,
                                 tree + ahead * 10f + side * 25f, tree + ahead * 20f + side * 25f, tree + ahead * 35f + side * 25f } },
            // The canopy itself (normals' alpha 0, as the game's trees): its face toward the sun (+z), the
            // face away from it, the sides across it (square to the sun, and 31 degrees either way of
            // that) and its underside -- each from a camera 12-22 m off on that side.
            new View { Camera = canopy + new Vector3(0f, 3f, 22f), Target = canopy,
                Names = new[] { "c-sun" }, Points = new[] { canopy + 3f * new Vector3(0f, 0.25f, 1f).normalized } },
            new View { Camera = canopy + new Vector3(0f, 3f, -22f), Target = canopy,
                Names = new[] { "c-far" }, Points = new[] { canopy + 3f * new Vector3(0f, 0.25f, -1f).normalized } },
            new View { Camera = canopy + new Vector3(22f, 1f, 0f), Target = canopy,
                Names = new[] { "c-side-sun", "c-side", "c-side-away" },
                Points = new[] { canopy + 3f * new Vector3(1f, 0f, 0.6f).normalized, canopy + 3f * Vector3.right,
                                 canopy + 3f * new Vector3(1f, 0f, -0.6f).normalized } },
            new View { Camera = canopy + new Vector3(12f, -5.5f, 0f), Target = canopy + Vector3.down * 2f,
                Names = new[] { "c-under" }, Points = new[] { canopy + 3f * new Vector3(0.4f, -1f, 0f).normalized } },
        };
    }

    /// <summary>The cosine-weighted share of the hemisphere over a point that something within reach hides (2048 rays).</summary>
    /// <summary>The share of the light's alpha a surface's final pass takes (GameBuilding's _SpecK: 0.5 s).</summary>
    private static float SpecOf(Collider c)
    {
        Renderer r = c != null ? c.GetComponent<Renderer>() : null;
        Material m = r != null ? r.sharedMaterial : null;
        return m != null && m.HasProperty("_SpecK") ? m.GetFloat("_SpecK") : 0f;
    }

    /// <summary>The share of 9 rays toward the sun, from a 0.8 m square round the point on its plane, that reach it.</summary>
    private static float SunShare(Vector3 point, Vector3 normal, Vector3 toSun)
    {
        Vector3 t1 = Vector3.Cross(normal, Mathf.Abs(normal.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
        Vector3 t2 = Vector3.Cross(normal, t1);
        int open = 0;
        for (int a = -1; a <= 1; a++)
        for (int b = -1; b <= 1; b++)
            if (!Physics.Raycast(point + normal * 0.05f + (a * t1 + b * t2) * 0.4f, toSun, 5000f))
                open++;
        return open / 9f;
    }

    private static float HiddenShare(Vector3 point, Vector3 normal, float reach)
    {
        Vector3 t1 = Vector3.Cross(normal, Mathf.Abs(normal.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
        Vector3 t2 = Vector3.Cross(normal, t1);
        const int n = 2048;
        int hidden = 0;
        for (int i = 0; i < n; i++)
        {
            float u1 = (i + 0.5f) / n, u2 = (i * 0.618034f) % 1f;
            float r = Mathf.Sqrt(u1), phi = 2f * Mathf.PI * u2;
            Vector3 dir = t1 * (r * Mathf.Cos(phi)) + t2 * (r * Mathf.Sin(phi)) + normal * Mathf.Sqrt(1f - u1);
            if (Physics.Raycast(point + normal * 0.05f, dir, reach))
                hidden++;
        }
        return hidden / (float)n;
    }

    private struct ShadowPoint
    {
        public int Index;
        public Vector3 Point, Normal;
    }

    private sealed class ShadowView
    {
        public string Name;
        public Vector3 Camera, Target;
        public List<ShadowPoint> Points;
    }

    /// <summary>
    /// The yard, 400 m off the tower on the sun's side (none of its shadows reaches the tower, the
    /// canyon or a probe): what a shadow map a texel or more coarse loses -- a house turned 30
    /// degrees with three balconies (0.5 m out, 0.2 m thick) on each sunlit face and a 0.3 m
    /// cornice, a 1 m box, a car, a 6 m pole, a kerb (15 cm), three 0.5 m props, a low wall.
    /// </summary>
    private static void BuildYard(Material material)
    {
        var yard = new GameObject("yard");
        var house = new GameObject("house");
        house.transform.SetParent(yard.transform, false);
        house.transform.position = new Vector3(-400f, 0f, 400f);
        house.transform.rotation = Quaternion.Euler(0f, 30f, 0f);
        Part(house.transform, material, new Vector3(0f, 4f, 0f), new Vector3(10f, 8f, 10f), 0f);
        foreach (float h in new[] { 2.5f, 5f, 7f })
        {
            Part(house.transform, material, new Vector3(-2f, h, 5.25f), new Vector3(4f, 0.2f, 0.5f), 0f);
            Part(house.transform, material, new Vector3(-5.25f, h, 1f), new Vector3(0.5f, 0.2f, 4f), 0f);
        }
        Part(house.transform, material, new Vector3(0f, 7.85f, 5.15f), new Vector3(10.6f, 0.3f, 0.3f), 0f);
        Part(house.transform, material, new Vector3(-5.15f, 7.85f, 0f), new Vector3(0.3f, 0.3f, 10.6f), 0f);

        Part(yard.transform, material, new Vector3(-380f, 0.5f, 425f), new Vector3(1f, 1f, 1f), 0f);
        Part(yard.transform, material, new Vector3(-420f, 0.75f, 430f), new Vector3(4.5f, 1.5f, 1.8f), 20f);
        Part(yard.transform, material, new Vector3(-390f, 3f, 440f), new Vector3(0.3f, 6f, 0.3f), 0f);
        Part(yard.transform, material, new Vector3(-400f, 0.075f, 455f), new Vector3(20f, 0.15f, 0.3f), 0f);
        Part(yard.transform, material, new Vector3(-370f, 0.25f, 410f), new Vector3(0.5f, 0.5f, 0.5f), 0f);
        Part(yard.transform, material, new Vector3(-372f, 0.25f, 413f), new Vector3(0.5f, 0.5f, 0.5f), 0f);
        Part(yard.transform, material, new Vector3(-367f, 0.25f, 407f), new Vector3(0.5f, 0.5f, 0.5f), 0f);
        Part(yard.transform, material, new Vector3(-430f, 0.5f, 400f), new Vector3(6f, 1f, 0.3f), 60f);
    }

    /// <summary>A box (a primitive cube, its collider with it) at a local position, size and turn.</summary>
    private static void Part(Transform parent, Material material, Vector3 local, Vector3 size, float turn)
    {
        GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        box.transform.SetParent(parent, false);
        box.transform.localPosition = local;
        box.transform.localRotation = Quaternion.Euler(0f, turn, 0f);
        box.transform.localScale = size;
        box.GetComponent<Renderer>().sharedMaterial = material;
    }

    /// <summary>
    /// Game-like views (the game's field of view and planes) for the sun's shadows: the yard from
    /// 35 m, from 270-300 m toward the sun and away from it, from 1.35 km and grazing from 365 m;
    /// the tower's shaded side; the canyon; the whole bench from 3.7 km. Each pixel of a grid is
    /// found by a ray cast from the camera (its point and normal), kept only when the pixels next
    /// to it see the same surface (no silhouettes).
    /// </summary>
    private static List<ShadowView> ShadowViews(Camera cam, int stride)
    {
        var views = new List<ShadowView>
        {
            new ShadowView { Name = "yard-close", Camera = new Vector3(-430f, 14f, 395f), Target = new Vector3(-405f, 1f, 415f) },
            new ShadowView { Name = "yard-toward", Camera = new Vector3(-400f, 170f, 210f), Target = new Vector3(-400f, 0f, 420f) },
            new ShadowView { Name = "yard-away", Camera = new Vector3(-340f, 170f, 640f), Target = new Vector3(-400f, 0f, 410f) },
            new ShadowView { Name = "yard-far", Camera = new Vector3(-1350f, 950f, 300f), Target = new Vector3(-400f, 0f, 410f) },
            new ShadowView { Name = "yard-grazing", Camera = new Vector3(-760f, 28f, 470f), Target = new Vector3(-400f, 0f, 410f) },
            new ShadowView { Name = "tower", Camera = new Vector3(-60f, 140f, -220f), Target = new Vector3(0f, 10f, -10f) },
            new ShadowView { Name = "canyon", Camera = new Vector3(240f, 266f, -86f), Target = new Vector3(300f, 10f, 10f) },
            new ShadowView { Name = "city-far", Camera = new Vector3(-1800f, 2000f, -2600f), Target = new Vector3(0f, 0f, 100f) },
        };
        int width = cam.pixelWidth, height = cam.pixelHeight;
        foreach (ShadowView view in views)
        {
            cam.transform.position = view.Camera;
            cam.transform.LookAt(view.Target);
            view.Points = new List<ShadowPoint>();
            for (int py = stride / 2; py < height - 1; py += stride)
            for (int px = stride / 2; px < width - 1; px += stride)
            {
                RaycastHit hit;
                if (!Physics.Raycast(cam.ScreenPointToRay(new Vector3(px + 0.5f, py + 0.5f, 0f)), out hit, 30000f))
                    continue;
                bool interior = true;
                foreach (Vector2 d in new[] { new Vector2(1f, 0f), new Vector2(-1f, 0f), new Vector2(0f, 1f), new Vector2(0f, -1f) })
                {
                    RaycastHit next;
                    interior &= Physics.Raycast(cam.ScreenPointToRay(new Vector3(px + 0.5f + d.x, py + 0.5f + d.y, 0f)), out next, 30000f) &&
                                next.collider == hit.collider && Vector3.Dot(next.normal, hit.normal) > 0.999f &&
                                Mathf.Abs(next.distance - hit.distance) < 0.05f * hit.distance;
                }
                if (interior)
                    view.Points.Add(new ShadowPoint { Index = py * width + px, Point = hit.point, Normal = hit.normal });
            }
        }
        return views;
    }

    /// <summary>
    /// One view's mask against the truth: each grid point facing the sun cast toward the sun's
    /// centre and four points of its rim (0.265 degrees out) -- lit by all, shadowed by all, or an
    /// edge (the penumbra, left out). Lit share = (mask - (1 - strength)) / strength. Lines: cstat
    /// label view class count sum(lit share) count wrong (lit < 0.5 in a shadow, > 0.5 in the
    /// light); classes: s0 .. s4 shadows by how far their caster is along the ray (under 1 m, 4,
    /// 16, 64, more), lit-ground / lit-wall / lit-other, edge.
    /// </summary>
    private static void ShadowStats(StringBuilder output, string label, ShadowView view, Color[] mask, int width, Vector3 toSun, float strength,
                                    string errorsPng, int stride)
    {
        // The bench's own check, one pixel a grid point: grey lit, dark a shadow, mid an edge; red
        // a shadow read lit (its caster's class in the green), blue the light read shadowed.
        Texture2D errors = null;
        if (errorsPng != null)
        {
            errors = new Texture2D(width / stride, mask.Length / width / stride, TextureFormat.RGB24, false);
            var black = new Color[errors.width * errors.height];
            errors.SetPixels(black);
        }
        Vector3 across = Vector3.Cross(toSun, Vector3.right).normalized;
        Vector3 along = Vector3.Cross(toSun, across).normalized;
        float rim = Mathf.Tan(0.265f * Mathf.Deg2Rad);
        Vector3[] rays = { toSun, (toSun + across * rim).normalized, (toSun - across * rim).normalized, (toSun + along * rim).normalized, (toSun - along * rim).normalized };
        string[] names = { "s0", "s1", "s2", "s3", "s4", "lit-ground", "lit-wall", "lit-other", "edge" };
        var count = new int[names.Length];
        var sum = new double[names.Length];
        var wrong = new int[names.Length];

        // Each edge point's true lit share: rays over the sun's whole disc (0.53 degrees, Vogel's
        // spiral) -- against it the mask's, mean absolute error (the penumbra's width and shape).
        const int discRays = 32;
        var disc = new Vector3[discRays];
        for (int k = 0; k < discRays; k++)
        {
            float r = rim * Mathf.Sqrt((k + 0.5f) / discRays), a = k * 2.39996323f;
            disc[k] = (toSun + across * (r * Mathf.Cos(a)) + along * (r * Mathf.Sin(a))).normalized;
        }
        int edgeCount = 0;
        double edgeError = 0.0, edgeTruth = 0.0;
        foreach (ShadowPoint pt in view.Points)
        {
            if (Vector3.Dot(pt.Normal, toSun) < 0.05f)
                continue;
            Vector3 from = pt.Point + pt.Normal * 0.02f;
            int blocked = 0;
            float caster = 0f;
            for (int k = 0; k < rays.Length; k++)
            {
                RaycastHit hit;
                if (Physics.Raycast(from, rays[k], out hit, 30000f))
                {
                    blocked++;
                    if (k == 0)
                        caster = hit.distance;
                }
            }
            float lit = (mask[pt.Index].r - (1f - strength)) / Mathf.Max(strength, 1e-4f);
            int c;
            if (blocked == rays.Length)
                c = caster < 1f ? 0 : caster < 4f ? 1 : caster < 16f ? 2 : caster < 64f ? 3 : 4;
            else if (blocked == 0)
                c = pt.Normal.y > 0.9f ? 5 : Mathf.Abs(pt.Normal.y) < 0.3f ? 6 : 7;
            else
                c = 8;
            count[c]++;
            sum[c] += lit;
            if (c == 8)
            {
                int open = 0;
                for (int k = 0; k < discRays; k++)
                    if (!Physics.Raycast(from, disc[k], 30000f))
                        open++;
                float truth = open / (float)discRays;
                edgeCount++;
                edgeTruth += truth;
                edgeError += Mathf.Abs(Mathf.Clamp01(lit) - truth);
            }
            bool bad = c < 5 ? lit > 0.5f : c < 8 && lit < 0.5f;
            if (bad)
                wrong[c]++;
            if (errors != null)
            {
                int ex = (pt.Index % width) / stride, ey = (pt.Index / width) / stride;
                if (ex < errors.width && ey < errors.height)
                    errors.SetPixel(ex, ey, bad ? (c < 5 ? new Color(1f, c * 0.2f, 0f) : new Color(0f, 0.3f, 1f))
                                                : c < 5 ? new Color(0.25f, 0.25f, 0.25f) : c < 8 ? new Color(0.8f, 0.8f, 0.8f) : new Color(0.5f, 0.5f, 0.5f));
            }
        }
        if (errors != null)
        {
            File.WriteAllBytes(errorsPng, errors.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(errors);
        }
        for (int c = 0; c < names.Length; c++)
            output.AppendLine("cstat " + label + " " + view.Name + " " + names[c] + " " + count[c] + " " + sum[c].ToString("R", CultureInfo.InvariantCulture) + " " + wrong[c]);
        output.AppendLine("cedge " + label + " " + view.Name + " " + edgeCount + " " + edgeError.ToString("R", CultureInfo.InvariantCulture) + " " +
                          edgeTruth.ToString("R", CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// The shade by pixel as the mod draws it (Lighting/IndirectLight.cs), before the final pass:
    /// the light buffer copied, the gather, the blur both ways, the change added into the light buffer.
    /// </summary>
    private static CommandBuffer IndirectBuffer(Material material, int width, int height, bool half, bool depthMips, bool light)
    {
        Mesh quad = FullQuad();

        // The sizes IndirectLight passes the shader (the picture's; the gather's, half each way or not).
        int gatherWidth = half ? (width + 1) / 2 : width, gatherHeight = half ? (height + 1) / 2 : height;
        Shader.SetGlobalVector("_RLFullSize", new Vector4(width, height, 1f / width, 1f / height));
        Shader.SetGlobalVector("_RLGatherSize", new Vector4(gatherWidth, gatherHeight, 1f / gatherWidth, 1f / gatherHeight));

        int copy = Shader.PropertyToID("_RLLightCopy"), a = Shader.PropertyToID("_RLIndirectA"), b = Shader.PropertyToID("_RLIndirectB");
        int raw = Shader.PropertyToID("_RLIndirectRaw"), blurDir = Shader.PropertyToID("_RLBlurDir");
        int bentA = Shader.PropertyToID("_RLBentA"), bentB = Shader.PropertyToID("_RLBentB"), bentRaw = Shader.PropertyToID("_RLBentRaw");
        var cb = new CommandBuffer { name = "RealLight indirect" };
        cb.GetTemporaryRT(copy, width, height, 0, FilterMode.Point, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        cb.GetTemporaryRT(a, gatherWidth, gatherHeight, 0, FilterMode.Point, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        cb.GetTemporaryRT(b, gatherWidth, gatherHeight, 0, FilterMode.Point, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        cb.GetTemporaryRT(bentA, gatherWidth, gatherHeight, 0, FilterMode.Point, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        cb.GetTemporaryRT(bentB, gatherWidth, gatherHeight, 0, FilterMode.Point, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        cb.Blit(BuiltinRenderTextureType.PrepassLight, copy);
        // The depth pyramid (IndirectLight.DepthPyramid): RFloat levels from half size down, passes 4 and 5.
        int[] mips = { Shader.PropertyToID("_RLDepthMip1"), Shader.PropertyToID("_RLDepthMip2"), Shader.PropertyToID("_RLDepthMip3"), Shader.PropertyToID("_RLDepthMip4") };
        if (depthMips)
        {
            int src = Shader.PropertyToID("_RLDepthMipSrc"), dst = Shader.PropertyToID("_RLDepthMipDst");
            int w = width, h = height;
            for (int k = 0; k < mips.Length; k++)
            {
                w = Mathf.Max(1, (w + 1) / 2);
                h = Mathf.Max(1, (h + 1) / 2);
                cb.GetTemporaryRT(mips[k], w, h, 0, FilterMode.Point, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear);
                if (k > 0)
                    cb.SetGlobalTexture(src, mips[k - 1]);
                cb.SetGlobalVector(dst, new Vector4(w, h, 1f / w, 1f / h));
                cb.SetRenderTarget(mips[k]);
                cb.DrawMesh(quad, Matrix4x4.identity, material, 0, k == 0 ? 4 : 5);
                cb.SetGlobalTexture(mips[k], mips[k]);
            }
        }
        cb.SetRenderTarget(new RenderTargetIdentifier[] { a, bentA }, a); // its own depth, never None: Unity 5.6 warns on None (IndirectLight.Build)
        cb.DrawMesh(quad, Matrix4x4.identity, material, 0, light ? 6 : 0);
        cb.SetGlobalTexture(raw, a);
        cb.SetGlobalTexture(bentRaw, bentA);
        cb.SetGlobalVector(blurDir, new Vector4(1f, 0f, 0f, 0f));
        cb.SetRenderTarget(new RenderTargetIdentifier[] { b, bentB }, b);
        cb.DrawMesh(quad, Matrix4x4.identity, material, 0, 1);
        cb.SetGlobalTexture(raw, b);
        cb.SetGlobalTexture(bentRaw, bentB);
        cb.SetGlobalVector(blurDir, new Vector4(0f, 1f, 0f, 0f));
        cb.SetRenderTarget(new RenderTargetIdentifier[] { a, bentA }, a);
        cb.DrawMesh(quad, Matrix4x4.identity, material, 0, 1);
        cb.SetGlobalTexture(raw, a);
        cb.SetGlobalTexture(bentRaw, bentA);
        cb.SetRenderTarget(BuiltinRenderTextureType.PrepassLight);
        cb.DrawMesh(quad, Matrix4x4.identity, material, 0, 2);
        cb.ReleaseTemporaryRT(copy);
        cb.ReleaseTemporaryRT(a);
        cb.ReleaseTemporaryRT(b);
        cb.ReleaseTemporaryRT(bentB);
        if (depthMips)
            foreach (int m in mips)
                cb.ReleaseTemporaryRT(m);
        return cb;
    }

    /// <summary>
    /// The bounce's history as the mod keeps it (Lighting/IndirectLight.cs), after the final pass:
    /// the picture copied at half size, then it and the depth ahead into the history (the shader's
    /// pass 3), read by the next frame's gather through the last frame's camera (LastCamera).
    /// </summary>
    private static CommandBuffer HistoryBuffer(Material material, int width, int height)
    {
        var target = new RenderTexture(width, height, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { filterMode = FilterMode.Bilinear };
        target.Create();
        Shader.SetGlobalTexture("_RLBounceHistory", target);
        Shader.SetGlobalVector("_RLHistorySize", new Vector4(width, height, 1f / width, 1f / height));
        int half = Shader.PropertyToID("_RLColourHalf");
        var cb = new CommandBuffer { name = "RealLight bounce history" };
        cb.GetTemporaryRT(half, width, height, 0, FilterMode.Bilinear, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        cb.Blit(BuiltinRenderTextureType.CameraTarget, half);
        cb.SetRenderTarget(target);
        cb.DrawMesh(FullQuad(), Matrix4x4.identity, material, 0, 3);
        cb.ReleaseTemporaryRT(half);
        return cb;
    }

    /// <summary>The camera as it stands is the last frame's for the next one (the mod: its onPreCull), the history valid.</summary>
    private static void LastCamera(Camera cam)
    {
        Shader.SetGlobalMatrix("_RLPrevWorldToView", Matrix4x4.TRS(cam.transform.position, cam.transform.rotation, Vector3.one).inverse);
        Matrix4x4 proj = cam.projectionMatrix;
        Shader.SetGlobalVector("_RLPrevProj", new Vector4(proj.m00, proj.m11, 0f, 0f));
        Shader.SetGlobalVector("_RLBounce", new Vector4(1f, 0.05f, 0f, 0f));
    }

    /// <summary>
    /// The gather's noise for one view: drawn <paramref name="frames"/> times with _RLNoiseFrame 0, 1, ... (the
    /// pattern as the mod turns it under its anti-aliasing), the light's luminance over the centre quarter of the
    /// picture each way written as raw floats: frame 0 alone (the still pattern), the first 8 averaged and all of
    /// them averaged ("&lt;label&gt;-view&lt;v&gt;-f1/f8/fall.bin" in <paramref name="dir"/>), and a "noise" line.
    /// </summary>
    private static void NoiseFrames(StringBuilder output, string dir, string label, int v, int frames, Camera cam, CommandBuffer indirect,
                                    RenderTexture target, Texture2D read)
    {
        int ww = target.width / 4, wh = target.height / 4, x0 = (target.width - ww) / 2, y0 = (target.height - wh) / 2;
        var first = new float[ww * wh];
        var sum8 = new float[ww * wh];
        var sumAll = new float[ww * wh];
        cam.AddCommandBuffer(CameraEvent.BeforeFinalPass, indirect);
        for (int f = 0; f < frames; f++)
        {
            Shader.SetGlobalFloat("_RLNoiseFrame", f);
            cam.Render();
            RenderTexture.active = target;
            read.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0, false);
            RenderTexture.active = null;
            Color[] px = read.GetPixels(x0, y0, ww, wh);
            for (int i = 0; i < px.Length; i++)
            {
                float lum = 0.2126f * px[i].r + 0.7152f * px[i].g + 0.0722f * px[i].b;
                if (f == 0) first[i] = lum;
                if (f < 8) sum8[i] += lum;
                sumAll[i] += lum;
            }
        }
        cam.RemoveCommandBuffer(CameraEvent.BeforeFinalPass, indirect);
        Shader.SetGlobalFloat("_RLNoiseFrame", 0f);
        for (int i = 0; i < sum8.Length; i++)
        {
            sum8[i] /= Mathf.Min(8, frames);
            sumAll[i] /= frames;
        }
        Directory.CreateDirectory(dir);
        foreach (var kv in new[] { new KeyValuePair<string, float[]>("f1", first), new KeyValuePair<string, float[]>("f8", sum8), new KeyValuePair<string, float[]>("fall", sumAll) })
        {
            var bytes = new byte[kv.Value.Length * 4];
            Buffer.BlockCopy(kv.Value, 0, bytes, 0, bytes.Length);
            File.WriteAllBytes(Path.Combine(dir, label + "-view" + v + "-" + kv.Key + ".bin"), bytes);
        }
        output.AppendLine("noise " + label + " " + v + " " + ww + " " + wh + " " + frames);
    }

    private static void ReadView(StringBuilder output, string prefix, string label, View view, Camera cam, RenderTexture target, Texture2D read)
    {
        RenderTexture.active = target;
        read.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0, false);
        RenderTexture.active = null;
        for (int k = 0; k < view.Names.Length; k++)
        {
            Color c = ReadAround(read, cam.WorldToScreenPoint(view.Points[k]), 2);
            output.AppendLine(prefix + label + " " + view.Names[k] + " " + S(c.r) + " " + S(c.g) + " " + S(c.b));
        }
    }

    private static Mesh FullQuad()
    {
        return Quad(1f);
    }

    /// <summary>A quad round the picture's centre, this far out in clip space (1: the whole picture).</summary>
    private static Mesh Quad(float half)
    {
        var quad = new Mesh();
        quad.vertices = new[] { new Vector3(-half, -half, 0f), new Vector3(half, -half, 0f), new Vector3(half, half, 0f), new Vector3(-half, half, 0f) };
        quad.triangles = new[] { 0, 1, 2, 0, 2, 3 };
        quad.bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f);
        return quad;
    }

    /// <summary>The picture's pixels with a NaN or an infinity in a colour channel.</summary>
    private static int NotFinite(RenderTexture target, Texture2D read)
    {
        RenderTexture.active = target;
        read.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0, false);
        RenderTexture.active = null;
        int count = 0;
        foreach (Color c in read.GetPixels())
            if (float.IsNaN(c.r) || float.IsNaN(c.g) || float.IsNaN(c.b) || float.IsInfinity(c.r) || float.IsInfinity(c.g) || float.IsInfinity(c.b))
                count++;
        return count;
    }

    /// <summary>27 coefficients from p[at] in Unity's order (channel x 9 + i) as 9 rgb vectors.</summary>
    private static Vector4[] ProbeVectors(string[] p, int at)
    {
        var v = new Vector4[9];
        for (int i = 0; i < 9; i++)
            v[i] = new Vector4(F(p[at + i]), F(p[at + 9 + i]), F(p[at + 18 + i]), 0f);
        return v;
    }

    private static Color ReadAround(Texture2D tex, Vector3 screen, int r)
    {
        int cx = Mathf.RoundToInt(screen.x), cy = Mathf.RoundToInt(screen.y);
        Color sum = Color.black;
        int n = 0;
        for (int y = cy - r; y <= cy + r; y++)
        for (int x = cx - r; x <= cx + r; x++)
        {
            if (x < 0 || y < 0 || x >= tex.width || y >= tex.height) continue;
            sum += tex.GetPixel(x, y);
            n++;
        }
        return n > 0 ? sum / n : Color.black;
    }

    private static void SavePng(Texture2D tex, string path, float exposure)
    {
        Color[] px = tex.GetPixels();
        for (int i = 0; i < px.Length; i++)
        {
            Color c = px[i] * exposure;
            px[i] = new Color(Mathf.LinearToGammaSpace(Mathf.Clamp01(c.r)), Mathf.LinearToGammaSpace(Mathf.Clamp01(c.g)), Mathf.LinearToGammaSpace(Mathf.Clamp01(c.b)), 1f);
        }
        var png = new Texture2D(tex.width, tex.height, TextureFormat.RGB24, false);
        png.SetPixels(px);
        File.WriteAllBytes(path, png.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(png);
    }

    /// <summary>The sun from +z (the tower's first wall), at this height.</summary>
    private static Vector3 SunDirection(float elevation)
    {
        float e = elevation * Mathf.Deg2Rad;
        return new Vector3(0f, Mathf.Sin(e), Mathf.Cos(e));
    }

    private static List<Probe> BuildScene(Material material, Material groundMaterial, Material sunwardMaterial)
    {
        var probes = new List<Probe>();

        GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
        ground.name = "ground";
        ground.transform.localScale = new Vector3(300f, 1f, 300f);   // 3 km square
        ground.GetComponent<Renderer>().sharedMaterial = groundMaterial;

        // The tower: eight walls 10 m from its axis, 60 m tall; wall k faces k x 45 degrees from
        // the sun's azimuth.
        const float apothem = 10f, height = 60f;
        var tower = new GameObject("tower");
        tower.AddComponent<MeshFilter>().sharedMesh = Octagon(apothem, height);
        tower.AddComponent<MeshRenderer>().sharedMaterial = material;
        tower.AddComponent<MeshCollider>().sharedMesh = tower.GetComponent<MeshFilter>().sharedMesh;
        for (int k = 0; k <= 4; k++)
        {
            float a = k * 45f * Mathf.Deg2Rad;
            var n = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
            probes.Add(new Probe("wall" + (k * 45).ToString("000"), n * apothem + Vector3.up * (height / 2f), n));
        }
        probes.Add(new Probe("roof", new Vector3(0f, height, 0f), Vector3.up));
        probes.Add(new Probe("ground-sun", new Vector3(0f, 0f, 120f), Vector3.up));
        probes.Add(new Probe("ground-shade", new Vector3(0f, 0f, -apothem - 4f), Vector3.up));

        // The canyon, 300 m off: a 20 m street between two rows 40 m tall and 20 m deep, running
        // across the sun -- one wall faces it, the other turns its back.
        const float street = 20f, rows = 40f, depth = 20f, x0 = 300f;
        foreach (float side in new[] { 1f, -1f })
        {
            GameObject row = GameObject.CreatePrimitive(PrimitiveType.Cube);
            row.name = side > 0 ? "row towards the sun" : "row away from the sun";
            row.transform.localScale = new Vector3(200f, rows, depth);
            row.transform.position = new Vector3(x0, rows / 2f, side * (street / 2f + depth / 2f));
            row.GetComponent<Renderer>().sharedMaterial = side > 0 ? material : sunwardMaterial;
        }
        probes.Add(new Probe("canyon-sunward-mid", new Vector3(x0, rows / 2f, -street / 2f), Vector3.forward));
        probes.Add(new Probe("canyon-sunward-top", new Vector3(x0, rows - 4f, -street / 2f), Vector3.forward));
        probes.Add(new Probe("canyon-back-mid", new Vector3(x0, rows / 2f, street / 2f), Vector3.back));
        probes.Add(new Probe("canyon-street", new Vector3(x0, 0f, 0f), Vector3.up));

        return probes;
    }

    /// <summary>An eight-sided prism with flat walls and a flat roof (wall k's normal at k x 45 deg from +z).</summary>
    private static Mesh Octagon(float apothem, float height)
    {
        var vertices = new List<Vector3>();
        var normals = new List<Vector3>();
        var triangles = new List<int>();
        float radius = apothem / Mathf.Cos(22.5f * Mathf.Deg2Rad);

        for (int k = 0; k < 8; k++)
        {
            float a = k * 45f * Mathf.Deg2Rad, a0 = a - 22.5f * Mathf.Deg2Rad, a1 = a + 22.5f * Mathf.Deg2Rad;
            var n = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
            var c0 = new Vector3(Mathf.Sin(a0) * radius, 0f, Mathf.Cos(a0) * radius);
            var c1 = new Vector3(Mathf.Sin(a1) * radius, 0f, Mathf.Cos(a1) * radius);
            Quad(vertices, normals, triangles, c0, c1, c1 + Vector3.up * height, c0 + Vector3.up * height, n);
        }

        int centre = vertices.Count;
        vertices.Add(new Vector3(0f, height, 0f));
        normals.Add(Vector3.up);
        for (int k = 0; k < 8; k++)
        {
            float a0 = (k * 45f - 22.5f) * Mathf.Deg2Rad;
            vertices.Add(new Vector3(Mathf.Sin(a0) * radius, height, Mathf.Cos(a0) * radius));
            normals.Add(Vector3.up);
        }
        for (int k = 0; k < 8; k++)
            Triangle(vertices, triangles, centre, centre + 1 + k, centre + 1 + (k + 1) % 8, Vector3.up);

        var mesh = new Mesh();
        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateBounds();
        return mesh;
    }

    private static void Quad(List<Vector3> v, List<Vector3> n, List<int> t, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal)
    {
        int i = v.Count;
        v.Add(a); v.Add(b); v.Add(c); v.Add(d);
        for (int k = 0; k < 4; k++) n.Add(normal);
        Triangle(v, t, i, i + 1, i + 2, normal);
        Triangle(v, t, i, i + 2, i + 3, normal);
    }

    // Unity draws a triangle whose cross(b - a, c - a) points at the viewer (its built-in quad).
    private static void Triangle(List<Vector3> v, List<int> t, int a, int b, int c, Vector3 normal)
    {
        if (Vector3.Dot(Vector3.Cross(v[b] - v[a], v[c] - v[a]), normal) < 0f)
        {
            int swap = b;
            b = c;
            c = swap;
        }
        t.Add(a); t.Add(b); t.Add(c);
    }

    /// <summary>A view of the scene for checking the bench itself (not for judging the light).</summary>
    private static void Look(string dir, string label, bool hdr, float exposure)
    {
        var o = new GameObject("bench look");
        Camera cam = o.AddComponent<Camera>();
        cam.renderingPath = RenderingPath.DeferredLighting;
        cam.allowHDR = hdr;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.2f, 0.3f, 0.5f, 1f);
        cam.fieldOfView = 40f;
        cam.farClipPlane = 5000f;
        var rt = new RenderTexture(640, 360, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
        cam.targetTexture = rt;
        o.transform.position = new Vector3(-140f, 70f, -160f);
        o.transform.LookAt(new Vector3(80f, 15f, 0f));
        cam.Render();
        RenderTexture.active = rt;
        var tex = new Texture2D(640, 360, TextureFormat.RGBAFloat, false, true);
        tex.ReadPixels(new Rect(0, 0, 640, 360), 0, 0, false);
        RenderTexture.active = null;
        Color[] px = tex.GetPixels();
        var png = new Texture2D(640, 360, TextureFormat.RGB24, false);
        for (int i = 0; i < px.Length; i++)
        {
            Color c = px[i] * exposure;
            px[i] = new Color(Mathf.LinearToGammaSpace(Mathf.Clamp01(c.r)), Mathf.LinearToGammaSpace(Mathf.Clamp01(c.g)), Mathf.LinearToGammaSpace(Mathf.Clamp01(c.b)), 1f);
        }
        png.SetPixels(px);
        File.WriteAllBytes(Path.Combine(dir, "bench-" + label + ".png"), png.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(o);
    }

    /// <summary>
    /// The city as a height field (step 11d) on the bench: the mod's own HeightMap (LightAndShade.dll,
    /// by reflection: the same code the game's worker runs), its heights the scene's by a ray cast
    /// down at every texel, a near map of 1024 x 2 m and a "whole" one of 1024 x 8 m both round the
    /// tower; the sun's shadow heights swept for each stop; the globals CityHeight sets.
    /// </summary>
    private sealed class BenchCity
    {
        private readonly Type _type;
        private readonly object _near, _whole;
        private readonly Texture2D _nearTexture, _wholeTexture, _nearSun, _wholeSun;
        private readonly Vector4 _flags;
        public readonly string Line;

        public BenchCity(string dll, bool sky, bool shadows, float shafts)
        {
            System.Reflection.Assembly asm = System.Reflection.Assembly.LoadFrom(dll);
            _type = asm.GetType("RealLight.Lighting.HeightMap", true);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            _near = _type.GetMethod("Centred").Invoke(null, new object[] { 1024, 2.0, 0.0, 0.0 });
            _whole = _type.GetMethod("Centred").Invoke(null, new object[] { 1024, 8.0, 0.0, 0.0 });
            Cast(_near);
            Cast(_whole);
            _nearTexture = Upload(Field(_near, "Height"), 1024);
            _wholeTexture = Upload(Field(_whole, "Height"), 1024);
            _nearSun = new Texture2D(1024, 1024, TextureFormat.RHalf, false, true) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            _wholeSun = new Texture2D(1024, 1024, TextureFormat.RHalf, false, true) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            Shader.SetGlobalTexture("_RLCityNear", _nearTexture);
            Shader.SetGlobalTexture("_RLCityWhole", _wholeTexture);
            Shader.SetGlobalTexture("_RLCityNearSun", _nearSun);
            Shader.SetGlobalTexture("_RLCityWholeSun", _wholeSun);
            Shader.SetGlobalVector("_RLCityNearMap", Mapping(_near));
            Shader.SetGlobalVector("_RLCityWholeMap", Mapping(_whole));
            _flags = new Vector4(1f, sky ? 1f : 0f, shafts, shadows ? 1f : 0f);
            Shader.SetGlobalVector("_RLCity", _flags);
            Line = "info city: the height field by ray casts (near 1024 x 2 m, whole 1024 x 8 m round the tower) in " +
                   watch.ElapsedMilliseconds + " ms; sky " + (sky ? "on" : "off") + ", shadows " + (shadows ? "on" : "off") + ", shafts " + S(shafts);
        }

        /// <summary>Both maps' sun's shadow heights for this sun (toward it), uploaded; the sun's shadow strength.</summary>
        public void Sun(Vector3 toSun, float strength)
        {
            Shader.SetGlobalFloat("_RLCityShade", 1f - strength);
            var sun = new double[] { toSun.x, toSun.y, toSun.z };
            System.Reflection.MethodInfo sweep = _type.GetMethod("SweepSun", new[] { typeof(double[]), _type });
            sweep.Invoke(_whole, new object[] { sun, null });
            sweep.Invoke(_near, new object[] { sun, _whole });
            Load(_wholeSun, Field(_whole, "Sun"));
            Load(_nearSun, Field(_near, "Sun"));
            Shader.SetGlobalVector("_RLCitySun", new Vector4(toSun.x, toSun.y, toSun.z, toSun.y > 0f ? 1f : 0f));
            Shader.SetGlobalVector("_RLCity", _flags);
        }

        /// <summary>The city's shadows only while the sun casts any (the mod: CityHeight's _RLCity.w with the sun's shadows on).</summary>
        public void Shadows(bool on)
        {
            Shader.SetGlobalVector("_RLCity", new Vector4(_flags.x, _flags.y, _flags.z, on ? _flags.w : 0f));
        }

        private void Cast(object map)
        {
            float[] height = Field(map, "Height");
            int size = (int)_type.GetField("Size").GetValue(map);
            System.Reflection.MethodInfo cx = _type.GetMethod("CentreX"), cz = _type.GetMethod("CentreZ");
            var xs = new float[size];
            var zs = new float[size];
            for (int i = 0; i < size; i++)
            {
                xs[i] = (float)(double)cx.Invoke(map, new object[] { i });
                zs[i] = (float)(double)cz.Invoke(map, new object[] { i });
            }

            for (int z = 0; z < size; z++)
            for (int x = 0; x < size; x++)
            {
                RaycastHit hit;
                height[z * size + x] = Physics.Raycast(new Vector3(xs[x], 3000f, zs[z]), Vector3.down, out hit, 4000f) ? hit.point.y : 0f;
            }
        }

        private float[] Field(object map, string name)
        {
            return (float[])_type.GetField(name).GetValue(map);
        }

        private Vector4 Mapping(object map)
        {
            var args = new object[] { 0.0, 0.0, 0.0, 0.0 };
            _type.GetMethod("Mapping").Invoke(map, args);
            return new Vector4((float)(double)args[0], (float)(double)args[1], (float)(double)args[2], (float)(double)args[3]);
        }

        private Texture2D Upload(float[] values, int size)
        {
            var t = new Texture2D(size, size, TextureFormat.RHalf, false, true) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            Load(t, values);
            return t;
        }

        private void Load(Texture2D t, float[] values)
        {
            byte[] halves = (byte[])_type.GetMethod("Halves", new[] { typeof(float[]) }).Invoke(null, new object[] { values });
            t.LoadRawTextureData(halves);
            t.Apply(false);
        }
    }

    private static float F(string s)
    {
        return float.Parse(s, CultureInfo.InvariantCulture);
    }

    private static string S(float v)
    {
        return v.ToString("R", CultureInfo.InvariantCulture);
    }

    private static string V(Vector3 v)
    {
        return S(v.x) + " " + S(v.y) + " " + S(v.z);
    }
}
