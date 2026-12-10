using System;

namespace RealLight.Lighting
{
    /// <summary>
    /// PURE. "Real materials" (step 8 of the overhaul, 2026-10-25): what a real surface reflects
    /// that the game's never does -- the specular layer of a dielectric (paint, plaster, brick,
    /// concrete, asphalt, leaves: about 4% at normal view, more toward grazing), of the sky and of
    /// the sun, with the diffuse giving up what it reflects. RealLight/Materials draws it after the
    /// game's final pass (<see cref="MaterialLayer"/>); this is its arithmetic, the same per pixel.
    /// </summary>
    /// <remarks>
    /// WHY AFTER THE FINAL PASS (the D3D11 disassembly of Custom/Buildings/Building/Default, 2026-10-25):
    /// the game's final pass is colour = (light + SH) x (albedo (1 - W k)^2 + R + floors + light.a x
    /// sp) + R + floors + emissive, with sp = 0.5 max(W k, s), s = 1 - _XYSMap.b the asset's specular
    /// map and W the rain. A matte surface (s = 0, dry) has NO term that is not x albedo: nothing in
    /// the light buffer can give it an uncoloured reflection. Its base pass writes max(32 (s ...)^2,
    /// 1) into the 8-bit normals buffer's alpha, so every pixel's specular power reads 1 (Unity's
    /// exponent 128): no per-pixel material survives into the lighting either. So the layer is one
    /// roughness for every surface (CS1's assets carry none), drawn over every surface the game's
    /// shaders light (buildings, roads, terrain, trees, props, vehicles); the game's own reflection
    /// and highlight stay on its shiny materials (s), as it drew them.
    ///
    /// THE MODEL, all documented: GGX microfacets (Walter, Marschner, Li, Torrance 2007) with the
    /// height-correlated Smith visibility (Heitz 2014, as Filament writes it), Schlick's Fresnel (1994)
    /// from F0 = 0.04 (n = 1.5); the environment by the split sum (Karis 2013), its DFG term integrated
    /// for this very lobe (<see cref="AlbedoTable"/>: the sky's reflection and the sun's highlight are
    /// one BRDF), the sky from Light and Shade's own reflection cube (<see cref="ReflectionCube"/>, its gain divided out) at Unity's mip for the
    /// roughness; specular occlusion from the shade by pixel's open share (Lagarde and de Rousiers
    /// 2014), the hidden part reflecting the city instead (<see cref="Reflection.City"/>); the sun's
    /// own shadow, without the share a shadow strength under 1 lets through (a lit highlight in a
    /// shadow is no shadow's leak); the diffuse x (1 - the layer's albedo): what is reflected is not
    /// also scattered.
    /// </remarks>
    public static class Materials
    {
        /// <summary>A dielectric's reflectance at normal incidence: ((n - 1) / (n + 1))^2 for n = 1.5.</summary>
        public const double F0 = 0.04;

        /// <summary>Unity's UNITY_SPECCUBE_LOD_STEPS: the cube's mip at roughness 1.</summary>
        public const double MipSteps = 6.0;

        /// <summary>Normal and view this close to perpendicular are taken as this (the 8-bit normals' noise).</summary>
        public const double LeastCosine = 1e-4;

        /// <summary>The albedo table's entries, over the square root of n.v (finer toward grazing).</summary>
        public const int AlbedoSize = 32;

        /// <summary>Half vectors drawn per entry of the albedo table.</summary>
        public const int AlbedoSamples = 1024;

