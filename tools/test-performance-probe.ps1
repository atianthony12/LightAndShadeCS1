# Runs RenderProbe's transpiler over the game's own RenderManager.LateUpdate, outside the game:
# Harmony reads the method's IL from your installed Assembly-CSharp.dll, the transpiler swaps the
# calls, and this checks it found exactly one of each (BeginRendering, EndRendering,
# RenderGroup.Render, LightSystem.EndRendering) and pointed each at its wrapper. Run it after a
# game update. (The transpiler's own log line needs Unity and fails here; the swap is done by then.)
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-performance-probe.ps1 [-Dll <path>]

param([string]$Dll = (Join-Path $PSScriptRoot "..\RealLight\bin\Debug\LightAndShade.dll"))

$ErrorActionPreference = "Stop"
$managed = "C:\Program Files (x86)\Steam\steamapps\common\Cities_Skylines\Cities_Data\Managed"
$libs = Join-Path $PSScriptRoot "..\libs"

$loaded = @{}
foreach ($p in @("$managed\UnityEngine.dll", "$managed\ColossalManaged.dll", "$managed\ICities.dll", "$managed\Assembly-CSharp.dll",
                 "$libs\CitiesHarmony.Harmony.dll", "$libs\CitiesHarmony.API.dll", "$libs\UnifiedUILib.dll", (Resolve-Path $Dll).Path)) {
    $a = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($p))
    $loaded[$a.GetName().Name] = $a
}
[AppDomain]::CurrentDomain.add_AssemblyResolve({ param($s, $e)
    $n = (New-Object System.Reflection.AssemblyName($e.Name)).Name
    if ($loaded.ContainsKey($n)) { return $loaded[$n] }
    return $null
})

$cs = $loaded["Assembly-CSharp"]
$mod = $loaded["LightAndShade"]
$harmony = $loaded["CitiesHarmony.Harmony"]

$renderManager = $cs.GetType("RenderManager")
$lateUpdate = $renderManager.GetMethod("LateUpdate", [System.Reflection.BindingFlags]"Instance,NonPublic,Public")
$processor = $harmony.GetType("HarmonyLib.PatchProcessor")
$original = $processor.GetMethod("GetOriginalInstructions", [Type[]]@([System.Reflection.MethodBase], [System.Reflection.Emit.ILGenerator])).Invoke($null, @($lateUpdate, $null))
Write-Host ("RenderManager.LateUpdate: " + $original.Count + " instructions")

$probe = $mod.GetType("RealLight.Performance.RenderProbe")
try {
    [void]$probe.GetMethod("Transpiler").Invoke($null, @(,$original))
} catch {
    Write-Host ("(the transpiler's log line threw outside Unity, as expected: " + $_.Exception.InnerException.GetType().Name + ")")
}

$wrappers = @{}
foreach ($i in $original) {
    $m = $i.operand -as [System.Reflection.MethodInfo]
    if ($m -ne $null -and $m.DeclaringType -eq $probe) { $wrappers[$m.Name] = 1 + [int]$wrappers[$m.Name] }
}
$replaced = $probe.GetField("Replaced").GetValue($null)
Write-Host ("calls swapped: " + $replaced + " -> " + (($wrappers.GetEnumerator() | Sort-Object Name | ForEach-Object { $_.Name + " x" + $_.Value }) -join ", "))

$ok = $replaced -eq 4 -and $wrappers["Begin"] -eq 1 -and $wrappers["End"] -eq 1 -and $wrappers["Group"] -eq 1 -and $wrappers["Lights"] -eq 1
foreach ($i in $original) {
    $m = $i.operand -as [System.Reflection.MethodInfo]
    if ($m -ne $null -and $m.DeclaringType -eq $probe -and $i.opcode.Name -ne "call") { Write-Host "FAIL a wrapper is called with $($i.opcode.Name)"; $ok = $false }
}

