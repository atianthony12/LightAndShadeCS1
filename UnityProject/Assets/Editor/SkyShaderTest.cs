using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// The real sky shader (RealLight/Sky) against the mod's CPU model, in numbers, not pictures (the
/// author: no preview images). tools\test-sky-shader.ps1 writes sky-test-input.txt -- the uniforms
/// as SkyOverlay sets them, and directions with the colour RealSky.Colour gives for each -- and runs
///   Unity.exe -batchmode -quit -projectPath . -executeMethod SkyShaderTest.Run
/// which draws the shader the way the mod does (a command buffer at AfterSkybox, the game's camera
/// setup: legacy deferred, HDR, linear, a skybox under it), points a camera along each direction,
/// reads the centre pixel back, and writes sky-test-output.txt. Plus one direction with a box in
/// front of the camera: the sky must not be drawn over it.
/// </summary>
public static class SkyShaderTest
{
    public static void Run()
    {
        var output = new StringBuilder();
        string dir = Directory.GetCurrentDirectory();
        try
        {
            PlayerSettings.colorSpace = ColorSpace.Linear;
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/RealLight/Sky.shader");
            output.AppendLine("shader " + (shader != null ? shader.name + " supported=" + shader.isSupported : "MISSING"));
            var material = new Material(shader);

            var directions = new List<Vector3>();
            foreach (string raw in File.ReadAllLines(Path.Combine(dir, "sky-test-input.txt")))
            {
                string[] p = raw.Split(' ');
                if (p.Length == 5 && p[0].StartsWith("_RL"))
                    material.SetVector(p[0], new Vector4(F(p[1]), F(p[2]), F(p[3]), F(p[4])));
                else if (p.Length >= 4 && p[0] == "dir")
                    directions.Add(new Vector3(F(p[1]), F(p[2]), F(p[3])));
            }

            RenderSettings.skybox = new Material(Shader.Find("Skybox/Procedural"));

            var cameraObject = new GameObject("test camera");
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.renderingPath = RenderingPath.DeferredLighting;
            camera.allowHDR = true;
            camera.clearFlags = CameraClearFlags.Skybox;
            camera.fieldOfView = 30f;
            camera.nearClipPlane = 1f;
            camera.farClipPlane = 40000f;
            var target = new RenderTexture(65, 65, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            camera.targetTexture = target;

            var cube = new Mesh();
            cube.vertices = new[]
            {
                new Vector3(-1, -1, -1), new Vector3(1, -1, -1), new Vector3(1, 1, -1), new Vector3(-1, 1, -1),
                new Vector3(-1, -1, 1), new Vector3(1, -1, 1), new Vector3(1, 1, 1), new Vector3(-1, 1, 1),
            };
            cube.triangles = new[] { 0, 2, 1, 0, 3, 2, 4, 5, 6, 4, 6, 7, 0, 1, 5, 0, 5, 4, 3, 7, 6, 3, 6, 2, 0, 4, 7, 0, 7, 3, 1, 2, 6, 1, 6, 5 };
            cube.bounds = new Bounds(Vector3.zero, Vector3.one * 1e6f);

            var buffer = new CommandBuffer { name = "RealLight sky (test)" };
            buffer.DrawMesh(cube, Matrix4x4.identity, material, 0, 0);
            camera.AddCommandBuffer(CameraEvent.AfterSkybox, buffer);

            cameraObject.transform.position = new Vector3(0f, 50f, 0f);
            foreach (Vector3 d in directions)
            {
                cameraObject.transform.rotation = Quaternion.LookRotation(d.normalized, Mathf.Abs(d.normalized.y) > 0.99f ? Vector3.forward : Vector3.up);
                Color c = Grab(camera, target);
                output.AppendLine("dir " + S(d.x) + " " + S(d.y) + " " + S(d.z) + " got " + S(c.r) + " " + S(c.g) + " " + S(c.b));
            }

            // A box in front of the camera: drawn before the sky, so the sky must leave it alone.
            GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.GetComponent<Renderer>().sharedMaterial = new Material(Shader.Find("Standard")) { color = Color.black };
            cameraObject.transform.rotation = Quaternion.LookRotation(new Vector3(0f, 0.2f, 1f).normalized);
            box.transform.position = cameraObject.transform.position + cameraObject.transform.forward * 20f;
            box.transform.localScale = Vector3.one * 5f;
            Color behind = Grab(camera, target);
            output.AppendLine("box got " + S(behind.r) + " " + S(behind.g) + " " + S(behind.b));
        }
        catch (Exception e)
        {
            output.AppendLine("EXCEPTION " + e);
        }

        File.WriteAllText(Path.Combine(dir, "sky-test-output.txt"), output.ToString());
    }

    private static Color Grab(Camera camera, RenderTexture target)
    {
        camera.Render();
        RenderTexture.active = target;
        var texture = new Texture2D(65, 65, TextureFormat.RGBAFloat, false, true);
        texture.ReadPixels(new Rect(0, 0, 65, 65), 0, 0);
        RenderTexture.active = null;
        return texture.GetPixel(32, 32);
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
