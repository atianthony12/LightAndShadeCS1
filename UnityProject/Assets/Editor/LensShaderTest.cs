using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// RealLight/Lens (the camera work, RealLight/Lighting/LensPass.cs and LensEffect.cs) in Unity 5.6 itself:
/// each pass driven as the mod drives it. The readings go to lens-test-output.txt for tools\test-lens.ps1,
/// which compares them with the formulas (RealLight/Lighting/LensMath.cs, from the built DLL).
///
///   Unity.exe -batchmode -quit -projectPath . -executeMethod LensShaderTest.Run
///
/// Written: identity (every part at 0 gives the picture back), the exposure's EV (x2 per stop), the panini
/// and the distortion's sample positions, the vignette, the flare's ghost place, the star streaks' energy
/// (Glare.shader's pass 3), the circle of confusion on a known depth, the depth of field's sharp identity
/// and a bright spot's energy, the motion blur (still: identity; moved: the smear's length).
/// </summary>
public static class LensShaderTest
{
    // The lens passes' picture (N x N, the uv of its pixel centres), the stars' quarter-size picture, the depth scenes' (W x H).
    private const int N = 64, Q = 32, F = 128;
    private const int W = 128, H = 96;
    private const float Fov = 40f;
    private const float SensorM = 0.024f;

