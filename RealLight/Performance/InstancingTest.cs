using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using ColossalFramework;
using UnityEngine;
using UnityEngine.Rendering;

namespace RealLight.Performance
{
    /// <summary>
    /// Does GPU instancing work in this game, and does it make the frame cheaper? Two parts:
    /// <list type="bullet">
    /// <item>THE CHECK, once a city, a few seconds after it loads: <see cref="InstancingGpuCheck"/>
    /// draws 64 cubes each way into a small picture of its own and counts the pixels. It decides
    /// whether a GPU-driven renderer is possible at all (ForestPainter's grass, 2026-10-08:
    /// DrawMeshInstanced drew nothing in the game; the suspected cause, stripped variants, is
    /// tested by the "bare" shader).</item>
    /// <item>THE TIMED TEST, on the panel's button: <see cref="Copies"/> copies of one real prop
    /// in a square around the point the camera looks at, drawn every frame each way in turn --
    /// one by one with our shader, instanced, indirect, one by one the game's way (its material,
    /// a property block per draw) -- with the view measured as it is before and after. The camera
    /// must stay still, as in the culprit test.</item>
    /// </list>
    /// Nothing of the city is changed; the copies are only drawn, and only while a step needs them.
    /// </summary>
    public class InstancingTest : MonoBehaviour
    {
        public const int Copies = 10000;
        private const int PerCall = 1000;
        private const float Spacing = 3f;
        private const float CheckDelaySeconds = 8f;
        private const float SettleSeconds = 1f;
        private const float MeasureSeconds = 3f;
        private const float MaxMoveMetres = 2f;
        private const float MaxTurnDegrees = 1f;

        public enum Step
        {
            Baseline,
            DrawMesh,
            Instanced,
            Indirect,
            GameWay,
            BaselineAgain,
        }

        public sealed class StepTimes
        {
            public Step Step;
            public int Frames;
            public double FrameMs, CameraMs, RenderMs, SubmitMs;
        }

        private static readonly Step[] Steps = { Step.Baseline, Step.DrawMesh, Step.Instanced, Step.Indirect, Step.GameWay, Step.BaselineAgain };

        public static InstancingTest Instance { get; private set; }

        // ---- the check
        public static bool CheckDone { get; private set; }

        /// <summary>The check's verdict in a few words, for the panel ("" until it is done).</summary>
        public static string CheckSummary { get; private set; }

        /// <summary>The check's per-way lines (the log has them too).</summary>
        public static readonly List<string> CheckLines = new List<string>();

        // ---- the timed test
        public static bool Running { get; private set; }
        public static readonly List<StepTimes> Results = new List<StepTimes>();
        public static string Stopped { get; private set; }
        public static string PropName { get; private set; }

        public static float TotalSeconds
        {
            get { return Steps.Length * (SettleSeconds + MeasureSeconds); }
        }

        public static string StepName
        {
            get { return Running && Instance != null && Instance._step >= 0 && Instance._step < Steps.Length ? Label(Steps[Instance._step]) : ""; }
        }

        public static float Progress
        {
            get
            {
                InstancingTest t = Instance;
                if (!Running || t == null || t._step < 0)
                    return 0f;
                float inStep = Mathf.Clamp01((Time.realtimeSinceStartup - t._stepStarted) / (SettleSeconds + MeasureSeconds));
                return (t._step + inStep) / Steps.Length;
            }
        }

        private float _startedAt;
        private InstancingGpuCheck _check;
        private bool _checkStarted;

        private int _step = -1;
        private float _stepStarted;
        private int _frames;
        private double _sumFrame, _sumCamera, _sumRender, _sumSubmit;
        private double _lastSubmitMs;
        private readonly Stopwatch _watch = new Stopwatch();

        private Vector3 _cameraPosition;
        private Quaternion _cameraRotation;

        private Camera _mainCamera;
        private int _layer;
        private Mesh _mesh;
        private Material _gameMaterial;
        private Material _plain, _instanced, _indirect;
        private MaterialPropertyBlock _block;
        private Matrix4x4[] _all;
        private Matrix4x4[][] _calls;
        private ComputeBuffer _positions, _args;
        private Bounds _bounds;

