# Offline checks of SisterProfiles' pure parts (the lean Volumetric Weather profile: 0.1.1's, back in 0.1.2 with the
# Default's look rows), run against the BUILT DLL:
#
#   dotnet build RealLight/RealLight.csproj -p:Deploy=false
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-sister-profiles.ps1
#
# - The fixture tools\sister-profiles\vw-light-and-shade-2026-12-09.xml is the author's own "Light and Shade" profile as
#   their Volumetric Weather saved it (2026-12-09 22:51). (vw-profile-0.1.0.xml, their old Default, is kept beside it.)
#   vw-light-and-shade-2026-12-10.xml (CloudLightOvercast 200, LightInsideClouds 100, CloudLight 300) is the one for
#   Volumetric Weather 1.7's split of the cloud light: WeatherSplit over WeatherLook = it, every row, plus VW's mark
#   CloudsForLightAndShade. MarkSplit puts both in or neither, and leaves a player's own brightness alone; a VW without
#   the mark (1.6.1) is told apart (-Weather / -WeatherOld: two real DLLs of it, checked where given). VW 1.7's own
#   defaults under this mod's sky hold the same rows, and its question to this mod (WeatherLink) is asked here too.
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
    [string]$Fixture = (Join-Path $PSScriptRoot "sister-profiles\vw-light-and-shade-2026-12-09.xml"),
    [string]$Weather = "",
    [string]$WeatherOld = ""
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
    $args3 = [object[]]@([string]$other, $rows.psobject.BaseObject, $missing.psobject.BaseObject, 0)
    $out = $setRows.Invoke($null, $args3)
    Check "SetRows: rows set" $args3[3] 43
    Check "SetRows: rows missing" $missing.Count 0
    Check "SetRows: the text = their profile again (only those rows changed)" ($out -ceq $crlf) $true

    # A text without one row: reported, the rest set.
    $missing2 = [System.Collections.Generic.List[string]]::new()
    $args4 = [object[]]@([string]($crlf -replace "\s*<NightGlow>[^<]*</NightGlow>", ""), $rows.psobject.BaseObject, $missing2.psobject.BaseObject, 0)
    [void]$setRows.Invoke($null, $args4)
    Check "SetRows: a row the version lacks is reported" ($missing2 -join ",") "NightGlow"
    Check "SetRows: the others still set" $args4[3] 42

    # ---- Volumetric Weather 1.7's split of the cloud light (2026-12-15) ----------------------------------------------
    $split = $type.GetField("WeatherSplit", $np).GetValue($null)
    $markSplit = $type.GetMethod("MarkSplit", $np)
    $mark = "CloudsForLightAndShade"
    function Mark([string]$text) { $a = [object[]]@($text, $null); $r = $markSplit.Invoke($null, $a); return @($r, $a[1]) }
    $names = (0..($split.GetLength(0) - 1) | ForEach-Object { $split[$_, 0] + "=" + $split[$_, 1] }) -join ","
    Check "the split's rows" $names "CloudLight=300,CloudLightOvercast=200,LightInsideClouds=100,$mark=true"

    # A profile saved by VW 1.6.1 (no mark), LF and CRLF: the result = the tuned profile (12-10) + the mark, nothing else.
    $tuned = $utf8.GetString([IO.File]::ReadAllBytes((Resolve-Path (Join-Path $PSScriptRoot "sister-profiles\vw-light-and-shade-2026-12-10.xml")))) -replace "`r`n", "`n"
    # ... + what VW 1.7 moved in its own defaults (WeatherMoved): the soft horizon, the distant clouds.
    $moved = $type.GetField("WeatherMoved", $np).GetValue($null)
    $movedNames = (0..($moved.GetLength(0) - 1) | ForEach-Object { $moved[$_, 0] + "=" + $moved[$_, 1] + ">" + $moved[$_, 2] }) -join ","
    Check "the moved rows" $movedNames "CurvedCloudsOvercast=150>0,CurvedCloudsSunsetOvercast=150>0,CurvedCloudsNightOvercast=150>0,DynamicDistantClouds=false>true"
    $want = $tuned.Insert($tuned.LastIndexOf("</"), "  <$mark>true</$mark>`n")
    for ($i = 0; $i -lt $moved.GetLength(0); $i++) { $want = $want -replace "<$($moved[$i, 0])>[^<]*<", "<$($moved[$i, 0])>$($moved[$i, 2])<" }
    function Values([string]$text) { return (([regex]::Matches($text, '<([A-Za-z0-9_]+)>([^<]*)</\1>') | ForEach-Object { $_.Groups[1].Value + "=" + $_.Groups[2].Value }) -join "`n") }
    $got = Mark $lf
    Check "0.1.2's profile -> the tuned one (12-10) + the mark, every row" ((Values $got[0]) -ceq (Values $want)) $true
    Check "its line ends stay LF" ($got[0].Contains("`r")) $false
    $gotCr = Mark $crlf
    Check "a CRLF file stays CRLF, the same rows" ((($gotCr[0] -replace "`r`n", "`n") -ceq $got[0]) -and -not ($gotCr[0] -replace "`r`n", "").Contains("`n")) $true
    Check "it reads as XML" ([xml]$got[0]).DocumentElement.Name "VolumetricClouds"

    # Saved by VW 1.7 (the mark there, false): set in place, not twice.
    $of17 = $lf.Insert($lf.LastIndexOf("</"), "  <$mark>false</$mark>`n")
    $got17 = Mark $of17
    Check "a 1.7 file: the mark set in place, once" ([regex]::Matches($got17[0], "<$mark>true</$mark>").Count.ToString() + [regex]::Matches($got17[0], "<$mark>").Count) "11"

    # One of the moved rows the player's own: none of them moves, the cloud light still does.
    for ($i = 0; $i -lt $moved.GetLength(0); $i++) {
        $n = $moved[$i, 0]; $ownText = if ($moved[$i, 1] -eq "false") { "true" } else { "75" }
        $src = $lf -replace "<$n>[^<]*</$n>", "<$n>$ownText</$n>"
        $gotOwn = Mark $src
        $wantOwn = $src
        foreach ($k in 0..2) { $wantOwn = $wantOwn -replace "<$($split[$k, 0])>[^<]*<", "<$($split[$k, 0])>$($split[$k, 1])<" }
        $wantOwn = $wantOwn.Insert($wantOwn.LastIndexOf("</"), "  <$mark>true</$mark>`n")
        Check "the player's own ${n}: the moved rows stay, the cloud light goes in" ($gotOwn[0] -ceq $wantOwn) $true
    }

    # Left alone: done already; the player's own brightness in any of the three rows.
    $again = Mark $got[0]
    Check "twice: nothing the second time" ($null -eq $again[0]) $true
    foreach ($r in "CloudLight", "CloudLightOvercast", "LightInsideClouds") {
        $own = Mark ($lf -replace "<$r>[^<]*</$r>", "<$r>111</$r>")
        Check "the player's own ${r}: left alone, said" (($null -eq $own[0]).ToString() + " " + $own[1]) "True its $r is the player's own"
    }

    # Volumetric Weather 1.7's own defaults have this look (-Weather: the new DLL; -WeatherOld: 1.6.1's, which gets the profile).
    $own = $type.GetMethod("HasOwnDefaults", $np)
    foreach ($pair in @(@($Weather, $true), @($WeatherOld, $false))) {
        if ($pair[0] -and (Test-Path $pair[0])) {
            $vw = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Resolve-Path $pair[0])))
            Check ("Volumetric Weather " + $vw.GetName().Version + " has this look in its own defaults") ($own.Invoke($null, @($vw))) $pair[1]
            if (-not $pair[1]) { continue }

            # The same rows on both sides: WeatherLook with WeatherSplit over it.
            $want = @{}
            foreach ($t in $rows, $split) { for ($k = 0; $k -lt $t.GetLength(0); $k++) { $want[$t[$k, 0]] = $t[$k, 1] } }
            $theirs = $vw.GetType("VolumetricClouds.LightAndShadeDefaults", $true)
            $flat = $theirs.GetField("Rows", $np).GetValue($null); $has = @{}
            for ($k = 0; $k + 1 -lt $flat.Length; $k += 2) { $has[$flat[$k]] = $flat[$k + 1] }
            $off = @(@($want.Keys) + @($has.Keys) | Sort-Object -Unique | Where-Object { $want[$_] -cne $has[$_] })
            Check "its values = this mod's, every one of $($want.Count)" ($off -join ",") ""

            # WeatherMoved puts in what are its defaults now.
            $defaults = $vw.GetType("VolumetricClouds.Settings+Defaults", $true)
            $offMoved = @()
            for ($k = 0; $k -lt $moved.GetLength(0); $k++) {
                $name = $moved[$k, 0]
                if ("$($defaults.GetField($name).GetRawConstantValue())" -ne $moved[$k, 2]) { $offMoved += $name }
            }
            Check "the moved rows = its new defaults" ($offMoved -join ",") ""

            # What it asks this mod (WeatherLink.SkyDrawn), by the names it looks for.
            $says = $theirs.GetMethod("Says", $np); $settings = $asm.GetType("RealLight.Settings", $true)
            $toggle = $asm.GetType("RealLight.BoolSetting", $true)
            function Ask { $a = [object[]]@($asm, $null); return $says.Invoke($null, $a) }
            Check "asked before the settings are read: no sky" (Ask) $false
            foreach ($case in @(@($true, $true, $false, $true), @($true, $false, $false, $false), @($false, $true, $false, $false), @($true, $true, $true, $false))) {
                $n = 0
                foreach ($name in "LightEnabled", "TakeSky", "CubemapSky") {
                    $settings.GetProperty($name).GetSetMethod($true).Invoke($null, @([Activator]::CreateInstance($toggle, [object[]]@($name, $case[$n])))) | Out-Null
                    $n++
                }
                Check "the light $($case[0]), the sky $($case[1]), a cubemap sky $($case[2]): its sky drawn" (Ask) $case[3]
            }
        }
    }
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