        /// <summary>
        /// The layer's directional albedo by n.v for this roughness -- what it reflects of a uniform sky,
        /// the split sum's DFG term for F0 -- integrated for this very lobe (<see cref="Sun"/>: GGX,
        /// height-correlated Smith, Schlick) by importance sampling the half vector (Karis 2013's
        /// IntegrateBRDF, Hammersley points): entry i at n.v = (i / (size - 1))^2. Karis's analytic fit
        /// of 2014 is not used: it is UE4's separable Smith's and falls to half of this lobe's at
        /// grazing for a city's roughness (70%, n.v 0.05: 0.051 against 0.110), where the sheen is.
        /// </summary>
        public static double[] AlbedoTable(double roughness)
        {
            double alpha = Alpha(roughness);
            var table = new double[AlbedoSize];
            for (int e = 0; e < AlbedoSize; e++)
            {
                double t = (double)e / (AlbedoSize - 1);
                double nv = Math.Max(t * t, LeastCosine);
                double sv = Math.Sqrt(1.0 - nv * nv);
                double sum = 0.0;
                for (int i = 0; i < AlbedoSamples; i++)
                {
                    double u = (i + 0.5) / AlbedoSamples;
                    double phi = 2.0 * Math.PI * RadicalInverse(i);
                    double ch = Math.Sqrt((1.0 - u) / (1.0 + (alpha * alpha - 1.0) * u));
                    double sh = Math.Sqrt(Math.Max(0.0, 1.0 - ch * ch));
                    // The view in the x-y plane, the normal up: v.h and the light's n.l.
                    double vh = sv * sh * Math.Cos(phi) + nv * ch;
                    double nl = 2.0 * vh * ch - nv;
                    if (nl <= 0.0 || vh <= 0.0)
                        continue;
                    // D Vis F n.l over the half vector's pdf D n.h / (4 v.h).
                    sum += Visibility(nl, nv, alpha) * Fresnel(vh) * nl * 4.0 * vh / ch;
                }
                table[e] = sum / AlbedoSamples;
            }
            return table;
        }

        /// <summary>The smoothest surface the normals' alpha can say (PROTOTYPE: the material by pixel).</summary>
        public const double SmoothestChannel = 0.1;

        /// <summary>
        /// The channel has three bands of a sixth, from alpha 1 down: a dielectric, bare metal, lacquer (RLSurface.cginc);
        /// roughness 1 down to the smoothest fills this much of a band, the rest keeps them apart.
        /// </summary>
        public const double ChannelSpan = 0.16;

        /// <summary>
        /// The normals' alpha as a surface's roughness (PROTOTYPE, read by RealLight/Materials): under 0.5
        /// a thin surface, as ever; 1 a surface that says nothing (what every game shader writes);
        /// between, 1 is roughness 1 and 0.5 the smoothest.
        /// </summary>
        public static double ChannelRoughness(double alpha)
        {
            double x = 1.0 - alpha;
            double kind = Math.Floor(Math.Min(x, 0.4999) * 6.0);
            return 1.0 - (1.0 - SmoothestChannel) * Clamp01((x - kind / 6.0) / ChannelSpan);
        }

        /// <summary>The normals' alpha that says this roughness (<see cref="ChannelRoughness"/>'s inverse).</summary>
        public static double ChannelAlpha(double roughness)
        {
            return 1.0 - ChannelSpan * Clamp01((1.0 - roughness) / (1.0 - SmoothestChannel));
        }

        /// <summary>
        /// <see cref="AlbedoTable"/> at eight roughnesses from <see cref="SmoothestChannel"/> to 1, one
        /// after the other (RealLight/Materials' _RLMatGrid): a surface's own roughness reads between them.
        /// </summary>
        public static double[] AlbedoGrid()
        {
            var grid = new double[8 * AlbedoSize];
            for (int i = 0; i < 8; i++)
                AlbedoTable(SmoothestChannel + (1.0 - SmoothestChannel) * i / 7.0).CopyTo(grid, i * AlbedoSize);
            return grid;
        }

        /// <summary>The table at this cosine, linear between its entries (as RealLight/Materials reads it).</summary>
        public static double Albedo(double[] table, double nv)
        {
            double t = Math.Sqrt(Clamp01(nv)) * (table.Length - 1);
            int i = Math.Min((int)Math.Floor(t), table.Length - 2);
            return table[i] + (table[i + 1] - table[i]) * (t - i);
        }

