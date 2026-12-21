using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;

namespace RealLight.Lighting
{
    /// <summary>
    /// FSR 3.1's shaders from their own bundle in the DLL (build-fsr-bundle.ps1): Windows on Direct3D 11 only. Read at the first
    /// use, so that a player who never picks FSR never pays for it.
    /// </summary>
    public static class FsrShaders
    {
        private const string Resource = "RealLight.Resources.reallight-fsr-win.bundle";

        private static readonly Dictionary<string, ComputeShader> Computes = new Dictionary<string, ComputeShader>();
        private static Shader _inputs;
        private static bool _read;

        /// <summary>FSR can be offered here: Windows, Direct3D 11, compute shaders and every texture format its passes write.</summary>
        public static bool Offered
        {
            get
            {
                if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11 || !SystemInfo.supportsComputeShaders || SystemInfo.graphicsShaderLevel < 50)
                    return false;
                foreach (RenderTextureFormat f in Fsr.Formats)
                {
                    if (!SystemInfo.SupportsRenderTextureFormat(f))
                        return false;
                }

                return true;
            }
        }

        /// <summary>The shader that draws FSR's inputs, or null (said in the log).</summary>
        public static Shader Inputs
        {
            get
            {
                Read();
                return _inputs != null && _inputs.isSupported ? _inputs : null;
            }
        }

        public static ComputeShader Get(string name)
        {
            Read();
            ComputeShader shader;
            if (!Computes.TryGetValue(name, out shader) || shader == null)
                throw new InvalidOperationException("the FSR shader '" + name + "' is not in the DLL's bundle");
            return shader;
        }

        private static void Read()
        {
            if (_read)
                return;
            _read = true;
            byte[] data;
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(Resource))
            {
                if (stream == null)
                {
                    Log.Warn("anti-aliasing: FSR's shader bundle is not in this build (build-fsr-bundle.ps1)");
                    return;
                }

                data = new byte[stream.Length];
                for (int at = 0; at < data.Length;)
                {
                    int n = stream.Read(data, at, data.Length - at);
                    if (n <= 0)
                        break;
                    at += n;
                }
            }

            AssetBundle bundle = AssetBundle.LoadFromMemory(data);
            if (bundle == null)
            {
                Log.Error("anti-aliasing: FSR's shader bundle failed to load");
                return;
            }

            foreach (string asset in bundle.GetAllAssetNames())
            {
                if (asset.EndsWith(".compute", StringComparison.OrdinalIgnoreCase))
                {
                    ComputeShader shader = bundle.LoadAsset<ComputeShader>(asset);
                    if (shader != null)
                        Computes[shader.name] = shader;
                }
                else if (asset.EndsWith(".shader", StringComparison.OrdinalIgnoreCase))
                {
                    _inputs = bundle.LoadAsset<Shader>(asset);
                }
            }

            bundle.Unload(false);
            Log.Msg("anti-aliasing: FSR's shader bundle loaded (" + data.Length + " bytes, " + Computes.Count + " passes)");
        }
    }
}
