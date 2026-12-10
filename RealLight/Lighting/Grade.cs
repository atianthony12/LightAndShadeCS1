using System;

namespace RealLight.Lighting
{
    /// <summary>
    /// The player's own grade (the Quick settings tab, 2026-12-09, the author: "a centralized tab ... a very simple UI for
    /// the user to customize things as they wish"): warmth, saturation, gamma and contrast, the last thing drawn on the
    /// finished picture -- the end of RealLight/Tone's pass 0, after the game's tonemapper, its LUT, the tone and the
    /// definition. PURE: the shader's law, number for number (tools\test-tone-shader.ps1 checks the GPU against it).
    /// </summary>
    /// <remarks>
    /// On display-linear colour (what the picture holds after the tonemapper, before the sRGB write), in this order:
    /// 1 warmth: a white balance by two gains, red up and blue down (or the other way), scaled so a grey keeps its
    ///   luminance (<see cref="WarmthGain"/> at the slider's end);
    /// 2 saturation: round the Rec. 709 luminance, never below 0;
    /// 3 to display values by a 2.2 power (<see cref="Display"/>), so gamma and contrast act where the eye sees them;
    /// 4 gamma: the display value to the power 1 / gamma (above 1 brighter in the mid-tones, black and white kept);
    /// 5 contrast: an S-curve round display 0.5 that keeps 0 and 1 (above 1 steeper, below 1 flatter), per channel, on
    ///   the part 0..1, what is over 1 passed on as it was;
    /// 6 back to linear.
    /// Neutral (every value at its default) is not drawn at all: the shader skips the grade by a flag (<see cref="IsNeutral"/>).
    /// Every power's base is held above 0 (OpenGL's select keeps the side not taken: CLAUDE.md, "OPENGL CORE").
    /// </remarks>
    public static class Grade
    {
        /// <summary>Red's gain less one at warmth 1 (blue's the same down), before the luminance is put back.</summary>
        public const double WarmthGain = 0.15;

        /// <summary>The display power: linear to display by 1 / Display, back by Display.</summary>
        public const double Display = 2.2;

        /// <summary>
        /// The smallest base a power is taken of: low, as the contrast's curve below 1 starts steep at black (at 1e-6 black came
        /// out 4.6e-4, about 1.5 sRGB codes, at a contrast of 0.5; at 1e-10, 5e-6).
        /// </summary>
        public const double Tiny = 1e-10;

        public static bool IsNeutral(double contrast, double gamma, double saturation, double warmth)
        {
            return Math.Abs(contrast - 1.0) < 1e-4 && Math.Abs(gamma - 1.0) < 1e-4 && Math.Abs(saturation - 1.0) < 1e-4 && Math.Abs(warmth) < 1e-4;
        }

        /// <summary>The white balance's gains (r, g, b) at a warmth of -1..1, a grey's luminance kept.</summary>
        public static Rgb WarmthGains(double warmth)
        {
            double w = Math.Max(-1.0, Math.Min(1.0, warmth));
            var gains = new Rgb(1.0 + WarmthGain * w, 1.0, 1.0 - WarmthGain * w);
            return gains * (1.0 / gains.Luminance);
        }

        /// <summary>One channel's display value through the gamma and the contrast (steps 4 and 5).</summary>
        public static double Curve(double p, double contrast, double gamma)
        {
            p = Math.Pow(Math.Max(p, Tiny), 1.0 / gamma);
            double q = Math.Max(0.0, Math.Min(1.0, p));
            double low = 0.5 * Math.Pow(Math.Max(2.0 * q, Tiny), contrast);
            double high = 1.0 - 0.5 * Math.Pow(Math.Max(2.0 - 2.0 * q, Tiny), contrast);
            return (q < 0.5 ? low : high) + (p - q);
        }

        /// <summary>A display-linear colour through the grade (the shader's ApplyGrade).</summary>
        public static Rgb Apply(Rgb c, double contrast, double gamma, double saturation, double warmth)
        {
            Rgb g = WarmthGains(warmth);
            c = new Rgb(c.R * g.R, c.G * g.G, c.B * g.B);

            double y = c.Luminance;
            c = new Rgb(Math.Max(0.0, y + (c.R - y) * saturation), Math.Max(0.0, y + (c.G - y) * saturation), Math.Max(0.0, y + (c.B - y) * saturation));

            return new Rgb(Channel(c.R, contrast, gamma), Channel(c.G, contrast, gamma), Channel(c.B, contrast, gamma));
        }

        private static double Channel(double linear, double contrast, double gamma)
        {
            double p = Math.Pow(Math.Max(linear, Tiny), 1.0 / Display);
            return Math.Pow(Math.Max(Curve(p, contrast, gamma), Tiny), Display);
        }

        /// <summary>The grade's line for the log's tone line.</summary>
        public static string Line(double contrast, double gamma, double saturation, double warmth)
        {
            if (IsNeutral(contrast, gamma, saturation, warmth))
                return "neutral";
            return "contrast " + (contrast * 100).ToString("F0") + "%, gamma " + gamma.ToString("F2") + ", saturation " +
                   (saturation * 100).ToString("F0") + "%, warmth " + Math.Round(warmth * 100).ToString("+0;-0;0");
        }
    }
}
