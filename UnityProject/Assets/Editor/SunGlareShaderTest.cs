using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// RealLight/SunGlare (the sun's own glare, 2026-11-14) in Unity 5.6, driven as RealLight/Lighting/
/// SunGlarePass.cs drives it: a perspective HDR camera (30 degrees high, 600 x 400, legacy deferred, an image
/// effect in its chain as the game's has), a grey clear, the sun placed on the screen by the camera's own
/// WorldToViewportPoint, the command buffer at CameraEvent.AfterImageEffects (the share seen into 1 x 1, the
/// glare screened onto the picture), black boxes in front of the sun where a case wants them. Every picture is
/// read back; sunglare-test-output.txt holds the screen share e = (out - grey) / (1 - grey) at sample pixels
/// and summaries, which tools\test-sun-glare.ps1 checks against the mod's CPU maths (SunGlare.Added).
///
///   Unity.exe -batchmode -quit -projectPath . -executeMethod SunGlareShaderTest.Run
/// </summary>
public static class SunGlareShaderTest
{
    private const int Width = 600, Height = 400;
    private const float Grey = 0.2f;
    private const float SampleDeg = 0.68f;

    private static Material _material;
    private static Mesh _cube;
    private static CommandBuffer _buffer;
    private static Camera _camera;
    private static RenderTexture _target;
    private static Vector3 _sun;
    private static Vector4 _colour;
    private static RenderTexture _now, _kept;
    private static float _weight = 1f, _ease100 = 0.632f, _ease16 = 0.154f;

