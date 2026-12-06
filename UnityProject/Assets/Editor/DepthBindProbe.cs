using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Unity's "Dimensions of color surface does not match dimensions of depth surface" (2026-11-25: 49 449 times in
/// one game session). Each way the mod binds a target of its own, alone on a legacy deferred HDR camera at its
/// camera event, the warnings counted over four renders (the log's own lines between markers, and the callback):
/// with a depth of BuiltinRenderTextureType.None (the shade by pixel's gather until 2026-11-27: Unity 5.6 warns on
/// EVERY bind naming None, one target or several, full size or not), with the first target's own depth (the fix),
/// and a single target bound alone (the history, the depth pyramid, the sun glare's 1 x 1). What the binds draw is
/// read back and compared, old against new. Then the mod's binds as they are now run as Dynamic Resolution draws:
/// the camera's target swapped smaller and larger, two renders a frame, a size change between frames.
/// Writes UnityProject\depth-bind-output.txt (tools\test-depth-binds.ps1 reads it).
/// </summary>
public static class DepthBindProbe
{
    private const string Warning = "Dimensions of color surface does not match dimensions of depth surface";
    private static int _warnings;

    private static void OnLog(string message, string stack, LogType type)
    {
        if (message.Contains(Warning)) _warnings++;
    }

    public static void Run()
    {
        var output = new StringBuilder();
        string outPath = Path.Combine(Directory.GetCurrentDirectory(), "depth-bind-output.txt");
        Application.logMessageReceivedThreaded += OnLog;
        try
        {
            Probe(output);
        }
        catch (Exception e)
        {
            output.AppendLine("EXCEPTION " + e);
        }
        Application.logMessageReceivedThreaded -= OnLog;
        File.WriteAllText(outPath, output.ToString());
        EditorApplication.Exit(0);
    }

    private const int W = 640, H = 360;

    private static void Probe(StringBuilder output)
    {
        Shader indirectShader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/RealLight/Indirect.shader");
        if (indirectShader == null || !indirectShader.isSupported)
            throw new Exception("Assets/RealLight/Indirect.shader " + (indirectShader == null ? "missing" : "not supported"));
        var material = new Material(indirectShader);
        Mesh quad = Quad();

        // A small scene: a floor and a box under a sun, seen by a legacy deferred HDR camera as the game's.
        var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
        floor.transform.localScale = new Vector3(20f, 1f, 20f);
        var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        box.transform.position = new Vector3(0f, 2f, 10f);
        box.transform.localScale = new Vector3(4f, 4f, 4f);
        var sunObject = new GameObject("sun");
        var sun = sunObject.AddComponent<Light>();
        sun.type = LightType.Directional;
        sun.transform.rotation = Quaternion.Euler(40f, 30f, 0f);
        sun.shadows = LightShadows.Soft;

        var camObject = new GameObject("probe camera");
        var cam = camObject.AddComponent<Camera>();
        cam.renderingPath = RenderingPath.DeferredLighting;
        cam.allowHDR = true;
        cam.allowMSAA = false;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.2f, 0.3f, 0.5f, 0f);
        cam.transform.position = new Vector3(0f, 6f, -10f);
        cam.transform.LookAt(new Vector3(0f, 1f, 10f));
        cam.farClipPlane = 1000f;
        cam.depthTextureMode = DepthTextureMode.Depth;

