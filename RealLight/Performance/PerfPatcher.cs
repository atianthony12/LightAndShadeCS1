using System;
using System.Collections.Generic;
using System.Reflection;
using CitiesHarmony.API;
using HarmonyLib;
using UnityEngine;

namespace RealLight.Performance
{
    /// <summary>
    /// Harmony bootstrap (Volumetric Weather's, as the sister mods have it). The CitiesHarmony mod
    /// provides the actual Harmony assembly at runtime, so patching is deferred until it reports
    /// ready. Each patch on its own so one failing leaves the others: RenderManager.LateUpdate
    /// (RenderProbe: prefix, postfix and the transpiler that times every system),
    /// SimulationManager.Update (a prefix that checks the frame-start marker's order), the
    /// simulation step (SimProbe) and the drawing PropInstance.RenderInstance overloads
    /// (PropBatcher's transpiler).
    /// </summary>
    public static class PerfPatcher
    {
        private const string HarmonyId = "reallight.performance";

        private static bool _patched;

        public static bool IsPatched
        {
            get { return _patched; }
        }

        public static void PatchOnReady()
        {
            try
            {
                HarmonyHelper.DoOnHarmonyReady(Patch);
            }
            catch (Exception e)
            {
                Log.Error("Could not schedule Harmony patching.", e);
            }
        }