# Each wrapper must take exactly what the call it replaces left on the stack: the instance, then the arguments.
foreach ($pair in @(@("Begin", "IRenderableManager", "BeginRendering"), @("End", "IRenderableManager", "EndRendering"),
                    @("Group", "RenderGroup", "Render"), @("Lights", "LightSystem", "EndRendering"))) {
    $w = $probe.GetMethod($pair[0])
    $target = $cs.GetType($pair[1]).GetMethods() | Where-Object { $_.Name -eq $pair[2] -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq "CameraInfo" }
    $wp = $w.GetParameters()
    $match = $wp.Count -eq 2 -and $wp[0].ParameterType.Name -eq $pair[1] -and $wp[1].ParameterType -eq $target.GetParameters()[0].ParameterType -and $w.ReturnType -eq $target.ReturnType
    if (-not $match) { Write-Host "FAIL $($pair[0]) does not match $($pair[1]).$($pair[2])"; $ok = $false }
}

# SimProbe: the systems' loop in SimulationManager.SimulationStep and ThreadingWrapper's four hook loops.
$sim = $mod.GetType("RealLight.Performance.SimProbe")
$getOriginal = $processor.GetMethod("GetOriginalInstructions", [Type[]]@([System.Reflection.MethodBase], [System.Reflection.Emit.ILGenerator]))
$targets = @(@("SimulationManager", "SimulationStep"), @("ThreadingWrapper", "OnBeforeSimulationTick"), @("ThreadingWrapper", "OnBeforeSimulationFrame"),
             @("ThreadingWrapper", "OnAfterSimulationFrame"), @("ThreadingWrapper", "OnAfterSimulationTick"))
foreach ($t in $targets) {
    $m = $cs.GetType($t[0]).GetMethod($t[1], [System.Reflection.BindingFlags]"Instance,NonPublic,Public")
    $instructions = $getOriginal.Invoke($null, @($m, $null))
    [void]$sim.GetMethod("Transpiler").Invoke($null, @(,$instructions))
}
$simReplaced = $sim.GetField("Replaced").GetValue($null)
Write-Host ("sim probe: calls swapped " + $simReplaced + " (expected 6: + the queued actions' Execute, 2026-11-03)")
if ($simReplaced -ne 6) { $ok = $false }

# LoadProbe: LoadLevel's 5-argument overload, the 4 loops over the mods' extensions (one interface call
# each) and LoadingManager.Update's 2 MoveNext calls on the queued loading jobs.
$load = $mod.GetType("RealLight.Performance.LoadProbe")
$loadLevel = $load.GetMethod("LoadLevelTarget").Invoke($null, @())
if ($loadLevel -eq $null) { Write-Host "FAIL load probe: LoadingManager.LoadLevel(Asset, string, string, SimulationMetaData, bool) not found"; $ok = $false }
else { Write-Host ("load probe: " + $loadLevel.DeclaringType.Name + "." + $loadLevel.Name + "(" + (($loadLevel.GetParameters() | ForEach-Object { $_.ParameterType.Name }) -join ", ") + ")") }
$loops = $load.GetMethod("ModTargets").Invoke($null, @())
foreach ($m in $loops) {
    $instructions = $getOriginal.Invoke($null, @($m, $null))
    [void]$load.GetMethod("ModsTranspiler").Invoke($null, @(,$instructions))
}
$update = $cs.GetType("LoadingManager").GetMethod("Update", [System.Reflection.BindingFlags]"Instance,NonPublic,Public")
$instructions = $getOriginal.Invoke($null, @($update, $null))
[void]$load.GetMethod("QueueTranspiler").Invoke($null, @(,$instructions))
$modCalls = $load.GetField("ModCalls").GetValue($null); $queueCalls = $load.GetField("QueueCalls").GetValue($null)
Write-Host ("load probe: " + $loops.Count + " mod loops, " + $modCalls + " mod calls swapped (expected 4 and 4), " + $queueCalls + " loading-job calls (expected 2)")
if ($loops.Count -ne 4 -or $modCalls -ne 4 -or $queueCalls -ne 2) { $ok = $false }
# Each wrapper takes the interface instance then the call's arguments.
foreach ($pair in @(@("Created", "ILoadingExtension", "OnCreated"), @("LevelLoaded", "ILoadingExtension", "OnLevelLoaded"),
                    @("DataCreated", "ISerializableDataExtension", "OnCreated"), @("LoadData", "ISerializableDataExtension", "OnLoadData"))) {
    $target = $loaded["ICities"].GetType("ICities." + $pair[1]).GetMethod($pair[2])
    $wp = $load.GetMethod($pair[0]).GetParameters()
    $tp = $target.GetParameters()
    $match = $wp.Count -eq $tp.Count + 1 -and $wp[0].ParameterType.Name -eq $pair[1]
    for ($k = 0; $k -lt $tp.Count -and $match; $k++) { $match = $wp[$k + 1].ParameterType -eq $tp[$k].ParameterType }
    if (-not $match) { Write-Host "FAIL load probe: $($pair[0]) does not match $($pair[1]).$($pair[2])"; $ok = $false }
}

