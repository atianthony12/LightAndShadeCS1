# Offline checks of the settings, run against the BUILT mod DLL, no game needed (Real Glass's
# checks, for this mod's rows):
#
#   dotnet build RealLight/RealLight.csproj -p:Deploy=false
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-settings.ps1
#
# What is covered:
# - SettingsXmlFormat, the text of LightAndShade.xml: numbers survive the trip slider -> file -> slider
#   exactly, in any Windows culture; the spellings a hand edit may use are read (and the dangerous
#   ones refused); keys format and parse both ways, the defaults F10 and Shift+F10 included; a
#   written file parses back to the same values; a broken or foreign file is reported, never
#   half-read.
# - Every slider row's default inside its own range (read from UI\SettingsCatalog.cs, with the
#   constants' values from the DLL), and the light model's own defaults (LightParams) equal to
#   Settings.Defaults, so the offline tests run the numbers a new install gets.
#
# Not covered, because it needs the game: SettingsXml itself (the catalog, the saver). The log
# says what that did on every start.

param(
    [string]$Dll = (Join-Path $PSScriptRoot "..\RealLight\bin\Debug\LightAndShade.dll")
)

$managed = "C:\Program Files (x86)\Steam\steamapps\common\Cities_Skylines\Cities_Data\Managed"
$root = Join-Path $PSScriptRoot "..\RealLight"

Add-Type -TypeDefinition @"
using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Threading;
public static class TestResolver
{
    public static string[] Dirs;
    [ThreadStatic] static bool busy;
    public static void Install() { AppDomain.CurrentDomain.AssemblyResolve += Resolve; }
    static Assembly Resolve(object sender, ResolveEventArgs e)
    {
        if (busy) return null;
        busy = true;
        try
        {
            string name = new AssemblyName(e.Name).Name;
            foreach (string dir in Dirs)
            {
                string path = Path.Combine(dir, name + ".dll");
                if (File.Exists(path)) return Assembly.Load(File.ReadAllBytes(path));
            }
            return null;
        }
        finally { busy = false; }
    }
}
public static class TestHelp
{
    // Single-precision arithmetic, as the mod does it: PowerShell would promote to double.
    public static float Mul(float a, float b) { return a * b; }
    public static float Div(float a, float b) { return a / b; }

    // PowerShell 5.1 puts the thread's culture back after every statement, so the switch has
    // to happen in the same call as the method under test.
    public static object InCulture(string culture, MethodInfo method, object[] args)
    {
        CultureInfo saved = Thread.CurrentThread.CurrentCulture;
        Thread.CurrentThread.CurrentCulture = new CultureInfo(culture);
        try { return method.Invoke(null, args); }
        finally { Thread.CurrentThread.CurrentCulture = saved; }
    }

    public static string CultureOf(string culture, double value)
    {
        CultureInfo saved = Thread.CurrentThread.CurrentCulture;
        Thread.CurrentThread.CurrentCulture = new CultureInfo(culture);
        try { return value.ToString(); }
        finally { Thread.CurrentThread.CurrentCulture = saved; }
    }
}
"@
[TestResolver]::Dirs = @($managed, (Split-Path -Parent $Dll), (Join-Path $PSScriptRoot "..\libs"))
[TestResolver]::Install()

# Loaded from bytes: Windows' application control can block a freshly built DLL loaded by path.
$unity = [System.Reflection.Assembly]::LoadFrom("$managed\UnityEngine.dll")
[void][System.Reflection.Assembly]::LoadFrom("$managed\ColossalManaged.dll")
$asm = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($Dll))
$fmt = $asm.GetType('RealLight.SettingsXmlFormat', $true)
$entryType = $asm.GetType('RealLight.SettingsXmlFormat+Entry', $true)
$defaults = $asm.GetType('RealLight.Settings+Defaults', $true)
$settings = $asm.GetType('RealLight.Settings', $true)
$paramsType = $asm.GetType('RealLight.Lighting.LightParams', $true)
$failed = 0

function Check([string]$name, $actual, $expected) {
    if ("$actual" -ceq "$expected") { Write-Host "ok    $name  ->  $actual" }
    else { Write-Host "FAIL  $name  ->  [$actual]  expected [$expected]"; $script:failed++ }
}

function TryNumber([string]$text) {
    $v = 0.0
    if ($fmt::TryParseNumber($text, [ref]$v)) { return $v } else { return 'refused' }
}

function TryBool([string]$text) {
    $v = $false
    if ($fmt::TryParseBool($text, [ref]$v)) { return $v } else { return 'refused' }
}

function TryKey([string]$text) {
    $v = 0
    if ($fmt::TryParseKey($text, [ref]$v)) { return $v } else { return 'refused' }
}

function Parse([string]$text) {
    $version = 0
    $dups = New-Object 'System.Collections.Generic.List[string]'
    try {
        $values = $fmt::Parse($text, [ref]$version, $dups)
        return @{ Values = $values; Version = $version; Duplicates = $dups; Error = $null }
    }
    catch {
        $inner = $_.Exception
        while ($inner.InnerException -ne $null -and -not ($inner -is [System.FormatException])) { $inner = $inner.InnerException }
        return @{ Values = $null; Version = 0; Duplicates = $dups; Error = $inner }
    }
}

function Default([string]$name) {
    $f = $defaults.GetField($name)
    if ($f -eq $null) { return $null }
    return $f.GetValue($null)
}

# ---- numbers ----------------------------------------------------------------------------

Check "47%"            ($fmt::FormatNumber([double][TestHelp]::Mul(0.47, 100))) "47"
Check "30 km"          ($fmt::FormatNumber([double][single]30)) "30"
Check "a negative"     ($fmt::FormatNumber([double][single]-0.4)) "-0.4"
Check "no -0"          ($fmt::FormatNumber(-0.00000001)) "0"
Check "four decimals"  ($fmt::FormatNumber(0.123456)) "0.1235"

# Every whole-percent slider position from 0 to 400%: stored -> written -> read -> stored must
# give back the very same float, and the number written must be the one the slider shows.
$bad = 0
foreach ($p in 0..400) {
    $stored = [TestHelp]::Div([single]$p, 100)
    $text = $fmt::FormatNumber([double][TestHelp]::Mul($stored, 100))
    $back = [TestHelp]::Div([single](TryNumber $text), 100)
    if ($back -ne $stored -or $text -ne "$p") { $bad++ ; Write-Host "   $p% -> '$text' -> $back" }
}
Check "every percent survives the file exactly" $bad 0

# The exposure slider steps 0.1 from -3 to +3, which stores float noise; four decimals drop it on
# purpose. What must hold: the value comes back within that noise, and writing it again gives the
# same text -- or a saved file would keep changing under the player.
$bad = 0
foreach ($i in -30..30) {
    $stored = [TestHelp]::Mul([single]$i, [single]0.1)
    $text = $fmt::FormatNumber([double]$stored)
    $back = [single](TryNumber $text)
    $again = $fmt::FormatNumber([double]$back)
    if ([math]::Abs([double]$back - [double]$stored) -gt 1e-5 -or $again -ne $text) { $bad++ ; Write-Host "   $stored -> '$text' -> $back -> '$again'" }
}
Check "the exposure slider: stable text, value within float noise" $bad 0

Check "dot"            (TryNumber "0.5") 0.5
Check "comma refused"  (TryNumber "0,5") "refused"
Check "no thousands"   (TryNumber "13,500") "refused"
Check "percent sign"   (TryNumber "47%") 47
Check "spaces"         (TryNumber " 12 ") 12
Check "a sign"         (TryNumber "-1.5") -1.5
Check "NaN refused"    (TryNumber "NaN") "refused"
Check "inf refused"    (TryNumber "Infinity") "refused"
Check "empty refused"  (TryNumber "") "refused"

# A German Windows writes 0,5 -- the file must not.
$format = $fmt.GetMethod('FormatNumber')
$parse = $fmt.GetMethod('TryParseNumber')
Check "de-DE really is a comma culture" ([TestHelp]::CultureOf('de-DE', 0.5)) "0,5"
Check "de-DE writes a dot" ([TestHelp]::InCulture('de-DE', $format, @([double]0.5))) "0.5"
$args2 = [object[]]@("0.5", [double]0)
[void][TestHelp]::InCulture('de-DE', $parse, $args2)
Check "de-DE reads a dot" $args2[1] 0.5
$args2 = [object[]]@("0,5", [double]0)
Check "de-DE still refuses a comma" ([TestHelp]::InCulture('de-DE', $parse, $args2)) "False"

