using System;
using System.Collections.Generic;

namespace RealLight.Lighting
{
    /// <summary>
    /// The clear daytime sky as it really looks: its COLOUR in every direction from the Hosek-Wilkie
    /// model (Hosek and Wilkie, "An Analytic Model for Full Spectral Sky-Dome Radiance", SIGGRAPH
    /// 2012; their RGB dataset 1.4a, BSD licence, HosekSkyData.cs), its BRIGHTNESS from the CIE
    /// standard clear sky (CIE S 011 / ISO 15469, the sky luminance distributions measured by Kittler
    /// et al.). Pure: the coefficients are worked out here, and the shader (RealSky.cginc) evaluates
    /// the same formulas per pixel with them; tools\test-light.ps1 checks this side, the editor
    /// probes check the shaders against it.
    /// </summary>
    /// <remarks>
    /// Why (the author, 2026-10-02, the third run: "The sky at the bottom is still not fully blue,
    /// it's shifting from 'pink' to blue"): the first real sky was Preetham et al. 1999, whose
    /// chromaticity falls BELOW the daylight locus near the horizon -- at T 2.33, sun 55 degrees, 3
    /// degrees up: hue 249 (violet), toward the sun 316 (pink), saturation 0.12-0.16 (the model's
    /// known weakness: Zotti, Wilkie and Purgathofer, "A Critical Review of the Preetham Skylight
    /// Model", WSCG 2007). Hosek-Wilkie, fitted to physically simulated skies, stays blue there (hue
    /// 211, saturation 0.47). Its own brightness distribution, though, lifts the horizon to 3-4x the
    /// zenith at 10 degrees (CIE clear sky: 1.2x at a 55-degree sun, 2.4x at 25), which the camera
    /// turns white -- so its colour is kept and the CIE's measured distribution supplies the
    /// brightness.
    ///
    /// The colour is held to the CIE daylight locus (y = -3 x^2 + 2.87 x - 0.275, CIE 15; Judd,
    /// MacAdam and Wyszecki 1964: measured daylight, sun and sky, lies along it), within
    /// <see cref="LocusBand"/> in y: Hosek-Wilkie's RGB fit drifts above it toward the horizon at a
    /// low sun (y +0.015: a green-cyan band, hue 140-175 at saturation 0.2, sun 20 degrees, 60
    /// km), as Preetham's fell below it (pink). Its own x -- how blue or warm -- is kept.
    ///
    /// Brightness: the sky is scaled so that the light it sheds on level ground (its radiance
    /// integrated over the hemisphere, cosine-weighted) is exactly the clear-sky light the mod's
    /// daylight table gives at that sun height -- so the sky on screen and the light in the shade
    /// are one and the same sky.
    /// </remarks>
    public sealed class RealSky
    {
        /// <summary>One shader uniform: its name and four values.</summary>
        public struct Uniform
        {
            public string Name;
            public double X, Y, Z, W;
        }

        /// <summary>Hosek-Wilkie's nine coefficients per channel: [channel x 9 + i], i in the model's order A B C D E F G I H.</summary>
        public readonly double[] Config = new double[27];

        /// <summary>Hosek-Wilkie's radiance per channel.</summary>
        public readonly double[] Radiance = new double[3];

        /// <summary>XYZ -> the white-balanced linear RGB of the game, row by row (the daylight table's white).</summary>
        public readonly double[] Matrix = new double[9];

        /// <summary>How far (in y) the sky's chromaticity may lie off the daylight locus (Hosek-Wilkie's fit only).</summary>
        public const double LocusBand = 0.004;

        /// <summary>Linear sRGB (D65: the model's RGB) -> XYZ, row by row (IEC 61966-2-1).</summary>
        public static readonly double[] SrgbToXyz =
        {
            0.4124, 0.3576, 0.1805,
            0.2126, 0.7152, 0.0722,
            0.0193, 0.1192, 0.9505,
        };

        /// <summary>The CIE standard sky's gradation (a, b) and indicatrix (c, d, e).</summary>
        public double CieA, CieB, CieC, CieD, CieE;

        public double Turbidity;
        public double Albedo;
        public double SunElevation;

