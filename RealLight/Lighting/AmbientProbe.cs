using System;

namespace RealLight.Lighting
{
    /// <summary>
    /// The shade as an ambient probe by direction (RenderSettings.ambientProbe, Custom mode) in place
    /// of the trilight's three colours, which give every wall the same light whichever way it faces:
    /// LightFrame's Up/Side/Down as they are, plus what they average away round the compass
    /// (<see cref="LightFrame.ShadeToward"/>: the sky brighter round the sun, the sunlit walls across a
    /// street). Pure (tools/test-light.ps1, the bench).
    ///
    /// UNITY 5.6's PROBE (the editor, 10-24): a channel's 9 coefficients are the shader's polynomial
    /// as they stand, ShadeSH9 = c0 + c1 y + c2 z + c3 x + c4 xy + c5 yz + c6 (3z^2 - 1) + c7 xz +
    /// c8 (x^2 - y^2) on the world normal (the trilight's probe, LightProbes.GetInterpolatedProbe,
    /// gives AmbientMix's up/side/down through it to 5 digits); in Custom mode the probe set is the
    /// one the objects get. With no direction's part the probe is the trilight's exactly.
    /// </summary>
    public static class AmbientProbe
    {
        public const int Count = 27;

        /// <summary>No normal gets under this share of what the three colours alone give it.</summary>
        public const double Floor = 0.5;

        // The last SkyLobes, by the sun's height (to 0.25 deg) and the turbidity (to 0.01).
        private static int _lobeKey = int.MinValue;
        private static double _lobeToward, _lobeAlong, _lobeTilt;

        /// <summary>
        /// The clear sky's light by direction over its light on level ground: the CIE clear sky's
        /// luminance (RealSky's, this turbidity; the sun held at 0.5 degrees and up as there) projected
        /// as a probe -- irradiance = sum A_l L_lm Y_lm, A_l = pi, 2 pi / 3, pi / 4 -- toward the sun's
        /// side (u), along its line against across it (u^2 - v^2) and tilted toward it (u y).
        /// WITHOUT THE AUREOLE (the indicatrix's c e^(d chi)): what hides a surface from the sun hides
        /// the sky round it too, so the circumsolar sky is shadowed with the sun's beam (as EnergyPlus
        /// shades it; Perez et al. 1990) and stays in the shade's level only. A probe lights shadowed
        /// and sunlit surfaces alike: with it, a sun-facing wall in a street's shade got 1.85x the
        /// trilight's light at 10 degrees.
        /// </summary>
        public static void SkyLobes(double sunElevationDeg, double turbidity, out double toward, out double along, out double tilt)
        {
            double h = Math.Round(Math.Max(0.5, Math.Min(90.0, sunElevationDeg)) * 4.0) / 4.0;
            int key = (int)(h * 4.0) * 10000 + (int)Math.Round(turbidity * 100.0);
            if (key != _lobeKey)
            {
                double a, b, c, d, e;
                RealSky.CieCoefficients(turbidity, out a, out b, out c, out d, out e);
                double sunU = Math.Cos(h * Math.PI / 180.0), sunY = Math.Sin(h * Math.PI / 180.0);
                double level = 0.0, u1 = 0.0, uy = 0.0, uv = 0.0;
                const int Rings = 36, Segments = 72;
                for (int i = 0; i < Rings; i++)
                {
                    double theta = (i + 0.5) / Rings * Math.PI * 0.5;
                    double y = Math.Cos(theta), r = Math.Sin(theta);
                    double area = r * (Math.PI * 0.5 / Rings) * (2.0 * Math.PI / Segments);
                    for (int j = 0; j < Segments; j++)
                    {
                        double phi = (j + 0.5) / Segments * 2.0 * Math.PI;
                        double u = r * Math.Cos(phi), v = r * Math.Sin(phi);
                        double gamma = Math.Acos(Math.Max(-1.0, Math.Min(1.0, u * sunU + y * sunY)));
                        level += RealSky.CieLuminance(a, b, c, d, e, y, gamma) * area * y;
                        double cg = Math.Cos(gamma);
                        double gradation = 1.0 + a * Math.Exp(b / Math.Max(0.01, y));
                        double l = Math.Max(0.0, gradation * (1.0 - c * Math.Exp(d * Math.PI * 0.5) + e * cg * cg)) * area;
                        u1 += l * u;
                        uy += l * u * y;
                        uv += l * (u * u - v * v);
                    }
                }

                _lobeKey = key;
                _lobeToward = level > 0.0 ? 0.5 * u1 / level : 0.0;
                _lobeAlong = level > 0.0 ? 15.0 / 64.0 * uv / level : 0.0;
                _lobeTilt = level > 0.0 ? 15.0 / 16.0 * uy / level : 0.0;
            }

            toward = _lobeToward;
            along = _lobeAlong;
            tilt = _lobeTilt;
        }