    public static void Run()
    {
        var output = new StringBuilder();
        string dir = Directory.GetCurrentDirectory();
        try
        {
            PlayerSettings.colorSpace = ColorSpace.Linear;
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/RealLight/SunGlare.shader");
            output.AppendLine("shader " + (shader != null ? shader.name + " supported=" + shader.isSupported + " passes=" + new Material(shader).passCount : "MISSING"));
            _colour = new Vector4(1f, 1f, 1f, 1f);
            foreach (string raw in File.ReadAllLines(Path.Combine(dir, "sunglare-test-input.txt")))
            {
                string[] p = raw.Split(' ');
                if (p[0] == "colour")
                    _colour = new Vector4(F(p[1]), F(p[2]), F(p[3]), 1f);
                else if (p[0] == "wide")
                    _wide = new Vector4(F(p[1]), F(p[2]), 0f, 0f);
                else if (p[0] == "shafts")
                    _shafts = new Vector4(F(p[1]), F(p[2]), F(p[3]), F(p[4]));
                else if (p[0] == "keep")
                    _keepStill = F(p[1]);
                else if (p[0] == "lattice")
                    _lattice = new Vector4(F(p[1]), F(p[2]), 0f, 0f);
                else if (p[0] == "ease")
                {
                    _ease100 = F(p[1]);
                    _ease16 = F(p[2]);
                }
            }

            _material = new Material(shader);
            _cube = Cube();
            _buffer = new CommandBuffer { name = "RealLight sun glare (test)" };
            // As SunGlarePass.Build: the share seen, eased over the kept one, into `now`; copied into `kept`; the glare
            // onto the camera's target.
            _now = Share(); _kept = Share();
            _buffer.SetGlobalTexture("_RLSunGlareKept", _kept);
            _buffer.SetRenderTarget(_now);
            _buffer.DrawMesh(_cube, Matrix4x4.identity, _material, 0, 0);
            _buffer.SetGlobalTexture("_RLSunGlareVis", _now);
            _buffer.SetRenderTarget(_kept);
            _buffer.DrawMesh(_cube, Matrix4x4.identity, _material, 0, 2);
            _buffer.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
            _buffer.DrawMesh(_cube, Matrix4x4.identity, _material, 0, 1);

            var cameraObject = new GameObject("sun glare camera");
            _camera = cameraObject.AddComponent<Camera>();
            _camera.renderingPath = RenderingPath.DeferredLighting;
            _camera.allowHDR = true;
            _camera.allowMSAA = false;
            _camera.clearFlags = CameraClearFlags.SolidColor;
            // Clear colours are gamma in a linear project: this clears to Grey, linear.
            _camera.backgroundColor = new Color(Grey, Grey, Grey, 1f).gamma;
            _camera.fieldOfView = 30f;
            _camera.nearClipPlane = 1f;
            _camera.farClipPlane = 20000f;
            _camera.depthTextureMode = DepthTextureMode.Depth;
            _target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            _camera.targetTexture = _target;
            _camera.gameObject.AddComponent<DiscProbeEffect>();
            cameraObject.transform.position = new Vector3(0f, 50f, 0f);
            Shader.SetGlobalFloat("_RLCoverOn", 0f);
            output.AppendLine("aspect " + S(_camera.aspect) + " size " + Width + " " + Height + " grey " + S(Grey));

            // The sun: 30 degrees up, due +z; the camera turned so it stands at (0.3, 0.7) on the screen.
            _sun = new Vector3(0f, Mathf.Sin(30f * Mathf.Deg2Rad), Mathf.Cos(30f * Mathf.Deg2Rad));
            Aim(new Vector2(0.3f, 0.7f));

            // A: free (every row on), CPU = GPU over a grid of pixels.
            Color[] none = Draw(false, 1f, 1f);
            Color[] free = Draw(true, 1f, 1f);
            Vector4 at = Sun();
            output.AppendLine("free sun " + S(at.x) + " " + S(at.y) + " " + S(at.z) + " " + S(at.w));
            output.AppendLine("free changed outside " + Changed(none, free));
            for (int y = 4; y < Height; y += 23)
                for (int x = 3; x < Width; x += 29)
                    Pixel(output, "px", x, y, free);
            // Near the sun, finer.
            int sx = Mathf.RoundToInt(at.x * Width - 0.5f), sy = Mathf.RoundToInt(at.y * Height - 0.5f);
            for (int k = -40; k <= 40; k += 4)
                Pixel(output, "px", sx + k, sy + k / 2, free);

            // B: hidden behind a box: nothing added anywhere (exactly the picture without the buffer).
            GameObject wall = Box(0.3f, 0.7f, 0.3f, 0.3f);
            Color[] hiddenNone = Draw(false, 1f, 1f);
            Color[] hidden = Draw(true, 1f, 1f);
            output.AppendLine("hidden changed " + Changed(hiddenNone, hidden) + " max " + S(MaxDiff(hiddenNone, hidden)));
            UnityEngine.Object.DestroyImmediate(wall);

            // C: the lower half of the disc behind a box whose top edge runs through the sun's centre (the sun at
            // 0.7 of the height: a depth read upside down would see open sky at 0.3 and find it all seen).
            float disc = at.w;
            GameObject low = Box(0.3f, 0.7f - 0.25f, 0.12f, 0.5f);
            Color[] halfImg = Draw(true, 1f, 1f);
            UnityEngine.Object.DestroyImmediate(low);
            GameObject high = Box(0.3f, 0.7f + 0.25f, 0.12f, 0.5f);
            Color[] halfHigh = Draw(true, 1f, 1f);
            UnityEngine.Object.DestroyImmediate(high);
            // Probes in open sky away from both boxes' edges: to the right of the sun, level with it.
            double sumF = 0, sumL = 0, sumH = 0;
            for (int k = 0; k < 9; k++)
            {
                int px = sx + 60 + k * 6, py = sy;
                sumF += E(free, px, py).g;
                sumL += E(halfImg, px, py).g;
                sumH += E(halfHigh, px, py).g;
            }
            output.AppendLine("half low " + S((float)(sumL / sumF)) + " high " + S((float)(sumH / sumF)) + " disc " + S(disc));

            // D: the ghosts alone (flare 1 minus flare 0), glow and rays alike in both.
            Color[] noFlare = Draw(true, 1f, 0f);
            WriteDiff(output, "ghost", free, noFlare);

            // E: the rays alone (rays 1 minus rays 0) with the sun at the frame's centre (the ghosts' axis has
            // no length: they all sit on the sun), on a ring 0.12 of the height out, every degree.
            Aim(new Vector2(0.5f, 0.5f));
            Color[] raysOn = Draw(true, 1f, 1f);
            Color[] raysOff = Draw(true, 0f, 1f);
            Vector4 c = Sun();
            output.AppendLine("centre sun " + S(c.x) + " " + S(c.y) + " finite " + AllFinite(raysOn) + " " + AllFinite(raysOff));
            var ring = new StringBuilder("rays ring");
            float rr = 0.12f * Height;
            for (int a = 0; a < 360; a++)
            {
                float t = a * Mathf.Deg2Rad;
                float x = c.x * Width + rr * Mathf.Cos(t) - 0.5f, y = c.y * Height + rr * Mathf.Sin(t) - 0.5f;
                ring.Append(" " + S(Bilinear(raysOn, x, y) - Bilinear(raysOff, x, y)));
            }
            output.AppendLine(ring.ToString());

            // F: the sun on the frame's right edge: half its samples off the frame; every pixel a number.
            Aim(new Vector2(1.0f, 0.6f));
            Color[] edge = Draw(true, 1f, 1f);
            Color[] edgeNone = Draw(false, 1f, 1f);
            Vector4 e = Sun();
            output.AppendLine("edge sun " + S(e.x) + " " + S(e.y) + " finite " + AllFinite(edge) + " probe " +
                              S(E(edge, Width - 40, Mathf.RoundToInt(e.y * Height)).g) + " changed " + Changed(edgeNone, edge));

            // G: the sun behind the camera: nothing.
            _camera.transform.rotation = Quaternion.LookRotation(-_sun);
            Color[] behindNone = Draw(false, 1f, 1f);
            Color[] behind = Draw(true, 1f, 1f);
            output.AppendLine("behind changed " + Changed(behindNone, behind) + " finite " + AllFinite(behind) + " z " + S(Sun().z));

            // H: off (the colour's w 0, as SunGlarePass.Off sets it): the picture as without the buffer, bit for bit.
            Aim(new Vector2(0.3f, 0.7f));
            Color[] offNone = Draw(false, 1f, 1f);
            _colour.w = 0f;
            Color[] off = Draw(true, 1f, 1f);
            _colour.w = 1f;
            output.AppendLine("off changed " + Changed(offNone, off));

            // I: the share eased over time (SunGlarePass's weight 1 - exp(-dt / 0.1 s), from the input): the sun hidden,
            // the share whole (weight 1); then seen, one frame of 0.1 s, then frames of 1/60 s.
            Aim(new Vector2(0.3f, 0.7f));
            GameObject cover = Box(0.3f, 0.7f, 0.3f, 0.3f);
            _weight = 1f;
            Draw(true, 1f, 1f);
            float s0 = ShareNow();
            UnityEngine.Object.DestroyImmediate(cover);
            _weight = _ease100;
            Draw(true, 1f, 1f);
            float s1 = ShareNow();
            var steps = new StringBuilder("ease steps");
            float last = s1, most = s1;
            bool rising = true;
            _weight = _ease16;
            for (int k = 0; k < 30; k++)
            {
                Draw(true, 1f, 1f);
                float v = ShareNow();
                rising &= v >= last - 1e-3f;
                most = Mathf.Max(most, v);
                last = v;
                steps.Append(" " + S(v));
            }
            output.AppendLine("ease hidden " + S(s0) + " after " + S(s1) + " most " + S(most) + " rising " + rising + " last " + S(last));
            output.AppendLine(steps.ToString());

            // J: off then on: the kept share 1 (seen), then the sun hidden and the pass starting again (weight 1): 0 at once.
            cover = Box(0.3f, 0.7f, 0.3f, 0.3f);
            _weight = 1f;
            Draw(true, 1f, 1f);
            float s2 = ShareNow();
            UnityEngine.Object.DestroyImmediate(cover);
            output.AppendLine("restart " + S(s2));

            // K: a kept share that is no number, then a frame at a small weight with the sun seen: this frame's share whole.
            var nanTex = new Texture2D(1, 1, TextureFormat.RGBAFloat, false, true);
            nanTex.SetPixel(0, 0, new Color(float.NaN, float.NaN, float.NaN, 1f));
            nanTex.Apply();
            Graphics.Blit(nanTex, _kept);
            RenderTexture.active = _kept;
            var keptRead = new Texture2D(1, 1, TextureFormat.RGBAFloat, false, true);
            keptRead.ReadPixels(new Rect(0, 0, 1, 1), 0, 0);
            RenderTexture.active = null;
            bool keptNan = float.IsNaN(keptRead.GetPixel(0, 0).r);
            _weight = _ease16;
            Color[] afterNan = Draw(true, 1f, 1f);
            float s3 = ShareNow();
            _weight = 1f;
            output.AppendLine("nan kept " + keptNan + " then " + S(s3) + " picture finite " + AllFinite(afterNan));

            // L: the camera drawing to the screen (no target texture), as the game's may: the share with the disc's lower
            // half hidden, and the glare at pixels against the CPU's (the sun from WorldToViewportPoint).
            _camera.targetTexture = null;
            int bw = _camera.pixelWidth, bh = _camera.pixelHeight;
            output.AppendLine("screen size " + bw + " " + bh + " aspect " + S(_camera.aspect));
            if (bw > 16 && bh > 16)
            {
                Aim(new Vector2(0.3f, 0.7f));
                GameObject lowScreen = Box(0.3f, 0.7f - 0.25f, 0.12f, 0.5f);
                Draw(true, 1f, 1f);
                float sb = ShareNow();
                UnityEngine.Object.DestroyImmediate(lowScreen);
                Color[] screenNone = Draw(false, 1f, 1f);
                Color[] screenFree = Draw(true, 1f, 1f);
                Vector4 sv = Sun();
                output.AppendLine("screen half " + S(sb) + " sun " + S(sv.x) + " " + S(sv.y) + " grey " + S(screenNone[(bh / 2) * bw + bw / 2].g) + " changed " + Changed(screenNone, screenFree));
                for (int y = 5; y < bh; y += Mathf.Max(1, bh / 12))
                    for (int x = 5; x < bw; x += Mathf.Max(1, bw / 16))
                    {
                        Color sc = screenFree[y * bw + x], sg = screenNone[y * bw + x];
                        output.AppendLine("spx " + x + " " + y + " " + S(sc.r) + " " + S(sc.g) + " " + S(sc.b) + " " + S(sg.r) + " " + S(sg.g) + " " + S(sg.b));
                    }
            }
            _camera.targetTexture = _target;

            // M: the Cinematic look's wide skirt (_RLSunGlareWide): the glare along the line above the sun, against SunGlare.Added
            // with the wide term (the script checks); then off again (the free case above is the term at 0).
            Aim(new Vector2(0.3f, 0.7f));
            Shader.SetGlobalVector("_RLSunGlareWide", new Vector4(_wide.x, _wide.y, 0f, 0f));
            Color[] wideImg = Draw(true, 1f, 1f);
            Shader.SetGlobalVector("_RLSunGlareWide", Vector4.zero);
            Vector4 wsun = Sun();
            output.AppendLine("wide sun " + S(wsun.x) + " " + S(wsun.y));
            int wsx = Mathf.RoundToInt(wsun.x * Width - 0.5f), wsy = Mathf.RoundToInt(wsun.y * Height - 0.5f);
            for (int k = 0; k <= 120; k += 6)
                Pixel(output, "wide", wsx, wsy + k, wideImg);

            // N: the sun shafts (passes 3-8), the buffer as SunGlarePass.Build(history) makes it: the mask, kept over the renders
            // before in the test's own history texture (a quarter of the target), the blur, screened on.
            var shaftBuffer = new CommandBuffer { name = "RealLight sun glare + shafts (test)" };
            _hist = new RenderTexture(Width / 4, Height / 4, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            _hist.Create();
            int idMask = Shader.PropertyToID("_RLShaftMask"), idA = Shader.PropertyToID("_RLShaftA"), idB = Shader.PropertyToID("_RLShaftB"), idSrc = Shader.PropertyToID("_RLShaftSrc");
            shaftBuffer.SetGlobalTexture("_RLSunGlareKept", _kept);
            shaftBuffer.SetRenderTarget(_now);
            shaftBuffer.DrawMesh(_cube, Matrix4x4.identity, _material, 0, 0);
            shaftBuffer.SetGlobalTexture("_RLSunGlareVis", _now);
            shaftBuffer.SetRenderTarget(_kept);
            shaftBuffer.DrawMesh(_cube, Matrix4x4.identity, _material, 0, 2);
            shaftBuffer.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
            shaftBuffer.DrawMesh(_cube, Matrix4x4.identity, _material, 0, 1);
            shaftBuffer.GetTemporaryRT(idMask, -4, -4, 0, FilterMode.Bilinear, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            shaftBuffer.GetTemporaryRT(idA, -4, -4, 0, FilterMode.Bilinear, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            shaftBuffer.GetTemporaryRT(idB, -4, -4, 0, FilterMode.Bilinear, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            shaftBuffer.SetRenderTarget(idMask);
            shaftBuffer.DrawMesh(_cube, Matrix4x4.identity, _material, 0, 3);
            shaftBuffer.SetGlobalTexture(idSrc, idMask);
            shaftBuffer.SetGlobalTexture("_RLShaftHistory", _hist);
            shaftBuffer.SetRenderTarget(idA);
            shaftBuffer.DrawMesh(_cube, Matrix4x4.identity, _material, 0, 7);
            shaftBuffer.SetGlobalTexture(idSrc, idA);
            shaftBuffer.SetRenderTarget(_hist);
            shaftBuffer.DrawMesh(_cube, Matrix4x4.identity, _material, 0, 8);
            shaftBuffer.SetRenderTarget(idB);
            shaftBuffer.DrawMesh(_cube, Matrix4x4.identity, _material, 0, 4);
            shaftBuffer.SetGlobalTexture(idSrc, idB);
            shaftBuffer.SetRenderTarget(idMask);
            shaftBuffer.DrawMesh(_cube, Matrix4x4.identity, _material, 0, 5);
            shaftBuffer.SetGlobalTexture(idSrc, idMask);
            shaftBuffer.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
            shaftBuffer.DrawMesh(_cube, Matrix4x4.identity, _material, 0, 6);
            shaftBuffer.ReleaseTemporaryRT(idMask);
            shaftBuffer.ReleaseTemporaryRT(idA);
            shaftBuffer.ReleaseTemporaryRT(idB);
            CommandBuffer glareOnly = _buffer;
            Shader.SetGlobalVector("_RLSunShaftsColour", new Vector4(1f, 1f, 1f, 0f));

            // N1 OPEN sky: the shafts' share e2 = (with - without) / (1 - without) along the line to the sun's left.
            Vector2 at0 = new Vector2(0.6f, 0.55f);
            Aim(at0);
            Color[] open = Shafts(shaftBuffer, glareOnly, true);
            Vector4 os = Sun();
            output.AppendLine("open sun " + S(os.x) + " " + S(os.y) + " finite " + AllFinite(open));
            for (int k = 2; k <= 160; k += 4)
            {
                float x = os.x * Width - 0.5f - k, y = os.y * Height - 0.5f;
                output.AppendLine("openpx " + k + " " + S(Bilinear(open, x, y) * (1f - Grey)));
            }

            // N2 HIDDEN whole: a box over the sun and round it: nothing of the shafts (bit for bit the glare alone).
            GameObject hideAll = Box(at0.x, at0.y, 0.6f / _camera.aspect + 0.02f, 0.62f);
            Color[] hidWith = DrawWith(shaftBuffer), hidWithout = DrawWith(glareOnly);
            output.AppendLine("shafts hidden changed " + Changed(hidWith, hidWithout));
            UnityEngine.Object.DestroyImmediate(hideAll);

            // N3 HOLES: a lattice of small black boxes (leaves) in front of the sun, square holes between them (a tree):
            // the shafts' mean along the sun's row to its left, picture 4's distances (70..270 px of 1125).
            Transform lattice = Lattice(at0, 0.5f, 0.4f, _lattice.x, _lattice.y);
            Color[] holes = Shafts(shaftBuffer, glareOnly, true);
            float seenHoles = ShareNow();
            output.AppendLine("holes seen " + S(seenHoles) + " cell " + S(_lattice.x) + " hole " + S(_lattice.y));
            foreach (float picPx in new[] { 70f, 110f, 150f, 190f, 230f, 270f })
            {
                float d = picPx / 1125f * Height;
                double sum = 0;
                int n = 0;
                for (int dx = -10; dx <= 10; dx++)
                    for (int dy = -3; dy <= 3; dy++)
                    {
                        sum += Bilinear(holes, os.x * Width - 0.5f - d + dx, os.y * Height - 0.5f + dy) * (1f - Grey);
                        n++;
                    }
                output.AppendLine("holesrow " + S(picPx) + " " + S((float)(sum / n)));
            }

            // N9 THE DISC HIDDEN, THE GAPS ROUND IT NOT: a box over the disc alone (a trunk or a leaf in front of the sun) in the
            // lattice: the shafts still come through the gaps (not x the disc's share seen, 2026-12-10).
            GameObject discBox = Box(at0.x, at0.y, 0.06f / _camera.aspect, 0.06f);
            Color[] discHidden = Shafts(shaftBuffer, glareOnly, true);
            float seenDisc = ShareNow();
            double discRow = 0, holesRow = 0;
            for (int dx = -10; dx <= 10; dx++)
                for (int dy = -3; dy <= 3; dy++)
                {
                    discRow += Bilinear(discHidden, os.x * Width - 0.5f - 150f / 1125f * Height + dx, os.y * Height - 0.5f + dy);
                    holesRow += Bilinear(holes, os.x * Width - 0.5f - 150f / 1125f * Height + dx, os.y * Height - 0.5f + dy);
                }
            output.AppendLine("discbox seen " + S(seenDisc) + " row " + S((float)discRow) + " holes " + S((float)holesRow));
            UnityEngine.Object.DestroyImmediate(discBox);

            // N5 JITTER: the same lattice through the mod's TAA jitter (TemporalAA: the Halton (2, 3) sequence's 8 steps, a pixel
            // wide), 40 renders: without the kept mask (each render alone) and with it (SunGlarePass.KeepShafts' still weight);
            // the light of consecutive renders compared over the last 9, and the kept mask's mean against the renders' own.
            Matrix4x4 proj = _camera.projectionMatrix;
            int rowPx = Mathf.RoundToInt(os.x * Width - 0.5f - 150f / 1125f * Height), rowPy = Mathf.RoundToInt(os.y * Height - 0.5f);
            foreach (bool keepOn in new[] { false, true })
            {
                var totals = new System.Collections.Generic.List<double>();
                var rows = new System.Collections.Generic.List<double>();
                Color[] lastImg = null, before = null;
                double pxWorst = 0, pxSum = 0;
                int pxN = 0;
                for (int f = 0; f < 40; f++)
                {
                    Keep(keepOn && f > 0 ? _keepStill : 0f, Quaternion.identity);
                    before = lastImg;
                    lastImg = ShaftsJittered(shaftBuffer, glareOnly, proj, Halton(f % 8, 2) / Width, Halton(f % 8, 3) / Height);
                    double tot = 0, row = 0;
                    for (int i = 0; i < lastImg.Length; i++)
                        tot += lastImg[i].g;
                    for (int dx = -10; dx <= 10; dx++)
                        for (int dy = -3; dy <= 3; dy++)
                            row += lastImg[(rowPy + dy) * Width + rowPx + dx].g;
                    totals.Add(tot);
                    rows.Add(row);
                    if (f == 39)
                    {
                        double big = 0;
                        for (int i = 0; i < lastImg.Length; i++)
                            big = Math.Max(big, lastImg[i].g);
                        for (int i = 0; i < lastImg.Length; i++)
                            if (lastImg[i].g > 0.1 * big || before[i].g > 0.1 * big)
                            {
                                double rel = Math.Abs(lastImg[i].g - before[i].g) / Math.Max(1e-6, 0.5 * (lastImg[i].g + before[i].g));
                                pxWorst = Math.Max(pxWorst, rel);
                                pxSum += rel;
                                pxN++;
                            }
                    }
                }

                double tWorst = 0, rWorst = 0, tMean = 0, rMean = 0;
                for (int f = 31; f < 40; f++)
                {
                    tWorst = Math.Max(tWorst, Math.Abs(totals[f] / totals[f - 1] - 1));
                    rWorst = Math.Max(rWorst, Math.Abs(rows[f] / rows[f - 1] - 1));
                }
                for (int f = 32; f < 40; f++)
                {
                    tMean += totals[f] / 8;
                    rMean += rows[f] / 8;
                }
                var series = new StringBuilder("jitterrows " + (keepOn ? "kept" : "alone"));
                for (int f = 24; f < 40; f++)
                    series.Append(" " + S((float)rows[f]) + "/" + S((float)totals[f]));
                output.AppendLine(series.ToString());
                output.AppendLine("jitter " + (keepOn ? "kept" : "alone") + " total " + S((float)tWorst) + " row " + S((float)rWorst) + " meantotal " + S((float)tMean) + " meanrow " + S((float)rMean) +
                                  " pixels " + pxN + " worst " + S((float)pxWorst) + " mean " + S((float)(pxSum / Math.Max(1, pxN))));
            }

            // N7 PAN: the camera turned 0.15 degrees a render (24 renders, jittered, the kept mask turned with it: SunGlarePass's turn),
            // against the same lastImg view held still for 24 renders; and the pan without the turn (the history read where it was).
            foreach (int mode in new[] { 0, 1, 2 })
            {
                Aim(at0);
                Quaternion was = _camera.transform.rotation;
                Color[] img = null;
                for (int f = 0; f < 24; f++)
                {
                    if (mode != 2)
                        _camera.transform.Rotate(0f, 0.15f, 0f, Space.World);
                    else if (f == 0)
                        _camera.transform.Rotate(0f, 0.15f * 24f, 0f, Space.World);
                    Quaternion turn = mode == 1 ? Quaternion.identity : Quaternion.Inverse(was) * _camera.transform.rotation;
                    Keep(f > 0 ? _keepStill : 0f, turn);
                    was = _camera.transform.rotation;
                    img = ShaftsJittered(shaftBuffer, glareOnly, proj, Halton(f % 8, 2) / Width, Halton(f % 8, 3) / Height);
                }
                Vector4 ps = Sun();
                double row = 0;
                for (int dx = -10; dx <= 10; dx++)
                    for (int dy = -3; dy <= 3; dy++)
                        row += Bilinear(img, ps.x * Width - 0.5f - 150f / 1125f * Height + dx, ps.y * Height - 0.5f + dy);
                double tot = 0;
                foreach (Color px in img)
                    tot += px.g;
                output.AppendLine("pan " + (mode == 0 ? "turned" : mode == 1 ? "unturned" : "still") + " row " + S((float)row) + " total " + S((float)tot) + " finite " + AllFinite(img));
            }
            _camera.ResetProjectionMatrix();
            _unjittered = null;

            // N8 CUT and UNCOVERED: converged on the lattice, then the lattice gone: one render with the kept mask at the still
            // weight (no restart: the neighbourhood clamp alone) and one with none (a restart: the mask alone).
            Aim(at0);
            for (int f = 0; f < 20; f++)
            {
                Keep(f > 0 ? _keepStill : 0f, Quaternion.identity);
                Shafts(shaftBuffer, glareOnly, true);
            }
            UnityEngine.Object.DestroyImmediate(lattice.gameObject);
            Keep(_keepStill, Quaternion.identity);
            Color[] uncovered = Shafts(shaftBuffer, glareOnly, true);
            Keep(0f, Quaternion.identity);
            Color[] fresh = Shafts(shaftBuffer, glareOnly, true);
            Keep(0f, Quaternion.identity);
            Color[] freshAgain = Shafts(shaftBuffer, glareOnly, true);
            double uT = 0, fT = 0;
            for (int i = 0; i < fresh.Length; i++)
            {
                uT += uncovered[i].g;
                fT += fresh[i].g;
            }
            output.AppendLine("uncovered kept " + S((float)uT) + " alone " + S((float)fT) + " restart changed " + Changed(fresh, freshAgain));

            // N4 EDGE: the sun walked off the frame's left edge: the shafts' total light by its place.
            var edgeLine = new StringBuilder("shafts edge");
            foreach (float u in new[] { 0.16f, 0.12f, 0.09f, 0.07f, 0.05f, 0.035f, 0.02f, 0.01f, 0.0f, -0.02f })
            {
                Aim(new Vector2(u, 0.55f));
                Color[] img = Shafts(shaftBuffer, glareOnly, true);
                double tot = 0;
                foreach (Color cc in img)
                    tot += cc.g;
                edgeLine.Append(" " + S(u) + ":" + S((float)tot));
            }
            output.AppendLine(edgeLine.ToString());

            // N6 DYNAMIC RESOLUTION: open sky, the target swapped at onPreCull for one half and one twice the size (the
            // same aspect), twice a frame, resized between frames; the picture with the shafts read at the same uv.
            Aim(at0);
            Vector4 ds = Sun();
            var drSmall = new RenderTexture(Width / 2, Height / 2, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            var drLarge = new RenderTexture(Width * 2, Height * 2, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            Color[] plain = DrawWith(shaftBuffer);
            Color[] small1 = DrawSwapped(shaftBuffer, drSmall), small2 = DrawSwapped(shaftBuffer, drSmall), large1 = DrawSwapped(shaftBuffer, drLarge), small3 = DrawSwapped(shaftBuffer, drSmall);
            var dr = new StringBuilder("shafts dr back " + (_camera.targetTexture == _target));
            for (int k = 8; k <= 140; k += 12)
            {
                float u = ds.x - k / (float)Height / _camera.aspect, v = ds.y;
                dr.Append(" " + k + ":" + S(UvRead(plain, Width, Height, u, v)) + "/" + S(UvRead(small1, Width / 2, Height / 2, u, v)) + "/" + S(UvRead(small2, Width / 2, Height / 2, u, v)) +
                          "/" + S(UvRead(large1, Width * 2, Height * 2, u, v)) + "/" + S(UvRead(small3, Width / 2, Height / 2, u, v)));
            }
            output.AppendLine(dr.ToString());
            // ... the target set before the render (DR's dummy camera's way).
            Color[] dsmall = DrawSwapped(shaftBuffer, drSmall, true), dsmall2 = DrawSwapped(shaftBuffer, drSmall, true), dlarge = DrawSwapped(shaftBuffer, drLarge, true), dsmall3 = DrawSwapped(shaftBuffer, drSmall, true);
            var drd = new StringBuilder("shafts drdirect back " + (_camera.targetTexture == _target));
            Color[] gSwap = DrawSwapped(glareOnly, drSmall, true);
            Color[] gTarget = ReadRt(_target);
            Color[] gPlain = DrawWith(glareOnly);
            output.AppendLine("glare dr: in the swapped target " + S(UvRead(gSwap, Width / 2, Height / 2, ds.x - 30f / Height / _camera.aspect, ds.y)) + ", in the camera's own target after it " + S(UvRead(gTarget, Width, Height, ds.x - 30f / Height / _camera.aspect, ds.y)) + ", plain " + S(UvRead(gPlain, Width, Height, ds.x - 30f / Height / _camera.aspect, ds.y)));
            output.AppendLine("shafts dr seen " + S(ShareNow()) + " depth mode " + _camera.depthTextureMode + " small created " + drSmall.IsCreated() + " depth " + drSmall.depth);
            for (int k = 8; k <= 140; k += 12)
            {
                float u = ds.x - k / (float)Height / _camera.aspect, v = ds.y;
                drd.Append(" " + k + ":" + S(UvRead(plain, Width, Height, u, v)) + "/" + S(UvRead(dsmall, Width / 2, Height / 2, u, v)) + "/" + S(UvRead(dsmall2, Width / 2, Height / 2, u, v)) +
                           "/" + S(UvRead(dlarge, Width * 2, Height * 2, u, v)) + "/" + S(UvRead(dsmall3, Width / 2, Height / 2, u, v)));
            }
            output.AppendLine(drd.ToString());
            Shader.SetGlobalVector("_RLSunShafts", Vector4.zero);
        }
        catch (Exception e)
        {
            output.AppendLine("EXCEPTION " + e);
        }

        File.WriteAllText(Path.Combine(dir, "sunglare-test-output.txt"), output.ToString());
    }

    private static CommandBuffer _drawBuffer;
    private static RenderTexture _hist;
    private static Vector4 _keep = Vector4.zero;
    private static Matrix4x4 _turn = Matrix4x4.identity;
    private static Matrix4x4? _unjittered;
    private static float _keepStill = 0.9f;

    /// <summary>The kept mask's share and the turn since the render before (SunGlarePass.KeepShafts), this camera's projection both times.</summary>
    private static void Keep(float weight, Quaternion turn)
    {
        Matrix4x4 p = _camera.projectionMatrix;
        _keep = new Vector4(weight, p.m00, p.m11, 0f);
        _turn = Matrix4x4.TRS(Vector3.zero, turn, Vector3.one);
    }

    private static void SetKeep()
    {
        // SunGlarePass.KeepShafts: the sun's place before the jitter (the test's own: the projection without the offset).
        Matrix4x4 vp = (_unjittered ?? _camera.projectionMatrix) * _camera.worldToCameraMatrix;
        Vector4 c = vp * new Vector4(_camera.transform.position.x + _sun.x * 500f, _camera.transform.position.y + _sun.y * 500f, _camera.transform.position.z + _sun.z * 500f, 1f);
        Shader.SetGlobalVector("_RLShaftSun", c.w > 0f ? new Vector4(c.x / c.w * 0.5f + 0.5f, c.y / c.w * 0.5f + 0.5f, 1f, 0f) : Vector4.zero);
        Shader.SetGlobalVector("_RLShaftKeep", _keep);
        Shader.SetGlobalVector("_RLShaftKeepPrev", new Vector4(_keep.y, _keep.z, 0f, 0f));
        Shader.SetGlobalMatrix("_RLShaftTurn", _turn);
    }

    /// <summary>TemporalAA.Halton.</summary>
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
    private static Vector4 _wide = new Vector4(0.5f, 0.11f, 0f, 0f), _shafts = Vector4.zero, _lattice = new Vector4(0.02f, 0.008f, 0f, 0f);

    /// <summary>The picture with this buffer at AfterImageEffects (Draw's globals, every row on).</summary>
    private static Color[] DrawWith(CommandBuffer buffer)
    {
        _drawBuffer = buffer;
        Color[] img = Draw(true, 1f, 1f);
        _drawBuffer = null;
        return img;
    }

    /// <summary>The shafts' own screen share, e2 = (with - without) / (1 - without) per channel, the shafts set from the input.</summary>
    private static Color[] Shafts(CommandBuffer with, CommandBuffer without, bool on)
    {
        Shader.SetGlobalVector("_RLSunShafts", on ? _shafts : Vector4.zero);
        Color[] a = DrawWith(with);
        float w = _weight;
        _weight = 0f;
        Color[] b = DrawWith(without);
        _weight = w;
        var e = new Color[a.Length];
        for (int i = 0; i < a.Length; i++)
            e[i] = new Color((a[i].r - b[i].r) / Mathf.Max(1e-6f, 1f - b[i].r), (a[i].g - b[i].g) / Mathf.Max(1e-6f, 1f - b[i].g), (a[i].b - b[i].b) / Mathf.Max(1e-6f, 1f - b[i].b), 1f);
        return e;
    }

    /// <summary>As Shafts, the projection offset by (ux, uv) of the frame (a TAA jitter).</summary>
    private static Color[] ShaftsJittered(CommandBuffer with, CommandBuffer without, Matrix4x4 proj, float ux, float uy)
    {
        _unjittered = proj;
        Matrix4x4 m = proj;
        m.m02 += 2f * ux;
        m.m12 += 2f * uy;
        _camera.projectionMatrix = m;
        return Shafts(with, without, true);
    }

    /// <summary>Drawn with the camera's target swapped at onPreCull for `rt` (Dynamic Resolution's way), put back after; `rt` read.</summary>
    private static Color[] DrawSwapped(CommandBuffer buffer, RenderTexture rt)
    {
        return DrawSwapped(buffer, rt, false);
    }

    private static Color[] DrawSwapped(CommandBuffer buffer, RenderTexture rt, bool direct)
    {
        Camera.CameraCallback pre = c =>
        {
            if (c != _camera)
                return;
            if (!direct)
                c.targetTexture = rt;
            // SunGlarePass.KeepShafts: the kept mask sized to a quarter of the render, none of it after a new size.
            int w = Math.Max(1, c.pixelWidth / 4), h = Math.Max(1, c.pixelHeight / 4);
            bool resized = _hist != null && (_hist.width != w || _hist.height != h);
            if (resized)
            {
                _hist.Release();
                _hist.width = w;
                _hist.height = h;
                _hist.Create();
            }
            Keep(resized ? 0f : _keepStill, Quaternion.identity);
            SetKeep();
        };
        // The swap-at-onPreCull emulation puts the target back at onPostRender (before the image effects and the buffers
        // after them: their artefact); the mods' own way (direct) puts it back after Render() returns.
        Camera.CameraCallback post = c => { if (c == _camera && !direct) c.targetTexture = _target; };
        Camera.onPreCull += pre;
        Camera.onPostRender += post;
        Shader.SetGlobalVector("_RLSunDir", new Vector4(_sun.x, _sun.y, _sun.z, 1f));
        Shader.SetGlobalVector("_RLSunGlareView", new Vector4(_camera.aspect, Sun().w, _weight, 0f));
        Shader.SetGlobalVector("_RLSunGlareColour", _colour);
        Shader.SetGlobalVector("_RLSunGlareRows", new Vector4(1f, 1f, 0.05f, 0.3f));
        _camera.AddCommandBuffer(CameraEvent.AfterImageEffects, buffer);
        if (direct)
            _camera.targetTexture = rt;
        _camera.Render();
        _camera.targetTexture = _target;
        _camera.RemoveCommandBuffer(CameraEvent.AfterImageEffects, buffer);
        Camera.onPreCull -= pre;
        Camera.onPostRender -= post;
        RenderTexture.active = rt;
        var t = new Texture2D(rt.width, rt.height, TextureFormat.RGBAFloat, false, true);
        t.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        RenderTexture.active = null;
        Color[] px = t.GetPixels();
        UnityEngine.Object.DestroyImmediate(t);
        return px;
    }

    private static Color[] ReadRt(RenderTexture rt)
    {
        RenderTexture.active = rt;
        var t = new Texture2D(rt.width, rt.height, TextureFormat.RGBAFloat, false, true);
        t.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        RenderTexture.active = null;
        Color[] px = t.GetPixels();
        UnityEngine.Object.DestroyImmediate(t);
        return px;
    }

    private static float UvRead(Color[] img, int w, int h, float u, float v)
    {
        float x = u * w - 0.5f, y = v * h - 0.5f;
        int x0 = Mathf.Clamp((int)Mathf.Floor(x), 0, w - 2), y0 = Mathf.Clamp((int)Mathf.Floor(y), 0, h - 2);
        float fx = Mathf.Clamp01(x - x0), fy = Mathf.Clamp01(y - y0);
        float a = img[y0 * w + x0].g, b = img[y0 * w + x0 + 1].g, c = img[(y0 + 1) * w + x0].g, d = img[(y0 + 1) * w + x0 + 1].g;
        return (a * (1 - fx) + b * fx) * (1 - fy) + (c * (1 - fx) + d * fx) * fy;
    }

    /// <summary>A tree-like occluder: black squares (leaves) a `cell` apart with `hole`-wide gaps (viewport units), over this rectangle round `centre`.</summary>
    private static Transform Lattice(Vector2 centre, float w, float h, float cell, float hole)
    {
        var root = new GameObject("lattice").transform;
        float leaf = cell - hole;
        for (float x = centre.x - 0.5f * w; x < centre.x + 0.5f * w; x += cell)
            for (float y = centre.y - 0.5f * h; y < centre.y + 0.5f * h; y += cell * _camera.aspect)
                Box(x + 0.5f * leaf, y + 0.5f * leaf * _camera.aspect, leaf, leaf * _camera.aspect).transform.parent = root;
        return root;
    }

    /// <summary>Turns the camera so the sun stands at this viewport point (a few iterations of the camera's own projection).</summary>
    private static void Aim(Vector2 want)
    {
        _camera.transform.rotation = Quaternion.LookRotation(_sun);
        for (int i = 0; i < 8; i++)
        {
            Vector3 v = _camera.WorldToViewportPoint(_camera.transform.position + _sun * 1000f);
            Vector3 aimAt = _camera.ViewportToWorldPoint(new Vector3(v.x - want.x + 0.5f, v.y - want.y + 0.5f, 1000f));
            _camera.transform.rotation = Quaternion.LookRotation(aimAt - _camera.transform.position, Vector3.up);
        }
    }

    /// <summary>SunGlarePass.ScreenSun: the sun on the screen (0..1, v up), z 1 in front, w the radius sampled in frame heights.</summary>
    private static float Radius()
    {
        return Mathf.Tan(SampleDeg * Mathf.Deg2Rad) / (2f * Mathf.Tan(0.5f * _camera.fieldOfView * Mathf.Deg2Rad));
    }

    /// <summary>The share kept (`now` after a frame: the eased share seen).</summary>
    private static float ShareNow()
    {
        RenderTexture.active = _now;
        var t = new Texture2D(1, 1, TextureFormat.RGBAFloat, false, true);
        t.ReadPixels(new Rect(0, 0, 1, 1), 0, 0);
        RenderTexture.active = null;
        float v = t.GetPixel(0, 0).r;
        UnityEngine.Object.DestroyImmediate(t);
        return v;
    }

    private static RenderTexture Share()
    {
        var rt = new RenderTexture(1, 1, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { filterMode = FilterMode.Point };
        rt.Create();
        return rt;
    }

    private static Vector4 Sun()
    {
        Vector3 toward = _camera.transform.position + _sun.normalized * (_camera.farClipPlane * 0.5f);
        Vector3 v = _camera.WorldToViewportPoint(toward);
        bool front = v.z > 0f && Mathf.Abs(v.x) < 1e4f && Mathf.Abs(v.y) < 1e4f;
        float radius = Mathf.Tan(SampleDeg * Mathf.Deg2Rad) / (2f * Mathf.Tan(0.5f * _camera.fieldOfView * Mathf.Deg2Rad));
        return front ? new Vector4(v.x, v.y, 1f, radius) : Vector4.zero;
    }

    private static Color[] Draw(bool glare, float rays, float flare)
    {
        Shader.SetGlobalVector("_RLSunDir", new Vector4(_sun.x, _sun.y, _sun.z, 1f));
        Shader.SetGlobalVector("_RLSunGlareView", new Vector4(_camera.aspect, Sun().w > 0f ? Sun().w : Radius(), _weight, 0f));
        Shader.SetGlobalVector("_RLSunGlareColour", _colour);
        Shader.SetGlobalVector("_RLSunGlareRows", new Vector4(rays, flare, 0.05f, 0.3f));
        SetKeep();
        CommandBuffer drawn = _drawBuffer ?? _buffer;
        if (glare)
            _camera.AddCommandBuffer(CameraEvent.AfterImageEffects, drawn);
        _camera.Render();
        if (glare)
            _camera.RemoveCommandBuffer(CameraEvent.AfterImageEffects, drawn);
        RenderTexture.active = _camera.targetTexture;
        int w = _camera.pixelWidth, h = _camera.pixelHeight;
        var t = new Texture2D(w, h, TextureFormat.RGBAFloat, false, true);
        t.ReadPixels(new Rect(0, 0, w, h), 0, 0);
        RenderTexture.active = null;
        Color[] px = t.GetPixels();
        UnityEngine.Object.DestroyImmediate(t);
        return px;
    }

    /// <summary>A black box (Standard: it writes the depth texture) 200 m off, covering this viewport rectangle (centre, size).</summary>
    private static GameObject Box(float cx, float cy, float w, float h)
    {
        GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        box.GetComponent<Renderer>().sharedMaterial = new Material(Shader.Find("Standard")) { color = Color.black };
        Vector3 centre = _camera.ViewportToWorldPoint(new Vector3(cx, cy, 200f));
        Vector3 corner = _camera.ViewportToWorldPoint(new Vector3(cx + 0.5f * w, cy + 0.5f * h, 200f));
        Vector3 local = _camera.transform.InverseTransformVector(corner - centre);
        box.transform.position = centre;
        box.transform.rotation = _camera.transform.rotation;
        box.transform.localScale = new Vector3(2f * Mathf.Abs(local.x), 2f * Mathf.Abs(local.y), 1f);
        return box;
    }

    /// <summary>The screen share at a pixel: (out - grey) / (1 - grey) per channel (on a black box: out itself).</summary>
    private static Color E(Color[] img, int x, int y)
    {
        x = Mathf.Clamp(x, 0, Width - 1);
        y = Mathf.Clamp(y, 0, Height - 1);
        Color c = img[y * Width + x];
        return new Color((c.r - Grey) / (1f - Grey), (c.g - Grey) / (1f - Grey), (c.b - Grey) / (1f - Grey), 1f);
    }

    private static void Pixel(StringBuilder output, string tag, int x, int y, Color[] img)
    {
        if (x < 0 || y < 0 || x >= Width || y >= Height)
            return;
        Color e = E(img, x, y);
        output.AppendLine(tag + " " + x + " " + y + " " + S(e.r) + " " + S(e.g) + " " + S(e.b));
    }

    /// <summary>The difference's green over the frame: its excess-weighted centroid and peak, as a line.</summary>
    private static void WriteDiff(StringBuilder output, string tag, Color[] a, Color[] b)
    {
        var sb = new StringBuilder(tag + "map");
        // A coarse map of the difference (every 5 px), green, for the checks' own searches.
        for (int y = 2; y < Height; y += 5)
            for (int x = 2; x < Width; x += 5)
                sb.Append(" " + S(a[y * Width + x].g - b[y * Width + x].g));
        output.AppendLine(sb.ToString());
    }

    private static float Bilinear(Color[] img, float x, float y)
    {
        int x0 = Mathf.Clamp((int)Mathf.Floor(x), 0, Width - 2), y0 = Mathf.Clamp((int)Mathf.Floor(y), 0, Height - 2);
        float fx = Mathf.Clamp01(x - x0), fy = Mathf.Clamp01(y - y0);
        float a = img[y0 * Width + x0].g, b = img[y0 * Width + x0 + 1].g, c = img[(y0 + 1) * Width + x0].g, d = img[(y0 + 1) * Width + x0 + 1].g;
        return ((a * (1 - fx) + b * fx) * (1 - fy) + (c * (1 - fx) + d * fx) * fy) / (1f - Grey);
    }

    private static int Changed(Color[] a, Color[] b)
    {
        int n = 0;
        for (int i = 0; i < a.Length; i++)
            if (a[i].r != b[i].r || a[i].g != b[i].g || a[i].b != b[i].b || a[i].a != b[i].a)
                n++;
        return n;
    }

    private static float MaxDiff(Color[] a, Color[] b)
    {
        float m = 0f;
        for (int i = 0; i < a.Length; i++)
            m = Mathf.Max(m, Mathf.Max(Mathf.Abs(a[i].r - b[i].r), Mathf.Max(Mathf.Abs(a[i].g - b[i].g), Mathf.Abs(a[i].b - b[i].b))));
        return m;
    }

    private static bool AllFinite(Color[] img)
    {
        foreach (Color c in img)
            if (float.IsNaN(c.r) || float.IsNaN(c.g) || float.IsNaN(c.b) || float.IsInfinity(c.r) || float.IsInfinity(c.g) || float.IsInfinity(c.b))
                return false;
        return true;
    }

    private static Mesh Cube()
    {
        var cube = new Mesh();
        cube.vertices = new[]
        {
            new Vector3(-1, -1, -1), new Vector3(1, -1, -1), new Vector3(1, 1, -1), new Vector3(-1, 1, -1),
            new Vector3(-1, -1, 1), new Vector3(1, -1, 1), new Vector3(1, 1, 1), new Vector3(-1, 1, 1),
        };
        cube.triangles = new[] { 0, 2, 1, 0, 3, 2, 4, 5, 6, 4, 6, 7, 0, 1, 5, 0, 5, 4, 3, 7, 6, 3, 6, 2, 0, 4, 7, 0, 7, 3, 1, 2, 6, 1, 6, 5 };
        cube.bounds = new Bounds(Vector3.zero, Vector3.one * 1e6f);
        return cube;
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
