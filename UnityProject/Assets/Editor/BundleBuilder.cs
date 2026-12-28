using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Builds the shader bundles the mod embeds: one per platform, because a bundle only holds
/// code for the graphics APIs of its build target (and the Mac's Metal can only come out of
/// a Mac-target build). Run headless:
///   Unity.exe -batchmode -nographics -quit -projectPath . -executeMethod BundleBuilder.Build
/// Needs the Mac and Linux Build Support modules of this exact editor version installed.
/// (Real Glass's builder, with this mod's names.)
/// </summary>
public static class BundleBuilder
{
    private const string OutputDir = "Bundles";
    private const string BundleName = "reallight";

    /// <summary>
    /// Every shader the mod ships. Add new ones here and nowhere else: build-bundle.ps1 reads
    /// this list out of this file and makes tools/bundle-apis.ps1 check every name in it.
    /// </summary>
    private static readonly string[] Shaders =
    {
        "Assets/RealLight/Sky.shader",
        "Assets/RealLight/Air.shader",
        "Assets/RealLight/Camera.shader",
        "Assets/RealLight/SkyLut.shader",
        "Assets/RealLight/Horizon.shader",
        "Assets/RealLight/SkyCover.shader",
        "Assets/RealLight/SkyLightCube.shader",
        "Assets/RealLight/CubeCopy.shader",
        "Assets/RealLight/Surface.shader",
        "Assets/RealLight/SunLight.shader",
        "Assets/RealLight/SunShadows.shader",
        "Assets/RealLight/Indirect.shader",
        "Assets/RealLight/Tone.shader",
        "Assets/RealLight/SkyReflection.shader",
        "Assets/RealLight/Taa.shader",
        "Assets/RealLight/Materials.shader",
        "Assets/RealLight/Atmosphere.shader",
        "Assets/RealLight/Glare.shader",
        "Assets/RealLight/Lens.shader",
        "Assets/RealLight/SunGlare.shader",
        "Assets/RealLight/Lamps.shader",
        "Assets/RealLight/LampDepth.shader",
        "Assets/RealLight/LightHalo.shader",
        "Assets/RealLight/Stars.shader",
        "Assets/RealLight/Sunlit.shader",
        "Assets/RealLight/BuildingSurface.shader",
        "Assets/RealLight/Ports/BuildingsGroupSurface.shader",
        "Assets/RealLight/Ports/BuildingBasementSurface.shader",
        "Assets/RealLight/Ports/BuildingNoBaseSurface.shader",
        "Assets/RealLight/Ports/VehicleDefaultSurface.shader",
        "Assets/RealLight/Ports/VehicleTrainSurface.shader",
        "Assets/RealLight/Ports/VehicleShipSurface.shader",
        "Assets/RealLight/Ports/VehicleAircraftSurface.shader",
        "Assets/RealLight/Ports/VehicleHelicopterSurface.shader",
        "Assets/RealLight/Ports/PropDefaultSurface.shader",
    };

    private struct Target
    {
        public string Name;
        public BuildTarget BuildTarget;
        public GraphicsDeviceType[] Apis;
    }

    /// <summary>The three bundles and the graphics APIs each carries ("reallight-win.bundle"...).</summary>
    private static readonly Target[] Targets =
    {
        new Target
        {
            Name = "win",
            BuildTarget = BuildTarget.StandaloneWindows64,
            Apis = new[] { GraphicsDeviceType.Direct3D11, GraphicsDeviceType.OpenGLCore },
        },
        new Target
        {
            Name = "linux",
            BuildTarget = BuildTarget.StandaloneLinux64,
            Apis = new[] { GraphicsDeviceType.OpenGLCore },
        },
        new Target
        {
            Name = "mac",
            BuildTarget = BuildTarget.StandaloneOSXUniversal,
            Apis = new[] { GraphicsDeviceType.Metal, GraphicsDeviceType.OpenGLCore },
        },
    };

    /// <summary>
    /// One UNCOMPRESSED bundle per target in Bundles/[name]/reallight, and that exact file is what
    /// ships: tools/bundle-apis.ps1 can only read an uncompressed bundle, and what it verifies
    /// must be the bytes that are embedded.
    /// </summary>
    public static void Build()
    {
        string only = null;
        string[] args = System.Environment.GetCommandLineArgs();
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "-bundleTargets")
                only = "," + args[i + 1] + ",";
        }

        foreach (Target target in Targets)
        {
            if (only != null && only.IndexOf("," + target.Name + ",", System.StringComparison.Ordinal) < 0)
                continue;
            if (!BuildOne(target))
            {
                EditorApplication.Exit(1);
                return;
            }
        }

        Debug.Log("BUNDLE BUILD ALL OK");
    }

    private static bool BuildOne(Target target)
    {
        PlayerSettings.SetUseDefaultGraphicsAPIs(target.BuildTarget, false);
        PlayerSettings.SetGraphicsAPIs(target.BuildTarget, target.Apis);

        GraphicsDeviceType[] readBack = PlayerSettings.GetGraphicsAPIs(target.BuildTarget);
        string list = "";
        for (int i = 0; i < readBack.Length; i++)
            list += (i > 0 ? ", " : "") + readBack[i];

        string dir = Path.Combine(OutputDir, target.Name);
        Directory.CreateDirectory(dir);

        AssetBundleBuild build = new AssetBundleBuild
        {
            assetBundleName = BundleName,
            assetNames = Shaders,
        };

        // Always rebuild: the incremental check only hashes the .shader files themselves, so an
        // edit confined to an include would yield a stale bundle (Volumetric Weather's lesson).
        AssetBundleManifest manifest = BuildPipeline.BuildAssetBundles(
            dir,
            new[] { build },
            BuildAssetBundleOptions.ForceRebuildAssetBundle | BuildAssetBundleOptions.UncompressedAssetBundle,
            target.BuildTarget);

        string what = "BUNDLE BUILD " + target.Name + " (" + target.BuildTarget + ", apis=[" + list + "])";

        if (manifest == null)
        {
            Debug.LogError(what + " FAILED");
            return false;
        }

        Debug.Log("BUNDLE BUILD OK: " + target.Name + " -> " + Path.Combine(dir, BundleName) + "  [" + what + "]");
        return true;
    }
}
