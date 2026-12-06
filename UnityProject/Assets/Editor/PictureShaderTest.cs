using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// The picture and air shaders (RealLight/Camera, RealLight/Air) against the mod's CPU models, in
/// numbers, not pictures (the author: no preview images). tools\test-picture-shader.ps1 writes
/// picture-test-input.txt -- the globals as the mod sets them, colours for the picture, distances
/// for the air -- and runs
///   Unity.exe -batchmode -quit -projectPath . -executeMethod PictureShaderTest.Run
/// which (1) blits each colour through the camera shader as the game's tonemapper would and reads
/// it back, (2) draws the air the way the mod does (an image effect after the camera's own, the
/// camera's rays set before its blit, on a legacy-deferred HDR camera with its depth texture on)
/// over a lit grey box at each distance straight ahead -- the centre pixel and one left of it,
/// before and after -- and over the ground seen from above, (3) checks a sky pixel is left alone by
/// the air, and (4) draws the picture in the camera: a sky pixel (the bypass at 1: the game's
/// tonemapper) and a box (the picture). Output: picture-test-output.txt.
/// </summary>
public static class PictureShaderTest
{
    public static void Run()
    {
        var output = new StringBuilder();
        string dir = Directory.GetCurrentDirectory();
        try
        {
            PlayerSettings.colorSpace = ColorSpace.Linear;

            var colours = new List<Color>();
            var distances = new List<float>();
            float height = 50f, slantHeight = 500f, slantPitch = 10f, shafts = 0f;
            Vector4 wash = Vector4.zero;
            foreach (string raw in File.ReadAllLines(Path.Combine(dir, "picture-test-input.txt")))
            {
                string[] p = raw.Split(' ');
                if (p.Length == 5 && p[0].StartsWith("_RL"))
                    Shader.SetGlobalVector(p[0], new Vector4(F(p[1]), F(p[2]), F(p[3]), F(p[4])));
                else if (p.Length == 2 && p[0].StartsWith("_RL"))
                    Shader.SetGlobalFloat(p[0], F(p[1]));
                else if (p.Length == 4 && p[0] == "colour")
                    colours.Add(new Color(F(p[1]), F(p[2]), F(p[3]), 1f));
                else if (p.Length == 2 && p[0] == "box")
                    distances.Add(F(p[1]));
                else if (p.Length == 2 && p[0] == "height")
                    height = F(p[1]);
                else if (p.Length == 3 && p[0] == "slant")
                {
                    slantHeight = F(p[1]);
                    slantPitch = F(p[2]);
                }
                else if (p.Length == 2 && p[0] == "shafts")
                    shafts = F(p[1]);
                else if (p.Length == 5 && p[0] == "wash")
                    wash = new Vector4(F(p[1]), F(p[2]), F(p[3]), F(p[4]));
            }

            // The sky's wash round a bright sun (2026-11-14): off for every check but the two that ask for it.
            Shader.SetGlobalVector("_RLSkyWash", Vector4.zero);

            // (1) The picture: one row of colours through the shader, as Graphics.Blit does in the game.
            Shader camera = AssetDatabase.LoadAssetAtPath<Shader>("Assets/RealLight/Camera.shader");
            output.AppendLine("shader " + (camera != null ? camera.name + " supported=" + camera.isSupported : "MISSING"));
            var input = new Texture2D(colours.Count, 1, TextureFormat.RGBAFloat, false, true) { filterMode = FilterMode.Point };
            input.SetPixels(colours.ToArray());
            input.Apply();
            var result = new RenderTexture(colours.Count, 1, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear) { filterMode = FilterMode.Point };
            Graphics.Blit(input, result, new Material(camera));
            Color[] got = Read(result, colours.Count, 1);
            for (int i = 0; i < colours.Count; i++)
            {
                output.AppendLine("colour " + S(colours[i].r) + " " + S(colours[i].g) + " " + S(colours[i].b) +
                                  " got " + S(got[i].r) + " " + S(got[i].g) + " " + S(got[i].b));
            }

            // (1b) Coloured lights (2026-11-03): the same row, every pixel an emitter (the share forced
            // to 1: _RLCamLights.w), the row at 100% -- Picture.ApplyWithLights(c, 1, 1) on the CPU.
            Vector4 lightsWas = Shader.GetGlobalVector("_RLCamLights");
            Shader.SetGlobalVector("_RLCamLights", new Vector4(1f, lightsWas.y, lightsWas.z, 1f));
            Graphics.Blit(input, result, new Material(camera));
            got = Read(result, colours.Count, 1);
            Shader.SetGlobalVector("_RLCamLights", lightsWas);
            for (int i = 0; i < colours.Count; i++)
            {
                output.AppendLine("light " + S(colours[i].r) + " " + S(colours[i].g) + " " + S(colours[i].b) +
                                  " got " + S(got[i].r) + " " + S(got[i].g) + " " + S(got[i].b));
            }

            // (2) The air, as the mod draws it.
            Shader air = AssetDatabase.LoadAssetAtPath<Shader>("Assets/RealLight/Air.shader");
            output.AppendLine("shader " + (air != null ? air.name + " supported=" + air.isSupported : "MISSING"));
            RenderSettings.skybox = new Material(Shader.Find("Skybox/Procedural"));

            var cameraObject = new GameObject("test camera");
            Camera cam = cameraObject.AddComponent<Camera>();
            cam.renderingPath = RenderingPath.DeferredLighting;
            cam.allowHDR = true;
            cam.clearFlags = CameraClearFlags.Skybox;
            cam.depthTextureMode = DepthTextureMode.Depth;
            cam.fieldOfView = 30f;
            cam.nearClipPlane = 5f;
            cam.farClipPlane = 40000f;
            var target = new RenderTexture(65, 65, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            cam.targetTexture = target;
            cameraObject.transform.position = new Vector3(0f, height, 0f);
            var airMaterial = new Material(air);

            // The boxes lit from behind the camera, so they have a colour of their own to fade.
            var lightObject = new GameObject("test sun");
            Light sun = lightObject.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 1f;
            sun.color = Color.white;
            sun.shadows = LightShadows.None;
            lightObject.transform.rotation = Quaternion.LookRotation(new Vector3(0.2f, -0.3f, 1f).normalized);

            // A sky pixel, before and after: the air must leave it alone.
            cameraObject.transform.rotation = Quaternion.LookRotation(new Vector3(0f, 0.3f, 1f).normalized);
            Color[] sky = BeforeAfter(cam, target, airMaterial, 32);
            output.AppendLine("sky before " + S(sky[0].r) + " " + S(sky[0].g) + " " + S(sky[0].b) +
                              " after " + S(sky[1].r) + " " + S(sky[1].g) + " " + S(sky[1].b));

            // A grey box straight ahead at each distance (a legacy-deferred shader: in the depth
            // texture): the centre pixel, and one a quarter of the way in from the left.
            Material grey = new Material(Shader.Find("Legacy Shaders/Diffuse")) { color = new Color(0.5f, 0.5f, 0.5f) };
            cameraObject.transform.rotation = Quaternion.LookRotation(Vector3.forward);
            foreach (float d in distances)
            {
                GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
                box.GetComponent<Renderer>().sharedMaterial = grey;
                float size = Mathf.Max(200f, d * 0.5f);
                box.transform.localScale = new Vector3(size, size, size);
                box.transform.position = new Vector3(0f, height, d + size * 0.5f);
                foreach (int x in new[] { 32, 16 })
                {
                    Color[] c = BeforeAfter(cam, target, airMaterial, x);
                    output.AppendLine("box " + S(d) + " " + x + " before " + S(c[0].r) + " " + S(c[0].g) + " " + S(c[0].b) +
                                      " after " + S(c[1].r) + " " + S(c[1].g) + " " + S(c[1].b));
                }

                // The farthest box again with the sky's wash on: the air's sky colour washed as the sky's is -- exposed
                // x8 (the camera's exposure, _RLExposure: 3 EV, no adaptation) so its brightest channel reaches the
                // display's ceiling, where the wash's gate opens.
                if (wash.x > 0f && d == distances[distances.Count - 1])
                {
                    Shader.SetGlobalVector("_RLSkyWash", wash);
                    Shader.SetGlobalVector("_RLExposure", new Vector4(3f, 0f, 1f, 0f));
                    Color[] c = BeforeAfter(cam, target, airMaterial, 32);
                    Shader.SetGlobalVector("_RLExposure", Vector4.zero);
                    Shader.SetGlobalVector("_RLSkyWash", Vector4.zero);
                    output.AppendLine("airwash " + S(d) + " 32 before " + S(c[0].r) + " " + S(c[0].g) + " " + S(c[0].b) +
                                      " after " + S(c[1].r) + " " + S(c[1].g) + " " + S(c[1].b));
                }

                UnityEngine.Object.DestroyImmediate(box);
            }

            // The ground seen from above, pitched down: the path slants through the thinning air.
            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
            ground.GetComponent<Renderer>().sharedMaterial = grey;
            ground.transform.localScale = new Vector3(40000f, 10f, 40000f);
            ground.transform.position = new Vector3(0f, -5f, 0f);
            cameraObject.transform.position = new Vector3(0f, slantHeight, 0f);
            cameraObject.transform.rotation = Quaternion.Euler(slantPitch, 0f, 0f);
            Color[] g = BeforeAfter(cam, target, airMaterial, 32);
            output.AppendLine("slant before " + S(g[0].r) + " " + S(g[0].g) + " " + S(g[0].b) +
                              " after " + S(g[1].r) + " " + S(g[1].g) + " " + S(g[1].b));
            UnityEngine.Object.DestroyImmediate(ground);

            // (5) The light shafts (step 11d): the box straight ahead at 2 km, the city's sun's shadow
            // heights a map of 64 x 62.5 m texels from z -1000 (ShaftMap): the whole ray in shadow, none
            // of it, and its first 1000 m (the texels whose centres lie there).
            if (shafts > 0f)
            {
                GameObject shaftBox = GameObject.CreatePrimitive(PrimitiveType.Cube);
                shaftBox.GetComponent<Renderer>().sharedMaterial = grey;
                shaftBox.transform.localScale = new Vector3(1000f, 1000f, 1000f);
                shaftBox.transform.position = new Vector3(0f, height, 2000f + 500f);
                cameraObject.transform.position = new Vector3(0f, height, 0f);
                cameraObject.transform.rotation = Quaternion.LookRotation(Vector3.forward);
                Shader.SetGlobalVector("_RLCityNearMap", new Vector4(-2000f, -1000f, 1f / 4000f, 62.5f));
                Shader.SetGlobalVector("_RLCityWholeMap", new Vector4(-2000f, -1000f, 1f / 4000f, 62.5f));
                Shader.SetGlobalFloat("_RLFrame", 0f);
                foreach (string band in new[] { "all", "none", "first" })
                {
                    Texture2D map = ShaftMap(band == "all" ? 1e9f : band == "first" ? 1000f : -1e9f);
                    Shader.SetGlobalTexture("_RLCityNearSun", map);
                    Shader.SetGlobalTexture("_RLCityWholeSun", map);
                    Shader.SetGlobalVector("_RLCity", new Vector4(1f, 0f, shafts, 0f));
                    Color[] c = BeforeAfter(cam, target, airMaterial, 32);
                    output.AppendLine("shaft " + band + " before " + S(c[0].r) + " " + S(c[0].g) + " " + S(c[0].b) +
                                      " after " + S(c[1].r) + " " + S(c[1].g) + " " + S(c[1].b));
                    UnityEngine.Object.DestroyImmediate(map);
                }

                Shader.SetGlobalVector("_RLCity", Vector4.zero);
                UnityEngine.Object.DestroyImmediate(shaftBox);
            }

            // (4) The picture in a camera, as the game's tonemapper's place draws it: with the sky's
            // bypass at 1 a sky pixel keeps the game's tonemapper, a box straight ahead takes the
            // picture (the depth texture tells them apart, as RealLight/SkyLut does).
            Shader.SetGlobalFloat("_RLSkyLutBypass", 1f);
            var pictureMaterial = new Material(camera);
            cameraObject.transform.position = new Vector3(0f, height, 0f);
            cameraObject.transform.rotation = Quaternion.LookRotation(new Vector3(0f, 0.3f, 1f).normalized);
            Color[] ps = BeforeAfter(cam, target, pictureMaterial, 32);
            output.AppendLine("picsky before " + S(ps[0].r) + " " + S(ps[0].g) + " " + S(ps[0].b) +
                              " after " + S(ps[1].r) + " " + S(ps[1].g) + " " + S(ps[1].b));
            if (wash.x > 0f)
            {
                // The sky with the wash, the skybox x8 so a channel shows at the ceiling (the wash's gate open), and at
                // x1 (the gate shut: 'picwashdim', the colour as unwashed).
                Shader.SetGlobalVector("_RLSkyWash", wash);
                Color[] pd = BeforeAfter(cam, target, pictureMaterial, 32);
                output.AppendLine("picwashdim before " + S(pd[0].r) + " " + S(pd[0].g) + " " + S(pd[0].b) +
                                  " after " + S(pd[1].r) + " " + S(pd[1].g) + " " + S(pd[1].b));
                float exposureWas = RenderSettings.skybox.GetFloat("_Exposure");
                RenderSettings.skybox.SetFloat("_Exposure", exposureWas * 8f);
                Color[] pw = BeforeAfter(cam, target, pictureMaterial, 32);
                RenderSettings.skybox.SetFloat("_Exposure", exposureWas);
                Shader.SetGlobalVector("_RLSkyWash", Vector4.zero);
                output.AppendLine("picwash before " + S(pw[0].r) + " " + S(pw[0].g) + " " + S(pw[0].b) +
                                  " after " + S(pw[1].r) + " " + S(pw[1].g) + " " + S(pw[1].b));
            }
            GameObject pictureBox = GameObject.CreatePrimitive(PrimitiveType.Cube);
            pictureBox.GetComponent<Renderer>().sharedMaterial = grey;
            pictureBox.transform.localScale = new Vector3(400f, 400f, 400f);
            pictureBox.transform.position = new Vector3(0f, height, 1200f);
            cameraObject.transform.rotation = Quaternion.LookRotation(Vector3.forward);
            Color[] pb = BeforeAfter(cam, target, pictureMaterial, 32);
            output.AppendLine("picbox before " + S(pb[0].r) + " " + S(pb[0].g) + " " + S(pb[0].b) +
                              " after " + S(pb[1].r) + " " + S(pb[1].g) + " " + S(pb[1].b));
            UnityEngine.Object.DestroyImmediate(pictureBox);

            // (5) The sky wholly covered (clouds): the share _RLCoverPicture takes the picture, the
            // rest the sky's curve -- none (the twilight) as the sky, all (the day) as the city.
            var coverTexture = new Texture2D(1, 1, TextureFormat.RGBA32, false, true) { wrapMode = TextureWrapMode.Clamp };
            coverTexture.SetPixel(0, 0, Color.white);
            coverTexture.Apply();
            Shader.SetGlobalTexture("_RLCover", coverTexture);
            Shader.SetGlobalFloat("_RLCoverOn", 1f);
            cameraObject.transform.rotation = Quaternion.LookRotation(new Vector3(0f, 0.3f, 1f).normalized);
            foreach (float share in new[] { 0f, 1f })
            {
                Shader.SetGlobalFloat("_RLCoverPicture", share);
                Color[] pc = BeforeAfter(cam, target, pictureMaterial, 32);
                output.AppendLine("piccover" + share.ToString("F0") + " before " + S(pc[0].r) + " " + S(pc[0].g) + " " + S(pc[0].b) +
                                  " after " + S(pc[1].r) + " " + S(pc[1].g) + " " + S(pc[1].b));
            }

            Shader.SetGlobalFloat("_RLCoverPicture", 0f);
            Shader.SetGlobalFloat("_RLCoverOn", 0f);
            UnityEngine.Object.DestroyImmediate(coverTexture);
            Shader.SetGlobalFloat("_RLSkyLutBypass", 0f);
        }
        catch (Exception e)
        {
            output.AppendLine("EXCEPTION " + e);
        }

        File.WriteAllText(Path.Combine(dir, "picture-test-output.txt"), output.ToString());
    }

    /// <summary>
    /// The pixel (x, the middle row) without the air, then with it as AirOverlay adds it. Both
    /// through an image effect (a plain copy before), so both pass the camera's half-float buffer.
    /// </summary>
    private static Color[] BeforeAfter(Camera camera, RenderTexture target, Material air, int x)
    {
        AirTestEffect effect = camera.gameObject.AddComponent<AirTestEffect>();
        camera.Render();
        Color before = Read(target, 65, 65)[32 * 65 + x];
        effect.Material = air;
        camera.Render();
        Color after = Read(target, 65, 65)[32 * 65 + x];
        UnityEngine.Object.DestroyImmediate(effect);
        return new[] { before, after };
    }

    /// <summary>The sun's shadow heights: 10000 m (in shadow) on the texels whose centre lies before z, -10000 m (lit) past it; 64 x 62.5 m from (-2000, -1000).</summary>
    private static Texture2D ShaftMap(float z)
    {
        var map = new Texture2D(64, 64, TextureFormat.RFloat, false, true) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
        var pixels = new Color[64 * 64];
        for (int j = 0; j < 64; j++)
        for (int i = 0; i < 64; i++)
            pixels[j * 64 + i] = new Color(-1000f + (j + 0.5f) * 62.5f < z ? 10000f : -10000f, 0f, 0f, 0f);
        map.SetPixels(pixels);
        map.Apply(false);
        return map;
    }

    private static Color[] Read(RenderTexture rt, int w, int h)
    {
        RenderTexture.active = rt;
        var texture = new Texture2D(w, h, TextureFormat.RGBAFloat, false, true);
        texture.ReadPixels(new Rect(0, 0, w, h), 0, 0);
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
}

/// <summary>
/// AirOverlay's AirEffect for the editor (where image effects need ExecuteInEditMode): the camera's
/// rays onto the material as AirOverlay.SetCamera puts them (the tonemapper's are globals here).
/// </summary>
[ExecuteInEditMode]
public sealed class AirTestEffect : MonoBehaviour
{
    public Material Material;

    private void OnRenderImage(RenderTexture source, RenderTexture destination)
    {
        if (Material == null)
        {
            Graphics.Blit(source, destination);
            return;
        }

        Camera camera = GetComponent<Camera>();
        Matrix4x4 p = camera.projectionMatrix;
        Material.SetVector("_RLAirRay", new Vector4(1f / p.m00, 1f / p.m11, p.m02, p.m12));
        Material.SetMatrix("_RLAirToWorld", camera.cameraToWorldMatrix);
        Material.SetVector("_RLAirEye", camera.transform.position);

        // The light shafts as AirEffect draws them: half size, blurred both ways.
        Vector4 city = Shader.GetGlobalVector("_RLCity");
        RenderTexture a = null;
        if (city.x > 0.5f && city.z > 0f && Shader.GetGlobalVector("_RLCitySun").w > 0.5f)
        {
            int w = Mathf.Max(1, source.width / 2), h = Mathf.Max(1, source.height / 2);
            a = Temporary(w, h);
            RenderTexture b = Temporary(w, h);
            Graphics.Blit(source, a, Material, 1);
            Material.SetVector("_RLAirBlurDir", new Vector4(1f / w, 0f, 0f, 0f));
            Graphics.Blit(a, b, Material, 2);
            Material.SetVector("_RLAirBlurDir", new Vector4(0f, 1f / h, 0f, 0f));
            Graphics.Blit(b, a, Material, 2);
            RenderTexture.ReleaseTemporary(b);
            Material.SetVector("_RLAirShaftSize", new Vector4(w, h, 1f / w, 1f / h));
        }

        Material.SetTexture("_RLAirShaftTex", a);
        Material.SetVector("_RLAirShaft", new Vector4(a != null ? 1f : 0f, 0f, 0f, 0f));
        Graphics.Blit(source, destination, Material, 0);
        if (a != null)
        {
            Material.SetTexture("_RLAirShaftTex", null);
            RenderTexture.ReleaseTemporary(a);
        }
    }

    private static RenderTexture Temporary(int w, int h)
    {
        RenderTexture t = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.RGHalf, RenderTextureReadWrite.Linear);
        t.filterMode = FilterMode.Point;
        t.wrapMode = TextureWrapMode.Clamp;
        return t;
    }
}
