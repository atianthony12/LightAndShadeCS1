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
# LookPresets.Current() needs the game's settings files, so it is read from the source: every entry's
# Natural value is that row's own default (so a fresh install -- every row at its default -- matches
# Natural, the first look Current() tries), every look's value inside the row's slider, and Cinematic
# (2026-11-19) listed after Real and before Custom.
$looks = Get-Content (Join-Path $root "UI\LookPresets.cs") -Raw
$ranges = @{}
foreach ($b in $blocks) {
    $b = $b.Substring(0, $b.IndexOf('});'))
    if ($b -match 'Float = Settings\.(\w+),' -and $b -match 'Min = (-?[\d.]+)f, Max = (-?[\d.]+)f') {
        $n = ([regex]::Match($b, 'Float = Settings\.(\w+),')).Groups[1].Value
        $m = [regex]::Match($b, 'Min = (-?[\d.]+)f, Max = (-?[\d.]+)f')
        $ranges[$n] = @([double]$m.Groups[1].Value, [double]$m.Groups[2].Value, ($b -match 'Kind = RowKind\.Percent'))
    }
}
$cine = @{}
foreach ($m in [regex]::Matches($looks, 'public const float (\w+) = (-?[\d.]+)f;')) { $cine[$m.Groups[1].Value] = [double]$m.Groups[2].Value }
$bad = @(); $entries = 0
foreach ($m in [regex]::Matches($looks, '(Slider|Same|CinematicOnly)\(Settings\.(\w+),\s*Settings\.Defaults\.(\w+)([^)]*)\)')) {
    $row = $m.Groups[2].Value; $entries++
    if ($m.Groups[3].Value -ne $row) { $bad += "$row's Natural is $($m.Groups[3].Value)'s default" }
    $r = $ranges[$row]
    if ($r -eq $null) { $bad += "$row (no slider)"; continue }
    $values = @()
    foreach ($v in ($m.Groups[4].Value -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ -ne '' })) {
        if ($v -eq 'Keep') { continue }
        if ($v -match '^Cine\.(\w+)$') { $values += $cine[$Matches[1]] } else { $values += [double]($v -replace 'f$', '') }
    }
    foreach ($v in $values) {
        $shown = if ($r[2]) { $v * 100 } else { $v }
        if ($shown -lt $r[0] - 1e-4 -or $shown -gt $r[1] + 1e-4) { $bad += "$row $shown outside $($r[0])..$($r[1])" }
    }
}
Check "every look entry's Natural is its row's default, every value inside its slider ($entries entries)" ($bad -join "; ") ""
Check "a fresh install's look is Natural" ([int](Default 'Look')) ([int]$settings::LookNatural)
$choice = [regex]::Match($catalog, 'ChoiceValues = new\[\]\s*\{\s*Settings\.LookNatural[^}]*\}').Value -replace '\s+', ' '
Check "the Look row lists Natural, Cinematic (8) and Custom only (the others retired 2026-11-22)" ("" + ($choice -match "{ Settings.LookNatural, Settings.LookCinematic, Settings.LookCustom }") + " " + $settings::LookCinematic) "True 8"
# The violet night sky (2026-11-19): a row with no UI (no panel page, no options control: the sky's colour is no
# setting), 0 by default; since the author's verdict on Cinematic's night (Natural's night, no violet) no look carries it:
# every look puts its default back (Same).
$nightSkyBlock = @($blocks | Where-Object { $_.Substring(0, $_.IndexOf('});')) -match 'Float = Settings\.NightSky,' })
$nightSkyUi = if ($nightSkyBlock.Count -eq 1) { $nightSkyBlock[0].Substring(0, $nightSkyBlock[0].IndexOf('});')) -match 'Panel =' } else { $true }
Check "the night sky: one row with no panel page, default 0, every look at its default (Same; 24 look entries)" `
    ("" + $nightSkyBlock.Count + " " + $nightSkyUi + " " + [double][single](Default 'NightSky') + " " + ($looks -match 'Same\(Settings\.NightSky,') + " " + $entries) "1 False 0 True 24"
# Cinematic's night is Natural's (2026-11-19) but for the night light's colour (50%, the author's night reference picture, the same
# evening): every other night row the same in the Cinematic look as in Natural -- a look row at its default in both (Same, or
# Cinematic's value = the default), or no look's row at all.
$nightBad = @()
foreach ($n in 'DuskTone', 'NightSky', 'NightAir', 'NightLevel', 'CityGlow') {
    $em = [regex]::Match($looks, '(Slider|Same|CinematicOnly)\(Settings\.' + $n + ',\s*Settings\.Defaults\.' + $n + '([^)]*)\)')
    if (-not $em.Success) { continue }
    $vs = @($em.Groups[2].Value -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ -ne '' })
    $cineValue = if ($em.Groups[1].Value -eq 'Same') { [double][single](Default $n) } elseif ($vs.Count -gt 0) { $last = $vs[$vs.Count - 1]; if ($last -match '^Cine\.(\w+)$') { $cine[$Matches[1]] } elseif ($last -eq 'Keep') { [double]::NaN } else { [double]($last -replace 'f$', '') } } else { [double]::NaN }
    if ([double]::IsNaN($cineValue) -or [Math]::Abs($cineValue - [double][single](Default $n)) -gt 1e-6) { $nightBad += "$n Cinematic $cineValue vs Natural $([double][single](Default $n))" }
}
Check "the Cinematic look's night rows are Natural's (DuskTone, NightSky, NightAir, NightLevel, CityGlow)" ($nightBad -join "; ") ""
Check "the Cinematic look's night light colour is 50%, every other look's the default 0" (""+ ($looks -match 'CinematicOnly\(Settings\.NightColour,') + " " + $cine['NightColour'] + " " + [double][single](Default 'NightColour')) "True 0.5 0"
# Cinematic's blue hour (2026-11-19, Lighting/BlueHour.cs): a row with no UI, default 0, Cinematic's 1; its weight by the sun and the
# values it draws.
$blueBlock = @($blocks | Where-Object { $_.Substring(0, $_.IndexOf('});')) -match 'Float = Settings\.BlueHour,' })
$blueUi = if ($blueBlock.Count -eq 1) { $blueBlock[0].Substring(0, $blueBlock[0].IndexOf('});')) -match 'Panel =' } else { $true }
Check "the blue hour is Cinematic's alone: one row with no panel page, default 0, CinematicOnly at 1" `
    ("" + $blueBlock.Count + " " + $blueUi + " " + [double][single](Default 'BlueHour') + " " + ($looks -match 'CinematicOnly\(Settings\.BlueHour,') + " " + $cine['BlueHour']) "1 False 0 True 1"
