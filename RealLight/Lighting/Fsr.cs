using System;
using UnityEngine;

namespace RealLight.Lighting
{
    /// <summary>
    /// AMD FidelityFX Super Resolution 3.1's upscaler (the temporal one, no frame generation) on the game's Unity 5.6, D3D11:
    /// the passes of UnityProject/Assets/Fsr in AMD's order. After Nico de Poel's FSR3Unity (MIT), whose context, constants
    /// and resource list this follows; rewritten because 5.6 has no constant buffers, shader keywords or single mips for
    /// compute shaders: constants go one by one by name, each option is a shader file, each mip a texture.
    ///
    /// One picture in (the render's size), one out (the display's). At equal sizes it is AMD's "Native AA".
    /// Off Direct3D 11 (<see cref="Portable"/>: OpenGL on Linux, Metal on a Mac) the same passes without what Metal lacks: see
    /// Assets/Fsr/ffx_fsr_unity_common.cginc.
    /// Its sharpening (RCAS) and its exposure are left out: the frame comes after the picture curve and the mod has CAS.
    /// </summary>
    public sealed class Fsr
    {
        /// <summary>What one frame needs. Depth: raw, reversed; Motion: uv now less uv before (FsrInputs.shader draws both).</summary>
        public struct Frame
        {
            public Texture Color, Depth, Motion;
            public RenderTexture Output;

            /// <summary>0..1 a pixel: Reactive throws the history away there, Composition narrows what is kept. Null: none.</summary>
            public Texture Reactive, Composition;

            /// <summary>Where the picture moved by the jitter, in pixels of the render (the opposite of the projection's offset).</summary>
            public Vector2 Jitter;

            public float Near, Far, FieldOfView, Seconds;
            public bool Reset;
        }

        /// <summary>The passes are the ones without texture atomics, nor a texture read where it is written (2026-12-22).</summary>
        public static bool Portable = SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Direct3D11;

        /// <summary>How much a new frame weighs against the history, times AMD's own: less is steadier, more drops trails sooner.</summary>
        public float NewFrame = 1f;

        /// <summary>The history's weight left where the picture moves: 0.15 AMD's (clear), 1 as much as when still (steady, softer).</summary>
        public float MotionFloor = 0.15f;

        /// <summary>0..1: AMD's composition mask, the same everywhere: the history held nearer to the new frame (0 = AMD's without a mask).</summary>
        public float Narrow;

        /// <summary>The panel's strength, 0..1, as <see cref="NewFrame"/>: 4 (short history) .. 1 at the middle, AMD's .. a quarter.</summary>
        public static float NewFrameAt(double strength)
        {
            return (float)Math.Pow(4.0, 1.0 - 2.0 * Math.Max(0.0, Math.Min(1.0, strength)));
        }

        /// <summary>The panel's clarity in motion, 0..1, as <see cref="MotionFloor"/>: 1 (steady) .. 0.15 at the middle, AMD's .. 0.04.</summary>
        public static float MotionFloorAt(double clarity)
        {
            double x = 2.0 * Math.Max(0.0, Math.Min(1.0, clarity));
            return (float)(x <= 1.0 ? Math.Pow(0.15, x) : 0.15 * Math.Pow(0.04 / 0.15, x - 1.0));
        }

        private readonly ComputeShader _inputs, _lumaPyramid, _changePyramid, _change, _reactivity, _instability, _accumulate, _clearDepth, _average;
        private readonly ComputeShader[] _all;

        // The constants, kept: an array a call would be garbage every frame.
        private readonly int[] _render = new int[2], _renderBefore = new int[2], _display = new int[2], _zero = new int[2];
        private readonly float[] _toView = new float[4], _jitter = new float[2], _jitterBefore = new float[2], _down = new float[2],
                                 _motionScale = { -1f, -1f }, _none2 = new float[2];
        private float _tan, _length, _seconds;

