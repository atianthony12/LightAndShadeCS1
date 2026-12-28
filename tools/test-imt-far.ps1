# Intersection Marking Tool's far fillers and street lights (RealLight\Performance\ImtFar.cs, ImtFarFillers.cs,
# ImtFarLamps.cs) outside the game, against the installed IMT:
#  - which pass draws, for every setting and failure: nothing is hidden that would not be drawn;
#  - the light mesh against the one the game's own LightEffect.PopulateGroupData writes for the same lamp, vertex by vertex;
#  - what counts as a post, the numbers a far filler is drawn by, the private-property readers on IMT's own types;
#  - every IMT member read by name. Run it after an IMT update.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-imt-far.ps1 [-Dll <path>]
param(
    [string]$Dll = (Join-Path $PSScriptRoot "..\RealLight\bin\Debug\LightAndShade.dll"),
    [string]$ImtDir = "C:\Program Files (x86)\Steam\steamapps\workshop\content\255710\2140418403"
)

$ErrorActionPreference = "Stop"
if (-not (Test-Path (Join-Path $ImtDir "IntersectionMarkingTool.dll"))) { Write-Host "SKIPPED: Intersection Marking Tool is not installed"; exit 0 }
$managed = "C:\Program Files (x86)\Steam\steamapps\common\Cities_Skylines\Cities_Data\Managed"
$libs = Join-Path $PSScriptRoot "..\libs"
$loaded = @{}
$paths = @("$managed\UnityEngine.dll", "$managed\UnityEngine.UI.dll", "$managed\ColossalManaged.dll", "$managed\ICities.dll", "$managed\Assembly-CSharp.dll",
           "$libs\CitiesHarmony.Harmony.dll", "$libs\CitiesHarmony.API.dll", (Resolve-Path $Dll).Path)
$paths += (Get-ChildItem $ImtDir -Filter *.dll | ForEach-Object { $_.FullName })
foreach ($p in $paths) {
    $a = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($p))
    if (-not $loaded.ContainsKey($a.GetName().Name)) { $loaded[$a.GetName().Name] = $a }
}
[AppDomain]::CurrentDomain.add_AssemblyResolve({ param($s, $e)
    $n = (New-Object System.Reflection.AssemblyName($e.Name)).Name
    if ($loaded.ContainsKey($n)) { return $loaded[$n] }
    return $null
})
$ls = $loaded["LightAndShade"]; $cs = $loaded["Assembly-CSharp"]; $ue = $loaded["UnityEngine"]; $imt = $loaded["IntersectionMarkingTool"]; $cf = $loaded["ColossalManaged"]
$any = [System.Reflection.BindingFlags]"Instance,Static,NonPublic,Public"
$ls.GetType("RealLight.Log").GetField("_path", $any).SetValue($null, (Join-Path $env:TEMP "test-imt-far.log"))
$fail = 0
function Check($what, [bool]$ok) { if ($ok) { Write-Host "ok   $what" } else { Write-Host "FAIL $what"; $script:fail++ } }
function Raw([type]$t) { [Runtime.Serialization.FormatterServices]::GetUninitializedObject($t) }
# Reflection takes no PowerShell wrappers.
function Plain([object[]]$list) {
    $r = New-Object object[] $list.Length
    for ($i = 0; $i -lt $list.Length; $i++) { if ($null -ne $list[$i]) { $r[$i] = $list[$i].PSObject.BaseObject } }
    return ,$r
}
function V3($x, $y, $z) { New-Object UnityEngine.Vector3([single]$x, [single]$y, [single]$z) }

