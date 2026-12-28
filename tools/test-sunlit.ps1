# Sunlit detail (RealLight/Sunlit, Lighting\Sunlit.cs), drawn by Unity 5.6 as SunlitLayer draws it on a legacy deferred camera with Light
# and Shade's lighting pass (UnityProject\Assets\Editor\SunlitTest.cs: a street of brick, plaster, asphalt, slabs, grass, glass), in numbers:
#   - when it draws: nothing under a low sun, under heavy cloud or with the row at 0;
#   - NOTHING CHANGES where no direct sun lands, to the bit: shade, a full cloud shadow, night, an overcast sun, no light copy, the sky,
#     glass and metal of a known material;
#   - the law: flat greys against Sunlit.Factor;
#   - a cloud's shadow drawn thinner step by step: no surface gets darker as more sun lands on it;
#   - the texture in the sun: slabs, brick and plaster further apart than before on the picture's own flat curve, whites as bright;
#   - other sizes (Dynamic Resolution, Lumina), two sizes one after the other through one buffer, the camera without HDR, a pixel that is no number.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-sunlit.ps1        (~20 s; on GL: $env:REALLIGHT_UNITY_API="GLCore")
param(
    [string]$Dll = (Join-Path $PSScriptRoot "..\RealLight\bin\Debug\LightAndShade.dll"),
    [string]$Unity = "C:\Program Files\Unity\Editor\Unity.exe"
)
. (Join-Path $PSScriptRoot "unity-api.ps1")
$managed = "C:\Program Files (x86)\Steam\steamapps\common\Cities_Skylines\Cities_Data\Managed"
$project = (Resolve-Path (Join-Path $PSScriptRoot "..\UnityProject")).Path
[void][System.Reflection.Assembly]::LoadFrom("$managed\UnityEngine.dll")
$asm = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($Dll))
$sun = $asm.GetType('RealLight.Lighting.Sunlit', $true)
$failed = 0
function Check([string]$name, $ok, $detail) {
    if ($ok) { Write-Host "ok    $name  ->  $detail" }
    else { Write-Host "FAIL  $name  ->  $detail"; $script:failed++ }
}

# ---- When ----
$off = @($sun::Strength(1, 8, 0), $sun::Strength(1, -20, 0), $sun::Strength(1, 60, 0.85), $sun::Strength(1, 60, 1), $sun::Strength(0, 60, 0), $sun::Strength([double]::NaN, 60, 0))
Check "nothing under 8 degrees, at night, from 85% cover, with the row at 0" (($off | Where-Object { $_ -ne 0 }).Count -eq 0) ($off -join " ")
Check "whole from 20 degrees up to 60% cover, the row's own strength" (($sun::Strength(1, 20, 0.6) -eq 1) -and ($sun::Strength(1.5, 50, 0) -eq 1.5)) ("{0} {1}" -f $sun::Strength(1, 20, 0.6), $sun::Strength(1.5, 50, 0))
$worst = 0.0; for ($e = 7.0; $e -lt 21; $e += 0.02) { $worst = [Math]::Max($worst, [Math]::Abs($sun::Strength(1, $e + 0.02, 0) - $sun::Strength(1, $e, 0))) }
Check "no step as the sun climbs (0.02 degrees)" ($worst -lt 0.005) ("{0:F4} at most" -f $worst)
$worst = 1.0; foreach ($rest in 0.5, 2.0, 5.0) { $was = 0.0; for ($d = 0.0; $d -lt 20; $d += 0.05) { $now = ($rest + $d) * [Math]::Pow(2, -$sun::Most * $sun::Lead($d, $rest)); $worst = [Math]::Min($worst, $now - $was); $was = $now } }
Check "the law: even the most it takes leaves more light with more sun" ($worst -ge 0) ("the least rise {0:E2}" -f $worst)

