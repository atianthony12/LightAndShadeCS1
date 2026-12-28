using System;

namespace RealLight.Lighting
{
    /// <summary>
    /// The air between the camera and what it sees: haze that grows with distance (aerial
    /// perspective), in place of the game's daytime fog. Pure: the shader (RealLight/Air) does the
    /// same per pixel, the CPU gives it its constants (tools\test-light.ps1 checks the numbers).
    /// </summary>
    /// <remarks>
    /// - How much: Koschmieder's law -- the visibility is the distance at which a black object's
    ///   contrast against the horizon sky falls to 2%, so the extinction at the ground is
    ///   ln(50) / V = 3.912 / V. Of that, the clean air's own (Rayleigh, ~0.013 per km in green)
    ///   thins with a scale height of 8 km, the haze (aerosols, the rest) with 1.2 km, so a camera
    ///   high over the city looks down through less of it. The optical depth along a straight ray
    ///   through an exponential atmosphere is closed-form (the exponential height fog of games:
    ///   Wenzel, "Real-time Atmospheric Effects in Games", SIGGRAPH 2006 course; UE's Exponential
    ///   Height Fog).
    /// - Its colour: the light the air scatters towards the camera along a long path is the horizon
    ///   sky's (that is what the horizon sky IS), so a pixel is lerp(the horizon sky in its
    ///   direction, the scene, transmittance), each colour with its own transmittance, the colour
    ///   from the real sky (RealSky, the same uniforms as the sky), greyed under cloud as the light is.
    /// - ON THE PICTURE AS SHOWN (2026-10-24, the author: "too cold, like a blue filter on top";
    ///   "still too strong despite 0%"): Koschmieder's law is one of apparent luminance -- what is
    ///   far tends to the horizon sky AS SEEN -- so the air is drawn after the colour LUT, on the
    ///   display-linear picture, toward the sky as the game's tonemapper shows it
    ///   (<see cref="GameTonemap"/>; the sky skips the LUT). Added in the scene before the LUT, as
    ///   first built, the LUT's S-curve (Relight2 Lush: a scene grey of 0.1 -> code 50, 0.2 -> 104,
    ///   0.4 -> 176) lifted the air's light out of its crushed shadows into its steep middle: the far
    ///   city's darkest tones were the air's light alone, lifted from black to code 135 and cyan, and
    ///   a fully hidden object came out whiter than the sky behind it (252/253/254 against 220/237/255).
    /// - The slider scales the clean air with the haze: 0% is no air at all (a day with none), 100%
    ///   what the visibility gives (it scaled the haze alone, and the clean air by itself still took
    ///   12% of the picture at 10 km).
    /// - The game's foggy weather (WeatherManager.m_currentFog) brings the visibility down to
    ///   <see cref="FogVisibility"/>.
    /// </remarks>
    public static class Air
    {
        /// <summary>ln(50): the extinction x the visibility.</summary>
        public const double Koschmieder = 3.912;

        /// <summary>The clean air's extinction at sea level, per metre (the game's betaR at 680/550/440 nm, by luminance).</summary>
        public static readonly double RayleighSigma = LightFrame.GameBetaR.Luminance / 1000.0;

        /// <summary>
        /// The same by channel (per metre): the clean air takes 5.7 times as much blue as red, so
        /// what is far turns blue as the sky in front of it fills in (step 4, 10-24; was one share
        /// for all three, which only greyed the distance).
        /// </summary>
        public static readonly Rgb RayleighRgb = LightFrame.GameBetaR * (1.0 / 1000.0);

        /// <summary>
        /// The haze's extinction by channel against its 550-nm value: Angstrom's law at the game's
        /// wavelengths, the daylight model's alpha (1.3): a little more blue than red.
        /// </summary>
        public static readonly Rgb AerosolSpectrum = new Rgb(Math.Pow(680.0 / 550.0, -Spectral.AngstromAlpha), 1.0,
                                                              Math.Pow(440.0 / 550.0, -Spectral.AngstromAlpha));

        public const double RayleighHeight = 8000.0;
        public const double AerosolHeight = 1200.0;

        /// <summary>Kilometres: the visibility in the game's thickest fog.</summary>
        public const double FogVisibility = 0.8;