# ---- the light mesh. Color.linear is the engine's: the game's method is copied with that one call left out (ours is given
# the colour already linear). A copy in a DynamicMethod, no Harmony detour: those crash Windows PowerShell here.
$lightType = $cs.GetType("LightEffect")
$populate = $lightType.GetMethods($any) | Where-Object { $_.Name -eq "PopulateGroupData" -and $_.DeclaringType -eq $lightType } | Select-Object -First 1
$src = @'
using System; using System.Collections.Generic; using System.Reflection; using System.Reflection.Emit; using HarmonyLib; using UnityEngine;
public static class Copy {
    public static Color Same(ref Color c) { return c; }
    public static DynamicMethod Of(MethodInfo original) {
        var types = new List<Type> { original.DeclaringType };
        foreach (ParameterInfo p in original.GetParameters()) types.Add(p.ParameterType);
        var copy = new DynamicMethod("copy", original.ReturnType, types.ToArray(), original.DeclaringType, true);
        ILGenerator il = copy.GetILGenerator();
        foreach (LocalVariableInfo v in original.GetMethodBody().LocalVariables) il.DeclareLocal(v.LocalType, v.IsPinned);
        MethodInfo linear = typeof(Color).GetProperty("linear").GetGetMethod();
        foreach (CodeInstruction i in PatchProcessor.GetOriginalInstructions(original, il)) {
            foreach (Label l in i.labels) il.MarkLabel(l);
            object o = i.operand;
            if (o is MethodInfo && ((MethodInfo)o).Name == "get_linear") { il.Emit(OpCodes.Call, typeof(Copy).GetMethod("Same")); Swapped++; }
            else if (o == null) il.Emit(i.opcode);
            else if (o is MethodInfo) il.Emit(i.opcode, (MethodInfo)o);
            else if (o is ConstructorInfo) il.Emit(i.opcode, (ConstructorInfo)o);
            else if (o is FieldInfo) il.Emit(i.opcode, (FieldInfo)o);
            else if (o is Type) il.Emit(i.opcode, (Type)o);
            else if (o is Label) il.Emit(i.opcode, (Label)o);
            else if (o is LocalBuilder) il.Emit(i.opcode, (short)((LocalBuilder)o).LocalIndex);
            else if (o is float) il.Emit(i.opcode, (float)o);
            else if (o is double) il.Emit(i.opcode, (double)o);
            else if (o is int) il.Emit(i.opcode, (int)o);
            else if (o is sbyte) il.Emit(i.opcode, (sbyte)o);
            else if (o is byte) il.Emit(i.opcode, (byte)o);
            else if (o is short) il.Emit(i.opcode, (short)o);
            else throw new Exception(i.opcode + " " + o.GetType());
        }
        return copy;
    }
    public static int Swapped;
}
'@
Add-Type -TypeDefinition $src -ReferencedAssemblies "$managed\UnityEngine.dll", "$libs\CitiesHarmony.Harmony.dll"
$populate = [Copy]::Of($populate)
Check "the game's PopulateGroupData copied, one colour conversion left out" ([Copy]::Swapped -eq 1)

