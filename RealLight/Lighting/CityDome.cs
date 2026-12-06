using System;
using System.Collections.Generic;

namespace RealLight.Lighting
{
    /// <summary>
    /// PURE. The city's glow dome at night (2026-11-20, the Cinematic look's: Settings.SkyStyle; docs\cinematic\match-2026-11-20.md
    /// 3c, docs\cinematic\phase2-design.md): the city's upward light scattered ONCE by the air toward the eye -- R. H. Garstang's
    /// skyglow model in its single-scattering form ("Model for artificial night-sky illumination", PASP 98, 1986;
    /// "Night-sky brightness at observatories and sites", PASP 101, 1989). Along a direction from the eye, each emitter
    /// (a cell of lit floor area) adds area x cos(its light's angle from the vertical) / (r^2 + <see cref="Soften"/>^2) x ds,
    /// times the air's density at the step's height: Rayleigh's (<see cref="RayleighHeight"/>, the lamps' colour x
    /// lambda^-4: blue) and the aerosol's (<see cref="AerosolHeight"/>, x <see cref="AerosolWeight"/>, the lamps' own
    /// colour: warm-neutral, low). The up-cosine and the softening keep a camera inside the city finite. A panorama
    /// (<see cref="Azimuths"/> x <see cref="Elevations"/>) of that, unscaled; the level is the look's, one amplitude
    /// solved on screen (<see cref="SolveAmplitude"/>) so a reference downtown shows picture 2's dome.
    /// </summary>
    public static class CityDome
    {
        // ---- the emitters' grid (CityHeight's worker fills it) ---------------------------------------------------

        /// <summary>The grid over the whole map: cells a side, the map's width (m, centred on 0).</summary>
        public const int Cells = 64;
        public const double Width = 17280.0;

        /// <summary>A cell's centre (m) along an axis.</summary>
        public static double CellCentre(int i)
        {
            return -Width * 0.5 + (i + 0.5) * Width / Cells;
        }

        /// <summary>The cell a point (m) falls in along an axis, or -1 off the map.</summary>
        public static int CellOf(double v)
        {
            int i = (int)Math.Floor((v + Width * 0.5) / (Width / Cells));
            return i >= 0 && i < Cells ? i : -1;
        }

        /// <summary>A lit source: its floor area (m2) at a place (m; Y its base's height).</summary>
        public struct Emitter
        {
            public double X, Y, Z, Area;
        }

        // ---- downtown only (2026-11-21) -------------------------------------------------------------------------
        // The author's run of 11-20: "The dome around the city isn't really there, it's over the entire map. I'd like for the
        // downtown area to have the 'dome' only, and rural areas not to have it". Every lit floor glowed alike, so a city
        // spread over 250 cells (8.3 km2 of floors, a floor-area ratio near 0.3-0.5 almost everywhere) lit the sky all round.
        // Now each cell's light is weighted by how built up its NEIGHBOURHOOD is (the floor-area ratio over 3 x 3 cells, a
        // tent: 810 m, so one tower in a field is not a downtown) against the map's own densest neighbourhood: none under
        // DenseFrom of that peak, all of it from DenseFull (a smoothstep), and never under DenseFloor whatever the peak (a map
        // of villages has no dome). The city's light is kept: what is left is scaled up by the share taken away, at most
        // DenseGainMost times (the dome over downtown carries the city's glow; a small core in a sprawl is not blown up).

        /// <summary>A cell's ground area (m2).</summary>
        public const double CellArea = (Width / Cells) * (Width / Cells);

        /// <summary>The weight's ends as shares of the densest neighbourhood's floor-area ratio, the least floor-area ratio that ever glows, the most the kept light is scaled.</summary>
        public const double DenseFrom = 0.4, DenseFull = 0.85, DenseFloor = 0.15, DenseGainMost = 4.0;

        /// <summary>How the grid was weighted (for the log).</summary>
        public sealed class Density
        {
            public double Peak, From, Full, KeptShare, Gain, Floors;
            public int Cells, KeptCells;
            public double[] Weight;
        }