        /// <summary>Game units per unit of the CIE's relative luminance.</summary>
        public double Scale;

        /// <summary>One atmosphere's tables in place of Hosek-Wilkie and the CIE clear sky (step 11c); null for those.</summary>
        public AtmosphereSky Atmosphere;

        /// <summary>Game units per unit of the tables' XYZ: pi x LightFrame.ReferenceSun over the model's own 60-degree sun, white-balanced.</summary>
        public double AtmosphereScale;

        /// <summary>The camera's height above the ground the atmosphere's sky is seen from (km).</summary>
        public double AltitudeKm;

        /// <summary>Below this the real sky has faded into the game's twilight (degrees), "Sky at sunrise and sunset" on.</summary>
        public const double TwilightEnd = -3.0;

        /// <summary>
        /// The real sky's opacity over the game's by the sun's height: with <paramref name="atSunset"/>
        /// full from the horizon up and into the game's twilight by <see cref="TwilightEnd"/> -- its
        /// brightness keeps following the daylight model's twilight there (Build's sky light below 0.5
        /// degrees: x 10^(0.38 (h - 0.5))), the shape that of a sun at 0.5 degrees, its glow round the
        /// sun as it sinks; the darker night is the game's sky as before. Without: full from 6 degrees
        /// up only, none at the horizon (the game's yellow dome showed through from 6 down to 0).
        /// A smoothstep either way.
        /// </summary>
        public static double Opacity(double elevationDeg, bool atSunset)
        {
            double t = atSunset ? (elevationDeg - TwilightEnd) / -TwilightEnd : elevationDeg / 6.0;
            return Smooth(t);
        }

        /// <summary>
        /// One atmosphere's twilight (step 11c, stage 2): its tables hold the sun down to 12 degrees
        /// below the horizon (Bruneton's mu_s_min, cos 102 degrees), where the game's own sky is night
        /// (its DayTime 0 from -11.4 degrees, the IL's uMuS); the physical sky fades out over the last
        /// three degrees, by when it is ~1e-4 of the sky at sunset.
        /// </summary>
        public const double AtmosphereNight = -12.0, AtmosphereFadeFrom = -9.0;

        /// <summary>
        /// The game's sky under one atmosphere's twilight: hidden down to <see cref="GameNightFrom"/>,
        /// shown whole by <see cref="GameNightFull"/> (its moon, its stars, its night colours: what is
        /// left of it once its day dome is off, <see cref="GameDome"/>).
        /// </summary>
        public const double GameNightFrom = -1.0, GameNightFull = -4.0;

        /// <summary>
        /// How much of the real sky is drawn (its light x this, added over what is left of the game's):
        /// with one atmosphere's twilight (<paramref name="twilight"/>: the tables ready and "Sky at
        /// sunrise and sunset" on) all of it down to <see cref="AtmosphereFadeFrom"/>, none by
        /// <see cref="AtmosphereNight"/>; else <see cref="Opacity"/>, as before.
        /// </summary>
        public static double Weight(double elevationDeg, bool atSunset, bool twilight)
        {
            return twilight && atSunset
                ? Smooth((elevationDeg - AtmosphereNight) / (AtmosphereFadeFrom - AtmosphereNight))
                : Opacity(elevationDeg, atSunset);
        }

        /// <summary>
        /// How much of the game's sky the real one hides: with one atmosphere's twilight all of it from
        /// <see cref="GameNightFrom"/> up, none from <see cref="GameNightFull"/> down (the game's night
        /// shows through the twilight, its day dome off); else <see cref="Opacity"/>, as before.
        /// </summary>
        public static double Cover(double elevationDeg, bool atSunset, bool twilight)
        {
            return twilight && atSunset
                ? Smooth((elevationDeg - GameNightFull) / (GameNightFrom - GameNightFull))
                : Opacity(elevationDeg, atSunset);
        }

        /// <summary>
        /// The game's own day dome (its sky shader's in-scatter, _SkyMultiplier.y) under one
        /// atmosphere's twilight: whole from half a degree above <see cref="GameNightFrom"/>, off by
        /// it, so while any of it is left the real sky hides it all (<see cref="Cover"/>) -- the
        /// twilight is the physical one, the game's night its own. 1 otherwise.
        /// </summary>
        public static double GameDome(double elevationDeg, bool atSunset, bool twilight)
        {
            return twilight && atSunset ? Smooth((elevationDeg - GameNightFrom) / 0.5) : 1.0;
        }