# PropBatcher: the drawing PropInstance.RenderInstance overloads (4) and their Graphics.DrawMesh calls (6),
# each now a call to PropBatcher.DrawMesh after loads of the prop, its colour and its objectIndex.
$batcher = $mod.GetType("RealLight.Performance.PropBatcher")
$wrapper = $batcher.GetMethod("DrawMesh")
$targets = $batcher.GetMethod("Targets").Invoke($null, @())
Write-Host ("prop batcher: " + $targets.Count + " overloads: " + (($targets | ForEach-Object { ($_.GetParameters() | ForEach-Object { $_.ParameterType.Name }) -join "," }) -join " | "))
if ($targets.Count -ne 4) { Write-Host "FAIL expected 4 drawing overloads"; $ok = $false }

$swapped = 0
foreach ($m in $targets) {
    $instructions = $getOriginal.Invoke($null, @($m, $null))
    $result = [System.Collections.Generic.List[object]]::new()
    foreach ($i in $batcher.GetMethod("Transpiler").Invoke($null, @($instructions, $m))) { $result.Add($i) }
    $parameters = $m.GetParameters()
    for ($n = 0; $n -lt $result.Count; $n++) {
        if ($result[$n].operand -ne $wrapper) { continue }
        $swapped++
        $want = @("PropInfo", "Color", "Vector4")
        for ($a = 0; $a -lt 3; $a++) {
            $load = $result[$n - 3 + $a]
            $index = switch ($load.opcode.Name) { "ldarg.0" { 0 } "ldarg.1" { 1 } "ldarg.2" { 2 } "ldarg.3" { 3 } "ldarg.s" { [int]$load.operand } default { -1 } }
            if ($index -lt 0 -or $parameters[$index].ParameterType.Name -ne $want[$a] -or ($a -eq 2 -and $parameters[$index].Name -ne "objectIndex")) {
                Write-Host "FAIL $($m.Name): load $a before the call is $($load.opcode.Name) $($load.operand), not the $($want[$a]) argument"; $ok = $false
            }
            # The form Harmony itself reads the game's ldarg.s as (MethodBodyReader: a byte operand), so it emits as theirs do.
            # (Patching for real cannot run here: Harmony's detour kills this PowerShell host, exit code 5.)
            if ($load.opcode.Name -eq "ldarg.s" -and -not ($load.operand -is [byte])) {
                Write-Host "FAIL $($m.Name): ldarg.s with a $($load.operand.GetType().Name) operand, not a byte"; $ok = $false
            }
        }
    }
}
Write-Host ("prop batcher: DrawMesh calls swapped " + $swapped + " (expected 6), Replaced " + $batcher.GetField("Replaced").GetValue($null))
if ($swapped -ne 6) { $ok = $false }

$drawMesh = $loaded["UnityEngine"].GetType("UnityEngine.Graphics").GetMethod("DrawMesh", [Type[]]@(
    $loaded["UnityEngine"].GetType("UnityEngine.Mesh"), $loaded["UnityEngine"].GetType("UnityEngine.Matrix4x4"), $loaded["UnityEngine"].GetType("UnityEngine.Material"),
    [int], $loaded["UnityEngine"].GetType("UnityEngine.Camera"), [int], $loaded["UnityEngine"].GetType("UnityEngine.MaterialPropertyBlock")))
$wp = $wrapper.GetParameters()
$dp = $drawMesh.GetParameters()
$match = $wp.Count -eq 10 -and $wrapper.ReturnType -eq [void]
for ($a = 0; $a -lt 7 -and $match; $a++) { $match = $wp[$a].ParameterType -eq $dp[$a].ParameterType }
$match = $match -and $wp[7].ParameterType.Name -eq "PropInfo" -and $wp[8].ParameterType.Name -eq "Color" -and $wp[9].ParameterType.Name -eq "Vector4"
if (-not $match) { Write-Host "FAIL PropBatcher.DrawMesh does not take DrawMesh's arguments + PropInfo, Color, Vector4"; $ok = $false }