$meshType = $ls.GetType("RealLight.Performance.ImtFarLamps+LightMesh")
$dataType = $cs.GetType("RenderGroup+MeshData")
function Set-Light($o, $name, $value) { $lightType.GetField($name, $any).SetValue($o, $value) }
$ours = [Activator]::CreateInstance($meshType, $any, $null, [object[]]@(2), $null)
$game = Raw $dataType
foreach ($f in "m_vertices", "m_normals", "m_tangents", "m_uvs", "m_uvs2", "m_uvs3", "m_colors", "m_triangles") {
    $field = $dataType.GetField($f, $any)
    $field.SetValue($game, [Array]::CreateInstance($field.FieldType.GetElementType(), $(if ($f -eq "m_triangles") { 24 } else { 12 })))
}
$origin = V3 384 0 -768
$min = V3 1e6 1e6 1e6; $max = V3 -1e6 -1e6 -1e6
$vi = 0; $ti = 0; $far = [single]0; $near = [single]0
$lamps = @(@{ at = (V3 400.5 71.25 -700); range = 25; power = 1.5; blink = 0 }, @{ at = (V3 250 12 -900.75); range = 60; power = 0.4; blink = 3 })
foreach ($lamp in $lamps) {
    $e = Raw $lightType
    Set-Light $e "m_groupLayer" 5; Set-Light $e "m_groupLayerFloating" 6
    Set-Light $e "m_lightType" ([UnityEngine.LightType]::Point)
    Set-Light $e "m_lightRange" ([single]$lamp.range); Set-Light $e "m_lightIntensity" ([single]$lamp.power)
    Set-Light $e "m_lightColor" (New-Object UnityEngine.Color(1, 0.6, 0.2, 1)); Set-Light $e "m_offRange" (New-Object UnityEngine.Vector2(0.4, 0.7))
    Set-Light $e "m_blinkType" ([Enum]::ToObject($lightType.GetField("m_blinkType", $any).FieldType, $lamp.blink))
    $args1 = Plain @($e, 5, (Raw ($cs.GetType("InstanceID"))), $lamp.at, (V3 0 -1 0), $vi, $ti, $origin, $game, $min, $max, $far, $near)
    [void]$populate.Invoke($null, $args1)
    $vi = $args1[5]; $ti = $args1[6]
    $off = $ls.GetType("RealLight.Performance.ImtFarLamps").GetMethod("OffAt", $any).Invoke($null, (Plain @($e)))
    [void]$meshType.GetMethod("Add").Invoke($ours, (Plain @($lamp.at, (V3 0 0 1), [single]100000, [single]$lamp.range, [single]$lamp.power, $off,
        [single]$lamp.blink, (New-Object UnityEngine.Color(1, 0.6, 0.2, 0)), $origin)))
}
Check "the game wrote 2 lamps (12 vertices, 24 indices)" ($vi -eq 12 -and $ti -eq 24)
$pairs = @{ Vertices = "m_vertices"; Normals = "m_normals"; Tangents = "m_tangents"; Uv = "m_uvs"; Uv2 = "m_uvs2"; Uv3 = "m_uvs3"; Colors = "m_colors"; Triangles = "m_triangles" }
foreach ($k in $pairs.Keys) {
    $a = $meshType.GetField($k, $any).GetValue($ours); $b = $dataType.GetField($pairs[$k], $any).GetValue($game)
    $same = $a.Length -eq $b.Length
    for ($i = 0; $i -lt $a.Length -and $same; $i++) { $same = $a[$i].Equals($b[$i]) }
    Check "light mesh $k as the game's" $same
}

# ---- which pass draws what the game did not ask IMT for: the whole table, and never hide what cannot be redrawn
$far = $ls.GetType("RealLight.Performance.ImtFar"); $gate = $ls.GetType("RealLight.Performance.DetailGate"); $fillers = $ls.GetType("RealLight.Performance.ImtFarFillers")
$choose = $far.GetMethod("Choose", $any)
function Choose($distances, $wanted, $hooked, $able, $pass = $true) {
    $a = New-Object object[] 6; $a[0] = $distances; $a[1] = $wanted; $a[2] = $pass; $a[3] = $hooked; $a[4] = $able; $a[5] = $false
    $p = $choose.Invoke($null, $a); return "$p, limit $($a[5])"
}
foreach ($c in @(
    @($false, $true, $true, $true, "None, limit False", "Game default: nothing, whatever the switch says"),
    @($false, $true, $true, $false, "None, limit False", "Game default, IMT unknown: nothing"),
    @($false, $false, $true, $true, "None, limit False", "Game default, off"),
    @($true, $true, $true, $true, "Fillers, limit True", "a distance, on: fillers and street lights"),
    @($true, $false, $true, $true, "None, limit True", "a distance, off: nothing past it"),
    @($true, $false, $true, $false, "None, limit True", "a distance, off, IMT's fillers unknown: nothing was wanted"),
    @($true, $true, $true, $false, "Whole, limit False", "a distance, on, but an error or an unknown IMT: IMT draws all of it"),
    @($true, $true, $false, $true, "Whole, limit False", "a distance, on, IMT's Render not hooked"),
    @($true, $false, $false, $true, "None, limit False", "a distance, off, IMT's Render not hooked"))) {
    $got = Choose $c[0] $c[1] $c[2] $c[3]
    Check "pass: $($c[5]) ($got)" ($got -eq $c[4])
}

Check "pass: the far pass itself not hooked, but wanted: nothing is left out" ((Choose $true $true $true $true $false) -eq "None, limit False")
Check "pass: not hooked and not wanted: left out" ((Choose $true $false $true $true $false) -eq "None, limit True")