        /// <summary>
        /// The twilight sky's brightness over the physical one ("Its brightness at twilight"): the
        /// slider's from 3 degrees below the horizon down, eased in from the horizon (1 by day).
        /// </summary>
        public static double TwilightLift(double elevationDeg, double lift)
        {
            return 1.0 + (Math.Max(0.0, lift) - 1.0) * Smooth(-elevationDeg / 3.0);
        }

        private static double Smooth(double t)
        {
            t = Math.Max(0.0, Math.Min(1.0, t));
            return t * t * (3.0 - 2.0 * t);
        }

        // Tying it to the visibility (1) was tried on 2026-11-14: it moved the shade +18% at 60 deg, unguarded by the bench.
        /// <summary>
        /// The haze in the sky as a share of the visibility's own aerosol: none -- the clear sky at turbidity
        /// 1.7 whatever the visibility (the Sky tab's former 'Haze in the sky' row at its default 0%).
        /// </summary>
        public const double SkyHaze = 0.0;

        /// <summary>
        /// Turbidity from the visibility, through Angstrom's beta (the daylight table's, Iqbal 1983)
        /// and Preetham's relation beta = 0.04608 T - 0.04586 (their appendix; the same turbidity
        /// Hosek-Wilkie take), held to 1.7..10.
        /// </summary>
        public static double TurbidityFor(double visibilityKm, double haze)
        {
            double beta = Spectral.AngstromBeta(Math.Max(5.0, Math.Min(200.0, visibilityKm)));
            double t = (beta + 0.04586) / 0.04608;
            t = 1.7 + (t - 1.7) * Math.Max(0.0, haze);
            return Math.Max(1.7, Math.Min(10.0, t));
        }

        /// <param name="sunElevationDeg">The sun's height; below 0.5 degrees the model is held at 0.5.</param>
        /// <param name="turbidity">1.7..10 (<see cref="TurbidityFor"/>).</param>
        /// <param name="albedo">The ground's (0..1): a brighter ground lifts the sky near the horizon.</param>
        /// <param name="whiteXyz">The camera's white (the daylight table's: the global light at 60 degrees).</param>
        /// <param name="skyLightUp">The clear sky's light on level ground (the table's sky, game units) the sky must shed.</param>
        public static RealSky Build(double sunElevationDeg, double turbidity, double albedo, double[] whiteXyz, double skyLightUp)
        {
            var s = new RealSky();
            double h = Math.Max(0.5, Math.Min(90.0, sunElevationDeg));
            double T = Math.Max(1.0, Math.Min(10.0, turbidity));
            double a = Math.Max(0.0, Math.Min(1.0, albedo));
            s.Turbidity = T;
            s.Albedo = a;
            s.SunElevation = h;

            double elevation = h * Math.PI / 180.0;
            double[][] sets = { HosekSkyData.RGB1, HosekSkyData.RGB2, HosekSkyData.RGB3 };
            double[][] radiances = { HosekSkyData.RGBRad1, HosekSkyData.RGBRad2, HosekSkyData.RGBRad3 };
            for (int ch = 0; ch < 3; ch++)
            {
                Cook(sets[ch], T, a, elevation, s.Config, ch * 9);
                s.Radiance[ch] = CookRadiance(radiances[ch], T, a, elevation);
            }

            // The model's RGB is linear sRGB (D65): to XYZ (SrgbToXyz), onto the daylight locus, then
            // the daylight table's white balance.
            Spectral.WhiteBalanceMatrix(whiteXyz, s.Matrix);

            CieCoefficients(T, out s.CieA, out s.CieB, out s.CieC, out s.CieD, out s.CieE);

            // The sky's light on level ground, in the CIE's relative units: its luminance x cos(theta)
            // over the hemisphere / pi (so a uniform sky of luminance L gives L).
            double[] sun = s.SunDirection;
            double sum = 0.0;
            const int Rings = 24, Segments = 48;
            for (int i = 0; i < Rings; i++)
            {
                double theta = (i + 0.5) / Rings * Math.PI * 0.5;
                double ring = Math.Sin(theta) * Math.Cos(theta) * (Math.PI * 0.5 / Rings) * (2.0 * Math.PI / Segments);
                for (int j = 0; j < Segments; j++)
                {
                    double phi = (j + 0.5) / Segments * 2.0 * Math.PI;
                    double[] dir = { Math.Sin(theta) * Math.Cos(phi), Math.Cos(theta), Math.Sin(theta) * Math.Sin(phi) };
                    sum += s.Luminance(dir, sun) * ring;
                }
            }

            double irradianceOverPi = sum / Math.PI;
            s.Scale = irradianceOverPi > 1e-9 ? skyLightUp / irradianceOverPi : 0.0;
            return s;
        }

