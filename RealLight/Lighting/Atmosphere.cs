using System;
using System.Collections.Generic;

namespace RealLight.Lighting
{
    /// <summary>What a step of the atmosphere's precomputation draws into (AtmosphereTables keeps a texture for each).</summary>
    public enum AtmosphereTarget
    {
        /// <summary>2D 256 x 64: the transmittance to the top of the air, at the step's three wavelengths.</summary>
        Transmittance,

        /// <summary>2D 64 x 16: one order's irradiance on the ground.</summary>
        DeltaIrradiance,

        /// <summary>2D 64 x 16: the sky's irradiance, every order summed (XYZ).</summary>
        Irradiance,

        /// <summary>3D: single Rayleigh scattering, later (aliased, as Bruneton does) one order's multiple scattering.</summary>
        DeltaRayleigh,

        /// <summary>3D: single Mie scattering.</summary>
        DeltaMie,

        /// <summary>3D: Rayleigh single scattering and every multiple order summed (XYZ).</summary>
        Scattering,

        /// <summary>3D: single Mie scattering summed (XYZ).</summary>
        SingleMie,

        /// <summary>3D: one order's scattering density.</summary>
        Density,
    }

    /// <summary>One step of the precomputation: a pass of RealLight/Atmosphere drawn into its targets (every slice of a volume), or the targets cleared.</summary>
    public sealed class AtmosphereStep
    {
        public string Name;
        public int Pass;
        public AtmosphereTarget[] Targets;

        /// <summary>The targets are volumes, drawn one slice at a time.</summary>
        public bool Volume;

        /// <summary>The targets set to 0 instead (the first set's sums).</summary>
        public bool Clear;

        /// <summary>The scattering order (_RLAtmoOrder).</summary>
        public int Order;

        /// <summary>Which wavelengths' uniforms (<see cref="Atmosphere.Sets"/>).</summary>
        public int Set;
    }

    /// <summary>The atmosphere at three wavelengths: what a pass of the precomputation is given.</summary>
    public sealed class AtmosphereSet
    {
        public readonly double[] Lambdas = new double[3];
        public readonly double[] Solar = new double[3];
        public readonly double[] Rayleigh = new double[3];
        public readonly double[] MieScattering = new double[3];
        public readonly double[] MieExtinction = new double[3];
        public readonly double[] Absorption = new double[3];
        public readonly double[] Ground = new double[3];

        /// <summary>Their radiance -> XYZ, row by row (the CIE observer x the wavelengths' width).</summary>
        public readonly double[] Luminance = new double[9];
    }

    /// <summary>
    /// One atmosphere (step 11c): the clear air as Bruneton models it -- "A Qualitative and
    /// Quantitative Evaluation of 8 Clear Sky Models", IEEE TVCG 2017, and its reference
    /// implementation (github.com/ebruneton/precomputed_atmospheric_scattering, BSD 3-clause, (c)
    /// 2017 Eric Bruneton): a spherical Earth, Rayleigh and Mie scattering with their densities
    /// falling with height, ozone's absorption, the ground's albedo, every order of scattering to
    /// the fourth, the sun down to 12 degrees below the horizon. Pure: the parameters, the fifteen
    /// wavelengths in five sets of three, the precomputation as a list of steps (AtmosphereTables
    /// draws it on the GPU; the editor test replays it), and the reference integrals on the CPU.
    /// </summary>
    /// <remarks>
    /// Bruneton's Earth (his demo's): radii 6360 / 6420 km; Rayleigh 1.24062e-6 /m x lambda(um)^-4,
    /// scale height 8 km; ozone 300 Dobson units between 10 and 40 km (cross-sections of the Bremen
    /// IUP database at 233 K, as his demo bins them); the sun's spectrum ASTM G-173's
    /// extraterrestrial column, as his demo bins it; Mie scale height 1.2 km, single-scattering
    /// albedo 0.9, phase g 0.8. Light and Shade's: the aerosol from the visibility and the Sky tab's haze
    /// (<see cref="RealSky.TurbidityFor"/>, the turbidity today's sky takes, through Preetham's
    /// beta = 0.04608 T - 0.04586 with Angstrom's alpha 1.3, as Daylight.cs), the ground's albedo the
    /// Light tab's. Lengths in km.
    /// </remarks>
    public sealed class Atmosphere
    {
        public const int TransmittanceWidth = 256, TransmittanceHeight = 64;
        public const int ScatteringR = 32, ScatteringMu = 128, ScatteringMuS = 32, ScatteringNu = 8;
        public const int ScatteringWidth = ScatteringNu * ScatteringMuS, ScatteringHeight = ScatteringMu, ScatteringDepth = ScatteringR;
        public const int IrradianceWidth = 64, IrradianceHeight = 16;