        public static string Label(Step step)
        {
            switch (step)
            {
                case Step.Baseline: return "The view as it is";
                case Step.DrawMesh: return "One by one (DrawMesh, our shader)";
                case Step.Instanced: return "DrawMeshInstanced (" + Copies / PerCall + " calls)";
                case Step.Indirect: return "DrawMeshInstancedIndirect (1 call)";
                case Step.GameWay: return "One by one, the game's way";
                case Step.BaselineAgain: return "The view as it is, again";
                default: return step.ToString();
            }
        }

        private void Awake()
        {
            Instance = this;
            CheckDone = false;
            CheckSummary = "";
            CheckLines.Clear();
            Results.Clear();
            Stopped = null;
            PropName = null;
        }

        private void Start()
        {
            _startedAt = Time.realtimeSinceStartup;
        }

        private void LateUpdate()
        {
            try
            {
                if (!_checkStarted && Time.realtimeSinceStartup - _startedAt >= CheckDelaySeconds)
                    StartCheck();

                if (_check != null)
                    StepCheck();

                if (Running)
                    Draw();

                StepTreeCompare();
            }
            catch (Exception e)
            {
                if (_treeCompare != null)
                {
                    _treeCompare.Dispose();
                    _treeCompare = null;
                }

                Log.Error("instancing test: a frame failed; stopping.", e);
                if (_check != null)
                    EndCheck("an error");
                if (Running)
                    StopTimed("an error");
            }
        }

        private TreeCompare _treeCompare;

        /// <summary>TreeCompare, when TreeInstancer asks for it: one kind a frame, its summary logged at the end.</summary>
        private void StepTreeCompare()
        {
            if (_treeCompare == null)
            {
                if (!TreeInstancer.TakeCompareRequest())
                    return;
                Shader shader = TreeInstancer.CompareShader;
                List<TreeInfo> kinds = TreeInstancer.DrawnKinds();
                if (shader == null || kinds.Count == 0)
                {
                    Log.Msg("trees compare: nothing to compare (" + kinds.Count + " kinds drawn, shader " + (shader != null) + ")");
                    return;
                }

                Log.Msg("trees compare: started over " + kinds.Count + " kinds, one a frame");
                _treeCompare = new TreeCompare(shader, kinds);
            }

            if (!_treeCompare.Step())
            {
                _treeCompare.Dispose();
                _treeCompare = null;
            }
        }

        private void OnDestroy()
        {
            if (_treeCompare != null)
            {
                _treeCompare.Dispose();
                _treeCompare = null;
            }

            if (_check != null)
                EndCheck("the city was unloaded");
            if (Running)
                StopTimed("the city was unloaded");
            if (Instance == this)
                Instance = null;
        }

        // ---------------------------------------------------------------- the check

        private void StartCheck()
        {
            _checkStarted = true;

            Shader main = PerfShaders.Get(PerfShaders.InstanceTest);
            Shader bare = PerfShaders.Get(PerfShaders.InstanceTestBare);
            Shader indirect = PerfShaders.Get(PerfShaders.InstanceTestIndirect);
            Camera camera = GameCamera.Get();
            RenderingPath gamePath = camera != null ? camera.actualRenderingPath : RenderingPath.DeferredLighting;

            Log.Msg("instancing check: GPU instancing " + SystemInfo.supportsInstancing + ", compute shaders " + SystemInfo.supportsComputeShaders +
                    ", shader level " + SystemInfo.graphicsShaderLevel + ", " + SystemInfo.graphicsDeviceType + " | the game's camera renders in " + gamePath +
                    (camera != null ? " (asked for " + camera.renderingPath + ")" : " (no main camera found)"));

            if (main == null || bare == null || indirect == null)
            {
                CheckSummary = "Not run: the shaders are missing or unsupported (see the log)";
                CheckDone = true;
                Log.Warn("instancing check: not run, a shader is missing or unsupported");
                return;
            }

            Shader tree = PerfShaders.Get(PerfShaders.TreeInstance);
            _check = new InstancingGpuCheck(main, bare, indirect, tree, new[] { gamePath, RenderingPath.Forward }, line => Log.Msg("instancing check: " + line));
            Log.Msg(_check.Setup);
        }

