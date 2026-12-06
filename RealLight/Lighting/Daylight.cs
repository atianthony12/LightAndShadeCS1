using System;

namespace RealLight.Lighting
{
    /// <summary>A linear RGB triple (linear sRGB primaries, D65 white), in double precision.</summary>
    public struct Rgb
    {
        public double R, G, B;

        public Rgb(double r, double g, double b)
        {
            R = r;
            G = g;
            B = b;
        }

        public static readonly Rgb Zero = new Rgb(0, 0, 0);

        /// <summary>Rec. 709 / sRGB luminance.</summary>
        public double Luminance
        {
            get { return 0.2126 * R + 0.7152 * G + 0.0722 * B; }
        }

        public double Max
        {
            get { return Math.Max(R, Math.Max(G, B)); }
        }

        public static Rgb operator *(Rgb a, double k)
        {
            return new Rgb(a.R * k, a.G * k, a.B * k);
        }

        public static Rgb operator *(double k, Rgb a)
        {
            return new Rgb(a.R * k, a.G * k, a.B * k);
        }

        public static Rgb operator +(Rgb a, Rgb b)
        {
            return new Rgb(a.R + b.R, a.G + b.G, a.B + b.B);
        }

        /// <summary>Channel by channel.</summary>
        public Rgb Times(Rgb k)
        {
            return new Rgb(R * k.R, G * k.G, B * k.B);
        }

        public static Rgb Lerp(Rgb a, Rgb b, double t)
        {
            return new Rgb(a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t);
        }

        /// <summary>The same colour with luminance 1 (black stays black).</summary>
        public Rgb Chroma
        {
            get
            {
                double y = Luminance;
                return y > 1e-9 ? this * (1.0 / y) : Zero;
            }
        }

        public override string ToString()
        {
            return R.ToString("F3") + " " + G.ToString("F3") + " " + B.ToString("F3");
        }
    }

    /// <summary>
    /// Clear-sky daylight by the sun's height: the direct sun and the sky's light on the ground,
    /// as linear RGB a camera white-balanced to 6500 K (D65: UE5's default) would record, in units where the sun at
    /// <see cref="ReferenceElevation"/> has a luminance of 1 (on a surface facing it). Pure: no
    /// game and no engine, so tools/test-light.ps1 checks it against the built DLL.
    /// </summary>
    /// <remarks>
    /// Sources:
    /// - The spectral clear-sky model of Bird & Riordan, "Simple Solar Spectral Model for Direct and
    ///   Diffuse Irradiance on Horizontal and Tilted Planes at the Earth's Surface for Cloudless
    ///   Atmospheres", J. Climate Appl. Meteor. 25 (1986) -- SPCTRAL2: Rayleigh, aerosol and ozone
    ///   transmittance, the diffuse sky from Rayleigh and aerosol scattering, the ground's
    ///   multiple reflection, the 0.45 um blue correction.
    /// - Air mass: Kasten & Young, "Revised optical air mass tables and approximation formula",
    ///   Applied Optics 28 (1989).
    /// - Aerosol: Angstrom's law (alpha 1.3), its turbidity from the visibility as in Iqbal, "An
    ///   Introduction to Solar Radiation" (1983).
    /// - The sun above the air: a 5778 K black body (Planck). Ozone: the Chappuis band as a
    ///   Gaussian (0.12 /cm at 602 nm, 0.3 atm-cm).
    /// - Colour: the CIE 1931 observer by the multi-lobe fit of Wyman, Sloan & Shirley, "Simple
    ///   Analytic Approximations to the CIE XYZ Color Matching Functions", JCGT 2(2) (2013); XYZ to
    ///   linear sRGB (IEC 61966-2-1); white balance by the Bradford transform (Lam 1985).
    /// - Twilight (sun below the horizon): the sky's light falls about 10x every 2.6 degrees, the
    ///   civil-twilight illuminance curve, and turns blue (ozone's Chappuis absorption over the long
    ///   path).
    /// </remarks>
    public sealed class DaylightTable
    {
        /// <summary>The sun height whose light is "1" (and whose global light's luminance the white is given).</summary>
        public const double ReferenceElevation = 60.0;

