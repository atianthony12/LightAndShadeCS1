using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// The see-through queue against an un-jittered depth (RealLight/Taa passes 3-5, TemporalAA's
/// DepthUnjitter) in Unity 5.6, legacy deferred HDR as the game: an additive soft plane just in front
/// of a facade (Workshop 2722988384's lit interiors: Hidden/RealLightBench/SoftAdditive, the game's
/// shader as decoded), a box in front of part of it. Scenes: 120 m off with the plane 15 cm in front,
/// and 25 m off with it 2 cm in front; the facade turned both ways across (the jitter is one-sided,
/// so one slope keeps the plane in front of the jittered depth every frame and the other does not).
/// Eight frames of the TAA's jitter (PPv1's Halton, the projection as TaaEffect sets it; the
/// see-through queue not jittered), each drawn with and without the plane: the plane's light against
/// the same with no jitter at all, and how much it changes frame to frame. Cases: none (as before
/// 10-30), the see-through queue jittered (tried 10-29: far lamps flashed), the depth TEXTURE
/// un-jittered alone (9aeb0a7: the soft fade), and the depth texture AND the depth buffer (the depth
/// test) un-jittered, the jittered depth written back after the queue. Also: the box still hides the
/// plane, the depth texture read after the queue is the camera's own, and a plane drawn after the
/// queue 10 m behind the facade is still hidden by it (the depth buffer written back).
///   Unity.exe -batchmode -quit -projectPath . -executeMethod UnjitterTest.Run
/// </summary>
public static class UnjitterTest
{
    private const int Width = 640, Height = 360, Samples = 8;

    private static Material _taa, _soft, _depthRead, _grey, _probe;
    private static Mesh _clipQuad, _quad;
    private static RenderTexture _target, _depthBefore, _depthAfter;
    private static Texture2D _read;

    public static void Run()
    {
        var output = new StringBuilder();
        string dir = Directory.GetCurrentDirectory();
        try
        {
            PlayerSettings.colorSpace = ColorSpace.Linear;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.2f, 0.2f, 0.2f);
            RenderSettings.fog = false;
            RenderSettings.skybox = null;

            Shader building = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Bench/GameBuilding.shader");
            Shader soft = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Bench/BenchSoftAdditive.shader");
            Shader depthRead = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Bench/BenchDepthRead.shader");
            Shader taa = AssetDatabase.LoadAssetAtPath<Shader>("Assets/RealLight/Taa.shader");
            Shader colored = Shader.Find("Hidden/Internal-Colored");
            if (building == null || soft == null || depthRead == null || colored == null || taa == null || !taa.isSupported || new Material(taa).passCount < 6)
                throw new Exception("shaders: GameBuilding " + (building != null) + ", SoftAdditive " + (soft != null) + ", Taa " + (taa != null && taa.isSupported));
            _taa = new Material(taa);
            _soft = new Material(soft);
            _soft.SetColor("_Color", new Color(4f, 2.8f, 1.6f, 1f));
            _soft.SetFloat("_InvFade", 1f);
            _depthRead = new Material(depthRead);
            _grey = new Material(building) { color = new Color(0.5f, 0.5f, 0.5f, 1f) };
            _probe = new Material(colored);
            _probe.SetColor("_Color", new Color(0f, 50f, 0f, 1f));
            _probe.SetInt("_ZTest", (int)CompareFunction.LessEqual);
            _probe.SetInt("_ZWrite", 0);
            _probe.SetInt("_Cull", 0);
            _clipQuad = ClipQuad();
            GameObject quadObject = GameObject.CreatePrimitive(PrimitiveType.Quad);
            _quad = quadObject.GetComponent<MeshFilter>().sharedMesh;
            UnityEngine.Object.DestroyImmediate(quadObject);

            var sunObject = new GameObject("sun");
            Light sun = sunObject.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 1f;
            sun.shadows = LightShadows.None;
            sunObject.transform.rotation = Quaternion.Euler(40f, 30f, 0f);

            _target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            _depthBefore = new RenderTexture(Width, Height, 0, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear);
            _depthAfter = new RenderTexture(Width, Height, 0, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear);
            _read = new Texture2D(Width, Height, TextureFormat.RGBAFloat, false, true);

            Scene(output, "far", 120f, 25f, 70f, 0.15f);
            Scene(output, "farflip", 120f, 25f, -70f, 0.15f);
            Scene(output, "near", 25f, 15f, 70f, 0.02f);
            Scene(output, "nearflip", 25f, 15f, -70f, 0.02f);
        }
        catch (Exception e)
        {
            output.AppendLine("EXCEPTION " + e);
        }

