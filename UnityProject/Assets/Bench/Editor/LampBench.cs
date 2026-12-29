using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// The lamp bench: RealLight/Lamps (the game's lamps, Lighting/LampLight.cs) drawn as the game draws
/// them -- its command buffer at AfterLighting, one mesh of quads indexed 0..31 (a hexagon each over
/// the unit circle), the lamps in _LightPos / _LightDir / _LightColor through a property block, the
/// camera's axes in _CameraRight / _CameraUp / _CameraForward -- over white ground and a white wall
/// (Hidden/RealLightBench/GameBuilding, no ambient: the reading IS the lamps' light). A point lamp
/// 3 m off the wall at 7 m, a spot over open ground; each point read from a far camera (the quad at
/// the sphere's front) and a near one (closer than twice the range: the quad on the near plane).
/// tools\lamp-bench.ps1 writes lamp-input.txt and holds every reading against Lighting/Lamps.cs.
///   Unity.exe -batchmode -quit -projectPath . -executeMethod LampBench.Run
/// </summary>
public static class LampBench
{
    // LAMP_BENCH_SIZE=3840x2160: every picture at that size (2026-12-24: over 1620 lines the depth's blocks are 8 px).
    private static readonly int Width = SizeOf(0, 1024), Height = SizeOf(1, 768);

    private static int SizeOf(int index, int none)
    {
        string size = Environment.GetEnvironmentVariable("LAMP_BENCH_SIZE");
        return string.IsNullOrEmpty(size) ? none : int.Parse(size.Split('x')[index], CultureInfo.InvariantCulture);
    }

    // LAMP_BENCH_JITTER=1: each frame (_RLFrame) moved by its own part of a pixel as Light and Shade's TAA moves it
    // (TemporalAA.Perspective, in OnPreRender: after the culling, before the blocks and the lamps are drawn).
    private static void Jitter(Camera cam)
    {
        if (cam.name != "camera")
            return;
        int k = (int)Shader.GetGlobalFloat("_RLFrame") + 1;
        cam.ResetProjectionMatrix();
        Matrix4x4 p = cam.projectionMatrix;
        cam.nonJitteredProjectionMatrix = p;
        p.m02 += 2f * (Halton(k, 2) - 0.5f) / cam.pixelWidth;
        p.m12 += 2f * (Halton(k, 3) - 0.5f) / cam.pixelHeight;
        cam.projectionMatrix = p;
    }

    private static void Unjitter(Camera cam)
    {
        if (cam.name == "camera")
            cam.ResetProjectionMatrix();
    }

    private static string NotNumbers(Color[] pixels)
    {
        int n = 0, first = -1;
        for (int k = 0; k < pixels.Length; k++)
            if (float.IsNaN(pixels[k].g) || float.IsInfinity(pixels[k].g)) { n++; if (first < 0) first = k; }
        return n == 0 ? "0" : n + " (first at " + first % Width + "," + first / Width + ")";
    }

    private static float Halton(int index, int radix)
    {
        float result = 0f, share = 1f / radix;
        for (; index > 0; index /= radix, share /= radix)
            result += index % radix * share;
        return result;
    }

    private struct Lamp
    {
        public Vector3 Position, Direction;
        public float Range, Cos, Leak;
        public Color Colour;
    }

    private struct Point
    {
        public string Name;
        public Vector3 At, Normal;
    }

    // ---- The depth's blocks (2026-12-24, Lighting/LampDepth.cs: Build is a copy of its own) ----------------------
    // Drawn at BeforeLighting for the size each render has (its onPreCull), as the mod does. LAMP_BENCH_OLD=1: none (LampLitWide).
    private static Material _mapMaterial;
    private static Mesh _mapQuad;
    private static RenderTexture _map;
    private static CommandBuffer _mapBuffer;
    private static bool _mapOn;

    private static bool Part(string name)
    {
        string parts = Environment.GetEnvironmentVariable("LAMP_BENCH_PARTS");
        return string.IsNullOrEmpty(parts) || Array.IndexOf(parts.Split(','), name) >= 0;
    }

    private static void MapFor(Camera cam)
    {
        if (_mapBuffer == null || cam.name != "camera")
            return;
        _mapBuffer.Clear();
        if (!_mapOn)
        {
            Shader.DisableKeyword("RL_LAMP_MAP");
            return;
        }
        BuildMap(_mapBuffer, _mapMaterial, _mapQuad, _map, cam.pixelWidth, cam.pixelHeight);
    }

