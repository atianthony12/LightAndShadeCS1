# Offline checks of the DLSS 5 capture's pure part (Capture\CapturePlan.cs), against the BUILT DLL:
#
#   dotnet build RealLight/RealLight.csproj -p:Deploy=false
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-capture.ps1
#
# ReShade.ini as ReShade 6.8 writes it (its keys, the [SCREENSHOT] section or none), the hours'
# labels, and how the files of one press are told apart (FileNaming + "Before" / "After").

param(
    [string]$Dll = (Join-Path $PSScriptRoot "..\RealLight\bin\Debug\LightAndShade.dll")
)

$managed = "C:\Program Files (x86)\Steam\steamapps\common\Cities_Skylines\Cities_Data\Managed"
[void][System.Reflection.Assembly]::LoadFrom("$managed\UnityEngine.dll")
$asm = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($Dll))
$settingsType = $asm.GetType('RealLight.Capture.ReShadeSettings', $true)
$keyType = $asm.GetType('RealLight.Capture.ReShadeKey', $true)
$planType = $asm.GetType('RealLight.Capture.CapturePlan', $true)
$failed = 0

function Check([string]$name, $ok, $detail) {
    if ($ok) { Write-Host "ok    $name  ->  $detail" }
    else { Write-Host "FAIL  $name  ->  $detail"; $script:failed++ }
}

# ---- ReShade.ini -----------------------------------------------------------------------------

# The author's [INPUT] of 2026-10-21 (ReShade sorts its keys), no [SCREENSHOT] section.
$ini = "[ADDON]`r`nAddonPath=.\`r`n`r`n[INPUT]`r`nForceShortcutModifiers=1`r`nInputProcessing=2`r`nKeyEffects=123,1,0,0`r`n" +
       "KeyOverlay=123,0,1,0`r`nKeyReload=0,0,0,0`r`nKeyScreenshot=220,0,0,0`r`n`r`n[RenoDX.DLSS5]`r`nNRScreenshotKey=116`r`nNRToggleKey=19`r`n"
$s = $settingsType::Parse($ini)
Check "the screenshot key is \ (VK 220) alone" ($s.Screenshot.Code -eq 220 -and -not $s.Screenshot.Control -and -not $s.Screenshot.Shift -and -not $s.Screenshot.Alt) $s.Screenshot.ToString()
Check "no [SCREENSHOT] section: no before-shot" (-not $s.SaveBeforeShot) $s.SaveBeforeShot
Check "  and the game's folder" ($s.ScreenshotFolder('C:\Game') -eq 'C:\Game') $s.ScreenshotFolder('C:\Game')
Check "the effects key is not taken for the screenshot's" ($s.Screenshot.Code -ne 123) $s.Screenshot.Code

$s2 = $settingsType::Parse($ini + "`r`n[SCREENSHOT]`r`nSaveBeforeShot=1`r`nSavePath=.\shots`r`n")
Check "SaveBeforeShot=1 read" ($s2.SaveBeforeShot) $s2.SaveBeforeShot
Check "a relative SavePath against the game's folder" ($s2.ScreenshotFolder('C:\Game') -eq 'C:\Game\shots') $s2.ScreenshotFolder('C:\Game')

$s3 = $settingsType::Parse("[screenshot]`nsavebeforeshot=1`nSavePath=""D:\Pictures\ReShade""`n[input]`nKeyScreenshot=44,1,0,1`n")
Check "sections and names in any case, LF endings" ($s3.SaveBeforeShot -and $s3.Screenshot.Code -eq 44) $s3.Screenshot.ToString()
Check "  the key's modifiers" ($s3.Screenshot.Control -and -not $s3.Screenshot.Shift -and $s3.Screenshot.Alt) $s3.Screenshot.ToString()
Check "  a rooted, quoted SavePath as it is" ($s3.ScreenshotFolder('C:\Game') -eq 'D:\Pictures\ReShade') $s3.ScreenshotFolder('C:\Game')
Check "a SavePath under [INPUT] is not the screenshot's" (($settingsType::Parse("[INPUT]`nSavePath=X`n")).SavePath -eq '') 'ignored'

