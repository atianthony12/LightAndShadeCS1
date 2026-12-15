using System;

namespace RealLight.Lighting
{
    /// <summary>
    /// PURE. The sun's own glare (2026-11-14, the Sky tab's "Sun glare"), drawn from what is known of the sun
    /// rather than from a thresholded picture: lamps, windows and the night keep what they have. Light added on
    /// the FINISHED picture (display linear, after the tonemappers and the tone): the sky's curve shows a grey
    /// at 0.909 at most and the tone takes that to 0.833, so the clipped white round the sun and the glow at
    /// 0.94 in the reference were out of reach of anything added before them (docs\inzoi\cap.ps1). Added by the
    /// SCREEN blend, picture + e x (1 - picture) per channel (the "Screen" blend mode of the PDF blend modes, Adobe PDF Reference 1.7 / ISO 32000-1), e held to 0..1:
    /// every value below is a share of what the picture leaves to white, so the clipped core comes out the
    /// reference's size whatever the sky behind it (the reference's sky by the sun is 0.58, ours up to 0.82).
    ///
    /// Every size is a fraction of the frame's HEIGHT (the picture's scale, not the sky's: a lens's response
    /// lies on the sensor), the position p of a point = ((u - 0.5) x aspect, v - 0.5), v up. The sun at s:
    ///   the glow   GlowAt0 x exp(-r / GlowScale), r = |p - s| (the veil of the lens and the eye: Spencer,
    ///              Shirley, Zimmerman, Greenberg 1995, a point spread over the whole picture, its weight
    ///              round the source);
    ///   the rays   RayCount narrow wedges from the sun (the diffraction spikes of the aperture: Kakimoto et
    ///              al. 2005), a Gaussian in angle, constant width in angle, between two radii;
    ///   the ghosts on the line through the sun and the frame's centre at k x s (the line measured in the
    ///              reference picture; ghosts as images of the aperture: Hullin et al. 2011), each the
    ///              aperture's shape -- a pentagon -- or a ring,
    ///              each colour at a slightly different size (a rainbow edge).
    /// Every constant fitted in display space to the inZoi pier picture (docs\inzoi\flare: measure.ps1 and
    /// its outputs). The same strength at every height of the sun (<see cref="Strength"/>): the fit's, x the
    /// share of the disc seen, x the disc's share over the horizon (SkyOverlay.DiscShare), x the sky's day
    /// weight, x the disc's brightness against its default. (The low-sun reference agrees: the street picture's
    /// core, 0.017 H with its sun on the horizon, is a strength of exp(0.017 / 0.035) / 2.679 = 0.61, about the
    /// half the disc's share gives there.)
    /// </summary>
    public static class SunGlare
    {
        /// <summary>
        /// The glow at the sun's centre and its scale: 0.784 of the headroom at 0.043 H, falling by e every 0.035 H;
        /// all of it (the clipped core) out to 0.0345 H (the picture: 0.035). Fit rms 0.035 of the headroom, 0.015
        /// in display Y (docs\inzoi\flare\fitglow-screen.ps1).
        /// </summary>
        public const double GlowAt0 = 2.679, GlowScale = 0.035;

        /// <summary>
        /// The rays: their count, the first one's angle (degrees from screen right, counter-clockwise, v up), their Gaussian
        /// width in angle (sigma, degrees; half width at half height 5), their height: every third one (ray k with k mod 3 =
        /// 2: four, 90 degrees apart, at 76.5 + 90 j) RayMain, the rest RaySide. The picture: twelve maxima a ring (3.6 deg
        /// rms from even spacing), its ripple's spectrum on a 90-degree period (harmonics 4, 8, 12, 16, 20; none at 10);
        /// four rays 90 degrees apart 0.052 of display Y over the gaps, twelve 0.027 on average (docs\inzoi\flare\raycount.txt).
        /// </summary>
        public const int RayCount = 12;
        public const double RayAngle = 16.5, RaySigma = 4.25, RayMain = 0.16, RaySide = 0.045;

