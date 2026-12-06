using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace RealLight.Performance
{
    /// <summary>
    /// The instancing test's shaders, compiled in Unity 5.6 and embedded in this assembly as an
    /// AssetBundle (build-bundle.ps1). Windows only for now: a bundle only holds code for the
    /// graphics APIs of its build target, and Light and Shade's Mac and Linux ones are not built
    /// (build-bundle.ps1 -All would). Loaded once, the bundle released at once, the shaders kept.
    /// (The sister mods' loader.)
    /// </summary>
    public static class PerfShaders
    {
        /// <summary>DrawMesh and DrawMeshInstanced (the bundle carries an instanced material for it).</summary>
        public const string InstanceTest = "RealLight/Performance/InstanceTest";

        /// <summary>The same code with no material in the bundle: ForestPainter's 2026-10-08 grass, for comparison.</summary>
        public const string InstanceTestBare = "RealLight/Performance/InstanceTestBare";

        /// <summary>DrawMeshInstancedIndirect: StructuredBuffer, no keywords.</summary>
        public const string InstanceTestIndirect = "RealLight/Performance/InstanceTestIndirect";

        /// <summary>The game's tree shader, each tree from a StructuredBuffer (TreeInstancer).</summary>
        public const string TreeInstance = "RealLight/Performance/TreeInstance";

        /// <summary>The game's prop shader (Light and Shade's port of it), each prop from a StructuredBuffer (PropInstancer).</summary>
        public const string PropInstance = "RealLight/Performance/PropInstance";

        private const string ResourcePrefix = "RealLight.Resources.reallight-performance-";
        private const string ResourceSuffix = ".bundle";

        private static Dictionary<string, Shader> _shaders;

        /// <summary>The bundle's compute shaders by asset name (GpuTreeCull), filled with the shaders.</summary>
        private static readonly Dictionary<string, ComputeShader> Computes = new Dictionary<string, ComputeShader>();

        /// <summary>The billboard trees from the GPU's choice (GpuTrees).</summary>
        public const string TreeBillboard = "RealLight/Performance/TreeBillboard";

        /// <summary>The named compute shader (its asset name, e.g. "GpuTreeCull"), or null; compute support checked.</summary>
        public static ComputeShader GetCompute(string name)
        {
            if (_shaders == null)
                _shaders = Load();
            ComputeShader cs;
            if (!Computes.TryGetValue(name, out cs) || cs == null)
            {
                Log.Warn("compute shader '" + name + "' is not in the bundle.");
                return null;
            }

            if (!SystemInfo.supportsComputeShaders)
            {
                Log.Warn("compute shaders are not supported here (" + SystemInfo.graphicsDeviceType + ")");
                return null;
            }

            return cs;
        }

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

        /// <summary>The named shader, or null if it is missing or unsupported here (said in the log).</summary>
        public static Shader Get(string shaderName)
        {
            if (_shaders == null)
                _shaders = Load();

            Shader shader;
            if (!_shaders.TryGetValue(shaderName, out shader) || shader == null)
            {
                Log.Warn("shader '" + shaderName + "' is not in the bundle.");
                return null;
            }

            if (!shader.isSupported)
            {
                Log.Warn("shader '" + shaderName + "' is not supported on this GPU/graphics API (" + SystemInfo.graphicsDeviceType + ", '" +
                         SystemInfo.graphicsDeviceName + "').");
                return null;
            }

            return shader;
        }

        private static Dictionary<string, Shader> Load()
        {
            var result = new Dictionary<string, Shader>();

            try
            {
                string name = BundleFor(Application.platform);
                if (name == null)
                {
                    Log.Warn("no shader bundle is built for the platform '" + Application.platform + "'; the instancing test cannot run.");
                    return result;
                }

                string resource = ResourcePrefix + name + ResourceSuffix;
                byte[] data = ReadResource(resource);
                if (data == null)
                {
                    Log.Warn("shader bundle '" + resource + "' is not embedded in this build (embedded: " +
                             string.Join(", ", Assembly.GetExecutingAssembly().GetManifestResourceNames()) +
                             "); the instancing test cannot run. Run build-performance-bundle.ps1" + (name == "win" ? "" : " -All") + ", then rebuild the mod.");
                    return result;
                }

                AssetBundle bundle = AssetBundle.LoadFromMemory(data);
                if (bundle == null)
                {
                    Log.Error("shader bundle '" + name + "' failed to load (built with a mismatched Unity version?).");
                    return result;
                }

                foreach (string asset in bundle.GetAllAssetNames())
                {
                    if (asset.EndsWith(".compute", StringComparison.OrdinalIgnoreCase))
                    {
                        ComputeShader cs = bundle.LoadAsset<ComputeShader>(asset);
                        if (cs != null)
                            Computes[cs.name] = cs;
                        continue;
                    }

                    if (!asset.EndsWith(".shader", StringComparison.OrdinalIgnoreCase))
                        continue;

                    Shader shader = bundle.LoadAsset<Shader>(asset);
                    if (shader != null)
                        result[shader.name] = shader;
                }

                bundle.Unload(false);

                string[] names = new string[result.Count];
                result.Keys.CopyTo(names, 0);
                Log.Msg("shader bundle loaded: " + name + " (" + data.Length + " bytes) for " + Application.platform + " on " +
                        SystemInfo.graphicsDeviceType + ": " + string.Join(", ", names));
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
