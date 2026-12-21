using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// The LUT shader (RealLight/SkyLut) in numbers, not pictures: a legacy-deferred HDR camera (its
/// depth texture on) sees a lit box straight ahead and the sky round it, and the shader runs as the
/// game's ColorCorrectionLut runs it -- an image effect, pass 1 (linear space), _Scale = (n - 1) / n,
/// _Offset = 1 / 2n, _ClutTex a 16^3 LUT. The LUT is a LINEAR function of its coordinates, (0.9 g +
/// 0.05, 0.8 b + 0.1, 0.7 r + 0.2), so trilinear filtering reproduces it exactly and
/// tools\test-lut-shader.ps1 can check every pixel against the game's formula (square root, the
/// LUT, squared back) on the CPU: the box always graded, the sky graded at bypass 0, untouched at 1,
/// half way at 0.5. Run as
///   Unity.exe -batchmode -quit -projectPath . -executeMethod SkyLutShaderTest.Run
/// Output: lut-test-output.txt.
/// </summary>
public static class SkyLutShaderTest
{
    public const int Size = 16;

    [ExecuteInEditMode]
    public class LutEffect : MonoBehaviour
    {
        public Material Material;

        private void OnRenderImage(RenderTexture source, RenderTexture destination)
        {
            Graphics.Blit(source, destination, Material, 1);
        }
    }

