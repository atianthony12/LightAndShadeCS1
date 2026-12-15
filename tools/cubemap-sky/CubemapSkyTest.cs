// tools\test-cubemap-sky.ps1 (2026-12-13): the Cubemap sky without the game's classic fog. RealLight/Sky pass 6 against the
// classic fog's own formula on sky pixels (from its dump: the environment cubemap along the ray, toward the fog colour by
// smoothstep(saturate(y / fog height)), y the far plane's point under the pixel), and the scene untouched; at two render sizes.
// And RealLight/CubeCopy (the cube copied for Real Glass's water) drawn by CubeFaces (copied in by the runner)
// against the cube's faces.
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

public static class CubemapSkyTest
{
    private static readonly Color[] Faces =
    {
        new Color(0.9f, 0.2f, 0.1f), new Color(0.1f, 0.8f, 0.2f), new Color(0.2f, 0.3f, 1.2f),
        new Color(0.7f, 0.7f, 0.1f), new Color(0.6f, 0.1f, 0.7f), new Color(0.1f, 0.6f, 0.7f),
    };

    private const float FogHeight = 1450f, CameraY = 300f, Far = 20000f;
    private static readonly Color Fog = new Color(0.5f, 0.55f, 0.6f, 1f);

    public static void Run()
    {
        string dir = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        var output = new StringBuilder();
        try
        {
            var env = new Cubemap(32, TextureFormat.RGBAHalf, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            for (int f = 0; f < 6; f++)
            {
                var px = new Color[32 * 32];
                for (int i = 0; i < px.Length; i++) px[i] = Faces[f];
                env.SetPixels(px, (CubemapFace)f);
            }
            env.Apply(false);
            Shader.SetGlobalTexture("_EnvironmentCubemap", env);
            Shader.SetGlobalColor("_EnvironmentFogColor", Fog);

            var sky = new Material(AssetDatabase.LoadAssetAtPath<Shader>("Assets/RealLight/Sky.shader"));
            output.AppendLine("sky shader passes " + sky.passCount + " supported " + sky.shader.isSupported);
            sky.SetVector("_RLCubemapSky", new Vector4(FogHeight, 0f, 0f, 0f));
            GameObject prim = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Mesh cube = prim.GetComponent<MeshFilter>().sharedMesh;
            Object.DestroyImmediate(prim.GetComponent<Collider>());
            prim.SetActive(false);

            foreach (int[] size in new[] { new[] { 320, 180 }, new[] { 240, 136 } })
                Sky(output, sky, cube, size[0], size[1]);

            // The copy for the water.
            var copyMat = new Material(AssetDatabase.LoadAssetAtPath<Shader>("Assets/RealLight/CubeCopy.shader"));
            output.AppendLine("cubecopy passes " + copyMat.passCount);
            copyMat.SetVector("_RLCubeCopy", new Vector4(0f, 0f, 0f, 0f));
            RenderTexture copy = RealLight.Lighting.CubeFaces.Make("copy", 16);
            bool drawn = RealLight.Lighting.CubeFaces.Draw(copyMat, copy);
            double worst = 0.0;
            for (int f = 0; f < 6; f++)
            {
                Color[] got = Face(copy, f);
                // The centre 8 x 8 (away from the faces' shared edges).
                for (int y = 4; y < 12; y++)
                    for (int x = 4; x < 12; x++)
                        for (int c = 0; c < 3; c++)
                            worst = System.Math.Max(worst, System.Math.Abs(got[y * 16 + x][c] - Faces[f][c]));
            }
            output.AppendLine("copy drawn " + drawn + " worst " + worst.ToString("G4", CultureInfo.InvariantCulture));
        }
        catch (System.Exception e)
        {
            output.AppendLine("error " + e);
        }
        File.WriteAllText(Path.Combine(dir, "cubemap-sky-output.txt"), output.ToString());
    }

    private static void Sky(StringBuilder output, Material sky, Mesh cube, int w, int h)
    {
        var go = new GameObject("camera");
        Camera cam = go.AddComponent<Camera>();
        cam.enabled = false;
        cam.allowHDR = true;
        cam.renderingPath = RenderingPath.Forward;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.05f, 0.05f, 0.05f, 1f);
        cam.fieldOfView = 60f;
        cam.nearClipPlane = 1f;
        cam.farClipPlane = Far;
        cam.transform.position = new Vector3(0f, CameraY, 0f);
        cam.transform.rotation = Quaternion.Euler(4f, 30f, 0f);
        var target = new RenderTexture(w, h, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        cam.targetTexture = target;
        cam.aspect = (float)w / h;

        // The scene: a wall across the lower left of the view.
        GameObject wall = GameObject.CreatePrimitive(PrimitiveType.Quad);
        wall.transform.position = cam.transform.position + cam.transform.forward * 50f - cam.transform.right * 15f - cam.transform.up * 8f;
        wall.transform.rotation = cam.transform.rotation;
        wall.transform.localScale = new Vector3(30f, 20f, 1f);
        var unlit = new Material(Shader.Find("Unlit/Color"));
        unlit.color = new Color(0.3f, 0.4f, 0.2f, 1f);
        wall.GetComponent<Renderer>().sharedMaterial = unlit;

        cam.Render();
        Color[] before = Read(target, w, h);
        // The sky's pixels: those that follow the clear colour (a second render on another one).
        Color clear = cam.backgroundColor;
        cam.backgroundColor = new Color(0.6f, 0.1f, 0.3f, 1f);
        cam.Render();
        Color[] other = Read(target, w, h);
        cam.backgroundColor = clear;
        var buffer = new CommandBuffer { name = "cubemap sky" };
        buffer.DrawMesh(cube, Matrix4x4.identity, sky, 0, 6);
        cam.AddCommandBuffer(CameraEvent.BeforeImageEffectsOpaque, buffer);
        cam.Render();
        Color[] after = Read(target, w, h);
        cam.RemoveCommandBuffer(CameraEvent.BeforeImageEffectsOpaque, buffer);

        int scene = 0, sceneChanged = 0, skyN = 0, skyOff = 0, band = 0;
        double worst = 0.0;
        Vector3 forward = cam.transform.forward;
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                bool isScene = before[i] == other[i];
                if (isScene)
                {
                    scene++;
                    if (before[i] != after[i]) sceneChanged++;
                    continue;
                }
                Vector3 d = cam.ViewportPointToRay(new Vector3((x + 0.5f) / w, (y + 0.5f) / h, 0f)).direction.normalized;
                Vector3 a = new Vector3(Mathf.Abs(d.x), Mathf.Abs(d.y), Mathf.Abs(d.z));
                float most = Mathf.Max(a.x, Mathf.Max(a.y, a.z));
                float second = a.x + a.y + a.z - most - Mathf.Min(a.x, Mathf.Min(a.y, a.z));
                if (second > 0.85f * most) continue; // near a face edge: the cube's bilinear mixes faces
                int face = most == a.x ? (d.x > 0 ? 0 : 1) : most == a.y ? (d.y > 0 ? 2 : 3) : (d.z > 0 ? 4 : 5);
                float py = CameraY + d.y * Far / Mathf.Max(Vector3.Dot(d, forward), 1e-4f);
                float t = Mathf.Clamp01(py / FogHeight);
                float s = t * t * (3f - 2f * t);
                if (s < 0.999f) band++;
                Color want = Color.Lerp(Fog, Faces[face], s);
                skyN++;
                double m = 0.0;
                for (int c = 0; c < 3; c++) m = System.Math.Max(m, System.Math.Abs(after[i][c] - want[c]));
                worst = System.Math.Max(worst, m);
                if (m > 0.01) skyOff++;
            }
        }
        output.AppendLine("sky " + w + "x" + h + " scene " + scene + " changed " + sceneChanged + " skypixels " + skyN + " inband " + band +
                          " off " + skyOff + " worst " + worst.ToString("G4", CultureInfo.InvariantCulture));
        Object.DestroyImmediate(wall);
        Object.DestroyImmediate(go);
        target.Release();
    }

    private static Color[] Read(RenderTexture rt, int w, int h)
    {
        RenderTexture.active = rt;
        var read = new Texture2D(w, h, TextureFormat.RGBAFloat, false, true);
        read.ReadPixels(new Rect(0, 0, w, h), 0, 0);
        read.Apply();
        RenderTexture.active = null;
        Color[] px = read.GetPixels();
        Object.DestroyImmediate(read);
        return px;
    }

    private static Color[] Face(RenderTexture cube, int face)
    {
        int s = cube.width;
        var flat = new RenderTexture(s, s, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        flat.Create();
        Graphics.CopyTexture(cube, face, 0, flat, 0, 0);
        Color[] px = Read(flat, s, s);
        flat.Release();
        return px;
    }
}
