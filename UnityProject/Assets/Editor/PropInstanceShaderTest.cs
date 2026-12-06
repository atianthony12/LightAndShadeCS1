using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// The props on the graphics card (RealLight/Performance/PropInstance, PropInstancer) against the props the
/// game's way (Custom/Props/Prop/Default, Light and Shade's port, Graphics.DrawMesh with the block), in the Unity 5.6
/// editor, over the bundles that ship (Bundles/win/reallight and reallight-performance). Five props of an
/// asymmetric mesh at different places, yaws (the game's AngleAxis(angle, down), read back as PropBatcher does),
/// scales, colours and object indices, on a ground that takes their shadows, lit by a shadowing sun in the
/// game's legacy deferred path, HDR. Each picture's pixels compared: the game's way vs ours.
///   Runs: the material channel off and on (the normals' alpha), three target sizes (Dynamic Resolution's
///   smaller and larger renders), the camera rendered twice in a frame, a size change between renders.
///   Also: whether a mesh queued for a camera (Graphics.DrawMesh with a camera) is drawn again by a second
///   render in the same frame (TreeCompare / PropCompare's pictures depend on it).
/// tools\test-prop-instance-shader.ps1 runs it; lines "PROP TEST ..."; exit 0 when every run matches.
/// </summary>
public static class PropInstanceShaderTest
{
    private const string MainBundle = "Bundles/win/reallight";
    private const string PerfBundle = "Bundles/win/reallight-performance";

    // A pixel differs when any channel is off by more than this (HDR linear values, the scene's light ~1).
    private const float PixelTolerance = 0.01f;

    // A run passes when no more than this share of the pixels differ (the triangles' edges).
    private const float ShareTolerance = 0.002f;

    private static readonly StringBuilder Out = new StringBuilder();
    private static bool _ok = true;

    private struct Prop
    {
        public Vector3 Position;
        public float Degrees, Scale;
        public Color Colour;
        public Vector4 ObjectIndex;
    }

    private static readonly Prop[] Props =
    {
        new Prop { Position = new Vector3(0f, 0f, 0f), Degrees = 0f, Scale = 1f, Colour = new Color(0.9f, 0.3f, 0.2f), ObjectIndex = new Vector4(0.1f, 0.2f, 0f, 0f) },
        new Prop { Position = new Vector3(6f, 0f, 2f), Degrees = 37f, Scale = 1.3f, Colour = new Color(0.2f, 0.8f, 0.3f), ObjectIndex = new Vector4(0.3f, 0.6f, 1f, 0f) },
        new Prop { Position = new Vector3(-5f, 0f, 4f), Degrees = 145f, Scale = 0.8f, Colour = new Color(0.3f, 0.4f, 0.9f), ObjectIndex = new Vector4(0.7f, 0.1f, 0.5f, 0f) },
        new Prop { Position = new Vector3(2f, 0f, -6f), Degrees = 260f, Scale = 1.1f, Colour = new Color(0.8f, 0.8f, 0.2f), ObjectIndex = new Vector4(0.5f, 0.9f, 0f, 0f) },
        new Prop { Position = new Vector3(-3f, 1.5f, -3f), Degrees = 300f, Scale = 2f, Colour = new Color(0.6f, 0.6f, 0.6f), ObjectIndex = new Vector4(0.9f, 0.4f, 1f, 0f) },
    };