# ---- IMT's Marking.Render, through our prefix
$passType = $far.GetNestedType("Pass", $any); $data = Raw ($cs.GetType("RenderManager+Instance")); $prefix = $far.GetMethod("RenderPrefix", $any)
function Set-Static($type, $name, $value) { $type.GetField($name, $any).SetValue($null, $value) }
Set-Static $gate "_limits" ($ls.GetType("RealLight.Performance.DetailDistance").GetMethod("Of").Invoke($null, @(2)))
$ls.GetType("RealLight.Performance.FarMeshes").GetProperty("Active", $any).SetValue($null, $true, $null)
Set-Static $gate "_inRoad" $true; Set-Static $gate "_roadDistance" ([single]900)
Set-Static $far "_now" ([Enum]::Parse($passType, "None"))
$imtMarking = Raw ($imt.GetType("IMT.Manager.NodeMarking"))
function Drawn { $prefix.Invoke($null, (Plain @($imtMarking, $data))) }
Set-Static $far "_limits" $false
Check "no limit in force: IMT draws" (Drawn)
Set-Static $far "_limits" $true
Check "past the limit, nothing wanted there: left out" (-not (Drawn))
Set-Static $far "_now" ([Enum]::Parse($passType, "Fillers"))
Check "past the limit, but no record of it yet: IMT draws" (Drawn)
$record = Raw ($ls.GetType("RealLight.Performance.ImtFarFillers+Record")); $record.GetType().GetField("Marking").SetValue($record, $imtMarking)
$by = $fillers.GetField("ByMarking", $any).GetValue($null)
$by.GetType().GetMethod("Add").Invoke($by, (Plain @($imtMarking, $record))) | Out-Null
Check "with a record: left out" (-not (Drawn))
$priming = $fillers.GetProperty("Priming", $any)
$priming.SetValue($null, $true, $null); Check "but calculated when asked to" (Drawn); $priming.SetValue($null, $false, $null)
$render = $imt.GetType("IMT.Manager.Marking").GetMethod("Render", [System.Reflection.BindingFlags]"Instance,Public", $null, [Type[]]@($cs.GetType("RenderManager+CameraInfo"), $cs.GetType("RenderManager+Instance").MakeByRefType()), $null)
Check "the prefix fits IMT's method (its parameter is called data, it returns a bool)" ($prefix.ReturnType -eq [bool] -and $prefix.GetParameters()[1].Name -eq "data" -and $render.GetParameters()[1].Name -eq "data")
Set-Static $gate "_inRoad" $false; $ls.GetType("RealLight.Performance.FarMeshes").GetProperty("Active", $any).SetValue($null, $false, $null)

# ---- an error in the pass: not able for this city, able again in the next
Set-Static $fillers "_known" $true
$able = $fillers.GetProperty("Able", $any)
Check "able" $able.GetValue($null, $null)
Set-Static $fillers "_failed" $true
Check "not after an error" (-not $able.GetValue($null, $null))
Set-Static $fillers "_known" $false; Set-Static $fillers "_failed" $false

# ---- what is a post. Bottom and top of the meshes, read from the Workshop files 2026-12-25.
$lampsType = $ls.GetType("RealLight.Performance.ImtFarLamps")
$ground = $lampsType.GetMethod("IsGround", $any); $stands = $lampsType.GetMethod("Stands", $any)
function Is-Ground($decal, $marker, $shader) { $ground.Invoke($null, [object[]]@([bool]$decal, [bool]$marker, [string]$shader)) }
function Is-Standing($bottom, $top) { $stands.Invoke($null, [object[]]@([single]$bottom, [single]$top)) }
foreach ($s in "Custom/Net/RoadBridge", "Custom/Net/Road", "Custom/Net/TrainBridge") { Check "Ploppable Asphalt's $s is ground" (Is-Ground $false $false $s) }
Check "decals and markers are ground" ((Is-Ground $true $false "Custom/Props/Decal/Blend") -and (Is-Ground $false $true ""))
Check "a lamp's shader is not" (-not (Is-Ground $false $false "Custom/Props/Prop/Default") -and -not (Is-Ground $false $false ""))
foreach ($m in @(-4, 4), @(-8, 8), @(-16, 16), @(0, 0)) { Check "a surface $($m[0])..$($m[1]) m does not stand" (-not (Is-Standing $m[0] $m[1])) }
foreach ($m in @(-0.13, 12.8), @(-0.08, 6.86), @(0, 10.36), @(0, 9.49)) { Check "a post $($m[0])..$($m[1]) m stands" (Is-Standing $m[0] $m[1]) }

