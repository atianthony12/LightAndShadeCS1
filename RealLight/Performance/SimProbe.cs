using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using HarmonyLib;
using ICities;

namespace RealLight.Performance
{
    /// <summary>
    /// Names what makes a simulation step slow: a step that takes longer than a second (the
    /// author's city: 82 s and 156 s for the first step after pressing play) is logged with its
    /// parts -- every game system (ISimulationManager.SimulationStep, called from
    /// SimulationManager.SimulationStep's loop) and every mod's threading hook (IThreadingExtension's
    /// four simulation calls, from ThreadingWrapper's loops), by name. What is left is the step's own
    /// work: the actions queued for the simulation thread (SimulationManager.AddAction), where
    /// mods also put work. Since 2026-11-03 each queued action (AsyncTaskBase.Execute in the step)
    /// is timed and named too (<see cref="ActionName"/>), and handed to <see cref="LoadTimeline"/>.
    /// </summary>
    /// <remarks>
    /// Same technique as RenderProbe: a transpiler swaps the interface calls for timed wrappers.
    /// Everything here runs on the simulation thread, except <see cref="TakeReport"/>.
    /// </remarks>
    public static class SimProbe
    {
        private const double ReportOverMs = 1000.0;
        private static readonly double MsPerTick = 1000.0 / Stopwatch.Frequency;

        private sealed class Part
        {
            public string Name;
            public long StepTicks;
        }

        // Simulation thread only.
        private static readonly Dictionary<object, Part> Parts = new Dictionary<object, Part>();
        private static readonly List<Part> PartList = new List<Part>();
        private static long _stepStart;

        // Written by the simulation thread, taken by the main thread.
        private static volatile string _report;

        public static int Replaced;

        /// <summary>The last slow step's breakdown, once; null when there is none.</summary>
        public static string TakeReport()
        {
            string report = _report;
            if (report != null)
                _report = null;
            return report;
        }

        // ---------------------------------------------------------------- Harmony

        public static void StepPrefix()
        {
            StutterProbe.SimStepStart();
            for (int i = 0; i < PartList.Count; i++)
                PartList[i].StepTicks = 0;
            _stepStart = Stopwatch.GetTimestamp();
        }

        public static void StepPostfix()
        {
            StutterProbe.SimStepEnd();
            long total = Stopwatch.GetTimestamp() - _stepStart;
            double ms = total * MsPerTick;
            if (ms < ReportOverMs)
                return;

            var parts = new List<Part>(PartList);
            parts.Sort((a, b) => b.StepTicks.CompareTo(a.StepTicks));
            var sb = new StringBuilder();
            sb.Append("simulation: ONE STEP TOOK ").Append(Snapshot.F(ms / 1000.0, 1)).Append(" s. Biggest parts:");
            long named = 0;
            for (int i = 0; i < parts.Count; i++)
            {
                named += parts[i].StepTicks;
                if (i < 8 && parts[i].StepTicks * MsPerTick >= 1.0)
                    sb.Append(' ').Append(parts[i].Name).Append(' ').Append(Snapshot.F(parts[i].StepTicks * MsPerTick, 0)).Append(" ms;");
            }

            sb.Append(" the step's own work ").Append(Snapshot.F((total - named) * MsPerTick, 0)).Append(" ms");
            _report = sb.ToString();
            LoadTimeline.OnSlowStep(_report);
        }

        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var list = new List<CodeInstruction>(instructions);
            var swaps = new Dictionary<MethodInfo, MethodInfo>
            {
                { typeof(ISimulationManager).GetMethod("SimulationStep"), Wrapper("Manager") },
                { typeof(IThreadingExtension).GetMethod("OnBeforeSimulationTick"), Wrapper("BeforeTick") },
                { typeof(IThreadingExtension).GetMethod("OnBeforeSimulationFrame"), Wrapper("BeforeFrame") },
                { typeof(IThreadingExtension).GetMethod("OnAfterSimulationFrame"), Wrapper("AfterFrame") },
                { typeof(IThreadingExtension).GetMethod("OnAfterSimulationTick"), Wrapper("AfterTick") },
                // The queued actions (SimulationManager.AddAction: the game's LoadSimulationData during
                // a load, mods' work, tools): each one named and timed (2026-11-03).
                { typeof(AsyncTaskBase).GetMethod("Execute"), Wrapper("Action") },
            };

            foreach (KeyValuePair<MethodInfo, MethodInfo> pair in swaps)
            {
                if (pair.Key == null || pair.Value == null)
                {
                    Log.Error("sim probe: a method was not found; the simulation loop is left as it is");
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
                        Replaced++;
                        break;
                    }
                }
            }

