using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using ColossalFramework;
using HarmonyLib;
using UnityEngine;

namespace RealLight.Lighting
{
    /// <summary>
    /// The vehicles' lights over the other lamps, and the placed lamps' reach (the Light tab's
    /// "Headlight brightness" and "Lamp reach"), set by LightController each frame it holds the lamps;
    /// 1 = the game's. Read by the two prefixes below on the render thread; what becomes of each
    /// vehicle's light is <see cref="VehicleLights"/>'.
    /// </summary>
    /// <remarks>
    /// From the IL (2026-10-29): a lamp is a LightEffect, drawn by LightEffect.RenderEffect(InstanceID
    /// id, ...) -- Vehicle.RenderInstance passes the vehicle's id, props and buildings theirs -- which
    /// hands it to LightSystem.DrawLight(type, pos, dir, vel, color, intensity, range, spotAngle,
    /// spotLeaking, volume), batched into the arrays Custom/Lights/Group (RealLight/Lamps) draws. The
    /// range there sizes the lamp's volume and its falloff; RealLight/Lamps keeps the falloff of the
    /// game's range (_RLLampReach) so a longer reach lights farther without brightening near.
    /// </remarks>
    public static class LampScale
    {
        /// <summary>The vehicles' lights' intensity x this.</summary>
        public static float Car = 1f;

        /// <summary>Every lamp's range x this (only while Light and Shade's falloff draws: LampLight).</summary>
        public static float Reach = 1f;

        /// <summary>The most <see cref="Reach"/> can be (the Lamp reach row's 300%): the placed lamps' areas are bounded for it.</summary>
        public const float MostReach = 3f;

        /// <summary>
        /// While RealLight/Lamps draws the lamps (LampLight holds them): a vehicle's spot leak + <see
        /// cref="VehicleMark"/>, so the shader leaves vehicles' lights out of the spotlight shadows (a
        /// headlight shaded by its own car's body; hundreds of them at night) but for their own row
        /// (Headlight shadows, 2026-12-02: Lamps.HeadStop / HeadFace keep the car's body out). The game's
        /// shader would read it as a leak: never set without ours.
        /// </summary>
        public static bool MarkVehicles;

        /// <summary>Added to a vehicle's spot leak while <see cref="MarkVehicles"/> (Lamps.shader takes it back off).</summary>
        public const float VehicleMark = 2f;

        /// <summary>
        /// Instead of <see cref="VehicleMark"/> for a road vehicle's headlight, whose beam RealLight/Lamps spreads: the same mark
        /// and a quarter of a leak step. Never a bigger mark: other mods' halos read the leak too (Volumetric Weather's multiply
        /// their light by it, and were tuned with + 2), so + 6 would light the headlights' up to 3 times as bright there.
        /// </summary>
        public const float RoadHeadMark = VehicleMark + 0.25f / LeakSteps;

        /// <summary>A marked vehicle light's leak is a whole number of these (0.0005 off at the most), so that quarter step tells a road headlight.</summary>
        public const float LeakSteps = 1024f;

        /// <summary>A vehicle's spot leak as the shader is given it: with <see cref="RoadHeadMark"/> or <see cref="VehicleMark"/>.</summary>
        internal static float Marked(float leak, bool roadHead)
        {
            return Mathf.Round(leak * LeakSteps) / LeakSteps + (roadHead ? RoadHeadMark : VehicleMark);
        }

        /// <summary>
        /// A tail light's leak (none) instead: Lamps.shader then gives it no reach of its own (its range
        /// is drawn as it is: VehicleLights) and a soft cone whatever the Spot edge.
        /// </summary>
        public const float TailMark = 4f;

        /// <summary>
        /// How far the vehicles' lights are seen, x the game's (the Light tab's "Vehicle light
        /// distance"): each vehicle light's own fade (LightEffect.m_fadeStartDistance/EndDistance, past
        /// whose end it is not drawn) and, from dusk to dawn, the distance a vehicle with lights is drawn
        /// at (its lights are drawn only with it). 1 = the game's.
        /// </summary>
        public static float CarDistance = 1f;

        /// <summary>The farthest fade end among the vehicles' lights seen, the game's own (for the detail line; 0 = none seen yet).</summary>
        public static float CarFadeEnd;