        /// <summary>Orders of scattering summed (Bruneton's default).</summary>
        public const int Orders = 4;

        /// <summary>Sets of three wavelengths over 360..830 nm: fifteen in all (Bruneton's precomputed-illuminance mode).</summary>
        public const int SpectralSets = 5;

        /// <summary>The set the finished transmittance is at: 680, 550, 440 nm (Bruneton's kLambdaR/G/B).</summary>
        public const int RgbSet = SpectralSets;

        public const double LambdaMin = 360.0, LambdaMax = 830.0;
        public const double BottomRadius = 6360.0, TopRadius = 6420.0;
        public const double SunAngularRadius = 0.00935 / 2.0;
        public const double RayleighScaleHeight = 8.0, MieScaleHeight = 1.2;
        public const double MieSingleScatteringAlbedo = 0.9, MiePhaseG = 0.8;
        public const double AngstromAlpha = 1.3;

        /// <summary>The sun's lowest: 102 degrees from the zenith, 12 below the horizon (Bruneton's with half-precision tables).</summary>
        public static readonly double MuSMin = Math.Cos(102.0 * Math.PI / 180.0);

        public readonly double VisibilityKm, Haze, GroundAlbedo;

        /// <summary>The aerosol's optical depth at 550 nm, straight up.</summary>
        public readonly double AerosolDepth550;

        /// <summary>The five spectral sets, then the RGB set.</summary>
        public readonly AtmosphereSet[] Sets = new AtmosphereSet[SpectralSets + 1];

        public readonly List<AtmosphereStep> Plan;

        private readonly double _angstromBeta;

        private Atmosphere(double visibilityKm, double haze, double groundAlbedo)
        {
            VisibilityKm = visibilityKm;
            Haze = haze;
            GroundAlbedo = groundAlbedo;
            double turbidity = RealSky.TurbidityFor(visibilityKm, haze);
            _angstromBeta = Math.Max(0.0, 0.04608 * turbidity - 0.04586);
            AerosolDepth550 = _angstromBeta * Math.Pow(0.55, -AngstromAlpha);

            double dlambda = (LambdaMax - LambdaMin) / (3 * SpectralSets);
            for (int i = 0; i < SpectralSets; i++)
            {
                var set = new AtmosphereSet();
                for (int k = 0; k < 3; k++)
                    set.Lambdas[k] = LambdaMin + (3 * i + 0.5 + k) * dlambda;
                Fill(set);
                for (int row = 0; row < 3; row++)
                for (int k = 0; k < 3; k++)
                    set.Luminance[row * 3 + k] = Cmf(set.Lambdas[k], row + 1) * dlambda;
                Sets[i] = set;
            }

            var rgb = new AtmosphereSet();
            rgb.Lambdas[0] = 680.0;
            rgb.Lambdas[1] = 550.0;
            rgb.Lambdas[2] = 440.0;
            Fill(rgb);
            rgb.Luminance[0] = rgb.Luminance[4] = rgb.Luminance[8] = 1.0;
            Sets[RgbSet] = rgb;

            Plan = BuildPlan();
        }

        public static Atmosphere Build(double visibilityKm, double haze, double groundAlbedo)
        {
            return new Atmosphere(Math.Max(5.0, Math.Min(200.0, visibilityKm)), Math.Max(0.0, haze), Math.Max(0.0, Math.Min(0.9, groundAlbedo)));
        }

        /// <summary>The same air and ground (the tables need no new build).</summary>
        public bool SameAs(Atmosphere other)
        {
            return other != null && Math.Abs(other._angstromBeta - _angstromBeta) < 1e-9 && Math.Abs(other.GroundAlbedo - GroundAlbedo) < 1e-6;
        }

        private void Fill(AtmosphereSet set)
        {
            for (int k = 0; k < 3; k++)
            {
                double lambda = set.Lambdas[k];
                double um = lambda * 1e-3;
                double mie = _angstromBeta * Math.Pow(um, -AngstromAlpha) / MieScaleHeight;
                set.Solar[k] = Interpolate(SolarIrradiance, lambda);
                set.Rayleigh[k] = 1.24062e-3 * Math.Pow(um, -4.0);
                set.MieExtinction[k] = mie;
                set.MieScattering[k] = mie * MieSingleScatteringAlbedo;
                set.Absorption[k] = MaxOzoneNumberDensity * Interpolate(OzoneCrossSection, lambda) * 1000.0;
                set.Ground[k] = GroundAlbedo;
            }
        }

        // ---- the precomputation -----------------------------------------------------------------

