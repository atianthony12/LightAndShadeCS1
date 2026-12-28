# The light bench: the game's way of lighting a city (Unity 5.6's legacy deferred lighting and
# the game's building shader, UnityProject\Assets\Bench) lit three ways at the capture's stops,
# the sun at -8..25 degrees rising and setting and noon, in numbers:
#
#   game     the game alone: its sun and ambient (Lighting\GameLight.cs, DayNightProperties from
#            the IL) with Render It!'s profile, Render It!'s shadow strength;
#   current  what the author's game draws now: the game's sun, Light and Shade's shade on the game's
#            sun's scale (held below 10 degrees, as LightController does), the shadows following
#            the sun;
#   real     Light and Shade's sun as well (the daylight model, Scope.Sun's light), the whole day on one
#            scale -- the game's noon sun's -- so only its shape through the day differs;
#   proposed current, but the sun as DLSS 5's light asks (tools\dlss5-targets.ps1, its tone
#            curve apart): the game's sun's colour, its strength Light and Shade's sun's on the game's
#            noon scale but never under -SunFloor (half) of the game's, nor over the game's;
#   colour   proposed, the sun's colour Light and Shade's physical sun's, held below 10 degrees at its
#            colour there: what the mod draws with "Sun by its height" on (both through the mod's
#            own Lighting\SunCurve.cs).
#
#   dotnet build RealLight/RealLight.csproj -p:Deploy=false
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\bench.ps1 [-Systems game,current,real] [-Look 'am+02.0','noon']
#
# The engine's two passes for the sun, -Passes: Unity's own ('builtin'), Light and Shade's with their
# changes off ('copy': must read as Unity's, tools\test-light-passes.ps1) or as the mod sets them
# ('real': Lighting\LightPasses.cs). The scene casts its shadows as the game's buildings do (Unity's
# bias x5, no normal offset) with the sun's bias as Render It! leaves it.
#
# The shade, -Shade: the trilight's three colours ('trilight'), or the ambient probe of "Shade by
# direction" (Lighting\AmbientProbe.cs) with no direction ('probe0': must read as the trilight,
# tools\test-shade-probe.ps1) or as the mod draws it ('probe'). The game system keeps its trilight.
#
# Each probe is a white surface, so what the bench reads (linear, before any image effect) is
# the light it gets. The open probes are also checked against the formula the game's shader
# applies, ambient(normal) + sun x N.L (x (1 - shadow strength) in a shadow): the bench is the
# engine only if they agree. Results: <Out>\<system>.tsv.

param(
    [string[]]$Systems = @('game', 'current', 'real'),
    [string[]]$Look = @(),
    # The game's hour before a capture (its log: "the hour was 10.71"): the follow scale held at
    # the first stops is that hour's, as in the capture. Default: the evening's last.
    [double]$HeldFrom = [double]::NaN,
    # A capture folder: its own stops (capture.tsv's clock hours, in its order) instead of the
    # plan's; the results then go to <Out>\<the capture's name>.
    [string]$Capture = '',
    # Render It!'s sun intensity when the capture was taken, if not the profile's now (10-22/23: 6.8).
    [double]$SunIntensity = [double]::NaN,
    # Render It!'s profile by name (the captures': 'REAL Light'); default the active one.
    [string]$RenderItProfile = '',
    # The 'proposed' and 'colour' systems' least sun, a share of the game's; default the author's
    # "Sun at a low height" (LightAndShade.xml's LowSun, else 50%).
    [double]$SunFloor = [double]::NaN,
    # The lighting pass and shadow collector: 'builtin' (Unity's), 'copy' (Light and Shade's with its
    # switches off: must read as Unity's) or 'real' (Light and Shade's, as the mod draws).
    [string]$Passes = 'builtin',
    # The shade: 'trilight', 'probe0' (the probe with no direction) or 'probe' (as the mod draws it).
    [string]$Shade = 'trilight',
    # The shade by pixel (Lighting\IndirectLight.cs, Assets\RealLight\Indirect.shader): 'off', 'on',
    # or 'debug' (the world position / 1000 in its place: checks the shader's reconstruction). Read
    # from game-like views (-ViewSize), each drawn without and with it.
    [string]$Indirect = 'off', [int]$IndirectDebug = 1,
    # Its reach (m), most reach on screen (a share of the picture's height), least rise over a
    # surface (sine) -- default the mod's (IndirectLight) -- and strength.
    [double]$Reach = [double]::NaN, [double]$ReachScreen = [double]::NaN, [double]$Rise = [double]::NaN, [double]$IndirectStrength = 1.0,
    # ... and how deep behind what the screen shows a surface is taken to be (m along the view; the
    # visibility bitmask; 1e6 = the horizon, infinitely thick): a solid one, and a thin one (the
    # normals' alpha 0: the game's trees, the bench's tree); default the mod's.
    [double]$Thickness = [double]::NaN, [double]$ThinThickness = [double]::NaN,
    # ... and an overhang's (a solid surface over 1 m above the city's height field: signs, decks, props; needs
    # -City; 0 = off, every solid surface -Thickness deep, as before 2026-11-19). Default 0: the old scores.
    [double]$OverhangDepth = 0.0,
    # The bounce's real colour (step 11b): each view drawn -Bounce frames on with the last frame's
    # picture (columns h1_ the first, hp_ the one before last, hn_ the last), and with -BounceMove
    # once more through a last frame's camera that many metres to the side (m1_). -BenchAlbedo
    # 'guess': walls and ground in the albedos the shade by pixel guesses (LightFrame's wall colour x
    # WallAlbedo, the author's ground) in place of white, or 'wall,ground' in grey; -Sunward 'r,g,b': the canyon's sun-facing
    # row in its own colour. The probes' readings are divided by their albedo (the light again).
    [int]$Bounce = 0, [double]$BounceMove = 0.0, [string]$BenchAlbedo = 'white', [string]$Sunward = '',
    # The albedos the shade by pixel guesses for what it cannot read off the screen: 'model' (the
    # mod's: LightFrame's wall colour x WallAlbedo, the ground's slider) or 'scene' (the bench's own
    # surfaces: the light model held apart from the guess, as against Unreal).
    [string]$GuessAlbedo = 'model',
    # The sun (and the aureole) on the faces the shade by pixel cannot see -- a row's sunlit face seen
    # from behind -- by the city's shadow heights (1, the mod's) or the shade alone there (0).
    [int]$UnseenSun = 1,
    # The bent normal's share of the shade by pixel's change (0 = off, the gather takes none) and its
    # variant (0: the probe's step from the normal to the bent normal; 1: times the open share).
    [double]$Bent = 0.0, [int]$BentVariant = 0,
    # ... then -BounceNaN frames with a NaN drawn over a few pixels after the final pass (a bad
    # pixel from any shader), the picture's NaN / infinite pixels each frame in <system><Tag>-nan.tsv.
    [int]$BounceNaN = 0,
    # A tree in the yard and the ground behind it (and off to its side) as extra view probes, every
    # view probe's hidden share by ray casts in <system><Tag>-truth.tsv (with -Indirect debug
    # -IndirectDebug 2 the views read the shade by pixel's own hidden share: test-shade-halo).
    [switch]$Halo,
    # A building with a recessed ground floor under an overhang and a sign's letters off its wall, as
    # view probes (f-*): the shadows a recess and a sign make.
    [switch]$Facade,
    # The shade by pixel's gather and blur at half size each way (the Medium preset).
    [switch]$IndirectHalf,
    # ... and by the lighter gather, 2 slices for 4 and 4 city directions for 8 (ShadeByPixelSlices 2, the Medium preset).
    [switch]$IndirectLight,
    # The faster gather's depth pyramid (the row ShadeByPixelFast): its far steps read a coarse level of the
    # depth; -DepthMipBias forces the levels coarser by that many (the error as a curve: 0, 1, 2).
    [switch]$DepthMips, [double]$DepthMipBias = 0.0,
    # The gather's noise: each view also drawn -NoiseFrames times with the pattern turned by the frame
    # (_RLNoiseFrame 0..n-1), the light over the picture's centre quarter written into -NoiseDir.
    [int]$NoiseFrames = 0, [string]$NoiseDir = '',
    # ... and with -Bounce, the pattern turned each frame of the bounce's frames (the mod under its TAA).
    [switch]$NoiseMoves,
    # The city as a height field (step 11d) from the bench's scene (ray casts down; the mod's own
    # HeightMap from -Dll for the sun's shadow heights): -City with what it is used for -- -CitySky 1
    # the sky hidden beyond the screen (the shade by pixel), -CityShadows 1 the shadows past the
    # shadow distance, -CityShafts the light shafts' share. Every view probe's hidden share by ray
    # casts out to 400 m in <system><Tag>-truthfar.tsv.
    [switch]$City, [int]$CitySky = 0, [int]$CityShadows = 0, [double]$CityShafts = 0.0,
    [string]$ViewSize = '1920x1080',
    # 'real' passes: the receiver moved this many shadow-map texels along its normal (x the sine
    # of the sun's angle to it; default the mod's, LightPasses.ShadowOffset), and compared along
    # its own plane (1) or not (0).
    [double]$ShadowOffset = [double]::NaN,
    [int]$ShadowPlane = 1,
    # 'real' passes: contact shadows (SunShadows.shader) -- their reach (a share of the picture's
    # height; 0 off), thickness (a share of the depth) and the share of the reach they fade over at
    # its end; default the mod's (LightPasses). -ContactViews <stride>: the sun's mask in game-like
    # views (the yard of small casters, the tower, the canyon) against ray casts every <stride>
    # pixels, written to <system><Tag>-contact.tsv (tools\test-contact-shadows.ps1).
    [double]$ContactReach = [double]::NaN, [double]$ContactThickness = [double]::NaN, [double]$ContactFade = [double]::NaN,
    # ... and its steps: how many, and their spacing (the step's share of the reach goes as its
    # number ^ this: 1 even, 2 dense near the receiver).
    [double]$ContactSteps = [double]::NaN, [double]$ContactSpacing = [double]::NaN,
    [int]$ContactViews = 0,
    # 'real' passes: soft shadows (SunShadows.shader's blocker search + disk), the light's size as a share
    # of the real sun's (0 off: Unity's 5x5 alone); default the mod's (Settings.Defaults.SoftShadows).
    [double]$SoftShadows = [double]::NaN,
    # 'real' passes: light through leaves (SunLight.shader), a share of LightPasses' (0 off).
    [double]$LeafGlow = [double]::NaN,
    # Only these stops (labels; default every one).
    [string[]]$OnlyStops = @(),
    # 'real' passes, for looking into the collector: 1 its margin toward the light (metres / 4),
    # 2 the share of its taps lit, in place of the shadow.
    [int]$ShadowDebug = 0,
    # The sun's shadow bias; default as in the game: Render It!'s row when it is on, else the
    # game's own formula for the shadow distance (DayNightProperties.UpdateLighting).
    [double]$ShadowBias = [double]::NaN,
    # The game's shadow distance (its log's "passes:" line: 1.9 km close in, to 9.5 km zoomed
    # out; CameraController sets it from the camera's height) and the sun's shadow atlas (Very
    # High on a full-HD screen or larger: 4096, 2048 a cascade; Unity sizes it from the target,
    # and the bench's 16-pixel probes would get a tiny one).
    [double]$ShadowDistance = 2000,
    [int]$ShadowResolution = 4096,
    # The four cascades' ends as shares of the shadow distance ('a,b,c'); default the editor's.
    [string]$CascadeSplit = '',
    # The sun's shadow strength in place of Render It!'s profile's (1: no sun in a shadow, the
    # physical one tools\ue-bench.ps1 compares with the path tracer).
    [double]$ShadowStrength = [double]::NaN,
    # 'real' passes: the share of the sky round the sun drawn as its own light through the sun's
    # shadow and taken out of the shade (LightParams.AureoleLight); default the mod's
    # (LightFrame.AureoleShadowed).
    [double]$AureoleLight = [double]::NaN,
    # ... through its own soft shadow (the collector's green, LightPasses.AureoleDiameter) or the sun's.
    [int]$AureoleSoft = 1,
    # ... its width (the light's, radians) and widest disk (texels, radius); default the mod's.
    [double]$AureoleWidth = [double]::NaN, [double]$AureoleTexels = [double]::NaN,
    # The sun spread by cloud (_RLWideSun): the share of it, the cone's half angle (degrees), how far a
    # surface hides it and how deep one counts in the shade by pixel (metres).
    [double]$WideSun = 0.0, [double]$WideAngle = 30.0, [double]$WideReach = 3.0, [double]$WideDepth = 1.5,
    # Creases in sunlight (the row SunCreases, _RLGatherSun): the share of the sun the shade by pixel lets
    # close surfaces hide under any sky -- the larger of it and -WideSun, in the same cone; the lighting
    # pass keeps -WideSun alone. 0 off (the mod's default).
    [double]$SunCreases = 0.0,
    # The assets' specular maps, 'wall,ground,sunward' (s = 1 - _XYSMap.b; the game's final pass takes
    # 0.5 s of the light buffer's alpha): what the lighting pass writes there shown by material.
    # Empty: matte, as the bench has always been.
    [string]$Gloss = '',
    # 'real' passes with -Shade probe: the highlight by material (Lighting\Shine.cs) in the alpha,
    # 'strength,roughness'; empty: Unity's own Blinn (exponent 128), as the game has it today. With
    # -Indirect on, each view point's expected highlight in <system><Tag>-shine.tsv (tools\test-shine.ps1).
    [string]$Shine = '',
    # With -Indirect on: the open ground also from a low camera toward the sun and away (LightBench.GlossViews).
    [switch]$GlossViews,
    # With -Indirect on: the swatches, matte to polished (LightBench.BuildSwatches; roughness in the
    # normals' alpha), and -MatLayer the material layer over the views: none, uniform (one roughness
    # and strength everywhere, -MatUniform 'roughness,strength', as the game today) or pixel (each
    # surface's own). PROTOTYPE: drawn from the Assets folder, not the mod's bundle.
    [switch]$Swatches,
    [string]$MatLayer = 'none',
    [string]$MatUniform = '1,0.15',
    # Appended to each system's table name (several pass choices side by side).
    [string]$Tag = '',
    [string]$Out = (Join-Path $env:LOCALAPPDATA "RealLight bench"),
    [string]$Dll = (Join-Path $PSScriptRoot "..\RealLight\bin\Debug\LightAndShade.dll"),
    [string]$Unity = "C:\Program Files\Unity\Editor\Unity.exe",
    # Render It!'s profiles in its own layout: the 'REAL Light' one kept here (the game's
    # RenderItConfig.xml next to Cities.exe no longer has it).
    [string]$RenderIt = (Join-Path $PSScriptRoot "renderit-real-light.xml"),
    [string]$Settings = (Join-Path $env:LOCALAPPDATA "Colossal Order\Cities_Skylines\LightAndShade.xml")
)
. (Join-Path $PSScriptRoot "unity-api.ps1")

