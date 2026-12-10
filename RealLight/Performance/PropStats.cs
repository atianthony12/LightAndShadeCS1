using System.Collections.Generic;
using System.Text;

namespace RealLight.Performance
{
    /// <summary>
    /// What became of a near prop the game drew one by one (PropBatcher's wrapper decides). By
    /// VALUE, append only: PropStats.ByWay is indexed by it.
    /// </summary>
    public enum PropWay
    {
        /// <summary>Drawn in a batch of up to 16 with the game's MULTI_INSTANCE shader variant.</summary>
        Batched = 0,
        /// <summary>Could be batched; batching is off.</summary>
        Batchable = 1,
        /// <summary>Could be batched, but its kind was drawn fewer than twice last frame.</summary>
        Rare = 2,
        /// <summary>Could be batched; its batch mesh is not built yet (this frame's build time or the memory budget).</summary>
        Waiting = 3,
        /// <summary>The game's LOD mesh drawn singly (the prop has no combined LOD material).</summary>
        LodMesh = 4,
        /// <summary>A shader other than the one whose multi-instance variant was checked.</summary>
        Shader = 5,
        /// <summary>m_rollLocation: the material is changed for each draw.</summary>
        Rolling = 6,
        Billboard = 7,
        /// <summary>Needs the terrain's height or water map in its draw.</summary>
        HeightMap = 8,
        /// <summary>Tilted, mirrored or stretched: the shader's copies only turn about the vertical and scale evenly.</summary>
        Tilted = 9,
        /// <summary>Over 16,250 vertices: not even 4 copies fit one 16-bit index buffer.</summary>
        TooManyVertices = 10,
        /// <summary>Its mesh cannot be read (uploaded without a copy) or lacks normals, tangents or uv.</summary>
        MeshData = 11,
        /// <summary>Another mesh, material, camera or submesh than the game's own.</summary>
        Other = 12,
        /// <summary>On the graphics card: every near prop of its kind in one draw (PropInstancer).</summary>
        Instanced = 13,
        /// <summary>A decal at a scale other than 1 (Prop Control's resize): the decal shader's batched copies ignore the scale.</summary>
        ScaledDecal = 14,
    }

    /// <summary>Who asked for the draw: the render system whose EndRendering was running (RenderProbe).</summary>
    public enum PropDrawer
    {
        Buildings = 0,
        Networks = 1,
        FreeProps = 2,
        Other = 3,
    }

    /// <summary>One kind of prop (PropInfo) over a window, a frame. PURE.</summary>
    public sealed class PropTypeStats
    {
        public string Name;
        public string Shader;
        public int Vertices;

        /// <summary>Copies in its batch mesh: 16, 8 or 4; 0 when too big.</summary>
        public int Tier;

        /// <summary>The kind's main way: what stops it batching, or Batched / Batchable.</summary>
        public PropWay Way;

        public double Near, Batched, Instanced, VcFloor;

        /// <summary>Its full-detail distance now, and the game's own formula's (PropInfo.RefreshLevelOfDetail, before any mod).</summary>
        public double LodDistance, GameLodDistance;
    }

    /// <summary>
    /// The near props of one window (FrameRecorder's two seconds), averaged a frame: how the game's
    /// one-by-one draws were drawn, why the others could not batch, who asked for them. PURE.
    /// </summary>
    public sealed class PropStats
    {
        public const int WayCount = 15;
        public const int DrawerCount = 4;

        public bool BatchingOn;

        /// <summary>PropInstancer took props this window, and its draws a frame.</summary>
        public bool InstancingOn;
        public double InstancedDraws;
        public int Frames;

        /// <summary>Near draws a frame that came through PropInstance.RenderInstance (full-detail and singly drawn LOD meshes).</summary>
        public double Near;

        public readonly double[] ByWay = new double[WayCount];
        public readonly double[] ByDrawer = new double[DrawerCount];

        /// <summary>The batches' draws a frame, and the batches of one drawn as the game would.</summary>
        public double BatchDraws, SingleFlushes;

        /// <summary>
        /// The draws a frame if every prop that could batch did, 16 (or its tier) to a call per kind
        /// per frame (BatchDrawsFor), and the rest one by one. The best case: the batcher also
        /// splits a kind's batches by distance.
        /// </summary>
        public double IdealDraws;

        /// <summary>Near draws a frame farther than the game's own full-detail distance (Visibility Control's floor).</summary>
        public double VcFloor;

        /// <summary>PropManager's own count of one-by-one draws a frame (DrawCallData.m_defaultCalls).</summary>
        public double GameDefault;

        public int KindsSeen, KindsBuilt;
        public double MeshMB, BudgetMB;

        /// <summary>Building batch meshes, milliseconds a frame.</summary>
        public double BuildMs;

        public readonly List<PropTypeStats> Top = new List<PropTypeStats>();

        /// <summary>The draws that could batch, batched or not.</summary>
        public double CouldBatch
        {
            get { return ByWay[(int)PropWay.Batched] + ByWay[(int)PropWay.Batchable] + ByWay[(int)PropWay.Rare] + ByWay[(int)PropWay.Waiting]; }
        }

        /// <summary>The draws a frame the near props cost now: the ones left one by one, plus the batches.</summary>
        public double DrawsNow
        {
            get { return Near - ByWay[(int)PropWay.Batched] - ByWay[(int)PropWay.Instanced] + BatchDraws + SingleFlushes + InstancedDraws; }
        }