        /// <summary>GGX's distribution at this cosine of the half vector, alpha = roughness^2.</summary>
        public static double Distribution(double nh, double alpha)
        {
            double a2 = alpha * alpha;
            double d = nh * nh * (a2 - 1.0) + 1.0;
            return a2 / (Math.PI * d * d);
        }

        /// <summary>The height-correlated Smith visibility, G / (4 n.l n.v) (Heitz 2014).</summary>
        public static double Visibility(double nl, double nv, double alpha)
        {
            double a2 = alpha * alpha;
            double gv = nl * Math.Sqrt(nv * nv * (1.0 - a2) + a2);
            double gl = nv * Math.Sqrt(nl * nl * (1.0 - a2) + a2);
            return 0.5 / Math.Max(gv + gl, 1e-9);
        }

        /// <summary>Schlick's Fresnel at this cosine of the light to the half vector.</summary>
        public static double Fresnel(double lh)
        {
            double m = 1.0 - Clamp01(lh);
            return F0 + (1.0 - F0) * m * m * m * m * m;
        }

        /// <summary>
        /// The sun's highlight: what times the sun's light colour (as the lighting pass gets it, the
        /// engine's E / pi) a lit surface reflects toward the eye -- pi D Vis F n.l. n, v, l unit
        /// vectors (v toward the eye, l toward the sun).
        /// </summary>
        public static double Sun(double[] n, double[] v, double[] l, double roughness)
        {
            double nl = Dot(n, l);
            if (nl <= 0.0)
                return 0.0;

            double nv = Math.Max(Dot(n, v), LeastCosine);
            double[] h = Normalize(new[] { l[0] + v[0], l[1] + v[1], l[2] + v[2] });
            double alpha = Alpha(roughness);
            return Math.PI * Distribution(Math.Max(Dot(n, h), 0.0), alpha) * Visibility(nl, nv, alpha) * Fresnel(Dot(l, h)) * nl;
        }

        /// <summary>
        /// The share of the sky's reflection that is not hidden (Lagarde and de Rousiers 2014, from the
        /// open share of the hemisphere, an ambient occlusion): about the open share at a city's roughness.
        /// </summary>
        /// <summary>
        /// Green over its brightest other channel, as a share of green, from which a pixel of the ground
        /// counts as grass, and where it fully does (the picture after the final pass: grass about 0.2,
        /// asphalt, concrete, soil and sand under 0 in daylight).
        /// </summary>
        public const double GrassFrom = 0.03, GrassFull = 0.12;

        /// <summary>The share of the ground glint grass keeps (real grass hides its lit blades from a viewer facing the sun).</summary>
        public const double GrassKeep = 0.25;

        /// <summary>
        /// The ground glint's share at a pixel of this colour (RealLight/Materials pass 1, from the picture's
        /// half-size copy): 1 on grey, warm and blue ground, <see cref="GrassKeep"/> on green.
        /// </summary>
        public static double GroundKeep(double r, double g, double b)
        {
            double excess = (g - Math.Max(r, b)) / Math.Max(g, 1e-5);
            double t = Clamp01((excess - GrassFrom) / (GrassFull - GrassFrom));
            return 1.0 - (1.0 - GrassKeep) * t * t * (3.0 - 2.0 * t);
        }

        /// <summary>
        /// The normals' alpha Light and Shade's own tree shaders write (Performance's TreeInstance and TreeBillboard),
        /// where the game's trees write 0: still under 0.5, a thin surface to every pass that reads it (light
        /// through leaves, the shade by pixel, the lamps, the ground grade). The tree test (<see cref="IsTree"/>)
        /// does not need it: in the normal view only trees write under 0.5 (2026-12-02, the game's INFOMODE_OFF
        /// programs read: terrain 1, roads, props, vehicles and buildings max(.., 1) = 1, grass none, wires their
        /// coverage; Volumetric Weather's tree ports 0 as the game's). The 12-01 belief that the ground writes 0
        /// was wrong.
        /// </summary>
        public const double TreeMark = 0.25;