    public static void Run()
    {
        AssetBundle main = null, perf = null;
        // The project's settings this test changes, put back at its end (else Unity saves them into ProjectSettings).
        ShadowQuality oldShadows = QualitySettings.shadows;
        ShadowResolution oldResolution = QualitySettings.shadowResolution;
        ShadowProjection oldProjection = QualitySettings.shadowProjection;
        int oldCascades = QualitySettings.shadowCascades;
        float oldDistance = QualitySettings.shadowDistance;
        ColorSpace oldSpace = PlayerSettings.colorSpace;
        bool oldLinear = GraphicsSettings.lightsUseLinearIntensity;
        try
        {
            main = AssetBundle.LoadFromFile(MainBundle);
            perf = AssetBundle.LoadFromFile(PerfBundle);
            Shader port = Find(main, "Custom/Props/Prop/Default");
            Shader ours = Find(perf, "RealLight/Performance/PropInstance");
            Shader groundShader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Bench/GameBuilding.shader");
            Say("device " + SystemInfo.graphicsDeviceType + ", compute " + SystemInfo.supportsComputeShaders + ", instancing " + SystemInfo.supportsInstancing +
                " | port " + Describe(port) + " | ours " + Describe(ours) + " | ground " + Describe(groundShader));
            if (port == null || ours == null || groundShader == null)
            {
                Fail("a shader is missing");
                return;
            }

            PlayerSettings.colorSpace = ColorSpace.Linear;
            GraphicsSettings.lightsUseLinearIntensity = false;
            QualitySettings.shadows = ShadowQuality.All;
            QualitySettings.shadowResolution = ShadowResolution.VeryHigh;
            QualitySettings.shadowProjection = ShadowProjection.StableFit;
            QualitySettings.shadowCascades = 2;
            QualitySettings.shadowDistance = 120f;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.45f, 0.5f, 0.6f);
            RenderSettings.ambientEquatorColor = new Color(0.4f, 0.4f, 0.42f);
            RenderSettings.ambientGroundColor = new Color(0.3f, 0.28f, 0.25f);
            RenderSettings.fog = false;
            RenderSettings.skybox = null;

            SetGlobals();
            Mesh mesh = MakeMesh();
            Material portMaterial = MakeMaterial(port);
            Material ourMaterial = new Material(ours);
            ourMaterial.CopyPropertiesFromMaterial(portMaterial);
            ourMaterial.SetFloat("_RLPPropStart", 0f);

            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.transform.localScale = new Vector3(6f, 1f, 6f);
            ground.GetComponent<Renderer>().sharedMaterial = new Material(groundShader) { color = new Color(0.5f, 0.48f, 0.45f) };

            var sunObject = new GameObject("test sun");
            Light sun = sunObject.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = 0.9f;
            sun.color = new Color(1f, 0.93f, 0.82f);
            sun.intensity = 1.4f;
            sunObject.transform.rotation = Quaternion.Euler(35f, 120f, 0f);

            // The props' buffer, as PropInstancer fills it (the yaw read back from the game's matrix).
            var data = new ComputeBuffer(Props.Length, 48);
            data.SetData(Records(Props));
            ourMaterial.SetBuffer("_RLPProps", data);
            var args = new ComputeBuffer(1, 5 * sizeof(uint), ComputeBufferType.IndirectArguments);
            args.SetData(new uint[] { mesh.GetIndexCount(0), (uint)Props.Length, mesh.GetIndexStart(0), 0, 0 });

            var block = new MaterialPropertyBlock();
            Bounds bounds = new Bounds(Vector3.zero, new Vector3(40f, 20f, 40f));

            // The persistence probe: one DrawMesh for a camera, two renders, nothing queued between.
            {
                Camera cam = MakeCamera(160, 100);
                QueueGame(mesh, portMaterial, block, cam);
                Color[] first = Render(cam);
                Color[] second = Render(cam);
                Color[] empty = RenderEmpty(160, 100);
                int firstDrawn = Differ(first, empty), secondDrawn = Differ(second, empty);
                Say("a DrawMesh queued for a camera, then two renders in one frame: the first shows " + firstDrawn + " px of props, the second " +
                    secondDrawn + " px -> " + (secondDrawn > firstDrawn / 2 ? "IT PERSISTS (a second picture in the same frame holds the first's draws)" : "drawn once"));
                Destroy(cam);
            }

            // The noise floor: the game's way against itself (two cameras).
            {
                Camera a = MakeCamera(320, 200), b = MakeCamera(320, 200);
                QueueGame(mesh, portMaterial, block, a);
                QueueGame(mesh, portMaterial, block, b);
                Compare("the game's way against itself", Render(a), Render(b), RenderEmpty(320, 200));
                Destroy(a);
                Destroy(b);
            }

            foreach (float channel in new[] { 0f, 1f })
            {
                Shader.SetGlobalFloat("_RLBuildingChannel", channel);
                Shader.SetGlobalFloat("_RLBuildingReflection", 0.5f);
                foreach (int[] size in new[] { new[] { 320, 200 }, new[] { 240, 150 }, new[] { 480, 300 } })
                {
                    string run = "channel " + channel + ", " + size[0] + "x" + size[1];
                    Camera gameCam = MakeCamera(size[0], size[1]);
                    Camera ourCam = MakeCamera(size[0], size[1]);
                    QueueGame(mesh, portMaterial, block, gameCam);
                    Graphics.DrawMeshInstancedIndirect(mesh, 0, ourMaterial, bounds, args, 0, null, ShadowCastingMode.On, true, 0, ourCam);
                    Color[] game = Render(gameCam);
                    Color[] mine = Render(ourCam);
                    Compare(run, game, mine, RenderEmpty(size[0], size[1]));

                    Destroy(gameCam);
                    Destroy(ourCam);
                }
            }

            // Diagnosis: the props upright with no turn and scale 1 (the GPU's sin/cos and the matrix out of it).
            {
                Shader.SetGlobalFloat("_RLBuildingChannel", 0f);
                var plain = new Prop[Props.Length];
                for (int i = 0; i < Props.Length; i++)
                {
                    plain[i] = Props[i];
                    plain[i].Degrees = 0f;
                    plain[i].Scale = 1f;
                    plain[i].Position.y = 0f;
                }

                data.SetData(Records(plain));
                Camera gameCam = MakeCamera(320, 200), ourCam = MakeCamera(320, 200);
                QueueGame(mesh, portMaterial, block, gameCam, plain);
                Graphics.DrawMeshInstancedIndirect(mesh, 0, ourMaterial, bounds, args, 0, null, ShadowCastingMode.On, true, 0, ourCam);
                Compare("channel 0, 320x200, no turn and scale 1 (diagnosis)", Render(gameCam), Render(ourCam), RenderEmpty(320, 200), false);
                Destroy(gameCam);
                Destroy(ourCam);
                data.SetData(Records(Props));
            }

            // Dynamic Resolution: the draws for EVERY camera (camera null, as the game's and PropInstancer's are), the
            // game's on layer 8 and ours on 9, each camera seeing its own and the ground; rendered twice in a frame
            // (Dynamic Resolution with Lumina), then resized between renders. Last: these draws stay for the frame.
            {
                Shader.SetGlobalFloat("_RLBuildingChannel", 0f);
                const int gameLayer = 8, ourLayer = 9;
                foreach (Prop p in Props)
                {
                    block.Clear();
                    block.SetColor("_Color", p.Colour);
                    block.SetVector("_ObjectIndex", p.ObjectIndex);
                    Graphics.DrawMesh(mesh, GameMatrix(p), portMaterial, gameLayer, null, 0, block, ShadowCastingMode.On, true);
                }

                Graphics.DrawMeshInstancedIndirect(mesh, 0, ourMaterial, bounds, args, 0, null, ShadowCastingMode.On, true, ourLayer, null);
                Camera gameCam = MakeCamera(320, 200), ourCam = MakeCamera(320, 200);
                gameCam.cullingMask = 1 | (1 << gameLayer);
                ourCam.cullingMask = 1 | (1 << ourLayer);
                Color[] game1 = Render(gameCam), mine1 = Render(ourCam);
                Color[] game2 = Render(gameCam), mine2 = Render(ourCam);
                Color[] empty = RenderEmpty(320, 200);
                Say("for every camera: the game's way shows " + Differ(game1, empty) + " px of props in its 1st render, " + Differ(game2, empty) +
                    " in its 2nd; ours " + Differ(mine1, empty) + " and " + Differ(mine2, empty));
                Compare("for every camera, 1st render", game1, mine1, empty);
                Compare("for every camera, 2nd render in the frame (Dynamic Resolution twice)", game2, mine2, empty);
                foreach (int[] size in new[] { new[] { 240, 150 }, new[] { 480, 300 } })
                {
                    gameCam.targetTexture.Release();
                    gameCam.targetTexture = NewTarget(size[0], size[1]);
                    ourCam.targetTexture.Release();
                    ourCam.targetTexture = NewTarget(size[0], size[1]);
                    Compare("for every camera, resized to " + size[0] + "x" + size[1] + " between renders", Render(gameCam), Render(ourCam), RenderEmpty(size[0], size[1]));
                }

                Destroy(gameCam);
                Destroy(ourCam);
            }

            // PropCompare's own camera (2026-12-02: in game every kind "failed", 0 px both ways): one prop at the origin,
            // an LDR ARGB32 target, no HDR, the camera made as PropCompare makes it -- orthographic (as it was) and a
            // 20-degree perspective (the fix). An orthographic camera falls back to forward in 5.6, where the port and
            // ours have no pass: both must draw nothing there, and the same picture in perspective.
            {
                Shader.SetGlobalFloat("_RLBuildingChannel", 0f);
                var single = new Prop[] { Props[0] };
                single[0].Position = Vector3.zero;
                single[0].Degrees = 0f;
                single[0].Scale = 1f;
                var oneData = new ComputeBuffer(1, 48);
                oneData.SetData(Records(single));
                var oneArgs = new ComputeBuffer(1, 5 * sizeof(uint), ComputeBufferType.IndirectArguments);
                oneArgs.SetData(new uint[] { mesh.GetIndexCount(0), 1u, mesh.GetIndexStart(0), 0, 0 });
                var oneMaterial = new Material(ours);
                oneMaterial.CopyPropertiesFromMaterial(portMaterial);
                oneMaterial.SetFloat("_RLPPropStart", 0f);
                oneMaterial.SetBuffer("_RLPProps", oneData);
                Bounds mb = mesh.bounds;
                const int layer = 30;
                foreach (bool ortho in new[] { true, false })
                {
                    Camera cam = CompareCamera(mb, ortho);
                    block.Clear();
                    block.SetColor("_Color", single[0].Colour);
                    block.SetVector("_ObjectIndex", single[0].ObjectIndex);
                    Graphics.DrawMesh(mesh, Matrix4x4.identity, portMaterial, layer, cam, 0, block, ShadowCastingMode.Off, false);
                    int gameDrawn = CompareCovered(cam);
                    Graphics.DrawMeshInstancedIndirect(mesh, 0, oneMaterial, new Bounds(mb.center, mb.size + Vector3.one), oneArgs, 0, null,
                                                       ShadowCastingMode.Off, false, layer, cam);
                    int ourDrawn = CompareCovered(cam);
                    string path = cam.actualRenderingPath.ToString();
                    Say("PropCompare's camera, " + (ortho ? "orthographic" : "perspective 20 deg") + ": draws " + path + ", the game's way " + gameDrawn +
                        " px, ours " + ourDrawn + " px of " + (256 * 256));
                    if (!ortho && (path != "DeferredLighting" || gameDrawn < 1000 || Math.Abs(gameDrawn - ourDrawn) > gameDrawn / 100))
                        Fail("PropCompare's perspective camera does not see the prop the same both ways");
                    UnityEngine.Object.DestroyImmediate(cam.targetTexture);
                    UnityEngine.Object.DestroyImmediate(cam.gameObject);
                }

                oneData.Release();
                oneArgs.Release();
            }

            data.Release();
            args.Release();

            // Translation invariance of every ported shader with a view-dependent final pass (2026-12-01: the
            // props' and the vehicles' ports read the matrix's 4th ROW for the translation): the object and the
            // camera moved by the same amount must give the same picture. No shadows (their cascades follow the
            // camera). On the bundle that ships (must hold) and, when present, the one before the fix (Bundles\before\, copied there by hand: Unity empties Temp\ when it starts).
            QualitySettings.shadows = ShadowQuality.Disable;
            Shader.SetGlobalFloat("_RLBuildingChannel", 0f);
            // Vertex colours 0: a vehicle reads its tyre number and weight from them (none: white, index 32, past the array).
            mesh.colors = new Color[mesh.vertexCount];
            main.Unload(true);
            main = null;
            foreach (string path in new[] { MainBundle, "Bundles/before/reallight-win" })
            {
                if (!File.Exists(path))
                    continue;
                bool shipped = path == MainBundle;
                AssetBundle b = AssetBundle.LoadFromFile(path);
                try
                {
                    foreach (string name in new[] { "Custom/Props/Prop/Default", "Custom/Vehicles/Vehicle/Default", "Custom/Vehicles/Vehicle/Train",
                                                    "Custom/Vehicles/Vehicle/Ship", "Custom/Vehicles/Vehicle/Aircraft", "Custom/Vehicles/Vehicle/Helicopter" })
                    {
                        Shader shader = Find(b, name);
                        if (shader == null)
                        {
                            if (shipped)
                                Fail(name + " missing from " + path);
                            continue;
                        }

                        Material m = MakeMaterial(shader);
                        // A vehicle's tyre uniforms, as the game sets them for a still vehicle (zeros divide by zero:
                        // every vertex NaN): wheels with a radius, the ramp over z, no spin, the identity tyre matrix.
                        var tyres = new Vector4[32];
                        for (int k = 0; k < tyres.Length; k++)
                            tyres[k] = new Vector4(0f, 0.3f, 0f, 0.3f);
                        m.SetVector("_TyreParams", new Vector4(0f, -1f, 1f, 0f));
                        m.SetVector("_TyrePosition", Vector4.zero);
                        m.SetVectorArray("_TyreLocation", tyres);
                        m.SetMatrix("_TyreMatrix", Matrix4x4.identity);
                        m.SetVector("_FloorParams", new Vector4(0.5f, 2f, 2.5f, 5f));
                        Shader.SetGlobalVector("_SimulationTime2", new Vector4(0f, 0f, 0f, 0.5f));
                        Shader.SetGlobalFloat("_GiantMarshmallow", 1f);
                        var moved = new Vector3(300f, 40f, -200f);
                        Camera at = MakeCamera(320, 200), away = MakeCamera(320, 200);
                        away.transform.position += moved;
                        Matrix4x4 here = Matrix4x4.TRS(new Vector3(0f, 0.5f, 0f), Quaternion.AngleAxis(37f, Vector3.down), Vector3.one * 1.5f);
                        Matrix4x4 there = Matrix4x4.TRS(new Vector3(0f, 0.5f, 0f) + moved, Quaternion.AngleAxis(37f, Vector3.down), Vector3.one * 1.5f);
                        block.Clear();
                        block.SetColor("_Color", new Color(0.7f, 0.5f, 0.3f));
                        Graphics.DrawMesh(mesh, here, m, 4, at, 0, block, ShadowCastingMode.Off, false);
                        Graphics.DrawMesh(mesh, there, m, 4, away, 0, block, ShadowCastingMode.Off, false);
                        at.cullingMask = 1 << 4;
                        away.cullingMask = 1 << 4;
                        Color[] a = Render(at), c = Render(away);
                        Camera none = MakeCamera(320, 200);
                        none.cullingMask = 1 << 4;
                        int drawn = Differ(a, Render(none));
                        Destroy(none);

                        string run = "moved with the camera, " + name + (shipped ? "" : " (the bundle BEFORE the fix: expected to differ)");
                        if (shipped)
                        {
                            Compare(run + ", " + drawn + " px drawn", a, c, null);
                            if (drawn < 500)
                                Fail(name + " drew only " + drawn + " px");
                        }
                        else
                        {
                            Compare(run + ", " + drawn + " px drawn", a, c, null, false);
                        }

                        Destroy(at);
                        Destroy(away);
                    }
                }
                finally
                {
                    b.Unload(true);
                }
            }
        }
        catch (Exception e)
        {
            Fail("threw " + e);
        }
        finally
        {
            QualitySettings.shadows = oldShadows;
            QualitySettings.shadowResolution = oldResolution;
            QualitySettings.shadowProjection = oldProjection;
            QualitySettings.shadowCascades = oldCascades;
            QualitySettings.shadowDistance = oldDistance;
            PlayerSettings.colorSpace = oldSpace;
            GraphicsSettings.lightsUseLinearIntensity = oldLinear;
            if (main != null) main.Unload(true);
            if (perf != null) perf.Unload(true);
            Say(_ok ? "PROP TEST OK" : "PROP TEST FAILED");
            File.WriteAllText("prop-instance-test-output.txt", Out.ToString());
            EditorApplication.Exit(_ok ? 0 : 1);
        }
    }

    /// <summary>A copy of PropCompare.MakeCamera + its framing (RealLight/Performance/PropCompare.cs): keep the two alike.</summary>
    private static Camera CompareCamera(Bounds b, bool ortho)
    {
        var target = new RenderTexture(256, 256, 24, RenderTextureFormat.ARGB32);
        target.Create();
        Camera cam = new GameObject("PropCompare camera").AddComponent<Camera>();
        cam.enabled = false;
        cam.aspect = 1f;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = Color.magenta;
        cam.cullingMask = 1 << 30;
        cam.useOcclusionCulling = false;
        cam.allowHDR = false;
        cam.allowMSAA = false;
        cam.renderingPath = RenderingPath.DeferredLighting;
        cam.targetTexture = target;
        Quaternion look = Quaternion.Euler(20f, 30f, 0f);
        cam.transform.rotation = look;
        if (ortho)
        {
            float half = Mathf.Max(b.extents.x, b.extents.y, b.extents.z) * 1.1f + 0.01f;
            cam.orthographic = true;
            cam.orthographicSize = half;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = half * 6f + 10f;
            cam.transform.position = b.center - look * Vector3.forward * (half * 3f + 5f);
        }
        else
        {
            const float fov = 20f;
            float radius = b.extents.magnitude * 1.05f + 0.01f;
            float distance = radius / Mathf.Sin(fov * 0.5f * Mathf.Deg2Rad);
            cam.orthographic = false;
            cam.fieldOfView = fov;
            cam.nearClipPlane = Mathf.Max(0.01f, (distance - radius) * 0.5f);
            cam.farClipPlane = distance + radius * 2f + 1f;
            cam.transform.position = b.center - look * Vector3.forward * distance;
        }

        return cam;
    }

    /// <summary>PropCompare's reading: pixels not the magenta clear colour.</summary>
    private static int CompareCovered(Camera cam)
    {
        cam.Render();
        RenderTexture rt = cam.targetTexture;
        var read = new Texture2D(256, 256, TextureFormat.RGBA32, false);
        RenderTexture previous = RenderTexture.active;
        RenderTexture.active = rt;
        read.ReadPixels(new Rect(0, 0, 256, 256), 0, 0, false);
        RenderTexture.active = previous;
        Color32[] p = read.GetPixels32();
        UnityEngine.Object.DestroyImmediate(read);
        int covered = 0;
        foreach (Color32 c in p)
        {
            if (!(c.r > 245 && c.g < 10 && c.b > 245))
                covered++;
        }

        return covered;
    }

    private static Matrix4x4 GameMatrix(Prop p)
    {
        // PropInstance.RenderInstance's own: TRS(position, AngleAxis(angle, down), scale).
        return Matrix4x4.TRS(p.Position, Quaternion.AngleAxis(p.Degrees, Vector3.down), new Vector3(p.Scale, p.Scale, p.Scale));
    }

    private static Vector4[] Records(Prop[] props)
    {
        var records = new Vector4[props.Length * 3];
        for (int i = 0; i < props.Length; i++)
        {
            Matrix4x4 m = GameMatrix(props[i]);
            float angle = Mathf.Atan2(m.m20, m.m00);
            Color linear = props[i].Colour.linear;
            records[i * 3] = new Vector4(m.m03, m.m13, m.m23, angle);
            records[i * 3 + 1] = new Vector4(props[i].ObjectIndex.x, props[i].ObjectIndex.y, props[i].ObjectIndex.z, m.m11);
            records[i * 3 + 2] = new Vector4(linear.r, linear.g, linear.b, 0f);
        }

        return records;
    }

    private static void QueueGame(Mesh mesh, Material material, MaterialPropertyBlock block, Camera cam)
    {
        QueueGame(mesh, material, block, cam, Props);
    }

    private static void QueueGame(Mesh mesh, Material material, MaterialPropertyBlock block, Camera cam, Prop[] props)
    {
        foreach (Prop p in props)
        {
            block.Clear();
            block.SetColor("_Color", p.Colour);
            block.SetVector("_ObjectIndex", p.ObjectIndex);
            Graphics.DrawMesh(mesh, GameMatrix(p), material, 0, cam, 0, block, ShadowCastingMode.On, true);
        }
    }

    private static void Compare(string run, Color[] game, Color[] mine, Color[] empty)
    {
        Compare(run, game, mine, empty, true);
    }

    private static void Compare(string run, Color[] game, Color[] mine, Color[] empty, bool gate)
    {
        int differ = 0, onProps = 0, nan = 0;
        float worst = 0f;
        double sum = 0;
        for (int i = 0; i < game.Length; i++)
        {
            float d = Mathf.Max(Mathf.Abs(game[i].r - mine[i].r), Mathf.Max(Mathf.Abs(game[i].g - mine[i].g), Mathf.Abs(game[i].b - mine[i].b)));
            bool nanA = float.IsNaN(game[i].r + game[i].g + game[i].b), nanB = float.IsNaN(mine[i].r + mine[i].g + mine[i].b);
            if (nanA || nanB)
                nan++;
            if (nanA && nanB)
                continue; // the same non-finite pixel in both: not a difference between them
            if (float.IsNaN(d) || d > PixelTolerance)
            {
                differ++;
                if (empty != null && Mathf.Abs(game[i].r - empty[i].r) + Mathf.Abs(game[i].g - empty[i].g) + Mathf.Abs(game[i].b - empty[i].b) > 0.003f)
                    onProps++;
            }

            if (!float.IsNaN(d))
            {
                worst = Mathf.Max(worst, d);
                sum += d;
            }
        }

        float share = (float)differ / game.Length;
        string drawn = (empty != null ? ", the props cover " + Differ(game, empty) + " px of the game's picture, " + onProps + " of the differing px on them" : "") +
                       ", mean " + (sum / game.Length).ToString("F5", CultureInfo.InvariantCulture) + (nan > 0 ? ", " + nan + " NON-FINITE px" : "");
        bool pass = share <= ShareTolerance || !gate;
        if (empty != null && Differ(game, empty) < game.Length / 50)
        {
            pass = false;
            drawn += " (TOO FEW: the props did not draw)";
        }

        Say((pass ? "ok    " : "FAIL  ") + run + ": " + differ + " of " + game.Length + " px differ (" + (share * 100f).ToString("F2", CultureInfo.InvariantCulture) +
            "%), worst " + worst.ToString("F4", CultureInfo.InvariantCulture) + drawn);
        if (!pass)
            _ok = false;
    }

    private static int Differ(Color[] a, Color[] b)
    {
        int n = 0;
        for (int i = 0; i < a.Length; i++)
        {
            if (Mathf.Abs(a[i].r - b[i].r) + Mathf.Abs(a[i].g - b[i].g) + Mathf.Abs(a[i].b - b[i].b) > 0.003f)
                n++;
        }

        return n;
    }

    private static Color[] RenderEmpty(int w, int h)
    {
        Camera cam = MakeCamera(w, h);
        cam.cullingMask = 1; // the ground alone: draws for every camera on layers 8 and 9 stay out
        Color[] c = Render(cam);
        Destroy(cam);
        return c;
    }

    private static Camera MakeCamera(int w, int h)
    {
        var camObject = new GameObject("test camera");
        Camera cam = camObject.AddComponent<Camera>();
        cam.renderingPath = RenderingPath.DeferredLighting;
        cam.allowHDR = true;
        cam.allowMSAA = false;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.2f, 0.3f, 0.5f, 1f);
        cam.fieldOfView = 50f;
        cam.nearClipPlane = 0.5f;
        cam.farClipPlane = 500f;
        cam.transform.position = new Vector3(14f, 11f, -16f);
        cam.transform.LookAt(new Vector3(0f, 0.5f, 0f));
        cam.targetTexture = NewTarget(w, h);
        cam.enabled = false;
        return cam;
    }

    private static RenderTexture NewTarget(int w, int h)
    {
        var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
        rt.Create();
        return rt;
    }

    private static Color[] Render(Camera cam)
    {
        cam.Render();
        RenderTexture rt = cam.targetTexture;
        var read = new Texture2D(rt.width, rt.height, TextureFormat.RGBAFloat, false, true);
        RenderTexture previous = RenderTexture.active;
        RenderTexture.active = rt;
        read.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0, false);
        RenderTexture.active = previous;
        Color[] c = read.GetPixels();
        UnityEngine.Object.DestroyImmediate(read);
        return c;
    }

    private static void Destroy(Camera cam)
    {
        RenderTexture rt = cam.targetTexture;
        cam.targetTexture = null;
        if (rt != null)
        {
            rt.Release();
            UnityEngine.Object.DestroyImmediate(rt);
        }

        UnityEngine.Object.DestroyImmediate(cam.gameObject);
    }

    /// <summary>The globals the game sets for its prop shader, made up but not trivial.</summary>
    private static void SetGlobals()
    {
        var colourMap = new Texture2D(16, 16, TextureFormat.RGBA32, false, true);
        var wet = new Texture2D(32, 32, TextureFormat.RGBA32, false, true);
        for (int y = 0; y < 32; y++)
        {
            for (int x = 0; x < 32; x++)
            {
                if (x < 16 && y < 16)
                    colourMap.SetPixel(x, y, new Color(x / 15f, y / 15f, 0.5f, (x + y) / 30f));
                wet.SetPixel(x, y, new Color(0.5f + 0.3f * Mathf.Sin(x * 0.7f), 0.5f + 0.3f * Mathf.Cos(y * 0.5f), 0.3f + 0.2f * Mathf.Sin((x + y) * 0.3f), 1f));
            }
        }

        colourMap.Apply();
        wet.Apply();
        var cube = new Cubemap(16, TextureFormat.RGBA32, true);
        Color[] faces = { new Color(0.9f, 0.5f, 0.3f), new Color(0.3f, 0.5f, 0.9f), new Color(0.7f, 0.8f, 1f), new Color(0.3f, 0.25f, 0.2f), new Color(0.6f, 0.7f, 0.5f), new Color(0.5f, 0.4f, 0.7f) };
        for (int f = 0; f < 6; f++)
        {
            var px = new Color[16 * 16];
            for (int i = 0; i < px.Length; i++)
                px[i] = faces[f] * (0.6f + 0.4f * (i % 16) / 15f);
            cube.SetPixels(px, (CubemapFace)f);
        }

        cube.Apply(true);
        Shader.SetGlobalTexture("_ObjectColorMap", colourMap);
        Shader.SetGlobalVector("_ObjectColorMap_ST", new Vector4(1f, 1f, 0f, 0f));
        Shader.SetGlobalTexture("_RoadUpwardWetXYS", wet);
        Shader.SetGlobalTexture("_EnvironmentCubemap", cube);
        Shader.SetGlobalVector("_WeatherParams", new Vector4(0f, 0.6f, 0f, 0.35f));
        Shader.SetGlobalVector("_SimulationTime", new Vector4(0f, 0f, 1.7f, 0f));
    }

    private static Material MakeMaterial(Shader shader)
    {
        var main = new Texture2D(64, 64, TextureFormat.RGBA32, true);
        var xys = new Texture2D(64, 64, TextureFormat.RGBA32, true, true);
        var aci = new Texture2D(64, 64, TextureFormat.RGBA32, true, true);
        for (int y = 0; y < 64; y++)
        {
            for (int x = 0; x < 64; x++)
            {
                main.SetPixel(x, y, new Color(x / 63f, y / 63f, 0.5f + 0.4f * Mathf.Sin(x * 0.3f), 1f));
                xys.SetPixel(x, y, new Color(0.5f + 0.25f * Mathf.Sin(x * 0.4f), 0.5f + 0.25f * Mathf.Cos(y * 0.3f), 0.2f + 0.6f * (x / 63f), 1f));
                aci.SetPixel(x, y, new Color(0f, y < 32 ? 0.8f : 0.2f, x > 40 ? 0.6f : 0f, 1f));
            }
        }

        main.Apply();
        xys.Apply();
        aci.Apply();
        var m = new Material(shader);
        m.SetTexture("_MainTex", main);
        m.SetTexture("_XYSMap", xys);
        m.SetTexture("_ACIMap", aci);
        m.SetVector("_MainTex_ST", new Vector4(1.5f, 1f, 0.1f, 0f));
        return m;
    }

    /// <summary>An L of two boxes (no symmetry a wrong yaw could hide behind), with normals, tangents and uv per face.</summary>
    private static Mesh MakeMesh()
    {
        var v = new System.Collections.Generic.List<Vector3>();
        var n = new System.Collections.Generic.List<Vector3>();
        var t = new System.Collections.Generic.List<Vector4>();
        var uv = new System.Collections.Generic.List<Vector2>();
        var tri = new System.Collections.Generic.List<int>();
        AddBox(v, n, t, uv, tri, new Vector3(-1f, 0f, -0.5f), new Vector3(1f, 2.5f, 0.5f));
        AddBox(v, n, t, uv, tri, new Vector3(0.5f, 0f, 0.5f), new Vector3(1f, 1.2f, 2f));
        var mesh = new Mesh { name = "prop test L" };
        mesh.SetVertices(v);
        mesh.SetNormals(n);
        mesh.SetTangents(t);
        mesh.SetUVs(0, uv);
        mesh.SetTriangles(tri, 0);
        mesh.RecalculateBounds();
        return mesh;
    }

    private static void AddBox(System.Collections.Generic.List<Vector3> v, System.Collections.Generic.List<Vector3> n, System.Collections.Generic.List<Vector4> t,
                               System.Collections.Generic.List<Vector2> uv, System.Collections.Generic.List<int> tri, Vector3 lo, Vector3 hi)
    {
        Vector3[] normals = { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };
        foreach (Vector3 normal in normals)
        {
            Vector3 u = Mathf.Abs(normal.y) > 0.5f ? Vector3.right : Vector3.Cross(Vector3.up, normal);
            Vector3 w = Vector3.Cross(normal, u);
            Vector3 c = (lo + hi) * 0.5f;
            Vector3 e = (hi - lo) * 0.5f;
            Vector3 centre = c + Vector3.Scale(normal, e);
            float su = Mathf.Abs(Vector3.Dot(u, e)), sw = Mathf.Abs(Vector3.Dot(w, e));
            int start = v.Count;
            for (int k = 0; k < 4; k++)
            {
                float a = k == 0 || k == 3 ? -1f : 1f, b = k < 2 ? -1f : 1f;
                v.Add(centre + u * (a * su) + w * (b * sw));
                n.Add(normal);
                t.Add(new Vector4(u.x, u.y, u.z, 1f));
                uv.Add(new Vector2(a * 0.5f + 0.5f, b * 0.5f + 0.5f));
            }

            // Front faces as Unity winds them (clockwise seen from outside).
            tri.Add(start); tri.Add(start + 2); tri.Add(start + 1);
            tri.Add(start); tri.Add(start + 3); tri.Add(start + 2);
        }
    }

    private static Shader Find(AssetBundle bundle, string name)
    {
        if (bundle == null)
            return null;
        foreach (string asset in bundle.GetAllAssetNames())
        {
            if (!asset.EndsWith(".shader"))
                continue;
            Shader s = bundle.LoadAsset<Shader>(asset);
            if (s != null && s.name == name)
                return s;
        }

        return null;
    }

    private static string Describe(Shader s)
    {
        return s == null ? "MISSING" : s.name + " supported=" + s.isSupported;
    }

    private static void Say(string line)
    {
        Debug.Log("PROP TEST " + line);
        Out.AppendLine(line);
    }

    private static void Fail(string why)
    {
        _ok = false;
        Say("ERROR " + why);
    }
}