# ---- switches ---------------------------------------------------------------------------

Check "true"   (TryBool "true") "True"
Check "on"     (TryBool " on ") "True"
Check "1"      (TryBool "1") "True"
Check "false"  (TryBool "false") "False"
Check "no"     (TryBool "no") "False"
Check "maybe"  (TryBool "maybe") "refused"

# ---- keys -------------------------------------------------------------------------------

$ctrl = 0x40000000; $shift = 0x20000000; $alt = 0x10000000
$F7 = 288; $F10 = 291

Check "F10 out"                  ($fmt::FormatKey($F10)) "F10"
Check "F10 in"                   (TryKey "F10") $F10
Check "the panel key's default"  ($fmt::FormatKey($settings::DefaultPanelKey)) "F10"
Check "the on/off key's default" ($fmt::FormatKey($settings::DefaultToggleKey)) "Shift+F10"
Check "Shift+F10 in"             (TryKey "shift+f10") ($F10 -bor $shift)
Check "None in"                  (TryKey "none") 0
Check "a number refused"         (TryKey "288") "refused"
Check "unknown key"              (TryKey "Foo") "refused"

$keyType = $unity.GetType('UnityEngine.KeyCode')
$bad = 0
foreach ($code in [Enum]::GetValues($keyType)) {
    if ([int]$code -eq 0) { continue }
    foreach ($mods in @(0, $ctrl, ($ctrl -bor $shift -bor $alt))) {
        $encoded = [int]$code -bor $mods
        $text = $fmt::FormatKey($encoded)
        $back = TryKey $text
        if ($back -ne $encoded) { $bad++; if ($bad -le 5) { Write-Host "   $encoded -> '$text' -> $back" } }
    }
}
Check "every Unity key, with modifiers, both ways" $bad 0

# ---- every slider's default inside its range ----------------------------------------------

$catalog = Get-Content (Join-Path $root "UI\SettingsCatalog.cs") -Raw
$blocks = [regex]::Split($catalog, 'Add\(new Row') | Select-Object -Skip 1
$bad = @()
$checked = 0
foreach ($b in $blocks) {
    $b = $b.Substring(0, $b.IndexOf('});'))
    if ($b -notmatch 'DefaultFloat = Settings\.Defaults\.(\w+)') { continue }
    $name = $Matches[1]
    if ($b -notmatch 'Min = (-?[\d.]+)f, Max = (-?[\d.]+)f') { $bad += "$name (no range)"; continue }
    $min = [double]$Matches[1]; $max = [double]$Matches[2]
    $percent = $b -match 'Kind = RowKind\.Percent'
    $value = Default $name
    if ($value -eq $null) { $bad += "$name (no such default)"; continue }
    $shown = if ($percent) { [double][TestHelp]::Mul([single]$value, 100) } else { [double]$value }
    if ($shown -lt $min - 1e-4 -or $shown -gt $max + 1e-4) { $bad += "$name $shown outside $min..$max" }
    $checked++
}
Check "every slider default is inside its slider ($checked rows)" ($bad -join "; ") ""

# ---- the looks (UI\LookPresets.cs) -----------------------------------------------------------
# A LOOK IS EVERY LIGHT ROW (0.1.2): LookPresets.Owns = a row a player's preset holds (the Lighting, Atmosphere and Post-FX
# tabs, not held, not the master switch, not Look/Performance) that the quality tier does not set (UI\Presets.cs), plus the
# look's rows with no UI (HiddenRows). Natural's value = the row's default (built from the catalog: a fresh install is
# Natural); Cinematic's = Natural's but for CinematicRows. Owns runs on the catalog in game; here the same rule is read
# from the sources, so the counts and the one-owner rule are checked without the game.
$looks = Get-Content (Join-Path $root "UI\LookPresets.cs") -Raw
$presetsSource = Get-Content (Join-Path $root "UI\Presets.cs") -Raw
$scopeType = $asm.GetType('RealLight.Scope', $true)
$tierRows = @([regex]::Matches($presetsSource, '(?:Switch\(Settings\.|Int = Settings\.)(\w+)') | ForEach-Object { $_.Groups[1].Value })
$hiddenRows = @([regex]::Matches(([regex]::Match($looks, 'IEnumerable<FloatSetting> HiddenRows[\s\S]*?\n        \}').Value), 'yield return Settings\.(\w+);') | ForEach-Object { $_.Groups[1].Value })
# The anti-aliasing rows (MyPresets.IsAntialiasing, 2026-12-21): no look's, read from the source as the rule above.
$myPresetsSource = Get-Content (Join-Path $root "UI\MyPresets.cs") -Raw
$aaRows = @([regex]::Matches(([regex]::Match($myPresetsSource, 'bool IsAntialiasing\(Row row\)[\s\S]*?\n        \}').Value), 'Settings\.(\w+)') | ForEach-Object { $_.Groups[1].Value })
$ranges = @{}
$lookRows = @(); $tierShown = @(); $blockNames = @{}
foreach ($b in $blocks) {
    $b = $b.Substring(0, $b.IndexOf('});'))
    $m = [regex]::Match($b, '(Float|Bool|Int) = Settings\.(\w+),')
    if (-not $m.Success) { continue }
    $n = $m.Groups[2].Value
    if ($b -match 'Min = (-?[\d.]+)f, Max = (-?[\d.]+)f') {
        $r = [regex]::Match($b, 'Min = (-?[\d.]+)f, Max = (-?[\d.]+)f')
        $ranges[$n] = @([double]$r.Groups[1].Value, [double]$r.Groups[2].Value, ($b -match 'Kind = RowKind\.Percent'))
    }
    $panel = [regex]::Match($b, 'Panel = PanelPage\.(\w+)').Groups[1].Value
    $held = $false
    $h = [regex]::Match($b, 'Held = (!?)Scope\.(\w+)')
    if ($h.Success) { $v = [bool]$scopeType.GetField($h.Groups[2].Value).GetValue($null); $held = if ($h.Groups[1].Value -eq '!') { -not $v } else { $v } }
    elseif ($b -match 'Held = true') { $held = $true }
    $master = $b -match 'Master = true'
    if ($blockNames.ContainsKey($n)) { continue }
    $blockNames[$n] = 1
    # 'Presets' = the Quick settings tab's rows (2026-12-09: the profiles hold them; its Profile bar has no setting, Performance is the tier).
    $covered = (@('Light', 'Sky', 'Picture', 'Presets') -contains $panel) -and -not $held -and -not $master -and $n -ne 'Look' -and $n -ne 'Performance' -and -not ($aaRows -contains $n)
    $hidden = ($panel -eq '') -and ($hiddenRows -contains $n) -and ($b -notmatch 'Options = OptionsPage\.') -and -not $held
    if ($tierRows -contains $n) { if ($covered) { $tierShown += $n }; continue }
    if ($covered -or $hidden) { $lookRows += $n }
}
Write-Host "      look rows ($($lookRows.Count)): $($lookRows -join ' ')"
Check "the quality tier's rows (11: TextureAniso since 2026-12-09, ShadeByPixelSlices since 2026-12-23) are all shown on the light tabs and none is a look's" ("" + $tierRows.Count + " " + $tierShown.Count + " " + @($tierRows | Where-Object { $lookRows -contains $_ }).Count) "11 11 0"
Check "the four hidden look rows are the looks' (NightSky, BlueHour, SkyStyle, LightStyle; SunShafts a Sky row since 2026-12-10)" (($hiddenRows | Where-Object { $lookRows -contains $_ }) -join ' ') "NightSky BlueHour SkyStyle LightStyle"
Check "Specular BRDF's rows are the look's (the author's example, 0.1.2): MaterialRoughness, MaterialGroundGlint, GlintBack" `
    ((@('MaterialRoughness', 'MaterialGroundGlint', 'GlintBack', 'Materials') | ForEach-Object { if ($lookRows -contains $_) { 'look' } elseif ($tierRows -contains $_) { 'tier' } else { 'none' } }) -join ' ') "look look look tier"
Check "the master switch, the Camera / Performance / Unlock tabs and held rows are no look's" `
    ((@('LightEnabled', 'CamDof', 'RealisticCamera', 'ZoomPopup', 'GpuTrees', 'AllocProbe', 'RenderItLight', 'ShadowStrength', 'Contrast') | Where-Object { $lookRows -contains $_ }) -join ' ') ""