        /// <summary>
        /// The share of the sun's glints a tree keeps (the layer's highlight, pass 0, and the ground glint, pass 1,
        /// which trees drawn over terrain take: they leave the ground's stencil bit as it was). The author,
        /// 2026-12-01: "on Trees, they are washing out their colors ... the % of glint should be minimal".
        /// </summary>
        public const double TreeKeep = 0.1;

        /// <summary>
        /// A tree's pixel: its normals' alpha under 0.5 (2026-12-02). Every tree: the game's and Volumetric
        /// Weather's (0), Light and Shade's (<see cref="TreeMark"/>); also a wire's thin edge (its coverage), which
        /// keeping the small share does no harm. Light and Shade is off in info views, where every game shader writes 0.
        /// </summary>
        public static bool IsTree(double normalsAlpha)
        {
            return normalsAlpha < 0.5;
        }

        /// <summary>The share of the sun's glints a pixel with this normals' alpha keeps: <see cref="TreeKeep"/> on a tree, else 1.</summary>
        public static double GlintKeep(double normalsAlpha)
        {
            return IsTree(normalsAlpha) ? TreeKeep : 1.0;
        }

        /// <summary>
        /// The sun's glint on roads and bare ground (RealLight/Materials pass 1, drawn where the game's terrain
        /// and network shaders set stencil bit 1), per unit of the sun's light colour: the lobe out of the
        /// sun's own shadow x the strength x <see cref="GroundKeep"/> of the picture there (on a tree drawn
        /// over the ground, <see cref="TreeKeep"/> in its place). Added: the diffuse is not made to give up
        /// the few percent it reflects.
        /// </summary>
        public static double GroundGlint(double[] n, double[] v, double[] l, double roughness, double mask, double leak, double strength,
                                         double r, double g, double b, double normalsAlpha = 0.0)
        {
            return GroundGlint(n, v, l, roughness, mask, leak, strength, r, g, b, normalsAlpha, 0.0);
        }

        /// <summary>
        /// The same with the back-scatter lobe (2026-12-03, <see cref="Shine.Back(double[], double[], double[], double)"/>) at
        /// <paramref name="backRho"/> added to the lobe, under the same shadow, strength and share (0: the glint above).
        /// </summary>
        public static double GroundGlint(double[] n, double[] v, double[] l, double roughness, double mask, double leak, double strength,
                                         double r, double g, double b, double normalsAlpha, double backRho)
        {
            double keep = IsTree(normalsAlpha) ? TreeKeep : GroundKeep(r, g, b);
            double back = backRho > 0.0 ? Shine.Back(n, v, l, backRho) : 0.0;
            return (Sun(n, v, l, roughness) + back) * Unshadow(mask, leak) * Math.Max(strength, 0.0) * keep;
        }

        public static double Occlusion(double nv, double open, double roughness)
        {
            double o = Clamp01(open);
            return Clamp01(Math.Pow(Math.Max(nv, 0.0) + o, Math.Pow(2.0, -16.0 * Alpha(roughness) - 1.0)) - 1.0 + o);
        }

        /// <summary>Unity's mip for a roughness (UnityStandardConfig's perceptualRoughnessToMipmapLevel).</summary>
        public static double Mip(double roughness)
        {
            double r = Clamp01(roughness);
            return r * (1.7 - 0.7 * r) * MipSteps;
        }

        /// <summary>
        /// The sun's own shadow out of the screen's shadow mask: the mask holds lerp(1 - strength, 1,
        /// lit) (Unity's collector), so a strength under 1 lets the sun into every shadow; the
        /// highlight takes the shadow whole.
        /// </summary>
        public static double Unshadow(double mask, double leak)
        {
            double l = Clamp01(leak);
            return l < 0.999 ? Clamp01((mask - l) / (1.0 - l)) : Clamp01(mask);
        }