        File.WriteAllText(Path.Combine(dir, "unjitter-output.txt"), output.ToString());
    }

    private static void Scene(StringBuilder output, string name, float distance, float pitch, float yaw, float offset)
    {
        Quaternion facing = Quaternion.Euler(pitch, yaw, 0f);
        var facadeAt = new Vector3(0f, 0f, distance);
        Vector3 toward = facing * Vector3.back;
        float size = distance * 0.66f;
        GameObject facade = Make("facade", _grey, facadeAt, facing, new Vector3(size, size * 0.75f, 1f));
        GameObject plane = Make("interior", _soft, facadeAt + toward * offset, facing, new Vector3(size * 0.62f, size * 0.44f, 1f));
        GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        box.GetComponent<Renderer>().sharedMaterial = _grey;
        box.transform.position = new Vector3(-0.0125f * distance, 0.0167f * distance, distance * 0.5f);
        box.transform.localScale = Vector3.one * (0.025f * distance);

        var cameraObject = new GameObject("camera");
        Camera cam = cameraObject.AddComponent<Camera>();
        cam.renderingPath = RenderingPath.DeferredLighting;
        cam.allowHDR = true;
        cam.allowMSAA = false;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = Color.black;
        cam.depthTextureMode = DepthTextureMode.Depth;
        cam.nearClipPlane = 1.25f;
        cam.farClipPlane = 20000f;
        cam.fieldOfView = 30f;
        cam.targetTexture = _target;
        cameraObject.transform.position = Vector3.zero;
        cameraObject.transform.LookAt(facadeAt);

        // As TemporalAA builds them. Before the see-through queue: the un-jittered copy, bound as the
        // depth texture (and written into the depth buffer); after it: the camera's own back. The test's
        // reads of the depth texture round them, and the probe plane drawn after the queue.
        int idUnjittered = Shader.PropertyToID("_RLDepthUnjittered");
        int idDepth = Shader.PropertyToID("_CameraDepthTexture");
        var readBefore = new CommandBuffer { name = "test depth before" };
        readBefore.Blit(BuiltinRenderTextureType.CameraTarget, _depthBefore, _depthRead, 0);
        readBefore.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
        var texture = Unjitter(idUnjittered, idDepth, false);
        var full = Unjitter(idUnjittered, idDepth, true);
        var back = Back(idUnjittered, idDepth, false);
        var fullBack = Back(idUnjittered, idDepth, true);
        var readAfter = new CommandBuffer { name = "test depth after" };
        readAfter.Blit(BuiltinRenderTextureType.CameraTarget, _depthAfter, _depthRead, 0);
        readAfter.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
        // 10 m behind the facade, larger than it: hidden by the facade wherever it is, seen round it.
        var probe = new CommandBuffer { name = "test probe behind" };
        probe.DrawMesh(_quad, Matrix4x4.TRS(facadeAt - toward * 10f, facing, new Vector3(size * 2f, size * 2f, 1f)), _probe, 0, 0);

        // The reference: no jitter at all.
        Color[] refOn = Draw(cam, plane, true, Vector2.zero, false);
        Color[] refOff = Draw(cam, plane, false, Vector2.zero, false);
        var reference = new float[Width * Height];
        float peak = 0f;
        for (int i = 0; i < reference.Length; i++)
        {
            reference[i] = refOn[i].r - refOff[i].r;
            peak = Mathf.Max(peak, reference[i]);
        }

        // Where the plane is well inside its own edges, where the box hides it well inside, and where the
        // facade covers the screen (the probe behind it must not show there).
        float lit = 0.02f * peak;
        var inside = new bool[reference.Length];
        var hidden = new bool[reference.Length];
        var onFacade = new bool[reference.Length];
        int insideCount = 0;
        for (int y = 2; y < Height - 2; y++)
            for (int x = 2; x < Width - 2; x++)
            {
                bool allLit = true, allDark = true, allFacade = true;
                for (int dy = -2; dy <= 2; dy++)
                    for (int dx = -2; dx <= 2; dx++)
                    {
                        int j = (y + dy) * Width + x + dx;
                        allLit &= reference[j] > lit;
                        allDark &= reference[j] <= 1e-6f;
                        allFacade &= refOff[j].r > 1e-3f;
                    }
                int i = y * Width + x;
                inside[i] = allLit;
                hidden[i] = allDark && BoxCovers(cam, box, x, y);
                onFacade[i] = allFacade;
                if (allLit) insideCount++;
            }
        output.AppendLine("scene " + name + " peak " + S(peak) + " inside " + insideCount);

        var cases = new[]
        {
            new { Name = "none", Jittered = false, Mode = 0 },
            new { Name = "jittered", Jittered = true, Mode = 0 },
            new { Name = "texture", Jittered = false, Mode = 1 },
            new { Name = "full", Jittered = false, Mode = 2 },
        };
        foreach (var c in cases)
        {
            if (c.Mode > 0)
            {
                cam.AddCommandBuffer(CameraEvent.BeforeForwardAlpha, readBefore);
                cam.AddCommandBuffer(CameraEvent.BeforeForwardAlpha, c.Mode == 2 ? full : texture);
                cam.AddCommandBuffer(CameraEvent.AfterForwardAlpha, c.Mode == 2 ? fullBack : back);
                cam.AddCommandBuffer(CameraEvent.AfterForwardAlpha, readAfter);
                cam.AddCommandBuffer(CameraEvent.AfterForwardAlpha, probe);
            }

            var frames = new float[Samples][];
            double errorSum = 0.0;
            float hiddenWorst = 0f, depthWorst = 0f, probeOnFacade = 0f, probeSeen = 0f;
            long counted = 0;
            for (int k = 0; k < Samples; k++)
            {
                var jitter = new Vector2(Halton(k, 2), Halton(k, 3));
                Shader.SetGlobalVector("_RLDepthUnjitter", new Vector4(-jitter.x / Width, -jitter.y / Height, Width, Height));
                Color[] on = Draw(cam, plane, true, jitter, c.Jittered);
                if (c.Mode > 0)
                    depthWorst = Mathf.Max(depthWorst, Differs(_depthBefore, _depthAfter));
                Color[] off = Draw(cam, plane, false, jitter, c.Jittered);
                frames[k] = new float[reference.Length];
                for (int i = 0; i < reference.Length; i++)
                {
                    float v = on[i].r - off[i].r;
                    frames[k][i] = v;
                    if (inside[i])
                    {
                        errorSum += Mathf.Abs(v - reference[i]) / reference[i];
                        counted++;
                    }
                    else if (hidden[i])
                        hiddenWorst = Mathf.Max(hiddenWorst, v / peak);
                    if (c.Mode > 0 && onFacade[i])
                        probeOnFacade = Mathf.Max(probeOnFacade, off[i].g - off[i].r);
                    if (c.Mode > 0 && refOff[i].g < 1e-3f)
                        probeSeen = Mathf.Max(probeSeen, off[i].g);
                }
            }

            // Frame to frame: each pixel's spread over the eight frames over its mean.
            double flickerSum = 0.0;
            float flickerWorst = 0f;
            for (int i = 0; i < reference.Length; i++)
            {
                if (!inside[i])
                    continue;
                float lo = float.MaxValue, hi = float.MinValue, sum = 0f;
                for (int k = 0; k < Samples; k++)
                {
                    lo = Mathf.Min(lo, frames[k][i]);
                    hi = Mathf.Max(hi, frames[k][i]);
                    sum += frames[k][i];
                }
                float spread = (hi - lo) / Mathf.Max(sum / Samples, 1e-6f);
                flickerSum += spread;
                flickerWorst = Mathf.Max(flickerWorst, spread);
            }

            if (c.Mode > 0)
            {
                cam.RemoveCommandBuffer(CameraEvent.BeforeForwardAlpha, readBefore);
                cam.RemoveCommandBuffer(CameraEvent.BeforeForwardAlpha, c.Mode == 2 ? full : texture);
                cam.RemoveCommandBuffer(CameraEvent.AfterForwardAlpha, c.Mode == 2 ? fullBack : back);
                cam.RemoveCommandBuffer(CameraEvent.AfterForwardAlpha, readAfter);
                cam.RemoveCommandBuffer(CameraEvent.AfterForwardAlpha, probe);
            }

            output.AppendLine("case " + name + " " + c.Name + " error " + S((float)(errorSum / Math.Max(counted, 1))) +
                              " flicker " + S((float)(flickerSum / Math.Max(insideCount, 1))) + " flickerworst " + S(flickerWorst) +
                              " hidden " + S(hiddenWorst) + " depthback " + S(depthWorst) +
                              " probefacade " + S(probeOnFacade) + " probeseen " + S(probeSeen));
        }

        UnityEngine.Object.DestroyImmediate(facade);
        UnityEngine.Object.DestroyImmediate(plane);
        UnityEngine.Object.DestroyImmediate(box);
        UnityEngine.Object.DestroyImmediate(cameraObject);
    }

    /// <summary>TemporalAA.RestoresByCopy's rule (keep the two the same): the camera's depth copied and the copy bound back off Direct3D 11.</summary>
    private static bool ByCopy
    {
        get { return SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11; }
    }

    /// <summary>
    /// TemporalAA's _depthCopy: a RenderTexture OBJECT, not a temporary -- on OpenGL Core a global set in
    /// one buffer to a temporary another buffer made (or to BuiltinRenderTextureType.Depth) is ignored
    /// (2026-12-05: a temporary left the un-jittered copy bound, depth back off 250..1200 x; this 0).
    /// </summary>
    private static RenderTexture _depthCopy;

    private static RenderTexture DepthCopy
    {
        get
        {
            if (_depthCopy == null)
                _depthCopy = new RenderTexture(Width, Height, 0, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear) { filterMode = FilterMode.Point };
            return _depthCopy;
        }
    }

    /// <summary>TemporalAA's buffer before the see-through queue (with or without the depth buffer).</summary>
    private static CommandBuffer Unjitter(int idUnjittered, int idDepth, bool buffer)
    {
        var cb = new CommandBuffer { name = "RealLight depth un-jittered" };
        if (ByCopy)
            cb.Blit(BuiltinRenderTextureType.CameraTarget, DepthCopy, _taa, 6);

        cb.GetTemporaryRT(idUnjittered, -1, -1, 0, FilterMode.Point, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear);
        cb.Blit(BuiltinRenderTextureType.CameraTarget, idUnjittered, _taa, 3);
        cb.SetGlobalTexture(idDepth, idUnjittered);
        cb.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
        if (buffer)
            cb.DrawMesh(_clipQuad, Matrix4x4.identity, _taa, 0, 4);
        return cb;
    }

    /// <summary>TemporalAA's buffer after it.</summary>
    private static CommandBuffer Back(int idUnjittered, int idDepth, bool buffer)
    {
        var cb = new CommandBuffer { name = "RealLight depth back" };
        cb.SetGlobalTexture(idDepth, ByCopy ? new RenderTargetIdentifier(DepthCopy) : new RenderTargetIdentifier(BuiltinRenderTextureType.Depth));
        if (buffer)
            cb.DrawMesh(_clipQuad, Matrix4x4.identity, _taa, 0, 5);
        cb.ReleaseTemporaryRT(idUnjittered);
        return cb;
    }

    /// <summary>The whole target in clip space (RealLight/Taa's VertClip passes it through).</summary>
    private static Mesh ClipQuad()
    {
        var mesh = new Mesh();
        mesh.vertices = new[] { new Vector3(-1f, -1f, 0f), new Vector3(1f, -1f, 0f), new Vector3(-1f, 1f, 0f), new Vector3(1f, 1f, 0f) };
        mesh.triangles = new[] { 0, 2, 1, 1, 2, 3 };
        mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 100000f);
        return mesh;
    }

    private static Color[] Draw(Camera cam, GameObject plane, bool on, Vector2 jitter, bool jitteredTransparents)
    {
        plane.SetActive(on);
        cam.ResetProjectionMatrix();
        cam.nonJitteredProjectionMatrix = cam.projectionMatrix;
        cam.projectionMatrix = Perspective(cam, jitter);
        cam.useJitteredProjectionMatrixForTransparentRendering = jitteredTransparents;
        cam.Render();
        cam.ResetProjectionMatrix();
        RenderTexture.active = _target;
        _read.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false);
        _read.Apply(false);
        RenderTexture.active = null;
        return _read.GetPixels();
    }

    /// <summary>The largest relative difference between the depth read before the see-through queue and after it.</summary>
    private static float Differs(RenderTexture a, RenderTexture b)
    {
        RenderTexture.active = a;
        _read.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false);
        Color[] pa = _read.GetPixels();
        RenderTexture.active = b;
        _read.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false);
        Color[] pb = _read.GetPixels();
        RenderTexture.active = null;
        // A read after the see-through queue may come out upside down (Direct3D's flip): the better of the two.
        float worst = 0f, flipped = 0f;
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                int i = y * Width + x, j = (Height - 1 - y) * Width + x;
                float scale = Mathf.Max(pa[i].r, 1e-3f);
                worst = Mathf.Max(worst, Mathf.Abs(pa[i].r - pb[i].r) / scale);
                flipped = Mathf.Max(flipped, Mathf.Abs(pa[i].r - pb[j].r) / scale);
            }
        return Mathf.Min(worst, flipped);
    }

    private static bool BoxCovers(Camera cam, GameObject box, int x, int y)
    {
        Ray ray = cam.ScreenPointToRay(new Vector3(x + 0.5f, y + 0.5f, 0f));
        return box.GetComponent<Collider>().bounds.IntersectRay(ray);
    }

    // TemporalAA's (PPv1's): the Halton (2, 3) sequence, the frustum moved by the jitter in pixels.
    private static float Halton(int index, int radix)
    {
        float result = 0f, fraction = 1f / radix;
        while (index > 0)
        {
            result += (index % radix) * fraction;
            index /= radix;
            fraction /= radix;
        }

        return result;
    }

    private static Matrix4x4 Perspective(Camera camera, Vector2 offset)
    {
        float vertical = Mathf.Tan(0.5f * Mathf.Deg2Rad * camera.fieldOfView);
        float horizontal = vertical * camera.aspect;
        float near = camera.nearClipPlane, far = camera.farClipPlane;
        offset.x *= horizontal / (0.5f * camera.pixelWidth);
        offset.y *= vertical / (0.5f * camera.pixelHeight);
        float left = (offset.x - horizontal) * near, right = (offset.x + horizontal) * near;
        float top = (offset.y + vertical) * near, bottom = (offset.y - vertical) * near;
        var m = new Matrix4x4();
        m[0, 0] = 2f * near / (right - left);
        m[0, 2] = (right + left) / (right - left);
        m[1, 1] = 2f * near / (top - bottom);
        m[1, 2] = (top + bottom) / (top - bottom);
        m[2, 2] = -(far + near) / (far - near);
        m[2, 3] = -(2f * far * near) / (far - near);
        m[3, 2] = -1f;
        return m;
    }

    private static GameObject Make(string name, Material material, Vector3 position, Quaternion rotation, Vector3 scale)
    {
        GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        quad.name = name;
        UnityEngine.Object.DestroyImmediate(quad.GetComponent<Collider>());
        quad.GetComponent<Renderer>().sharedMaterial = material;
        quad.transform.position = position;
        quad.transform.rotation = rotation;
        quad.transform.localScale = scale;
        return quad;
    }

    private static string S(float v)
    {
        return v.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
    }
}
