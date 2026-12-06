using System;
using System.Reflection;
using ColossalFramework;
using UnityEngine;

namespace RealLight.Performance
{
    /// <summary>
    /// The culprit test: the same view measured as it is, then with one thing taken away at a
    /// time, then as it is again. What a step saves is what that thing costs -- on the CPU and the
    /// GPU together, which no timer inside the frame can say on its own.
    /// </summary>
    /// <remarks>
    /// How each thing is taken away, nothing in the city changed:
    /// - shadows: QualitySettings.shadows = Disable. Not the sun's Light.shadows, which the game's
    ///   CameraController.LateUpdate sets again every frame from the player's setting (its IL).
    /// - a kind of object: RenderProbe skips its system's EndRendering (the near objects) and
    ///   takes its layer out of the camera's layer mask while the far LOD groups are tested.
    ///   A building's props are drawn by the building (BuildingAI.RenderProps), a road's by the
    ///   road, so "props" is only the props that stand on their own.
    /// - the simulation: SimulationManager.SimulationPaused, as the pause button does.
    /// Every step is undone before the next; Stop() undoes whatever is on, whatever happened.
    /// The camera must stay still: a view that changes measures something else.
    /// </remarks>
    public static class CulpritTest
    {
        private const float SettleSeconds = 1f;
        private const float MeasureSeconds = 3f;
        private const float MaxMoveMetres = 2f;
        private const float MaxTurnDegrees = 1f;

        private static readonly TestStep[] Steps =
        {
            TestStep.Baseline, TestStep.NoShadows, TestStep.NoVehicles, TestStep.NoCitizens, TestStep.NoProps,
            TestStep.NoTrees, TestStep.NoBuildings, TestStep.NoNetworks, TestStep.SimPaused, TestStep.BaselineAgain,
        };

        public static bool Running { get; private set; }

        /// <summary>The last test's result (also while one runs: its steps so far).</summary>
        public static TestResult Result { get; private set; }

        public static float TotalSeconds
        {
            get { return Steps.Length * (SettleSeconds + MeasureSeconds); }
        }

        private static int _step;
        private static float _stepStarted;
        private static int _frames;
        private static double _sumFrame, _sumRender, _sumCamera;

        private static Vector3 _cameraPosition;
        private static Quaternion _cameraRotation;

        // What was there before a step changed it.
        private static ShadowQuality _shadows;
        private static bool _shadowsChanged;
        private static bool _paused, _pauseChanged;

        public static string StepName
        {
            get { return Running && _step < Steps.Length ? TestResult.Label(Steps[_step]) : ""; }
        }

        /// <summary>0..1 through the whole test.</summary>
        public static float Progress
        {
            get
            {
                if (!Running)
                    return 0f;
                float inStep = Mathf.Clamp01((Time.realtimeSinceStartup - _stepStarted) / (SettleSeconds + MeasureSeconds));
                return (_step + inStep) / Steps.Length;
            }
        }

        public static void Start()
        {
            if (Running)
                return;

            RenderManager.CameraInfo camera = CameraInfo();
            if (camera == null)
            {
                Log.Warn("culprit test: no camera yet; not started");
                return;
            }

            _cameraPosition = camera.m_position;
            _cameraRotation = camera.m_rotation;

            Result = new TestResult();
            Running = true;
            _step = -1;
            FrameRecorder.FrameDone += OnFrame;
            Log.Msg("culprit test: started at (" + _cameraPosition.x.ToString("F0") + ", " + _cameraPosition.y.ToString("F0") + ", " +
                    _cameraPosition.z.ToString("F0") + "), camera height " + camera.m_height.ToString("F0") + " m, " + Steps.Length + " steps of " +
                    (SettleSeconds + MeasureSeconds).ToString("F0") + " s");
            NextStep();
        }

        /// <summary>Stops a running test and undoes whatever it had changed. Safe to call any time.</summary>
        public static void Stop(string why)
        {
            if (!Running)
                return;

            Running = false;
            FrameRecorder.FrameDone -= OnFrame;
            Undo();
            if (Result != null)
            {
                Result.Stopped = why;
                Log.Msg("culprit test: " + Result.Describe());
            }
        }

        private static void Finish()
        {
            Running = false;
            FrameRecorder.FrameDone -= OnFrame;
            Undo();
            Log.Msg("culprit test: " + Result.Describe());
            Log.Msg("culprit test: " + Verdict.ForTest(Result).Replace("\n", " "));
        }

