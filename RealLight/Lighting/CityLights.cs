using System;
using System.Collections.Generic;
using ColossalFramework;
using UnityEngine;

namespace RealLight.Lighting
{
    /// <summary>
    /// How built up the land round the camera's focus is, for the city's glow at night
    /// (LightFrame.CityGlowSky): the floor area of every standing building within a Gaussian of
    /// <see cref="Radius"/> m, over the land under it -- the floor-area ratio, the planners' measure
    /// of density (a suburb 0.3-0.8, a block of flats 2-4, a downtown more) -- as a share,
    /// FAR / (FAR + <see cref="HalfAt"/>). The more floors, the more windows and lamps. Pure (the
    /// sums) but for <see cref="Read"/>, which walks the game's buildings on the main thread.
    /// </summary>
    public static class CityLights
    {
        /// <summary>The Gaussian's sigma, m: a quarter of a city's width (the glow is the whole city's air).</summary>
        public const double Radius = 500.0;

        /// <summary>The floor-area ratio the share is a half at.</summary>
        public const double HalfAt = 0.5;

        /// <summary>A storey, m: a building's floor area is its volume over this.</summary>
        public const double Storey = 3.5;

        /// <summary>The share for a floor-area ratio.</summary>
        public static double Share(double floorAreaRatio)
        {
            double far = Math.Max(0.0, floorAreaRatio);
            return far / (far + HalfAt);
        }

        /// <summary>A building's weight in the floor-area ratio at distance d (m): the Gaussian over its area, 2 pi sigma^2.</summary>
        public static double Weight(double d2)
        {
            return Math.Exp(-d2 / (2.0 * Radius * Radius)) / (2.0 * Math.PI * Radius * Radius);
        }

        /// <summary>
        /// A building's floor area from its mesh grid (BuildingInfoGen.m_heights: 17 x 17 tops over
        /// m_min..m_max, 0 = none, the mesh's own heights): mean top x the grid's area / a storey.
        /// </summary>
        public static double FloorArea(float[] heights, double minX, double minZ, double maxX, double maxZ)
        {
            if (heights == null || heights.Length == 0)
                return 0.0;
            double sum = 0.0;
            for (int i = 0; i < heights.Length; i++)
                sum += Math.Max(0f, heights[i]);
            return sum / heights.Length * Math.Max(0.0, maxX - minX) * Math.Max(0.0, maxZ - minZ) / Storey;
        }

        private static readonly Dictionary<BuildingInfo, double> Floors = new Dictionary<BuildingInfo, double>();

        /// <summary>
        /// The floor-area ratio round (x, z): every standing building within 3 sigma (main thread;
        /// each kind's floor area worked out once).
        /// </summary>
        public static double Read(double x, double z, out int counted)
        {
            counted = 0;
            if (!Singleton<BuildingManager>.exists)
                return 0.0;
            double far = 0.0, most = 9.0 * Radius * Radius;
            Building[] buffer = Singleton<BuildingManager>.instance.m_buildings.m_buffer;
            for (int i = 1; i < buffer.Length; i++)
            {
                if ((buffer[i].m_flags & (Building.Flags.Created | Building.Flags.Deleted | Building.Flags.Collapsed)) != Building.Flags.Created)
                    continue;
                Vector3 p = buffer[i].m_position;
                double dx = p.x - x, dz = p.z - z, d2 = dx * dx + dz * dz;
                if (d2 > most)
                    continue;
                BuildingInfo info = buffer[i].Info;
                if (info == null)
                    continue;
                double floor;
                if (!Floors.TryGetValue(info, out floor))
                {
                    BuildingInfoGen gen = info.m_generatedInfo;
                    floor = gen != null ? FloorArea(gen.m_heights, gen.m_min.x, gen.m_min.z, gen.m_max.x, gen.m_max.z) : 0.0;
                    Floors[info] = floor;
                }
                far += floor * Weight(d2);
                counted++;
            }

            return far;
        }

        /// <summary>The kinds' floor areas are forgotten (a city unloaded: its prefabs go with it).</summary>
        public static void Forget()
        {
            Floors.Clear();
        }
    }
}