        /// <summary>
        /// Bruneton's Model::Init / Precompute as steps: for each set the transmittance, the direct
        /// irradiance, single scattering (summed into the tables through the observer), then for
        /// orders 2..4 the scattering density, the indirect irradiance of the order before (summed),
        /// the multiple scattering (summed, over the Rayleigh phase); the first set's sums cleared
        /// first, the others added. Last, the transmittance again at 680/550/440 nm for the runtime.
        /// </summary>
        private static List<AtmosphereStep> BuildPlan()
        {
            var plan = new List<AtmosphereStep>();
            for (int set = 0; set < SpectralSets; set++)
            {
                plan.Add(Step("transmittance", 0, false, 0, set, AtmosphereTarget.Transmittance));
                plan.Add(Step("direct irradiance", 1, false, 0, set, AtmosphereTarget.DeltaIrradiance));
                if (set == 0)
                    plan.Add(new AtmosphereStep { Name = "clear irradiance", Clear = true, Set = set, Targets = new[] { AtmosphereTarget.Irradiance } });
                plan.Add(Step("single scattering", 2, true, 0, set, AtmosphereTarget.DeltaRayleigh, AtmosphereTarget.DeltaMie));
                if (set == 0)
                    plan.Add(new AtmosphereStep { Name = "clear scattering", Clear = true, Volume = true, Set = set, Targets = new[] { AtmosphereTarget.Scattering, AtmosphereTarget.SingleMie } });
                plan.Add(Step("+ single scattering", 3, true, 0, set, AtmosphereTarget.Scattering, AtmosphereTarget.SingleMie));
                for (int order = 2; order <= Orders; order++)
                {
                    plan.Add(Step("scattering density", 4, true, order, set, AtmosphereTarget.Density));
                    plan.Add(Step("indirect irradiance", 5, false, order, set, AtmosphereTarget.DeltaIrradiance));
                    plan.Add(Step("+ irradiance", 6, false, order, set, AtmosphereTarget.Irradiance));
                    plan.Add(Step("multiple scattering", 7, true, order, set, AtmosphereTarget.DeltaRayleigh));
                    plan.Add(Step("+ multiple scattering", 8, true, order, set, AtmosphereTarget.Scattering));
                }
            }

            plan.Add(Step("transmittance (rgb)", 0, false, 0, RgbSet, AtmosphereTarget.Transmittance));
            return plan;
        }

        private static AtmosphereStep Step(string name, int pass, bool volume, int order, int set, params AtmosphereTarget[] targets)
        {
            return new AtmosphereStep { Name = name, Pass = pass, Volume = volume, Order = order, Set = set, Targets = targets };
        }

        /// <summary>The draws the plan makes (a volume's step one per slice).</summary>
        public int DrawCount
        {
            get
            {
                int n = 0;
                foreach (AtmosphereStep s in Plan)
                    n += s.Volume ? ScatteringDepth : 1;
                return n;
            }
        }

        /// <summary>
        /// The uniforms a set gives RealLight/Atmosphere (Atmosphere.cginc's names), lengths in km;
        /// the RGB set's are also the runtime's (the sky and the air read the radii, mu_s_min and g).
        /// </summary>
        public List<RealSky.Uniform> Uniforms(int set)
        {
            AtmosphereSet s = Sets[set];
            var u = new List<RealSky.Uniform>
            {
                V3("_RLAtmoSolar", s.Solar, SunAngularRadius),
                new RealSky.Uniform { Name = "_RLAtmoRadii", X = BottomRadius, Y = TopRadius, Z = MuSMin, W = MiePhaseG },
                V3("_RLAtmoRayleigh", s.Rayleigh, 0.0),
                V3("_RLAtmoMieScat", s.MieScattering, 0.0),
                V3("_RLAtmoMieExt", s.MieExtinction, 0.0),
                V3("_RLAtmoAbsorb", s.Absorption, 0.0),
                V3("_RLAtmoGround", s.Ground, 0.0),
                // The profiles: (exp_term, exp_scale, linear_term, constant_term) per layer; a single
                // layer behind an empty one of width 0 (Bruneton's way).
                new RealSky.Uniform { Name = "_RLAtmoRayleigh0" },
                new RealSky.Uniform { Name = "_RLAtmoRayleigh1", X = 1.0, Y = -1.0 / RayleighScaleHeight },
                new RealSky.Uniform { Name = "_RLAtmoMie0" },
                new RealSky.Uniform { Name = "_RLAtmoMie1", X = 1.0, Y = -1.0 / MieScaleHeight },
                new RealSky.Uniform { Name = "_RLAtmoAbsorb0", Z = 1.0 / 15.0, W = -2.0 / 3.0 },
                new RealSky.Uniform { Name = "_RLAtmoAbsorb1", Z = -1.0 / 15.0, W = 8.0 / 3.0 },
                new RealSky.Uniform { Name = "_RLAtmoWidths", X = 0.0, Y = 0.0, Z = 25.0 },
            };
            for (int row = 0; row < 3; row++)
                u.Add(new RealSky.Uniform { Name = "_RLAtmoLum" + row, X = s.Luminance[row * 3], Y = s.Luminance[row * 3 + 1], Z = s.Luminance[row * 3 + 2] });
            return u;
        }

