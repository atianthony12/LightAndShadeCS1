using System;

namespace RealLight.Lighting
{
    /// <summary>
    /// PURE. The sun's highlight by material (2026-10-28): what RealLight/SunLight writes into the
    /// light buffer's alpha so that the game's own final passes give every surface the highlight its
    /// asset's specular map asks for -- a GGX lobe (<see cref="Materials.Sun"/>) in place of Unity's
    /// Blinn with an exponent of 128.
    /// </summary>
    /// <remarks>
    /// WHY THE ALPHA (docs\materials-survey, the D3D11 disassembly of the 50 game shaders that read
    /// _LightBuffer, 2026-10-28): every one ends colour = (light + SH) x (base + light.a x sp) +
    /// reflection + emissive, sp = 0.5 max(W k, s) on buildings, props, decals, vehicles and citizens,
    /// lerp(s, wet) on networks, the wetness alone on terrain; trees, grass and wires never read it.
    /// s = 1 - _XYSMap.b is the asset's own specular map (vanilla buildings: walls ~0.05-0.2, windows
    /// 0.7-0.9). So the alpha reaches each surface scaled by its own material, Workshop assets
    /// included, rain too (W), with no pass of ours after the game's.
    ///
    /// The final pass multiplies the alpha by light + SH again: the lighting pass divides by its own
    /// light plus the probe at the pixel's normal (exact where it is the only light), and the shade
    /// by pixel's write-back corrects for the light it changes (<see cref="Corrected"/>). The
    /// highlight's luminance is then the lobe's exactly; its colour that of the light at the pixel
    /// (the sun's where the sun lights it). One roughness for all: the base pass writes the
    /// material's specular power as max(32 s^2, 1) into the 8-bit normals' alpha -- always 1.
    /// </remarks>
    public static class Shine
    {
        /// <summary>The game's final passes take half the asset's specular (0.5 s): s = 1 gets a whole dielectric's highlight.</summary>
        public const double Gain = 2.0;

        /// <summary>Light and probe together are taken as at least this (luminance) where they are divided by.</summary>
        public const double LeastLight = 1e-4;

        /// <summary>
        /// The light buffer's alpha from one light: Gain x strength x the lobe (pi D Vis F n.l, per unit
        /// of the light's colour) x what its shadow leaves lit x the light's luminance, over the
        /// luminance of what the pass adds itself plus the probe at the normal -- n, v, l unit vectors
        /// (v toward the eye, l toward the light).
        /// </summary>
        public static double Alpha(double[] n, double[] v, double[] l, double roughness, double strength,
                                   double lit, double lightLuminance, double ownPlusProbe)
        {
            return Gain * strength * Materials.Sun(n, v, l, roughness) * Clamp01(lit) * lightLuminance /
                   Math.Max(ownPlusProbe, LeastLight);
        }

        /// <summary>
        /// The alpha after the shade by pixel changed the light under it (both with the probe at the
        /// normal added, luminance): what the final pass multiplies stays the highlight.
        /// </summary>
        public static double Corrected(double alpha, double before, double after)
        {
            return alpha * Math.Max(before, LeastLight) / Math.Max(after, LeastLight);
        }

        /// <summary>
        /// The highlight a surface shows (luminance, the light buffer's units) for its asset's specular
        /// s, as the game's final pass makes it (0.5 s x the alpha x the light it divided by).
        /// </summary>
        public static double Shown(double alpha, double s, double ownPlusProbe)
        {
            return 0.5 * Clamp01(s) * alpha * ownPlusProbe;
        }

        /// <summary>_RLShine: x Gain x strength, y GGX's alpha for the roughness, z the spread (0..1), w on (0: Unity's own Blinn).</summary>
        public static void Uniform(double strength, double roughness, double spread, bool on, out float x, out float y, out float z, out float w)
        {
            x = (float)(Gain * Math.Max(strength, 0.0));
            y = (float)Materials.Alpha(roughness);
            z = (float)Clamp01(spread);
            w = on ? 1f : 0f;
        }

        /// <summary>
        /// The spread's tail width: the alpha of Berry's distribution (Burley's GTR, gamma 1; "Physically-Based
        /// Shading at Disney", SIGGRAPH 2012), which the spread mixes into GGX's.
        /// </summary>
        public const double SpreadAlpha = 0.5;

        /// <summary>
        /// GTR with gamma 1, normalised (its integral of D cos over the hemisphere is 1, as GGX's):
        /// (a^2 - 1) / (pi ln(a^2) (1 + (a^2 - 1) cos^2)), a = <see cref="SpreadAlpha"/>.
        /// </summary>
        public static double Tail(double nh)
        {
            double t2 = SpreadAlpha * SpreadAlpha;
            return (t2 - 1.0) / (Math.PI * Math.Log(t2) * (1.0 + (t2 - 1.0) * nh * nh));
        }

