using System;

namespace RealLight.Performance
{
    /// <summary>
    /// "Full detail distance" on the Performance tab (2026-12-27; tried and tuned in a test mod of the author's): how far
    /// roads and buildings are drawn one by one before the game's own merged low-detail meshes take over
    /// (<see cref="FarMeshes"/>), and how far Intersection Marking Tool draws its markings. Past the markings' distance its
    /// fillers and street lights go on in low detail (<see cref="ImtFar"/>). The presets, and the sums; no game state.
    /// </summary>
    /// <remarks>
    /// The three sliders are what counts, the choice is their name: picking a preset sets them, moving one shows Custom.
    /// "Game default" is the sliders at the game's own distance (1000 m): everything only calls through and nothing changes, IMT's
    /// markings included (2026-12-27, the author's rule).
    /// Off for everyone at first, in no quality tier and in no look (the author's calls, 2026-12-27).
    /// </remarks>
    public static class DetailDistance
    {
        /// <summary>The choice's values, as the file has them. Permanent once released.</summary>
        public const int GameDefault = 0, Near = 1, Balanced = 2, Maximum = 3, Custom = 4;

        /// <summary>The game's own: past it a cell of the map is its merged mesh whatever we do.</summary>
        public const float GameReach = 1000f;

        /// <summary>Metres. The fillers and lamp posts drawn past <see cref="Markings"/> end at <see cref="Far"/>.</summary>
        public struct Limits
        {
            public float Buildings, Roads, Markings, Far;

            public Limits(float buildings, float roads, float markings, float far)
            {
                Buildings = buildings;
                Roads = roads;
                Markings = markings;
                Far = far;
            }

            /// <summary>A marking this far away is not IMT's to draw: past its own limit, or its road's.</summary>
            public bool HidesMarking(float distance)
            {
                return distance > Math.Min(Markings, Roads);
            }
        }

        private const float FarOfAll = 4000f;

        /// <summary>A preset's distances; Game default's for any other number.</summary>
        public static Limits Of(int preset)
        {
            switch (preset)
            {
                case Near: return new Limits(1000f, 750f, 300f, FarOfAll);
                case Balanced: return new Limits(750f, 500f, 200f, FarOfAll);
                case Maximum: return new Limits(400f, 400f, 150f, 2500f);
                default: return new Limits(GameReach, GameReach, GameReach, FarOfAll);
            }
        }

        /// <summary>The preset with these distances, else Custom.</summary>
        public static int Named(float buildings, float roads, float markings)
        {
            for (int preset = GameDefault; preset < Custom; preset++)
            {
                Limits l = Of(preset);
                if (Same(l.Buildings, buildings) && Same(l.Roads, roads) && Same(l.Markings, markings))
                    return preset;
            }

            return Custom;
        }

        private static bool Same(float a, float b)
        {
            return Math.Abs(a - b) < 0.5f;
        }

        /// <summary>
        /// How far away something counts as: from the camera, but near the point looked at from there when that is nearer, so what
        /// is being inspected keeps its detail with the camera far behind.
        /// </summary>
        public static float Distance(float eye, float focus)
        {
            return focus <= 300f ? Math.Min(eye, focus) : eye;
        }

        // ---------------------------------------------------------------- the settings

        /// <summary>The hooks it needs are all in; else its rows are grey and nothing is limited.</summary>
        public static bool Hooked
        {
            get { return DetailGate.Hooked; }
        }

        /// <summary>The player has it on and it can work.</summary>
        public static bool On
        {
            get { return Hooked && Settings.DetailDistance != null && Settings.DetailDistance.value != GameDefault; }
        }

        /// <summary>The distances in the settings.</summary>
        public static Limits Set
        {
            get
            {
                return new Limits(Settings.DetailBuildings.value, Settings.DetailRoads.value, Settings.DetailMarkings.value, Of(Settings.DetailDistance.value).Far);
            }
        }

        /// <summary>The choice was made: a preset sets the sliders; Custom leaves them, and is then named by what they are.</summary>
        public static void Apply()
        {
            int preset = Settings.DetailDistance.value;
            if (preset < GameDefault || preset >= Custom)
            {
                Sync();
                return;
            }

            Limits l = Of(preset);
            Settings.DetailBuildings.value = l.Buildings;
            Settings.DetailRoads.value = l.Roads;
            Settings.DetailMarkings.value = l.Markings;
        }

        /// <summary>A slider was moved: the choice names what they are now.</summary>
        public static void Sync()
        {
            Settings.DetailDistance.value = Named(Settings.DetailBuildings.value, Settings.DetailRoads.value, Settings.DetailMarkings.value);
        }

        /// <summary>
        /// After the file is read, the choice and the sliders agree: a preset named in it wins over sliders edited beside it;
        /// Custom, or no choice in the file, is named by the sliders. True when something changed.
        /// </summary>
        public static bool Align(bool missing)
        {
            string before = Describe();
            if (missing)
                Sync();
            else
                Apply();
            return Describe() != before;
        }

        /// <summary>For the log.</summary>
        public static string Describe()
        {
            string[] names = { "Game default", "Near", "Balanced", "Maximum speed", "Custom" };
            int preset = Settings.DetailDistance.value;
            return (preset >= 0 && preset < names.Length ? names[preset] : preset.ToString()) + " (buildings " + Settings.DetailBuildings.value.ToString("F0") +
                   " m, roads " + Settings.DetailRoads.value.ToString("F0") + " m, IMT markings " + Settings.DetailMarkings.value.ToString("F0") + " m)";
        }
    }
}
