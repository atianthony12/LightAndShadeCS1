using System;

namespace RealLight.Lighting
{
    /// <summary>
    /// The camera work's formulas (RealLight/Lens, Lens.shader), in plain numbers: the thin lens, the
    /// panini projection and its inverse, the radial distortion, the vignette, the exposure's ease,
    /// the motion blur's length, the dirt pattern. PURE: the shader's passes are checked against these
    /// by tools\test-lens.ps1 and the editor's LensShaderTest.cs; the mod uses them for the settings'
    /// numbers and the log.
    /// </summary>
    public static class LensMath
    {
        /// <summary>
        /// The focal length (m) of a lens that sees the vertical field of view on a sensor this tall (m):
        /// f = (h / 2) / tan(fov / 2). The game's field (CameraController's, 30 to 34 degrees) makes a
        /// 50 mm-class lens on a full-frame sensor.
        /// </summary>
        public static double FocalLength(double sensorHeight, double verticalFovDegrees)
        {
            return 0.5 * sensorHeight / Math.Tan(0.5 * verticalFovDegrees * Math.PI / 180.0);
        }

        /// <summary>
        /// The thin lens's circle of confusion, its diameter on the sensor (m): c = f^2 |d - S| / (N (S - f) d),
        /// for a lens of focal length f (m), f-number N, focused at S (m), a point at d (m).
        /// </summary>
        public static double CircleOfConfusion(double focal, double fNumber, double focus, double distance)
        {
            double denominator = fNumber * Math.Max(focus - focal, 1e-9) * Math.Max(distance, 1e-9);
            return focal * focal * Math.Abs(distance - focus) / denominator;
        }

        /// <summary>
        /// The blur's radius in pixels for the picture: the diameter on the sensor, scaled to the picture's
        /// height over the sensor's height, times the lens scale, halved. The sign (negative in front of the
        /// focus) is the shader's.
        /// </summary>
        public static double RadiusPixels(double focal, double fNumber, double focus, double distance,
            double sensorHeight, double pictureHeightPixels, double lensScale)
        {
            double diameter = CircleOfConfusion(focal, fNumber, focus, distance);
            return 0.5 * diameter / sensorHeight * pictureHeightPixels * lensScale;
        }

        /// <summary>
        /// The panini projection (Sharpless 2010) of a rectilinear point: (x, y) on the tan plane (x = tan of
        /// the longitude, y = tan of the latitude over cos of it) to the panini plane, distance d in [0, 1]:
        /// X = (d + 1) sin(lambda) / (d + cos(lambda)), Y = (d + 1) tan(phi) / (d + cos(lambda)). d = 0 is the
        /// identity.
        /// </summary>
        public static double[] PaniniForward(double x, double y, double d)
        {
            double lambda = Math.Atan(x);
            double tanPhi = y * Math.Cos(lambda);
            double denominator = d + Math.Cos(lambda);
            return new[] { (d + 1.0) * Math.Sin(lambda) / denominator, (d + 1.0) * tanPhi / denominator };
        }

        /// <summary>
        /// The inverse (what the shader computes): a panini point to the rectilinear point it shows. The
        /// longitude from X: lambda = atan2(X, d + 1) + asin(X d / R), R = sqrt((d + 1)^2 + X^2).
        /// </summary>
        public static double[] PaniniInverse(double px, double py, double d)
        {
            double r = Math.Sqrt((d + 1.0) * (d + 1.0) + px * px);
            double alpha = Math.Atan2(px, d + 1.0);
            double lambda = alpha + Math.Asin(Clamp(px * d / r, -1.0, 1.0));
            double tanPhi = py * (d + Math.Cos(lambda)) / (d + 1.0);
            return new[] { Math.Tan(lambda), tanPhi / Math.Cos(lambda) };
        }

        /// <summary>The panini's fit: the horizontal edge of the picture (tan of the half field) is the output's edge.</summary>
        public static double PaniniFit(double tanHalfHorizontal, double d)
        {
            double edgeLambda = Math.Atan(tanHalfHorizontal);
            double edgeX = (d + 1.0) * Math.Sin(edgeLambda) / (d + Math.Cos(edgeLambda));
            return tanHalfHorizontal / Math.Max(edgeX, 1e-12);
        }

        /// <summary>
        /// Brown-Conrady radial distortion: a point's radius scaled by 1 + k1 r^2 + k2 r^4 (r on the half height,
        /// the circles round). Positive k1 pulls the edges in (barrel), negative pushes them out (pincushion).
        /// </summary>
        public static double Distort(double r, double k1, double k2)
        {
            double r2 = r * r;
            return 1.0 + k1 * r2 + k2 * r2 * r2;
        }