Check "a look owns over 100 rows (24 before 0.1.2)" ($lookRows.Count -gt 100) $true
Check "the Quick settings' picture rows are the looks' (the profiles hold them, 2026-12-09)" `
    ((@('SunIntensity', 'PictureGamma', 'PictureContrast', 'PictureSaturation', 'PictureWarmth') |
        ForEach-Object { if ($lookRows -contains $_) { 'look' } else { 'none' } }) -join ' ') "look look look look look"
Check "the anti-aliasing, its sliders and the sharpening are no look's or profile's (2026-12-21: decoupled from the profiles)" `
    ((@('AntialiasingMode', 'AntialiasingMotion', 'FsrStrength', 'FsrMotion', 'FsrTrails', 'Sharpening', 'SharpeningStrength') |
        ForEach-Object { if ($lookRows -contains $_) { 'look' } else { 'none' } }) -join ' ') "none none none none none none none"
Check "every file from before 0.1.4 moves to SMAA + FSR 3.1 once (FsrForAll), whatever its look" `
    ([regex]::IsMatch([IO.File]::ReadAllText((Join-Path $root "SettingsXml.cs")), 'Remove\("FsrForAll"\)[\s\S]*AntialiasingMode\.value = Settings\.AaFsr[\s\S]*FsrForAll\.value = true')) $true

# ---- the quality tiers (UI\Presets.cs) -----------------------------------------------------------
# Four tiers since 2026-12-09 (Low 0, Medium 4, High 2, Ultra 5; 1 the retired Medium, never reused), the table read from the
# source: High must be every row's default (Natural + High = every default), each tier a step up from the one before it.
$tierTable = @{}
foreach ($m in [regex]::Matches($presetsSource, 'Switch\(Settings\.(\w+),\s*(true|false),\s*(true|false),\s*(true|false),\s*(true|false)\)')) {
    $tierTable[$m.Groups[1].Value] = @(2..5 | ForEach-Object { if ($m.Groups[$_].Value -eq 'true') { 1 } else { 0 } })
}
foreach ($m in [regex]::Matches($presetsSource, 'Int = Settings\.(\w+), Values = new\[\] \{([^}]*)\}')) {
    $tierTable[$m.Groups[1].Value] = @($m.Groups[2].Value.Split(',') | ForEach-Object {
        $v = $_.Trim(); if ($v -match '^Settings\.(\w+)$') { [int]$settings.GetField($Matches[1]).GetValue($null) } else { [int]$v } })
}
$want = [ordered]@{
    ShadeByPixel = '0 1 1 1'; ShadeByPixelSize = "$($settings::PixelSizeHalf) $($settings::PixelSizeHalf) $($settings::PixelSizeHalf) $($settings::PixelSizeFull)"
    ShadeByPixelSlices = '2 2 4 4'
    ContactShadows = '0 1 1 1'; LampShadows = '0 0 1 1'; CityShadows = '0 1 1 1'; CityShafts = '0 0 1 1'; Glare = '0 1 1 1'
    Materials = '0 1 1 1'; MaterialsByPixel = '0 0 1 1'; TextureAniso = '4 8 16 16'
}
Check "the tier table, Low Medium High Ultra, row by row (the brief's 2026-12-09, the slices 2026-12-23)" `
    ((@($want.Keys | ForEach-Object { "$_=" + ($tierTable[$_] -join ' ') })) -join '; ') ((@($want.Keys | ForEach-Object { "$_=" + $want[$_] })) -join '; ')
Check "no other row in a tier (CascadeTransition, HeadlightShadows, MaterialScreenReflections, ShadowQuality, ShadowBudget... are the player's)" `
    ((@($tierTable.Keys | Where-Object { -not $want.Contains($_) }) | Sort-Object) -join ' ') ""
# The Performance tab (2026-12-27): one switch over the parts of a job; the parts and the allocation probe have rows without a UI.
$perfRows = @(); $noUi = @()
foreach ($b in $blocks) {
    $b = $b.Substring(0, $b.IndexOf('});'))
    $m = [regex]::Match($b, '(?:Bool|Int|Float) = Settings\.(\w+),')
    if (-not $m.Success) { continue }
    if ($b -match 'Panel = PanelPage\.Performance,') { $perfRows += $m.Groups[1].Value }
    elseif ($b -notmatch 'Panel = |Options = ') { $noUi += $m.Groups[1].Value }
}
Check "the Performance tab's rows, in order" ($perfRows -join ' ') "DetailDistance DetailBuildings DetailRoads DetailMarkings FarMarkings FasterProps FasterTrees FasterBuildings ShadowBudget ShadowCascades"
$parts = [ordered]@{}
$perfSource = Get-Content (Join-Path $PSScriptRoot "..\RealLight\Performance\PerfSettings.cs") -Raw
foreach ($m in [regex]::Matches($perfSource, 'group == Settings\.(\w+)\)\s+return new\[\] \{([^}]*)\}')) {
    $parts[$m.Groups[1].Value] = @([regex]::Matches($m.Groups[2].Value, 'Settings\.(\w+)') | ForEach-Object { $_.Groups[1].Value })
}
Check "each switch's parts (PerfSettings.PartsOf)" ((@($parts.Keys | ForEach-Object { "$_=" + ($parts[$_] -join '+') })) -join ' ') `
    "FasterProps=InstanceProps+BatchProps FasterTrees=GpuTrees+TreeLoop+InstanceTrees FasterBuildings=FastBuildings+FastBuildingProps"
Check "the parts and the allocation probe are saved with no row in the panel" `
    ((@(@($parts.Values | ForEach-Object { $_ }) + 'AllocProbe' | Where-Object { $noUi -notcontains $_ })) -join ' ') ""
Check "a switch and its parts have the same default" `
    ((@($parts.Keys | Where-Object { $g = Default $_; @($parts[$_] | Where-Object { (Default $_) -ne $g }).Count -gt 0 })) -join ' ') ""

$notDefault = @()
foreach ($n in $tierTable.Keys) {
    $d = Default $n
    $dv = if ($d -is [bool]) { if ($d) { 1 } else { 0 } } else { [int]$d }
    if ($tierTable[$n][2] -ne $dv) { $notDefault += "$n High $($tierTable[$n][2]) default $dv" }
}
Check "High is every tier row's default (Natural + High = every default)" ($notDefault -join '; ') ""
$stepDown = @()
foreach ($n in $tierTable.Keys) { $v = $tierTable[$n]; if ($n -ne 'ShadeByPixelSize') { for ($i = 1; $i -lt 4; $i++) { if ($v[$i] -lt $v[$i - 1]) { $stepDown += $n } } } }
Check "every tier has at least what the one below it has (the size row aside: Full = 0 is the larger)" ($stepDown -join ' ') ""
Check "the tiers' numbers: Low 0, Medium 4, High 2, Custom 3, Ultra 5 (1 retired, never reused)" `
    ("" + $settings::PresetLow + " " + $settings::PresetMedium + " " + $settings::PresetHigh + " " + $settings::PresetCustom + " " + $settings::PresetUltra + " " + $settings::PresetMediumRetired) "0 4 2 3 5 1"
$qualityChoice = [regex]::Match($catalog, 'Int = Settings\.Performance,[\s\S]*?ChoiceValues = new\[\] \{([^}]*)\}').Groups[1].Value -replace '\s+', ''
$baseChoice = [regex]::Match($catalog, 'Int = Settings\.PerformanceBase,[\s\S]*?ChoiceValues = new\[\] \{([^}]*)\}').Groups[1].Value -replace '\s+', ''
$qualityHidden = [regex]::Match($catalog, 'Int = Settings\.Performance,[\s\S]*?HiddenChoiceValues = new\[\] \{([^}]*)\}').Groups[1].Value -replace '\s+', ''
Check "the Quality row shows Low, Medium, High, Custom, Ultra hidden (2026-12-10); the hidden PerformanceBase row takes every tier (a number not listed is refused at a load)" `
    ("$qualityChoice | $qualityHidden | $baseChoice") "Settings.PresetLow,Settings.PresetMedium,Settings.PresetHigh,Settings.PresetCustom | Settings.PresetUltra | Settings.PresetLow,Settings.PresetMedium,Settings.PresetHigh,Settings.PresetUltra"
