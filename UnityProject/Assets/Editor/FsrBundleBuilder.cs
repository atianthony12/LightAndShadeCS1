using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// FSR 3.1's shaders as bundles of their own (build-fsr-bundle.ps1): Windows on Direct3D 11, and with FSR_BUNDLES=win,linux,mac Linux on
/// OpenGL and the Mac on Metal, whose passes take two more files (Assets/Fsr/ffx_fsr_unity_common.cginc says why). Uncompressed,
/// the very files that ship, as BundleBuilder's.
/// </summary>
public static class FsrBundleBuilder
{
    public static readonly string[] Files =
    {
        "Assets/Fsr/FsrInputs.shader",
        "Assets/Fsr/FsrPrepareInputs.compute",
        "Assets/Fsr/FsrLumaPyramid.compute",
        "Assets/Fsr/FsrShadingChangePyramid.compute",
        "Assets/Fsr/FsrShadingChange.compute",
        "Assets/Fsr/FsrPrepareReactivity.compute",
        "Assets/Fsr/FsrLumaInstability.compute",
        "Assets/Fsr/FsrAccumulate.compute",
    };

    /// <summary>Only in the Linux and Mac bundles.</summary>
    public static readonly string[] MoreFiles =
    {
        "Assets/Fsr/FsrClearDepth.compute",
        "Assets/Fsr/FsrLumaAverage.compute",
    };

    public static string[] PortableFiles
    {
        get
        {
            var all = new List<string>(Files);
            all.AddRange(MoreFiles);
            return all.ToArray();
        }
    }

    public static void Build()
    {
        foreach (string file in PortableFiles)
            AssetDatabase.ImportAsset(file, ImportAssetOptions.ForceUpdate); // an edit in an include alone is not seen otherwise

        string wanted = Environment.GetEnvironmentVariable("FSR_BUNDLES");
        bool good = true;
        foreach (string name in (string.IsNullOrEmpty(wanted) ? "win" : wanted).Split(','))
        {
            good &= name == "win" ? One(name, BuildTarget.StandaloneWindows64, GraphicsDeviceType.Direct3D11, Files)
                : name == "linux" ? One(name, BuildTarget.StandaloneLinux64, GraphicsDeviceType.OpenGLCore, PortableFiles)
                : name == "mac" && One(name, BuildTarget.StandaloneOSXUniversal, GraphicsDeviceType.Metal, PortableFiles);
        }

        if (!good)
        {
            EditorApplication.Exit(1);
            return;
        }

        Debug.Log("FSR BUNDLE OK");
    }

    private static bool One(string name, BuildTarget target, GraphicsDeviceType api, string[] files)
    {
        string folder = "Bundles/fsr-" + name;
        PlayerSettings.SetUseDefaultGraphicsAPIs(target, false);
        PlayerSettings.SetGraphicsAPIs(target, new[] { api });
        Directory.CreateDirectory(folder);
        var build = new AssetBundleBuild { assetBundleName = "fsr", assetNames = files };
        AssetBundleManifest manifest = BuildPipeline.BuildAssetBundles(folder, new[] { build },
            BuildAssetBundleOptions.ForceRebuildAssetBundle | BuildAssetBundleOptions.UncompressedAssetBundle, target);
        if (manifest == null)
        {
            Debug.LogError("FSR BUNDLE FAILED " + name);
            return false;
        }

        // Read back as the mod reads it: every file there, every pass with its kernel. Another platform's kernels do not open here:
        // for those the file alone is asked for (build-fsr-bundle.ps1 counts the programs in it).
        AssetBundle bundle = AssetBundle.LoadFromFile(folder + "/fsr");
        int good = 0;
        foreach (string file in files)
        {
            var compute = bundle.LoadAsset<ComputeShader>(file);
            bool ok = file.EndsWith(".compute") ? compute != null && (name != "win" || compute.HasKernel("CS")) : bundle.LoadAsset<Shader>(file) != null;
            good += ok ? 1 : 0;
            Debug.Log("FSR BUNDLE " + name + (ok ? " holds " : " MISSES ") + file);
        }

        bundle.Unload(true);
        return good == files.Length;
    }
}
