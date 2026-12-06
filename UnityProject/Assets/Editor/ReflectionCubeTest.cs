using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// The reflections of the real sky (RealLight/SkyReflection) drawn the way ReflectionCube.cs does it --
/// the skybox of a hidden forward camera with no layers, Camera.RenderToCubemap into a 128 px ARGBHalf
/// cube -- and read back on a grid of texels, each with its direction from a second cube drawn the
/// same way by a skybox that writes its own direction (no face or row convention assumed).
/// tools\test-reflection-shader.ps1 writes the globals to reflection-test-input.txt and checks every
/// texel against Reflection.Along.
///
/// Then the ENGINE PROBE the mod's stand-in rests on (never made by it before, 2026-10-24): the
/// global _EnvironmentCubemap set in Camera.onPreCull for one camera is what that camera's draws
/// sample, it is back to the old one after Camera.onPostRender, and another camera sees the old one.
///   Unity.exe -batchmode -quit -projectPath . -executeMethod ReflectionCubeTest.Run
/// </summary>
public static class ReflectionCubeTest
{
    private const int Size = 128;
    private const int Stride = 8;

    public static void Run()
    {
        var output = new StringBuilder();
        string dir = Directory.GetCurrentDirectory();
        try
        {
            PlayerSettings.colorSpace = ColorSpace.Linear;
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/RealLight/SkyReflection.shader");
            Shader directions = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Editor/TestCubeDirection.shader");
            output.AppendLine("shader " + (shader != null ? shader.name + " supported=" + shader.isSupported : "MISSING"));
            foreach (string raw in File.ReadAllLines(Path.Combine(dir, "reflection-test-input.txt")))
            {
                string[] p = raw.Split(' ');
                if (p.Length != 5 || !p[0].StartsWith("_RL"))
                    continue;
                Shader.SetGlobalVector(p[0], new Vector4(F(p[1]), F(p[2]), F(p[3]), F(p[4])));
            }

            RenderTexture colour = Render(new Material(shader), RenderTextureFormat.ARGBHalf);
            RenderTexture where = Render(new Material(directions), RenderTextureFormat.ARGBFloat);

            var face = new RenderTexture(Size, Size, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            face.Create();
            var faceHalf = new RenderTexture(Size, Size, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            faceHalf.Create();
            var read = new Texture2D(Size, Size, TextureFormat.RGBAFloat, false, true);
            var readDir = new Texture2D(Size, Size, TextureFormat.RGBAFloat, false, true);
            int texels = 0;
            for (int f = 0; f < 6; f++)
            {
                Graphics.CopyTexture(colour, f, 0, faceHalf, 0, 0);
                RenderTexture.active = faceHalf;
                read.ReadPixels(new Rect(0, 0, Size, Size), 0, 0);
                Graphics.CopyTexture(where, f, 0, face, 0, 0);
                RenderTexture.active = face;
                readDir.ReadPixels(new Rect(0, 0, Size, Size), 0, 0);
                RenderTexture.active = null;
                for (int y = Stride / 2; y < Size; y += Stride)
                for (int x = Stride / 2; x < Size; x += Stride)
                {
                    Color d = readDir.GetPixel(x, y);
                    Color c = read.GetPixel(x, y);
                    output.AppendLine("dir " + S(d.r) + " " + S(d.g) + " " + S(d.b) + " got " + S(c.r) + " " + S(c.g) + " " + S(c.b));
                    texels++;
                }
            }

            output.AppendLine("texels " + texels);
            Probe(output);
        }
        catch (Exception e)
        {
            output.AppendLine("EXCEPTION " + e);
        }

        File.WriteAllText(Path.Combine(dir, "reflection-test-output.txt"), output.ToString());
    }

    private static RenderTexture Render(Material skybox, RenderTextureFormat format)
    {
        var cube = new RenderTexture(Size, Size, 16, format, RenderTextureReadWrite.Linear)
        {
            dimension = TextureDimension.Cube,
            useMipMap = true,
            autoGenerateMips = true,
        };
        cube.Create();

        var cameraObject = new GameObject("reflection camera");
        Camera capture = cameraObject.AddComponent<Camera>();
        capture.enabled = false;
        capture.clearFlags = CameraClearFlags.Skybox;
        capture.cullingMask = 0;
        capture.allowHDR = true;
        capture.allowMSAA = false;
        capture.renderingPath = RenderingPath.Forward;
        capture.nearClipPlane = 0.3f;
        capture.farClipPlane = 1000f;
        cameraObject.AddComponent<Skybox>().material = skybox;
        capture.RenderToCubemap(cube);
        UnityEngine.Object.DestroyImmediate(cameraObject);
        return cube;
    }

    // The stand-in: two plain cubes (theirs red, ours green), a quad drawing the global, a camera that
    // gets ours between its onPreCull and onPostRender, and one that does not.
    private static void Probe(StringBuilder output)
    {
        Cubemap theirs = Plain(Color.red), ours = Plain(Color.green);
        Shader.SetGlobalTexture("_EnvironmentCubemap", theirs);

        GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        quad.GetComponent<Renderer>().sharedMaterial = new Material(AssetDatabase.LoadAssetAtPath<Shader>("Assets/Editor/TestEnvironment.shader"));
        quad.transform.position = new Vector3(0f, 0f, 5f);
        quad.transform.localScale = Vector3.one * 10f;

        Camera target = MakeCamera("target");
        Camera other = MakeCamera("other");
        Texture saved = null;
        bool swapped = false;
        Camera.CameraCallback preCull = c =>
        {
            if (c != target)
                return;
            saved = Shader.GetGlobalTexture("_EnvironmentCubemap");
            Shader.SetGlobalTexture("_EnvironmentCubemap", ours);
            swapped = true;
        };
        Camera.CameraCallback postRender = c =>
        {
            if (c != target || !swapped)
                return;
            Shader.SetGlobalTexture("_EnvironmentCubemap", saved);
            swapped = false;
        };
        Camera.onPreCull += preCull;
        Camera.onPostRender += postRender;
        try
        {
            Color a = Grab(target);
            bool back = Shader.GetGlobalTexture("_EnvironmentCubemap") == theirs;
            Color b = Grab(other);
            output.AppendLine("probe target " + S(a.r) + " " + S(a.g) + " " + S(a.b));
            output.AppendLine("probe restored " + back);
            output.AppendLine("probe other " + S(b.r) + " " + S(b.g) + " " + S(b.b));
        }
        finally
        {
            Camera.onPreCull -= preCull;
            Camera.onPostRender -= postRender;
        }
    }

    private static Cubemap Plain(Color c)
    {
        var cube = new Cubemap(4, TextureFormat.RGBA32, false);
        var pixels = new Color[16];
        for (int i = 0; i < 16; i++)
            pixels[i] = c;
        foreach (CubemapFace f in new[] { CubemapFace.PositiveX, CubemapFace.NegativeX, CubemapFace.PositiveY, CubemapFace.NegativeY, CubemapFace.PositiveZ, CubemapFace.NegativeZ })
            cube.SetPixels(pixels, f);
        cube.Apply();
        return cube;
    }

    private static Camera MakeCamera(string name)
    {
        var o = new GameObject(name);
        Camera camera = o.AddComponent<Camera>();
        camera.renderingPath = RenderingPath.DeferredLighting;
        camera.allowHDR = true;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = Color.black;
        camera.nearClipPlane = 0.3f;
        camera.farClipPlane = 100f;
        camera.targetTexture = new RenderTexture(33, 33, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
        camera.enabled = false;
        return camera;
    }

    private static Color Grab(Camera camera)
    {
        camera.Render();
        RenderTexture.active = camera.targetTexture;
        var texture = new Texture2D(33, 33, TextureFormat.RGBAFloat, false, true);
        texture.ReadPixels(new Rect(0, 0, 33, 33), 0, 0);
        RenderTexture.active = null;
        return texture.GetPixel(16, 16);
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
