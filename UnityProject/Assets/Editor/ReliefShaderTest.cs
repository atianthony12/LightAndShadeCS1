using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Relief from the texture (BuildingSurface.shader) against the exact answer: a wall whose texture is a
/// known sine, drawn by the real shader through Unity's legacy deferred lighting with one sun and no
/// ambient, so each pixel / (albedo x sun) IS its N.L. Printed here, checked by tools\test-relief.ps1
/// against the normal the height's slope gives. A wall of glass (XYS blue 0) beside it must stay flat.
/// </summary>
public static class ReliefShaderTest
{
    private const float WallWidth = 20f, WallHeight = 10f, WallY = 10f;
    private const int Cycles = 8;

    public static void Run()
    {
        var o = new StringBuilder();
        string dir = Directory.GetCurrentDirectory();
        try
        {
            PlayerSettings.colorSpace = ColorSpace.Linear;
            GraphicsSettings.lightsUseLinearIntensity = false;
            Scene(o);
        }
        catch (Exception e) { o.AppendLine("EXCEPTION " + e); }
        File.WriteAllText(Path.Combine(dir, "relief-test-output.txt"), o.ToString());
    }

    private static Texture2D Flat(Color c)
    {
        var t = new Texture2D(4, 4, TextureFormat.RGBA32, false, true);
        for (int y = 0; y < 4; y++) for (int x = 0; x < 4; x++) t.SetPixel(x, y, c);
        t.Apply();
        return t;
    }

    private static Material Surface(Shader shader, Texture colour, float blue)
    {
        var m = new Material(shader);
        m.SetTexture("_MainTex", colour);
        m.SetTexture("_XYSMap", Flat(new Color(0.5f, 0.5f, blue, 1f)));
        m.SetTexture("_ACIMap", Flat(new Color(0f, 1f, 0f, 1f)));
        m.SetVector("_FloorParams", new Vector4(0f, 3f, 3f, 1000f));
        return m;
    }