        /// <summary>The natural vignette: cos^4 of the field angle, tan^2 = x^2 + y^2 on the rectilinear plane.</summary>
        public static double Vignette(double x, double y)
        {
            double t = 1.0 + x * x + y * y;
            return 1.0 / (t * t);
        }

        /// <summary>The exposure's target (log2 of the multiplier): the aim less the picture's mean log2, limited to +-limit.</summary>
        public static double ExposureTarget(double aimStops, double meanLog2, double limitStops)
        {
            return Clamp(aimStops - meanLog2, -limitStops, limitStops);
        }

        /// <summary>
        /// The ease of a state toward a target in a frame of dt seconds, at a speed (per second): the factor
        /// 1 - exp(-speed dt), the exposure's and the focus's. Brighter picture (target below the state) uses
        /// speedBright.
        /// </summary>
        public static double Ease(double state, double target, double speedBright, double speedDark, double dt)
        {
            double speed = target < state ? speedBright : speedDark;
            double k = 1.0 - Math.Exp(-Math.Max(speed, 0.0) * Math.Max(dt, 0.0));
            return state + (target - state) * k;
        }

        /// <summary>The motion blur's segment in pixels: the velocity over the shutter, capped.</summary>
        public static double MotionPixels(double velocityPixels, double shutterShare, double capPixels)
        {
            double length = Math.Abs(velocityPixels) * shutterShare;
            return length > capPixels ? Math.Sign(velocityPixels) * capPixels : velocityPixels * shutterShare;
        }

        /// <summary>
        /// The spectral taps' weights, as the shader makes them: three triangles over a wavelength u in
        /// 0 (blue) .. 1 (red), 2.5 x the spread, saturated: the R, G, B weights of the tap at u.
        /// </summary>
        public static double[] SpectralWeights(double u)
        {
            return new[]
            {
                Saturate(1.0 - Math.Abs(u - 1.0) * 2.5),
                Saturate(1.0 - Math.Abs(u - 0.5) * 2.5),
                Saturate(1.0 - Math.Abs(u) * 2.5),
            };
        }

        /// <summary>
        /// The dirt pattern on the lens: a size x size field of smooth value noise (tiling, four octaves) with
        /// streaks of smudge, normalised so its mean is exactly 1 (the glare's light stays what it was over the
        /// picture). Deterministic for a seed.
        /// </summary>
        public static float[] Dirt(int size, int seed)
        {
            var field = new double[size * size];
            var rng = new Random(seed);
            int cells = 8;
            double amplitude = 1.0, total = 0.0;
            for (int octave = 0; octave < 4; octave++)
            {
                var lattice = new double[cells * cells];
                for (int i = 0; i < lattice.Length; i++)
                    lattice[i] = rng.NextDouble();
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        double fx = (double)x / size * cells, fy = (double)y / size * cells;
                        int x0 = (int)Math.Floor(fx), y0 = (int)Math.Floor(fy);
                        double tx = Smooth(fx - x0), ty = Smooth(fy - y0);
                        int x1 = (x0 + 1) % cells, y1 = (y0 + 1) % cells;
                        x0 %= cells; y0 %= cells;
                        double a = lattice[y0 * cells + x0], b = lattice[y0 * cells + x1];
                        double c = lattice[y1 * cells + x0], d = lattice[y1 * cells + x1];
                        double value = (a + (b - a) * tx) + ((c + (d - c) * tx) - (a + (b - a) * tx)) * ty;
                        field[y * size + x] += value * amplitude;
                    }
                }
                total += amplitude;
                amplitude *= 0.5;
                cells *= 2;
            }

            // A smudge: the field's peaks kept, the rest near 0 (a power), then the mean to 1.
            double sum = 0.0;
            for (int i = 0; i < field.Length; i++)
            {
                field[i] = Math.Pow(Clamp(field[i] / total, 0.0, 1.0), 3.0);
                sum += field[i];
            }

            double mean = sum / field.Length;
            var result = new float[field.Length];
            for (int i = 0; i < field.Length; i++)
                result[i] = (float)(field[i] / Math.Max(mean, 1e-12));
            return result;
        }

        /// <summary>The mean of a dirt field (1 by construction; the test reads it back from the texture).</summary>
        public static double Mean(float[] field)
        {
            double sum = 0.0;
            foreach (float v in field)
                sum += v;
            return sum / Math.Max(field.Length, 1);
        }

        private static double Smooth(double t)
        {
            return t * t * (3.0 - 2.0 * t);
        }

        private static double Saturate(double v)
        {
            return Clamp(v, 0.0, 1.0);
        }

        private static double Clamp(double v, double lo, double hi)
        {
            return v < lo ? lo : v > hi ? hi : v;
        }
    }
}
