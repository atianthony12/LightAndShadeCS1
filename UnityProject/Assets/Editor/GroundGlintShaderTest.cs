using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// The sun's glint on roads and bare ground (RealLight/Materials pass 1) and the glints' spread
/// (RealLight/SunLight's ShineLobe), drawn as the mod draws them: a legacy deferred HDR camera with Light and
/// Shade's lighting pass and shadow collector, the sun's mask copied at LightEvent.AfterScreenspaceMask,
/// the layer after the final pass recorded as MaterialLayer.Record does with the ground glint on (a
/// half-size copy of the picture, pass 0, pass 1). A grey ground and a green patch that write the game's
/// ground stencil (Assets/Bench/GameGround.shader), a box that does not (GameBuilding.shader), a "tree" patch
/// with Light and Shade's tree mark in the normals' alpha over that stencil (a tree that kept the ground's bit) and a
/// "tree-game" one with the game's 0 there (2026-12-02: every tree reads as one). Pass 0
/// at strength 0 changes nothing, so what the layer adds is pass 1's alone; pass 0 alone at strength 1 with no
/// sky adds the sun's highlight only (each point's "layer"). Each point's colour before and
/// after, the sun's mask there (pass 0's debug view), the run again with the camera's target swapped for a
/// smaller and a larger one at onPreCull (Dynamic Resolution / Lumina), twice in a row; then the light
/// buffer's alpha (copied before the final pass) with the glints on at spread 0 and 1. tools\test-ground-glint.ps1
/// checks it against Materials.GroundGlint and Shine.Lobe from the mod's DLL.
///   Unity.exe -batchmode -quit -projectPath . -executeMethod GroundGlintShaderTest.Run
/// </summary>
public static class GroundGlintShaderTest
{
    private const int W = 480, H = 270;
    private struct Pt
    {
        public string Name;
        public Vector3 At, Normal;

        public Pt(string name, Vector3 at, Vector3 normal)
        {
            Name = name;
            At = at;
            Normal = normal;
        }
    }

    private static RenderTexture _swap;
    private static Camera _cam;