    private static Mesh Wall(float x0)
    {
        var mesh = new Mesh();
        mesh.vertices = new[]
        {
            new Vector3(x0, WallY, 0f), new Vector3(x0 + WallWidth, WallY, 0f),
            new Vector3(x0 + WallWidth, WallY + WallHeight, 0f), new Vector3(x0, WallY + WallHeight, 0f),
        };
        mesh.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) };
        mesh.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back };
        var t = new Vector4(1f, 0f, 0f, -1f);
        mesh.tangents = new[] { t, t, t, t };
        mesh.colors = new[] { Color.white, Color.white, Color.white, Color.white };
        mesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };
        mesh.bounds = new Bounds(new Vector3(0f, 15f, 0f), new Vector3(100f, 40f, 4f));
        return mesh;
    }

    private static void Scene(StringBuilder o)
    {
        Shader shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/RealLight/BuildingSurface.shader");
        o.AppendLine("shader " + (shader != null ? shader.name + " supported=" + shader.isSupported : "MISSING"));

        // The texture: height h = 0.5 + 0.2 sin(2 pi cycles u), stored as h^2 (the shader reads the root).
        const int Size = 2048;
        var colour = new Texture2D(Size, 4, TextureFormat.RGBAFloat, true, true);
        colour.wrapMode = TextureWrapMode.Clamp;
        for (int x = 0; x < Size; x++)
        {
            float h = 0.5f + 0.2f * Mathf.Sin(2f * Mathf.PI * Cycles * (x + 0.5f) / Size);
            for (int y = 0; y < 4; y++) colour.SetPixel(x, y, new Color(h * h, h * h, h * h, 1f));
        }
        colour.Apply();

        Material wall = Surface(shader, colour, 1f), glass = Surface(shader, colour, 0f);

        Shader.SetGlobalTexture("_BuildingBurnedDiffuse", Flat(new Color(0f, 0f, 0f, 0f)));
        Shader.SetGlobalTexture("_BuildingAbandonedDiffuse", Flat(new Color(0f, 0f, 0f, 0f)));
        Shader.SetGlobalTexture("_RoadUpwardWetXYS", Flat(new Color(0.5f, 0.5f, 0f, 1f)));
        Shader.SetGlobalTexture("_BuildingBaseNormal", Flat(new Color(0.5f, 0.5f, 0.5f, 0.5f)));
        Shader.SetGlobalTexture("_BuildingBaseDiffuse", Flat(Color.gray));
        Shader.SetGlobalTexture("_ObjectColorMap", Flat(Color.white));
        Shader.SetGlobalTexture("_BuildingFloorDiffuse", Flat(Color.black));
        Shader.SetGlobalTexture("_BuildingLightColorPalette", Flat(Color.black));
        var blackCube = new Cubemap(4, TextureFormat.RGBA32, false);
        foreach (CubemapFace f in new[] { CubemapFace.PositiveX, CubemapFace.NegativeX, CubemapFace.PositiveY, CubemapFace.NegativeY, CubemapFace.PositiveZ, CubemapFace.NegativeZ })
            for (int y = 0; y < 4; y++) for (int x = 0; x < 4; x++) blackCube.SetPixel(f, x, y, Color.black);
        blackCube.Apply();
        Shader.SetGlobalTexture("_EnvironmentCubemap", blackCube);
        Shader.SetGlobalVector("_WeatherParams", Vector4.zero);
        Shader.SetGlobalVector("_SimulationTime", Vector4.zero);
        Shader.SetGlobalVector("_SimulationTime2", Vector4.zero);
        Shader.SetGlobalFloat("_GiantMarshmallow", 0f);
        Shader.SetGlobalFloat("_RLBuildingChannel", 1f);
        Shader.SetGlobalFloat("_RLBuildingReflection", 1f);

        var block = new MaterialPropertyBlock();
        block.SetVector("_BuildingState", new Vector4(0f, 100f, 0f, 1f));
        block.SetVector("_ObjectIndex", new Vector4(0.5f, 0.5f, 0f, 0f));
        block.SetColor("_Color", new Color(1f, 1f, 1f, 0f));

        RenderSettings.skybox = null;
        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = Color.black;
        RenderSettings.ambientIntensity = 0f;

        var sunObject = new GameObject("sun");
        Light sun = sunObject.AddComponent<Light>();
        sun.type = LightType.Directional;
        sun.color = Color.white;
        sun.intensity = 1f;
        sun.shadows = LightShadows.None;
        Vector3 toSun = new Vector3(0.6f, 0.3f, -0.7416198f).normalized;
        sunObject.transform.rotation = Quaternion.LookRotation(-toSun);
        o.AppendLine("sun " + S(toSun.x) + " " + S(toSun.y) + " " + S(toSun.z));

        const int W = 1600, H = 900;
        var target = new RenderTexture(W, H, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
        target.Create();
        var cameraObject = new GameObject("camera");
        Camera cam = cameraObject.AddComponent<Camera>();
        cam.enabled = false;
        cam.renderingPath = RenderingPath.DeferredLighting;
        cam.allowHDR = true;
        cam.allowMSAA = false;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = Color.black;
        cam.fieldOfView = 30f;
        cam.nearClipPlane = 1f;
        cam.farClipPlane = 1000f;
        cam.targetTexture = target;
        var read = new Texture2D(W, H, TextureFormat.RGBAFloat, false, true);

        Mesh wallMesh = Wall(-10f), glassMesh = Wall(30f);
        Vector3 centre = new Vector3(0f, WallY + WallHeight * 0.5f, 0f);
        foreach (float distance in new[] { 45f, 90f })
        foreach (float relief in new[] { 0f, 2.5f, 7.5f })
        {
            Shader.SetGlobalFloat("_RLBuildingRelief", relief);
            // Off the wall's axis as a game camera is: the answer must not depend on it.
            cameraObject.transform.position = centre + new Vector3(4f, 3f, -distance);
            cameraObject.transform.LookAt(centre);
            Graphics.DrawMesh(wallMesh, Matrix4x4.identity, wall, 0, cam, 0, block);
            cam.Render();
            RenderTexture.active = target;
            read.ReadPixels(new Rect(0, 0, W, H), 0, 0, false);
            RenderTexture.active = null;
            for (int k = 3; k < 64; k += 4)
            {
                Vector3 s = cam.WorldToScreenPoint(new Vector3(-10f + (k + 0.5f) / 64f * WallWidth, centre.y, 0f));
                int px = Mathf.RoundToInt(s.x - 0.5f), py = Mathf.RoundToInt(s.y - 0.5f);
                Color c = read.GetPixel(px, py);
                // The wall exactly under this pixel's centre, not where the point was meant to be.
                Ray ray = cam.ScreenPointToRay(new Vector3(px + 0.5f, py + 0.5f, 0f));
                float along = -ray.origin.z / ray.direction.z;
                Vector3 here = ray.origin + ray.direction * along;
                float u = (here.x + 10f) / WallWidth;
                float h = 0.5f + 0.2f * Mathf.Sin(2f * Mathf.PI * Cycles * u);
                // The pixel's size on the wall: what the shader's tilt is scaled by.
                Ray rx = cam.ScreenPointToRay(new Vector3(px + 1.5f, py + 0.5f, 0f)), ry = cam.ScreenPointToRay(new Vector3(px + 0.5f, py + 1.5f, 0f));
                Vector3 ex = rx.origin + rx.direction * (-rx.origin.z / rx.direction.z) - here;
                Vector3 ey = ry.origin + ry.direction * (-ry.origin.z / ry.direction.z) - here;
                float rootArea = Mathf.Sqrt(Vector3.Cross(ex, ey).magnitude);
                o.AppendLine("read " + S(distance) + " " + S(relief) + " " + S(u) + " " + S(c.g) + " " + S(h * h) + " " + S(rootArea));
            }
        }

        // Glass beside it: no relief, however deep: the same pixels with and without.
        cameraObject.transform.position = new Vector3(40f, centre.y, -45f);
        cameraObject.transform.LookAt(new Vector3(40f, centre.y, 0f));
        var flatRead = new float[16];
        for (int pass = 0; pass < 2; pass++)
        {
            Shader.SetGlobalFloat("_RLBuildingRelief", pass == 0 ? 0f : 7.5f);
            Graphics.DrawMesh(glassMesh, Matrix4x4.identity, glass, 0, cam, 0, block);
            cam.Render();
            RenderTexture.active = target;
            read.ReadPixels(new Rect(0, 0, W, H), 0, 0, false);
            RenderTexture.active = null;
            for (int k = 3, i = 0; k < 64; k += 4, i++)
            {
                Vector3 s = cam.WorldToScreenPoint(new Vector3(30f + (k + 0.5f) / 64f * WallWidth, centre.y, 0f));
                float g = read.GetPixel(Mathf.RoundToInt(s.x - 0.5f), Mathf.RoundToInt(s.y - 0.5f)).g;
                if (pass == 0) flatRead[i] = g;
                else o.AppendLine("glass " + S(k) + " " + S(g) + " " + S(flatRead[i]));
            }
        }
        o.AppendLine("done");
    }

    private static string S(float v) { return v.ToString("R", CultureInfo.InvariantCulture); }
}