        private static RealSky.Uniform V3(string name, double[] v, double w)
        {
            return new RealSky.Uniform { Name = name, X = v[0], Y = v[1], Z = v[2], W = w };
        }

        // ---- the CPU's reference --------------------------------------------------------------------

        /// <summary>The density of each profile at an altitude (km): Rayleigh, Mie, ozone (Bruneton's profiles, clamped to 0..1).</summary>
        public static void Densities(double altitude, out double rayleigh, out double mie, out double ozone)
        {
            rayleigh = Clamp01(Math.Exp(-altitude / RayleighScaleHeight));
            mie = Clamp01(Math.Exp(-altitude / MieScaleHeight));
            ozone = Clamp01(altitude < 25.0 ? altitude / 15.0 - 2.0 / 3.0 : -altitude / 15.0 + 8.0 / 3.0);
        }

        public static double DistanceToTop(double r, double mu)
        {
            double discriminant = r * r * (mu * mu - 1.0) + TopRadius * TopRadius;
            return Math.Max(0.0, -r * mu + Math.Sqrt(Math.Max(0.0, discriminant)));
        }

        public static double DistanceToBottom(double r, double mu)
        {
            double discriminant = r * r * (mu * mu - 1.0) + BottomRadius * BottomRadius;
            return Math.Max(0.0, -r * mu - Math.Sqrt(Math.Max(0.0, discriminant)));
        }

        public static bool RayIntersectsGround(double r, double mu)
        {
            return mu < 0.0 && r * r * (mu * mu - 1.0) + BottomRadius * BottomRadius >= 0.0;
        }

        /// <summary>The optical lengths (km of air at the ground's density) to the top of the air: Rayleigh, Mie, ozone (500 trapezoids, as the shader).</summary>
        public static double[] OpticalLengths(double r, double mu)
        {
            const int Samples = 500;
            double dx = DistanceToTop(r, mu) / Samples;
            var result = new double[3];
            for (int i = 0; i <= Samples; i++)
            {
                double d = i * dx;
                double ri = Math.Sqrt(d * d + 2.0 * r * mu * d + r * r);
                double weight = i == 0 || i == Samples ? 0.5 : 1.0;
                double a, b, c;
                Densities(ri - BottomRadius, out a, out b, out c);
                result[0] += a * weight * dx;
                result[1] += b * weight * dx;
                result[2] += c * weight * dx;
            }

            return result;
        }

        /// <summary>The transmittance to the top of the air at a set's three wavelengths.</summary>
        public double[] Transmittance(int set, double r, double mu)
        {
            AtmosphereSet s = Sets[set];
            double[] l = OpticalLengths(r, mu);
            var t = new double[3];
            for (int k = 0; k < 3; k++)
                t[k] = Math.Exp(-(s.Rayleigh[k] * l[0] + s.MieExtinction[k] * l[1] + s.Absorption[k] * l[2]));
            return t;
        }

        /// <summary>
        /// The sun's light at the ground at this height (on a surface facing it), XYZ in the tables'
        /// units: the same fifteen wavelengths and observer the sky is summed with, so a sky over this
        /// sun is the model's own ratio.
        /// </summary>
        public double[] SunXyz(double elevationDeg)
        {
            double mu = Math.Sin(elevationDeg * Math.PI / 180.0);
            var xyz = new double[3];
            for (int set = 0; set < SpectralSets; set++)
            {
                AtmosphereSet s = Sets[set];
                double[] t = Transmittance(set, BottomRadius, mu);
                for (int k = 0; k < 3; k++)
                for (int row = 0; row < 3; row++)
                    xyz[row] += s.Luminance[row * 3 + k] * s.Solar[k] * t[k];
            }

            return xyz;
        }

        // ---- the tables' coordinates (functions.glsl), for the CPU's lookups and checks -------------

        public static double TextureCoord(double x, int size)
        {
            return 0.5 / size + x * (1.0 - 1.0 / size);
        }

        public static double UnitRange(double u, int size)
        {
            return (u - 0.5 / size) / (1.0 - 1.0 / size);
        }

        public static void TransmittanceUv(double r, double mu, out double u, out double v)
        {
            double h = Math.Sqrt(TopRadius * TopRadius - BottomRadius * BottomRadius);
            double rho = Math.Sqrt(Math.Max(0.0, r * r - BottomRadius * BottomRadius));
            double d = DistanceToTop(r, mu);
            double dMin = TopRadius - r, dMax = rho + h;
            u = TextureCoord((d - dMin) / (dMax - dMin), TransmittanceWidth);
            v = TextureCoord(rho / h, TransmittanceHeight);
        }