# ---- a far filler's numbers
$height = $ls.GetType("RealLight.Performance.ImtDecals").GetMethod("FarHeight", $any); $covered = $fillers.GetMethod("Covered", $any)
function Box-Height($h, $d, $a) { $height.Invoke($null, [object[]]@([single]$h, [single]$d, [single]$a, [single](2 * [Math]::Tan([Math]::PI / 12) / 2160))) }
Check "box: 3 m near, taller far, at most 8 m more" ((Box-Height 1 200 10) -eq 3 -and (Box-Height 1 4000 10) -gt 4 -and (Box-Height 1 4000 10) -lt 9 -and [Math]::Abs((Box-Height 1 90000 10) - 9) -lt 0.001 -and (Box-Height 12 200 10) -ge 12)
function V4($x, $y, $z, $w) { New-Object UnityEngine.Vector4([single]$x, [single]$y, [single]$z, [single]$w) }
$size = V4 10 1 20 0
$square = [UnityEngine.Vector4[]]@((V4 0 0 1 0), (V4 1 1 0 1)); $triangle = [UnityEngine.Vector4[]]@((V4 0 0 1 0), (V4 1 1 1 1))
Check "covered: whole box, half of it, no points" ([Math]::Abs($covered.Invoke($null, (Plain @($square, $size))) - 200) -lt 0.01 -and [Math]::Abs($covered.Invoke($null, (Plain @($triangle, $size))) - 100) -lt 0.01 -and
    $covered.Invoke($null, (Plain @([UnityEngine.Vector4[]]@(), $size))) -eq 200)

# ---- the readers on IMT's own markings
$node = Raw ($imt.GetType("IMT.Manager.NodeMarking")); $base = $imt.GetType("IMT.Manager.Marking")
$find = $far.GetMethod("FindProperty", $any); $getter = $fillers.GetMethod("Getter", $any)
$need = $find.Invoke($null, @($base, "NeedRecalculateRenderData")); $render = $find.Invoke($null, @($base, "RenderData"))
$readNeed = $getter.MakeGenericMethod([bool]).Invoke($null, @($need)); $readData = $getter.MakeGenericMethod([object]).Invoke($null, @($render))
Check "NeedRecalculateRenderData, RenderData of a bare marking" (-not $readNeed.Invoke($node) -and $readData.Invoke($node) -eq $null)
$made = [Activator]::CreateInstance($imt.GetType("IMT.Utilities.MarkingRenderData"))
$need.GetSetMethod($true).Invoke($node, @($true)) | Out-Null; $render.GetSetMethod($true).Invoke($node, (Plain @($made))) | Out-Null
Check "and once IMT has set them" ($readNeed.Invoke($node) -and [object]::ReferenceEquals($readData.Invoke($node), $made))
Check "RenderData can be looked into by type, as ImtFarLamps.Read does" ($made -is [System.Collections.IDictionary])

# ---- every member of IMT read by name (ImtFar, ImtFarFillers, ImtFarLamps): there, of the type the code casts it to
$inst = [System.Reflection.BindingFlags]"Instance,NonPublic,Public"
$stat = [System.Reflection.BindingFlags]"Static,NonPublic,Public"
function Ok($what) { Write-Host "ok   $what" }
function Bad($what) { Write-Host "FAIL $what"; $script:fail++ }
function T($asm, $name) { $t = $asm.GetType($name); if ($t -eq $null) { Bad "type $name"; return $null }; Ok "type $name"; return $t }
function Prop($t, $name, $flags, $type) {
    if ($t -eq $null) { return $null }
    for ($x = $t; $x -ne $null; $x = $x.BaseType) {
        $p = $x.GetProperty($name, $flags -bor [System.Reflection.BindingFlags]::DeclaredOnly)
        if ($p -ne $null) {
            if ($type -ne $null -and -not $type.IsAssignableFrom($p.PropertyType) -and $p.PropertyType -ne $type) { Bad "$($t.Name).$name is $($p.PropertyType), wanted $type"; return $p }
            Ok "$($t.Name).$name ($($p.PropertyType.Name))"; return $p
        }
    }
    Bad "$($t.Name).$name not found"; return $null
}
function Field($t, $name, $type) {
    if ($t -eq $null) { return $null }
    $f = $t.GetField($name, $inst)
    if ($f -eq $null) { Bad "$($t.Name).$name field not found"; return $null }
    if ($type -ne $null -and $f.FieldType -ne $type -and -not $type.IsAssignableFrom($f.FieldType)) { Bad "$($t.Name).$name is $($f.FieldType), wanted $type"; return $f }
    Ok "$($t.Name).$name ($($f.FieldType.Name))"; return $f
}
function Id($t, $name) {
    if ($t -eq $null) { return }
    $f = $t.GetField($name, $stat)
    if ($f -eq $null -or $f.FieldType -ne [int]) { Bad "$($t.Name).$name static int"; return }
    Ok "$($t.Name).$name (static int)"
}