        public const double LowestElevation = -12.0;
        private const double Step = 0.5;

        public readonly double VisibilityKm;
        public readonly double Albedo;

        /// <summary>The camera's white: D65 at the global light's luminance (sun + sky on level ground at the reference height), XYZ.</summary>
        public readonly double[] WhiteXyz;

        private readonly Rgb[] _sun;
        private readonly Rgb[] _sky;

        /// <summary>The atmosphere the sky's light comes from (<see cref="WithAtmosphere"/>), else null: SPCTRAL2's.</summary>
        public readonly AtmosphereSky Atmosphere;

        /// <summary>The spectral table the sun came from: this one, or the one <see cref="WithAtmosphere"/> took it from.</summary>
        public readonly DaylightTable Base;

        // The atmosphere's sky by direction (SkyLobes) at every height of the table.
        private readonly Rgb[] _toward, _along, _tilt;

        private DaylightTable(double visibilityKm, double albedo, double[] white, Rgb[] sun, Rgb[] sky, AtmosphereSky atmosphere, DaylightTable spectral,
                              Rgb[] toward, Rgb[] along, Rgb[] tilt)
        {
            VisibilityKm = visibilityKm;
            Albedo = albedo;
            WhiteXyz = white;
            _sun = sun;
            _sky = sky;
            Atmosphere = atmosphere;
            Base = spectral ?? this;
            _toward = toward;
            _along = along;
            _tilt = tilt;
        }

        /// <summary>
        /// The table with the SKY'S LIGHT from one atmosphere (step 11c, stage 3), the sun as
        /// <paramref name="spectral"/> has it (SunCurve, the follow scale and the bench keep theirs):
        /// at every height of the table, its twilight to -12 degrees included, the sky AS IT IS DRAWN
        /// (Bruneton's radiance from the scattering tables, over the hemisphere: AtmosphereSky.
        /// SkyMoments) on the level and by direction, white-balanced with the same white and in the same
        /// unit through the atmosphere's own sun -- its 60-degree sun is 1, so the sky keeps the model's
        /// ratio to its sun, as RealSky.FromAtmosphere's sky does: the sky drawn and the shade it sheds
        /// are one. (Not Bruneton's irradiance table: within 3% of the drawn sky by day, but 10-45% over
        /// it from -2 to -8 degrees -- its precompute's coarse hemisphere; test-atmosphere prints both.)
        /// ~50 ms for the 205 heights.
        /// </summary>
        public static DaylightTable WithAtmosphere(DaylightTable spectral, AtmosphereSky atmosphere)
        {
            spectral = spectral.Base;
            double[] white = spectral.WhiteXyz;
            double[] reference = atmosphere.ReferenceSun;
            double scale = 1.0 / Spectral.Balanced(reference[0], reference[1], reference[2], white).Luminance;
            var matrix = new double[9];
            Spectral.WhiteBalanceMatrix(white, matrix);
            int count = spectral._sky.Length;
            var sky = new Rgb[count];
            var toward = new Rgb[count];
            var along = new Rgb[count];
            var tilt = new Rgb[count];
            for (int i = 0; i < count; i++)
            {
                double h = LowestElevation + i * Step;
                double[] level, u1, uy, uv;
                atmosphere.SkyMoments(h, LobeRings, out level, out u1, out uy, out uv);
                sky[i] = Spectral.Balanced(level[0], level[1], level[2], white) * scale;
                Rgb l = Balance(matrix, level);
                toward[i] = Ratio(Balance(matrix, u1), l, 0.5);
                along[i] = Ratio(Balance(matrix, uv), l, 15.0 / 64.0);
                tilt[i] = Ratio(Balance(matrix, uy), l, 15.0 / 16.0);
            }

            return new DaylightTable(spectral.VisibilityKm, spectral.Albedo, white, spectral._sun, sky, atmosphere, spectral, toward, along, tilt);
        }

