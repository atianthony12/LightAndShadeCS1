using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// The engine facts Light and Shade's Dynamic Resolution / Lumina support stands on, probed the way those mods
/// really draw (Assets/DrProbe/DrProbeDummy: the game's camera DISABLED, rendered by hand from the stand-in
/// camera's OnRenderImage with its target set BEFORE Render(); not swapped at onPreCull as the older tests do):
/// <list type="bullet">
/// <item>Camera.main is the stand-in;</item>
/// <item>the game camera's callbacks (Camera.onPreCull, OnPreCull, OnPreRender, OnPostRender, OnRenderImage)
/// all fire, and see the target's size (pixelWidth, the image effect's source, the depth texture);</item>
/// <item>a buffer at AfterImageEffects drawing to CameraTarget lands in the target (with and without an image
/// effect on the camera);</item>
/// <item>a buffer swapped in Camera.onPreCull runs in that same render; a texture an attached buffer writes,
/// resized (Release, size, Create) in onPreCull, is written at its new size in that render;</item>
/// <item>two renders a frame at two sizes; outside the render pixelWidth is the screen's, or the target's
/// while one is left set (Lumina's SetSSAAFactor leaves it until the next render).</item>
/// </list>
/// Writes UnityProject\dr-camera-output.txt (tools\test-dr-camera.ps1 reads it).
/// </summary>
public static class DrCameraProbe
{
    private const int W = 640, H = 360;

    public static void Run()
    {
        var output = new StringBuilder();
        string outPath = Path.Combine(Directory.GetCurrentDirectory(), "dr-camera-output.txt");
        try
        {
            Probe(output);
        }
        catch (Exception e)
        {
            output.AppendLine("EXCEPTION " + e);
        }

        File.WriteAllText(outPath, output.ToString());
        EditorApplication.Exit(0);
    }

    private static Camera _game;

