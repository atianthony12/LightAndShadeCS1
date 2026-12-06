using System;
using System.Collections.Generic;
using UnityEngine;

namespace RealLight.Lighting
{
    /// <summary>
    /// The textures' sharpness as Render It!'s texture rows set it (step 10, <see cref="Independence"/>):
    /// Texture.anisoLevel and mipMapBias, first on every texture loaded (its "general" row), then on the
    /// textures of every building, network, prop, citizen, vehicle and tree material by category, at
    /// the author's 'REAL Light' values. Done once a city (and again if someone else sets them since:
    /// a texture of each category is looked at every 2 s), each texture's own values kept and put back
    /// when Light and Shade lets go.
    /// </summary>
    /// <remarks>
    /// Render It!'s ModManager.UpdateTextures / Helpers.TextureHelper (IL, 2026-10-24):
    /// Object.FindObjectsOfType&lt;Texture&gt;() -> the general row; then for each PrefabCollection&lt;T&gt;
    /// (GetLoaded 0..LoadedCount) the materials' "_MainTex", "_XYSMap", "_ACIMap", "_APRMap",
    /// "_XYCAMap": buildings m_material (+ m_lodMaterial by the GENERAL row's LOD flag), networks'
    /// segments and nodes m_material (+ m_lodMaterial by theirs), props, vehicles and trees m_material
    /// (+ LOD by theirs), citizens m_lodMaterial only (by theirs). Its tables: aniso index i -> i + 1,
    /// mip bias index i -> -0.5 + 0.1 i. The game itself sets neither (only
    /// QualitySettings.anisotropicFiltering, from its options, which this leaves alone).
    /// </remarks>
    public sealed class TextureFiltering
    {
        private struct Filter
        {
            public int Aniso;
            public float Bias;
            public bool Lod;

            public Filter(int aniso, float bias, bool lod)
            {
                Aniso = aniso;
                Bias = bias;
                Lod = lod;
            }
        }

        // The author's 'REAL Light' rows (aniso index + 1, -0.5 + 0.1 x mip bias index, LODs too).
        private static readonly Filter General = new Filter(16, 0.2f, true);
        private static readonly Filter Buildings = new Filter(16, -0.5f, true); // LODs by the general row's flag
        private static readonly Filter Networks = new Filter(16, -0.5f, false);
        private static readonly Filter Props = new Filter(8, -0.5f, true);
        private static readonly Filter Citizens = new Filter(4, 0f, false);
        private static readonly Filter Vehicles = new Filter(4, 0f, false);
        private static readonly Filter Trees = new Filter(16, -0.5f, true);

        private static readonly string[] TextureNames = { "_MainTex", "_XYSMap", "_ACIMap", "_APRMap", "_XYCAMap" };

        private struct Found
        {
            public int Aniso;
            public float Bias;
        }

        private readonly Dictionary<Texture, Found> _found = new Dictionary<Texture, Found>();
        private readonly List<KeyValuePair<Texture, Found>> _sentinels = new List<KeyValuePair<Texture, Found>>();
        private readonly List<Texture> _candidates = new List<Texture>();
        private bool _held;
        private float _nextCheck;
        private int _sets;

        public bool Held
        {
            get { return _held; }
        }

        /// <summary>How many textures are Light and Shade's now, for the log.</summary>
        public int Count
        {
            get { return _found.Count; }
        }

        /// <summary>Every quarter second while Light and Shade's own are wanted: set once, set again if someone else changed them.</summary>
        public void Hold()
        {
            float now = Time.realtimeSinceStartup;
            if (_held)
            {
                if (now < _nextCheck)
                    return;
                _nextCheck = now + 2f;

                foreach (KeyValuePair<Texture, Found> s in _sentinels)
                {
                    if (s.Key != null && (s.Key.anisoLevel != s.Value.Aniso || Math.Abs(s.Key.mipMapBias - s.Value.Bias) > 1e-4f))
                    {
                        Log.Msg("textures: their sharpness set elsewhere (Render It!) -- Light and Shade's again");
                        Apply();
                        return;
                    }
                }

                return;
            }

            _held = true;
            _nextCheck = now + 2f;
            float started = Time.realtimeSinceStartup;
            Apply();
            Log.Msg("textures: Light and Shade's sharpness in Render It!'s place on " + _found.Count + " textures -- everything " + General.Aniso +
                    "x / mip bias " + Bias(General) + ", buildings, networks and trees " + Buildings.Aniso + "x / " + Bias(Buildings) +
                    ", props " + Props.Aniso + "x / " + Bias(Props) + ", vehicles " + Vehicles.Aniso + "x / " + Bias(Vehicles) + " (" +
                    ((Time.realtimeSinceStartup - started) * 1000f).ToString("F0") + " ms)");
        }