$none = $keyType::Parse('0,0,0,0')
Check "an unbound key (0) is not set" (-not $none.IsSet) $none.ToString()
Check "garbage is not set" (-not ($keyType::Parse('x')).IsSet) 'not set'

# ---- the game's sun --------------------------------------------------------------------------

# The capture of 2026-10-22 22:29 (the author's city): hour, m_TimeOfDay (2 decimals) and sunDir.y
# (5 decimals) as the game drew them.
$sunType = $asm.GetType('RealLight.Capture.GameSun', $true)
$rows = @(@(4.5, 5.53, -0.09587), @(5.25, 6.23, 0.04634), @(6.0, 6.88, 0.17767), @(7.0, 7.69, 0.33250), @(8.5, 8.79, 0.51918),
          @(10.5, 10.15, 0.68735), @(12.5, 11.46, 0.76938), @(15.0, 13.22, 0.73761), @(17.0, 14.87, 0.56785), @(18.25, 16.06, 0.37773),
          @(19.25, 17.13, 0.17620), @(20.0, 18.00, 0.00003), @(20.75, 18.94, -0.19014), @(23.0, 22.26, -0.69802))
$worstT = 0.0
foreach ($r in $rows) { $worstT = [math]::Max($worstT, [math]::Abs($sunType::TimeOfDay($r[0], 5.0, 20.0) - $r[1])) }
Check "the clock -> time of day as the game drew it (14 hours)" ($worstT -le 0.0051) ("worst {0:N4} h" -f $worstT)
# The map's latitude from noon's row, then every row's height from it.
$t = $sunType::TimeOfDay(12.5, 5.0, 20.0)
$lat = [math]::Acos(0.76938 / [math]::Sin((15.0 * $t - 90.0) * [math]::PI / 180.0)) * 180.0 / [math]::PI
$worstH = 0.0
foreach ($r in $rows) {
    $drawn = [math]::Asin($r[2]) * 180.0 / [math]::PI
    $worstH = [math]::Max($worstH, [math]::Abs($sunType::Height($sunType::TimeOfDay($r[0], 5.0, 20.0), $lat) - $drawn)) }
Check "the sun's height as the game drew it (latitude $('{0:N2}' -f $lat) from noon)" ($worstH -le 0.01) ("worst {0:N4} deg" -f $worstH)
$mono = $true; $prev = -1.0
for ($h = 0.0; $h -le 24.0; $h += 0.01) { $v = $sunType::TimeOfDay($h, 5.0, 20.0); if ($v -le $prev) { $mono = $false }; $prev = $v }
Check "the time of day rises through the whole day (the hour can be found back)" $mono ''
Check "the sun on the horizon at the clock's 5:00 and 20:00, whatever the latitude" ([math]::Abs($sunType::HourAt(0.0, $true, 5.0, 20.0, 60.0) - 5.0) -lt 1e-9 -and
    [math]::Abs($sunType::HourAt(0.0, $false, 5.0, 20.0, 12.0) - 20.0) -lt 1e-9) ("{0:N6} {1:N6}" -f $sunType::HourAt(0.0, $true, 5.0, 20.0, 60.0), $sunType::HourAt(0.0, $false, 5.0, 20.0, 12.0))
Check "noon: time of day 12, the sun at 90 - latitude" ([math]::Abs($sunType::TimeOfDay($sunType::Noon(5.0, 20.0), 5.0, 20.0) - 12.0) -lt 1e-9 -and
    [math]::Abs($sunType::Height(12.0, $lat) - (90.0 - $lat)) -lt 1e-9) ("noon at {0:N4} h" -f $sunType::Noon(5.0, 20.0))