        /// <summary>
        /// The atmosphere's sky by direction over its light on level ground, per channel: what
        /// AmbientProbe.SkyLobes gives from the CIE clear sky (the same projection, the aureole left
        /// out the same way: AtmosphereSky.SkyMoments), at any height of the table -- the twilight's
        /// too. Only on a table <see cref="WithAtmosphere"/> (else zero).
        /// </summary>
        public void SkyLobes(double sunElevationDeg, out Rgb toward, out Rgb along, out Rgb tilt)
        {
            toward = along = tilt = Rgb.Zero;
            if (_toward == null)
                return;

            double x = (Math.Max(LowestElevation, Math.Min(90.0, sunElevationDeg)) - LowestElevation) / Step;
            int i = Math.Min((int)x, _toward.Length - 2);
            double t = x - i;
            toward = Rgb.Lerp(_toward[i], _toward[i + 1], t);
            along = Rgb.Lerp(_along[i], _along[i + 1], t);
            tilt = Rgb.Lerp(_tilt[i], _tilt[i + 1], t);
        }

        /// <summary>The rings in height the atmosphere's sky is integrated over (twice as many round: 648 directions; within 0.2% of 144 rings).</summary>
        public const int LobeRings = 18;

        private static Rgb Balance(double[] m, double[] xyz)
        {
            return new Rgb(
                m[0] * xyz[0] + m[1] * xyz[1] + m[2] * xyz[2],
                m[3] * xyz[0] + m[4] * xyz[1] + m[5] * xyz[2],
                m[6] * xyz[0] + m[7] * xyz[1] + m[8] * xyz[2]);
        }

        private static Rgb Ratio(Rgb moment, Rgb level, double k)
        {
            return new Rgb(level.R > 1e-30 ? k * moment.R / level.R : 0.0, level.G > 1e-30 ? k * moment.G / level.G : 0.0,
                           level.B > 1e-30 ? k * moment.B / level.B : 0.0);
        }

        /// <summary>
        /// The table for this air and ground, every half degree from the end of nautical twilight to
        /// the zenith. A few milliseconds: built again only when the visibility or the ground changes.
        /// </summary>
        public static DaylightTable Build(double visibilityKm, double albedo)
        {
            visibilityKm = Math.Max(5.0, Math.Min(200.0, visibilityKm));
            albedo = Math.Max(0.0, Math.Min(0.9, albedo));

            double[] reference = Spectral.Sky(ReferenceElevation, visibilityKm, albedo);
            double sinRef = Math.Sin(ReferenceElevation * Math.PI / 180.0);

            // The camera's white: D65 (6500 K), UE5's default white balance and the sRGB white, at
            // the global light's brightness (sun + sky on level ground at the reference height; only
            // its luminance is used). Until 2026-10-02 the white WAS that global light (5590 K at
            // 60 km): sunlit surfaces came out neutral and everything else blue ("it's a sunny day
            // yet it's too blueish"). Against 6500 K the sun (5000-5800 K through the air) shows
            // warm, overcast light (6500-7000 K) neutral, the shade a little cool.
            double globalY = reference[1] * sinRef + reference[4];
            double[] white = { 0.95047 * globalY, globalY, 1.08883 * globalY };
            double scale = 1.0 / Spectral.Balanced(reference[0], reference[1], reference[2], white).Luminance;

            int count = (int)Math.Round((90.0 - LowestElevation) / Step) + 1;
            var sun = new Rgb[count];
            var sky = new Rgb[count];

            // The first height with a sun in the table: below it, twilight from its sky.
            const double TwilightTop = 0.5;
            double[] top = Spectral.Sky(TwilightTop, visibilityKm, albedo);
            Rgb topSky = Spectral.Balanced(top[3], top[4], top[5], white) * scale;

            for (int i = 0; i < count; i++)
            {
                double h = LowestElevation + i * Step;
                if (h >= TwilightTop)
                {
                    double[] s = Spectral.Sky(h, visibilityKm, albedo);
                    sun[i] = Spectral.Balanced(s[0], s[1], s[2], white) * scale;
                    sky[i] = Spectral.Balanced(s[3], s[4], s[5], white) * scale;
                }
                else
                {
                    sun[i] = Rgb.Zero;
                    sky[i] = Twilight(topSky, h - TwilightTop);
                }
            }

            return new DaylightTable(visibilityKm, albedo, white, sun, sky, null, null, null, null, null);
        }