        // The last AureoleLight, keyed as SkyLobes.
        private static int _aureoleKey = int.MinValue;
        private static double _aureoleFacing, _aureoleWrap;

        /// <summary>
        /// THE AUREOLE AS ITS OWN LIGHT (Perez et al. 1990's circumsolar sky, as a path tracer sees
        /// it): the CIE clear sky's c e^(d chi) term -- what SkyLobes leaves out -- over the sky above
        /// the horizon, as a light from the sun's direction through the sun's shadow (Light and Shade's
        /// lighting pass, LightFrame.Aureole), since what hides a surface from the sun hides the sky
        /// round it. <paramref name="facing"/>: its light on a surface square to the sun over the whole
        /// sky's on level ground; it falls off as <see cref="AureoleWrap"/> (the cosine to the sun
        /// wrapped by <paramref name="wrap"/>, fitted so a wall side-on to the sun gets what the halo
        /// really gives it: the halo is tens of degrees wide, so edge-on is not dark).
        /// </summary>
        public static void AureoleLight(double sunElevationDeg, double turbidity, out double facing, out double wrap)
        {
            double h = Math.Round(Math.Max(0.5, Math.Min(90.0, sunElevationDeg)) * 4.0) / 4.0;
            int key = (int)(h * 4.0) * 10000 + (int)Math.Round(turbidity * 100.0);
            if (key != _aureoleKey)
            {
                double a, b, c, d, e;
                RealSky.CieCoefficients(turbidity, out a, out b, out c, out d, out e);
                double sunU = Math.Cos(h * Math.PI / 180.0), sunY = Math.Sin(h * Math.PI / 180.0);
                double level = 0.0, toward = 0.0, side = 0.0;
                const int Rings = 72, Segments = 144;
                for (int i = 0; i < Rings; i++)
                {
                    double theta = (i + 0.5) / Rings * Math.PI * 0.5;
                    double y = Math.Cos(theta), r = Math.Sin(theta);
                    double area = r * (Math.PI * 0.5 / Rings) * (2.0 * Math.PI / Segments);
                    for (int j = 0; j < Segments; j++)
                    {
                        double phi = (j + 0.5) / Segments * 2.0 * Math.PI;
                        double u = r * Math.Cos(phi), v = r * Math.Sin(phi);
                        double gamma = Math.Acos(Math.Max(-1.0, Math.Min(1.0, u * sunU + y * sunY)));
                        level += RealSky.CieLuminance(a, b, c, d, e, y, gamma) * area * y;
                        double halo = (1.0 + a * Math.Exp(b / Math.Max(0.01, y))) * c * Math.Exp(d * gamma) * area;
                        toward += halo * Math.Max(0.0, u * sunU + y * sunY);
                        side += halo * Math.Abs(v) * 0.5;
                    }
                }

                _aureoleKey = key;
                _aureoleFacing = level > 0.0 ? toward / level : 0.0;
                // The wrap k from the side-on wall: ((0 + k) / (1 + k))^2 = side / toward.
                double q = toward > 0.0 ? Math.Sqrt(Math.Max(0.0, Math.Min(0.81, side / toward))) : 0.0;
                _aureoleWrap = q / (1.0 - q);
            }

            facing = _aureoleFacing;
            wrap = _aureoleWrap;
        }

        /// <summary>The aureole's falloff from a surface square to the sun (1) by the cosine to it: ((x + k) / (1 + k))^2, 0 past -k.</summary>
        public static double AureoleWrap(double cosToSun, double wrap)
        {
            double w = Math.Max(0.0, (cosToSun + wrap) / (1.0 + wrap));
            return w * w;
        }

        /// <summary>
        /// The sun on the walls of a street of height-to-width <paramref name="hw"/>, by their facing psi
        /// from the sun: min(cos h cos psi, sin h / hw) for cos psi > 0 (lit over min(1, tan h / (hw
        /// cos psi)) of the height, the opposite row shading the rest), 0 facing away. Its first and
        /// second harmonics over psi (g = a0 + a1 cos psi + a2 cos 2 psi + ...).
        /// </summary>
        public static void SunlitWalls(double sinH, double cosH, double hw, out double first, out double second)
        {
            first = 0.0;
            second = 0.0;
            if (sinH <= 0.0)
                return;
            double cap = hw > 1e-4 ? sinH / hw : double.MaxValue;
            const int Steps = 64;
            for (int i = 0; i < Steps; i++)
            {
                double psi = ((i + 0.5) / Steps - 0.5) * Math.PI;
                double g = Math.Min(cosH * Math.Cos(psi), cap) * (Math.PI / Steps) / Math.PI;
                first += g * Math.Cos(psi);
                second += g * Math.Cos(2.0 * psi);
            }
        }