        /// <summary>
        /// The sky from one atmosphere's tables (step 11c): Bruneton's radiance in every direction,
        /// from the sun at any height down to 12 degrees below the horizon, white-balanced as the
        /// daylight table's and on its scale through the model's own sun: a sky of radiance L sheds
        /// pi L on the level, the table's unit is the 60-degree sun -- so the sky keeps the model's
        /// own ratio to its sun (the daylight table's sky light is not imposed: Bruneton's is
        /// x1.17-1.23 of it by day, the bench 2026-10-25).
        /// </summary>
        public static RealSky FromAtmosphere(AtmosphereSky atmosphere, double sunElevationDeg, double[] whiteXyz, double altitudeKm)
        {
            var s = new RealSky();
            s.Atmosphere = atmosphere;
            s.SunElevation = sunElevationDeg;
            s.AltitudeKm = Math.Max(0.0, altitudeKm);
            s.Albedo = atmosphere.Model.GroundAlbedo;
            s.Turbidity = TurbidityFor(atmosphere.Model.VisibilityKm, atmosphere.Model.Haze);
            Spectral.WhiteBalanceMatrix(whiteXyz, s.Matrix);
            CieCoefficients(s.Turbidity, out s.CieA, out s.CieB, out s.CieC, out s.CieD, out s.CieE);
            double luminance = s.Balance(atmosphere.ReferenceSun).Luminance;
            s.AtmosphereScale = luminance > 1e-12 ? Math.PI * LightFrame.ReferenceSun / luminance : 0.0;
            return s;
        }

        private Rgb Balance(double[] xyz)
        {
            return new Rgb(
                Matrix[0] * xyz[0] + Matrix[1] * xyz[1] + Matrix[2] * xyz[2],
                Matrix[3] * xyz[0] + Matrix[4] * xyz[1] + Matrix[5] * xyz[2],
                Matrix[6] * xyz[0] + Matrix[7] * xyz[1] + Matrix[8] * xyz[2]);
        }

        /// <summary>
        /// The atmosphere's sky looking along dir's azimuth at the height cosTheta: Bruneton's XYZ
        /// white-balanced as the daylight table's, in game units -- the model and nothing else
        /// (RLAtmoSky in RealSky.cginc).
        /// </summary>
        private Rgb AtmosphereColour(double[] dir, double[] sunDir, double cosTheta)
        {
            double c = Math.Max(0.0, Math.Min(1.0, cosTheta));
            double hx = dir[0], hz = dir[2];
            double span = Math.Sqrt(hx * hx + hz * hz);
            if (span > 1e-6)
            {
                hx /= span;
                hz /= span;
            }
            else
            {
                hx = 1.0;
                hz = 0.0;
            }

            double s = Math.Sqrt(1.0 - c * c);
            double[] xyz = Atmosphere.SkyRadiance(AltitudeKm, new[] { hx * s, c, hz * s }, sunDir);
            return Positive(Balance(xyz)) * AtmosphereScale;
        }

        private static Rgb Positive(Rgb c)
        {
            return new Rgb(Math.Max(0.0, c.R), Math.Max(0.0, c.G), Math.Max(0.0, c.B));
        }