$v3 = $ue.GetType("UnityEngine.Vector3"); $v4 = $ue.GetType("UnityEngine.Vector4"); $q = $ue.GetType("UnityEngine.Quaternion")
$col = $ue.GetType("UnityEngine.Color"); $mat = $ue.GetType("UnityEngine.Material"); $mesh = $ue.GetType("UnityEngine.Mesh"); $t2d = $ue.GetType("UnityEngine.Texture2D")
$cam = $cs.GetType("RenderManager+CameraInfo"); $instT = $cs.GetType("RenderManager+Instance")

$singleton = T $imt "ModsCommon.SingletonManager``1"
$settings = T $imt "IMT.Settings"
Prop $settings "RenderDistance" $stat ($cf.GetType("ColossalFramework.SavedFloat")) | Out-Null
foreach ($m in "IMT.Manager.NodeMarkingManager", "IMT.Manager.SegmentMarkingManager") {
    $mt = T $imt $m
    if ($mt -ne $null -and $singleton -ne $null) {
        $closed = $singleton.MakeGenericType($mt)
        Prop $closed "Exist" ([System.Reflection.BindingFlags]"Static,Public") ([bool]) | Out-Null
        Prop $closed "Instance" ([System.Reflection.BindingFlags]"Static,Public") $null | Out-Null
        Prop $mt "Markings" $inst ([System.Collections.IDictionary]) | Out-Null
        $r = $mt.GetMethod("Render", [System.Reflection.BindingFlags]"Instance,Public", $null, [Type[]]@($cam, [uint16], $instT.MakeByRefType()), $null)
        if ($r -ne $null) { Ok "$($mt.Name).Render(cameraInfo, ushort, ref Instance)" } else { Bad "$($mt.Name).Render(cameraInfo, ushort, ref Instance)" }
    }
}

$marking = T $imt "IMT.Manager.Marking"
Prop $marking "Fillers" ([System.Reflection.BindingFlags]"Instance,Public") ([System.Collections.IEnumerable]) | Out-Null
Prop $marking "RenderData" $inst $null | Out-Null
Prop $marking "NeedRecalculateRenderData" $inst ([bool]) | Out-Null
$filler = T $imt "IMT.Manager.MarkingFiller"
Prop $filler "StyleData" ([System.Reflection.BindingFlags]"Instance,Public") ([System.Collections.IList]) | Out-Null
$style = Prop $filler "Style" ([System.Reflection.BindingFlags]"Instance,Public") $null
if ($style -ne $null) { Prop $style.PropertyType "Value" ([System.Reflection.BindingFlags]"Instance,Public") $null | Out-Null }
foreach ($s in "IMT.Manager.StripeFillerStyle", "IMT.Manager.GridFillerStyle", "IMT.Manager.ChevronFillerStyle") { T $imt $s | Out-Null }

