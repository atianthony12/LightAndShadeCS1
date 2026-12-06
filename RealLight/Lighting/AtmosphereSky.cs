using System;

namespace RealLight.Lighting
{
    /// <summary>
    /// One atmosphere's finished tables on the CPU (read back from the GPU once they are built), and
    /// the lookups the shaders make in them (Atmosphere.cginc's GetSkyRadiance, GetIrradiance,
    /// GetTransmittanceToTopAtmosphereBoundary), filtered as the GPU filters: the light model, the
    /// reflections and the tests get the sky the sky shader draws. Pure.
    /// </summary>
    /// <remarks>
    /// The arrays are as Texture2D.GetPixels lays them out (row 0 first), rgb only: row y holds what
    /// the shader computed at SV_Position y + 0.5 and samples at v = (y + 0.5) / height (the editor,
    /// 2026-10-25); a volume is its slices one after another. Transmittance at 680/550/440 nm; the
    /// scattering, single Mie and irradiance in XYZ (the fifteen wavelengths through the CIE observer).
    /// </remarks>
    public sealed class AtmosphereSky
    {
        public readonly Atmosphere Model;
        public readonly float[] Transmittance;
        public readonly float[] Scattering;
        public readonly float[] SingleMie;
        public readonly float[] Irradiance;

        /// <summary>The model's own sun at the daylight table's reference height (60 degrees), XYZ: the unit the sky is drawn in.</summary>
        public readonly double[] ReferenceSun;

        public AtmosphereSky(Atmosphere model, float[] transmittance, float[] scattering, float[] singleMie, float[] irradiance)
        {
            Model = model;
            Transmittance = transmittance;
            Scattering = scattering;
            SingleMie = singleMie;
            Irradiance = irradiance;
            ReferenceSun = model.SunXyz(DaylightTable.ReferenceElevation);
        }

        /// <summary>
        /// The sky seen from <paramref name="altitudeKm"/> along a direction (unit, y up), the sun
        /// along another, XYZ in the tables' units (GetSkyRadiance: the camera in the air, no light
        /// shafts). Below the horizon the air in front of the ground.
        /// </summary>
        public double[] SkyRadiance(double altitudeKm, double[] view, double[] sun)
        {
            double r = Atmosphere.BottomRadius + Math.Max(0.0, Math.Min(Atmosphere.TopRadius - Atmosphere.BottomRadius - 1e-3, altitudeKm));
            double mu = Math.Max(-1.0, Math.Min(1.0, view[1]));
            double muS = Math.Max(-1.0, Math.Min(1.0, sun[1]));
            double nu = Math.Max(-1.0, Math.Min(1.0, view[0] * sun[0] + view[1] * sun[1] + view[2] * sun[2]));
            bool ground = Atmosphere.RayIntersectsGround(r, mu);
            double[] s = Lookup(Scattering, r, mu, muS, nu, ground);
            double[] m = Lookup(SingleMie, r, mu, muS, nu, ground);
            double rayleigh = RayleighPhase(nu), mie = MiePhase(Atmosphere.MiePhaseG, nu);
            return new[] { s[0] * rayleigh + m[0] * mie, s[1] * rayleigh + m[1] * mie, s[2] * rayleigh + m[2] * mie };
        }

        /// <summary>
        /// The sky by direction over the level ground, seen from the ground (step 11c, stage 3; the
        /// shade by direction, AmbientProbe): its light on the level (the cosine-weighted radiance,
        /// <paramref name="level"/>) and, WITHOUT THE AUREOLE -- the single Mie scattering, the halo
        /// round the sun that what hides a surface from the sun hides too (AmbientProbe.SkyLobes) --
        /// its moments toward the sun's side u, tilted toward it u y and along its line against across
        /// it u^2 - v^2, all XYZ, over the upper hemisphere (<paramref name="rings"/> rings in height x
        /// twice as many round). The sun at any height down to the tables' lowest (-12 degrees): the
        /// twilight's glow on the side it set.
        /// </summary>
        public void SkyMoments(double sunElevationDeg, int rings, out double[] level, out double[] toward, out double[] tilt, out double[] along)
        {
            level = new double[3];
            toward = new double[3];
            tilt = new double[3];
            along = new double[3];
            double h = sunElevationDeg * Math.PI / 180.0;
            double sunU = Math.Cos(h), sunY = Math.Max(-1.0, Math.Min(1.0, Math.Sin(h)));
            int segments = rings * 2;
            for (int i = 0; i < rings; i++)
            {
                double theta = (i + 0.5) / rings * Math.PI * 0.5;
                double y = Math.Cos(theta), s = Math.Sin(theta);
                double area = s * (Math.PI * 0.5 / rings) * (2.0 * Math.PI / segments);
                for (int j = 0; j < segments; j++)
                {
                    double phi = (j + 0.5) / segments * 2.0 * Math.PI;
                    double u = s * Math.Cos(phi), v = s * Math.Sin(phi);
                    double nu = Math.Max(-1.0, Math.Min(1.0, u * sunU + y * sunY));
                    double[] ms = Lookup(Scattering, Atmosphere.BottomRadius, y, sunY, nu, false);
                    double[] mm = Lookup(SingleMie, Atmosphere.BottomRadius, y, sunY, nu, false);
                    double rayleigh = RayleighPhase(nu) * area, mie = MiePhase(Atmosphere.MiePhaseG, nu) * area;
                    for (int k = 0; k < 3; k++)
                    {
                        double wide = ms[k] * rayleigh;
                        level[k] += (wide + mm[k] * mie) * y;
                        toward[k] += wide * u;
                        tilt[k] += wide * u * y;
                        along[k] += wide * (u * u - v * v);
                    }
                }
            }
        }