$tierType = $asm.GetType('RealLight.UI.Presets', $true)
function Closest([int[]]$counts) { return $tierType::PickClosest([System.Collections.Generic.List[int]]$counts) }
Check "the closest tier: the most rows wins (Low, Medium, High, Ultra counts)" ("" + (Closest @(10, 3, 1, 0)) + " " + (Closest @(2, 9, 4, 3)) + " " + (Closest @(0, 3, 8, 9))) "0 4 5"
Check "a tie goes to High, never Ultra (High = Ultra, all equal); Medium before Low; Low before Ultra" `
    ("" + (Closest @(0, 0, 9, 9)) + " " + (Closest @(5, 5, 5, 5)) + " " + (Closest @(7, 7, 2, 2)) + " " + (Closest @(7, 2, 2, 7))) "2 2 4 0"
# A file written before a tier row existed (TextureAniso, 2026-12-09) takes the stored tier's value (Presets.FromTier, called by
# SettingsXml.Apply through FillMissingFromTier), so a Low player stays Low, not Custom.
function FromTier([int]$tier, [string[]]$absent) {
    $names = New-Object 'System.Collections.Generic.List[string]'; $names.Add('ShadeByPixel'); $names.Add('TextureAniso')
    $vals = New-Object 'System.Collections.Generic.List[int[]]'; $vals.Add([int[]]@(0, 1, 1, 1)); $vals.Add([int[]]@(4, 8, 16, 16))
    $set = New-Object 'System.Collections.Generic.HashSet[string]'; foreach ($x in $absent) { [void]$set.Add($x) }
    return (@($tierType::FromTier($tier, $names, $vals, $set) | ForEach-Object { "$($_.Key)=$($_.Value)" }) -join ' ')
}
Check "a file with Performance Low / Medium / High / Ultra and no TextureAniso: 4 / 8 / 16 / 16" `
    ((@($settings::PresetLow, $settings::PresetMedium, $settings::PresetHigh, $settings::PresetUltra) | ForEach-Object { FromTier $_ @('TextureAniso') }) -join ', ') "TextureAniso=4, TextureAniso=8, TextureAniso=16, TextureAniso=16"
Check "Custom, the retired Medium (1) or an unknown number fill nothing; a row the file holds is kept as written" `
    ("" + (FromTier $settings::PresetCustom @('TextureAniso')) + "|" + (FromTier 1 @('TextureAniso')) + "|" + (FromTier 99 @('TextureAniso')) + "|" + (FromTier $settings::PresetLow @())) "|||"
$sx = Get-Content (Join-Path $root "SettingsXml.cs") -Raw
Check "SettingsXml.Apply fills the missing tier rows (never for a profile), after the hidden look rows, before PerformanceBase's closest tier" `
    ([regex]::IsMatch($sx, 'LookPresets\.FillHiddenFromLook\(result\.Missing\)[\s\S]*which == null \? Presets\.FillMissingFromTier\(result\.Missing\)[\s\S]*Settings\.PerformanceBase\.value = Presets\.Closest\(\)')) $true
# The textures' rows (2026-12-09): the level a tier row, the bias a look's (Post-FX tab), both at today's values by default.
Check "TextureAniso is the tier's, TextureMipBias a look's (profiles hold it)" `
    ((@('TextureAniso', 'TextureMipBias') | ForEach-Object { if ($lookRows -contains $_) { 'look' } elseif ($tierRows -contains $_) { 'tier' } else { 'none' } }) -join ' ') "tier look"
Check "the textures' defaults are the levels before the rows: 16x, mip bias -0.5" ("" + (Default 'TextureAniso') + " " + ([double][single](Default 'TextureMipBias'))) "16 -0.5"
$anisoChoice = [regex]::Match($catalog, 'Int = Settings\.TextureAniso,[\s\S]*?ChoiceValues = new\[\] \{([^}]*)\}').Groups[1].Value -replace '\s+', ''
Check "the anisotropic filtering row offers 1 (off), 2, 4, 8, 16" $anisoChoice "1,2,4,8,16"

$cine = @{}
foreach ($m in [regex]::Matches($looks, 'public const float (\w+) = (-?[\d.]+)f;')) { $cine[$m.Groups[1].Value] = [double]$m.Groups[2].Value }
$cineRows = @{}
$bad = @()
foreach ($m in [regex]::Matches($looks, 'yield return Cinematic\(Settings\.(\w+),\s*([^)]*)\);')) {
    $row = $m.Groups[1].Value; $v = $m.Groups[2].Value.Trim()
    $value = if ($v -match '^Cine\.(\w+)$') { $cine[$Matches[1]] } else { [double]($v -replace 'f$', '') }
    $cineRows[$row] = $value
    if ($lookRows -notcontains $row) { $bad += "$row is no look's row" }
    $r = $ranges[$row]
    if ($r -ne $null) {
        $shown = if ($r[2]) { $value * 100 } else { $value }
        if ($shown -lt $r[0] - 1e-4 -or $shown -gt $r[1] + 1e-4) { $bad += "$row $shown outside $($r[0])..$($r[1])" }
    } elseif ($hiddenRows -notcontains $row) { $bad += "$row (no slider)" }
}
Check "every Cinematic value is a look row's, inside its slider ($($cineRows.Count) rows)" ($bad -join "; ") ""
Check "Cinematic no longer keeps the visibility and the low sun as they were (both Natural's since 0.1.2)" ("" + $cineRows.ContainsKey('Visibility') + " " + $cineRows.ContainsKey('LowSun') + " " + ($looks -match 'Keep\b')) "False False False"
Check "a fresh install's look is Natural" ([int](Default 'Look')) ([int]$settings::LookNatural)
$choice = [regex]::Match($catalog, 'ChoiceValues = new\[\]\s*\{\s*Settings\.LookNatural[^}]*\}').Value -replace '\s+', ' '
Check "the Look row lists Natural, Cinematic (8) and Custom only (the others retired 2026-11-22, Natural Sunlit never released)" `
    ("" + ($choice -match "{ Settings.LookNatural, Settings.LookCinematic, Settings.LookCustom }") + " " + $settings::LookCinematic) "True 8"
# The sunlit detail (2026-12-28): Natural's own, so Cinematic's too, as every row Cinematic does not name.
Check "the sunlit detail: 100% by default, a look's row, Natural's in Cinematic too" `
    ("" + [double][single](Default "SunlitDetail") + " " + ($lookRows -contains 'SunlitDetail') + " " + $cineRows.ContainsKey("SunlitDetail")) "1 True False"
Check "Natural = the author's RL 1 (0.1.2): ground glint 15%, ground roughness 50%, stars 175%; back-scatter off (12-09)" `
    ((@('MaterialGroundGlint', 'MaterialGroundRoughness', 'GlintBack', 'StarBrightness') | ForEach-Object { ([double][single](Default $_)).ToString('0.###', [Globalization.CultureInfo]::InvariantCulture) }) -join ' ') "0.15 0.5 0 1.75"
# The violet night sky (2026-11-19): a row with no UI, 0 by default; no look carries it (Cinematic's night is Natural's).
$nightSkyBlock = @($blocks | Where-Object { $_.Substring(0, $_.IndexOf('});')) -match 'Float = Settings\.NightSky,' })
$nightSkyUi = if ($nightSkyBlock.Count -eq 1) { $nightSkyBlock[0].Substring(0, $nightSkyBlock[0].IndexOf('});')) -match 'Panel =' } else { $true }
Check "the night sky: one row with no panel page, default 0, a look row, Natural's in Cinematic too" `
    ("" + $nightSkyBlock.Count + " " + $nightSkyUi + " " + [double][single](Default 'NightSky') + " " + ($lookRows -contains 'NightSky') + " " + $cineRows.ContainsKey('NightSky')) "1 False 0 True False"
# Cinematic's night is Natural's (2026-11-19) but for the night light's colour (50%).
Check "the Cinematic look's night rows are Natural's (DuskTone, NightSky, NightAir, NightLevel, CityGlow)" `
    ((@('DuskTone', 'NightSky', 'NightAir', 'NightLevel', 'CityGlow') | Where-Object { $cineRows.ContainsKey($_) -or $lookRows -notcontains $_ }) -join ' ') ""
