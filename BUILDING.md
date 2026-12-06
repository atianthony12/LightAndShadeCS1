# Building Light and Shade

## What you need

- The .NET SDK (any recent one: the project targets `net35` through the
  `Microsoft.NETFramework.ReferenceAssemblies.net35` package, which it downloads).
- Cities: Skylines installed through Steam at the default path (the game's DLLs are referenced
  from `steamapps\common\Cities_Skylines\Cities_Data\Managed`, never copied).

- The panel is built with **ModsLibCS1**, a UI library kept as a git submodule at the repository
  root and compiled into the DLL with its sprite sheet. Clone with `git clone --recurse-submodules`,
  or run `git submodule update --init` after a plain clone; without it the build stops and says so.
  The tab icons are `RealLight/Resources/PanelIcons.lucide.txt`, drawn with
  `powershell -File ModsLibCS1\tools\make-icons.ps1 -Spec RealLight\Resources\PanelIcons.lucide.txt`.

- For the shaders only (the sky, the air, the picture): **Unity 5.6.6** at
  `C:\Program Files\Unity\Editor\Unity.exe` (with the Mac and Linux Build Support modules). The
  built bundles are in `RealLight/Resources` and tracked, so the mod builds without Unity.

## The shaders

```
.\build-bundle.ps1
```

after editing anything under `UnityProject\Assets`, then rebuild the mod. It asks Unity whether the
shader compiles (`ShaderCheck`), builds the three bundles (Windows: Direct3D 11 + OpenGL Core,
Linux: OpenGL Core, Mac: Metal + OpenGL Core), refuses to copy anything if Unity logged a shader
error or warning, and runs `tools\bundle-apis.ps1`: every shader must carry real code for every
graphics API of its platform (Unity leaves an EMPTY blob, with no error, for an API it cannot
compile for -- which is why every shader is `#pragma target 3.5`). `-Only win` builds one bundle.

In the public copy of this repository the shader bundles cannot be rebuilt: the bundle build needs
shader sources that copy leaves out (see "About this repository" in the README). The mod itself
builds from the tracked bundles, and the tests of the left-out shaders do not run there.

```
powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-sky-shader.ps1
```

draws the sky shader in Unity 5.6 the way the mod draws it and compares every pixel it reads back
with the mod's own model of the sky (within 1%), and checks it leaves geometry alone.

```
powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-picture-shader.ps1
```

does the same for the picture (colors blitted through it as the game's tonemapper would, against
`Picture.Apply`, within 0.002) and the air (black boxes at 2 and 8 km under a legacy-deferred HDR
camera, against the horizon sky x (1 - `Air.Transmittance`), within 2%; a sky pixel left alone).

```
powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-lut-shader.ps1
```

runs the LUT shader (the game's color LUT on the city, not on the sky) as the game's
`ColorCorrectionLut` runs it, with a LUT that trilinear filtering reproduces exactly, and checks a
box against the game's own LUT formula (square root, the LUT, squared back) and the sky graded,
untouched and half way at the three bypass levels (within 0.5%).

## The mod

```
dotnet build RealLight/RealLight.csproj
```

builds and deploys `LightAndShade.dll`, `UnifiedUILib.dll`, `CitiesHarmony.API.dll` and
`THIRD-PARTY-NOTICES.md` to `%LOCALAPPDATA%\Colossal Order\Cities_Skylines\Addons\Mods\LightAndShade`
(never the PDB). To build without deploying, add `-p:Deploy=false`; to deploy somewhere else,
`-p:ModsDir=<folder>`. The deployed DLL can only be swapped while the game is not running.

Every build gets a new assembly version (`AssemblyVersion(Mod.Version + ".*")` with
`<Deterministic>false</Deterministic>`), which is what lets the game load a rebuilt DLL. The
project prepares its resources (the icon, the language files) before every compile.

The icon, `RealLight/Resources/LightIcon.png`, is drawn by `tools\make-icon.ps1`.

## Checking changes without the game

```
powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-light.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-settings.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-localization.ps1
```

`test-light` checks the light model on the built DLL (`-Dll <path>` for another one): the
daylight against what real clear-sky daylight does, Unity's ambient mix and color conversions
against an editor probe, one frame at every sun height with the defaults (printed as a table), and
that every slider moves what it says and nothing else. `test-settings` checks the settings file's
format and every slider's default against its range. `test-localization` checks the language file
against the code, both ways.

## Reading the game

`tools\ilscan.ps1` is an IL "find usages" for the game's assemblies (what a method really does,
not just its signature); `tools\shaderdump.ps1` disassembles one of the game's own compiled
shaders.