        /// <summary>The sun's direction for this model: in the x-y plane (azimuth 0).</summary>
        public double[] SunDirection
        {
            get
            {
                double e = SunElevation * Math.PI / 180.0;
                return new[] { Math.Cos(e), Math.Sin(e), 0.0 };
            }
        }

        /// <summary>The CIE standard sky's relative luminance in a direction (unit vector, y up).</summary>
        public double Luminance(double[] dir, double[] sunDir)
        {
            double cosTheta, gamma;
            Angles(dir, sunDir, out cosTheta, out gamma);
            return Cie(cosTheta, gamma);
        }

        /// <summary>The sky's colour in a direction, linear RGB in game units: the model's own, as the shader draws it.</summary>
        public Rgb Colour(double[] dir, double[] sunDir)
        {
            return ColourAt(dir, sunDir, Math.Max(0.0, dir[1]));
        }

        /// <summary>
        /// The sky's colour as <see cref="Colour"/> but at this height (cos theta, the sine of the
        /// elevation) in place of the direction's own, the sun's angle still the direction's: below
        /// the horizon (Horizon.cs), the sky carried on downward (RLSkyColourAt in RealSky.cginc).
        /// One atmosphere: Bruneton's sky white-balanced (2026-11-14: no look on it any more -- the
        /// sky is the model's, "objectively realistic"). The fitted sky: Hosek-Wilkie's colour held
        /// within <see cref="LocusBand"/> of the daylight locus at the CIE clear sky's brightness,
        /// brought onto the screen's colours (<see cref="Saturate"/> at 1).
        /// </summary>
        public Rgb ColourAt(double[] dir, double[] sunDir, double cosTheta)
        {
            double unused, gamma;
            Angles(dir, sunDir, out unused, out gamma);
            cosTheta = Math.Max(0.0, Math.Min(1.0, cosTheta));
            if (Atmosphere != null)
                return AtmosphereColour(dir, sunDir, cosTheta);

            double r = Hosek(0, cosTheta, gamma) * Radiance[0];
            double g = Hosek(1, cosTheta, gamma) * Radiance[1];
            double b = Hosek(2, cosTheta, gamma) * Radiance[2];
            double bigX = SrgbToXyz[0] * r + SrgbToXyz[1] * g + SrgbToXyz[2] * b;
            double bigY = SrgbToXyz[3] * r + SrgbToXyz[4] * g + SrgbToXyz[5] * b;
            double bigZ = SrgbToXyz[6] * r + SrgbToXyz[7] * g + SrgbToXyz[8] * b;
            double sum = bigX + bigY + bigZ;
            if (sum <= 1e-12 || bigY <= 1e-12)
                return Rgb.Zero;

            double cx = bigX / sum, cy = bigY / sum;
            cy = OnLocus(cx, cy);
            bigX = cx / cy * bigY;
            bigZ = (1.0 - cx - cy) / cy * bigY;
            var c = new Rgb(
                Matrix[0] * bigX + Matrix[1] * bigY + Matrix[2] * bigZ,
                Matrix[3] * bigX + Matrix[4] * bigY + Matrix[5] * bigZ,
                Matrix[6] * bigX + Matrix[7] * bigY + Matrix[8] * bigZ);

            double y = c.Luminance;
            if (y <= 1e-12)
                return Rgb.Zero;

            c = c * (Cie(cosTheta, gamma) * Scale / y);
            return Saturate(c, 1.0);
        }

        /// <summary>A chromaticity's y held within <see cref="LocusBand"/> of the CIE daylight locus at its x.</summary>
        public static double OnLocus(double x, double y)
        {
            double locus = -3.0 * x * x + 2.87 * x - 0.275;
            return locus + Math.Max(-LocusBand, Math.Min(LocusBand, y - locus));
        }

