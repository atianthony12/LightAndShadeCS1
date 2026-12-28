using System;
using System.Reflection;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Prints every error and warning Unity holds against the mod's shaders, and fails if there is
/// one or a shader has the wrong number of passes. A shader that does not compile still yields a
/// bundle and exit code 0 (the messages stay on the imported asset); this is the check that sees
/// it. build-bundle.ps1 runs it first:
///   Unity.exe -batchmode -nographics -quit -projectPath . -executeMethod ShaderCheck.Run
/// (Real Glass's check, with this mod's shaders.)
/// </summary>
public static class ShaderCheck
{
    /// <summary>Every shader the mod ships, and the passes each must have.</summary>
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

    // Sky: the sky, the disc through the clouds, the moon, the sun on the picture, the night sky and the navy night base (the Cinematic look's). SunShadows: one pass in each of its four subshaders (the engine picks one by its tag). Air: the
    // air on the picture as shown (an image effect since 10-24), the light shafts at half size and
    // their blur. Taa: the solver,
    // the history's start, the sharpening, the depth un-jittered for the see-through queue and its
    // writes into the depth buffer and back, the copy of the camera's depth bound back after the queue, and SMAA's edges, weights and blend. Indirect: the gather, the blur, the composite, the
    // bounce's history, the depth pyramid's first and further levels and the lighter gather. Atmosphere: Bruneton's precomputation, its sums and the slice copy. Glare:
    // down, up, onto the picture. Tone: the tone and the definition, the definition's mean at a
    // quarter size, its blur. SunGlare: the share of the sun seen (1 x 1, eased), the glare onto the picture, the share kept, the sun shafts' mask,
    // their two blurs, onto the picture, the mask kept and its copy into the history.
    // Lamps: the game's lamps, one pass as theirs. LampDepth: the depth's first blocks, the wider ones, both in one texture. Materials: the layer and the ground glint on the ground's stencil bit.
    // LightHalo: the halos round the game's lights, one pass as theirs.
    // Stars: the Milky Way and the stars (Lighting/StarOverlay.cs). Sunlit: the surfaces at half size, the factor, the factor onto the picture.
    private static readonly int[] Passes = { 7, 3, 1, 2, 1, 4, 1, 1, 1, 2, 1, 7, 4, 1, 10, 2, 10, 4, 14, 9, 1, 3, 1, 2, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3 };

    public static void Run()
    {
        bool failed = false;
        int index = -1;

        // Internal in 5.6: ShaderUtil.GetShaderErrors(Shader) -> ShaderError[] { message,
        // messageDetails, platform, file, line, warning }.
        MethodInfo getErrors = typeof(ShaderUtil).GetMethod("GetShaderErrors", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        MethodInfo hasError = typeof(ShaderUtil).GetMethod("ShaderHasError", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);

        foreach (string path in Shaders)
        {
            index++;
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
            if (shader == null)
            {
                Debug.Log("SHADER CHECK: " + path + " NOT FOUND");
                failed = true;
                continue;
            }

            int passes = new Material(shader).passCount;
            bool error = hasError != null && (bool)hasError.Invoke(null, new object[] { shader });
            Debug.Log("SHADER CHECK: " + shader.name + " passes=" + passes + " (wants " + Passes[index] + ") hasError=" + error +
                      " supported=" + shader.isSupported);
            if (passes != Passes[index])
            {
                Debug.Log("SHADER CHECK ERROR: " + shader.name + " has " + passes + " pass(es), not " + Passes[index]);
                failed = true;
            }

            if (getErrors != null)
            {
                var errors = getErrors.Invoke(null, new object[] { shader }) as Array;
                if (errors != null)
                {
                    foreach (object e in errors)
                    {
                        Type t = e.GetType();
                        string message = Field(t, e, "message");
                        string details = Field(t, e, "messageDetails");
                        string file = Field(t, e, "file");
                        string line = Field(t, e, "line");
                        string warning = Field(t, e, "warning");
                        Debug.Log("SHADER CHECK " + (warning == "1" ? "WARNING" : "ERROR") + ": " + shader.name + " " + file + ":" + line +
                                  " " + message + (string.IsNullOrEmpty(details) ? "" : " | " + details));
                        failed = true;
                    }
                }
            }

            if (error)
                failed = true;
        }

        Debug.Log(failed ? "SHADER CHECK FAILED" : "SHADER CHECK OK");
        EditorApplication.Exit(failed ? 1 : 0);
    }

    private static string Field(Type t, object o, string name)
    {
        FieldInfo f = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        object v = f != null ? f.GetValue(o) : null;
        return v != null ? v.ToString() : "";
    }
}