        /// <summary>
        /// Haze colour's warm side (the author, 2026-10-29: "should also allow warm haze"): below 0% the
        /// air's colour goes toward this warm white at its own luminance (Rec. 709 luminance 1) -- a
        /// 4000 K light, sRGB (255, 209, 163): a dusty, golden day's haze at -100%.
        /// </summary>
        public static readonly Rgb WarmHaze = new Rgb(1.0, 0.6376, 0.3660) * (1.0 / (0.2126 + 0.7152 * 0.6376 + 0.0722 * 0.3660));

        /// <summary>
        /// The air's colour with Haze colour's warm side: <paramref name="colour"/> below 0 takes that
        /// share of <see cref="WarmHaze"/> at the colour's own luminance (RealLight/Air does the same);
        /// 0 and above leaves it (the sky look's share is the shader's, before this).
        /// </summary>
        public static Rgb Warmed(Rgb air, double colour)
        {
            double k = Math.Max(0.0, Math.Min(1.0, -colour));
            double lum = 0.2126 * air.R + 0.7152 * air.G + 0.0722 * air.B;
            return air * (1.0 - k) + WarmHaze * (lum * k);
        }

        /// <summary>
        /// Where the haze starts, metres from the camera, in the game's fog: the row's distance at
        /// clear weather, none in the thickest fog (a fog that began kilometres out would leave the
        /// street clear). Linear in the fog, as <see cref="VisibilityInFog"/> is in its log.
        /// </summary>
        public static double StartInFog(double startMetres, double fog)
        {
            return Math.Max(0.0, startMetres) * (1.0 - Math.Max(0.0, Math.Min(1.0, fog)));
        }

        /// <summary>
        /// The same transmittance with no air nearer than <paramref name="start"/> metres (the Haze
        /// starts at row; UE's Exponential Height Fog's Start Distance, RealLight/Air's AirTau): the
        /// path begins that far along the ray, at the height the ray has there. The haze grows from
        /// nothing past it, so there is no edge; from a city camera a kilometre or two away the air
        /// otherwise lays the horizon's light over every dark thing (a black sea at 1.2 km shows
        /// #3A3532), which an aerial photograph has too and a city-builder's picture needs not.
        /// </summary>
        public static double Transmittance(double y0, double y1, double distance, double aerosolSigma, double cleanAir, double start)
        {
            double from = PathStart(distance, start);
            return Transmittance(y0 + (y1 - y0) * ShareOf(from, distance), y1, distance - from, aerosolSigma, cleanAir);
        }

        /// <summary>The same by channel.</summary>
        public static Rgb TransmittanceRgb(double y0, double y1, double distance, double aerosolSigma, double cleanAir, double start)
        {
            double from = PathStart(distance, start);
            return TransmittanceRgb(y0 + (y1 - y0) * ShareOf(from, distance), y1, distance - from, aerosolSigma, cleanAir);
        }

        private static double PathStart(double distance, double start)
        {
            return Math.Min(Math.Max(0.0, start), Math.Max(0.0, distance));
        }

        private static double ShareOf(double from, double distance)
        {
            return distance > 0.0 ? from / distance : 0.0;
        }

        /// <summary>
        /// The air's colour is the sky's at least this high (the sine of 2 degrees): the sky model's
        /// colour swings at the very horizon (hue 175 at 0 degrees against 206 at 1, sun 50).
        /// </summary>
        public const double HorizonLift = 0.035;

        /// <summary>The visibility with the game's fog (0..1) in it: log-lerped down to <see cref="FogVisibility"/>.</summary>
        public static double VisibilityInFog(double visibilityKm, double fog)
        {
            double f = Math.Max(0.0, Math.Min(1.0, fog));
            double v = Math.Max(FogVisibility, visibilityKm);
            return Math.Exp(Math.Log(v) * (1.0 - f) + Math.Log(FogVisibility) * f);
        }

        /// <summary>Kilometres: the clearest air (the Visibility row's top and its default).</summary>
        public const double ClearVisibility = 100.0;

