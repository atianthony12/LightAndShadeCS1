using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace RealLight.Performance
{
    /// <summary>
    /// <see cref="ImtDecals"/> put in Intersection Marking Tool: where DecalData.Render reads the decal's size to give it
    /// to the shader, the size goes through <see cref="Grown"/>. IMT is found by name, never referenced; anything not as
    /// expected leaves it alone, said once.
    /// </summary>
    public static class ImtDecalPatch
    {
        private static FieldInfo _size, _position;
        private static int _found;

        /// <summary>IMT's assembly, once per patching (ImtFar.LookUp found it).</summary>
        public static void Hook(Harmony harmony, Assembly imt)
        {
            try
            {
                const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
                Type decal = imt.GetType("IMT.Utilities.DecalData", true);
                _size = decal.GetField("size", Any);
                _position = decal.GetField("position", Any);
                MethodInfo render = decal.GetMethod("Render", Any, null, new[] { typeof(RenderManager.CameraInfo), typeof(RenderManager.Instance), typeof(bool) }, null);
                if (_size == null || _size.FieldType != typeof(Vector4) || _position == null || _position.FieldType != typeof(Vector3) || render == null)
                    throw new MissingMemberException("IMT.Utilities.DecalData's size, position or Render is not as expected");

                _found = 0;
                harmony.Patch(render, transpiler: new HarmonyMethod(PerfPatcher.Find(typeof(ImtDecalPatch), "Transpiler")));
                if (_found == 1)
                    Log.Msg("imt decals: the fillers' and markings' boxes grow with the distance while the anti-aliasing jitters the picture (no blinking far away)");
                else
                    Log.Warn("imt decals: DecalData.Render reads its size " + _found + " times, 1 expected; IMT's far fillers are left as they are");
            }
            catch (Exception e)
            {
                Log.Error("imt decals: IMT's decals could not be hooked; its far fillers may blink.", e);
            }
        }

        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var list = new List<CodeInstruction>(instructions);
            _found = 0;
            foreach (CodeInstruction c in list)
            {
                if (c.opcode == OpCodes.Ldfld && Equals(c.operand, _size))
                    _found++;
            }

            if (_found != 1)
                return list;

            int at = list.FindIndex(c => c.opcode == OpCodes.Ldfld && Equals(c.operand, _size));
            list.InsertRange(at + 1, new[]
            {
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Ldfld, _position),
                new CodeInstruction(OpCodes.Ldarg_1),
                new CodeInstruction(OpCodes.Call, PerfPatcher.Find(typeof(ImtDecalPatch), "Grown")),
            });
            return list;
        }

        /// <summary>The size a decal is drawn with (x, z across, y the box's height).</summary>
        public static Vector4 Grown(Vector4 size, Vector3 position, RenderManager.CameraInfo cameraInfo)
        {
            if (ImtDecals.Pixel > 0f && cameraInfo != null)
                size.y = ImtDecals.Height(size.y, Vector3.Distance(position, cameraInfo.m_position), size.x + size.z, ImtDecals.Pixel);
            return size;
        }
    }
}