# powershell -File hands a list over as one string: "a,b".
$Systems = @($Systems | ForEach-Object { $_ -split ',' } | Where-Object { $_ })
$Look = @($Look | ForEach-Object { $_ -split ',' } | Where-Object { $_ })
$OnlyStops = @($OnlyStops | ForEach-Object { $_ -split ',' } | Where-Object { $_ })

$managed = "C:\Program Files (x86)\Steam\steamapps\common\Cities_Skylines\Cities_Data\Managed"
# ($env:REALLIGHT_BENCH_PROJECT: a copy of the project, so that several benches can run at once.)
$project = if ($env:REALLIGHT_BENCH_PROJECT) { $env:REALLIGHT_BENCH_PROJECT } else { Join-Path $PSScriptRoot "..\UnityProject" }
[void][System.Reflection.Assembly]::LoadFrom("$managed\UnityEngine.dll")
$asm = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($Dll))
function T([string]$name) { return $asm.GetType($name, $true) }
$rgbType = T 'RealLight.Lighting.Rgb'
$spaceType = T 'RealLight.Lighting.ColourSpace'
$mixType = T 'RealLight.Lighting.AmbientMix'
$tableType = T 'RealLight.Lighting.DaylightTable'
$frameType = T 'RealLight.Lighting.LightFrame'
$probeType = T 'RealLight.Lighting.AmbientProbe'
$paramsType = T 'RealLight.Lighting.LightParams'
$gradientType = T 'RealLight.Lighting.GameGradient'
$inputsType = T 'RealLight.Lighting.GameLightInputs'
$gameType = T 'RealLight.Lighting.GameLight'
$shadowsType = T 'RealLight.Lighting.SunShadows'
$curveType = T 'RealLight.Lighting.SunCurve'
$sunType = T 'RealLight.Capture.GameSun'
$planType = T 'RealLight.Capture.CapturePlan'
$inv = [System.Globalization.CultureInfo]::InvariantCulture
function N([double]$v) { return $v.ToString("R", $inv) }
function Rgb([double]$r, [double]$g, [double]$b) { return [Activator]::CreateInstance($rgbType, [object[]]@($r, $g, $b)) }
function NewRgb { return [Activator]::CreateInstance($rgbType) }

# ---- the inputs ------------------------------------------------------------------------------

