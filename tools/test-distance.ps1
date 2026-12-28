# The full detail distance (RealLight\Performance\DetailDistance.cs, FarMeshes.cs, DetailGate.cs), outside the game: the presets
# and how the settings agree, the rules that draw every road and building exactly once, the hooks on the game's own code.
# No city, no settings file; the mod's log goes to a scratch file.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-distance.ps1 [-Dll <path>]
param([string]$Dll = (Join-Path $PSScriptRoot '..\RealLight\bin\Debug\LightAndShade.dll'))
$ErrorActionPreference = 'Stop'
$managed = 'C:\Program Files (x86)\Steam\steamapps\common\Cities_Skylines\Cities_Data\Managed'
foreach ($name in 'UnityEngine','ColossalManaged','ICities','Assembly-CSharp') {
    [void][Reflection.Assembly]::LoadFrom("$managed\$name.dll")
}
[void][Reflection.Assembly]::LoadFrom("$PSScriptRoot\..\libs\CitiesHarmony.Harmony.dll")
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path $Dll).Path)
$all = [Reflection.BindingFlags]'Public,NonPublic,Static,Instance'
$assembly.GetType('RealLight.Log').GetField('_path',$all).SetValue($null,(Join-Path $env:TEMP 'test-distance.log'))
$checks = 0
function Check([bool]$condition, [string]$message) {
    if (!$condition) { throw "FAIL $message" }
    $script:checks++
}

# ---- the presets (the values the author played with) and their names
$rule = $assembly.GetType('RealLight.Performance.DetailDistance')
$want = @{ 0 = '1000 1000 1000 4000'; 1 = '1000 750 300 4000'; 2 = '750 500 200 4000'; 3 = '400 400 150 2500' }
foreach ($p in 0..3) {
    $l = $rule::Of($p)
    Check ("$($l.Buildings) $($l.Roads) $($l.Markings) $($l.Far)" -eq $want[$p]) "preset $p"
    Check ($rule::Named($l.Buildings,$l.Roads,$l.Markings) -eq $p) "preset $p by its distances"
    Check (!$l.HidesMarking($l.Markings) -and $l.HidesMarking($l.Markings + 1)) "preset $p, the markings' edge"
}
Check ($rule::Named(750,500,250) -eq 4 -and $rule::Named(1000,1000,950) -eq 4) 'anything else is Custom'
$short = $rule::Of(3); $short.Markings = 1000
Check ($short.HidesMarking(401) -and !$short.HidesMarking(400)) 'markings end with their road'

# ---- the shadow cascades: never more than the player's own, Game default changes nothing
$budget = $assembly.GetType('RealLight.Performance.ShadowBudget')
foreach ($c in @(4,0,0,4), @(4,0,2,2), @(4,2,0,2), @(4,2,2,2), @(2,0,2,2), @(1,0,2,1), @(1,2,0,1), @(0,0,2,0), @(2,0,0,2)) {
    Check ($budget::Cascades($c[0],$c[1],$c[2]) -eq $c[3]) "cascades: own $($c[0]), culling $($c[1]), row $($c[2])"
}
Check ($rule::Distance(950,140) -eq 140 -and $rule::Distance(140,950) -eq 140 -and $rule::Distance(950,301) -eq 950) 'near the point looked at'

