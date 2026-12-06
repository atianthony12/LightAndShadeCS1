using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;
using ColossalFramework.Packaging;
using HarmonyLib;
using ICities;

namespace RealLight.Performance
{
    /// <summary>
    /// The load's hooks that the game's own LoadingProfilers do not split (IL 2026-11-03):
    /// <list type="bullet">
    /// <item>every mod's ILoadingExtension.OnCreated / OnLevelLoaded and ISerializableDataExtension.OnCreated /
    /// OnLoadData, one by one: transpilers swap the interface calls in the wrappers' loops
    /// (LoadingWrapper.OnLoadingExtensionsCreated / OnLevelLoaded, SerializableDataWrapper.
    /// OnSerializableDataExtensionsCreated / OnLoadData) -- the game's profiler only has all mods'
    /// OnLoadData together inside "SimulationManager.LateUpdateData";</item>
    /// <item>the main thread's loading jobs: LoadingManager.Update runs the IEnumerators queued by
    /// QueueLoadingAction (two MoveNext calls, a time budget a frame), timed by the job's type;</item>
    /// <item>the load's start: a prefix (first, before LSM Revisited's, which replaces the load
    /// coroutine) on LoadingManager.LoadLevel(Asset, string, string, SimulationMetaData, bool), which
    /// the other three overloads call.</item>
    /// </list>
    /// What they find goes to <see cref="LoadTimeline"/>.
    /// </summary>
    public static class LoadProbe
    {
        private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        /// <summary>Interface calls swapped in the wrappers' loops (expected 4: one per loop).</summary>
        public static int ModCalls;

        /// <summary>MoveNext calls swapped in LoadingManager.Update (expected 2).</summary>
        public static int QueueCalls;

        // ---------------------------------------------------------------- targets

        /// <summary>The four loops over the mods' extensions; a missing one is left out.</summary>
        public static List<MethodInfo> ModTargets()
        {
            var list = new List<MethodInfo>();
            Add(list, typeof(LoadingWrapper), "OnLoadingExtensionsCreated");
            Add(list, typeof(LoadingWrapper), "OnLevelLoaded");
            Add(list, typeof(SerializableDataWrapper), "OnSerializableDataExtensionsCreated");
            Add(list, typeof(SerializableDataWrapper), "OnLoadData");
            return list;
        }

        /// <summary>LoadingManager.LoadLevel(Asset, string, string, SimulationMetaData, bool), or null.</summary>
        public static MethodInfo LoadLevelTarget()
        {
            return typeof(LoadingManager).GetMethod("LoadLevel", Any, null,
                new[] { typeof(Package.Asset), typeof(string), typeof(string), typeof(SimulationMetaData), typeof(bool) }, null);
        }

        private static void Add(List<MethodInfo> list, Type type, string name)
        {
            MethodInfo m = type.GetMethod(name, Any);
            if (m != null)
                list.Add(m);
        }

        // ---------------------------------------------------------------- Harmony

        public static void LoadLevelPrefix()
        {
            LoadTimeline.Begin();
        }

        public static IEnumerable<CodeInstruction> ModsTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            var swaps = new Dictionary<MethodInfo, MethodInfo>
            {
                { typeof(ILoadingExtension).GetMethod("OnCreated"), Own("Created") },
                { typeof(ILoadingExtension).GetMethod("OnLevelLoaded"), Own("LevelLoaded") },
                { typeof(ISerializableDataExtension).GetMethod("OnCreated"), Own("DataCreated") },
                { typeof(ISerializableDataExtension).GetMethod("OnLoadData"), Own("LoadData") },
            };

            return Swap(instructions, swaps, ref ModCalls);
        }

        public static IEnumerable<CodeInstruction> QueueTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            var swaps = new Dictionary<MethodInfo, MethodInfo>
            {
                { typeof(IEnumerator).GetMethod("MoveNext"), Own("MainJob") },
            };

            return Swap(instructions, swaps, ref QueueCalls);
        }

        private static List<CodeInstruction> Swap(IEnumerable<CodeInstruction> instructions, Dictionary<MethodInfo, MethodInfo> swaps, ref int count)
        {
            var list = new List<CodeInstruction>(instructions);
            foreach (KeyValuePair<MethodInfo, MethodInfo> pair in swaps)
            {
                if (pair.Key == null || pair.Value == null)
                {
                    Log.Error("load probe: a method was not found; the loop is left as it is");
                    return list;
                }
            }

            foreach (CodeInstruction i in list)
            {
                if (i.opcode != OpCodes.Callvirt && i.opcode != OpCodes.Call)
                    continue;

                var m = i.operand as MethodInfo;
                if (m == null)
                    continue;

                foreach (KeyValuePair<MethodInfo, MethodInfo> pair in swaps)
                {
                    if (m.MetadataToken == pair.Key.MetadataToken && m.Module == pair.Key.Module)
                    {
                        i.opcode = OpCodes.Call;
                        i.operand = pair.Value;
                        count++;
                        break;
                    }
                }
            }

            return list;
        }

        private static MethodInfo Own(string name)
        {
            return typeof(LoadProbe).GetMethod(name, BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly);
        }

        // ---------------------------------------------------------------- the wrappers

        public static void Created(ILoadingExtension extension, ILoading loading)
        {
            long t = Stopwatch.GetTimestamp();
            try
            {
                extension.OnCreated(loading);
            }
            finally
            {
                LoadTimeline.OnModHook("OnCreated", extension, Stopwatch.GetTimestamp() - t);
            }
        }

        public static void LevelLoaded(ILoadingExtension extension, LoadMode mode)
        {
            long t = Stopwatch.GetTimestamp();
            try
            {
                extension.OnLevelLoaded(mode);
            }
            finally
            {
                LoadTimeline.OnModHook("OnLevelLoaded", extension, Stopwatch.GetTimestamp() - t);
            }
        }

        public static void DataCreated(ISerializableDataExtension extension, ISerializableData data)
        {
            long t = Stopwatch.GetTimestamp();
            try
            {
                extension.OnCreated(data);
            }
            finally
            {
                LoadTimeline.OnModHook("OnCreated (data)", extension, Stopwatch.GetTimestamp() - t);
            }
        }

        public static void LoadData(ISerializableDataExtension extension)
        {
            long t = Stopwatch.GetTimestamp();
            try
            {
                extension.OnLoadData();
            }
            finally
            {
                LoadTimeline.OnModHook("OnLoadData", extension, Stopwatch.GetTimestamp() - t);
            }
        }

        public static bool MainJob(IEnumerator job)
        {
            long t = Stopwatch.GetTimestamp();
            try
            {
                return job.MoveNext();
            }
            finally
            {
                LoadTimeline.OnMainJob(job, Stopwatch.GetTimestamp() - t);
            }
        }
    }
}
