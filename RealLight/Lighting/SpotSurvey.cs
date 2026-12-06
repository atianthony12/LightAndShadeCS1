using System;
using System.Collections.Generic;
using System.Text;
using ColossalFramework;
using UnityEngine;

namespace RealLight.Lighting
{
    /// <summary>
    /// The placed spotlights, as the game bakes them into its areas' light meshes
    /// (LightEffect.PopulateGroupData, LightGroupPatch), for the log: what each one's beam is -- its
    /// half angle, range, intensity, leak, how far its axis tilts from straight up -- and whose it is.
    /// The author, 2026-10-30, of floodlights on a church facade: the Spotlight edge's change did not
    /// show; a V up the wall only shows for a narrow beam, so: how wide are they?
    /// </summary>
    /// <remarks>
    /// The axis as the game's (IL): LookRotation(dir) x m_lightRotation x forward. Kept by position
    /// and effect (an area rebuilt bakes its lamps again), at most <see cref="Most"/>.
    /// </remarks>
    public static class SpotSurvey
    {
        private const int Most = 100000;

        /// <summary>Within this of the camera's focus (m), the nearest <see cref="Listed"/> listed.</summary>
        private const float Near = 400f;

        private const int Listed = 8;

        private struct Spot
        {
            public Vector3 Position, Axis;
            public float HalfAngle, Range, Intensity, Leak;
            public string Effect, Owner;
        }

        private static readonly Dictionary<string, Spot> Spots = new Dictionary<string, Spot>();
        private static readonly object Gate = new object();
        private static bool _failed;
        private static string _lastLine;

        /// <summary>From LightGroupPatch: one placed spot baked (its LightEffect's private fields handed over).</summary>
        public static void Record(LightEffect effect, InstanceID id, Vector3 pos, Vector3 dir, Quaternion rotation, float spotAngle, float range, float intensity, float leak)
        {
            if (_failed || effect == null)
                return;
            try
            {
                Vector3 axis = (dir.sqrMagnitude > 1e-8f ? Quaternion.LookRotation(dir) : Quaternion.identity) * (rotation * Vector3.forward);
                var spot = new Spot
                {
                    Position = pos,
                    Axis = axis.normalized,
                    HalfAngle = spotAngle * 0.5f,
                    Range = range,
                    Intensity = intensity,
                    Leak = leak,
                    Effect = effect.name,
                    Owner = Owner(id),
                };
                string key = effect.GetInstanceID() + "@" + Mathf.RoundToInt(pos.x * 10f) + "," + Mathf.RoundToInt(pos.y * 10f) + "," + Mathf.RoundToInt(pos.z * 10f);
                lock (Gate)
                {
                    if (Spots.Count < Most || Spots.ContainsKey(key))
                        Spots[key] = spot;
                }
            }
            catch (Exception e)
            {
                _failed = true;
                Log.Warn("spotlights: the survey stopped -- " + e.Message);
            }
        }

        /// <summary>
        /// The spotlights near <paramref name="focus"/>: how many by half angle, and the nearest few; null
        /// when it is the same as last time (logged only when it changes). <paramref name="lampShadows"/> and
        /// <paramref name="everyLamp"/> (Lamp shadows, Shadows from every street lamp) say which of them cast shadows.
        /// </summary>
        public static string Line(Vector3 focus, bool lampShadows, double everyLamp)
        {
            var near = new List<KeyValuePair<float, Spot>>();
            int total;
            lock (Gate)
            {
                total = Spots.Count;
                foreach (Spot s in Spots.Values)
                {
                    float d = Vector3.Distance(s.Position, focus);
                    if (d <= Near)
                        near.Add(new KeyValuePair<float, Spot>(d, s));
                }
            }

            near.Sort((a, b) => a.Key.CompareTo(b.Key));
            int narrow = 0, medium = 0, wide = 0, wider = 0;
            foreach (var n in near)
            {
                float h = n.Value.HalfAngle;
                if (h <= 15f) narrow++;
                else if (h <= 30f) medium++;
                else if (h <= Lamps.ShadowMostAngle) wide++;
                else wider++;
            }

            // Narrow spots walk the depth with Lamp shadows on; wider ones only with every street lamp's shadows too.
            string narrowShadows = lampShadows ? "" : " (no shadows: Lamp shadows off)";
            string widerShadows = !lampShadows ? "no shadows" : everyLamp > 0.0
                ? "every-lamp shadows at " + (everyLamp * 100.0).ToString("F0") + "%"
                : "no shadows";
            var line = new StringBuilder("spotlights: " + near.Count + " placed within " + Near.ToString("F0") + " m of the focus (" + total + " on the map) -- half angle " +
                                         "up to 15 deg " + narrow + ", 15-30 " + medium + ", 30-" + Lamps.ShadowMostAngle.ToString("F0") + " " + wide + narrowShadows +
                                         ", wider (" + widerShadows + ") " + wider);
            for (int i = 0; i < near.Count && i < Listed; i++)
            {
                Spot s = near[i].Value;
                float tilt = Mathf.Asin(Mathf.Clamp(s.Axis.y, -1f, 1f)) * Mathf.Rad2Deg;
                // To 5 m: the line logs only when it changes, not at every step of the camera.
                line.Append(" | " + (Mathf.Round(near[i].Key / 5f) * 5f).ToString("F0") + " m: '" + s.Effect + "' on '" + s.Owner + "' half angle " + s.HalfAngle.ToString("F1") +
                            " deg, range " + s.Range.ToString("F1") + " m, intensity " + s.Intensity.ToString("F2") + ", leak " + s.Leak.ToString("F2") +
                            ", axis " + (tilt >= 0f ? tilt.ToString("F0") + " deg up" : (-tilt).ToString("F0") + " deg down") +
                            ", a V on a wall 0.3 m away starts " + (0.3f / Mathf.Tan(Mathf.Max(s.HalfAngle, 0.5f) * Mathf.Deg2Rad)).ToString("F2") + " m along it");
            }

            string text = line.ToString();
            if (text == _lastLine)
                return null;
            _lastLine = text;
            return text;
        }

        /// <summary>A new city: nothing kept from the last.</summary>
        public static void Clear()
        {
            lock (Gate)
                Spots.Clear();
            _lastLine = null;
        }

        private static string Owner(InstanceID id)
        {
            if (id.Building != 0 && Singleton<BuildingManager>.exists)
            {
                BuildingInfo info = Singleton<BuildingManager>.instance.m_buildings.m_buffer[id.Building].Info;
                return info != null ? info.name : "a building";
            }

            if (id.Prop != 0)
                return "a prop";
            if (id.NetSegment != 0)
                return "a road";
            return "something else";
        }
    }
}
