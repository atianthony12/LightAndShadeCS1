using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using ColossalFramework;
using ColossalFramework.Math;
using UnityEngine;

namespace RealLight.Performance
{
    /// <summary>
    /// What the city's props are, counted once a city has drawn a while (2026-12-02, before the props table: the
    /// author's "Yes, start it" on putting every prop on the graphics card). Three sources -- free props
    /// (PropManager), buildings' props (BuildingInfo.m_props, as BuildingAI.RenderProps chooses them) and lanes'
    /// props (NetLaneProps, as NetLane.RenderInstance repeats them) -- each split by what a table on the graphics
    /// card would have to do with them: plain props the instanced shader draws, decals, props on a height or
    /// water map, props with effects (lamp lights: run on the CPU every frame), event billboards, rolling parts,
    /// other shaders, trees. Logged as "props census:" lines; nothing changes. Lane props are an upper bound (the
    /// lanes' and nodes' flag conditions are not applied).
    /// </summary>
    public static class PropCensus
    {
        private const float AfterSeconds = 40f;

        private enum Kind
        {
            Plain,
            Decal,
            HeightMap,
            WaterMap,
            Effects,
            Billboard,
            Rolling,
            OtherShader,
            NotDrawn,
            Tree,
        }

        private static readonly int KindCount = Enum.GetValues(typeof(Kind)).Length;
        private const string PropShader = "Custom/Props/Prop/Default";

        private static float _due = -1f;
        private static bool _done;

        /// <summary>A new city: counted again <see cref="AfterSeconds"/> after it opened.</summary>
        public static void Begin()
        {
            _due = Time.realtimeSinceStartup + AfterSeconds;
            _done = false;
        }

        public static void Clear()
        {
            _due = -1f;
            _done = false;
        }

        public static void Tick()
        {
            if (_done || _due < 0f || Time.realtimeSinceStartup < _due)
                return;
            _done = true;
            try
            {
                Count();
            }
            catch (Exception e)
            {
                Log.Warn("props census: could not count (" + e.GetType().Name + ": " + e.Message + ")");
            }
        }

        private sealed class Tally
        {
            public readonly double[] ByKind = new double[KindCount];
            public readonly Dictionary<PrefabInfo, double> ByPrefab = new Dictionary<PrefabInfo, double>();
            public double Total;
            public int Owners;

            public void Add(PrefabInfo info, Kind kind, double n)
            {
                if (n <= 0)
                    return;
                ByKind[(int)kind] += n;
                Total += n;
                double had;
                ByPrefab.TryGetValue(info, out had);
                ByPrefab[info] = had + n;
            }
        }

        private static Kind Classify(PropInfo p)
        {
            if (!p.m_hasRenderer)
                return p.m_hasEffects ? Kind.Effects : Kind.NotDrawn;
            if (p.m_isDecal)
                return Kind.Decal;
            if (p.m_requireWaterMap)
                return Kind.WaterMap;
            if (p.m_requireHeightMap)
                return Kind.HeightMap;
            if (p.m_hasEffects)
                return Kind.Effects;
            if (p.m_eventBillboard)
                return Kind.Billboard;
            if (p.m_rollLocation != null)
                return Kind.Rolling;
            Shader shader = p.m_material != null ? p.m_material.shader : null;
            if (shader == null || shader.name != PropShader || p.m_mesh == null)
                return Kind.OtherShader;
            return Kind.Plain;
        }

        private static void Count()
        {
            long t0 = Stopwatch.GetTimestamp();
            Tally free = FreeProps();
            Tally buildings = BuildingProps();
            Tally lanes = LaneProps();
            double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;

            Log.Msg("props census: counted in " + ms.ToString("F0") + " ms (once; nothing changes). Plain = the instanced prop shader can draw it; " +
                    "effects = lamp lights run on the CPU each frame; lanes are an upper bound");
            Line("free props", free, "props");
            Line("buildings' props", buildings, "buildings");
            Line("lanes' props", lanes, "segments");

            Snapshot s = FrameRecorder.Latest;
            if (s != null && s.Props != null)
                Log.Msg("props census: this view, near props by who draws them: " + s.Props.Describe(0));
        }