        /// <summary>The sky's light below the table's lowest sun: dimmer and bluer by the degree.</summary>
        private static Rgb Twilight(Rgb top, double degreesBelow)
        {
            double level = Math.Pow(10.0, 0.38 * degreesBelow);
            double blue = Math.Max(0.0, Math.Min(1.0, -degreesBelow / 6.0));
            Rgb deep = new Rgb(0.42, 0.56, 1.0).Chroma * top.Luminance;
            return Rgb.Lerp(top, deep, blue) * level;
        }

        /// <summary>
        /// The direct sun (on a surface facing it) and the sky's light on level ground (the diffuse
        /// horizontal light, the ground's reflection of it included), at this sun height.
        /// </summary>
        public void Sample(double elevationDeg, out Rgb sun, out Rgb sky)
        {
            double x = (elevationDeg - LowestElevation) / Step;
            if (x <= 0)
            {
                // Below the table: night. What is left of the twilight keeps falling.
                sun = Rgb.Zero;
                sky = _sky[0] * Math.Pow(10.0, 0.38 * Math.Max(-20.0, elevationDeg - LowestElevation));
                return;
            }

            int i = (int)x;
            if (i >= _sun.Length - 1)
            {
                sun = _sun[_sun.Length - 1];
                sky = _sky[_sky.Length - 1];
                return;
            }

            double t = x - i;
            sun = Rgb.Lerp(_sun[i], _sun[i + 1], t);
            sky = Rgb.Lerp(_sky[i], _sky[i + 1], t);
        }

        /// <summary>The aerosol optical depth at 550 nm for a visibility (Angstrom with Iqbal's turbidity).</summary>
        public static double AerosolDepth550(double visibilityKm)
        {
            return Spectral.AngstromBeta(Math.Max(5.0, Math.Min(200.0, visibilityKm))) * Math.Pow(0.55, -Spectral.AngstromAlpha);
        }

        /// <summary>The correlated colour temperature of the direct sun at this height (McCamy 1992), for the log.</summary>
        public static double SunTemperature(double elevationDeg, double visibilityKm)
        {
            double[] s = Spectral.Sky(Math.Max(0.5, elevationDeg), visibilityKm, 0.15);
            return Spectral.Cct(s[0], s[1], s[2]);
        }
    }

    /// <summary>SPCTRAL2 and the colour maths behind <see cref="DaylightTable"/>.</summary>
    internal static class Spectral
    {
        public const double AngstromAlpha = 1.3;

        private static double Lobe(double l, double mu, double s1, double s2)
        {
            double t = (l - mu) / (l < mu ? s1 : s2);
            return Math.Exp(-0.5 * t * t);
        }

        private static double CieX(double l)
        {
            return 1.056 * Lobe(l, 599.8, 37.9, 31.0) + 0.362 * Lobe(l, 442.0, 16.0, 26.7) - 0.065 * Lobe(l, 501.1, 20.4, 26.2);
        }

        private static double CieY(double l)
        {
            return 0.821 * Lobe(l, 568.8, 46.9, 40.5) + 0.286 * Lobe(l, 530.9, 16.3, 31.1);
        }

