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
/// Then the relief's gates (_RLReliefGates, RLReliefGate in Ports\RLSurface.cginc): the first cases run with
/// them at 0 (the relief as it was), the "gate" lines compare the same pixels with and without them on walls with
/// a flat own normal, a tilted own normal and a lit ACI map, the "debug" lines the final pass's magenta tint.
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

    // ownX: the XYS map's red, the own normal's tangent x = 2 ownX - 1 (0.5 flat); lit: the ACI map's blue.
    private static Material Surface(Shader shader, Texture colour, float blue, float ownX = 0.5f, float lit = 0f)
    {
        var m = new Material(shader);
        m.SetTexture("_MainTex", colour);
        m.SetTexture("_XYSMap", Flat(new Color(ownX, 0.5f, blue, 1f)));
        m.SetTexture("_ACIMap", Flat(new Color(0f, 1f, lit, 1f)));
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
        // The cases above the gates run with them off: the relief exactly as before them.
        Shader.SetGlobalVector("_RLReliefGates", Vector4.zero);
        Shader.SetGlobalFloat("_RLReliefDebug", 0f);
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
        Gates(o, "", shader, colour, cam, target, read, wallMesh, block, centre);
        // The same gates in the two other building ports (their own copies of Relief, the gate shared).
        foreach (string port in new[] { "Basement", "NoBase" })
        {
            Shader other = AssetDatabase.LoadAssetAtPath<Shader>("Assets/RealLight/Ports/Building" + port + "Surface.shader");
            o.AppendLine(port + " shader " + (other != null ? other.name + " supported=" + other.isSupported : "MISSING"));
            if (other != null)
                Gates(o, port + " ", other, colour, cam, target, read, wallMesh, block, centre);
        }
        // The LOD copies' path (MULTI_INSTANCE: Ports\LodSurface.cginc's LodNormal / LodFinal) of the same shader:
        // the wall as copy 0 of the batch, its atlas rect the whole texture.
        Gates(o, "Lod ", shader, colour, cam, target, read, LodWall(-10f), LodBlock(), centre, true);
        o.AppendLine("done");
    }

    // The gates' defaults (PortedMaterials.ReliefOwnStrength .. ReliefLitStrength).
    private static readonly Vector4 GatesOn = new Vector4(1f, 0.15f, 0.45f, 1f);

    // who: "" for BuildingSurface.shader, else the port's name and a space before every line.
    private static void Gates(StringBuilder o, string who, Shader shader, Texture colour, Camera cam, RenderTexture target, Texture2D read,
                              Mesh wallMesh, MaterialPropertyBlock block, Vector3 centre, bool lod = false)
    {
        // The XYS red for an own tilt t is 0.5 + t / 2 (8 bits: 0.75 -> 0.498, 0.55 -> 0.098).
        Material plain = Surface(shader, colour, 1f);
        Material own50 = Surface(shader, colour, 1f, 0.75f);
        Material own10 = Surface(shader, colour, 1f, 0.55f);
        Material lit = Surface(shader, colour, 1f, 0.5f, 1f);
        Material glassLit = Surface(shader, colour, 0f, 0.5f, 1f);
        if (lod)
            foreach (Material m in new[] { plain, own50, own10, lit, glassLit })
                m.EnableKeyword("MULTI_INSTANCE");
        if (who.Length == 0)
            o.AppendLine("gates " + S(GatesOn.x) + " " + S(GatesOn.y) + " " + S(GatesOn.z) + " " + S(GatesOn.w));

        // 2. The default gates on the plain sine wall (no own tilt, no light): the same pixels as with none.
        foreach (float distance in new[] { 45f, 90f })
        foreach (float relief in new[] { 2.5f, 7.5f })
        {
            Look(cam, centre, distance);
            Color[] off = Row(cam, target, read, wallMesh, plain, block, centre, relief, Vector4.zero, 0f);
            Color[] on = Row(cam, target, read, wallMesh, plain, block, centre, relief, GatesOn, 0f);
            for (int i = 0; i < off.Length; i++)
                o.AppendLine(who + "gate plain " + S(distance) + " " + S(relief) + " " + S(i) + " " + S(off[i].g) + " " + S(on[i].g));
        }

        // 3. and 4. An own tilt of 0.5 and a lit ACI: ours gone (relief 7.5 with the gates = relief 0); tilt 0.1: unchanged.
        // Each line: the relief 0 pixel, relief 7.5 without the gates, relief 7.5 with them.
        Look(cam, centre, 45f);
        var walls = new[] { "own0.5", "own0.1", "lit1" };
        var mats = new[] { own50, own10, lit };
        for (int w = 0; w < walls.Length; w++)
        {
            Color[] flat = Row(cam, target, read, wallMesh, mats[w], block, centre, 0f, GatesOn, 0f);
            Color[] off = Row(cam, target, read, wallMesh, mats[w], block, centre, 7.5f, Vector4.zero, 0f);
            Color[] on = Row(cam, target, read, wallMesh, mats[w], block, centre, 7.5f, GatesOn, 0f);
            for (int i = 0; i < flat.Length; i++)
                o.AppendLine(who + "gate " + walls[w] + " " + S(i) + " " + S(flat[i].g) + " " + S(off[i].g) + " " + S(on[i].g));
        }

        // 5. The debug tint (the final pass): the same relief and gates with the switch off and on. Where the gates
        // took the whole share (own0.5, lit1) the albedo goes 80% of the way to magenta: green x0.2, red and blue up.
        // Where they took nothing (plain), where there was no share (lit glass), or with the relief off: no change.
        var cases = new[] { "plain", "own0.5", "lit1", "glasslit", "own0.5-relief0" };
        var caseMats = new[] { plain, own50, lit, glassLit, own50 };
        for (int c = 0; c < cases.Length; c++)
        {
            float relief = c == 4 ? 0f : 7.5f;
            Color[] off = Row(cam, target, read, wallMesh, caseMats[c], block, centre, relief, GatesOn, 0f);
            Color[] on = Row(cam, target, read, wallMesh, caseMats[c], block, centre, relief, GatesOn, 1f);
            for (int i = 0; i < off.Length; i++)
                o.AppendLine(who + "debug " + cases[c] + " " + S(i) + " " + S(off[i].r) + " " + S(off[i].g) + " " + S(off[i].b) + " " +
                             S(on[i].r) + " " + S(on[i].g) + " " + S(on[i].b));
        }
        Shader.SetGlobalVector("_RLReliefGates", Vector4.zero);
        Shader.SetGlobalFloat("_RLReliefDebug", 0f);
    }

    // The wall as a LOD batch's copy 0: colour w 0 picks copy 0, TEXCOORD2 / 3 the atlas rect (origin, size).
    private static Mesh LodWall(float x0)
    {
        Mesh mesh = Wall(x0);
        mesh.colors = new[] { new Color(1f, 1f, 1f, 0f), new Color(1f, 1f, 1f, 0f), new Color(1f, 1f, 1f, 0f), new Color(1f, 1f, 1f, 0f) };
        var origin = new System.Collections.Generic.List<Vector2> { Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero };
        var size = new System.Collections.Generic.List<Vector2> { Vector2.one, Vector2.one, Vector2.one, Vector2.one };
        mesh.SetUVs(2, origin);
        mesh.SetUVs(3, size);
        return mesh;
    }

    // The batch's arrays: every copy at the identity, built (state as the single path's block), the same object colour.
    private static MaterialPropertyBlock LodBlock()
    {
        var block = new MaterialPropertyBlock();
        var states = new Vector4[8];
        var places = new Matrix4x4[8];
        var indices = new Vector4[8];
        for (int i = 0; i < 8; i++)
        {
            states[i] = new Vector4(0f, 100f, 0f, 1f);
            places[i] = Matrix4x4.identity;
            indices[i] = new Vector4(0.5f, 0.5f, 0f, 0f);
        }
        block.SetVectorArray("_BuildingStates", states);
        block.SetMatrixArray("_BuildingLocations", places);
        block.SetVectorArray("_ObjectIndices", indices);
        return block;
    }

    private static void Look(Camera cam, Vector3 centre, float distance)
    {
        cam.transform.position = centre + new Vector3(4f, 3f, -distance);
        cam.transform.LookAt(centre);
    }

    // The wall at x -10..10 drawn once with these globals; its 16 points along the middle, as the cases above.
    private static Color[] Row(Camera cam, RenderTexture target, Texture2D read, Mesh mesh, Material material,
                               MaterialPropertyBlock block, Vector3 centre, float relief, Vector4 gates, float debug)
    {
        Shader.SetGlobalFloat("_RLBuildingRelief", relief);
        Shader.SetGlobalVector("_RLReliefGates", gates);
        Shader.SetGlobalFloat("_RLReliefDebug", debug);
        Graphics.DrawMesh(mesh, Matrix4x4.identity, material, 0, cam, 0, block);
        cam.Render();
        RenderTexture.active = target;
        read.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0, false);
        RenderTexture.active = null;
        var c = new Color[16];
        for (int k = 3, i = 0; k < 64; k += 4, i++)
        {
            Vector3 s = cam.WorldToScreenPoint(new Vector3(-10f + (k + 0.5f) / 64f * WallWidth, centre.y, 0f));
            c[i] = read.GetPixel(Mathf.RoundToInt(s.x - 0.5f), Mathf.RoundToInt(s.y - 0.5f));
        }
        return c;
    }

    private static string S(float v) { return v.ToString("R", CultureInfo.InvariantCulture); }
}