        /// <summary>The rays between these radii: rising from RayFrom to RayFull, falling from RayFade to RayEnd (H).</summary>
        public const double RayFrom = 0.03, RayFull = 0.09, RayFade = 0.20, RayEnd = 0.35;

        /// <summary>The small pentagon: its place (x the sun's offset), circumradius (H), fill, soft edge (H), the colours' size spread.</summary>
        public const double PentagonAt = -0.135, PentagonSize = 0.047, PentagonFill = 0.051, PentagonEdge = 0.003, PentagonSpread = 0.03;

        /// <summary>The large pentagon's outline: place, circumradius, height, line width (sigma, H), colour spread.</summary>
        public const double OutlineAt = -0.55, OutlineSize = 0.125, OutlineHeight = 0.018, OutlineWidth = 0.008, OutlineSpread = 0.05;

        /// <summary>The arc on the sun's side: place, radius, height, width (sigma, H), colour spread; shown on the half toward the sun.</summary>
        public const double ArcAt = 0.44, ArcSize = 0.118, ArcHeight = 0.16, ArcWidth = 0.0098, ArcSpread = 0.06;

        /// <summary>The visibility's samples over the disc (a spiral: Vogel 1979's sunflower).</summary>
        public const int VisibilitySamples = 32;

        /// <summary>The share seen eased over time (seconds): each frame's over the kept one by 1 - exp(-dt / EaseTime).</summary>
        public const double EaseTime = 0.1;

        /// <summary>
        /// The glare's strength against the fit's (the share seen is the shader's): the disc's share over the horizon x the
        /// sky's day weight x the disc's brightness against its default (<paramref name="defaultBrightness"/>). Nothing else
        /// moves it: the pier's fit holds at every height of the sun.
        /// </summary>
        public static double Strength(double discShare, double skyWeight, double brightness, double defaultBrightness)
        {
            double s = Math.Max(0.0, discShare) * Math.Max(0.0, skyWeight) * Math.Max(0.0, brightness) / Math.Max(1e-6, defaultBrightness);
            return double.IsNaN(s) || double.IsInfinity(s) ? 0.0 : s;
        }

        /// <summary>The weight of this frame's share seen over the kept one: 1 - exp(-dt / EaseTime); 1 (the new value whole) when restarting.</summary>
        public static double EaseWeight(double dt, bool restart)
        {
            if (restart || !(dt > 0.0) || double.IsInfinity(dt))
                return 1.0;
            return 1.0 - Math.Exp(-dt / EaseTime);
        }

        /// <summary>
        /// The wash's white: a level white card under the CLEAR sky, on the scale the sky is drawn at -- the clear sun
        /// (Light and Shade's real sun, no cloud's dimming, not the game's sun as drawn) x sin(height) + the clear sky's light
        /// on the level, both x the sky's brightness (the exposure x the sun's scale, LightFrame.RealSkyBrightness).
        /// It moves with the sun's height (and the air and the scale the sky follows) alone: not with the cloud cover,
        /// the clouds' shadows, the Light in the shade row (ShadeFill) or a city round the card -- each of which,
        /// lowering the card, would wash a day sky whose blue is already at the screen's ceiling.
        /// </summary>
        public static double ClearCard(LightFrame f)
        {
            double sinH = Math.Max(0.0, Math.Sin(f.SunElevation * Math.PI / 180.0));
            double card = (Math.Max(0.0, f.RealSun) * sinH + Math.Max(0.0, f.ClearSkyLight)) * Math.Max(0.0, f.RealSkyBrightness);
            return double.IsNaN(card) || double.IsInfinity(card) ? 0.0 : card;
        }

        public static double Glow(double r)
        {
            return GlowAt0 * Math.Exp(-r / GlowScale);
        }

        // ---- the Cinematic look's wide skirt (2026-11-20; strength = Settings.SkyStyle) ----------------------------