        /// <summary>The (r, mu) a transmittance texel stands for (GetRMuFromTransmittanceTextureUv).</summary>
        public static void TransmittanceRMu(double u, double v, out double r, out double mu)
        {
            double xMu = UnitRange(u, TransmittanceWidth), xR = UnitRange(v, TransmittanceHeight);
            double h = Math.Sqrt(TopRadius * TopRadius - BottomRadius * BottomRadius);
            double rho = h * xR;
            r = Math.Sqrt(rho * rho + BottomRadius * BottomRadius);
            double dMin = TopRadius - r, dMax = rho + h;
            double d = dMin + xMu * (dMax - dMin);
            mu = d == 0.0 ? 1.0 : (h * h - rho * rho - d * d) / (2.0 * r * d);
            mu = Math.Max(-1.0, Math.Min(1.0, mu));
        }

        /// <summary>The 4D scattering coordinates (GetScatteringTextureUvwzFromRMuMuSNu): nu, mu_s, mu, r.</summary>
        public static void ScatteringUvwz(double r, double mu, double muS, double nu, bool ground, out double x, out double y, out double z, out double w)
        {
            double h = Math.Sqrt(TopRadius * TopRadius - BottomRadius * BottomRadius);
            double rho = Math.Sqrt(Math.Max(0.0, r * r - BottomRadius * BottomRadius));
            w = TextureCoord(rho / h, ScatteringR);

            double rMu = r * mu;
            double discriminant = rMu * rMu - r * r + BottomRadius * BottomRadius;
            if (ground)
            {
                double d = -rMu - Math.Sqrt(Math.Max(0.0, discriminant));
                double dMin = r - BottomRadius, dMax = rho;
                z = 0.5 - 0.5 * TextureCoord(dMax == dMin ? 0.0 : (d - dMin) / (dMax - dMin), ScatteringMu / 2);
            }
            else
            {
                double d = -rMu + Math.Sqrt(Math.Max(0.0, discriminant + h * h));
                double dMin = TopRadius - r, dMax = rho + h;
                z = 0.5 + 0.5 * TextureCoord((d - dMin) / (dMax - dMin), ScatteringMu / 2);
            }

            double ds = DistanceToTop(BottomRadius, muS);
            double dsMin = TopRadius - BottomRadius, dsMax = h;
            double a = (ds - dsMin) / (dsMax - dsMin);
            double bigD = DistanceToTop(BottomRadius, MuSMin);
            double bigA = (bigD - dsMin) / (dsMax - dsMin);
            y = TextureCoord(Math.Max(1.0 - a / bigA, 0.0) / (1.0 + a), ScatteringMuS);
            x = (nu + 1.0) / 2.0;
        }

        public static void IrradianceUv(double r, double muS, out double u, out double v)
        {
            u = TextureCoord(muS * 0.5 + 0.5, IrradianceWidth);
            v = TextureCoord((r - BottomRadius) / (TopRadius - BottomRadius), IrradianceHeight);
        }

        /// <summary>
        /// The (r, mu, mu_s, nu) and ground flag a scattering texel (x, y, slice) stands for
        /// (GetRMuMuSNuFromScatteringTextureFragCoord, nu clamped to what mu and mu_s allow).
        /// </summary>
        public static void ScatteringTexel(int texelX, int texelY, int slice, out double r, out double mu, out double muS, out double nu, out bool ground)
        {
            double fx = texelX + 0.5, fy = texelY + 0.5, fz = slice + 0.5;
            double uNu = Math.Floor(fx / ScatteringMuS) / (ScatteringNu - 1);
            double uMuS = (fx % ScatteringMuS) / ScatteringMuS;
            double uMu = fy / ScatteringMu, uR = fz / ScatteringR;

            double h = Math.Sqrt(TopRadius * TopRadius - BottomRadius * BottomRadius);
            double rho = h * UnitRange(uR, ScatteringR);
            r = Math.Sqrt(rho * rho + BottomRadius * BottomRadius);
            if (uMu < 0.5)
            {
                double dMin = r - BottomRadius, dMax = rho;
                double d = dMin + (dMax - dMin) * UnitRange(1.0 - 2.0 * uMu, ScatteringMu / 2);
                mu = d == 0.0 ? -1.0 : Math.Max(-1.0, Math.Min(1.0, -(rho * rho + d * d) / (2.0 * r * d)));
                ground = true;
            }
            else
            {
                double dMin = TopRadius - r, dMax = rho + h;
                double d = dMin + (dMax - dMin) * UnitRange(2.0 * uMu - 1.0, ScatteringMu / 2);
                mu = d == 0.0 ? 1.0 : Math.Max(-1.0, Math.Min(1.0, (h * h - rho * rho - d * d) / (2.0 * r * d)));
                ground = false;
            }

            double xMuS = UnitRange(uMuS, ScatteringMuS);
            double dsMin = TopRadius - BottomRadius, dsMax = h;
            double bigD = DistanceToTop(BottomRadius, MuSMin);
            double bigA = (bigD - dsMin) / (dsMax - dsMin);
            double a = (bigA - xMuS * bigA) / (1.0 + xMuS * bigA);
            double ds = dsMin + Math.Min(a, bigA) * (dsMax - dsMin);
            muS = ds == 0.0 ? 1.0 : Math.Max(-1.0, Math.Min(1.0, (h * h - ds * ds) / (2.0 * BottomRadius * ds)));
            nu = Math.Max(-1.0, Math.Min(1.0, uNu * 2.0 - 1.0));
            double spread = Math.Sqrt((1.0 - mu * mu) * (1.0 - muS * muS));
            nu = Math.Max(mu * muS - spread, Math.Min(mu * muS + spread, nu));
        }