        /// <summary>
        /// pi D Vis F n.l of the glints (RealLight/SunLight's ShineLobe) with this spread: D = lerp(GGX, the tail,
        /// spread), the visibility and Fresnel GGX's at the glints' roughness. Spread 0 = <see cref="Materials.Sun"/>.
        /// </summary>
        public static double Lobe(double[] n, double[] v, double[] l, double roughness, double spread)
        {
            double nl = Materials.Dot(n, l);
            if (nl <= 0.0)
                return 0.0;

            double nv = Math.Max(Materials.Dot(n, v), Materials.LeastCosine);
            double[] h = Materials.Normalize(new[] { l[0] + v[0], l[1] + v[1], l[2] + v[2] });
            double alpha = Materials.Alpha(roughness);
            double nh = Math.Max(Materials.Dot(n, h), 0.0);
            double s = Clamp01(spread);
            double d = (1.0 - s) * Materials.Distribution(nh, alpha) + s * Tail(nh);
            return Math.PI * d * Materials.Visibility(nl, nv, alpha) * Materials.Fresnel(Materials.Dot(l, h)) * nl;
        }

        // ---- The back-scatter lobe (2026-12-03, the row GlintBack, off by default) ----
        // The glints above show only where a surface lies between the eye and the sun (the half vector). The author wants
        // shine with the sun BEHIND the camera too: a second lobe, the same microfacet form with the half vector replaced by
        // the BACK VECTOR, made from the sun mirrored about the normal (Belcour, Pacanowski, Delahaie, Laville-Geay, Eupherte,
        // "BRDF Measurements and Analysis of Retroreflective Materials", JOSA A 31(12), 2014): its distribution is whole
        // (n.hb = 1) where the eye looks along the sun's own direction. No Fresnel rise: its reflectance is constant (a
        // retro-reflector's own albedo), so it stays bounded at grazing and on metals. Added inside each glint site (the
        // lighting pass's ShineLobe, the layer's sun highlight and metal mirror, the ground glint), under that site's own
        // strength, shadow and tree share; one global, _RLGlintBack = (rho, alpha, 0, 0), 0 = none (the shaders skip it).
        // NOTE: the visibility term grows as n.v falls, so over the view's ELEVATION the lobe is not largest at v = l (sun
        // 30 deg up: 0.327 seen from 20 deg up, 0.294 from 30, rho 0.04); over the view's azimuth it is (the sun's).

        /// <summary>The back lobe's roughness, one for every surface (its alpha <see cref="Materials.Alpha"/>: 0.25).</summary>
        public const double BackRoughness = 0.5;

        /// <summary>GGX's alpha of the back lobe.</summary>
        public static double BackAlpha
        {
            get { return Materials.Alpha(BackRoughness); }
        }

        /// <summary>The back lobe's reflectance for the row's share (0..4): 1 = a dielectric's <see cref="Materials.F0"/>.</summary>
        public static double BackRho(double share)
        {
            return Materials.F0 * Math.Max(share, 0.0);
        }

        /// <summary>
        /// The back vector (Belcour et al. 2014): the sun mirrored about the normal, plus the view, made unit -- n, v, l unit
        /// vectors (v toward the eye, l toward the sun). Equal to n where v = l.
        /// </summary>
        public static double[] BackVector(double[] n, double[] v, double[] l)
        {
            double nl2 = 2.0 * Materials.Dot(n, l);
            double x = nl2 * n[0] - l[0] + v[0], y = nl2 * n[1] - l[1] + v[1], z = nl2 * n[2] - l[2] + v[2];
            double k = 1.0 / Math.Sqrt(Math.Max(x * x + y * y + z * z, 1e-8));
            return new[] { x * k, y * k, z * k };
        }

        /// <summary>
        /// The back lobe per unit of the light's colour, as the shaders' BackLobe: pi D(n.hb) Vis rho n.l, D GGX at
        /// <paramref name="alpha"/>, Vis the height-correlated Smith (<see cref="Materials.Visibility"/>), 0 where n.l &lt;= 0.
        /// </summary>
        public static double Back(double[] n, double[] v, double[] l, double rho, double alpha)
        {
            double nl = Materials.Dot(n, l);
            if (nl <= 0.0)
                return 0.0;

            double nv = Math.Max(Materials.Dot(n, v), Materials.LeastCosine);
            double nh = Math.Max(Materials.Dot(n, BackVector(n, v, l)), 0.0);
            return Math.PI * Materials.Distribution(nh, alpha) * Materials.Visibility(nl, nv, alpha) * rho * nl;
        }

        /// <summary>The back lobe at its own roughness (<see cref="BackRoughness"/>).</summary>
        public static double Back(double[] n, double[] v, double[] l, double rho)
        {
            return Back(n, v, l, rho, BackAlpha);
        }

        /// <summary>_RLGlintBack for the row's share: x rho (0: off), y the back lobe's alpha.</summary>
        public static void BackUniform(double share, out float x, out float y)
        {
            x = (float)BackRho(share);
            y = (float)BackAlpha;
        }

        private static double Clamp01(double v)
        {
            return v < 0.0 ? 0.0 : v > 1.0 ? 1.0 : v;
        }
    }
}
