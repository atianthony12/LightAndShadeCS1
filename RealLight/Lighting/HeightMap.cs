using System;

namespace RealLight.Lighting
{
    /// <summary>
    /// The city as a height field (step 11d): the top of whatever stands on each texel of a square of
    /// the map -- the terrain, and over it each building's mesh as the game measures it
    /// (BuildingInfoGen.m_heights) -- and, for one sun, the SUN'S SHADOW HEIGHT: the height below
    /// which a point there is in the shadow of what stands toward the sun. Pure: CityHeight fills it
    /// from the game on a worker thread and uploads it; the shaders (HeightField.cginc) read both, and
    /// the bench fills it from its own scene by ray casts.
    /// </summary>
    /// <remarks>
    /// Horizon mapping (Max, "Horizon mapping: shadows for bump-mapped surfaces", The Visual Computer
    /// 1988) on a height field, the sun's own horizon swept once per sun along its direction (as
    /// Timonen and Westerholm, "Scalable Height Field Self-Shadowing", Eurographics 2010, sweep theirs):
    /// S(x) = max(H(x), S(x + d u) - d tan h), u toward the sun, each texel from the one a texel
    /// nearer the sun -- one pass over the map, exact for what the map holds. No overhangs: a bridge
    /// or a tower's cantilever reads as solid to the ground.
    ///
    /// BuildingInfoGen.m_heights (IL of BuildingInfoBase.CalculateGeneratedInfo, 2026-10-25): 289
    /// floats, a 17 x 17 grid [z x 17 + x] over the mesh's bounds m_min..m_max in x and z (point i at
    /// m_min + i (m_max - m_min) / 16), each the highest point of any of its triangles over that point
    /// (a vertical segment from m_max.y + 10 down to m_min.y - 10; 0 where none), in the mesh's own
    /// space -- placed by Building.CalculateMeshPosition (its position, an offset along its length, a
    /// turn of m_angle about -y).
    /// </remarks>
    public sealed class HeightMap
    {
        public readonly int Size;

        /// <summary>Metres a texel.</summary>
        public readonly double Texel;

        /// <summary>The world x and z of texel (0, 0)'s corner; texel (x, z) is [z x Size + x], z up the texture.</summary>
        public readonly double OriginX, OriginZ;

        /// <summary>The top of the city, world y (m).</summary>
        public readonly float[] Height;

        /// <summary>The sun's shadow height for <see cref="SunDirection"/> (world y; null until swept).</summary>
        public float[] Sun;

        /// <summary>The direction toward the sun the shadow heights are for (unit, world).</summary>
        public double[] SunDirection;

        /// <summary>Nothing stands here (a texel never written, the map's outside): far below any ground.</summary>
        public const float Nothing = -10000f;

        /// <summary>The grid of BuildingInfoGen.m_heights: 17 x 17 points over the mesh's bounds.</summary>
        public const int Grid = 17;

        public HeightMap(int size, double texel, double originX, double originZ)
        {
            Size = size;
            Texel = texel;
            OriginX = originX;
            OriginZ = originZ;
            Height = new float[size * size];
            for (int i = 0; i < Height.Length; i++)
                Height[i] = Nothing;
        }

        private HeightMap(HeightMap other)
        {
            Size = other.Size;
            Texel = other.Texel;
            OriginX = other.OriginX;
            OriginZ = other.OriginZ;
            Height = other.Height;
        }

        /// <summary>A map of the same place and heights (the array shared, not copied), its own shadow heights: one thread sweeps it while another reads the first.</summary>
        public HeightMap SameHeights()
        {
            return new HeightMap(this);
        }

        /// <summary>A map of <paramref name="size"/> texels round a point, its corner on a multiple of 16 texels (so a moved map's texels line up).</summary>
        public static HeightMap Centred(int size, double texel, double x, double z)
        {
            double snap = 16.0 * texel;
            double ox = Math.Round((x - size * texel * 0.5) / snap) * snap;
            double oz = Math.Round((z - size * texel * 0.5) / snap) * snap;
            return new HeightMap(size, texel, ox, oz);
        }

        /// <summary>The world x of texel column <paramref name="x"/>'s centre.</summary>
        public double CentreX(int x)
        {
            return OriginX + (x + 0.5) * Texel;
        }

        public double CentreZ(int z)
        {
            return OriginZ + (z + 0.5) * Texel;
        }

