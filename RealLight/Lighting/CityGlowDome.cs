using System;
using System.Threading;
using UnityEngine;

namespace RealLight.Lighting
{
    /// <summary>
    /// The Cinematic look's city glow dome (<see cref="CityDome"/>) kept for the main camera: its panorama built on a worker
    /// (ThreadPool) from CityHeight's emitters whenever the eye has moved <see cref="CityDome.MoveStep"/> m (or its height
    /// <see cref="CityDome.HeightStep"/>) or the emitters changed, uploaded into the second of two small fixed-size textures
    /// ((Azimuths + 1) x Elevations, RGBAFloat, linear; never screen-sized: Dynamic Resolution cannot touch it), the first
    /// kept as it was: Sky pass 5 reads lerp(old, new, ease), the ease going 0 -> 1 over <see cref="CityDome.EaseSeconds"/>,
    /// and no new build starts before it is whole: no pop. Nothing runs while it is not wanted (its textures kept).
    /// </summary>
    public sealed class CityGlowDome
    {
        private Texture2D _old, _new;
        private CityDome.Panorama _shown;
        private volatile CityDome.Panorama _done;
        private volatile bool _busy;
        private int _builtVersion = -1;
        private double _builtSpread = double.NaN;
        private int _mappedVersion = -1;
        private float _mappedAt = float.NegativeInfinity;
        private volatile string[] _map;
        private volatile int _mapVersion = -1;
        private readonly CityDome.Handover _handover = new CityDome.Handover();

        /// <summary>The last panorama taken up (null: none yet), and when (realtime s).</summary>
        public CityDome.Panorama Last
        {
            get { return _shown; }
        }

        public float LastAt { get; private set; }

        /// <summary>The share of the newer texture in the read (0..1).</summary>
        public float Ease
        {
            get { return (float)_handover.Ease(Time.realtimeSinceStartup); }
        }

        public Texture Old
        {
            get { return _old; }
        }

        public Texture New
        {
            get { return _new; }
        }

        /// <summary>Ready to read: a panorama uploaded.</summary>
        public bool Ready
        {
            get { return _shown != null && _old != null && _new != null; }
        }

        /// <summary>The panorama as the shader reads it now (the old and the new eased), along a direction (for the log and the tests' mirror).</summary>
        public Rgb At(double[] d)
        {
            return Ready ? _handover.At(d, Time.realtimeSinceStartup) : Rgb.Zero;
        }

        /// <summary>
        /// Every frame while wanted: takes up a finished build, starts the next one due. <paramref name="area"/> /
        /// <paramref name="areaY"/>: CityHeight's emitter grid (null: none yet: nothing built), its <paramref name="version"/>;
        /// the eye (m) and the ground the air's density is reckoned from (m).
        /// </summary>
        public void Tick(double[] area, double[] areaY, int version, Vector3 eye, double ground, double spread)
        {
            CityDome.Panorama done = _done;
            if (done != null)
            {
                _done = null;
                _busy = false;
                TakeUp(done);
            }

            if (_busy || area == null || (_shown != null && Ease < 1f))
                return;
            if (version == _builtVersion && Math.Abs(spread - _builtSpread) < 1e-4 && !CityDome.Moved(_shown, eye.x, eye.y, eye.z))
                return;

            _builtVersion = version;
            _builtSpread = spread;
            _busy = true;
            double ex = eye.x, ey = eye.y, ez = eye.z;
            // The weighted grid as text, once a version and at most every 5 minutes, for the detailed log (built on the worker, written in TakeUp).
            bool map = Log.Detailed && version != _mappedVersion && Time.realtimeSinceStartup - _mappedAt > 300f;
            if (map)
            {
                _mappedVersion = version;
                _mappedAt = Time.realtimeSinceStartup;
            }
            ThreadPool.QueueUserWorkItem(state =>
            {
                CityDome.Panorama p = null;
                try
                {
                    CityDome.Density density;
                    CityDome.Emitter[] emitters = CityDome.FromGrid(area, areaY, spread, out density);
                    p = CityDome.Build(emitters, ex, ey, ez, ground);
                    p.Density = density;
                    if (map)
                    {
                        _map = CityDome.Map(area, density, ex, ez);
                        _mapVersion = version;
                    }
                }
                catch (Exception e)
                {
                    Log.Warn("city glow: the dome's build failed -- " + e.Message);
                }

                if (p == null)
                    _busy = false;
                else
                    _done = p;
            });
        }

        private void TakeUp(CityDome.Panorama p)
        {
            string[] map = _map;
            if (map != null)
            {
                _map = null;
                CityDome.Density d = p.Density;
                Log.Detail("city glow: the dome's emitters (version " + _mapVersion + ", north up, a cell " + (CityDome.Width / CityDome.Cells).ToString("F0") +
                           " m; ' ' no floors, '.' floors that do not glow, 1-9 the weight in ninths, '#' the eye)" +
                           (d != null ? ": densest neighbourhood floor-area ratio " + d.Peak.ToString("F2") + ", glowing from " + d.From.ToString("F2") + " to " +
                                        d.Full.ToString("F2") + ", " + d.KeptCells + " of " + d.Cells + " cells" : ""));
                foreach (string row in map)
                    if (row.Trim().Length > 0)
                        Log.Detail("city glow: |" + row + "|");
            }

            bool first = _shown == null;
            // The one shown becomes the old (the shader shows it whole at ease 0), the new one goes in; the first of a
            // night comes in from nothing (old = black: CityDome.Handover), no pop.
            LastAt = Time.realtimeSinceStartup;
            _handover.TakeUp(p.Texels, LastAt);
            Texture2D swap = _old;
            _old = first ? Upload(swap, _handover.Old) : _new;
            _new = Upload(first ? _new : swap, p.Texels);
            _shown = p;
        }

        /// <summary>The night is over (the dome not wanted): the next panorama is a first again, eased in from nothing.</summary>
        public void Forget()
        {
            _shown = null;
            _done = null;
            _builtVersion = -1;
            _builtSpread = double.NaN;
            _handover.Reset();
        }

        private static Texture2D Upload(Texture2D texture, Rgb[] texels)
        {
            int w = CityDome.Azimuths + 1, h = CityDome.Elevations;
            if (texture == null)
                texture = new Texture2D(w, h, TextureFormat.RGBAFloat, false, true)
                {
                    name = "RealLight city glow", hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp,
                    anisoLevel = 0,
                };
            var colours = new Color[w * h];
            for (int i = 0; i < colours.Length; i++)
                colours[i] = new Color((float)texels[i].R, (float)texels[i].G, (float)texels[i].B, 1f);
            texture.SetPixels(colours);
            texture.Apply(false);
            return texture;
        }

        public void Destroy()
        {
            foreach (Texture2D t in new[] { _old, _new })
                if (t != null)
                    UnityEngine.Object.Destroy(t);
            _old = _new = null;
            _shown = null;
            _handover.Reset();
        }
    }
}