        /// <summary>
        /// A second, wide glow term for the Cinematic look: its height (x SkyStyle) and e-fold (H). Picture 4 (a 4-5 PM sun
        /// through trees) shows a skirt with an e-fold of ~0.11 H; but over OUR sky as drawn above the sun (.58-.81 on
        /// screen where the picture's falls to .30) no skirt brings the nine points under 0.6 stop rms, and the core
        /// bound (the approved glow within 2% inside 0.1 H) allows a height of at most ~0.16 (docs\cinematic\phase3\fitA3.ps1):
        /// this. The picture's own fit in the glare's convention (5.09 at 0.10 H, 0.126 stop over ITS sky) whitens the
        /// core to ~0.16 H: not taken (the overseer's call).
        /// </summary>
        public const double WideAt0 = 0.16, WideScale = 0.11;

        /// <summary>The wide term at r (H) for a height (WideAt0 x the look's strength; 0: none).</summary>
        public static double Wide(double r, double height)
        {
            return height > 0.0 ? height * Math.Exp(-r / WideScale) : 0.0;
        }

        /// <summary><see cref="Added(double, double, double, double, Rgb, double, double, double)"/> with the wide term of this height (0 = it, to the bit).</summary>
        public static Rgb Added(double px, double py, double sx, double sy, Rgb colour, double strength, double rays, double flare, double wide)
        {
            if (!(wide > 0.0))
                return Added(px, py, sx, sy, colour, strength, rays, flare);
            double dx = px - sx, dy = py - sy;
            double common = Glow(Math.Sqrt(dx * dx + dy * dy)) + rays * Rays(dx, dy) + Wide(Math.Sqrt(dx * dx + dy * dy), wide);
            return new Rgb(Unit(colour.R * (common + flare * Ghosts(px, py, sx, sy, 0)) * strength),
                           Unit(colour.G * (common + flare * Ghosts(px, py, sx, sy, 1)) * strength),
                           Unit(colour.B * (common + flare * Ghosts(px, py, sx, sy, 2)) * strength));
        }

        // ---- the sun shafts (2026-11-20 for the Cinematic look, held; a row of their own 2026-12-10; Settings.SunShafts;
        // K. Mitchell, "Volumetric Light Scattering as a Post-Process", GPU Gems 3, ch. 13, 2007) ------------------------

        /// <summary>
        /// The shafts' mask (a quarter-size target): the sky seen (the depth at the far plane, x what the clouds leave) x
        /// e^-r / <see cref="ShaftMaskRadius"/> round the sun (H): the light that comes through near the sun.
        /// </summary>
        public const double ShaftMaskRadius = 0.03;

        /// <summary>The radial blur toward the sun: the kernel's e-fold along the line (H) and how far it reaches (H).</summary>
        public const double ShaftDecay = 0.09, ShaftReach = 0.4;

        /// <summary>The blur's two passes, this many taps each (the second's step a ShaftTaps-th of the first's: 1024 taps).</summary>
        public const int ShaftTaps = 32;

        /// <summary>The mask's taps a texel each way (its texel's 4 x 4 full-size pixels).</summary>
        public const int ShaftMaskTaps = 4;

        /// <summary>The shafts fade out as the sun comes within this (H) of the frame's edge (none at the edge).</summary>
        public const double ShaftEdge = 0.05;

        /// <summary>
        /// Past this (H) from the sun the mask is under e^-10 of its middle: not drawn (SunGlare.shader's SHAFT_MASK_CUT); past
        /// <see cref="ShaftCut"/> the shafts in open sky at the most row (2) are under a code (SHAFT_CUT): not drawn.
        /// </summary>
        public const double ShaftMaskCut = 0.3, ShaftCut = 0.75;

        /// <summary>
        /// The mask's history (2026-12-10; SunGlarePass, SunGlare.shader passes 7, 8): the share of the kept mask a render takes
        /// with the camera still, and with it moved <see cref="ShaftKeepMoveMetres"/> or more since the render before (its turn
        /// is followed exactly, its move is not: near leaves shift). 0.9: the 8 TAA jitters' alternation cut to ~5% of itself.
        /// </summary>
        public const double ShaftKeepStill = 0.9, ShaftKeepMoving = 0.6, ShaftKeepMoveMetres = 2.0;

