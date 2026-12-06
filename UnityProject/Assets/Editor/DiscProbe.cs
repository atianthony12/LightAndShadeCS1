using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// The sun's disc as the game draws it (RealLight/Sky pass 1 from a command buffer at
/// BeforeImageEffects, legacy deferred, HDR, a skybox): does it reach the picture, through what
/// depth texture, and how does the clouds' cover dim it? Writes disc-probe-output.txt:
///   Unity.exe -batchmode -quit -projectPath . -executeMethod DiscProbe.Run
/// </summary>
public static class DiscProbe
{
    public static void Run()
    {
        var output = new StringBuilder();
        string dir = Directory.GetCurrentDirectory();
        try
        {
            PlayerSettings.colorSpace = ColorSpace.Linear;
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/RealLight/Sky.shader");
            output.AppendLine("shader " + (shader != null ? shader.name + " supported=" + shader.isSupported + " passes=" + new Material(shader).passCount : "MISSING"));
            var material = new Material(shader);

            Vector3 sun = new Vector3(0f, Mathf.Sin(30f * Mathf.Deg2Rad), Mathf.Cos(30f * Mathf.Deg2Rad));
            Shader.SetGlobalVector("_RLSunDir", new Vector4(sun.x, sun.y, sun.z, 1f));
            Shader.SetGlobalVector("_RLSkyParams", new Vector4(1f, Mathf.Cos(0.4f * Mathf.Deg2Rad), 1f, 0f));
            material.SetVector("_RLSunDisc", new Vector4(10f, 10f, 10f, Mathf.Cos(0.8f * Mathf.Deg2Rad)));
            material.SetVector("_RLDiscOver", new Vector4(1f, 0.05f, 0.3f, 0f));

            RenderSettings.skybox = new Material(Shader.Find("Skybox/Procedural"));

            var cameraObject = new GameObject("probe camera");
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.renderingPath = RenderingPath.DeferredLighting;
            camera.allowHDR = true;
            camera.clearFlags = CameraClearFlags.Skybox;
            camera.fieldOfView = 10f;
            camera.nearClipPlane = 1f;
            camera.farClipPlane = 20000f;
            var target = new RenderTexture(65, 65, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            camera.targetTexture = target;
            cameraObject.transform.position = new Vector3(0f, 50f, 0f);
            cameraObject.transform.rotation = Quaternion.LookRotation(sun);

            var cube = new Mesh();
            cube.vertices = new[]
            {
                new Vector3(-1, -1, -1), new Vector3(1, -1, -1), new Vector3(1, 1, -1), new Vector3(-1, 1, -1),
                new Vector3(-1, -1, 1), new Vector3(1, -1, 1), new Vector3(1, 1, 1), new Vector3(-1, 1, 1),
            };
            cube.triangles = new[] { 0, 2, 1, 0, 3, 2, 4, 5, 6, 4, 6, 7, 0, 1, 5, 0, 5, 4, 3, 7, 6, 3, 6, 2, 0, 4, 7, 0, 7, 3, 1, 2, 6, 1, 6, 5 };
            cube.bounds = new Bounds(Vector3.zero, Vector3.one * 1e6f);
            var disc = new CommandBuffer { name = "RealLight sun disc (probe)" };
            disc.DrawMesh(cube, Matrix4x4.identity, material, 0, 1);

            float baseline = Grab(camera, target);
            output.AppendLine("skybox alone: " + S(baseline));

            camera.AddCommandBuffer(CameraEvent.BeforeImageEffects, disc);
            foreach (DepthTextureMode mode in new[] { DepthTextureMode.None, DepthTextureMode.Depth })
            {
                camera.depthTextureMode = mode;
                Shader.SetGlobalFloat("_RLCoverOn", 0f);
                output.AppendLine("depth texture " + mode + ", no cover: disc adds " + S(Grab(camera, target) - baseline) + " (want 10)");
                foreach (float cover in new[] { 0f, 0.5f, 0.8f, 0.97f })
                {
                    var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false, true);
                    var px = new Color[16];
                    for (int i = 0; i < 16; i++)
                        px[i] = new Color(cover, cover, cover, cover);
                    tex.SetPixels(px);
                    tex.Apply();
                    Shader.SetGlobalTexture("_RLCover", tex);
                    Shader.SetGlobalFloat("_RLCoverOn", 1f);
                    float left = 1f - cover;
                    float t = Mathf.Clamp01((left - 0.05f) / 0.25f);
                    float want = 10f * left * t * t * (3f - 2f * t);
                    output.AppendLine("  cover " + S(cover) + ": disc adds " + S(Grab(camera, target) - baseline) + " (want " + S(want) + ")");
                }
            }

            // Something in front of the sun: the disc must not be drawn over it.
            GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.GetComponent<Renderer>().sharedMaterial = new Material(Shader.Find("Standard")) { color = Color.black };
            box.transform.position = cameraObject.transform.position + sun * 30f;
            box.transform.localScale = Vector3.one * 10f;
            Shader.SetGlobalFloat("_RLCoverOn", 0f);
            output.AppendLine("a box in front of the sun: " + S(Grab(camera, target)) + " (want ~0)");
            UnityEngine.Object.DestroyImmediate(box);
            camera.RemoveCommandBuffer(CameraEvent.BeforeImageEffects, disc);

            // Pass 3, the sun lifted on the finished picture: after an image effect, the sun above the
            // middle, a white box at the mirrored height (a depth read upside down would lift the box
            // and not the sun), then the box in front of the sun.
            camera.gameObject.AddComponent<DiscProbeEffect>();
            camera.depthTextureMode = DepthTextureMode.Depth;
            material.SetVector("_RLSunTop", new Vector4(0.5f, 0.5f, 0.5f, 0f));
            var top = new CommandBuffer { name = "RealLight sun on the picture (probe)" };
            top.DrawMesh(cube, Matrix4x4.identity, material, 0, 3);
            Vector3 right = Vector3.Cross(Vector3.up, sun).normalized;
            cameraObject.transform.rotation = Quaternion.AngleAxis(3f, right) * Quaternion.LookRotation(sun);
            Vector3 sunAt = camera.WorldToViewportPoint(cameraObject.transform.position + sun * 1000f);
            Vector3 mirror = new Vector3(sunAt.x, 1f - sunAt.y, 10f);
            Vector3 mirrorDir = (camera.ViewportToWorldPoint(mirror) - cameraObject.transform.position).normalized;
            GameObject white = GameObject.CreatePrimitive(PrimitiveType.Cube);
            // Standard (it writes the depth texture, as the game's surfaces do), black, glowing white.
            var glow = new Material(Shader.Find("Standard")) { color = Color.black };
            glow.EnableKeyword("_EMISSION");
            glow.SetColor("_EmissionColor", Color.white);
            white.GetComponent<Renderer>().sharedMaterial = glow;
            white.transform.position = cameraObject.transform.position + mirrorDir * 30f;
            white.transform.localScale = Vector3.one * 1.5f;
            output.AppendLine("the sun at " + S(sunAt.x) + ", " + S(sunAt.y) + "; a white box at " + S(mirror.x) + ", " + S(mirror.y));

            Color skyAt = GrabAt(camera, target, sunAt), boxAt = GrabAt(camera, target, mirror);
            camera.AddCommandBuffer(CameraEvent.AfterImageEffects, top);
            Color skyLifted = GrabAt(camera, target, sunAt), boxLifted = GrabAt(camera, target, mirror);
            output.AppendLine("pass 3: the sun's sky " + S(skyAt.g) + " -> " + S(skyLifted.g) + " (x" + S(skyLifted.g / skyAt.g) + ", want x1.5); " +
                              "the white box " + S(boxAt.g) + " -> " + S(boxLifted.g) + " (want unchanged)");
            white.transform.position = cameraObject.transform.position + sun * 30f;
            Color inFront = GrabAt(camera, target, sunAt);
            output.AppendLine("pass 3: the white box in front of the sun " + S(inFront.g) + " (want 1, unlifted)");
        }
        catch (Exception e)
        {
            output.AppendLine("EXCEPTION " + e);
        }

        File.WriteAllText(Path.Combine(dir, "disc-probe-output.txt"), output.ToString());
    }