        /// <summary>True while LightEffect.RenderEffect draws a vehicle's light.</summary>
        internal static bool Vehicle;

        /// <summary>True while LightEffect.RenderEffect draws any lamp.</summary>
        internal static bool InEffect;

        /// <summary>True while a tool draws its things: a light drawn then outside a LightEffect is the mouse's (<see cref="MouseLightPatch"/>).</summary>
        internal static bool InTool;

        /// <summary>All back to the game's.</summary>
        public static void Reset()
        {
            Car = 1f;
            Reach = 1f;
            CarDistance = 1f;
            MarkVehicles = false;
            VehicleLights.Reset();
        }

        /// <summary>
        /// A vehicle's draw distance as Vehicle.RenderInstance reads it (VehicleDistancePatch): the
        /// game's x <see cref="CarDistance"/> for a vehicle with effects (its lights) while lamps may be
        /// lit -- the game's daylight intensity is the hours from sunrise / to sunset (DayNightProperties.
        /// Refresh, IL), full from sunset, none from an hour after sunrise -- else the game's.
        /// </summary>
        public static float VehicleDistance(VehicleInfoBase info)
        {
            float distance = info.m_maxRenderDistance;
            if (CarDistance <= 1.001f)
                return distance;
            var vehicle = info as VehicleInfo;
            if ((object)vehicle == null || vehicle.m_effects == null || vehicle.m_effects.Length == 0)
                return distance;
            float night = Mathf.Clamp01(1f - Singleton<RenderManager>.instance.lightSystem.DayLightIntensity);
            return distance * (1f + (CarDistance - 1f) * night);
        }
    }

    [HarmonyPatch(typeof(LightEffect), "RenderEffect")]
    internal static class LightEffectPatch
    {
        /// <summary>
        /// The game's fade distances of each light a vehicle has drawn are kept (VehicleLights.Known): a
        /// vehicle's light is drawn with them x <see cref="LampScale.CarDistance"/>, anything else sharing
        /// the effect with the game's. Set before every draw, never restored after, so a throw in between
        /// costs nothing.
        /// </summary>
        private static void Prefix(LightEffect __instance, InstanceID id, ref float ___m_fadeStartDistance, ref float ___m_fadeEndDistance)
        {
            bool vehicle = id.Vehicle != 0;
            LampScale.Vehicle = vehicle;
            LampScale.InEffect = true;
            VehicleLights.Effect effect;
            if (vehicle)
            {
                effect = VehicleLights.Known(__instance, ___m_fadeStartDistance, ___m_fadeEndDistance);
                VehicleLights.LampEffect(effect, id.Vehicle);
            }
            else if (!VehicleLights.Find(__instance, out effect))
            {
                return;
            }

            float scale = vehicle ? LampScale.CarDistance : 1f;
            ___m_fadeStartDistance = effect.FadeStart * scale;
            ___m_fadeEndDistance = effect.FadeEnd * scale;
        }

        private static void Postfix()
        {
            LampScale.Vehicle = false;
            LampScale.InEffect = false;
        }
    }

    /// <summary>
    /// The light the game hangs at the mouse at night (2026-12-20): DefaultTool.RenderGeometry gives it to
    /// LightSystem.DrawLight itself, no LightEffect (IL: a spot 90 degrees across down the view, 0.2 of its range short of
    /// the mouse). It is the player's torch, not a lamp in the city: drawn with the game's reach and no lamp shadows, which
    /// from a light that close to the ground threw long shadows round the mouse.
    /// </summary>
    [HarmonyPatch(typeof(DefaultTool), "RenderGeometry")]
    internal static class MouseLightPatch
    {
        private static void Prefix()
        {
            LampScale.InTool = true;
            LampScale.InEffect = false;
        }

        // A finalizer: the tool throwing must not leave every later lamp taken for the mouse's.
        private static void Finalizer()
        {
            LampScale.InTool = false;
        }
    }

