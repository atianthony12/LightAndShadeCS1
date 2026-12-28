using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace RealLight
{
    /// <summary>
    /// The shaders compiled in Unity 5.6 and embedded in this assembly as AssetBundles: one per
    /// platform, because a bundle only holds code for the graphics APIs its build target allows
    /// (Direct3D 11 and OpenGL Core for Windows, Metal and OpenGL Core for the Mac, OpenGL Core for
    /// Linux; build-bundle.ps1). The one for <see cref="Application.platform"/> is loaded; the
    /// others stay unread inside the DLL. (Real Glass's loader.)
    /// </summary>
    /// <remarks>
    /// Loaded once and the bundle released immediately (keeping the shaders alive): a bundle left
    /// loaded cannot be loaded a second time. A bundle built for another platform still LOADS, with
    /// every shader isSupported false: then the real sky, the air and the picture stand down (the
    /// light does not need them; the game's own sky, fog and picture are drawn).
    /// </remarks>
    public static class ShaderBundle
    {
        /// <summary>The real sky, drawn over the game's by day.</summary>
        public const string Sky = "RealLight/Sky";

        /// <summary>The picture, in the game's tonemapper's place.</summary>
        public const string Camera = "RealLight/Camera";

        /// <summary>The air: distance haze over everything opaque, by day.</summary>
        public const string Air = "RealLight/Air";

        /// <summary>The game's colour LUT on the city and not on the sky, in the game's LUT shader's place.</summary>
        public const string SkyLut = "RealLight/SkyLut";

        /// <summary>The sky below the horizon, and the map's edge faded into it.</summary>
        public const string Horizon = "RealLight/Horizon";

        /// <summary>The real sky's light into a global cubemap, for Real Glass's water to reflect.</summary>
        public const string SkyLightCube = "RealLight/SkyLightCube";

        /// <summary>The environment cubemap copied into the sky light's cube under the Cubemap sky (SkyLightCube, 2026-12-13).</summary>
        public const string CubeCopy = "RealLight/CubeCopy";

        /// <summary>What clouds and smoke cover over the sky, from the frame's alpha, for the LUT.</summary>
        public const string SkyCover = "RealLight/SkyCover";

        /// <summary>Each pixel's surface normal and distance from the depth texture, for the DLSS 5 capture.</summary>
        public const string Surface = "RealLight/Surface";

        /// <summary>The engine's lighting pass (every light onto the city), in Unity's own one's place.</summary>
        public const string SunLight = "RealLight/SunLight";

        /// <summary>The engine's shadow collector (the sun's shadow map into the screen), in Unity's own one's place.</summary>
        public const string SunShadows = "RealLight/SunShadows";

        /// <summary>The shade by pixel: dark corners and one bounce, into the light buffer before the final pass.</summary>
        public const string Indirect = "RealLight/Indirect";

        /// <summary>Tone by the sun: DLSS 5's tone curve and grade on the finished picture, after the colour LUT.</summary>
        public const string Tone = "RealLight/Tone";

        /// <summary>What the game's surfaces reflect: the real sky and the city, into a cube in the theme's cubemap's place.</summary>
        public const string SkyReflection = "RealLight/SkyReflection";

        /// <summary>Light and Shade's anti-aliasing: temporal, as Render It! draws it (Unity's Post-processing Stack v1).</summary>
        public const string Taa = "RealLight/Taa";

        /// <summary>Real materials: a dielectric's reflection of the sky and the sun on every surface, after the final pass.</summary>
        public const string Materials = "RealLight/Materials";

        /// <summary>Sunlit detail: part of the sun's lead over the shade taken back before the picture's curve, after the final pass.</summary>
        public const string Sunlit = "RealLight/Sunlit";

        /// <summary>One atmosphere: Bruneton's precomputed scattering tables, built on the GPU.</summary>
        public const string Atmosphere = "RealLight/Atmosphere";

        /// <summary>Glare: a few per cent of the light spread over a wide point spread, before any tonemapper.</summary>
        public const string Glare = "RealLight/Glare";

        /// <summary>The camera work: exposure, depth of field, motion blur, the flare and the lens (Lighting/LensPass.cs, LensEffect.cs).</summary>
        public const string Lens = "RealLight/Lens";

        /// <summary>The sun's own glare: its glow, rays and lens ghosts on the finished picture (Lighting/SunGlarePass.cs).</summary>
        public const string SunGlare = "RealLight/SunGlare";

        /// <summary>What stands in each block of the picture, for the street lamps' shadows (Lighting/LampDepth.cs).</summary>
        public const string LampDepth = "RealLight/LampDepth";

        /// <summary>The halos round the game's lights, under the game's own shader's name (Lighting/HaloLight.cs).</summary>
        public const string LightHalo = "Custom/Lights/GroupVolume";

        /// <summary>The stars and the Milky Way (Lighting/StarOverlay.cs, StarSky.cs).</summary>
        public const string Stars = "RealLight/Stars";

        /// <summary>
        /// The game's shaders with the material in them. Held out of <see cref="Load"/>: they carry the
        /// game's names, so they are only loaded for a running city (Lighting/PortedMaterials.cs).
        /// </summary>
        private const string BuildingAsset = "buildingsurface.shader";

        private const string PortsFolder = "/ports/";

        private static bool IsPort(string asset)
        {
            return asset.EndsWith(BuildingAsset, StringComparison.OrdinalIgnoreCase) ||
                   asset.IndexOf(PortsFolder, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private const string ResourcePrefix = "RealLight.Resources.reallight-";
        private const string ResourceSuffix = ".bundle";

        private static Dictionary<string, Shader> _shaders;

        /// <summary>Which bundle a platform gets: "win", "mac" or "linux"; null where none is built.</summary>
        public static string BundleFor(RuntimePlatform platform)
        {
            switch (platform)
            {
                case RuntimePlatform.WindowsPlayer:
                case RuntimePlatform.WindowsEditor:
                    return "win";
                case RuntimePlatform.OSXPlayer:
                case RuntimePlatform.OSXEditor:
                    return "mac";
                case RuntimePlatform.LinuxPlayer:
                case RuntimePlatform.LinuxEditor:
                    return "linux";
                default:
                    return null;
            }
        }

        /// <summary>Returns the named shader, or null if it is missing or unsupported here.</summary>
        public static Shader Get(string shaderName)
        {
            if (_shaders == null)
                _shaders = Load();

            Shader shader;
            if (!_shaders.TryGetValue(shaderName, out shader))
            {
                Log.Warn("Shader '" + shaderName + "' is not in the bundle.");
                return null;
            }

            if (!shader.isSupported)
            {
                Log.Error("Shader '" + shaderName + "' is not supported on this GPU/graphics API (" +
                          SystemInfo.graphicsDeviceType + ", '" + SystemInfo.graphicsDeviceName + "').");
                return null;
            }

            return shader;
        }

        /// <summary>
        /// The ported shaders by the game's names, or null where this platform's bundle has none. The bundle
        /// is handed back open: its owner unloads it with the shaders when the city ends.
        /// </summary>
        public static Dictionary<string, Shader> LoadPorts(out AssetBundle bundle)
        {
            bundle = null;
            try
            {
                string name = BundleFor(Application.platform);
                byte[] data = name != null ? ReadResource(ResourcePrefix + name + ResourceSuffix) : null;
                if (data == null)
                    return null;

                bundle = AssetBundle.LoadFromMemory(data);
                if (bundle == null)
                    return null;

                var result = new Dictionary<string, Shader>();
                foreach (string asset in bundle.GetAllAssetNames())
                {
                    if (!asset.EndsWith(".shader", StringComparison.OrdinalIgnoreCase) || !IsPort(asset))
                        continue;
                    Shader shader = bundle.LoadAsset<Shader>(asset);
                    if (shader != null && shader.isSupported)
                        result[shader.name] = shader;
                }
                if (result.Count > 0)
                    return result;

                bundle.Unload(true);
                bundle = null;
            }
            catch (Exception e)
            {
                Log.Error("Loading the ported shaders threw.", e);
            }

            return null;
        }

        private static Dictionary<string, Shader> Load()
        {
            var result = new Dictionary<string, Shader>();

            try
            {
                string name = BundleFor(Application.platform);
                if (name == null)
                {
                    Log.Warn("No shader bundle is built for the platform '" + Application.platform + "'; the real sky, the air and the picture stand down.");
                    return result;
                }

                string resource = ResourcePrefix + name + ResourceSuffix;
                byte[] data = ReadResource(resource);
                if (data == null)
                {
                    Log.Warn("Shader bundle '" + resource + "' is not embedded in this build; the real sky, the air and the picture stand down. " +
                             "Run build-bundle.ps1, then rebuild the mod.");
                    return result;
                }

                AssetBundle bundle = AssetBundle.LoadFromMemory(data);
                if (bundle == null)
                {
                    Log.Error("Shader bundle '" + name + "' failed to load (built with a mismatched Unity version?).");
                    return result;
                }

                foreach (string asset in bundle.GetAllAssetNames())
                {
                    if (!asset.EndsWith(".shader", StringComparison.OrdinalIgnoreCase) ||
                        IsPort(asset))
                        continue;

                    Shader shader = bundle.LoadAsset<Shader>(asset);
                    if (shader != null)
                        result[shader.name] = shader;
                }

                bundle.Unload(false);

                string[] names = new string[result.Count];
                result.Keys.CopyTo(names, 0);
                Log.Msg("shader bundle loaded: " + name + " (" + data.Length + " bytes) for " + Application.platform +
                        " on " + SystemInfo.graphicsDeviceType + ": " + string.Join(", ", names));
            }
            catch (Exception e)
            {
                Log.Error("Loading the shader bundle threw.", e);
            }

            return result;
        }

        private static byte[] ReadResource(string resource)
        {
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource))
            {
                if (stream == null)
                    return null;

                byte[] data = new byte[stream.Length];
                int offset = 0;

                while (offset < data.Length)
                {
                    int read = stream.Read(data, offset, data.Length - offset);
                    if (read <= 0)
                        break;
                    offset += read;
                }

                return data;
            }
        }
    }
}