# NetProbe: every game method it times is found (exactly one of each), and each has its prefix/postfix pair.
$net = $mod.GetType("RealLight.Performance.NetProbe")
$found = @()
foreach ($t in $net.GetMethod("Targets").Invoke($null, @())) {
    if ($t.Value -eq $null) { Write-Host "FAIL roads probe: no single $($t.Key) method"; $ok = $false; continue }
    $found += ($t.Key + "=" + $t.Value.DeclaringType.Name + "." + $t.Value.Name + "(" + $t.Value.GetParameters().Count + ")")
    foreach ($suffix in @("Prefix", "Postfix")) {
        if ($net.GetMethod($t.Key + $suffix) -eq $null) { Write-Host "FAIL roads probe: no $($t.Key)$suffix"; $ok = $false }
    }
}
Write-Host ("roads probe: " + (($found | Select-Object -Unique) -join ", "))
if ($found.Count -ne 9) { Write-Host "FAIL roads probe: expected 9 timed methods (5 + the 4 prop overloads), got $($found.Count)"; $ok = $false }

# TreeInstancer: the static 7-argument TreeInstance.RenderInstance's one Graphics.DrawMesh becomes TreeInstancer.DrawMesh
# after loads of the tree's 6 arguments; and run AFTER ForestPainter's transpiler (as Priority.Last makes it in the game),
# it takes over ForestPainter's TreeBatcher.DrawMesh as TreeInstancer.DrawMeshAfter and calls through to it.
$trees = $mod.GetType("RealLight.Performance.TreeInstancer")
$treeTarget = $trees.GetMethod("Target").Invoke($null, @())
if ($treeTarget -eq $null) { Write-Host "FAIL trees: the static 7-argument TreeInstance.RenderInstance not found"; $ok = $false }
else {
    $treeWrapper = $trees.GetMethod("DrawMesh")
    $treeAfter = $trees.GetMethod("DrawMeshAfter")
    $instructions = $getOriginal.Invoke($null, @($treeTarget, $null))
    $result = [System.Collections.Generic.List[object]]::new()
    foreach ($i in $trees.GetMethod("Transpiler").Invoke($null, @($instructions, $treeTarget))) { $result.Add($i) }
    $parameters = $treeTarget.GetParameters()
    $hits = 0
    for ($n = 0; $n -lt $result.Count; $n++) {
        if ($result[$n].operand -ne $treeWrapper) { continue }
        $hits++
        $want = @("info", "position", "scale", "brightness", "objectIndex", "disableRuined")
        for ($a = 0; $a -lt 6; $a++) {
            $load = $result[$n - 6 + $a]
            $index = switch ($load.opcode.Name) { "ldarg.0" { 0 } "ldarg.1" { 1 } "ldarg.2" { 2 } "ldarg.3" { 3 } "ldarg.s" { [int]$load.operand } default { -1 } }
            if ($index -lt 0 -or $parameters[$index].Name -ne $want[$a]) { Write-Host "FAIL trees: load $a before the call is $($load.opcode.Name) $($load.operand), not $($want[$a])"; $ok = $false }
            if ($load.opcode.Name -eq "ldarg.s" -and -not ($load.operand -is [byte])) { Write-Host "FAIL trees: ldarg.s with a non-byte operand"; $ok = $false }
        }
    }
    Write-Host ("trees: game's DrawMesh taken over " + $hits + " (expected 1), Replaced " + $trees.GetField("Replaced").GetValue($null) + ", hooked " + $trees.GetProperty("Hooked").GetValue($null, $null))
    if ($hits -ne 1) { $ok = $false }

    $wp = $treeWrapper.GetParameters()
    $match = $wp.Count -eq 13 -and $treeWrapper.ReturnType -eq [void]
    for ($a = 0; $a -lt 7 -and $match; $a++) { $match = $wp[$a].ParameterType -eq $dp[$a].ParameterType }
    if (-not $match) { Write-Host "FAIL TreeInstancer.DrawMesh does not take DrawMesh's arguments first"; $ok = $false }

    # After ForestPainter's transpiler, when its deployed DLL is there.
    $fpDll = Join-Path $env:LOCALAPPDATA "Colossal Order\Cities_Skylines\Addons\Mods\ForestPainter\ForestPainter.dll"
    if (Test-Path $fpDll) {
        $fp = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($fpDll))
        $loaded[$fp.GetName().Name] = $fp
        $fpBatcher = $fp.GetType("ForestPainter.Ground.TreeBatcher")
        $fpWrapper = $fpBatcher.GetMethod("DrawMesh")
        $codeList = [System.Collections.Generic.List``1].MakeGenericType($harmony.GetType("HarmonyLib.CodeInstruction"))
        $first = [Activator]::CreateInstance($codeList)
        foreach ($i in $fpBatcher.GetMethod("Transpile").Invoke($null, @($getOriginal.Invoke($null, @($treeTarget, $null)), $treeTarget))) { [void]$first.Add($i) }
        $fpHits = @($first | Where-Object { $_.operand -eq $fpWrapper }).Count
        $second = [System.Collections.Generic.List[object]]::new()
        foreach ($i in $trees.GetMethod("Transpiler").Invoke($null, @($first, $treeTarget))) { $second.Add($i) }
        $afterHits = @($second | Where-Object { $_.operand -eq $treeAfter }).Count
        $leftFp = @($second | Where-Object { $_.operand -eq $fpWrapper }).Count
        $hooked = $trees.GetProperty("Hooked").GetValue($null, $null)
        Write-Host ("trees after ForestPainter: its transpiler put TreeBatcher.DrawMesh " + $fpHits + " time(s); ours took it over " + $afterHits + " (expected 1), left " + $leftFp + "; hooked " + $hooked)
        if ($fpHits -ne 1 -or $afterHits -ne 1 -or $leftFp -ne 0 -or $hooked -notlike "*TreeBatcher.DrawMesh") { Write-Host "FAIL trees: the chain with ForestPainter"; $ok = $false }
        $ap = $treeAfter.GetParameters()
        $fpp = $fpWrapper.GetParameters()
        $same = $ap.Count -eq $fpp.Count
        for ($a = 0; $a -lt $ap.Count -and $same; $a++) { $same = $ap[$a].ParameterType.FullName -eq $fpp[$a].ParameterType.FullName }
        if (-not $same) { Write-Host "FAIL trees: DrawMeshAfter's arguments differ from ForestPainter's wrapper"; $ok = $false }
    }
    else {
        Write-Host "trees after ForestPainter: skipped (no deployed ForestPainter.dll)"
    }
}