            return list;
        }

        private static MethodInfo Wrapper(string name)
        {
            return typeof(SimProbe).GetMethod(name, BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly);
        }

        // ---------------------------------------------------------------- the wrappers

        public static void Manager(ISimulationManager manager, int subStep)
        {
            long t = Stopwatch.GetTimestamp();
            try
            {
                manager.SimulationStep(subStep);
            }
            finally
            {
                PartOf(manager, "").StepTicks += Stopwatch.GetTimestamp() - t;
            }
        }

        public static void BeforeTick(IThreadingExtension extension)
        {
            long t = Stopwatch.GetTimestamp();
            try
            {
                extension.OnBeforeSimulationTick();
            }
            finally
            {
                PartOf(extension, "mod").StepTicks += Stopwatch.GetTimestamp() - t;
            }
        }

        public static void BeforeFrame(IThreadingExtension extension)
        {
            long t = Stopwatch.GetTimestamp();
            try
            {
                extension.OnBeforeSimulationFrame();
            }
            finally
            {
                PartOf(extension, "mod").StepTicks += Stopwatch.GetTimestamp() - t;
            }
        }

        public static void AfterFrame(IThreadingExtension extension)
        {
            long t = Stopwatch.GetTimestamp();
            try
            {
                extension.OnAfterSimulationFrame();
            }
            finally
            {
                PartOf(extension, "mod").StepTicks += Stopwatch.GetTimestamp() - t;
            }
        }

        public static void AfterTick(IThreadingExtension extension)
        {
            long t = Stopwatch.GetTimestamp();
            try
            {
                extension.OnAfterSimulationTick();
            }
            finally
            {
                PartOf(extension, "mod").StepTicks += Stopwatch.GetTimestamp() - t;
            }
        }

        public static void Action(AsyncTaskBase task)
        {
            long t = Stopwatch.GetTimestamp();
            try
            {
                task.Execute();
            }
            finally
            {
                long ticks = Stopwatch.GetTimestamp() - t;
                string name = ActionName(task);
                Part part;
                if (!Parts.TryGetValue(name, out part))
                {
                    part = new Part { Name = "action " + name };
                    Parts[name] = part;
                    PartList.Add(part);
                }

                part.StepTicks += ticks;
                LoadTimeline.OnAction(name, ticks);
            }
        }

        // Simulation thread only.
        private static readonly Dictionary<Type, FieldInfo> ActionFields = new Dictionary<Type, FieldInfo>();
        private static readonly Dictionary<object, string> ActionNames = new Dictionary<object, string>();

        /// <summary>
        /// What a queued action is: its delegate's method (AsyncAction) or its iterator's type
        /// (AsyncTask, AsyncTask&lt;T&gt;: the m_Action field, IL 2026-11-03), cleaned of the
        /// compiler's names, with the assembly when it is not the game's; plus the task's own name
        /// when it was given one.
        /// </summary>
        public static string ActionName(AsyncTaskBase task)
        {
            object key = task.GetType();
            object action = null;
            try
            {
                FieldInfo field;
                if (!ActionFields.TryGetValue(task.GetType(), out field))
                {
                    field = task.GetType().GetField("m_Action", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                    ActionFields[task.GetType()] = field;
                }

                action = field != null ? field.GetValue(task) : null;
                var d = action as Delegate;
                if (d != null)
                    key = d.Method;
                else if (action != null)
                    key = action.GetType();
            }
            catch (Exception)
            {
            }

            string taskName = task.name;
            bool named = !string.IsNullOrEmpty(taskName) && taskName != "Anonymous Task";
            object fullKey = named ? (object)new KeyValuePair<string, object>(taskName, key) : key;

            string name;
            if (ActionNames.TryGetValue(fullKey, out name))
                return name;

            name = Describe(action, task);
            if (named)
                name = "'" + taskName + "' " + name;
            ActionNames[fullKey] = name;
            return name;
        }

        private static string Describe(object action, AsyncTaskBase task)
        {
            Type owner;
            string member;
            var d = action as Delegate;
            if (d != null)
            {
                owner = d.Method.DeclaringType;
                member = Clean(d.Method.Name);
            }
            else if (action != null)
            {
                Type t = action.GetType();
                owner = t.DeclaringType ?? t;
                member = t.DeclaringType != null ? Clean(t.Name) : t.Name;
            }
            else
            {
                owner = task.GetType();
                member = "?";
            }

            // A lambda's closure class (<Method>c__AnonStorey3 / <>c__DisplayClass) sits inside the real type.
            while (owner != null && owner.DeclaringType != null && owner.Name.StartsWith("<", StringComparison.Ordinal))
                owner = owner.DeclaringType;

            string assembly = owner != null ? owner.Assembly.GetName().Name : "?";
            return (owner != null ? owner.Name : "?") + "." + member + (assembly == "Assembly-CSharp" ? "" : " [" + assembly + "]");
        }

        /// <summary>"&lt;LoadSimulationData&gt;c__IteratorB" -> "LoadSimulationData"; "&lt;Foo&gt;m__0" -> "Foo (lambda)".</summary>
        private static string Clean(string name)
        {
            if (name.Length > 1 && name[0] == '<')
            {
                int close = name.IndexOf('>');
                if (close > 1)
                {
                    string inner = name.Substring(1, close - 1);
                    string rest = name.Substring(close + 1);
                    bool lambda = rest.StartsWith("m__", StringComparison.Ordinal) || rest.StartsWith("b__", StringComparison.Ordinal);
                    return inner + (lambda ? " (lambda)" : "");
                }
            }

            return name;
        }

        private static Part PartOf(object owner, string kind)
        {
            Part part;
            if (Parts.TryGetValue(owner, out part))
                return part;

            Type type = owner.GetType();
            string assembly = type.Assembly.GetName().Name;
            part = new Part
            {
                Name = (kind.Length > 0 ? kind + " " : "") + type.Name + (assembly == "Assembly-CSharp" ? "" : " [" + assembly + "]"),
            };
            Parts[owner] = part;
            PartList.Add(part);
            return part;
        }
    }
}
