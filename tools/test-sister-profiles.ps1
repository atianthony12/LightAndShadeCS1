# Offline checks of SisterProfiles' pure parts (the lean Volumetric Weather profile: 0.1.1's, back in 0.1.2 with the
# Default's look rows), run against the BUILT DLL:
#
#   dotnet build RealLight/RealLight.csproj -p:Deploy=false
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-sister-profiles.ps1
#
# - The fixture tools\sister-profiles\vw-light-and-shade-2026-12-09.xml is the author's own "Light and Shade" profile as
#   their Volumetric Weather saved it (2026-12-09 22:51). (vw-profile-0.1.0.xml, their old Default, is kept beside it.)
#   vw-light-and-shade-2026-12-10.xml (CloudLightOvercast 200, LightInsideClouds 100, CloudLight 300) is the one for
#   Volumetric Weather's split of the cloud light: HELD until VW ships it (the author, 2026-12-12); then point -Fixture at it.
# - WeatherLook: the values are that profile's row for row, AND every row of it that is not at the default its comment
#   states is in WeatherLook: so the profile made from "(new defaults)" + WeatherLook = theirs, every row. Every name is a
#   look row (brightness, opacity, tint, halos...), none a switch, amount, density, size or count (where the cost is).
# - WeatherProfileOf012 is the once-only flag (every VW profile made again); 0.1.1's WeatherProfileLean is retired;
#   0.1.0's byte check (Is010) and the embedded whole Default are gone.
# - SetRows: on a VW profile text every one of the rows is set, and nothing else in the file changes.
#
# Not covered, because it needs the game: the calls into Volumetric Weather's Profiles (Select, Add, the 0.1.2 update's
# order). The log says what it did: "profiles: Volumetric Weather ...".

param(
    [string]$Dll = (Join-Path $PSScriptRoot "..\RealLight\bin\Debug\LightAndShade.dll"),
    [string]$Fixture = (Join-Path $PSScriptRoot "sister-profiles\vw-light-and-shade-2026-12-09.xml")
)

$ErrorActionPreference = "Stop"
$managed = "C:\Program Files (x86)\Steam\steamapps\common\Cities_Skylines\Cities_Data\Managed"
$root = Join-Path $PSScriptRoot ".."

Add-Type -TypeDefinition @"
using System;
using System.IO;
using System.Reflection;
public static class SisterResolver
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
"@
[SisterResolver]::Dirs = @($managed, (Split-Path -Parent $Dll))
[SisterResolver]::Install()

$failed = 0
function Check($what, $got, $expected) {
    if ("$got" -eq "$expected") { Write-Host "ok    $what  ->  $got" }
    else { Write-Host "FAIL  $what  ->  $got  expected $expected"; $script:failed++ }
}

$asm = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Resolve-Path $Dll)))
$type = $asm.GetType("RealLight.SisterProfiles", $true)
$np = [Reflection.BindingFlags]"NonPublic,Static"
$setRows = $type.GetMethod("SetRows", $np)
$rows = $type.GetField("WeatherLook", $np).GetValue($null)
Check "Light and Shade's VW profile is no longer embedded" ($asm.GetManifestResourceNames() -contains "RealLight.Resources.VolumetricClouds-RealLight.xml") $false

