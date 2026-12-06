using System.Collections.Generic;
using System.Text;

namespace RealLight.Performance
{
    /// <summary>One timed part of the networks' drawing, a frame. Depth: 0 under the networks' system, 1 inside a node or segment, 2 inside a lane. PURE.</summary>
    public sealed class NetPart
    {
        public string Name;
        public int Depth;
        public double Ms, Calls;
    }

    /// <summary>
    /// Where the networks' drawing time goes (NetProbe), averaged a frame over a window. Every time
    /// is inclusive: a part holds the parts listed under it. PURE.
    /// </summary>
    public sealed class NetStats
    {
        public readonly List<NetPart> Parts = new List<NetPart>();

        /// <summary>Other mods' transpilers on the timed methods: their cost is inside those methods' own time.</summary>
        public string Transpilers = "";

        /// <summary>What the parts are of, for the line: "roads" (NetProbe).</summary>
        public string Label = "roads";

        public NetPart Find(string name)
        {
            foreach (NetPart p in Parts)
            {
                if (p.Name == name)
                    return p;
            }

            return null;
        }

        /// <summary>The networks' system time left after the nodes and segments: the loop itself and the LOD batches at its end.</summary>
        public double Rest(double systemMs)
        {
            double inside = 0;
            foreach (NetPart p in Parts)
            {
                if (p.Depth == 0)
                    inside += p.Ms;
            }

            return systemMs - inside;
        }

        public string Describe(double systemMs)
        {
            var sb = new StringBuilder();
            sb.Append(Label).Append(" ").Append(Snapshot.F(systemMs, 1)).Append(" ms:");
            foreach (NetPart p in Parts)
            {
                sb.Append(p.Depth == 0 ? " | " : ", ").Append(p.Depth == 2 ? "> " : "").Append(p.Name).Append(' ').Append(Snapshot.F(p.Ms, 2))
                  .Append(" (").Append(Snapshot.F(p.Calls, 0)).Append(')');
            }

            sb.Append(" | rest of the loop ").Append(Snapshot.F(Rest(systemMs), 2));
            if (Transpilers.Length > 0)
                sb.Append(" | transpilers inside: ").Append(Transpilers);
            return sb.ToString();
        }
    }
}
