using System;
using System.Collections.Generic;

namespace RealLight.Lighting
{
    /// <summary>
    /// A colour gradient as Unity's Gradient evaluates it in its blend mode: the stored (gamma)
    /// colours on a straight line between keys, the first and the last held outside them. Pure.
    /// </summary>
    public sealed class GameGradient
    {
        private readonly List<double> _times = new List<double>();
        private readonly List<Rgb> _colours = new List<Rgb>();

        public int Count
        {
            get { return _times.Count; }
        }

        /// <summary>Adds a key: its time (0..1) and its colour as stored (0..1); kept in time order.</summary>
        public GameGradient Add(double time, double r, double g, double b)
        {
            int at = 0;
            while (at < _times.Count && _times[at] <= time)
                at++;
            _times.Insert(at, time);
            _colours.Insert(at, new Rgb(r, g, b));
            return this;
        }

        /// <summary>Adds a key from 0-255 channels (Color32, Render It!'s TimedColor).</summary>
        public GameGradient Add32(double time, int r, int g, int b)
        {
            return Add(time, r / 255.0, g / 255.0, b / 255.0);
        }

        public Rgb Evaluate(double t)
        {
            if (_times.Count == 0)
                return Rgb.Zero;
            if (t <= _times[0])
                return _colours[0];
            for (int i = 1; i < _times.Count; i++)
            {
                if (t <= _times[i])
                {
                    double span = _times[i] - _times[i - 1];
                    return span > 0 ? Rgb.Lerp(_colours[i - 1], _colours[i], (t - _times[i - 1]) / span) : _colours[i];
                }
            }
            return _colours[_colours.Count - 1];
        }

        /// <summary>DayNightProperties' own m_LightColor, as its constructor makes it.</summary>
        public static GameGradient DefaultLight()
        {
            return new GameGradient()
                .Add32(0.23, 55, 66, 77).Add32(0.26, 245, 173, 84).Add32(0.32, 249, 208, 144).Add32(0.5, 252, 222, 186)
                .Add32(0.68, 249, 208, 144).Add32(0.74, 245, 173, 84).Add32(0.77, 55, 66, 77);
        }
    }

    /// <summary>
    /// DayNightProperties' inputs that make its light: the fields Render It! and Theme Mixer write.
    /// The defaults are the constructor's (the ambient gradients come from the map's scene, so they
    /// have none: without them the ambient is not computed).
    /// </summary>
    public sealed class GameLightInputs
    {
        /// <summary>m_Latitude, m_Longitude (degrees).</summary>
        public double Latitude, Longitude;

        public double Exposure = 1.0, SunIntensity = 1.0, MoonIntensity = 1.0;

        /// <summary>m_RayleighScattering.</summary>
        public double Rayleigh = 1.0;

        /// <summary>m_WaveLengths (nm) and m_SkyTint (each moves its wavelength by up to 150 nm).</summary>
        public double WaveR = 680, WaveG = 550, WaveB = 440;
        public double TintR = 0.5, TintG = 0.5, TintB = 0.5;

        public GameGradient LightColour = GameGradient.DefaultLight();
        public GameGradient SkyColour, EquatorColour, GroundColour;
    }

    /// <summary>
    /// What DayNightProperties.Refresh makes of its inputs at one time of day: the sun's direction
    /// (UpdateSun), its light and the moon's, and the three ambient colours (UpdateLighting), read
    /// off the game's IL on 2026-10-24 and written out without Unity. Pure: the light bench and the
    /// tests run the game's light from here.
    /// </summary>
    public sealed class GameLight
    {
        /// <summary>The sun's time (m_TimeOfDay, 0-24: 6 at sunrise, 18 at sunset) and that over 24.</summary>
        public double TimeOfDay, Normalized;

        /// <summary>sunDir (towards the sun, Unity's axes) and its height in degrees.</summary>
        public double SunX, SunY, SunZ, SunElevation;

        public double UMuS, DayTime, NightTime, SunsetTime;

        /// <summary>The lights as Light.color (gamma) and Light.intensity, and whether they are on.</summary>
        public Rgb SunColour, MoonColour;
        public double SunIntensity, MoonIntensity;
        public bool SunOn, MoonOn;

        /// <summary>BetaR, as the sky shader gets it (per metre x 1000).</summary>
        public Rgb BetaR;

        /// <summary>RenderSettings.ambientSky/Equator/GroundColor (gamma); NaN-free zero without gradients.</summary>
        public Rgb Sky, Equator, Ground;
        public bool HasAmbient;

        /// <summary>The sun as the shaders get it (linear), by GraphicsSettings.lightsUseLinearIntensity.</summary>
        public Rgb SunLinear(bool linearIntensity)
        {
            return LightLinear(SunOn, SunColour, SunIntensity, linearIntensity);
        }

        public Rgb MoonLinear(bool linearIntensity)
        {
            return LightLinear(MoonOn, MoonColour, MoonIntensity, linearIntensity);
        }

        /// <summary>The light an up, a sideways and a down surface get from the ambient (linear).</summary>
        public void AmbientLight(out Rgb up, out Rgb side, out Rgb down)
        {
            AmbientMix.Forward(ColourSpace.GammaToLinear(Sky), ColourSpace.GammaToLinear(Equator), ColourSpace.GammaToLinear(Ground), out up, out side, out down);
        }