        /// <summary>
        /// Single scattering toward a point, Rayleigh and Mie, at a set's three wavelengths
        /// (ComputeSingleScattering: 50 trapezoids along the ray), the transmittances read from
        /// <paramref name="table"/> (that set's transmittance table, as the GPU reads it) or, null,
        /// integrated afresh (500 steps): the GPU's first order is checked against both.
        /// </summary>
        public void SingleScattering(int set, double r, double mu, double muS, double nu, bool ground, float[] table, double[] rayleigh, double[] mie)
        {
            AtmosphereSet s = Sets[set];
            Func<double, double, double[]> toTop = (rr, m) => table != null ? AtmosphereSky.TransmittanceFromTable(table, rr, m) : Transmittance(set, rr, m);
            const int Samples = 50;
            double dx = (ground ? DistanceToBottom(r, mu) : DistanceToTop(r, mu)) / Samples;
            double[] toTopHere = ground ? toTop(r, -mu) : toTop(r, mu);
            for (int k = 0; k < 3; k++)
                rayleigh[k] = mie[k] = 0.0;

            for (int i = 0; i <= Samples; i++)
            {
                double d = i * dx;
                double rd = Math.Max(BottomRadius, Math.Min(TopRadius, Math.Sqrt(d * d + 2.0 * r * mu * d + r * r)));
                double muD = Math.Max(-1.0, Math.Min(1.0, (r * mu + d) / rd));
                double muSD = Math.Max(-1.0, Math.Min(1.0, (r * muS + d * nu) / rd));
                double[] toTopThere = ground ? toTop(rd, -muD) : toTop(rd, muD);
                double[] toSun = toTop(rd, muSD);
                double sinH = BottomRadius / rd, cosH = -Math.Sqrt(Math.Max(1.0 - sinH * sinH, 0.0));
                double edge = Smoothstep(-sinH * SunAngularRadius, sinH * SunAngularRadius, muSD - cosH);
                double weight = i == 0 || i == Samples ? 0.5 : 1.0;
                double dr, dm, dz;
                Densities(rd - BottomRadius, out dr, out dm, out dz);
                for (int k = 0; k < 3; k++)
                {
                    double between = ground ? toTopThere[k] / toTopHere[k] : toTopHere[k] / toTopThere[k];
                    double t = Math.Min(between, 1.0) * toSun[k] * edge * weight;
                    rayleigh[k] += t * dr;
                    mie[k] += t * dm;
                }
            }

            for (int k = 0; k < 3; k++)
            {
                rayleigh[k] *= dx * s.Solar[k] * s.Rayleigh[k];
                mie[k] *= dx * s.Solar[k] * s.MieScattering[k];
            }
        }

        private static double Smoothstep(double a, double b, double x)
        {
            double t = Clamp01((x - a) / (b - a));
            return t * t * (3.0 - 2.0 * t);
        }

        // ---- data ---------------------------------------------------------------------------------

        private static double Clamp01(double v)
        {
            return v < 0.0 ? 0.0 : v > 1.0 ? 1.0 : v;
        }

        /// <summary>A table at 360, 370 .. 830 nm, linearly between (Bruneton's Interpolate: held at the ends).</summary>
        private static double Interpolate(double[] table, double lambda)
        {
            double u = (lambda - LambdaMin) / 10.0;
            if (u <= 0.0)
                return table[0];
            if (u >= table.Length - 1)
                return table[table.Length - 1];
            int i = (int)u;
            double t = u - i;
            return table[i] * (1.0 - t) + table[i + 1] * t;
        }

        /// <summary>The CIE 1931 2-degree observer (column 1 x-bar, 2 y-bar, 3 z-bar), linear between its 5 nm rows, 0 outside 360..830 (Bruneton's CieColorMatchingFunctionTableValue).</summary>
        public static double Cmf(double lambda, int column)
        {
            if (lambda <= LambdaMin || lambda >= LambdaMax)
                return 0.0;
            double u = (lambda - LambdaMin) / 5.0;
            int row = (int)Math.Floor(u);
            u -= row;
            return CmfTable[4 * row + column] * (1.0 - u) + CmfTable[4 * (row + 1) + column] * u;
        }

