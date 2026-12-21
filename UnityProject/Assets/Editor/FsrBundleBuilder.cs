using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// FSR 3.1's shaders as a bundle of their own (build-fsr-bundle.ps1), Windows and Direct3D 11 alone: its passes need nothing
/// else, and the other platforms' bundles stay as they were. Uncompressed, the very file that ships, as BundleBuilder's.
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

    public static void Build()
    {
        foreach (string file in Files)
            AssetDatabase.ImportAsset(file, ImportAssetOptions.ForceUpdate); // an edit in an include alone is not seen otherwise

        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, new[] { GraphicsDeviceType.Direct3D11 });
        Directory.CreateDirectory("Bundles/fsr-win");
        var build = new AssetBundleBuild { assetBundleName = "fsr", assetNames = Files };
        AssetBundleManifest manifest = BuildPipeline.BuildAssetBundles("Bundles/fsr-win", new[] { build },
            BuildAssetBundleOptions.ForceRebuildAssetBundle | BuildAssetBundleOptions.UncompressedAssetBundle, BuildTarget.StandaloneWindows64);
        if (manifest == null)
        {
            Debug.LogError("FSR BUNDLE FAILED");
            EditorApplication.Exit(1);
            return;
        }

        // Read back as the mod reads it: every file there, every pass with its kernel.
        AssetBundle bundle = AssetBundle.LoadFromFile("Bundles/fsr-win/fsr");
        int good = 0;
        foreach (string file in Files)
        {
            var compute = bundle.LoadAsset<ComputeShader>(file);
            bool ok = file.EndsWith(".compute") ? compute != null && compute.HasKernel("CS") : bundle.LoadAsset<Shader>(file) != null;
            good += ok ? 1 : 0;
            Debug.Log("FSR BUNDLE " + (ok ? "holds " : "MISSES ") + file);
        }

        bundle.Unload(true);
        if (good != Files.Length)
        {
            EditorApplication.Exit(1);
            return;
        }

        Debug.Log("FSR BUNDLE OK");
    }
}