# ---- the settings: the choice and the sliders agree
$settings = $assembly.GetType('RealLight.Settings'); $defaults = $assembly.GetType('RealLight.Settings+Defaults')
$types = @{ DetailDistance = 'IntSetting'; DetailBuildings = 'FloatSetting'; DetailRoads = 'FloatSetting'; DetailMarkings = 'FloatSetting' }
$set = @{}
foreach ($n in $types.Keys) {
    $value = $defaults.GetField($n,$all).GetRawConstantValue()
    $set[$n] = [Activator]::CreateInstance($assembly.GetType("RealLight.$($types[$n])"), [object[]]@($n,$value))
    [void]$settings.GetProperty($n,$all).GetSetMethod($true).Invoke($null,@($set[$n]))
}
function Now { "$($set.DetailDistance.value): $($set.DetailBuildings.value) $($set.DetailRoads.value) $($set.DetailMarkings.value)" }
Check ((Now) -eq '0: 1000 1000 1000' -and !$rule::Align($true) -and (Now) -eq '0: 1000 1000 1000') 'a file from before it: Game default'
$set.DetailDistance.value = 2
Check ($rule::Align($false) -and (Now) -eq '2: 750 500 200') 'a preset named alone sets its distances'
$set.DetailRoads.value = 600; $rule::Sync()
Check ((Now) -eq '4: 750 600 200') 'a slider moved is Custom'
Check (!$rule::Align($false) -and (Now) -eq '4: 750 600 200') 'Custom is kept by a load'
$rule::Apply(); Check ((Now) -eq '4: 750 600 200') 'picking Custom changes nothing'
$set.DetailDistance.value = 3; Check ($rule::Align($false) -and (Now) -eq '3: 400 400 150') 'a preset wins over the sliders beside it in a file'
$set.DetailRoads.value = 500; $set.DetailBuildings.value = 750; $set.DetailMarkings.value = 200
Check ($rule::Align($true) -and (Now) -eq '2: 750 500 200') 'no choice in the file: named by the sliders'
$set.DetailDistance.value = 99; [void]$rule::Align($false); Check ((Now) -eq '2: 750 500 200') 'a number unknown here: by the sliders'
$set.DetailDistance.value = 0; $rule::Apply(); Check ((Now) -eq '0: 1000 1000 1000') 'back to Game default'

# ---- the hooks, on the game's own code
$gate = $assembly.GetType('RealLight.Performance.DetailGate')
$buildings = $assembly.GetType('RealLight.Performance.FarBuildings')
Check ($gate.GetMethod('GroupTarget').Invoke($null,@()).ReturnType -eq [bool] -and $null -ne $gate.GetMethod('MeshesTarget').Invoke($null,@())) 'RenderGroup.Render(CameraInfo) and BuildingAI.RenderMeshes'
function Walk($type) {
    $method = $type.GetMethod('EndRenderingImpl',[Reflection.BindingFlags]'Public,NonPublic,Instance,DeclaredOnly')
    $il = (New-Object Reflection.Emit.DynamicMethod('scratch',[void],[Type]::EmptyTypes)).GetILGenerator()
    $read = [HarmonyLib.PatchProcessor].GetMethod("GetOriginalInstructions",[Type[]]@([Reflection.MethodBase],[Reflection.Emit.ILGenerator]))
    ,$read.Invoke($null,[object[]]@($method,$il))
}
Check (!$gate::Hooked) 'nothing patched: grey'
[void]$gate::Transpiler((Walk ([NetManager])))
$null = @($buildings::Transpiler((Walk ([BuildingManager]))))
Check ($gate.GetField('_segmentCalls',$all).GetValue($null) -eq 1 -and $gate.GetField('_nodeCalls',$all).GetValue($null) -eq 1 -and $buildings::Replaced -eq 2) $gate::Calls()
$loop = $assembly.GetType('RealLight.Performance.RenderLoop')
foreach ($missing in 'Patched','loop','_nodeCalls','_segmentCalls','none') {
    $gate.GetField('Patched').SetValue($null,$missing -ne 'Patched'); $loop.GetField('Hooked').SetValue($null,$missing -ne 'loop')
    foreach ($n in '_segmentCalls','_nodeCalls') { $gate.GetField($n,$all).SetValue($null,[int]($missing -ne $n)) }
    $set.DetailDistance.value = 2
    Check ($gate::Hooked -eq ($missing -eq 'none') -and $rule::On -eq ($missing -eq 'none')) "a hook missing ($missing): grey, nothing limited"
}
$set.DetailDistance.value = 0
Check (!$rule::On) 'Game default is off with every hook in'

