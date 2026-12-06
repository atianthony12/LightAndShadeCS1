using System.IO;
using RealLight.Performance;
using UnityEditor;
using UnityEngine;

/// <summary>
/// The mod's instancing check (RealLight\Performance\InstancingGpuCheck.cs, the very same file,
/// copied to Assets\PerformanceSim by tools\test-performance-instancing.ps1) run in the editor over the bundle that ships
/// (Bundles\win\reallight-performance) -- not over the project's shaders, which the editor compiles on demand
/// with every variant (ForestPainter's spike B did that, and so never saw what the game got).
/// Needs a graphics device (no -nographics):
///   Unity.exe -batchmode -quit -projectPath . -executeMethod PerformanceInstancingCheck.Run -logFile check-instancing.log
/// Prints "INSTANCING CHECK" lines; exit 0 when DrawMeshInstanced and DrawMeshInstancedIndirect
/// both work in Forward and in legacy deferred (the game's path), 1 otherwise.
/// </summary>
public static class PerformanceInstancingCheck
{
    private const string Bundle = "Bundles/win/reallight-performance";

    public static void Run()
    {
        bool ok = false;
        AssetBundle bundle = null;
        InstancingGpuCheck check = null;
        try
        {
            if (!File.Exists(Bundle))
            {
                Debug.Log("INSTANCING CHECK ERROR: " + Bundle + " not found (run build-bundle.ps1 first)");
                return;
            }

            Debug.Log("INSTANCING CHECK: device " + SystemInfo.graphicsDeviceType + " '" + SystemInfo.graphicsDeviceName + "', instancing " +
                      SystemInfo.supportsInstancing + ", compute " + SystemInfo.supportsComputeShaders + ", shader level " + SystemInfo.graphicsShaderLevel);

            bundle = AssetBundle.LoadFromFile(Bundle);
            if (bundle == null)
            {
                Debug.Log("INSTANCING CHECK ERROR: " + Bundle + " did not load");
                return;
            }

            Shader main = null, bare = null, indirect = null, tree = null;
            foreach (string asset in bundle.GetAllAssetNames())
            {
                if (!asset.EndsWith(".shader"))
                    continue;
                Shader s = bundle.LoadAsset<Shader>(asset);
                if (s == null)
                    continue;
                if (s.name == "RealLight/Performance/InstanceTest")
                    main = s;
                else if (s.name == "RealLight/Performance/InstanceTestBare")
                    bare = s;
                else if (s.name == "RealLight/Performance/InstanceTestIndirect")
                    indirect = s;
                else if (s.name == "RealLight/Performance/TreeInstance")
                    tree = s;
            }

            Debug.Log("INSTANCING CHECK: bundle holds " + string.Join(", ", bundle.GetAllAssetNames()));
            if (main == null || bare == null || indirect == null || tree == null)
            {
                Debug.Log("INSTANCING CHECK ERROR: a shader is missing from the bundle");
                return;
            }

            check = new InstancingGpuCheck(main, bare, indirect, tree, new[] { RenderingPath.DeferredLighting, RenderingPath.Forward },
                                           line => Debug.Log("INSTANCING CHECK: " + line));
            Debug.Log("INSTANCING CHECK: " + check.Setup);
            while (check.Step())
            {
            }

            InstancingGpuCheck.Case treeCase = check.Find(InstancingGpuCheck.Way.TreeIndirect, "DeferredLighting");
            ok = Works(check, InstancingGpuCheck.Way.Instanced) && Works(check, InstancingGpuCheck.Way.Indirect) && treeCase != null && treeCase.Works;
            InstancingGpuCheck.Case bareCase = check.Find(InstancingGpuCheck.Way.InstancedBare, "DeferredLighting");
            Debug.Log("INSTANCING CHECK: the shader without a material in the bundle: " + (bareCase != null ? bareCase.Verdict : "not run") +
                      (bareCase != null && !bareCase.Works ? " -> stripped variants explain ForestPainter's 2026-10-08 grass" : ""));
        }
        finally
        {
            if (check != null)
                check.Dispose();
            if (bundle != null)
                bundle.Unload(true);
            Debug.Log(ok ? "INSTANCING CHECK OK" : "INSTANCING CHECK FAILED");
            EditorApplication.Exit(ok ? 0 : 1);
        }
    }

    /// <summary>The way works in both camera paths, with their controls and empty frames as they should be.</summary>
    private static bool Works(InstancingGpuCheck check, InstancingGpuCheck.Way way)
    {
        foreach (string group in new[] { "DeferredLighting", "Forward" })
        {
            foreach (InstancingGpuCheck.Way must in new[] { InstancingGpuCheck.Way.Nothing, InstancingGpuCheck.Way.DrawMesh, InstancingGpuCheck.Way.NothingAfter, way })
            {
                InstancingGpuCheck.Case c = check.Find(must, group);
                if (c == null || !c.Works)
                    return false;
            }
        }

        return true;
    }
}
