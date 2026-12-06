using System;

namespace RealLight.Lighting
{
    /// <summary>
    /// How much of Volumetric Weather's clouds along the sun's line has faded into the distance by going
    /// see-through (2026-11-15, the author: "with curved clouds to the horizon, at sunset the sun is
    /// rendering ahead of the clouds"). PURE (tools/test-light.ps1).
    /// </summary>
    /// <remarks>
    /// VW draws a cloud far away as `presence` of it (CloudMedia CloudPresence: flat clouds fade to
    /// nothing at the march's end, curved ones into a 60% haze over 30 km), and under Light and Shade's sky
    /// it lets the sky behind through the rest ("the far clouds let it all through, nothing painted",
    /// VW's log; FinishClouds: a = T + (1 - T)(1 - presence)(1 - paint)). The frame's alpha -- the cover
    /// Light and Shade reads (RealLight/SkyCover) -- is then (1 - T) x (1 - faded), and the sun, drawn after
    /// the clouds through what they leave (Sky.shader passes 1 and 3, SunGlare.shader), showed through
    /// that faded share: 60% of the disc through a solid cloud at the horizon. The haze in front of a
    /// cloud is light scattered into the view; it never lets the sun's beam through the cloud. So the
    /// sun's three readers divide the cover by (1 - faded) (SunCover.cginc RLSunCover, at most x
    /// 1 / <see cref="LeastKept"/>), and the picture's grading keeps the cover as it is (the faded share
    /// IS sky in the picture).
    /// The ray's maths mirrors VW's shader (CloudRaymarchPass.cginc's slab and CurvedSlab, CloudMedia's
    /// CloudPresence; VW 1.5.3, read 2026-11-15), with the values read from the material it draws with
    /// (<see cref="CloudCover.ReadLayer"/>): change it when VW changes those.
    /// </remarks>
    public static class CloudFade
    {
        /// <summary>The haze curved clouds fade into at most (CloudPresence's 0.6, VW's CurvedClouds.Haze).</summary>
        public const double Haze = 0.6;

        /// <summary>Past the curved ground's horizon the clouds go, softly, from here to there (m; VW's CurvedClouds.BelowFrom / BelowReach).</summary>
        public const double BelowFrom = 1000000.0, BelowReach = 2000000.0;

        /// <summary>The share of the cover at most taken as faded: the cover x 4 at most (the shader's floor, SunCover.cginc).</summary>
        public const double LeastKept = 0.25;

        /// <summary>Volumetric Weather's cloud layer as its material holds it.</summary>
        public struct Layer
        {
            /// <summary>_Curve.x: 1 / 2R' per metre; 0 = flat.</summary>
            public double Curve;
            /// <summary>_CloudBottom, _CloudTop (m).</summary>
            public double Bottom, Top;
            /// <summary>_MaxDistance: the march's end (m).</summary>
            public double Reach;
            /// <summary>_CurveFade.x: how much of the far sky's haze there is (0 = the flat fade); .y: 1 / the haze's length (per m); .w: the map's edge (m, 0 = every ray stops at the ground).</summary>
            public double CurveShare, InverseHaze, MapEdge;
            /// <summary>_NightOpacity, _CloudExtent (m), _EdgeStart (a share of the extent).</summary>
            public double NightOpacity, Extent, EdgeStart;
            /// <summary>_SkyGlowMode.x: how much of the faded share VW paints with the game's sky (0 under Light and Shade's sky).</summary>
            public double Paint;
        }

        /// <summary>How much of a cloud t metres along the ray VW draws (CloudMedia CloudPresence).</summary>
        public static double Presence(Layer l, double t)
        {
            double fade = Sat(1.0 - t / Math.Max(l.Reach, 1e-6));
            fade *= fade;
            if (l.CurveShare > 0.0)
            {
                double haze = 1.0 - Haze * (1.0 - Math.Exp(-t * l.InverseHaze));
                haze *= 1.0 - Smooth(BelowFrom, BelowReach, t);
                fade += (haze - fade) * l.CurveShare;
            }

            double edge = 1.0 - Smooth(l.EdgeStart, 1.0, t / Math.Max(l.Extent, 1.0));
            return fade + (Math.Max(fade, edge) - fade) * l.NightOpacity;
        }