        /// <summary>One case a frame: a draw queued for the test camera never shares a frame with another case's.</summary>
        private void StepCheck()
        {
            _check.Step();
            if (!_check.Done)
                return;

            CheckLines.Clear();
            CheckLines.AddRange(_check.Lines());
            CheckSummary = Summarise(_check);
            Log.Msg("instancing check: " + CheckSummary);
            EndCheck(null);
        }

        private void EndCheck(string why)
        {
            if (why != null)
            {
                CheckSummary = "Stopped: " + why;
                Log.Warn("instancing check: stopped (" + why + ")");
            }

            CheckDone = true;
            try
            {
                _check.Dispose();
            }
            catch (Exception e)
            {
                Log.Warn("instancing check: cleaning up threw: " + e.Message);
            }

            _check = null;
        }

        /// <summary>The check in one sentence: what works in the game camera's path, and what the bare shader says about ForestPainter.</summary>
        private static string Summarise(InstancingGpuCheck check)
        {
            string path = null;
            foreach (InstancingGpuCheck.Case c in check.Cases)
            {
                if (!c.Commands)
                {
                    path = c.Group;
                    break;
                }
            }

            if (path == null)
                return "no camera case ran";

            InstancingGpuCheck.Case control = check.Find(InstancingGpuCheck.Way.DrawMesh, path);
            if (control == null || !control.Works)
                return "inconclusive: the one-by-one control drew nothing in " + path;

            InstancingGpuCheck.Case instanced = check.Find(InstancingGpuCheck.Way.Instanced, path);
            InstancingGpuCheck.Case indirect = check.Find(InstancingGpuCheck.Way.Indirect, path);
            InstancingGpuCheck.Case bare = check.Find(InstancingGpuCheck.Way.InstancedBare, path);
            InstancingGpuCheck.Case after = check.Find(InstancingGpuCheck.Way.NothingAfter, path);
            InstancingGpuCheck.Case tree = check.Find(InstancingGpuCheck.Way.TreeIndirect, path);

            string s = "in the game's path (" + path + "): DrawMeshInstanced " + Short(instanced) + ", Indirect " + Short(indirect) +
                       ", the tree shader " + Short(tree) +
                       "; the shader without a material in the bundle " + Short(bare);
            if (bare != null && instanced != null && instanced.Works && !bare.Works)
                s += " -> stripped variants WERE ForestPainter's cause";
            if (after != null && !after.Works)
                s += " (WARNING: the empty frame after them was not empty)";
            return s;
        }

        private static string Short(InstancingGpuCheck.Case c)
        {
            if (c == null)
                return "not run";
            if (c.Error != null)
                return "THREW";
            if (c.Works)
                return "WORKS";
            return c.Pixels == 0 ? "DRAWS NOTHING" : "PARTLY";
        }

        // ---------------------------------------------------------------- the timed test

        public static void StartTimed()
        {
            InstancingTest t = Instance;
            if (t == null || Running)
                return;

            try
            {
                if (!t.Prepare())
                {
                    t.Release();
                    return;
                }
            }
            catch (Exception e)
            {
                Log.Error("instancing test: could not be set up.", e);
                t.Release();
                return;
            }

            Results.Clear();
            Stopped = null;
            Running = true;
            t._step = -1;
            FrameRecorder.FrameDone += t.OnFrame;
            t.NextStep();
        }

        /// <summary>Stops a running timed test and lets go of everything it made. Safe to call any time.</summary>
        public static void StopTimed(string why)
        {
            InstancingTest t = Instance;
            if (!Running || t == null)
                return;

            Running = false;
            Stopped = why;
            FrameRecorder.FrameDone -= t.OnFrame;
            t.Release();
            Log.Msg("instancing test: stopped (" + why + ") | " + Describe());
        }