    private static float Grab(Camera camera, RenderTexture target)
    {
        camera.Render();
        RenderTexture.active = target;
        var texture = new Texture2D(65, 65, TextureFormat.RGBAFloat, false, true);
        texture.ReadPixels(new Rect(0, 0, 65, 65), 0, 0);
        RenderTexture.active = null;
        return texture.GetPixel(32, 32).g;
    }

    private static Color GrabAt(Camera camera, RenderTexture target, Vector3 viewport)
    {
        camera.Render();
        RenderTexture.active = target;
        var texture = new Texture2D(65, 65, TextureFormat.RGBAFloat, false, true);
        texture.ReadPixels(new Rect(0, 0, 65, 65), 0, 0);
        RenderTexture.active = null;
        return texture.GetPixel(Mathf.Clamp((int)(viewport.x * 65f), 0, 64), Mathf.Clamp((int)(viewport.y * 65f), 0, 64));
    }

    private static string S(float v)
    {
        return v.ToString("0.####", CultureInfo.InvariantCulture);
    }
}

/// <summary>An image effect in the probe camera's chain (a plain copy), as the game's camera has several.</summary>
public class DiscProbeEffect : MonoBehaviour
{
    private void OnRenderImage(RenderTexture source, RenderTexture destination)
    {
        Graphics.Blit(source, destination);
    }
}