        private readonly RenderTexture[] _accumulation = new RenderTexture[2], _luma = new RenderTexture[2],
                                         _upscaled = new RenderTexture[2], _lumaHistory = new RenderTexture[2];
        private RenderTexture _info, _infoBefore, _atomic, _velocity, _depth, _previousDepth, _intermediate, _shadingChange, _locks,
                              _farthest, _masks, _mip0, _mip1, _mip2, _mip5, _unbind;
        private ComputeBuffer _previousDepths; // in _previousDepth's place where Portable
        private Texture2D _none, _narrow;
        private float _narrowed;
        private int _w, _h, _outW, _outH, _index, _frame, _lastW, _lastH;
        private Vector2 _lastJitter;
        private bool _fresh = true;

        /// <summary>Every format its passes write: the graphics card must have them all.</summary>
        public static readonly RenderTextureFormat[] Formats =
        {
            RenderTextureFormat.R8, RenderTextureFormat.RHalf, RenderTextureFormat.RGHalf, RenderTextureFormat.ARGBHalf, RenderTextureFormat.ARGBFloat,
            RenderTextureFormat.RFloat, RenderTextureFormat.ARGB32,
        };

        /// <summary>One more where the passes count and compare in textures: not where <see cref="Portable"/>.</summary>
        public const RenderTextureFormat Atomics = RenderTextureFormat.RInt;

        /// <param name="load">A compute shader by its file's name.</param>
        /// <param name="hdr">The frame holds values over 1 (AMD's HDR_COLOR_INPUT: blended through a tonemapper and back).</param>
        public Fsr(Func<string, ComputeShader> load, bool hdr)
        {
            _inputs = load("FsrPrepareInputs");
            _lumaPyramid = load("FsrLumaPyramid");
            _changePyramid = load("FsrShadingChangePyramid");
            _change = load("FsrShadingChange");
            _reactivity = load("FsrPrepareReactivity");
            _instability = load("FsrLumaInstability");
            _accumulate = load(hdr ? "FsrAccumulateHdr" : "FsrAccumulate");
            _all = new[] { _inputs, _lumaPyramid, _changePyramid, _change, _reactivity, _instability, _accumulate };
            if (!Portable)
                return;
            _clearDepth = load("FsrClearDepth");
            _average = load("FsrLumaAverage");
            _all = new[] { _inputs, _lumaPyramid, _changePyramid, _change, _reactivity, _instability, _accumulate, _clearDepth, _average };
        }

        /// <summary>The jitter's length for a render this wide shown that wide: 8 at equal sizes, 18 at 1.5x, 32 at 2x.</summary>
        public static int JitterLength(int renderWidth, int displayWidth)
        {
            float n = (float)displayWidth / renderWidth;
            return Mathf.Max(1, (int)(8f * n * n));
        }

        /// <summary>AMD's jitter: Halton 2,3 from its second point, centred, in pixels of the render.</summary>
        public static Vector2 JitterAt(int index, int length)
        {
            int i = index % length + 1;
            return new Vector2(Halton(i, 2) - 0.5f, Halton(i, 3) - 0.5f);
        }