        /// <summary>Where a ray from eye along dir enters the layer, as VW's shader finds it (flat, or CurvedSlab); false when it never does.</summary>
        public static bool Enter(Layer l, double ox, double oy, double oz, double dx, double dy, double dz, out double enter)
        {
            double from, to;
            if (l.Curve > 0.0)
            {
                double k = l.Curve;
                double a = Math.Max(k * (dx * dx + dz * dz), 1e-14);
                double b = dy + 2.0 * k * (ox * dx + oz * dz);
                double h0 = oy + k * (ox * ox + oz * oz);
                double top1, top2, base1, base2, ground1, ground2;
                Roots(a, b, h0 - l.Top, out top1, out top2);
                Roots(a, b, h0 - l.Bottom, out base1, out base2);
                Roots(a, b, h0, out ground1, out ground2);

                from = h0 < l.Bottom ? base2 : (h0 < l.Top ? 0.0 : top1);
                to = top2;
                if (base1 > from)
                    to = Math.Min(to, base1);
                bool stopped = ground1 > 0.0 && ground1 < from;
                if (stopped && l.MapEdge > 0.0)
                {
                    double down = oy / Math.Max(-dy, 1e-6);
                    stopped = Math.Max(Math.Abs(ox + dx * down), Math.Abs(oz + dz * down)) < l.MapEdge;
                }
                if (top2 <= 0.0 || stopped)
                    to = from;
            }
            else
            {
                double y = Math.Abs(dy) < 1e-4 ? (dy < 0.0 ? -1e-4 : 1e-4) : dy;
                double tA = (l.Bottom - oy) / y;
                double tB = (l.Top - oy) / y;
                from = Math.Min(tA, tB);
                to = Math.Max(tA, tB);
            }

            enter = Math.Max(from, 0.0);
            return Math.Min(to, l.Reach) > enter;
        }

        /// <summary>
        /// The share of the cloud along the sun's line that VW lets the sky through (0 where the ray never
        /// meets the layer): (1 - presence) x (1 - paint). An upper bound where VW also holds back the
        /// game's glow (paint above 0, the game's sky only): the sun then hides a little more, never less.
        /// </summary>
        /// Curved clouds only, x their far sky's share (CurveShare): flat clouds' fade to nothing at the
        /// march's end is where their field ends, and the sun there stays as it was (the author liked it).
        public static double FadedShare(Layer l, double ox, double oy, double oz, double dx, double dy, double dz)
        {
            double t;
            if (l.Curve <= 0.0 || l.CurveShare <= 0.0 || !Enter(l, ox, oy, oz, dx, dy, dz, out t))
                return 0.0;
            double share = (1.0 - Sat(Presence(l, t))) * (1.0 - Sat(l.Paint)) * Sat(l.CurveShare);
            return Sat(share);
        }

        /// <summary>The cover the sun's beam meets, from the cover the frame holds: as SunCover.cginc RLSunCover.</summary>
        public static double SunCover(double cover, double faded)
        {
            return Sat(Sat(cover) / Math.Max(1.0 - Sat(faded), LeastKept));
        }

        // VW's CurveRoots: a t^2 + b t + c = 0, the smaller first, in the stable form; 1e10 both when none.
        private static void Roots(double a, double b, double c, out double t1, out double t2)
        {
            double disc = b * b - 4.0 * a * c;
            if (disc < 0.0)
            {
                t1 = t2 = 1e10;
                return;
            }
            double q = -0.5 * (b + (b >= 0.0 ? 1.0 : -1.0) * Math.Sqrt(disc));
            q = b >= 0.0 ? Math.Min(q, -1e-12) : Math.Max(q, 1e-12);
            double r1 = c / q, r2 = q / a;
            t1 = Math.Min(r1, r2);
            t2 = Math.Max(r1, r2);
        }

        private static double Sat(double x)
        {
            return x < 0.0 ? 0.0 : (x > 1.0 ? 1.0 : x);
        }

        // HLSL's smoothstep; a = b gives the step at a.
        private static double Smooth(double a, double b, double x)
        {
            if (b <= a)
                return x >= a ? 1.0 : 0.0;
            double s = Sat((x - a) / (b - a));
            return s * s * (3.0 - 2.0 * s);
        }
    }
}
