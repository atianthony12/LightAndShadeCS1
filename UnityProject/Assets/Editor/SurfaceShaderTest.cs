using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// The capture's surface picture (RealLight/Surface) against the scene itself: a legacy-deferred
/// camera 100 m up, looking down 10 degrees at a ground plane and a box turned 30 degrees; the
/// command buffer built as RealLight/Capture/SurfaceShot.cs builds it (quarter-size target, before
/// the opaque image effects, the camera's axes as globals); then every texel's normal and distance
/// against a physics ray cast through its centre (ViewportPointToRay: v up, as ReadPixels gives
/// rows). Texels next to a silhouette or a crease are skipped (their neighbours hit another face).
/// Run as
///   Unity.exe -batchmode -quit -projectPath . -executeMethod SurfaceShaderTest.Run
/// Output: surface-test-output.txt (tools\test-surface-shader.ps1 checks it).
/// </summary>
public static class SurfaceShaderTest
{
    public static void Run()
    {
        var output = new StringBuilder();
        string dir = Directory.GetCurrentDirectory();
        try
        {
            PlayerSettings.colorSpace = ColorSpace.Linear;
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/RealLight/Surface.shader");
            output.AppendLine("shader " + (shader != null ? shader.name + " supported=" + shader.isSupported + " passes=" + new Material(shader).passCount : "MISSING"));
            var material = new Material(shader);

            RenderSettings.skybox = new Material(Shader.Find("Skybox/Procedural"));
            var lightObject = new GameObject("test sun");
            Light sun = lightObject.AddComponent<Light>();
            sun.type = LightType.Directional;
            lightObject.transform.rotation = Quaternion.LookRotation(new Vector3(0.3f, -0.6f, 1f).normalized);

            var cameraObject = new GameObject("test camera");
            Camera cam = cameraObject.AddComponent<Camera>();
            cam.renderingPath = RenderingPath.DeferredLighting;
            cam.allowHDR = true;
            cam.clearFlags = CameraClearFlags.Skybox;
            cam.depthTextureMode = DepthTextureMode.Depth;
            cam.fieldOfView = 30f;
            cam.nearClipPlane = 1f;
            cam.farClipPlane = 20000f;
            var screen = new RenderTexture(256, 144, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            cam.targetTexture = screen;
            cameraObject.transform.position = new Vector3(0f, 100f, 0f);
            cameraObject.transform.rotation = Quaternion.Euler(10f, 0f, 0f);

            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.transform.localScale = new Vector3(100f, 1f, 100f);   // 1 km square
            ground.transform.position = new Vector3(0f, 0f, 450f);
            GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.transform.localScale = new Vector3(60f, 80f, 60f);
            box.transform.position = new Vector3(-20f, 40f, 400f);
            box.transform.rotation = Quaternion.Euler(0f, 30f, 0f);
            var diffuse = new Material(Shader.Find("Legacy Shaders/Diffuse"));
            ground.GetComponent<Renderer>().sharedMaterial = diffuse;
            box.GetComponent<Renderer>().sharedMaterial = diffuse;

            // As SurfaceShot.Take.
            int width = cam.pixelWidth / 4, height = cam.pixelHeight / 4;
            var target = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear) { filterMode = FilterMode.Point };
            target.Create();
            float tan = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
            var buffer = new CommandBuffer { name = "surface (test)" };
            buffer.SetGlobalVector("_RLSurfForward", cam.transform.forward);
            buffer.SetGlobalVector("_RLSurfRight", cam.transform.right * (tan * cam.aspect));
            buffer.SetGlobalVector("_RLSurfUp", cam.transform.up * tan);
            buffer.SetGlobalVector("_RLSurfTexel", new Vector4(1f / width, 1f / height, 0f, 0f));
            buffer.SetRenderTarget(target);
            buffer.ClearRenderTarget(false, true, Color.clear);
            buffer.DrawMesh(Cube(), Matrix4x4.identity, material, 0, 0);
            buffer.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
            cam.AddCommandBuffer(CameraEvent.BeforeImageEffectsOpaque, buffer);

            cam.Render();
            RenderTexture.active = target;
            var read = new Texture2D(width, height, TextureFormat.RGBA32, false, true);
            read.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
            read.Apply(false);
            RenderTexture.active = null;
            Color32[] px = read.GetPixels32();
            output.AppendLine("size " + width + " " + height);

            // The screen untouched by the buffer: the same frame without it.
            RenderTexture.active = screen;
            var withBuffer = new Texture2D(screen.width, screen.height, TextureFormat.RGBAHalf, false, true);
            withBuffer.ReadPixels(new Rect(0, 0, screen.width, screen.height), 0, 0, false);
            cam.RemoveCommandBuffer(CameraEvent.BeforeImageEffectsOpaque, buffer);
            cam.Render();
            RenderTexture.active = screen;
            var without = new Texture2D(screen.width, screen.height, TextureFormat.RGBAHalf, false, true);
            without.ReadPixels(new Rect(0, 0, screen.width, screen.height), 0, 0, false);
            RenderTexture.active = null;
            Color[] a = withBuffer.GetPixels(), b = without.GetPixels();
            double screenDiff = 0;
            for (int i = 0; i < a.Length; i++)
                screenDiff = Math.Max(screenDiff, Math.Abs(a[i].r - b[i].r) + Math.Abs(a[i].g - b[i].g) + Math.Abs(a[i].b - b[i].b));
            output.AppendLine("screen " + S(screenDiff));

            int checkedTexels = 0, skipped = 0, skyRight = 0, skyWrong = 0, hitAsSky = 0;
            double worstAngle = 0, worstDistance = 0, sumAngle = 0;
            string worstAt = "";
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                Color32 c = px[y * width + x];
                Vector3 n = new Vector3(c.r / 255f * 2f - 1f, c.g / 255f * 2f - 1f, c.b / 255f * 2f - 1f);
                bool sky = n.magnitude < 0.05f;
                Ray ray = cam.ViewportPointToRay(new Vector3((x + 0.5f) / width, (y + 0.5f) / height, 0f));
                RaycastHit hit;
                bool any = Physics.Raycast(ray, out hit, 20000f);

                // Skip a texel on a silhouette (a neighbour hits where it does not, or the other way):
                // the shader samples the full-size depth half a full-size pixel off the centre.
                bool silhouette = false;
                for (int k = 0; k < 4; k++)
                {
                    int dx = k == 0 ? 1 : k == 1 ? -1 : 0, dy = k == 2 ? 1 : k == 3 ? -1 : 0;
                    if (Physics.Raycast(cam.ViewportPointToRay(new Vector3((x + 0.5f + dx) / width, (y + 0.5f + dy) / height, 0f)), 20000f) != any)
                        silhouette = true;
                }
                if (silhouette)
                {
                    skipped++;
                    continue;
                }

                // A surface seen at under 10 degrees: half a full-size pixel moves the hit by more
                // than the 8-bit distance's step; its normal is still checked, its distance not.
                bool grazing = any && Mathf.Abs(Vector3.Dot(ray.direction, hit.normal)) < 0.17f;

                if (!any)
                {
                    if (sky) skyRight++; else skyWrong++;
                    continue;
                }
                if (sky)
                {
                    hitAsSky++;
                    continue;
                }

                // Skip a texel whose neighbours meet another face (or nothing).
                bool edge = false;
                for (int k = 0; k < 4 && !edge; k++)
                {
                    int dx = k == 0 ? 1 : k == 1 ? -1 : 0, dy = k == 2 ? 1 : k == 3 ? -1 : 0;
                    RaycastHit other;
                    if (!Physics.Raycast(cam.ViewportPointToRay(new Vector3((x + 0.5f + dx) / width, (y + 0.5f + dy) / height, 0f)), out other, 20000f) ||
                        Vector3.Angle(other.normal, hit.normal) > 1f)
                        edge = true;
                }
                if (edge)
                {
                    skipped++;
                    continue;
                }

                float angle = Vector3.Angle(n.normalized, hit.normal);
                double distance = Math.Pow(2.0, c.a / 255.0 * 15.0);
                double rel = Math.Abs(distance - hit.distance) / hit.distance;
                checkedTexels++;
                sumAngle += angle;
                if (angle > worstAngle) { worstAngle = angle; worstAt = x + "," + y + " normal " + V(n) + " want " + V(hit.normal); }
                if (!grazing)
                    worstDistance = Math.Max(worstDistance, rel);
            }

            output.AppendLine("texels checked " + checkedTexels + " skipped " + skipped + " sky " + skyRight + " skyWrong " + skyWrong + " hitAsSky " + hitAsSky);
            output.AppendLine("angle worst " + S(worstAngle) + " mean " + S(sumAngle / Math.Max(1, checkedTexels)) + " at " + worstAt);
            output.AppendLine("distance worst " + S(worstDistance));

            // Two named texels: the ground near the bottom, the box's middle.
            Probe(output, cam, px, width, height, width / 2, 2, "ground");
            Vector3 boxOnScreen = cam.WorldToViewportPoint(box.transform.position);
            Probe(output, cam, px, width, height, (int)(boxOnScreen.x * width), (int)(boxOnScreen.y * height), "box");
        }
        catch (Exception e)
        {
            output.AppendLine("EXCEPTION " + e);
        }

