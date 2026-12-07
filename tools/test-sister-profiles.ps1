# Offline checks of SisterProfiles' pure parts (0.1.1, the lean Volumetric Weather profile), run against the BUILT DLL:
#
#   dotnet build RealLight/RealLight.csproj -p:Deploy=false
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-sister-profiles.ps1
#
# - Is010: 0.1.0's VW profile is recognised byte for byte. Its file is tools\sister-profiles\vw-profile-0.1.0.xml (0.1.0's
#   embedded resource, kept as a fixture when it left the DLL), with CRLF as the release checkout wrote it; one byte
#   changed, or LF line ends, is NOT 0.1.0's (a player's save).
# - WeatherBrightness: the values are the author's Default (0.1.0's file) row for row; every name is a brightness row.
# - SetRows: on a VW profile text every one of the rows is set, and nothing else in the file changes.
#
# Not covered, because it needs the game: the calls into Volumetric Weather's Profiles (Select, Add, the migration's
# order). The log says what it did: "profiles: Volumetric Weather ...".

param(
    [string]$Dll = (Join-Path $PSScriptRoot "..\RealLight\bin\Debug\LightAndShade.dll"),
    [string]$Fixture = (Join-Path $PSScriptRoot "sister-profiles\vw-profile-0.1.0.xml")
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
$is010 = $type.GetMethod("Is010", $np)
$setRows = $type.GetMethod("SetRows", $np)
$rows = $type.GetField("WeatherBrightness", $np).GetValue($null)
Check "Light and Shade's VW profile is no longer embedded" ($asm.GetManifestResourceNames() -contains "RealLight.Resources.VolumetricClouds-RealLight.xml") $false

# 0.1.0's file, as the release checkout (CRLF) embedded it.
$utf8 = New-Object Text.UTF8Encoding($false)
$tmp = Join-Path $env:TEMP ("sister-profiles-" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory $tmp | Out-Null
try {
    # The fixture in LF (whatever the checkout wrote), then CRLF as 0.1.0's release checkout embedded it.
    $lf = $utf8.GetString([IO.File]::ReadAllBytes((Resolve-Path $Fixture))) -replace "`r`n", "`n"
    $crlf = $lf -replace "`n", "`r`n"
    $f010 = Join-Path $tmp "010.xml"; [IO.File]::WriteAllText($f010, $crlf, $utf8)
    $fLf = Join-Path $tmp "lf.xml"; [IO.File]::WriteAllText($fLf, $lf, $utf8)
    $fOne = Join-Path $tmp "one.xml"; [IO.File]::WriteAllText($fOne, ($crlf -replace "<CloudLight>200</CloudLight>", "<CloudLight>201</CloudLight>"), $utf8)
    Check "0.1.0's file rebuilt from the fixture is 22526 bytes" (Get-Item $f010).Length 22526
    Check "Is010: 0.1.0's file" $is010.Invoke($null, [object[]]@([string]$f010)) $true
    Check "Is010: the same with LF line ends (a save)" $is010.Invoke($null, [object[]]@([string]$fLf)) $false
    Check "Is010: one value changed (a save)" $is010.Invoke($null, [object[]]@([string]$fOne)) $false

    # The values are 0.1.0's (the author's Default), and only brightness rows.
    $n = $rows.GetLength(0)
    Check "brightness rows" $n 23
    $notFrom010 = @(); $notBrightness = @()
    for ($i = 0; $i -lt $n; $i++) {
        $name = $rows[$i, 0]; $value = $rows[$i, 1]
        if ($crlf.IndexOf("<$name>$value</$name>") -lt 0) { $notFrom010 += $name }
        if ($name -notmatch '^(CloudLight|LightInsideClouds|SunsetLight$|NightGlow$|RainCurtainLight|FogBrightness)') { $notBrightness += $name }
    }
    Check "every value = the author's Default (0.1.0's file)" ($notFrom010 -join ",") ""
    Check "every row is a brightness row" ($notBrightness -join ",") ""
    Check "CloudLightGap (brightness difference, not a level) left out" (@(0..($n - 1) | Where-Object { $rows[$_, 0] -eq "CloudLightGap" }).Count) 0

    # SetRows on a text where every brightness row is something else: all set, nothing else touched.
    $other = $crlf
    for ($i = 0; $i -lt $n; $i++) { $name = $rows[$i, 0]; $other = $other -replace "<$name>[^<]*</$name>", "<$name>7</$name>" }
    $missing = [System.Collections.Generic.List[string]]::new()
    $args3 = [object[]]@([string]$other, $missing.psobject.BaseObject, 0)
    $out = $setRows.Invoke($null, $args3)
    Check "SetRows: rows set" $args3[2] 23
    Check "SetRows: rows missing" $missing.Count 0
    Check "SetRows: the text = 0.1.0's again (only those rows changed)" ($out -ceq $crlf) $true

    # A text without one row: reported, the rest set.
    $missing2 = [System.Collections.Generic.List[string]]::new()
    $args4 = [object[]]@([string]($crlf -replace "\s*<NightGlow>[^<]*</NightGlow>", ""), $missing2.psobject.BaseObject, 0)
    [void]$setRows.Invoke($null, $args4)
    Check "SetRows: a row the version lacks is reported" ($missing2 -join ",") "NightGlow"
    Check "SetRows: the others still set" $args4[2] 22
}
finally { Remove-Item -Recurse -Force $tmp }

if ($failed -eq 0) { Write-Host "`nall passed" } else { Write-Host "`n$failed FAILED"; exit 1 }
