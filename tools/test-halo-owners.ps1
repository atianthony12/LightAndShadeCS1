# Light and Shade's halos beside Volumetric Weather's (RealLight\Lighting\HaloLight.cs, 2026-12-27): both mods' real DLLs on the
# game's own classes in Unity 5.6, in a small project of its own in %TEMP%. Whichever mod runs first in the frame, whichever is
# switched on, off or taken away in whatever order: Volumetric Weather's halos while its are on, ours when they are not, the
# game's when neither; the game's two materials come back with the game's shader. ~30 s a DLL.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-halo-owners.ps1 [-Weather <VolumetricClouds.dll>]
#
# Default: the Workshop's subscribed Volumetric Weather. Build the mod first (the DLL of bin\Debug is tested).
param(
    [string]$Weather = "C:\Program Files (x86)\Steam\steamapps\workshop\content\255710\3805863507\VolumetricClouds.dll",
    [string]$Game = "C:\Program Files (x86)\Steam\steamapps\common\Cities_Skylines\Cities_Data\Managed",
    [string]$Unity = "C:\Program Files\Unity\Editor\Unity.exe"
)
. (Join-Path $PSScriptRoot "unity-api.ps1")
if (-not (Test-Path $Weather)) { Write-Host "SKIPPED: no Volumetric Weather at $Weather"; exit 0 }
$root = Split-Path $PSScriptRoot
$dll = Join-Path $root "RealLight\bin\Debug\LightAndShade.dll"
if (-not (Test-Path $dll)) { Write-Host "FAIL  build the mod first ($dll)"; exit 1 }
$project = Join-Path $env:TEMP ("reallight-owners-" + (Get-FileHash $Weather -Algorithm SHA256).Hash.Substring(0, 8))
New-Item -ItemType Directory -Force (Join-Path $project "Assets\Editor"), (Join-Path $project "ProjectSettings") | Out-Null
Copy-Item (Join-Path $root "UnityProject\ProjectSettings\*") (Join-Path $project "ProjectSettings") -Force
Copy-Item (Join-Path $PSScriptRoot "halo\HaloOwnersTest.cs") (Join-Path $project "Assets\Editor") -Force
# The game's halo shader's stand-in: its name and queue are all the two mods look at.
[IO.File]::WriteAllText((Join-Path $project "Assets\GameHalo.shader"), @'
Shader "Custom/Lights/GroupVolume" {
	SubShader { Tags { "Queue" = "Transparent-10" } Pass { Blend One One ZWrite Off
		CGPROGRAM
		#pragma vertex vert
		#pragma fragment frag
		#pragma multi_compile __ MULTI_INSTANCE
		float4 vert(float4 v : POSITION) : SV_POSITION { return v; }
		float4 frag() : SV_Target { return 0; }
		ENDCG
	} }
}
'@)
$out = Join-Path $project "owners-output.txt"
$log = Join-Path $project "owners.log"
Remove-Item $out, (Join-Path $project "ls.log"), (Join-Path $project "vw.log") -Force -ErrorAction SilentlyContinue
$env:HALO_GAME = $Game; $env:HALO_LS = $dll; $env:HALO_VW = $Weather
$proc = Start-Process -FilePath $Unity -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
    $UnityBatch, "-quit", "-projectPath", "`"$project`"", "-executeMethod", "HaloOwnersTest.Run", "-logFile", "`"$log`"")
Test-UnityApi $log
if (-not (Test-Path $out)) { Write-Host "FAIL  Unity wrote no output (exit $($proc.ExitCode)); see $log"; exit 1 }
$got = Get-Content $out
$got | ForEach-Object { Write-Host "      $_" }
$end = @($got -match '^checks (\d+) wrong 0$')
if (@($got -like "EXCEPTION*").Count -gt 0 -or $end.Count -ne 1 -or @($got -like "case ok*").Count -ne 6) { Write-Host "FAILED ($Weather)"; exit 1 }
Write-Host "ALL PASS ($UnityApi)"