        private static void Line(string what, Tally t, string owners)
        {
            var sb = new StringBuilder("props census: ").Append(what).Append(' ').Append(t.Total.ToString("F0")).Append(" (on ")
                .Append(t.Owners).Append(' ').Append(owners).Append(')');
            for (int i = 0; i < KindCount; i++)
            {
                if (t.ByKind[i] >= 0.5)
                    sb.Append(" | ").Append(((Kind)i).ToString()).Append(' ').Append(t.ByKind[i].ToString("F0"));
            }

            var top = new List<KeyValuePair<PrefabInfo, double>>(t.ByPrefab);
            top.Sort((a, b) => b.Value.CompareTo(a.Value));
            sb.Append(" | most:");
            for (int i = 0; i < top.Count && i < 8; i++)
            {
                PrefabInfo info = top[i].Key;
                PropInfo p = info as PropInfo;
                string kind = p != null ? Classify(p).ToString() : "Tree";
                sb.Append(' ').Append(Short(info.name)).Append(" x").Append(top[i].Value.ToString("F0")).Append(" (").Append(kind).Append(')')
                    .Append(i + 1 < top.Count && i < 7 ? "," : "");
            }

            sb.Append(" | ").Append(t.ByPrefab.Count).Append(" kinds");
            Log.Msg(sb.ToString());
        }

        private static string Short(string name)
        {
            if (string.IsNullOrEmpty(name))
                return "?";
            if (name.EndsWith("_Data"))
                name = name.Substring(0, name.Length - 5);
            return name.Length > 40 ? name.Substring(0, 40) : name;
        }

        private static Tally FreeProps()
        {
            var t = new Tally();
            PropInstance[] props = Singleton<PropManager>.instance.m_props.m_buffer;
            for (int i = 1; i < props.Length; i++)
            {
                ushort flags = props[i].m_flags;
                // Created, and not deleted, hidden or blocked (PropInstance.RenderInstance skips 0x44).
                if ((flags & 1) == 0 || (flags & 2) != 0 || (flags & 0x44) != 0)
                    continue;
                PropInfo info = props[i].Info;
                if (info == null)
                    continue;
                t.Owners++;
                t.Add(info, Classify(info), 1);
            }

            return t;
        }

        private static Tally BuildingProps()
        {
            var t = new Tally();
            Building[] buildings = Singleton<BuildingManager>.instance.m_buildings.m_buffer;
            for (int i = 1; i < buildings.Length; i++)
            {
                Building.Flags flags = buildings[i].m_flags;
                if ((flags & Building.Flags.Created) == 0 || (flags & (Building.Flags.Deleted | Building.Flags.Hidden | Building.Flags.Collapsed)) != 0 ||
                    (flags & Building.Flags.Completed) == 0)
                    continue;
                BuildingInfo info = buildings[i].Info;
                if (info == null || info.m_props == null)
                    continue;
                t.Owners++;
                int length = buildings[i].Length;
                for (int p = 0; p < info.m_props.Length; p++)
                {
                    BuildingInfo.Prop prop = info.m_props[p];
                    var r = new Randomizer((i << 6) | prop.m_index);
                    if (r.Int32(100u) >= prop.m_probability || length < prop.m_requiredLength)
                        continue;
                    if (prop.m_finalProp != null)
                    {
                        PropInfo v = prop.m_finalProp.GetVariation(ref r);
                        if (v != null)
                            t.Add(v, Classify(v), 1);
                    }
                    else if (prop.m_finalTree != null)
                    {
                        t.Add(prop.m_finalTree, Kind.Tree, 1);
                    }
                }
            }

            return t;
        }

        private static Tally LaneProps()
        {
            var t = new Tally();
            NetManager nets = Singleton<NetManager>.instance;
            NetSegment[] segments = nets.m_segments.m_buffer;
            NetLane[] lanes = nets.m_lanes.m_buffer;
            for (int s = 1; s < segments.Length; s++)
            {
                if ((segments[s].m_flags & NetSegment.Flags.Created) == 0 || (segments[s].m_flags & NetSegment.Flags.Deleted) != 0)
                    continue;
                NetInfo info = segments[s].Info;
                if (info == null || info.m_lanes == null)
                    continue;
                t.Owners++;
                uint lane = segments[s].m_lanes;
                for (int k = 0; k < info.m_lanes.Length && lane != 0 && lane < lanes.Length; k++)
                {
                    NetLaneProps laneProps = info.m_lanes[k].m_laneProps;
                    float length = lanes[lane].m_length;
                    if (laneProps != null && laneProps.m_props != null)
                    {
                        foreach (NetLaneProps.Prop prop in laneProps.m_props)
                        {
                            if (prop == null || length < prop.m_minLength)
                                continue;
                            double n = prop.m_repeatDistance > 1f ? Math.Max(1, Mathf.RoundToInt(length / prop.m_repeatDistance)) : 1;
                            n *= prop.m_probability * 0.01;
                            if (prop.m_finalProp != null)
                                t.Add(prop.m_finalProp, Classify(prop.m_finalProp), n);
                            else if (prop.m_finalTree != null)
                                t.Add(prop.m_finalTree, Kind.Tree, n);
                        }
                    }

                    lane = lanes[lane].m_nextLane;
                }
            }

            return t;
        }
    }
}