        private bool Prepare()
        {
            RenderManager.CameraInfo info = CameraInfo();
            _mainCamera = GameCamera.Get();
            CameraController controller = ToolsModifierControl.cameraController;
            if (info == null || _mainCamera == null || controller == null)
            {
                Log.Warn("instancing test: no camera yet; not started");
                return false;
            }

            Shader main = PerfShaders.Get(PerfShaders.InstanceTest);
            Shader indirect = PerfShaders.Get(PerfShaders.InstanceTestIndirect);
            if (main == null || indirect == null)
            {
                Log.Warn("instancing test: the shaders are missing or unsupported; not started");
                return false;
            }

            PropInfo prop = ChooseProp();
            if (prop == null)
            {
                Log.Warn("instancing test: no loaded prop with a plain mesh of 200 to 4,000 vertices; not started");
                return false;
            }

            _cameraPosition = info.m_position;
            _cameraRotation = info.m_rotation;
            _layer = PropLayer();
            if ((_mainCamera.cullingMask & (1 << _layer)) == 0)
                _layer = 0;

            _mesh = prop.m_mesh;
            _gameMaterial = prop.m_material;
            PropName = prop.name;

            // The copies: a square of Copies around the point the camera looks at, on the ground,
            // each turned its own way.
            Vector3 centre = controller.m_currentPosition;
            int side = Mathf.CeilToInt(Mathf.Sqrt(Copies));
            TerrainManager terrain = Singleton<TerrainManager>.instance;
            _all = new Matrix4x4[Copies];
            var places = new Vector4[Copies];
            float minY = float.MaxValue, maxY = float.MinValue;
            for (int i = 0; i < Copies; i++)
            {
                float x = centre.x + (i % side - (side - 1) * 0.5f) * Spacing;
                float z = centre.z + (i / side - (side - 1) * 0.5f) * Spacing;
                var p = new Vector3(x, 0f, z);
                p.y = terrain.SampleRawHeightSmooth(p);
                float yaw = (i * 2654435761u % 6283u) * 0.001f;
                _all[i] = Matrix4x4.TRS(p, Quaternion.Euler(0f, yaw * Mathf.Rad2Deg, 0f), Vector3.one);
                places[i] = new Vector4(p.x, p.y, p.z, yaw);
                minY = Mathf.Min(minY, p.y);
                maxY = Mathf.Max(maxY, p.y);
            }

            int calls = (Copies + PerCall - 1) / PerCall;
            _calls = new Matrix4x4[calls][];
            for (int c = 0; c < calls; c++)
            {
                int n = Mathf.Min(PerCall, Copies - c * PerCall);
                _calls[c] = new Matrix4x4[n];
                Array.Copy(_all, c * PerCall, _calls[c], 0, n);
            }

            float half = side * Spacing * 0.5f + _mesh.bounds.extents.magnitude;
            _bounds = new Bounds(new Vector3(centre.x, (minY + maxY) * 0.5f, centre.z),
                                 new Vector3(half * 2f, maxY - minY + 2f * _mesh.bounds.extents.magnitude + 10f, half * 2f));

            var colour = new Color(0.8f, 0.8f, 0.75f);
            _plain = new Material(main) { name = "RealLight instancing test", color = colour, enableInstancing = false };
            _instanced = new Material(main) { name = "RealLight instancing test (instanced)", color = colour, enableInstancing = true };

            _positions = new ComputeBuffer(Copies, 16);
            _positions.SetData(places);
            _args = new ComputeBuffer(1, 5 * sizeof(uint), ComputeBufferType.IndirectArguments);
            _args.SetData(new uint[] { _mesh.GetIndexCount(0), (uint)Copies, _mesh.GetIndexStart(0), 0u, 0u });
            _indirect = new Material(indirect) { name = "RealLight instancing test (indirect)", color = colour };
            _indirect.SetBuffer("_RLPInstances", _positions);

            _block = new MaterialPropertyBlock();

            Log.Msg("instancing test: started at (" + _cameraPosition.x.ToString("F0") + ", " + _cameraPosition.y.ToString("F0") + ", " +
                    _cameraPosition.z.ToString("F0") + "), camera height " + info.m_height.ToString("F0") + " m | " + Copies + " copies of '" + prop.name +
                    "' (" + _mesh.vertexCount + " vertices, " + _mesh.GetIndexCount(0) / 3 + " triangles in submesh 0 of " + _mesh.subMeshCount +
                    ", its shader " + (_gameMaterial.shader != null ? _gameMaterial.shader.name : "?") + ") in a " + (side * Spacing).ToString("F0") +
                    " m square round (" + centre.x.ToString("F0") + ", " + centre.z.ToString("F0") + "), layer " + _layer + ", shadows on | " +
                    Steps.Length + " steps of " + (SettleSeconds + MeasureSeconds).ToString("F0") + " s");
            return true;
        }