    public static void Run()
    {
        var output = new StringBuilder();
        try
        {
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/RealLight/Lens.shader");
            Shader glare = AssetDatabase.LoadAssetAtPath<Shader>("Assets/RealLight/Glare.shader");
            output.AppendLine("shader " + (shader != null ? shader.name + " supported=" + shader.isSupported + " passes=" + new Material(shader).passCount : "MISSING"));
            output.AppendLine("glare " + (glare != null ? glare.name + " supported=" + glare.isSupported + " passes=" + new Material(glare).passCount : "MISSING"));
            var m = new Material(shader);
            var g = new Material(glare);

            // Linear, as the game's HDR picture is (GlareShaderTest's): the quads' emission is then the value given.
            PlayerSettings.colorSpace = ColorSpace.Linear;

            // The scene is black, lit by nothing but the emission the quads carry.
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = Color.black;
            RenderSettings.skybox = null;

            // Every texture a pass may sample, bound to something harmless first.
            Texture2D black = Solid(1, 1, new Color(0f, 0f, 0f, 1f));
            foreach (string name in new[] { "_RLExposureState", "_RLFocusState", "_RLCoc", "_RLBlur", "_RLFlare", "_RLFlareBright", "_RLGlareStreak" })
                Shader.SetGlobalTexture(name, black);

            Vector4 zero = Vector4.zero;
            Shader.SetGlobalVector("_RLExposure", zero);
            Shader.SetGlobalVector("_RLLens", zero);
            Shader.SetGlobalVector("_RLLens2", zero);
            Shader.SetGlobalVector("_RLLens3", zero);
            Shader.SetGlobalVector("_RLMotion", zero);
            Shader.SetGlobalVector("_RLDofFocus", zero);
            Shader.SetGlobalVector("_RLAdapt", zero);
            Shader.SetGlobalVector("_RLFocusEase", zero);
            Shader.SetGlobalVector("_RLStar", zero);

            float tanV = 0.5f, tanH = 0.75f;
            Texture2D grad = Make(N, N, (x, y) => new Color((x + 0.5f) / N, (y + 0.5f) / N, 0.5f, 1f));
            RenderTexture a = Target(N, N);

            // 1. Identity: every part at 0 gives the picture back.
            Shader.SetGlobalVector("_RLLens2", new Vector4(0f, 0f, 0f, tanH));
            Shader.SetGlobalVector("_RLLens3", new Vector4(tanV, 0f, 0f, 0f));
            Blit(m, 13, grad, a);
            output.AppendLine("identity worst " + Worst(Read(a), Read(grad)).ToString("E3", CultureInfo.InvariantCulture));

            // 2. Exposure: x2 per stop, and the compensation's sign.
            Shader.SetGlobalVector("_RLExposure", new Vector4(1f, 0f, 1f, 0f));
            Blit(m, 6, grad, a);
            output.AppendLine("ev +1 ratio " + Ratio(Read(a), Read(grad)).ToString("R", CultureInfo.InvariantCulture));
            Shader.SetGlobalVector("_RLExposure", new Vector4(-2f, 0f, 1f, 0f));
            Blit(m, 6, grad, a);
            output.AppendLine("ev -2 ratio " + Ratio(Read(a), Read(grad)).ToString("R", CultureInfo.InvariantCulture));
            Shader.SetGlobalVector("_RLExposure", zero);

            // 3. Panini (d = 0.6): where each output pixel samples, the red and green of the gradient = its uv.
            Shader.SetGlobalVector("_RLLens2", new Vector4(0f, 0f, 0.6f, tanH));
            Blit(m, 13, grad, a);
            Sample(output, "pan", Read(a));

            // 4. Distortion (k1 0.2, k2 -0.05).
            Shader.SetGlobalVector("_RLLens2", new Vector4(0.2f, -0.05f, 0f, tanH));
            Blit(m, 13, grad, a);
            Sample(output, "dis", Read(a));
            Shader.SetGlobalVector("_RLLens2", new Vector4(0f, 0f, 0f, tanH));

            // 5. Vignette, full: the picture white.
            Texture2D white = Solid(N, N, Color.white);
            Shader.SetGlobalVector("_RLLens", new Vector4(1f, 0f, 0f, 0f));
            Blit(m, 13, white, a);
            Color[] vig = Read(a);
            for (int y = 4; y < N; y += 8)
                for (int x = 4; x < N; x += 8)
                    output.AppendLine("vig " + x + " " + y + " " + vig[y * N + x].r.ToString("R", CultureInfo.InvariantCulture));
            Shader.SetGlobalVector("_RLLens", zero);

            // 6. Star streaks (Glare.shader pass 3): a 3 x 3 spot in a quarter-size picture; the sum kept, the spot spread.
            // (96 texels, the spot in the middle: the streaks reach 30 texels, none off the edge.)
            Texture2D spot = Make(96, 96, (x, y) => (x >= 46 && x <= 48 && y >= 46 && y <= 48) ? new Color(1000f, 1000f, 1000f, 1f) : new Color(0f, 0f, 0f, 1f));
            RenderTexture qa = Target(96, 96);
            Shader.SetGlobalVector("_RLGlareTexel", new Vector4(1f / 96, 1f / 96, 0f, 0f));
            Shader.SetGlobalVector("_RLStar", new Vector4(1f, 6f, 0f, 0f));
            Graphics.Blit(spot, qa, g, 3);
            Color[] st = Read(qa);
            output.AppendLine("stars sum " + Sum(st).ToString("R", CultureInfo.InvariantCulture) + " in " + Sum(Read(spot)).ToString("R", CultureInfo.InvariantCulture) +
                              " peak " + Peak(st).ToString("R", CultureInfo.InvariantCulture) + " spot " + Peak(Read(spot)).ToString("R", CultureInfo.InvariantCulture));
            Shader.SetGlobalVector("_RLStar", zero);

            // 7. Flare: the bright parts of a picture with one 4 x 4 spot at uv (0.75, 0.5); the ghosts' row through the middle.
            Texture2D one = Make(F, F, (x, y) => (x >= 92 && x <= 95 && y >= 62 && y <= 65) ? new Color(100f, 100f, 100f, 1f) : new Color(0f, 0f, 0f, 1f));
            RenderTexture bright = Target(Q, Q), ghost = Target(Q, Q);
            Shader.SetGlobalVector("_RLLens2", new Vector4(0f, 0f, 0f, tanH));
            Shader.SetGlobalVector("_RLLens3", new Vector4(tanV, 0f, 0f, 0f));
            Shader.SetGlobalVector("_RLLensTexel", new Vector4(1f / F, 1f / F, 0f, 0f));
            Blit(m, 11, one, bright);
            Shader.SetGlobalTexture("_RLFlareBright", bright);
            Shader.SetGlobalVector("_RLLensTexel", new Vector4(1f / Q, 1f / Q, 0f, 0f));
            Blit(m, 12, bright, ghost);
            Color[] gh = Read(ghost);
            var row = new StringBuilder("ghost row");
            for (int x = 0; x < Q; x++)
                row.Append(" " + gh[(Q / 2) * Q + x].r.ToString("R", CultureInfo.InvariantCulture));
            output.AppendLine(row.ToString());

            // Depth scenes: a camera at the origin, flat quads in world space at known distances, the depth texture of its render.
            var camObject = new GameObject("lens camera");
            Camera cam = camObject.AddComponent<Camera>();
            cam.enabled = false;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.fieldOfView = Fov;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 1000f;
            cam.depthTextureMode = DepthTextureMode.None;
            cam.renderingPath = RenderingPath.Forward;
            cam.allowHDR = true;
            cam.aspect = (float)W / H;
            Shader depthShader = Shader.Find("RealLight/Test/Depth");
            var sceneDepth = new RenderTexture(W, H, 24, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear);
            sceneDepth.filterMode = FilterMode.Point;
            sceneDepth.Create();
            var colour = new RenderTexture(W, H, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            colour.filterMode = FilterMode.Point;
            cam.targetTexture = colour;
            cam.transform.position = Vector3.zero;
            cam.transform.rotation = Quaternion.identity;

            double focal = LensMathFocal(SensorM, Fov);
            Shader.SetGlobalVector("_RLDof", new Vector4((float)focal, 2.8f, SensorM, 1f));
            Shader.SetGlobalVector("_RLDofFocus", new Vector4(4f, 0f, H, 100f));
            Shader.SetGlobalVector("_RLDofShape", zero);
            RenderTexture src = Target(W, H), coc = Target(W, H), half = Target(W / 2, H / 2), outp = Target(W, H);

            // 8. Circle of confusion: the quad at 8 m (the whole frame), focus at 4 m, f/2.8, the picture 96 px high.
            GameObject far = Quad(8f, new Color(1f, 1f, 1f, 1f), cam);
            RenderScene(cam, colour, sceneDepth, depthShader);
            Graphics.Blit(colour, src);
            Blit(m, 7, src, coc);
            Color[] cc = Read(coc);
            output.AppendLine("coc centre " + cc[(H / 2) * W + W / 2].a.ToString("R", CultureInfo.InvariantCulture) + " corner " + cc[2 * W + 2].a.ToString("R", CultureInfo.InvariantCulture));
            RenderTexture depthRt = Target(4, 4);
            Blit(m, 3, src, depthRt);
            Texture depthGlobal = Shader.GetGlobalTexture("_CameraDepthTexture");
            output.AppendLine("diag depth texture " + (depthGlobal != null ? depthGlobal.name + " " + depthGlobal.width + "x" + depthGlobal.height : "none") +
                              " zparams " + Shader.GetGlobalVector("_ZBufferParams"));
            output.AppendLine("diag centre depth " + Read(depthRt)[0].r.ToString("R", CultureInfo.InvariantCulture) + " colour peak " + Peak(Read(src)).ToString("R", CultureInfo.InvariantCulture) +
                              " centre colour " + Read(src)[(H / 2) * W + W / 2].r.ToString("R", CultureInfo.InvariantCulture));

            // 9. Sharp identity: focus at the quad's distance, the depth of field returns the picture.
            Shader.SetGlobalVector("_RLDofFocus", new Vector4(8f, 0f, H, 100f));
            Blit(m, 7, src, coc);
            Shader.SetGlobalTexture("_RLCoc", coc);
            Shader.SetGlobalVector("_RLLensTexel", new Vector4(1f / W, 1f / H, 0f, 0f));
            Blit(m, 8, coc, half);
            Shader.SetGlobalTexture("_RLBlur", half);
            Blit(m, 9, coc, outp);
            output.AppendLine("dof sharp worst " + Worst(Read(outp), Read(src)).ToString("E3", CultureInfo.InvariantCulture));
            UnityEngine.Object.DestroyImmediate(far);

            // 10. A bright spot out of focus: 1000 at 6 m, the background at 12 m, focus 12 m, f/1.4, lens scale 20.
            GameObject spotQuad = Quad(6f, new Color(100f, 100f, 100f, 1f), cam);
            spotQuad.transform.localScale = new Vector3(0.6f, 0.6f, 1f);
            GameObject back = Quad(12f, new Color(0.2f, 0.2f, 0.2f, 1f), cam);
            Shader.SetGlobalVector("_RLDofFocus", new Vector4(12f, 0f, H, 100f));
            Shader.SetGlobalVector("_RLDof", new Vector4((float)focal, 1.4f, SensorM, 20f));
            RenderScene(cam, colour, sceneDepth, depthShader);
            Graphics.Blit(colour, src);
            Blit(m, 7, src, coc);
            Shader.SetGlobalTexture("_RLCoc", coc);
            Shader.SetGlobalVector("_RLLensTexel", new Vector4(1f / W, 1f / H, 0f, 0f));
            Blit(m, 8, coc, half);
            Shader.SetGlobalTexture("_RLBlur", half);
            Blit(m, 9, coc, outp);
            Color[] inS = Read(src), outS = Read(outp);
            output.AppendLine("spot in " + Sum(inS).ToString("R", CultureInfo.InvariantCulture) + " out " + Sum(outS).ToString("R", CultureInfo.InvariantCulture) +
                              " peak in " + Peak(inS).ToString("R", CultureInfo.InvariantCulture) + " out " + Peak(outS).ToString("R", CultureInfo.InvariantCulture));
            output.AppendLine("spot coc " + Radius(Read(coc)).ToString("R", CultureInfo.InvariantCulture));
            Blit(m, 3, src, depthRt);
            output.AppendLine("diag spot centre depth " + Read(depthRt)[0].r.ToString("R", CultureInfo.InvariantCulture) + " centre colour " +
                              inS[(H / 2) * W + W / 2].r.ToString("R", CultureInfo.InvariantCulture) + " coc centre " + Read(coc)[(H / 2) * W + W / 2].a.ToString("R", CultureInfo.InvariantCulture));
            UnityEngine.Object.DestroyImmediate(spotQuad);
            UnityEngine.Object.DestroyImmediate(back);
            Shader.SetGlobalVector("_RLDof", zero);

            // 11. Motion blur: the camera at x 0, then at x +1; a 0.12 m strip at 10 m, standing still in the world.
            GameObject motionWall = Quad(10f, new Color(0f, 0f, 0f, 1f), cam);
            motionWall.transform.localScale *= 3f;
            GameObject strip = Quad(9.9f, new Color(1f, 1f, 1f, 1f), cam);
            strip.transform.localScale = new Vector3(0.12f, 6f, 1f);
            cam.transform.position = Vector3.zero;
            Matrix4x4 vpA = ViewProjection(cam);
            cam.transform.position = new Vector3(1f, 0f, 0f);
            Matrix4x4 vpB = ViewProjection(cam);
            RenderScene(cam, colour, sceneDepth, depthShader);
            RenderTexture frameB = Target(W, H), motion = Target(W, H);
            Graphics.Blit(colour, frameB);
            Shader.SetGlobalVector("_RLLens", zero);
            Shader.SetGlobalVector("_RLLens2", new Vector4(0f, 0f, 0f, tanH));
            Shader.SetGlobalVector("_RLLens3", new Vector4(tanV, 0f, 0f, 0f));
            Shader.SetGlobalMatrix("_RLCamToWorld", cam.cameraToWorldMatrix);
            Shader.SetGlobalMatrix("_RLCurVP", vpB);
            Shader.SetGlobalMatrix("_RLPrevVP", vpB);
            Shader.SetGlobalVector("_RLMotion", new Vector4(0.5f, 1000f, 1f, 0f));
            Blit(m, 10, frameB, motion);
            output.AppendLine("motion still worst " + Worst(Read(motion), Read(frameB)).ToString("E3", CultureInfo.InvariantCulture));
            Shader.SetGlobalMatrix("_RLPrevVP", vpA);
            Blit(m, 10, frameB, motion);
            Color[] mo = Read(motion);
            int mid = H / 2, count = 0;
            for (int x = 0; x < W; x++)
                if (mo[mid * W + x].r > 0.01f)
                    count++;
            output.AppendLine("motion moved pixels " + count + " peak " + Peak(mo).ToString("R", CultureInfo.InvariantCulture));
            output.AppendLine("motion row" + Profile(mo, mid, W));
            UnityEngine.Object.DestroyImmediate(strip);
            UnityEngine.Object.DestroyImmediate(motionWall);
            UnityEngine.Object.DestroyImmediate(camObject);

            output.AppendLine("done");
        }
        catch (Exception e)
        {
            output.AppendLine("EXCEPTION " + e);
        }

        File.WriteAllText(Path.Combine(Path.Combine(Application.dataPath, ".."), "lens-test-output.txt"), output.ToString());
        EditorApplication.Exit(0);
    }

    // The focal length by the mod's formula (LensMath.FocalLength), for the depth scenes' expected values.
    private static double LensMathFocal(double sensor, double fovDegrees)
    {
        return 0.5 * sensor / Math.Tan(0.5 * fovDegrees * Math.PI / 180.0);
    }

    // One frame of the scene: its raw depth (the background far) into the depth picture, bound as the camera's depth
    // texture, then its colour (black background) into the colour picture. Unity's own depth texture is not set for
    // a manual Render() of this camera, so the depth is the test's.
    private static void RenderScene(Camera cam, RenderTexture colour, RenderTexture depth, Shader depthShader)
    {
        // The far plane's raw depth (0 where the buffer is reversed).
        cam.backgroundColor = SystemInfo.usesReversedZBuffer ? Color.black : Color.white;
        cam.targetTexture = depth;
        cam.RenderWithShader(depthShader, "");
        Shader.SetGlobalTexture("_CameraDepthTexture", depth);
        cam.backgroundColor = Color.black;
        cam.targetTexture = colour;
        cam.Render();
        Shader.SetGlobalTexture("_CameraDepthTexture", depth);
    }

    // The view-projection the mod uses (LensCamera.ViewProjection): un-jittered, the GPU's convention.
    private static Matrix4x4 ViewProjection(Camera camera)
    {
        Matrix4x4 projection = Matrix4x4.Perspective(camera.fieldOfView, camera.aspect, camera.nearClipPlane, camera.farClipPlane);
        return GL.GetGPUProjectionMatrix(projection, false) * camera.worldToCameraMatrix;
    }

    // A flat quad facing the camera at a world distance along its axis, the whole frame at that distance, in
    // emission (HDR: the colour may exceed 1).
    private static GameObject Quad(float distance, Color emission, Camera cam)
    {
        GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        quad.transform.position = new Vector3(0f, 0f, distance);
        quad.transform.rotation = Quaternion.identity;
        float height = 2f * distance * Mathf.Tan(0.5f * Fov * Mathf.Deg2Rad);
        quad.transform.localScale = new Vector3(height * cam.aspect * 1.5f, height * 1.5f, 1f);
        var material = new Material(Shader.Find("RealLight/Test/Emit"));
        material.SetColor("_Color", emission);
        quad.GetComponent<MeshRenderer>().sharedMaterial = material;
        quad.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
        return quad;
    }

    private static void Blit(Material material, int pass, Texture source, RenderTexture target)
    {
        Graphics.Blit(source, target, material, pass);
    }

    private static RenderTexture Target(int w, int h)
    {
        var rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
        rt.filterMode = FilterMode.Bilinear;
        rt.wrapMode = TextureWrapMode.Clamp;
        rt.Create();
        return rt;
    }

    private static Texture2D Make(int w, int h, Func<int, int, Color> pixel)
    {
        var t = new Texture2D(w, h, TextureFormat.RGBAFloat, false, true);
        var colours = new Color[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                colours[y * w + x] = pixel(x, y);
        t.SetPixels(colours);
        t.wrapMode = TextureWrapMode.Clamp;
        t.filterMode = FilterMode.Bilinear;
        t.Apply(false, false);
        return t;
    }

    private static Texture2D Solid(int w, int h, Color c)
    {
        return Make(w, h, (x, y) => c);
    }

    private static Color[] Read(Texture texture)
    {
        if (texture is Texture2D)
            return ((Texture2D)texture).GetPixels();
        RenderTexture rt = (RenderTexture)texture;
        RenderTexture previous = RenderTexture.active;
        RenderTexture.active = rt;
        var t = new Texture2D(rt.width, rt.height, TextureFormat.RGBAFloat, false, true);
        t.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0, false);
        t.Apply(false, false);
        RenderTexture.active = previous;
        Color[] pixels = t.GetPixels();
        UnityEngine.Object.DestroyImmediate(t);
        return pixels;
    }

    // The sample positions of the lens's passes: where each output pixel (every 8th) reads the gradient's uv.
    private static void Sample(StringBuilder output, string name, Color[] pixels)
    {
        for (int y = 4; y < N; y += 8)
            for (int x = 4; x < N; x += 8)
                output.AppendLine(name + " " + x + " " + y + " " + pixels[y * N + x].r.ToString("R", CultureInfo.InvariantCulture) + " " +
                                  pixels[y * N + x].g.ToString("R", CultureInfo.InvariantCulture));
    }

    private static float Worst(Color[] a, Color[] b)
    {
        float worst = 0f;
        for (int i = 0; i < a.Length && i < b.Length; i++)
            worst = Mathf.Max(worst, Mathf.Max(Mathf.Abs(a[i].r - b[i].r), Mathf.Max(Mathf.Abs(a[i].g - b[i].g), Mathf.Abs(a[i].b - b[i].b))));
        return worst;
    }

    // The mean ratio of the output to the input over the pixels the input is bright in.
    private static double Ratio(Color[] output, Color[] input)
    {
        double sum = 0.0;
        int n = 0;
        for (int i = 0; i < output.Length; i++)
        {
            if (input[i].r > 0.05f)
            {
                sum += output[i].r / input[i].r;
                n++;
            }
        }
        return n > 0 ? sum / n : 0.0;
    }

    private static double Sum(Color[] pixels)
    {
        double sum = 0.0;
        foreach (Color c in pixels)
            sum += c.r;
        return sum;
    }

    private static double Peak(Color[] pixels)
    {
        double peak = 0.0;
        foreach (Color c in pixels)
            peak = Math.Max(peak, c.r);
        return peak;
    }

    // The circle of confusion's signed radius at the picture's centre (alpha), the largest of a small window.
    private static double Radius(Color[] pixels)
    {
        double best = 0.0;
        for (int y = H / 2 - 4; y <= H / 2 + 4; y++)
            for (int x = W / 2 - 4; x <= W / 2 + 4; x++)
                if (Math.Abs(pixels[y * W + x].a) > Math.Abs(best))
                    best = pixels[y * W + x].a;
        return best;
    }

    private static string Profile(Color[] pixels, int row, int width)
    {
        var sb = new StringBuilder();
        for (int x = 0; x < width; x++)
            sb.Append(" " + pixels[row * width + x].r.ToString("F3", CultureInfo.InvariantCulture));
        return sb.ToString();
    }
}
