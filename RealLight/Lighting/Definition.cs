using System;

namespace RealLight.Lighting
{
    /// <summary>
    /// Definition (the tone pass's, RealLight/Tone): DLSS 5's depth in the small dark places of a
    /// picture -- windows, balconies, the inside of a tree, under a car -- that the light cannot give,
    /// as they are painted into the textures. The picture's stops near a pixel (its 4 x 4 block's
    /// mean, at a quarter size) against their surroundings' (a Gaussian <see cref="Sigma"/> of the
    /// picture's height across), the sky left out of both: below the surroundings taken
    /// <see cref="Dark"/> of the difference further below, above them <see cref="Bright"/> of it
    /// toward them; and the whole lifted <see cref="Lift"/> stops x (1 - the pixel's screen
    /// luminance), none at white, so the picture's level stays. The finest detail (inside a block) is
    /// left as it is, the colour's ratios kept, the sky untouched. Trees and grass keep only
    /// <c>Settings.DefinitionTrees</c> of the deepening (none by default): they are dark of themselves, so
    /// the difference there is the leaf's colour, and taking it further crushed their inside to black.
    /// </summary>
    /// <remarks>
    /// Fitted (2026-10-27) to the author's pair of one frame, Light and Shade against Light and Shade + DLSS 5
    /// (a park, a pitch and a street at a high sun, 2000 x 1125): per region the spread of the
    /// stops (5th and 95th percentiles against the median) and the local contrast at 2, 8 and 32
    /// pixels, then the level. DLSS 5 left the ground's mean where it was (+0.01 stop) and the finest
    /// detail nearly so (+3%), took the darkest twentieth 0.4-1.4 stops down, the brightest 0.14 down
    /// and the local contrast at 8-32 pixels +10-12%. Shape miss 1.23 -> 0.69 (DLSS 5's own
    /// re-reading of materials -- the grass, the pitch -- is the rest); one radius alone, without the
    /// band, 0.65, but sharpening the finest detail 15% past DLSS 5's (and the anti-aliasing's noise
    /// with it); the ground's mean +0.01 stop, its brightest twentieth -0.13 (DLSS 5 +0.01 / -0.14);
    /// the regions' medians 0.29 -> 0.21 stop rms from DLSS 5's.
    /// Measured again (2026-11-05) on two overcast pairs, a castle over a coast: the trees' darkest
    /// twentieth at -10.6 stops, DLSS 5 -8.7, the definition taken off the picture -8.95; hence trees apart.
    /// </remarks>
    public static class Definition
    {
        /// <summary>The surroundings' Gaussian (sigma) as a share of the picture's height.</summary>
        public const double Sigma = 64.0 / 1125.0;

        /// <summary>Below the surroundings: this share of the difference added below.</summary>
        public const double Dark = 0.6;

        /// <summary>Above the surroundings: this share of the difference (less than 0: toward them).</summary>
        public const double Bright = -0.2;

        /// <summary>The lift in stops at black, x (1 - the screen luminance).</summary>
        public const double Lift = 0.45;

        /// <summary>
        /// The near blocks by depth (2026-12-06; the shader's DEF_DEPTH_SIGMA, tools\test-tone-shader.ps1 ties them): a pixel's
        /// four nearest 4 x 4 blocks weighed by a Gaussian of their mean log2 depth less its own, this sigma (stops of depth:
        /// 15%). Read bilinear whatever stood in them, the sea beside a backlit palm took the palm's stops as its own and was
        /// deepened: a dark rim round every silhouette on what stands behind it (the author's sunset, 2026-12-06).
        /// </summary>
        public const double DepthSigma = 0.2;

        /// <summary>The share of the bilinear weights every block keeps whatever its depth (DEF_DEPTH_KEEP): a pixel unlike all four (a thin pole before the far sea) reads them as before.</summary>
        public const double DepthKeep = 0.001;

        /// <summary>
        /// The surroundings by depth (DEF_AROUND_SIGMA): the blur weighs each block by a Gaussian of its mean log2 depth less
        /// the centre's, this sigma (a factor 2). Over everything, the sea beside a backlit palm stood well above surroundings
        /// that held the palm and was taken toward them (<see cref="Bright"/>): a dark aura a sigma wide behind every dark
        /// silhouette, the larger part of the author's border (2026-12-06). A surface along the view (the ground, a street)
        /// keeps its own surroundings: its depth changes slowly across the blur.
        /// </summary>
        public const double AroundSigma = 1.0;
        /// <summary>The largest difference taken, in stops (the shader's own).</summary>
        public const double Most = 6.0;

        /// <summary>The blur's taps a side at most (the shader's loop).</summary>
        public const int MostTaps = 24;

        /// <summary>
        /// The change in stops for a pixel whose block's stops are <paramref name="near"/> and its
        /// surroundings' <paramref name="around"/>, its own screen luminance <paramref name="y"/>, at
        /// a strength (1 = DLSS 5's).
        /// </summary>
        public static double Change(double near, double around, double y, double strength)
        {
            double d = Math.Max(-Most, Math.Min(Most, near - around));
            return strength * ((d < 0.0 ? Dark * d : Bright * d) + Lift * (1.0 - Math.Max(0.0, Math.Min(1.0, y))));
        }

        /// <summary>
        /// The surroundings' blur at a quarter size for a picture <paramref name="height"/> pixels tall:
        /// its sigma in quarter texels, the taps a side to three sigmas (<see cref="MostTaps"/> at most)
        /// and the step between them (a texel, or wider where three sigmas need more taps).
        /// </summary>
        public static void Blur(int height, out float sigma, out int taps, out float step)
        {
            sigma = (float)(Sigma * height / 4.0);
            double reach = 3.0 * sigma;
            step = (float)Math.Max(1.0, reach / MostTaps);
            taps = Math.Max(1, (int)Math.Ceiling(reach / step));
        }
    }
}