        /// <summary>Every texel the terrain's height at its centre (world x, z -> y).</summary>
        public void Terrain(Func<float, float, float> height)
        {
            for (int z = 0; z < Size; z++)
            {
                float wz = (float)CentreZ(z);
                int row = z * Size;
                for (int x = 0; x < Size; x++)
                    Height[row + x] = Math.Max(Height[row + x], height((float)CentreX(x), wz));
            }
        }

        /// <summary>
        /// One building: its mesh placed at (mx, my, mz), its own x axis along world (axX, axZ) and its
        /// z axis along (azX, azZ) (unit, at right angles), m_heights over its bounds (minX, minZ) ..
        /// (maxX, maxZ). Each texel whose centre falls on the bounds takes the nearest grid point's top
        /// (a grid point at 0 has no mesh over it: left alone), and every grid point's top is put into
        /// the texel it falls on, so a building smaller than a texel still stands. Kept: the highest.
        /// </summary>
        public void Building(double mx, double my, double mz, double axX, double axZ, double azX, double azZ,
                             double minX, double minZ, double maxX, double maxZ, float[] heights)
        {
            if (heights == null || heights.Length < Grid * Grid || maxX <= minX || maxZ <= minZ)
                return;

            // The bounds' corners in the world: the texels to visit.
            double lo0 = double.MaxValue, hi0 = double.MinValue, lo1 = double.MaxValue, hi1 = double.MinValue;
            for (int c = 0; c < 4; c++)
            {
                double lx = (c & 1) == 0 ? minX : maxX, lz = (c & 2) == 0 ? minZ : maxZ;
                double wx = mx + lx * axX + lz * azX, wz = mz + lx * axZ + lz * azZ;
                lo0 = Math.Min(lo0, wx);
                hi0 = Math.Max(hi0, wx);
                lo1 = Math.Min(lo1, wz);
                hi1 = Math.Max(hi1, wz);
            }

            int x0 = Math.Max(0, (int)Math.Floor((lo0 - OriginX) / Texel)), x1 = Math.Min(Size - 1, (int)Math.Floor((hi0 - OriginX) / Texel));
            int z0 = Math.Max(0, (int)Math.Floor((lo1 - OriginZ) / Texel)), z1 = Math.Min(Size - 1, (int)Math.Floor((hi1 - OriginZ) / Texel));
            if (x0 > x1 || z0 > z1)
                return;

            double sx = (Grid - 1) / (maxX - minX), sz = (Grid - 1) / (maxZ - minZ);
            for (int z = z0; z <= z1; z++)
            {
                double dz = CentreZ(z) - mz;
                for (int x = x0; x <= x1; x++)
                {
                    double dx = CentreX(x) - mx;
                    double lx = dx * axX + dz * axZ, lz = dx * azX + dz * azZ;
                    if (lx < minX || lx > maxX || lz < minZ || lz > maxZ)
                        continue;
                    int i = (int)Math.Round((lx - minX) * sx), j = (int)Math.Round((lz - minZ) * sz);
                    float h = heights[j * Grid + i];
                    if (h > 0f)
                        Raise(z * Size + x, (float)(my + h));
                }
            }

            for (int j = 0; j < Grid; j++)
            {
                double lz = minZ + j / sz;
                for (int i = 0; i < Grid; i++)
                {
                    float h = heights[j * Grid + i];
                    if (h <= 0f)
                        continue;
                    double lx = minX + i / sx;
                    int x = (int)Math.Floor((mx + lx * axX + lz * azX - OriginX) / Texel);
                    int z = (int)Math.Floor((mz + lx * axZ + lz * azZ - OriginZ) / Texel);
                    if (x >= 0 && x < Size && z >= 0 && z < Size)
                        Raise(z * Size + x, (float)(my + h));
                }
            }
        }

        private void Raise(int i, float top)
        {
            if (top > Height[i])
                Height[i] = top;
        }

        /// <summary>The height at a world point, bilinear between texel centres (as the shaders' filtered read); <see cref="Nothing"/> outside.</summary>
        public float HeightAt(double x, double z)
        {
            return Bilinear(Height, x, z);
        }

        /// <summary>The sun's shadow height at a world point, as <see cref="HeightAt"/>.</summary>
        public float SunAt(double x, double z)
        {
            return Sun != null ? Bilinear(Sun, x, z) : Nothing;
        }

        public bool Contains(double x, double z)
        {
            return x >= OriginX && z >= OriginZ && x < OriginX + Size * Texel && z < OriginZ + Size * Texel;
        }