        /// <summary>
        /// How hazy the air is, 0..1 (2026-11-22, the lamps' haze at night, GlarePass.Night): the haze's extinction
        /// (<see cref="AerosolSigma"/>, the look's own haze row left out: it moves the drawn haze, not the weather) on a log
        /// scale from the clearest air (0) to the game's thickest fog (1). With the Visibility row at its top this is
        /// close to the game's fog itself (the visibility is log-lerped in it); a lower Visibility row adds to it.
        /// </summary>
        public static double HazeShare(double visibilityKm, double fog)
        {
            double clear = AerosolSigma(ClearVisibility, 1.0), thickest = AerosolSigma(FogVisibility, 1.0);
            double sigma = AerosolSigma(VisibilityInFog(Math.Min(ClearVisibility, visibilityKm), fog), 1.0);
            if (!(clear > 0.0) || !(sigma > 0.0))
                return 0.0;
            double share = Math.Log(sigma / clear) / Math.Log(thickest / clear);
            return double.IsNaN(share) ? 0.0 : Math.Max(0.0, Math.Min(1.0, share));
        }

        /// <summary>The haze's extinction at sea level, per metre: what the visibility asks beyond the clean air's, x the slider.</summary>
        public static double AerosolSigma(double visibilityKm, double haze)
        {
            double total = Koschmieder / (Math.Max(0.1, visibilityKm) * 1000.0);
            return Math.Max(0.0, total - RayleighSigma) * Math.Max(0.0, haze);
        }

        /// <summary>
        /// The integral of exp(-y / H) along a straight path of this length from height y0 to y1
        /// (metres, clamped at sea level).
        /// </summary>
        public static double OpticalDepth(double y0, double y1, double distance, double scaleHeight)
        {
            y0 = Math.Max(0.0, y0);
            y1 = Math.Max(0.0, y1);
            double dy = y1 - y0;
            if (Math.Abs(dy) < 1.0)
                return distance * Math.Exp(-y0 / scaleHeight);

            return distance * scaleHeight / dy * (Math.Exp(-y0 / scaleHeight) - Math.Exp(-y1 / scaleHeight));
        }

        /// <summary>What reaches the camera of the light from a point this far away, from height y0 to y1.</summary>
        public static double Transmittance(double y0, double y1, double distance, double aerosolSigma)
        {
            return Transmittance(y0, y1, distance, aerosolSigma, 1.0);
        }

        /// <summary>The same with this much of the clean air (the slider; 1 = all of it).</summary>
        public static double Transmittance(double y0, double y1, double distance, double aerosolSigma, double cleanAir)
        {
            double tau = RayleighSigma * Math.Max(0.0, cleanAir) * OpticalDepth(y0, y1, distance, RayleighHeight) +
                         aerosolSigma * OpticalDepth(y0, y1, distance, AerosolHeight);
            return Math.Exp(-tau);
        }

        /// <summary>The same by channel (RealLight/Air draws this): the clean air's and the haze's extinction each at its colour.</summary>
        public static Rgb TransmittanceRgb(double y0, double y1, double distance, double aerosolSigma)
        {
            return TransmittanceRgb(y0, y1, distance, aerosolSigma, 1.0);
        }

        /// <summary>The same by channel with this much of the clean air.</summary>
        public static Rgb TransmittanceRgb(double y0, double y1, double distance, double aerosolSigma, double cleanAir)
        {
            double rayleigh = Math.Max(0.0, cleanAir) * OpticalDepth(y0, y1, distance, RayleighHeight);
            double aerosol = aerosolSigma * OpticalDepth(y0, y1, distance, AerosolHeight);
            return new Rgb(Math.Exp(-(RayleighRgb.R * rayleigh + AerosolSpectrum.R * aerosol)),
                           Math.Exp(-(RayleighRgb.G * rayleigh + AerosolSpectrum.G * aerosol)),
                           Math.Exp(-(RayleighRgb.B * rayleigh + AerosolSpectrum.B * aerosol)));
        }