        /// <summary>
        /// The probe for this frame's shade, Unity's order (channel x 9 + i), the sun's level direction
        /// from the game's sunDir (x, z). <paramref name="direction"/> 0 gives the trilight's probe.
        /// </summary>
        public static double[] Coefficients(LightFrame f, double sunDirX, double sunDirZ, double direction)
        {
            double len = Math.Sqrt(sunDirX * sunDirX + sunDirZ * sunDirZ);
            double hx = len > 1e-6 ? sunDirX / len : 0.0;
            double hz = len > 1e-6 ? sunDirZ / len : 1.0;
            double k = Hold(f) * Math.Max(0.0, direction);
            var c = new double[Count];
            Fill(c, 0, f.Up.R, f.Side.R, f.Down.R, f.ShadeToward.R * k, f.ShadeAlong.R * k, f.ShadeTilt.R * k, hx, hz);
            Fill(c, 9, f.Up.G, f.Side.G, f.Down.G, f.ShadeToward.G * k, f.ShadeAlong.G * k, f.ShadeTilt.G * k, hx, hz);
            Fill(c, 18, f.Up.B, f.Side.B, f.Down.B, f.ShadeToward.B * k, f.ShadeAlong.B * k, f.ShadeTilt.B * k, hx, hz);
            return c;
        }

        /// <summary>
        /// The open land's light as radiance (Unity's units), for what the shade by pixel takes away
        /// where a surface hides it (RealLight/Indirect): the sky's uniform part, its rise toward the
        /// sun (x the level cosine to it: for a sky L0 + k u over the hemisphere the probe's u-term
        /// is k / 3, as SkyLobes takes it) and the ground's. <paramref name="open"/> is the frame
        /// with no buildings round a street; <paramref name="direction"/> as for Coefficients.
        /// </summary>
        public static void OpenRadiance(LightFrame open, double direction, out Rgb sky, out Rgb toward, out Rgb ground)
        {
            sky = open.Up;
            toward = open.ShadeToward * (3.0 * Hold(open) * Math.Max(0.0, direction));
            ground = open.Down;
        }

        /// <summary>What ShadeSH9 gives this world normal from these coefficients.</summary>
        public static Rgb Evaluate(double[] c, double x, double y, double z)
        {
            return new Rgb(Channel(c, 0, x, y, z), Channel(c, 9, x, y, z), Channel(c, 18, x, y, z));
        }

        /// <summary>
        /// The share of the direction's part the probe takes: 1, or less where a normal would get under
        /// <see cref="Floor"/> of its three-colour light (a tilted-down normal facing away from the sun).
        /// </summary>
        public static double Hold(LightFrame f)
        {
            double a = f.Side.Luminance, b = (f.Up.Luminance - f.Down.Luminance) * 0.5;
            double cc = (f.Up.Luminance + f.Down.Luminance) * 0.5 - a;
            double toward = f.ShadeToward.Luminance, along = f.ShadeAlong.Luminance, tilt = f.ShadeTilt.Luminance;
            double k = 1.0;
            for (int i = 0; i < 24; i++)
            {
                double y = -1.0 + (i + 0.5) / 12.0;
                double r = Math.Sqrt(Math.Max(0.0, 1.0 - y * y));
                double plain = a + b * y + cc * y * y;
                for (int j = 0; j < 32; j++)
                {
                    double phi = j / 32.0 * 2.0 * Math.PI;
                    double more = r * Math.Cos(phi) * (toward + tilt * y) + along * r * r * Math.Cos(2.0 * phi);
                    if (more < -1e-12)
                        k = Math.Min(k, Math.Max(0.0, (1.0 - Floor) * plain / -more));
                }
            }

            return k;
        }

        // E(n) = A + B y + C y^2 + D u + F (u^2 - v^2) + G u y, u = hx x + hz z, v = -hz x + hx z,
        // in Unity's terms with x^2 + y^2 + z^2 = 1 (A = side, A + B + C = up, A - B + C = down).
        private static void Fill(double[] c, int o, double up, double side, double down, double toward, double along, double tilt, double hx, double hz)
        {
            double a = side, b = (up - down) * 0.5, cc = (up + down) * 0.5 - side;
            double p = along * (hx * hx - hz * hz);
            c[o + 0] = a + cc / 3.0;
            c[o + 1] = b;
            c[o + 2] = toward * hz;
            c[o + 3] = toward * hx;
            c[o + 4] = tilt * hx;
            c[o + 5] = tilt * hz;
            c[o + 6] = -p * 0.5 - cc / 6.0;
            c[o + 7] = 4.0 * along * hx * hz;
            c[o + 8] = (p - cc) * 0.5;
        }

        private static double Channel(double[] c, int o, double x, double y, double z)
        {
            return c[o] + c[o + 1] * y + c[o + 2] * z + c[o + 3] * x + c[o + 4] * x * y + c[o + 5] * y * z +
                   c[o + 6] * (3.0 * z * z - 1.0) + c[o + 7] * x * z + c[o + 8] * (x * x - y * y);
        }
    }
}