# ---- Far meshes: the rules, every combination. Bits: road 1, prop 2, tree 4, icon 8, building 16, pipe 32.
$far = $assembly.GetType('RealLight.Performance.FarMeshes')
Check (!$far::HandsOver(450,400,$false) -and $far::HandsOver(451,400,$false)) 'handover'
Check ($far::HandsOver(401,400,$true) -and !$far::HandsOver(400,400,$true)) 'back at the limit'
foreach ($mask in 0..63) { foreach ($flags in 0..7) {
    $noLod = ($flags -band 1) -ne 0; $long = ($flags -band 2) -ne 0; $icon = ($flags -band 4) -ne 0
    $got = $far::NetMask($mask,1,6,1,4,8,$noLod,$long,$icon)
    $inMerged = ($mask -band 1) -eq 0
    if (!$inMerged) { Check ($got -eq $mask) "road cell drawn as the game does $mask" }
    else {
        # The road itself: by the merged mesh, or by us when that has nothing of it. Never both, never neither.
        Check ((($got -band 1) -ne 0) -eq $noLod) "road drawn once $mask $flags"
        Check (($got -band 4) -eq ($mask -band 4)) "street trees kept $mask $flags"
        if ($icon) { Check (($got -band 8) -eq ($mask -band 8)) "icon kept $mask" }
        if ($long) { Check (($got -band 2) -eq ($mask -band 2)) "far props kept $mask" }
    }
    Check ($far::NetMask($mask,32,6,1,4,8,$noLod,$long,$icon) -eq $mask) 'other networks untouched'
} }
# The game's two building walks over one cell: the first while anything is drawn one by one, with every rendered layer;
# the second with the rest, over the buildings that are not in the merged mesh.
foreach ($left in 0,2,4,8,16,18,26) { foreach ($group in $true,$false) { foreach ($extra in $true,$false) {
    $rendered = 30; $merged = ($left -band 16) -eq 0
    $meshes = if ($merged -and $group) { 1 } else { 0 }; $extras = 0
    $calls = @()
    if ($left -ne 0) { $calls += $rendered }
    if (!$group) { $calls += ($rendered -band -bnot $left) }
    foreach ($call in $calls) {
        if (($call -band 16) -eq 0) { continue } # Building.RenderInstance's own layer test
        $part = $far::BuildingPart($merged,$group,(($call -band $left) -eq 0),$extra)
        if ($part -eq 0) { $meshes++; $extras++ }
        if ($part -eq 2) { $extras++ }
    }
    Check ($meshes -eq 1) "building drawn once: left $left group $group extra $extra = $meshes"
    if ($extra -and $left -ne 0) { Check ($extras -eq 1) "extras once: left $left group $group = $extras" }
} } }
# The hook itself on cells made by hand (RenderGroup's constructor needs the engine).
$all = [Reflection.BindingFlags]'Public,NonPublic,Static,Instance'
function New-Raw([type]$t) { [Runtime.Serialization.FormatterServices]::GetUninitializedObject($t) }
function Set-Far($name,$value) { $far.GetField($name,$all).SetValue($null,$value) }
$meshLayer = [RenderGroup].GetNestedType('MeshLayer'); $wrapper = [RenderGroup].GetNestedType('MeshWrapper')
$pointer = [UnityEngine.Object].GetField('m_CachedPtr',$all)
function New-Layer($bit,$near,$far2,$hasMesh,$next) {
    $l = New-Raw $meshLayer; $l.m_layer = $bit
    $bounds = New-Object UnityEngine.Bounds
    $bounds.SetMinMax((New-Object UnityEngine.Vector3($near,0,-50)),(New-Object UnityEngine.Vector3($far2,20,50)))
    $l.m_bounds = $bounds
    if ($hasMesh) { $w = New-Raw $wrapper; $m = New-Raw ([UnityEngine.Mesh]); $pointer.SetValue($m,[IntPtr]1); $w.m_mesh = $m; $l.m_mesh = $w }
    $l.m_nextLayer = $next
    $l
}
$camera = New-Raw ([RenderManager].GetNestedType('CameraInfo'))
$camera.m_position = New-Object UnityEngine.Vector3(0,0,0)
$far::Reset()
Set-Far '_road' 1; Set-Far '_nets' 65; Set-Far '_building' 16; Set-Far '_tree' 4; Set-Far '_notify' 8
Set-Far '_netLimit' ([single]400); Set-Far '_buildingLimit' ([single]400); Set-Far '_loop' 1
function Test-Cell($near,$start,$roadMesh,$wires,$focusX) {
    $g = New-Raw ([RenderGroup]); $g.m_x = 22; $g.m_z = 22
    $next = New-Layer 4 $near ($near+384) $true $null
    if ($wires) { $next = New-Layer 6 ($near+300) ($near+384) $false $next }
    $g.m_layers = New-Layer 0 $near ($near+384) $roadMesh $next
    $g.m_layersRendered = 95; $g.m_instanceMask = $start
    Set-Far '_focus' (New-Object UnityEngine.Vector3($focusX,0,0))
    $far::AfterGroup($g,$camera)
    $g.m_instanceMask
}
$on = $far.GetProperty('Active',$all)
$on.SetValue($null,$false,$null)
Check ((Test-Cell 800 91 $true $true -9999) -eq 91) 'off leaves the mask alone'
$on.SetValue($null,$true,$null)
Check ((Test-Cell 300 91 $true $true -9999) -eq 91) 'near cell stays detailed'
Check ((Test-Cell 500 91 $true $true -9999) -eq 10) 'roads, wires and buildings handed over, props and icons left'
Check ((Test-Cell 420 91 $true $true -9999) -eq 10) 'stays over inside the buffer'
Check ((Test-Cell 390 91 $true $true -9999) -eq 91) 'back inside the limit'
Check ((Test-Cell 420 91 $true $true -9999) -eq 91) 'not over until past the buffer'
Check ((Test-Cell 900 91 $true $true 1000) -eq 91) 'the point looked at keeps its detail'
Check ((Test-Cell 500 95 $true $true -9999) -eq 30) 'buildings wait for the trees, roads do not'
Check ((Test-Cell 500 91 $false $true -9999) -band 65) 'no merged road, no handover'
foreach ($start in 0..95) {
    $mask = Test-Cell 500 $start $true $true -9999
    Check (($mask -band -bnot $start) -eq 0) "never sets a bit $start"
}
foreach ($pos in -8000,-385,-1,0,1,383,384,8000) {
    $grid = [Math]::Floor([Math]::Truncate($pos/64+135)/6)
    Check ($far::Cell([single]$pos) -eq $grid -and $far::Cell([single]$pos) -eq [Math]::Truncate($pos/384+22.5)) "cell of $pos"
}
$far::Reset()
Check (!$far::Active) 'reset'