    public static void Run()
    {
        var output = new StringBuilder();
        string dir = Directory.GetCurrentDirectory();
        try
        {
            PlayerSettings.colorSpace = ColorSpace.Linear;

            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/RealLight/SkyLut.shader");
            output.AppendLine("shader " + (shader != null ? shader.name + " supported=" + shader.isSupported + " passes=" + new Material(shader).passCount : "MISSING"));

            // The LUT, as the game's Texture3D is set: clamped, filtered.
            TextureFormat format = SystemInfo.SupportsTextureFormat(TextureFormat.RGBAFloat) ? TextureFormat.RGBAFloat : TextureFormat.RGBAHalf;
            var lut = new Texture3D(Size, Size, Size, format, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var cells = new Color[Size * Size * Size];
            for (int b = 0; b < Size; b++)
            for (int g = 0; g < Size; g++)
            for (int r = 0; r < Size; r++)
            {
                float x = r / (Size - 1f), y = g / (Size - 1f), z = b / (Size - 1f);
                cells[r + g * Size + b * Size * Size] = new Color(0.9f * y + 0.05f, 0.8f * z + 0.1f, 0.7f * x + 0.2f, 1f);
            }

            lut.SetPixels(cells);
            lut.Apply();
            output.AppendLine("format " + format);

            var material = new Material(shader);
            material.SetFloat("_Scale", (Size - 1f) / Size);
            material.SetFloat("_Offset", 1f / (2f * Size));
            material.SetTexture("_ClutTex", lut);

            // The scene: a lit box straight ahead, the sky round it.
            RenderSettings.skybox = new Material(Shader.Find("Skybox/Procedural"));
            var lightObject = new GameObject("test sun");
            Light sun = lightObject.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.color = new Color(1f, 0.85f, 0.6f);
            lightObject.transform.rotation = Quaternion.LookRotation(new Vector3(0.3f, -0.6f, 1f).normalized);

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
            cameraObject.transform.position = Vector3.zero;
            cameraObject.transform.rotation = Quaternion.LookRotation(Vector3.forward);

            GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.GetComponent<Renderer>().sharedMaterial = new Material(Shader.Find("Legacy Shaders/Diffuse")) { color = new Color(0.6f, 0.45f, 0.3f) };
            box.transform.localScale = new Vector3(40f, 40f, 40f);
            box.transform.position = new Vector3(0f, 0f, 220f);

            // The box at the centre, the sky near the top.
            int boxPixel = 32 * 65 + 32, skyPixel = 60 * 65 + 32;
            Color[] plain = Grab(cam, target);
            output.AppendLine("input box " + S(plain[boxPixel]) + " sky " + S(plain[skyPixel]));

            LutEffect effect = cameraObject.AddComponent<LutEffect>();
            effect.Material = material;
            foreach (float bypass in new[] { 0f, 1f, 0.5f })
            {
                Shader.SetGlobalFloat("_RLSkyLutBypass", bypass);
                Color[] got = Grab(cam, target);
                output.AppendLine("bypass " + S(bypass) + " box " + S(got[boxPixel]) + " sky " + S(got[skyPixel]));
            }

            // The map's edge faded into the distance (SkyLut.SetEdgeFade): the camera moved to (10, -12,
            // -100), its corner rays as SkyLut.OnPreRender sets them (w: the camera's x, z and y), a "map"
            // 230 m across half its side with a 60 m fade -- the box's face (world z 200) lies 30 m in
            // from that edge, half faded: half graded; the sky (w 1) untouched; with no fade, graded.
            // At y = 0 a missing eye.y would pass. Here it would put the face 13 m above the sea.
            cam.transform.position = new Vector3(10f, -12f, -100f);
            Vector3 eye = cam.transform.position;
            float far = cam.farClipPlane;
            Vector3 r0 = cam.ViewportToWorldPoint(new Vector3(0f, 0f, far)) - eye;
            Vector3 r1 = cam.ViewportToWorldPoint(new Vector3(1f, 0f, far)) - eye;
            Shader.SetGlobalVector("_RLViewRay0", new Vector4(r0.x, r0.y, r0.z, eye.x));
            Shader.SetGlobalVector("_RLViewRay1", new Vector4(r1.x, r1.y, r1.z, eye.z));
            Vector3 r2 = cam.ViewportToWorldPoint(new Vector3(0f, 1f, far)) - eye;
            Shader.SetGlobalVector("_RLViewRay2", new Vector4(r2.x, r2.y, r2.z, eye.y));
            Shader.SetGlobalVector("_RLViewRay3", cam.ViewportToWorldPoint(new Vector3(1f, 1f, far)) - eye);
            effect.enabled = false;
            Color[] movedPlain = Grab(cam, target);
            effect.enabled = true;
            Shader.SetGlobalFloat("_RLSkyLutBypass", 1f);
            Shader.SetGlobalVector("_RLEdgeFade", new Vector4(230f, 60f, 0f, 0f));
            Color[] faded = Grab(cam, target);
            // ... and with the softer horizon over it (HorizonSoft.cginc; the row x 1000, so that 300 m away shows it).
            Shader.SetGlobalVector("_RLEdgeFade", new Vector4(230f, 60f, 1000f, eye.y - 1f));
            Color[] soft = Grab(cam, target);
            // Rise 20 m without another Refresh. The corner directions stay fixed. The centre
            // now sees the same flat face above the beach, with only the map-edge fade.
            cam.transform.position = eye + Vector3.up * 20f;
            Shader.SetGlobalVector("_RLViewRay2", new Vector4(r2.x, r2.y, r2.z, cam.transform.position.y));
            Color[] land = Grab(cam, target);
            cam.transform.position = eye;
            Shader.SetGlobalVector("_RLEdgeFade", Vector4.zero);
            Color[] unfaded = Grab(cam, target);
            output.AppendLine("edge plain " + S(movedPlain[boxPixel]) + " faded " + S(faded[boxPixel]) + " unfaded " + S(unfaded[boxPixel]) +
                              " skyplain " + S(movedPlain[skyPixel]) + " sky " + S(faded[skyPixel]) + " soft " + S(soft[boxPixel]) +
                              " softsky " + S(soft[skyPixel]) + " land " + S(land[boxPixel]));
            cam.transform.position = Vector3.zero;

            // A see-through layer (premultiplied over, alpha 0.6) over the box's upper-left corner and
            // the sky beside it, and the coverage buffers exactly as SkyLut.HoldCover makes them: the
            // layer over the sky takes the LUT by its coverage, over the box all of it, the bare sky
            // none, and the frame's alpha comes back as it was.
            GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            UnityEngine.Object.DestroyImmediate(quad.GetComponent<Collider>());
            var premul = new Material(Shader.Find("Hidden/RealLightTest/Premul"));
            premul.SetColor("_Colour", new Color(1f, 0.2f, 0.1f, 0.6f));
            quad.GetComponent<Renderer>().sharedMaterial = premul;
            quad.transform.position = new Vector3(-11.5f, 13.5f, 100f);
            quad.transform.localScale = new Vector3(27f, 23f, 1f);

            int onSky = 55 * 65 + 8, onBox = 40 * 65 + 28, bare = 55 * 65 + 56, mirror = 9 * 65 + 8;
            effect.enabled = false;
            Color[] layered = Grab(cam, target);
            output.AppendLine("layered sky " + S(layered[onSky]) + " box " + S(layered[onBox]) + " bare " + S(layered[bare]) + " mirror " + S(layered[mirror]) +
                              " alpha " + S(layered[onSky].a) + " " + S(layered[onBox].a) + " " + S(layered[bare].a));

            Shader cover = AssetDatabase.LoadAssetAtPath<Shader>("Assets/RealLight/SkyCover.shader");
            var coverMaterial = new Material(cover);
            var savedAlpha = new RenderTexture(65, 65, 0, RenderTextureFormat.RHalf, RenderTextureReadWrite.Linear);
            var coverTexture = new RenderTexture(65, 65, 0, RenderTextureFormat.R8, RenderTextureReadWrite.Linear);
            savedAlpha.Create();
            coverTexture.Create();
            var save = new CommandBuffer { name = "cover save (test)" };
            save.Blit(BuiltinRenderTextureType.CameraTarget, savedAlpha, coverMaterial, 0);
            save.Blit(savedAlpha, BuiltinRenderTextureType.CameraTarget, coverMaterial, 1);
            var read = new CommandBuffer { name = "cover read (test)" };
            read.Blit(BuiltinRenderTextureType.CameraTarget, coverTexture, coverMaterial, 0);
            read.Blit(savedAlpha, BuiltinRenderTextureType.CameraTarget, coverMaterial, 2);
            cam.AddCommandBuffer(CameraEvent.BeforeForwardAlpha, save);
            cam.AddCommandBuffer(CameraEvent.AfterForwardAlpha, read);
            Shader.SetGlobalTexture("_RLCover", coverTexture);

            // The buffers alone (no LUT): the picture and its alpha unchanged.
            Color[] untouched = Grab(cam, target);
            output.AppendLine("buffers sky " + S(untouched[onSky]) + " box " + S(untouched[onBox]) + " bare " + S(untouched[bare]) +
                              " alpha " + S(untouched[onSky].a) + " " + S(untouched[onBox].a) + " " + S(untouched[bare].a));

            effect.enabled = true;
            Shader.SetGlobalFloat("_RLSkyLutBypass", 1f);
            foreach (float on in new[] { 0f, 1f })
            {
                Shader.SetGlobalFloat("_RLCoverOn", on);
                Color[] got = Grab(cam, target);
                output.AppendLine("cover " + S(on) + " sky " + S(got[onSky]) + " box " + S(got[onBox]) + " bare " + S(got[bare]) + " mirror " + S(got[mirror]));
            }

            // Volumetric Weather's clouds under their base draw at 2520 (CloudVolume.EarlyQueue),
            // before the city's see-through objects: the coverage must find them there too.
            premul.renderQueue = 2520;
            Shader.SetGlobalFloat("_RLCoverOn", 1f);
            Color[] early = Grab(cam, target);
            output.AppendLine("early2520 sky " + S(early[onSky]) + " box " + S(early[onBox]) + " bare " + S(early[bare]) +
                              " alpha " + S(early[onSky].a));
            premul.renderQueue = -1;

            Shader.SetGlobalFloat("_RLCoverOn", 0f);
        }
        catch (Exception e)
        {
            output.AppendLine("EXCEPTION " + e);
        }

        File.WriteAllText(Path.Combine(dir, "lut-test-output.txt"), output.ToString());
    }

    private static Color[] Grab(Camera camera, RenderTexture target)
    {
        camera.Render();
        RenderTexture.active = target;
        var texture = new Texture2D(65, 65, TextureFormat.RGBAFloat, false, true);
        texture.ReadPixels(new Rect(0, 0, 65, 65), 0, 0);
        RenderTexture.active = null;
        return texture.GetPixels();
    }

    private static string S(float v)
    {
        return v.ToString("R", CultureInfo.InvariantCulture);
    }

    private static string S(Color c)
    {
        return S(c.r) + " " + S(c.g) + " " + S(c.b);
    }
}