    public static void Run()
    {
        var o = new StringBuilder();
        string dir = Directory.GetCurrentDirectory();
        ShadowQuality oldShadows = QualitySettings.shadows;
        float oldDistance = QualitySettings.shadowDistance;
        int oldCascades = QualitySettings.shadowCascades;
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
            o.AppendLine("shader " + (shader != null ? shader.name + " supported=" + shader.isSupported + " passes=" + new Material(shader).passCount : "MISSING"));
            var layerMaterial = new Material(shader);
            Shader groundShader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Bench/GameGround.shader");
            Shader buildingShader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Bench/GameBuilding.shader");
            var grey = new Material(groundShader) { color = new Color(0.30f, 0.29f, 0.28f) };
            var green = new Material(groundShader) { color = new Color(0.12f, 0.30f, 0.08f) };
            var wall = new Material(buildingShader) { color = new Color(0.4f, 0.38f, 0.35f) };
            // A tree as Light and Shade's tree shaders draw it (normals' alpha Materials.TreeMark) that kept the ground's
            // stencil bit (the game's tree shader writes none), grey so the grass share stays out of it.
            var leaf = new Material(groundShader) { color = new Color(0.30f, 0.29f, 0.28f) };
            leaf.SetFloat("_NormalAlpha", 0.25f);
            // The same as the game's own trees and Volumetric Weather's ports draw it: normals' alpha 0 (2026-12-02:
            // in the normal view only trees write under 0.5; the ground writes 1).
            var gameLeaf = new Material(groundShader) { color = new Color(0.30f, 0.29f, 0.28f) };
            gameLeaf.SetFloat("_NormalAlpha", 0f);

            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.transform.localScale = new Vector3(60f, 1f, 60f);
            ground.GetComponent<Renderer>().sharedMaterial = grey;
            GameObject patch = GameObject.CreatePrimitive(PrimitiveType.Cube);
            patch.transform.position = new Vector3(30f, 0.025f, -110f);
            patch.transform.localScale = new Vector3(24f, 0.05f, 24f);
            patch.GetComponent<Renderer>().sharedMaterial = green;
            GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.transform.position = new Vector3(0f, 20f, 0f);
            box.transform.localScale = new Vector3(10f, 40f, 10f);
            box.GetComponent<Renderer>().sharedMaterial = wall;
            GameObject tree = GameObject.CreatePrimitive(PrimitiveType.Cube);
            tree.transform.position = new Vector3(-2f, 0.025f, -118f);
            tree.transform.localScale = new Vector3(12f, 0.05f, 12f);
            tree.GetComponent<Renderer>().sharedMaterial = leaf;
            GameObject gameTree = GameObject.CreatePrimitive(PrimitiveType.Cube);
            gameTree.transform.position = new Vector3(-2f, 0.025f, -134f);
            gameTree.transform.localScale = new Vector3(10f, 0.05f, 10f);
            gameTree.GetComponent<Renderer>().sharedMaterial = gameLeaf;

            // The sun, 20 degrees up at azimuth 30, shadow strength 0.8.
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

            Vector4 sunLight = new Vector4(1.6f, 1.4f, 1.1f, 1f - sun.shadowStrength);
            const float roughness = 0.6f;
            Shader.SetGlobalVector("_RLMatSun", sunLight);
            Shader.SetGlobalVector("_RLMatSunWhole", new Vector4(sunLight.x, sunLight.y, sunLight.z, 0f));
            Shader.SetGlobalVector("_RLMatSunDir", new Vector4(toSun.x, toSun.y, toSun.z, 0f));
            Shader.SetGlobalTexture("_RLMatCube", Texture2D.blackTexture);
            Shader.SetGlobalTexture("_RLIndirectRaw", Texture2D.whiteTexture);
            Shader.SetGlobalVector("_RLMatChannel", Vector4.zero);
            Shader.SetGlobalVector("_RLMat", new Vector4(1f, 0f, 6f, 1f));
            Shader.SetGlobalFloatArray("_RLMatAlbedo", new float[32]);
            Shader.SetGlobalFloat("_RLMatDebug", 0f);
            Shader.SetGlobalVector("_RLShine", Vector4.zero);
            // The back-scatter lobe off for every case before the down-sun one at the end (2026-12-03).
            Shader.SetGlobalVector("_RLGlintBack", Vector4.zero);
            const float treeKeep = 0.1f;
            Shader.SetGlobalVector("_RLMatGround", new Vector4(1f, roughness * roughness, 0.25f, treeKeep));
            o.AppendLine("input sun " + V4(sunLight) + " | toward " + V3(toSun) + " | roughness " + S(roughness) + " | grass keeps 0.25 | trees keep " + S(treeKeep));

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
            // As MaterialLayer.Record with the ground glint on, and without it (for the mask's debug view).
            int pictureId = Shader.PropertyToID("_RLMatPicture");
            var withGround = new CommandBuffer { name = "layer + ground" };
            withGround.GetTemporaryRT(pictureId, -2, -2, 0, FilterMode.Bilinear, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            withGround.Blit(BuiltinRenderTextureType.CameraTarget, pictureId);
            withGround.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
            withGround.DrawMesh(quad, Matrix4x4.identity, layerMaterial, 0, 0);
            withGround.DrawMesh(quad, Matrix4x4.identity, layerMaterial, 0, 1);
            withGround.ReleaseTemporaryRT(pictureId);
            var layerOnly = new CommandBuffer { name = "layer" };
            layerOnly.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
            layerOnly.DrawMesh(quad, Matrix4x4.identity, layerMaterial, 0, 0);

            var camObject = new GameObject("test camera");
            _cam = camObject.AddComponent<Camera>();
            _cam.renderingPath = RenderingPath.DeferredLighting;
            _cam.allowHDR = true;
            _cam.allowMSAA = false;
            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = new Color(0.2f, 0.3f, 0.5f, 1f);
            _cam.fieldOfView = 40f;
            _cam.nearClipPlane = 1f;
            _cam.farClipPlane = 4000f;
            Camera.onPreCull += SwapAtPreCull;
            var target = new RenderTexture(W, H, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            var small = new RenderTexture(W / 2, H / 2, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            var large = new RenderTexture(W * 2, H * 2, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            _cam.targetTexture = target;

            // Toward the sun's azimuth, low, the ground's mirror point of the sun in view (the points the
            // camera looks down on at about 10-25 degrees), and across.
            Vector3 towardEye = new Vector3(-60f, 18f, -190f);
            var views = new[]
            {
                new { Name = "toward-sun", Camera = towardEye, Target = towardEye + new Vector3(toSun.x, 0f, toSun.z) * 100f + Vector3.down * 25f },
                new { Name = "across", Camera = new Vector3(70f, 60f, -100f), Target = new Vector3(-10f, 0f, -40f) },
            };
            var points = new[]
            {
                new Pt("ground-a", new Vector3(-40f, 0f, -120f), Vector3.up),
                new Pt("ground-b", new Vector3(-20f, 0f, -100f), Vector3.up),
                new Pt("ground-c", new Vector3(10f, 0f, -90f), Vector3.up),
                new Pt("ground-shadow", new Vector3(-12f, 0f, -24f), Vector3.up),
                new Pt("green", new Vector3(30f, 0.05f, -110f), Vector3.up),
                new Pt("tree", new Vector3(-2f, 0.05f, -118f), Vector3.up),
                new Pt("tree-game", new Vector3(-2f, 0.05f, -134f), Vector3.up),
                new Pt("box-face", new Vector3(0f, 20f, -5f), Vector3.back),
                new Pt("box-east", new Vector3(5f, 22f, -1f), Vector3.right),
            };

            foreach (var view in views)
            {
                camObject.transform.position = view.Camera;
                camObject.transform.LookAt(view.Target);
                o.AppendLine("view " + view.Name + " " + V3(view.Camera));

                Color[] before = Draw(target, null, noMask, copyMask, sun, null, points);
                Shader.SetGlobalFloat("_RLMatDebug", 1f);
                Color[] masks = Draw(target, layerOnly, noMask, copyMask, sun, null, points);
                Shader.SetGlobalFloat("_RLMatDebug", 0f);
                Color[] after = Draw(target, withGround, noMask, copyMask, sun, null, points);
                Color[] again = Draw(target, withGround, noMask, copyMask, sun, null, points);
                // Pass 0 alone at strength 1, roughness 1, no sky (black cube, zero albedo table): it adds the sun's
                // highlight only, which a tree keeps its share of.
                Shader.SetGlobalVector("_RLMat", new Vector4(1f, 1f, 6f, 1f));
                Color[] layerLit = Draw(target, layerOnly, noMask, copyMask, sun, null, points);
                Shader.SetGlobalVector("_RLMat", new Vector4(1f, 0f, 6f, 1f));
                Shader.SetGlobalFloat("_RLMatDebug", 1f);
                Color[] masksSmall = Draw(target, layerOnly, noMask, copyMask, sun, small, points);
                Color[] masksLarge = Draw(target, layerOnly, noMask, copyMask, sun, large, points);
                Shader.SetGlobalFloat("_RLMatDebug", 0f);
                Color[] beforeSmall = Draw(target, null, noMask, copyMask, sun, small, points);
                Color[] afterSmall = Draw(target, withGround, noMask, copyMask, sun, small, points);
                Color[] beforeLarge = Draw(target, null, noMask, copyMask, sun, large, points);
                Color[] afterLarge = Draw(target, withGround, noMask, copyMask, sun, large, points);
                Color[] afterBack = Draw(target, withGround, noMask, copyMask, sun, null, points);
                for (int k = 0; k < points.Length; k++)
                {
                    var pt = points[k];
                    Vector3 toPoint = pt.At - view.Camera;
                    RaycastHit hit;
                    bool seen = _cam.WorldToViewportPoint(pt.At).z > 0f && InFrame(_cam.WorldToViewportPoint(pt.At)) &&
                                Physics.Raycast(view.Camera, toPoint.normalized, out hit, toPoint.magnitude + 1f) && (hit.point - pt.At).magnitude < 0.5f;
                    o.AppendLine("point " + view.Name + " " + pt.Name + " seen " + (seen ? 1 : 0) + " at " + V3(pt.At) + " n " + V3(pt.Normal) +
                                 " | before " + C(before[k]) + " | after " + C(after[k]) + " | again " + C(again[k]) + " | mask " + S(masks[k].r) +
                                 " | small " + C(afterSmall[k] - beforeSmall[k]) + " mask " + S(masksSmall[k].r) + " | large " + C(afterLarge[k] - beforeLarge[k]) + " mask " + S(masksLarge[k].r) + " | back " + C(afterBack[k]) +
                                 " | layer " + C(layerLit[k] - before[k]));
                }
                o.AppendLine("sky " + view.Name + " | before " + C(before[points.Length]) + " | after " + C(after[points.Length]));
            }

            // The sun's cookie (2026-12-09: Volumetric Weather's cloud shadows ARE the sun's cookie; the layer's glints now
            // read it, MaterialLayer.SetCookie). A ramp cookie on the sun, the light moved off the origin: at each point the
            // share of the sun Unity's own lighting pass let through ((with cookie - ambient) / (without - ambient), the
            // sun switched off for the ambient) against the share of the ground glint left ((after - before) with the
            // cookie over the same without). The matrix below is MaterialLayer.SetCookie's: keep the two copies equal.
            {
                camObject.transform.position = views[0].Camera;
                camObject.transform.LookAt(views[0].Target);
                var cookie = new Texture2D(64, 64, TextureFormat.RGBA32, false, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
                var ramp = new Color[64 * 64];
                for (int y = 0; y < 64; y++)
                    for (int x = 0; x < 64; x++)
                        ramp[y * 64 + x] = new Color(1f, 1f, 1f, 0.15f + 0.4f * x / 63f + 0.4f * y / 63f);
                cookie.SetPixels(ramp);
                cookie.Apply(false);
                const float cookieSize = 300f;
                Vector3 oldSunAt = sunObject.transform.position;

                Color[] plainBefore = Draw(target, null, noMask, copyMask, sun, null, points);
                Color[] plainAfter = Draw(target, withGround, noMask, copyMask, sun, null, points);
                sun.enabled = false;
                Color[] ambient = Draw(target, null, noMask, copyMask, sun, null, points);
                sun.enabled = true;
                sunObject.transform.position = new Vector3(37f, 12f, -55f);
                sun.cookie = cookie;
                sun.cookieSize = cookieSize;
                Matrix4x4 toUv = Matrix4x4.TRS(new Vector3(0.5f, 0.5f, 0f), Quaternion.identity, new Vector3(1f / cookieSize, 1f / cookieSize, 1f)) *
                                 sun.transform.worldToLocalMatrix;
                Shader.SetGlobalTexture("_RLMatCookie", cookie);
                Shader.SetGlobalMatrix("_RLMatCookieMatrix", toUv);
                Shader.SetGlobalFloat("_RLMatCookieOn", 1f);
                Color[] cookieBefore = Draw(target, null, noMask, copyMask, sun, null, points);
                Color[] cookieAfter = Draw(target, withGround, noMask, copyMask, sun, null, points);
                Shader.SetGlobalFloat("_RLMatCookieOn", 0f);
                Shader.SetGlobalTexture("_RLMatCookie", Texture2D.whiteTexture);
                Color[] offAfter = Draw(target, withGround, noMask, copyMask, sun, null, points);
                Color[] offBefore = Draw(target, null, noMask, copyMask, sun, null, points);
                sun.cookie = null;
                sunObject.transform.position = oldSunAt;
                for (int k = 0; k < points.Length; k++)
                {
                    Vector3 uv = toUv.MultiplyPoint3x4(points[k].At);
                    float lit = plainBefore[k].g - ambient[k].g;
                    float unity = lit > 1e-4f ? (cookieBefore[k].g - ambient[k].g) / lit : -1f;
                    float glint = plainAfter[k].g - plainBefore[k].g;
                    float ours = glint > 1e-4f ? (cookieAfter[k].g - cookieBefore[k].g) / glint : -1f;
                    float off = glint > 1e-4f ? (offAfter[k].g - offBefore[k].g) / glint : -1f;
                    o.AppendLine("cookie " + points[k].Name + " | uv " + S(uv.x) + " " + S(uv.y) + " | sun lit " + S(lit) + " glint " + S(glint) +
                                 " | unity " + S(unity) + " | ours " + S(ours) + " | off " + S(off));
                }
                UnityEngine.Object.DestroyImmediate(cookie);
            }

            // The glints' spread, in the lighting pass: the light buffer's alpha copied before the final pass,
            // no probe (_RLAmb 0: the pass divides by its own light alone), the glints at strength 1.
            {
                var amb = new Vector4[9];
                Shader.SetGlobalVectorArray("_RLAmb", amb);
                Shader.SetGlobalFloat("_RLNormalSnap", 1f);
                var lightCopy = new RenderTexture(W, H, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
                var keep = new CommandBuffer { name = "light copy" };
                keep.Blit(BuiltinRenderTextureType.PrepassLight, lightCopy);
                var read = new Texture2D(W, H, TextureFormat.RGBAFloat, false, true);
                camObject.transform.position = views[1].Camera;
                camObject.transform.LookAt(views[1].Target);
                foreach (float spread in new[] { 0f, 1f })
                {
                    Shader.SetGlobalVector("_RLShine", new Vector4(2f, 0.25f, spread, 1f));
                    _cam.AddCommandBuffer(CameraEvent.BeforeFinalPass, keep);
                    _cam.Render();
                    _cam.RemoveCommandBuffer(CameraEvent.BeforeFinalPass, keep);
                    RenderTexture.active = lightCopy;
                    read.ReadPixels(new Rect(0, 0, W, H), 0, 0, false);
                    RenderTexture.active = null;
                    foreach (var pt in points)
                    {
                        Vector3 vp = _cam.WorldToViewportPoint(pt.At);
                        Color c = read.GetPixel(Mathf.Clamp((int)(vp.x * W), 0, W - 1), Mathf.Clamp((int)(vp.y * H), 0, H - 1));
                        o.AppendLine("shine " + S(spread) + " " + pt.Name + " eye " + V3(views[1].Camera) + " at " + V3(pt.At) + " n " + V3(pt.Normal) + " | light " + C(c) + " " + S(c.a));
                    }
                }
                Shader.SetGlobalVector("_RLShine", Vector4.zero);

                // The back-scatter lobe (2026-12-03) DOWN-SUN: the camera on the sun's side, looking along the sun's own
                // direction at "down-centre" (v = l there exactly), the row's points at the same distance from the camera,
                // across the sun's azimuth (v at the same elevation, another azimuth: the lobe's peak is over the azimuth,
                // not the elevation), two along it, the box's sunlit faces. Everything that sees the lobe, with it off and on:
                // the ground glint (pass 1), the layer's sun highlight (pass 0 alone at strength 1, roughness 1, no sky), a
                // smaller and a larger target swapped at onPreCull, twice in a row and back at the plain size, the light
                // buffer's alpha. All after the cases above, which ran with it at 0 (their lines are the run before it).
                Vector4 back = new Vector4(0.04f, 0.25f, 0f, 0f);
                Vector3 centre = new Vector3(60f, 0f, 80f);
                Vector3 alongSun = new Vector3(toSun.x, 0f, toSun.z).normalized;
                Vector3 acrossSun = Vector3.Cross(Vector3.up, alongSun).normalized;
                Vector3 downEye = centre + toSun * 150f;
                float reach = (downEye - centre).magnitude;
                var downPoints = new System.Collections.Generic.List<Pt> { new Pt("down-centre", centre, Vector3.up) };
                foreach (float deg in new[] { -16f, -8f, 8f, 16f })
                {
                    // On the ground, as far from the eye as the centre: v keeps its elevation, its azimuth turns by about deg.
                    Vector3 foot = new Vector3(downEye.x, 0f, downEye.z);
                    float flat = new Vector2(centre.x - foot.x, centre.z - foot.z).magnitude;
                    Vector3 way = Quaternion.AngleAxis(deg, Vector3.up) * (-alongSun);
                    downPoints.Add(new Pt("down-row" + (deg < 0 ? "m" : "p") + Mathf.Abs(deg).ToString("F0"), foot + way * flat, Vector3.up));
                }
                downPoints.Add(new Pt("down-far", centre - alongSun * 40f, Vector3.up));
                downPoints.Add(new Pt("down-near", centre + alongSun * 30f, Vector3.up));
                downPoints.Add(new Pt("box-sun", new Vector3(0f, 20f, 5f), Vector3.forward));
                downPoints.Add(new Pt("box-east", new Vector3(5f, 22f, -1f), Vector3.right));
                Pt[] down = downPoints.ToArray();
                camObject.transform.position = downEye;
                camObject.transform.LookAt(centre);
                // Each point moved onto the surface under the centre of the pixel the reads take (Draw's), so the CPU's v is
                // the pixel's own: the lobe turns fast across the sun's azimuth (half its value 8 degrees off), and half a
                // pixel's offset alone moved it by a percent.
                _cam.targetTexture = target;
                for (int k = 0; k < down.Length; k++)
                {
                    Vector3 vp = _cam.WorldToViewportPoint(down[k].At);
                    float px = (Mathf.Clamp((int)(vp.x * W), 0, W - 1) + 0.5f) / W, py = (Mathf.Clamp((int)(vp.y * H), 0, H - 1) + 0.5f) / H;
                    RaycastHit onPixel;
                    if (Physics.Raycast(_cam.ViewportPointToRay(new Vector3(px, py, 0f)), out onPixel, 4000f) && (onPixel.point - down[k].At).magnitude < 3f)
                        down[k] = new Pt(down[k].Name, onPixel.point, down[k].Normal);
                }
                o.AppendLine("down eye " + V3(downEye) + " reach " + S(reach) + " | back " + V4(back));
                Shader.SetGlobalVector("_RLGlintBack", Vector4.zero);
                Color[] dBefore = Draw(target, null, noMask, copyMask, sun, null, down);
                Shader.SetGlobalFloat("_RLMatDebug", 1f);
                Color[] dMasks = Draw(target, layerOnly, noMask, copyMask, sun, null, down);
                Shader.SetGlobalFloat("_RLMatDebug", 0f);
                Color[] dAfterOff = Draw(target, withGround, noMask, copyMask, sun, null, down);
                Shader.SetGlobalVector("_RLMat", new Vector4(1f, 1f, 6f, 1f));
                Color[] dLayerOff = Draw(target, layerOnly, noMask, copyMask, sun, null, down);
                Shader.SetGlobalVector("_RLGlintBack", back);
                Color[] dLayerOn = Draw(target, layerOnly, noMask, copyMask, sun, null, down);
                Shader.SetGlobalVector("_RLMat", new Vector4(1f, 0f, 6f, 1f));
                Color[] dAfterOn = Draw(target, withGround, noMask, copyMask, sun, null, down);
                Color[] dAgain = Draw(target, withGround, noMask, copyMask, sun, null, down);
                Shader.SetGlobalFloat("_RLMatDebug", 1f);
                Color[] dMasksSmall = Draw(target, layerOnly, noMask, copyMask, sun, small, down);
                Color[] dMasksLarge = Draw(target, layerOnly, noMask, copyMask, sun, large, down);
                Shader.SetGlobalFloat("_RLMatDebug", 0f);
                Color[] dBeforeSmall = Draw(target, null, noMask, copyMask, sun, small, down);
                Color[] dAfterSmall = Draw(target, withGround, noMask, copyMask, sun, small, down);
                Color[] dBeforeLarge = Draw(target, null, noMask, copyMask, sun, large, down);
                Color[] dAfterLarge = Draw(target, withGround, noMask, copyMask, sun, large, down);
                Color[] dReturn = Draw(target, withGround, noMask, copyMask, sun, null, down);
                Shader.SetGlobalVector("_RLGlintBack", Vector4.zero);
                for (int k = 0; k < down.Length; k++)
                {
                    var pt = down[k];
                    Vector3 toPoint = pt.At - downEye;
                    RaycastHit hit;
                    bool seen = _cam.WorldToViewportPoint(pt.At).z > 0f && InFrame(_cam.WorldToViewportPoint(pt.At)) &&
                                Physics.Raycast(downEye, toPoint.normalized, out hit, toPoint.magnitude + 1f) && (hit.point - pt.At).magnitude < 0.5f;
                    o.AppendLine("down " + pt.Name + " seen " + (seen ? 1 : 0) + " at " + V3(pt.At) + " n " + V3(pt.Normal) +
                                 " | before " + C(dBefore[k]) + " | off " + C(dAfterOff[k]) + " | on " + C(dAfterOn[k]) + " | again " + C(dAgain[k]) +
                                 " | return " + C(dReturn[k]) + " | mask " + S(dMasks[k].r) + " | layeroff " + C(dLayerOff[k]) + " | layeron " + C(dLayerOn[k]) +
                                 " | small " + C(dAfterSmall[k] - dBeforeSmall[k]) + " mask " + S(dMasksSmall[k].r) +
                                 " | large " + C(dAfterLarge[k] - dBeforeLarge[k]) + " mask " + S(dMasksLarge[k].r));
                }

                // The light buffer's alpha down-sun, the glints at strength 1 and roughness 0.5, spread 0 and the mod's 0.5,
                // the back lobe off and on.
                foreach (float spread in new[] { 0f, 0.5f })
                {
                    foreach (bool on in new[] { false, true })
                    {
                        Shader.SetGlobalVector("_RLShine", new Vector4(2f, 0.25f, spread, 1f));
                        Shader.SetGlobalVector("_RLGlintBack", on ? back : Vector4.zero);
                        _cam.AddCommandBuffer(CameraEvent.BeforeFinalPass, keep);
                        _cam.Render();
                        _cam.RemoveCommandBuffer(CameraEvent.BeforeFinalPass, keep);
                        RenderTexture.active = lightCopy;
                        read.ReadPixels(new Rect(0, 0, W, H), 0, 0, false);
                        RenderTexture.active = null;
                        foreach (var pt in down)
                        {
                            Vector3 vp = _cam.WorldToViewportPoint(pt.At);
                            Color c = read.GetPixel(Mathf.Clamp((int)(vp.x * W), 0, W - 1), Mathf.Clamp((int)(vp.y * H), 0, H - 1));
                            o.AppendLine("downshine " + S(spread) + " " + (on ? 1 : 0) + " " + pt.Name + " eye " + V3(downEye) + " at " + V3(pt.At) + " n " + V3(pt.Normal) +
                                         " | light " + C(c) + " " + S(c.a));
                        }
                    }
                }
                Shader.SetGlobalVector("_RLShine", Vector4.zero);
                Shader.SetGlobalVector("_RLGlintBack", Vector4.zero);

                keep.Release();
                lightCopy.Release();
                UnityEngine.Object.DestroyImmediate(read);
            }

            Camera.onPreCull -= SwapAtPreCull;
            withGround.Release();
            layerOnly.Release();
            UnityEngine.Object.DestroyImmediate(ground);
            UnityEngine.Object.DestroyImmediate(patch);
            UnityEngine.Object.DestroyImmediate(box);
            UnityEngine.Object.DestroyImmediate(tree);
            UnityEngine.Object.DestroyImmediate(gameTree);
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
            QualitySettings.shadowDistance = oldDistance;
            QualitySettings.shadowCascades = oldCascades;
            for (int k = 0; k < passTypes.Length; k++)
            {
                GraphicsSettings.SetCustomShader(passTypes[k], oldShaders[k]);
                GraphicsSettings.SetShaderMode(passTypes[k], oldModes[k]);
            }
        }

        File.WriteAllText(Path.Combine(dir, "ground-glint-test-output.txt"), o.ToString());
    }

    private static void SwapAtPreCull(Camera c)
    {
        if (c == _cam && _swap != null)
            c.targetTexture = _swap;
    }

    private static bool InFrame(Vector3 vp)
    {
        return vp.x > 0.01f && vp.x < 0.99f && vp.y > 0.01f && vp.y < 0.99f;
    }

    // One render (the layer's buffer if any; the target swapped at onPreCull for another size if given,
    // put back after), each point's pixel and the sky's (top centre) read at the same viewport place.
    private static Color[] Draw(RenderTexture target, CommandBuffer layer, CommandBuffer noMask, CommandBuffer copyMask, Light sun, RenderTexture swap, Pt[] points)
    {
        _cam.targetTexture = target;
        _cam.AddCommandBuffer(CameraEvent.BeforeLighting, noMask);
        sun.AddCommandBuffer(LightEvent.AfterScreenspaceMask, copyMask);
        if (layer != null)
            _cam.AddCommandBuffer(CameraEvent.AfterFinalPass, layer);
        _swap = swap;
        _cam.Render();
        _swap = null;
        _cam.targetTexture = target;
        if (layer != null)
            _cam.RemoveCommandBuffer(CameraEvent.AfterFinalPass, layer);
        _cam.RemoveCommandBuffer(CameraEvent.BeforeLighting, noMask);
        sun.RemoveCommandBuffer(LightEvent.AfterScreenspaceMask, copyMask);

        RenderTexture drawn = swap ?? target;
        var read = new Texture2D(drawn.width, drawn.height, TextureFormat.RGBAFloat, false, true);
        RenderTexture.active = drawn;
        read.ReadPixels(new Rect(0, 0, drawn.width, drawn.height), 0, 0, false);
        RenderTexture.active = null;
        int count = points.Length;
        var at = new Color[count + 1];
        for (int k = 0; k < count; k++)
        {
            Vector3 vp = _cam.WorldToViewportPoint(points[k].At);
            at[k] = read.GetPixel(Mathf.Clamp((int)(vp.x * drawn.width), 0, drawn.width - 1), Mathf.Clamp((int)(vp.y * drawn.height), 0, drawn.height - 1));
        }
        at[count] = read.GetPixel(drawn.width / 2, drawn.height - 3);
        UnityEngine.Object.DestroyImmediate(read);
        return at;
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
        return S(c.r) + " " + S(c.g) + " " + S(c.b);
    }
}
