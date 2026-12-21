using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// The horizon's shader (RealLight/Horizon) against the mod's CPU model, in numbers, not pictures.
/// tools\test-horizon-shader.ps1 writes horizon-test-input.txt -- the real sky's uniforms (globals),
/// the horizon's (material), the camera's position, the directions to look along -- and runs
///   Unity.exe -batchmode -quit -projectPath . -executeMethod HorizonShaderTest.Run
/// which draws it the way the mod does: a command buffer at AfterImageEffectsOpaque on a
/// legacy-deferred HDR camera, with a stand-in for the game's [ImageEffectOpaque] fog (every empty
/// pixel red) under it, a lit plane of "map" at the ground's level up to the map's edge and a box
/// standing on it well inside. Each direction is rendered with and without the pass (the centre
/// pixel read back both times); horizon-test-output.txt has both.
/// </summary>
public static class HorizonShaderTest
{
    [ExecuteInEditMode]
    public class Fog : MonoBehaviour
    {
        public Material Material;

        [ImageEffectOpaque]
        private void OnRenderImage(RenderTexture source, RenderTexture destination)
        {
            Graphics.Blit(source, destination, Material);
        }
    }

    private const int Size = 33;

    public static void Run()
    {
        var output = new StringBuilder();
        string dir = Directory.GetCurrentDirectory();
        try
        {
            PlayerSettings.colorSpace = ColorSpace.Linear;
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/RealLight/Horizon.shader");
            output.AppendLine("shader " + (shader != null ? shader.name + " supported=" + shader.isSupported : "MISSING"));
            var material = new Material(shader);

            var directions = new List<Vector3>();
            Vector3 eye = Vector3.zero;
            float from = 6000f;
            float level = 0f;
            foreach (string raw in File.ReadAllLines(Path.Combine(dir, "horizon-test-input.txt")))
            {
                string[] p = raw.Split(' ');
                if (p.Length == 5 && p[0].StartsWith("_RLHorizon"))
                    material.SetVector(p[0], new Vector4(F(p[1]), F(p[2]), F(p[3]), F(p[4])));
                else if (p.Length == 5 && p[0].StartsWith("_RL"))
                    Shader.SetGlobalVector(p[0], new Vector4(F(p[1]), F(p[2]), F(p[3]), F(p[4])));
                else if (p[0] == "eye")
                    eye = new Vector3(F(p[1]), F(p[2]), F(p[3]));
                else if (p[0] == "from")
                    from = F(p[1]);
                else if (p[0] == "level")
                    level = F(p[1]);
                else if (p[0] == "dir")
                    directions.Add(new Vector3(F(p[1]), F(p[2]), F(p[3])));
            }

            RenderSettings.skybox = new Material(Shader.Find("Skybox/Procedural"));
            var lightObject = new GameObject("test sun");
            Light sun = lightObject.AddComponent<Light>();
            sun.type = LightType.Directional;
            lightObject.transform.rotation = Quaternion.LookRotation(new Vector3(0.3f, -0.7f, 0.6f).normalized);

            var cameraObject = new GameObject("test camera");
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.renderingPath = RenderingPath.DeferredLighting;
            camera.allowHDR = true;
            camera.clearFlags = CameraClearFlags.Skybox;
            camera.depthTextureMode = DepthTextureMode.Depth;
            camera.fieldOfView = 2f;
            camera.nearClipPlane = 1f;
            camera.farClipPlane = 20000f;
            var target = new RenderTexture(Size, Size, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            camera.targetTexture = target;
            cameraObject.transform.position = eye;
            cameraObject.AddComponent<Fog>().Material = new Material(Shader.Find("Hidden/RealLightTest/Fog"));

            // The map: a plane at the ground's level from x = 6000 (or the input's) to the map's edge (8640).
            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.GetComponent<Renderer>().sharedMaterial = new Material(Shader.Find("Legacy Shaders/Diffuse")) { color = new Color(0.1f, 0.3f, 0.35f) };
            ground.transform.localScale = new Vector3((8640f - from) * 0.1f, 1f, 200f);
            ground.transform.position = new Vector3((8640f + from) * 0.5f, level, 0f);

            // A box standing on it, 1.7 km in from the edge (past the fade).
            GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.GetComponent<Renderer>().sharedMaterial = new Material(Shader.Find("Legacy Shaders/Diffuse")) { color = Color.white };
            box.transform.localScale = new Vector3(60f, 200f, 60f);
            box.transform.position = new Vector3(6900f, level + 100f, 300f);

            var cube = new Mesh();
            cube.vertices = new[]
            {
                new Vector3(-1, -1, -1), new Vector3(1, -1, -1), new Vector3(1, 1, -1), new Vector3(-1, 1, -1),
                new Vector3(-1, -1, 1), new Vector3(1, -1, 1), new Vector3(1, 1, 1), new Vector3(-1, 1, 1),
            };
            cube.triangles = new[] { 0, 2, 1, 0, 3, 2, 4, 5, 6, 4, 6, 7, 0, 1, 5, 0, 5, 4, 3, 7, 6, 3, 6, 2, 0, 4, 7, 0, 7, 3, 1, 2, 6, 1, 6, 5 };
            cube.bounds = new Bounds(Vector3.zero, Vector3.one * 1e6f);

            // As HorizonOverlay.
            var buffer = new CommandBuffer { name = "RealLight horizon (test)" };
            buffer.DrawMesh(cube, Matrix4x4.identity, material, 0, 0);

            foreach (Vector3 d in directions)
            {
                cameraObject.transform.rotation = Quaternion.LookRotation(d.normalized, Vector3.up);
                Color plain = Grab(camera, target);
                camera.AddCommandBuffer(CameraEvent.AfterImageEffectsOpaque, buffer);
                Color got = Grab(camera, target);
                camera.RemoveCommandBuffer(CameraEvent.AfterImageEffectsOpaque, buffer);
                output.AppendLine("dir " + S(d.x) + " " + S(d.y) + " " + S(d.z) + " plain " + S(plain) + " got " + S(got));
            }

            if (material.GetVector("_RLHorizonLook").z > 0f)
            {
                camera.AddCommandBuffer(CameraEvent.AfterImageEffectsOpaque, buffer);
                CheckMotion(camera, target, material, eye, level, output);
            }
        }
        catch (Exception e)
        {
            output.AppendLine("EXCEPTION " + e);
        }

        File.WriteAllText(Path.Combine(dir, "horizon-test-output.txt"), output.ToString());
    }

    // Look at the same patch 8 km away while descending and climbing. With the height from
    // Refresh still on the material, each render must match a stationary camera at the new height.
    private static void CheckMotion(Camera camera, RenderTexture target, Material material, Vector3 eye, float level, StringBuilder output)
    {
        Vector4 geom = material.GetVector("_RLHorizonGeom");
        float sea = material.GetVector("_RLHorizonLook").w;
        Vector3 patch = new Vector3(eye.x + 8000f, level, eye.z);
        var small = new RenderTexture(17, 17, 24, target.format, RenderTextureReadWrite.Linear);
        var large = new RenderTexture(65, 65, 24, target.format, RenderTextureReadWrite.Linear);
        RenderTexture swap = null;
        Camera.CameraCallback pre = c => { if (c == camera && swap != null) c.targetTexture = swap; };
        Camera.CameraCallback post = c => { if (c == camera && swap != null) c.targetTexture = target; };
        Camera.onPreCull += pre;
        Camera.onPostRender += post;
        try
        {
            foreach (float move in new[] { -60f, 60f, 0f })
            {
                camera.transform.position = eye + Vector3.up * move;
                camera.transform.LookAt(patch);
                Vector4 current = geom;
                current.x = camera.transform.position.y - sea;
                material.SetVector("_RLHorizonGeom", current);
                swap = null;
                Color still = Grab(camera, target);
                material.SetVector("_RLHorizonGeom", geom);
                foreach (RenderTexture rt in new[] { target, small, small, large, small })
                {
                    swap = rt == target ? null : rt;
                    Color moving = Grab(camera, rt);
                    if (camera.targetTexture != target) throw new InvalidOperationException("Camera target not restored");
                    output.AppendLine("move " + S(move) + " " + rt.width + " " + S(still) + " " + S(moving));
                }
            }
        }
        finally
        {
            Camera.onPreCull -= pre;
            Camera.onPostRender -= post;
            small.Release();
            large.Release();
        }
    }

    private static Color Grab(Camera camera, RenderTexture target)
    {
        camera.Render();
        RenderTexture.active = target;
        var texture = new Texture2D(1, 1, TextureFormat.RGBAFloat, false, true);
        texture.ReadPixels(new Rect(target.width / 2, target.height / 2, 1, 1), 0, 0);
        RenderTexture.active = null;
        Color colour = texture.GetPixel(0, 0);
        UnityEngine.Object.DestroyImmediate(texture);
        return colour;
    }

    private static float F(string s)
    {
        return float.Parse(s, CultureInfo.InvariantCulture);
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
