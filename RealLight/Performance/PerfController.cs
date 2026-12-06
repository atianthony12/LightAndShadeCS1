using UnityEngine;

namespace RealLight.Performance
{
    /// <summary>
    /// The performance features for one loaded city (made by <see cref="Loader"/> in a game only,
    /// never in an editor): it starts them as the city opens, keeps them in step with the
    /// Performance tab's switches, and puts everything back as the city closes. Apart from the
    /// light: they run whether Light and Shade's light is on or off.
    /// </summary>
    public class PerfController : MonoBehaviour
    {
        public static PerfController Instance { get; private set; }

        private void Awake()
        {
            Instance = this;
        }

        private void Start()
        {
            PerfSettings.Init();
            PerfPatcher.LogSharedMethods();

            gameObject.AddComponent<FrameRecorder>();
            gameObject.AddComponent<InstancingTest>();
            PropBatcher.Allowed = true;
            PropInstancer.Allowed = true;
            Log.Msg("props instanced: " + (PropInstancer.Enabled ? "ON" : "off") + " in this city (on the graphics card, one draw a kind)");
            Log.Msg("batcher: " + (PropBatcher.Enabled ? "ON" : "off") + " in this city, " + PropBatcher.Replaced + " draw calls hooked");
            TreeInstancer.Allowed = true;
            Log.Msg("trees: instancing " + (TreeInstancer.Enabled ? "ON" : "off") + " in this city, the call taken over: " + TreeInstancer.Hooked);
            TreeLoop.Allowed = true;
            Log.Msg("tree loop: " + (TreeLoop.Enabled ? "ON" : "off") + " in this city");
            GpuTrees.Allowed = true;
            Log.Msg("gpu trees: " + (GpuTrees.Enabled ? "ON" : "off") + " in this city");
            ShadowBudget.Allowed = true;
            ShadowBudget.Apply();
            Log.Msg("shadows: budget " + (ShadowBudget.Enabled ? "ON" : "off") + " in this city; " + QualitySettings.shadowCascades + " cascades, shadow distance " +
                    QualitySettings.shadowDistance.ToString("F0") + " m");
            ImtFar.Begin();
            PropCensus.Begin();
        }

        private void Update()
        {
            LoadTimeline.Tick();
            PropCompare.Tick();
            PropCensus.Tick();
            Follow();
        }

        /// <summary>
        /// Each feature as its switch says: the tab, a reset, a preset or an edit of LightAndShade.xml.
        /// A feature switching writes its switch back (PerfSettings.Save), so this settles at once.
        /// </summary>
        private static void Follow()
        {
            if (Settings.BatchProps != null && Settings.BatchProps.value != PropBatcher.Enabled)
                PropBatcher.SetEnabled(Settings.BatchProps.value, "the Performance tab");
            if (Settings.InstanceTrees != null && Settings.InstanceTrees.value != TreeInstancer.Enabled)
                TreeInstancer.SetEnabled(Settings.InstanceTrees.value, "the Performance tab");
            if (Settings.InstanceProps != null && Settings.InstanceProps.value != PropInstancer.Enabled)
                PropInstancer.SetEnabled(Settings.InstanceProps.value, "the Performance tab");
            if (Settings.ShadowBudget != null && Settings.ShadowBudget.value != ShadowBudget.Enabled)
                ShadowBudget.SetEnabled(Settings.ShadowBudget.value, "the Performance tab");
            if (Settings.TreeLoop != null && Settings.TreeLoop.value != TreeLoop.Enabled)
                TreeLoop.SetEnabled(Settings.TreeLoop.value, "the Performance tab");
            if (Settings.GpuTrees != null && Settings.GpuTrees.value != GpuTrees.Enabled)
                GpuTrees.SetEnabled(Settings.GpuTrees.value, "the Performance tab");
            if (Settings.FarMarkings != null && Settings.FarMarkings.value != ImtFar.Enabled)
                ImtFar.SetEnabled(Settings.FarMarkings.value, "the Performance tab");
            StutterProbe.Follow(Settings.StutterProbe != null && Settings.StutterProbe.value);
            StutterProbe.FollowSampler(Settings.StutterSampler != null && Settings.StutterSampler.value);
            AllocProbe.Follow(Settings.AllocProbe != null && Settings.AllocProbe.value, "from the Performance tab", Log.Msg);
        }

        /// <summary>Loader.OnLevelUnloading, before the controller goes: whatever a running test took away comes back.</summary>
        public static void CityClosing()
        {
            StutterProbe.Stop("the city closed");
            CulpritTest.Stop("the city closed");
            LoadTimeline.Abandon();
            PropCensus.Clear();
            BuildingProps.Clear();
            RenderProbe.Clear();
            PropBatcher.Clear();
            if (NetProbe.Attached)
                NetProbe.Detach();
        }

        private void OnDestroy()
        {
            StutterProbe.Stop("the mod's controller went");
            CulpritTest.Stop("the mod's controller went");
            InstancingTest.StopTimed("the mod's controller went");
            PropBatcher.Allowed = false;
            PropInstancer.Allowed = false;
            PropInstancer.Clear();
            PropCompare.Clear();
            GpuTrees.Clear();
            TreeLoop.Clear();
            TreeInstancer.Allowed = false;
            TreeInstancer.Clear();
            ShadowBudget.Release();
            ImtFar.Clear();
            try
            {
                // Its own branch: ScriptProbe's Harmony code is compiled only when Harmony is there.
                if (ScriptProbe.Running)
                    ScriptProbe.Stop("the mod's controller went");
            }
            catch (System.Exception e)
            {
                Log.Warn("scripts: could not be stopped: " + e.Message);
            }

            if (Instance == this)
                Instance = null;
        }
    }
}