        /// <summary>Each cell's neighbourhood floor-area ratio: its floor area and its 8 neighbours' by a tent (1 2 1 x 1 2 1, / 16; off the map 0) over a cell's ground.</summary>
        public static double[] Neighbourhood(double[] area)
        {
            var near = new double[Cells * Cells];
            if (area == null)
                return near;
            for (int z = 0; z < Cells; z++)
            {
                for (int x = 0; x < Cells; x++)
                {
                    double s = 0.0;
                    for (int dz = -1; dz <= 1; dz++)
                    {
                        int zz = z + dz;
                        if (zz < 0 || zz >= Cells)
                            continue;
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int xx = x + dx;
                            if (xx < 0 || xx >= Cells)
                                continue;
                            s += (2 - Math.Abs(dx)) * (2 - Math.Abs(dz)) * Math.Max(0.0, area[zz * Cells + xx]);
                        }
                    }

                    near[z * Cells + x] = s / 16.0 / CellArea;
                }
            }

            return near;
        }

        /// <summary>The weight of a neighbourhood floor-area ratio between the ends (a smoothstep; 0 under the first).</summary>
        public static double DenseWeight(double far, double from, double full)
        {
            if (!(far > from))
                return 0.0;
            double t = Math.Min(1.0, (far - from) / Math.Max(full - from, 1e-9));
            return t * t * (3.0 - 2.0 * t);
        }

        /// <summary>The spread (Settings.CityDomeSpread) at which the ends are DenseFrom / DenseFull / DenseFloor (the 11-21 law).</summary>
        public const double DefaultSpread = 0.5;

        /// <summary>The ends for a map whose densest neighbourhood has this floor-area ratio, at the default spread.</summary>
        public static void DenseEnds(double peak, out double from, out double full)
        {
            DenseEnds(peak, DefaultSpread, out from, out full);
        }

        /// <summary>
        /// The ends at a spread s (0..1; the panel's "Dome spread"): the start's share of the peak 2 DenseFrom (1 - s), the full
        /// weight DenseFull - DenseFrom after it (at most the peak itself), the least floor-area ratio DenseFloor x min(1, 2 (1 - s)).
        /// s 0.5 = the 11-21 law (0.4 / 0.85 of the peak, never under 0.15); 0 = the densest blocks only (from 0.8 of the peak);
        /// 1 = nearly every lit area (from nothing, full at 0.45 of the peak).
        /// </summary>
        public static void DenseEnds(double peak, double spread, out double from, out double full)
        {
            double s = double.IsNaN(spread) ? DefaultSpread : Math.Max(0.0, Math.Min(1.0, spread));
            double fromShare = 2.0 * DenseFrom * (1.0 - s);
            double fullShare = Math.Min(1.0, fromShare + (DenseFull - DenseFrom));
            from = Math.Max(DenseFloor * Math.Min(1.0, 2.0 * (1.0 - s)), fromShare * peak);
            full = Math.Max(from + 0.05, fullShare * peak);
        }

        /// <summary>The grid's cells as emitters at their centres, each at its floor area's mean base height, weighted toward downtown (above).</summary>
        public static Emitter[] FromGrid(double[] area, double[] areaY)
        {
            Density unused;
            return FromGrid(area, areaY, out unused);
        }

        /// <summary>As <see cref="FromGrid(double[], double[])"/>, saying how it weighted the grid.</summary>
        public static Emitter[] FromGrid(double[] area, double[] areaY, out Density info)
        {
            return FromGrid(area, areaY, DefaultSpread, out info);
        }

