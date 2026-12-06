using System;
using System.Collections;
using UnityEngine;

namespace RealLight.Lighting
{
    /// <summary>
    /// What became of the sun's disc on the screen, for the log (2026-10-26: the author still saw no
    /// sun, while the disc's pass draws exactly in the 5.6 editor -- UnityProject\Assets\Editor\
    /// DiscProbe.cs). Every few seconds while the sun is on the screen: the see-through layers'
    /// cover read at the sun (SkyLut's coverage, a 64 x 36 copy read back; also at the row mirrored,
    /// in case the copy's rows run the other way) and the finished picture's colour at the sun and 3
    /// degrees below it (the screen read at the end of the frame, one pixel each).
    /// </summary>
    public sealed class SunCheck
    {
        private const int Width = 64, Height = 36;

        private RenderTexture _small;
        private Texture2D _coverRead;
        private Texture2D _pixel;
        private bool _reading;

        /// <summary>The last finished picture's colours read (sRGB codes), or null before the first.</summary>
        public string Shown { get; private set; }

        /// <summary>
        /// One line on the sun now, and a read of the finished picture started for the next line.
        /// </summary>
        /// <param name="host">Runs the end-of-frame read.</param>
        /// <param name="camera">The main camera.</param>
        /// <param name="toSun">Toward the sun (world).</param>
        /// <param name="cover">SkyLut's coverage (null: none read).</param>
        /// <param name="disc">The disc's light as drawn (its colour x the sky's weight), linear.</param>
        public string Measure(MonoBehaviour host, Camera camera, Vector3 toSun, Texture cover, Rgb disc)
        {
            if (camera == null)
                return "sun: no camera";
            if (toSun.y <= 0f)
                return "sun: below the horizon";

            Vector3 v = camera.WorldToViewportPoint(camera.transform.position + toSun * 1000f);
            if (v.z <= 0f || v.x < 0f || v.x > 1f || v.y < 0f || v.y > 1f)
                return "sun: off the screen (disc lum " + disc.Luminance.ToString("F1") + ")";

            string coverLine = "no cover read";
            if (cover != null)
            {
                try
                {
                    coverLine = CoverAt(cover, v.x, v.y);
                }
                catch (Exception e)
                {
                    coverLine = "cover not read (" + e.Message + ")";
                }
            }

            Vector3 below = Quaternion.AngleAxis(3f, Vector3.Cross(toSun, Vector3.up).normalized) * toSun;
            Vector3 b = camera.WorldToViewportPoint(camera.transform.position + below * 1000f);
            if (!_reading && host != null && host.isActiveAndEnabled)
                host.StartCoroutine(ReadScreen(v, b));

            return "sun: on the screen at " + v.x.ToString("F2") + ", " + v.y.ToString("F2") + " | disc lum " + disc.Luminance.ToString("F1") +
                   " | " + coverLine + " | shown at the sun / 3 deg away (last read) " + (Shown ?? "not yet");
        }

        public void Destroy()
        {
            if (_small != null)
                UnityEngine.Object.Destroy(_small);
            if (_coverRead != null)
                UnityEngine.Object.Destroy(_coverRead);
            if (_pixel != null)
                UnityEngine.Object.Destroy(_pixel);
            _small = null;
            _coverRead = null;
            _pixel = null;
        }

        private string CoverAt(Texture cover, float x, float y)
        {
            if (_small == null)
            {
                _small = new RenderTexture(Width, Height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
                {
                    name = "RealLightSunCheck", hideFlags = HideFlags.HideAndDontSave,
                };
                _coverRead = new Texture2D(Width, Height, TextureFormat.RGBA32, false, true) { hideFlags = HideFlags.HideAndDontSave };
            }

            Graphics.Blit(cover, _small);
            RenderTexture was = RenderTexture.active;
            RenderTexture.active = _small;
            _coverRead.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false);
            _coverRead.Apply(false);
            RenderTexture.active = was;

            int px = Mathf.Clamp((int)(x * Width), 0, Width - 1);
            int py = Mathf.Clamp((int)(y * Height), 0, Height - 1);
            float here = 0f, mirrored = 0f, mean = 0f;
            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    int cx = Mathf.Clamp(px + dx, 0, Width - 1);
                    here = Mathf.Max(here, _coverRead.GetPixel(cx, Mathf.Clamp(py + dy, 0, Height - 1)).r);
                    mirrored = Mathf.Max(mirrored, _coverRead.GetPixel(cx, Mathf.Clamp(Height - 1 - py + dy, 0, Height - 1)).r);
                }
            }

            Color[] all = _coverRead.GetPixels();
            foreach (Color c in all)
                mean += c.r;
            mean /= all.Length;

            return "the clouds' cover at the sun " + (here * 100f).ToString("F0") + "% (rows mirrored " + (mirrored * 100f).ToString("F0") +
                   "%; over the screen " + (mean * 100f).ToString("F0") + "%)";
        }

        private IEnumerator ReadScreen(Vector3 sun, Vector3 away)
        {
            _reading = true;
            yield return new WaitForEndOfFrame();
            try
            {
                if (_pixel == null)
                    _pixel = new Texture2D(1, 1, TextureFormat.RGB24, false) { hideFlags = HideFlags.HideAndDontSave };
                Shown = Read(sun) + " / " + Read(away);
            }
            catch (Exception e)
            {
                Shown = "not read (" + e.Message + ")";
            }

            _reading = false;
        }

        private string Read(Vector3 viewport)
        {
            if (viewport.z <= 0f || viewport.x < 0f || viewport.x > 1f || viewport.y < 0f || viewport.y > 1f)
                return "off the screen";

            int x = Mathf.Clamp((int)(viewport.x * Screen.width), 0, Screen.width - 1);
            int y = Mathf.Clamp((int)(viewport.y * Screen.height), 0, Screen.height - 1);
            RenderTexture was = RenderTexture.active;
            RenderTexture.active = null;
            _pixel.ReadPixels(new Rect(x, y, 1, 1), 0, 0, false);
            _pixel.Apply(false);
            RenderTexture.active = was;
            Color32 c = _pixel.GetPixel(0, 0);
            return "#" + c.r.ToString("X2") + c.g.ToString("X2") + c.b.ToString("X2");
        }
    }
}