        private float Bilinear(float[] map, double x, double z)
        {
            if (!Contains(x, z))
                return Nothing;
            double fx = (x - OriginX) / Texel - 0.5, fz = (z - OriginZ) / Texel - 0.5;
            int ix = (int)Math.Floor(fx), iz = (int)Math.Floor(fz);
            double tx = fx - ix, tz = fz - iz;
            int x0 = Clamp(ix), x1 = Clamp(ix + 1), z0 = Clamp(iz), z1 = Clamp(iz + 1);
            double a = map[z0 * Size + x0] * (1.0 - tx) + map[z0 * Size + x1] * tx;
            double b = map[z1 * Size + x0] * (1.0 - tx) + map[z1 * Size + x1] * tx;
            return (float)(a * (1.0 - tz) + b * tz);
        }

        private int Clamp(int i)
        {
            return i < 0 ? 0 : i >= Size ? Size - 1 : i;
        }

        /// <summary>
        /// The sun's shadow height for a sun along <paramref name="sun"/> (unit, toward it): rays a
        /// texel apart, parallel to the sun's way, marched from the map's sun side in steps of a texel
        /// -- along each, S = max(H, S a step nearer the sun - the step x tan of the sun's height), H
        /// read as the shaders read it -- then each texel from the two rays either side of it at its
        /// distance along them (one interpolation: a sweep from texel to texel blurred the long
        /// shadows of a low sun step by step, 13 of 4000 points told wrong away from any edge, the
        /// bench 2026-10-25). A ray starts from <paramref name="outer"/>'s shadow height where it
        /// enters this map (a larger map's: what stands outside), else from nothing. A sun at or under
        /// the horizon: no shadow height (nothing is lit to shade). ~3 Size^2 reads.
        /// </summary>
        public void SweepSun(double[] sun, HeightMap outer)
        {
            SweepSun(sun, outer, null, null);
        }

        /// <summary>
        /// <see cref="SweepSun(double[], HeightMap)"/> into <paramref name="into"/> (Size^2, or null:
        /// a new array) with <paramref name="scratch"/> for the rays (<see cref="ScratchSize"/>, or
        /// null): a worker sweeping every quarter second reuses both (the whole map's rays are 33 MB).
        /// </summary>
        public void SweepSun(double[] sun, HeightMap outer, float[] into, float[] scratch)
        {
            var s = into != null && into.Length == Size * Size ? into : new float[Size * Size];
            double level = Math.Sqrt(sun[0] * sun[0] + sun[2] * sun[2]);
            SunDirection = new[] { sun[0], sun[1], sun[2] };
            if (sun[1] <= 0.0)
            {
                for (int i = 0; i < s.Length; i++)
                    s[i] = float.MaxValue;
                Sun = s;
                return;
            }

            if (level < 1e-6)
            {
                Array.Copy(Height, s, s.Length);
                Sun = s;
                return;
            }

            // u toward the sun (level), p across it; a point is c + a p - b u: a across, b away from the sun.
            double ux = sun[0] / level, uz = sun[2] / level, rise = sun[1] / level;
            double px = -uz, pz = ux;
            double half = Size * Texel * 0.5;
            double cx = OriginX + half, cz = OriginZ + half;
            double reach = RayReach(Size, Texel);
            int count = RayCount(Size, Texel);
            float drop = (float)(Texel * rise);
            float[] rays = scratch != null && scratch.Length >= count * count ? scratch : new float[count * count];
            for (int k = 0; k < count; k++)
            {
                double a = -reach + k * Texel;
                float last = Nothing;
                bool entered = false;
                for (int j = 0; j < count; j++)
                {
                    double b = -reach + j * Texel;
                    double wx = cx + a * px - b * ux, wz = cz + a * pz - b * uz;
                    float h = Nothing;
                    if (Contains(wx, wz))
                    {
                        if (!entered)
                        {
                            entered = true;
                            if (outer != null && outer.Sun != null)
                                last = outer.SunAt(wx + ux * Texel, wz + uz * Texel);
                        }

                        h = HeightAt(wx, wz);
                    }

                    last = Math.Max(h, last - drop);
                    rays[k * count + j] = last;
                }
            }

            for (int z = 0; z < Size; z++)
            {
                double dz = CentreZ(z) - cz;
                for (int x = 0; x < Size; x++)
                {
                    double dx = CentreX(x) - cx;
                    double fa = (dx * px + dz * pz + reach) / Texel, fb = (-(dx * ux + dz * uz) + reach) / Texel;
                    int k = Math.Max(0, Math.Min(count - 2, (int)Math.Floor(fa)));
                    int j = Math.Max(0, Math.Min(count - 2, (int)Math.Floor(fb)));
                    float ta = (float)(fa - k), tb = (float)(fb - j);
                    float r0 = rays[k * count + j] + (rays[k * count + j + 1] - rays[k * count + j]) * tb;
                    float r1 = rays[(k + 1) * count + j] + (rays[(k + 1) * count + j + 1] - rays[(k + 1) * count + j]) * tb;
                    int here = z * Size + x;
                    s[here] = Math.Max(Height[here], r0 + (r1 - r0) * ta);
                }
            }

            Sun = s;
        }

