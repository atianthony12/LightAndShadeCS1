using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Intersection Marking Tool's own filler decal (its material, out of the installed mod's bundle: tools\test-imt-fillers.ps1)
/// on a flat road, far off, through the eight frames of the TAA's jitter, legacy deferred as the game. What its shader
/// does (dumped 2026-12-20): the world position from the depth and unity_CameraProjection's _11 alone, never the jitter's
/// terms, then faded out by the height over _Size.y / 4 .. _Size.y / 2 of the decal's middle. Each case: how much the
/// filler's light moves between the eight frames, against the same with no jitter at all.
/// The box given: 1 m (a flat filler's, IMT), 5 m (its lines'), 100 m (nothing fades: what the jitter alone does to so small a shape), and grown by ImtDecals.Height (the mod's own code).
/// </summary>
public static class ImtFillerTest
{
    private const int Samples = 8;
    private static int Width = 1280, Height = 720, ReadX = 480, ReadY = 480; // the middle: every case's filler is inside it
    private static RenderTexture _target;
    private static Texture2D _read;

    public static void Run()
    {
        var output = new StringBuilder();
        try
        {
            PlayerSettings.colorSpace = ColorSpace.Linear;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.4f, 0.4f, 0.4f);
            RenderSettings.fog = false;
            RenderSettings.skybox = null;
            AssetBundle bundle = AssetBundle.LoadFromFile(Environment.GetEnvironmentVariable("IMT_BUNDLE"));
            if (bundle == null)
                throw new Exception("no IMT bundle");
            foreach (string n in new[] { "FillerUpTo4.mat", "FillerIslandUpTo4.mat", "CrosswalkUpTo4.mat", "Dash.mat", "Filler3D.mat", "ThemeTexture.mat" })
            {
                Material m = bundle.LoadAsset<Material>(n);
                output.AppendLine("material " + n + " shader " + m.shader.name + " queue " + m.renderQueue + " supported " + m.shader.isSupported);
            }

            Material filler = bundle.LoadAsset<Material>("FillerUpTo4.mat");
            Mesh cube = bundle.LoadAsset<Mesh>("Cube.fbx");
            output.AppendLine("cube " + cube.bounds);
            var ground = new Material(AssetDatabase.LoadAssetAtPath<Shader>("Assets/Editor/ImtGround.shader"));
            GameObject road = GameObject.CreatePrimitive(PrimitiveType.Quad);
            road.GetComponent<Renderer>().sharedMaterial = ground;
            road.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            road.transform.localScale = Vector3.one * 12000f;

            var sunObject = new GameObject("sun");
            Light sun = sunObject.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.shadows = LightShadows.None;
            sunObject.transform.rotation = Quaternion.Euler(50f, 30f, 0f);

            var cameraObject = new GameObject("camera");
            Camera cam = cameraObject.AddComponent<Camera>();
            cam.renderingPath = RenderingPath.DeferredLighting;
            cam.allowHDR = true;
            cam.allowMSAA = false;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.depthTextureMode = DepthTextureMode.Depth;
            cam.nearClipPlane = 5f;
            cam.farClipPlane = 20000f;
            cam.fieldOfView = 30f;

            // The size the mod's far box is sized by is the render's: the screen's, then Dynamic Resolution's below and above it.
            foreach (int percent in new[] { 100, 50, 200 })
            {
                Width = 1280 * percent / 100;
                Height = 720 * percent / 100;
                ReadX = ReadY = 480 * percent / 100;
                cam.targetTexture = _target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
                _read = new Texture2D(ReadX, ReadY, TextureFormat.RGBAFloat, false, true);
                string size = percent == 100 ? "" : percent.ToString();
                foreach (float pitch in new[] { 10f, 25f, 60f })
                    foreach (float distance in new[] { 150f, 400f, 1000f, 2000f, 4000f })
                    {
                        cam.ResetProjectionMatrix();
                        cameraObject.transform.rotation = Quaternion.Euler(pitch, 0f, 0f);
                        cameraObject.transform.position = -cameraObject.transform.forward * distance;
                        float pixel = RealLight.Performance.ImtDecals.PixelAt1M(cam.projectionMatrix.m11, Height);
                        if (percent == 100)
                        {
                            Case(output, cam, cube, filler, pitch, distance, "flat", 1f);
                            Case(output, cam, cube, filler, pitch, distance, "lines", 5f);
                            Case(output, cam, cube, filler, pitch, distance, "grown", RealLight.Performance.ImtDecals.Height(1f, distance, 57f, pixel));
                        }

                        Case(output, cam, cube, filler, pitch, distance, "tall" + size, 100f);
                        Case(output, cam, cube, filler, pitch, distance, "far" + size, RealLight.Performance.ImtDecals.FarHeight(1f, distance, 80f, pixel));
                    }
            }
        }
        catch (Exception e)
        {
            output.AppendLine("EXCEPTION " + e);
        }

