using System;
using System.Collections.Generic;
using UnityEngine;

namespace RealLight.Performance
{
    /// <summary>
    /// Does GPU instancing work on this machine? Once a city, a few seconds after it loads,
    /// <see cref="InstancingGpuCheck"/> draws 64 cubes each way into a small picture of its own and counts the
    /// pixels ("instancing check:" lines): a player's log says whether the instanced trees and props can draw there.
    /// It also steps <see cref="TreeCompare"/> when TreeInstancer asks for one. Nothing of the city is changed.
    /// </summary>
    public class InstancingCheck : MonoBehaviour
    {
        private const float CheckDelaySeconds = 8f;

        private float _startedAt;
        private InstancingGpuCheck _check;
        private bool _checkStarted;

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

                StepTreeCompare();
            }
            catch (Exception e)
            {
                if (_treeCompare != null)
                {
                    _treeCompare.Dispose();
                    _treeCompare = null;
                }

                Log.Error("instancing check: a frame failed; stopping.", e);
                if (_check != null)
                    EndCheck("an error");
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

            Log.Msg("instancing check: " + Summarise(_check));
            EndCheck(null);
        }

        private void EndCheck(string why)
        {
            if (why != null)
                Log.Warn("instancing check: stopped (" + why + ")");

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
    }
}
