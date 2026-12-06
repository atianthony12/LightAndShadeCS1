using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// The sky-light cube (RealLight/SkyLightCube) drawn the way SkyLightCube.cs does it -- the skybox of
/// a hidden forward camera with no layers, Camera.RenderToCubemap into a 64 px ARGBHalf cube render
/// texture -- and the centre of every face read back (Graphics.CopyTexture to a 2D render texture).
/// tools\test-horizon-shader.ps1 writes the sky's uniforms and the cloud to cube-test-input.txt and checks
/// each face against Horizon.SkyLightAlong.
///   Unity.exe -batchmode -quit -projectPath . -executeMethod SkyLightCubeTest.Run
/// </summary>
public static class SkyLightCubeTest
{
    public static void Run()
    {
        var output = new StringBuilder();
        string dir = Directory.GetCurrentDirectory();
        try
        {
            PlayerSettings.colorSpace = ColorSpace.Linear;
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/RealLight/SkyLightCube.shader");
            output.AppendLine("shader " + (shader != null ? shader.name + " supported=" + shader.isSupported : "MISSING"));
            var material = new Material(shader);
            foreach (string raw in File.ReadAllLines(Path.Combine(dir, "cube-test-input.txt")))
            {
                string[] p = raw.Split(' ');
                if (p.Length != 5 || !p[0].StartsWith("_RL"))
                    continue;
                Shader.SetGlobalVector(p[0], new Vector4(F(p[1]), F(p[2]), F(p[3]), F(p[4])));
            }

            var cube = new RenderTexture(64, 64, 16, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
            {
                dimension = TextureDimension.Cube,
                useMipMap = true,
                autoGenerateMips = true,
            };
            cube.Create();

            var cameraObject = new GameObject("sky light camera");
            Camera capture = cameraObject.AddComponent<Camera>();
            capture.enabled = false;
            capture.clearFlags = CameraClearFlags.Skybox;
            capture.cullingMask = 0;
            capture.allowHDR = true;
            capture.allowMSAA = false;
            capture.renderingPath = RenderingPath.Forward;
            capture.nearClipPlane = 0.3f;
            capture.farClipPlane = 1000f;
            cameraObject.AddComponent<Skybox>().material = material;
            bool rendered = capture.RenderToCubemap(cube);
            output.AppendLine("rendered " + rendered);

            var face = new RenderTexture(64, 64, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            face.Create();
            var read = new Texture2D(64, 64, TextureFormat.RGBAFloat, false, true);
            foreach (CubemapFace f in new[] { CubemapFace.PositiveX, CubemapFace.NegativeX, CubemapFace.PositiveY, CubemapFace.NegativeY, CubemapFace.PositiveZ, CubemapFace.NegativeZ })
            {
                Graphics.CopyTexture(cube, (int)f, 0, face, 0, 0);
                RenderTexture.active = face;
                read.ReadPixels(new Rect(0, 0, 64, 64), 0, 0);
                RenderTexture.active = null;
                // The four centre texels' mean: the face's centre lies between them.
                Color c = (read.GetPixel(31, 31) + read.GetPixel(32, 31) + read.GetPixel(31, 32) + read.GetPixel(32, 32)) * 0.25f;
                output.AppendLine("face " + (int)f + " " + S(c.r) + " " + S(c.g) + " " + S(c.b));
            }
        }
        catch (Exception e)
        {
            output.AppendLine("EXCEPTION " + e);
        }

        File.WriteAllText(Path.Combine(dir, "cube-test-output.txt"), output.ToString());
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