        public void Run(ref Frame f)
        {
            RenderTexture before = RenderTexture.active;
            Size(f.Color.width, f.Color.height, f.Output.width, f.Output.height);
            bool reset = f.Reset || _fresh;
            int now = _index, last = _index ^ 1;
            if (reset)
            {
                Clear(_accumulation[0], Color.clear);
                Clear(_accumulation[1], Color.clear);
                Clear(_luma[0], Color.clear);
                Clear(_luma[1], Color.clear);
                Clear(_locks, Color.clear);
                if (Portable)
                    Clear(_infoBefore, new Color(0f, 1f, 0f, 0f));
                else
                    Clear(_atomic, Color.clear);
                Clear(_info, new Color(0f, 1f, 0f, 0f));
                _frame = 0;
                _lastW = _w;
                _lastH = _h;
                _lastJitter = f.Jitter;
                _fresh = false;
            }

            // The nearest depth each pixel had the frame before is gathered by InterlockedMax: from 0, the far plane (reversed depth).
            if (!Portable)
                Clear(_previousDepth, Color.clear);

            // D3D11 gives a pass nothing where its texture is still a render target (silently): the frame, its motion vectors
            // or the depth just drawn. So something no pass reads or writes is bound in their place, until the end.
            Graphics.SetRenderTarget(_unbind);

            if (_narrowed != Narrow)
            {
                _narrowed = Narrow;
                _narrow.SetPixel(0, 0, new Color(Narrow, Narrow, Narrow, Narrow));
                _narrow.Apply();
            }

            Constants(ref f);
            for (int i = 0; i < _all.Length; i++)
                Give(_all[i]);

            int x = Groups(_w, 8), y = Groups(_h, 8), gx = Groups(_w, 64), gy = Groups(_h, 64);

            if (Portable)
            {
                _clearDepth.SetBuffer(0, "rw_previous_depth", _previousDepths);
                _clearDepth.Dispatch(0, x, y, 1);
            }

            _inputs.SetTexture(0, "r_input_color_jittered", f.Color);
            _inputs.SetTexture(0, "r_input_depth", f.Depth);
            _inputs.SetTexture(0, "r_input_motion_vectors", f.Motion);
            _inputs.SetTexture(0, "rw_dilated_motion_vectors", _velocity);
            _inputs.SetTexture(0, "rw_dilated_depth", _depth);
            if (Portable)
                _inputs.SetBuffer(0, "rw_previous_depth", _previousDepths);
            else
                _inputs.SetTexture(0, "rw_reconstructed_previous_nearest_depth", _previousDepth);
            _inputs.SetTexture(0, "rw_farthest_depth", _intermediate);
            _inputs.SetTexture(0, "rw_current_luma", _luma[now]);
            _inputs.Dispatch(0, x, y, 1);

            int levels = Mathf.Min(Mathf.FloorToInt(Mathf.Log(Mathf.Max(_w, _h), 2f)), 12);
            Downsampler(_lumaPyramid, levels, gx * gy);
            _lumaPyramid.SetTexture(0, "r_current_luma", _luma[now]);
            _lumaPyramid.SetTexture(0, "r_farthest_depth", _intermediate);
            if (!Portable)
            {
                _lumaPyramid.SetTexture(0, "rw_spd_global_atomic", _atomic);
                _lumaPyramid.SetTexture(0, "rw_frame_info", _info);
            }

            _lumaPyramid.SetTexture(0, "rw_spd_mip5", _mip5);
            _lumaPyramid.SetTexture(0, "rw_farthest_depth_mip1", _farthest);
            _lumaPyramid.Dispatch(0, gx, gy, 1);

            if (Portable)
            {
                RenderTexture written = _infoBefore;
                _infoBefore = _info;
                _info = written;
                Downsampler(_average, levels, 1);
                _average.SetTexture(0, "r_spd_mip5", _mip5);
                _average.SetTexture(0, "r_frame_info_before", _infoBefore);
                _average.SetTexture(0, "rw_frame_info", _info);
                _average.Dispatch(0, 1, 1, 1);
            }

            // Only the levels 0..2 are ever read: three, so the pass never needs the one it would read back.
            Downsampler(_changePyramid, 3, gx * gy);
            _changePyramid.SetTexture(0, "r_current_luma", _luma[now]);
            _changePyramid.SetTexture(0, "r_previous_luma", _luma[last]);
            _changePyramid.SetTexture(0, "r_dilated_motion_vectors", _velocity);
            _changePyramid.SetTexture(0, "r_input_exposure", _none);
            if (!Portable)
                _changePyramid.SetTexture(0, "rw_spd_global_atomic", _atomic);
            _changePyramid.SetTexture(0, "rw_spd_mip0", _mip0);
            _changePyramid.SetTexture(0, "rw_spd_mip1", _mip1);
            _changePyramid.SetTexture(0, "rw_spd_mip2", _mip2);
            _changePyramid.Dispatch(0, gx, gy, 1);

            _change.SetTexture(0, "r_spd_mip0", _mip0);
            _change.SetTexture(0, "r_spd_mip1", _mip1);
            _change.SetTexture(0, "r_spd_mip2", _mip2);
            _change.SetTexture(0, "rw_shading_change", _shadingChange);
            _change.Dispatch(0, Groups(_w / 2, 8), Groups(_h / 2, 8), 1);

            if (Portable)
                _reactivity.SetBuffer(0, "r_previous_depth", _previousDepths);
            else
                _reactivity.SetTexture(0, "r_reconstructed_previous_nearest_depth", _previousDepth);
            _reactivity.SetTexture(0, "r_dilated_motion_vectors", _velocity);
            _reactivity.SetTexture(0, "r_dilated_depth", _depth);
            _reactivity.SetTexture(0, "r_reactive_mask", f.Reactive != null ? f.Reactive : _none);
            _reactivity.SetTexture(0, "r_transparency_and_composition_mask", f.Composition != null ? f.Composition : Narrow > 0f ? _narrow : _none);
            _reactivity.SetTexture(0, "r_accumulation", _accumulation[last]);
            _reactivity.SetTexture(0, "r_shading_change", _shadingChange);
            _reactivity.SetTexture(0, "r_current_luma", _luma[now]);
            _reactivity.SetTexture(0, "r_input_exposure", _none);
            _reactivity.SetTexture(0, "rw_accumulation", _accumulation[now]);
            _reactivity.SetTexture(0, "rw_dilated_reactive_masks", _masks);
            _reactivity.SetTexture(0, "rw_new_locks", _locks);
            _reactivity.Dispatch(0, x, y, 1);

            _instability.SetTexture(0, "r_input_exposure", _none);
            _instability.SetTexture(0, "r_dilated_reactive_masks", _masks);
            _instability.SetTexture(0, "r_dilated_motion_vectors", _velocity);
            _instability.SetTexture(0, "r_frame_info", _info);
            _instability.SetTexture(0, "r_luma_history", _lumaHistory[last]);
            _instability.SetTexture(0, "r_farthest_depth_mip1", _farthest);
            _instability.SetTexture(0, "r_current_luma", _luma[now]);
            _instability.SetTexture(0, "rw_luma_history", _lumaHistory[now]);
            _instability.SetTexture(0, "rw_luma_instability", _intermediate);
            _instability.Dispatch(0, x, y, 1);

            _accumulate.SetTexture(0, "r_input_exposure", _none);
            _accumulate.SetTexture(0, "r_dilated_reactive_masks", _masks);
            _accumulate.SetTexture(0, "r_dilated_motion_vectors", _velocity);
            _accumulate.SetTexture(0, "r_internal_upscaled_color", _upscaled[last]);
            _accumulate.SetTexture(0, "r_lanczos_lut", _none); // declared by the pass, never read (the weights are worked out)
            _accumulate.SetTexture(0, "r_farthest_depth_mip1", _farthest);
            _accumulate.SetTexture(0, "r_current_luma", _luma[now]);
            _accumulate.SetTexture(0, "r_luma_instability", _intermediate);
            _accumulate.SetTexture(0, "r_input_color_jittered", f.Color);
            _accumulate.SetTexture(0, "rw_internal_upscaled_color", _upscaled[now]);
            _accumulate.SetTexture(0, "rw_upscaled_output", f.Output);
            _accumulate.SetTexture(0, Portable ? "r_new_locks" : "rw_new_locks", _locks);
            _accumulate.Dispatch(0, Groups(_outW, 8), Groups(_outH, 8), 1);
            if (Portable)
                Clear(_locks, Color.clear); // elsewhere the pass does it, each pixel once it is read

            RenderTexture.active = before;
            _index = last;
            _frame++;
            _lastW = _w;
            _lastH = _h;
            _lastJitter = f.Jitter;
        }