        /// <summary>The sky's irradiance on level ground (XYZ) with the sun at this cosine from the zenith (GetIrradiance at the ground).</summary>
        public double[] SkyIrradiance(double muS)
        {
            double u, v;
            Atmosphere.IrradianceUv(Atmosphere.BottomRadius, Math.Max(-1.0, Math.Min(1.0, muS)), out u, out v);
            return Bilinear(Irradiance, Atmosphere.IrradianceWidth, Atmosphere.IrradianceHeight, 0, u, v);
        }

        /// <summary>The transmittance to the top of the air at 680/550/440 nm, from the table.</summary>
        public double[] TransmittanceToTop(double r, double mu)
        {
            return TransmittanceFromTable(Transmittance, r, mu);
        }

        /// <summary>A transmittance table (rgb, GetPixels' rows) read at (r, mu) as the GPU reads it.</summary>
        public static double[] TransmittanceFromTable(float[] table, double r, double mu)
        {
            double u, v;
            Atmosphere.TransmittanceUv(r, mu, out u, out v);
            return Bilinear(table, Atmosphere.TransmittanceWidth, Atmosphere.TransmittanceHeight, 0, u, v);
        }

        public static double RayleighPhase(double nu)
        {
            return 3.0 / (16.0 * Math.PI) * (1.0 + nu * nu);
        }

        public static double MiePhase(double g, double nu)
        {
            double k = 3.0 / (8.0 * Math.PI) * (1.0 - g * g) / (2.0 + g * g);
            return k * (1.0 + nu * nu) / Math.Pow(Math.Max(1.0 + g * g - 2.0 * g * nu, 1e-6), 1.5);
        }

        /// <summary>A 4D lookup: two filtered taps of the volume, interpolated along nu by hand (GetScattering).</summary>
        private static double[] Lookup(float[] volume, double r, double mu, double muS, double nu, bool ground)
        {
            double x, y, z, w;
            Atmosphere.ScatteringUvwz(r, mu, muS, nu, ground, out x, out y, out z, out w);
            double texX = x * (Atmosphere.ScatteringNu - 1);
            double floorX = Math.Floor(texX);
            double t = texX - floorX;
            double[] a = Trilinear(volume, (floorX + y) / Atmosphere.ScatteringNu, z, w);
            double[] b = Trilinear(volume, (floorX + 1.0 + y) / Atmosphere.ScatteringNu, z, w);
            return new[] { a[0] * (1.0 - t) + b[0] * t, a[1] * (1.0 - t) + b[1] * t, a[2] * (1.0 - t) + b[2] * t };
        }

        private static double[] Trilinear(float[] volume, double u, double v, double s)
        {
            const int W = Atmosphere.ScatteringWidth, H = Atmosphere.ScatteringHeight, D = Atmosphere.ScatteringDepth;
            double z = s * D - 0.5;
            double floorZ = Math.Floor(z);
            double tz = z - floorZ;
            int z0 = Clamp((int)floorZ, D), z1 = Clamp((int)floorZ + 1, D);
            double[] a = Bilinear(volume, W, H, z0 * W * H, u, v);
            double[] b = Bilinear(volume, W, H, z1 * W * H, u, v);
            return new[] { a[0] * (1.0 - tz) + b[0] * tz, a[1] * (1.0 - tz) + b[1] * tz, a[2] * (1.0 - tz) + b[2] * tz };
        }

        /// <summary>Bilinear on an rgb table from texel <paramref name="offset"/>, clamped at the edges (the GPU's clamp addressing).</summary>
        private static double[] Bilinear(float[] table, int w, int h, int offset, double u, double v)
        {
            double x = u * w - 0.5, y = v * h - 0.5;
            double fx = Math.Floor(x), fy = Math.Floor(y);
            double tx = x - fx, ty = y - fy;
            int x0 = Clamp((int)fx, w), x1 = Clamp((int)fx + 1, w), y0 = Clamp((int)fy, h), y1 = Clamp((int)fy + 1, h);
            var result = new double[3];
            for (int c = 0; c < 3; c++)
            {
                double c00 = table[(offset + y0 * w + x0) * 3 + c], c10 = table[(offset + y0 * w + x1) * 3 + c];
                double c01 = table[(offset + y1 * w + x0) * 3 + c], c11 = table[(offset + y1 * w + x1) * 3 + c];
                result[c] = (c00 * (1.0 - tx) + c10 * tx) * (1.0 - ty) + (c01 * (1.0 - tx) + c11 * tx) * ty;
            }

            return result;
        }

        private static int Clamp(int i, int size)
        {
            return i < 0 ? 0 : i >= size ? size - 1 : i;
        }
    }
}