$decal = T $imt "IMT.Utilities.DecalData"
Prop $decal "LOD" $inst $null | Out-Null
Field $decal "material" $mat | Out-Null
$tex = Field $decal "textureData" $null
Field $decal "position" $v3 | Out-Null
Field $decal "rotation" $q | Out-Null
Field $decal "color" $col | Out-Null
Field $decal "size" $v4 | Out-Null
Field $decal "points" ($v4.MakeArrayType()) | Out-Null
$eff = Field $decal "effectData" $null
if ($tex -ne $null) { Field $tex.FieldType "mainTexture" $t2d | Out-Null; Field $tex.FieldType "alphaTexture" $t2d | Out-Null; Field $tex.FieldType "tiling" $v4 | Out-Null }
if ($eff -ne $null) {
    Field $eff.FieldType "cracksDensity" ([single]) | Out-Null; Field $eff.FieldType "cracksTiling" $v4 | Out-Null
    Field $eff.FieldType "voidDensity" ([single]) | Out-Null; Field $eff.FieldType "voidTiling" $v4 | Out-Null; Field $eff.FieldType "texture" ([single]) | Out-Null
}
foreach ($n in "mainTexId", "alphaTexId", "colorId", "sizeId", "tilingId", "pointsId", "cracksDensityId", "cracksTilingId", "voidDensityId", "voidTilingId", "textureDensityId") { Id $decal $n }

$fm = T $imt "IMT.Utilities.FillerMeshData"
Prop $fm "LOD" $inst $null | Out-Null
$datas = Prop $fm "Datas" $inst $null
Prop $fm "Position" $inst $v3 | Out-Null
if ($datas -ne $null) {
    $part = $datas.PropertyType.GetElementType()
    Field $part "mesh" $mesh | Out-Null; Field $part "color" $col | Out-Null
    $pt = Field $part "textureData" $null
    if ($pt -ne $null) { Field $pt.FieldType "mainTexture" $t2d | Out-Null; Field $pt.FieldType "tiling" $v4 | Out-Null }
}
foreach ($n in "mainTexId", "colorId", "tilingId") { Id $fm $n }

# ImtFarLamps.LookUp: IMT's props.
$prop = T $imt "IMT.Utilities.MarkingPropData"
Prop $prop "Info" $inst ($cs.GetType("PropInfo")) | Out-Null
$items = Prop $prop "Items" $inst ([Array])
if ($items -ne $null) {
    $item = $items.PropertyType.GetElementType()
    Field $item "position" $v3 | Out-Null
    foreach ($n in "absoluteAngle", "angle", "scale") { Field $item $n ([single]) | Out-Null }
    Field $item "color" ($ue.GetType("UnityEngine.Color32")) | Out-Null
}
$lodType = T $imt "IMT.Utilities.MarkingLODType"
if ($lodType -ne $null) { if ([Enum]::GetNames($lodType) -contains "Prop") { Ok "MarkingLODType.Prop" } else { Bad "MarkingLODType.Prop" } }
$run = $marking.GetMethod("Render", [System.Reflection.BindingFlags]"Instance,Public", $null, [Type[]]@($cs.GetType("RenderManager+CameraInfo"), $cs.GetType("RenderManager+Instance").MakeByRefType()), $null)
if ($run -ne $null -and !$run.IsVirtual -and $run.GetParameters()[1].Name -eq "data") { Ok "Marking.Render(cameraInfo, ref data), one body for nodes and segments" } else { Bad "Marking.Render(cameraInfo, ref data)" }

$helper = T $imt "IMT.Utilities.RenderHelper"
Prop $helper "DecalMesh" $stat $mesh | Out-Null
Prop $helper "RoadLayer" $stat ([int]) | Out-Null
Prop $helper "MaterialLib" $stat ([System.Collections.IDictionary]) | Out-Null
$mtype = T $imt "IMT.Utilities.MaterialType"
if ($mtype -ne $null) { if ([Enum]::GetNames($mtype) -contains "FillerTexture") { Ok "MaterialType.FillerTexture" } else { Bad "MaterialType.FillerTexture" } }
$lod = T $imt "IMT.Utilities.MarkingLOD"
if ($lod -ne $null) {
    $want = @{ NoLOD = 1; LOD0 = 2; LOD1 = 4 }
    foreach ($k in $want.Keys) { $v = [int][Enum]::Parse($lod, $k); if ($v -eq $want[$k]) { Ok "MarkingLOD.$k = $v" } else { Bad "MarkingLOD.$k = $v, the code takes $($want[$k])" } }
}


if ($fail -eq 0) { Write-Host "ALL PASS" } else { Write-Host "$fail FAILED"; exit 1 }
