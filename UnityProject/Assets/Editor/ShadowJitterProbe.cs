using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 2026-12-08 (the author: the shadows "especially behind trees ... keep flickering", the game paused and its sun still):
/// does the TAA's jitter move the sun's shadow map? Light and Shade's TemporalAA jitters camera.projectionMatrix in
/// OnPreCull (TemporalAA.Perspective, Halton 2/3 over 8 frames, within half a pixel); Unity culls and fits the sun's
/// cascades after that. A tree-like canopy of small casters (cubes 0.15 m, thinner than a texel of a cascade that reaches
/// kilometres: leaves) over a flat ground, the sun and the camera still, Unity's own shadows (stable fit, soft), drawn
/// 8 frames in each mode and every frame held against the first:
///   still       no jitter (must be 0: the probe's own control)
///   jitter      the projection jittered, as the mod draws today
///   jittercull  the projection jittered, camera.cullingMatrix the un-jittered one (the fix tried)
///   cullonly    the projection still, the culling matrix jittered (do the cascades follow the culling matrix?)
///   sunturn     no jitter, the sun turned 0.01 degrees a frame (the positive control: the map must change)
/// Each: mean |difference| over the picture, the share of pixels over 0.08 apart (a leaf's gap turned to shade: what reads
/// as flicker; a half-pixel move only touches edges), and over the canopy's shadow (pixels in shade in the first frame);
/// map: the share of the shadow map's texels (copied raw at LightEvent.AfterShadowMap, 2048 x 2048) that differ from the first frame's.
/// Cascades 2 to 11363 m (the shadow budget's, the author's 2026-12-08 log) and 4 to 1857 m.
///   Unity.exe -batchmode -quit -projectPath . -executeMethod ShadowJitterProbe.Run
/// Writes shadow-jitter-output.txt.
/// </summary>
public static class ShadowJitterProbe
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private const int W = 1280, H = 720, Frames = 8;

    public static void Run()
    {
        var o = new StringBuilder();
        string outPath = Path.Combine(Directory.GetCurrentDirectory(), "shadow-jitter-output.txt");
        ShadowQuality oldShadows = QualitySettings.shadows;
        ShadowResolution oldResolution = QualitySettings.shadowResolution;
        ShadowProjection oldProjection = QualitySettings.shadowProjection;
        float oldDistance = QualitySettings.shadowDistance;
        int oldCascades = QualitySettings.shadowCascades;
        float oldSplit2 = QualitySettings.shadowCascade2Split;
        var made = new List<UnityEngine.Object>();
        try
        {
            QualitySettings.shadows = ShadowQuality.All;
            QualitySettings.shadowResolution = ShadowResolution.VeryHigh;
            QualitySettings.shadowProjection = ShadowProjection.StableFit;

            Material white = new Material(Shader.Find("Legacy Shaders/Diffuse"));
            white.color = Color.white;
            made.Add(white);

            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
            ground.transform.position = new Vector3(0f, -0.5f, 0f);
            ground.transform.localScale = new Vector3(600f, 1f, 600f);
            ground.GetComponent<Renderer>().sharedMaterial = white;
            made.Add(ground);

            var random = new System.Random(1977);
            foreach (Vector3 at in new[] { new Vector3(0f, 0f, 0f), new Vector3(14f, 0f, 6f), new Vector3(-12f, 0f, 10f) })
            {
                GameObject trunk = GameObject.CreatePrimitive(PrimitiveType.Cube);
                trunk.transform.position = at + new Vector3(0f, 3f, 0f);
                trunk.transform.localScale = new Vector3(0.3f, 6f, 0.3f);
                trunk.GetComponent<Renderer>().sharedMaterial = white;
                made.Add(trunk);
                for (int k = 0; k < 700; k++)
                {
                    Vector3 d;
                    do d = new Vector3((float)random.NextDouble() * 2f - 1f, (float)random.NextDouble() * 2f - 1f, (float)random.NextDouble() * 2f - 1f);
                    while (d.sqrMagnitude > 1f);
                    GameObject leaf = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    leaf.transform.position = at + new Vector3(0f, 8f, 0f) + Vector3.Scale(d, new Vector3(3.5f, 2.5f, 3.5f));
                    leaf.transform.rotation = Quaternion.Euler((float)random.NextDouble() * 360f, (float)random.NextDouble() * 360f, 0f);
                    leaf.transform.localScale = new Vector3(0.15f, 0.15f, 0.02f);
                    leaf.GetComponent<Renderer>().sharedMaterial = white;
                    made.Add(leaf);
                }
            }

            var sunObject = new GameObject("sun");
            made.Add(sunObject);
            Light sun = sunObject.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 1f;
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = 1f;
            sunObject.transform.rotation = Quaternion.Euler(35f, 60f, 0f);
            RenderSettings.ambientLight = new Color(0.15f, 0.15f, 0.15f);

            var camObject = new GameObject("camera");
            made.Add(camObject);
            Camera cam = camObject.AddComponent<Camera>();
            cam.fieldOfView = 30f;
            cam.nearClipPlane = 1.25f;
            cam.farClipPlane = 20000f;
            cam.renderingPath = RenderingPath.Forward;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.allowHDR = false;
            cam.allowMSAA = false;
            camObject.transform.position = new Vector3(-30f, 55f, -55f);
            camObject.transform.LookAt(new Vector3(-6f, 0f, -4f));
            var target = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            made.Add(target);
            cam.targetTexture = target;
            var read = new Texture2D(W, H, TextureFormat.RGBA32, false, true);
            made.Add(read);
            // The shadow map itself, copied after Unity draws it (raw depth): does the jitter change what it holds?
            const int Map = 2048;
            var mapCopy = new RenderTexture(Map, Map, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            made.Add(mapCopy);
            var mapRead = new Texture2D(Map, Map, TextureFormat.RGBAFloat, false, true);
            made.Add(mapRead);
            var grab = new CommandBuffer { name = "shadow map copy" };
            grab.SetShadowSamplingMode(BuiltinRenderTextureType.CurrentActive, ShadowSamplingMode.RawDepth);
            grab.Blit(BuiltinRenderTextureType.CurrentActive, mapCopy);
            sun.AddCommandBuffer(LightEvent.AfterShadowMap, grab);

            foreach (var setup in new[] { new { Name = "c2-11363", Cascades = 2, Distance = 11363f }, new { Name = "c4-1857", Cascades = 4, Distance = 1857f } })
            {
                QualitySettings.shadowCascades = setup.Cascades;
                QualitySettings.shadowDistance = setup.Distance;
                QualitySettings.shadowCascade2Split = 1f / 3f;
                foreach (string mode in new[] { "still", "jitter", "jittercull", "cullonly", "sunturn" })
                {
                    float[] first = null, firstMap = null;
                    double mapMoved = 0;
                    double meanAll = 0, overAll = 0, meanShade = 0, overShade = 0;
                    int shadeCount = 0;
                    bool[] shade = null;
                    for (int f = 0; f < Frames; f++)
                    {
                        Vector2 jitter = mode == "still" ? Vector2.zero : new Vector2(Halton(f, 2), Halton(f, 3));
                        cam.ResetProjectionMatrix();
                        cam.ResetCullingMatrix();
                        Matrix4x4 plain = cam.projectionMatrix;
                        Matrix4x4 jittered = Perspective(cam, jitter);
                        if (mode == "jitter" || mode == "jittercull")
                            cam.projectionMatrix = jittered;
                        if (mode == "jittercull")
                            cam.cullingMatrix = plain * cam.worldToCameraMatrix;
                        if (mode == "cullonly")
                            cam.cullingMatrix = jittered * cam.worldToCameraMatrix;
                        // The positive control: the sun turned 0.01 degrees a frame (the shadow map must change).
                        sunObject.transform.rotation = Quaternion.Euler(35f + (mode == "sunturn" ? 0.01f * f : 0f), 60f, 0f);
                        cam.Render();
                        RenderTexture.active = target;
                        read.ReadPixels(new Rect(0, 0, W, H), 0, 0, false);
                        read.Apply(false);
                        RenderTexture.active = null;
                        RenderTexture.active = mapCopy;
                        mapRead.ReadPixels(new Rect(0, 0, Map, Map), 0, 0, false);
                        mapRead.Apply(false);
                        RenderTexture.active = null;
                        Color[] mp = mapRead.GetPixels();
                        if (firstMap == null)
                        {
                            firstMap = new float[mp.Length];
                            float lo = float.MaxValue, hi = float.MinValue;
                            for (int i = 0; i < mp.Length; i++) { firstMap[i] = mp[i].r; lo = Mathf.Min(lo, mp[i].r); hi = Mathf.Max(hi, mp[i].r); }
                            if (mode == "still") o.AppendLine("map " + setup.Name + " range " + S(lo) + " .. " + S(hi));
                        }
                        else
                        {
                            int moved = 0;
                            for (int i = 0; i < mp.Length; i++) if (Mathf.Abs(mp[i].r - firstMap[i]) > 1e-5f) moved++;
                            mapMoved += moved / (double)mp.Length;
                        }
                        Color[] px = read.GetPixels();
                        var grey = new float[px.Length];
                        for (int i = 0; i < px.Length; i++) grey[i] = px[i].g;
                        if (first == null)
                        {
                            first = grey;
                            shade = new bool[grey.Length];
                            for (int i = 0; i < grey.Length; i++) { shade[i] = grey[i] < 0.45f && grey[i] > 0.05f; if (shade[i]) shadeCount++; }
                            continue;
                        }
                        for (int i = 0; i < grey.Length; i++)
                        {
                            float d = Mathf.Abs(grey[i] - first[i]);
                            meanAll += d;
                            if (d > 0.08f) overAll++;
                            if (shade[i]) { meanShade += d; if (d > 0.08f) overShade++; }
                        }
                    }
                    int n = Frames - 1;
                    o.AppendLine("jitter " + setup.Name + " " + mode + " mean " + S((float)(meanAll / n / (W * H))) + " over " + S((float)(overAll / n / (W * H))) +
                                 " shade " + shadeCount + " mean " + S((float)(meanShade / n / Math.Max(shadeCount, 1))) + " over " + S((float)(overShade / n / Math.Max(shadeCount, 1))) + " map " + S((float)(mapMoved / n)));
                }
            }
            sun.RemoveCommandBuffer(LightEvent.AfterShadowMap, grab);
            cam.targetTexture = null;
            cam.ResetProjectionMatrix();
            cam.ResetCullingMatrix();
            o.AppendLine("done");
        }
        catch (Exception e)
        {
            o.AppendLine("error " + e);
        }
        finally
        {
            QualitySettings.shadows = oldShadows;
            QualitySettings.shadowResolution = oldResolution;
            QualitySettings.shadowProjection = oldProjection;
            QualitySettings.shadowDistance = oldDistance;
            QualitySettings.shadowCascades = oldCascades;
            QualitySettings.shadowCascade2Split = oldSplit2;
            foreach (UnityEngine.Object m in made)
                if (m != null) UnityEngine.Object.DestroyImmediate(m);
            File.WriteAllText(outPath, o.ToString());
        }
    }

    /// <summary>TemporalAA.Halton: -0.5..0.5 pixels.</summary>
    private static float Halton(int index, int radix)
    {
        float result = 0f, fraction = 1f / radix;
        index += 1;
        while (index > 0)
        {
            result += (index % radix) * fraction;
            index /= radix;
            fraction /= radix;
        }
        return result - 0.5f;
    }

    /// <summary>TemporalAA.Perspective: the camera's frustum shifted by offset pixels.</summary>
    private static Matrix4x4 Perspective(Camera camera, Vector2 offset)
    {
        float vertical = Mathf.Tan(0.5f * Mathf.Deg2Rad * camera.fieldOfView);
        float horizontal = vertical * camera.aspect;
        float near = camera.nearClipPlane, far = camera.farClipPlane;
        offset.x *= horizontal / (0.5f * camera.pixelWidth);
        offset.y *= vertical / (0.5f * camera.pixelHeight);
        float left = (offset.x - horizontal) * near;
        float right = (offset.x + horizontal) * near;
        float top = (offset.y + vertical) * near;
        float bottom = (offset.y - vertical) * near;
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

    private static string S(float v)
    {
        return v.ToString("0.######", Inv);
    }
}