        /// <summary>As <see cref="FromGrid(double[], double[])"/> at a spread (<see cref="DenseEnds(double, double, out double, out double)"/>).</summary>
        public static Emitter[] FromGrid(double[] area, double[] areaY, double spread, out Density info)
        {
            var list = new List<Emitter>();
            info = new Density { Weight = new double[Cells * Cells] };
            if (area == null)
                return list.ToArray();

            double[] near = Neighbourhood(area);
            double peak = 0.0, total = 0.0, kept = 0.0;
            for (int i = 0; i < near.Length; i++)
            {
                if (area[i] > 0.0)
                {
                    peak = Math.Max(peak, near[i]);
                    total += area[i];
                    info.Cells++;
                }
            }

            double from, full;
            DenseEnds(peak, spread, out from, out full);
            for (int i = 0; i < near.Length; i++)
            {
                if (!(area[i] > 0.0))
                    continue;
                double w = DenseWeight(near[i], from, full);
                info.Weight[i] = w;
                kept += area[i] * w;
                if (w > 0.0)
                    info.KeptCells++;
            }

            double gain = kept > 0.0 ? Math.Min(DenseGainMost, total / kept) : 0.0;
            info.Peak = peak;
            info.From = from;
            info.Full = full;
            info.Floors = total;
            info.KeptShare = total > 0.0 ? kept / total : 0.0;
            info.Gain = gain;
            for (int z = 0; z < Cells; z++)
            {
                for (int x = 0; x < Cells; x++)
                {
                    int i = z * Cells + x;
                    double a = area[i], w = info.Weight[i];
                    if (a > 0.0 && w > 0.0)
                        list.Add(new Emitter { X = CellCentre(x), Z = CellCentre(z), Y = areaY[i] / a, Area = a * w * gain });
                }
            }

            return list.ToArray();
        }

        /// <summary>
        /// The grid as text for the detailed log, north (+z) up: ' ' no floors, '.' floors that do not glow, '1'..'9' the
        /// weight in ninths (rounded up), '#' the cell the eye stands in (when on the map).
        /// </summary>
        public static string[] Map(double[] area, Density info, double eyeX, double eyeZ)
        {
            var rows = new string[Cells];
            int ex = CellOf(eyeX), ez = CellOf(eyeZ);
            var row = new char[Cells];
            for (int z = Cells - 1; z >= 0; z--)
            {
                for (int x = 0; x < Cells; x++)
                {
                    int i = z * Cells + x;
                    double w = info != null && info.Weight != null ? info.Weight[i] : 0.0;
                    char c = area == null || !(area[i] > 0.0) ? ' ' : w > 0.0 ? (char)('0' + Math.Max(1, Math.Min(9, (int)Math.Ceiling(w * 9.0)))) : '.';
                    row[x] = x == ex && z == ez ? '#' : c;
                }

                rows[Cells - 1 - z] = new string(row);
            }

            return rows;
        }

        // ---- the law ---------------------------------------------------------------------------------------------

        /// <summary>The air's scale heights (m): Rayleigh's and the aerosol's (a city's haze).</summary>
        public const double RayleighHeight = 8000.0, AerosolHeight = 1200.0;

        /// <summary>The aerosol against Rayleigh near the ground: 1, fitted ON SCREEN (through the night chain the probe's scene-linear 9 left the shape 0.55 stop rms off; 1: 0.07).</summary>
        public const double AerosolWeight = 1.0;

        /// <summary>The softening of 1 / r^2 (m): no emitter closer than this (a cell is 270 m).</summary>
        public const double Soften = 150.0;

        /// <summary>The ray's steps: from this far (m), growing geometrically to <see cref="Reach"/> in <see cref="Steps"/>.</summary>
        public const double Start = 50.0, Reach = 120000.0;
        public const int Steps = 64;

        /// <summary>
        /// The lamps' colour (shares) and Rayleigh's lambda^-4 by channel (612 / 549 / 465 nm against 549). Was picture 2's
        /// last band over the skyline, .32/.35/.33 (the scattered light .17/.29/.53 for the picture's .16/.30/.54); 2026-11-22
        /// warmer (the author, with four more night reference pictures: "the glow around the city ... a tiny bit warmer than
        /// ours"; their skies over the skyline .30-.33 red, docs\cinematic\night1122\reference-sky.txt): a city of sodium and white
        /// lamps (.36/.35/.29), .34/.35/.31: the whole way left the dome under picture 2's blue by 0.08 rms.
        /// </summary>
        public static readonly double[] Lamp = { 0.34, 0.35, 0.31 };
        public static readonly double[] Scatter = { 0.647, 1.0, 1.944 };

