using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Light and Shade's stars (RealLight/Stars, RealLight/Lighting/StarOverlay.cs) in Unity 5.6, in numbers: tools\test-stars-shader.ps1
/// writes stars-test-input.txt (the material's values as StarOverlay.Apply writes them, stars by direction) and runs
///   Unity.exe -batchmode -quit -projectPath . -executeMethod StarsShaderTest.Run
/// The passes drawn as the mod draws them (one command buffer at BeforeImageEffectsOpaque: the camera clears with a colour,
/// legacy deferred, HDR, linear), the camera turned onto each star, every pixel read back:
///   star   -- each star's centre pixel (its peak) and the sum over the frame (its light), plain;
///   dr     -- Dynamic Resolution's way: the target swapped at onPreCull for one smaller and one larger, put back after the
///             render; twice a frame; a size change between frames (the same star, read from the swapped target);
///   taa    -- the projection jittered by half a pixel both ways (the anti-aliasing's offset): the light kept;
///   box    -- a black box over the lower half: none of a star on it;
///   milky  -- the Milky Way pass alone toward the galactic centre and its pole, the moon set; with the moon up; with the
///             sky bright (the city at 100%).
/// Writes stars-test-output.txt.
/// </summary>
public static class StarsShaderTest
{
    private const int Size = 65;