# 0.1.0's file, as the release checkout (CRLF) embedded it.
$utf8 = New-Object Text.UTF8Encoding($false)
$tmp = Join-Path $env:TEMP ("sister-profiles-" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory $tmp | Out-Null
try {
    # The fixture in LF (whatever the checkout wrote), then CRLF as 0.1.0's release checkout embedded it.
    $lf = $utf8.GetString([IO.File]::ReadAllBytes((Resolve-Path $Fixture))) -replace "`r`n", "`n"
    $crlf = $lf -replace "`n", "`r`n"

    # The values are the author's Light and Shade profile's, and only look rows.
    $n = $rows.GetLength(0)
    Check "look rows" $n 43
    $notFrom010 = @(); $notBrightness = @(); $costly = @()
    for ($i = 0; $i -lt $n; $i++) {
        $name = $rows[$i, 0]; $value = $rows[$i, 1]
        if ($crlf.IndexOf("<$name>$value</$name>") -lt 0) { $notFrom010 += $name }
        if ($name -notmatch '^(CloudLight|LightInsideClouds|SunsetLight$|NightGlow$|RainCurtainLight|FogBrightness|Cloud(Day|Sunset|Night)Opacity|CloudLightGap$|CloudShadowFullness$|RainCurtains$|RainStreakOpacity$|LightningBrightness$|FogTint|Halo(Radius|FlareFar|FlareVehicles)$)') { $notBrightness += $name }
        if ($name -match '(Enabled|^Dynamic|Amount|Density|Thickness|Size|Altitude|^RainStreaks$|^Sky|^Distant|Speed|Height)') { $costly += $name }
    }
    Check "every value = the author's Light and Shade profile (12-09)" ($notFrom010 -join ",") ""
    # The other way: every row of their profile off its stated default is one we set (the rest = "(new defaults)").
    $ours = @{}; for ($i = 0; $i -lt $n; $i++) { $ours[$rows[$i, 0]] = $true }
    $unset = @()
    foreach ($m in [regex]::Matches($crlf, '<!--((?:(?!-->).)*?)-->\s*<([A-Za-z0-9_]+)>([^<]*)</\2>', 'Singleline')) {
        $d = [regex]::Match($m.Groups[1].Value, 'default (-?[0-9.]+|true|false|#[0-9A-Fa-f]{6})')
        if (-not $d.Success) { $unset += "$($m.Groups[2].Value) (no default stated)"; continue }
        $dv = $d.Groups[1].Value.TrimEnd('.'); $v = $m.Groups[3].Value
        $same = if ($dv -match '^(true|false|#.*)$') { $dv -eq $v } else { [math]::Abs([double]::Parse($dv, [Globalization.CultureInfo]::InvariantCulture) - [double]::Parse($v, [Globalization.CultureInfo]::InvariantCulture)) -lt 1e-6 }
        if (-not $same -and -not $ours.ContainsKey($m.Groups[2].Value)) { $unset += "$($m.Groups[2].Value)=$v" }
    }
    Check "every row of their profile off its default is set by WeatherLook (the made profile = theirs)" ($unset -join ",") ""
    Check "every row is a look row" ($notBrightness -join ",") ""
    Check "no switch, amount, density, size or count (the cost)" ($costly -join ",") ""
    Check "0.1.1's 23 rows still first" ((0..22 | ForEach-Object { $rows[$_, 0] }) -join ",") "CloudLight,CloudLightSunset,CloudLightNight,CloudLightOvercast,CloudLightSunsetOvercast,CloudLightNightOvercast,LightInsideClouds,LightInsideCloudsSunset,LightInsideCloudsNight,LightInsideCloudsOvercast,LightInsideCloudsSunsetOvercast,LightInsideCloudsNightOvercast,SunsetLight,NightGlow,RainCurtainLight,RainCurtainLightSunset,RainCurtainLightNight,FogBrightness,FogBrightnessSunset,FogBrightnessNight,FogBrightnessOvercast,FogBrightnessSunsetOvercast,FogBrightnessNightOvercast"

    # SetRows on a text where every brightness row is something else: all set, nothing else touched.
    $other = $crlf
    for ($i = 0; $i -lt $n; $i++) { $name = $rows[$i, 0]; $other = $other -replace "<$name>[^<]*</$name>", "<$name>7</$name>" }
    $missing = [System.Collections.Generic.List[string]]::new()
    $args3 = [object[]]@([string]$other, $missing.psobject.BaseObject, 0)
    $out = $setRows.Invoke($null, $args3)
    Check "SetRows: rows set" $args3[2] 43
    Check "SetRows: rows missing" $missing.Count 0
    Check "SetRows: the text = their profile again (only those rows changed)" ($out -ceq $crlf) $true

    # A text without one row: reported, the rest set.
    $missing2 = [System.Collections.Generic.List[string]]::new()
    $args4 = [object[]]@([string]($crlf -replace "\s*<NightGlow>[^<]*</NightGlow>", ""), $missing2.psobject.BaseObject, 0)
    [void]$setRows.Invoke($null, $args4)
    Check "SetRows: a row the version lacks is reported" ($missing2 -join ",") "NightGlow"
    Check "SetRows: the others still set" $args4[2] 42
}
finally { Remove-Item -Recurse -Force $tmp }

$settings = $asm.GetType("RealLight.Settings", $true)
Check "WeatherProfileOf012 is a setting (the once-only remake of every player's VW profile)" ($null -ne $settings.GetProperty("WeatherProfileOf012")) $true
Check "WeatherProfileLean is no setting" ($null -eq $settings.GetProperty("WeatherProfileLean")) $true
$retired = $asm.GetType("RealLight.SettingsXml", $true).GetField("Retired", $np).GetValue($null)
Check "WeatherProfileLean is read as retired (0.1.1 files hold it)" ($retired -contains "WeatherProfileLean") $true
Check "Is010 is gone (every VW profile is made again, 0.1.0's too)" ($null -eq $type.GetMethod("Is010", $np)) $true
Check "the Real Glass profile is still embedded" ($asm.GetManifestResourceNames() -contains "RealLight.Resources.RealGlass-RealLight.xml") $true

if ($failed -eq 0) { Write-Host "`nall passed" } else { Write-Host "`n$failed FAILED"; exit 1 }