        /// <summary>A kind's draws for n props in a frame: batched by its tier when 2 or more, else one each.</summary>
        public static int BatchDrawsFor(int n, int tier)
        {
            if (n < 2 || tier < 2)
                return n;
            return (n + tier - 1) / tier;
        }

        public static string Label(PropWay way)
        {
            switch (way)
            {
                case PropWay.Batched: return "batched";
                case PropWay.Batchable: return "could batch";
                case PropWay.Rare: return "kind seen once";
                case PropWay.Waiting: return "batch mesh not built yet";
                case PropWay.LodMesh: return "LOD mesh, one by one";
                case PropWay.Shader: return "another shader";
                case PropWay.Rolling: return "rolling texture";
                case PropWay.Billboard: return "event billboard";
                case PropWay.HeightMap: return "height/water map";
                case PropWay.Tilted: return "tilted or stretched";
                case PropWay.TooManyVertices: return "too many vertices";
                case PropWay.MeshData: return "mesh not readable";
                case PropWay.Other: return "other mesh/material";
                case PropWay.Instanced: return "on the graphics card";
                case PropWay.ScaledDecal: return "resized decal";
            }

            return way.ToString();
        }

        public static string Label(PropDrawer drawer)
        {
            switch (drawer)
            {
                case PropDrawer.Buildings: return "buildings";
                case PropDrawer.Networks: return "roads";
                case PropDrawer.FreeProps: return "free props";
            }

            return "other";
        }

        /// <summary>The ways that keep props one by one (not Batched/Batchable), the most draws first.</summary>
        public List<PropWay> Blockers()
        {
            var list = new List<PropWay>();
            for (int i = 0; i < WayCount; i++)
            {
                if (i != (int)PropWay.Batched && i != (int)PropWay.Batchable && i != (int)PropWay.Instanced && ByWay[i] >= 0.5)
                    list.Add((PropWay)i);
            }

            list.Sort((a, b) => ByWay[(int)b].CompareTo(ByWay[(int)a]));
            return list;
        }

        /// <summary>The log's line(s): the totals, then up to <paramref name="top"/> kinds, one a line.</summary>
        public string Describe(int top)
        {
            var sb = new StringBuilder();
            sb.Append("near props ").Append(Snapshot.F(Near, 0)).Append(" a frame (the game counts ").Append(Snapshot.F(GameDefault, 0))
              .Append("), batching ").Append(BatchingOn ? "ON" : "off").Append(", ").Append(Frames).Append(" frames | ");
            if (BatchingOn)
                sb.Append("batched ").Append(Snapshot.F(ByWay[(int)PropWay.Batched], 0)).Append(" in ").Append(Snapshot.F(BatchDraws, 0))
                  .Append(" draws (+").Append(Snapshot.F(SingleFlushes, 0)).Append(" batches of one)");
            else
                sb.Append("could batch ").Append(Snapshot.F(CouldBatch, 0));
            if (InstancingOn || ByWay[(int)PropWay.Instanced] >= 0.5)
                sb.Append(" | on the graphics card ").Append(Snapshot.F(ByWay[(int)PropWay.Instanced], 0)).Append(" in ")
                  .Append(Snapshot.F(InstancedDraws, 0)).Append(" draws");
            sb.Append(" | prop draws now ").Append(Snapshot.F(DrawsNow, 0)).Append(", at best ").Append(Snapshot.F(IdealDraws, 0)).Append(" | ways:");
            for (int i = 0; i < WayCount; i++)
            {
                if (ByWay[i] >= 0.5)
                    sb.Append(' ').Append(((PropWay)i).ToString()).Append(' ').Append(Snapshot.F(ByWay[i], 0));
            }

            sb.Append(" | by:");
            for (int i = 0; i < DrawerCount; i++)
                sb.Append(' ').Append(Label((PropDrawer)i)).Append(' ').Append(Snapshot.F(ByDrawer[i], 0));
            sb.Append(" | beyond the game's own distance (Visibility Control) ").Append(Snapshot.F(VcFloor, 0))
              .Append(" | batch meshes ").Append(KindsBuilt).Append(" kinds, ").Append(Snapshot.F(MeshMB, 1)).Append(" of ").Append(Snapshot.F(BudgetMB, 0))
              .Append(" MB, building ").Append(Snapshot.F(BuildMs, 2)).Append(" ms a frame | ").Append(KindsSeen).Append(" kinds seen");

            for (int i = 0; i < Top.Count && i < top; i++)
            {
                PropTypeStats t = Top[i];
                sb.Append("\n  ").Append(i + 1).Append(". ").Append(t.Name).Append(": ").Append(Snapshot.F(t.Near, 1)).Append(" a frame, ")
                  .Append(t.Way == PropWay.Batched ? "batched " + Snapshot.F(t.Batched, 1) :
                          t.Way == PropWay.Instanced ? "on the graphics card " + Snapshot.F(t.Instanced, 1) : Label(t.Way))
                  .Append(", ").Append(t.Vertices).Append(" vertices (").Append(t.Tier > 0 ? t.Tier + " a batch" : "no batch").Append("), ")
                  .Append(t.Shader).Append(", full detail to ").Append(Snapshot.F(t.LodDistance, 0)).Append(" m (game ")
                  .Append(Snapshot.F(t.GameLodDistance, 0)).Append(')');
                if (t.VcFloor >= 0.05)
                    sb.Append(", ").Append(Snapshot.F(t.VcFloor, 1)).Append(" beyond the game's");
            }

            return sb.ToString();
        }
    }
}