# TreeLoop: its prefix's target is TreeManager.EndRenderingImpl(CameraInfo cameraInfo), the name its Prefix takes it by.
$loop = $mod.GetType("RealLight.Performance.TreeLoop")
$loopTarget = $loop.GetMethod("Target").Invoke($null, @())
$prefixParams = ($loop.GetMethod("Prefix").GetParameters() | ForEach-Object { $_.Name }) -join ","
if ($loopTarget -eq $null) { Write-Host "FAIL tree loop: TreeManager.EndRenderingImpl(CameraInfo) not found"; $ok = $false }
elseif ($loopTarget.GetParameters()[0].Name -ne "cameraInfo" -or $prefixParams -ne "__instance,cameraInfo") {
    Write-Host ("FAIL tree loop: the game's parameter is '" + $loopTarget.GetParameters()[0].Name + "', the prefix takes " + $prefixParams); $ok = $false
}
else { Write-Host "tree loop: TreeManager.EndRenderingImpl(cameraInfo) found; prefix (__instance, cameraInfo)" }

# ImtFar: the two private RenderInstance overloads IMT patches (one each) and NetManager.EndRenderingImpl,
# each with the parameter its postfix takes by name.
$imtFar = $mod.GetType("RealLight.Performance.ImtFar")
foreach ($pair in @(@("SegmentTarget", "SegmentPostfix", "segmentID"), @("NodeTarget", "NodePostfix", "nodeID"), @("EndTarget", "EndPostfix", "cameraInfo"))) {
    $target = $imtFar.GetMethod($pair[0]).Invoke($null, @())
    $postfixParams = ($imtFar.GetMethod($pair[1]).GetParameters() | ForEach-Object { $_.Name }) -join ","
    if ($target -eq $null) { Write-Host "FAIL imt far: $($pair[0]) found nothing (or more than one)"; $ok = $false; continue }
    $names = $target.GetParameters() | ForEach-Object { $_.Name }
    if ($postfixParams -ne $pair[2] -or -not ($names -contains $pair[2])) {
        Write-Host ("FAIL imt far: " + $target.DeclaringType.Name + "." + $target.Name + "(" + ($names -join ",") + ") vs " + $pair[1] + "(" + $postfixParams + ")"); $ok = $false
    }
    else { Write-Host ("imt far: " + $target.DeclaringType.Name + "." + $target.Name + "(" + ($names -join ", ") + ") <- " + $pair[1] + "(" + $postfixParams + ")") }
}