        /// <summary>The nearest depth round each pixel, as the passes read it (the tests check that the camera's arrived).</summary>
        public RenderTexture Depth { get { return _depth; } }

        /// <summary>What the passes hand each other, for the tests: a pass that gives nothing says nothing.</summary>
        public RenderTexture[] Inner
        {
            get { return new[] { _mip0, _mip1, _mip2, _shadingChange, _mip5, _farthest, _info, _intermediate, _masks, _accumulation[_index ^ 1], _luma[_index ^ 1] }; }
        }

        public void Release()
        {
            for (int i = 0; i < 2; i++)
            {
                Drop(ref _accumulation[i]);
                Drop(ref _luma[i]);
                Drop(ref _upscaled[i]);
                Drop(ref _lumaHistory[i]);
            }

            Drop(ref _info);
            Drop(ref _infoBefore);
            Drop(ref _atomic);
            Drop(ref _velocity);
            Drop(ref _depth);
            Drop(ref _previousDepth);
            if (_previousDepths != null)
                _previousDepths.Release();
            _previousDepths = null;
            Drop(ref _intermediate);
            Drop(ref _shadingChange);
            Drop(ref _locks);
            Drop(ref _farthest);
            Drop(ref _masks);
            Drop(ref _mip0);
            Drop(ref _mip1);
            Drop(ref _mip2);
            Drop(ref _mip5);
            Drop(ref _unbind);
            if (_none != null)
                UnityEngine.Object.DestroyImmediate(_none);
            _none = null;
            if (_narrow != null)
                UnityEngine.Object.DestroyImmediate(_narrow);
            _narrow = null;
            _w = 0;
            _fresh = true;
        }