        /// <summary>
        /// Saturation round the luminance that keeps the hue (a straight line from the grey of the same
        /// luminance) and never leaves the screen's colours: past 3/4 of the way to the first channel
        /// reaching zero it eases in, and it never gets there. A colour already outside is brought in.
        /// The shader's RLSaturate is the same (Light and Shade's picture uses it; the fitted sky at 1).
        /// </summary>
        public static Rgb Saturate(Rgb c, double saturation)
        {
            double l = c.Luminance;
            double limit = double.MaxValue;
            if (c.R < l) limit = Math.Min(limit, l / (l - c.R));
            if (c.G < l) limit = Math.Min(limit, l / (l - c.G));
            if (c.B < l) limit = Math.Min(limit, l / (l - c.B));

            double k = Math.Max(0.0, saturation);
            if (limit <= 1.0)
            {
                k = Math.Min(k, limit);
            }
            else if (limit < double.MaxValue)
            {
                double knee = 1.0 + 0.75 * (limit - 1.0);
                if (k > knee)
                {
                    double room = limit - knee;
                    k = knee + room * (1.0 - Math.Exp(-(k - knee) / room));
                }
            }

            return new Rgb(
                Math.Max(0.0, l + (c.R - l) * k),
                Math.Max(0.0, l + (c.G - l) * k),
                Math.Max(0.0, l + (c.B - l) * k));
        }

        /// <summary>
        /// The shader's uniforms (RealSky.cginc), the sky's brightness on the scale. Set as globals by
        /// SkyOverlay.SetGlobals and written by the shader tests, from this one list.
        /// </summary>
        public List<Uniform> Uniforms(double brightness)
        {
            var list = new List<Uniform>();
            string[] names = { "_RLSkyA", "_RLSkyB", "_RLSkyC", "_RLSkyD", "_RLSkyE", "_RLSkyF", "_RLSkyG", "_RLSkyI", "_RLSkyH" };
            for (int i = 0; i < 9; i++)
                list.Add(new Uniform { Name = names[i], X = Config[i], Y = Config[9 + i], Z = Config[18 + i] });

            list.Add(new Uniform { Name = "_RLSkyRad", X = Radiance[0], Y = Radiance[1], Z = Radiance[2], W = LocusBand });
            list.Add(new Uniform { Name = "_RLRow0", X = Matrix[0], Y = Matrix[1], Z = Matrix[2] });
            list.Add(new Uniform { Name = "_RLRow1", X = Matrix[3], Y = Matrix[4], Z = Matrix[5] });
            list.Add(new Uniform { Name = "_RLRow2", X = Matrix[6], Y = Matrix[7], Z = Matrix[8] });
            list.Add(new Uniform { Name = "_RLCie", X = CieA, Y = CieB, Z = CieC, W = CieD });
            list.Add(new Uniform { Name = "_RLCie2", X = CieE, Y = Math.Exp(CieD * Math.PI * 0.5), Z = Scale * brightness });
            list.Add(new Uniform { Name = "_RLAtmo", X = Atmosphere != null ? 1.0 : 0.0, Y = AtmosphereScale * brightness, Z = AltitudeKm });
            return list;
        }

        /// <summary>The shader's angle inputs: cos(view zenith), 0 at and below the horizon; the angle to the sun.</summary>
        public static void Angles(double[] dir, double[] sun, out double cosTheta, out double gamma)
        {
            cosTheta = Math.Max(0.0, dir[1]);
            double d = dir[0] * sun[0] + dir[1] * sun[1] + dir[2] * sun[2];
            gamma = Math.Acos(Math.Max(-1.0, Math.Min(1.0, d)));
        }

        /// <summary>
        /// The CIE standard clear sky for this turbidity: type 12 (low turbidity) up to T 2.5, type 13
        /// (polluted) from T 4.5, the indicatrix interpolated between (the gradation is the same for both).
        /// </summary>
        public static void CieCoefficients(double turbidity, out double a, out double b, out double c, out double d, out double e)
        {
            double t = Math.Max(0.0, Math.Min(1.0, (turbidity - 2.5) / 2.0));
            a = -1.0;
            b = -0.32;
            c = 10.0 + 6.0 * t;
            d = -3.0;
            e = 0.45 - 0.15 * t;
        }

        /// <summary>The CIE standard sky: gradation (1 + a e^(b / cos Z)) x indicatrix (1 + c (e^(d chi) - e^(d pi/2)) + e cos^2 chi).</summary>
        public static double CieLuminance(double a, double b, double c, double d, double e, double cosTheta, double gamma)
        {
            double cg = Math.Cos(gamma);
            double gradation = 1.0 + a * Math.Exp(b / Math.Max(0.01, cosTheta));
            double indicatrix = 1.0 + c * (Math.Exp(d * gamma) - Math.Exp(d * Math.PI * 0.5)) + e * cg * cg;
            return Math.Max(0.0, gradation * indicatrix);
        }

