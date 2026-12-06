using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace RealLight.Performance
{
    /// <summary>
    /// Does TreeInstance.shader draw each kind of tree exactly as the game's shader does? One tree of
    /// each kind TreeInstancer has drawn, alone in a picture of its own (a test camera on an unnamed
    /// layer, the game's legacy deferred path, side view, orthographic), drawn the game's way
    /// (Graphics.DrawMesh with the kind's own material and a block as the game fills it) and ours (one
    /// instance, DrawMeshInstancedIndirect), wind and ruin off in both so the two must match. The
    /// pixels covered in one picture and not the other are counted; kinds that differ are logged
    /// ("trees compare: ..."). Runs by itself a few seconds after tree instancing is switched on
    /// (2026-10-31, the author: "some trees look slightly different ... as if they lost a few branches,
    /// specifically the Pine trees"). One kind a frame; main thread.
    /// </summary>
    public sealed class TreeCompare : IDisposable
    {
        private const int Size = 256;
        private const int MaxKinds = 80;

        /// <summary>Kinds whose pictures differ by more than this share of the game's covered pixels are named.</summary>
        private const float Tolerance = 0.01f;

        private sealed class Result
        {
            public string Name;
            public int Game, Ours, Differ;
            public int Vertices, SubMeshes;
            public string Error;
        }

        private readonly List<TreeInfo> _kinds;
        private readonly List<Result> _results = new List<Result>();
        private readonly Shader _shader;
        private int _next;

        private GameObject _cameraObject;
        private Camera _camera;
        private RenderTexture _target;
        private Texture2D _readback;
        private MaterialPropertyBlock _block;
        private ComputeBuffer _data, _args;
        private readonly TreeInstanceData[] _one = new TreeInstanceData[1];
        private readonly uint[] _argsData = new uint[5];
        private int _layer = 31;

        public bool Done
        {
            get { return _next >= _kinds.Count; }
        }

        public TreeCompare(Shader shader, List<TreeInfo> kinds)
        {
            _shader = shader;
            _kinds = kinds.Count > MaxKinds ? kinds.GetRange(0, MaxKinds) : kinds;

            for (int i = 31; i >= 8; i--)
            {
                if (string.IsNullOrEmpty(LayerMask.LayerToName(i)))
                {
                    _layer = i;
                    break;
                }
            }

            _target = new RenderTexture(Size, Size, 24, RenderTextureFormat.ARGB32);
            _target.name = "RealLight tree compare";
            _target.Create();
            _readback = new Texture2D(Size, Size, TextureFormat.RGBA32, false);

            _cameraObject = new GameObject("RealLight tree compare");
            _camera = _cameraObject.AddComponent<Camera>();
            _camera.enabled = false;
            _camera.orthographic = true;
            _camera.aspect = 1f;
            _camera.clearFlags = CameraClearFlags.SolidColor;
            _camera.backgroundColor = Color.magenta;
            _camera.cullingMask = 1 << _layer;
            _camera.useOcclusionCulling = false;
            _camera.allowHDR = false;
            _camera.allowMSAA = false;
            _camera.renderingPath = RenderingPath.DeferredLighting;
            _camera.targetTexture = _target;

            _block = new MaterialPropertyBlock();
            _data = new ComputeBuffer(1, 48);
            _args = new ComputeBuffer(1, 5 * sizeof(uint), ComputeBufferType.IndirectArguments);
        }

        /// <summary>Compares the next kind. False once all are done (the summary is then logged).</summary>
        public bool Step()
        {
            if (_next >= _kinds.Count)
                return false;

            TreeInfo info = _kinds[_next++];
            var r = new Result { Name = info != null ? info.name : "?" };
            try
            {
                Compare(info, r);
            }
            catch (Exception e)
            {
                r.Error = e.GetType().Name + ": " + e.Message;
            }

            _results.Add(r);
            if (_next >= _kinds.Count)
                Summarise();
            return _next < _kinds.Count;
        }

        private void Compare(TreeInfo info, Result r)
        {
            StutterProbe.Note(StutterProbe.Ev.TreeCompare);
            Mesh mesh = info.m_mesh;
            Material material = info.m_material;
            if (mesh == null || material == null)
                throw new InvalidOperationException("no mesh or material");
            r.Vertices = mesh.vertexCount;
            r.SubMeshes = mesh.subMeshCount;

            // Side view of the tree standing at the origin, framed by its mesh's bounds.
            Bounds b = mesh.bounds;
            float half = Mathf.Max(b.extents.x, b.extents.y, b.extents.z) * 1.1f + 0.01f;
            _camera.orthographicSize = half;
            _camera.nearClipPlane = 0.1f;
            _camera.farClipPlane = half * 4f + 10f;
            _camera.transform.position = new Vector3(b.center.x, b.center.y, b.center.z - half * 2f - 5f);
            _camera.transform.rotation = Quaternion.identity;

            // The game's way: its call as TreeInstance.RenderInstance makes it, wind 0, ruin off.
            Color colour = info.m_defaultColor;
            colour.a = 0f;
            _block.Clear();
            _block.SetColor("_Color", colour);
            _block.SetVector("_ObjectIndex", RenderManager.DefaultColorLocation);
            _block.SetFloat("_DisableRuined", 1f);
            Graphics.DrawMesh(mesh, Matrix4x4.identity, material, _layer, _camera, 0, _block, ShadowCastingMode.Off, false);
            _camera.Render();
            bool[] game = Covered(out r.Game);

            // Ours: one instance at the origin, the same colour (linear, as the block keeps it), no turn.
            var ours = new Material(_shader);
            try
            {
                ours.CopyPropertiesFromMaterial(material);
                ours.renderQueue = material.renderQueue;
                Color linear = info.m_defaultColor.linear;
                _one[0].Location = new Vector4(0f, 0f, 0f, 1f);
                _one[0].Colour = new Vector4(linear.r, linear.g, linear.b, 0f);
                _one[0].Data = new Vector4(1f, 0f, 1f, 0f);
                _data.SetData(_one);
                ours.SetBuffer("_RLPTrees", _data);
                _argsData[0] = mesh.GetIndexCount(0);
                _argsData[1] = 1;
                _argsData[2] = mesh.GetIndexStart(0);
                _argsData[3] = 0;
                _argsData[4] = 0;
                _args.SetData(_argsData);
                Graphics.DrawMeshInstancedIndirect(mesh, 0, ours, new Bounds(b.center, b.size + Vector3.one), _args, 0, null, ShadowCastingMode.Off, false, _layer, _camera);
                _camera.Render();
            }
            finally
            {
                UnityEngine.Object.Destroy(ours);
            }

            bool[] mine = Covered(out r.Ours);
            for (int i = 0; i < game.Length; i++)
            {
                if (game[i] != mine[i])
                    r.Differ++;
            }
        }

        /// <summary>The pixels anything was drawn on (not the magenta background).</summary>
        private bool[] Covered(out int count)
        {
            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = _target;
            _readback.ReadPixels(new Rect(0, 0, Size, Size), 0, 0, false);
            RenderTexture.active = previous;

            Color32[] pixels = _readback.GetPixels32();
            var covered = new bool[pixels.Length];
            count = 0;
            for (int i = 0; i < pixels.Length; i++)
            {
                Color32 p = pixels[i];
                covered[i] = !(p.r > 245 && p.g < 10 && p.b > 245);
                if (covered[i])
                    count++;
            }

            return covered;
        }

        private void Summarise()
        {
            int same = 0, differ = 0, failed = 0;
            var lines = new List<string>();
            foreach (Result r in _results)
            {
                if (r.Error != null)
                {
                    failed++;
                    lines.Add(r.Name + ": " + r.Error);
                    continue;
                }

                float share = r.Game > 0 ? (float)r.Differ / r.Game : (r.Ours > 0 ? 1f : 0f);
                if (share <= Tolerance)
                {
                    same++;
                    continue;
                }

                differ++;
                lines.Add(r.Name + ": the game's covers " + r.Game + " px, ours " + r.Ours + ", " + r.Differ + " px differ (" +
                          Mathf.RoundToInt(share * 100f) + "%), " + r.Vertices + " vertices, " + r.SubMeshes + " submesh(es)");
            }

            Log.Msg("trees compare: " + _results.Count + " kinds drawn alone the game's way and ours (wind and ruin off): " + same + " the same (within " +
                    Mathf.RoundToInt(Tolerance * 100f) + "%), " + differ + " differ, " + failed + " failed");
            foreach (string line in lines)
                Log.Msg("trees compare: " + line);
        }

        public void Dispose()
        {
            if (_camera != null)
                _camera.targetTexture = null;
            if (_cameraObject != null)
                UnityEngine.Object.Destroy(_cameraObject);
            _cameraObject = null;
            _camera = null;
            if (_target != null)
            {
                _target.Release();
                UnityEngine.Object.Destroy(_target);
            }

            _target = null;
            if (_readback != null)
                UnityEngine.Object.Destroy(_readback);
            _readback = null;
            if (_data != null)
                _data.Release();
            _data = null;
            if (_args != null)
                _args.Release();
            _args = null;
        }
    }
}