        /// <summary>Prompts the player to subscribe if the Harmony mod is missing.</summary>
        public static void EnsureHarmony()
        {
            try
            {
                if (!HarmonyHelper.IsHarmonyInstalled)
                {
                    Log.Warn("Harmony is NOT installed: the game's systems cannot be timed one by one.");
                    HarmonyHelper.EnsureHarmonyInstalled();
                }
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
        }

        private static void Patch()
        {
            if (_patched)
                return;

            try
            {
                var harmony = new Harmony(HarmonyId);
                int applied = 0;

                // Plain reflection, not AccessTools.Method: in the game AccessTools.Method returned
                // null for both originals (0.1.0's first run, "Null method for reallight.performance"),
                // though it finds them outside the game.
                try
                {
                    harmony.Patch(Find(typeof(RenderManager), "LateUpdate"),
                        prefix: new HarmonyMethod(Find(typeof(RenderProbe), "Prefix")),
                        postfix: new HarmonyMethod(Find(typeof(RenderProbe), "Postfix")),
                        transpiler: new HarmonyMethod(Find(typeof(RenderProbe), "Transpiler")));
                    applied++;
                }
                catch (Exception e)
                {
                    Log.Error("Harmony: the render loop could not be probed; the systems are not timed one by one.", e);
                }

                try
                {
                    harmony.Patch(Find(typeof(SimulationManager), "Update"),
                        prefix: new HarmonyMethod(Find(typeof(FrameRecorder), "MarkSimUpdate")));
                    applied++;
                }
                catch (Exception e)
                {
                    Log.Warn("Harmony: SimulationManager.Update could not be patched (only the marker check needs it): " + e.Message);
                }

                // The simulation step and the mods' threading hooks: SimProbe names a slow step's parts.
                try
                {
                    var simTranspiler = new HarmonyMethod(Find(typeof(SimProbe), "Transpiler"));
                    harmony.Patch(Find(typeof(SimulationManager), "SimulationStep"),
                        prefix: new HarmonyMethod(Find(typeof(SimProbe), "StepPrefix")),
                        postfix: new HarmonyMethod(Find(typeof(SimProbe), "StepPostfix")),
                        transpiler: simTranspiler);
                    foreach (string hook in new[] { "OnBeforeSimulationTick", "OnBeforeSimulationFrame", "OnAfterSimulationFrame", "OnAfterSimulationTick" })
                        harmony.Patch(Find(typeof(ThreadingWrapper), hook), transpiler: simTranspiler);
                    Log.Msg("sim probe: " + SimProbe.Replaced + " calls timed (expected 6: the systems' loop, the queued actions and the 4 mod hooks)");
                    applied++;
                }
                catch (Exception e)
                {
                    Log.Error("Harmony: the simulation step could not be probed; a slow step is not broken down.", e);
                }

                // The near props' draws: PropBatcher counts them and batches them when switched on.
                try
                {
                    var propTranspiler = new HarmonyMethod(Find(typeof(PropBatcher), "Transpiler"));
                    List<MethodInfo> targets = PropBatcher.Targets();
                    foreach (MethodInfo target in targets)
                        harmony.Patch(target, transpiler: propTranspiler);
                    if (PropBatcher.Replaced == 6 && targets.Count == 4)
                        Log.Msg("batcher: " + targets.Count + " RenderInstance overloads, " + PropBatcher.Replaced + " DrawMesh calls swapped");
                    else
                        Log.Warn("batcher: " + targets.Count + " RenderInstance overloads, " + PropBatcher.Replaced +
                                 " DrawMesh calls swapped (expected 4 and 6: the game or another mod changed them; what was found is used)");
                    applied++;
                }
                catch (Exception e)
                {
                    Log.Error("Harmony: the props' draws could not be patched; nothing is batched or counted.", e);
                }

                // The near trees' draw: TreeInstancer takes it over LAST, after any other mod's
                // transpiler (ForestPainter's batcher puts its own wrapper there; ours then hands on to it).
                try
                {
                    MethodInfo tree = TreeInstancer.Target();
                    if (tree == null)
                        throw new MissingMethodException("TreeInstance", "RenderInstance (the static 7-argument one)");
                    harmony.Patch(tree, transpiler: new HarmonyMethod(Find(typeof(TreeInstancer), "Transpiler")) { priority = Priority.Last });
                    if (TreeInstancer.Replaced == 1)
                        Log.Msg("trees: the near trees' draw taken over (" + TreeInstancer.Hooked + ")");
                    else
                        Log.Warn("trees: " + TreeInstancer.Replaced + " draw calls taken over in TreeInstance.RenderInstance (expected 1); instancing " +
                                 (TreeInstancer.Replaced == 0 ? "cannot run" : "uses what was found"));
                    applied++;
                }
                catch (Exception e)
                {
                    Log.Error("Harmony: the near trees' draw could not be patched; trees cannot be instanced.", e);
                }

                // The free trees' loop: TreeLoop's prefix (first) replaces the game's walk while switched on.
                try
                {
                    MethodInfo loop = TreeLoop.Target();
                    if (loop == null)
                        throw new MissingMethodException("TreeManager", "EndRenderingImpl");
                    harmony.Patch(loop, prefix: new HarmonyMethod(Find(typeof(TreeLoop), "Prefix")) { priority = Priority.First });
                    Log.Msg("tree loop: TreeManager.EndRenderingImpl hooked");
                    applied++;
                }
                catch (Exception e)
                {
                    Log.Error("Harmony: the trees' loop could not be hooked; the tree loop cannot run.", e);
                }

                // The buildings' walk: FarBuildings takes its per-building call (the far ones skip the game's
                // per-building work while switched on; off, the call goes straight to the game's).
                try
                {
                    MethodInfo walk = FarBuildings.Target();
                    if (walk == null)
                        throw new MissingMethodException("BuildingManager", "EndRenderingImpl");
                    harmony.Patch(walk, transpiler: new HarmonyMethod(Find(typeof(FarBuildings), "Transpiler")));
                    if (FarBuildings.Replaced == 2)
                        Log.Msg("far buildings: the walk's 2 calls to Building.RenderInstance taken");
                    else
                        Log.Warn("far buildings: " + FarBuildings.Replaced + " calls to Building.RenderInstance taken in the walk (expected 2)" +
                                 (FarBuildings.Replaced == 0 ? "; it cannot run" : "; what was found is used"));
                    applied++;
                }
                catch (Exception e)
                {
                    Log.Error("Harmony: the buildings' walk could not be patched; far buildings cannot skip the game's work.", e);
                }

                // Buildings' props from a list per building: the frame's switch at the walk's start, the 8-argument
                // RenderProps (prefix replays the list, postfix compares for the look check), RefreshInstance drops a list.
                try
                {
                    MethodInfo walk = FarBuildings.Target(), props = BuildingProps.Target(), refresh = BuildingProps.RefreshTarget();
                    if (walk == null)
                        throw new MissingMethodException("BuildingManager", "EndRenderingImpl");
                    if (props == null)
                        throw new MissingMethodException("BuildingAI", "RenderProps (the protected 8-argument one)");
                    if (refresh == null)
                        throw new MissingMethodException("BuildingAI", "RefreshInstance");
                    if (BuildingProps.PropCall() == null || BuildingProps.HeightPropCall() == null || BuildingProps.TreeCall() == null)
                        throw new MissingMethodException("PropInstance/TreeInstance", "RenderInstance (the calls RenderProps makes)");
                    harmony.Patch(walk, prefix: new HarmonyMethod(Find(typeof(BuildingProps), "BeginFrame")));
                    harmony.Patch(props, prefix: new HarmonyMethod(Find(typeof(BuildingProps), "Prefix")),
                        postfix: new HarmonyMethod(Find(typeof(BuildingProps), "Postfix")));
                    harmony.Patch(refresh, postfix: new HarmonyMethod(Find(typeof(BuildingProps), "RefreshPostfix")));
                    BuildingProps.Hooked = true;
                    Log.Msg("building props: BuildingAI.RenderProps and RefreshInstance hooked");
                    applied++;
                }
                catch (Exception e)
                {
                    Log.Error("Harmony: the buildings' props could not be hooked; they go the game's way.", e);
                }

                // IMT's markings past the game's road distance: ImtFar stamps the nodes and segments the
                // game drew, then draws IMT's markings on the others after the networks (last).
                try
                {
                    MethodInfo segment = ImtFar.SegmentTarget(), node = ImtFar.NodeTarget(), end = ImtFar.EndTarget();
                    if (segment == null)
                        throw new MissingMethodException("NetSegment", "RenderInstance (the private 5-argument one)");
                    if (node == null)
                        throw new MissingMethodException("NetNode", "RenderInstance (the private 7-argument one)");
                    if (end == null)
                        throw new MissingMethodException("NetManager", "EndRenderingImpl");
                    harmony.Patch(segment, postfix: new HarmonyMethod(Find(typeof(ImtFar), "SegmentPostfix")));
                    harmony.Patch(node, postfix: new HarmonyMethod(Find(typeof(ImtFar), "NodePostfix")));
                    harmony.Patch(end, postfix: new HarmonyMethod(Find(typeof(ImtFar), "EndPostfix")) { priority = Priority.Last });
                    ImtFar.Hooked = true;
                    Log.Msg("imt far: the roads' detail draws stamped and NetManager.EndRenderingImpl hooked");
                    applied++;
                }
                catch (Exception e)
                {
                    Log.Error("Harmony: the roads' draws could not be hooked; IMT's markings stop at the game's road distance.", e);
                }

                // The load timeline: the load's start (before LSM Revisited's prefix, which replaces the
                // load coroutine), every mod's load hooks one by one, the main thread's loading jobs.
                try
                {
                    MethodInfo loadLevel = LoadProbe.LoadLevelTarget();
                    if (loadLevel == null)
                        throw new MissingMethodException("LoadingManager", "LoadLevel(Asset, string, string, SimulationMetaData, bool)");
                    harmony.Patch(loadLevel, prefix: new HarmonyMethod(Find(typeof(LoadProbe), "LoadLevelPrefix")) { priority = Priority.First });

                    var modsTranspiler = new HarmonyMethod(Find(typeof(LoadProbe), "ModsTranspiler"));
                    List<MethodInfo> loops = LoadProbe.ModTargets();
                    foreach (MethodInfo loop in loops)
                        harmony.Patch(loop, transpiler: modsTranspiler);

                    harmony.Patch(Find(typeof(LoadingManager), "Update"), transpiler: new HarmonyMethod(Find(typeof(LoadProbe), "QueueTranspiler")));

                    if (loops.Count == 4 && LoadProbe.ModCalls == 4 && LoadProbe.QueueCalls == 2)
                        Log.Msg("load probe: LoadLevel hooked, 4 mod hook loops and 2 loading-job calls timed");
                    else
                        Log.Warn("load probe: " + loops.Count + " mod hook loops found (expected 4), " + LoadProbe.ModCalls + " mod calls (expected 4) and " +
                                 LoadProbe.QueueCalls + " loading-job calls (expected 2) timed: the timeline has what was found");
                    applied++;
                }
                catch (Exception e)
                {
                    Log.Error("Harmony: the load could not be probed; the load timeline has only the game's own profilers.", e);
                }

                _patched = applied > 0;
                Log.Msg("Harmony patches applied (" + HarmonyId + ", " + applied + " of 10)");
                LogSharedMethods();
            }
            catch (Exception e)
            {
                Log.Error("Harmony patching failed; the systems are not timed one by one.", e);
            }
        }

        /// <summary>A method declared on the type, by name, of any access; throws (logged by the caller) when it is not there.</summary>
        /// <remarks>
        /// In the game, both AccessTools.Method and GetMethod(name, every flag | DeclaredOnly) found
        /// NOTHING for RenderManager.LateUpdate and SimulationManager.Update (0.1.0's first two runs),
        /// though both find them outside the game. So several lookups are tried in turn, the one
        /// that worked is logged, and when none does, what the game's reflection sees is logged.
        /// </remarks>
        public static MethodInfo Find(Type type, string name)
        {
            const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

            // Our own patch methods: by name alone (the transpiler takes a parameter; the lookups
            // below are for the game's parameterless Update / LateUpdate).
            if (type.Assembly == typeof(PerfPatcher).Assembly)
            {
                MethodInfo own = type.GetMethod(name, Any | BindingFlags.DeclaredOnly);
                if (own == null)
                    throw new MissingMethodException(type.FullName, name);
                return own;
            }

            var tried = new System.Text.StringBuilder();

            BindingFlags[] flagSets =
            {
                BindingFlags.NonPublic | BindingFlags.Instance,
                BindingFlags.Public | BindingFlags.Instance,
                BindingFlags.Public | BindingFlags.Static,
                BindingFlags.NonPublic | BindingFlags.Static,
                Any | BindingFlags.DeclaredOnly,
            };

            // FPS Booster rewrites the game's assembly as it loads: every Update / LateUpdate becomes
            // FpsBoosterUpdate / FpsBoosterLateUpdate, which it then calls itself (the third run's
            // log). The renamed method is the same code, so it is what is patched.
            try
            {
                MethodInfo renamed = type.GetMethod("FpsBooster" + name, Any | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null);
                if (renamed != null)
                {
                    Log.Msg("harmony: " + type.Name + "." + name + " is FPS Booster's " + renamed.Name + " here: patching that");
                    return renamed;
                }
            }
            catch (Exception e)
            {
                tried.Append("FpsBooster" + name + ": ").Append(e.GetType().Name).Append("; ");
            }

            foreach (BindingFlags flags in flagSets)
            {
                try
                {
                    MethodInfo method = type.GetMethod(name, flags, null, Type.EmptyTypes, null);
                    if (method != null)
                    {
                        if (flags != flagSets[0] && type.Assembly != typeof(PerfPatcher).Assembly)
                            Log.Msg("harmony: " + type.Name + "." + name + " found with " + flags);
                        return method;
                    }

                    tried.Append(flags).Append(": null; ");
                }
                catch (Exception e)
                {
                    tried.Append(flags).Append(": ").Append(e.GetType().Name).Append("; ");
                }
            }

            // By enumeration, every method of the type and its bases.
            try
            {
                MethodInfo[] all = type.GetMethods(Any);
                var similar = new System.Text.StringBuilder();
                foreach (MethodInfo m in all)
                {
                    if (m.Name == name && m.GetParameters().Length == 0)
                    {
                        Log.Msg("harmony: " + type.Name + "." + name + " found by enumeration (declared on " + m.DeclaringType + ")");
                        return m;
                    }

                    if (m.Name.IndexOf("Update", StringComparison.Ordinal) >= 0 && similar.Length < 400)
                        similar.Append(m.DeclaringType.Name).Append('.').Append(m.Name).Append(' ');
                }

                tried.Append("enumeration: ").Append(all.Length).Append(" methods, none named so (").Append(similar).Append("); ");
            }
            catch (Exception e)
            {
                tried.Append("enumeration: ").Append(e.GetType().Name).Append(' ').Append(e.Message).Append("; ");
            }

            // The same type name in every loaded assembly of the same name (a mod could ship one).
            string copies = "";
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (assembly.GetName().Name != type.Assembly.GetName().Name)
                    continue;

                copies += "'" + assembly.FullName + "' at '" + SafeLocation(assembly) + "'" + (assembly == type.Assembly ? " (ours)" : "") + "; ";
                if (assembly == type.Assembly)
                    continue;

                try
                {
                    Type other = assembly.GetType(type.FullName);
                    MethodInfo method = other != null ? other.GetMethod(name, Any, null, Type.EmptyTypes, null) : null;
                    if (method != null)
                    {
                        Log.Warn("harmony: " + type.Name + "." + name + " found in ANOTHER assembly named " + assembly.GetName().Name + " (" +
                                 SafeLocation(assembly) + "): patching that one");
                        return method;
                    }
                }
                catch (Exception e)
                {
                    copies += "(" + e.GetType().Name + ") ";
                }
            }

            Log.Warn("harmony: " + type.FullName + "." + name + " NOT FOUND. Tried " + tried + "base " + type.BaseType +
                     ". Assemblies of that name: " + copies);
            throw new MissingMethodException(type.FullName, name);
        }