    public static void Run()
    {
        var output = new StringBuilder();
        string dir = Directory.GetCurrentDirectory();
        try
        {
            PlayerSettings.colorSpace = ColorSpace.Linear;
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/RealLight/Stars.shader");
            var material = new Material(shader);
            output.AppendLine("shader " + (shader != null ? shader.name + " supported=" + shader.isSupported + " passes=" + material.passCount : "MISSING"));

            var stars = new List<float[]>();
            var milky = new List<Vector3>();
            Vector4 brightSky = Vector4.zero;
            foreach (string raw in File.ReadAllLines(Path.Combine(dir, "stars-test-input.txt")))
            {
                string[] p = raw.Split(' ');
                if (p.Length == 5 && p[0].StartsWith("_RL"))
                    material.SetVector(p[0], new Vector4(F(p[1]), F(p[2]), F(p[3]), F(p[4])));
                else if (p.Length == 9 && p[0] == "star")
                    stars.Add(new[] { F(p[1]), F(p[2]), F(p[3]), F(p[4]), F(p[5]), F(p[6]), F(p[7]), F(p[8]) });
                else if (p.Length == 4 && p[0] == "milky")
                    milky.Add(new Vector3(F(p[1]), F(p[2]), F(p[3])));
                else if (p.Length == 5 && p[0] == "brightsky")
                    brightSky = new Vector4(F(p[1]), F(p[2]), F(p[3]), F(p[4]));
            }

            Mesh cube = Cube();
            var cameraObject = new GameObject("stars camera");
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.renderingPath = RenderingPath.DeferredLighting;
            camera.allowHDR = true;
            camera.allowMSAA = false;
            camera.fieldOfView = 10f;
            camera.nearClipPlane = 1f;
            camera.farClipPlane = 40000f;
            camera.depthTextureMode = DepthTextureMode.Depth;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0f, 0f, 0f, 0f);
            var target = new RenderTexture(Size, Size, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            camera.targetTexture = target;
            cameraObject.transform.position = new Vector3(0f, 50f, 0f);

            // One star at a time (its own mesh, the mod's layout: StarOverlay.MeshOf), the Milky Way apart.
            var starBuffer = new CommandBuffer { name = "RealLight stars (test)" };
            var milkyBuffer = new CommandBuffer { name = "RealLight milky way (test)" };
            milkyBuffer.DrawMesh(cube, Matrix4x4.identity, material, 0, 0);
            camera.AddCommandBuffer(CameraEvent.BeforeImageEffectsOpaque, starBuffer);

            var small = new RenderTexture(33, 33, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            var large = new RenderTexture(129, 129, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            RenderTexture swap = null;
            Camera.CameraCallback pre = c => { if (c == camera && swap != null) c.targetTexture = swap; };
            Camera.CameraCallback post = c => { if (c == camera && swap != null) c.targetTexture = target; };
            Camera.onPreCull += pre;
            Camera.onPostRender += post;

            Vector4 ax = material.GetVector("_RLStarAxisX"), ay = material.GetVector("_RLStarAxisY"), az = material.GetVector("_RLStarAxisZ");
            int index = 0;
            foreach (float[] s in stars)
            {
                Mesh mesh = MeshOf(s);
                starBuffer.Clear();
                starBuffer.DrawMesh(mesh, Matrix4x4.identity, material, 0, 1);
                Vector3 world = ((Vector3)ax * s[0] + (Vector3)ay * s[1] + (Vector3)az * s[2]).normalized;
                Look(cameraObject, world);

                swap = null;
                Color[] plain = GrabAll(camera, target, Size, Size);
                swap = small;
                Color[] s1 = GrabAll(camera, small, 33, 33);
                Color[] s2 = GrabAll(camera, small, 33, 33);
                swap = large;
                Color[] l1 = GrabAll(camera, large, 129, 129);
                swap = small;
                Color[] s3 = GrabAll(camera, small, 33, 33);
                swap = null;

                // Half a pixel's jitter both ways (TemporalAA's offset), the light kept.
                Matrix4x4 m = camera.projectionMatrix;
                m[0, 2] += 1f / Size;
                m[1, 2] += 1f / Size;
                camera.projectionMatrix = m;
                Color[] jittered = GrabAll(camera, target, Size, Size);
                camera.ResetProjectionMatrix();

                output.AppendLine("star " + index + " peak " + S(Lum(plain[(Size / 2) * Size + Size / 2])) + " sum " + S(Sum(plain)) +
                                  " small " + S(Sum(s1)) + " twice " + S(Sum(s2)) + " large " + S(Sum(l1)) + " resized " + S(Sum(s3)) +
                                  " smallpeak " + S(Lum(s1[16 * 33 + 16])) + " largepeak " + S(Lum(l1[64 * 129 + 64])) +
                                  " jittered " + S(Sum(jittered)) + " rgb " + C(plain[(Size / 2) * Size + Size / 2]) + " target back " + (camera.targetTexture == target));
                UnityEngine.Object.DestroyImmediate(mesh);
                index++;
            }

            Camera.onPreCull -= pre;
            Camera.onPostRender -= post;

            // BOX: the first star with a black box over the lower half of the frame, the star at its top edge.
            if (stars.Count > 0)
            {
                Mesh mesh = MeshOf(stars[0]);
                starBuffer.Clear();
                starBuffer.DrawMesh(mesh, Matrix4x4.identity, material, 0, 1);
                Vector3 world = ((Vector3)ax * stars[0][0] + (Vector3)ay * stars[0][1] + (Vector3)az * stars[0][2]).normalized;
                Look(cameraObject, world);
                GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
                box.GetComponent<Renderer>().sharedMaterial = new Material(Shader.Find("Standard")) { color = Color.black };
                box.transform.rotation = cameraObject.transform.rotation;
                box.transform.position = cameraObject.transform.position + cameraObject.transform.forward * 400f - cameraObject.transform.up * 20f;
                box.transform.localScale = new Vector3(400f, 40f, 10f);
                Color[] all = GrabAll(camera, target, Size, Size);
                float onBox = 0f;
                for (int y = 0; y < Size / 2 - 2; y++)
                    for (int x = 0; x < Size; x++)
                        onBox = Mathf.Max(onBox, Lum(all[y * Size + x]));
                output.AppendLine("box most on it " + S(onBox) + " sum " + S(Sum(all)));
                UnityEngine.Object.DestroyImmediate(box);
                UnityEngine.Object.DestroyImmediate(mesh);
            }

            // MILKY: the Milky Way pass alone, wide.
            camera.RemoveCommandBuffer(CameraEvent.BeforeImageEffectsOpaque, starBuffer);
            camera.AddCommandBuffer(CameraEvent.BeforeImageEffectsOpaque, milkyBuffer);
            camera.fieldOfView = 30f;
            Vector4 sky = material.GetVector("_RLStarSky");
            Vector4 mask = material.GetVector("_RLStarMoonMask");
            foreach (Vector3 d in milky)
            {
                Look(cameraObject, d);
                // With the moon up (a gibbous one 40 deg up) the Milky Way is gone, as the law says: set, and up again.
                material.SetVector("_RLStarMoonMask", new Vector4(0f, mask.y, mask.z, mask.w));
                Color[] all = GrabAll(camera, target, Size, Size);
                material.SetVector("_RLStarMoonMask", mask);
                Color[] moonlit = GrabAll(camera, target, Size, Size);
                material.SetVector("_RLStarMoonMask", new Vector4(0f, mask.y, mask.z, mask.w));
                material.SetVector("_RLStarSky", brightSky);
                Color[] bright = GrabAll(camera, target, Size, Size);
                material.SetVector("_RLStarSky", sky);
                material.SetVector("_RLStarMoonMask", mask);
                output.AppendLine("milky " + V(d) + " mean " + S(Sum(all) / (Size * Size)) + " centre " + S(Lum(all[(Size / 2) * Size + Size / 2])) +
                                  " moonlit " + S(Sum(moonlit) / (Size * Size)) + " bright " + S(Sum(bright) / (Size * Size)) + " finite " + Finite(all));
            }
        }
        catch (Exception e)
        {
            output.AppendLine("EXCEPTION " + e);
        }

        File.WriteAllText(Path.Combine(dir, "stars-test-output.txt"), output.ToString());
    }

    /// <summary>StarOverlay.MeshOf for one star: x, y, z, magnitude, phase, r, b (and a spare).</summary>
    private static Mesh MeshOf(float[] s)
    {
        var dir = new Vector3(s[0], s[1], s[2]);
        var mesh = new Mesh();
        mesh.vertices = new[] { dir, dir, dir, dir };
        mesh.uv = new[] { new Vector2(-1f, -1f), new Vector2(1f, -1f), new Vector2(1f, 1f), new Vector2(-1f, 1f) };
        var star = new Vector2(s[3], s[4]);
        mesh.uv2 = new[] { star, star, star, star };
        var colour = new Vector2(s[5], s[6]);
        mesh.uv3 = new[] { colour, colour, colour, colour };
        mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
        mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e6f);
        return mesh;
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

    private static Color[] GrabAll(Camera camera, RenderTexture target, int width, int height)
    {
        camera.Render();
        RenderTexture.active = target;
        var texture = new Texture2D(width, height, TextureFormat.RGBAFloat, false, true);
        texture.ReadPixels(new Rect(0, 0, width, height), 0, 0);
        RenderTexture.active = null;
        Color[] all = texture.GetPixels();
        UnityEngine.Object.DestroyImmediate(texture);
        return all;
    }

    private static float Lum(Color c)
    {
        return 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;
    }

    private static float Sum(Color[] all)
    {
        double s = 0.0;
        foreach (Color c in all)
            s += Lum(c);
        return (float)s;
    }

    private static bool Finite(Color[] all)
    {
        foreach (Color c in all)
            if (float.IsNaN(c.r + c.g + c.b) || float.IsInfinity(c.r + c.g + c.b))
                return false;
        return true;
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
