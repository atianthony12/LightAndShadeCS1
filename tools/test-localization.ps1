# Offline checks of the language files against the code, no game needed (Real Glass's check,
# for this mod):
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-localization.ps1
#
# LocalizationFile.cs has no Unity dependency, so its SOURCE is compiled here and reads the real
# Localization\*.xml. Then:
#   - every file parses, with no key written twice and every {n} well-formed;
#   - English has every key the code asks for: the rows of SettingsCatalog.cs (Label,
#     Note, Confirm, Group, choice names -- read from the source, as the in-game check reads them
#     from the built rows), the tab names, and every key-shaped string literal in *.cs;
#   - English has no key nothing asks for (dead text a translator would translate for nothing);
#   - no tooltip at all (the alpha, 2026-12-02: the author's call), every panel label in 30 characters;
#   - a translation has no key English lacks, and says which English keys it has not done yet.

$root = Join-Path $PSScriptRoot "..\RealLight"
$cp = New-Object System.CodeDom.Compiler.CompilerParameters
[void]$cp.ReferencedAssemblies.Add("System.dll")
[void]$cp.ReferencedAssemblies.Add("System.Xml.dll")
# In memory: Windows' application control can block a freshly compiled DLL loaded by path.
$cp.GenerateInMemory = $true
Add-Type -TypeDefinition (Get-Content (Join-Path $root "LocalizationFile.cs") -Raw) -CompilerParameters $cp

$failed = 0
function Check([string]$name, $actual, $expected) {
    if ("$actual" -ceq "$expected") { Write-Host "ok    $name" }
    else { Write-Host "FAIL  $name  ->  [$actual]  expected [$expected]"; $script:failed++ }
}

function Load([string]$path) {
    $code = ''; $name = ''
    $dups = New-Object 'System.Collections.Generic.List[string]'
    $table = [RealLight.LocalizationFile]::Parse([IO.File]::ReadAllText($path), [ref]$code, [ref]$name, $dups)
    return @{ Table = $table; Code = $code; Name = $name; Duplicates = $dups }
}

$en = Load (Join-Path $root "Localization\en.xml")
Check "en.xml: code" $en.Code "en"
Check "en.xml: no key twice" ($en.Duplicates -join ", ") ""

# ---- what the code needs ------------------------------------------------------------------

$needed = New-Object 'System.Collections.Generic.HashSet[string]'
$warned = New-Object 'System.Collections.Generic.HashSet[string]'

# Setting property -> its name, from Settings.cs.
$settingsSrc = Get-Content (Join-Path $root "Settings.cs") -Raw
$nameOf = @{}
foreach ($m in [regex]::Matches($settingsSrc, '(\w+) = new (?:Float|Bool|Int|Text)Setting\("(\w+)"')) { $nameOf[$m.Groups[1].Value] = $m.Groups[2].Value }
foreach ($m in [regex]::Matches($settingsSrc, '(\w+) = new SavedInputKey\("(\w+)"')) { $nameOf[$m.Groups[1].Value] = $m.Groups[2].Value }

# The rows, one block per "Add(new Row".
$catalog = Get-Content (Join-Path $root "UI\SettingsCatalog.cs") -Raw
$blocks = [regex]::Split($catalog, 'Add\(new Row') | Select-Object -Skip 1
$rows = 0
foreach ($b in $blocks) {
    $b = $b.Substring(0, $b.IndexOf('});'))
    $rows++
    $kind = if ($b -match 'Kind = RowKind\.(\w+)') { $Matches[1] } else { '?' }
    $name = $null
    if ($b -match '(?:Float|Bool|Int|Text|Key) = Settings\.(\w+)') { $name = $nameOf[$Matches[1]] }
    if ($b -match 'Id = "(\w+)"') { $name = $Matches[1] }
    if (-not $name) { Write-Host "FAIL  a row with neither a setting nor an Id:`n$b"; $failed++; continue }
    $shown = ($b -match 'Panel = PanelPage\.') -or ($b -match 'Options = OptionsPage\.')

    if ($kind -ne 'Status' -and $kind -ne 'Text') {
        [void]$needed.Add("$name.Label")
    }
    if ($b -match 'HasNote = true') { [void]$needed.Add("$name.Note") }
    if ($b -match 'Confirm = true') { [void]$needed.Add("$name.Confirm") }
    if ($b -match 'Group = "(\w+)"') { [void]$needed.Add("Group." + $Matches[1]) }
    # A toggle row's warning, its tooltip (Row.WarningKey, 2026-12-13: the Cubemap sky row).
    if ($b -match 'WarningKey = "([^"]+)"') { [void]$needed.Add($Matches[1]) }
    if ($b -match 'ChoiceKeys = new\[\]\s*\{([^}]*)\}') {
        foreach ($k in [regex]::Matches($Matches[1], '"([^"]+)"')) { [void]$needed.Add($k.Groups[1].Value) }
    }
    if ($b -match 'HiddenChoiceKeys = new\[\]\s*\{([^}]*)\}') {
        foreach ($k in [regex]::Matches($Matches[1], '"([^"]+)"')) { [void]$needed.Add($k.Groups[1].Value) }
    }
    if ($b -match 'ChoiceWarningKeys = new\[\]\s*\{([^}]*)\}') {
        foreach ($k in [regex]::Matches($Matches[1], '"([^"]+)"')) { [void]$needed.Add($k.Groups[1].Value); [void]$warned.Add($k.Groups[1].Value) }
    }
}
Write-Host "      ($rows rows in the catalog)"