        File.WriteAllText(Path.Combine(dir, "surface-test-output.txt"), output.ToString());
    }

    private static void Probe(StringBuilder output, Camera cam, Color32[] px, int width, int height, int x, int y, string name)
    {
        Color32 c = px[y * width + x];
        Vector3 n = new Vector3(c.r / 255f * 2f - 1f, c.g / 255f * 2f - 1f, c.b / 255f * 2f - 1f);
        RaycastHit hit;
        Physics.Raycast(cam.ViewportPointToRay(new Vector3((x + 0.5f) / width, (y + 0.5f) / height, 0f)), out hit, 20000f);
        output.AppendLine("probe " + name + " got " + V(n) + " " + S(Math.Pow(2.0, c.a / 255.0 * 15.0)) + " want " + V(hit.normal) + " " + S(hit.distance));
    }

    // SkyOverlay.Cube's mesh, exactly.
    private static Mesh Cube()
    {
        var mesh = new Mesh();
        mesh.vertices = new[]
        {
            new Vector3(-1, -1, -1), new Vector3(1, -1, -1), new Vector3(1, 1, -1), new Vector3(-1, 1, -1),
            new Vector3(-1, -1, 1), new Vector3(1, -1, 1), new Vector3(1, 1, 1), new Vector3(-1, 1, 1),
        };
        mesh.triangles = new[]
        {
            0, 2, 1, 0, 3, 2, 4, 5, 6, 4, 6, 7, 0, 1, 5, 0, 5, 4, 3, 7, 6, 3, 6, 2, 0, 4, 7, 0, 7, 3, 1, 2, 6, 1, 6, 5,
        };
        mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e6f);
        return mesh;
    }

    private static string S(double v) { return v.ToString("F4", CultureInfo.InvariantCulture); }
    private static string V(Vector3 v) { return S(v.x) + " " + S(v.y) + " " + S(v.z); }
}