Check "the Cinematic look's night light colour is 50%, Natural's the default 0" ("" + $cineRows['NightColour'] + " " + [double][single](Default 'NightColour')) "0.5 0"
# Cinematic's blue hour (2026-11-19, Lighting/BlueHour.cs): a row with no UI, default 0, Cinematic's 1; its weight by the sun and the
# values it draws.
$blueBlock = @($blocks | Where-Object { $_.Substring(0, $_.IndexOf('});')) -match 'Float = Settings\.BlueHour,' })
$blueUi = if ($blueBlock.Count -eq 1) { $blueBlock[0].Substring(0, $blueBlock[0].IndexOf('});')) -match 'Panel =' } else { $true }
Check "the blue hour is Cinematic's alone: one row with no panel page, default 0, CinematicOnly at 1" `
    ("" + $blueBlock.Count + " " + $blueUi + " " + [double][single](Default 'BlueHour') + " " + $cineRows.ContainsKey('BlueHour') + " " + $cine['BlueHour']) "1 False 0 True 1"
$blue = $asm.GetType('RealLight.Lighting.BlueHour', $true)
Check "the blue hour's weight: whole at 5, 0 and -6 deg, half at -9, gone at -12 and under, 0 for NaN" ((@(5.0, 0.0, -6.0, -9.0, -12.0, -40.0, [double]::NaN) | ForEach-Object { $blue::Weight($_).ToString('0.###', [Globalization.CultureInfo]::InvariantCulture) }) -join ' ') "1 1 1 0.5 0 0 0"
Check "Cinematic drawn: night light colour 100% / 75% / 50% at weight 1 / 0.5 / 0; dusk tone 100% / 50% / 0; strength 0 = the rows'" `
    ((@($blue::NightColour(0.5, 1, 1), $blue::NightColour(0.5, 1, 0.5), $blue::NightColour(0.5, 1, 0), $blue::DuskTone(0, 1, 1), $blue::DuskTone(0, 1, 0.5), $blue::DuskTone(0, 1, 0), $blue::NightColour(0.3, 0, 1), $blue::DuskTone(0.4, 0, 1)) | ForEach-Object { ([double]$_).ToString('0.###', [Globalization.CultureInfo]::InvariantCulture) }) -join ' ') "1 0.75 0.5 1 0.5 0 0.3 0.4"
# Cinematic's sky (2026-11-20, Lighting/SkyStyle.cs): the look's alone, a row with no UI, 0 by default, Cinematic's 1; its weights' ends.
$skyStyleBlock = @($blocks | Where-Object { $_.Substring(0, $_.IndexOf('});')) -match 'Float = Settings\.SkyStyle,' })
$skyStyleUi = if ($skyStyleBlock.Count -eq 1) { $skyStyleBlock[0].Substring(0, $skyStyleBlock[0].IndexOf('});')) -match 'Panel =' } else { $true }
Check "Cinematic's sky is Cinematic's alone: one row with no panel page, default 0, CinematicOnly at 1" `
    ("" + $skyStyleBlock.Count + " " + $skyStyleUi + " " + [double][single](Default 'SkyStyle') + " " + $cineRows.ContainsKey('SkyStyle') + " " + $cine['SkyStyle']) "1 False 0 True 1"
$skyStyleType = $asm.GetType('RealLight.Lighting.SkyStyle', $true)
$ic = [Globalization.CultureInfo]::InvariantCulture
Check "Cinematic's sky: the grade none at +2 deg and over, a quarter at 0 (back-loaded), whole from -2 down; the base none from -1 up, half at -2.5, whole from -4; 0 for NaN" `
    (((@(5.0, 2.0, 0.0, -2.0, -20.0, [double]::NaN) | ForEach-Object { $skyStyleType::GradeWeight($_).ToString('0.###', $ic) }) -join ' ') + " | " +
    ((@(0.0, -1.0, -2.5, -4.0, -30.0, [double]::NaN) | ForEach-Object { $skyStyleType::BaseWeight($_).ToString('0.###', $ic) }) -join ' ')) "0 0 0.25 1 1 0 | 0 0 0.5 1 1 0"
Check "Cinematic's sky: the purple light whole to -1.5 deg, 0.3 at -3.5, gone from -6; R 1 at -1 and over, 0.25 at -3" `
    (((@(2.0, -1.5, -3.5, -6.0, -10.0) | ForEach-Object { $skyStyleType::TintBySun($_).ToString('0.###', $ic) }) -join ' ') + " | " + $skyStyleType::Level(0.0).ToString('0.###', $ic) + " " + $skyStyleType::Level(-3.0).ToString('0.###', $ic)) "1 1 0.3 0 0 | 1 0.25"
$v0 = $skyStyleType::Compute(0.0, -3.0, 0.18, $true); $v1 = $skyStyleType::Compute(1.0, 5.0, 0.18, $true); $v2 = $skyStyleType::Compute(1.0, -3.0, 0.18, $false)
Check "Cinematic's sky: off at strength 0, with the sun up, and without one atmosphere's twilight (all four values 0)" `
    ("" + $v0.W + $v0.Yref + $v0.R + $v0.Tint + " " + $v1.W + $v1.Yref + $v1.R + $v1.Tint + " " + $v2.W + $v2.Yref + $v2.R + $v2.Tint) "0000 0000 0000"
# The sun shafts (2026-11-20 for Cinematic, held; a Sky row of their own 2026-12-10): one row on the Sky page, a look's
# (the profiles hold it), 50% by default (the author, 2026-12-10), Natural's in Cinematic too since 0.1.3 (2026-12-12).
$shaftBlock = @($blocks | Where-Object { $_.Substring(0, $_.IndexOf('});')) -match 'Float = Settings\.SunShafts,' })
$shaftUi = if ($shaftBlock.Count -eq 1) { $shaftBlock[0].Substring(0, $shaftBlock[0].IndexOf('});')) -match 'Panel = PanelPage\.Sky,' } else { $false }
Check "the sun shafts: one row on the Sky page, a look's row, default 50%, Natural's in Cinematic too" `
    ("" + $shaftBlock.Count + " " + $shaftUi + " " + ($lookRows -contains 'SunShafts') + " " + [double][single](Default 'SunShafts') + " " + $cineRows.ContainsKey('SunShafts')) "1 True True 0.5 False"
# Cinematic on Natural's base (0.1.3, the author 2026-12-12: "Cinematic and Natural should both have the same bases -- where they
# differ is Cinematic has that purple-ish haze and tone, the city glow dome, etc. like GTA 6"): its own rows are its style
# alone, each off Natural's (a row at Natural's value would be a copy that a later Natural change leaves behind).
$style = @('AirHaze', 'AirStart', 'BlueHour', 'CityDomeBrightness', 'CityDomeSpread', 'DayTone', 'DuskLight', 'LightStyle', 'NightColour', 'SkyStyle', 'StarBrightness', 'StarTwinkle')
$same = @($cineRows.Keys | Where-Object { [math]::Abs([double][single](Default $_) - $cineRows[$_]) -lt 1e-6 })
Check "Cinematic's own rows are its style alone (the haze, the day's tone, the sunset, the night's violet, the blue hour, its sky, its dome and stars, its lights), none at Natural's" `
    ("" + ((@($cineRows.Keys | Sort-Object)) -join ' ') + " | " + ($same -join ' ')) ("" + ($style -join ' ') + " | ")