$blue = $asm.GetType('RealLight.Lighting.BlueHour', $true)
Check "the blue hour's weight: whole at 5, 0 and -6 deg, half at -9, gone at -12 and under, 0 for NaN" ((@(5.0, 0.0, -6.0, -9.0, -12.0, -40.0, [double]::NaN) | ForEach-Object { $blue::Weight($_).ToString('0.###', [Globalization.CultureInfo]::InvariantCulture) }) -join ' ') "1 1 1 0.5 0 0 0"
Check "Cinematic drawn: night light colour 100% / 75% / 50% at weight 1 / 0.5 / 0; dusk tone 100% / 50% / 0; strength 0 = the rows'" `
    ((@($blue::NightColour(0.5, 1, 1), $blue::NightColour(0.5, 1, 0.5), $blue::NightColour(0.5, 1, 0), $blue::DuskTone(0, 1, 1), $blue::DuskTone(0, 1, 0.5), $blue::DuskTone(0, 1, 0), $blue::NightColour(0.3, 0, 1), $blue::DuskTone(0.4, 0, 1)) | ForEach-Object { ([double]$_).ToString('0.###', [Globalization.CultureInfo]::InvariantCulture) }) -join ' ') "1 0.75 0.5 1 0.5 0 0.3 0.4"
# Cinematic's sky (2026-11-20, Lighting/SkyStyle.cs): the look's alone, a row with no UI, 0 by default, Cinematic's 1; its weights' ends.
$skyStyleBlock = @($blocks | Where-Object { $_.Substring(0, $_.IndexOf('});')) -match 'Float = Settings\.SkyStyle,' })
$skyStyleUi = if ($skyStyleBlock.Count -eq 1) { $skyStyleBlock[0].Substring(0, $skyStyleBlock[0].IndexOf('});')) -match 'Panel =' } else { $true }
Check "Cinematic's sky is Cinematic's alone: one row with no panel page, default 0, CinematicOnly at 1" `
    ("" + $skyStyleBlock.Count + " " + $skyStyleUi + " " + [double][single](Default 'SkyStyle') + " " + ($looks -match 'CinematicOnly\(Settings\.SkyStyle,') + " " + $cine['SkyStyle']) "1 False 0 True 1"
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
# Cinematic's light shafts (2026-11-20, SunGlare.cs): a row with no UI, 0 by default, Cinematic's HELD at 0 (phase 3 part B stopped).
$shaftBlock = @($blocks | Where-Object { $_.Substring(0, $_.IndexOf('});')) -match 'Float = Settings\.SunShafts,' })
$shaftUi = if ($shaftBlock.Count -eq 1) { $shaftBlock[0].Substring(0, $shaftBlock[0].IndexOf('});')) -match 'Panel =' } else { $true }
Check "Cinematic's light shafts: one row with no panel page, default 0, CinematicOnly held at 0 (not shipped: the overseer decides)" `
    ("" + $shaftBlock.Count + " " + $shaftUi + " " + [double][single](Default 'SunShafts') + " " + ($looks -match 'CinematicOnly\(Settings\.SunShafts,') + " " + $cine['SunShafts']) "1 False 0 True 0"
# Cinematic's way with lights (2026-11-19): the look's alone, a row with no UI as NightSky, 0 by default, Cinematic's 1.
$styleBlock = @($blocks | Where-Object { $_.Substring(0, $_.IndexOf('});')) -match 'Float = Settings\.LightStyle,' })
$styleUi = if ($styleBlock.Count -eq 1) { $styleBlock[0].Substring(0, $styleBlock[0].IndexOf('});')) -match 'Panel =' } else { $true }
Check "Cinematic's way with lights is Cinematic's alone: one row with no panel page, default 0, CinematicOnly at 1" `
    ("" + $styleBlock.Count + " " + $styleUi + " " + [double][single](Default 'LightStyle') + " " + ($looks -match 'CinematicOnly\(Settings\.LightStyle,') + " " + $cine['LightStyle']) "1 False 0 True 1"

# A hidden look row the file did not hold takes the stored look's value at a load (LookPresets.HiddenFromLook, called
# by SettingsXml.Apply through FillHiddenFromLook; 2026-11-19: the author's file said Look 8 before NightSky existed).
# The pure part, on the entries as LookPresets holds them: NightSky (hidden; every look its default since Cinematic's night
# went back to Natural's) and ClearSun (a shown row; its Natural default, Cinematic's Cine value), in look order Natural,
# Cinematic (Vivid, Soft, Cinematic and Real retired 2026-11-22).
$lookType = $asm.GetType('RealLight.UI.LookPresets', $true)
$nsNat = [single](Default 'NightSky'); $nsCine = $nsNat
$csNat = [single](Default 'ClearSun'); $csCine = [single]$cine['ClearSun']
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
Check "the retired looks 1-4, 6, 7 read as retired; Natural, Custom and Cinematic do not" `
    ((@(0, 1, 2, 3, 4, 5, 6, 7, 8) | ForEach-Object { if ($lookType::IsRetired($_)) { 'r' } else { '-' } }) -join '') "-rrrr-rr-"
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

Write-Host ""
if ($failed -eq 0) { Write-Host "all passed" } else { Write-Host "$failed FAILED"; exit 1 }