        /// <summary>ASTM G-173's extraterrestrial irradiance (W m^-2 nm^-1), averaged over each 10 nm from 360 nm (Bruneton's demo).</summary>
        private static readonly double[] SolarIrradiance =
        {
            1.11776, 1.14259, 1.01249, 1.14716, 1.72765, 1.73054, 1.6887, 1.61253,
            1.91198, 2.03474, 2.02042, 2.02212, 1.93377, 1.95809, 1.91686, 1.8298,
            1.8685, 1.8931, 1.85149, 1.8504, 1.8341, 1.8345, 1.8147, 1.78158, 1.7533,
            1.6965, 1.68194, 1.64654, 1.6048, 1.52143, 1.55622, 1.5113, 1.474, 1.4482,
            1.41018, 1.36775, 1.34188, 1.31429, 1.28303, 1.26758, 1.2367, 1.2082,
            1.18737, 1.14683, 1.12362, 1.1058, 1.07124, 1.04992,
        };

        /// <summary>Ozone's absorption cross-section (m^2) at 233 K, the Bremen IUP database averaged over each 10 nm from 360 nm (Bruneton's demo).</summary>
        private static readonly double[] OzoneCrossSection =
        {
            1.18e-27, 2.182e-28, 2.818e-28, 6.636e-28, 1.527e-27, 2.763e-27, 5.52e-27,
            8.451e-27, 1.582e-26, 2.316e-26, 3.669e-26, 4.924e-26, 7.752e-26, 9.016e-26,
            1.48e-25, 1.602e-25, 2.139e-25, 2.755e-25, 3.091e-25, 3.5e-25, 4.266e-25,
            4.672e-25, 4.398e-25, 4.701e-25, 5.019e-25, 4.305e-25, 3.74e-25, 3.215e-25,
            2.662e-25, 2.238e-25, 1.852e-25, 1.473e-25, 1.209e-25, 9.423e-26, 7.455e-26,
            6.566e-26, 5.105e-26, 4.15e-26, 4.228e-26, 3.237e-26, 2.451e-26, 2.801e-26,
            2.534e-26, 1.624e-26, 1.465e-26, 2.078e-26, 1.383e-26, 7.105e-27,
        };

        /// <summary>Ozone's densest (m^-3): 300 Dobson units (2.687e20 m^-2 each) over the profile's 15 km.</summary>
        private const double MaxOzoneNumberDensity = 300.0 * 2.687e20 / 15000.0;

