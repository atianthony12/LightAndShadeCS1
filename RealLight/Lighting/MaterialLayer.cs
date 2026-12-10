using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace RealLight.Lighting
{
    /// <summary>
    /// "Real materials" (<see cref="Materials"/>): RealLight/Materials on the main camera after the
    /// final pass of its legacy deferred lighting, over every surface the game's shaders light. Three
    /// command buffers: on the camera before its lights, the sun's shadow mask set to none (white);
    /// on the sun, after Unity has collected its screen-space shadow mask, a copy of it (the lights'
    /// pass releases the mask itself); on the camera after the final pass, the layer. The shade by
    /// pixel's result is read there too (its open share, for the specular occlusion): IndirectLight
    /// keeps it to the camera's end.
    /// </summary>
    /// <remarks>
    /// Checked in the Unity 5.6 editor before it was built (a scratch probe, 2026-10-25, Unity's own
    /// passes and Light and Shade's alike): after the final pass the normals and the depth are still
    /// readable; the sun's mask copied at LightEvent.AfterScreenspaceMask reads 1 - strength in its
    /// shadow and about 1 in the sun; a temporary texture got (not released) before the final pass
    /// still holds what was drawn into it; and Blend One SrcAlpha with ColorMask RGB changes the
    /// colour exactly as it should and leaves the alpha (the sky's coverage map reads it) at 1.
    /// tools\test-material-shader.ps1 checks the layer against <see cref="Materials.Layer"/>.
    /// </remarks>
    public sealed class MaterialLayer
    {
        private static readonly int IdSunMask = Shader.PropertyToID("_RLSunMask");
        private static readonly int IdIndirectRaw = Shader.PropertyToID("_RLIndirectRaw");
        private static readonly int IdCube = Shader.PropertyToID("_RLMatCube");
        private static readonly int IdMat = Shader.PropertyToID("_RLMat");
        private static readonly int IdSun = Shader.PropertyToID("_RLMatSun");
        private static readonly int IdSunDir = Shader.PropertyToID("_RLMatSunDir");
        private static readonly int IdUngain = Shader.PropertyToID("_RLMatUngain");
        private static readonly int IdCity = Shader.PropertyToID("_RLMatCity");
        private static readonly int IdDebug = Shader.PropertyToID("_RLMatDebug");
        private static readonly int IdAlbedo = Shader.PropertyToID("_RLMatAlbedo");
        private static readonly int IdChannel = Shader.PropertyToID("_RLMatChannel");
        private static readonly int IdGrid = Shader.PropertyToID("_RLMatGrid");
        private static readonly int IdSunWhole = Shader.PropertyToID("_RLMatSunWhole");
        private static readonly int IdCookie = Shader.PropertyToID("_RLMatCookie");
        private static readonly int IdCookieMatrix = Shader.PropertyToID("_RLMatCookieMatrix");
        private static readonly int IdCookieOn = Shader.PropertyToID("_RLMatCookieOn");
        private static readonly int IdGround = Shader.PropertyToID("_RLMatGround");
        private static readonly int IdPicture = Shader.PropertyToID("_RLMatPicture");
        private static readonly int IdTrace = Shader.PropertyToID("_RLMatTrace");
        private bool _groundRecorded;

        private readonly float[] _albedo = new float[Materials.AlbedoSize];
        private double _albedoRoughness = double.NaN;
        private double[] _table;
        private float[] _grid;

        private const CameraEvent BeforeLights = CameraEvent.BeforeLighting;
        private const CameraEvent AfterFinal = CameraEvent.AfterFinalPass;
        private const LightEvent AfterMask = LightEvent.AfterScreenspaceMask;

        private readonly Material _material;
        private readonly Mesh _quad;
        private readonly CommandBuffer _noMask, _copyMask, _layer;
        private Camera _camera;
        private Light _sun;
        private Camera _refused;
        private bool _movedLogged, _noReorder;

        private MaterialLayer(Shader shader)
        {
            _material = new Material(shader) { name = "RealLightMaterials", hideFlags = HideFlags.HideAndDontSave };
            _quad = new Mesh { name = "RealLightMaterialsQuad", hideFlags = HideFlags.HideAndDontSave };
            _quad.vertices = new[] { new Vector3(-1f, -1f, 0f), new Vector3(1f, -1f, 0f), new Vector3(1f, 1f, 0f), new Vector3(-1f, 1f, 0f) };
            _quad.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            _quad.bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f);
            Build(_material, _quad, out _noMask, out _copyMask, out _layer);
            Record();
            Shader.SetGlobalVector(IdSunWhole, Vector4.zero);
            Shader.SetGlobalVector(IdGround, Vector4.zero);
            Shader.SetGlobalVector(IdTrace, Vector4.zero);
            Shader.SetGlobalTexture(IdCookie, Texture2D.whiteTexture);
            Shader.SetGlobalFloat(IdCookieOn, 0f);
            Shader.SetGlobalFloat(IndirectLight.LightKept, 0f);
            Shader.SetGlobalFloat(IdDebug, 0f);
        }

        /// <summary>Null when the shader is missing or unsupported here (logged by ShaderBundle): the game's materials.</summary>
        public static MaterialLayer Create()
        {
            Shader shader = ShaderBundle.Get(ShaderBundle.Materials);
            return shader != null ? new MaterialLayer(shader) : null;
        }

        public bool Attached
        {
            get { return _camera != null; }
        }

        /// <summary>Where it is attached, for the log.</summary>
        public string Where
        {
            get { return _camera != null ? "'" + _camera.name + "'" + (_sun != null ? " (the sun's shadow from '" + _sun.name + "')" : " (no sun to shadow it)") : "nowhere"; }
        }

        /// <summary>
        /// On this camera (the main one) while it draws with legacy deferred lighting, the shadow from
        /// this sun; moves over if either changed.
        /// </summary>
        public void Attach(Camera camera, Light sun)
        {
            if (camera == null)
            {
                Detach();
                return;
            }

            if (camera == _camera && sun == _sun)
            {
                KeepFirst();
                return;
            }

            Detach();
            if (camera.actualRenderingPath != RenderingPath.DeferredLighting)
            {
                if (camera != _refused)
                {
                    _refused = camera;
                    Log.Warn("materials: need the legacy deferred lighting's buffers; '" + camera.name + "' draws " +
                             camera.actualRenderingPath + " (the game's materials)");
                }

                return;
            }

            camera.AddCommandBuffer(BeforeLights, _noMask);
            camera.AddCommandBuffer(AfterFinal, _layer);
            if (sun != null)
                sun.AddCommandBuffer(AfterMask, _copyMask);
            _camera = camera;
            _sun = sun;
            _movedLogged = false;
            Log.Msg("materials: real on " + Where + " after its final pass -- every surface the game lights reflects the sky and the sun as a " +
                    "dielectric does (F0 " + Materials.F0.ToString("F2") + ", Fresnel toward grazing), the diffuse giving up what it reflects");
            KeepFirst();
        }

        /// <summary>
        /// The layer first of the camera's buffers after the final pass. It belongs to the lit opaque
        /// picture as the final pass does, and a buffer there may copy that picture: Real Glass's
        /// (the pixel under each pane, the city's colour) -- after it, the glass showed the wall
        /// without the layer while the wall round it had it: a seam along every pane's edge and painted
        /// frame, moving with the anti-aliasing's jitter. Unity only appends, so the layer, added again after
        /// theirs each time it comes back (a toggle, an info view, the night), is put in front by
        /// taking the others off and adding them back behind it, in their order. The same buffers:
        /// GetCommandBuffers hands back new wrappers of them (found by name; the editor, 2026-10-25:
        /// theirs still draw once the wrappers are collected, and come off by their owners' objects).
        /// </summary>
        private void KeepFirst()
        {
            if (_camera == null || _noReorder)
                return;

            try
            {
                CommandBuffer[] after = _camera.GetCommandBuffers(AfterFinal);
                if (after.Length < 2 || after[0].name == _layer.name)
                    return;

                _camera.RemoveCommandBuffers(AfterFinal);
                _camera.AddCommandBuffer(AfterFinal, _layer);
                string others = "";
                foreach (CommandBuffer buffer in after)
                {
                    if (buffer.name == _layer.name)
                        continue;
                    _camera.AddCommandBuffer(AfterFinal, buffer);
                    others += (others.Length > 0 ? ", " : "") + "'" + buffer.name + "'";
                }

                if (!_movedLogged)
                {
                    _movedLogged = true;
                    Log.Msg("materials: the layer put before " + others + " after the final pass on '" + _camera.name +
                            "' -- what they take of the picture there has the layer in it");
                }
            }
            catch (Exception e)
            {
                _noReorder = true;
                Log.Warn("materials: could not put the layer first after the final pass (" + e.Message + "); it stays where Unity added it");
            }
        }

        public void Detach()
        {
            if (_camera == null)
                return;

            try
            {
                _camera.RemoveCommandBuffer(BeforeLights, _noMask);
                _camera.RemoveCommandBuffer(AfterFinal, _layer);
            }
            catch (Exception)
            {
                // A camera destroyed with the city takes its buffers with it.
            }

            try
            {
                if (_sun != null)
                    _sun.RemoveCommandBuffer(AfterMask, _copyMask);
            }
            catch (Exception)
            {
                // As the camera's.
            }

            _camera = null;
            _sun = null;
            Log.Msg("materials: the game's again");
        }

        /// <summary>
        /// This frame's light: the sun's light colour as the lighting pass gets it and its share let
        /// into shadows (1 - strength), toward the sun, the reflection cube and its gain, the city the
        /// hidden sky reflects, the roughness and the strength; with the shade by pixel off, no
        /// occlusion (its result read as white). <paramref name="sunWhole"/> is the same sun without the
        /// glints' share, for the material by pixel's channels.
        /// </summary>
        public void SetGlobals(Rgb sun, Rgb sunWhole, double leak, Vector3 toSun, Texture cube, Rgb gain, Rgb city, double roughness, double strength,
                               bool pixelShade)
        {
            Shader.SetGlobalFloatArray(IdAlbedo, Albedo(roughness));
            Shader.SetGlobalVector(IdSun, new Vector4((float)sun.R, (float)sun.G, (float)sun.B, Mathf.Clamp01((float)leak)));
            Shader.SetGlobalVector(IdSunWhole, new Vector4((float)sunWhole.R, (float)sunWhole.G, (float)sunWhole.B, 0f));
            // This frame's light copy is the shade by pixel's to vouch for (its buffer sets 1).
            Shader.SetGlobalFloat(IndirectLight.LightKept, 0f);
            Shader.SetGlobalVector(IdSunDir, new Vector4(toSun.x, toSun.y, toSun.z, 0f));
            Shader.SetGlobalTexture(IdCube, cube);
            Shader.SetGlobalVector(IdUngain, new Vector4(Ungain(gain.R), Ungain(gain.G), Ungain(gain.B), 0f));
            Shader.SetGlobalVector(IdCity, new Vector4((float)city.R, (float)city.G, (float)city.B, 0f));
            Shader.SetGlobalVector(IdMat, new Vector4((float)roughness, (float)Math.Max(0.0, strength), (float)Materials.Mip(roughness),
                                                      (float)Materials.Alpha(roughness)));
            if (!pixelShade)
                Shader.SetGlobalTexture(IdIndirectRaw, Texture2D.whiteTexture);
            SetCookie();
        }

        /// <summary>
        /// The sun's cookie for this layer's glints (2026-12-09, the author: "the sun glints should be blocked by the
        /// Volumetric clouds, right now they're not"). Volumetric Weather's cloud shadows ARE the sun's cookie (its
        /// Sky/CloudLighting sets light.cookie and cookieSize: its map centred on the light, one tile cookieSize metres:
        /// CloudShadowMapPass.cginc's local = (uv - 0.5) x size along the light's right and up), and Unity applies a cookie
        /// only in the lighting pass, before this layer adds the material and ground glints. So the same mapping is handed
        /// over: uv = the light's local xy / size + 0.5, the alpha read as Unity reads a directional cookie. No cookie (VW
        /// off, its shadows off, no sun): white, the glints as before. A texture read a pixel in each pass.
        /// </summary>
        private void SetCookie()
        {
            Light sun = _sun;
            Texture cookie = sun != null && sun.type == LightType.Directional ? sun.cookie : null;
            if (cookie == null)
            {
                Shader.SetGlobalTexture(IdCookie, Texture2D.whiteTexture);
                Shader.SetGlobalFloat(IdCookieOn, 0f);
                return;
            }

            float size = Mathf.Max(sun.cookieSize, 1e-3f);
            Matrix4x4 toUv = Matrix4x4.TRS(new Vector3(0.5f, 0.5f, 0f), Quaternion.identity, new Vector3(1f / size, 1f / size, 1f)) *
                             sun.transform.worldToLocalMatrix;
            Shader.SetGlobalTexture(IdCookie, cookie);
            Shader.SetGlobalMatrix(IdCookieMatrix, toUv);
            Shader.SetGlobalFloat(IdCookieOn, 1f);
        }

        /// <summary>The material by pixel: read the normals' alpha (BuildingSurface.shader), at this strength.</summary>
        public void SetByPixel(bool on, double strength)
        {
            if (on && _grid == null)
            {
                double[] grid = Materials.AlbedoGrid();
                _grid = new float[grid.Length];
                for (int i = 0; i < grid.Length; i++)
                    _grid[i] = (float)grid[i];
                Shader.SetGlobalFloatArray(IdGrid, _grid);
            }
            Shader.SetGlobalVector(IdChannel, new Vector4(on ? 1f : 0f, (float)Math.Max(0.0, strength), 0f, 0f));
        }

        /// <summary>
        /// Screen-space reflections (2026-12-02, the row MaterialScreenReflections; <see cref="Materials.TraceShare"/>):
        /// the smooth pixels of the materials by pixel follow their mirror ray through the depth and reflect the last frame's
        /// picture where it meets something (the shade by pixel's bounce history: its globals _RLBounceHistory,
        /// _RLPrevWorldToView, _RLPrevProj, _RLBounce, _RLHistorySize, set at the camera's onPreCull, are read as they stand;
        /// where _RLBounce.x says the history is not this camera's last frame, today's reflection). <paramref name="share"/> 0:
        /// none, the shader's program path today's. The rays' start turns by the frame only while <paramref name="noiseMoves"/>
        /// (Light and Shade's anti-aliasing averages it; else it stays put: no grain left standing).
        /// </summary>
        public void SetTrace(double share, bool noiseMoves)
        {
            float s = (float)Math.Max(0.0, Math.Min(1.0, share));
            Shader.SetGlobalVector(IdTrace, new Vector4(s, noiseMoves ? Time.frameCount & 63 : 0f, Materials.TraceSteps, (float)Materials.TraceReach));
        }

        /// <summary>
        /// The sun's glint on roads and bare ground (pass 1, <see cref="Materials.GroundGlint"/>) at this
        /// strength (1 = a real dielectric's) and roughness; 0 draws none and copies nothing. The buffer is
        /// recorded again only when the glint turns on or off.
        /// </summary>
        public void SetGround(double strength, double roughness)
        {
            bool on = strength > 1e-4;
            // w: the share of the sun's glints trees keep, in pass 0 too (set here every frame either way).
            Shader.SetGlobalVector(IdGround, new Vector4((float)Math.Max(0.0, strength), (float)Materials.Alpha(roughness), (float)Materials.GrassKeep,
                                                         (float)Materials.TreeKeep));
            if (on == _groundRecorded)
                return;

            _groundRecorded = on;
            Record();
            Log.Msg(on
                ? "materials: the sun's glint on roads and bare ground on (" + (strength * 100).ToString("F0") + "% of a dielectric's at roughness " +
                  (roughness * 100).ToString("F0") + "%, where the game's ground marks the stencil; green ground keeps " +
                  (Materials.GrassKeep * 100).ToString("F0") + "%, trees " + (Materials.TreeKeep * 100).ToString("F0") + "% of every sun glint)"
                : "materials: the sun's glint on roads and bare ground off (trees keep " + (Materials.TreeKeep * 100).ToString("F0") + "% of the layer's sun glint)");
        }

        public bool GroundOn
        {
            get { return _groundRecorded; }
        }

        /// <summary>
        /// The layer's buffer (the same buffer object, so its place among the others stays): with the ground
        /// glint, first a half-size copy of the picture (the glint reads its colour: green ground keeps less),
        /// then the layer, then the glint on the ground's stencil bit (CameraTarget binds the camera's depth
        /// and stencil: the Unity 5.6 editor, 2026-11-23, also with the target swapped smaller and larger at
        /// onPreCull, twice a frame and after a size change); without it the layer alone.
        /// </summary>
        private void Record()
        {
            _layer.Clear();
            if (_groundRecorded)
            {
                _layer.GetTemporaryRT(IdPicture, -2, -2, 0, FilterMode.Bilinear, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
                _layer.Blit(BuiltinRenderTextureType.CameraTarget, IdPicture);
            }
            _layer.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
            _layer.DrawMesh(_quad, Matrix4x4.identity, _material, 0, 0);
            if (_groundRecorded)
            {
                _layer.DrawMesh(_quad, Matrix4x4.identity, _material, 0, 1);
                _layer.ReleaseTemporaryRT(IdPicture);
            }
        }

        public void Destroy()
        {
            Detach();
            _noMask.Release();
            _copyMask.Release();
            _layer.Release();
            UnityEngine.Object.Destroy(_material);
            UnityEngine.Object.Destroy(_quad);
        }

        /// <summary>The layer's directional albedo by n.v (<see cref="Materials.AlbedoTable"/>), rebuilt when the roughness moves.</summary>
        public double[] Table(double roughness)
        {
            Albedo(roughness);
            return _table;
        }

        private float[] Albedo(double roughness)
        {
            if (_table == null || Math.Abs(roughness - _albedoRoughness) > 1e-6)
            {
                _albedoRoughness = roughness;
                _table = Materials.AlbedoTable(roughness);
                for (int i = 0; i < _albedo.Length; i++)
                    _albedo[i] = (float)_table[i];
            }
            return _albedo;
        }

        private static float Ungain(double g)
        {
            return g > 1e-6 ? (float)(1.0 / g) : 0f;
        }

        // The mask none before the lights, the sun's copied after Unity collects it, the layer after the final pass.
        private static void Build(Material material, Mesh quad, out CommandBuffer noMask, out CommandBuffer copyMask, out CommandBuffer layer)
        {
            int mask = Shader.PropertyToID("_RLSunMaskCopy");
            noMask = new CommandBuffer { name = "RealLight materials: no sun mask yet" };
            noMask.SetGlobalTexture(IdSunMask, Texture2D.whiteTexture);

            copyMask = new CommandBuffer { name = "RealLight materials: the sun's shadow mask" };
            copyMask.GetTemporaryRT(mask, -1, -1, 0, FilterMode.Point, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            copyMask.Blit(BuiltinRenderTextureType.CurrentActive, mask);
            copyMask.SetGlobalTexture(IdSunMask, mask);

            layer = new CommandBuffer { name = "RealLight materials" };
        }
    }
}