# The game as the capture of 2026-10-24 had it (tools\test-game-light.ps1 checks this against its
# log): DayNightProperties' scalars, Render It!'s profile (its sun intensity and gradients).
$latitude = 39.0
$game = [Activator]::CreateInstance($inputsType)
$game.Latitude = $latitude
$game.SunIntensity = 6.5; $game.Exposure = 0.681; $game.Rayleigh = 1.854
$game.TintR = 0.09; $game.TintG = 0.21; $game.TintB = 0.86
$renderItShadow = 0.8
$renderItMoonShadow = 0.94
$renderItBias = [double]::NaN
if (Test-Path $RenderIt) {
    $rip = ([xml](Get-Content $RenderIt -Raw)).ModConfig.Profiles.Profile |
        Where-Object { if ($RenderItProfile) { $_.Name -eq $RenderItProfile } else { $_.Active -eq 'true' } } | Select-Object -First 1
    if ($RenderItProfile -and -not $rip) { throw "no Render It! profile '$RenderItProfile' in $RenderIt" }
    if ($rip) {
        $game.SunIntensity = [double]::Parse($rip.SunIntensity, $inv)
        $renderItShadow = [double]::Parse($rip.SunShadowStrength, $inv)
        if ($rip.MoonIntensity) { $game.MoonIntensity = [double]::Parse($rip.MoonIntensity, $inv) }
        if ($rip.MoonShadowStrength) { $renderItMoonShadow = [double]::Parse($rip.MoonShadowStrength, $inv) }
        if ($rip.SunShadowBiasEnabled -eq 'true') { $renderItBias = [double]::Parse($rip.SunShadowBias, $inv) }
        if (-not [double]::IsNaN($ShadowStrength)) { $renderItShadow = $ShadowStrength }
        foreach ($pair in @(@('LightColors', 'LightColour'), @('SkyColors', 'SkyColour'), @('EquatorColors', 'EquatorColour'), @('GroundColors', 'GroundColour'))) {
            $g = [Activator]::CreateInstance($gradientType)
            foreach ($k in $rip.($pair[0]).TimedColor) { [void]$g.Add32([double]::Parse($k.Time, $inv), [int]$k.Red, [int]$k.Green, [int]$k.Blue) }
            $game.($pair[1]) = $g
        }
        Write-Host ("game: Render It!'s profile '{0}': sun intensity {1}, shadow strength {2}, gradients {3}/{4}/{5}/{6} keys (its ambient ones are NOT what the game had: tools\test-game-light.ps1)" -f `
            $rip.Name, $game.SunIntensity, $renderItShadow, $game.LightColour.Count, $game.SkyColour.Count, $game.EquatorColour.Count, $game.GroundColour.Count)
    }
}

if (-not [double]::IsNaN($SunIntensity)) {
    $game.SunIntensity = $SunIntensity
    Write-Host "game: sun intensity $SunIntensity (given)"
}

# The sun's shadow bias as the game ends up with it: the game's formula (4 cascades), then Render
# It!'s postfix on UpdateLighting writes its row over it when that row is on.
if ([double]::IsNaN($ShadowBias)) {
    $sd = $ShadowDistance * 5e-5
    $ShadowBias = if (-not [double]::IsNaN($renderItBias)) { $renderItBias } else { [Math]::Max(0.01, $sd * (1.2 - $sd) - 0.01) }
}
$passFiles = switch ($Passes) {
    'builtin' { @('builtin', 'builtin') }
    { $_ -in 'copy', 'real' } { @('Assets/RealLight/SunLight.shader', 'Assets/RealLight/SunShadows.shader') }
    default { throw "-Passes is builtin, copy or real" }
}
$passOn = if ($Passes -eq 'real') { 1 } else { 0 }
$passesType = T 'RealLight.Lighting.LightPasses'
if ([double]::IsNaN($ShadowOffset)) { $ShadowOffset = [double]$passesType.GetField('ShadowOffset').GetRawConstantValue() }
if ([double]::IsNaN($ContactReach)) { $ContactReach = [double]$passesType.GetField('ContactReach').GetRawConstantValue() }
if ([double]::IsNaN($ContactThickness)) { $ContactThickness = [double]$passesType.GetField('ContactThickness').GetRawConstantValue() }
if ([double]::IsNaN($ContactFade)) { $ContactFade = [double]$passesType.GetField('ContactFade').GetRawConstantValue() }
if ([double]::IsNaN($ContactSteps)) { $ContactSteps = [double]$passesType.GetField('ContactSteps').GetRawConstantValue() }
if ([double]::IsNaN($ContactSpacing)) { $ContactSpacing = [double]$passesType.GetField('ContactSpacing').GetRawConstantValue() }
$defaultsType = T 'RealLight.Settings+Defaults'
if ([double]::IsNaN($SoftShadows)) { $SoftShadows = [double]$defaultsType.GetField('SoftShadows').GetRawConstantValue() }
if ([double]::IsNaN($LeafGlow)) { $LeafGlow = [double]$defaultsType.GetField('LeafGlow').GetRawConstantValue() }
$sunDiameter = [double]$passesType.GetField('SunDiameter').GetRawConstantValue()
$penumbraMost = [double]$passesType.GetField('PenumbraMostTexels').GetRawConstantValue()
$penumbraFrom = [double]$passesType.GetField('PenumbraFrom').GetRawConstantValue()
$penumbraFloor = [double]$passesType.GetField('PenumbraFloor').GetRawConstantValue()
$indirectType = T 'RealLight.Lighting.IndirectLight'
if ([double]::IsNaN($Reach)) { $Reach = [double]$indirectType.GetField('Reach').GetRawConstantValue() }
if ([double]::IsNaN($ReachScreen)) { $ReachScreen = [double]$indirectType.GetField('ReachScreen').GetRawConstantValue() }
if ([double]::IsNaN($Rise)) { $Rise = [double]$indirectType.GetField('Rise').GetRawConstantValue() }
if ([double]::IsNaN($Thickness)) { $Thickness = [double]$indirectType.GetField('Thickness').GetRawConstantValue() }
if ([double]::IsNaN($ThinThickness)) { $ThinThickness = [double]$indirectType.GetField('ThinThickness').GetRawConstantValue() }
Write-Host ("shadows: distance {0} m, the sun's bias {1} ({2}); passes {3}{4}" -f $ShadowDistance, $ShadowBias,
    $(if (-not [double]::IsNaN($renderItBias)) { "Render It!'s row" } else { "the game's formula" }), $Passes,
    $(if ($Passes -eq 'real') { ", receiver offset $ShadowOffset texel(s), soft shadows " + ($SoftShadows * 100) + "%, leaves " + ($LeafGlow * 100) + "%, contact shadows " + $(if ($ContactReach -gt 0) { "reach $ContactReach of the height in $ContactSteps steps (spacing ^$ContactSpacing), thickness $ContactThickness of the depth, fading over $ContactFade" } else { "off" }) } else { "" }))

# Light and Shade's settings, the author's (LightAndShade.xml stores percentages).
$p = [Activator]::CreateInstance($paramsType)
$lowSun = 0.7
$floor = 0.5
if (Test-Path $Settings) {
    $x = [xml](Get-Content $Settings -Raw)
    function Setting([string]$name, [double]$fallback) {
        $node = $x.SelectSingleNode("//$name")
        if ($node -and $node.InnerText -match '^-?[0-9.]+$') { return [double]::Parse($node.InnerText, $inv) } else { return $fallback }
    }
    $p.ShadeFill = (Setting 'ShadeFill' 100) / 100
    $p.GroundAlbedo = (Setting 'GroundBounce' 15) / 100
    $p.Canyon = (Setting 'Buildings' 50) / 100
    $p.VisibilityKm = Setting 'Visibility' 60
    $p.NightLevel = (Setting 'NightLevel' 100) / 100
    $lowSun = (Setting 'LowSunShadows' 70) / 100
    $floor = (Setting 'LowSun' 50) / 100
}
if ([double]::IsNaN($SunFloor)) { $SunFloor = $floor }
# The aureole as its own light: only Light and Shade's lighting pass draws it.
if ([double]::IsNaN($AureoleLight)) { $AureoleLight = $frameType.GetField('AureoleShadowed').GetRawConstantValue() }
$p.AureoleLight = if ($Passes -eq 'real') { $AureoleLight } else { 0.0 }
Write-Host ("Light and Shade: shade fill {0:P0}, ground {1:P0}, buildings {2:P0}, visibility {3} km, night {4:P0}, low sun's shadows {5:P0}, sun at a low height {6:P0}" -f `
    $p.ShadeFill, $p.GroundAlbedo, $p.Canyon, $p.VisibilityKm, $p.NightLevel, $lowSun, $SunFloor)
$table = $tableType::Build($p.VisibilityKm, $p.GroundAlbedo)

# The surfaces' albedos (white: the reading is the light) and each probe's.
$albedoWall = Rgb 1 1 1; $albedoGround = Rgb 1 1 1
if ($BenchAlbedo -eq 'guess') {
    $albedoWall = $frameType::WallColour * $frameType.GetField('WallAlbedo').GetRawConstantValue()
    $albedoGround = Rgb $p.GroundAlbedo $p.GroundAlbedo $p.GroundAlbedo
}
elseif ($BenchAlbedo -match '^[0-9.]+,[0-9.]+$') {
    # 'wall,ground': grey surfaces (the Unreal bench's: tools\ue-bench.ps1).
    $grey = $BenchAlbedo -split ','
    $albedoWall = Rgb ([double]::Parse($grey[0], $inv)) ([double]::Parse($grey[0], $inv)) ([double]::Parse($grey[0], $inv))
    $albedoGround = Rgb ([double]::Parse($grey[1], $inv)) ([double]::Parse($grey[1], $inv)) ([double]::Parse($grey[1], $inv))
}
elseif ($BenchAlbedo -ne 'white') { throw "-BenchAlbedo is white, guess or 'wall,ground'" }
$albedoSunward = $albedoWall
if ($Sunward) {
    $sw = $Sunward -split ','
    $albedoSunward = Rgb ([double]::Parse($sw[0], $inv)) ([double]::Parse($sw[1], $inv)) ([double]::Parse($sw[2], $inv))
}
$albedoOf = @{ 'ground-sun' = $albedoGround; 'ground-shade' = $albedoGround; 'canyon-street' = $albedoGround;
               'canyon-sunward-mid' = $albedoSunward; 'canyon-sunward-top' = $albedoSunward }
if ($BenchAlbedo -ne 'white' -or $Sunward) {
    Write-Host ("albedos: walls {0:F3}/{1:F3}/{2:F3}, ground {3:F3}, the canyon's sun-facing row {4:F3}/{5:F3}/{6:F3}" -f $albedoWall.R, $albedoWall.G, $albedoWall.B, $albedoGround.G, $albedoSunward.R, $albedoSunward.G, $albedoSunward.B)
}

# The specular maps and the highlight in the light buffer's alpha.
$glossWall = 0.0; $glossGround = 0.0; $glossSunward = 0.0
if ($Gloss) {
    $gs = $Gloss -split ','
    $glossWall = [double]::Parse($gs[0], $inv); $glossGround = [double]::Parse($gs[1], $inv)
    $glossSunward = if ($gs.Count -gt 2) { [double]::Parse($gs[2], $inv) } else { $glossWall }
}
$glossOf = @{ 'ground-sun' = $glossGround; 'ground-shade' = $glossGround; 'canyon-street' = $glossGround;
              'canyon-sunward-mid' = $glossSunward; 'canyon-sunward-top' = $glossSunward }
$materialsType = T 'RealLight.Lighting.Materials'
$shineType = T 'RealLight.Lighting.Shine'
$shineOn = [bool]$Shine
$shineStrength = 1.0; $shineRough = 0.5
if ($shineOn) {
    if ($Passes -ne 'real') { throw "-Shine needs -Passes real (it is Light and Shade's lighting pass)" }
    if ($Shade -ne 'probe') { throw "-Shine needs -Shade probe (the pass divides by the probe)" }
    $ss = $Shine -split ','
    $shineStrength = [double]::Parse($ss[0], $inv); $shineRough = [double]::Parse($ss[1], $inv)
}
if ($Gloss -or $shineOn) {
    Write-Host ("gloss: walls {0}, ground {1}, the canyon's sun-facing row {2}; the light buffer's alpha {3}" -f $glossWall, $glossGround, $glossSunward,
        $(if ($shineOn) { "Light and Shade's highlight by material (strength {0:P0}, roughness {1:P0})" -f $shineStrength, $shineRough } else { "Unity's Blinn (exponent 128)" }))
}

# The highlight an open probe shows from one directional light (each probe's camera looks along its
# normal: v = n): the lighting pass's alpha (Unity's Blinn x its linear Luminance, or Shine.Alpha over
# the pass's own light + the probe), which the final pass multiplies by (light + SH) x 0.5 s.
function ProbeAlpha([double[]]$n, [double[]]$toLight, $light, [double]$ownPlusProbe) {
    if ($light.Luminance -le 0) { return 0.0 }
    if ($shineOn) { return $shineType::Alpha($n, $n, $toLight, $shineRough, $shineStrength, 1.0, $light.Luminance, $ownPlusProbe) }
    $h = $materialsType::Normalize([double[]]@(($n[0] + $toLight[0]), ($n[1] + $toLight[1]), ($n[2] + $toLight[2])))
    $nh = [Math]::Max(0.0, $materialsType::Dot($n, $h))
    return [Math]::Pow($nh, 128.0) * (0.0396819152 * $light.R + 0.458021790 * $light.G + 0.00609653955 * $light.B)
}
$betaM = Rgb 0.0036 0.0036 0.0036

function Frame([double]$sunY, [double]$gameSun, [double]$scale) {
    $p.GameSun = $gameSun; $p.SunScale = $scale
    $script:frameArgs = @($sunY, $gameSun, $scale)
    return $frameType::Compute($table, $p, $sunY, $betaM, 2.0)
}

# The last Frame's light with no buildings round a street (the open land's).
function OpenFrame {
    $canyon = $p.Canyon
    $p.Canyon = 0.0
    try { return Frame $script:frameArgs[0] $script:frameArgs[1] $script:frameArgs[2] } finally { $p.Canyon = $canyon }
}

# The light as SetLight writes it (lightsUseLinearIntensity off): colour x intensity, gamma.
function LightOf($linear) {
    $full = $spaceType::LinearToGamma($linear)
    $i = $full.Max
    if ($i -le 1e-6) { return @((NewRgb), 0.0) }
    return @(($full * (1.0 / $i)), $i)
}

# ---- the stops -------------------------------------------------------------------------------

$stops = @()
if ($Capture) {
    $Out = Join-Path $Out (Split-Path -Leaf $Capture)
    $worst = 0.0
    foreach ($r in (Get-Content (Join-Path $Capture 'capture.tsv') | Where-Object { $_ -notlike '#*' -and $_ -notlike 'label*' })) {
        $q = $r.Split("`t")
        if ($q.Length -lt 6 -or $q[5] -ne 'a') { continue }
        $hour = [double]::Parse($q[2], $inv)
        $gl = $gameType::Compute($game, $sunType::TimeOfDay($hour, 5.0, 20.0))
        $worst = [Math]::Max($worst, [Math]::Abs($gl.SunElevation - [double]::Parse($q[3], $inv)))
        $stops += [pscustomobject]@{ Label = $q[0]; Hour = $hour; Game = $gl; Elevation = $gl.SunElevation; SunY = $gl.SunY }
    }
    Write-Host ("capture '{0}': {1} stops; the sun's height from the clock within {2:F3} deg of the drawn one" -f (Split-Path -Leaf $Capture), $stops.Count, $worst)
}
else {
    foreach ($pt in $planType::Points()) {
        $hour = if ($pt.Noon) { $sunType::Noon(5.0, 20.0) } else { $sunType::HourAt($pt.Height, $pt.Rising, 5.0, 20.0, $latitude) }
        if ([double]::IsNaN($hour)) { continue }
        $t = $sunType::TimeOfDay($hour, 5.0, 20.0)
        $gl = $gameType::Compute($game, $t)
        $stops += [pscustomobject]@{ Label = $pt.Label; Hour = $hour; Game = $gl; Elevation = $gl.SunElevation; SunY = $gl.SunY }
    }
}

# The follow scale as LightController holds it: taken at 10 degrees and up, kept below; the day
# starts with the evening's last.
$held = [double]::NaN
if (-not [double]::IsNaN($HeldFrom)) {
    $before = $gameType::Compute($game, $sunType::TimeOfDay($HeldFrom, 5.0, 20.0))
    $held = $frameType::FollowScale($table, $before.SunY, $before.SunLinear($false).Luminance)
}
if ([double]::IsNaN($held)) {
    foreach ($s in ($stops | Sort-Object Hour -Descending)) {
        $v = $frameType::FollowScale($table, $s.SunY, $s.Game.SunLinear($false).Luminance)
        if (-not [double]::IsNaN($v)) { $held = $v; break }
    }
}
$noon = $gameType::Compute($game, $sunType::TimeOfDay($sunType::Noon(5.0, 20.0), 5.0, 20.0))
$realScale = $noon.SunLinear($false).Luminance / (Frame $noon.SunY -1.0 1.0).RealSun
Write-Host ("the game's sun at noon {0:F2} = x{1:F2} the real one (the 'real' system's scale); the follow scale held at the first stops x{2:F2} ({3})" -f `
    $noon.SunLinear($false).Luminance, $realScale, $held, $(if ([double]::IsNaN($HeldFrom)) { "the evening's last" } else { "taken at " + $HeldFrom.ToString("F2") + " h" }))

# ---- one system ------------------------------------------------------------------------------

if ($OnlyStops.Count -gt 0) {
    $stops = @($stops | Where-Object { $OnlyStops -contains $_.Label })
    if ($stops.Count -eq 0) { throw "none of the stops $($OnlyStops -join ', ')" }
}
$probeNames = @('wall000','wall045', 'wall090', 'wall135', 'wall180', 'roof', 'ground-sun', 'ground-shade', 'canyon-sunward-mid', 'canyon-sunward-top', 'canyon-back-mid', 'canyon-street')
$failed = 0
[void](New-Item -ItemType Directory -Force -Path $Out)

foreach ($system in $Systems) {
    $lines = New-Object System.Collections.Generic.List[string]
    $lines.Add("hdr 1")
    $lines.Add("shadowdistance " + (N $ShadowDistance))
    $lines.Add("shadowbias " + (N $ShadowBias))
    $lines.Add("shadowresolution $ShadowResolution")
    if ($CascadeSplit) { $lines.Add("cascadesplit " + ($CascadeSplit -split ',' -join ' ')) }
    $lines.Add("passes " + $passFiles[0] + " " + $passFiles[1])
    $lines.Add("global _RLNormalSnap $passOn")
    $lines.Add("global _RLShadowPlane " + ($passOn * $ShadowPlane))
    $lines.Add("global _RLShadowOffset " + (N ($passOn * $ShadowOffset)))
    $lines.Add("global _RLShadowDebug $ShadowDebug")
    $lines.Add("gvec _RLContact " + (N ($passOn * $ContactReach)) + " " + (N $ContactThickness) + " " + (N $ContactFade) + " " + (N $ContactSpacing))
    $lines.Add("global _RLContactSteps " + (N $ContactSteps))
    $lines.Add("gvec _RLPenumbra " + (N ($passOn * $SoftShadows * $sunDiameter)) + " " + (N $penumbraMost) + " " + (N $penumbraFrom) + " " + (N $penumbraFloor))
    # The aureole's own soft shadow (the collector's green), while the aureole is drawn.
    if ([double]::IsNaN($AureoleWidth)) { $AureoleWidth = [double]$passesType.GetField('AureoleDiameter').GetRawConstantValue() }
    if ([double]::IsNaN($AureoleTexels)) { $AureoleTexels = [double]$passesType.GetField('AureoleMostTexels').GetRawConstantValue() }
    $aureoleWide = if ($AureoleSoft -gt 0 -and ($AureoleLight -gt 0 -or $WideSun -gt 0)) { $AureoleWidth } else { 0.0 }
    $lines.Add("gvec _RLWideSun " + (N ($passOn * $WideSun)) + " " + (N ($WideAngle * [Math]::PI / 180.0)) + " " + (N $WideReach) + " " + (N $WideDepth))
    $lines.Add("gvec _RLGatherSun " + (N ($passOn * [Math]::Max($WideSun, $SunCreases))) + " " + (N ($WideAngle * [Math]::PI / 180.0)) + " " + (N $WideReach) + " " + (N $WideDepth))
    $lines.Add("gvec _RLAureoleShadow " + (N ($passOn * $aureoleWide)) + " " + (N $AureoleTexels) + " 0 0")
    $lines.Add("gvec _RLLeaf " + (N ($passOn * $LeafGlow)) + " " + (N ([double]$passesType.GetField('LeafThrough').GetRawConstantValue())) + " " +
        (N ([double]$passesType.GetField('LeafForward').GetRawConstantValue())) + " " + (N ([double]$passesType.GetField('LeafForwardPower').GetRawConstantValue())))
    $lines.Add("gvec _RLShine " + $(if ($shineOn) { (N ([double]$shineType.GetField('Gain').GetRawConstantValue() * $shineStrength)) + " " + (N ($materialsType::Alpha($shineRough))) + " 0 1" } else { "0 0 0 0" }))
    if ($Gloss) { $lines.Add("gloss " + (N $glossWall) + " " + (N $glossGround) + " " + (N $glossSunward)) }
    $lines.Add("global _RLFrame 0")
    if ($ContactViews -gt 0) { $lines.Add("contact $ContactViews") }
    if ($City) { $lines.Add("city $CitySky $CityShadows " + (N $CityShafts) + " " + (Resolve-Path $Dll).Path) }
    if ($Indirect -ne 'off') {
        if ($system -eq 'game') { Write-Host "skip  game: the shade by pixel needs Light and Shade's probe"; continue }
        $size = $ViewSize -split 'x'
        $wall = $frameType::WallColour * $frameType.GetField('WallAlbedo').GetRawConstantValue()
        $groundGuess = $p.GroundAlbedo
        if ($GuessAlbedo -eq 'scene') { $wall = $albedoWall; $groundGuess = $albedoGround.G }
        elseif ($GuessAlbedo -ne 'model') { throw "-GuessAlbedo is model or scene" }
        $lines.Add("indirect Assets/RealLight/Indirect.shader")
        $lines.Add("viewsize " + $size[0] + " " + $size[1])
        $lines.Add("gvec _RLIndirect " + (N $Reach) + " " + (N $ReachScreen) + " " + (N $Rise) + " " + (N $IndirectStrength))
        $lines.Add("gvec _RLWallAlbedo " + (N $wall.R) + " " + (N $wall.G) + " " + (N $wall.B) + " 0")
        $lines.Add("gvec _RLGroundAlbedo " + (N $groundGuess) + " " + (N $groundGuess) + " " + (N $groundGuess) + " 0")
        $lines.Add("gvec _RLSunLevel 0 1 0 0")
        $lines.Add("gvec _RLThickness " + (N $Thickness) + " " + (N $ThinThickness) + " " + (N $OverhangDepth) + " 0")
        $lines.Add("global _RLLightLdr 0")
        $lines.Add("gvec _RLBent " + (N $Bent) + " $BentVariant 0 0")
        $lines.Add("global _RLIndirectDebug " + $(if ($Indirect -eq 'debug') { $IndirectDebug } else { 0 }))
        if ($Bounce -gt 0) { $lines.Add("bounce $Bounce") }
        if ($BounceMove -gt 0) { $lines.Add("bouncemove " + (N $BounceMove)) }
        if ($BounceNaN -gt 0) { $lines.Add("bouncenan $BounceNaN") }
        if ($Halo) { $lines.Add("halo 1") }
        if ($Facade) { $lines.Add("facade 1") }
        if ($GlossViews) { $lines.Add("glossviews 1") }
        if ($Swatches) { $lines.Add("swatches 1") }
        if ($MatLayer -ne 'none') {
            if ($MatLayer -notin 'uniform', 'pixel') { throw "-MatLayer is none, uniform or pixel" }
            $mu = $MatUniform -split ','
            $matRough = [double]::Parse($mu[0], $inv); $matStrength = if ($MatLayer -eq 'uniform') { [double]::Parse($mu[1], $inv) } else { 0.0 }
            $lines.Add("matlayer " + $(if ($MatLayer -eq 'pixel') { 2 } else { 1 }))
            $lines.Add("matparams " + (N $matRough) + " " + (N $matStrength))
            $lines.Add("mattable " + (($materialsType::AlbedoTable($matRough) | ForEach-Object { N $_ }) -join ' '))
            $lines.Add("matgrid " + (($materialsType::AlbedoGrid() | ForEach-Object { N $_ }) -join ' '))
        }
        $lines.Add("unseensun $UnseenSun")
        if ($IndirectHalf) { $lines.Add("indirecthalf 1") }
        if ($IndirectLight) { $lines.Add("indirectlight 1") }
        # The depth pyramid: built only with -DepthMips; the switch, the bias, the offset and the coarsest
        # level as IndirectLight sets them (DepthMipOffset, DepthMipLevels).
        $mipOffset = [double]$indirectType.GetField('DepthMipOffset').GetRawConstantValue()
        $mipLevels = [double]$indirectType.GetField('DepthMipLevels').GetRawConstantValue()
        $lines.Add("gvec _RLDepthMips " + $(if ($DepthMips) { '1' } else { '0' }) + " " + (N $DepthMipBias) + " " + (N $mipOffset) + " " + (N $mipLevels))
        if ($DepthMips) { $lines.Add("depthmips 1") }
        $lines.Add("global _RLNoiseFrame 0")
        if ($NoiseFrames -gt 0 -and $NoiseDir) { $lines.Add("noiseframes $NoiseFrames"); $lines.Add("noisedir $NoiseDir") }
        if ($NoiseMoves) { $lines.Add("noisemoves 1") }
    }
    $lines.Add("albedo " + (N $albedoWall.R) + " " + (N $albedoWall.G) + " " + (N $albedoWall.B) + " " + (N $albedoGround.R) + " " + (N $albedoGround.G) + " " + (N $albedoGround.B))
    if ($Sunward) { $lines.Add("sunward " + (N $albedoSunward.R) + " " + (N $albedoSunward.G) + " " + (N $albedoSunward.B)) }
    if ($Look.Count -gt 0) { $lines.Add("look 0.25 " + $Out) }
    $light = @{}
    $scale = $held
    foreach ($s in $stops) {
        $gl = $s.Game
        $gameSunLin = $gl.SunLinear($false)
        $share = $shadowsType::Share($s.Elevation, $lowSun)
        $f = $null
        switch ($system) {
            'game' {
                $sunColour = $gl.SunColour; $sunIntensity = if ($gl.SunOn) { $gl.SunIntensity } else { 0.0 }
                $sunLin = $gameSunLin; $strength = $renderItShadow
                $sky = $gl.Sky; $eq = $gl.Equator; $gr = $gl.Ground
            }
            'current' {
                $v = $frameType::FollowScale($table, $s.SunY, $gameSunLin.Luminance)
                if (-not [double]::IsNaN($v)) { $scale = $v }
                $f = Frame $s.SunY $gameSunLin.Luminance $scale
                $sunColour = $gl.SunColour; $sunIntensity = if ($gl.SunOn) { $gl.SunIntensity } else { 0.0 }
                $sunLin = $gameSunLin; $strength = $renderItShadow * $share
                $sky = $spaceType::LinearToGamma($f.AmbientSky); $eq = $spaceType::LinearToGamma($f.AmbientEquator); $gr = $spaceType::LinearToGamma($f.AmbientGround)
            }
            'real' {
                $f = Frame $s.SunY -1.0 $realScale
                $sunLin = $f.Sun * $realScale
                $lit = LightOf $sunLin
                $sunColour = $lit[0]; $sunIntensity = $lit[1]; $strength = $renderItShadow * $share
                $sky = $spaceType::LinearToGamma($f.AmbientSky); $eq = $spaceType::LinearToGamma($f.AmbientEquator); $gr = $spaceType::LinearToGamma($f.AmbientGround)
            }
            { $_ -in 'proposed', 'colour' } {
                # The mod's own code (Lighting\SunCurve.cs), after the follow scale read the game's sun.
                $v = $frameType::FollowScale($table, $s.SunY, $gameSunLin.Luminance)
                if (-not [double]::IsNaN($v)) { $scale = $v }
                $k = $curveType::Factor($table, $s.SunY, $gameSunLin.Luminance, $noon.SunY, $noon.SunLinear($false).Luminance, $SunFloor)
                $sunLin = $curveType::Sun($table, $s.SunY, $gameSunLin, $k, ($system -eq 'colour'))
                $f = Frame $s.SunY $sunLin.Luminance $scale
                $lit = LightOf $sunLin
                $sunColour = $lit[0]; $sunIntensity = if ($gl.SunOn) { $lit[1] } else { 0.0 }
                $strength = $renderItShadow * $share
                $sky = $spaceType::LinearToGamma($f.AmbientSky); $eq = $spaceType::LinearToGamma($f.AmbientEquator); $gr = $spaceType::LinearToGamma($f.AmbientGround)
            }
        }
        # The moon: the game's (Render It!'s intensity and shadow strength) in every system but
        # 'real', which draws Light and Shade's own (Scope.Sun's) on its scale.
        if ($system -eq 'real') {
            $moonLin = $f.Moon * $realScale
            $mlit = LightOf $moonLin
            $moonColour = $mlit[0]; $moonIntensity = $mlit[1]
        }
        else {
            $moonColour = $gl.MoonColour; $moonIntensity = if ($gl.MoonOn) { $gl.MoonIntensity } else { 0.0 }
            $moonLin = $gl.MoonLinear($false)
        }
        if ($moonIntensity -le 0) { $moonLin = NewRgb; $moonIntensity = 0.0 }
        $moonLine = " moon {0} {1} {2} {3} {4}" -f (N $moonColour.R), (N $moonColour.G), (N $moonColour.B), (N $moonIntensity), (N $renderItMoonShadow)
        $up = NewRgb; $side = NewRgb; $down = NewRgb
        $mixType::Forward($spaceType::GammaToLinear($sky), $spaceType::GammaToLinear($eq), $spaceType::GammaToLinear($gr), [ref]$up, [ref]$side, [ref]$down)
        if ($sunIntensity -le 0) { $sunLin = NewRgb }
        # The shade as the mod's probe (the bench's sun stands at +z: its level direction (0, 1)).
        $probe = $null; $sh = ""
        $direction = if ($Shade -eq 'probe') { 1.0 } else { 0.0 }
        if ($f -ne $null -and $Shade -ne 'trilight') {
            $probe = $probeType::Coefficients($f, 0.0, 1.0, $direction)
            $sh = " sh " + (($probe | ForEach-Object { N $_ }) -join ' ')
        }
        # The shade by pixel: the probe the surfaces get (the trilight's own when -Shade trilight),
        # the open land's (the light it starts from) and the open land's sky and ground as radiance.
        # (OpenStep: what that start adds to an up-facing surface, luminance.)
        $openStep = [double]::NaN
        if ($f -ne $null -and $Indirect -ne 'off') {
            $open = OpenFrame
            $given = $probeType::Coefficients($f, 0.0, 1.0, $direction)
            $openProbe = $probeType::Coefficients($open, 0.0, 1.0, $direction)
            if ($Shade -eq 'trilight') { $sh = " sh " + (($given | ForEach-Object { N $_ }) -join ' ') }
            $sh += " base " + (($openProbe | ForEach-Object { N $_ }) -join ' ')
            $skyRad = NewRgb; $towardRad = NewRgb; $groundRad = NewRgb
            $probeType::OpenRadiance($open, $direction, [ref]$skyRad, [ref]$towardRad, [ref]$groundRad)
            $sh += " env " + ((@($skyRad, $towardRad, $groundRad) | ForEach-Object { (N $_.R), (N $_.G), (N $_.B) }) -join ' ')
            $openStep = $probeType::Evaluate($openProbe, 0.0, 1.0, 0.0).Luminance - $probeType::Evaluate($given, 0.0, 1.0, 0.0).Luminance
        }
        $light[$s.Label] = @{ Sun = $sunLin; Moon = $moonLin; Aureole = $(if ($f -ne $null) { $f.Aureole } else { NewRgb }); AureoleWrap = $(if ($f -ne $null) { $f.AureoleWrap } else { 0.0 }); Up = $up; Side = $side; Down = $down; Strength = $strength; Probe = $probe; OpenStep = $openStep; Scale = $(if ($system -eq 'game') { 1.0 } elseif ($system -eq 'real') { $realScale } else { $scale }) }
        $sh += $moonLine
        if ($f -ne $null -and $f.Aureole.Luminance -gt 0) { $sh += " aureole {0} {1} {2} {3}" -f (N $f.Aureole.R), (N $f.Aureole.G), (N $f.Aureole.B), (N $f.AureoleWrap) }
        # The sky the material layer reflects, as tools\test-reflection-shader.ps1 sets it up.
        if ($MatLayer -ne 'none' -and $f -ne $null) {
            $realSkyType = T 'RealLight.Lighting.RealSky'
            $reflectionType = T 'RealLight.Lighting.Reflection'
            $turbidity = $realSkyType::TurbidityFor($p.VisibilityKm, $realSkyType::SkyHaze)
            $realSky = $realSkyType::Build($s.Elevation, $turbidity, $p.GroundAlbedo, $table.WhiteXyz, $f.ClearSkyLight)
            $skyWeight = $realSkyType::Opacity($s.Elevation, $true)
            $elevationRad = $s.Elevation * [Math]::PI / 180
            $cloudLight = $f.CloudColour * ($f.ClearSkyLight * $f.RealSkyBrightness * $f.DiffuseGain)
            $reflectionCity = $reflectionType::City($sunLin, $s.SunY, $f.Side)
            $reflectionGain = $reflectionType::Gain($f.Side, 1.0)
            $matUniforms = New-Object System.Collections.Generic.List[string]
            foreach ($u in $realSky.Uniforms($f.RealSkyBrightness)) { $matUniforms.Add($u.Name + " " + (N $u.X) + " " + (N $u.Y) + " " + (N $u.Z) + " " + (N $u.W)) }
            $matUniforms.Add("_RLSunDir 0 " + (N ([Math]::Sin($elevationRad))) + " " + (N ([Math]::Cos($elevationRad))) + " " + (N $skyWeight))
            $matUniforms.Add("_RLSkyParams 1 " + (N ([Math]::Cos(0.4 * [Math]::PI / 180))) + " 0 0")
            $matUniforms.Add("_RLSeaCloud " + (N $cloudLight.R) + " " + (N $cloudLight.G) + " " + (N $cloudLight.B) + " " + (N $f.CloudCover))
            $matUniforms.Add("_RLReflSky " + (N $f.Up.R) + " " + (N $f.Up.G) + " " + (N $f.Up.B) + " " + (N $skyWeight))
            $matUniforms.Add("_RLReflCity " + (N $reflectionCity.R) + " " + (N $reflectionCity.G) + " " + (N $reflectionCity.B) + " 0")
            $matUniforms.Add("_RLReflGain " + (N $reflectionGain.R) + " " + (N $reflectionGain.G) + " " + (N $reflectionGain.B) + " 0")
            $matUniforms.Add("_RLMatUngain " + (N (1.0 / $reflectionGain.R)) + " " + (N (1.0 / $reflectionGain.G)) + " " + (N (1.0 / $reflectionGain.B)) + " 0")
            $matUniforms.Add("_RLMatCity " + (N $reflectionCity.R) + " " + (N $reflectionCity.G) + " " + (N $reflectionCity.B) + " 0")
            foreach ($u in $matUniforms) { $lines.Add("matglobal " + $s.Label + " " + $u) }
        }
        $flag = if ($Look -contains $s.Label) { " look" } else { "" }
        $lines.Add(("stop {0} {1} {2} {3} {4} {5} {6} {7} {8} {9} {10} {11} {12} {13} {14} {15}{16}{17}" -f $s.Label, (N $s.Elevation),
            (N $sunColour.R), (N $sunColour.G), (N $sunColour.B), (N $sunIntensity), (N $strength),
            (N $sky.R), (N $sky.G), (N $sky.B), (N $eq.R), (N $eq.G), (N $eq.B), (N $gr.R), (N $gr.G), (N $gr.B), $sh, $flag))
    }

    [System.IO.File]::WriteAllLines((Join-Path $project "bench-input.txt"), $lines)
    $outFile = Join-Path $project "bench-output.txt"
    if (Test-Path $outFile) { Remove-Item $outFile -Force }
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $proc = Start-Process -FilePath $Unity -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
        $UnityBatch, "-quit", "-projectPath", "`"$project`"", "-executeMethod", "LightBench.Run",
        "-logFile", "`"$(Join-Path $project 'bench.log')`"")
    Test-UnityApi (Join-Path $project 'bench.log')
    if (-not (Test-Path $outFile)) { Write-Host "FAIL  $system`: Unity wrote no output (exit $($proc.ExitCode)); see UnityProject\bench.log"; $failed++; continue }
    $got = Get-Content $outFile
    $exception = $got | Where-Object { $_ -like 'EXCEPTION*' }
    if ($exception) { Write-Host "FAIL  $system`: $exception"; $failed++; continue }

    $read = @{}; $flat = @{}; $normal = @{}
    foreach ($line in ($got | Where-Object { $_ -like 'probedef *' })) {
        $q = $line.Split(' ')
        $normal[$q[1]] = @([double]::Parse($q[5], $inv), [double]::Parse($q[6], $inv), [double]::Parse($q[7], $inv))
    }
    foreach ($line in ($got | Where-Object { $_ -like 'probe *' -or $_ -like 'flat *' })) {
        $q = $line.Split(' ')
        $a = if ($albedoOf.ContainsKey($q[2])) { $albedoOf[$q[2]] } else { $albedoWall }
        $c = Rgb ([double]::Parse($q[3], $inv) / $a.R) ([double]::Parse($q[4], $inv) / $a.G) ([double]::Parse($q[5], $inv) / $a.B)
        if ($q[0] -eq 'probe') { $read[$q[1] + '|' + $q[2]] = $c } else { $flat[$q[1] + '|' + $q[2]] = $c }
    }

    Write-Host ""
    Write-Host ("== {0}  ({1:F0} s; {2})" -f $system, $sw.Elapsed.TotalSeconds, ($got | Where-Object { $_ -like 'info *' }))
    Write-Host ("{0,-8} {1,6} | {2,6} {3,6} {4,6} {5,6} {6,6} | {7,6} {8,6} | {9,6} {10,6} {11,6} | {12,7} {13,9}" -f `
        "stop", "sun", "sunwrd", "45", "side", "135", "away", "roof", "shade", "cnSun", "cnBack", "street", "sun:awy", "check")
    $tsv = New-Object System.Collections.Generic.List[string]
    $tsv.Add("stop`tsun`t" + ($probeNames -join "`t") + "`t" + (($probeNames | ForEach-Object { "flat_" + $_ }) -join "`t") +
        "`tsunR`tsunG`tsunB`tupR`tupG`tupB`tsideR`tsideG`tsideB`tdownR`tdownG`tdownB`tshadow`tscale`t" +
        (($probeNames | ForEach-Object { "$($_)_R`t$($_)_G`t$($_)_B" }) -join "`t") + "`tmoonR`tmoonG`tmoonB")
    $worst = 0.0; $worstAt = ''
    foreach ($s in $stops) {
        $L = $light[$s.Label]
        $e = $s.Elevation * [Math]::PI / 180
        $row = @{}
        foreach ($n in $probeNames) { $row[$n] = $read[$s.Label + '|' + $n] }

        # The engine check, on the frame drawn without shadows: every probe in the open gets
        # ambient(normal) + sun x N.L, as the game's shader adds them. Up-facing ones only from
        # 15 degrees: under a grazing sun their N.L is as small as the normals buffer's step
        # (8 bits: the up normal comes back tilted ~0.004 away from this sun), noted below.
        # With the probe, ambient(normal) is the probe's polynomial at each probe's own normal.
        # The moon shines from the anti-sun: + moon x its own N.L. The aureole (Light and Shade's pass,
        # LightFrame.Aureole): + it x its wrapped cosine to the sun.
        $expect = @{}
        foreach ($k in 0..4) {
            $cs = [Math]::Cos($e) * [Math]::Cos($k * [Math]::PI / 4)
            $nl = [Math]::Max(0.0, $cs)
            $nlMoon = [Math]::Max(0.0, -$cs)
            $name = 'wall' + ($k * 45).ToString('000')
            $amb = if ($L.Probe) { $nv = $normal[$name]; $probeType::Evaluate($L.Probe, $nv[0], $nv[1], $nv[2]) } else { $L.Side }
            $expect[$name] = $amb + $L.Sun * $nl + $L.Moon * $nlMoon + $L.Aureole * $probeType::AureoleWrap($cs, $L.AureoleWrap)
        }
        $nlUp = [Math]::Max(0.0, [Math]::Sin($e))
        $nlUpMoon = [Math]::Max(0.0, -[Math]::Sin($e))
        $ambUp = if ($L.Probe) { $probeType::Evaluate($L.Probe, 0.0, 1.0, 0.0) } else { $L.Up }
        $aurUp = $L.Aureole * $probeType::AureoleWrap([Math]::Sin($e), $L.AureoleWrap)
        foreach ($n in @('roof', 'ground-sun', 'ground-shade')) { $expect[$n] = $ambUp + $L.Sun * $nlUp + $L.Moon * $nlUpMoon + $aurUp }
        # With specular maps: + the highlight, the alphas of the sun's and the moon's passes x the
        # light + SH x 0.5 s, over the albedo the reading was divided by.
        if ($Gloss) {
            $toSun = [double[]]@(0.0, [Math]::Sin($e), [Math]::Cos($e))
            $toMoon = [double[]]@(0.0, -[Math]::Sin($e), -[Math]::Cos($e))
            foreach ($n in @($expect.Keys)) {
                $nv = $normal[$n]
                $nlS = [Math]::Max(0.0, $materialsType::Dot($nv, $toSun)); $nlM = [Math]::Max(0.0, $materialsType::Dot($nv, $toMoon))
                $amb = if ($L.Probe) { $probeType::Evaluate($L.Probe, $nv[0], $nv[1], $nv[2]) } else { NewRgb }
                $aur = $L.Aureole * $probeType::AureoleWrap($materialsType::Dot($nv, $toSun), $L.AureoleWrap)
                $alpha = (ProbeAlpha $nv $toSun $L.Sun ($amb + $L.Sun * $nlS + $aur).Luminance) + (ProbeAlpha $nv $toMoon $L.Moon ($amb + $L.Moon * $nlM).Luminance)
                $sk = 0.5 * $alpha * $(if ($glossOf.ContainsKey($n)) { $glossOf[$n] } else { $glossWall })
                $alb = if ($albedoOf.ContainsKey($n)) { $albedoOf[$n] } else { $albedoWall }
                $x = $expect[$n]
                $expect[$n] = Rgb ($x.R * (1.0 + $sk / $alb.R)) ($x.G * (1.0 + $sk / $alb.G)) ($x.B * (1.0 + $sk / $alb.B))
            }
        }
        $rowWorst = 0.0
        foreach ($n in $expect.Keys) {
            if ($n -notlike 'wall*' -and $s.Elevation -lt 15.0) { continue }
            $want = $expect[$n].Luminance; $have = $flat[$s.Label + '|' + $n].Luminance
            $rel = [Math]::Abs($have - $want) / [Math]::Max(0.01, $want)
            if ($rel -gt $rowWorst) { $rowWorst = $rel }
            if ($rel -gt $worst) { $worst = $rel; $worstAt = "$($s.Label) $n read $([Math]::Round($have, 4)) want $([Math]::Round($want, 4))" }
        }
        $sunLum = $L.Sun.Luminance
        $s | Add-Member -Force -NotePropertyName ("NL_" + $system) -NotePropertyValue $(if ($sunLum -gt 1e-3) { ($flat[$s.Label + '|ground-sun'].Luminance - $L.Up.Luminance) / $sunLum } else { [double]::NaN })

        # What the shadow map takes from the sun's light on up-facing surfaces: the roof (open:
        # its own shadow, acne) and the ground at the tower's foot (in the tower's shadow: the
        # strength's share in full, less where the bias lifts the shadow off).
        $direct = ($L.Sun * $nlUp).Luminance
        $lost = @{}
        foreach ($n in @('roof', 'ground-sun', 'ground-shade')) {
            $lost[$n] = if ($direct -gt 1e-4) { ($flat[$s.Label + '|' + $n].Luminance - $row[$n].Luminance) / $direct } else { [double]::NaN }
        }
        $s | Add-Member -Force -NotePropertyName ("Acne_" + $system) -NotePropertyValue $lost['roof']
        $s | Add-Member -Force -NotePropertyName ("Shade_" + $system) -NotePropertyValue $(if ($L.Strength -gt 0) { $lost['ground-shade'] / $L.Strength } else { [double]::NaN })

        $lum = @{}
        foreach ($n in $probeNames) { $lum[$n] = $row[$n].Luminance }
        $ratio = if ($lum['wall180'] -gt 1e-5) { $lum['wall000'] / $lum['wall180'] } else { [double]::NaN }
        Write-Host ("{0,-8} {1,6:F1} | {2,6:F3} {3,6:F3} {4,6:F3} {5,6:F3} {6,6:F3} | {7,6:F3} {8,6:F3} | {9,6:F3} {10,6:F3} {11,6:F3} | {12,7:F1} {13,8:P1}" -f `
            $s.Label, $s.Elevation, $lum['wall000'], $lum['wall045'], $lum['wall090'], $lum['wall135'], $lum['wall180'], $lum['roof'], $lum['ground-shade'],
            $lum['canyon-sunward-mid'], $lum['canyon-back-mid'], $lum['canyon-street'], $ratio, $rowWorst)
        $cells = @($s.Label, (N $s.Elevation)) + ($probeNames | ForEach-Object { N $lum[$_] }) +
            ($probeNames | ForEach-Object { N $flat[$s.Label + '|' + $_].Luminance }) +
            @((N $L.Sun.R), (N $L.Sun.G), (N $L.Sun.B), (N $L.Up.R), (N $L.Up.G), (N $L.Up.B), (N $L.Side.R), (N $L.Side.G), (N $L.Side.B),
              (N $L.Down.R), (N $L.Down.G), (N $L.Down.B), (N $L.Strength), (N $L.Scale)) +
            ($probeNames | ForEach-Object { (N $row[$_].R), (N $row[$_].G), (N $row[$_].B) }) +
            @((N $L.Moon.R), (N $L.Moon.G), (N $L.Moon.B))
        $tsv.Add($cells -join "`t")
    }
    [System.IO.File]::WriteAllLines((Join-Path $Out "$system$Tag.tsv"), $tsv)

    # The shade by pixel, from the views: each probe's light without it and with it.
    if ($Indirect -ne 'off') {
        $viewPoint = [ordered]@{}
        foreach ($line in ($got | Where-Object { $_ -like 'viewdef *' })) {
            $q = $line.Split(' ')
            $viewPoint[$q[1]] = @([double]::Parse($q[2], $inv), [double]::Parse($q[3], $inv), [double]::Parse($q[4], $inv))
            if ($q.Length -gt 8 -and $q[8] -eq 'HIDDEN') { Write-Host "FAIL  view probe $($q[1]) is hidden from its camera"; $failed++ }
        }
        $without = @{}; $with = @{}
        $more = [ordered]@{ h1 = @{}; hp = @{}; hn = @{}; m1 = @{} }
        foreach ($line in ($got | Where-Object { $_ -like 'view*' -and $_ -notlike 'viewdef *' })) {
            $q = $line.Split(' ')
            # viewgeo, viewsun: the highlight's own lines, read below.
            if ($q[0] -ne 'view' -and $q[0] -ne 'viewi' -and -not $more.Contains($q[0].Substring(4))) { continue }
            $c = Rgb ([double]::Parse($q[3], $inv)) ([double]::Parse($q[4], $inv)) ([double]::Parse($q[5], $inv))
            $key = $q[1] + '|' + $q[2]
            switch ($q[0]) {
                'view' { $without[$key] = $c }
                'viewi' { $with[$key] = $c }
                default { $more[$q[0].Substring(4)][$key] = $c }
            }
        }
        $kinds = @($more.Keys | Where-Object { $more[$_].Count -gt 0 })
        $names = @($viewPoint.Keys)

        # The highlight by material at each view point: what it should show (0.5 s x Gain x strength x
        # the lobe toward its camera x its share of the sun by ray casts x the sun's luminance:
        # Shine.Alpha through the final pass) beside what it read without and with the shade by pixel.
        # tools\test-shine.ps1 takes the matte readings from a run without -Gloss.
        if ($Gloss -or $shineOn) {
            function Dv([string]$s) { return [double]::Parse($s, $inv) }
            $geo = @{}; $camOf = @{}
            foreach ($line in ($got | Where-Object { $_ -like 'viewgeo *' })) { $q = $line.Split(' '); $geo[$q[1]] = @([double[]]@((Dv $q[2]), (Dv $q[3]), (Dv $q[4])), (Dv $q[5])) }
            foreach ($line in ($got | Where-Object { $_ -like 'viewdef *' })) { $q = $line.Split(' '); $camOf[$q[1]] = [double[]]@((Dv $q[5]), (Dv $q[6]), (Dv $q[7])) }
            $gain = [double]$shineType.GetField('Gain').GetRawConstantValue()
            $stsv = New-Object System.Collections.Generic.List[string]
            $stsv.Add("stop`tsun`tpoint`tspeck`tlit`texpect`tview`tviewi")
            foreach ($line in ($got | Where-Object { $_ -like 'viewsun *' })) {
                $q = $line.Split(' '); $label = $q[1]; $nm = $q[2]; $lit = Dv $q[3]
                if (-not $geo.ContainsKey($nm)) { continue }
                $st = $stops | Where-Object { $_.Label -eq $label } | Select-Object -First 1
                $e = $st.Elevation * [Math]::PI / 180
                $toSun = [double[]]@(0.0, [Math]::Sin($e), [Math]::Cos($e))
                $pt = $viewPoint[$nm]; $cam = $camOf[$nm]
                $toEye = $materialsType::Normalize([double[]]@(($cam[0] - $pt[0]), ($cam[1] - $pt[1]), ($cam[2] - $pt[2])))
                $speck = $geo[$nm][1]
                $want = if ($shineOn) { $speck * $gain * $shineStrength * $materialsType::Sun($geo[$nm][0], $toEye, $toSun, $shineRough) * $lit * $light[$label].Sun.Luminance } else { [double]::NaN }
                $stsv.Add((@($label, (N $st.Elevation), $nm, (N $speck), (N $lit), (N $want), (N $without[$label + '|' + $nm].Luminance), (N $with[$label + '|' + $nm].Luminance)) -join "`t"))
            }
            [System.IO.File]::WriteAllLines((Join-Path $Out "$system$Tag-shine.tsv"), $stsv)
        }
        $truth = @($got | Where-Object { $_ -like 'truth *' } | ForEach-Object { $q = $_.Split(' '); "$($q[1])`t$($q[2])" })
        if ($truth.Count -gt 0) { [System.IO.File]::WriteAllLines((Join-Path $Out "$system$Tag-truth.tsv"), @("probe`thidden") + $truth) }
        $truthFar = @($got | Where-Object { $_ -like 'truthfar *' } | ForEach-Object { $q = $_.Split(' '); "$($q[1])`t$($q[2])" })
        if ($truthFar.Count -gt 0) { [System.IO.File]::WriteAllLines((Join-Path $Out "$system$Tag-truthfar.tsv"), @("probe`thidden") + $truthFar) }
        $nan = @($got | Where-Object { $_ -like 'nan *' } | ForEach-Object { ($_.Split(' ') | Select-Object -Skip 1) -join "`t" })
        if ($nan.Count -gt 0) { [System.IO.File]::WriteAllLines((Join-Path $Out "$system$Tag-nan.tsv"), @("stop`tview`tframe`tpixels") + $nan) }
        if ($Indirect -eq 'debug' -and $IndirectDebug -eq 1) {
            # with - without = the world position / 1000 the shader rebuilt from depth.
            $s0 = if ($Look.Count -gt 0) { $Look[0] } else { $stops[0].Label }
            foreach ($n in $names) {
                $d = $with[$s0 + '|' + $n] + $without[$s0 + '|' + $n] * -1.0
                $want = $viewPoint[$n]
                Write-Host ("debug {0,-15} rebuilt ({1,8:F2} {2,8:F2} {3,8:F2})  point ({4,8:F2} {5,8:F2} {6,8:F2})" -f $n, ($d.R * 1000), ($d.G * 1000), ($d.B * 1000), $want[0], $want[1], $want[2])
            }
        }
        else {
            Write-Host ""
            Write-Host ("the shade by pixel (reach {0} m, strength {1:P0}): the light with it / without, by view probe" -f $Reach, $IndirectStrength)
            $short = $names | ForEach-Object { ($_ -replace '^v-', '') }
            Write-Host (("{0,-8} {1,6} | " -f "stop", "sun") + (($short | ForEach-Object { "{0,8}" -f ($(if ($_.Length -gt 8) { $_.Substring(0, 8) } else { $_ })) }) -join ''))
            $vtsv = New-Object System.Collections.Generic.List[string]
            $extraHead = foreach ($k in $kinds) { foreach ($n in $names) { "$($k)_$n`t$($k)_$($n)_R`t$($k)_$($n)_G`t$($k)_$($n)_B" } }
            $vtsv.Add("stop`tsun`topenstep`t" + (($names | ForEach-Object { "$_`ti_$_" }) -join "`t") + "`t" + (($names | ForEach-Object { "$($_)_R`t$($_)_G`t$($_)_B`ti_$($_)_R`ti_$($_)_G`ti_$($_)_B" }) -join "`t") +
                $(if ($kinds.Count -gt 0) { "`t" + ($extraHead -join "`t") } else { "" }))
            foreach ($s in $stops) {
                $cells = @()
                foreach ($n in $names) {
                    $a = $without[$s.Label + '|' + $n].Luminance; $b = $with[$s.Label + '|' + $n].Luminance
                    $cells += "{0,8}" -f $(if ($a -gt 1e-5) { ($b / $a).ToString('F3') } else { '-' })
                }
                Write-Host (("{0,-8} {1,6:F1} | " -f $s.Label, $s.Elevation) + ($cells -join ''))
                $extraCells = foreach ($k in $kinds) { foreach ($n in $names) { $x = $more[$k][$s.Label + '|' + $n]; (N $x.Luminance), (N $x.R), (N $x.G), (N $x.B) } }
                $vtsv.Add((@($s.Label, (N $s.Elevation), (N $light[$s.Label].OpenStep)) + ($names | ForEach-Object { (N $without[$s.Label + '|' + $_].Luminance), (N $with[$s.Label + '|' + $_].Luminance) }) +
                    ($names | ForEach-Object { $a = $without[$s.Label + '|' + $_]; $b = $with[$s.Label + '|' + $_]; (N $a.R), (N $a.G), (N $a.B), (N $b.R), (N $b.G), (N $b.B) }) + @($extraCells)) -join "`t")
            }
            [System.IO.File]::WriteAllLines((Join-Path $Out "$system$Tag-views.tsv"), $vtsv)
        }
    }

    # The sun's mask in the shadow views against ray casts: per view, the share of each class read
    # wrong (lit in a shadow, shadowed in the light) over the stops.
    if ($ContactViews -gt 0) {
        $ctsv = New-Object System.Collections.Generic.List[string]
        $ctsv.Add("stop`tsun`tview`tclass`tcount`tlit`twrong")
        $pool = [ordered]@{}
        $elev = @{}; foreach ($s in $stops) { $elev[$s.Label] = $s.Elevation }
        foreach ($line in ($got | Where-Object { $_ -like 'cstat *' })) {
            $q = $line.Split(' ')
            $n = [int]$q[4]; $sum = [double]::Parse($q[5], $inv); $bad = [int]$q[6]
            $ctsv.Add((@($q[1], (N $elev[$q[1]]), $q[2], $q[3], $n, (N $(if ($n -gt 0) { $sum / $n } else { [double]::NaN })), $bad) -join "`t"))
            $key = $q[2] + '|' + $q[3]
            if (-not $pool.Contains($key)) { $pool[$key] = @(0, 0) }
            $pool[$key] = @(($pool[$key][0] + $n), ($pool[$key][1] + $bad))
        }
        [System.IO.File]::WriteAllLines((Join-Path $Out "$system$Tag-contact.tsv"), $ctsv)
        Write-Host ""
        Write-Host ("the sun's shadows against ray casts, read wrong (count), over {0} stop(s): shadows by their caster's distance, the light by surface" -f $stops.Count)
        $classes = @('s0', 's1', 's2', 's3', 's4', 'lit-ground', 'lit-wall', 'lit-other')
        Write-Host (("{0,-13}" -f "view") + (($classes | ForEach-Object { "{0,15}" -f $_ }) -join ''))
        foreach ($v in @($pool.Keys | ForEach-Object { $_.Split('|')[0] } | Select-Object -Unique)) {
            $cells = $classes | ForEach-Object {
                $c = $pool["$v|$_"]
                if ($c -and $c[0] -gt 0) { "{0,15}" -f ("{0:P1} ({1})" -f ($c[1] / $c[0]), $c[0]) } else { "{0,15}" -f '-' }
            }
            Write-Host (("{0,-13}" -f $v) + ($cells -join ''))
        }

        # The penumbrae: each edge point's lit share against rays over the sun's whole disc.
        $edges = [ordered]@{}
        $etsv = New-Object System.Collections.Generic.List[string]
        $etsv.Add("stop`tview`tcount`terror`ttruth")
        foreach ($line in ($got | Where-Object { $_ -like 'cedge *' })) {
            $q = $line.Split(' ')
            $etsv.Add((@($q[1], $q[2], $q[3], $q[4], $q[5]) -join "`t"))
            if (-not $edges.Contains($q[2])) { $edges[$q[2]] = @(0, 0.0) }
            $edges[$q[2]] = @(($edges[$q[2]][0] + [int]$q[3]), ($edges[$q[2]][1] + [double]::Parse($q[4], $inv)))
        }
        [System.IO.File]::WriteAllLines((Join-Path $Out "$system$Tag-edges.tsv"), $etsv)
        Write-Host ("the penumbrae against the sun's whole disc (32 rays), mean |lit - true|: " +
            (($edges.Keys | ForEach-Object { "{0} {1:F3} ({2})" -f $_, ($edges[$_][1] / [Math]::Max(1, $edges[$_][0])), $edges[$_][0] }) -join ', '))
    }

    $ok = $worst -lt 0.02
    if (-not $ok) { $failed++ }
    Write-Host ("{0}  the engine against the shader's formula (every open probe, no shadows): worst {1:P2} ({2})" -f $(if ($ok) { "ok  " } else { "FAIL" }), $worst, $worstAt)
    $acne = $stops | Where-Object { $_.Elevation -gt 0.5 -and $_.Label -notlike 'pm*' } | ForEach-Object {
        "{0:F0}: {1:P0}/{2:P0}" -f $_.Elevation, $_.("Acne_" + $system), $_.("Shade_" + $system) }
    Write-Host ("note  the shadow map: sunlight lost on the open roof (acne) / the tower's shadow's depth at its foot (100% = full), by height: " + ($acne -join ', '))
    $nls = $stops | Where-Object { $_.Elevation -gt 0.5 -and $_.Elevation -lt 15 -and $_.Label -like 'am*' } | ForEach-Object {
        "{0:F1}: {1:F4} for {2:F4}" -f $_.Elevation, $_.("NL_" + $system), [Math]::Sin($_.Elevation * [Math]::PI / 180) }
    if ($nls) { Write-Host ("note  the ground's N.L from the normals buffer, by height (sin h): " + ($nls -join ', ')) }
}

Remove-Item (Join-Path $project "bench-input.txt"), (Join-Path $project "bench-output.txt") -ErrorAction SilentlyContinue
Write-Host ""
Write-Host "results in $Out"
if ($failed -eq 0) { Write-Host "all passed" } else { Write-Host "$failed FAILED"; exit 1 }