# FarBuildings (2026-12-02): its transpiler over the game's BuildingManager.EndRenderingImpl swaps the walk's 2 calls to the
# public Building.RenderInstance(CameraInfo, ushort, int) for FarBuildings.Render (same stack: ref Building first) and puts
# BeginFrame first; the methods a skipped building no longer goes through all resolve; which building AIs can skip.
$far = $mod.GetType("RealLight.Performance.FarBuildings")
$walk = $far.GetMethod("Target").Invoke($null, @())
$gameCall = $far.GetMethod("GameCall").Invoke($null, @())
$farRender = $far.GetMethod("Render")
$farBegin = $far.GetMethod("BeginFrame")
if ($walk -eq $null -or $gameCall -eq $null) { Write-Host "FAIL far buildings: EndRenderingImpl or Building.RenderInstance(3) not found"; $ok = $false }
else {
    $result = [System.Collections.Generic.List[object]]::new()
    foreach ($i in $far.GetMethod("Transpiler").Invoke($null, @(,$getOriginal.Invoke($null, @($walk, $null))))) { $result.Add($i) }
    $swapped = @($result | Where-Object { $_.operand -eq $farRender -and $_.opcode.Name -eq "call" }).Count
    $left = @($result | Where-Object { $_.operand -eq $gameCall }).Count
    $first = $result[0].operand -eq $farBegin
    Write-Host ("far buildings: the walk's calls swapped " + $swapped + " (expected 2), left " + $left + ", BeginFrame first " + $first + ", Replaced " + $far.GetField("Replaced").GetValue($null))
    if ($swapped -ne 2 -or $left -ne 0 -or -not $first) { $ok = $false }
    $rp = $farRender.GetParameters()
    $gp = $gameCall.GetParameters()
    $match = $rp.Count -eq 4 -and $rp[0].ParameterType -eq $cs.GetType("Building").MakeByRefType() -and $farRender.ReturnType -eq [void]
    for ($a = 0; $a -lt 3 -and $match; $a++) { $match = $rp[$a + 1].ParameterType -eq $gp[$a].ParameterType }
    if (-not $match) { Write-Host "FAIL far buildings: Render does not take (ref Building, the game's 3 arguments)"; $ok = $false }
    $unknown = $mod.GetType("RealLight.Performance.FarBuildingsHarmony").GetMethod("UnknownPatches", [System.Reflection.BindingFlags]"Static,Public,NonPublic").Invoke($null, @())
    if ($unknown -ne $null) { Write-Host "FAIL far buildings: $unknown"; $ok = $false } else { Write-Host "far buildings: the 6 skipped methods resolve, none patched here" }

    $five = [Type[]]@($cs.GetType("RenderManager+CameraInfo"), [uint16], $cs.GetType("Building").MakeByRefType(), [int], $cs.GetType("RenderManager+Instance").MakeByRefType())
    $common = $cs.GetType("CommonBuildingAI")
    $base = $cs.GetType("BuildingAI")
    $yes = @(); $no = @()
    try { $types = $cs.GetTypes() } catch [System.Reflection.ReflectionTypeLoadException] { $types = $_.Exception.Types }
    foreach ($t in $types) {
        if ($t -eq $null -or -not $common.IsAssignableFrom($t) -or $t.IsAbstract) { continue }
        $ri = $t.GetMethod("RenderInstance", [System.Reflection.BindingFlags]"Public,Instance", $null, $five, $null)
        $rm = $t.GetMethod("RenderMeshes", [System.Reflection.BindingFlags]"Public,Instance", $null, $five, $null)
        if ($ri.DeclaringType -eq $common -and $rm.DeclaringType -eq $base) { $yes += $t.Name } else { $no += ($t.Name + "(" + $ri.DeclaringType.Name + "/" + $rm.DeclaringType.Name + ")") }
    }
    Write-Host ("far buildings: " + $yes.Count + " building AIs can skip, " + $no.Count + " cannot: " + ($no -join ", "))
    if ($yes -notcontains "ResidentialBuildingAI" -or $yes -notcontains "OfficeBuildingAI") { Write-Host "FAIL far buildings: the zoned buildings' AIs should be able to skip"; $ok = $false }
}

