using System.Collections;
using System.IO;
using System.Text;
using UnityEngine;

/// <summary>
/// Play-mode half of Editor/MotionVectorProbe.cs: real frames, so Unity's previous-frame camera matrices
/// (what its camera motion vectors come from) move on as in the game. Three ways of drawing the same moves
/// (placed, a 1 m step sideways, then still): the game's camera ENABLED; DISABLED and rendered by hand from a
/// stand-in's OnRenderImage once a frame (Dynamic Resolution or Lumina); twice a frame (both). Runs only when
/// motion-play.flag is in the project folder; writes motion-output.txt there.
/// </summary>
public sealed class MotionPlayProbe : MonoBehaviour
{
    private const int W = 320, H = 180;

    [RuntimeInitializeOnLoadMethod]
    private static void Start0()
    {
        if (File.Exists(Path.Combine(Directory.GetCurrentDirectory(), "motion-play.flag")))
            new GameObject("motion probe").AddComponent<MotionPlayProbe>();
    }

    private IEnumerator Start()
    {
        var output = new StringBuilder();
        var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
        floor.transform.localScale = new Vector3(20f, 1f, 20f);
        var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        box.transform.position = new Vector3(0f, 2f, 10f);
        box.transform.localScale = new Vector3(6f, 6f, 6f);
        new GameObject("sun").AddComponent<Light>().type = LightType.Directional;

        foreach (string way in new[] { "enabled", "disabled-by-hand", "disabled-by-hand-twice" })
        {
            var go = new GameObject("Main Camera " + way);
            var cam = go.AddComponent<Camera>();
            cam.renderingPath = RenderingPath.DeferredLighting;
            cam.allowHDR = true;
            cam.allowMSAA = false;
            cam.depthTextureMode = DepthTextureMode.Depth | DepthTextureMode.MotionVectors;
            var mvOut = new RenderTexture(W, H, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { name = "mv" };
            mvOut.Create();
            var probe = go.AddComponent<DrProbeMotion>();
            probe.Out = mvOut;
            var target = new RenderTexture(W, H, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { name = "target" };
            target.Create();

            GameObject standObject = null;
            if (way == "enabled")
            {
                cam.targetTexture = target;
            }
            else
            {
                cam.enabled = false;
                standObject = new GameObject("stand-in " + way);
                var stand = standObject.AddComponent<Camera>();
                stand.cullingMask = 0;
                stand.depth = -3f;
                var screen = new RenderTexture(W, H, 24) { name = "screen" };
                screen.Create();
                stand.targetTexture = screen;
                var dummy = standObject.AddComponent<DrProbeDummy>();
                dummy.Game = cam;
                dummy.Targets = way.EndsWith("twice") ? new[] { target, target } : new[] { target };
            }

            float[] xs = { 0f, 0f, 0f, 1f, 1f, 1f, 1f, 1f };
            var line = new StringBuilder(way + ":");
            for (int i = 0; i < xs.Length; i++)
            {
                go.transform.position = new Vector3(xs[i], 6f, -10f);
                go.transform.LookAt(new Vector3(xs[i], 2f, 10f));
                Clear(mvOut);
                yield return new WaitForEndOfFrame();
                Color c;
                float max;
                Read(mvOut, out c, out max);
                line.Append(" [f" + Time.frameCount + " x " + xs[i].ToString("F0") + " centre " + (c.r * W).ToString("F2") + "," + (c.g * H).ToString("F2") +
                            " px, max " + (max * W).ToString("F2") + " px]");
            }

            output.AppendLine(line.ToString());
            Destroy(go);
            if (standObject != null)
                Destroy(standObject);
            yield return null;
        }

        File.WriteAllText(Path.Combine(Directory.GetCurrentDirectory(), "motion-output.txt"), output.ToString());
    }

    private static void Clear(RenderTexture rt)
    {
        RenderTexture keep = RenderTexture.active;
        RenderTexture.active = rt;
        GL.Clear(false, true, new Color(9f, 9f, 0f, 0f));
        RenderTexture.active = keep;
    }

    private static void Read(RenderTexture rt, out Color centre, out float max)
    {
        RenderTexture keep = RenderTexture.active;
        RenderTexture.active = rt;
        var t = new Texture2D(rt.width, rt.height, TextureFormat.RGBAFloat, false);
        t.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0, false);
        t.Apply();
        RenderTexture.active = keep;
        centre = t.GetPixel(rt.width / 2, rt.height / 2);
        max = 0f;
        foreach (Color p in t.GetPixels())
            max = Mathf.Max(max, Mathf.Abs(p.r), Mathf.Abs(p.g));
        Destroy(t);
    }
}