        private double Cie(double cosTheta, double gamma)
        {
            return CieLuminance(CieA, CieB, CieC, CieD, CieE, cosTheta, gamma);
        }

        /// <summary>Hosek-Wilkie's F(theta, gamma) for one channel (ArHosekSkyModel_GetRadianceInternal), without the radiance.</summary>
        private double Hosek(int ch, double cosTheta, double gamma)
        {
            int o = ch * 9;
            double cg = Math.Cos(gamma);
            double h = Config[o + 8];
            double mie = (1.0 + cg * cg) / Math.Pow(1.0 + h * h - 2.0 * h * cg, 1.5);
            double value = (1.0 + Config[o] * Math.Exp(Config[o + 1] / (cosTheta + 0.01))) *
                           (Config[o + 2] + Config[o + 3] * Math.Exp(Config[o + 4] * gamma) + Config[o + 5] * cg * cg +
                            Config[o + 6] * mie + Config[o + 7] * Math.Sqrt(cosTheta));
            return Math.Max(0.0, value);
        }

        /// <summary>ArHosekSkyModel_CookConfiguration: the nine coefficients for this turbidity, albedo and sun.</summary>
        private static void Cook(double[] data, double turbidity, double albedo, double elevation, double[] config, int offset)
        {
            int whole = Math.Min(10, (int)turbidity);
            double rest = turbidity - whole;
            double s = Math.Pow(elevation / (Math.PI / 2.0), 1.0 / 3.0);

            for (int i = 0; i < 9; i++)
                config[offset + i] = 0.0;

            AddConfig(data, 9 * 6 * (whole - 1), (1.0 - albedo) * (1.0 - rest), s, config, offset);
            AddConfig(data, 9 * 6 * 10 + 9 * 6 * (whole - 1), albedo * (1.0 - rest), s, config, offset);
            if (whole < 10)
            {
                AddConfig(data, 9 * 6 * whole, (1.0 - albedo) * rest, s, config, offset);
                AddConfig(data, 9 * 6 * 10 + 9 * 6 * whole, albedo * rest, s, config, offset);
            }
        }

        private static void AddConfig(double[] data, int at, double weight, double s, double[] config, int offset)
        {
            if (weight == 0.0)
                return;

            for (int i = 0; i < 9; i++)
            {
                double v = 0.0;
                for (int k = 0; k < 6; k++)
                    v += Bezier(s, k) * data[at + i + 9 * k];
                config[offset + i] += weight * v;
            }
        }

        /// <summary>ArHosekSkyModel_CookRadianceConfiguration.</summary>
        private static double CookRadiance(double[] data, double turbidity, double albedo, double elevation)
        {
            int whole = Math.Min(10, (int)turbidity);
            double rest = turbidity - whole;
            double s = Math.Pow(elevation / (Math.PI / 2.0), 1.0 / 3.0);

            double r = (1.0 - albedo) * (1.0 - rest) * RadianceAt(data, 6 * (whole - 1), s) +
                       albedo * (1.0 - rest) * RadianceAt(data, 6 * 10 + 6 * (whole - 1), s);
            if (whole < 10)
            {
                r += (1.0 - albedo) * rest * RadianceAt(data, 6 * whole, s) +
                     albedo * rest * RadianceAt(data, 6 * 10 + 6 * whole, s);
            }

            return r;
        }

        private static double RadianceAt(double[] data, int at, double s)
        {
            double v = 0.0;
            for (int k = 0; k < 6; k++)
                v += Bezier(s, k) * data[at + k];
            return v;
        }

        /// <summary>The quintic Bernstein weights the model's data is a curve of.</summary>
        private static double Bezier(double s, int k)
        {
            double[] binomial = { 1.0, 5.0, 10.0, 10.0, 5.0, 1.0 };
            return binomial[k] * Math.Pow(1.0 - s, 5 - k) * Math.Pow(s, k);
        }
    }
}