Check "higher than noon's: never" ([double]::IsNaN($sunType::HourAt(90.0 - $lat + 0.5, $true, 5.0, 20.0, $lat))) 'NaN'
Check "lower than midnight's: never" ([double]::IsNaN($sunType::HourAt(-90.0 + $lat - 0.5, $false, 5.0, 20.0, $lat))) 'NaN'
Check "Real Time-style clock (sunrise 6.5, sunset 18.5): still on the horizon there" ([math]::Abs($sunType::HourAt(0.0, $true, 6.5, 18.5, 39.0) - 6.5) -lt 1e-9) ''

# ---- the plan --------------------------------------------------------------------------------

Check "labels: 6.5 -> 0630, 5.25 -> 0515, 23 -> 2300" ($planType::Label(6.5) -eq '0630' -and $planType::Label(5.25) -eq '0515' -and $planType::Label(23.0) -eq '2300') ($planType::Label(6.5))
$points = $planType::Points()
$heights = $planType::Heights
Check "every height rising and setting, and noon" ($points.Length -eq 2 * $heights.Length + 1) ("{0} stops" -f $points.Length)
$labels = $points | ForEach-Object { $_.Label }
Check "every stop its own label" (($labels | Sort-Object -Unique).Count -eq $points.Length) ($labels -join ' ')
Check "labels: am-08.0 first, noon in the middle, pm-08.0 last; am-01.5, pm+04.5" ($labels[0] -eq 'am-08.0' -and $labels[$heights.Length] -eq 'noon' -and
    $labels[$points.Length - 1] -eq 'pm-08.0' -and ($labels -contains 'am-01.5') -and ($labels -contains 'pm+04.5')) ''
Check "the plan's heights: -8 .. 25 (the twilight to where the light's changes end), 0 among them" ($heights[0] -eq -8 -and $heights[$heights.Length - 1] -eq 25 -and ($heights -contains 0)) ($heights -join ' ')
$prevHour = -1.0; $forward = $true; $round = 0.0; $table = @()
foreach ($p in $points) {
    $hour = if ($p.Noon) { $sunType::Noon(5.0, 20.0) } else { $sunType::HourAt($p.Height, $p.Rising, 5.0, 20.0, $lat) }
    if (-not ($hour -gt $prevHour)) { $forward = $false }
    $prevHour = $hour
    if (-not $p.Noon) { $round = [math]::Max($round, [math]::Abs($sunType::Height($sunType::TimeOfDay($hour, 5.0, 20.0), $lat) - $p.Height)) }
    $table += ("{0} {1:00}:{2:00}" -f $p.Label, [math]::Floor($hour), [math]::Floor(($hour % 1) * 60)) }
Check "in the author's city the stops run forward through one day" $forward ''
Check "  each at its height (the hour found back)" ($round -lt 1e-6) ("worst {0:E1} deg" -f $round)
Write-Host ("      " + ($table -join ', '))

# ---- the view --------------------------------------------------------------------------------

$viewType = $asm.GetType('RealLight.Capture.CaptureView', $true)
$v = [Activator]::CreateInstance($viewType)
$v.Target = New-Object UnityEngine.Vector3 -ArgumentList -1620.913, 47.31, -128.07
$v.Angle = New-Object UnityEngine.Vector2 -ArgumentList 180.6, -5.4
$v.Size = 412.37; $v.FieldOfView = 30.0; $v.Zoom = 4.7
$v.Camera = New-Object UnityEngine.Vector3 -ArgumentList -1620.9, 47.3, -128.1
$v.Rotation = New-Object UnityEngine.Vector3 -ArgumentList 354.6, 180.6, 0.0
$line = $v.Format()
$back = [Activator]::CreateInstance($viewType)
$parse = $viewType.GetMethod('TryParse')
$args2 = @($line, $back); $ok = $parse.Invoke($null, $args2); $back = $args2[1]
Check "a view written and read back exactly" ($ok -and $back.Target.x -eq $v.Target.x -and $back.Target.z -eq $v.Target.z -and $back.Angle.y -eq $v.Angle.y -and
    $back.Size -eq $v.Size -and $back.Zoom -eq $v.Zoom -and $back.Rotation.x -eq $v.Rotation.x) $line
