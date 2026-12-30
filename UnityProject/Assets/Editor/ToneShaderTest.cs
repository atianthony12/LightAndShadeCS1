using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// The tone shader (RealLight/Tone) against the mod's CPU model (Tone.Apply), in numbers.
/// tools\test-tone-shader.ps1 writes tone-test-input.txt -- the table and its range as TonePass
/// sets them, display-linear colours -- and runs
///   Unity.exe -batchmode -quit -projectPath . -executeMethod ToneShaderTest.Run
/// which (1) blits a row of the colours through the shader and reads it back (float target), and
/// (2) draws a camera's flat background through an image effect added last, as TonePass adds its
/// own, into an 8-bit sRGB target as the game's picture is after its tonemapper, and reads the
/// centre pixel before and after. Output: tone-test-output.txt.
/// </summary>
public static class ToneShaderTest
{
    public static void Run()
    {
        var output = new StringBuilder();
        string dir = Directory.GetCurrentDirectory();
        try
        {
            PlayerSettings.colorSpace = ColorSpace.Linear;

            var colours = new List<Color>();
            var table = new Vector4[64];
            Vector4 range = Vector4.zero;
            var backgrounds = new List<Color>();
            Vector4 definition = Vector4.zero, blur = Vector4.zero;
            var groundTables = new Dictionary<int, Vector4[]>();
            var groundColours = new List<Color>();
            var grades = new List<Vector4>();
            var gradeWarms = new List<Vector4>();
            var gradeColours = new List<Color>();
            foreach (string raw in File.ReadAllLines(Path.Combine(dir, "tone-test-input.txt")))
            {
                string[] p = raw.Split(' ');
                if (p.Length == 5 && p[0] == "definition")
                    definition = new Vector4(F(p[1]), F(p[2]), F(p[3]), F(p[4]));
                else if (p.Length == 4 && p[0] == "blur")
                    blur = new Vector4(F(p[1]), F(p[2]), F(p[3]), 0f);
                else if (p.Length == 5 && p[0] == "range")
                    range = new Vector4(F(p[1]), F(p[2]), F(p[3]), F(p[4]));
                else if (p.Length == 6 && p[0] == "table")
                    table[int.Parse(p[1], CultureInfo.InvariantCulture)] = new Vector4(F(p[2]), F(p[3]), F(p[4]), F(p[5]));
                else if (p.Length == 4 && p[0] == "colour")
                    colours.Add(new Color(F(p[1]), F(p[2]), F(p[3]), 1f));
                else if (p.Length == 4 && p[0] == "background")
                    backgrounds.Add(new Color(F(p[1]), F(p[2]), F(p[3]), 1f));
                else if (p.Length == 7 && p[0] == "groundtable")
                {
                    int set = int.Parse(p[1], CultureInfo.InvariantCulture);
                    if (!groundTables.ContainsKey(set))
                        groundTables[set] = new Vector4[64];
                    groundTables[set][int.Parse(p[2], CultureInfo.InvariantCulture)] = new Vector4(F(p[3]), F(p[4]), F(p[5]), F(p[6]));
                }
                else if (p.Length == 4 && p[0] == "groundcolour")
                    groundColours.Add(new Color(F(p[1]), F(p[2]), F(p[3]), 1f));
                else if (p.Length == 8 && p[0] == "grade")
                {
                    grades.Add(new Vector4(F(p[1]), F(p[2]), F(p[3]), F(p[4])));
                    gradeWarms.Add(new Vector4(F(p[5]), F(p[6]), F(p[7]), 0f));
                }
                else if (p.Length == 4 && p[0] == "gradecolour")
                    gradeColours.Add(new Color(F(p[1]), F(p[2]), F(p[3]), 1f));
            }

            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/RealLight/Tone.shader");
            output.AppendLine("shader " + (shader != null ? shader.name + " supported=" + shader.isSupported : "MISSING"));
            var material = new Material(shader);
            material.SetVector("_RLToneRange", range);
            material.SetVectorArray("_RLToneTable", table);
            material.SetVector("_RLDefinition", Vector4.zero);

            // (1) The colours through the shader, as Graphics.Blit does in the game.
            var input = new Texture2D(colours.Count, 1, TextureFormat.RGBAFloat, false, true) { filterMode = FilterMode.Point };
            input.SetPixels(colours.ToArray());
            input.Apply();
            var result = new RenderTexture(colours.Count, 1, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear) { filterMode = FilterMode.Point };
            Graphics.Blit(input, result, material, 0);
            Color[] got = Read(result, colours.Count, 1, true);
            for (int i = 0; i < colours.Count; i++)
            {
                output.AppendLine("colour " + S(colours[i].r) + " " + S(colours[i].g) + " " + S(colours[i].b) +
                                  " got " + S(got[i].r) + " " + S(got[i].g) + " " + S(got[i].b));
            }

            // (2) A camera's picture through the effect, added last, into an 8-bit sRGB target.
            var cameraObject = new GameObject("test camera");
            Camera cam = cameraObject.AddComponent<Camera>();
            cam.allowHDR = false;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.cullingMask = 0;
            var target = new RenderTexture(9, 9, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            cam.targetTexture = target;
            foreach (Color bg in backgrounds)
            {
                cam.backgroundColor = bg.gamma;
                ToneTestEffect effect = null;
                cam.Render();
                Color before = Read(target, 9, 9, false)[40];
                effect = cameraObject.AddComponent<ToneTestEffect>();
                effect.Material = material;
                cam.Render();
                Color after = Read(target, 9, 9, false)[40];
                UnityEngine.Object.DestroyImmediate(effect);
                output.AppendLine("camera " + S(before.r) + " " + S(before.g) + " " + S(before.b) +
                                  " after " + S(after.r) + " " + S(after.g) + " " + S(after.b));
            }

            // (3) The definition, the tone itself none (its table all 0): a 512 x 288 picture, ground
            // 0.2 below the middle, sky 0.8 above it (the depth as cleared), a dark square and a
            // bright one on the ground (16 px: four blocks across), a dark one in the sky -- through
            // TonePass's passes as ToneEffect draws them. The points read back, before and after.
            material.SetVectorArray("_RLToneTable", new Vector4[64]);
            material.SetVector("_RLDefinition", definition);
            const int W = 512, H = 288;
            var picture = new Texture2D(W, H, TextureFormat.RGBAFloat, false, true) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var depth = new Texture2D(W, H, TextureFormat.RFloat, false, true) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color[W * H];
            var depths = new Color[W * H];
            float far = SystemInfo.usesReversedZBuffer ? 0f : 1f;
            for (int y = 0; y < H; y++)
            {
                for (int x = 0; x < W; x++)
                {
                    bool sky = y >= H / 2;
                    float v = sky ? 0.8f : 0.2f;
                    pixels[y * W + x] = new Color(v, v, v, 1f);
                    depths[y * W + x] = new Color(sky ? far : 0.5f, 0f, 0f, 1f);
                }
            }

            int[][] points = { new[] { 256, 60 }, new[] { 128, 60 }, new[] { 256, 220 }, new[] { 400, 30 }, new[] { 400, H / 2 - 1 } };
            string[] names = { "dark", "bright", "sky", "flat", "under-sky" };
            float[] squares = { 0.02f, 0.8f, 0.08f };
            for (int k = 0; k < 3; k++)
            {
                for (int y = points[k][1] - 8; y < points[k][1] + 8; y++)
                {
                    for (int x = points[k][0] - 8; x < points[k][0] + 8; x++)
                        pixels[y * W + x] = new Color(squares[k], squares[k], squares[k], 1f);
                }
            }
            picture.SetPixels(pixels);
            picture.Apply();
            depth.SetPixels(depths);
            depth.Apply();
            Shader.SetGlobalTexture("_CameraDepthTexture", depth);
            material.SetFloat("_RLDefTrees", 0f);
            material.SetTexture("_RLDefThin", Texture2D.blackTexture);

            var near = new RenderTexture(W / 4, H / 4, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { filterMode = FilterMode.Bilinear };
            var across = new RenderTexture(W / 4, H / 4, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { filterMode = FilterMode.Bilinear };
            var mean = new RenderTexture(W / 4, H / 4, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { filterMode = FilterMode.Bilinear };
            var after3 = new RenderTexture(W, H, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear) { filterMode = FilterMode.Point };
            material.SetVector("_RLDefBlur", blur);
            Graphics.Blit(picture, near, material, 1);
            material.SetVector("_RLDefBlurDir", new Vector4(1f, 0f, 0f, 0f));
            Graphics.Blit(near, across, material, 2);
            material.SetVector("_RLDefBlurDir", new Vector4(0f, 1f, 0f, 0f));
            Graphics.Blit(across, mean, material, 2);
            material.SetTexture("_RLDefNear", near);
            material.SetTexture("_RLDefMean", mean);
            // The surroundings' stops at each point, for the test's own model (copied to a float
            // target first: a half-float RG target reads back as nothing).
            var meanFloat = new RenderTexture(W / 4, H / 4, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear) { filterMode = FilterMode.Point };
            Graphics.Blit(mean, meanFloat);
            Color[] around = Read(meanFloat, W / 4, H / 4, true);
            Graphics.Blit(picture, after3, material, 0);
            Color[] defined = Read(after3, W, H, true);
            for (int k = 0; k < points.Length; k++)
            {
                int at = points[k][1] * W + points[k][0];
                Color m = around[(points[k][1] / 4) * (W / 4) + points[k][0] / 4];
                output.AppendLine("definition " + names[k] + " " + S(pixels[at].g) + " " + S(defined[at].g) + " " + S(defined[at].r) + " " + S(defined[at].b) +
                                  " " + S(m.g > 1e-3f ? m.r / m.g : 0f));
            }

            // (3b) At the horizon: every ray 0 (LutBypass.cginc), so the point drawn is the camera's own place: inside the map,
            // half way through the edge's fade, on the edge; and on the edge at night (the real sky's weight 0).
            foreach (Vector3 c in new[] { new Vector3(100f, 1f, 0f), new Vector3(225f, 1f, 0.5f), new Vector3(230f, 1f, 1f), new Vector3(230f, 0f, 0f) })
            {
                Shader.SetGlobalFloat("_RLSkyLutBypass", c.y);
                Shader.SetGlobalVector("_RLEdgeFade", new Vector4(230f, 10f, 0f, 50f));
                for (int k = 0; k < 4; k++)
                    Shader.SetGlobalVector("_RLViewRay" + k, new Vector4(0f, 0f, 0f, k == 0 ? c.x : 0f));
                Graphics.Blit(picture, after3, material, 0);
                Color[] hazed = Read(after3, W, H, true);
                for (int k = 0; k < points.Length; k++)
                {
                    int at = points[k][1] * W + points[k][0];
                    output.AppendLine("hazed " + names[k] + " " + S(c.z) + " " + S(pixels[at].g) + " " + S(defined[at].g) + " " + S(hazed[at].g));
                }
            }
            Shader.SetGlobalFloat("_RLSkyLutBypass", 0f);
            Shader.SetGlobalVector("_RLEdgeFade", Vector4.zero);

            // (4) Trees and grass apart: the dark square written thin in the normals' alpha, drawn again
            // with their share of the deepening 0 and 0.5.
            var thin = new Texture2D(W / 4, H / 4, TextureFormat.RGBAFloat, false, true) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var shares = new Color[W / 4 * (H / 4)];
            for (int y = points[0][1] / 4 - 2; y < points[0][1] / 4 + 2; y++)
            {
                for (int x = points[0][0] / 4 - 2; x < points[0][0] / 4 + 2; x++)
                    shares[y * (W / 4) + x] = Color.white;
            }
            thin.SetPixels(shares);
            thin.Apply();
            material.SetTexture("_RLDefThin", thin);
            foreach (float keep in new[] { 0f, 0.5f })
            {
                material.SetFloat("_RLDefTrees", keep);
                Graphics.Blit(picture, after3, material, 0);
                Color[] kept = Read(after3, W, H, true);
                int atDark = points[0][1] * W + points[0][0], atBright = points[1][1] * W + points[1][0];
                Color m = around[(points[0][1] / 4) * (W / 4) + points[0][0] / 4];
                output.AppendLine("trees " + S(keep) + " " + S(pixels[atDark].g) + " " + S(kept[atDark].g) + " " + S(m.g > 1e-3f ? m.r / m.g : 0f) + " " + S(defined[atBright].g) + " " + S(kept[atBright].g));
            }

            // (4b) A silhouette (2026-12-06, the dark rim round backlit trees): the ground far off (the sea), a dark square
            // (a backlit palm, -5.3 stops) 40 px wide off the blocks' grid, drawn once at the ground's depth (a window in its
            // wall: the blocks read as ever) and once far in front of it (10 stops of depth nearer). The ground just outside
            // its right edge and the square's middle read back, with the surroundings there.
            {
                material.SetTexture("_RLDefThin", Texture2D.blackTexture);
                material.SetFloat("_RLDefTrees", 0f);
                float farRaw = SystemInfo.usesReversedZBuffer ? 0.0005f : 0.9995f;
                float nearRaw = SystemInfo.usesReversedZBuffer ? 0.9f : 0.1f;
                var sil = new Texture2D(W, H, TextureFormat.RGBAFloat, false, true) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
                var silPixels = new Color[W * H];
                for (int y = 0; y < H; y++)
                    for (int x = 0; x < W; x++)
                    {
                        bool sky = y >= H / 2;
                        bool square = x >= 301 && x < 341 && y >= 40 && y < 80;
                        float v = sky ? 0.8f : (square ? 0.005f : 0.2f);
                        silPixels[y * W + x] = new Color(v, v, v, 1f);
                    }
                sil.SetPixels(silPixels);
                sil.Apply();
                var silNear = new RenderTexture(W / 4, H / 4, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { filterMode = FilterMode.Bilinear };
                var silAcross = new RenderTexture(W / 4, H / 4, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { filterMode = FilterMode.Bilinear };
                var silMean = new RenderTexture(W / 4, H / 4, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { filterMode = FilterMode.Bilinear };
                var silOut = new RenderTexture(W, H, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear) { filterMode = FilterMode.Point };
                var silMeanFloat = new RenderTexture(W / 4, H / 4, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear) { filterMode = FilterMode.Point };
                int[] xs = { 320, 341, 342, 343, 345, 348, 352, 360, 450 };
                foreach (string variant in new[] { "same", "near" })
                {
                    var silDepth = new Texture2D(W, H, TextureFormat.RFloat, false, true) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                    var silDepths = new Color[W * H];
                    for (int y = 0; y < H; y++)
                        for (int x = 0; x < W; x++)
                        {
                            bool sky = y >= H / 2;
                            bool square = x >= 301 && x < 341 && y >= 40 && y < 80;
                            silDepths[y * W + x] = new Color(sky ? far : (square && variant == "near" ? nearRaw : farRaw), 0f, 0f, 1f);
                        }
                    silDepth.SetPixels(silDepths);
                    silDepth.Apply();
                    Shader.SetGlobalTexture("_CameraDepthTexture", silDepth);
                    Graphics.Blit(sil, silNear, material, 1);
                    material.SetVector("_RLDefBlurDir", new Vector4(1f, 0f, 0f, 0f));
                    Graphics.Blit(silNear, silAcross, material, 2);
                    material.SetVector("_RLDefBlurDir", new Vector4(0f, 1f, 0f, 0f));
                    Graphics.Blit(silAcross, silMean, material, 2);
                    material.SetTexture("_RLDefNear", silNear);
                    material.SetTexture("_RLDefMean", silMean);
                    Graphics.Blit(silMean, silMeanFloat);
                    Color[] silAround = Read(silMeanFloat, W / 4, H / 4, true);
                    Graphics.Blit(sil, silOut, material, 0);
                    Color[] silGot = Read(silOut, W, H, true);
                    foreach (int x in xs)
                    {
                        int at = 60 * W + x;
                        // The surroundings at the pixel as pass 0 reads them (bilinear at its uv), for the model.
                        float qx = (x + 0.5f) / 4f - 0.5f, qy = (60 + 0.5f) / 4f - 0.5f;
                        int bx = Mathf.FloorToInt(qx), by = Mathf.FloorToInt(qy);
                        float fx = qx - bx, fy = qy - by;
                        Color m = silAround[by * (W / 4) + bx] * (1f - fx) * (1f - fy) + silAround[by * (W / 4) + bx + 1] * fx * (1f - fy) +
                                  silAround[(by + 1) * (W / 4) + bx] * (1f - fx) * fy + silAround[(by + 1) * (W / 4) + bx + 1] * fx * fy;
                        output.AppendLine("edge " + variant + " " + x + " " + S(silPixels[at].g) + " " + S(silGot[at].g) + " " + S(m.g > 1e-3f ? m.r / m.g : 0f));
                    }
                    UnityEngine.Object.DestroyImmediate(silDepth);
                }
                Shader.SetGlobalTexture("_CameraDepthTexture", depth);
            }

            // (5) The engine: pass 3 from a command buffer before the final pass on a legacy deferred camera
            // (the game's): a thin half on one side of the picture, the right way up.
            var deferredObject = new GameObject("deferred camera");
            Camera deferred = deferredObject.AddComponent<Camera>();
            deferred.renderingPath = RenderingPath.DeferredLighting;
            deferred.hdr = true;
            deferred.depthTextureMode = DepthTextureMode.Depth;
            // Perspective: Unity's deferred paths fall back to forward on an orthographic camera.
            deferred.fieldOfView = 2f * Mathf.Rad2Deg * Mathf.Atan(1f / 5f);
            deferred.aspect = 2f;
            deferred.clearFlags = CameraClearFlags.SolidColor;
            deferred.transform.position = new Vector3(0f, 0f, -5f);
            var lightObject = new GameObject("deferred light");
            Light sun = lightObject.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.transform.rotation = Quaternion.LookRotation(Vector3.forward);
            Shader building = Shader.Find("Hidden/RealLightBench/GameBuilding");
            foreach (int side in new[] { -1, 1 })
            {
                GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
                quad.transform.position = new Vector3(side, side > 0 ? 0.5f : -0.5f, 0f);
                quad.transform.localScale = new Vector3(2f, 1f, 1f);
                var surface = new Material(building);
                surface.SetFloat("_NormalAlpha", side > 0 ? 0f : 1f);
                quad.GetComponent<Renderer>().sharedMaterial = surface;
            }
            var blocks = new RenderTexture(128, 64, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear) { filterMode = FilterMode.Point };
            material.SetVector("_RLDefThinSize", new Vector4(1f / 512f, 1f / 256f, 0f, 0f));
            var thinBuffer = new UnityEngine.Rendering.CommandBuffer { name = "thin" };
            thinBuffer.Blit(Texture2D.blackTexture, blocks, material, 3);
            deferred.AddCommandBuffer(UnityEngine.Rendering.CameraEvent.BeforeFinalPass, thinBuffer);
            var finished = new RenderTexture(512, 256, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            deferred.targetTexture = finished;
            deferred.Render();
            Color[] seen = Read(blocks, 128, 64, true);
            output.AppendLine("thin " + S(seen[16 * 128 + 32].r) + " " + S(seen[16 * 128 + 96].r) + " " + S(seen[48 * 128 + 32].r) + " " + S(seen[48 * 128 + 96].r));

            // (6) The dusk and night tone (2026-11-19): each table drawn with the tone itself none, on a
            // picture of two rows -- the ground (a depth), the sky (the depth as cleared) -- once with it
            // on and once off; the ground row against the CPU model, the sky row against the off run.
            if (groundColours.Count > 0)
            {
                int n = groundColours.Count;
                var gp = new Texture2D(n, 2, TextureFormat.RGBAFloat, false, true) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                var gd = new Texture2D(n, 2, TextureFormat.RFloat, false, true) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                var gpx = new Color[n * 2];
                var gdx = new Color[n * 2];
                for (int x = 0; x < n; x++)
                {
                    gpx[x] = groundColours[x];
                    gpx[n + x] = groundColours[x];
                    gdx[x] = new Color(0.5f, 0f, 0f, 1f);
                    gdx[n + x] = new Color(far, 0f, 0f, 1f);
                }
                gp.SetPixels(gpx);
                gp.Apply();
                gd.SetPixels(gdx);
                gd.Apply();
                Shader.SetGlobalTexture("_CameraDepthTexture", gd);
                material.SetVectorArray("_RLToneTable", new Vector4[64]);
                material.SetVector("_RLDefinition", Vector4.zero);
                var gout = new RenderTexture(n, 2, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear) { filterMode = FilterMode.Point };
                foreach (KeyValuePair<int, Vector4[]> set in groundTables)
                {
                    material.SetVectorArray("_RLGroundTable", set.Value);
                    material.SetFloat("_RLGroundTone", 0f);
                    Graphics.Blit(gp, gout, material, 0);
                    Color[] off = Read(gout, n, 2, true);
                    // Set 3: the day tone (Tone.DayTable), which strong colours and near-whites do not take.
                    material.SetFloat("_RLGroundTone", set.Key == 3 ? 2f : 1f);
                    Graphics.Blit(gp, gout, material, 0);
                    Color[] on = Read(gout, n, 2, true);
                    material.SetFloat("_RLGroundTone", 0f);
                    for (int x = 0; x < n; x++)
                    {
                        output.AppendLine("ground " + set.Key + " " + S(groundColours[x].r) + " " + S(groundColours[x].g) + " " + S(groundColours[x].b) +
                                          " got " + S(on[x].r) + " " + S(on[x].g) + " " + S(on[x].b) +
                                          " groundoff " + S(off[x].r) + " " + S(off[x].g) + " " + S(off[x].b) +
                                          " sky " + S(on[n + x].r) + " " + S(on[n + x].g) + " " + S(on[n + x].b) +
                                          " skyoff " + S(off[n + x].r) + " " + S(off[n + x].g) + " " + S(off[n + x].b));
                    }
                }
                // The night as TonePass sets it (the tone's own table all 0, _RLToneKeep 1): the sky row
                // exactly the colour as it came, the ground row the dusk and night tone's.
                Vector4[] night;
                if (groundTables.TryGetValue(2, out night))
                {
                    material.SetVectorArray("_RLGroundTable", night);
                    material.SetFloat("_RLToneKeep", 1f);
                    material.SetFloat("_RLGroundTone", 1f);
                    Graphics.Blit(gp, gout, material, 0);
                    Color[] kept = Read(gout, n, 2, true);
                    material.SetFloat("_RLGroundTone", 0f);
                    material.SetFloat("_RLToneKeep", 0f);
                    for (int x = 0; x < n; x++)
                    {
                        output.AppendLine("groundkeep " + S(groundColours[x].r) + " " + S(groundColours[x].g) + " " + S(groundColours[x].b) +
                                          " sky " + S(kept[n + x].r) + " " + S(kept[n + x].g) + " " + S(kept[n + x].b) +
                                          " ground " + S(kept[x].r) + " " + S(kept[x].g) + " " + S(kept[x].b));
                    }
                }
            }

            // (8) Clouds (2026-12-30): greys with the coverage 0, half and 1, over the sky and over the ground, by day from the city and
            // from up at the clouds, and in the twilight (the picture's share 0).
            {
                float[] levels = { 0.05f, 0.18f, 0.3f, 0.36f, 0.5f, 0.85f, 1f }, covers = { 0f, 0.5f, 1f };
                int n = levels.Length * covers.Length;
                var cp = new Texture2D(n, 2, TextureFormat.RGBAFloat, false, true) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                var cd = new Texture2D(n, 2, TextureFormat.RFloat, false, true) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                var cc = new Texture2D(n, 2, TextureFormat.RFloat, false, true) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                for (int x = 0; x < n; x++)
                    for (int y = 0; y < 2; y++)
                    {
                        float v = levels[x % levels.Length];
                        cp.SetPixel(x, y, new Color(v, v, v, 1f));
                        cd.SetPixel(x, y, new Color(y == 0 ? 0.5f : far, 0f, 0f, 1f));
                        cc.SetPixel(x, y, new Color(covers[x / levels.Length], 0f, 0f, 1f));
                    }
                cp.Apply();
                cd.Apply();
                cc.Apply();
                Shader.SetGlobalTexture("_CameraDepthTexture", cd);
                Shader.SetGlobalTexture("_RLCover", cc);
                Shader.SetGlobalFloat("_RLCoverOn", 1f);
                Shader.SetGlobalFloat("_RLSkyLutBypass", 1f);
                material.SetVectorArray("_RLToneTable", table);
                material.SetVector("_RLDefinition", Vector4.zero);
                material.SetFloat("_RLGroundTone", 0f);
                material.SetFloat("_RLToneKeep", 0f);
                material.SetVector("_RLGrade", Vector4.zero);
                var cout = new RenderTexture(n, 2, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear) { filterMode = FilterMode.Point };
                foreach (string when in new[] { "city", "aloft", "twilight" })
                {
                    Shader.SetGlobalFloat("_RLCloudsBelow", when == "aloft" ? 1f : 0f);
                    Shader.SetGlobalFloat("_RLCoverPicture", when == "twilight" ? 0f : 1f);
                    Graphics.Blit(cp, cout, material, 0);
                    Color[] c = Read(cout, n, 2, true);
                    for (int x = 0; x < n; x++)
                        for (int y = 0; y < 2; y++)
                            output.AppendLine("cloud " + when + " " + (y == 0 ? "ground" : "sky") + " " + S(covers[x / levels.Length]) + " " + S(levels[x % levels.Length]) + " " + S(c[y * n + x].g));
                }
                // With Cinematic's day tone on: up at the clouds the ground's whole cover takes none of it, bare ground takes it as ever.
                Shader.SetGlobalFloat("_RLCloudsBelow", 1f);
                Shader.SetGlobalFloat("_RLCoverPicture", 1f);
                Graphics.Blit(cp, cout, material, 0);
                Color[] without = Read(cout, n, 2, true);
                material.SetVectorArray("_RLGroundTable", groundTables[3]);
                material.SetFloat("_RLGroundTone", 2f);
                Graphics.Blit(cp, cout, material, 0);
                Color[] with = Read(cout, n, 2, true);
                material.SetFloat("_RLGroundTone", 0f);
                for (int c = 0; c < covers.Length; c++)
                {
                    float most = 0f;
                    for (int l = 0; l < levels.Length; l++)
                    {
                        Color a = without[c * levels.Length + l], b = with[c * levels.Length + l];
                        most = Mathf.Max(most, Mathf.Max(Mathf.Abs(a.r - b.r), Mathf.Max(Mathf.Abs(a.g - b.g), Mathf.Abs(a.b - b.b))));
                    }
                    output.AppendLine("cloudday " + S(covers[c]) + " " + S(most));
                }
                // Dynamic Resolution / Lumina: the same picture, depth and coverage rendered smaller and larger, two sizes in one frame.
                // Every point is a block of k x k pixels (k 2 = the plain render), so its middle must come out the same at each size.
                Shader.SetGlobalFloat("_RLCloudsBelow", 1f);
                Shader.SetGlobalFloat("_RLCoverPicture", 1f);
                Color[] plain = null;
                foreach (int k in new[] { 2, 1, 2, 5 })
                {
                    var maps = new[] { cp, cd, cc };
                    var sized = new RenderTexture[3];
                    for (int m = 0; m < 3; m++)
                    {
                        sized[m] = new RenderTexture(n * k, 2 * k, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear) { filterMode = FilterMode.Bilinear };
                        Graphics.Blit(maps[m], sized[m]);
                    }
                    Shader.SetGlobalTexture("_CameraDepthTexture", sized[1]);
                    Shader.SetGlobalTexture("_RLCover", sized[2]);
                    var shot = new RenderTexture(n * k, 2 * k, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear) { filterMode = FilterMode.Point };
                    Graphics.Blit(sized[0], shot, material, 0);
                    Color[] all = Read(shot, n * k, 2 * k, true);
                    var middle = new Color[n * 2];
                    for (int x = 0; x < n; x++)
                        for (int y = 0; y < 2; y++)
                            middle[y * n + x] = all[(y * k + k / 2) * n * k + x * k + k / 2];
                    if (plain == null) plain = middle;
                    float most = 0f, kept = 0f;
                    for (int x = 0; x < middle.Length; x++)
                    {
                        most = Mathf.Max(most, Mathf.Abs(middle[x].g - plain[x].g));
                        kept = Mathf.Max(kept, middle[x].g);
                    }
                    output.AppendLine("cloudsize " + k + " " + S(most) + " " + S(kept));
                }
                Shader.SetGlobalFloat("_RLCoverOn", 0f);
                Shader.SetGlobalFloat("_RLSkyLutBypass", 0f);
                Shader.SetGlobalFloat("_RLCoverPicture", 0f);
                Shader.SetGlobalFloat("_RLCloudsBelow", 0f);
            }

            // (7) The Quick settings' grade (TonePass.SetGrade), the tone's table all 0 and the colour passed through
            // (_RLToneKeep 1), no definition, no dusk tone: the colours through each grade; the first set is the flag 0
            // (neutral: not drawn), which must give the colour back to the bit.
            if (gradeColours.Count > 0 && grades.Count > 0)
            {
                material.SetVectorArray("_RLToneTable", new Vector4[64]);
                material.SetVector("_RLDefinition", Vector4.zero);
                material.SetFloat("_RLGroundTone", 0f);
                material.SetFloat("_RLToneKeep", 1f);
                int n = gradeColours.Count;
                var gin = new Texture2D(n, 1, TextureFormat.RGBAFloat, false, true) { filterMode = FilterMode.Point };
                gin.SetPixels(gradeColours.ToArray());
                gin.Apply();
                var gres = new RenderTexture(n, 1, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear) { filterMode = FilterMode.Point };
                for (int s = 0; s < grades.Count; s++)
                {
                    material.SetVector("_RLGrade", grades[s]);
                    material.SetVector("_RLGradeWarm", gradeWarms[s]);
                    Graphics.Blit(gin, gres, material, 0);
                    Color[] g = Read(gres, n, 1, true);
                    for (int x = 0; x < n; x++)
                    {
                        output.AppendLine("grade " + s + " " + S(gradeColours[x].r) + " " + S(gradeColours[x].g) + " " + S(gradeColours[x].b) +
                                          " got " + S(g[x].r) + " " + S(g[x].g) + " " + S(g[x].b));
                    }
                }
                material.SetVector("_RLGrade", new Vector4(1f, 1f, 1f, 0f));
                material.SetFloat("_RLToneKeep", 0f);
            }
        }
        catch (Exception e)
        {
            output.AppendLine("EXCEPTION " + e);
        }

        File.WriteAllText(Path.Combine(dir, "tone-test-output.txt"), output.ToString());
    }

    private static Color[] Read(RenderTexture rt, int w, int h, bool linear)
    {
        RenderTexture.active = rt;
        var texture = new Texture2D(w, h, linear ? TextureFormat.RGBAFloat : TextureFormat.RGBA32, false, linear);
        texture.ReadPixels(new Rect(0, 0, w, h), 0, 0);
        RenderTexture.active = null;
        return texture.GetPixels();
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

/// <summary>TonePass's ToneEffect for the editor (where image effects need ExecuteInEditMode).</summary>
[ExecuteInEditMode]
public sealed class ToneTestEffect : MonoBehaviour
{
    public Material Material;

    private void OnRenderImage(RenderTexture source, RenderTexture destination)
    {
        Graphics.Blit(source, destination, Material, 0);
    }
}