Check "Cinematic's dusk light 72% (its 0.1.2 fit, 30% x the old shade fill 240%, on Natural's shade)" ("" + $cineRows['DuskLight']) "0.72"
# Cinematic's way with lights (2026-11-19): the look's alone, a row with no UI as NightSky, 0 by default, Cinematic's 1.
$styleBlock = @($blocks | Where-Object { $_.Substring(0, $_.IndexOf('});')) -match 'Float = Settings\.LightStyle,' })
$styleUi = if ($styleBlock.Count -eq 1) { $styleBlock[0].Substring(0, $styleBlock[0].IndexOf('});')) -match 'Panel =' } else { $true }
Check "Cinematic's way with lights is Cinematic's alone: one row with no panel page, default 0, CinematicOnly at 1" `
    ("" + $styleBlock.Count + " " + $styleUi + " " + [double][single](Default 'LightStyle') + " " + $cineRows.ContainsKey('LightStyle') + " " + $cine['LightStyle']) "1 False 0 True 1"

# A hidden look row the file did not hold takes the stored look's value at a load (LookPresets.HiddenFromLook, called
# by SettingsXml.Apply through FillHiddenFromLook; 2026-11-19: the author's file said Look 8 before NightSky existed).
# The pure part, on the entries as LookPresets holds them: NightSky (hidden; every look its default since Cinematic's night
# went back to Natural's) and ClearSun (a shown row; its Natural default, Cinematic's Cine value), in look order Natural,
# Cinematic (Vivid, Soft, Cinematic and Real retired 2026-11-22).
$lookType = $asm.GetType('RealLight.UI.LookPresets', $true)
$nsNat = [single](Default 'NightSky'); $nsCine = $nsNat
$csNat = [single](Default 'ClearSun'); $csCine = $csNat
function Carried([int]$look, [string[]]$absent) {
    $names = New-Object 'System.Collections.Generic.List[string]'; $names.Add('NightSky'); $names.Add('ClearSun')
    $hid = New-Object 'System.Collections.Generic.List[bool]'; $hid.Add($true); $hid.Add($false)
    $vals = New-Object 'System.Collections.Generic.List[float[]]'
    $vals.Add([single[]]@($nsNat, $nsCine)); $vals.Add([single[]]@($csNat, $csCine))
    $set = New-Object 'System.Collections.Generic.HashSet[string]'; foreach ($a in $absent) { [void]$set.Add($a) }
    $out = $lookType::HiddenFromLook($look, $names, $hid, $vals, $set)
    return (@($out | ForEach-Object { "$($_.Key)=$($_.Value)" }) -join ' ')
}
Check "a file with Look 8 (Cinematic) and no NightSky: Cinematic carries the default 0 (FillHiddenFromLook sets nothing: the value is already it)" (Carried $settings::LookCinematic @('NightSky')) "NightSky=0"
Check "a file with Look 8 and NightSky written (e.g. 1.5): nothing filled, the file's value kept" (Carried $settings::LookCinematic @()) ""
Check "a file with Look 0 (Natural) and no NightSky: its Natural value, the default (0)" (Carried $settings::LookNatural @('NightSky')) "NightSky=0"
Check "a SHOWN look row (ClearSun) absent from the file is never filled from the look" (Carried $settings::LookCinematic @('ClearSun')) ""
Check "Custom (or an unknown look number) fills nothing" ("" + (Carried $settings::LookCustom @('NightSky')) + "|" + (Carried 99 @('NightSky'))) "|"
# LightStyle (2026-11-19), the same rule: a file with Look 8 and no LightStyle means Cinematic's lights.
$lsNat = [single](Default 'LightStyle'); $lsCine = [single]$cine['LightStyle']
function CarriedStyle([int]$look, [string[]]$absent) {
    $names = New-Object 'System.Collections.Generic.List[string]'; $names.Add('NightSky'); $names.Add('LightStyle')
    $hid = New-Object 'System.Collections.Generic.List[bool]'; $hid.Add($true); $hid.Add($true)
    $vals = New-Object 'System.Collections.Generic.List[float[]]'
    $vals.Add([single[]]@($nsNat, $nsCine)); $vals.Add([single[]]@($lsNat, $lsCine))
    $set = New-Object 'System.Collections.Generic.HashSet[string]'; foreach ($x in $absent) { [void]$set.Add($x) }
    return (@($lookType::HiddenFromLook($look, $names, $hid, $vals, $set) | ForEach-Object { "$($_.Key)=$($_.Value)" }) -join ' ')
}
Check "a file with Look 8 (Cinematic) and neither NightSky nor LightStyle: LightStyle takes Cinematic's 1, NightSky the default 0" (CarriedStyle $settings::LookCinematic @('NightSky', 'LightStyle')) "NightSky=0 LightStyle=1"
Check "a file with Look 8 and LightStyle written (e.g. 0.5): LightStyle kept as written" (CarriedStyle $settings::LookCinematic @('NightSky')) "NightSky=0"
Check "a file with Look 0 (Natural) and no LightStyle: its default (0)" (CarriedStyle $settings::LookNatural @('LightStyle')) "LightStyle=0"
# Only Natural and Cinematic (2026-11-22, the author kept Natural and this look only; named Cinematic 2026-11-23): the retired
# numbers (Vivid 1, Soft 2, Cinematic 3, Real 4; Reference 6, Signature 7) are known as retired, never Custom (5) or a
# look; a file holding one reads as the look its rows match, else Custom (SettingsXml.Apply -> FromRetired).
Check "the retired looks 1-4, 6, 7 and 9 (Natural Sunlit) read as retired; Natural, Custom and Cinematic do not" `
    ((@(0, 1, 2, 3, 4, 5, 6, 7, 8, 9) | ForEach-Object { if ($lookType::IsRetired($_)) { 'r' } else { '-' } }) -join '') "-rrrr-rr-r"
Check "SettingsXml.Apply reads a retired look as the look its rows match (FromRetired), after the hidden rows are filled" `
    ([regex]::IsMatch((Get-Content (Join-Path $root "SettingsXml.cs") -Raw), 'FillHiddenFromLook\(result\.Missing\)[\s\S]*LookPresets\.FromRetired\(\)')) $true
Check "Lamp colour is no look's row (it takes the colour out of every lamp: signs and signals too)" ($looks -match 'Settings\.LampColour') $false
$sxSource = Get-Content (Join-Path $root "SettingsXml.cs") -Raw
Check "SettingsXml.Apply fills the hidden look rows from what the read left missing (startup, a hand-edited file; a preset covers none)" `
    ($sxSource -match 'LookPresets\.FillHiddenFromLook\(result\.Missing\)') $true

# ---- the light model's defaults are the settings' ------------------------------------------

$lp = [Activator]::CreateInstance($paramsType)
# SunStrength is not paired: the held row's default is 200% (the author's sun disc, Settings.Defaults.SunStrength),
# the model's stays 1, real daylight, for the benches and test-light.
$pairs = @(@('ExposureEv', 'Exposure'), @('ShadeFill', 'ShadeFill'),
    @('GroundAlbedo', 'GroundBounce'), @('VisibilityKm', 'Visibility'), @('NightLevel', 'NightLevel'), @('DuskLight', 'DuskLight'), @('CityGlow', 'CityGlow'), @('NightColour', 'NightColour'),
    @('Canyon', 'Buildings'), @('CloudLight', 'CloudLight'))
$mismatch = @()
foreach ($pair in $pairs) {
    $mine = [double]$paramsType.GetField($pair[0]).GetValue($lp)
    $theirs = [double][single](Default $pair[1])
    if ([math]::Abs($mine - $theirs) -gt 1e-6) { $mismatch += "$($pair[0]) $mine vs $($pair[1]) $theirs" }
}
Check "LightParams' defaults = Settings.Defaults, field by field" ($mismatch -join "; ") ""

# The picture (step 9, Lighting/Picture.cs): Light and Shade's by default, the player's LUT off under it
# (the author, 10-24: "yes" to LUTs off by default with a keep-my-LUT option).
Check "Light and Shade's picture on by default, the player's LUT off under it" ("$(Default 'TakePicture') $(Default 'KeepGameLut')") "True False"

# ---- the file ---------------------------------------------------------------------------

function Entry($section, $group, $name, $value, $comment) {
    $e = [Activator]::CreateInstance($entryType)
    $e.Section = $section; $e.Group = $group; $e.Name = $name; $e.Value = $value; $e.Comment = $comment
    return $e
}

$list = [Activator]::CreateInstance([System.Collections.Generic.List``1].MakeGenericType($entryType))
$list.Add((Entry "In-game panel: Light tab" $null "LightEnabled" "true" "Light and Shade. true or false, default true."))
$list.Add((Entry "In-game panel: Light tab" "The shade" "ShadeFill" "100" "Light in the shade, in %. 0 to 300, default 100."))
$list.Add((Entry "In-game panel: Light tab" $null "Exposure" "-0.5" "A label -- with a dash -- and one at the end -"))
$list.Add((Entry "The game's options page" $null "PanelKey" "F10" "Open this panel. A key such as F10."))
$list.Add((Entry "The game's options page" $null "Odd" "<&>" $null))
$text = $fmt::Write($list, "Header line one`nHeader -- line two ends in a dash -")