        /// <summary>The CIE 1931 2-degree colour matching functions every 5 nm: wavelength, x-bar, y-bar, z-bar.</summary>
        private static readonly double[] CmfTable =
        {
            360, 0.000129900000, 0.000003917000, 0.000606100000,
            365, 0.000232100000, 0.000006965000, 0.001086000000,
            370, 0.000414900000, 0.000012390000, 0.001946000000,
            375, 0.000741600000, 0.000022020000, 0.003486000000,
            380, 0.001368000000, 0.000039000000, 0.006450001000,
            385, 0.002236000000, 0.000064000000, 0.010549990000,
            390, 0.004243000000, 0.000120000000, 0.020050010000,
            395, 0.007650000000, 0.000217000000, 0.036210000000,
            400, 0.014310000000, 0.000396000000, 0.067850010000,
            405, 0.023190000000, 0.000640000000, 0.110200000000,
            410, 0.043510000000, 0.001210000000, 0.207400000000,
            415, 0.077630000000, 0.002180000000, 0.371300000000,
            420, 0.134380000000, 0.004000000000, 0.645600000000,
            425, 0.214770000000, 0.007300000000, 1.039050100000,
            430, 0.283900000000, 0.011600000000, 1.385600000000,
            435, 0.328500000000, 0.016840000000, 1.622960000000,
            440, 0.348280000000, 0.023000000000, 1.747060000000,
            445, 0.348060000000, 0.029800000000, 1.782600000000,
            450, 0.336200000000, 0.038000000000, 1.772110000000,
            455, 0.318700000000, 0.048000000000, 1.744100000000,
            460, 0.290800000000, 0.060000000000, 1.669200000000,
            465, 0.251100000000, 0.073900000000, 1.528100000000,
            470, 0.195360000000, 0.090980000000, 1.287640000000,
            475, 0.142100000000, 0.112600000000, 1.041900000000,
            480, 0.095640000000, 0.139020000000, 0.812950100000,
            485, 0.057950010000, 0.169300000000, 0.616200000000,
            490, 0.032010000000, 0.208020000000, 0.465180000000,
            495, 0.014700000000, 0.258600000000, 0.353300000000,
            500, 0.004900000000, 0.323000000000, 0.272000000000,
            505, 0.002400000000, 0.407300000000, 0.212300000000,
            510, 0.009300000000, 0.503000000000, 0.158200000000,
            515, 0.029100000000, 0.608200000000, 0.111700000000,
            520, 0.063270000000, 0.710000000000, 0.078249990000,
            525, 0.109600000000, 0.793200000000, 0.057250010000,
            530, 0.165500000000, 0.862000000000, 0.042160000000,
            535, 0.225749900000, 0.914850100000, 0.029840000000,
            540, 0.290400000000, 0.954000000000, 0.020300000000,
            545, 0.359700000000, 0.980300000000, 0.013400000000,
            550, 0.433449900000, 0.994950100000, 0.008749999000,
            555, 0.512050100000, 1.000000000000, 0.005749999000,
            560, 0.594500000000, 0.995000000000, 0.003900000000,
            565, 0.678400000000, 0.978600000000, 0.002749999000,
            570, 0.762100000000, 0.952000000000, 0.002100000000,
            575, 0.842500000000, 0.915400000000, 0.001800000000,
            580, 0.916300000000, 0.870000000000, 0.001650001000,
            585, 0.978600000000, 0.816300000000, 0.001400000000,
            590, 1.026300000000, 0.757000000000, 0.001100000000,
            595, 1.056700000000, 0.694900000000, 0.001000000000,
            600, 1.062200000000, 0.631000000000, 0.000800000000,
            605, 1.045600000000, 0.566800000000, 0.000600000000,
            610, 1.002600000000, 0.503000000000, 0.000340000000,
            615, 0.938400000000, 0.441200000000, 0.000240000000,
            620, 0.854449900000, 0.381000000000, 0.000190000000,
            625, 0.751400000000, 0.321000000000, 0.000100000000,
            630, 0.642400000000, 0.265000000000, 0.000049999990,
            635, 0.541900000000, 0.217000000000, 0.000030000000,
            640, 0.447900000000, 0.175000000000, 0.000020000000,
            645, 0.360800000000, 0.138200000000, 0.000010000000,
            650, 0.283500000000, 0.107000000000, 0.000000000000,
            655, 0.218700000000, 0.081600000000, 0.000000000000,
            660, 0.164900000000, 0.061000000000, 0.000000000000,
            665, 0.121200000000, 0.044580000000, 0.000000000000,
            670, 0.087400000000, 0.032000000000, 0.000000000000,
            675, 0.063600000000, 0.023200000000, 0.000000000000,
            680, 0.046770000000, 0.017000000000, 0.000000000000,
            685, 0.032900000000, 0.011920000000, 0.000000000000,
            690, 0.022700000000, 0.008210000000, 0.000000000000,
            695, 0.015840000000, 0.005723000000, 0.000000000000,
            700, 0.011359160000, 0.004102000000, 0.000000000000,
            705, 0.008110916000, 0.002929000000, 0.000000000000,
            710, 0.005790346000, 0.002091000000, 0.000000000000,
            715, 0.004109457000, 0.001484000000, 0.000000000000,
            720, 0.002899327000, 0.001047000000, 0.000000000000,
            725, 0.002049190000, 0.000740000000, 0.000000000000,
            730, 0.001439971000, 0.000520000000, 0.000000000000,
            735, 0.000999949300, 0.000361100000, 0.000000000000,
            740, 0.000690078600, 0.000249200000, 0.000000000000,
            745, 0.000476021300, 0.000171900000, 0.000000000000,
            750, 0.000332301100, 0.000120000000, 0.000000000000,
            755, 0.000234826100, 0.000084800000, 0.000000000000,
            760, 0.000166150500, 0.000060000000, 0.000000000000,
            765, 0.000117413000, 0.000042400000, 0.000000000000,
            770, 0.000083075270, 0.000030000000, 0.000000000000,
            775, 0.000058706520, 0.000021200000, 0.000000000000,
            780, 0.000041509940, 0.000014990000, 0.000000000000,
            785, 0.000029353260, 0.000010600000, 0.000000000000,
            790, 0.000020673830, 0.000007465700, 0.000000000000,
            795, 0.000014559770, 0.000005257800, 0.000000000000,
            800, 0.000010253980, 0.000003702900, 0.000000000000,
            805, 0.000007221456, 0.000002607800, 0.000000000000,
            810, 0.000005085868, 0.000001836600, 0.000000000000,
            815, 0.000003581652, 0.000001293400, 0.000000000000,
            820, 0.000002522525, 0.000000910930, 0.000000000000,
            825, 0.000001776509, 0.000000641530, 0.000000000000,
            830, 0.000001251141, 0.000000451810, 0.000000000000,
        };
    }
}
