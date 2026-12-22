#!/bin/bash
# A small Unity 5.6 project holding only what FsrTest needs (it opens in seconds; the mod's own takes minutes to import).
#   bash tools/fsr/make-project.sh <an empty or earlier-made folder>
set -e
R="$(cd "$(dirname "$0")/../.." && pwd)"; P="$1/UnityProject"; L="$R/RealLight/Lighting"
mkdir -p "$P/Assets/Editor" "$P/Assets/RealLight" "$1/RealLight/Resources"
cp -r "$R/UnityProject/ProjectSettings" "$P/"
cp -r "$R/UnityProject/Assets/Fsr" "$P/Assets/"
# The passes for OpenGL and Metal, on whatever this editor runs.
if [ "$FSRT_PORTABLE" = 1 ]; then sed -i 's/^#if defined(SHADER_API_GLCORE) || defined(SHADER_API_METAL)/#if 1/' "$P/Assets/Fsr/ffx_fsr_unity_common.cginc"; fi
# Unity 5.6 does not see a change made in an included file alone: each pass carries its includes' hash, so that it compiles again.
H="$(cat $(find "$P/Assets/Fsr" -type f ! -name "*.compute" ! -name "*.meta" | sort) | sha256sum | cut -c1-16)"
for f in "$P"/Assets/Fsr/*.compute; do printf "\n// includes %s\n" "$H" >> "$f"; done
cp "$R"/UnityProject/Assets/RealLight/{Taa.shader,Smaa.cginc,SmaaUnity.cginc} "$P/Assets/RealLight/"
cp "$R"/UnityProject/Assets/Editor/{TaaShaderTest,TaaSynthetic,FsrBundleBuilder}.cs "$R"/tools/fsr/FsrTest.cs "$R"/tools/fsr/FsrTestUnlit.shader "$P/Assets/Editor/"
# The mod's own files. Its effect also runs outside play mode here, where Unity has only DestroyImmediate.
cp "$L"/{Fsr,FsrCheck,FsrShaders,RenderSize,VehicleMotion}.cs "$R/RealLight/Performance/ImtDecals.cs" "$R/tools/fsr/ModStubs.cs" "$P/Assets/"
sed -e 's/^    public sealed class TaaEffect/    [ExecuteInEditMode]\n&/' -e 's/\bDestroy(\([a-z_]\)/DestroyImmediate(\1/' "$L/TemporalAA.cs" > "$P/Assets/TemporalAA.cs"
# Simulate failed allocations only in the editor copies. The player has no test switch.
sed -i 's/if (!t.Create())/if (name == RealLight.Allocation.Fail || !t.Create())/' "$P"/Assets/{Fsr,TemporalAA}.cs
{ echo "namespace RealLight.Lighting { public static class Independence {"; grep -o "public const double Taa[^;]*;" "$L/Independence.cs"; echo "} }"; } > "$P/Assets/Independence.cs"
cp -r "$R/RealLight/Resources/Smaa" "$R/RealLight/Resources/reallight-fsr-win.bundle" "$1/RealLight/Resources/"