# ---- The editor ----
$g = { param($v) ([double]$v).ToString("R", [System.Globalization.CultureInfo]::InvariantCulture) }
$S = 18.4, 14.26, 9.1
$lum = 0.2126 * $S[0] + 0.7152 * $S[1] + 0.0722 * $S[2]
$row = "global _RLSunlit {0} " + (& $g $sun::BaseLow) + " " + (& $g $sun::Gain) + " " + (& $g $sun::Radius)
$street = "view 3.2 4.5 -14 -5 3.6 12 50"
$day = "sun 18.4 14.26 9.1 40 65"
$lines = @("bias 0.05", "amb 1.75 1.77 1.85 0.55 0.6 0.75", "global _RLAureole 1.3 1.1 0.9 0.3", "global _RLWideSun 0 0 0 0", "float _RLNormalSnap 1", $day, "most $(& $g $sun::Most)",
    "global _RLSunlitColour $(& $g $sun::Colour) $(& $g $sun::BaseHigh) $(& $g $sun::Relief) 0", ($row -f 1), "size 960 540", $street, "dr", "case dayoff off", "case dayon on", "size 3840 2160", "time", "size 1920 1080", "time", "size 960 540", "case nocopy nolight",
    ($row -f 0), "case zero on", ($row -f 1),
    "global _RLWideSun 1 0 0 0", "case wideoff off", "case wideon on", "global _RLWideSun 0 0 0 0",
    "sun 0 0 0 40 65", "case nightoff off", "case nighton on", $day,
    "ldr 1", "case ldroff off", "case ldron on", "ldr 0",
    "size 1280 720", "case small on", "case smalloff off", "size 2560 1440", "case large on", "case largeoff off", "size 960 540", "case again on",
    "view 220 30 -0.01 220 0 0 90", "case greysoff off", "case greyson on", "global _RLSunlitColour $(& $g $sun::Colour) $(& $g $sun::BaseHigh) 0 0", "case greysflat on", "global _RLSunlitColour $(& $g $sun::Colour) $(& $g $sun::BaseHigh) $(& $g $sun::Relief) 0", $street)