        /// <summary>
        /// The game's fog's horizon band (Hidden/DayNight/Fog paints saturate(1 - y / m_HorizonHeight)
        /// of its fog over the SKY, y the far plane's height there) moved by this weight: at 1 its
        /// ramp ends exactly at the horizon (the far plane there lies at the camera's height), so it
        /// fades the void past the map's edge in from the horizon down and leaves the sky above
        /// alone; at 0 the original. Before the camera is known (NaN) the original.
        /// </summary>
        public static float HorizonHeight(float original, double weight, double cameraHeight)
        {
            double w = Math.Max(0.0, Math.Min(1.0, weight));
            double target = double.IsNaN(cameraHeight) ? Math.Max(1.0, original) : Math.Max(1.0, cameraHeight);
            double inverse = (1.0 - w) / Math.Max(1.0, original) + w / target;
            return (float)(1.0 / inverse);
        }

        /// <summary>
        /// How far the band is taken off the sky (<see cref="HorizonHeight"/>'s weight): by day as far as the real sky is drawn
        /// (<paramref name="dayWeight"/>), and at night all of it (2026-12-24, the author: a blue band on Natural's night horizon) but
        /// under Cinematic's sky (<paramref name="skyStyle"/> 1), whose night keeps the game's band.
        /// </summary>
        public static double BandWeight(double dayWeight, double skyStyle)
        {
            double day = Math.Max(0.0, Math.Min(1.0, dayWeight));
            return Math.Max(day, 1.0 - Math.Max(0.0, Math.Min(1.0, skyStyle)));
        }
    }

    /// <summary>
    /// PURE. The game's tonemapper (ColossalFramework.ToneMapping, its Filmic pass in
    /// Hidden/ToneMapping, D3D11 disassembly 2026-10-02 and 10-24): Hable's curve on the luminance
    /// Y' = 0.3239 R + 0.6702 G + 0.1228 B (Unity's legacy matrix transposed; its row sums to 1.117),
    /// x boost x a middle grey from the luminance setting, the 1/gamma power on that alone, and the
    /// colour scaled by T(Y') / Y' -- ratios kept. A grey gives <see cref="Picture.GameGrey"/>
    /// (within 0.03%: that one rounds the way back to 0.895). The air shows its sky through it.
    /// </summary>
    public struct GameTonemap
    {
        /// <summary>False: the colour as it is (no tonemapper on the camera, it is off, or not Filmic).</summary>
        public bool On;

        public double Luminance, Boost, Gamma, A, B, C, D, E, F, W;

        /// <summary>The author's (the log, 2026-10-02): luminance 0.36, boost 1.15, gamma 2.2, A-F 0.63 0.23 0.10 0.70 0.01 0.30, W 11.2.</summary>
        public static GameTonemap Author
        {
            get
            {
                return new GameTonemap
                {
                    On = true, Luminance = 0.36, Boost = 1.15, Gamma = 2.2,
                    A = 0.63, B = 0.23, C = 0.10, D = 0.70, E = 0.01, F = 0.30, W = 11.2,
                };
            }
        }

        /// <summary>Into Hable's curve per unit of Y': boost x middle grey / luminance.</summary>
        public double Exposure
        {
            get
            {
                double luminance = Math.Max(1e-4, Luminance);
                double middleGrey = 1.03 - 2.0 / (2.0 + Math.Log10(luminance + 1.0));
                return Boost * middleGrey / luminance;
            }
        }

        /// <summary>Hable's curve at the white point (the curve is divided by it).</summary>
        public double White
        {
            get { return Hable(W); }
        }

        /// <summary>
        /// The wash round a bright sun (2026-11-14, the Sky tab's "Sun glare"): the scene luminance (Rec. 709) of a
        /// level white card under the clear sky, on the scale the sky is drawn at (SunGlare.ClearCard: the sun's height
        /// alone, not the cloud, the shade's rows or the game's sun as drawn), game units. 0: no wash
        /// (every caller but the sky's own; the shown colour exactly as before).
        /// </summary>
        public double WashCard;

        /// <summary>
        /// How much of the wash is held back as the sun's disc sets: 1 - its share over the horizon (SkyOverlay.DiscShare) --
        /// the wash is round a bright SUN, so none once it has set (the twilight sky, whatever its colour, is left as it is).
        /// 0 (unset): none held.
        /// </summary>
        public double WashHeld;