        private static void OnFrame(double frameMs, double renderMs, double cameraMs)
        {
            if (!Running)
                return;

            try
            {
                if (Moved())
                {
                    Stop("the camera moved");
                    return;
                }

                float elapsed = Time.realtimeSinceStartup - _stepStarted;
                if (elapsed < SettleSeconds)
                    return;

                _frames++;
                _sumFrame += frameMs;
                _sumRender += renderMs;
                _sumCamera += cameraMs;

                if (elapsed >= SettleSeconds + MeasureSeconds && _frames >= 3)
                {
                    Result.Steps.Add(new StepResult
                    {
                        Step = Steps[_step],
                        Frames = _frames,
                        FrameMs = _sumFrame / _frames,
                        RenderMs = _sumRender / _frames,
                        CameraMs = _sumCamera / _frames,
                    });
                    NextStep();
                }
            }
            catch (Exception e)
            {
                Log.Error("culprit test: a step failed; the test stops and everything is put back.", e);
                Stop("an error");
            }
        }

        private static void NextStep()
        {
            Undo();
            _step++;
            if (_step >= Steps.Length)
            {
                Finish();
                return;
            }

            _frames = 0;
            _sumFrame = _sumRender = _sumCamera = 0;
            _stepStarted = Time.realtimeSinceStartup;
            Apply(Steps[_step]);
        }

        private static void Apply(TestStep step)
        {
            switch (step)
            {
                case TestStep.NoShadows:
                    _shadows = QualitySettings.shadows;
                    _shadowsChanged = true;
                    QualitySettings.shadows = ShadowQuality.Disable;
                    break;
                case TestStep.NoVehicles:
                    Skip(Category.Vehicles, 0);
                    break;
                case TestStep.NoCitizens:
                    Skip(Category.Citizens, 0);
                    break;
                case TestStep.NoProps:
                    Skip(Category.Props, Layer<PropManager>("m_propLayer"));
                    break;
                case TestStep.NoTrees:
                    Skip(Category.Trees, Layer<TreeManager>("m_treeLayer"));
                    break;
                case TestStep.NoBuildings:
                    Skip(Category.Buildings, Layer<BuildingManager>("m_buildingLayer"));
                    break;
                case TestStep.NoNetworks:
                    Skip(Category.Networks, Layer<NetManager>("m_roadLayer") | Layer<NetManager>("m_netBuildingLayer"));
                    break;
                case TestStep.SimPaused:
                    SimulationManager sim = Singleton<SimulationManager>.instance;
                    _paused = sim.SimulationPaused;
                    _pauseChanged = true;
                    sim.SimulationPaused = true;
                    break;
            }
        }

        private static void Skip(Category category, int layers)
        {
            RenderProbe.SkipCategories = 1 << (int)category;
            RenderProbe.SkipLayers = layers;
        }

        /// <summary>Puts back whatever a step changed.</summary>
        private static void Undo()
        {
            RenderProbe.SkipCategories = 0;
            RenderProbe.SkipLayers = 0;

            if (_shadowsChanged)
            {
                QualitySettings.shadows = _shadows;
                _shadowsChanged = false;
            }

            if (_pauseChanged)
            {
                try
                {
                    Singleton<SimulationManager>.instance.SimulationPaused = _paused;
                }
                catch (Exception e)
                {
                    Log.Warn("culprit test: the pause could not be put back: " + e.Message);
                }

                _pauseChanged = false;
            }
        }

        /// <summary>
        /// A manager's layer as a mask bit: the field holds the layer's index (RenderGroup.Render
        /// tests 1 &lt;&lt; (m_layer &amp; 31) against the mask). 0 when the field is not there.
        /// </summary>
        private static int Layer<T>(string field) where T : MonoBehaviour
        {
            try
            {
                FieldInfo f = typeof(T).GetField(field, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                T manager = Singleton<T>.instance;
                if (f == null || manager == null)
                {
                    Log.Warn("culprit test: " + typeof(T).Name + "." + field + " not found; its far LOD groups stay drawn");
                    return 0;
                }

                int layer = (int)f.GetValue(manager);
                return layer >= 0 ? 1 << (layer & 31) : 0;
            }
            catch (Exception e)
            {
                Log.Warn("culprit test: " + typeof(T).Name + "." + field + " could not be read: " + e.Message);
                return 0;
            }
        }

        private static RenderManager.CameraInfo CameraInfo()
        {
            try
            {
                return Singleton<RenderManager>.instance.CurrentCameraInfo;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static bool Moved()
        {
            RenderManager.CameraInfo camera = CameraInfo();
            if (camera == null)
                return false;
            return Vector3.Distance(camera.m_position, _cameraPosition) > MaxMoveMetres ||
                   Quaternion.Angle(camera.m_rotation, _cameraRotation) > MaxTurnDegrees;
        }
    }
}