        private static double CieZ(double l)
        {
            return 1.217 * Lobe(l, 437.0, 11.8, 36.0) + 0.681 * Lobe(l, 459.0, 26.0, 13.8);
        }

        private static double Planck(double nm, double kelvin)
        {
            double l = nm * 1e-9;
            return 1.0 / (Math.Pow(l, 5) * (Math.Exp(0.014388 / (l * kelvin)) - 1.0));
        }

        /// <summary>Kasten & Young 1989; the zenith angle held at 91.5 degrees.</summary>
        public static double AirMass(double elevationDeg)
        {
            double z = Math.Min(91.5, 90.0 - elevationDeg);
            return 1.0 / (Math.Cos(z * Math.PI / 180.0) + 0.50572 * Math.Pow(96.07995 - z, -1.6364));
        }

        /// <summary>Angstrom's turbidity from the visibility in km (Iqbal 1983, eq. 6.18.3), alpha 1.3.</summary>
        public static double AngstromBeta(double visibilityKm)
        {
            return Math.Pow(0.55, AngstromAlpha) * (3.912 / visibilityKm - 0.01162) * (0.02472 * (visibilityKm - 5.0) + 1.132);
        }

        /// <summary>The direct normal sun (XYZ, 0..2) and the diffuse light on level ground (XYZ, 3..5).</summary>
        public static double[] Sky(double elevationDeg, double visibilityKm, double albedo)
        {
            var result = new double[6];
            if (elevationDeg <= 0)
                return result;

            double m = AirMass(elevationDeg);
            double cz = Math.Sin(elevationDeg * Math.PI / 180.0);
            double beta = AngstromBeta(visibilityKm);

            // Bird & Riordan's aerosol forward-scattering fraction, asymmetry 0.65.
            double alg = Math.Log(1.0 - 0.65);
            double afs = alg * (1.459 + alg * (0.1595 + alg * 0.4129));
            double bfs = alg * (0.0783 + alg * (-0.3824 - alg * 0.5874));
            double fs = 1.0 - 0.5 * Math.Exp((afs + bfs * cz) * cz);
            double fsp = 1.0 - 0.5 * Math.Exp((afs + bfs / 1.8) / 1.8);

            for (double nm = 380; nm <= 780; nm += 5)
            {
                double l = nm / 1000.0;
                double h0 = Planck(nm, 5778.0);
                double tauR = 1.0 / (Math.Pow(l, 4) * (115.6406 - 1.335 / (l * l)));
                double tauA = beta * Math.Pow(l, -AngstromAlpha);
                double ozone = 0.12 * Math.Exp(-0.5 * Math.Pow((nm - 602.0) / 55.0, 2)) * 0.3;
                double omega = 0.945 * Math.Exp(-0.095 * Math.Pow(Math.Log(l / 0.4), 2));

                double tr = Math.Exp(-tauR * m), ta = Math.Exp(-tauA * m), to = Math.Exp(-ozone * m);
                double taa = Math.Exp(-(1 - omega) * tauA * m), tas = Math.Exp(-omega * tauA * m);

                double direct = h0 * tr * ta * to;
                double rayleigh = h0 * cz * to * taa * (1 - Math.Pow(tr, 0.95)) * 0.5;
                double aerosol = h0 * cz * to * taa * Math.Pow(tr, 1.5) * (1 - tas) * fs;

                double trp = Math.Exp(-tauR * 1.8), taap = Math.Exp(-(1 - omega) * tauA * 1.8);
                double tasp = Math.Exp(-omega * tauA * 1.8), top = Math.Exp(-ozone * 1.8);
                double rs = top * taap * (0.5 * (1 - trp) + (1 - fsp) * trp * (1 - tasp));
                double ground = (direct * cz + rayleigh + aerosol) * rs * albedo / (1 - rs * albedo);

                double blue = nm <= 450 ? Math.Pow(l + 0.55, 1.8) : 1.0;
                double diffuse = (rayleigh + aerosol + ground) * blue;

                double x = CieX(nm), y = CieY(nm), z = CieZ(nm);
                result[0] += direct * x; result[1] += direct * y; result[2] += direct * z;
                result[3] += diffuse * x; result[4] += diffuse * y; result[5] += diffuse * z;
            }

            return result;
        }