        File.WriteAllText(Path.Combine(Directory.GetCurrentDirectory(), "imt-fillers-output.txt"), output.ToString());
    }

    private static void Case(StringBuilder output, Camera cam, Mesh cube, Material filler, float pitch, float distance, string name, float box)
    {
        var size = new Vector4(40f, box, 40f, 0f);
        double still = Light(cam, cube, filler, size, -1);
        double least = double.MaxValue, most = double.MinValue;
        for (int i = 0; i < Samples; i++)
        {
            double light = Light(cam, cube, filler, size, i);
            least = Math.Min(least, light);
            most = Math.Max(most, light);
        }

        output.AppendLine(string.Format(System.Globalization.CultureInfo.InvariantCulture,
            "case {0} {1} {2} box {3:F2} still {4:F2} least {5:F4} most {6:F4}", pitch, distance, name, box, still, least / still, most / still));
    }

    /// <summary>The picture's red, over its green, summed (the road is grey: 0 without a filler), with the filler drawn as DecalData.Render draws it.</summary>
    private static double Light(Camera cam, Mesh cube, Material filler, Vector4 size, int sample)
    {
        cam.ResetProjectionMatrix();
        if (filler != null)
        {
            var block = new MaterialPropertyBlock();
            block.SetVectorArray("_Points", new[] { new Vector4(0f, 0f, 1f, 0f), new Vector4(1f, 1f, 0f, 1f) });
            block.SetVector("_Color", new Vector4(1f, 0.1f, 0.1f, 1f));
            block.SetVector("_Size", size);
            block.SetVector("_Tiling", new Vector4(1f, 0f, 1f, 1f));
            block.SetFloat("_CracksDensity", 0f);
            block.SetVector("_CracksTiling", new Vector4(1f, 0f, 1f, 0f));
            block.SetFloat("_VoidDensity", 0f);
            block.SetVector("_VoidTiling", new Vector4(1f, 0f, 1f, 0f));
            block.SetFloat("_TextureDensity", 0f);
            Graphics.DrawMesh(cube, Vector3.zero, Quaternion.identity, filler, 0, cam, 0, block);
        }

        if (sample >= 0)
        {
            cam.nonJitteredProjectionMatrix = cam.projectionMatrix;
            cam.projectionMatrix = Perspective(cam, new Vector2(Halton(sample, 2), Halton(sample, 3)));
            cam.useJitteredProjectionMatrixForTransparentRendering = false;
        }

        cam.Render();
        RenderTexture.active = _target;
        _read.ReadPixels(new Rect((Width - ReadX) / 2, (Height - ReadY) / 2, ReadX, ReadY), 0, 0, false);
        _read.Apply(false);
        RenderTexture.active = null;
        double sum = 0.0;
        foreach (Color c in _read.GetPixels())
            sum += c.r - c.g;
        return sum;
    }

    private static float Halton(int index, int radix)
    {
        float result = 0f, fraction = 1f / radix;
        for (; index > 0; index /= radix, fraction /= radix)
            result += (index % radix) * fraction;
        return result;
    }

    // TaaEffect.Perspective: the frustum moved by the offset (pixels).
    private static Matrix4x4 Perspective(Camera camera, Vector2 offset)
    {
        Matrix4x4 m = camera.projectionMatrix;
        m.m02 = 2f * offset.x / camera.pixelWidth;
        m.m12 = 2f * offset.y / camera.pixelHeight;
        return m;
    }
}
