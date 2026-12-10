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
    private const int Width = 1024, Height = 768;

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
                if (mark >= 3.5f)
                    Shader.SetGlobalFloat("_RLLampCarReach", 49f);
                // Batched as a placed lamp is: the game's range baked in the area's mesh, the shader draws the reach.
                bool group = c.Length > 7 && c[7] == "1";
                // Spot edge (Lamps.Cone), 0 the game's beam.
                Shader.SetGlobalFloat("_RLLampBeam", mark >= 3.5f ? 0.75f : (c.Length > 8 ? F(c[8]) : 0f));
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
                    if (view.Lamp == 0)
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
                if (view.Name == "point" && strength > 0f && mark == 0f)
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
            if (w[1] == "n100")
            {
                TaaStudy(output, w[1], "top", cam, new Vector3(-82f, 15f, -5f), new Vector3(-85f, 0f, -3f), buffer, mesh, material, block, lamps, target, read, mark, wide);
                TaaStudy(output, w[1], "point", cam, views[0].From, views[0].To, buffer, mesh, material, block, lamps, target, read, mark, wide);
            }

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
            if (strength > 0f && mark == 0f)
            {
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
                    for (int round = 0; round < 8; round++)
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
                Shader ab = Shader.Find("Hidden/RealLightBench/LampsAB");
                if (ab != null)
                {
                    var abMaterial = new Material(ab);
                    abMaterial.EnableKeyword("MULTI_INSTANCE");
                    Shader.SetGlobalFloat("_RLLampReach", 4f);
                    string abLine = "widecostab " + w[1];
                    foreach (RenderTexture rt in new[] { target, new RenderTexture(3840, 2160, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear) })
                    {
                        cam.targetTexture = rt;
                        float msOff = float.MaxValue, msOn = float.MaxValue, msAb = float.MaxValue;
                        for (int round = 0; round < 12; round++)
                        {
                            msOff = Mathf.Min(msOff, Timed(cam, buffer, mesh, material, block, lamps, rt, read, Vector4.zero));
                            msOn = Mathf.Min(msOn, Timed(cam, buffer, mesh, material, block, lamps, rt, read, wide));
                            msAb = Mathf.Min(msAb, Timed(cam, buffer, mesh, abMaterial, block, lamps, rt, read, wide));
                        }
                        abLine += " " + S(msOff) + " " + S(msOn) + " " + S(msAb);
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
        for (int f = 0; f < Frames; f++)
        {
            Shader.SetGlobalFloat("_RLFrame", f & 63);
            Color[] one = Draw(cam, buffer, mesh, material, block, lamps, true, target, read, 1f, mark);
            for (int i = 0; i < pic.Length; i++) { float g = Mathf.Max(one[i].g, 0f) * k; pic[i] = g / (1f + g); }
            if (history == null) { history = (float[])pic.Clone(); historyVar = (float[])pic.Clone(); }
            for (int y = 0; y < Height; y++)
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
                    float h = history[y * Width + x];
                    float tH = h / (h + 1f);
                    float tHc = Mathf.Clamp(tH, lo, hi);
                    if (f >= From && isReceiver[y * Width + x]) { counted++; if (tHc != tH) clipped++; }
                    float t = Mathf.Lerp(tC, tHc, 0.99f);
                    result[y * Width + x] = t / (1f - t);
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
                    float hv = historyVar[y * Width + x];
                    float tHv = hv / (hv + 1f);
                    float tHvc = Mathf.Clamp(tHv, mu - gamma * sigma, mu + gamma * sigma);
                    if (f >= From && isReceiver[y * Width + x] && tHvc != tHv) clippedVar++;
                    float tv = Mathf.Lerp(tC, tHvc, 0.99f);
                    resultVar[y * Width + x] = tv / (1f - tv);
                }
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
            foreach (var view in views)
            {
                // The tail light: a tail light's leak (none) + its mark.
                Lamp lamp = lamps[view.Lamp];
                if (mark >= 3.5f) lamp.Leak = 0f;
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
                if (view.Name == "boxside" && strength > 0f && mark > 0f && mark < 3.5f && head.z > -100f && head.y > 1f)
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
            colour[i] = on ? new Vector4(l.Colour.r, l.Colour.g, l.Colour.b, l.Leak + mark) : Vector4.zero;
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
            colour[i] = on ? new Vector4(l.Colour.r, l.Colour.g, l.Colour.b, l.Leak + mark) : Vector4.zero;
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
        Camera.onPreCull += pre;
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
                               RenderTexture target, Texture2D read, Vector4 wide)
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
            colour[i] = new Vector4(l.Colour.r, l.Colour.g, l.Colour.b, l.Leak);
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
            colour[i] = on ? new Vector4(l.Colour.r, l.Colour.g, l.Colour.b, l.Leak + vehicleMark) : Vector4.zero;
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
        read.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false);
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
        read.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false);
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