        /// <summary>alpha = roughness^2, kept off 0 (a perfect mirror has no GGX lobe to draw).</summary>
        public static double Alpha(double roughness)
        {
            double r = Math.Max(Clamp01(roughness), 0.045);
            return r * r;
        }

        /// <summary>
        /// One pixel's layer, as RealLight/Materials draws it: the colour becomes colour x keep + add.
        /// env = the sky's radiance along the reflected view at <see cref="Mip"/> (the cube, gain
        /// divided out), city = what the hidden part of it reflects, sun = the sun's light colour,
        /// mask = the screen's shadow mask there and leak = 1 - the sun's shadow strength, open = the
        /// shade by pixel's open share (1 without it), table = <see cref="AlbedoTable"/> of the roughness.
        /// </summary>
        public static void Layer(double[] n, double[] v, double[] l, Rgb sun, double mask, double leak, double open,
                                 Rgb env, Rgb city, double roughness, double[] table, double strength, out Rgb add, out double keep)
        {
            double s = Math.Max(0.0, strength);
            double nv = Math.Max(Dot(n, v), LeastCosine);
            double albedo = Albedo(table, nv);
            Rgb sky = Rgb.Lerp(city, env, Occlusion(nv, open, roughness)) * albedo;
            Rgb highlight = sun * (Sun(n, v, l, roughness) * Unshadow(mask, leak));
            add = (sky + highlight) * s;
            keep = 1.0 - albedo * s;
        }

        // ---- Screen-space reflections (2026-12-02, the row MaterialScreenReflections, 100% by default since 0.1.2) ----
        // RealLight/Materials pass 0, Trace: a pixel of the materials by pixel smooth enough to show it follows its MIRROR ray
        // through this frame's depth; where the ray meets what the screen shows, that surface's colour in the last frame's
        // picture (the shade by pixel's bounce history, half size, found through the last frame's camera as the bounce finds
        // it) takes the place of lerp(city, cube, occlusion), weighted by how sure the hit is; the albedo, metal and lacquer
        // maths after it are today's. One mirror ray, not a GGX-jittered one (the wet streets of 2026-11-15 left grain the
        // TAA could not average); the roughness blurs it by the lobe's cone at the hit (Uludag 2014), a few taps of the history.
        // The shader holds the same numbers as #defines (TRACE_*); tools\test-material-shader.ps1 checks the two agree.

        /// <summary>Under this roughness (after the geometric anti-aliasing) a surface takes the whole traced reflection.</summary>
        public const double TraceSharp = 0.30;

        /// <summary>From this roughness on none (the cone is too wide for the half-size picture to stand for it).</summary>
        public const double TraceNone = 0.45;

        /// <summary>The most steps a ray takes, one per <see cref="TraceStepPixels"/> of its way on a <see cref="TraceLines"/>-line screen.</summary>
        public const int TraceSteps = 32;

        /// <summary>The pixels of a ray's way on the screen per step (at least 6 steps), counted on a <see cref="TraceLines"/>-line screen: 4K walks as 1080p.</summary>
        public const double TraceStepPixels = 8.0;

        public const double TraceLines = 1080.0;

        /// <summary>How far a ray goes, in metres (short of the near plane toward the camera; it stops where it leaves the screen).</summary>
        public const double TraceReach = 300.0;

        /// <summary>A hit within this share of the screen's edge fades out (none on the edge itself): no hard line where rays leave it.</summary>
        public const double TraceEdge = 0.06;

        /// <summary>
        /// The ray's way ahead (its camera-space z, unit ray): none at <see cref="TraceTowardFrom"/> and below, whole from
        /// <see cref="TraceTowardFull"/>. A ray back toward the camera meets the backs of things the screen does not show.
        /// </summary>
        public const double TraceTowardFrom = -0.05, TraceTowardFull = 0.25;