        private void Constants(ref Frame f)
        {
            float tan = Mathf.Tan(0.5f * f.FieldOfView * Mathf.Deg2Rad), aspect = (float)_w / _h;
            float spread = 1f / (f.Far - f.Near);
            _render[0] = _w;
            _render[1] = _h;
            _renderBefore[0] = _lastW;
            _renderBefore[1] = _lastH;
            _display[0] = _outW;
            _display[1] = _outH;
            _toView[0] = -f.Near * spread; // reversed depth
            _toView[1] = f.Near * f.Far * spread;
            _toView[2] = aspect * tan;
            _toView[3] = tan;
            _jitter[0] = f.Jitter.x;
            _jitter[1] = f.Jitter.y;
            _jitterBefore[0] = _lastJitter.x;
            _jitterBefore[1] = _lastJitter.y;
            _down[0] = (float)_w / _outW;
            _down[1] = (float)_h / _outH;
            _tan = aspect * tan;
            _length = JitterLength(_w, _outW);
            _seconds = Mathf.Clamp01(f.Seconds);
        }

        private void Give(ComputeShader s)
        {
            s.SetInts("iRenderSize", _render);
            s.SetInts("iPreviousFrameRenderSize", _renderBefore);
            s.SetInts("iUpscaleSize", _display);
            s.SetInts("iPreviousFrameUpscaleSize", _display);
            s.SetInts("iMaxRenderSize", _render);
            s.SetInts("iMaxUpscaleSize", _display);
            s.SetFloats("fDeviceToViewDepth", _toView);
            s.SetFloats("fJitter", _jitter);
            s.SetFloats("fPreviousFrameJitter", _jitterBefore);
            s.SetFloats("fMotionVectorScale", _motionScale); // Unity's vectors: the uv now less the uv before; FSR adds them
            s.SetFloats("fDownscaleFactor", _down);
            s.SetFloats("fMotionVectorJitterCancellation", _none2);
            s.SetFloat("fTanHalfFOV", _tan);
            s.SetFloat("fJitterSequenceLength", _length);
            s.SetFloat("fDeltaTime", _seconds);
            s.SetFloat("fDeltaPreExposure", 1f);
            s.SetFloat("fViewSpaceToMetersFactor", 1f);
            s.SetFloat("fFrameIndex", _frame);
            s.SetFloat("fVelocityFactor", 1f);
            s.SetFloat("fNewFrameWeight", NewFrame);
            s.SetFloat("fMotionFloor", MotionFloor);
        }

        private void Downsampler(ComputeShader s, int mips, int groups)
        {
            s.SetInt("mips", mips);
            s.SetInt("numWorkGroups", groups);
            s.SetInts("workGroupOffset", _zero);
            s.SetInts("renderSize", _render);
        }

