using ICities;
using UnityEngine;

namespace RealLight
{
    /// <summary>
    /// Discovered automatically by the game alongside <see cref="Mod"/>. Owns the controller
    /// GameObject for the lifetime of a loaded city.
    /// </summary>
    /// <remarks>
    /// No shaders, so nothing to stand down for on any platform: the light is colours and numbers
    /// the game's own shaders already read.
    /// </remarks>
    public class Loader : LoadingExtensionBase
    {
        private static GameObject _root;
        private static GameObject _zoomRoot;
        private static GameObject _captureRoot;
        private static GameObject _performanceRoot;

        public override void OnLevelLoaded(LoadMode mode)
        {
            base.OnLevelLoaded(mode);

            // The Performance tab's features: in a game only (never an editor), whatever the light does.
            if ((mode == LoadMode.NewGame || mode == LoadMode.LoadGame || mode == LoadMode.NewGameFromScenario) && _performanceRoot == null)
            {
                _performanceRoot = new GameObject("RealLightPerformance");
                Object.DontDestroyOnLoad(_performanceRoot);
                _performanceRoot.AddComponent<Performance.PerfController>();

                // Real Glass's and Volumetric Weather's "RealLight" profiles, picked once, a few frames from now (SisterProfiles).
                _performanceRoot.AddComponent<SisterProfiles.Runner>();
            }

            // Where a city is lit: a city, the scenario editor (a city), the asset editor (an
            // asset seen as in a city; its pictures are taken with the game's own light). Not the
            // map or theme editors, where the theme's own light is what is being made.
            string where = Where(mode);
            if (where == null)
                return;

            if (_root != null)
                return;

            Log.Msg("loaded: " + where);

            _root = new GameObject("RealLightController");
            Object.DontDestroyOnLoad(_root);
            _root.AddComponent<ModController>();

            // The camera's zoom (the C key): its own object, apart from the light.
            _zoomRoot = new GameObject("RealLightZoom");
            Object.DontDestroyOnLoad(_zoomRoot);
            _zoomRoot.AddComponent<Zoom.ZoomController>();

            // The DLSS 5 comparison capture (Ctrl+F10): its own object too. The author's tool: only with
            // LookCapture true in LightAndShade.xml (no row; read at each city's load).
            if (Settings.LookCapture == null || !Settings.LookCapture.value)
                return;

            _captureRoot = new GameObject("RealLightCapture");
            Object.DontDestroyOnLoad(_captureRoot);
            _captureRoot.AddComponent<Capture.LookCapture>();
        }

        public override void OnLevelUnloading()
        {
            base.OnLevelUnloading();

            // Before the controller goes: whatever a running test took away comes back.
            Performance.PerfController.CityClosing();
            if (_performanceRoot != null)
            {
                Object.Destroy(_performanceRoot);
                _performanceRoot = null;
            }

            if (_zoomRoot != null)
            {
                Object.Destroy(_zoomRoot);
                _zoomRoot = null;
            }

            if (_captureRoot != null)
            {
                Object.Destroy(_captureRoot);
                _captureRoot = null;
            }

            if (_root == null)
                return;

            Object.Destroy(_root);
            _root = null;
        }

        /// <summary>Where the light runs, in words for the log; null where it does not.</summary>
        private static string Where(LoadMode mode)
        {
            switch (mode)
            {
                case LoadMode.NewGame:
                case LoadMode.LoadGame:
                case LoadMode.NewGameFromScenario:
                    return "a city";
                case LoadMode.NewAsset:
                case LoadMode.LoadAsset:
                    return "the asset editor";
                case LoadMode.NewScenarioFromGame:
                case LoadMode.NewScenarioFromMap:
                case LoadMode.LoadScenario:
                case LoadMode.UpdateScenarioFromGame:
                case LoadMode.UpdateScenarioFromMap:
                    return "the scenario editor";
                default:
                    return null;
            }
        }
    }
}