        /// <summary>The first loaded prop the game draws with its plain prop shader and a mid-sized mesh: a typical near prop.</summary>
        private static PropInfo ChooseProp()
        {
            int count = PrefabCollection<PropInfo>.LoadedCount();
            for (uint i = 0; i < count; i++)
            {
                PropInfo p = PrefabCollection<PropInfo>.GetLoaded(i);
                if (p == null || p.m_isDecal || p.m_isMarker || p.m_mesh == null || p.m_material == null || p.m_material.shader == null)
                    continue;
                if (p.m_material.shader.name != "Custom/Props/Prop/Default")
                    continue;
                int v = p.m_mesh.vertexCount;
                if (v >= 200 && v <= 4000)
                    return p;
            }

            return null;
        }

        /// <summary>Every frame of a step that draws: the copies, timed (the calls only; Unity's own work shows in the camera's time).</summary>
        private void Draw()
        {
            if (_step < 0 || _step >= Steps.Length)
                return;

            Step step = Steps[_step];
            if (step == Step.Baseline || step == Step.BaselineAgain)
            {
                _lastSubmitMs = 0;
                return;
            }

            _watch.Reset();
            _watch.Start();
            switch (step)
            {
                case Step.DrawMesh:
                    for (int i = 0; i < _all.Length; i++)
                        Graphics.DrawMesh(_mesh, _all[i], _plain, _layer, _mainCamera, 0, null, ShadowCastingMode.On, true);
                    break;
                case Step.Instanced:
                    for (int c = 0; c < _calls.Length; c++)
                        Graphics.DrawMeshInstanced(_mesh, 0, _instanced, _calls[c], _calls[c].Length, null, ShadowCastingMode.On, true, _layer, _mainCamera);
                    break;
                case Step.Indirect:
                    Graphics.DrawMeshInstancedIndirect(_mesh, 0, _indirect, _bounds, _args, 0, null, ShadowCastingMode.On, true, _layer, _mainCamera);
                    break;
                case Step.GameWay:
                    // PropInstance.RenderInstance's own steps for a plain prop (its IL): clear the
                    // block, set the colour and the object index, one DrawMesh with shadows.
                    PropManager props = Singleton<PropManager>.instance;
                    for (int i = 0; i < _all.Length; i++)
                    {
                        _block.Clear();
                        _block.SetColor(props.ID_Color, Color.white);
                        _block.SetVector(props.ID_ObjectIndex, RenderManager.DefaultColorLocation);
                        Graphics.DrawMesh(_mesh, _all[i], _gameMaterial, _layer, _mainCamera, 0, _block);
                    }

                    break;
            }

            _watch.Stop();
            _lastSubmitMs = _watch.Elapsed.TotalMilliseconds;
        }

        private void OnFrame(double frameMs, double renderMs, double cameraMs)
        {
            if (!Running)
                return;

            try
            {
                if (Moved())
                {
                    StopTimed("the camera moved");
                    return;
                }

                float elapsed = Time.realtimeSinceStartup - _stepStarted;
                if (elapsed < SettleSeconds)
                    return;

                _frames++;
                _sumFrame += frameMs;
                _sumCamera += cameraMs;
                _sumRender += renderMs;
                _sumSubmit += _lastSubmitMs;

                if (elapsed >= SettleSeconds + MeasureSeconds && _frames >= 3)
                {
                    Results.Add(new StepTimes
                    {
                        Step = Steps[_step],
                        Frames = _frames,
                        FrameMs = _sumFrame / _frames,
                        CameraMs = _sumCamera / _frames,
                        RenderMs = _sumRender / _frames,
                        SubmitMs = _sumSubmit / _frames,
                    });
                    NextStep();
                }
            }
            catch (Exception e)
            {
                Log.Error("instancing test: a step failed; the test stops.", e);
                StopTimed("an error");
            }
        }

