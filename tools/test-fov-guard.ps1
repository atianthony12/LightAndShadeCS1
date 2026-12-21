# The field of view with Light and Shade off (RealLight/Zoom/FovGuard.cs): ours brought back goes, anything else stays.
$ErrorActionPreference = 'Stop'
$source = [IO.File]::ReadAllText((Join-Path $PSScriptRoot '..\RealLight\Zoom\FovGuard.cs')).Replace('internal sealed class', 'public sealed class')
Add-Type -TypeDefinition $source
$failed = 0
function Test-That($what, $ok) { if ($ok) { "ok    $what" } else { "FAIL  $what"; $script:failed++ } }

$g = New-Object RealLight.Zoom.FovGuard
Test-That "the game's own is left alone" (-not $g.PutBack(45, 45, $false))
Test-That "another mod's 60 is left alone" (-not $g.PutBack(60, 45, $false))
Test-That "ours (30) goes back" ($g.PutBack(30, 45, $true))
Test-That "... with a line in the log" $g.First
Test-That "the game's own after it" (-not $g.PutBack(45, 45, $false))
Test-That "ours again later goes back again" ($g.PutBack(30, 45, $true) -and $g.First)
Test-That "our field of view set to the game's 45: nothing to do" (-not $g.PutBack(45, 45, $true))
Test-That "the game's not known yet: nothing written" (-not $g.PutBack(30, [float]::NaN, $true))
$written = 0; $lines = 0
for ($i = 0; $i -lt 100; $i++) { if ($g.PutBack(30, 45, $true)) { $written++; if ($g.First) { $lines++ } } }
Test-That "a mod writing 30 every frame: given up after 5 ($written), one line ($lines)" ($written -eq 5 -and $lines -eq 1)
[void]$g.PutBack(60, 45, $false)
Test-That "the camera freed: it watches again" ($g.PutBack(30, 45, $true))
if ($failed) { "$failed FAILED"; exit 1 }
'ALL PASS'