        /// <summary>
        /// The glow along (dx, dy, dz) (unit) from the eye: Rayleigh's and the aerosol's sums. <paramref name="ground"/>: the
        /// height (m) the air's density is 1 at.
        /// </summary>
        public static void Integrate(Emitter[] e, double ex, double ey, double ez, double dx, double dy, double dz, double ground,
                                     out double ray, out double mie)
        {
            ray = 0.0;
            mie = 0.0;
            if (e == null || e.Length == 0)
                return;
            double growth = Math.Pow(Reach / Start, 1.0 / Steps);
            double s = Start, soft2 = Soften * Soften;
            for (int k = 0; k < Steps; k++)
            {
                double ds = s * (growth - 1.0);
                double mid = s + 0.5 * ds;
                double px = ex + dx * mid, py = ey + dy * mid, pz = ez + dz * mid;
                double h = Math.Max(0.0, py - ground);
                double dr = Math.Exp(-h / RayleighHeight), dm = Math.Exp(-h / AerosolHeight);
                double sum = 0.0;
                for (int i = 0; i < e.Length; i++)
                {
                    double qx = px - e[i].X, qy = py - e[i].Y, qz = pz - e[i].Z;
                    if (qy <= 0.0)
                        continue;
                    double r2 = qx * qx + qy * qy + qz * qz + soft2;
                    sum += e[i].Area * qy / (r2 * Math.Sqrt(r2));
                }

                ray += sum * dr * ds;
                mie += sum * dm * ds;
                s += ds;
            }
        }

        /// <summary>The glow's colour (unscaled, scene) from the two sums.</summary>
        public static Rgb Colour(double ray, double mie)
        {
            return new Rgb(Lamp[0] * (Scatter[0] * ray + AerosolWeight * mie), Lamp[1] * (Scatter[1] * ray + AerosolWeight * mie),
                           Lamp[2] * (Scatter[2] * ray + AerosolWeight * mie));
        }

        // ---- the panorama ----------------------------------------------------------------------------------------

        /// <summary>The panorama's azimuths (+1 column repeating the first: no wrap mode needed) and elevations (rows by sqrt(sine)).</summary>
        public const int Azimuths = 64, Elevations = 16;

        /// <summary>Redone when the eye has moved this far (m) or its height by this share, or the emitters changed; eased in over <see cref="EaseSeconds"/>.</summary>
        public const double MoveStep = 200.0, HeightStep = 0.15, EaseSeconds = 1.0;

        /// <summary>A built panorama: (Azimuths + 1) x Elevations colours, row-major from the horizon up; where it was seen from.</summary>
        public sealed class Panorama
        {
            public Rgb[] Texels;
            public double EyeX, EyeY, EyeZ;
            public int Emitters;
            public double Ms;

            /// <summary>How the grid was weighted toward downtown (null: built from emitters given as they are).</summary>
            public Density Density;
        }

        /// <summary>The direction (unit) of the texel (az, el): az the azimuth's index (0..Azimuths), el the row (0..Elevations-1).</summary>
        public static double[] TexelDirection(int az, int el)
        {
            double a = 2.0 * Math.PI * az / Azimuths;
            double t = (double)el / (Elevations - 1);
            double sine = t * t;
            double c = Math.Sqrt(Math.Max(0.0, 1.0 - sine * sine));
            return new[] { c * Math.Sin(a), sine, c * Math.Cos(a) };
        }

        /// <summary>The panorama seen from the eye (m); <paramref name="ground"/> as <see cref="Integrate"/>. Thread-safe (a worker's).</summary>
        public static Panorama Build(Emitter[] e, double ex, double ey, double ez, double ground)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            int w = Azimuths + 1;
            var texels = new Rgb[w * Elevations];
            for (int el = 0; el < Elevations; el++)
            {
                for (int az = 0; az < Azimuths; az++)
                {
                    double[] d = TexelDirection(az, el);
                    double ray, mie;
                    Integrate(e, ex, ey, ez, d[0], d[1], d[2], ground, out ray, out mie);
                    texels[el * w + az] = Colour(ray, mie);
                }

                texels[el * w + Azimuths] = texels[el * w];
            }