    /// <summary>
    /// Vehicle.RenderInstance(CameraInfo, ushort) reads its info's m_maxRenderDistance twice for the
    /// distance past which the vehicle -- and with it its lights -- is not drawn (IL 2026-10-30: min(max(
    /// d, LOD x 5000), d (1 + 0.0005 h) + 0.4 h)): both read through <see cref="LampScale.VehicleDistance"/>.
    /// Past its m_lodRenderDistance (0.2 d) a vehicle is drawn as its LOD, lights still drawn.
    /// </summary>
    [HarmonyPatch(typeof(Vehicle), "RenderInstance", new[] { typeof(RenderManager.CameraInfo), typeof(ushort) })]
    internal static class VehicleDistancePatch
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            FieldInfo field = AccessTools.Field(typeof(VehicleInfoBase), "m_maxRenderDistance");
            MethodInfo distance = AccessTools.Method(typeof(LampScale), "VehicleDistance");
            int found = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                if (instruction.opcode == OpCodes.Ldfld && Equals(instruction.operand, field))
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = distance;
                    found++;
                }
                yield return instruction;
            }
            if (found != 2)
                Log.Warn("lamps: Vehicle.RenderInstance read its draw distance " + found + " times, 2 expected; vehicles' lights seen as far as the game's lights them");
        }
    }

    /// <summary>
    /// A placed lamp batched into its area's light mesh (LightEffect.PopulateGroupData, IL 2026-10-30:
    /// the layer's bounds grow by the lamp's position +- its range; the area is drawn only while those
    /// bounds are in view): grown to <see cref="LampScale.MostReach"/> x the range, so a lamp near an
    /// area's edge keeps lighting the screen with a longer reach. Built when the areas are (at load), so
    /// whatever the reach; with Light and Shade off only a few more areas' lamps are looked at, none drawn
    /// differently.
    /// </summary>
    [HarmonyPatch(typeof(LightEffect), "PopulateGroupData")]
    internal static class LightGroupPatch
    {
        private static void Postfix(LightEffect __instance, int layer, InstanceID id, Vector3 pos, Vector3 dir, ref Vector3 min, ref Vector3 max, int ___m_groupLayer, float ___m_lightRange,
                                    LightType ___m_lightType, Quaternion ___m_lightRotation, float ___m_lightSpotAngle, float ___m_lightIntensity, float ___m_spotLeaking)
        {
            if (layer != ___m_groupLayer)
                return;
            if (___m_lightRange >= VehicleLamps.LitRange && __instance.m_blinkType == LightEffect.BlinkType.None)
                LitGrid.Add(pos, ___m_lightRange);
            if (___m_lightType == LightType.Spot)
                SpotSurvey.Record(__instance, id, pos, dir, ___m_lightRotation, ___m_lightSpotAngle, ___m_lightRange, ___m_lightIntensity, ___m_spotLeaking);
            float extra = ___m_lightRange * LampScale.MostReach;
            var around = new Vector3(extra, extra, extra);
            min = Vector3.Min(min, pos - around);
            max = Vector3.Max(max, pos + around);
        }
    }

    [HarmonyPatch(typeof(LightSystem), "DrawLight", new[] { typeof(LightType), typeof(Vector3), typeof(Vector3), typeof(Vector3), typeof(Color),
                                                            typeof(float), typeof(float), typeof(float), typeof(float), typeof(bool) })]
    internal static class DrawLightPatch
    {
        /// <summary>
        /// First of the prefixes on DrawLight (2026-11-17): Volumetric Weather prefixes it too, reads
        /// the colour and range for its halos -- and now flares vehicle lights in them -- so it sees
        /// this mod's vehicle lights as they are drawn (tail lights red spots aimed back, headlights
        /// in their own colour), whatever order the mods load in. Harmony runs prefixes by priority.
        /// </summary>
        [HarmonyPriority(Priority.First)]
        private static void Prefix(ref LightType type, ref Vector3 dir, ref Color color, ref float intensity, ref float range, ref float spotAngle, ref float spotLeaking)
        {
            // A vehicle's light is its own affair (VehicleLights): its reach, its colour, told apart for
            // RealLight/Lamps by the leak (0..1) + 2 (a road headlight a hair more: LampScale.Marked) or + 4 (a tail light, the mouse's light).
            if (LampScale.Vehicle)
                VehicleLights.Apply(ref type, ref dir, ref color, ref intensity, ref range, ref spotAngle, ref spotLeaking);
            else if (LampScale.InTool && !LampScale.InEffect)
                spotLeaking += LampScale.MarkVehicles ? LampScale.TailMark : 0f; // the mouse's: its own range, a soft cone, no shadows
            else
                range *= LampScale.Reach;
        }
    }
}