# The panel's tabs.
if ($catalog -match "public enum PanelPage \{([^}]*)\}") {
    foreach ($v in ($Matches[1] -split ',')) { $v = $v.Trim(); if ($v -and $v -ne 'None') { [void]$needed.Add("Tab.$v") } }
}

# Key-shaped literals anywhere in the code ("Unit.Stops", "Status.Day"...).
$prefixes = 'Alpha|Mod|Tab|Key|Status|Unit|File|Language|Group|ResetAll|Reset|Camera|Benchmark|Unlock|PanelSkin|MyPresets|Profiles'
foreach ($file in Get-ChildItem $root -Recurse -Filter *.cs | Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' }) {
    foreach ($m in [regex]::Matches((Get-Content $file.FullName -Raw), "`"((?:$prefixes)\.[A-Z][A-Za-z.]*[A-Za-z])`"")) {
        [void]$needed.Add($m.Groups[1].Value)
    }
}

$missing = @($needed | Where-Object { -not $en.Table.ContainsKey($_) } | Sort-Object)
Check "English has every key the code needs ($($needed.Count))" ($missing -join ", ") ""

$unused = @($en.Table.Keys | Where-Object { -not $needed.Contains($_) } | Sort-Object)
Check "English has no key nothing uses" ($unused -join ", ") ""

# ---- every text ---------------------------------------------------------------------------

$bad = @()
$dummy = [object[]]@(0..9 | ForEach-Object { "#$_" })
foreach ($key in $en.Table.Keys) {
    $text = $en.Table[$key]
    if ([string]::IsNullOrEmpty($text)) { $bad += "$key (empty)"; continue }
    try { [void][string]::Format($text, $dummy) } catch { $bad += "$key (bad {n}: $text)" }
    if ($text -match '  \S') { $bad += "$key (double space)" }
}
Check "every English text is non-empty with well-formed {n}" ($bad -join "; ") ""

# No tooltips in the alpha (2026-12-02), but a choice's warning (2026-12-09, the author: the Ultra tier's).
$tips = @($en.Table.Keys | Where-Object { $_ -match '\.Tooltip$' -and -not $warned.Contains($_) } | Sort-Object)
Check "no tooltip text but the choices' warnings ($($warned.Count))" ($tips -join ", ") ""
Check "no choice is warned since the Ultra tier was hidden (2026-12-10)" ($warned.Count) "0"

# The panel's labels sit in 196 pixels at 0.8 scale: about 30 characters. (Rows with no UI, whose labels only comment the file, are left out.)
$wide = @($en.Table.Keys | Where-Object { $_ -match '\.Label$' -and $_ -notmatch '^(HudButton|CameraFieldOfView|CameraZoom|LookCapture|Relief(OwnGate|OwnFrom|OwnTo|LitGate|Debug)\.|NightSky|LightStyle|BlueHour|SkyStyle|PanelOpenGroups|ResetAll|Language)' -and $en.Table[$_].Length -gt 30 } | Sort-Object |
    ForEach-Object { "$_ ($($en.Table[$_].Length))" })
Check "every panel label fits its column (30 characters)" ($wide -join ", ") ""

Check "\n is a real break, no stray spaces" ($en.Table["ResetAll.Confirm"] -match "how the mod comes\?`n`nThis throws away .* the in-game panel\.`n`nYour saved presets are kept\.$") "True"
$header = $en.Table["File.Header"] -split "`n"
Check "the settings file header: 11 lines, blank second line" ("" + $header.Count + "," + ($header[1] -eq "")) "11,True"

# ---- translations -------------------------------------------------------------------------

foreach ($file in Get-ChildItem (Join-Path $root "Localization") -Filter *.xml | Where-Object { $_.Name -ne 'en.xml' }) {
    $t = Load $file.FullName
    $code = [IO.Path]::GetFileNameWithoutExtension($file.Name)
    Check "$($file.Name): code matches the file name" $t.Code $code
    Check "$($file.Name): no key twice" ($t.Duplicates -join ", ") ""
    $extra = @($t.Table.Keys | Where-Object { -not $en.Table.ContainsKey($_) } | Sort-Object)
    Check "$($file.Name): no key English lacks" ($extra -join ", ") ""
    # Real Glass's check (2026-12-13): a {n} left out formats without an error (the number just goes
    # missing); a \n left out runs two lines of the settings file's header into one.
    $differ = @()
    $holes = { param($s) (@([regex]::Matches($s, '\{\d+\}') | ForEach-Object { $_.Value }) | Sort-Object) -join "," }
    foreach ($key in @($t.Table.Keys | Where-Object { $en.Table.ContainsKey($_) } | Sort-Object)) {
        $mine = $t.Table[$key]; $english = $en.Table[$key]
        if ((& $holes $mine) -ne (& $holes $english)) { $differ += "$key ({n})" }
        if ($mine.Split("`n").Count -ne $english.Split("`n").Count) { $differ += "$key (\n)" }
        try { [void][string]::Format($mine, $dummy) } catch { $differ += "$key (bad {n})" }
    }
    Check "$($file.Name): the same {n} and \n as English" ($differ -join ", ") ""
    $todo = @($en.Table.Keys | Where-Object { -not $t.Table.ContainsKey($_) }).Count
    Write-Host "      $($file.Name): $($t.Table.Count) texts, $todo still in English"
}

Write-Host ""
if ($failed -eq 0) { Write-Host "all passed" } else { Write-Host "$failed FAILED"; exit 1 }
