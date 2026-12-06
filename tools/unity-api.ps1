# Which graphics API the Unity 5.6 editor draws Light and Shade's tests on (2026-12-04, for the release's OpenGL Core runs).
# Dot-sourced by every test that starts the editor (the shader tests, the probes, bench.ps1, lamp-bench.ps1):
#
#   . (Join-Path $PSScriptRoot "unity-api.ps1")
#   Start-Process ... -ArgumentList @($UnityBatch, "-quit", ...)     # in place of "-batchmode"
#   Test-UnityApi $logFile                                              # after the editor exits
#
# Default: Direct3D 11 (the editor's own; what the game draws on Windows). With the environment variable
# REALLIGHT_UNITY_API=GLCore the editor is started with -force-glcore, so every shader is compiled and DRAWN by
# OpenGL Core, the API the game uses on Linux (and the Mac's OpenGL path): the same GPU = CPU checks, on GL.
#
#   $env:REALLIGHT_UNITY_API = "GLCore"; powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-tone-shader.ps1
#
# -force-glcore can be ignored silently (the editor then draws on Direct3D 11 and every check would pass twice on
# the same API), so Test-UnityApi reads the device Unity says it created from the -logFile, and fails the test
# (exit 1) unless it is the one asked for. RealFlag's release gate does the same with its preview.

$UnityApi = if ("$env:REALLIGHT_UNITY_API" -match '^(?i:gl|glcore|opengl|opengl ?core)$') { "GLCore" } else { "D3D11" }
# One element holding two arguments: Start-Process joins ArgumentList with spaces, unquoted.
$UnityBatch = if ($UnityApi -eq "GLCore") { "-batchmode -force-glcore" } else { "-batchmode" }
# The same for a run with a window (no -batchmode: a play-mode probe).
$UnityForce = if ($UnityApi -eq "GLCore") { "-force-glcore" } else { "-force-d3d11" }

# The device the editor created, from its log: "Direct3D:" right after "GfxDevice: creating device" (D3D11), or
# "OPENGL LOG: Creating OpenGL 4.5 graphics device" (GL Core; its lines after "GfxDevice" are Renderer/Vendor/Version).
function Get-UnityDevice([string]$log) {
    if (-not (Test-Path $log)) { return "" }
    $text = @(Get-Content $log -TotalCount 400)
    for ($i = 0; $i -lt $text.Count; $i++) {
        if ($text[$i] -match '^OPENGL LOG: Creating OpenGL') { return "OpenGL" }
        if ($text[$i] -match '^GfxDevice: creating device') {
            for ($j = $i + 1; $j -lt [Math]::Min($i + 4, $text.Count); $j++) {
                if ($text[$j] -match '^Direct3D:') { return "Direct3D" }
            }
        }
    }
    return ""
}

function Test-UnityApi([string]$log) {
    $want = if ($UnityApi -eq "GLCore") { "OpenGL" } else { "Direct3D" }
    $got = Get-UnityDevice $log
    if ((Test-Path $log) -and (Select-String -Path $log -Pattern "another Unity instance is running with this project open" -SimpleMatch -Quiet)) {
        Write-Host "FAIL  another Unity editor has the project open: close it and run again ($log)"
        exit 1
    }
    if ($got -ne $want) {
        $said = if ($got) { $got } else { "no device line" }
        Write-Host "FAIL  the editor drew on $said, not $want ($UnityApi asked; see $log)"
        exit 1
    }
    Write-Host "ok    the editor drew on $got ($UnityApi)"
}