    private static void BuildMap(CommandBuffer cb, Material material, Mesh quad, RenderTexture map, int width, int height)
    {
        int block = height > 1620 ? 8 : 4;
        int w1 = (width + block - 1) / block, h1 = (height + block - 1) / block;
        int w2 = (w1 + 3) / 4, h2 = (h1 + 3) / 4;
        int w = w1 + w2, h = h1;
        if (map.width != w || map.height != h)
        {
            map.Release();
            map.width = w;
            map.height = h;
            map.Create();
        }
        int one = Shader.PropertyToID("_RLLampDepth1"), two = Shader.PropertyToID("_RLLampDepth2");
        int src = Shader.PropertyToID("_RLLampDepthSrc"), size = Shader.PropertyToID("_RLLampDepthSize");
        cb.GetTemporaryRT(one, w1, h1, 0, FilterMode.Point, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
        cb.GetTemporaryRT(two, w2, h2, 0, FilterMode.Point, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
        cb.SetGlobalFloat("_RLLampBlock", block);
        cb.SetGlobalVector(size, new Vector4(width, height, 0f, 0f));
        cb.SetRenderTarget(one);
        cb.DrawMesh(quad, Matrix4x4.identity, material, 0, 0);
        cb.SetGlobalTexture(src, one);
        cb.SetGlobalVector(size, new Vector4(w1, h1, 0f, 0f));
        cb.SetRenderTarget(two);
        cb.DrawMesh(quad, Matrix4x4.identity, material, 0, 1);
        cb.SetGlobalTexture(one, one);
        cb.SetGlobalTexture(two, two);
        cb.SetGlobalVector("_RLLampDepthSizes", new Vector4(w1, h1, w2, h2));
        cb.SetRenderTarget(map);
        cb.DrawMesh(quad, Matrix4x4.identity, material, 0, 2);
        cb.ReleaseTemporaryRT(one);
        cb.ReleaseTemporaryRT(two);
        cb.SetGlobalTexture("_RLLampDepthMap", map);
        cb.SetGlobalVector("_RLLampDepth", new Vector4(block, w1, 0f, 0f));
        cb.EnableShaderKeyword("RL_LAMP_MAP");
    }

    public static void Run()
    {
        string dir = Directory.GetCurrentDirectory();
        var output = new StringBuilder();
        try
        {
            var cases = new List<string[]>();
            var wides = new List<string[]>();
            var washes = new List<string[]>();
            var heads = new List<string[]>();
            // Headlights' shadows (2026-12-02) unset in every other case: today's.
            Shader.SetGlobalVector("_RLLampHead", Vector4.zero);
            Vector4 lampsGlobal = Vector4.zero;
            float leaf = 0f;
            foreach (string raw in File.ReadAllLines(Path.Combine(dir, "lamp-input.txt")))
            {
                string[] p = raw.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                // lamps <source share> <gain>: Light and Shade's falloff's constants (Lamps.Source, Lamps.Gain)
                if (p.Length > 2 && p[0] == "lamps") lampsGlobal = new Vector4(0f, F(p[1]), F(p[2]), 1f);
                // leaf <per metre>: the light a canopy takes (Lamps.LeafExtinction)
                else if (p.Length > 1 && p[0] == "leaf") leaf = F(p[1]);
                // case <name> <fade 0|1> <colour kept> <brightness> <snow 0|1> [reach: the range drawn / the lamp's] [group 0|1] [spot edge] [spot shadow steps] [vehicle mark] [spill kept]
                else if (p.Length > 5 && p[0] == "case") cases.Add(p);
                // wide <name> <strength> <vehicle mark> <steps> <edge> <narrow cos>: Shadows from every street lamp (RunWide)
                else if (p.Length > 6 && p[0] == "wide") wides.Add(p);
                // head <name> <strength> <mark> <stop> <face> <soft> <steps> <edge> <shade up> <side> <down>: headlights' shadows (RunHead, 2026-12-02)
                else if (p.Length > 11 && p[0] == "head") heads.Add(p);
                // style <s>: Cinematic's light style (_RLLightStyle) set for every case (unset without the line: today's)
                else if (p.Length > 1 && p[0] == "style") Shader.SetGlobalFloat("_RLLightStyle", F(p[1]));
                // wash <name> <style> <spot shadows 0|1> <box 0|1> <group 0|1>: Cinematic's wall wash (RunWash)
                else if (p.Length > 5 && p[0] == "wash") washes.Add(p);
            }

            PlayerSettings.colorSpace = ColorSpace.Linear;
            GraphicsSettings.lightsUseLinearIntensity = false;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = Color.black;
            RenderSettings.ambientEquatorColor = Color.black;
            RenderSettings.ambientGroundColor = Color.black;
            RenderSettings.fog = false;
            RenderSettings.skybox = null;

            Shader building = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Bench/GameBuilding.shader");
            Shader lampsShader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/RealLight/Lamps.shader");
            if (building == null || lampsShader == null || !lampsShader.isSupported)
                throw new Exception("shaders: GameBuilding " + (building != null) + ", Lamps " + (lampsShader != null && lampsShader.isSupported));
            var white = new Material(building) { color = Color.white };

            Make("ground", white, new Vector3(0f, 0f, 0f), Quaternion.Euler(90f, 0f, 0f), new Vector3(200f, 200f, 1f));
            Make("wall", white, new Vector3(0f, 15f, 0f), Quaternion.Euler(0f, -90f, 0f), new Vector3(100f, 30f, 1f));
            // A ledge over the wall washer (out 0.4 m, 0.2 m thick at 6 m, 4 m long): there in the shadow cases only.
            GameObject ledge = GameObject.CreatePrimitive(PrimitiveType.Cube);
            ledge.name = "ledge";
            ledge.GetComponent<Renderer>().sharedMaterial = white;
            ledge.transform.position = new Vector3(0.2f, 6f, 24f);
            ledge.transform.localScale = new Vector3(0.4f, 0.2f, 4f);

            // A tree (2026-11-15): a canopy 2 m round, 1 m up to 5 m, under a street light 2 m over its top
            // (the fourth lamp), as the game draws trees: the normals' alpha 0, every normal straight up.
            var leaves = new Material(building) { color = Color.white };
            leaves.SetFloat("_NormalAlpha", 0f);
            GameObject canopy = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            canopy.name = "canopy";
            Mesh crown = UnityEngine.Object.Instantiate(canopy.GetComponent<MeshFilter>().sharedMesh);
            var up = new Vector3[crown.vertexCount];
            for (int k = 0; k < up.Length; k++) up[k] = Vector3.up;
            crown.normals = up;
            canopy.GetComponent<MeshFilter>().sharedMesh = crown;
            canopy.GetComponent<Renderer>().sharedMaterial = leaves;
            canopy.transform.position = new Vector3(-60f, 3f, 0f);
            canopy.transform.localScale = new Vector3(4f, 4f, 4f);

            // With no light drawn Unity's light buffer is 8-bit (1e-4 was not drawn: every reading
            // under 1): a dim sun, taken out by the frame drawn with every lamp dark.
            var sunObject = new GameObject("sun");
            Light sun = sunObject.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 0.05f;
            sun.shadows = LightShadows.None;
            sunObject.transform.rotation = Quaternion.Euler(90f, 0f, 0f);

            var lamps = new[]
            {
                new Lamp { Position = new Vector3(3f, 7f, 0f), Direction = Vector3.down, Range = 20f, Cos = 100000f, Leak = 0f, Colour = new Color(1.0f, 0.6f, 0.25f) * 5f },
                new Lamp { Position = new Vector3(40f, 9f, 0f), Direction = Vector3.down, Range = 22f, Cos = -Mathf.Cos(60f * Mathf.Deg2Rad), Leak = 0.25f, Colour = Color.white * 4f },
                // A wall washer: 0.3 m off the wall, shining up it (tilted 5 degrees toward it), a 20-degree half angle.
                new Lamp { Position = new Vector3(0.3f, 2f, 24f), Direction = new Vector3(-Mathf.Sin(5f * Mathf.Deg2Rad), Mathf.Cos(5f * Mathf.Deg2Rad), 0f), Range = 12f, Cos = -Mathf.Cos(20f * Mathf.Deg2Rad), Leak = 0f, Colour = new Color(1.0f, 0.8f, 0.5f) * 3f },
                // A street light over the tree: a point lamp 2 m above its canopy.
                new Lamp { Position = new Vector3(-60f, 7f, 0f), Direction = Vector3.down, Range = 12f, Cos = 100000f, Leak = 0f, Colour = new Color(1.0f, 0.85f, 0.6f) * 4f },
            };

            var points = new List<Point>();
            for (int s = 0; s <= 18; s += 2)
            {
                points.Add(new Point { Name = "groundA-x" + s, At = new Vector3(3f + s, 0f, 0f), Normal = Vector3.up });
                points.Add(new Point { Name = "groundA-z" + s, At = new Vector3(3f, 0f, s), Normal = Vector3.up });
                points.Add(new Point { Name = "groundB-x" + s, At = new Vector3(40f + s, 0f, 0f), Normal = Vector3.up });
                points.Add(new Point { Name = "groundB-z" + s, At = new Vector3(40f, 0f, s), Normal = Vector3.up });
            }
            for (int y = 1; y <= 21; y += 2)
                for (int z = 0; z <= 16; z += 4)
                    points.Add(new Point { Name = "wall-y" + y + "z" + z, At = new Vector3(0f, y, z), Normal = Vector3.right });
            // Up the wall over the washer, and across its beam.
            for (float y = 2.5f; y <= 12f; y += 0.5f)
                for (float z = -3f; z <= 3f; z += 0.5f)
                    points.Add(new Point { Name = "washer-y" + y.ToString("F1", CultureInfo.InvariantCulture) + "z" + z.ToString("F1", CultureInfo.InvariantCulture), At = new Vector3(0f, y, 24f + z), Normal = Vector3.right });

            // Down the canopy's face toward the camera, from under it (-40 deg; -60 is on its rim as the camera sees it) to near its top (+80).
            for (int a = -40; a <= 80; a += 20)
                points.Add(new Point { Name = "canopy-a" + a, At = new Vector3(-60f, 3f + 2f * Mathf.Sin(a * Mathf.Deg2Rad), 2f * Mathf.Cos(a * Mathf.Deg2Rad)), Normal = Vector3.up });

            var mesh = LampMesh();
            // The game's two materials: the lamps' arrays (MULTI_INSTANCE) and a render group's light layer (none).
            var material = new Material(lampsShader);
            material.EnableKeyword("MULTI_INSTANCE");
            var groupMaterial = new Material(lampsShader);
            // The group's lamps at night, their buildings powered.
            Shader.SetGlobalFloat("_GiantMarshmallow", 0f);
            Shader.SetGlobalVector("_SimulationTime", Vector4.zero);
            Shader.SetGlobalTexture("_ObjectColorMap", Texture2D.whiteTexture);
            var block = new MaterialPropertyBlock();
            // Recorded again for every frame with its lamps, as the game's: DrawMesh copies the block.
            var buffer = new CommandBuffer { name = "lamp bench" };

            var target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            var read = new Texture2D(Width, Height, TextureFormat.RGBAFloat, false, true);
            var cameraObject = new GameObject("camera");
            Camera cam = cameraObject.AddComponent<Camera>();
            cam.renderingPath = RenderingPath.DeferredLighting;
            cam.allowHDR = true;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.depthTextureMode = DepthTextureMode.Depth;
            cam.nearClipPlane = 0.5f;
            cam.farClipPlane = 2000f;
            cam.fieldOfView = 60f;
            cam.targetTexture = target;
            cam.AddCommandBuffer(CameraEvent.AfterLighting, buffer);
            Shader mapShader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/RealLight/LampDepth.shader");
            if (mapShader == null || !mapShader.isSupported)
                throw new Exception("LampDepth " + (mapShader != null));
            _mapMaterial = new Material(mapShader);
            _mapQuad = new Mesh { vertices = new[] { new Vector3(-1f, -1f, 0f), new Vector3(-1f, 1f, 0f), new Vector3(1f, 1f, 0f), new Vector3(1f, -1f, 0f) }, triangles = new[] { 0, 1, 2, 0, 2, 3 } };
            _map = new RenderTexture(16, 16, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear) { filterMode = FilterMode.Point };
            _mapBuffer = new CommandBuffer { name = "RealLight lamp depth" };
            _mapOn = Environment.GetEnvironmentVariable("LAMP_BENCH_OLD") != "1";
            cam.AddCommandBuffer(CameraEvent.BeforeLighting, _mapBuffer);
            var mapOff = new CommandBuffer { name = "RealLight lamp depth off" };
            mapOff.DisableShaderKeyword("RL_LAMP_MAP");
            cam.AddCommandBuffer(CameraEvent.BeforeFinalPass, mapOff);
            Camera.onPreCull += MapFor;
            if (Environment.GetEnvironmentVariable("LAMP_BENCH_JITTER") == "1")
            {
                Camera.onPreRender += Jitter;
                Camera.onPostRender += Unjitter;
            }

            var views = new[]
            {
                new { Name = "far", From = new Vector3(70f, 45f, 60f), To = new Vector3(18f, 3f, 6f) },
                new { Name = "near", From = new Vector3(9f, 5f, 7f), To = new Vector3(2f, 3f, 2f) },
                new { Name = "nearB", From = new Vector3(46f, 6f, 8f), To = new Vector3(42f, 0f, 2f) },
                new { Name = "washer", From = new Vector3(14f, 7f, 24f), To = new Vector3(0f, 7f, 24f) },
                new { Name = "canopy", From = new Vector3(-60f, 7f, 12f), To = new Vector3(-60f, 3f, 0f) },
                // The tree zoomed out (about 70 m off): few steps along each way, its grain the coarsest.
                new { Name = "canopyfar", From = new Vector3(-60f, 40f, 60f), To = new Vector3(-60f, 3f, 0f) },
            };

            output.AppendLine("# case view point | measured r g b | for each lamp: x = d / range, N.L, spot dot, the lamp's -cos, leak, colour r g b");
            // The normals' snap as Light and Shade's lighting pass sets it.
            Shader.SetGlobalFloat("_RLNormalSnap", 1f);
            foreach (string[] c in cases)
            {
                bool fade = c[2] == "1", snow = c[5] == "1";
                Shader.SetGlobalVector("_RLLamps", new Vector4(fade ? 1f : 0f, lampsGlobal.y, lampsGlobal.z, F(c[3])));
                Shader.SetGlobalFloat("_RLLampGain", F(c[4]));
                // Lamp reach: the range x it (as DrawLight's prefix), the shader told its square.
                float reach = c.Length > 6 ? F(c[6]) : 1f;
                Shader.SetGlobalFloat("_RLLampReach", reach * reach);
                // Vehicles' lights go by Headlight reach, a tail light by neither, and a tail light's
                // cone stays soft: the others set to what would show if the wrong one were read.
                float mark = c.Length > 10 ? F(c[10]) : 0f;
                Shader.SetGlobalFloat("_RLLampCarReach", reach * reach);
                if (mark > 0f)
                    Shader.SetGlobalFloat("_RLLampReach", 49f);
                if (mark >= 3.5f && mark < 5.5f)
                    Shader.SetGlobalFloat("_RLLampCarReach", 49f);
                // Batched as a placed lamp is: the game's range baked in the area's mesh, the shader draws the reach.
                bool group = c.Length > 7 && c[7] == "1";
                // Spot edge (Lamps.Cone), 0 the game's beam.
                Shader.SetGlobalFloat("_RLLampBeam", mark >= 3.5f && mark < 5.5f ? 0.75f : (c.Length > 8 ? F(c[8]) : 0f));
                // Spotlight shadows in that many steps (0 none), every spot (the ground spot's 60 degrees too:
                // its ground must not shade itself), the ledge there with them.
                float shadowSteps = c.Length > 9 ? F(c[9]) : 0f;
                Shader.SetGlobalVector("_RLLampShadow", new Vector4(shadowSteps > 0f ? 1f : 0f, 0f, shadowSteps, leaf));
                Shader.SetGlobalFloat("_RLFrame", 0f);
                ledge.SetActive(shadowSteps > 0f);
                // Drawn as vehicles' lights (the leak + LampScale.VehicleMark, the arrays only): no shadows.
                float vehicleMark = c.Length > 10 ? F(c[10]) : 0f;
                // Spotlight spill: the share of the leak kept outside the beam (1 the game's).
                Shader.SetGlobalFloat("_RLLampSpill", c.Length > 11 ? 1f - F(c[11]) : 0f);
                if (snow) { Shader.EnableKeyword("SNOW_ON"); Shader.DisableKeyword("SHADING"); }
                else { Shader.EnableKeyword("SHADING"); Shader.DisableKeyword("SNOW_ON"); }

                foreach (var view in views)
                {
                    cameraObject.transform.position = view.From;
                    cameraObject.transform.LookAt(view.To);
                    Shader.SetGlobalVector("_CameraRight", cameraObject.transform.right);
                    Shader.SetGlobalVector("_CameraUp", cameraObject.transform.up);
                    Shader.SetGlobalVector("_CameraForward", cameraObject.transform.forward);

                    Color[] dark = group ? DrawGroup(cam, buffer, groupMaterial, lamps, false, target, read)
                                         : Draw(cam, buffer, mesh, material, block, lamps, false, target, read, reach, vehicleMark);
                    Color[] lit = group ? DrawGroup(cam, buffer, groupMaterial, lamps, true, target, read)
                                        : Draw(cam, buffer, mesh, material, block, lamps, true, target, read, reach, vehicleMark);
                    // The tree's grain (2026-11-15): over the canopy's middle on the screen (70% of its radius),
                    // the light at another frame (the walk's start turned) and each pixel against its 3 x 3 mean.
                    if (view.Name.StartsWith("canopy"))
                    {
                        Shader.SetGlobalFloat("_RLFrame", 37f);
                        Color[] other = group ? DrawGroup(cam, buffer, groupMaterial, lamps, true, target, read)
                                              : Draw(cam, buffer, mesh, material, block, lamps, true, target, read, reach, vehicleMark);
                        Shader.SetGlobalFloat("_RLFrame", 0f);
                        Vector3 mid = cam.WorldToScreenPoint(canopy.transform.position);
                        float radius = 0.7f * (cam.WorldToScreenPoint(canopy.transform.position + cameraObject.transform.right * 2f) - mid).magnitude;
                        int count = 0, moved = 0;
                        double spread = 0.0;
                        for (int y = Mathf.Max(1, (int)(mid.y - radius)); y <= Mathf.Min(Height - 2, (int)(mid.y + radius)); y++)
                            for (int x = Mathf.Max(1, (int)(mid.x - radius)); x <= Mathf.Min(Width - 2, (int)(mid.x + radius)); x++)
                            {
                                if ((x - mid.x) * (x - mid.x) + (y - mid.y) * (y - mid.y) > radius * radius)
                                    continue;
                                float here = lit[y * Width + x].g - dark[y * Width + x].g;
                                if (here < 1e-3f)
                                    continue;
                                float around = 0f;
                                for (int dy = -1; dy <= 1; dy++)
                                    for (int dx = -1; dx <= 1; dx++)
                                        around += lit[(y + dy) * Width + x + dx].g - dark[(y + dy) * Width + x + dx].g;
                                around /= 9f;
                                spread += Mathf.Abs(here - around) / Mathf.Max(around, 1e-3f);
                                if (Mathf.Abs(other[y * Width + x].g - lit[y * Width + x].g) > 0.02f * here)
                                    moved++;
                                count++;
                            }
                        output.AppendLine("grain " + c[1] + " " + view.Name + " " + count + " " + S(count > 0 ? (float)moved / count : 0f) + " " +
                                          S(count > 0 ? (float)(spread / count) : 0f));
                    }
                    foreach (Point pt in points)
                    {
                        Vector3 screen = cam.WorldToScreenPoint(pt.At);
                        if (screen.z <= cam.nearClipPlane || screen.x < 4 || screen.y < 4 || screen.x > Width - 5 || screen.y > Height - 5)
                            continue;
                        if (Vector3.Dot(view.From - pt.At, pt.Normal) <= 0.05f * (view.From - pt.At).magnitude)
                            continue;
                        // The washer's points from its own camera only: 0.3 m off the wall its cone's edge
                        // crosses them, where the depth's few cm at 80 m would move the reading a lot.
                        if (pt.Name.StartsWith("washer") != (view.Name == "washer"))
                            continue;
                        if (pt.Name.StartsWith("canopy") != (view.Name == "canopy") || view.Name == "canopyfar")
                            continue;
                        Color m = Around(lit, screen) - Around(dark, screen);
                        var line = new StringBuilder(c[1] + " " + view.Name + " " + pt.Name + " | " + S(m.r) + " " + S(m.g) + " " + S(m.b) + " |");
                        foreach (Lamp lamp in lamps)
                        {
                            Vector3 toLamp = lamp.Position - pt.At;
                            Vector3 l = toLamp.normalized;
                            line.Append(" " + S(toLamp.magnitude / lamp.Range) + " " + S(Vector3.Dot(l, pt.Normal)) + " " + S(Vector3.Dot(l, lamp.Direction)) + " " +
                                        S(lamp.Cos) + " " + S(lamp.Leak) + " " + S(lamp.Colour.r) + " " + S(lamp.Colour.g) + " " + S(lamp.Colour.b) + " ;");
                        }
                        output.AppendLine(line.ToString());
                    }
                }
            }
            if (wides.Count > 0)
                RunWide(wides, white, output, lampsGlobal, leaf, cam, buffer, mesh, material, block, target, read, canopy, lamps[3]);
            if (heads.Count > 0)
                RunHead(heads, white, output, lampsGlobal, leaf, cam, buffer, mesh, material, block, target, read);
            if (washes.Count > 0)
            {
                ledge.SetActive(false);
                RunWash(washes, white, output, lampsGlobal, leaf, cam, buffer, mesh, material, groupMaterial, block, target, read);
            }
            Shader.DisableKeyword("SNOW_ON");
            output.AppendLine("done");
        }
        catch (Exception e)
        {
            output.AppendLine("error " + e);
        }

        File.WriteAllText(Path.Combine(dir, "lamp-output.txt"), output.ToString());
    }


    // ---- Shadows from every street lamp (2026-11-19) -----------------------------------------------
    // A point lamp and a 70-degree spot, 8 m up over open ground (x -85, z 0 and z 40: on the bench's 200 m ground, 25 m off the tree's lamp), each with its head
    // (0.6 x 0.25 x 0.6 m, the bulb just under it), a pole 1.2 m off it, a 2 m box 5 m out and a 0.2 m pole
    // 5 m tall 3 m out, plus the tree's street light (the fourth lamp, its canopy): there in these cases only.
    // Every second ground pixel within 14 m of a lamp's foot is a receiver (a ray from the camera to the
    // ground); the truth by a ray from it to the lamp (the heads left out: the walk stops short of a fixture).
    private static readonly Vector3[] WideAt = { new Vector3(-85f, 8f, 0f), new Vector3(-85f, 8f, 40f) };

    // The boxes as drawn (no physics in a batch-mode editor: rays met them analytically): what hides the ground from
    // the camera (every box), and what casts a shadow (all but the heads).
    private static readonly List<Bounds> WideSeen = new List<Bounds>();
    private static readonly List<Bounds> WideCasters = new List<Bounds>();

    private static void RunWide(List<string[]> wides, Material white, StringBuilder output, Vector4 lampsGlobal, float leaf,
                                Camera cam, CommandBuffer buffer, Mesh mesh, Material material, MaterialPropertyBlock block, RenderTexture target, Texture2D read,
                                GameObject canopy, Lamp treeLamp)
    {
        var made = new List<GameObject>();
        WideSeen.Clear();
        WideCasters.Clear();
        foreach (Vector3 at in WideAt)
        {
            GameObject head = Box("wide head", white, at + new Vector3(0f, 0.175f, 0f), new Vector3(0.6f, 0.25f, 0.6f));
            WideSeen.Add(new Bounds(at + new Vector3(0f, 0.175f, 0f), new Vector3(0.6f, 0.25f, 0.6f)));
            UnityEngine.Object.DestroyImmediate(head.GetComponent<Collider>());
            made.Add(head);
            foreach (Bounds b in new[] { new Bounds(new Vector3(at.x, 4.15f, at.z - 1.2f), new Vector3(0.25f, 8.3f, 0.25f)),
                                         new Bounds(new Vector3(at.x + 5f, 1f, at.z), new Vector3(2f, 2f, 2f)),
                                         new Bounds(new Vector3(at.x, 2.5f, at.z + 3f), new Vector3(0.2f, 5f, 0.2f)) })
            {
                made.Add(Box("wide caster", white, b.center, b.size));
                WideSeen.Add(b);
                WideCasters.Add(b);
            }
        }
        // 2026-12-06 (the author: lamps' shadows "keep moving" and are "cut up" on a promenade of palms): a palm's trunk as the game
        // draws trees (the normals' alpha 0), 0.5 m round and 9 m tall, 5 m off each lamp along x and 4 m back along z; opaque in the
        // truth. Casters 6 and 7: inside by caster's fourth kind. It also stands before the ground behind it as the camera sees it.
        Material bark = canopy.GetComponent<Renderer>().sharedMaterial;
        foreach (Vector3 at in WideAt)
        {
            var b = new Bounds(new Vector3(at.x + 5f, 4.5f, at.z - 4f), new Vector3(0.5f, 9f, 0.5f));
            made.Add(Box("wide trunk", bark, b.center, b.size));
            WideSeen.Add(b);
            WideCasters.Add(b);
        }

        var lamps = new[]
        {
            new Lamp { Position = WideAt[0], Direction = Vector3.down, Range = 20f, Cos = 100000f, Leak = 0f, Colour = Color.white * 4f },
            new Lamp { Position = WideAt[1], Direction = Vector3.down, Range = 20f, Cos = -Mathf.Cos(70f * Mathf.Deg2Rad), Leak = 0.25f, Colour = Color.white * 4f },
            treeLamp,
        };

        Shader.SetGlobalVector("_RLLamps", new Vector4(1f, lampsGlobal.y, lampsGlobal.z, 1f));
        Shader.SetGlobalFloat("_RLLampGain", 1f);
        Shader.SetGlobalFloat("_RLLampReach", 1f);
        Shader.SetGlobalFloat("_RLLampCarReach", 1f);
        Shader.SetGlobalFloat("_RLLampBeam", 0.8f);
        Shader.SetGlobalFloat("_RLLampSpill", 0.75f);
        Shader.EnableKeyword("SHADING");
        Shader.DisableKeyword("SNOW_ON");

        var views = new[]
        {
            new { Name = "point", Lamp = 0, From = new Vector3(-69f, 13f, 14f), To = new Vector3(-83f, 0f, 1f) },
            new { Name = "spot", Lamp = 1, From = new Vector3(-69f, 13f, 54f), To = new Vector3(-83f, 0f, 41f) },
            new { Name = "pointfar", Lamp = 0, From = new Vector3(-25f, 60f, 70f), To = new Vector3(-83f, 0f, 1f) },
            // 2026-12-24 (the author: the shadow shrinks zoomed in): at the pole's foot, the lamp over the picture's top; the lamp
            // behind the camera; low over the ground 12 m off, only the poles' lower halves in the picture.
            new { Name = "zoom", Lamp = 0, From = new Vector3(-78f, 5f, -7f), To = new Vector3(-85f, -0.5f, -3f) },
            new { Name = "behind", Lamp = 0, From = new Vector3(-83f, 9f, 5f), To = new Vector3(-85f, 0f, -4f) },
            new { Name = "low", Lamp = 0, From = new Vector3(-73f, 3f, 5f), To = new Vector3(-85f, 0f, -2f) },
        };

        foreach (string[] w in wides)
        {
            // wide <name> <strength> <vehicle mark> <steps> <edge> <narrow cos> [<shade up> <side> <down> <soft m>]
            float strength = F(w[2]), mark = F(w[3]);
            var wide = new Vector4(strength, 1f, F(w[4]), F(w[5]));
            Shader.SetGlobalVector("_RLLampShadow", new Vector4(1f, F(w[6]), 48f, leaf));
            // 2026-11-23: the night's shade the walk is culled against and the lamp's disc (unset 0: no cull, no disc).
            Vector4 more = w.Length > 10 ? new Vector4(F(w[7]), F(w[8]), F(w[9]), F(w[10])) : Vector4.zero;
            Shader.SetGlobalVector("_RLLampWideMore", more);
            if (_mapOn && w[1] == "n100" && Part("palm"))
            {
                RunPalm(output, white, bark, cam, buffer, mesh, material, block, target, read, wide);
                Shader reference = Shader.Find("Hidden/RealLightBench/LampsAB1");
                if (reference != null)
                {
                    var previous = new Material(reference);
                    previous.shaderKeywords = material.shaderKeywords;
                    RunPalm(output, white, bark, cam, buffer, mesh, previous, block, target, read, wide);
                    UnityEngine.Object.DestroyImmediate(previous);
                }
                if (Environment.GetEnvironmentVariable("LAMP_BENCH_PARTS") == "palm")
                    continue;
            }
            if (_mapOn && w[1] == "n100" && Part("city"))
            {
                RunCity(output, white, bark, cam, buffer, mesh, material, block, wide, more);
                if (Environment.GetEnvironmentVariable("LAMP_BENCH_PARTS") == "city")
                    continue;
            }
            foreach (var view in views)
            {
                Aim(cam, view.From, view.To);
                Shader.SetGlobalFloat("_RLFrame", 0f);
                Shader.SetGlobalVector("_RLLampWide", Vector4.zero);
                Color[] dark = Draw(cam, buffer, mesh, material, block, lamps, false, target, read, 1f, mark);
                Color[] off = Draw(cam, buffer, mesh, material, block, lamps, true, target, read, 1f, mark);
                Shader.SetGlobalVector("_RLLampWide", wide);
                Color[] on = Draw(cam, buffer, mesh, material, block, lamps, true, target, read, 1f, mark);
                Shader.SetGlobalFloat("_RLFrame", 37f);
                Color[] other = Draw(cam, buffer, mesh, material, block, lamps, true, target, read, 1f, mark);
                Shader.SetGlobalFloat("_RLFrame", 0f);
                output.AppendLine("widestat " + w[1] + " " + view.Name + " " + Stats(cam, Width, Height, dark, off, on, other, lamps[view.Lamp].Position));

                if (strength > 0f && mark == 0f && Environment.GetEnvironmentVariable("LAMP_BENCH_JITTER") == "1")
                {
                    Shader.SetGlobalVector("_RLLampWide", Vector4.zero);
                    Shader.SetGlobalFloat("_RLFrame", 5f);
                    Color[] shifted = Draw(cam, buffer, mesh, material, block, lamps, true, target, read, 1f, mark);
                    Shader.SetGlobalFloat("_RLFrame", 0f);
                    Shader.SetGlobalVector("_RLLampWide", wide);
                    int changed = 0;
                    for (int k = 0; k < shifted.Length; k++) if (Mathf.Abs(shifted[k].g - off[k].g) > 1e-5f) changed++;
                    output.AppendLine("widejitter " + w[1] + " " + view.Name + " " + changed + " of " + shifted.Length + " pixels differ between two frames without the row; not a number: dark " + NotNumbers(dark) + " off " + NotNumbers(off) + " on " + NotNumbers(on) + " off at another frame " + NotNumbers(shifted));
                }

                if (strength > 0f && mark == 0f && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("LAMP_BENCH_PARTS")) && Part("pics"))
                    Pictures(cam, dark, off, on, lamps[view.Lamp].Position, "lamp-map-" + w[1] + "-" + view.Name + ".png");

                // 2026-11-23: what the TAA shows -- eight frames of the turning walk averaged -- and the grain of one frame and
                // of the eight (each receiver's ratio against its four neighbours 2 px off).
                if (strength > 0f && mark == 0f)
                {
                    var avg = new Color[Width * Height];
                    for (int f = 0; f < 8; f++)
                    {
                        Shader.SetGlobalFloat("_RLFrame", f);
                        Color[] one = Draw(cam, buffer, mesh, material, block, lamps, true, target, read, 1f, mark);
                        for (int k = 0; k < avg.Length; k++)
                            avg[k] += one[k] * 0.125f;
                    }
                    Shader.SetGlobalFloat("_RLFrame", 0f);
                    output.AppendLine("wideavg " + w[1] + " " + view.Name + " " + Stats(cam, Width, Height, dark, off, avg, avg, lamps[view.Lamp].Position) +
                                      " grain " + S(Grain(cam, Width, Height, dark, off, on, lamps[view.Lamp].Position)) + " " + S(Grain(cam, Width, Height, dark, off, avg, lamps[view.Lamp].Position)));
                    // 2026-12-06: along two shadows on the ground (the point lamp's): the thin pole's (x = lamp, z 3.25 .. 7.75: past
                    // 8 m its top is under the ray) and its own pole's, 1.2 m off it (z -1.5 .. -13): each point's light share in the
                    // eight frames' mean, and how far one frame strays from it (the largest of the eight). A shadow "cut up" shows as
                    // the mean rising and falling along it; one "moving" as the frames straying.
                    if (view.Lamp == 0 && Part("lines"))
                    {
                        var frames = new Color[8][];
                        for (int f = 0; f < 8; f++)
                        {
                            Shader.SetGlobalFloat("_RLFrame", f);
                            frames[f] = Draw(cam, buffer, mesh, material, block, lamps, true, target, read, 1f, mark);
                        }
                        Shader.SetGlobalFloat("_RLFrame", 0f);
                        foreach (var line in new[] { new { Name = "thin", From = 3.25f, To = 7.75f }, new { Name = "pole", From = -1.5f, To = -13f } })
                        {
                            var sb = new StringBuilder("wideline " + w[1] + " " + view.Name + " " + line.Name);
                            int count = (int)Mathf.Round(Mathf.Abs(line.To - line.From) / 0.25f);
                            for (int s = 0; s <= count; s++)
                            {
                                float z = line.From + Mathf.Sign(line.To - line.From) * 0.25f * s;
                                var p = new Vector3(WideAt[0].x, 0f, WideAt[0].z + z);
                                Vector3 sp = cam.WorldToScreenPoint(p);
                                int px = (int)sp.x, py = (int)sp.y;
                                Vector3 toCam = cam.transform.position - p;
                                if (sp.z <= 0f || px < 0 || py < 0 || px >= Width || py >= Height || Blocked(new Ray(p + Vector3.up * 0.01f, toCam.normalized), toCam.magnitude, WideSeen))
                                    continue;
                                int k = py * Width + px;
                                float base0 = off[k].g - dark[k].g;
                                if (base0 < 1e-3f)
                                    continue;
                                float mean = 0f;
                                for (int f = 0; f < 8; f++) mean += (frames[f][k].g - dark[k].g) / base0 / 8f;
                                float stray = 0f;
                                for (int f = 0; f < 8; f++) stray = Mathf.Max(stray, Mathf.Abs((frames[f][k].g - dark[k].g) / base0 - mean));
                                sb.Append(" " + S(z) + ":" + S(mean) + ":" + S(stray));
                            }
                            output.AppendLine(sb.ToString());
                        }
                    }
                }

                // Dynamic Resolution (root CLAUDE.md): the same frame into a target smaller and one larger than
                // the camera's, set at onPreCull and cleared after; rendered twice; a size change between frames.
                if (view.Name == "point" && strength > 0f && mark == 0f && Part("dr"))
                {
                    foreach (var probe in new[] { new { Name = "small", W = 768, H = 576, Twice = false, Before = 0 },
                                                  new { Name = "large", W = 1536, H = 1152, Twice = false, Before = 0 },
                                                  new { Name = "twice", W = Width, H = Height, Twice = true, Before = 0 },
                                                  new { Name = "resized", W = Width, H = Height, Twice = false, Before = 768 } })
                    {
                        var rt = new RenderTexture(probe.W, probe.H, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
                        var rtRead = new Texture2D(probe.W, probe.H, TextureFormat.RGBAFloat, false, true);
                        RenderTexture before = probe.Before > 0 ? new RenderTexture(probe.Before, probe.Before * 3 / 4, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear) : null;
                        Shader.SetGlobalVector("_RLLampWide", Vector4.zero);
                        Color[] pd = Swapped(cam, buffer, mesh, material, block, lamps, false, rt, rtRead, mark, false, null);
                        Color[] po = Swapped(cam, buffer, mesh, material, block, lamps, true, rt, rtRead, mark, false, null);
                        Shader.SetGlobalVector("_RLLampWide", wide);
                        Color[] pn = Swapped(cam, buffer, mesh, material, block, lamps, true, rt, rtRead, mark, probe.Twice, before);
                        output.AppendLine("widedr " + w[1] + " " + probe.Name + " " + probe.W + "x" + probe.H + " " + Stats(cam, probe.W, probe.H, pd, po, pn, pn, lamps[0].Position));
                        UnityEngine.Object.DestroyImmediate(rt);
                        UnityEngine.Object.DestroyImmediate(rtRead);
                        if (before != null) UnityEngine.Object.DestroyImmediate(before);
                    }
                }
            }

            // 2026-12-08 (the author: the shadow behind a street lamp's pole "ghosting ... constantly emitting blobs", a dotted
            // blob in a near, steep view): what the TAA SHOWS, not the frames' plain mean (the 11-23 and 12-06 rounds judged by
            // that). The mod's row (n100) through TaaStudy's copy of RealLight/Taa's solver.
            if (w[1] == "n100" && Part("taa"))
            {
                TaaStudy(output, w[1], "top", cam, new Vector3(-82f, 15f, -5f), new Vector3(-85f, 0f, -3f), buffer, mesh, material, block, lamps, target, read, mark, wide);
                TaaStudy(output, w[1], "point", cam, views[0].From, views[0].To, buffer, mesh, material, block, lamps, target, read, mark, wide);
            }

            if (strength > 0f && mark == 0f && Part("cut"))
                RunCut(output, w[1], white, bark, lampsGlobal, leaf, cam, buffer, mesh, material, block, target, read, wide);
            if (strength > 0f && mark == 0f && Part("inside") && w[1] == "n100")
                RunInside(output, w[1], white, bark, cam, buffer, mesh, material, block, target, read, wide);

            // The tree under its street light (11-15): its canopy's pixels as without the row.
            Aim(cam, new Vector3(-60f, 7f, 12f), new Vector3(-60f, 3f, 0f));
            Shader.SetGlobalVector("_RLLampWide", Vector4.zero);
            Color[] t0 = Draw(cam, buffer, mesh, material, block, lamps, true, target, read, 1f, mark);
            Shader.SetGlobalVector("_RLLampWide", wide);
            Color[] t1 = Draw(cam, buffer, mesh, material, block, lamps, true, target, read, 1f, mark);
            Vector3 mid = cam.WorldToScreenPoint(canopy.transform.position);
            float radius = 0.7f * (cam.WorldToScreenPoint(canopy.transform.position + cam.transform.right * 2f) - mid).magnitude;
            int n = 0, moved = 0;
            float worst = 0f;
            for (int y = (int)(mid.y - radius); y <= (int)(mid.y + radius); y++)
                for (int x = (int)(mid.x - radius); x <= (int)(mid.x + radius); x++)
                {
                    if ((x - mid.x) * (x - mid.x) + (y - mid.y) * (y - mid.y) > radius * radius || t0[y * Width + x].g < 1e-3f)
                        continue;
                    n++;
                    float d = Mathf.Abs(t1[y * Width + x].g - t0[y * Width + x].g);
                    if (d > 0f) moved++;
                    worst = Mathf.Max(worst, d / t0[y * Width + x].g);
                }
            output.AppendLine("widecanopy " + w[1] + " " + n + " " + moved + " " + S(worst));

            // 2026-11-23: THE COST. The point view with Lamp reach 200% (the game's default), the three lamps drawn 32 times in
            // one buffer (a street's overlapping volumes), each frame waited for by a 1-pixel read: ms a frame with the row
            // off and on (the bench's own GPU; the difference is the walk's).
            if (strength > 0f && mark == 0f && Part("cost"))
            {
                Shader ab = Shader.Find("Hidden/RealLightBench/LampsAB");
                Aim(cam, views[0].From, views[0].To);
                Shader.SetGlobalFloat("_RLLampReach", 4f);
                // Off and on in turn, eight rounds, the fastest of each (the editor's own work comes and goes); at the bench's
                // 1024 x 768 and at 3840 x 2160 (the author's 4K), the camera's target swapped for the run.
                string line = "widecost " + w[1];
                RenderTexture own = cam.targetTexture;
                foreach (RenderTexture rt in new[] { target, new RenderTexture(3840, 2160, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear) })
                {
                    cam.targetTexture = rt;
                    float msOff = float.MaxValue, msOn = float.MaxValue;
                    // (With an A/B shader there its own twelve rounds below have these too.)
                    for (int round = 0; round < (ab != null ? 1 : 8); round++)
                    {
                        msOff = Mathf.Min(msOff, Timed(cam, buffer, mesh, material, block, lamps, rt, read, Vector4.zero));
                        msOn = Mathf.Min(msOn, Timed(cam, buffer, mesh, material, block, lamps, rt, read, wide));
                    }
                    line += " " + S(msOff) + " " + S(msOn);
                    cam.targetTexture = own;
                    if (rt != target)
                        UnityEngine.Object.DestroyImmediate(rt);
                }
                Shader.SetGlobalFloat("_RLLampReach", 1f);
                output.AppendLine(line);

                // 2026-12-06: an A/B of the walk's cost in ONE editor run (between runs the GPU's own pace moved the numbers by
                // +-5 ms at 4K, and the first run after a shader's change pays for its compiling): a copy of another Lamps.shader
                // put at Assets/Bench/LampsAB.shader with its name changed to "Hidden/RealLightBench/LampsAB" is timed beside
                // the current one, round by round (off, current, the copy), the fastest of twelve each. Delete the copy after.
                // Several copies at once ("Hidden/RealLightBench/LampsAB1" .. 9, the depth's blocks drawn for each), 4K only: round by
                // round without the row, the current shader, then each.
                var many = new List<Material>();
                for (int k = 1; k <= 9; k++)
                {
                    Shader one = Shader.Find("Hidden/RealLightBench/LampsAB" + k);
                    if (one == null) continue;
                    many.Add(new Material(one));
                    many[many.Count - 1].EnableKeyword("MULTI_INSTANCE");
                }
                if (many.Count > 0)
                {
                    Shader.SetGlobalFloat("_RLLampReach", 4f);
                    // The open ground's views, then a street full of poles, boxes and walls seen low along it (2026-12-24: open ground
                    // is the blocks' best case).
                    foreach (var shot in new[] { new { Name = "point", From = views[0].From, To = views[0].To, W = 3840, H = 2160 },
                                                 new { Name = "point1080", From = views[0].From, To = views[0].To, W = 1920, H = 1080 },
                                                 new { Name = "zoom", From = views[3].From, To = views[3].To, W = 3840, H = 2160 },
                                                 new { Name = "low", From = views[5].From, To = views[5].To, W = 3840, H = 2160 },
                                                 new { Name = "street", From = new Vector3(-88f, 4f, -32f), To = new Vector3(-84f, 1f, 10f), W = 3840, H = 2160 },
                                                 new { Name = "streettop", From = new Vector3(-60f, 25f, -25f), To = new Vector3(-85f, 0f, 5f), W = 3840, H = 2160 } })
                    {
                        string shots = Environment.GetEnvironmentVariable("LAMP_BENCH_SHOTS");
                        if (!string.IsNullOrEmpty(shots) && Array.IndexOf(shots.Split(','), shot.Name) < 0)
                            continue;
                        var clutter = new List<GameObject>();
                        if (shot.Name.StartsWith("street"))
                            for (int k = 0; k < 90; k++)
                            {
                                float x = -95f + (k * 7 % 20), z = -28f + (k * 11 % 61);
                                clutter.Add(k % 3 == 0 ? Box("clutter", white, new Vector3(x, 1.2f, z), new Vector3(1.8f, 2.4f, 1.2f))
                                          : k % 3 == 1 ? Box("clutter", white, new Vector3(x, 3f, z), new Vector3(0.15f, 6f, 0.15f))
                                          : Box("clutter", white, new Vector3(x, 0.8f, z), new Vector3(4.2f, 1.6f, 1.8f)));
                            }
                        var big = new RenderTexture(shot.W, shot.H, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
                        cam.targetTexture = big;
                        Aim(cam, shot.From, shot.To);
                        // LAMP_BENCH_COUNT: the copies write a number (/ 64) in the shade's place: its mean, its tenths and a picture.
                        if (Environment.GetEnvironmentVariable("LAMP_BENCH_COUNT") == "1")
                        {
                            var bigRead = new Texture2D(shot.W, shot.H, TextureFormat.RGBAFloat, false, true);
                            var single = new[] { lamps[0] };
                            Shader.SetGlobalVector("_RLLampWide", Vector4.zero);
                            Color[] cd = Draw(cam, buffer, mesh, material, block, single, false, big, bigRead, 2f, mark);
                            Color[] cf = Draw(cam, buffer, mesh, material, block, single, true, big, bigRead, 2f, mark);
                            Shader.SetGlobalVector("_RLLampWide", wide);
                            for (int k = 0; k < many.Count; k++)
                            {
                                Color[] cn = Draw(cam, buffer, mesh, many[k], block, single, true, big, bigRead, 2f, mark);
                                var values = new List<float>();
                                var png = new Texture2D(shot.W / 3, shot.H / 3, TextureFormat.RGB24, false);
                                for (int i = 0; i < cn.Length; i++)
                                {
                                    float base0 = cf[i].g - cd[i].g, v = base0 > 1e-3f ? 1f - (cn[i].g - cd[i].g) / base0 : 0f;
                                    if (base0 > 1e-3f) values.Add(64f * v);
                                    int x = i % shot.W, y = i / shot.W;
                                    if (x % 3 == 0 && y % 3 == 0) png.SetPixel(x / 3, y / 3, base0 > 1e-3f ? new Color(v, v, v) * 2f : new Color(0f, 0f, 0.3f));
                                }
                                png.Apply(false);
                                File.WriteAllBytes("lamp-count-" + shot.Name + "-" + (k + 1) + ".png", png.EncodeToPNG());
                                UnityEngine.Object.DestroyImmediate(png);
                                values.Sort();
                                double sum = 0; foreach (float v in values) sum += v;
                                var row = new StringBuilder("widecount " + shot.Name + " " + (k + 1) + " mean " + (sum / values.Count).ToString("0.00") + " tenths");
                                for (int q = 1; q <= 10; q++) row.Append(" " + values[Math.Min(values.Count - 1, values.Count * q / 10)].ToString("0"));
                                output.AppendLine(row.ToString());
                            }
                            UnityEngine.Object.DestroyImmediate(bigRead);
                            cam.targetTexture = own;
                            UnityEngine.Object.DestroyImmediate(big);
                            foreach (GameObject one in clutter) UnityEngine.Object.DestroyImmediate(one);
                            continue;
                        }
                        // The current shader, then each copy: without the row and with it, the fastest of seven rounds.
                        var ms = new float[2 * (many.Count + 1)];
                        for (int k = 0; k < ms.Length; k++) ms[k] = float.MaxValue;
                        for (int round = 0; round < 7; round++)
                            for (int k = 0; k < ms.Length; k++)
                            {
                                // (The blocks as the mod has them: none while no lamp's shadow is wanted.)
                                bool mapOn = _mapOn;
                                _mapOn = mapOn && k % 2 != 0;
                                ms[k] = Mathf.Min(ms[k], Timed(cam, buffer, mesh, k < 2 ? material : many[k / 2 - 1], block, lamps, big, read, k % 2 == 0 ? Vector4.zero : wide));
                                _mapOn = mapOn;
                            }
                        var text = new StringBuilder("widecostmany " + w[1] + " " + shot.Name);
                        for (int k = 0; k < ms.Length; k += 2) text.Append("  " + ms[k].ToString("0.0") + " " + ms[k + 1].ToString("0.0"));
                        output.AppendLine(text.ToString());
                        cam.targetTexture = own;
                        UnityEngine.Object.DestroyImmediate(big);
                        foreach (GameObject one in clutter) UnityEngine.Object.DestroyImmediate(one);
                    }
                    Shader.SetGlobalFloat("_RLLampReach", 1f);
                    foreach (Material m in many) UnityEngine.Object.DestroyImmediate(m);
                }
                if (ab != null)
                {
                    var abMaterial = new Material(ab);
                    abMaterial.EnableKeyword("MULTI_INSTANCE");
                    Shader.SetGlobalFloat("_RLLampReach", 4f);
                    string abLine = "widecostab " + w[1];
                    foreach (RenderTexture rt in new[] { target, new RenderTexture(3840, 2160, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear) })
                    {
                        cam.targetTexture = rt;
                        // The depth's blocks (2026-12-24) are drawn for the current shader alone: their cost is in its time, not in
                        // the others'; the fourth number is the lamps without the row, the blocks drawn all the same.
                        bool mapOn = _mapOn;
                        float msOff = float.MaxValue, msOn = float.MaxValue, msAb = float.MaxValue, msMap = float.MaxValue;
                        for (int round = 0; round < 12; round++)
                        {
                            _mapOn = false;
                            msOff = Mathf.Min(msOff, Timed(cam, buffer, mesh, material, block, lamps, rt, read, Vector4.zero));
                            _mapOn = mapOn;
                            msMap = Mathf.Min(msMap, Timed(cam, buffer, mesh, material, block, lamps, rt, read, Vector4.zero));
                            msOn = Mathf.Min(msOn, Timed(cam, buffer, mesh, material, block, lamps, rt, read, wide));
                            _mapOn = false;
                            msAb = Mathf.Min(msAb, Timed(cam, buffer, mesh, abMaterial, block, lamps, rt, read, wide));
                            _mapOn = mapOn;
                        }
                        abLine += " " + S(msOff) + " " + S(msOn) + " " + S(msAb) + " " + S(msMap);
                        cam.targetTexture = own;
                        if (rt != target)
                            UnityEngine.Object.DestroyImmediate(rt);
                    }
                    Shader.SetGlobalFloat("_RLLampReach", 1f);
                    UnityEngine.Object.DestroyImmediate(abMaterial);
                    output.AppendLine(abLine);
                }
            }
        }

        Shader.SetGlobalVector("_RLLampWide", Vector4.zero);
        Shader.SetGlobalVector("_RLLampWideMore", Vector4.zero);
        foreach (GameObject g in made)
            UnityEngine.Object.DestroyImmediate(g);
    }

    /// <summary>
    /// 2026-12-29 (the author's VolTest3: 25 to 18 fps by night): THE COST IN A CITY, 96 lamps each at its own place, their light over
    /// one another, streets with buildings, poles, trunks and cars; 4K. ms a frame: no shadows, 0.1.5's Lamps.shader
    /// (Hidden/RealLightBench/LampsAB1, when there), this one, its program with no shadow wanted, then the copies LampsAB2 .. 9; and how far
    /// each copy's picture is from this one's, of all the light at a pixel with the night's shade (mean, the worst hundredth, thousandth, the worst).
    /// LAMP_BENCH_PARTS=city; LAMP_BENCH_SHOTS=10low,20mid; LAMP_BENCH_QUICK=1 the times alone; LAMP_BENCH_COUNT=1; LAMP_BENCH_BRIGHT.
    /// </summary>
    private static void RunCity(StringBuilder output, Material white, Material bark, Camera cam, CommandBuffer buffer, Mesh mesh, Material material, MaterialPropertyBlock block, Vector4 wide, Vector4 more)
    {
        const int W = 3840, H = 2160;
        Shader old = Shader.Find("Hidden/RealLightBench/LampsAB1");
        Material before = old != null ? new Material(old) : null;
        if (before != null) before.EnableKeyword("MULTI_INSTANCE");
        var big = new RenderTexture(W, H, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
        var light = new RenderTexture(W, H, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
        var one = new Texture2D(1, 1, TextureFormat.RGBAFloat, false, true);
        var all = new Texture2D(W, H, TextureFormat.RGBAFloat, false, true);
        var see = new CommandBuffer { name = "see light" };
        see.Blit(BuiltinRenderTextureType.PrepassLight, light);
        Shader.SetGlobalFloat("_RLLampReach", 4f);
        bool mapOn = _mapOn;
        RenderTexture own = cam.targetTexture;
        cam.targetTexture = big;
        var copies = new List<Material>();
        for (int k = 2; k <= 9; k++)
        {
            Shader copy = Shader.Find("Hidden/RealLightBench/LampsAB" + k);
            if (copy == null) continue;
            copies.Add(new Material(copy));
            copies[copies.Count - 1].EnableKeyword("MULTI_INSTANCE");
        }
        string brightText = Environment.GetEnvironmentVariable("LAMP_BENCH_BRIGHT");
        float bright = string.IsNullOrEmpty(brightText) ? 4f : F(brightText);
        foreach (float apart in new[] { 20f, 10f })
        {
            var made = new List<GameObject>();
            var lamps = new List<Lamp>();
            var c = new Vector3(0f, 0f, -500f);
            made.Add(Box("city ground", white, c + new Vector3(0f, -0.05f, 0f), new Vector3(600f, 0.1f, 600f)));
            for (int s = 0; s < 4; s++)
            {
                float z = c.z + (s - 1.5f) * 40f;
                for (int k = 0; k < 24; k++)
                {
                    float x = ((k / 2) - 5.5f) * apart + (k % 2) * 0.5f * apart, side = k % 2 == 0 ? -7f : 7f;
                    var at = new Vector3(x, 8f, z + side); // the lamps as VolTest3 has them (its log): 30 m, 75 degrees, leak 0.5, 6.0 x 65%
                    lamps.Add(new Lamp { Position = at, Direction = Vector3.down, Range = 30f, Cos = -Mathf.Cos(75f * Mathf.Deg2Rad), Leak = 0.5f, Colour = Color.white * bright });
                    made.Add(Box("pole", white, new Vector3(x, 4.1f, at.z + Mathf.Sign(side) * 1.2f), new Vector3(0.18f, 8.2f, 0.18f)));
                    made.Add(Box("head", white, at + new Vector3(0f, 0.2f, 0f), new Vector3(0.6f, 0.2f, 0.6f)));
                    made.Add(Box("trunk", bark, new Vector3(x + 0.3f * apart, 3f, at.z), new Vector3(0.4f, 6f, 0.4f)));
                    made.Add(Box("car", white, new Vector3(x + 0.45f * apart, 0.75f, z + 0.4f * side), new Vector3(4.2f, 1.5f, 1.8f)));
                    made.Add(Box("sign", white, new Vector3(x - 0.2f * apart, 1.5f, at.z), new Vector3(0.1f, 3f, 0.1f)));
                    if (k % 4 == 0)
                        made.Add(Box("house", white, new Vector3(x, 5f + (k * 7 + s * 5) % 9, z + 20f), new Vector3(1.5f * apart, 10f + 2f * ((k * 7 + s * 5) % 9), 14f)));
                }
            }
            foreach (var view in new[] { new { Name = "low", From = c + new Vector3(-50f, 4f, -20f), To = c + new Vector3(20f, 1f, -18f) },
                                         new { Name = "mid", From = c + new Vector3(-45f, 45f, -75f), To = c + new Vector3(0f, 0f, 0f) },
                                         new { Name = "high", From = c + new Vector3(-20f, 130f, -120f), To = c },
                                         new { Name = "zoom", From = c + new Vector3(-0.5f * apart + 7f, 5f, -20f), To = c + new Vector3(-0.5f * apart, 0f, -14f) } })
            {
                string shots = Environment.GetEnvironmentVariable("LAMP_BENCH_SHOTS"); // 10low,20mid,...
                if (!string.IsNullOrEmpty(shots) && Array.IndexOf(shots.Split(','), apart.ToString("0") + view.Name) < 0)
                    continue;
                Aim(cam, view.From, view.To);
                buffer.Clear();
                Action<Material> record = m =>
                {
                    buffer.Clear();
                    for (int from = 0; from < lamps.Count; from += 32)
                    {
                        var pos = new Vector4[32];
                        var dir = new Vector4[32];
                        var colour = new Vector4[32];
                        for (int i = 0; i < 32; i++)
                        {
                            Lamp l = lamps[from + i];
                            pos[i] = new Vector4(l.Position.x, l.Position.y, l.Position.z, l.Range * 2f);
                            dir[i] = new Vector4(l.Direction.x, l.Direction.y, l.Direction.z, l.Cos);
                            colour[i] = new Vector4(l.Colour.r, l.Colour.g, l.Colour.b, l.Leak);
                        }
                        block.Clear();
                        block.SetVectorArray("_LightPos", pos);
                        block.SetVectorArray("_LightDir", dir);
                        block.SetVectorArray("_LightVel", new Vector4[32]);
                        block.SetVectorArray("_LightColor", colour);
                        buffer.DrawMesh(mesh, Matrix4x4.identity, m, 0, 0, block);
                    }
                };
                int cases = 4 + copies.Count;
                Action<int> set = k =>
                {
                    Material m = k == 1 && before != null ? before : k > 3 ? copies[k - 4] : material;
                    _mapOn = mapOn && k >= 2; // (3: the blocks and their program, no shadow)
                    Shader.SetGlobalVector("_RLLampWide", k == 0 || k == 3 ? Vector4.zero : wide);
                    Shader.SetGlobalVector("_RLLampWideMore", k == 1 ? new Vector4(more.x, more.y, more.z, 0.3f) : more);
                    record(m);
                };
                if (Environment.GetEnvironmentVariable("LAMP_BENCH_COUNT") == "1") // the copies write counts in the light's place: their means over the picture
                {
                    cam.AddCommandBuffer(CameraEvent.BeforeFinalPass, see);
                    for (int k = 4; k < cases; k++)
                    {
                        set(k);
                        for (int f = 0; f < 3; f++) cam.Render();
                        RenderTexture.active = light;
                        all.ReadPixels(new Rect(0, 0, W, H), 0, 0, false);
                        RenderTexture.active = null;
                        Color[] got = all.GetPixels();
                        double r = 0, g = 0, b = 0;
                        for (int i = 0; i < got.Length; i += 3) { r += got[i].r; g += got[i].g; b += got[i].b; }
                        double n = got.Length / 3;
                        output.AppendLine("widecitycount " + apart.ToString("0") + "m " + view.Name + " " + copies[k - 4].shader.name + " " + (r / n).ToString("0.00") + " " + (g / n).ToString("0.00") + " " + (b / n).ToString("0.00"));
                    }
                    cam.RemoveCommandBuffer(CameraEvent.BeforeFinalPass, see);
                    continue;
                }
                var ms = new float[cases];
                for (int k = 0; k < cases; k++) ms[k] = float.MaxValue;
                for (int round = 0; round < 4; round++)
                    for (int k = 0; k < cases; k++)
                    {
                        set(k);
                        var watch = new System.Diagnostics.Stopwatch();
                        for (int f = 0; f < 11; f++)
                        {
                            if (f == 3) watch.Start();
                            Shader.SetGlobalFloat("_RLFrame", f);
                            cam.Render();
                            RenderTexture.active = big;
                            one.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false);
                            RenderTexture.active = null;
                        }
                        ms[k] = Mathf.Min(ms[k], (float)(watch.Elapsed.TotalMilliseconds / 8.0));
                    }
                Shader.SetGlobalFloat("_RLFrame", 0f);
                var text = new StringBuilder("widecity " + apart.ToString("0") + "m " + view.Name + " ms");
                foreach (float v in ms) text.Append(" " + v.ToString("0.0"));
                output.AppendLine(text.ToString());

                if (Environment.GetEnvironmentVariable("LAMP_BENCH_QUICK") == "1") // the times alone
                {
                    continue;
                }
                cam.AddCommandBuffer(CameraEvent.BeforeFinalPass, see);
                Color[] want = null;
                Color[] none = null;
                for (int k = 0; k < cases; k++)
                {
                    set(k);
                    for (int f = 0; f < 4; f++) cam.Render();
                    RenderTexture.active = light;
                    all.ReadPixels(new Rect(0, 0, W, H), 0, 0, false);
                    RenderTexture.active = null;
                    Color[] got = all.GetPixels();
                    if (k == 0) { none = got; continue; }
                    if (k == 1 || k == 3) continue;
                    if (k == 2) want = got;
                    var off = new List<float>();
                    double sum = 0, shade = 0;
                    for (int i = 0; i < got.Length; i += 7)
                    {
                        if (none[i].g < 0.05f) continue;
                        float d = Mathf.Abs(got[i].g - want[i].g) / (want[i].g + more.y);
                        off.Add(d);
                        sum += d;
                        shade += (none[i].g - got[i].g) / (none[i].g + more.y);
                    }
                    off.Sort();
                    int n = off.Count;
                    output.AppendLine("widecitydiff " + apart.ToString("0") + "m " + view.Name + " " + (k == 2 ? "now" : copies[k - 4].shader.name.Substring(copies[k - 4].shader.name.Length - 1)) + " n " + n + " shadow " + (shade / n).ToString("0.0000") +
                                      " mean " + (sum / n).ToString("0.0000") + " 99% " + off[(int)(0.99f * n)].ToString("0.000") + " 99.9% " + off[(int)(0.999f * n)].ToString("0.000") + " worst " + off[n - 1].ToString("0.000"));
                }
                cam.RemoveCommandBuffer(CameraEvent.BeforeFinalPass, see);
            }
            foreach (GameObject g in made) UnityEngine.Object.DestroyImmediate(g);
        }
        _mapOn = mapOn;
        cam.targetTexture = own;
        Shader.SetGlobalVector("_RLLampWideMore", more);
        Shader.SetGlobalFloat("_RLLampReach", 1f);
        foreach (UnityEngine.Object o in new UnityEngine.Object[] { big, light, one, all }) UnityEngine.Object.DestroyImmediate(o);
        if (before != null) UnityEngine.Object.DestroyImmediate(before);
    }

    /// <summary>A lamp's leak as LampScale.Marked hands it over: a marked one in whole 1024ths, a road headlight's a quarter more.</summary>
    private static float MarkedLeak(float leak, float mark)
    {
        return (mark > 0f ? Mathf.Round(leak * 1024f) / 1024f : leak) + mark;
    }

    // A thick trunk next to a lamp. Both tangent lines on flat asphalt project to
    // straight lines. Measure the edge positions in pixels against a local chord.
    private static void RunPalm(StringBuilder output, Material white, Material bark, Camera cam, CommandBuffer buffer,
                                Mesh mesh, Material material, MaterialPropertyBlock block, RenderTexture target, Texture2D read, Vector4 wide)
    {
        Vector3 root = new Vector3(-40f, 0.01f, -70f);
        var road = Box("palm road", white, root - Vector3.up * 0.05f, new Vector3(36f, 0.1f, 36f));
        var tree = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        tree.GetComponent<Renderer>().sharedMaterial = bark;
        tree.transform.position = root + Vector3.up * 5f;
        tree.transform.localScale = new Vector3(0.65f, 5f, 0.65f);
        var lamps = new[] { new Lamp { Position = root + new Vector3(1.15f, 4.5f, -1.45f), Direction = Vector3.down, Range = 24f, Cos = 100000f, Colour = Color.white * 8f } };
        float fov = cam.fieldOfView;
        cam.fieldOfView = 30f;
        foreach (float height in new[] { 10f, 15f })
        {
            Vector3 centre = root + new Vector3(-2f, 0f, 2.5f);
            Aim(cam, centre + new Vector3(0f, height, -10f), centre);
            Vector3 start = cam.WorldToViewportPoint(root);
            Vector3 end = cam.WorldToViewportPoint(root + new Vector3(-4.6f, 0f, 5.8f));
            Shader.SetGlobalVector("_RLLampWide", Vector4.zero);
            Color[] dark = Draw(cam, buffer, mesh, material, block, lamps, false, target, read, 1f, 0f);
            Color[] off = Draw(cam, buffer, mesh, material, block, lamps, true, target, read, 1f, 0f);
            Shader.SetGlobalVector("_RLLampWide", wide);
            Color[] lit = Draw(cam, buffer, mesh, material, block, lamps, true, target, read, 1f, 0f);
            int span = Math.Max(5, Height / 120);
            foreach (int side in new[] { -1, 1 })
            {
                var edge = new float[Height];
                double error = 0, width = 0;
                int rows = 0;
                for (int y = Height * 4 / 10; y < Height * 6 / 10; y++)
                {
                    int axis = (int)(Width * Mathf.Lerp(start.x, end.x, ((y + 0.5f) / Height - start.y) / (end.y - start.y)));
                    for (int x = axis; x > 0 && x < Width; x += side)
                    {
                        int i = y * Width + x;
                        float open = off[i].g - dark[i].g;
                        if (open < 0.001f || lit[i].g - dark[i].g >= 0.5f * open) break;
                        edge[y]++;
                    }
                    width += edge[y];
                    edge[y] += side * axis;
                    if (y >= Height * 4 / 10 + 2 * span)
                    {
                        float delta = edge[y - span] - 0.5f * (edge[y] + edge[y - 2 * span]);
                        error += delta * delta;
                        rows++;
                    }
                }
                output.AppendLine(string.Format(CultureInfo.InvariantCulture, "widepalm {0} {1} {2:F3} {3:F2} {4}", height, side,
                                                Math.Sqrt(error / rows), width / (Height * 6 / 10 - Height * 4 / 10), material.shader.name));
            }
        }
        cam.fieldOfView = fov;
        UnityEngine.Object.DestroyImmediate(tree);
        UnityEngine.Object.DestroyImmediate(road);
    }

    // ---- The author's street (2026-12-25): shadows cut into bars, torn edges ------------------------------------
    // An 8 m lamp on a 2.5 m arm (its pole 0.18 m), a sign's post (0.06 m), a tree 8 m off (a trunk of 0.3 m, a crown of small leaves:
    // the normals' alpha 0) and a wall behind it, over bumpy ground, seen at 30 degrees as in the game: at 4K the way to the lamp is over
    // 1000 pixels long. The mean of eight frames against the ray-cast truth (nine points of the lamp's disc).
    //   widecut <case> <shader> <view> | per caster: pixels wholly in its shadow, the light left there, its spread (0 even: bars or
    //   holes make it) | edge: pixels partly in shadow, how far off the truth | lit: wholly lit pixels, the share darkened over 10%
    private struct CutHit { public int Kind; public float Share; public bool Leaf; }

    private static void RunCut(StringBuilder output, string name, Material white, Material bark, Vector4 lampsGlobal, float leaf, Camera cam,
                               CommandBuffer buffer, Mesh mesh, Material material, MaterialPropertyBlock block, RenderTexture target, Texture2D read, Vector4 wide)
    {
        var made = new List<GameObject>();
        var solids = new List<Bounds>();
        var leaves = new List<Bounds>();
        var bumpy = new Material(white);
        bumpy.SetFloat("_Bumps", 0.35f);
        var at = new Vector3(-40f, 8f, -70f);
        Func<string, Material, Vector3, Vector3, Bounds> add = (n, m, p, s) => { made.Add(Box(n, m, p, s)); return new Bounds(p, s); };
        // The ground of this street, 1 cm over the bench's.
        add("cut ground", bumpy, new Vector3(-40f, -0.04f, -70f), new Vector3(44f, 0.1f, 44f));
        float ground = 0.01f;
        solids.Add(add("cut pole", white, new Vector3(at.x - 2.5f, 4.2f, at.z), new Vector3(0.18f, 8.4f, 0.18f)));
        solids.Add(add("cut sign", white, new Vector3(at.x + 5f, 1.25f, at.z - 3f), new Vector3(0.06f, 2.5f, 0.06f)));
        solids.Add(add("cut trunk", bark, new Vector3(at.x + 8f, 2f, at.z), new Vector3(0.3f, 4f, 0.3f)));
        solids.Add(add("cut arm", white, new Vector3(at.x - 1.25f, 8.35f, at.z), new Vector3(2.5f, 0.1f, 0.1f)));
        solids.Add(add("cut head", white, new Vector3(at.x, 8.2f, at.z), new Vector3(0.6f, 0.2f, 0.6f)));
        var wall = new Bounds(new Vector3(at.x + 15.5f, 5f, at.z), new Vector3(1f, 10f, 30f));
        add("cut wall", white, wall.center, wall.size);
        var crown = new Bounds(new Vector3(at.x + 8f, 5.2f, at.z), Vector3.one * 4f);
        var random = new System.Random(12);
        while (leaves.Count < 420)
        {
            var p = new Vector3((float)random.NextDouble() * 2f - 1f, (float)random.NextDouble() * 2f - 1f, (float)random.NextDouble() * 2f - 1f);
            if (p.sqrMagnitude < 1f)
                leaves.Add(add("cut leaf", bark, crown.center + p * 1.85f, new Vector3(0.22f, 0.22f, 0.22f)));
        }
        var lamps = new[] { new Lamp { Position = at, Direction = Vector3.down, Range = 26f, Cos = 100000f, Leak = 0f, Colour = Color.white * 8f } };
        Shader.SetGlobalVector("_RLLampWide", wide);
        float fov = cam.fieldOfView;
        cam.fieldOfView = 30f;

        var shaders = new List<Material> { material };
        for (int k = 1; k <= 9; k++)
        {
            Shader one = Shader.Find("Hidden/RealLightBench/LampsAB" + k);
            if (one == null) continue;
            var copy = new Material(one);
            copy.EnableKeyword("MULTI_INSTANCE");
            shaders.Add(copy);
        }

        foreach (var view in new[] { new { Name = "tree", From = new Vector3(-56f, 16f, -92f), To = new Vector3(-34f, 1f, -69f) },
                                     new { Name = "pole", From = new Vector3(-46f, 15f, -83f), To = new Vector3(-43.5f, 1f, -70f) },
                                     new { Name = "above", From = new Vector3(-48f, 26f, -84f), To = new Vector3(-36f, 1f, -69f) } })
        {
            string only = Environment.GetEnvironmentVariable("LAMP_BENCH_VIEW");
            if (!string.IsNullOrEmpty(only) && Array.IndexOf(only.Split(','), view.Name) < 0)
                continue;
            Aim(cam, view.From, view.To);
            Shader.SetGlobalFloat("_RLFrame", 0f);
            Shader.SetGlobalVector("_RLLampWide", Vector4.zero);
            Color[] dark = Draw(cam, buffer, mesh, material, block, lamps, false, target, read, 1f, 0f);
            Color[] off = Draw(cam, buffer, mesh, material, block, lamps, true, target, read, 1f, 0f);
            Shader.SetGlobalVector("_RLLampWide", wide);
            // The truth, every fourth pixel: 0 pole 1 sign 2 trunk 3 crown.
            const int Step = 4;
            int tw = Width / Step, th = Height / Step;
            var hits = new CutHit[tw * th];
            for (int y = 0; y < th; y++)
                for (int x = 0; x < tw; x++)
                {
                    var hit = new CutHit { Kind = -2 };
                    Ray ray = cam.ViewportPointToRay(new Vector3((x * Step + 0.5f) / Width, (y * Step + 0.5f) / Height, 0f));
                    float t = ray.direction.y < -1e-4f ? (ground - ray.origin.y) / ray.direction.y : 1e9f, tw1;
                    if (wall.IntersectRay(ray, out tw1) && tw1 < t) t = tw1;
                    Vector3 p = ray.origin + ray.direction * t;
                    int k = y * Step * Width + x * Step;
                    if (t < 1e8f && Mathf.Abs(p.x + 40f) < 21.9f && Mathf.Abs(p.z + 70f) < 21.9f && off[k].g - dark[k].g > 1e-3f
                        && !Blocked(ray, t - 0.02f, solids) && !(crown.IntersectRay(ray) && Blocked(ray, t - 0.02f, leaves)) && (p - at).magnitude < 20f)
                    {
                        hit.Kind = -1;
                        Vector3 l = (at - p).normalized, t1 = Vector3.Cross(l, Vector3.right).normalized, t2 = Vector3.Cross(l, t1);
                        for (int s = 0; s < 9; s++)
                        {
                            float a = s * Mathf.PI / 4f, r = s == 8 ? 0f : 0.045f;
                            Vector3 way = at + (t1 * Mathf.Cos(a) + t2 * Mathf.Sin(a)) * r - p;
                            var shadow = new Ray(p + l * 0.03f, way.normalized);
                            int kind = -1;
                            float d;
                            for (int i = 0; i < 3 && kind < 0; i++)
                                if (solids[i].IntersectRay(shadow, out d) && d < way.magnitude - 0.5f) kind = i;
                            if (kind < 0 && crown.IntersectRay(shadow) && Blocked(shadow, way.magnitude - 0.5f, leaves)) kind = 3;
                            if (kind >= 0) { hit.Kind = kind; hit.Share += 1f / 9f; }
                        }
                    }
                    hits[y * tw + x] = hit;
                }

            for (int m = 0; m < shaders.Count; m++)
            {
                var lit = new float[tw * th];
                float[] first = null;
                for (int f = 0; f < 8; f++)
                {
                    Shader.SetGlobalFloat("_RLFrame", f);
                    // (With the jitter the bumps under a pixel are others every frame: its light without the row at the same one.)
                    if (f > 0 && Environment.GetEnvironmentVariable("LAMP_BENCH_JITTER") == "1")
                    {
                        Shader.SetGlobalVector("_RLLampWide", Vector4.zero);
                        dark = Draw(cam, buffer, mesh, material, block, lamps, false, target, read, 1f, 0f);
                        off = Draw(cam, buffer, mesh, material, block, lamps, true, target, read, 1f, 0f);
                        Shader.SetGlobalVector("_RLLampWide", wide);
                    }
                    Color[] one = Draw(cam, buffer, mesh, shaders[m], block, lamps, true, target, read, 1f, 0f);
                    for (int y = 0; y < th; y++)
                        for (int x = 0; x < tw; x++)
                        {
                            int k = y * Step * Width + x * Step;
                            CutHit hit = hits[y * tw + x];
                            float open = off[k].g - dark[k].g;
                            if (hit.Kind > -2) lit[y * tw + x] += 0.125f * (open > 1e-3f ? (one[k].g - dark[k].g) / open : 1f - hit.Share);
                        }
                    if (f == 0) first = (float[])lit.Clone();
                }
                Shader.SetGlobalFloat("_RLFrame", 0f);
                var n = new int[6];
                var sum = new double[6];
                var square = new double[6];
                double frame = 0.0;
                for (int k = 0; k < lit.Length; k++)
                {
                    CutHit hit = hits[k];
                    if (hit.Kind < -1) continue;
                    int c = hit.Kind < 0 ? 5 : hit.Share > 0.99f ? hit.Kind : 4;
                    double v = c == 4 ? Math.Abs(lit[k] - (1f - hit.Share)) : c == 5 ? (lit[k] < 0.9f ? 1.0 : 0.0) : lit[k];
                    n[c]++; sum[c] += v; square[c] += v * v;
                    frame += Math.Abs(8f * first[k] - lit[k]);
                }
                var text = new StringBuilder("widecut " + name + " " + m + " " + view.Name + " |");
                string[] kinds = { "pole", "sign", "trunk", "crown", "edge", "lit" };
                int all = 0;
                for (int c = 0; c < 6; c++)
                {
                    all += n[c];
                    double mean = n[c] > 0 ? sum[c] / n[c] : 0.0;
                    text.Append(" " + kinds[c] + " " + n[c] + " " + S((float)mean));
                    if (c < 4) text.Append(" " + S((float)Math.Sqrt(Math.Max(0.0, n[c] > 0 ? square[c] / n[c] - mean * mean : 0.0))));
                    text.Append(" |");
                }
                output.AppendLine(text + " frame " + S((float)(frame / Math.Max(1, all))));
                var png = new Texture2D(tw, th, TextureFormat.RGB24, false);
                var pixels = new Color[tw * th];
                for (int k = 0; k < pixels.Length; k++)
                    pixels[k] = hits[k].Kind < -1 ? new Color(0f, 0f, 0.3f) : new Color(lit[k], lit[k], lit[k]);
                png.SetPixels(pixels);
                png.Apply(false);
                File.WriteAllBytes("lamp-cut-" + name + "-" + view.Name + "-" + m + ".png", png.EncodeToPNG());
                if (m == 0)
                {
                    for (int k = 0; k < pixels.Length; k++)
                        if (hits[k].Kind > -2) pixels[k] = Color.white * (1f - hits[k].Share);
                    png.SetPixels(pixels);
                    png.Apply(false);
                    File.WriteAllBytes("lamp-cut-" + name + "-" + view.Name + "-truth.png", png.EncodeToPNG());
                }
                UnityEngine.Object.DestroyImmediate(png);
            }

            // The cost here, the shaders by turns (the lamp drawn 32 times at reach 2): without the row, then each with it.
            if (Environment.GetEnvironmentVariable("LAMP_BENCH_PARTS") != null && Part("cutcost"))
            {
                Shader.SetGlobalFloat("_RLLampReach", 4f);
                var ms = new float[shaders.Count + 1];
                for (int k = 0; k < ms.Length; k++) ms[k] = float.MaxValue;
                for (int round = 0; round < 7; round++)
                    for (int k = 0; k < ms.Length; k++)
                        ms[k] = Mathf.Min(ms[k], Timed(cam, buffer, mesh, k == 0 ? material : shaders[k - 1], block, lamps, target, read, k == 0 ? Vector4.zero : wide));
                Shader.SetGlobalFloat("_RLLampReach", 1f);
                Shader.SetGlobalVector("_RLLampWide", wide);
                var cost = new StringBuilder("widecutcost " + name + " " + view.Name);
                foreach (float v in ms) cost.Append(" " + v.ToString("0.0", CultureInfo.InvariantCulture));
                output.AppendLine(cost.ToString());
            }
        }

        cam.fieldOfView = fov;
        for (int k = 1; k < shaders.Count; k++) UnityEngine.Object.DestroyImmediate(shaders[k]);
        foreach (GameObject g in made) UnityEngine.Object.DestroyImmediate(g);
        UnityEngine.Object.DestroyImmediate(bumpy);
    }

    // ---- A lamp inside a tree (2026-12-25, the author: "grainy, flicky, and shredded") -------------------------------
    // The lamp's head in a crown of feathered leaves (leaflets of 7 x 2.5 cm, a few pixels each at 4K), its pole and the trunk below:
    // every way to it goes through leaves the camera sees as thin things with gaps. The truth: the leaves' shadows cast on the ground
    // from 16 points of the lamp's disc (what is within 0.5 m of it left out, as the shader's own fixture).
    //   wideleaf <case> <shader> <view> | pixels, mean light, the truth's | error: |the light - the truth| | specks: |a pixel - the mean of
    //   the 5 x 5 samples round it| of one frame, the truth's | frame: |a frame - the mean of eight| | lit: wholly lit ones darkened over 10%
    //   | pole: pixels in its shadow, the light left there
    private static void RunInside(StringBuilder output, string name, Material white, Material bark, Camera cam, CommandBuffer buffer, Mesh mesh,
                                  Material material, MaterialPropertyBlock block, RenderTexture target, Texture2D read, Vector4 wide)
    {
        var made = new List<GameObject>();
        var solids = new List<Bounds>();
        var bumpy = new Material(white);
        bumpy.SetFloat("_Bumps", 0.35f);
        var at = new Vector3(-40f, 6.5f, -70f);
        const float Ground = 0.01f;
        int Turns = Environment.GetEnvironmentVariable("LAMP_BENCH_TURNS") == null ? 8 : int.Parse(Environment.GetEnvironmentVariable("LAMP_BENCH_TURNS"));
        Action<string, Material, Vector3, Vector3> add = (n, m, p, s) => { made.Add(Box(n, m, p, s)); solids.Add(new Bounds(p, s)); };
        made.Add(Box("in ground", bumpy, new Vector3(-40f, -0.04f, -70f), new Vector3(44f, 0.1f, 44f)));
        add("in pole", white, new Vector3(at.x - 0.6f, 3.4f, at.z), new Vector3(0.14f, 6.8f, 0.14f));
        add("in head", white, new Vector3(at.x, 6.7f, at.z), new Vector3(0.5f, 0.2f, 0.4f));
        add("in trunk", bark, new Vector3(at.x + 1.3f, 2.9f, at.z - 0.3f), new Vector3(0.22f, 5.8f, 0.22f));

        // The leaves: fronds of 14 leaflets, hanging a little, thicker toward the crown's outside.
        var random = new System.Random(5);
        Func<float> r1 = () => (float)random.NextDouble() * 2f - 1f;
        var centre = new Vector3(at.x + 0.7f, 6.1f, at.z - 0.3f);
        var corners = new List<Vector3>(); // a leaflet: its corner, its two sides
        for (int f = 0; f < 800; )
        {
            var p = new Vector3(r1(), r1(), r1());
            if (p.sqrMagnitude > 1f || p.sqrMagnitude < 0.15f) continue;
            f++;
            Quaternion turn = Quaternion.Euler(25f * r1() + 15f, 180f * r1(), 25f * r1());
            Vector3 stem = turn * Vector3.forward, side = turn * Vector3.right, root = centre + new Vector3(p.x * 2.4f, p.y * 1.5f, p.z * 2.4f);
            for (int k = 0; k < 14; k++)
            {
                Vector3 along = (side * (k % 2 == 0 ? 1f : -1f) + stem * 0.4f).normalized;
                corners.Add(root + stem * (0.04f * (k / 2) - 0.13f));
                corners.Add(along * 0.07f);
                corners.Add(Vector3.Cross(Vector3.Cross(along, stem), along).normalized * 0.025f);
            }
        }
        var meshes = new List<Mesh>();
        for (int from = 0; from < corners.Count; from += 3 * 8000)
        {
            var points = new List<Vector3>();
            var normals = new List<Vector3>();
            var triangles = new List<int>();
            for (int k = from; k < Math.Min(corners.Count, from + 3 * 8000); k += 3)
                for (int back = 0; back < 2; back++)
                {
                    Vector3 c = corners[k], u = corners[k + 1], v = corners[k + 2], n = Vector3.Cross(u, v).normalized * (back == 0 ? 1f : -1f);
                    int i = points.Count;
                    points.AddRange(new[] { c, c + u, c + u + v, c + v });
                    normals.AddRange(new[] { n, n, n, n });
                    triangles.AddRange(back == 0 ? new[] { i, i + 1, i + 2, i, i + 2, i + 3 } : new[] { i, i + 2, i + 1, i, i + 3, i + 2 });
                }
            var leaves = new Mesh();
            leaves.SetVertices(points);
            leaves.SetNormals(normals);
            leaves.SetTriangles(triangles, 0);
            leaves.uv = new Vector2[points.Count];
            leaves.RecalculateTangents();
            meshes.Add(leaves);
            var tree = new GameObject("in leaves");
            tree.AddComponent<MeshFilter>().sharedMesh = leaves;
            tree.AddComponent<MeshRenderer>().sharedMaterial = bark;
            made.Add(tree);
        }

        // The truth: 2 cm squares of the ground the leaves hide from each point of the disc.
        const int Side = 1600, Points = 16;
        const float Cell = 0.02f;
        var hidden = new byte[Side * Side];
        var stamp = new byte[Side * Side];
        for (int s = 0; s < Points; s++)
        {
            float angle = 2.399963f * s, radius = 0.05f * Mathf.Sqrt((s + 0.5f) / Points);
            Vector3 lampAt = at + new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
            for (int k = 0; k < corners.Count; k += 3)
            {
                Vector3 c = corners[k], u = corners[k + 1], v = corners[k + 2];
                if ((c - at).magnitude < 0.5f || c.y > at.y - 0.1f) continue;
                float grown = (lampAt.y - Ground) / Mathf.Max(lampAt.y - c.y, 0.1f);
                int nu = Mathf.CeilToInt(u.magnitude * grown / Cell * 1.5f) + 1, nv = Mathf.CeilToInt(v.magnitude * grown / Cell * 1.5f) + 1;
                for (int a = 0; a < nu; a++)
                    for (int b = 0; b < nv; b++)
                    {
                        Vector3 way = c + u * ((a + 0.5f) / nu) + v * ((b + 0.5f) / nv) - lampAt;
                        if (way.y > -0.05f) continue;
                        Vector3 g = lampAt + way * ((Ground - lampAt.y) / way.y) - at;
                        int gx = Mathf.FloorToInt(g.x / Cell) + Side / 2, gz = Mathf.FloorToInt(g.z / Cell) + Side / 2;
                        if (gx < 0 || gz < 0 || gx >= Side || gz >= Side || stamp[gz * Side + gx] == s + 1) continue;
                        stamp[gz * Side + gx] = (byte)(s + 1);
                        hidden[gz * Side + gx]++;
                    }
            }
        }

        var lamps = new[] { new Lamp { Position = at, Direction = Vector3.down, Range = 26f, Cos = 100000f, Leak = 0f, Colour = Color.white * 8f } };
        float fov = cam.fieldOfView;
        cam.fieldOfView = 30f;
        var shaders = new List<Material> { material };
        for (int k = 1; k <= 9; k++)
        {
            Shader one = Shader.Find("Hidden/RealLightBench/LampsAB" + k);
            if (one == null) continue;
            var copy = new Material(one);
            copy.EnableKeyword("MULTI_INSTANCE");
            shaders.Add(copy);
        }

        foreach (var view in new[] { new { Name = "inside", From = new Vector3(-56f, 21f, -96f), To = new Vector3(-38f, 1.5f, -71f) },
                                     new { Name = "insidenear", From = new Vector3(-51f, 12f, -84f), To = new Vector3(-38.5f, 2f, -70f) } })
        {
            string only = Environment.GetEnvironmentVariable("LAMP_BENCH_VIEW");
            if (!string.IsNullOrEmpty(only) && Array.IndexOf(only.Split(','), view.Name) < 0)
                continue;
            Aim(cam, view.From, view.To);
            const int Step = 4;
            int tw = Width / Step, th = Height / Step;
            // The leaves on the picture (two pixels wider: the jitter).
            var covered = new bool[tw * th];
            Matrix4x4 vp = cam.projectionMatrix * cam.worldToCameraMatrix;
            for (int k = 0; k < corners.Count; k += 3)
                for (int a = 0; a <= 20; a++)
                    for (int b = 0; b <= 8; b++)
                    {
                        Vector3 p = vp.MultiplyPoint(corners[k] + corners[k + 1] * (a / 20f) + corners[k + 2] * (b / 8f));
                        float x = (p.x * 0.5f + 0.5f) * Width / Step, y = (p.y * 0.5f + 0.5f) * Height / Step;
                        for (int c = 0; c < 4; c++)
                        {
                            int cx = Mathf.FloorToInt(x + (c % 2 == 0 ? -0.6f : 0.6f)), cy = Mathf.FloorToInt(y + (c < 2 ? -0.6f : 0.6f));
                            if (cx >= 0 && cy >= 0 && cx < tw && cy < th) covered[cy * tw + cx] = true;
                        }
                    }
            Shader.SetGlobalFloat("_RLFrame", 0f);
            var truth = new float[tw * th];
            var inPole = new bool[tw * th];
            for (int y = 0; y < th; y++)
                for (int x = 0; x < tw; x++)
                {
                    int k = y * tw + x;
                    truth[k] = -1f;
                    Ray ray = cam.ViewportPointToRay(new Vector3((x * Step + 0.5f) / Width, (y * Step + 0.5f) / Height, 0f));
                    if (covered[k] || ray.direction.y > -1e-4f) continue;
                    float t = (Ground - ray.origin.y) / ray.direction.y;
                    Vector3 p = ray.origin + ray.direction * t, g = p - at;
                    if (new Vector2(g.x, g.z).magnitude > 11f || Blocked(ray, t - 0.02f, solids)) continue;
                    int gx = Mathf.FloorToInt(g.x / Cell) + Side / 2, gz = Mathf.FloorToInt(g.z / Cell) + Side / 2;
                    float share = 1f - hidden[gz * Side + gx] / (float)Points;
                    // (The pole's own shadow apart; the trunk's is the other tests' question.)
                    float d;
                    var shadow = new Ray(p, (at - p).normalized);
                    if (solids[0].IntersectRay(shadow, out d)) { inPole[k] = true; share = 0f; }
                    else if (solids[2].IntersectRay(shadow, out d)) continue;
                    truth[k] = share;
                }

            Func<float[], float> specks = a =>
            {
                double sum = 0.0;
                int n = 0;
                for (int y = 2; y < th - 2; y++)
                    for (int x = 2; x < tw - 2; x++)
                    {
                        if (truth[y * tw + x] < 0f || inPole[y * tw + x]) continue;
                        float mean = 0f;
                        int m = 0;
                        for (int k = 0; k < 25; k++)
                        {
                            int q = (y + k / 5 - 2) * tw + x + k % 5 - 2;
                            if (truth[q] >= 0f && !inPole[q]) { mean += a[q]; m++; }
                        }
                        sum += Math.Abs(a[y * tw + x] - mean / m);
                        n++;
                    }
                return (float)(sum / Math.Max(1, n));
            };
            // The light without the row, a jittered frame each its own.
            var darks = new float[Turns][];
            var opens = new float[Turns][];
            Shader.SetGlobalVector("_RLLampWide", Vector4.zero);
            for (int f = 0; f < Turns; f++)
            {
                Shader.SetGlobalFloat("_RLFrame", f);
                Color[] dark = Draw(cam, buffer, mesh, material, block, lamps, false, target, read, 1f, 0f);
                darks[f] = new float[tw * th];
                opens[f] = new float[tw * th];
                for (int k = 0; k < tw * th; k++) darks[f][k] = dark[k / tw * Step * Width + k % tw * Step].g;
                Color[] off = Draw(cam, buffer, mesh, material, block, lamps, true, target, read, 1f, 0f);
                for (int k = 0; k < tw * th; k++) opens[f][k] = off[k / tw * Step * Width + k % tw * Step].g - darks[f][k];
            }
            Shader.SetGlobalVector("_RLLampWide", wide);
            for (int k = 0; k < tw * th; k++)
                for (int f = 0; f < Turns; f++)
                    if (opens[f][k] < 1e-3f) truth[k] = -1f;
            string truths = null;
            for (int m = 0; m < shaders.Count; m++)
            {
                var frames = new float[Turns][];
                var mean = new float[tw * th];
                for (int f = 0; f < Turns; f++)
                {
                    Shader.SetGlobalFloat("_RLFrame", f);
                    Color[] one = Draw(cam, buffer, mesh, shaders[m], block, lamps, true, target, read, 1f, 0f);
                    frames[f] = new float[tw * th];
                    for (int k = 0; k < tw * th; k++)
                        if (truth[k] >= 0f)
                        {
                            frames[f][k] = (one[k / tw * Step * Width + k % tw * Step].g - darks[f][k]) / opens[f][k];
                            mean[k] += 1f / Turns * frames[f][k];
                        }
                }
                Shader.SetGlobalFloat("_RLFrame", 0f);
                int n = 0, lit = 0, wrong = 0, poles = 0;
                double poleLeft = 0.0;
                double level = 0.0, real = 0.0, error = 0.0, moved = 0.0;
                for (int k = 0; k < tw * th; k++)
                {
                    if (truth[k] < 0f) continue;
                    if (inPole[k]) { poles++; poleLeft += mean[k]; continue; }
                    n++;
                    level += mean[k];
                    real += truth[k];
                    error += Math.Abs(mean[k] - truth[k]);
                    for (int f = 0; f < Turns; f++) moved += 1.0 / Turns * Math.Abs(frames[f][k] - mean[k]);
                    if (truth[k] > 0.999f) { lit++; if (mean[k] < 0.9f) wrong++; }
                }
                if (truths == null) truths = S(specks(truth));
                n = Math.Max(1, n);
                output.AppendLine("wideleaf " + name + " " + m + " " + view.Name + " | " + n + " " + S((float)(level / n)) + " " + S((float)(real / n)) + " | error " + S((float)(error / n)) +
                                  " | specks " + S(specks(frames[0])) + " " + truths + " | frame " + S((float)(moved / n)) + " | lit " + lit + " " + S(lit > 0 ? wrong / (float)lit : 0f) + " | pole " + poles + " " + S(poles > 0 ? (float)(poleLeft / poles) : 0f));
                foreach (string kind in m == 0 ? new[] { "truth", "0" } : new[] { m.ToString() })
                {
                    float[] from = kind == "truth" ? truth : frames[0];
                    var pixels = new Color[tw * th];
                    for (int k = 0; k < pixels.Length; k++)
                        pixels[k] = truth[k] < 0f ? new Color(0f, 0f, 0.3f) : new Color(from[k], from[k], from[k]);
                    var png = new Texture2D(tw, th, TextureFormat.RGB24, false);
                    png.SetPixels(pixels);
                    png.Apply(false);
                    File.WriteAllBytes("lamp-cut-" + name + "-" + view.Name + "-" + kind + ".png", png.EncodeToPNG());
                    UnityEngine.Object.DestroyImmediate(png);
                }
            }
        }

        cam.fieldOfView = fov;
        for (int k = 1; k < shaders.Count; k++) UnityEngine.Object.DestroyImmediate(shaders[k]);
        foreach (GameObject g in made) UnityEngine.Object.DestroyImmediate(g);
        foreach (Mesh m in meshes) UnityEngine.Object.DestroyImmediate(m);
        UnityEngine.Object.DestroyImmediate(bumpy);
    }

    /// <summary>
    /// 2026-12-08: the walk as the TAA shows it. 704 frames (_RLFrame = f &amp; 63, as LightController sets it) of the lamps on the
    /// ground, each made a picture (the light x k / (1 + light x k), the lit ground about 0.6), through a copy of RealLight/Taa's
    /// FragSolver for a still camera (no jitter, no sharpening): the two bilinear taps half a pixel off, the box from them nudged
    /// by 4 x |the 7-tap average - the pixel| in FastToneMap's space, the history clipped to it, blended at 0.99 (Independence's
    /// TaaStillBlend). Over the ground within 7 m of the lamp's foot (seen, lit by it), frames 640..703 (one whole turn of the
    /// frame), against each pixel's mean over those frames (what an ideal average shows):
    ///   raw     |a frame - the mean|                      taa    |the TAA's picture - the mean|
    ///   flick   the TAA's picture's change frame to frame  blobs  |the TAA's error| averaged over 8 x 8-pixel tiles first
    ///           (what reads as blotches; raw's the same of the frames)
    ///   clip    the share of pixels a frame whose history the box clipped        mean   the mean's mean (the shadow's depth)
    /// Also writes UnityProject/lamp-taa-VIEW.png: the TAA's last picture.
    /// </summary>
    private static void TaaStudy(StringBuilder output, string name, string viewName, Camera cam, Vector3 from, Vector3 to, CommandBuffer buffer, Mesh mesh,
                                 Material material, MaterialPropertyBlock block, Lamp[] lamps, RenderTexture target, Texture2D read, float mark, Vector4 wide)
    {
        Aim(cam, from, to);
        Shader.SetGlobalFloat("_RLFrame", 0f);
        Shader.SetGlobalVector("_RLLampWide", Vector4.zero);
        Color[] off = Draw(cam, buffer, mesh, material, block, lamps, true, target, read, 1f, mark);
        Shader.SetGlobalVector("_RLLampWide", wide);
        Vector3 foot = new Vector3(lamps[0].Position.x, 0f, lamps[0].Position.z);
        var receivers = new List<int>();
        var lit = new List<float>();
        for (int y = 1; y < Height - 1; y++)
            for (int x = 1; x < Width - 1; x++)
            {
                Ray r = cam.ScreenPointToRay(new Vector3(x + 0.5f, y + 0.5f, 0f));
                if (r.direction.y > -1e-4f) continue;
                Vector3 p = r.origin + r.direction * (-r.origin.y / r.direction.y);
                if ((p - foot).magnitude > 7f) continue;
                Vector3 toCam = cam.transform.position - p;
                if (Blocked(new Ray(p + Vector3.up * 0.01f, toCam.normalized), toCam.magnitude, WideSeen)) continue;
                if (off[y * Width + x].g < 1e-3f) continue;
                receivers.Add(y * Width + x);
                lit.Add(off[y * Width + x].g);
            }
        if (receivers.Count == 0) { output.AppendLine("widetaa " + name + " " + viewName + " none"); return; }
        lit.Sort();
        float k = 1.5f / Mathf.Max(lit[lit.Count / 2], 1e-6f);

        const int Frames = 704, From = 640;
        // The variant's gamma (LAMP_TAA_GAMMA, 1 unset; a large one: no clip at all, the plain running average).
        string gammaText = System.Environment.GetEnvironmentVariable("LAMP_TAA_GAMMA");
        float gamma = string.IsNullOrEmpty(gammaText) ? 1f : F(gammaText);
        var pics = new float[Frames - From][];
        var outs = new float[Frames - From][];
        var outsVar = new float[Frames - From][];
        float[] pic = new float[Width * Height], history = null, result = new float[Width * Height];
        float[] historyVar = null, resultVar = new float[Width * Height];
        long clipped = 0, counted = 0, clippedVar = 0;
        var isReceiver = new bool[Width * Height];
        foreach (int i in receivers) isReceiver[i] = true;
        int yFrom = receivers[0] / Width, yTo = receivers[receivers.Count - 1] / Width;
        for (int f = 0; f < Frames; f++)
        {
            Shader.SetGlobalFloat("_RLFrame", f & 63);
            Color[] one = Draw(cam, buffer, mesh, material, block, lamps, true, target, read, 1f, mark);
            for (int i = 0; i < pic.Length; i++) { float g = Mathf.Max(one[i].g, 0f) * k; pic[i] = g / (1f + g); }
            if (history == null) { history = (float[])pic.Clone(); historyVar = (float[])pic.Clone(); }
            // The rows on every core (2026-12-24: the same sums, each row its own), only those with receivers.
            var historyNow = history; var historyVarNow = historyVar; var resultNow = result; var resultVarNow = resultVar;
            bool count = f >= From;
            Rows(yFrom, yTo, y =>
            {
                long clippedRow = 0, countedRow = 0, clippedVarRow = 0;
                for (int x = 0; x < Width; x++)
                {
                    int x0 = Mathf.Max(x - 1, 0), x1 = Mathf.Min(x + 1, Width - 1), y0 = Mathf.Max(y - 1, 0), y1 = Mathf.Min(y + 1, Height - 1);
                    float c = pic[y * Width + x];
                    float tl = 0.25f * (pic[y0 * Width + x0] + pic[y0 * Width + x] + pic[y * Width + x0] + c);
                    float br = 0.25f * (c + pic[y * Width + x1] + pic[y1 * Width + x] + pic[y1 * Width + x1]);
                    float avg = (4f * (tl + br) - c) / 7f;
                    float tA = avg / (avg + 1f), tC = c / (c + 1f), tTl = tl / (tl + 1f), tBr = br / (br + 1f);
                    float nudge = 4f * Mathf.Abs(tA - tC);
                    float lo = Mathf.Min(tTl, tBr) - nudge, hi = Mathf.Max(tTl, tBr) + nudge;
                    float h = historyNow[y * Width + x];
                    float tH = h / (h + 1f);
                    float tHc = Mathf.Clamp(tH, lo, hi);
                    if (count && isReceiver[y * Width + x]) { countedRow++; if (tHc != tH) clippedRow++; }
                    float t = Mathf.Lerp(tC, tHc, 0.99f);
                    resultNow[y * Width + x] = t / (1f - t);
                    // The variant: a 3 x 3 neighbourhood's mean +- its spread (variance clipping, Salvi 2016), gamma 1.
                    float s1 = 0f, s2 = 0f;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            float v = pic[Mathf.Clamp(y + dy, 0, Height - 1) * Width + Mathf.Clamp(x + dx, 0, Width - 1)];
                            v = v / (v + 1f);
                            s1 += v; s2 += v * v;
                        }
                    float mu = s1 / 9f, sigma = Mathf.Sqrt(Mathf.Max(s2 / 9f - mu * mu, 0f));
                    float hv = historyVarNow[y * Width + x];
                    float tHv = hv / (hv + 1f);
                    float tHvc = Mathf.Clamp(tHv, mu - gamma * sigma, mu + gamma * sigma);
                    if (count && isReceiver[y * Width + x] && tHvc != tHv) clippedVarRow++;
                    float tv = Mathf.Lerp(tC, tHvc, 0.99f);
                    resultVarNow[y * Width + x] = tv / (1f - tv);
                }
                System.Threading.Interlocked.Add(ref clipped, clippedRow);
                System.Threading.Interlocked.Add(ref counted, countedRow);
                System.Threading.Interlocked.Add(ref clippedVar, clippedVarRow);
            });
            float[] swap = history; history = result; result = swap;
            swap = historyVar; historyVar = resultVar; resultVar = swap;
            if (f >= From)
            {
                pics[f - From] = (float[])pic.Clone();
                outs[f - From] = (float[])history.Clone();
                outsVar[f - From] = (float[])historyVar.Clone();
            }
        }
        Shader.SetGlobalFloat("_RLFrame", 0f);

        int n = Frames - From;
        Report(output, name, viewName, "widetaa", receivers, isReceiver, pics, outs, n, clipped, counted);
        Report(output, name, viewName, "widetaavar", receivers, isReceiver, pics, outsVar, n, clippedVar, counted);

        var png = new Texture2D(Width, Height, TextureFormat.RGB24, false);
        var pixels = new Color[Width * Height];
        foreach (var shot in new[] { new { Tag = "", Out = outs }, new { Tag = "-var", Out = outsVar } })
        {
            float[] last = shot.Out[n - 1];
            for (int i = 0; i < pixels.Length; i++) { float v = Mathf.Clamp01(last[i]); pixels[i] = new Color(v, v, v); }
            png.SetPixels(pixels);
            png.Apply(false);
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(System.IO.Directory.GetCurrentDirectory(), "lamp-taa-" + viewName + shot.Tag + ".png"), png.EncodeToPNG());
        }
        UnityEngine.Object.DestroyImmediate(png);
    }

    /// <summary>The rows from..to (both in) over the machine's cores, back when all are done.</summary>
    private static void Rows(int from, int to, Action<int> row)
    {
        int workers = Math.Max(1, Math.Min(8, Environment.ProcessorCount - 2)), left = workers, next = from - 1;
        Exception failed = null;
        using (var done = new System.Threading.ManualResetEvent(false))
        {
            for (int w = 0; w < workers; w++)
                System.Threading.ThreadPool.QueueUserWorkItem(_ =>
                {
                    try
                    {
                        for (int y = System.Threading.Interlocked.Increment(ref next); y <= to; y = System.Threading.Interlocked.Increment(ref next))
                            row(y);
                    }
                    catch (Exception e) { failed = e; }
                    if (System.Threading.Interlocked.Decrement(ref left) == 0)
                        done.Set();
                });
            done.WaitOne();
        }
        if (failed != null)
            throw failed;
    }

    private static void Report(StringBuilder output, string name, string viewName, string tag, List<int> receivers, bool[] isReceiver,
                               float[][] pics, float[][] outs, int n, long clipped, long counted)
    {
        double raw = 0, taa = 0, flick = 0, meanAll = 0;
        var mean = new float[Width * Height];
        foreach (int i in receivers)
        {
            float m = 0f;
            for (int f = 0; f < n; f++) m += pics[f][i];
            mean[i] = m / n;
            meanAll += mean[i];
            for (int f = 0; f < n; f++)
            {
                raw += Mathf.Abs(pics[f][i] - mean[i]);
                taa += Mathf.Abs(outs[f][i] - mean[i]);
                if (f > 0) flick += Mathf.Abs(outs[f][i] - outs[f - 1][i]);
            }
        }
        int cnt = receivers.Count;
        // The grain of a still picture: each receiver against its four neighbours' mean (receivers all), of the frames' mean
        // (what a perfect average shows: a dotted shadow here is in the walk's sampling, not the TAA's) and of the TAA's last.
        double grainMean = 0, grainShown = 0;
        int grainCount = 0;
        float[] lastOut = outs[n - 1];
        foreach (int i in receivers)
        {
            if (i - Width < 0 || i + Width >= isReceiver.Length || !isReceiver[i - 1] || !isReceiver[i + 1] || !isReceiver[i - Width] || !isReceiver[i + Width]) continue;
            grainMean += Mathf.Abs(mean[i] - 0.25f * (mean[i - 1] + mean[i + 1] + mean[i - Width] + mean[i + Width]));
            grainShown += Mathf.Abs(lastOut[i] - 0.25f * (lastOut[i - 1] + lastOut[i + 1] + lastOut[i - Width] + lastOut[i + Width]));
            grainCount++;
        }
        // 8 x 8 tiles: each frame's error averaged over a tile's receivers (16 at least), then |that| averaged.
        double blobsRaw = 0, blobsTaa = 0;
        int tiles = 0;
        for (int ty = 0; ty < Height / 8; ty++)
            for (int tx = 0; tx < Width / 8; tx++)
            {
                var inTile = new List<int>();
                for (int y = ty * 8; y < ty * 8 + 8; y++)
                    for (int x = tx * 8; x < tx * 8 + 8; x++)
                        if (isReceiver[y * Width + x]) inTile.Add(y * Width + x);
                if (inTile.Count < 16) continue;
                tiles++;
                for (int f = 0; f < n; f++)
                {
                    float er = 0f, et = 0f;
                    foreach (int i in inTile) { er += pics[f][i] - mean[i]; et += outs[f][i] - mean[i]; }
                    blobsRaw += Mathf.Abs(er / inTile.Count) / n;
                    blobsTaa += Mathf.Abs(et / inTile.Count) / n;
                }
            }
        output.AppendLine(tag + " " + name + " " + viewName + " receivers " + cnt + " mean " + S((float)(meanAll / cnt)) +
                          " raw " + S((float)(raw / cnt / n)) + " taa " + S((float)(taa / cnt / n)) + " flick " + S((float)(flick / cnt / (n - 1))) +
                          " blobs " + S((float)(blobsRaw / Mathf.Max(tiles, 1))) + " " + S((float)(blobsTaa / Mathf.Max(tiles, 1))) +
                          " clip " + S((float)clipped / Mathf.Max(counted, 1)) +
                          " grain " + S((float)(grainMean / Mathf.Max(grainCount, 1))) + " " + S((float)(grainShown / Mathf.Max(grainCount, 1))));
    }

    // ---- Shadows from headlights (2026-12-02, the row HeadlightShadows) ------------------------------------------
    // Three headlights 0.7 m over open ground at x -90 (z -80: a car-sized box 6 m ahead; z -50: a 0.15 m pole 4 m ahead, 3 m
    // tall; z -20: nothing ahead), aimed along +x and 0.09 down (the game's dip), 40 degrees across, leak 0.1, range 25 m, each on
    // the front of its own car, INSIDE it as the game puts it (half a metre inside its mesh's front: Lamps.HeadStop): a body 4.4 x
    // 1.2 x 1.8 m from 0.25 m up, its front 0.5 m ahead of the lamp, and a bumper 0.2..0.5 m up to 0.7 m ahead. The own cars hide
    // the ground from the camera (WideSeen) but are never casters in the truth (the walk keeps them out by design).
    // One lamp drawn a view. Receivers: every second ground pixel seen, inside 18 degrees of the beam's axis, 1.6 m .. 90% of the
    // range from the lamp, lit; the truth by a ray from each to its lamp (WideCasters: 0 the box, 1 the pole).
    private static void RunHead(List<string[]> heads, Material white, StringBuilder output, Vector4 lampsGlobal, float leaf,
                                Camera cam, CommandBuffer buffer, Mesh mesh, Material material, MaterialPropertyBlock block, RenderTexture target, Texture2D read)
    {
        var made = new List<GameObject>();
        WideSeen.Clear();
        WideCasters.Clear();
        var at = new[] { new Vector3(-90f, 0.7f, -80f), new Vector3(-90f, 0.7f, -50f), new Vector3(-90f, 0.7f, -20f) };
        foreach (Vector3 l in at)
        {
            foreach (Bounds b in new[] { new Bounds(new Vector3(l.x + 0.5f - 2.2f, 0.85f, l.z), new Vector3(4.4f, 1.2f, 1.8f)),
                                         new Bounds(new Vector3(l.x + 0.4f, 0.35f, l.z), new Vector3(0.6f, 0.3f, 1.8f)) })
            {
                made.Add(Box("head own car", white, b.center, b.size));
                WideSeen.Add(b);
            }
        }
        foreach (Bounds b in new[] { new Bounds(new Vector3(at[0].x + 6f + 2.2f, 0.75f, at[0].z), new Vector3(4.4f, 1.5f, 1.8f)),
                                     new Bounds(new Vector3(at[1].x + 4f, 1.5f, at[1].z), new Vector3(0.15f, 3f, 0.15f)) })
        {
            made.Add(Box("head caster", white, b.center, b.size));
            WideSeen.Add(b);
            WideCasters.Add(b);
        }

        Vector3 aim = new Vector3(1f, -0.09f, 0f).normalized;
        float cos20 = Mathf.Cos(20f * Mathf.Deg2Rad);
        var lamps = new Lamp[at.Length];
        for (int i = 0; i < at.Length; i++)
            lamps[i] = new Lamp { Position = at[i], Direction = aim, Range = 25f, Cos = -cos20, Leak = 0.1f, Colour = Color.white * 5f };

        Shader.SetGlobalVector("_RLLamps", new Vector4(1f, lampsGlobal.y, lampsGlobal.z, 1f));
        Shader.SetGlobalFloat("_RLLampGain", 1f);
        Shader.SetGlobalFloat("_RLLampReach", 1f);
        Shader.SetGlobalFloat("_RLLampCarReach", 1f);
        Shader.SetGlobalFloat("_RLLampBeam", 0.8f);
        Shader.SetGlobalFloat("_RLLampSpill", 0.75f);
        Shader.EnableKeyword("SHADING");
        Shader.DisableKeyword("SNOW_ON");

        // lamp: which; box: the near road's end along the beam (the "between" receivers): the box's near face, short of the pole,
        // else 6 m (where the car's own front could reach: the whole beam's mean would hide it).
        var views = new[]
        {
            new { Name = "boxside", Lamp = 0, From = at[0] + new Vector3(3f, 6f, 12f), To = at[0] + new Vector3(9f, 0f, 0f), Box = 6f },
            new { Name = "boxbehind", Lamp = 0, From = at[0] + new Vector3(-12f, 2.5f, 0.3f), To = at[0] + new Vector3(8f, 0f, 0f), Box = 6f },
            new { Name = "poleside", Lamp = 1, From = at[1] + new Vector3(3f, 6f, 10f), To = at[1] + new Vector3(7f, 0f, 0f), Box = 3.5f },
            new { Name = "polebehind", Lamp = 1, From = at[1] + new Vector3(-12f, 2.5f, 0.3f), To = at[1] + new Vector3(8f, 0f, 0f), Box = 3.5f },
            new { Name = "front", Lamp = 2, From = at[2] + new Vector3(22f, 4f, 3f), To = at[2] + new Vector3(6f, 0f, 0f), Box = 6f },
            new { Name = "side", Lamp = 2, From = at[2] + new Vector3(8f, 3f, 14f), To = at[2] + new Vector3(8f, 0f, 0f), Box = 6f },
            new { Name = "above", Lamp = 2, From = at[2] + new Vector3(6f, 25f, 0.5f), To = at[2] + new Vector3(6f, 0f, 0f), Box = 6f },
            new { Name = "behindlow", Lamp = 2, From = at[2] + new Vector3(-10f, 1.8f, 0.3f), To = at[2] + new Vector3(10f, 0f, 0f), Box = 6f },
            new { Name = "behindhigh", Lamp = 2, From = at[2] + new Vector3(-9f, 8f, 0.3f), To = at[2] + new Vector3(8f, 0f, 0f), Box = 6f },
            // Far behind: the walk's thickness grows with the distance (1% of it), so a far camera is where its own car could pass.
            new { Name = "behind30", Lamp = 2, From = at[2] + new Vector3(-30f, 6f, 0.3f), To = at[2] + new Vector3(8f, 0f, 0f), Box = 6f },
            new { Name = "behindfar", Lamp = 2, From = at[2] + new Vector3(-120f, 12f, 0.3f), To = at[2] + new Vector3(8f, 0f, 0f), Box = 6f },
        };

        foreach (string[] h in heads)
        {
            // head <name> <strength> <mark> <stop> <face> <soft> <steps> <edge> <shade up> <side> <down>
            float strength = F(h[2]), mark = F(h[3]);
            var head = new Vector4(strength, F(h[4]), F(h[5]), F(h[6]));
            // The street lamps' row off (its steps, turn and edge as the mod always sets them), the night's shade its cull's.
            var wide = new Vector4(0f, 1f, F(h[7]), F(h[8]));
            Shader.SetGlobalVector("_RLLampShadow", new Vector4(1f, 0f, 48f, leaf));
            Shader.SetGlobalVector("_RLLampWide", wide);
            Shader.SetGlobalVector("_RLLampWideMore", new Vector4(F(h[9]), F(h[10]), F(h[11]), 0.3f));
            // 2026-12-24, LAMP_BENCH_PARTS cost: 96 headlights at 4K without the row and with it, this shader and the copy LampsAB1.
            if (h[1] == "h100" && Part("cost"))
            {
                Shader copy = Shader.Find("Hidden/RealLightBench/LampsAB1");
                Material other1 = copy != null ? new Material(copy) : null;
                if (other1 != null) other1.EnableKeyword("MULTI_INSTANCE");
                var big = new RenderTexture(3840, 2160, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
                RenderTexture before = cam.targetTexture;
                cam.targetTexture = big;
                foreach (var view in views)
                {
                    if (view.Name != "poleside" && view.Name != "behindlow" && view.Name != "boxside")
                        continue;
                    Aim(cam, view.From, view.To);
                    var ms = new[] { float.MaxValue, float.MaxValue, float.MaxValue };
                    bool mapOn = _mapOn;
                    for (int round = 0; round < 7; round++)
                        for (int k = 0; k < (other1 != null ? 3 : 2); k++)
                        {
                            _mapOn = mapOn && k == 1;
                            Shader.SetGlobalVector("_RLLampHead", k == 0 ? Vector4.zero : head);
                            ms[k] = Mathf.Min(ms[k], Timed(cam, buffer, mesh, k == 2 ? other1 : material, block, lamps, big, read, wide, mark));
                        }
                    _mapOn = mapOn;
                    output.AppendLine("headcost " + view.Name + " off " + ms[0].ToString("0.0") + " on " + ms[1].ToString("0.0") + (other1 != null ? " copy " + ms[2].ToString("0.0") : ""));
                }
                cam.targetTexture = before;
                UnityEngine.Object.DestroyImmediate(big);
                if (other1 != null) UnityEngine.Object.DestroyImmediate(other1);
            }
            foreach (var view in views)
            {
                // The tail light: a tail light's leak (none) + its mark.
                Lamp lamp = lamps[view.Lamp];
                if (mark >= 3.5f && mark < 5.5f) lamp.Leak = 0f;
                var one = new[] { lamp };
                Aim(cam, view.From, view.To);
                Shader.SetGlobalFloat("_RLFrame", 0f);
                Shader.SetGlobalVector("_RLLampHead", Vector4.zero);
                Color[] dark = Draw(cam, buffer, mesh, material, block, one, false, target, read, 1f, mark);
                Color[] off = Draw(cam, buffer, mesh, material, block, one, true, target, read, 1f, mark);
                Shader.SetGlobalVector("_RLLampHead", head);
                Color[] on = Draw(cam, buffer, mesh, material, block, one, true, target, read, 1f, mark);
                Shader.SetGlobalFloat("_RLFrame", 37f);
                Color[] other = Draw(cam, buffer, mesh, material, block, one, true, target, read, 1f, mark);
                Shader.SetGlobalFloat("_RLFrame", 0f);
                // Where the lamp's own pixel is: covered by its car's body (the surface there nearer the camera than the lamp)?
                Vector3 sp = cam.WorldToScreenPoint(lamp.Position);
                float toLamp = (lamp.Position - cam.transform.position).magnitude;
                bool covered = Blocked(new Ray(cam.transform.position, (lamp.Position - cam.transform.position).normalized), toLamp - 0.05f, WideSeen);
                output.AppendLine("headstat " + h[1] + " " + view.Name + " " + HeadStats(cam, Width, Height, dark, off, on, other, lamp, view.Box) +
                                  " lampcovered " + (covered ? 1 : 0) + " onscreen " + (sp.z > 0f && sp.x >= 0f && sp.y >= 0f && sp.x < Width && sp.y < Height ? 1 : 0));

                // Dynamic Resolution (root CLAUDE.md), the box view at full strength: into a smaller and a larger target, twice, after
                // another size -- the target swapped at onPreCull (Swapped) and set before Render() as Dynamic Resolution and Lumina do.
                if (view.Name == "boxside" && strength > 0f && mark > 0f && (mark < 3.5f || mark >= 5.5f) && head.z > -100f && head.y > 1f)
                {
                    foreach (var probe in new[] { new { Name = "small", W = 768, H = 576, Twice = false, Before = 0 },
                                                  new { Name = "large", W = 1536, H = 1152, Twice = false, Before = 0 },
                                                  new { Name = "twice", W = Width, H = Height, Twice = true, Before = 0 },
                                                  new { Name = "resized", W = Width, H = Height, Twice = false, Before = 768 } })
                    {
                        foreach (bool direct in new[] { false, true })
                        {
                            var rt = new RenderTexture(probe.W, probe.H, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
                            var rtRead = new Texture2D(probe.W, probe.H, TextureFormat.RGBAFloat, false, true);
                            RenderTexture before = probe.Before > 0 ? new RenderTexture(probe.Before, probe.Before * 3 / 4, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear) : null;
                            Shader.SetGlobalVector("_RLLampHead", Vector4.zero);
                            Color[] pd = direct ? Direct(cam, buffer, mesh, material, block, one, false, rt, rtRead, mark, false, null)
                                                : Swapped(cam, buffer, mesh, material, block, one, false, rt, rtRead, mark, false, null);
                            Color[] po = direct ? Direct(cam, buffer, mesh, material, block, one, true, rt, rtRead, mark, false, null)
                                                : Swapped(cam, buffer, mesh, material, block, one, true, rt, rtRead, mark, false, null);
                            Shader.SetGlobalVector("_RLLampHead", head);
                            Color[] pn = direct ? Direct(cam, buffer, mesh, material, block, one, true, rt, rtRead, mark, probe.Twice, before)
                                                : Swapped(cam, buffer, mesh, material, block, one, true, rt, rtRead, mark, probe.Twice, before);
                            output.AppendLine("headdr " + h[1] + " " + probe.Name + (direct ? "-direct" : "-precull") + " " + probe.W + "x" + probe.H + " " +
                                              HeadStats(cam, probe.W, probe.H, pd, po, pn, pn, lamp, view.Box));
                            UnityEngine.Object.DestroyImmediate(rt);
                            UnityEngine.Object.DestroyImmediate(rtRead);
                            if (before != null) UnityEngine.Object.DestroyImmediate(before);
                        }
                    }
                }
            }
        }

        Shader.SetGlobalVector("_RLLampHead", Vector4.zero);
        Shader.SetGlobalVector("_RLLampWide", Vector4.zero);
        Shader.SetGlobalVector("_RLLampWideMore", Vector4.zero);
        foreach (GameObject g in made)
            UnityEngine.Object.DestroyImmediate(g);
        WideSeen.Clear();
        WideCasters.Clear();
    }

    /// <summary>
    /// A headlight's receivers (RunHead): n, the truth's shadowed share, the lit ground's mean (on / off) and the share of it
    /// darkened over 10%, the mean between the lamp and the box (n), the mean inside the truth's shadow and the share of it read
    /// in shadow (under half), the share moving over 2% at another frame, inside by caster (box n, pole n) and by the distance from
    /// the lamp (4-8, 8-12, 12-22.5 m: n each). "stale": the target was not drawn.
    /// </summary>
    private static string HeadStats(Camera cam, int w, int h, Color[] dark, Color[] off, Color[] on, Color[] other, Lamp lamp, float boxNear)
    {
        int n = 0, litN = 0, falseN = 0, inN = 0, shadowN = 0, movedN = 0, betweenN = 0;
        double litSum = 0.0, inSum = 0.0, betweenSum = 0.0;
        var kindN = new int[2];
        var kindSum = new double[2];
        var bandN = new int[3];
        var bandSum = new double[3];
        bool stale = false;
        float cosIn = Mathf.Cos(18f * Mathf.Deg2Rad);
        for (int y = 1; y < h - 1; y += 2)
            for (int x = 1; x < w - 1; x += 2)
            {
                int k = y * w + x;
                if (on[k].r < -0.5f || off[k].r < -0.5f) { stale = true; continue; }
                Ray ray = cam.ViewportPointToRay(new Vector3((x + 0.5f) / w, (y + 0.5f) / h, 0f));
                if (ray.direction.y >= -1e-4f)
                    continue;
                float tg = -ray.origin.y / ray.direction.y;
                Vector3 p = ray.origin + ray.direction * tg;
                if (Blocked(ray, tg, WideSeen))
                    continue;
                Vector3 fromLamp = p - lamp.Position;
                float d = fromLamp.magnitude;
                if (d < 1.6f || d > 0.9f * lamp.Range || Vector3.Dot(fromLamp / d, lamp.Direction) < cosIn)
                    continue;
                float base0 = off[k].g - dark[k].g;
                if (base0 < 1e-3f)
                    continue;
                n++;
                float ratio = (on[k].g - dark[k].g) / base0;
                int kind = Caster(new Ray(p + Vector3.up * 0.02f, -fromLamp / d), d - 0.35f);
                if (kind >= 0)
                {
                    inN++; inSum += ratio;
                    kindN[kind % 2]++; kindSum[kind % 2] += ratio;
                    int band = d < 8f ? 0 : (d < 12f ? 1 : 2);
                    bandN[band]++; bandSum[band] += ratio;
                    if (ratio < 0.5f) shadowN++;
                }
                else
                {
                    litN++; litSum += ratio;
                    if (ratio < 0.9f) falseN++;
                    if (boxNear > 0f && Vector3.Dot(fromLamp, lamp.Direction) < boxNear) { betweenN++; betweenSum += ratio; }
                }
                if (Mathf.Abs(other[k].g - on[k].g) > 0.02f * base0) movedN++;
            }
        Func<double, int, float> mean = (s, c) => c > 0 ? (float)(s / c) : 1f;
        return n + " " + S(n > 0 ? (float)inN / n : 0f) + " " + S(mean(litSum, litN)) + " " + S(litN > 0 ? (float)falseN / litN : 0f) + " " +
               S(mean(betweenSum, betweenN)) + " " + betweenN + " " + S(mean(inSum, inN)) + " " + S(inN > 0 ? (float)shadowN / inN : 0f) + " " +
               S(n > 0 ? (float)movedN / n : 0f) + " kinds " + kindN[0] + " " + S(mean(kindSum[0], kindN[0])) + " " + kindN[1] + " " + S(mean(kindSum[1], kindN[1])) +
               " bands " + bandN[0] + " " + S(mean(bandSum[0], bandN[0])) + " " + bandN[1] + " " + S(mean(bandSum[1], bandN[1])) + " " + bandN[2] + " " + S(mean(bandSum[2], bandN[2])) +
               (stale ? " stale" : "");
    }

    /// <summary>
    /// The camera drawn into <paramref name="rt"/> as Dynamic Resolution and Lumina draw the game's camera (decompiled 2026-12-02,
    /// tools\test-dr-camera.ps1): its target set BEFORE Render(), its own back after; twice in a row; or a render into
    /// <paramref name="before"/> first (a size change between frames).
    /// </summary>
    private static Color[] Direct(Camera cam, CommandBuffer buffer, Mesh mesh, Material material, MaterialPropertyBlock block, Lamp[] lamps, bool on,
                                  RenderTexture rt, Texture2D read, float mark, bool twice, RenderTexture before)
    {
        var pos = new Vector4[32];
        var dir = new Vector4[32];
        var colour = new Vector4[32];
        for (int i = 0; i < lamps.Length; i++)
        {
            Lamp l = lamps[i];
            pos[i] = new Vector4(l.Position.x, l.Position.y, l.Position.z, l.Range);
            dir[i] = new Vector4(l.Direction.x, l.Direction.y, l.Direction.z, l.Cos);
            colour[i] = on ? new Vector4(l.Colour.r, l.Colour.g, l.Colour.b, MarkedLeak(l.Leak, mark)) : Vector4.zero;
        }
        block.Clear();
        block.SetVectorArray("_LightPos", pos);
        block.SetVectorArray("_LightDir", dir);
        block.SetVectorArray("_LightColor", colour);
        buffer.Clear();
        buffer.DrawMesh(mesh, Matrix4x4.identity, material, 0, 0, block);

        RenderTexture own = cam.targetTexture;
        try
        {
            RenderTexture.active = rt;
            GL.Clear(true, true, new Color(-7f, -7f, -7f, 1f));
            RenderTexture.active = null;
            if (before != null)
            {
                cam.targetTexture = before;
                cam.Render();
            }
            cam.targetTexture = rt;
            cam.Render();
            if (twice)
                cam.Render();
        }
        finally
        {
            cam.targetTexture = own;
        }

        RenderTexture.active = rt;
        read.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0, false);
        read.Apply(false);
        RenderTexture.active = null;
        return read.GetPixels();
    }

    // ---- Cinematic's wall wash (2026-11-19, Lamps.Wash) ---------------------------------------------------------
    // On the bench's wall (x 0, facing +x; each scene out of the others' reach) and ground, the lamps as the game's: Lamp reach 200%, brightness 65%,
    // Spot edge 80%, spill kept 25%, the falloff Light and Shade's. A narrow downlight 0.3 m off the wall at 28 m (the
    // game's Flood Light Short: half angle 40, range 10, intensity 8, leak 0.5), a narrow spot facing the wall from
    // 6 m, a wide street lamp (half angle 75, range 30) 4 m off the wall, a narrow spot 6 m over open ground; in the
    // box case a ledge 0.6 m out at 20 m between the downlight and the wall below it. Every point's reading (lit less
    // dark) and each lamp's geometry: "washpt" lines, held against Lamps.Wash by tools\lamp-bench.ps1.
    private static void RunWash(List<string[]> washes, Material white, StringBuilder output, Vector4 lampsGlobal, float leaf,
                                Camera cam, CommandBuffer buffer, Mesh mesh, Material material, Material groupMaterial, MaterialPropertyBlock block,
                                RenderTexture target, Texture2D read)
    {
        float cos40 = Mathf.Cos(40f * Mathf.Deg2Rad), cos75 = Mathf.Cos(75f * Mathf.Deg2Rad);
        var lamps = new[]
        {
            new Lamp { Position = new Vector3(0.3f, 28f, -45f), Direction = Vector3.down, Range = 10f, Cos = -cos40, Leak = 0.5f, Colour = Color.white * 8f },
            new Lamp { Position = new Vector3(6f, 5f, 40f), Direction = Vector3.left, Range = 10f, Cos = -cos40, Leak = 0.5f, Colour = Color.white * 8f },
            new Lamp { Position = new Vector3(4f, 8f, 10f), Direction = Vector3.down, Range = 30f, Cos = -cos75, Leak = 0.5f, Colour = Color.white * 4f },
            new Lamp { Position = new Vector3(60f, 6f, -60f), Direction = Vector3.down, Range = 10f, Cos = -cos40, Leak = 0.5f, Colour = Color.white * 8f },
        };

        var points = new List<Point>();
        foreach (float d in new[] { 1f, 2f, 4f, 7f, 10f, 13f, 16f, 19f, 22f, 25f, 27f })
            points.Add(new Point { Name = "fin-d" + d.ToString("0", CultureInfo.InvariantCulture), At = new Vector3(0f, 28f - d, -45f), Normal = Vector3.right });
        for (int dy = -3; dy <= 3; dy += 2)
            for (int dz = -3; dz <= 3; dz += 2)
                points.Add(new Point { Name = "facing-y" + dy + "z" + dz, At = new Vector3(0f, 5f + dy, 40f + dz), Normal = Vector3.right });
        for (int y = 1; y <= 7; y += 2)
            for (int z = -12; z <= 12; z += 4)
                points.Add(new Point { Name = "streetwall-y" + y + "z" + z, At = new Vector3(0f, y, 10f + z), Normal = Vector3.right });
        for (int x = 1; x <= 13; x += 2)
            points.Add(new Point { Name = "streetground-x" + x, At = new Vector3(4f + x, 0f, 10f), Normal = Vector3.up });
        for (int x = 0; x <= 8; x++)
            points.Add(new Point { Name = "spotground-x" + x, At = new Vector3(60f + x, 0f, -60f), Normal = Vector3.up });

        var views = new[]
        {
            new { Name = "fin", From = new Vector3(30f, 15f, -45f), To = new Vector3(0f, 15f, -45f), Like = "fin" },
            new { Name = "facing", From = new Vector3(14f, 5f, 40f), To = new Vector3(0f, 5f, 40f), Like = "facing" },
            new { Name = "street", From = new Vector3(22f, 7f, 10f), To = new Vector3(0f, 3f, 10f), Like = "street" },
            new { Name = "spotground", From = new Vector3(70f, 10f, -50f), To = new Vector3(63f, 0f, -60f), Like = "spotground" },
        };

        GameObject box = Box("wash ledge", white, new Vector3(0.3f, 20f, -45f), new Vector3(0.6f, 0.2f, 4f));
        Shader.SetGlobalVector("_RLLamps", new Vector4(1f, lampsGlobal.y, lampsGlobal.z, 1f));
        Shader.SetGlobalFloat("_RLLampGain", 0.65f);
        Shader.SetGlobalFloat("_RLLampReach", 4f);
        Shader.SetGlobalFloat("_RLLampCarReach", 4f);
        Shader.SetGlobalFloat("_RLLampBeam", 0.8f);
        Shader.SetGlobalFloat("_RLLampSpill", 0.75f);
        Shader.SetGlobalVector("_RLLampWide", Vector4.zero);
        Shader.SetGlobalFloat("_RLFrame", 0f);
        Shader.EnableKeyword("SHADING");
        Shader.DisableKeyword("SNOW_ON");

        foreach (string[] w in washes)
        {
            // wash <name> <style> <spot shadows 0|1> <box 0|1> <group 0|1>
            float style = F(w[2]);
            bool shadows = w[3] == "1", group = w[5] == "1";
            box.SetActive(w[4] == "1");
            Shader.SetGlobalVector("_RLLampShadow", new Vector4(shadows ? 1f : 0f, Mathf.Cos(50f * Mathf.Deg2Rad), 48f, leaf));
            foreach (var view in views)
            {
                Aim(cam, view.From, view.To);
                Shader.SetGlobalFloat("_RLLightStyle", 0f);
                Color[] dark = group ? DrawGroup(cam, buffer, groupMaterial, lamps, false, target, read)
                                     : Draw(cam, buffer, mesh, material, block, lamps, false, target, read, 2f, 0f);
                Shader.SetGlobalFloat("_RLLightStyle", style);
                Color[] lit = group ? DrawGroup(cam, buffer, groupMaterial, lamps, true, target, read)
                                    : Draw(cam, buffer, mesh, material, block, lamps, true, target, read, 2f, 0f);
                foreach (Point pt in points)
                {
                    if (!pt.Name.StartsWith(view.Like))
                        continue;
                    Vector3 screen = cam.WorldToScreenPoint(pt.At);
                    if (screen.z <= cam.nearClipPlane || screen.x < 4 || screen.y < 4 || screen.x > Width - 5 || screen.y > Height - 5)
                        continue;
                    Color m = Around(lit, screen) - Around(dark, screen);
                    output.AppendLine("washpt " + w[1] + " " + view.Name + " " + pt.Name + " | " + S(m.r) + " " + S(m.g) + " " + S(m.b) + " |" + Geometry(pt, lamps));
                }

                // Dynamic Resolution on the fin (the root CLAUDE.md): a target smaller and one larger than the camera's, set at
                // onPreCull and cleared after its render; the camera rendered twice; a render into another size first.
                if (view.Name == "fin" && style > 0f && !group && !shadows)
                {
                    foreach (var probe in new[] { new { Name = "small", W = 768, H = 576, Twice = false, Before = 0 },
                                                  new { Name = "large", W = 1536, H = 1152, Twice = false, Before = 0 },
                                                  new { Name = "twice", W = Width, H = Height, Twice = true, Before = 0 },
                                                  new { Name = "resized", W = Width, H = Height, Twice = false, Before = 768 } })
                    {
                        var rt = new RenderTexture(probe.W, probe.H, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
                        var rtRead = new Texture2D(probe.W, probe.H, TextureFormat.RGBAFloat, false, true);
                        RenderTexture before = probe.Before > 0 ? new RenderTexture(probe.Before, probe.Before * 3 / 4, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear) : null;
                        Shader.SetGlobalFloat("_RLLightStyle", 0f);
                        Color[] pd = Swapped(cam, buffer, mesh, material, block, Reached(lamps, 2f), false, rt, rtRead, 0f, false, null);
                        Shader.SetGlobalFloat("_RLLightStyle", style);
                        Color[] pl = Swapped(cam, buffer, mesh, material, block, Reached(lamps, 2f), true, rt, rtRead, 0f, probe.Twice, before);
                        var line = new StringBuilder("washdr " + w[1] + " " + probe.Name + " " + probe.W + "x" + probe.H + " |");
                        foreach (Point pt in points)
                        {
                            if (!pt.Name.StartsWith("fin"))
                                continue;
                            Vector3 vp = cam.WorldToViewportPoint(pt.At);
                            var sp = new Vector3(vp.x * probe.W, vp.y * probe.H, vp.z);
                            Color m = AroundIn(pl, probe.W, probe.H, sp) - AroundIn(pd, probe.W, probe.H, sp);
                            line.Append(" " + pt.Name + " " + S(m.g) + (pl[0].r < -0.5f ? " stale" : ""));
                        }
                        output.AppendLine(line.ToString());
                        UnityEngine.Object.DestroyImmediate(rt);
                        UnityEngine.Object.DestroyImmediate(rtRead);
                        if (before != null) UnityEngine.Object.DestroyImmediate(before);
                    }
                }
            }
        }

        Shader.SetGlobalFloat("_RLLightStyle", 0f);
        UnityEngine.Object.DestroyImmediate(box);
    }

    /// <summary>The lamps with their range drawn x reach (Draw's way, for Swapped, which takes the range as given).</summary>
    private static Lamp[] Reached(Lamp[] lamps, float reach)
    {
        var o = new Lamp[lamps.Length];
        for (int i = 0; i < lamps.Length; i++)
        {
            o[i] = lamps[i];
            o[i].Range = lamps[i].Range * reach;
        }
        return o;
    }

    /// <summary>Each lamp as lamp-bench.ps1 reads it: d / its range, N.L, spot dot, -cos, leak, colour r g b, the receiver's |n.y|.</summary>
    private static string Geometry(Point pt, Lamp[] lamps)
    {
        var line = new StringBuilder();
        foreach (Lamp lamp in lamps)
        {
            Vector3 toLamp = lamp.Position - pt.At;
            Vector3 l = toLamp.normalized;
            line.Append(" " + S(toLamp.magnitude / lamp.Range) + " " + S(Vector3.Dot(l, pt.Normal)) + " " + S(Vector3.Dot(l, lamp.Direction)) + " " +
                        S(lamp.Cos) + " " + S(lamp.Leak) + " " + S(lamp.Colour.r) + " " + S(lamp.Colour.g) + " " + S(lamp.Colour.b) + " " + S(Mathf.Abs(pt.Normal.y)) + " ;");
        }
        return line.ToString();
    }

    /// <summary>Around, in a target of any size.</summary>
    private static Color AroundIn(Color[] pixels, int w, int h, Vector3 screen)
    {
        float fx = Mathf.Clamp(screen.x - 0.5f, 0f, w - 2.001f), fy = Mathf.Clamp(screen.y - 0.5f, 0f, h - 2.001f);
        int x0 = Mathf.FloorToInt(fx), y0 = Mathf.FloorToInt(fy);
        float tx = fx - x0, ty = fy - y0;
        Color a = Color.Lerp(pixels[y0 * w + x0], pixels[y0 * w + x0 + 1], tx);
        Color b = Color.Lerp(pixels[(y0 + 1) * w + x0], pixels[(y0 + 1) * w + x0 + 1], tx);
        return Color.Lerp(a, b, ty);
    }

    private static void Aim(Camera cam, Vector3 from, Vector3 to)
    {
        cam.transform.position = from;
        cam.transform.LookAt(to);
        Shader.SetGlobalVector("_CameraRight", cam.transform.right);
        Shader.SetGlobalVector("_CameraUp", cam.transform.up);
        Shader.SetGlobalVector("_CameraForward", cam.transform.forward);
    }

    /// <summary>The first caster (its index in WideCasters) a way meets, or -1.</summary>
    private static int Caster(Ray ray, float most)
    {
        for (int i = 0; i < WideCasters.Count; i++)
        {
            float t;
            if (WideCasters[i].IntersectRay(ray, out t) && t < most)
                return i;
        }
        return -1;
    }

    private static bool Blocked(Ray ray, float most, List<Bounds> boxes)
    {
        foreach (Bounds b in boxes)
        {
            float t;
            if (b.IntersectRay(ray, out t) && t < most)
                return true;
        }
        return false;
    }

    private static GameObject Box(string name, Material material, Vector3 at, Vector3 size)
    {
        GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        box.name = name;
        box.GetComponent<Renderer>().sharedMaterial = material;
        box.transform.position = at;
        box.transform.localScale = size;
        return box;
    }

    /// <summary>
    /// The camera drawn into <paramref name="rt"/> as Dynamic Resolution draws it: the target set at its
    /// onPreCull, its own back after its render; twice in a row; or with a render into
    /// <paramref name="before"/> first (a size change between frames).
    /// </summary>
    private static Color[] Swapped(Camera cam, CommandBuffer buffer, Mesh mesh, Material material, MaterialPropertyBlock block, Lamp[] lamps, bool on,
                                   RenderTexture rt, Texture2D read, float mark, bool twice, RenderTexture before)
    {
        var pos = new Vector4[32];
        var dir = new Vector4[32];
        var colour = new Vector4[32];
        for (int i = 0; i < lamps.Length; i++)
        {
            Lamp l = lamps[i];
            pos[i] = new Vector4(l.Position.x, l.Position.y, l.Position.z, l.Range);
            dir[i] = new Vector4(l.Direction.x, l.Direction.y, l.Direction.z, l.Cos);
            colour[i] = on ? new Vector4(l.Colour.r, l.Colour.g, l.Colour.b, MarkedLeak(l.Leak, mark)) : Vector4.zero;
        }
        block.Clear();
        block.SetVectorArray("_LightPos", pos);
        block.SetVectorArray("_LightDir", dir);
        block.SetVectorArray("_LightColor", colour);
        buffer.Clear();
        buffer.DrawMesh(mesh, Matrix4x4.identity, material, 0, 0, block);

        RenderTexture own = cam.targetTexture;
        RenderTexture into = rt;
        Camera.CameraCallback pre = c => { if (c == cam) c.targetTexture = into; };
        Camera.CameraCallback post = c => { if (c == cam) c.targetTexture = own; };
        // (The blocks take their size after the swap: Dynamic Resolution sets the target before the render begins.)
        Camera.onPreCull -= MapFor;
        Camera.onPreCull += pre;
        Camera.onPreCull += MapFor;
        Camera.onPostRender += post;
        try
        {
            RenderTexture.active = rt;
            GL.Clear(true, true, new Color(-7f, -7f, -7f, 1f));
            RenderTexture.active = null;
            if (before != null)
            {
                into = before;
                cam.Render();
                into = rt;
            }
            cam.Render();
            if (twice)
                cam.Render();
        }
        finally
        {
            Camera.onPreCull -= pre;
            Camera.onPostRender -= post;
            cam.targetTexture = own;
        }

        RenderTexture.active = rt;
        read.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0, false);
        read.Apply(false);
        RenderTexture.active = null;
        return read.GetPixels();
    }

    /// <summary>
    /// Over every second pixel whose camera ray meets the ground within 14 m of the lamp's foot and that the
    /// lamps light: receivers, the truth's shadowed share, the level outside the truth's shadow (with / without
    /// the row), the share of those darkened over 10%, the level inside it, the share read in shadow (under half
    /// its light), under the head (within 1 m of the foot) and how many, and the share moving over 2% at another
    /// frame. Each reading is its light with the lamps less without (the dim sun out). "stale": the target was
    /// not drawn (the clear colour read back).
    /// </summary>
    private static string Stats(Camera cam, int w, int h, Color[] dark, Color[] off, Color[] on, Color[] other, Vector3 lamp)
    {
        var foot = new Vector3(lamp.x, 0f, lamp.z);
        int receivers = 0, truth = 0, litN = 0, falseN = 0, inN = 0, shadowN = 0, underN = 0, movedN = 0;
        double litSum = 0.0, inSum = 0.0, underSum = 0.0;
        // Inside the truth's shadow by its caster: the pole (1.2 m off the lamp), the box, the thin pole.
        // 2026-12-06: and the palm's trunk (casters 6 and 7, after the two lamps' three).
        var kindN = new int[4];
        var kindSum = new double[4];
        bool stale = false;
        for (int y = 1; y < h - 1; y += 2)
            for (int x = 1; x < w - 1; x += 2)
            {
                int k = y * w + x;
                if (on[k].r < -0.5f || off[k].r < -0.5f) { stale = true; continue; }
                Ray ray = cam.ViewportPointToRay(new Vector3((x + 0.5f) / w, (y + 0.5f) / h, 0f));
                if (ray.direction.y >= -1e-4f)
                    continue;
                float tg = -ray.origin.y / ray.direction.y;
                Vector3 p = ray.origin + ray.direction * tg;
                if (Blocked(ray, tg, WideSeen))
                    continue;
                if ((p - foot).magnitude > 14f)
                    continue;
                float base0 = off[k].g - dark[k].g;
                if (base0 < 1e-3f)
                    continue;
                receivers++;
                float ratio = (on[k].g - dark[k].g) / base0;
                Vector3 toLamp = lamp - p;
                int kind = Caster(new Ray(p + Vector3.up * 0.02f, toLamp.normalized), toLamp.magnitude - 0.35f);
                bool shaded = kind >= 0;
                if (shaded) { int c = kind >= 6 ? 3 : kind % 3; kindN[c]++; kindSum[c] += ratio; }
                if (shaded) { truth++; inN++; inSum += ratio; }
                else
                {
                    litN++; litSum += ratio;
                    if (ratio < 0.9f) falseN++;
                }
                if (ratio < 0.5f) shadowN++;
                if ((p - foot).magnitude < 1f) { underN++; underSum += ratio; }
                if (Mathf.Abs(other[k].g - on[k].g) > 0.02f * base0) movedN++;
            }
        return receivers + " " + S(receivers > 0 ? (float)truth / receivers : 0f) + " " + S(litN > 0 ? (float)(litSum / litN) : 1f) + " " +
               S(litN > 0 ? (float)falseN / litN : 0f) + " " + S(inN > 0 ? (float)(inSum / inN) : 1f) + " " + S(receivers > 0 ? (float)shadowN / receivers : 0f) + " " +
               S(underN > 0 ? (float)(underSum / underN) : 1f) + " " + underN + " " + S(receivers > 0 ? (float)movedN / receivers : 0f) +
               " kinds " + kindN[0] + " " + S(kindN[0] > 0 ? (float)(kindSum[0] / kindN[0]) : 1f) + " " + kindN[1] + " " + S(kindN[1] > 0 ? (float)(kindSum[1] / kindN[1]) : 1f) + " " +
               kindN[2] + " " + S(kindN[2] > 0 ? (float)(kindSum[2] / kindN[2]) : 1f) + " " +
               kindN[3] + " " + S(kindN[3] > 0 ? (float)(kindSum[3] / kindN[3]) : 1f) + (stale ? " stale" : "");
    }

    /// <summary>LAMP_BENCH_PARTS pics: the lit share the row leaves (left) and the ray-cast truth (right) on the ground; blue: not lit or not a receiver.</summary>
    private static void Pictures(Camera cam, Color[] dark, Color[] off, Color[] on, Vector3 lamp, string file)
    {
        var png = new Texture2D(Width * 2, Height, TextureFormat.RGB24, false);
        var pixels = new Color[Width * 2 * Height];
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                int k = y * Width + x;
                Color a = new Color(0f, 0f, 0.3f), b = a;
                float base0 = off[k].g - dark[k].g;
                if (base0 > 1e-3f)
                {
                    float v = Mathf.Clamp01((on[k].g - dark[k].g) / base0);
                    a = new Color(v, v, v);
                    Ray ray = cam.ViewportPointToRay(new Vector3((x + 0.5f) / Width, (y + 0.5f) / Height, 0f));
                    float tg = ray.direction.y < -1e-4f ? -ray.origin.y / ray.direction.y : 1e9f;
                    if (tg < 1e8f && !Blocked(ray, tg, WideSeen))
                    {
                        Vector3 p = ray.origin + ray.direction * tg, toLamp = lamp - p;
                        float t = Caster(new Ray(p + Vector3.up * 0.02f, toLamp.normalized), toLamp.magnitude - 0.35f) >= 0 ? 0f : 1f;
                        b = new Color(t, t, t);
                    }
                    else a = new Color(v, 0.5f * v, 0.3f);
                }
                pixels[y * Width * 2 + x] = a;
                pixels[y * Width * 2 + Width + x] = b;
            }
        png.SetPixels(pixels);
        png.Apply(false);
        File.WriteAllBytes(Path.Combine(Directory.GetCurrentDirectory(), file), png.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(png);
    }

    /// <summary>
    /// The grain of a frame of the row: over the receivers Stats reads (every second pixel within 14 m of the lamp's foot, seen),
    /// the mean of |its lit share - the mean of its four neighbours 2 px off| (the neighbours seen and lit too).
    /// </summary>
    private static float Grain(Camera cam, int w, int h, Color[] dark, Color[] off, Color[] on, Vector3 lamp)
    {
        var foot = new Vector3(lamp.x, 0f, lamp.z);
        var ratio = new float[w * h];
        var ok = new bool[w * h];
        for (int y = 1; y < h - 1; y += 2)
            for (int x = 1; x < w - 1; x += 2)
            {
                int k = y * w + x;
                Ray ray = cam.ViewportPointToRay(new Vector3((x + 0.5f) / w, (y + 0.5f) / h, 0f));
                if (ray.direction.y >= -1e-4f)
                    continue;
                float tg = -ray.origin.y / ray.direction.y;
                Vector3 p = ray.origin + ray.direction * tg;
                if (Blocked(ray, tg, WideSeen) || (p - foot).magnitude > 14f)
                    continue;
                float base0 = off[k].g - dark[k].g;
                if (base0 < 1e-3f)
                    continue;
                ratio[k] = (on[k].g - dark[k].g) / base0;
                ok[k] = true;
            }
        double sum = 0.0;
        int n = 0;
        for (int y = 3; y < h - 3; y += 2)
            for (int x = 3; x < w - 3; x += 2)
            {
                int k = y * w + x;
                if (!ok[k] || !ok[k - 2] || !ok[k + 2] || !ok[k - 2 * w] || !ok[k + 2 * w])
                    continue;
                sum += Mathf.Abs(ratio[k] - 0.25f * (ratio[k - 2] + ratio[k + 2] + ratio[k - 2 * w] + ratio[k + 2 * w]));
                n++;
            }
        return n > 0 ? (float)(sum / n) : 0f;
    }

    /// <summary>ms a frame: the lamps drawn 32 times in the buffer at reach 2, 3 frames to warm up then 20 timed, each waited for.</summary>
    private static float Timed(Camera cam, CommandBuffer buffer, Mesh mesh, Material material, MaterialPropertyBlock block, Lamp[] lamps,
                               RenderTexture target, Texture2D read, Vector4 wide, float mark = 0f)
    {
        var pos = new Vector4[32];
        var dir = new Vector4[32];
        var vel = new Vector4[32];
        var colour = new Vector4[32];
        for (int i = 0; i < lamps.Length; i++)
        {
            Lamp l = lamps[i];
            pos[i] = new Vector4(l.Position.x, l.Position.y, l.Position.z, l.Range * 2f);
            dir[i] = new Vector4(l.Direction.x, l.Direction.y, l.Direction.z, l.Cos);
            colour[i] = new Vector4(l.Colour.r, l.Colour.g, l.Colour.b, MarkedLeak(l.Leak, mark));
        }
        block.Clear();
        block.SetVectorArray("_LightPos", pos);
        block.SetVectorArray("_LightDir", dir);
        block.SetVectorArray("_LightVel", vel);
        block.SetVectorArray("_LightColor", colour);
        buffer.Clear();
        for (int r = 0; r < 32; r++)
            buffer.DrawMesh(mesh, Matrix4x4.identity, material, 0, 0, block);
        Shader.SetGlobalVector("_RLLampWide", wide);
        var watch = new System.Diagnostics.Stopwatch();
        for (int f = 0; f < 23; f++)
        {
            if (f == 3)
                watch.Start();
            Shader.SetGlobalFloat("_RLFrame", f);
            cam.Render();
            RenderTexture.active = target;
            read.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false);
            read.Apply(false);
            RenderTexture.active = null;
        }
        watch.Stop();
        Shader.SetGlobalFloat("_RLFrame", 0f);
        return (float)(watch.Elapsed.TotalMilliseconds / 20.0);
    }

    private static Color[] Draw(Camera cam, CommandBuffer buffer, Mesh mesh, Material material, MaterialPropertyBlock block, Lamp[] lamps, bool on,
                                RenderTexture target, Texture2D read, float reach, float vehicleMark)
    {
        var pos = new Vector4[32];
        var dir = new Vector4[32];
        var vel = new Vector4[32];
        var colour = new Vector4[32];
        for (int i = 0; i < lamps.Length; i++)
        {
            Lamp l = lamps[i];
            pos[i] = new Vector4(l.Position.x, l.Position.y, l.Position.z, l.Range * reach);
            dir[i] = new Vector4(l.Direction.x, l.Direction.y, l.Direction.z, l.Cos);
            colour[i] = on ? new Vector4(l.Colour.r, l.Colour.g, l.Colour.b, MarkedLeak(l.Leak, vehicleMark)) : Vector4.zero;
        }
        block.Clear();
        block.SetVectorArray("_LightPos", pos);
        block.SetVectorArray("_LightDir", dir);
        block.SetVectorArray("_LightVel", vel);
        block.SetVectorArray("_LightColor", colour);
        buffer.Clear();
        buffer.DrawMesh(mesh, Matrix4x4.identity, material, 0, 0, block);

        cam.Render();
        RenderTexture.active = target;
        read.ReadPixels(new Rect(0, 0, read.width, read.height), 0, 0, false);
        read.Apply(false);
        RenderTexture.active = null;
        return read.GetPixels();
    }

    /// <summary>
    /// The lamps as a render group's light layer bakes them (LightEffect.PopulateGroupData): one
    /// hexagon each in the group's space (a translation off the world), corner (c r, r) off the lamp,
    /// the lamp in the normal, direction and -cos in the tangent, the colour over its intensity in the
    /// colour (the leak in a), uv0 (1 / r^2, intensity), uv1 (the daylight it goes off at, blink type
    /// 0), uv2 the colour map's texel; the area's matrix on the draw. Dark: intensity 0 (culled).
    /// </summary>
    private static Color[] DrawGroup(Camera cam, CommandBuffer buffer, Material material, Lamp[] lamps, bool on, RenderTexture target, Texture2D read)
    {
        var groupAt = new Vector3(17f, -3f, 11f);
        var v = new List<Vector3>();
        var normals = new List<Vector3>();
        var tangents = new List<Vector4>();
        var colours = new List<Color>();
        var uv0 = new List<Vector2>();
        var uv1 = new List<Vector2>();
        var uv2 = new List<Vector2>();
        var t = new List<int>();
        float rim = 1f / Mathf.Cos(30f * Mathf.Deg2Rad);
        foreach (Lamp l in lamps)
        {
            float intensity = Mathf.Max(l.Colour.r, Mathf.Max(l.Colour.g, l.Colour.b));
            Color c = l.Colour / intensity;
            c.a = l.Leak;
            int centre = v.Count;
            for (int k = -1; k < 6; k++)
            {
                float a = k * 60f * Mathf.Deg2Rad;
                Vector2 unit = k < 0 ? Vector2.zero : new Vector2(Mathf.Cos(a) * rim, Mathf.Sin(a) * rim);
                v.Add(l.Position - groupAt + new Vector3(unit.x * l.Range, unit.y * l.Range, l.Range));
                normals.Add(l.Position);
                tangents.Add(new Vector4(l.Direction.x, l.Direction.y, l.Direction.z, l.Cos));
                colours.Add(c);
                uv0.Add(new Vector2(1f / (l.Range * l.Range), on ? intensity : 0f));
                uv1.Add(new Vector2(0.5f, 0f));
                uv2.Add(new Vector2(0.5f, 0.5f));
            }
            for (int k = 0; k < 6; k++)
            {
                t.Add(centre);
                t.Add(centre + 1 + k);
                t.Add(centre + 1 + (k + 1) % 6);
            }
        }

        var mesh = new Mesh();
        mesh.SetVertices(v);
        mesh.SetNormals(normals);
        mesh.SetTangents(tangents);
        mesh.SetColors(colours);
        mesh.SetUVs(0, uv0);
        mesh.SetUVs(1, uv1);
        mesh.SetUVs(2, uv2);
        mesh.SetTriangles(t, 0);
        mesh.bounds = new Bounds(Vector3.zero, new Vector3(100000f, 100000f, 100000f));
        buffer.Clear();
        buffer.DrawMesh(mesh, Matrix4x4.TRS(groupAt, Quaternion.identity, Vector3.one), material, 0, 0);

        cam.Render();
        RenderTexture.active = target;
        read.ReadPixels(new Rect(0, 0, read.width, read.height), 0, 0, false);
        read.Apply(false);
        RenderTexture.active = null;
        UnityEngine.Object.DestroyImmediate(mesh);
        return read.GetPixels();
    }

    /// <summary>Bilinear at the point itself (pixel centres at + 0.5): near a lamp's edge the light changes a fifth a pixel.</summary>
    private static Color Around(Color[] pixels, Vector3 screen)
    {
        float fx = screen.x - 0.5f, fy = screen.y - 0.5f;
        int x0 = Mathf.FloorToInt(fx), y0 = Mathf.FloorToInt(fy);
        float tx = fx - x0, ty = fy - y0;
        Color a = Color.Lerp(pixels[y0 * Width + x0], pixels[y0 * Width + x0 + 1], tx);
        Color b = Color.Lerp(pixels[(y0 + 1) * Width + x0], pixels[(y0 + 1) * Width + x0 + 1], tx);
        return Color.Lerp(a, b, ty);
    }

    /// <summary>32 hexagons over the unit circle (circumradius 1 / cos 30), vertex z the lamp's index.</summary>
    private static Mesh LampMesh()
    {
        var v = new List<Vector3>();
        var t = new List<int>();
        float rim = 1f / Mathf.Cos(30f * Mathf.Deg2Rad);
        for (int i = 0; i < 32; i++)
        {
            int centre = v.Count;
            v.Add(new Vector3(0f, 0f, i));
            for (int k = 0; k < 6; k++)
            {
                float a = k * 60f * Mathf.Deg2Rad;
                v.Add(new Vector3(Mathf.Cos(a) * rim, Mathf.Sin(a) * rim, i));
            }
            for (int k = 0; k < 6; k++)
            {
                t.Add(centre);
                t.Add(centre + 1 + k);
                t.Add(centre + 1 + (k + 1) % 6);
            }
        }

        var mesh = new Mesh();
        mesh.SetVertices(v);
        mesh.SetTriangles(t, 0);
        mesh.bounds = new Bounds(Vector3.zero, new Vector3(100000f, 100000f, 100000f));
        return mesh;
    }

    private static void Make(string name, Material material, Vector3 position, Quaternion rotation, Vector3 scale)
    {
        GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        quad.name = name;
        quad.GetComponent<Renderer>().sharedMaterial = material;
        quad.transform.position = position;
        quad.transform.rotation = rotation;
        quad.transform.localScale = scale;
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