    private static void Probe(StringBuilder output)
    {
        var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
        floor.transform.localScale = new Vector3(20f, 1f, 20f);
        var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        box.transform.position = new Vector3(0f, 2f, 10f);
        box.transform.localScale = new Vector3(4f, 4f, 4f);
        var sun = new GameObject("sun").AddComponent<Light>();
        sun.type = LightType.Directional;
        sun.transform.rotation = Quaternion.Euler(40f, 30f, 0f);

        // The game's camera: legacy deferred, HDR, the depth texture asked for -- disabled, still tagged MainCamera.
        var gameObject = new GameObject("Main Camera");
        gameObject.tag = "MainCamera";
        _game = gameObject.AddComponent<Camera>();
        _game.renderingPath = RenderingPath.DeferredLighting;
        _game.allowHDR = true;
        _game.allowMSAA = false;
        _game.clearFlags = CameraClearFlags.SolidColor;
        _game.backgroundColor = new Color(0.2f, 0.3f, 0.5f, 0f);
        _game.transform.position = new Vector3(0f, 6f, -10f);
        _game.transform.LookAt(new Vector3(0f, 1f, 10f));
        _game.depthTextureMode = DepthTextureMode.Depth;
        _game.enabled = false;
        var watcher = gameObject.AddComponent<DrProbeWatcher>();

        // The stand-in: culling mask 0, depth -3, tagged MainCamera, drawing to the "screen".
        var screen = Target(W, H, "screen");
        var dummyObject = new GameObject("Lumina dynamic resolution");
        dummyObject.tag = "MainCamera";
        var dummyCamera = dummyObject.AddComponent<Camera>();
        dummyCamera.cullingMask = 0;
        dummyCamera.depth = -3f;
        dummyCamera.targetTexture = screen;
        var dummy = dummyObject.AddComponent<DrProbeDummy>();
        dummy.Game = _game;

        RenderTexture small = Target(W / 2, H / 2, "small"), large = Target(W * 2, H * 2, "large");

        output.AppendLine("main " + (Camera.main == dummyCamera ? "stand-in" : Camera.main == _game ? "game" : Camera.main == null ? "none" : Camera.main.name));

        // The global hook, as IndirectLight / SunGlarePass / FrameRecorder use it.
        var hooked = new StringBuilder();
        Camera.CameraCallback preCull = c =>
        {
            if (c == _game)
                hooked.Append("[onPreCull " + c.pixelWidth + "x" + c.pixelHeight + " target " + (c.targetTexture == null ? "null" : c.targetTexture.name) + "]");
        };
        Camera.onPreCull += preCull;

        // 1. Callbacks and sizes, one smaller render.
        dummy.Targets = new[] { small };
        watcher.Seen.Clear();
        dummyCamera.Render();
        output.AppendLine("callbacks " + string.Join(" | ", watcher.Seen.ToArray()) + " | " + hooked);
        output.AppendLine("ran " + dummy.Ran);

        // 2. An image effect on the game's camera, smaller then larger.
        var effect = gameObject.AddComponent<DrProbeEffect>();
        foreach (RenderTexture rt in new[] { small, large })
        {
            dummy.Targets = new[] { rt };
            effect.Seen.Clear();
            dummyCamera.Render();
            output.AppendLine("effect " + rt.name + " " + string.Join(" | ", effect.Seen.ToArray()));
        }

        // 3. A buffer at AfterImageEffects clearing CameraTarget to magenta: where does it land?
        var magenta = new CommandBuffer { name = "probe after image effects" };
        magenta.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
        magenta.ClearRenderTarget(false, true, Color.magenta);
        foreach (bool withEffect in new[] { true, false })
        {
            effect.enabled = withEffect;
            _game.AddCommandBuffer(CameraEvent.AfterImageEffects, magenta);
            dummy.Targets = new[] { small };
            Clear(small, Color.black);
            Clear(screen, Color.black);
            Color inTarget = Color.black;
            dummy.AfterRender = i => inTarget = Read(small);
            dummyCamera.Render();
            dummy.AfterRender = null;
            _game.RemoveCommandBuffer(CameraEvent.AfterImageEffects, magenta);
            output.AppendLine("after-image-effects " + (withEffect ? "effect" : "no-effect") + " target " + S(inTarget) + " screen " + S(Read(screen)));
        }

        effect.enabled = true;

        // 4. A buffer swapped in onPreCull: green attached, blue put in its place as the render begins.
        var green = new CommandBuffer { name = "probe green" };
        green.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
        green.ClearRenderTarget(false, true, Color.green);
        var blue = new CommandBuffer { name = "probe blue" };
        blue.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
        blue.ClearRenderTarget(false, true, Color.blue);
        _game.AddCommandBuffer(CameraEvent.AfterImageEffects, green);
        Camera.CameraCallback swap = c =>
        {
            if (c != _game) return;
            c.RemoveCommandBuffer(CameraEvent.AfterImageEffects, green);
            c.RemoveCommandBuffer(CameraEvent.AfterImageEffects, blue);
            c.AddCommandBuffer(CameraEvent.AfterImageEffects, blue);
        };
        Camera.onPreCull += swap;
        Color swapped = Color.black;
        dummy.Targets = new[] { small };
        dummy.AfterRender = i => swapped = Read(small);
        dummyCamera.Render();
        dummy.AfterRender = null;
        Camera.onPreCull -= swap;
        _game.RemoveCommandBuffer(CameraEvent.AfterImageEffects, blue);
        _game.RemoveCommandBuffer(CameraEvent.AfterImageEffects, green);
        output.AppendLine("swap-in-precull " + S(swapped));

        // 4b. A buffer left attached and re-recorded in place in onPreCull (GlarePass, LensPass): green, then blue.
        var inPlace = new CommandBuffer { name = "probe in place" };
        inPlace.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
        inPlace.ClearRenderTarget(false, true, Color.green);
        _game.AddCommandBuffer(CameraEvent.AfterImageEffects, inPlace);
        Camera.CameraCallback rerecord = c =>
        {
            if (c != _game) return;
            inPlace.Clear();
            inPlace.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
            inPlace.ClearRenderTarget(false, true, Color.blue);
        };
        Camera.onPreCull += rerecord;
        Color rerecorded = Color.black;
        dummy.AfterRender = i => rerecorded = Read(small);
        dummyCamera.Render();
        dummy.AfterRender = null;
        Camera.onPreCull -= rerecord;
        _game.RemoveCommandBuffer(CameraEvent.AfterImageEffects, inPlace);
        output.AppendLine("rerecord-in-precull " + S(rerecorded));

        // 5. A texture an attached buffer writes, resized in onPreCull to the render's size.
        var kept = new RenderTexture(64, 64, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { name = "kept" };
        kept.Create();
        var copy = new CommandBuffer { name = "probe copy" };
        copy.Blit(BuiltinRenderTextureType.CameraTarget, kept);
        _game.AddCommandBuffer(CameraEvent.BeforeImageEffects, copy);
        Camera.CameraCallback resize = c =>
        {
            if (c != _game || (kept.width == c.pixelWidth && kept.height == c.pixelHeight)) return;
            kept.Release();
            kept.width = c.pixelWidth;
            kept.height = c.pixelHeight;
            kept.Create();
        };
        Camera.onPreCull += resize;
        foreach (RenderTexture rt in new[] { small, large, small })
        {
            Clear(kept, Color.black);
            dummy.Targets = new[] { rt };
            dummyCamera.Render();
            Color plain = Read(rt);
            output.AppendLine("resize-in-precull " + rt.name + " kept " + kept.width + "x" + kept.height + " " + S(Read(kept)) + " target " + S(plain));
        }

        Camera.onPreCull -= resize;
        _game.RemoveCommandBuffer(CameraEvent.BeforeImageEffects, copy);

        // 6. Two renders a frame at two sizes (both mods at once).
        hooked.Length = 0;
        watcher.Seen.Clear();
        effect.Seen.Clear();
        Clear(small, Color.black);
        Clear(large, Color.black);
        dummy.Targets = new[] { small, large };
        int frame = Time.frameCount;
        dummyCamera.Render();
        output.AppendLine("twice " + hooked + " effect " + string.Join(" | ", effect.Seen.ToArray()) + " small " + S(Read(small)) + " large " + S(Read(large)) +
                          " frame " + frame + "->" + Time.frameCount);

        // 7. Outside the render.
        output.AppendLine("outside null-target " + _game.pixelWidth + "x" + _game.pixelHeight + " screen " + Screen.width + "x" + Screen.height);
        _game.targetTexture = large;
        output.AppendLine("outside target-left-set " + _game.pixelWidth + "x" + _game.pixelHeight);
        _game.targetTexture = null;

        Camera.onPreCull -= preCull;
    }

    private static RenderTexture Target(int w, int h, string name)
    {
        var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { name = name };
        rt.Create();
        return rt;
    }

    private static void Clear(RenderTexture rt, Color colour)
    {
        RenderTexture was = RenderTexture.active;
        RenderTexture.active = rt;
        GL.Clear(true, true, colour);
        RenderTexture.active = was;
    }

    /// <summary>The centre pixel, through an 8-bit copy.</summary>
    private static Color Read(RenderTexture rt)
    {
        var tmp = RenderTexture.GetTemporary(rt.width, rt.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
        Graphics.Blit(rt, tmp);
        RenderTexture was = RenderTexture.active;
        RenderTexture.active = tmp;
        var tex = new Texture2D(1, 1, TextureFormat.RGBA32, false, true);
        tex.ReadPixels(new Rect(rt.width / 2, rt.height / 2, 1, 1), 0, 0, false);
        tex.Apply();
        RenderTexture.active = was;
        RenderTexture.ReleaseTemporary(tmp);
        Color c = tex.GetPixel(0, 0);
        UnityEngine.Object.DestroyImmediate(tex);
        return c;
    }

    private static string S(Color c)
    {
        return "(" + c.r.ToString("F2") + "," + c.g.ToString("F2") + "," + c.b.ToString("F2") + ")";
    }
}