        /// <summary>The kept mask's share this render: none after a restart (a cut, a new size, the first render), else by the move (m).</summary>
        public static double ShaftKeepWeight(bool restart, double movedMetres)
        {
            if (restart || double.IsNaN(movedMetres) || double.IsInfinity(movedMetres))
                return 0.0;
            double t = Math.Max(0.0, Math.Min(1.0, movedMetres / ShaftKeepMoveMetres));
            return ShaftKeepStill + (ShaftKeepMoving - ShaftKeepStill) * t;
        }

        /// <summary>The row's most (SunShafts 200%): twice picture 4's fit.</summary>
        public const double ShaftsMost = 2.0;

        /// <summary>
        /// The shafts' strength at SunShafts 1 (100%): the screen share per unit of the blurred mask (H). Fitted in the editor to
        /// picture 4's row through the trees (a grid of holes in front of the sun: tools\test-sun-glare.ps1).
        /// </summary>
        public const double ShaftGain = 73.0;

        /// <summary>The shafts' colour: the sun's own at unit luminance (full chroma: picture 4's shafts are a saturated orange).</summary>
        public static Rgb ShaftColour(Rgb sun)
        {
            double l = sun.Luminance;
            return l > 1e-9 ? sun * (1.0 / l) : new Rgb(1.0, 1.0, 1.0);
        }

        /// <summary>The fade by the sun's place on the screen (uv, 0..1 each way; the aspect: sizes in H): 0 at an edge, 1 from <see cref="ShaftEdge"/> inside.</summary>
        public static double ShaftEdgeFade(double su, double sv, double aspect)
        {
            double inside = Math.Min(Math.Min(su, 1.0 - su) * aspect, Math.Min(sv, 1.0 - sv));
            return Smooth(0.0, ShaftEdge, inside);
        }

        /// <summary>
        /// The blurred mask in OPEN SKY (nothing in front of the sun), at a distance d (H) from the sun, as the two passes sum
        /// it: dt x the sum over t = k dt (dt = reach / taps^2, t up to min(d, reach)) of e^-(d - t)/MaskRadius x e^-t/Decay.
        /// </summary>
        public static double ShaftOpen(double d)
        {
            double dt = ShaftReach / (ShaftTaps * ShaftTaps), sum = 0.0;
            int n = ShaftTaps * ShaftTaps;
            for (int k = 0; k < n; k++)
            {
                double t = k * dt;
                if (t > d)
                    break;
                sum += Math.Exp(-(d - t) / ShaftMaskRadius) * Math.Exp(-t / ShaftDecay);
            }

            return sum * dt;
        }

        /// <summary>The rays at (dx, dy) from the sun (H, v up).</summary>
        public static double Rays(double dx, double dy)
        {
            double r = Math.Sqrt(dx * dx + dy * dy);
            if (r <= RayFrom)
                return 0.0;
            double period = 360.0 / RayCount;
            double a = Math.Atan2(dy, dx) * 180.0 / Math.PI - RayAngle;
            double u = a / period + 0.5;
            double index = Math.Floor(u);
            u = u - index - 0.5;
            double d = u * period / RaySigma;
            double height = index - 3.0 * Math.Floor(index / 3.0) > 1.5 ? RayMain : RaySide;
            double envelope = Smooth(RayFrom, RayFull, r) * (1.0 - Smooth(RayFade, RayEnd, r));
            return height * envelope * Math.Exp(-0.5 * d * d);
        }

        /// <summary>A pentagon's signed distance (H), vertex up, circumradius `size`: its five edges' half-planes.</summary>
        public static double Pentagon(double x, double y, double size)
        {
            double inner = size * Math.Cos(Math.PI / 5.0);
            double d = -1e9;
            for (int i = 0; i < 5; i++)
            {
                // Outward normals: straight down, then every 72 degrees.
                double a = -Math.PI / 2.0 + i * 2.0 * Math.PI / 5.0;
                d = Math.Max(d, x * Math.Cos(a) + y * Math.Sin(a));
            }

            return d - inner;
        }