        var screen = new RenderTexture(W, H, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        screen.Create();
        cam.targetTexture = screen;

        // The history as IndirectLight sizes it (half the picture), its globals as the mod sets them.
        var history = new RenderTexture(W / 2, H / 2, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { filterMode = FilterMode.Bilinear };
        history.Create();
        Shader.SetGlobalVector("_RLHistorySize", new Vector4(W / 2, H / 2, 2f / W, 2f / H));
        Shader.SetGlobalVector("_RLBounce", new Vector4(0f, 0.05f, 0f, 0f));
        Shader.SetGlobalVector("_RLDepthMipDst", new Vector4(W / 2, H / 2, 2f / W, 2f / H));
        Shader.SetGlobalVector("_RLIndirect", new Vector4(50f, 0f, 0f, 0f));

        // What the gather's first target holds, copied out (a Blit: no depth named) for the comparison.
        var gatherOut = new RenderTexture(W, H, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        gatherOut.Create();
        var quarter = new RenderTexture(W / 4, H / 4, 0, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear);
        quarter.Create();
        var one = new RenderTexture(1, 1, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        one.Create();

        var cases = new List<KeyValuePair<string, KeyValuePair<CameraEvent, CommandBuffer>>>();
        Action<string, CameraEvent, CommandBuffer> add = (n, e, b) => cases.Add(new KeyValuePair<string, KeyValuePair<CameraEvent, CommandBuffer>>(n, new KeyValuePair<CameraEvent, CommandBuffer>(e, b)));
        add("none", CameraEvent.AfterFinalPass, null);
        add("gather-half-old", CameraEvent.BeforeFinalPass, Gather(material, quad, W / 2, H / 2, false, gatherOut));
        add("gather-half-new", CameraEvent.BeforeFinalPass, Gather(material, quad, W / 2, H / 2, true, gatherOut));
        add("gather-full-old", CameraEvent.BeforeFinalPass, Gather(material, quad, W, H, false, gatherOut));
        add("gather-full-new", CameraEvent.BeforeFinalPass, Gather(material, quad, W, H, true, gatherOut));
        add("history", CameraEvent.AfterFinalPass, History(material, quad, history, false));
        add("history-none", CameraEvent.AfterFinalPass, History(material, quad, history, true));
        add("pyramid", CameraEvent.BeforeFinalPass, Bind(material, quad, quarter, 4, false));
        add("pyramid-none", CameraEvent.BeforeFinalPass, Bind(material, quad, quarter, 4, true));
        add("sunglare", CameraEvent.AfterImageEffects, Bind(material, quad, one, 3, false));
        add("half-blit", CameraEvent.BeforeImageEffects, BlitOnly(W / 2, H / 2));

        var read = new Texture2D(W, H, TextureFormat.RGBAFloat, false, true);
        var readHistory = new Texture2D(W / 2, H / 2, TextureFormat.RGBAFloat, false, true);
        var pictures = new Dictionary<string, Color[]>();
        var drawn = new Dictionary<string, Color[]>();
        foreach (var c in cases)
        {
            CameraEvent at = c.Value.Key;
            CommandBuffer cb = c.Value.Value;
            ClearRt(history);
            ClearRt(gatherOut);
            if (cb != null)
                cam.AddCommandBuffer(at, cb);
            Debug.Log("PROBE case " + c.Key + " starts");
            _warnings = 0;
            for (int f = 0; f < 4; f++)
                cam.Render();
            GL.Flush();
            int warnings = _warnings;
            Debug.Log("PROBE case " + c.Key + " ends");
            if (cb != null)
                cam.RemoveCommandBuffer(at, cb);
            pictures[c.Key] = ReadRt(screen, read);
            drawn[c.Key] = c.Key.StartsWith("history") ? ReadRt(history, readHistory) : ReadRt(gatherOut, read);
            output.AppendLine("case " + c.Key + " " + at + " renders 4 warnings " + warnings);
        }

        output.AppendLine("same gather-half " + Differ(drawn["gather-half-old"], drawn["gather-half-new"]) + " drawn " + Lit(drawn["gather-half-new"]));
        output.AppendLine("same gather-full " + Differ(drawn["gather-full-old"], drawn["gather-full-new"]) + " drawn " + Lit(drawn["gather-full-new"]));
        output.AppendLine("same history " + Differ(drawn["history"], drawn["history-none"]) + " drawn " + Lit(drawn["history"]));
        output.AppendLine("same picture " + Differ(pictures["none"], pictures["gather-half-new"]) + " " + Differ(pictures["none"], pictures["history"]));

        // Dynamic Resolution: the mod's binds as they are now (the gather at half size with its own depth, the
        // history bound alone), the camera's target swapped at onPreCull for one smaller and one larger than the
        // screen and set back after the render, two renders a frame, then the screen's size again.
        CommandBuffer gatherNow = Gather(material, quad, W / 2, H / 2, true, gatherOut);
        CommandBuffer historyNow = History(material, quad, history, false);
        cam.AddCommandBuffer(CameraEvent.BeforeFinalPass, gatherNow);
        cam.AddCommandBuffer(CameraEvent.AfterFinalPass, historyNow);
        Debug.Log("PROBE case dr starts");
        foreach (var size in new[] { new Vector2(W * 3 / 4, H * 3 / 4), new Vector2(W * 3 / 2, H * 3 / 2) })
        {
            var swapped = new RenderTexture((int)size.x, (int)size.y, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            swapped.Create();
            ClearRt(history);
            _warnings = 0;
            for (int f = 0; f < 3; f++)
                for (int twice = 0; twice < 2; twice++)
                {
                    cam.targetTexture = swapped;
                    cam.Render();
                    cam.targetTexture = screen;
                }
            GL.Flush();
            output.AppendLine("dr " + (int)size.x + "x" + (int)size.y + " twice a frame, 3 frames: warnings " + _warnings + " history drawn " + Lit(ReadRt(history, readHistory)) + " gather drawn " + Lit(ReadRt(gatherOut, read)));
            swapped.Release();
        }
        _warnings = 0;
        cam.Render();
        GL.Flush();
        output.AppendLine("dr back to " + W + "x" + H + ": warnings " + _warnings);
        Debug.Log("PROBE case dr ends");
        cam.RemoveCommandBuffer(CameraEvent.BeforeFinalPass, gatherNow);
        cam.RemoveCommandBuffer(CameraEvent.AfterFinalPass, historyNow);
    }

    /// <summary>
    /// The shade by pixel's gather binding (IndirectLight.Build): two temporary targets at once, depth None (as it
    /// was) or the first target's own (now); the depth pyramid's first pass drawn (it reads only the depth and the
    /// normals); the first target copied out for the comparison.
    /// </summary>
    private static CommandBuffer Gather(Material material, Mesh quad, int w, int h, bool own, RenderTexture copyOut)
    {
        int a = Shader.PropertyToID("_RLProbeA"), b = Shader.PropertyToID("_RLProbeB");
        var cb = new CommandBuffer { name = "probe gather" };
        cb.GetTemporaryRT(a, w, h, 0, FilterMode.Point, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        cb.GetTemporaryRT(b, w, h, 0, FilterMode.Point, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        cb.SetRenderTarget(new RenderTargetIdentifier[] { a, b }, own ? (RenderTargetIdentifier)a : (RenderTargetIdentifier)BuiltinRenderTextureType.None);
        cb.DrawMesh(quad, Matrix4x4.identity, material, 0, 4);
        cb.Blit(a, copyOut);
        cb.ReleaseTemporaryRT(a);
        cb.ReleaseTemporaryRT(b);
        return cb;
    }

    /// <summary>The bounce's history as IndirectLight.BuildHistory records it (the history bound alone), or with depth None.</summary>
    private static CommandBuffer History(Material material, Mesh quad, RenderTexture history, bool none)
    {
        int half = Shader.PropertyToID("_RLColourHalf");
        var cb = new CommandBuffer { name = "RealLight bounce history" };
        cb.GetTemporaryRT(half, history.width, history.height, 0, FilterMode.Bilinear, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        cb.Blit(BuiltinRenderTextureType.CameraTarget, half);
        if (none)
            cb.SetRenderTarget(history, BuiltinRenderTextureType.None);
        else
            cb.SetRenderTarget(history);
        cb.DrawMesh(quad, Matrix4x4.identity, material, 0, 3);
        cb.ReleaseTemporaryRT(half);
        return cb;
    }

    private static CommandBuffer BlitOnly(int w, int h)
    {
        int id = Shader.PropertyToID("_RLProbeHalf");
        var cb = new CommandBuffer { name = "probe blit" };
        cb.GetTemporaryRT(id, w, h, 0, FilterMode.Bilinear, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        cb.Blit(BuiltinRenderTextureType.CameraTarget, id);
        cb.ReleaseTemporaryRT(id);
        return cb;
    }

    private static CommandBuffer Bind(Material material, Mesh quad, RenderTexture target, int pass, bool none)
    {
        var cb = new CommandBuffer { name = "probe bind" };
        if (none)
            cb.SetRenderTarget(target, BuiltinRenderTextureType.None);
        else
            cb.SetRenderTarget(target);
        cb.DrawMesh(quad, Matrix4x4.identity, material, 0, pass);
        return cb;
    }

    private static void ClearRt(RenderTexture rt)
    {
        RenderTexture was = RenderTexture.active;
        RenderTexture.active = rt;
        GL.Clear(false, true, Color.clear);
        RenderTexture.active = was;
    }

    private static Color[] ReadRt(RenderTexture rt, Texture2D read)
    {
        RenderTexture was = RenderTexture.active;
        RenderTexture.active = rt;
        read.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        read.Apply();
        RenderTexture.active = was;
        return read.GetPixels();
    }

    private static string Differ(Color[] a, Color[] b)
    {
        int n = 0;
        float most = 0f;
        for (int i = 0; i < a.Length; i++)
        {
            float d = Mathf.Max(Mathf.Max(Mathf.Abs(a[i].r - b[i].r), Mathf.Abs(a[i].g - b[i].g)), Mathf.Max(Mathf.Abs(a[i].b - b[i].b), Mathf.Abs(a[i].a - b[i].a)));
            if (d > 0f) n++;
            most = Mathf.Max(most, d);
        }
        return n + "px-differ(most " + most.ToString("R") + ")";
    }

    private static string Lit(Color[] a)
    {
        int n = 0;
        foreach (Color c in a)
            if (Mathf.Abs(c.r) + Mathf.Abs(c.g) + Mathf.Abs(c.b) > 1e-4f) n++;
        return n + "/" + a.Length;
    }

    private static Mesh Quad()
    {
        var quad = new Mesh();
        quad.vertices = new[] { new Vector3(-1f, -1f, 0f), new Vector3(1f, -1f, 0f), new Vector3(1f, 1f, 0f), new Vector3(-1f, 1f, 0f) };
        quad.triangles = new[] { 0, 1, 2, 0, 2, 3 };
        quad.bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f);
        return quad;
    }
}