        private void NextStep()
        {
            _step++;
            if (_step >= Steps.Length)
            {
                Running = false;
                FrameRecorder.FrameDone -= OnFrame;
                Release();
                Log.Msg("instancing test: " + Describe());
                Log.Msg("instancing test: " + Verdict());
                return;
            }

            _frames = 0;
            _sumFrame = _sumCamera = _sumRender = _sumSubmit = 0;
            _lastSubmitMs = 0;
            _stepStarted = Time.realtimeSinceStartup;
        }

        private void Release()
        {
            if (_positions != null)
                _positions.Release();
            _positions = null;
            if (_args != null)
                _args.Release();
            _args = null;

            if (_plain != null)
                Destroy(_plain);
            if (_instanced != null)
                Destroy(_instanced);
            if (_indirect != null)
                Destroy(_indirect);
            _plain = _instanced = _indirect = null;

            // The prop's own mesh and material are the game's: only dropped, never destroyed.
            _mesh = null;
            _gameMaterial = null;
            _all = null;
            _calls = null;
            _block = null;
            _step = -1;
        }

        public static StepTimes Find(Step step)
        {
            foreach (StepTimes r in Results)
            {
                if (r.Step == step)
                    return r;
            }

            return null;
        }

        /// <summary>Every measured step on one line.</summary>
        public static string Describe()
        {
            if (Results.Count == 0)
                return "no step measured";

            StepTimes b = Find(Step.Baseline);
            var parts = new List<string>();
            foreach (StepTimes r in Results)
            {
                string s = Label(r.Step) + " " + r.FrameMs.ToString("F1") + " ms a frame (" + r.Frames + " frames; main camera " + r.CameraMs.ToString("F1") +
                           ", render code " + r.RenderMs.ToString("F1") + (r.SubmitMs > 0 ? ", our calls " + r.SubmitMs.ToString("F1") : "") + ")";
                if (b != null && r.Step != Step.Baseline && r.Step != Step.BaselineAgain)
                    s += " = +" + (r.FrameMs - b.FrameMs).ToString("F1") + " ms for the " + Copies + " copies (camera +" + (r.CameraMs - b.CameraMs).ToString("F1") + ")";
                parts.Add(s);
            }

            return Copies + " copies of '" + PropName + "' | " + string.Join(" | ", parts.ToArray());
        }

        /// <summary>The answer: what drawing the copies costs each way, against one by one.</summary>
        public static string Verdict()
        {
            StepTimes b = Find(Step.Baseline);
            StepTimes again = Find(Step.BaselineAgain);
            StepTimes one = Find(Step.DrawMesh);
            StepTimes inst = Find(Step.Instanced);
            StepTimes ind = Find(Step.Indirect);
            StepTimes game = Find(Step.GameWay);
            if (b == null || one == null || inst == null || ind == null)
                return "incomplete";

            double drift = again != null ? again.FrameMs - b.FrameMs : 0;
            string s = "drawing " + Copies + " copies costs " + (one.FrameMs - b.FrameMs).ToString("F1") + " ms one by one, " +
                       (inst.FrameMs - b.FrameMs).ToString("F1") + " ms instanced, " + (ind.FrameMs - b.FrameMs).ToString("F1") + " ms indirect";
            if (game != null)
                s += ", " + (game.FrameMs - b.FrameMs).ToString("F1") + " ms the game's way";
            s += " (the view drifted " + (drift >= 0 ? "+" : "") + drift.ToString("F1") + " ms between the two baselines)";
            return s;
        }

        // ---------------------------------------------------------------- helpers

        private static int PropLayer()
        {
            try
            {
                FieldInfo f = typeof(PropManager).GetField("m_propLayer", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                PropManager manager = Singleton<PropManager>.instance;
                if (f != null && manager != null)
                    return (int)f.GetValue(manager) & 31;
            }
            catch (Exception e)
            {
                Log.Warn("instancing test: PropManager.m_propLayer could not be read: " + e.Message);
            }

            return 0;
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

        private bool Moved()
        {
            RenderManager.CameraInfo camera = CameraInfo();
            if (camera == null)
                return false;
            return Vector3.Distance(camera.m_position, _cameraPosition) > MaxMoveMetres ||
                   Quaternion.Angle(camera.m_rotation, _cameraRotation) > MaxTurnDegrees;
        }
    }
}