Check "  the same target" ($back.SameTarget($v)) ''
$args2 = @("# view`ttarget 1 2 3`tangle 10 20`tsize 300", $null); $ok = $parse.Invoke($null, $args2)
Check "only the target, angle and size needed (no field of view: NaN, zoom 1)" ($ok -and [single]::IsNaN($args2[1].FieldOfView) -and $args2[1].Zoom -eq 1 -and [single]::IsNaN($args2[1].Camera.x)) ''
$args2 = @("# view`ttarget 1 2`tangle 10 20`tsize 300", $null)
Check "a short target: not a view" (-not $parse.Invoke($null, $args2)) ''
$args2 = @("# screen 3840x2160 | camera position (-395.3, 111.7, -316.3) rotation (1.2, 328.8, 0.0) fov 30.0", $null)
Check "an old capture's header (no view line): not a view" (-not $parse.Invoke($null, $args2)) ''
$args2 = @("# view`ttarget 1 x 3`tangle 10 20`tsize 300", $null)
Check "garbage in a number: not a view" (-not $parse.Invoke($null, $args2)) ''

$w = $back; $w.Target = New-Object UnityEngine.Vector3 -ArgumentList ($v.Target.x + 0.3), 60.0, ($v.Target.z + 0.3)
Check "the same target: 0.4 m across the ground, any height (the terrain's)" ($w.SameTarget($v)) ''
$w.Target = New-Object UnityEngine.Vector3 -ArgumentList ($v.Target.x + 1.0), $v.Target.y, $v.Target.z
Check "  not 1 m" (-not $w.SameTarget($v)) ''
$w = $back; $w.Angle = New-Object UnityEngine.Vector2 -ArgumentList (180.6 - 360.0), -5.4
Check "  the compass angle wrapped" ($w.SameTarget($v)) ''
$w.Angle = New-Object UnityEngine.Vector2 -ArgumentList 180.6, -5.3
Check "  not 0.1 deg of tilt" (-not $w.SameTarget($v)) ''
$w = $back; $w.Size = $v.Size * 1.01
Check "  not 1% of the distance" (-not $w.SameTarget($v)) ''

Check "cycling: none -> -1, not at a view -> the newest, then on, round" ($viewType::Next(0, -1) -eq -1 -and $viewType::Next(3, -1) -eq 0 -and
    $viewType::Next(3, 0) -eq 1 -and $viewType::Next(3, 2) -eq 0) ''
$a = New-Object UnityEngine.Vector3 -ArgumentList 359.95, 10.0, 0.0
$b = New-Object UnityEngine.Vector3 -ArgumentList 0.02, 10.0, 0.0
Check "camera angles compared across 360" ([math]::Abs($viewType::AngleBetween($a, $b) - 0.07) -lt 1e-3) ("{0:N3}" -f $viewType::AngleBetween($a, $b))

Check "ReShade's before file" ($planType::Kind('C:\Game\Cities 2026-10-21 19-30-00_1 Before.png') -eq 'before') 'before'
Check "ReShade's after file" ($planType::Kind('C:\Game\Cities 2026-10-21 19-30-00_1 After.png') -eq 'after') 'after'
Check "a plain screenshot counts as after" ($planType::Kind('Cities 2026-09-02 22-46-49_1.png') -eq 'after') 'after'
Check "an overlay shot apart" ($planType::Kind('Cities 2026-10-21 19-30-00_1 Overlay.png') -eq 'overlay') 'overlay'
Check "images: png, jpg, bmp; not ini or log" ($planType::IsImage('a.PNG') -and $planType::IsImage('a.jpg') -and $planType::IsImage('a.bmp') -and
                                             -not $planType::IsImage('ReShade.ini') -and -not $planType::IsImage('ReShade.log')) ''

if ($failed -gt 0) { Write-Host "`n$failed check(s) FAILED"; exit 1 }
Write-Host "`nall capture checks pass"