# Eight frames shifted as the anti-aliasing shifts them (Halton 2, 3), with the layer and without.
$halton = @(0, -0.1667), @(-0.25, 0.1667), @(0.25, -0.3889), @(-0.375, -0.0556), @(0.125, 0.2778), @(-0.125, -0.2778), @(0.375, 0.0556), @(-0.4375, 0.3889)
$lines += "view 3.2 4.5 -14 -5 3.6 12 50"
for ($k = 0; $k -lt 8; $k++) { $lines += "jitter $(& $g $halton[$k][0]) $(& $g $halton[$k][1])"; $lines += "case joff$k off"; $lines += "case jon$k on" }
$lines += "jitter 0 0"
foreach ($t in 0..10) { $lines += "cookie $(& $g ($t / 10))"; $lines += "case cloud$t on"; if ($t -eq 0) { $lines += "case cloud0off off" } }
$lines += "glass 0"; foreach ($t in 0..10) { $lines += "cookie $(& $g ($t / 10))"; $lines += "case dull$t on" }
$lines | Set-Content -Encoding ascii "$project\sunlit-test-input.txt"
Remove-Item "$project\sunlit-*.bin", "$project\sunlit-test-output.txt", "$project\sunlit-test.log" -ErrorAction SilentlyContinue
$quality = [System.IO.File]::ReadAllBytes("$project\ProjectSettings\QualitySettings.asset")
[void](Start-Process $Unity -WindowStyle Hidden -Wait -PassThru -ArgumentList @($UnityBatch, "-quit", "-projectPath", "`"$project`"", "-executeMethod", "SunlitTest.Run", "-logFile", "`"$project\sunlit-test.log`""))
# The run sets shadow options of its own: the project's file back as it was.
[System.IO.File]::WriteAllBytes("$project\ProjectSettings\QualitySettings.asset", $quality)
Test-UnityApi "$project\sunlit-test.log"
$out = @(Get-Content "$project\sunlit-test-output.txt" -ErrorAction SilentlyContinue)
Check "the editor drew every case" (($out -match '^drawn ').Count -eq ($lines -match '^case ').Count -and -not ($out -match 'EXCEPTION|MISSING')) (($out -match '^shader|EXCEPTION') -join "; ")
$errors = @(Select-String -Path "$project\sunlit-test.log" -Pattern "Shader (error|warning) in 'RealLight/Sunlit'|dimensions of (color|depth)")
Check "no shader or target complaint in the log" ($errors.Count -eq 0) ("{0} lines" -f $errors.Count)

Add-Type -TypeDefinition @'
using System; using System.IO;
public class Pic {
  public int W, H; public float[] V;
  public Pic(string f) { using (var r = new BinaryReader(File.OpenRead(f))) { W = r.ReadInt32(); H = r.ReadInt32(); var b = r.ReadBytes(W * H * 16); V = new float[W * H * 4]; Buffer.BlockCopy(b, 0, V, 0, b.Length); } }
  public double L(int i) { return .2126 * V[i * 4] + .7152 * V[i * 4 + 1] + .0722 * V[i * 4 + 2]; }
  // Pixels whose colour is not the same number.
  public static int Differ(Pic a, Pic b) { int n = 0; for (int i = 0; i < a.W * a.H; i++) for (int c = 0; c < 3; c++) if (!a.V[i * 4 + c].Equals(b.V[i * 4 + c])) { n++; break; } return n; }
  // A region given on a 1600 x 900 picture from the top left: pixels that differ, the mean, the spread of the shown codes (p90 - p10), pixels that are no number.
  public int[] Box(double x, double y, double w, double h) { double s = W / 1600.0; return new int[] { (int)(x * s), H - (int)((y + h) * s), (int)((x + w) * s), H - (int)(y * s) }; }
  public static int DifferIn(Pic a, Pic b, double x, double y, double w, double h) { int n = 0; var q = a.Box(x, y, w, h); for (int j = q[1]; j < q[3]; j++) for (int i = q[0]; i < q[2]; i++) { int k = (j * a.W + i) * 4; if (a.V[k] != b.V[k] || a.V[k + 1] != b.V[k + 1] || a.V[k + 2] != b.V[k + 2]) n++; } return n; }
  public double Mean(double x, double y, double w, double h) { double s = 0; int n = 0; var q = Box(x, y, w, h); for (int j = q[1]; j < q[3]; j++) for (int i = q[0]; i < q[2]; i++) { s += L(j * W + i); n++; } return s / n; }
  public double Red(double x, double y, double w, double h) { double r = 0, u = 0; var q = Box(x, y, w, h); for (int j = q[1]; j < q[3]; j++) for (int i = q[0]; i < q[2]; i++) { r += V[(j * W + i) * 4]; u += V[(j * W + i) * 4 + 2]; } return r / u; }
  // The picture's curve by day (Camera, then Tone at 45%), grey to code, measured 2026-12-27.
  static readonly double[] X = { 0, .02, .05, .1, .15, .2, .3, .4, .5, .7, 1, 1.4, 2, 2.8, 4, 6, 8, 16 }, C = { 0, 7, 26.5, 56, 82, 106, 142.5, 168, 185.5, 207, 222, 231.5, 237, 240.5, 242.4, 243.6, 244.2, 244.7 };
  public static double Code(double v) { for (int k = 1; k < X.Length; k++) if (v < X[k]) return C[k - 1] + (C[k] - C[k - 1]) * (v - X[k - 1]) / (X[k] - X[k - 1]); return C[C.Length - 1]; }
  public double[] Codes(double x, double y, double w, double h) { var l = new System.Collections.Generic.List<double>(); var q = Box(x, y, w, h); double s = 0; for (int j = q[1]; j < q[3]; j++) for (int i = q[0]; i < q[2]; i++) { double c = Code(L(j * W + i)); l.Add(c); s += c; } l.Sort(); return new double[] { s / l.Count, l[(int)(l.Count * .9)] - l[(int)(l.Count * .1)] }; }
  // The most a pixel falls (share) while more light lands on it, and how many fall by more than 1%.
  public static double[] Falls(Pic a, Pic b, double x, double y, double w, double h) { double worst = 0; int n = 0; var q = a.Box(x, y, w, h); for (int j = q[1]; j < q[3]; j++) for (int i = q[0]; i < q[2]; i++) { double p = a.L(j * a.W + i), r = b.L(j * a.W + i); if (!(p > 1e-4) || !(r >= 0)) continue; double f = 1 - r / p; if (f > worst) worst = f; if (f > .01) n++; } return new double[] { worst, n }; }
  // Over frames of one still view: the shown codes' spread over the frames (a pixel's standard deviation, the mean over the picture and the 99th in 100), and the mean picture's own contrast (neighbouring pixels apart, mean).
  public static double[] Shimmer(Pic[] p) { int n = p[0].W * p[0].H, w = p[0].W; var sd = new double[n]; var m = new double[n]; System.Threading.Tasks.Parallel.For(0, n, i => { double s = 0, q = 0; foreach (var f in p) { double l = f.L(i); if (double.IsNaN(l) || double.IsInfinity(l)) l = 0; double c = Code(l); s += c; q += c * c; } m[i] = s / p.Length; sd[i] = Math.Sqrt(Math.Max(0, q / p.Length - m[i] * m[i])); }); double a = 0, k = 0; for (int i = 0; i < n; i++) { a += sd[i]; if (i % w != 0) k += Math.Abs(m[i] - m[i - 1]); } Array.Sort(sd); return new[] { a / n, sd[(int)(n * .99)], k / n }; }
  public int Bad() { int n = 0; for (int i = 0; i < W * H; i++) { double l = L(i); if (double.IsNaN(l) || double.IsInfinity(l)) n++; } return n; }
}
'@
$p = @{}
function P([string]$n) { if (-not $p.ContainsKey($n)) { $p[$n] = New-Object Pic "$project\sunlit-$n.bin" }; return $p[$n] }

$out -match "^time " | ForEach-Object { Write-Host "      $_" }

# ---- Dynamic Resolution, Lumina: three sizes in one frame, drawn by a stand-in camera ----
$dr = ($out -match "^dr ") -join ""
Check "three sizes in one frame through a stand-in camera, twice: each as the camera drawn plainly at that size" (([regex]::Matches($dr, ":0(?!\d)")).Count -eq 6 -and $dr -match "ran 2 layer (\d+)" -and [int]$Matches[1] -gt 100000) $dr

# ---- Steady under the anti-aliasing's jitter: what shimmers more is only what has more contrast ----
$jo = [Pic]::Shimmer([Pic[]](0..7 | ForEach-Object { P "joff$_" })); $jn = [Pic]::Shimmer([Pic[]](0..7 | ForEach-Object { P "jon$_" }))
Check "8 jittered frames: the shimmer grows no more than the picture's own contrast" (($jn[0] / $jo[0]) -le 1.05 * ($jn[2] / $jo[2])) ("codes a pixel moves {0:F2} -> {1:F2} (x{2:F2}), 99th in 100 {3:F1} -> {4:F1}; the mean picture's contrast {5:F2} -> {6:F2} (x{7:F2})" -f $jo[0], $jn[0], ($jn[0] / $jo[0]), $jo[1], $jn[1], $jo[2], $jn[2], ($jn[2] / $jo[2]))

# ---- Nothing changes without direct sun ----
foreach ($c in @(@("the row at 0", "dayoff", "zero"), @("no copy of the light", "dayoff", "nocopy"), @("an overcast sun (all of it spread)", "wideoff", "wideon"), @("no sun (night)", "nightoff", "nighton"), @("a full cloud shadow", "cloud0off", "cloud0"))) {
    $n = [Pic]::Differ((P $c[1]), (P $c[2]))
    Check "unchanged to the bit: $($c[0])" ($n -eq 0) "$n of 518400 pixels differ"
}
$shade = [ordered]@{ "the sky" = @(1000, 40, 200, 300); "a tree's shadow on the road" = @(960, 715, 150, 40); "a wall away from the sun" = @(1450, 150, 120, 250); "glass of a known material" = @(225, 270, 55, 120) }
$known = [Pic]::DifferIn((P "dayoff"), (P "dayon"), 380, 295, 35, 100)
$shade.Remove("glass of a known material")
foreach ($k in $shade.Keys) { $q = $shade[$k]; $n = [Pic]::DifferIn((P "dayoff"), (P "dayon"), $q[0], $q[1], $q[2], $q[3]); Check "unchanged to the bit on a sunny day: $k" ($n -eq 0) "$n pixels differ" }
Check "unchanged to the bit on a sunny day: glass of a known material" ($known -eq 0) "$known pixels differ"

# ---- The law on flat greys (looking straight down on them: 10 m each, x 195..245) ----
$k = 0
foreach ($grey in 0.05, 0.1, 0.2, 0.4, 0.8) {
    # 30 m up, 90 degrees tall: 59 m for 900 lines (the top of the boxes at 0.5 m).
    $x = 800 + ($k * 10 - 20) * 900 / 59.0 - 40
    $a = (P "greysoff").Mean($x, 440, 80, 20); $b = (P "greyson").Mean($x, 440, 80, 20)
    $up = [Math]::Sin(40 * [Math]::PI / 180)
    $wrap = ($up + 0.3) / 1.3
    $round = (0.2126 * 1.3 + 0.7152 * 1.1 + 0.0722 * 0.9) * $wrap * $wrap
    $amb = 0.2126 * 2.3 + 0.7152 * 2.37 + 0.0722 * 2.6
    $leak = 0.2 * $lum * $up
    $d = 0.8 * $lum * $up - ($leak + $round) * 0.01 - 0.002
    $want = $sun::Factor(1, $d, $amb + $leak + $round, $grey, ($d + $amb + $leak + $round))
    Check ("the law: a grey of {0} in the sun" -f $grey) ([Math]::Abs($b / $a / $want - 1) -lt 0.03) ("x{0:F3}, Sunlit.Factor x{1:F3} (codes {2:F0} -> {3:F0}; light {4:F2} for {5:F2})" -f ($b / $a), $want, [Pic]::Code($a), [Pic]::Code($b), ($a / $grey), (0.8 * $lum * $up + $amb + $leak + $round))
    $k++
}

# ---- A highlight keeps its shape ----
# Along x 201..239 at z 14: the picture before and after, stop by stop.
$worst = 9.0; $steep = 0.0; $lift = 0.0; $wasA = 0; $wasB = 0
foreach ($m in 0..38) {
    $x = 800 + ($m - 19) * 900 / 59.0; $y = 450 - 14 * 900 / 59.0
    $a = [Math]::Log((P "greysoff").Mean($x - 5, $y - 10, 10, 20), 2); $b = [Math]::Log((P "greyson").Mean($x - 5, $y - 10, 10, 20), 2)
    if ($m) { $s = ($b - $wasB) / [Math]::Max(1e-6, $a - $wasA); if ($a - $wasA -gt 0.02) { $worst = [Math]::Min($worst, $s); $steep = [Math]::Max($steep, $s) } }
    $wasA = $a; $wasB = $b; $lift = $b - $a
}
Check "a highlight rises where it rose, no more than twice as steep, its peak kept" (($worst -gt 0.9) -and ($steep -lt 2.0) -and ($lift -gt -0.5)) ("slope {0:F2} to {1:F2}, the brightest end {2:F2} stops" -f $worst, $steep, $lift)

# ---- Relief is the normals', never the paint's ----
$row = [int](450 + 14 * 900 / 59.0) - 40
$paint = [int](800 + (212 - 220) * 900 / 59.0) - 90; $bumps = [int](800 + (230 - 220) * 900 / 59.0) - 90
$n = [Pic]::DifferIn((P "greysflat"), (P "greyson"), $paint, $row, 180, 80)
Check "a painted pattern gets no relief" ($n -eq 0) "$n of 14400 pixels differ with the relief off"
$was = (P "greysoff").Codes($bumps, $row, 180, 80)[1]; $none = (P "greysflat").Codes($bumps, $row, 180, 80)[1]; $is = (P "greyson").Codes($bumps, $row, 180, 80)[1]
Check "bumps without paint stand out more" ($is -gt $none * 1.1) ("codes' spread {0:F1} before, {1:F1} without the relief, {2:F1} with it" -f $was, $none, $is)

# ---- More sun is never darker ----
$most = 0.0; $n = 0
foreach ($t in 0..9) { $f = [Pic]::Falls((P "dull$t"), (P "dull$($t + 1)"), 0, 0, 1600, 900); $most = [Math]::Max($most, $f[0]); $n += $f[1] }
Check "a cloud's shadow drawn away in ten steps: no pixel of the street gets darker (5 of 5.2 million steps by 2% allowed)" (($most -le 0.02) -and ($n -le 5)) ("the most {0:P1}, {1} pixel steps by over 1%" -f $most, $n)

# A reflecting surface whose shader says nothing of its material cannot be told from paint: bounded, not none.
$most = 0.0; foreach ($t in 0..9) { $most = [Math]::Max($most, [Pic]::Falls((P "cloud$t"), (P "cloud$($t + 1)"), 230, 270, 50, 120)[0]) }
Check "the same on glass of UNKNOWN material: bounded" ($most -le 0.05) ("the most {0:P1} a step" -f $most)
$drop = [Pic]::Falls((P "dayoff"), (P "dayon"), 230, 270, 50, 120)[0]
Check "unmarked glass keeps most of its light in full sun" ($drop -le 0.15) ("largest fall {0:P1}" -f $drop)

# ---- What it is for ----
foreach ($q in @(@("slabs", 420, 690, 120, 40, 2.0), @("brick", 480, 400, 170, 80, 1.05), @("asphalt", 560, 780, 120, 80, 1.05))) {
    $a = (P "dayoff").Codes($q[1], $q[2], $q[3], $q[4]); $b = (P "dayon").Codes($q[1], $q[2], $q[3], $q[4])
    Check "in the sun: $($q[0]) further apart" ($b[1] -ge $q[5] * $a[1]) ("codes {0:F0} -> {1:F0}, spread {2:F1} -> {3:F1}" -f $a[0], $b[0], $a[1], $b[1])
}
$a = (P "dayoff").Codes(856, 346, 34, 12); $b = (P "dayon").Codes(856, 346, 34, 12); $ra = (P "dayoff").Red(856, 346, 34, 12); $rb = (P "dayon").Red(856, 346, 34, 12)
Check "in the sun: blue paint bluer, its texture kept" (($b[1] -ge 0.9 * $a[1]) -and ($rb -lt 0.9 * $ra)) ("codes {0:F0} -> {1:F0}, spread {2:F1} -> {3:F1}, red over blue {4:F2} -> {5:F2}" -f $a[0], $b[0], $a[1], $b[1], $ra, $rb)
$a = (P "dayoff").Codes(695, 300, 60, 40); $b = (P "dayon").Codes(695, 300, 60, 40)
Check "in the sun: a white wall stays as bright, its texture kept" (($a[0] - $b[0] -lt 5) -and ($b[1] -ge 0.7 * $a[1])) ("codes {0:F1} -> {1:F1}, spread {2:F1} -> {3:F1}" -f $a[0], $b[0], $a[1], $b[1])

# ---- Sizes, no HDR, no number ----
Check "one buffer after other sizes draws the same picture" ([Pic]::Differ((P "dayon"), (P "again")) -eq 0) "$([Pic]::Differ((P 'dayon'), (P 'again'))) pixels differ"
$worst = 0.0
foreach ($s in @("small")) { foreach ($q in @(@(30, 220, 150, 60), @(480, 400, 170, 80), @(560, 780, 120, 80), @(1400, 700, 150, 80))) {
        $f = (P $s).Mean($q[0], $q[1], $q[2], $q[3]) / (P "$($s)off").Mean($q[0], $q[1], $q[2], $q[3]); $w = (P "large").Mean($q[0], $q[1], $q[2], $q[3]) / (P "largeoff").Mean($q[0], $q[1], $q[2], $q[3]); $worst = [Math]::Max($worst, [Math]::Abs($f / $w - 1)) } }
Check "at 720 and 1440 lines each surface changes alike" ($worst -lt 0.06) ("{0:P1} apart at most" -f $worst)
$worst = 0.0
foreach ($q in @(@(30, 220, 150, 60), @(480, 400, 170, 80), @(560, 780, 120, 80))) { $f = (P "ldron").Mean($q[0], $q[1], $q[2], $q[3]) / (P "ldroff").Mean($q[0], $q[1], $q[2], $q[3]); $worst = [Math]::Max($worst, [Math]::Abs($f - 1)) }
Check "a camera without HDR draws" ($worst -lt 1.0) ("a change of {0:P0} at most" -f $worst)
$a = (P "dayoff").Bad(); $b = (P "dayon").Bad()
Check "a pixel that is no number does not spread" (($a -gt 0) -and ($b -le $a)) "$a before, $b after"

Remove-Item "$project\sunlit-*.bin", "$project\sunlit-test-input.txt", "$project\sunlit-test-output.txt" -ErrorAction SilentlyContinue
if ($failed) { Write-Host "$failed FAILED"; exit 1 }
Write-Host "all passed ($UnityApi)"
