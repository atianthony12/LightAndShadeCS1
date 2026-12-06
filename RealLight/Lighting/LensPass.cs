using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace RealLight.Lighting
{
    /// <summary>The camera work's settings as the passes need them (plain numbers, read by LightController).</summary>
    public sealed class LensSetup
    {
        /// <summary>Exposure compensation in stops (0: none).</summary>
        public double Compensation;

        /// <summary>Eye adaptation: the picture's mean eased into the exposure; the aim (stops), the limit (+- stops), the speeds (per second) for a brighter and a darker picture.</summary>
        public bool Adapt;
        public double AimStops, LimitStops, SpeedBright, SpeedDark;

        /// <summary>The physical camera's depth of field: f-number, sensor height (mm), lens scale, the focus distance (m) or the centre's autofocus, the focus ease (s).</summary>
        public bool Dof, Autofocus;
        public double FNumber = 2.8, SensorMm = 24.0, LensScale = 1.0, FocusEase = 0.5;
        public int Blades;

        /// <summary>Motion blur: the shutter angle in degrees, and the cap in per cent of the picture's height.</summary>
        public bool Motion;
        public double ShutterDegrees = 180.0, MotionCapPercent = 2.0;

        /// <summary>Whether the exposure pass runs at all (a compensation or adaptation).</summary>
        public bool ExposureOn
        {
            get { return Math.Abs(Compensation) > 1e-9 || Adapt; }
        }

        /// <summary>The command buffer's shape: what passes it holds (a change rebuilds it, a value does not).</summary>
        public string Shape
        {
            get { return (ExposureOn ? "E" : "") + (Adapt ? "a" : "") + (Dof ? "D" : "") + (Autofocus ? "f" : "") + (Motion ? "M" : ""); }
        }

        /// <summary>Any pass at all: none means the buffer is taken off.</summary>
        public bool Any
        {
            get { return ExposureOn || Dof || Motion; }
        }
    }

    /// <summary>
    /// The camera's own passes before the image effects (RealLight/Lens, passes 0-10): the exposure, the
    /// depth of field, the motion blur. One command buffer at CameraEvent.BeforeImageEffects, before the
    /// glare's (kept last there by <see cref="GlarePass"/>): the picture as the game drew it, exposed, then
    /// blurred by the lens, then the camera's motion. Attached and taken off with the light's own states
    /// ("off means off"); nothing is drawn for a pass that is off.
    /// </summary>
    /// <remarks>
    /// The exposure's multiplier (<see cref="Globals"/>: _RLExposure) is read by Air too, so the haze and the
    /// picture take the same gain. The lens's values reach the shader as globals set each frame in
    /// <see cref="Frame"/> (a buffer records passes, not numbers). The state texels (the eye's exposure, the
    /// autofocus's distance) persist from frame to frame: the buffer writes them through a temporary.
    /// The published techniques are in Lens.shader's header.
    /// </remarks>
    public sealed class LensPass
    {
        /// <summary>The picture's height, the depth-of-field's cap: 3% of it, the largest circle drawn.</summary>
        public const float BlurCapShare = 0.03f;

        /// <summary>The middle grey the eye adapts the picture's geometric mean to (18%, the usual key).</summary>
        public const double KeyLuminance = 0.18;

        private static readonly int IdTexel = Shader.PropertyToID("_RLLensTexel");
        private static readonly int IdAdapt = Shader.PropertyToID("_RLAdapt");
        private static readonly int IdFocusEase = Shader.PropertyToID("_RLFocusEase");
        private static readonly int IdExposure = Shader.PropertyToID("_RLExposure");
        private static readonly int IdExposureState = Shader.PropertyToID("_RLExposureState");
        private static readonly int IdFocusState = Shader.PropertyToID("_RLFocusState");
        private static readonly int IdDof = Shader.PropertyToID("_RLDof");
        private static readonly int IdDofFocus = Shader.PropertyToID("_RLDofFocus");
        private static readonly int IdDofShape = Shader.PropertyToID("_RLDofShape");
        private static readonly int IdMotion = Shader.PropertyToID("_RLMotion");
        private static readonly int IdCoc = Shader.PropertyToID("_RLCoc");
        private static readonly int IdBlur = Shader.PropertyToID("_RLBlur");

        private static readonly int IdLogTarget = Shader.PropertyToID("_RLLogTarget");
        private static readonly int IdFocusTarget = Shader.PropertyToID("_RLFocusTarget");
        private static readonly int IdFocusCopy = Shader.PropertyToID("_RLFocusCopy");
        private static readonly int IdLensCopy = Shader.PropertyToID("_RLLensCopy");
        private static readonly int IdMotionCopy = Shader.PropertyToID("_RLMotionCopy");
        private static readonly int IdBlurTemp = Shader.PropertyToID("_RLBlurTemp");
        private static readonly int IdCocTemp = Shader.PropertyToID("_RLCocTemp");

        private const CameraEvent At = CameraEvent.BeforeImageEffects;

        private readonly Material _material;
        private readonly CommandBuffer _buffer;
        private readonly RenderTexture _exposureState;
        private readonly RenderTexture _focusState;

        private Camera _camera;
        private string _shape = "";
        private int _width, _height;
        private bool _depthAdded;
        private bool _loggedOn;
        private double _focusNow = double.NaN;
        private LensSetup _last;
        private string _lastLine = "";

        private LensPass(Shader shader)
        {
            _material = new Material(shader) { name = "RealLightLens", hideFlags = HideFlags.HideAndDontSave };
            _buffer = new CommandBuffer { name = "RealLight camera passes" };
            _exposureState = Texel("RealLight exposure state");
            _focusState = Texel("RealLight focus state");
            _preCull = PreCull;
            Camera.onPreCull += _preCull;
        }

        private readonly Camera.CameraCallback _preCull;

        /// <summary>
        /// As the camera begins a render: the buffer made again, in place, when the render's size is not the one it was
        /// made for, and the values in pixels of the picture set for it (Dynamic Resolution / Lumina give the camera a
        /// target of the screen x a factor only for the render, and it may render twice a frame at two sizes:
        /// <see cref="RenderSize"/>).
        /// </summary>
        private void PreCull(Camera camera)
        {
            if (camera == null || camera != _camera || _last == null)
                return;
            int width = Math.Max(1, camera.pixelWidth), height = Math.Max(1, camera.pixelHeight);
            if (width == _width && height == _height)
                return;
            Build(width, height, camera, _last);
            SetPixelValues(_last);
            RenderSize.Note("the camera passes (exposure, depth of field, motion blur)", camera, width, height);
        }

        /// <summary>The depth of field's and the motion blur's values in pixels of the picture, at the size the buffer was made for.</summary>
        private void SetPixelValues(LensSetup s)
        {
            float height = Math.Max(1, _height);
            Shader.SetGlobalVector(IdDofFocus, new Vector4((float)(double.IsNaN(_focusNow) ? 0.0 : _focusNow), s.Autofocus ? 1f : 0f, height, BlurCapShare * height));
            Shader.SetGlobalVector(IdMotion, new Vector4((float)(s.ShutterDegrees / 360.0), (float)(s.MotionCapPercent / 100.0 * height), s.Motion ? 1f : 0f, 0f));
        }

        /// <summary>Null when the shader is missing or unsupported here (logged by ShaderBundle).</summary>
        public static LensPass Create()
        {
            Shader shader = ShaderBundle.Get(ShaderBundle.Lens);
            return shader != null ? new LensPass(shader) : null;
        }

        /// <summary>The engine can draw the camera work: the float targets it writes.</summary>
        public static bool Supported
        {
            get { return SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RFloat) && SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBHalf); }
        }

        public bool Attached
        {
            get { return _camera != null; }
        }

        public string Where
        {
            get { return _camera != null ? "'" + _camera.name + "' before its image effects" : "nowhere"; }
        }

        /// <summary>
        /// On this camera: the buffer for the passes the setup needs, made again when its shape or the picture's
        /// size changes; nothing when no pass is on (detached). Called each tick, before the glare's Attach.
        /// </summary>
        public void Attach(Camera camera, LensSetup setup)
        {
            if (camera == null || setup == null || !setup.Any || !Supported)
            {
                Detach();
                return;
            }

            _last = setup;
            // The size is the render's, taken as it begins (PreCull): on the tick the camera reports the screen's.
            if (camera != _camera || setup.Shape != _shape)
            {
                bool moved = camera != _camera;
                int keepWidth = _width, keepHeight = _height;
                Detach();
                if (!moved && keepWidth > 0 && keepHeight > 0)
                    Build(keepWidth, keepHeight, camera, setup);   // only the shape changed: at the size last rendered at
                else
                    Build(Math.Max(1, camera.pixelWidth), Math.Max(1, camera.pixelHeight), camera, setup);
                if ((camera.depthTextureMode & DepthTextureMode.Depth) == 0)
                {
                    camera.depthTextureMode |= DepthTextureMode.Depth;
                    _depthAdded = true;
                }

                camera.AddCommandBuffer(At, _buffer);
                _camera = camera;
                _shape = setup.Shape;
                if (!_loggedOn)
                {
                    _loggedOn = true;
                    Log.Msg("lens: on " + Where + " -- " + Describe(setup));
                }
            }
        }

        /// <summary>
        /// Every frame while attached (LightController.LateUpdate): the values the passes read, and the focus
        /// eased. Sets the exposure's gain for Air too.
        /// </summary>
        public void Frame(double dt)
        {
            LensSetup s = _last;
            if (_camera == null || s == null)
                return;

            double seconds = Math.Max(dt, 0.0);
            Shader.SetGlobalVector(IdExposure, new Vector4((float)s.Compensation, s.Adapt ? 1f : 0f, s.ExposureOn ? 1f : 0f, 0f));
            if (s.Adapt)
            {
                Shader.SetGlobalVector(IdAdapt, new Vector4((float)(Math.Log(KeyLuminance, 2.0) + s.AimStops), (float)s.LimitStops,
                    (float)(1.0 - Math.Exp(-s.SpeedBright * seconds)), (float)(1.0 - Math.Exp(-s.SpeedDark * seconds))));
            }

            double focusTarget = FocusTarget(_camera);
            if (double.IsNaN(_focusNow) || s.FocusEase <= 0.0)
                _focusNow = focusTarget;
            else
                _focusNow += (focusTarget - _focusNow) * (1.0 - Math.Exp(-seconds / s.FocusEase));
            double focalLength = LensMath.FocalLength(s.SensorMm / 1000.0, _camera.fieldOfView);
            Shader.SetGlobalVector(IdDof, new Vector4((float)focalLength, (float)s.FNumber, (float)(s.SensorMm / 1000.0), (float)s.LensScale));
            SetPixelValues(s);
            Shader.SetGlobalVector(IdDofShape, new Vector4(s.Blades, 0f, 0f, 0f));
            Shader.SetGlobalVector(IdFocusEase, new Vector4(s.FocusEase > 0.0 ? (float)(1.0 - Math.Exp(-seconds / s.FocusEase)) : 1f, 0f, 0f, 0f));
            Shader.SetGlobalTexture(IdExposureState, _exposureState);
            Shader.SetGlobalTexture(IdFocusState, _focusState);
            string line = "exposure " + (s.ExposureOn ? s.Compensation.ToString("F2") + " EV" + (s.Adapt ? ", eye adapting" : "") : "off") +
                          (s.Dof ? "; depth of field f/" + s.FNumber.ToString("F1") + ", focus " + _focusNow.ToString("F1") + " m" +
                           (s.Autofocus ? " (centre)" : "") : "") + (s.Motion ? "; motion blur " + s.ShutterDegrees.ToString("F0") + "°" : "");
            _lastLine = line;
        }

        /// <summary>For the detail line: what is on, its numbers.</summary>
        public string Line
        {
            get { return _camera != null ? _lastLine : "not attached"; }
        }

        /// <summary>Taken off: the buffer removed, the exposure's gain back to 1 for Air, the depth texture as it was.</summary>
        public void Detach()
        {
            Shader.SetGlobalVector(IdExposure, Vector4.zero);
            if (_camera == null)
                return;
            try
            {
                _camera.RemoveCommandBuffer(At, _buffer);
                if (_depthAdded)
                    _camera.depthTextureMode &= ~DepthTextureMode.Depth;
            }
            catch (Exception)
            {
                // A camera destroyed with the city takes its buffers with it.
            }

            _buffer.Clear();
            _camera = null;
            _depthAdded = false;
            _shape = "";
            _loggedOn = false;
        }

        public void Destroy()
        {
            Camera.onPreCull -= _preCull;
            Detach();
            _buffer.Release();
            if (_exposureState != null)
                _exposureState.Release();
            if (_focusState != null)
                _focusState.Release();
            UnityEngine.Object.Destroy(_material);
        }

        /// <summary>The command buffer for the setup's passes, at this camera's size.</summary>
        private void Build(int width, int height, Camera camera, LensSetup setup)
        {
            _width = width;
            _height = height;
            _buffer.Clear();
            RenderTextureFormat hdr = camera.allowHDR ? RenderTextureFormat.ARGBHalf : RenderTextureFormat.ARGB32;
            _buffer.SetGlobalTexture(IdExposureState, _exposureState);
            _buffer.SetGlobalTexture(IdFocusState, _focusState);

            if (setup.ExposureOn)
                BuildExposure(setup, hdr);

            if (setup.Dof)
                BuildDof(setup, hdr);

            if (setup.Motion)
                BuildMotion(hdr);
        }

        /// <summary>The picture's geometric mean (a 2 x 2 chain down to a texel), eased into the state, applied.</summary>
        private void BuildExposure(LensSetup setup, RenderTextureFormat hdr)
        {
            int w = _width, h = _height;
            int cur = Shader.PropertyToID("_RLLog0");
            _buffer.GetTemporaryRT(cur, (w + 1) / 2, (h + 1) / 2, 0, FilterMode.Point, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear);
            _buffer.Blit(BuiltinRenderTextureType.CameraTarget, cur, _material, 0);
            w = (w + 1) / 2;
            h = (h + 1) / 2;
            int level = 1;
            if (setup.Adapt)
            {
                while (w > 1 || h > 1)
                {
                    int nw = Math.Max(1, (w + 1) / 2), nh = Math.Max(1, (h + 1) / 2);
                    int next = Shader.PropertyToID("_RLLog" + level);
                    _buffer.GetTemporaryRT(next, nw, nh, 0, FilterMode.Point, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear);
                    _buffer.SetGlobalVector(IdTexel, new Vector4(1f / w, 1f / h, 0f, 0f));
                    _buffer.Blit(cur, next, _material, 1);
                    _buffer.ReleaseTemporaryRT(cur);
                    cur = next;
                    w = nw;
                    h = nh;
                    level++;
                }

                _buffer.GetTemporaryRT(IdLogTarget, 1, 1, 0, FilterMode.Point, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear);
                _buffer.Blit(cur, IdLogTarget, _material, 2);
                _buffer.ReleaseTemporaryRT(cur);
                _buffer.Blit(IdLogTarget, _exposureState, _material, 5);
                _buffer.ReleaseTemporaryRT(IdLogTarget);
            }
            else
            {
                _buffer.ReleaseTemporaryRT(cur);
            }

            _buffer.GetTemporaryRT(IdLensCopy, _width, _height, 0, FilterMode.Bilinear, hdr, RenderTextureReadWrite.Linear);
            _buffer.Blit(BuiltinRenderTextureType.CameraTarget, IdLensCopy, _material, 6);
            _buffer.Blit(IdLensCopy, BuiltinRenderTextureType.CameraTarget);
            _buffer.ReleaseTemporaryRT(IdLensCopy);
        }

        /// <summary>The circle of confusion (full size), the gather (half size), the composite onto the picture.</summary>
        private void BuildDof(LensSetup setup, RenderTextureFormat hdr)
        {
            if (setup.Autofocus)
            {
                _buffer.GetTemporaryRT(IdFocusTarget, 1, 1, 0, FilterMode.Point, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear);
                _buffer.Blit(BuiltinRenderTextureType.CameraTarget, IdFocusTarget, _material, 3);
                _buffer.GetTemporaryRT(IdFocusCopy, 1, 1, 0, FilterMode.Point, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear);
                _buffer.SetGlobalTexture(IdFocusState, _focusState);
                _buffer.Blit(IdFocusTarget, IdFocusCopy, _material, 4);
                _buffer.Blit(IdFocusCopy, _focusState, _material, 5);
                _buffer.ReleaseTemporaryRT(IdFocusCopy);
                _buffer.ReleaseTemporaryRT(IdFocusTarget);
            }

            _buffer.GetTemporaryRT(IdCocTemp, _width, _height, 0, FilterMode.Bilinear, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            _buffer.Blit(BuiltinRenderTextureType.CameraTarget, IdCocTemp, _material, 7);

            _buffer.GetTemporaryRT(IdBlurTemp, Math.Max(1, _width / 2), Math.Max(1, _height / 2), 0, FilterMode.Bilinear, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            _buffer.SetGlobalTexture(IdCoc, IdCocTemp);
            _buffer.SetGlobalVector(IdTexel, new Vector4(1f / _width, 1f / _height, 0f, 0f));
            _buffer.Blit(IdCocTemp, IdBlurTemp, _material, 8);

            _buffer.SetGlobalTexture(IdBlur, IdBlurTemp);
            _buffer.Blit(IdCocTemp, BuiltinRenderTextureType.CameraTarget, _material, 9);
            _buffer.ReleaseTemporaryRT(IdBlurTemp);
            _buffer.ReleaseTemporaryRT(IdCocTemp);
        }

        /// <summary>The blur along the camera's motion (its velocity from the depth and the two view-projections).</summary>
        private void BuildMotion(RenderTextureFormat hdr)
        {
            _buffer.GetTemporaryRT(IdMotionCopy, _width, _height, 0, FilterMode.Bilinear, hdr, RenderTextureReadWrite.Linear);
            _buffer.Blit(BuiltinRenderTextureType.CameraTarget, IdMotionCopy, _material, 10);
            _buffer.Blit(IdMotionCopy, BuiltinRenderTextureType.CameraTarget);
            _buffer.ReleaseTemporaryRT(IdMotionCopy);
        }

        /// <summary>The focus distance the game asks for: the camera's focus point's distance along the view.</summary>
        private static double FocusTarget(Camera camera)
        {
            CameraController controller = ToolsModifierControl.cameraController;
            if (controller == null)
                return 50.0;
            Vector3 focus = controller.m_currentPosition;
            Vector3 along = focus - camera.transform.position;
            double d = Vector3.Dot(along, camera.transform.forward);
            return Math.Max(d, 0.5);
        }

        private static string Describe(LensSetup s)
        {
            return (s.ExposureOn ? "exposure " + s.Compensation.ToString("F2") + " EV" + (s.Adapt
                ? ", eye adaptation (aim " + s.AimStops.ToString("F1") + ", limit " + s.LimitStops.ToString("F1") + " stops, " +
                  s.SpeedBright.ToString("F1") + "/s to brighter, " + s.SpeedDark.ToString("F1") + "/s to darker)" : "") + "; " : "") +
                   (s.Dof ? "depth of field f/" + s.FNumber.ToString("F1") + " on a " + s.SensorMm.ToString("F0") + " mm sensor x" +
                    s.LensScale.ToString("F1") + (s.Autofocus ? ", the centre in focus" : ", the focus point") + ", " + s.Blades + " blades; " : "") +
                   (s.Motion ? "motion blur " + s.ShutterDegrees.ToString("F0") + "° shutter, cap " + s.MotionCapPercent.ToString("F1") + "% of the height; " : "");
        }

        private static RenderTexture Texel(string name)
        {
            var rt = new RenderTexture(1, 1, 0, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear)
            {
                name = name,
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
            };
            rt.Create();
            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = rt;
            GL.Clear(false, true, new Color(0f, 0f, 0f, 0f));
            RenderTexture.active = previous;
            return rt;
        }
    }
}
