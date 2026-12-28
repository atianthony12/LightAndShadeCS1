using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace RealLight.Performance
{
    /// <summary>
    /// One tree for TreeInstance.shader's StructuredBuffer (48 bytes, the shader's TreeData): Location
    /// xyz its world position, w its scale; Colour the game's _Color, linear (its colour x
    /// brightness), a the wind speed at it; Data x its _DisableRuined, y/z its turn about y (sin, cos).
    /// </summary>
    public struct TreeInstanceData
    {
        public Vector4 Location;
        public Vector4 Colour;
        public Vector4 Data;
    }

    /// <summary>
    /// Can a compute shader write the indirect arguments a draw then reads (GpuTrees' way: its Scan and
    /// Scatter kernels bind an IndirectArguments ComputeBuffer as a RWStructuredBuffer)? Not on OpenGL:
    /// Unity 5.6's editor on OpenGL Core CRASHED there (2026-12-04, access violation in
    /// DataBufferGLES::CopySubData < GfxDeviceGLES::SetComputeBuffer < ComputeShader.Dispatch, GpuTreeCull's
    /// Scan kernel), and the player shares that device code: Linux (and a Mac on OpenGL) would crash.
    /// Args filled from the CPU (SetData: PropInstancer, TreeInstancer, this check) were drawn fine there.
    /// Shared with the editor's PerformanceTreeCullCheck through this file, so the test skips what the mod skips.
    /// </summary>
    public static class ComputeDrawArgs
    {
        public static bool Work(GraphicsDeviceType device)
        {
            switch (device)
            {
                case GraphicsDeviceType.OpenGLCore:
                case GraphicsDeviceType.OpenGLES2:
                case GraphicsDeviceType.OpenGLES3:
                case GraphicsDeviceType.OpenGL2:
                    return false;
                default:
                    return true;
            }
        }
    }

    /// <summary>
    /// Can each way of instanced drawing put pixels on the screen here, with the shaders from our
    /// bundle? 8 x 8 cubes drawn into a small render texture, each way in turn, their pixels counted
    /// and set against the same cubes drawn one by one with Graphics.DrawMesh (the game's own call,
    /// the control). Every way is tried through a camera, in Forward and in the path the game's
    /// camera really uses (legacy deferred), and through a CommandBuffer run on its own.
    /// </summary>
    /// <remarks>
    /// Shared, unchanged, by the mod (InstancingCheck, in the game) and the editor's check
    /// (UnityProject\Assets\Editor\PerformanceInstancingCheck.cs, over the bundle that ships; tools\
    /// test-performance-instancing.ps1 copies this file to UnityProject\Assets\PerformanceSim): UnityEngine only, C# 4
    /// (Unity 5.6's compiler).
    ///
    /// Why the cubes sit around the world's origin: a draw that falls back to one object matrix
    /// (an instancing variant missing from the bundle) would put every copy at the origin or on top
    /// of the first one, inside the picture -- "PARTLY" rather than "nothing", which tells the two
    /// failures apart. The test camera sees only its own layer (an unnamed one), so nothing of the
    /// city is in the picture; "nothing drawn" frames before and after each camera group prove it,
    /// and prove a render consumed the draws queued for it.
    /// </remarks>
    public sealed class InstancingGpuCheck : IDisposable
    {
        public const int Side = 8;
        public const int Count = Side * Side;
        public const int TextureSize = 128;

        /// <summary>A copy's turn about y, radians (both faces of a cube show).</summary>
        private const float Yaw = 0.5f;
        private const float Spacing = 1.6f;

        /// <summary>A way's count at least this share of its control's: it works.</summary>
        private const float WorksShare = 0.6f;

        public enum Way
        {
            Nothing,
            InstancedBare,
            Instanced,
            Indirect,
            TreeIndirect,
            DrawMesh,
            NothingAfter,
            CbInstanced,
            CbIndirect,
            CbDrawMesh,
        }

        public sealed class Case
        {
            public Way Way;
            public string Group;
            public RenderingPath Path;
            public bool Commands;
            public int Pixels = -1;
            public string Error;
            public string Note;
            public string Verdict;
            public bool Works;
        }

        public readonly List<Case> Cases = new List<Case>();

        /// <summary>One line about what was set up (shaders supported, layer, mesh): for the log.</summary>
        public string Setup;

        private readonly Action<string> _log;
        private int _next;

        private Mesh _cube;
        private Material _plain, _instanced, _instancedBare, _indirect, _tree;
        private ComputeBuffer _trees;
        private Texture2D _treeXyca;
        private Material _cbPlain, _cbInstanced, _cbIndirect;
        private Matrix4x4[] _matrices;
        private ComputeBuffer _positions, _args;
        private GameObject _cameraObject;
        private Camera _camera;
        private RenderTexture _target;
        private Texture2D _readback;
        private CommandBuffer _commands;
        private Bounds _bounds;
        private int _layer;

        /// <param name="main">RealLight/Performance/InstanceTest (its bundle has an instanced material).</param>
        /// <param name="bare">RealLight/Performance/InstanceTestBare (the same code, no material in the bundle).</param>
        /// <param name="indirect">RealLight/Performance/InstanceTestIndirect (StructuredBuffer, no keywords).</param>
        /// <param name="paths">The camera paths to try, e.g. Forward and the game camera's own.</param>
        public InstancingGpuCheck(Shader main, Shader bare, Shader indirect, RenderingPath[] paths, Action<string> log)
            : this(main, bare, indirect, null, paths, log)
        {
        }

        /// <param name="tree">RealLight/Performance/TreeInstance (TreeInstancer's), or null to leave it out: tried in
        /// the legacy deferred group only (it has light-prepass passes only, as the game's tree shader).</param>
        public InstancingGpuCheck(Shader main, Shader bare, Shader indirect, Shader tree, RenderingPath[] paths, Action<string> log)
        {
            _log = log;

            _layer = 31;
            for (int i = 31; i >= 8; i--)
            {
                if (string.IsNullOrEmpty(LayerMask.LayerToName(i)))
                {
                    _layer = i;
                    break;
                }
            }

            _cube = MakeCube();
            _matrices = new Matrix4x4[Count];
            var places = new Vector4[Count];
            Quaternion turn = Quaternion.Euler(0f, Yaw * Mathf.Rad2Deg, 0f);
            for (int i = 0; i < Count; i++)
            {
                var p = new Vector3((i % Side - (Side - 1) * 0.5f) * Spacing, (i / Side - (Side - 1) * 0.5f) * Spacing, 0f);
                _matrices[i] = Matrix4x4.TRS(p, turn, Vector3.one);
                places[i] = new Vector4(p.x, p.y, p.z, Yaw);
            }

            _bounds = new Bounds(Vector3.zero, new Vector3(40f, 40f, 40f));

            _plain = Make(main, false, false);
            _instanced = Make(main, true, false);
            _instancedBare = Make(bare, true, false);
            _cbPlain = Make(main, false, true);
            _cbInstanced = Make(main, true, true);

            _positions = new ComputeBuffer(Count, 16);
            _positions.SetData(places);
            _args = new ComputeBuffer(1, 5 * sizeof(uint), ComputeBufferType.IndirectArguments);
            _args.SetData(new uint[] { _cube.GetIndexCount(0), (uint)Count, _cube.GetIndexStart(0), 0u, 0u });
            _indirect = Make(indirect, false, false);
            _indirect.SetBuffer("_RLPInstances", _positions);
            _cbIndirect = Make(indirect, false, true);
            _cbIndirect.SetBuffer("_RLPInstances", _positions);

            if (tree != null)
            {
                // The cubes as trees: grey, no wind, ruin off, turned as the others; an XYCA map whose
                // alpha 0 passes the alpha test everywhere.
                var data = new TreeInstanceData[Count];
                for (int i = 0; i < Count; i++)
                {
                    data[i].Location = new Vector4(places[i].x, places[i].y, places[i].z, 1f);
                    data[i].Colour = new Vector4(0.5f, 0.5f, 0.5f, 0f);
                    data[i].Data = new Vector4(1f, Mathf.Sin(Yaw), Mathf.Cos(Yaw), 0f);
                }

                _trees = new ComputeBuffer(Count, 48);
                _trees.SetData(data);
                _treeXyca = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                _treeXyca.SetPixels32(new[] { new Color32(128, 128, 0, 0), new Color32(128, 128, 0, 0), new Color32(128, 128, 0, 0), new Color32(128, 128, 0, 0) });
                _treeXyca.Apply(false);
                _tree = new Material(tree);
                _tree.name = "RealLight instancing check (trees)";
                _tree.SetTexture("_XYCAMap", _treeXyca);
                _tree.SetBuffer("_RLPTrees", _trees);
            }

            _target = new RenderTexture(TextureSize, TextureSize, 24, RenderTextureFormat.ARGB32);
            _target.name = "RealLight instancing check";
            _target.Create();
            _readback = new Texture2D(TextureSize, TextureSize, TextureFormat.RGBA32, false);

            _cameraObject = new GameObject("RealLight instancing check");
            _camera = _cameraObject.AddComponent<Camera>();
            _camera.enabled = false;
            _camera.transform.position = new Vector3(0f, 0f, -20f);
            _camera.transform.rotation = Quaternion.identity;
            _camera.fieldOfView = 60f;
            _camera.nearClipPlane = 0.5f;
            _camera.farClipPlane = 100f;
            _camera.aspect = 1f;
            _camera.clearFlags = CameraClearFlags.SolidColor;
            _camera.backgroundColor = Color.clear;
            _camera.cullingMask = 1 << _layer;
            _camera.useOcclusionCulling = false;
            _camera.allowHDR = false;
            _camera.allowMSAA = false;
            _camera.targetTexture = _target;

            _commands = new CommandBuffer();
            _commands.name = "RealLight instancing check";

            Setup = "instancing check: shaders supported main=" + Supported(main) + " bare=" + Supported(bare) + " indirect=" + Supported(indirect) + " tree=" + (tree != null ? Supported(tree) : "not tried") +
                    " | instancing material reads back enableInstancing=" + _instanced.enableInstancing + ", bare one " + _instancedBare.enableInstancing +
                    " | layer " + _layer + " | cube " + _cube.vertexCount + " vertices, " + _cube.GetIndexCount(0) + " indices | " + Count + " copies into " +
                    TextureSize + " x " + TextureSize;

            var seen = new List<RenderingPath>();
            foreach (RenderingPath path in paths)
            {
                if (seen.Contains(path))
                    continue;
                seen.Add(path);
                string group = path.ToString();
                foreach (Way way in new[] { Way.Nothing, Way.InstancedBare, Way.Instanced, Way.Indirect, Way.TreeIndirect, Way.DrawMesh, Way.NothingAfter })
                {
                    if (way == Way.TreeIndirect && (_tree == null || path != RenderingPath.DeferredLighting))
                        continue;
                    Cases.Add(new Case { Way = way, Group = group, Path = path });
                }
            }

            foreach (Way way in new[] { Way.CbInstanced, Way.CbIndirect, Way.CbDrawMesh })
                Cases.Add(new Case { Way = way, Group = "CommandBuffer", Commands = true });
        }

        public bool Done
        {
            get { return _next >= Cases.Count; }
        }

        /// <summary>Runs the next case. False once every case has run (and been judged).</summary>
        public bool Step()
        {
            if (_next >= Cases.Count)
                return false;

            Case c = Cases[_next++];
            try
            {
                c.Pixels = Run(c);
            }
            catch (Exception e)
            {
                c.Error = e.GetType().Name + ": " + e.Message;
            }

            if (_next >= Cases.Count)
                Judge();
            return _next < Cases.Count;
        }

        /// <summary>The case of a way in a group (the path's name, or "CommandBuffer"); null if it was not run.</summary>
        public Case Find(Way way, string group)
        {
            foreach (Case c in Cases)
            {
                if (c.Way == way && c.Group == group)
                    return c;
            }

            return null;
        }

        public static string Label(Way way)
        {
            switch (way)
            {
                case Way.Nothing: return "nothing drawn (an empty frame)";
                case Way.NothingAfter: return "nothing drawn, after the others";
                case Way.DrawMesh: return "Graphics.DrawMesh x" + Count + " (the control)";
                case Way.Instanced: return "Graphics.DrawMeshInstanced, " + Count + " in 1 call";
                case Way.InstancedBare: return "DrawMeshInstanced, shader WITHOUT a material in the bundle";
                case Way.Indirect: return "Graphics.DrawMeshInstancedIndirect, " + Count + " in 1 call";
                case Way.TreeIndirect: return "the tree shader (TreeInstance), Indirect, " + Count + " in 1 call";
                case Way.CbDrawMesh: return "CommandBuffer.DrawMesh x" + Count + " (the control)";
                case Way.CbInstanced: return "CommandBuffer.DrawMeshInstanced";
                case Way.CbIndirect: return "CommandBuffer.DrawMeshInstancedIndirect";
                default: return way.ToString();
            }
        }

        /// <summary>Every case on its own line.</summary>
        public List<string> Lines()
        {
            var lines = new List<string>();
            foreach (Case c in Cases)
                lines.Add(c.Group + ": " + Label(c.Way) + ": " + (c.Verdict ?? "not judged") + (string.IsNullOrEmpty(c.Note) ? "" : " (" + c.Note + ")"));
            return lines;
        }

        private int Run(Case c)
        {
            if (c.Commands)
                return RunCommands(c);

            switch (c.Way)
            {
                case Way.DrawMesh:
                    for (int i = 0; i < Count; i++)
                        Graphics.DrawMesh(_cube, _matrices[i], _plain, _layer, _camera, 0, null, ShadowCastingMode.Off, false);
                    break;
                case Way.Instanced:
                    c.Note = "enableInstancing=" + _instanced.enableInstancing;
                    Graphics.DrawMeshInstanced(_cube, 0, _instanced, _matrices, Count, null, ShadowCastingMode.Off, false, _layer, _camera);
                    break;
                case Way.InstancedBare:
                    c.Note = "enableInstancing=" + _instancedBare.enableInstancing;
                    Graphics.DrawMeshInstanced(_cube, 0, _instancedBare, _matrices, Count, null, ShadowCastingMode.Off, false, _layer, _camera);
                    break;
                case Way.Indirect:
                    Graphics.DrawMeshInstancedIndirect(_cube, 0, _indirect, _bounds, _args, 0, null, ShadowCastingMode.Off, false, _layer, _camera);
                    break;
                case Way.TreeIndirect:
                    Graphics.DrawMeshInstancedIndirect(_cube, 0, _tree, _bounds, _args, 0, null, ShadowCastingMode.Off, false, _layer, _camera);
                    break;
            }

            _camera.renderingPath = c.Path;
            _camera.Render();
            if (_camera.actualRenderingPath != c.Path)
                c.Note = (string.IsNullOrEmpty(c.Note) ? "" : c.Note + ", ") + "rendered as " + _camera.actualRenderingPath;
            return c.Way == Way.TreeIndirect ? CountPixels(true) : CountPixels(false);
        }

        private int RunCommands(Case c)
        {
            _commands.Clear();
            _commands.SetRenderTarget(_target);
            _commands.ClearRenderTarget(true, true, Color.clear);
            _commands.SetViewProjectionMatrices(_camera.worldToCameraMatrix, _camera.projectionMatrix);

            switch (c.Way)
            {
                case Way.CbDrawMesh:
                    for (int i = 0; i < Count; i++)
                        _commands.DrawMesh(_cube, _matrices[i], _cbPlain, 0, 0);
                    break;
                case Way.CbInstanced:
                    c.Note = "enableInstancing=" + _cbInstanced.enableInstancing;
                    _commands.DrawMeshInstanced(_cube, 0, _cbInstanced, 0, _matrices, Count);
                    break;
                case Way.CbIndirect:
                    _commands.DrawMeshInstancedIndirect(_cube, 0, _cbIndirect, 0, _args);
                    break;
            }

            Graphics.ExecuteCommandBuffer(_commands);
            return CountPixels(false);
        }

        /// <summary>
        /// The magenta pixels in the picture (the shading keeps red and blue at 55% or more, green at
        /// 0); with <paramref name="anyDrawn"/>, every pixel drawn at all (the tree shader is lit by the
        /// light buffer and the ambient, which may be dark, but it writes alpha 1 over the clear 0).
        /// </summary>
        private int CountPixels(bool anyDrawn)
        {
            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = _target;
            _readback.ReadPixels(new Rect(0, 0, TextureSize, TextureSize), 0, 0, false);
            RenderTexture.active = previous;

            Color32[] pixels = _readback.GetPixels32();
            int n = 0;
            for (int i = 0; i < pixels.Length; i++)
            {
                Color32 p = pixels[i];
                if (anyDrawn ? (p.a > 128 || p.r > 20 || p.g > 20 || p.b > 20) : (p.r > 90 && p.b > 90 && p.g < 60))
                    n++;
            }

            return n;
        }

        private void Judge()
        {
            foreach (Case c in Cases)
            {
                if (c.Error != null)
                {
                    c.Verdict = "THREW " + c.Error;
                    continue;
                }

                if (c.Way == Way.Nothing || c.Way == Way.NothingAfter)
                {
                    c.Works = c.Pixels == 0;
                    c.Verdict = c.Pixels == 0
                        ? "empty, as it should be"
                        : "NOT EMPTY (" + c.Pixels + " px): something else is on the test layer, or draws outlive a render -- this group's counts are suspect";
                    continue;
                }

                if (c.Way == Way.DrawMesh || c.Way == Way.CbDrawMesh)
                {
                    c.Works = c.Pixels > 0;
                    c.Verdict = c.Pixels > 0 ? "draws, " + c.Pixels + " px" : "THE CONTROL DREW NOTHING: this group cannot tell";
                    continue;
                }

                Case control = Find(c.Commands ? Way.CbDrawMesh : Way.DrawMesh, c.Group);
                int reference = control != null && control.Error == null ? control.Pixels : 0;
                if (reference <= 0)
                {
                    c.Verdict = (c.Pixels > 0 ? c.Pixels + " px" : "0 px") + ", no control to judge by";
                    continue;
                }

                float share = (float)c.Pixels / reference;
                string percent = Mathf.RoundToInt(share * 100f) + "% of the control";
                if (c.Pixels == 0)
                {
                    c.Verdict = "DRAWS NOTHING";
                }
                else if (share >= WorksShare)
                {
                    c.Works = true;
                    c.Verdict = "WORKS (" + percent + ")";
                }
                else
                {
                    c.Verdict = "PARTLY (" + percent + "): copies missing, or stacked in one place";
                }
            }

            if (_log != null)
            {
                foreach (string line in Lines())
                    _log(line);
            }
        }

        private static string Supported(Shader shader)
        {
            return shader == null ? "MISSING" : shader.isSupported.ToString();
        }

        private static Material Make(Shader shader, bool instancing, bool anyDepth)
        {
            var m = new Material(shader);
            m.name = "RealLight instancing check" + (instancing ? " (instanced)" : "") + (anyDepth ? " (command buffer)" : "");
            m.color = Color.magenta;
            m.enableInstancing = instancing;
            if (anyDepth)
            {
                // A CommandBuffer run on its own: whatever its projection does to depth or winding,
                // the copies still land in the picture.
                m.SetFloat("_ZTest", (float)CompareFunction.Always);
                m.SetFloat("_Cull", (float)CullMode.Off);
            }

            return m;
        }

        /// <summary>
        /// A 1 m cube, 4 vertices a face with the face's normal, wound clockwise seen from outside
        /// (Unity's front); with uv, tangents and white colours too, every stream the tree shader reads.
        /// </summary>
        private static Mesh MakeCube()
        {
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var tangents = new List<Vector4>();
            var uvs = new List<Vector2>();
            var colours = new List<Color>();
            var triangles = new List<int>();
            Vector3[] faces = { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };
            foreach (Vector3 n in faces)
            {
                Vector3 across = Mathf.Abs(n.y) > 0.5f ? Vector3.right : Vector3.up;
                Vector3 u = Vector3.Cross(n, across);
                Vector3 w = Vector3.Cross(n, u);
                int b = vertices.Count;
                vertices.Add((n - u - w) * 0.5f);
                vertices.Add((n + u - w) * 0.5f);
                vertices.Add((n + u + w) * 0.5f);
                vertices.Add((n - u + w) * 0.5f);
                for (int k = 0; k < 4; k++)
                {
                    normals.Add(n);
                    tangents.Add(new Vector4(u.x, u.y, u.z, 1f));
                    colours.Add(Color.white);
                }

                uvs.Add(new Vector2(0f, 0f));
                uvs.Add(new Vector2(1f, 0f));
                uvs.Add(new Vector2(1f, 1f));
                uvs.Add(new Vector2(0f, 1f));
                triangles.Add(b);
                triangles.Add(b + 1);
                triangles.Add(b + 2);
                triangles.Add(b);
                triangles.Add(b + 2);
                triangles.Add(b + 3);
            }

            var mesh = new Mesh();
            mesh.name = "RealLight instancing check cube";
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetTangents(tangents);
            mesh.SetUVs(0, uvs);
            mesh.SetColors(colours);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        public void Dispose()
        {
            if (_camera != null)
                _camera.targetTexture = null;
            Kill(_cameraObject);
            _cameraObject = null;
            _camera = null;

            if (_target != null)
                _target.Release();
            Kill(_target);
            _target = null;
            Kill(_readback);
            _readback = null;

            Kill(_plain);
            Kill(_instanced);
            Kill(_instancedBare);
            Kill(_indirect);
            Kill(_cbPlain);
            Kill(_cbInstanced);
            Kill(_cbIndirect);
            Kill(_tree);
            Kill(_treeXyca);
            _plain = _instanced = _instancedBare = _indirect = _cbPlain = _cbInstanced = _cbIndirect = _tree = null;
            _treeXyca = null;
            if (_trees != null)
                _trees.Release();
            _trees = null;
            Kill(_cube);
            _cube = null;

            if (_positions != null)
                _positions.Release();
            _positions = null;
            if (_args != null)
                _args.Release();
            _args = null;
            if (_commands != null)
                _commands.Release();
            _commands = null;
        }

        private static void Kill(UnityEngine.Object o)
        {
            if (o == null)
                return;
            if (Application.isPlaying)
                UnityEngine.Object.Destroy(o);
            else
                UnityEngine.Object.DestroyImmediate(o);
        }
    }
}