        private static string SafeLocation(Assembly assembly)
        {
            try
            {
                return assembly.Location;
            }
            catch (Exception)
            {
                return "?";
            }
        }

        /// <summary>
        /// One line naming every other Harmony ID that patches a method we patch: another mod's
        /// prefix on the render loop is part of what it measures.
        /// </summary>
        public static void LogSharedMethods()
        {
            if (!_patched)
                return;

            try
            {
                string shared = "";
                foreach (MethodBase method in new Harmony(HarmonyId).GetPatchedMethods())
                {
                    Patches info = Harmony.GetPatchInfo(method);
                    if (info == null)
                        continue;

                    string others = "";
                    foreach (string owner in info.Owners)
                    {
                        if (owner != HarmonyId)
                            others += (others.Length > 0 ? ", " : "") + owner;
                    }

                    if (others.Length > 0)
                        shared += (shared.Length > 0 ? "; " : "") + method.DeclaringType.Name + "." + method.Name + " by " + others;
                }

                Log.Msg("harmony: other mods patching the methods we patch: " + (shared.Length > 0 ? shared : "none"));
            }
            catch (Exception e)
            {
                Log.Warn("Could not list other mods' patches: " + e.Message);
            }
        }

        /// <summary>IMT's decals (<see cref="ImtDecalPatch"/>), once it is found: it may load after this mod.</summary>
        public static void HookImt(System.Reflection.Assembly imt)
        {
            if (_patched)
                ImtDecalPatch.Hook(new Harmony(HarmonyId), imt);
        }

        public static void Unpatch()
        {
            if (!_patched)
                return;

            try
            {
                new Harmony(HarmonyId).UnpatchAll(HarmonyId);
                Log.Msg("Harmony patches removed.");
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }

            _patched = false;
            ImtFar.Forget();
        }
    }
}
