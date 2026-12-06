using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace RealLight.Performance
{
    /// <summary>
    /// Times the game's render loop, RenderManager.LateUpdate, system by system. One transpiler
    /// swaps its calls -- every IRenderableManager's BeginRendering and EndRendering, the LOD
    /// groups' RenderGroup.Render and the LightSystem's EndRendering -- for the wrappers below,
    /// which call the same method and time it. So every system is timed under its own name,
    /// other mods' renderables included, at the cost of two clock reads a call.
    /// </summary>
    /// <remarks>
    /// The loop, from its IL (2026-10-02): BeginRendering on every renderable (which zeroes its
    /// DrawCallData), the visible RenderGroups (each tests CameraInfo.m_layerMask against its
    /// MeshLayers' m_layer), the MegaRenderGroups, EndRendering on every renderable (where the
    /// near objects are drawn and counted), then the LightSystem. The game counts its draws in
    /// SimulationManagerBase.m_drawCallData during the frame; the postfix reads them.
    ///
    /// The culprit test skips a category here: its systems' EndRendering is not called and its
    /// layers are taken out of the camera's layer mask while the groups are tested. Begin is
    /// always called (it only resets counters and per-frame state).
    /// </remarks>
    public static class RenderProbe
    {
        public sealed class Entry
        {
            public IRenderableManager Manager;
            public string Name;
            public Category Category;

            // This frame.
            public long Ticks;
            public int DefaultCalls, LodCalls, BatchedCalls;

            // The window's sums.
            public long SumTicks;
            public long SumDefault, SumLod, SumBatched;
        }

        private static readonly List<Entry> EntryList = new List<Entry>();
        private static readonly Dictionary<IRenderableManager, Entry> ByManager = new Dictionary<IRenderableManager, Entry>();

        public static List<Entry> Entries
        {
            get { return EntryList; }
        }

        // This frame.
        public static long StartTicks, EndTicks;
        public static bool RanThisFrame;
        private static long _lastBeginReturn, _firstEndCall;
        public static long GroupsTicks, LightsTicks;

        /// <summary>Frames the loop ran and the wrappers did not (another mod replaced the loop).</summary>
        public static int EmptyFrames;

        /// <summary>The culprit test's categories to leave out: bit (1 &lt;&lt; Category).</summary>
        public static int SkipCategories;

        /// <summary>The game layers to take out of the groups' test while SkipCategories holds.</summary>
        public static int SkipLayers;

        /// <summary>How many calls the transpiler replaced (logged; zero = the probe sees nothing).</summary>
        public static int Replaced;

        /// <summary>The category whose EndRendering runs now (Other between them): who asked for a prop draw (PropBatcher).</summary>
        public static Category Drawing;

        public static void ResetFrame()
        {
            RanThisFrame = false;
            StartTicks = EndTicks = 0;
            GroupsTicks = LightsTicks = 0;
            _lastBeginReturn = _firstEndCall = 0;
            for (int i = 0; i < EntryList.Count; i++)
                EntryList[i].Ticks = 0;
        }

        /// <summary>The city has gone: its managers' entries with it (a new city brings the same singletons, but be sure).</summary>
        public static void Clear()
        {
            EntryList.Clear();
            ByManager.Clear();
            SkipCategories = 0;
            SkipLayers = 0;
            EmptyFrames = 0;
        }

        // ---------------------------------------------------------------- Harmony

        public static void Prefix()
        {
            StartTicks = Stopwatch.GetTimestamp();
            _lastBeginReturn = _firstEndCall = 0;
            Drawing = Category.Other;
            ShadowBudget.BeginLoop();
            PropBatcher.BeginLoop();
            TreeInstancer.BeginLoop();
        }

        public static void Postfix()
        {
            // The near props' last batches and the instanced trees: before the end mark, so their
            // cost counts as the loop's.
            PropBatcher.EndLoop();
            TreeInstancer.EndLoop();

            EndTicks = Stopwatch.GetTimestamp();
            RanThisFrame = true;

            if (_firstEndCall == 0)
                EmptyFrames++;

            GroupsTicks = _firstEndCall > _lastBeginReturn && _lastBeginReturn != 0 ? _firstEndCall - _lastBeginReturn : 0;

            for (int i = 0; i < EntryList.Count; i++)
            {
                Entry e = EntryList[i];
                try
                {
                    DrawCallData d = e.Manager.GetDrawCallData();
                    e.DefaultCalls = d.m_defaultCalls;
                    e.LodCalls = d.m_lodCalls;
                    e.BatchedCalls = d.m_batchedCalls;
                }
                catch (Exception)
                {
                    e.DefaultCalls = e.LodCalls = e.BatchedCalls = 0;
                }
            }
        }

        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo begin = typeof(IRenderableManager).GetMethod("BeginRendering");
            MethodInfo end = typeof(IRenderableManager).GetMethod("EndRendering");
            MethodInfo group = typeof(RenderGroup).GetMethod("Render", new[] { typeof(RenderManager.CameraInfo) });
            MethodInfo lights = typeof(LightSystem).GetMethod("EndRendering", new[] { typeof(RenderManager.CameraInfo) });

            var list = new List<CodeInstruction>(instructions);

            // Plain reflection (AccessTools.Method returned null in the game). A missing wrapper
            // would put a null call into the game's render loop: the loop is then left as it is.
            MethodInfo beginWrapper = Wrapper("Begin"), endWrapper = Wrapper("End"), groupWrapper = Wrapper("Group"), lightsWrapper = Wrapper("Lights");
            if (begin == null || end == null || group == null || lights == null ||
                beginWrapper == null || endWrapper == null || groupWrapper == null || lightsWrapper == null)
            {
                Replaced = 0;
                Log.Error("render probe: a method was not found; RenderManager.LateUpdate is left as it is (" +
                          (begin != null) + (end != null) + (group != null) + (lights != null) + " / " +
                          (beginWrapper != null) + (endWrapper != null) + (groupWrapper != null) + (lightsWrapper != null) + ")");
                return list;
            }

            int b = 0, e = 0, g = 0, l = 0;
            foreach (CodeInstruction i in list)
            {
                if (i.opcode != OpCodes.Callvirt && i.opcode != OpCodes.Call)
                    continue;

                var m = i.operand as MethodInfo;
                if (m == null)
                    continue;

                MethodInfo wrapper = null;
                if (Same(m, begin)) { wrapper = beginWrapper; b++; }
                else if (Same(m, end)) { wrapper = endWrapper; e++; }
                else if (Same(m, group)) { wrapper = groupWrapper; g++; }
                else if (Same(m, lights)) { wrapper = lightsWrapper; l++; }

                if (wrapper == null)
                    continue;

                // In place, so the instruction keeps its labels and exception blocks.
                i.opcode = OpCodes.Call;
                i.operand = wrapper;
            }

            Replaced = b + e + g + l;
            string counts = "BeginRendering " + b + ", EndRendering " + e + ", RenderGroup.Render " + g + ", LightSystem.EndRendering " + l;
            if (b == 1 && e == 1 && g == 1 && l == 1)
                Log.Msg("render probe: RenderManager.LateUpdate instrumented (" + counts + ")");
            else
                Log.Warn("render probe: RenderManager.LateUpdate is not the loop this mod was written against (" + counts +
                         ", expected 1 of each): what was found is timed, the rest shows as the loop's own time");

            return list;
        }

        private static MethodInfo Wrapper(string name)
        {
            return typeof(RenderProbe).GetMethod(name, BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly);
        }

        private static bool Same(MethodInfo a, MethodInfo b)
        {
            return b != null && a.MetadataToken == b.MetadataToken && a.Module == b.Module;
        }

        // ---------------------------------------------------------------- the wrappers

        public static void Begin(IRenderableManager manager, RenderManager.CameraInfo cameraInfo)
        {
            Entry entry = EntryOf(manager);
            long t = Stopwatch.GetTimestamp();
            try
            {
                manager.BeginRendering(cameraInfo);
            }
            finally
            {
                long now = Stopwatch.GetTimestamp();
                entry.Ticks += now - t;
                _lastBeginReturn = now;
            }
        }

        public static bool Group(RenderGroup renderGroup, RenderManager.CameraInfo cameraInfo)
        {
            int skip = SkipLayers;
            if (skip == 0 || cameraInfo == null)
                return renderGroup.Render(cameraInfo);

            int saved = cameraInfo.m_layerMask;
            cameraInfo.m_layerMask = saved & ~skip;
            try
            {
                return renderGroup.Render(cameraInfo);
            }
            finally
            {
                cameraInfo.m_layerMask = saved;
            }
        }

        public static void End(IRenderableManager manager, RenderManager.CameraInfo cameraInfo)
        {
            long t = Stopwatch.GetTimestamp();
            if (_firstEndCall == 0)
                _firstEndCall = t;

            Entry entry = EntryOf(manager);
            if (SkipCategories != 0 && (SkipCategories & (1 << (int)entry.Category)) != 0)
                return;

            Drawing = entry.Category;
            PropBatcher.CameraInfo = cameraInfo;
            try
            {
                manager.EndRendering(cameraInfo);
            }
            finally
            {
                Drawing = Category.Other;
                entry.Ticks += Stopwatch.GetTimestamp() - t;
            }
        }

        public static void Lights(LightSystem lightSystem, RenderManager.CameraInfo cameraInfo)
        {
            long t = Stopwatch.GetTimestamp();
            try
            {
                lightSystem.EndRendering(cameraInfo);
            }
            finally
            {
                LightsTicks += Stopwatch.GetTimestamp() - t;
            }
        }

        private static Entry EntryOf(IRenderableManager manager)
        {
            Entry entry;
            if (ByManager.TryGetValue(manager, out entry))
                return entry;

            entry = new Entry { Manager = manager, Category = CategoryOf(manager), Name = NameOf(manager) };
            ByManager[manager] = entry;
            EntryList.Add(entry);
            return entry;
        }

        public static Category CategoryOf(IRenderableManager manager)
        {
            if (manager is BuildingManager) return Category.Buildings;
            if (manager is PropManager) return Category.Props;
            if (manager is TreeManager) return Category.Trees;
            if (manager is NetManager) return Category.Networks;
            if (manager is VehicleManager) return Category.Vehicles;
            if (manager is CitizenManager) return Category.Citizens;
            if (manager is TerrainManager) return Category.Terrain;
            if (manager is WaterManager) return Category.Water;
            return Category.Other;
        }

        /// <summary>The game's systems by what they draw; anything else (another mod's) by its type, with its assembly when not the game's.</summary>
        private static string NameOf(IRenderableManager manager)
        {
            switch (CategoryOf(manager))
            {
                case Category.Buildings: return "Buildings";
                case Category.Props: return "Props";
                case Category.Trees: return "Trees";
                case Category.Networks: return "Roads & networks";
                case Category.Vehicles: return "Vehicles";
                case Category.Citizens: return "Citizens";
                case Category.Terrain: return "Terrain";
                case Category.Water: return "Water";
            }

            Type type = manager.GetType();
            string name = type.Name.EndsWith("Manager") && type.Name.Length > 7 ? type.Name.Substring(0, type.Name.Length - 7) : type.Name;
            string assembly = type.Assembly.GetName().Name;
            return assembly == "Assembly-CSharp" ? name : name + " [" + assembly + "]";
        }
    }
}