        private static double RayReach(int size, double texel)
        {
            return size * texel * 0.5 * Math.Sqrt(2.0) + texel;
        }

        private static int RayCount(int size, double texel)
        {
            return (int)Math.Ceiling(2.0 * RayReach(size, texel) / texel) + 1;
        }

        /// <summary>The rays' scratch a sweep of a map this size needs (floats).</summary>
        public static int ScratchSize(int size)
        {
            int count = RayCount(size, 1.0);
            return count * count;
        }

        /// <summary>
        /// Whether a world point is in the sun's shadow by the map, the slow way (for the tests): along
        /// the sun's direction in steps of a texel, any height over the ray (the map's bilinear read).
        /// </summary>
        public bool ShadowedByMarch(double x, double y, double z, double[] sun, double reach)
        {
            double level = Math.Sqrt(sun[0] * sun[0] + sun[2] * sun[2]);
            if (sun[1] <= 0.0)
                return true;
            if (level < 1e-6)
                return HeightAt(x, z) > y;
            double ux = sun[0] / level, uz = sun[2] / level, rise = sun[1] / level;
            for (double d = 0.0; d <= reach; d += Texel * 0.25)
            {
                double px = x + ux * d, pz = z + uz * d;
                if (!Contains(px, pz))
                    break;
                if (HeightAt(px, pz) > y + d * rise)
                    return true;
            }

            return false;
        }

        /// <summary>The heights as IEEE half floats (Unity's RHalf), row by row: for Texture2D.LoadRawTextureData.</summary>
        public static byte[] Halves(float[] values)
        {
            return Halves(values, null);
        }

        /// <summary><see cref="Halves(float[])"/> into <paramref name="into"/> when it is the right size.</summary>
        public static byte[] Halves(float[] values, byte[] into)
        {
            byte[] bytes = into != null && into.Length == values.Length * 2 ? into : new byte[values.Length * 2];
            for (int i = 0; i < values.Length; i++)
            {
                ushort h = Half(values[i]);
                bytes[i * 2] = (byte)h;
                bytes[i * 2 + 1] = (byte)(h >> 8);
            }

            return bytes;
        }

        /// <summary>A float as an IEEE 754 half, rounded to nearest; past the half's range its largest number (no infinities: a filtered read stays a number).</summary>
        public static ushort Half(float value)
        {
            if (float.IsNaN(value))
                return 0;
            float v = Math.Max(-65504f, Math.Min(65504f, value));
            // The bits through a union, not BitConverter.GetBytes: that made a byte array per value (12-06: ~100 MB
            // bursts in the allocation probe, one map's worth each time the height maps were remade).
            uint bits = new FloatBits { F = v }.U;
            uint sign = (bits >> 16) & 0x8000u;
            int exponent = (int)((bits >> 23) & 0xFF) - 127 + 15;
            uint mantissa = bits & 0x7FFFFFu;
            if (exponent <= 0)
            {
                if (exponent < -10)
                    return (ushort)sign;
                mantissa |= 0x800000u;
                int shift = 14 - exponent;
                uint half = mantissa >> shift;
                uint rest = mantissa & ((1u << shift) - 1u);
                uint mid = 1u << (shift - 1);
                if (rest > mid || (rest == mid && (half & 1u) != 0))
                    half++;
                return (ushort)(sign | half);
            }

            uint result = sign | ((uint)exponent << 10) | (mantissa >> 13);
            uint low = mantissa & 0x1FFFu;
            if (low > 0x1000u || (low == 0x1000u && (result & 1u) != 0))
                result++;
            return (ushort)Math.Min(result, sign | 0x7BFFu);
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit)]
        private struct FloatBits
        {
            [System.Runtime.InteropServices.FieldOffset(0)] public float F;
            [System.Runtime.InteropServices.FieldOffset(0)] public uint U;
        }

        /// <summary>The map's place for the shaders: (origin x, origin z, 1 / its width, its texel), metres.</summary>
        public void Mapping(out double x, out double y, out double z, out double w)
        {
            x = OriginX;
            y = OriginZ;
            z = 1.0 / (Size * Texel);
            w = Texel;
        }
    }
}