$r = Parse $text
Check "written file parses" ($r.Error -eq $null) "True"
if ($r.Values -ne $null) {
    Check "version"           $r.Version 1
    Check "a switch"          $r.Values["LightEnabled"] "true"
    Check "a percentage"      $r.Values["ShadeFill"] "100"
    Check "a negative"        $r.Values["Exposure"] "-0.5"
    Check "a key"             $r.Values["PanelKey"] "F10"
    Check "escaped text"      $r.Values["Odd"] "<&>"
    Check "names ignore case" $r.Values["shadefill"] "100"
    Check "five values"       $r.Values.Count 5
}
Check "CRLF line ends"       ($text.Contains("`r`n")) "True"
Check "the root is <RealLight>" ($text -match "<RealLight version=`"1`">") "True"

$list = [Activator]::CreateInstance([System.Collections.Generic.List``1].MakeGenericType($entryType))
$list.Add((Entry "None" $null "EmptyText" "" "Some text, or empty."))
$list.Add((Entry "None" $null "DottedText" "1539181199.Relight2Lush" $null))
$r = Parse ($fmt::Write($list, "Header"))
Check "an empty text comes back empty" ("[" + $r.Values["EmptyText"] + "]") "[]"
Check "a dotted name comes back whole" $r.Values["DottedText"] "1539181199.Relight2Lush"

$r = Parse "<RealLight version=`"1`"><Mine><A>1</A></Mine><B> 2 </B></RealLight>"
Check "wrapped lines are looked into" ("" + $r.Values["A"] + "," + $r.Values["B"]) "1,2"

$r = Parse "<RealLight><A>1</A><a>2</a></RealLight>"
Check "twice: the last one wins" $r.Values["A"] "2"
Check "twice: and it is reported" ($r.Duplicates -join ",") "a"

$r = Parse "<RealLight>`r`n  <A>1</A>`r`n  <B>2</B>`r`n"
Check "broken file is refused" ($r.Error -is [System.FormatException]) "True"
Check "...and says where" ($r.Error.Message -match "[Ll]ine") "True"

$r = Parse "<RealGlass><A>1</A></RealGlass>"
Check "a sister mod's file is refused" ($r.Error -is [System.FormatException]) "True"

$r = Parse ""
Check "an empty file is refused" ($r.Error -is [System.FormatException]) "True"

$r = Parse "<!DOCTYPE RealLight [<!ENTITY a `"aaaa`">]><RealLight><A>&a;</A></RealLight>"
Check "a DTD is refused" ($r.Error -is [System.FormatException]) "True"

# 0.1.2's move to the new Natural (LookPresets.MoveToNewNatural, the author 2026-12-08): its OldNatural table must be
# exactly the defaults that changed since 0.1.1 (867355d, the released source), each at its 0.1.1 value; a default
# changed later without a line there would leave an untouched old-Natural player reading Custom.
Write-Host ""
$lpSource = [IO.File]::ReadAllText((Join-Path $root "UI\LookPresets.cs"))
$table = @{}
$oldBlock = [regex]::Match($lpSource, '> OldNatural\s*\{[\s\S]*?\n        \}').Value
foreach ($m in [regex]::Matches($oldBlock, 'KeyValuePair<FloatSetting, float>\(Settings\.(\w+), ([0-9.]+)f\)')) { $table[$m.Groups[1].Value] = [double]$m.Groups[2].Value }
$old011 = git -C (Join-Path $PSScriptRoot "..") show "867355d:RealLight/Settings.cs" 2>$null
if ($LASTEXITCODE -ne 0 -or -not $old011) { Write-Host "skip  the old Natural's table: 0.1.1's source (867355d) not in this clone" }
else {
    $was = @{}
    foreach ($m in [regex]::Matches(($old011 -join "`n"), 'public const float (\w+) = ([-0-9.]+)f?;')) { $was[$m.Groups[1].Value] = [double]$m.Groups[2].Value }
    $moved = @()
    foreach ($f in $defaults.GetFields()) {
        if ($f.FieldType -ne [float] -or -not $was.ContainsKey($f.Name)) { continue }
        if ([math]::Abs([double]$f.GetValue($null) - $was[$f.Name]) -gt 1e-6) { $moved += ("{0}={1}" -f $f.Name, $was[$f.Name]) }
    }
    $listed = @($table.Keys | Sort-Object | ForEach-Object { "{0}={1}" -f $_, $table[$_] })
    Check "the old Natural's table = the float defaults changed since 0.1.1, at 0.1.1's values" (($listed -join " ")) ((@($moved | Sort-Object)) -join " ")

    # The switches (2026-12-09: CascadeTransition, ShadeByPixelFast on by default): a look row's bool default changed since
    # 0.1.1 needs its line in OldNaturalSwitches, else MoveToNewNatural finds the old value, reads it as a change and moves
    # nobody. Bool rows no look owns (ShadowBudget, FastBuildings: Performance tab) are not the old Natural's.
    $switches = @{}
    foreach ($m in [regex]::Matches($lpSource, 'KeyValuePair<BoolSetting, bool>\(Settings\.(\w+), (true|false)\)')) { $switches[$m.Groups[1].Value] = $m.Groups[2].Value }
    $wasBool = @{}
    foreach ($m in [regex]::Matches(($old011 -join "`n"), 'public const bool (\w+) = (true|false);')) { $wasBool[$m.Groups[1].Value] = $m.Groups[2].Value }
    $movedBool = @()
    foreach ($f in $defaults.GetFields()) {
        if ($f.FieldType -ne [bool] -or -not $wasBool.ContainsKey($f.Name) -or -not ($lookRows -contains $f.Name)) { continue }
        $now = ([string]$f.GetValue($null)).ToLowerInvariant()
        if ($now -ne $wasBool[$f.Name]) { $movedBool += ("{0}={1}" -f $f.Name, $wasBool[$f.Name]) }
    }
    $listedBool = @($switches.Keys | Sort-Object | ForEach-Object { "{0}={1}" -f $_, $switches[$_] })
    Check "the old Natural's switches = the look rows' bool defaults changed since 0.1.1, at 0.1.1's values" (($listedBool -join " ")) ((@($movedBool | Sort-Object)) -join " ")
}
# 0.1.3's move of an untouched 0.1.2 Cinematic (LookPresets.MoveToCinematic013, 2026-12-12): Cinematic012 must be exactly the
# float look rows whose Cinematic value changed since 0.1.2 (55a3dd2, the released source), each at 0.1.2's Cinematic value
# (a row in 0.1.2's CinematicRows at its Cine value, else 0.1.2's default); one missing would leave such a player on Custom.
$lp012 = git -C (Join-Path $PSScriptRoot "..") show "55a3dd2:RealLight/UI/LookPresets.cs" 2>$null
$set012 = git -C (Join-Path $PSScriptRoot "..") show "55a3dd2:RealLight/Settings.cs" 2>$null
if ($LASTEXITCODE -ne 0 -or -not $lp012 -or -not $set012) { Write-Host "skip  0.1.2's Cinematic: 0.1.2's source (55a3dd2) not in this clone" }
else {
    $lp012 = $lp012 -join "`n"
    $cine012 = @{}
    foreach ($m in [regex]::Matches($lp012, 'public const float (\w+) = (-?[\d.]+)f;')) { $cine012[$m.Groups[1].Value] = [double]$m.Groups[2].Value }
    $rows012 = @{}
    foreach ($m in [regex]::Matches($lp012, 'yield return Cinematic\(Settings\.(\w+),\s*([^)]*)\);')) {
        $v = $m.Groups[2].Value.Trim()
        $rows012[$m.Groups[1].Value] = if ($v -match '^Cine\.(\w+)$') { $cine012[$Matches[1]] } else { [double]($v -replace 'f$', '') }
    }
    $def012 = @{}
    foreach ($m in [regex]::Matches(($set012 -join "`n"), 'public const float (\w+) = ([-0-9.]+)f?;')) { $def012[$m.Groups[1].Value] = [double]$m.Groups[2].Value }
    $changed012 = @()
    foreach ($f in $defaults.GetFields()) {
        if ($f.FieldType -ne [float] -or -not ($lookRows -contains $f.Name) -or -not ($def012.ContainsKey($f.Name) -or $cineRows.ContainsKey($f.Name))) { continue }
        # A row of Cinematic's newer than that version (DayTone): there was none of it, Natural's value.
        $v012 = if ($rows012.ContainsKey($f.Name)) { $rows012[$f.Name] } elseif ($def012.ContainsKey($f.Name)) { $def012[$f.Name] } else { [double][single](Default $f.Name) }
        $now = if ($cineRows.ContainsKey($f.Name)) { $cineRows[$f.Name] } else { [double][single]$f.GetValue($null) }
        if ([math]::Abs($v012 - $now) -gt 1e-6) { $changed012 += ("{0}={1}" -f $f.Name, $v012) }
    }
    $c012Block = [regex]::Match($lpSource, '> Cinematic012\s*\{[\s\S]*?\n        \}').Value
    $c012Block += [regex]::Match($lpSource, '> Cinematic013\s*\{[\s\S]*?\n        \}').Value # Cinematic012 hands these on
    $c012Block += [regex]::Match($lpSource, '> Cinematic015\s*\{[\s\S]*?\n        \}').Value # and Cinematic013 these
    $listed012 = @([regex]::Matches($c012Block, 'Was\(Settings\.(\w+), (-?[0-9.]+)f\)') | ForEach-Object { "{0}={1}" -f $_.Groups[1].Value, [double]$_.Groups[2].Value } | Sort-Object)
    Check "0.1.2's Cinematic table = the look rows whose Cinematic value changed since 0.1.2, at 0.1.2's values" ($listed012 -join " ") ((@($changed012 | Sort-Object)) -join " ")

    # The choices (0.1.3, 2026-12-13: SMAA + Temporal the default): a look's int row whose default changed since 0.1.2 needs its
    # line in Choices012 (both looks take the default there), else an untouched 0.1.2 Natural or Cinematic reads Custom.
    $src012 = $set012 -join "`n"
    $sym012 = @{}
    foreach ($m in [regex]::Matches($src012, '(Aa\w+) = (\d+)')) { $sym012[$m.Groups[1].Value] = [int]$m.Groups[2].Value }
    $int012 = @{}
    foreach ($m in [regex]::Matches($src012, 'public const int (\w+) = (\w+);')) {
        $v = $m.Groups[2].Value
        if ($v -match '^\d+$') { $int012[$m.Groups[1].Value] = [int]$v } elseif ($sym012.ContainsKey($v)) { $int012[$m.Groups[1].Value] = $sym012[$v] }
    }
    $changedInt = @()
    foreach ($f in $defaults.GetFields()) {
        if ($f.FieldType -ne [int] -or -not ($lookRows -contains $f.Name) -or -not $int012.ContainsKey($f.Name)) { continue }
        if ([int]$f.GetValue($null) -ne $int012[$f.Name]) { $changedInt += ("{0}={1}" -f $f.Name, $int012[$f.Name]) }
    }
    $nowSym = @{}
    foreach ($m in [regex]::Matches([IO.File]::ReadAllText((Join-Path $root "Settings.cs")), '(Aa\w+) = (\d+)')) { $nowSym[$m.Groups[1].Value] = [int]$m.Groups[2].Value }
    $choiceBlock = [regex]::Match($lpSource, '> Choices012\s*\{[\s\S]*?\n        \}').Value
    $listedInt = @([regex]::Matches($choiceBlock, 'KeyValuePair<IntSetting, int>\(Settings\.(\w+), Settings\.(\w+)\)') | ForEach-Object { "{0}={1}" -f $_.Groups[1].Value, $nowSym[$_.Groups[2].Value] } | Sort-Object)
    Check "0.1.2's choices = the looks' int rows whose default changed since 0.1.2, at 0.1.2's values" ($listedInt -join " ") ((@($changedInt | Sort-Object)) -join " ")
}
# 0.1.4's move (LookPresets.MoveTo014, 2026-12-20): a look row's default or Cinematic value changed since 0.1.3 (c3f57b8) must be in
# Choices013, else an untouched 0.1.3 player is not moved and reads Custom.
$lp013 = git -C (Join-Path $PSScriptRoot "..") show "c3f57b8:RealLight/UI/LookPresets.cs" 2>$null
$set013 = git -C (Join-Path $PSScriptRoot "..") show "c3f57b8:RealLight/Settings.cs" 2>$null
if ($LASTEXITCODE -ne 0 -or -not $lp013 -or -not $set013) { Write-Host "skip  0.1.3's looks: 0.1.3's source (c3f57b8) not in this clone" }
else {
    function Consts([string]$source) {
        $h = @{}
        foreach ($m in [regex]::Matches($source, 'public const (?:float|int|bool) (\w+) = ([^;]+);')) { $h[$m.Groups[1].Value] = $m.Groups[2].Value.Trim() }
        return $h
    }
    $was013 = Consts ($set013 -join "`n")
    $is014 = Consts ([IO.File]::ReadAllText((Join-Path $root "Settings.cs")))
    $moved013 = @($lookRows | Where-Object { $was013.ContainsKey($_) -and $was013[$_] -ne $is014[$_] } | Sort-Object -Unique | ForEach-Object { "$_=$($was013[$_])" })
    $c013Block = [regex]::Match($lpSource, '> Choices013\s*\{[\s\S]*?\n        \}').Value
    $listed013 = @([regex]::Matches($c013Block, 'KeyValuePair<IntSetting, int>\(Settings\.(\w+), Settings\.(\w+)\)') | ForEach-Object { "{0}={1}" -f $_.Groups[1].Value, $_.Groups[2].Value } | Sort-Object)
    Check "0.1.3's choices = the look rows whose default changed since 0.1.3, at 0.1.3's values" ($listed013 -join " ") ($moved013 -join " ")
    # Cinematic013 = the look rows whose Cinematic value changed since 0.1.3 (both looks' rows; Natural's floats are 0.1.3's, checked above).
    $cine013 = @{}
    foreach ($m in [regex]::Matches(($lp013 -join "`n"), 'public const float (\w+) = (-?[\d.]+)f;')) { $cine013[$m.Groups[1].Value] = [double]$m.Groups[2].Value }
    $rows013 = @{}
    foreach ($m in [regex]::Matches(($lp013 -join "`n"), 'yield return Cinematic\(Settings\.(\w+),\s*Cine\.(\w+)\);')) { $rows013[$m.Groups[1].Value] = $cine013[$m.Groups[2].Value] }
    $movedCine = @()
    foreach ($f in $defaults.GetFields()) {
        if ($f.FieldType -ne [float] -or -not ($lookRows -contains $f.Name) -or -not ($was013.ContainsKey($f.Name) -or $cineRows.ContainsKey($f.Name))) { continue }
        $was = if ($rows013.ContainsKey($f.Name)) { $rows013[$f.Name] } elseif (-not $was013.ContainsKey($f.Name)) { [double][single](Default $f.Name) } else { [double]($was013[$f.Name] -replace 'f$', '') }
        $now = if ($cineRows.ContainsKey($f.Name)) { $cineRows[$f.Name] } else { [double][single]$f.GetValue($null) }
        if ([math]::Abs($was - $now) -gt 1e-6) { $movedCine += ("{0}={1}" -f $f.Name, $was) }
    }
    $c13Block = [regex]::Match($lpSource, '> Cinematic013\s*\{[\s\S]*?\n        \}').Value
    $c13Block += [regex]::Match($lpSource, '> Cinematic015\s*\{[\s\S]*?\n        \}').Value
    $listedCine = @([regex]::Matches($c13Block, 'Was\(Settings\.(\w+), (-?[0-9.]+)f\)') | ForEach-Object { "{0}={1}" -f $_.Groups[1].Value, [double]$_.Groups[2].Value } | Sort-Object)
    Check "0.1.3's Cinematic table = the look rows whose Cinematic value changed since 0.1.3, at 0.1.3's values ($($rows013.Count) own rows then)" ($listedCine -join " ") ((@($movedCine | Sort-Object)) -join " ")
}
Check "SettingsXml moves an untouched 0.1.2 Cinematic with the same flag as Natural's (NaturalOf013)" `
    ([regex]::IsMatch($sxSource, 'Remove\("NaturalOf013"\)[\s\S]*MoveToNatural013\(\)[\s\S]*MoveToCinematic013\(\)[\s\S]*NaturalOf013\.value = true')) $true

Check "SettingsXml gives an untouched Cinematic without a DayTone the day tone, after the older moves, never from a profile" `
    ([regex]::IsMatch($sxSource, 'MoveTo014\(\)[\s\S]*which == null && result\.Missing\.Contains\("DayTone"\)[\s\S]*MoveToDayTone\(\)')) $true

