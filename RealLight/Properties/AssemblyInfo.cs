using System.Reflection;
using System.Runtime.InteropServices;
using RealLight;

[assembly: AssemblyTitle("Light and Shade")]
[assembly: AssemblyDescription("Real daylight for Cities: Skylines: the sun, the light in the shade and the sky from the real air, each on its own slider. Requires Harmony.")]
[assembly: AssemblyProduct("LightAndShade")]
[assembly: ComVisible(false)]

// The release is Mod.Version; the wildcard fills the fourth part with the time of day
// (seconds / 2), which gives every build a distinct assembly identity -- what lets the
// game load a rebuilt DLL instead of the copy it already has cached. Paired with
// <Deterministic>false</Deterministic> in the .csproj -- it does nothing without it.
[assembly: AssemblyVersion(Mod.Version + ".*")]
[assembly: AssemblyInformationalVersion(Mod.Version)]