# ---- markings: by the road being drawn, else by their own place; not at all with the distances off
$gate.GetField('_limits',$all).SetValue($null,$rule::Of(2))
$gate.GetField('_eye',$all).SetValue($null,(New-Object UnityEngine.Vector3(0,0,0))); $gate.GetField('_focus',$all).SetValue($null,(New-Object UnityEngine.Vector3(0,0,5000)))
$near = New-Object UnityEngine.Vector3(100,0,0); $away = New-Object UnityEngine.Vector3(900,0,0); $seen = New-Object UnityEngine.Vector3(0,0,5100)
$on.SetValue($null,$true,$null)
Check (!$gate::HidesMarking($near) -and $gate::HidesMarking($away) -and !$gate::HidesMarking($seen)) 'a marking by its own place'
$gate.GetField('_inRoad',$all).SetValue($null,$true); $gate.GetField('_roadDistance',$all).SetValue($null,[single]900)
Check ($gate::HidesMarking($near)) 'and by its road'
$gate.GetField('_roadDistance',$all).SetValue($null,[single]50)
Check (!$gate::HidesMarking($away)) 'near road'
$on.SetValue($null,$false,$null)
$gate.GetField('_roadDistance',$all).SetValue($null,[single]900)
Check (!$gate::HidesMarking($away)) 'off: nothing hidden'
Check ($gate::MeshesPrefix()) 'meshes are drawn'
$gate.GetField('_meshesMerged',$all).SetValue($null,$true); Check (!$gate::MeshesPrefix()) 'but not a merged building''s'

Write-Host "distance: ALL PASS ($checks checks)"