        /// <summary>The hit's surface must face the ray: whole once -n.r reaches this, none edge on.</summary>
        public const double TraceFace = 0.2;

        /// <summary>A hit in the last 20% of the reach fades out.</summary>
        public const double TraceEnd = 0.8;

        /// <summary>The blur's widest footprint, in the history's pixels (half the picture's): no mip chain exists.</summary>
        public const double TraceMostTap = 12.0;

        /// <summary>The share of the traced reflection a surface of this roughness takes (1 under <see cref="TraceSharp"/>, 0 from <see cref="TraceNone"/>).</summary>
        public static double TraceShare(double roughness)
        {
            return 1.0 - SmoothStep(TraceSharp, TraceNone, roughness);
        }

        /// <summary>The ray's share by its camera-space z (unit ray: 1 straight ahead, -1 straight back at the camera).</summary>
        public static double TraceAway(double z)
        {
            return SmoothStep(TraceTowardFrom, TraceTowardFull, z);
        }

        /// <summary>A hit's share by where it lies on the screen (uv 0..1).</summary>
        public static double TraceBorder(double u, double v)
        {
            return SmoothStep(0.0, TraceEdge, Math.Min(Math.Min(u, v), Math.Min(1.0 - u, 1.0 - v)));
        }

        /// <summary>A hit's share by how its surface faces the ray (n.r, both unit: -1 head on).</summary>
        public static double TraceFacing(double nr)
        {
            return Clamp01(-nr / TraceFace);
        }

        /// <summary>A hit's share by how far along the reach it lies (0..1).</summary>
        public static double TraceAlong(double s)
        {
            return 1.0 - SmoothStep(TraceEnd, 1.0, s);
        }

        /// <summary>
        /// The reflection a traced pixel shows: today's (lerp(city, cube, occlusion)) toward the hit's colour by the weight
        /// (the row x <see cref="TraceShare"/> x how sure the hit is); the hit held within the history's 0..1000.
        /// </summary>
        public static Rgb Traced(Rgb today, Rgb hit, double weight)
        {
            var held = new Rgb(Math.Max(0.0, Math.Min(1000.0, hit.R)), Math.Max(0.0, Math.Min(1000.0, hit.G)), Math.Max(0.0, Math.Min(1000.0, hit.B)));
            return Rgb.Lerp(today, held, Clamp01(weight));
        }

        /// <summary>HLSL's smoothstep.</summary>
        public static double SmoothStep(double a, double b, double x)
        {
            double t = Clamp01((x - a) / (b - a));
            return t * t * (3.0 - 2.0 * t);
        }

        /// <summary>The view reflected about the normal (v toward the eye): the direction the cube is read along.</summary>
        public static double[] Reflect(double[] n, double[] v)
        {
            double k = 2.0 * Dot(n, v);
            return new[] { k * n[0] - v[0], k * n[1] - v[1], k * n[2] - v[2] };
        }

        public static double Dot(double[] a, double[] b)
        {
            return a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
        }

        public static double[] Normalize(double[] a)
        {
            double len = Math.Sqrt(Dot(a, a));
            return len > 1e-12 ? new[] { a[0] / len, a[1] / len, a[2] / len } : new[] { 0.0, 1.0, 0.0 };
        }

        // Van der Corput's radical inverse in base 2 (the Hammersley set's second coordinate).
        private static double RadicalInverse(int i)
        {
            double r = 0.0, f = 0.5;
            for (int b = i; b > 0; b >>= 1, f *= 0.5)
                if ((b & 1) != 0)
                    r += f;
            return r;
        }

        private static double Clamp01(double x)
        {
            return x < 0.0 ? 0.0 : x > 1.0 ? 1.0 : x;
        }
    }
}