# BuildingProps (2026-12-02): the 8-argument BuildingAI.RenderProps, RefreshInstance and the three game calls the look check
# captures all resolve; every patch method's parameters (other than __instance) are the target's by name and type; nothing
# else patches what it skips; which building AIs draw their own way (overrides of the prop hooks).
$bp = $mod.GetType("RealLight.Performance.BuildingProps")
$pairs = @(
    @("Target", "Prefix"), @("Target", "Postfix"), @("RefreshTarget", "RefreshPostfix"),
    @("PropCall", "CaptureProp"), @("HeightPropCall", "CaptureHeightProp"), @("TreeCall", "CaptureTree"))
$all = [System.Reflection.BindingFlags]"Static,Public,NonPublic"
foreach ($pair in $pairs) {
    $target = $bp.GetMethod($pair[0], $all).Invoke($null, @())
    $patch = $bp.GetMethod($pair[1], $all)
    if ($target -eq $null) { Write-Host "FAIL building props: $($pair[0]) found nothing"; $ok = $false; continue }
    $tp = @{}
    foreach ($p in $target.GetParameters()) { $tp[$p.Name] = $p.ParameterType }
    $bad = @()
    foreach ($p in $patch.GetParameters()) {
        if ($p.Name -eq "__instance") { if (-not $p.ParameterType.IsAssignableFrom($target.DeclaringType)) { $bad += $p.Name }; continue }
        if (-not $tp.ContainsKey($p.Name) -or $tp[$p.Name] -ne $p.ParameterType) { $bad += ($p.Name + ":" + $p.ParameterType.Name) }
    }
    if ($bad.Count -gt 0) { Write-Host ("FAIL building props: " + $pair[1] + " on " + $target.DeclaringType.Name + "." + $target.Name + " has " + ($bad -join ", ")); $ok = $false }
    else { Write-Host ("building props: " + $target.DeclaringType.Name + "." + $target.Name + "(" + $target.GetParameters().Count + ") <- " + $pair[1]) }
}
$unknownBp = $mod.GetType("RealLight.Performance.BuildingPropsHarmony").GetMethod("UnknownPatches", $all).Invoke($null, @())
if ($unknownBp -ne $null) { Write-Host "FAIL building props: $unknownBp"; $ok = $false } else { Write-Host "building props: the skipped methods resolve, none patched here" }
$baseAi = $cs.GetType("BuildingAI")
$own = @()
try { $aiTypes = $cs.GetTypes() } catch [System.Reflection.ReflectionTypeLoadException] { $aiTypes = $_.Exception.Types }
foreach ($t in $aiTypes) {
    if ($t -eq $null -or -not $baseAi.IsAssignableFrom($t) -or $t.IsAbstract) { continue }
    foreach ($n in @("GetPropRenderID", "GetPropColor", "GetEventBillboardRect")) {
        $m = $t.GetMethod($n, [System.Reflection.BindingFlags]"Public,NonPublic,Instance")
        if ($m -eq $null -or $m.DeclaringType -ne $baseAi) { $own += ($t.Name + "." + $n); break }
    }
}
Write-Host ("building props: AIs drawing their props their own way (the game's way): " + ($own -join ", "))

if ($ok) { Write-Host "ALL PASS" } else { Write-Host "FAILED"; exit 1 }