            return new Panorama { Texels = texels, EyeX = ex, EyeY = ey, EyeZ = ez, Emitters = e != null ? e.Length : 0, Ms = watch.Elapsed.TotalMilliseconds };
        }

        /// <summary>
        /// The panorama read along a direction (unit) as the shader's bilinear read does: u by the azimuth atan2(x, z) over
        /// the texel centres, v by sqrt(sine); under the horizon the horizon's row faded out over NightSky.BelowFade.
        /// </summary>
        public static Rgb Sample(Rgb[] texels, double[] d)
        {
            if (texels == null)
                return Rgb.Zero;
            int w = Azimuths + 1;
            double u = Math.Atan2(d[0], d[2]) / (2.0 * Math.PI);
            u -= Math.Floor(u);
            double fu = u * Azimuths;
            double fv = Math.Sqrt(Math.Max(0.0, Math.Min(1.0, d[1]))) * (Elevations - 1);
            int u0 = Math.Min(Azimuths - 1, (int)Math.Floor(fu)), v0 = Math.Min(Elevations - 2, (int)Math.Floor(fv));
            double tu = fu - u0, tv = fv - v0;
            Rgb a = Rgb.Lerp(texels[v0 * w + u0], texels[v0 * w + u0 + 1], tu);
            Rgb b = Rgb.Lerp(texels[(v0 + 1) * w + u0], texels[(v0 + 1) * w + u0 + 1], tu);
            Rgb c = Rgb.Lerp(a, b, tv);
            if (d[1] < 0.0)
            {
                double t = Math.Max(0.0, Math.Min(1.0, (d[1] + NightSky.BelowFade) / NightSky.BelowFade));
                c = c * (t * t * (3.0 - 2.0 * t));
            }

            return c;
        }

        /// <summary>
        /// The hand-over between panoramas (CityGlowDome's textures follow it): the one shown becomes the old, the new one
        /// eases in over <see cref="EaseSeconds"/>; the FIRST of a night eases in from nothing (old = black): no pop.
        /// </summary>
        public sealed class Handover
        {
            public Rgb[] Old, Latest;
            public double From = double.NegativeInfinity;

            /// <summary>The latest's share at time <paramref name="now"/> (s).</summary>
            public double Ease(double now)
            {
                return Latest == null ? 0.0 : Math.Max(0.0, Math.Min(1.0, (now - From) / EaseSeconds));
            }

            /// <summary>A new panorama taken up at <paramref name="now"/>: the old one is what was shown (black for the first).</summary>
            public void TakeUp(Rgb[] texels, double now)
            {
                Old = Latest ?? new Rgb[texels.Length];
                Latest = texels;
                From = now;
            }

            /// <summary>Forgotten: the next one is a first again (eased in from black).</summary>
            public void Reset()
            {
                Old = Latest = null;
                From = double.NegativeInfinity;
            }

            /// <summary>What the shader reads along d at <paramref name="now"/>: lerp(old, latest, ease).</summary>
            public Rgb At(double[] d, double now)
            {
                if (Latest == null)
                    return Rgb.Zero;
                return Rgb.Lerp(Sample(Old, d), Sample(Latest, d), Ease(now));
            }
        }

        /// <summary>Whether the eye has moved enough from where the panorama was seen from to build it again.</summary>
        public static bool Moved(Panorama p, double ex, double ey, double ez)
        {
            if (p == null)
                return true;
            double dx = ex - p.EyeX, dz = ez - p.EyeZ;
            return dx * dx + dz * dz > MoveStep * MoveStep || Math.Abs(ey - p.EyeY) > HeightStep * Math.Max(50.0, Math.Abs(p.EyeY));
        }

        // ---- the level: one amplitude on screen ------------------------------------------------------------------

        /// <summary>
        /// Picture 2's dome (column x 740): its excess over the far sky on screen at these heights (deg; the probe's best lens,
        /// vfov 55, 1125 rows: px / 1125 x 55).
        /// </summary>
        public static readonly double[] ProfileElevation = { 1.47, 4.40, 7.33, 10.27, 13.20, 16.13, 19.07, 22.00, 24.93, 27.87 };
        public static readonly double[] ProfileExcess = { 0.066, 0.033, 0.0185, 0.0117, 0.0078, 0.0052, 0.0039, 0.0030, 0.0021, 0.0016 };

        /// <summary>The reference downtown: a Gaussian of floor-area ratio <see cref="ReferenceFar"/> at its centre, sigma <see cref="ReferenceSigma"/> (m), <see cref="ReferenceDistance"/> off, the eye <see cref="ReferenceEye"/> m up.</summary>
        public const double ReferenceFar = 2.0, ReferenceSigma = 1000.0, ReferenceDistance = 8000.0, ReferenceEye = 30.0;

        /// <summary>A Gaussian city (floor-area ratio <paramref name="far"/> at its centre, sigma, m) at (cx, cz) as emitters on a 17 x 17 grid out to 3 sigma (0.375 sigma apart: near a cell's 270 m for a downtown), its floor area summing to far x 2 pi sigma^2.</summary>
        public static Emitter[] Gaussian(double cx, double cz, double far, double sigma)
        {
            var list = new List<Emitter>();
            double total = far * 2.0 * Math.PI * sigma * sigma, wsum = 0.0;
            const int n = 17;
            const double step = 0.375;
            var w = new double[n * n];
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                {
                    double u = (i - n / 2) * step, v = (j - n / 2) * step;
                    w[i * n + j] = Math.Exp(-0.5 * (u * u + v * v));
                    wsum += w[i * n + j];
                }

            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                    list.Add(new Emitter { X = cx + (i - n / 2) * step * sigma, Z = cz + (j - n / 2) * step * sigma, Y = 0.0, Area = total * w[i * n + j] / wsum });
            return list.ToArray();
        }

        private static Rgb[] _reference;

        /// <summary>The reference downtown's glow (unscaled) at <see cref="ProfileElevation"/>, looking at it (worked out once).</summary>
        public static Rgb[] ReferenceProfile()
        {
            if (_reference != null)
                return _reference;
            Emitter[] city = Gaussian(0.0, ReferenceDistance, ReferenceFar, ReferenceSigma);
            var r = new Rgb[ProfileElevation.Length];
            for (int i = 0; i < r.Length; i++)
            {
                double e = ProfileElevation[i] * Math.PI / 180.0, ray, mie;
                Integrate(city, 0.0, ReferenceEye, 0.0, 0.0, Math.Sin(e), Math.Cos(e), 0.0, out ray, out mie);
                r[i] = Colour(ray, mie);
            }

            _reference = r;
            return r;
        }

        /// <summary>
        /// The amplitude that puts the reference downtown on picture 2's dome ON SCREEN through this chain: the excess
        /// Shown(base + k x glow) - Shown(base) over the navy base (its knots for this chain), its mean log against the
        /// picture's 0 (bisection on ln k). <paramref name="rms"/>: the shape's rms in stops left at that amplitude.
        /// </summary>
        public static double SolveAmplitude(NightSky.Chain chain, NightSky.Knots navy, out double rms)
        {
            Rgb[] glow = ReferenceProfile();
            var bases = new Rgb[glow.Length];
            var shownBase = new double[glow.Length];
            for (int i = 0; i < glow.Length; i++)
            {
                bases[i] = NightSky.At(navy, Math.Sin(ProfileElevation[i] * Math.PI / 180.0));
                shownBase[i] = NightSky.Shown(bases[i], chain).Luminance;
            }

            double lo = Math.Log(1e-12), hi = Math.Log(1e6);
            for (int it = 0; it < 80; it++)
            {
                double mid = 0.5 * (lo + hi);
                if (MeanLog(glow, bases, shownBase, chain, Math.Exp(mid)) < 0.0)
                    lo = mid;
                else
                    hi = mid;
            }

            double k = Math.Exp(0.5 * (lo + hi));
            double m = MeanLog(glow, bases, shownBase, chain, k), s = 0.0;
            for (int i = 0; i < glow.Length; i++)
            {
                double l = Excess(glow[i], bases[i], shownBase[i], chain, k) - Math.Log(ProfileExcess[i], 2) - m;
                s += l * l;
            }

            rms = Math.Sqrt(s / glow.Length);
            return k;
        }

        private static double Excess(Rgb glow, Rgb b, double shownBase, NightSky.Chain chain, double k)
        {
            double e = NightSky.Shown(b + glow * k, chain).Luminance - shownBase;
            return Math.Log(Math.Max(e, 1e-12), 2);
        }

        private static double MeanLog(Rgb[] glow, Rgb[] bases, double[] shownBase, NightSky.Chain chain, double k)
        {
            double m = 0.0;
            for (int i = 0; i < glow.Length; i++)
                m += Excess(glow[i], bases[i], shownBase[i], chain, k) - Math.Log(ProfileExcess[i], 2);
            return m / glow.Length;
        }
    }
}