        /// <summary>The ghosts at p for the sun at s (H, v up), channel c: 0 red, 1 green, 2 blue.</summary>
        public static double Ghosts(double px, double py, double sx, double sy, int c)
        {
            double spreadSign = c == 0 ? 1.0 : c == 2 ? -1.0 : 0.0;
            double total = 0.0;

            // The pentagon, filled.
            double size = PentagonSize * (1.0 + spreadSign * PentagonSpread);
            double d = Pentagon(px - PentagonAt * sx, py - PentagonAt * sy, size);
            total += PentagonFill * (1.0 - Smooth(-PentagonEdge, PentagonEdge, d));

            // The large pentagon's outline.
            size = OutlineSize * (1.0 + spreadSign * OutlineSpread);
            d = Pentagon(px - OutlineAt * sx, py - OutlineAt * sy, size) / OutlineWidth;
            total += OutlineHeight * Math.Exp(-0.5 * d * d);

            // The arc on the sun's side: the half of the ring that faces the sun from the centre.
            double ax = px - ArcAt * sx, ay = py - ArcAt * sy;
            double ar = Math.Sqrt(ax * ax + ay * ay);
            size = ArcSize * (1.0 + spreadSign * ArcSpread);
            d = (ar - size) / ArcWidth;
            double sl = Math.Max(Math.Sqrt(sx * sx + sy * sy), 1e-4);
            double facing = (ax * sx + ay * sy) / (Math.Max(ar, 1e-6) * sl);
            total += ArcHeight * Math.Exp(-0.5 * d * d) * Smooth(-0.1, 0.4, facing);
            return total;
        }

        public static double Smooth(double a, double b, double x)
        {
            double t = Math.Max(0.0, Math.Min(1.0, (x - a) / (b - a)));
            return t * t * (3.0 - 2.0 * t);
        }

        /// <summary>
        /// The glare's share at p (each channel 0..1: what the screen blend takes of the way to white) for the sun
        /// at s, in the glare's colour (<see cref="GlareColour"/>) x the strength (<see cref="Strength"/> x the share
        /// seen); the glow at 1, the rays and the flare by their rows. s is where the shader's own projection puts the
        /// sun (SunGlare.shader's vertex stage), on the same screen as p.
        /// </summary>
        public static Rgb Added(double px, double py, double sx, double sy, Rgb colour, double strength, double rays, double flare)
        {
            double dx = px - sx, dy = py - sy;
            double common = Glow(Math.Sqrt(dx * dx + dy * dy)) + rays * Rays(dx, dy);
            return new Rgb(Unit(colour.R * (common + flare * Ghosts(px, py, sx, sy, 0)) * strength),
                           Unit(colour.G * (common + flare * Ghosts(px, py, sx, sy, 1)) * strength),
                           Unit(colour.B * (common + flare * Ghosts(px, py, sx, sy, 2)) * strength));
        }

        /// <summary>The screen blend: the picture (display linear) with the glare's share e of its way to white.</summary>
        public static Rgb Screen(Rgb picture, Rgb e)
        {
            return new Rgb(picture.R + e.R * (1.0 - picture.R), picture.G + e.G * (1.0 - picture.G), picture.B + e.B * (1.0 - picture.B));
        }

        private static double Unit(double v)
        {
            return v > 0.0 ? Math.Min(1.0, v) : 0.0;
        }

        /// <summary>
        /// How much of the sun's own colour the glare keeps (the rest white, at the same luminance): half. Not pinned
        /// by the pictures -- the pier's glow is warmer than a 30-degree sun (its excess (1.5, 0.91, 0.41) at unit
        /// luminance against the sun's (1.22, 0.97, 0.67)), the street's by its 2-degree sun near white (1, 1, 0.7)
        /// against the sun's (2.33, 0.71, 0): half keeps the low sun's glow cream rather than orange.
        /// </summary>
        public const double ColourKept = 0.5;

        /// <summary>The glare's colour from the sun's (linear): its chromaticity at unit luminance, <see cref="ColourKept"/> of it (white where it has none).</summary>
        public static Rgb GlareColour(Rgb sun)
        {
            double l = sun.Luminance;
            Rgb unit = l > 1e-9 ? sun * (1.0 / l) : new Rgb(1.0, 1.0, 1.0);
            return Rgb.Lerp(new Rgb(1.0, 1.0, 1.0), unit, ColourKept);
        }
    }
}