Check "a profile from before the day tone and the sunlit detail puts both at 0 (a visit to Cinematic does not stay in it), and holds 0 for the unsaved changes" `
    (($sxSource -match 'which == null \|\| !IsDayRow\(row\) \|\| row\.Float\.value == 0f \|\| !result\.Missing\.Remove\(row\.Name\)') -and
     ($sxSource -match 'IsDayRow\(row\) && !values\.ContainsKey\(row\.Name\)\)\s+kept\[row\] = 0f') -and
     ($sxSource -match 'row\.Float == Settings\.DayTone \|\| row\.Float == Settings\.SunlitDetail')) $true

Check "a settings file from before the sunlit detail is answered once, after the looks' moves and the pick, never for a profile" `
    ([regex]::IsMatch($sxSource, 'MoveToDayTone\(\)[\s\S]*Remove\("Profile"\)[\s\S]*startup && which == null && result\.Missing\.Remove\("SunlitDetail"\)[\s\S]*KeepsOldDaylight\(\)')) $true

Check "the rows on by default since 2026-12-09 are the looks' (so the move to the new Natural reaches them)" `
    ((@('MaterialScreenReflections', 'HeadlightShadows', 'CascadeTransition', 'ShadeByPixelFast') | ForEach-Object { if ($lookRows -contains $_) { 'look' } else { 'none' } }) -join ' ') "look look look look"

Write-Host ""
if ($failed -eq 0) { Write-Host "all passed" } else { Write-Host "$failed FAILED"; exit 1 }