        public void GiveBack()
        {
            if (!_held)
                return;

            _held = false;
            int back = 0;
            foreach (KeyValuePair<Texture, Found> t in _found)
            {
                if (t.Key == null)
                    continue;
                t.Key.anisoLevel = t.Value.Aniso;
                t.Key.mipMapBias = t.Value.Bias;
                back++;
            }

            _found.Clear();
            _sentinels.Clear();
            Log.Msg("textures: their own sharpness again (" + back + " textures)");
        }

        private void Apply()
        {
            _candidates.Clear();
            _sets = 0;

            foreach (Texture t in UnityEngine.Object.FindObjectsOfType<Texture>())
                Set(t, General);

            int count = PrefabCollection<BuildingInfo>.LoadedCount();
            for (uint i = 0; i < count; i++)
            {
                BuildingInfo info = PrefabCollection<BuildingInfo>.GetLoaded(i);
                if (info == null)
                    continue;
                Materials(info.m_material, Buildings);
                if (General.Lod)
                    Materials(info.m_lodMaterial, Buildings);
            }

            count = PrefabCollection<NetInfo>.LoadedCount();
            for (uint i = 0; i < count; i++)
            {
                NetInfo info = PrefabCollection<NetInfo>.GetLoaded(i);
                if (info == null)
                    continue;
                if (info.m_segments != null)
                {
                    foreach (NetInfo.Segment s in info.m_segments)
                    {
                        if (s == null)
                            continue;
                        Materials(s.m_material, Networks);
                        if (Networks.Lod)
                            Materials(s.m_lodMaterial, Networks);
                    }
                }

                if (info.m_nodes != null)
                {
                    foreach (NetInfo.Node n in info.m_nodes)
                    {
                        if (n == null)
                            continue;
                        Materials(n.m_material, Networks);
                        if (Networks.Lod)
                            Materials(n.m_lodMaterial, Networks);
                    }
                }
            }

            count = PrefabCollection<PropInfo>.LoadedCount();
            for (uint i = 0; i < count; i++)
            {
                PropInfo info = PrefabCollection<PropInfo>.GetLoaded(i);
                if (info == null)
                    continue;
                Materials(info.m_material, Props);
                if (Props.Lod)
                    Materials(info.m_lodMaterial, Props);
            }

            // Citizens: their LOD material only, by their own LOD row (off in the profile: the general row's).
            count = PrefabCollection<CitizenInfo>.LoadedCount();
            for (uint i = 0; i < count; i++)
            {
                CitizenInfo info = PrefabCollection<CitizenInfo>.GetLoaded(i);
                if (info != null && Citizens.Lod)
                    Materials(info.m_lodMaterial, Citizens);
            }

            count = PrefabCollection<VehicleInfo>.LoadedCount();
            for (uint i = 0; i < count; i++)
            {
                VehicleInfo info = PrefabCollection<VehicleInfo>.GetLoaded(i);
                if (info == null)
                    continue;
                Materials(info.m_material, Vehicles);
                if (Vehicles.Lod)
                    Materials(info.m_lodMaterial, Vehicles);
            }

            count = PrefabCollection<TreeInfo>.LoadedCount();
            for (uint i = 0; i < count; i++)
            {
                TreeInfo info = PrefabCollection<TreeInfo>.GetLoaded(i);
                if (info == null)
                    continue;
                Materials(info.m_material, Trees);
                if (Trees.Lod)
                    Materials(info.m_lodMaterial, Trees);
            }

            // The textures looked at for someone else's writes: a few of every pass, as they ended up
            // (a texture two categories share keeps the last one's).
            _sentinels.Clear();
            foreach (Texture t in _candidates)
            {
                if (t != null)
                    _sentinels.Add(new KeyValuePair<Texture, Found>(t, new Found { Aniso = t.anisoLevel, Bias = t.mipMapBias }));
            }
        }

        private void Materials(Material material, Filter filter)
        {
            if (material == null)
                return;

            foreach (string name in TextureNames)
            {
                if (!material.HasProperty(name))
                    continue;
                Texture t = material.GetTexture(name);
                if (t != null)
                    Set(t, filter);
            }
        }

        private void Set(Texture t, Filter filter)
        {
            if (t == null)
                return;

            // The texture's own values the first time it is seen (the general pass sees nearly all of
            // them before the categories set theirs).
            if (!_found.ContainsKey(t))
                _found[t] = new Found { Aniso = t.anisoLevel, Bias = t.mipMapBias };

            if (t.anisoLevel != filter.Aniso)
                t.anisoLevel = filter.Aniso;
            if (t.mipMapBias != filter.Bias)
                t.mipMapBias = filter.Bias;

            if (_candidates.Count < 32 && _sets++ % 97 == 0)
                _candidates.Add(t);
        }

        private static string Bias(Filter f)
        {
            return f.Bias.ToString("+0.0;-0.0;0");
        }
    }
}
