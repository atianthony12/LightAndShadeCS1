using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Builds the shader bundles the mod embeds (the instancing test's shaders). Run headless
/// (build-bundle.ps1 does, with its checks):
///   Unity.exe -batchmode -nographics -quit -projectPath . -executeMethod PerformanceBundleBuilder.Build [-bundleTargets win,linux,mac]
/// Windows only unless told otherwise (the author's rule, 2026-10-30: no Mac or Linux bundle
/// builds day to day; build-bundle.ps1 -All builds every platform for a release).
/// (The sister mods' builder, with this mod's names and the instanced material.)
/// </summary>
public static class PerformanceBundleBuilder
{
    private const string OutputDir = "Bundles";
    private const string BundleName = "reallight-performance";

    /// <summary>
    /// Every shader the mod ships. Add new ones here and nowhere else: build-bundle.ps1 reads
    /// this list out of this file and makes tools/bundle-apis.ps1 check every name in it.
    /// </summary>
    private static readonly string[] Shaders =
    {
        "Assets/Performance/Shaders/InstanceTest.shader",
        "Assets/Performance/Shaders/InstanceTestBare.shader",
        "Assets/Performance/Shaders/InstanceTestIndirect.shader",
        "Assets/Performance/Shaders/TreeInstance.shader",
        "Assets/Performance/Shaders/TreeBillboard.shader",
        "Assets/Performance/Shaders/PropInstance.shader",
    };

    /// <summary>The compute shaders (GpuTrees' culling): in the bundle too, not in the shader checks (bundle-apis reads shaders only).</summary>
    private static readonly string[] ComputeShaders =
    {
        "Assets/Performance/Shaders/GpuTreeCull.compute",
    };

    /// <summary>
    /// A material of InstanceTest.shader with instancing ON, built into the bundle beside it: Unity
    /// 5.6 strips a shader's INSTANCING_ON variants from a build unless an instanced material uses
    /// it ("Unity strips instancing variants if GPU Instancing is not enabled on any GameObject",
    /// the 5.6 manual). InstanceTestBare.shader gets none on purpose (the control).
    /// </summary>
    private const string InstancedMaterial = "Assets/Performance/InstanceTest.mat";

    /// <summary>InstanceTest.shader, the first of <see cref="Shaders"/> (not spelled out again: build-bundle.ps1 reads every quoted .shader path in this file as the list).</summary>
    private static string InstancedShader
    {
        get { return Shaders[0]; }
    }

    private struct Target
    {
        public string Name;
        public BuildTarget BuildTarget;
        public GraphicsDeviceType[] Apis;
    }

    /// <summary>
    /// The three bundles and the graphics APIs each carries. The names are the resource names
    /// ("reallight-performance-win.bundle"...) ShaderBundle picks from by Application.platform.
    /// </summary>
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
    /// One UNCOMPRESSED bundle per target in Bundles/[name]/reallight-performance, and that exact file is
    /// what ships: tools/bundle-apis.ps1 can only read an uncompressed bundle, and what it verifies
    /// must be the bytes that are embedded.
    /// </summary>
    public static void Build()
    {
        // "-bundleTargets win,linux,mac" builds those; without it, Windows alone.
        string only = ",win,";
        string[] args = System.Environment.GetCommandLineArgs();
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "-bundleTargets")
                only = "," + args[i + 1] + ",";
        }

        if (!MakeInstancedMaterial())
        {
            EditorApplication.Exit(1);
            return;
        }

        foreach (Target target in Targets)
        {
            if (only.IndexOf("," + target.Name + ",", System.StringComparison.Ordinal) < 0)
                continue;
            if (!BuildOne(target))
            {
                EditorApplication.Exit(1);
                return;
            }
        }

        Debug.Log("BUNDLE BUILD ALL OK");
    }

    private static bool MakeInstancedMaterial()
    {
        Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(InstancedShader);
        if (shader == null)
        {
            Debug.LogError("BUNDLE BUILD: " + InstancedShader + " not found");
            return false;
        }

        Material material = AssetDatabase.LoadAssetAtPath<Material>(InstancedMaterial);
        if (material == null)
        {
            material = new Material(shader);
            AssetDatabase.CreateAsset(material, InstancedMaterial);
        }

        material.shader = shader;
        material.enableInstancing = true;
        EditorUtility.SetDirty(material);
        AssetDatabase.SaveAssets();

        Material check = AssetDatabase.LoadAssetAtPath<Material>(InstancedMaterial);
        bool ok = check != null && check.enableInstancing && check.shader == shader;
        Debug.Log("BUNDLE BUILD: material " + InstancedMaterial + " shader=" + (check != null && check.shader != null ? check.shader.name : "?") +
                  " enableInstancing=" + (check != null && check.enableInstancing) + (ok ? "" : " ERROR"));
        return ok;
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

        string[] assets = new string[Shaders.Length + ComputeShaders.Length + 1];
        Shaders.CopyTo(assets, 0);
        ComputeShaders.CopyTo(assets, Shaders.Length);
        assets[assets.Length - 1] = InstancedMaterial;

        AssetBundleBuild build = new AssetBundleBuild
        {
            assetBundleName = BundleName,
            assetNames = assets,
        };

        // Always rebuild: the incremental check only hashes the .shader files themselves, so an
        // edit confined to an include would otherwise yield a byte-identical, stale bundle.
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