        /// <summary>Everything again when either size changes (Dynamic Resolution, Lumina, a window's resize).</summary>
        private void Size(int w, int h, int outW, int outH)
        {
            if (_w == w && _h == h && _outW == outW && _outH == outH && _info != null && _info.IsCreated())
                return;
            Release();
            _w = w;
            _h = h;
            _outW = outW;
            _outH = outH;
            int w2 = Mathf.Max(1, w / 2), h2 = Mathf.Max(1, h / 2);
            for (int i = 0; i < 2; i++)
            {
                _accumulation[i] = Make("accumulation", w, h, RenderTextureFormat.R8);
                _luma[i] = Make("luma", w, h, RenderTextureFormat.RHalf);
                _upscaled[i] = Make("upscaled", outW, outH, RenderTextureFormat.ARGBHalf);
                _lumaHistory[i] = Make("luma history", w, h, RenderTextureFormat.ARGBHalf);
            }

            _info = Make("frame info", 1, 1, RenderTextureFormat.ARGBFloat);
            if (Portable)
            {
                _infoBefore = Make("frame info before", 1, 1, RenderTextureFormat.ARGBFloat);
                _previousDepths = new ComputeBuffer(w * h, 4);
            }
            else
            {
                _atomic = Make("counter", 1, 1, Atomics);
                _previousDepth = Make("previous depth", w, h, Atomics);
            }

            _velocity = Make("motion", w, h, RenderTextureFormat.RGHalf);
            _depth = Make("depth", w, h, RenderTextureFormat.RFloat);
            _intermediate = Make("intermediate", w, h, RenderTextureFormat.RHalf);
            _shadingChange = Make("shading change", w2, h2, RenderTextureFormat.R8);
            _locks = Make("locks", outW, outH, RenderTextureFormat.R8);
            _farthest = Make("farthest depth", w2, h2, RenderTextureFormat.RHalf);
            _masks = Make("masks", w, h, RenderTextureFormat.ARGB32);
            _mip0 = Make("change 0", w2, h2, RenderTextureFormat.RGHalf);
            _mip1 = Make("change 1", Mathf.Max(1, w2 / 2), Mathf.Max(1, h2 / 2), RenderTextureFormat.RGHalf);
            _mip2 = Make("change 2", Mathf.Max(1, w2 / 4), Mathf.Max(1, h2 / 4), RenderTextureFormat.RGHalf);
            _mip5 = Make("luma 5", Mathf.Max(1, (w + 63) / 64), Mathf.Max(1, (h + 63) / 64), RenderTextureFormat.RGHalf);
            _unbind = Make("unbind", 1, 1, RenderTextureFormat.ARGBHalf);
            _none = One("none");
            _narrow = One("narrow");
            _narrowed = 0f;
            _fresh = true;
        }

        private static Texture2D One(string name)
        {
            var t = new Texture2D(1, 1, TextureFormat.RGBAFloat, false, true) { name = "RealLight FSR " + name, hideFlags = HideFlags.HideAndDontSave };
            t.SetPixel(0, 0, Color.clear);
            t.Apply();
            return t;
        }

        private static RenderTexture Make(string name, int w, int h, RenderTextureFormat format)
        {
            var t = new RenderTexture(w, h, 0, format, RenderTextureReadWrite.Linear)
            {
                name = "RealLight FSR " + name,
                enableRandomWrite = true,
                hideFlags = HideFlags.HideAndDontSave,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = format == RenderTextureFormat.RInt ? FilterMode.Point : FilterMode.Bilinear
            };
            // Not made (the graphics card's memory full, at a supersampled size): never a pass writing into nothing.
            if (!t.Create())
            {
                UnityEngine.Object.DestroyImmediate(t);
                throw new InvalidOperationException("its texture '" + name + "' (" + w + " x " + h + ") could not be made");
            }

            return t;
        }

        private static void Clear(RenderTexture t, Color to)
        {
            Graphics.SetRenderTarget(t);
            GL.Clear(false, true, to);
        }

        private static void Drop(ref RenderTexture t)
        {
            if (t != null)
            {
                t.Release();
                UnityEngine.Object.DestroyImmediate(t);
            }

            t = null;
        }

        private static int Groups(int size, int group)
        {
            return (size + group - 1) / group;
        }

        private static float Halton(int index, int radix)
        {
            float result = 0f, fraction = 1f / radix;
            while (index > 0)
            {
                result += index % radix * fraction;
                index /= radix;
                fraction /= radix;
            }

            return result;
        }
    }
}