        /// <summary>
        /// The wash's span in white cards (a colour's scene luminance over <see cref="WashCard"/>): nothing up to
        /// <see cref="WashFrom"/> (the identity, exactly), all of it from <see cref="WashTo"/>, smooth on the
        /// log of the ratio between. From one card: the white the picture is exposed for (the display's white);
        /// the end fitted to the inZoi street picture's column above its sun (docs\inzoi\flare\fitwash.ps1: a
        /// 2-degree sun's sky 5 and 10 degrees up toward it, 24.5 and 12.5 clear cards, to #FFFFD9 and #FFECCC; got
        /// #FFFEDF and #FFEAC6, rms 0.014 in sRGB).
        /// </summary>
        public const double WashFrom = 1.0, WashTo = 1130.0;

        /// <summary>A scene colour (linear) as the tonemapper shows it (display linear).</summary>
        public Rgb Show(Rgb c)
        {
            if (!On)
                return c;

            double y = Math.Max(0.3239 * c.R + 0.6702 * c.G + 0.1228 * c.B, 1e-6);
            double t = Math.Pow(Math.Max(0.0, Hable(y * Exposure) / White), 1.0 / Math.Max(0.1, Gamma));
            return Wash(c * (t / y), c.Luminance, WashCard, WashFrom, WashTo, 1.0 - WashHeld);
        }

        /// <summary>
        /// The sky's wash (RealSky.cginc's RLSkyWash): a shown colour whose scene luminance stands over
        /// <see cref="WashFrom"/> white cards goes toward the white of its brightest channel -- the others catch
        /// up, as a camera's channels clip one by one (the progressive desaturation of highlights by how far
        /// they are into the shoulder, Fry 2017) -- all of it at <see cref="WashTo"/> cards. A grey is left as it
        /// is; anything at or under WashFrom cards, or with no card (0), is returned unchanged.
        /// </summary>
        public static Rgb Wash(Rgb shown, double sceneLuminance, double card)
        {
            return Wash(shown, sceneLuminance, card, WashFrom, WashTo, 1.0);
        }

        /// <summary>The same with its span given (the fit, tools and tests), the sun whole over the horizon.</summary>
        public static Rgb Wash(Rgb shown, double sceneLuminance, double card, double from, double to)
        {
            return Wash(shown, sceneLuminance, card, from, to, 1.0);
        }

        /// <summary>The same with the sun's disc's share over the horizon (0: no wash).</summary>
        public static Rgb Wash(Rgb shown, double sceneLuminance, double card, double from, double to, double sunShare)
        {
            if (!(card > 0.0) || !(sceneLuminance > from * card) || !(sunShare > 0.0))
                return shown;

            double top = Math.Max(shown.R, Math.Max(shown.G, shown.B));
            double w = WashWeight(sceneLuminance / card, from, to) * Ceiling(top) * Math.Min(1.0, sunShare);
            return Rgb.Lerp(shown, new Rgb(top, top, top), w);
        }

        /// <summary>
        /// The wash's gate on the shown colour itself: smoothstep from <see cref="CeilingFrom"/> to 1 of its brightest
        /// channel (before any clamp). The wash is a channel clipping: a colour none of whose channels nears the
        /// display's ceiling (a dim twilight sky, however many cards over a fallen card it stands) is left as it is.
        /// </summary>
        public static double Ceiling(double top)
        {
            double x = Math.Max(0.0, Math.Min(1.0, (top - CeilingFrom) / (1.0 - CeilingFrom)));
            return x * x * (3.0 - 2.0 * x);
        }

        /// <summary>Where the gate on the brightest shown channel starts (all of it at 1).</summary>
        public const double CeilingFrom = 0.8;

        /// <summary>The wash's share at this many white cards: smoothstep over the log of the ratio, from `from` to `to`.</summary>
        public static double WashWeight(double cards, double from, double to)
        {
            double x = Math.Max(0.0, Math.Min(1.0, Math.Log(Math.Max(cards, 1e-9) / from) / Math.Log(Math.Max(to / from, 1.0001))));
            return x * x * (3.0 - 2.0 * x);
        }

        public double Hable(double x)
        {
            return (x * (A * x + C * B) + D * E) / (x * (A * x + B) + D * F) - E / F;
        }
    }
}