        public static GameLight Compute(GameLightInputs p, double timeOfDay)
        {
            var g = new GameLight { TimeOfDay = timeOfDay, Normalized = timeOfDay / 24.0 };

            // UpdateSun: rotation = Euler(0, longitude, latitude) x Euler(15 t - 90, 0, 0) and
            // sunDir = -forward. Unity's Euler is Z, then X, then Y; forward is +z.
            double a = (timeOfDay * 360.0 / 24.0 - 90.0) * Math.PI / 180.0;
            double lat = p.Latitude * Math.PI / 180.0, lon = p.Longitude * Math.PI / 180.0;
            double fx = 0.0, fy = -Math.Sin(a), fz = Math.Cos(a);                          // Rx(a) +z
            double x1 = fx * Math.Cos(lat) - fy * Math.Sin(lat), y1 = fx * Math.Sin(lat) + fy * Math.Cos(lat);   // Rz(latitude)
            double x2 = x1 * Math.Cos(lon) + fz * Math.Sin(lon), z2 = -x1 * Math.Sin(lon) + fz * Math.Cos(lon);  // Ry(longitude)
            g.SunX = -x2;
            g.SunY = -y1;
            g.SunZ = -z2;
            g.SunElevation = Math.Asin(Math.Max(-1.0, Math.Min(1.0, g.SunY))) * 180.0 / Math.PI;

            g.UMuS = Math.Atan(Math.Max(g.SunY, -0.1975) * 5.35) / 1.1 + 0.739;
            g.DayTime = Clamp01(g.UMuS);
            g.NightTime = 1.0 - g.DayTime;
            g.SunsetTime = Clamp01((g.UMuS - 1.0) * (1.5 / Math.Pow(p.Rayleigh, 4.0)));

            Rgb light = p.LightColour != null ? p.LightColour.Evaluate(g.Normalized) : Rgb.Zero;
            g.SunColour = light * g.DayTime;
            g.SunIntensity = p.Exposure * p.SunIntensity * g.DayTime;
            g.SunOn = !(g.Normalized < 0.24 || g.Normalized > 0.76);
            g.MoonColour = light * g.NightTime;
            g.MoonIntensity = p.Exposure * p.MoonIntensity * g.NightTime;
            g.MoonOn = !(g.Normalized > 0.26 && g.Normalized < 0.74);

            g.BetaR = BetaROf(p);
            g.HasAmbient = p.SkyColour != null && p.EquatorColour != null && p.GroundColour != null;
            if (g.HasAmbient)
            {
                g.Sky = g.ColourOffset(p, p.SkyColour.Evaluate(g.Normalized), 0.15, 0.7, false);
                g.Equator = g.ColourOffset(p, p.EquatorColour.Evaluate(g.Normalized), 0.15, 0.9, false);
                g.Ground = g.ColourOffset(p, p.GroundColour.Evaluate(g.Normalized), 0.25, 0.85, true);
            }

            return g;
        }

        /// <summary>get_BetaR: the Rayleigh coefficients for the tinted wavelengths.</summary>
        public static Rgb BetaROf(GameLightInputs p)
        {
            double num = 8.0 * Math.Pow(3.14159, 3.0) * Math.Pow(0.00060019, 2.0) * 6.105;
            return new Rgb(BetaR1(Lerp(p.WaveR + 150, p.WaveR - 150, p.TintR), num),
                           BetaR1(Lerp(p.WaveG + 150, p.WaveG - 150, p.TintG), num),
                           BetaR1(Lerp(p.WaveB + 150, p.WaveB - 150, p.TintB), num));
        }

        private static double BetaR1(double nm, double num)
        {
            double l = nm * 1e-9;
            return 1000.0 * num / (7.635e25 * Math.Pow(l, 4.0) * 5.755);
        }

        /// <summary>
        /// ApplyColorOffset: each channel moved by up to the offset towards where the air scatters
        /// it (red at sunset for the sky and equator), blended to the middle as the day fades; then
        /// more scattering than real air pushes the colour towards 1/BetaR, less fades it out.
        /// </summary>
        private Rgb ColourOffset(GameLightInputs p, Rgb colour, double offset, double rayleighWeight, bool ground)
        {
            Rgb b = BetaR * 1000.0;
            double wx = b.R / 5.81 * 0.5, wy = b.G / 13.57 * 0.5, wz = b.B / 33.13 * 0.5;
            if (!ground)
            {
                wx = Lerp(wx, Math.Abs(1.0 - wx), SunsetTime);
                wy = Lerp(wy, Math.Abs(1.0 - wy), SunsetTime);
                wz = Lerp(wz, Math.Abs(1.0 - wz), SunsetTime);
            }
            wx = Lerp(0.5, wx, DayTime);
            wy = Lerp(0.5, wy, DayTime);
            wz = Lerp(0.5, wz, DayTime);

            var c = new Rgb(Lerp(colour.R - offset, colour.R + offset, wx), Lerp(colour.G - offset, colour.G + offset, wy),
                            Lerp(colour.B - offset, colour.B + offset, wz));
            var d = new Rgb(c.R / b.R * 4.0, c.G / b.G * 4.0, c.B / b.B * 4.0);
            c = p.Rayleigh < 1.0 ? c * Clamp01(p.Rayleigh) : Rgb.Lerp(c, d, Clamp01(Math.Max(0.0, p.Rayleigh - 1.0) / 4.0 * rayleighWeight));
            return c * p.Exposure;
        }

        private static Rgb LightLinear(bool on, Rgb colour, double intensity, bool linearIntensity)
        {
            if (!on)
                return Rgb.Zero;
            return linearIntensity ? ColourSpace.GammaToLinear(colour) * intensity : ColourSpace.GammaToLinear(colour * intensity);
        }

        // Mathf.Lerp: t clamped to 0..1.
        private static double Lerp(double a, double b, double t)
        {
            return a + (b - a) * Clamp01(t);
        }

        private static double Clamp01(double v)
        {
            return v < 0.0 ? 0.0 : v > 1.0 ? 1.0 : v;
        }
    }
}