        /// <summary>XYZ white-balanced (Bradford) from <paramref name="white"/> to D65, then linear sRGB.</summary>
        public static Rgb Balanced(double x, double y, double z, double[] white)
        {
            double[] lms = Bradford(x, y, z);
            double[] lw = Bradford(white[0], white[1], white[2]);
            double[] ld = Bradford(0.95047, 1.0, 1.08883);
            for (int i = 0; i < 3; i++)
                lms[i] *= ld[i] / lw[i];

            double bx = 0.9869929 * lms[0] - 0.1470543 * lms[1] + 0.1599627 * lms[2];
            double by = 0.4323053 * lms[0] + 0.5183603 * lms[1] + 0.0492912 * lms[2];
            double bz = -0.0085287 * lms[0] + 0.0400428 * lms[1] + 0.9684867 * lms[2];

            // A sun on the horizon is redder than sRGB can hold: its blue comes out a hair below 0.
            return new Rgb(
                Math.Max(0.0, 3.2406 * bx - 1.5372 * by - 0.4986 * bz),
                Math.Max(0.0, -0.9689 * bx + 1.8758 * by + 0.0415 * bz),
                Math.Max(0.0, 0.0557 * bx - 0.2040 * by + 1.0570 * bz));
        }

        /// <summary>
        /// The 3 x 3 matrix (row by row) that does what <see cref="Balanced"/> does, without its
        /// clamp at 0: for the sky shader, which turns the sky model's XYZ into the same colours.
        /// </summary>
        public static void WhiteBalanceMatrix(double[] white, double[] m)
        {
            // The white at luminance 1 (the spectral sums are in the Planck function's own huge
            // units): the white then comes out as (1, 1, 1), and a colour keeps its luminance scale.
            double wy = white[1] > 0 ? white[1] : 1.0;
            for (int column = 0; column < 3; column++)
            {
                double[] unit = new double[3];
                unit[column] = 1.0;
                double[] lms = Bradford(unit[0], unit[1], unit[2]);
                double[] lw = Bradford(white[0] / wy, white[1] / wy, white[2] / wy);
                double[] ld = Bradford(0.95047, 1.0, 1.08883);
                for (int i = 0; i < 3; i++)
                    lms[i] *= ld[i] / lw[i];

                double bx = 0.9869929 * lms[0] - 0.1470543 * lms[1] + 0.1599627 * lms[2];
                double by = 0.4323053 * lms[0] + 0.5183603 * lms[1] + 0.0492912 * lms[2];
                double bz = -0.0085287 * lms[0] + 0.0400428 * lms[1] + 0.9684867 * lms[2];

                m[0 + column] = 3.2406 * bx - 1.5372 * by - 0.4986 * bz;
                m[3 + column] = -0.9689 * bx + 1.8758 * by + 0.0415 * bz;
                m[6 + column] = 0.0557 * bx - 0.2040 * by + 1.0570 * bz;
            }
        }

        private static double[] Bradford(double x, double y, double z)
        {
            return new[]
            {
                0.8951 * x + 0.2664 * y - 0.1614 * z,
                -0.7502 * x + 1.7135 * y + 0.0367 * z,
                0.0389 * x - 0.0685 * y + 1.0296 * z,
            };
        }

        /// <summary>McCamy's correlated colour temperature from XYZ.</summary>
        public static double Cct(double x, double y, double z)
        {
            double s = x + y + z;
            if (s <= 0)
                return 0;

            double n = (x / s - 0.3320) / (0.1858 - y / s);
            return 449 * n * n * n + 3525 * n * n + 6823.3 * n + 5520.33;
        }
    }
}
