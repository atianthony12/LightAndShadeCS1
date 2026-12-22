using System;
using UnityEngine;

namespace RealLight.Lighting
{
    /// <summary>
    /// Is FSR's picture the frame it was given? (2026-12-22) It is every player's anti-aliasing, and off Direct3D 11 a driver nobody
    /// here has can refuse or misread a pass without a word: a black, garbled or upside-down city, then. So both pictures are
    /// brought down to 16 x 16 and compared, at the first frame and a few later ones (each read back once: a short wait); off
    /// several frames in a row, FSR stands down for the temporal solver (TaaEffect.RunFsr). At equal sizes the two are a few percent apart.
    /// </summary>
    public sealed class FsrCheck
    {
        public const int Side = 16;

        /// <summary>The share of the frame's light the picture may be off by, and the frames in a row it may be.</summary>
        public const float Most = 0.25f;
        public const int Tries = 6;

        private Texture2D _read;
        private int _frame, _next = 1, _bad;

        /// <summary>How far off the last look found it, or -1: no look yet, or at a black frame, which any black picture equals.</summary>
        public float Off { get; private set; }

        public FsrCheck()
        {
            Off = -1f;
        }

        /// <summary>Another picture's history begins: looked at again from its first frame.</summary>
        public void Restart()
        {
            _frame = 0;
            _next = 1;
            _bad = 0;
        }

        /// <summary>Once a frame. False: it has been wrong for <see cref="Tries"/> frames in a row.</summary>
        public bool Good(RenderTexture frame, RenderTexture picture)
        {
            if (++_frame < _next)
                return true;

            Color32[] a = Small(frame), b = Small(picture);
            Off = Apart(a, b);
            if (Off <= Most)
            {
                _bad = 0;
                if (Dark(a))
                    Off = -1f;
                _next = _frame < 30 ? 30 : _frame < 300 ? 300 : _frame < 3000 ? 3000 : int.MaxValue;
                return true;
            }

            _next = _frame + 1;
            return ++_bad < Tries;
        }

        public void Release()
        {
            if (_read != null)
                UnityEngine.Object.DestroyImmediate(_read);
            _read = null;
        }

        /// <summary>The light by which two small pictures differ over the first one's (a little added: a black frame says nothing).</summary>
        public static float Apart(Color32[] frame, Color32[] picture)
        {
            float all = 0f, apart = 0f;
            for (int i = 0; i < frame.Length; i++)
            {
                all += frame[i].r + frame[i].g + frame[i].b;
                apart += Math.Abs(frame[i].r - picture[i].r) + Math.Abs(frame[i].g - picture[i].g) + Math.Abs(frame[i].b - picture[i].b);
            }

            return apart / (all + frame.Length * 3f * 4f);
        }

        /// <summary>Less light in it than what <see cref="Apart"/> adds: a match says nothing.</summary>
        public static bool Dark(Color32[] frame)
        {
            float all = 0f;
            foreach (Color32 c in frame)
                all += c.r + c.g + c.b;
            return all < frame.Length * 3f * 4f;
        }

        /// <summary>In 8-bit sRGB: values over 1 cut, what is not a number black, the night's darks kept apart.</summary>
        private Color32[] Small(RenderTexture from)
        {
            RenderTexture before = RenderTexture.active, last = from;
            foreach (int side in new[] { Side * 16, Side * 4, Side })
            {
                RenderTexture next = RenderTexture.GetTemporary(side, side, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                next.filterMode = FilterMode.Bilinear;
                Graphics.Blit(last, next);
                if (last != from)
                    RenderTexture.ReleaseTemporary(last);
                last = next;
            }

            if (_read == null)
                _read = new Texture2D(Side, Side, TextureFormat.RGBA32, false) { name = "RealLight FSR check", hideFlags = HideFlags.HideAndDontSave };
            RenderTexture.active = last;
            _read.ReadPixels(new Rect(0f, 0f, Side, Side), 0, 0, false);
            RenderTexture.active = before;
            RenderTexture.ReleaseTemporary(last);
            return _read.GetPixels32();
        }
    }
}
