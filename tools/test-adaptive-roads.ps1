# Adaptive Roads' runaway count (RealLight\Performance\AdaptiveRoadsGuard.cs) on the INSTALLED mod, under Unity 5.6's own mono
# with the game's Harmony: the count it caps is found, still gives the same number for every node and every index, and the
# number that froze frames on 2026-12-27 (66 542 250, a leftover 0.9596 on the stack) takes no time any more. A few seconds.
# Run it after an Adaptive Roads update.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-adaptive-roads.ps1 [-Dll <path>]
param(
    [string]$Dll = (Join-Path $PSScriptRoot "..\RealLight\bin\Debug\LightAndShade.dll"),
    [string]$AdaptiveRoads = "C:\Program Files (x86)\Steam\steamapps\workshop\content\255710\3683231517",
    [string]$Mono = "C:\Program Files\Unity\Editor\Data\Mono\bin\mono.exe"
)
$ErrorActionPreference = "Stop"
if (-not (Test-Path "$AdaptiveRoads\AdaptiveRoads.dll")) { Write-Host "SKIPPED: Adaptive Roads is not installed"; exit 0 }
$managed = "C:\Program Files (x86)\Steam\steamapps\common\Cities_Skylines\Cities_Data\Managed"
$dir = Join-Path $env:TEMP ("test-adaptive-roads-" + $PID)
[void](New-Item -ItemType Directory $dir)
try {
    foreach ($f in "UnityEngine", "UnityEngine.UI", "ColossalManaged", "ICities", "Assembly-CSharp", "System", "System.Core", "System.Xml", "System.Configuration", "System.Security", "Mono.Security") { if (Test-Path "$managed\$f.dll") { Copy-Item "$managed\$f.dll" $dir } }
    Copy-Item "$AdaptiveRoads\*.dll" $dir
    Copy-Item "$PSScriptRoot\..\libs\CitiesHarmony.Harmony.dll", "$PSScriptRoot\..\libs\CitiesHarmony.API.dll" $dir -Force
    Copy-Item $Dll "$dir\LightAndShade.dll"
    Set-Content "$dir\Test.cs" -Encoding ascii -Value @'
using System; using System.Diagnostics; using System.IO; using System.Reflection; using HarmonyLib;
public static class Test {
    static int failed;
    static void Set(ref NetNode n, int s, ushort v) {
        switch (s) { case 0: n.m_segment0 = v; break; case 1: n.m_segment1 = v; break; case 2: n.m_segment2 = v; break; case 3: n.m_segment3 = v; break;
            case 4: n.m_segment4 = v; break; case 5: n.m_segment5 = v; break; case 6: n.m_segment6 = v; break; default: n.m_segment7 = v; break; }
    }
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "ok    " : "FAIL  ") + what); if (!ok) failed++; }
    public static int Main() {
        try {
            const BindingFlags Any = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            string here = AppDomain.CurrentDomain.BaseDirectory;
            Assembly ls = Assembly.LoadFrom(Path.Combine(here, "LightAndShade.dll")), ar = Assembly.LoadFrom(Path.Combine(here, "AdaptiveRoads.dll"));
            ls.GetType("RealLight.Log", true).GetField("_path", Any).SetValue(null, Path.Combine(here, "log.txt"));
            UnityEngine.Debug.logger.logEnabled = false;
            Type guard = ls.GetType("RealLight.Performance.AdaptiveRoadsGuard", true);
            MethodInfo index = (MethodInfo)guard.GetMethod("Target", Any).Invoke(null, new object[] { ar });
            Check(index != null, "the count is found in the installed Adaptive Roads");
            if (index == null) return 1;
            // Its nodes: a buffer of our own in place of the game's.
            Type util = null; foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies()) { if (util == null) util = a.GetType("KianCommons.NetUtil", false); }
            NetNode[] nodes = new NetNode[300]; Random random = new Random(7);
            for (int n = 0; n < nodes.Length; n++) for (int s = 0; s < 8; s++) Set(ref nodes[n], s, (ushort)(random.Next(3) == 0 ? 0 : random.Next(1, 36000)));
            // A NetManager without the engine, alive to Unity's own check, holding them: Adaptive Roads takes the buffers from it once.
            const BindingFlags Own = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            object manager = System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(NetManager));
            typeof(UnityEngine.Object).GetField("m_CachedPtr", Own).SetValue(manager, new IntPtr(1));
            foreach (FieldInfo f in typeof(NetManager).GetFields(Own)) if (f.FieldType.Name.StartsWith("Array16") || f.FieldType.Name.StartsWith("Array32")) {
                object array = System.Runtime.Serialization.FormatterServices.GetUninitializedObject(f.FieldType);
                if (f.Name == "m_nodes") f.FieldType.GetField("m_buffer").SetValue(array, nodes);
                f.SetValue(manager, array);
            }
            foreach (FieldInfo f in typeof(ColossalFramework.Singleton<NetManager>).GetFields(Any)) if (f.FieldType == typeof(NetManager)) f.SetValue(null, manager);
            Check(util.GetField("nodeBuffer_", Any).GetValue(null) == nodes, "it reads the test's nodes");
            Func<int, ushort, int> count = (Func<int, ushort, int>)Delegate.CreateDelegate(typeof(Func<int, ushort, int>), index);
            int[] asked = { int.MinValue, -66542250, -1, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 15, 16, 31, 100, 4096 };
            int[,] before = new int[nodes.Length, asked.Length];
            for (int n = 0; n < nodes.Length; n++) for (int k = 0; k < asked.Length; k++) before[n, k] = count(asked[k], (ushort)n);
            Stopwatch w = Stopwatch.StartNew(); int was = count(66542250, 17); double slow = w.Elapsed.TotalMilliseconds;
            Check(slow > 20, "as Adaptive Roads has it, the count seen in the game takes " + slow.ToString("F0") + " ms: the fault is there to fix");
            object done = guard.GetMethod("Hook", Any).Invoke(null, new object[] { new Harmony("test.adaptive.roads"), ar });
            Check((bool)done, "capped through Harmony");
            w = Stopwatch.StartNew(); int now = count(66542250, 17); w.Stop(); w.Reset(); w.Start(); now = count(66542250, 17); double fast = w.Elapsed.TotalMilliseconds;
            Check(fast < 0.1, "capped, it takes " + fast.ToString("F4") + " ms");
            Check(now == was, "and gives the same number (" + was + ")");
            int differ = 0;
            for (int n = 0; n < nodes.Length; n++) for (int k = 0; k < asked.Length; k++) if (count(asked[k], (ushort)n) != before[n, k]) differ++;
            Check(differ == 0, nodes.Length + " nodes x " + asked.Length + " indices: " + differ + " differ");
            Check((bool)(ls.GetType("RealLight.Performance.AdaptiveRoadsGuard").GetMethod("Target", Any).Invoke(null, new object[] { ls }) == null), "a mod without it is left alone");
        } catch (Exception e) { Console.WriteLine("FAIL  " + e); failed++; }
        Console.WriteLine(failed == 0 ? "ALL PASS" : failed + " FAILED"); return failed == 0 ? 0 : 1;
    }
}
'@
    $csc = "$env:WINDIR\Microsoft.NET\Framework64\v3.5\csc.exe"
    $refs = "UnityEngine", "ColossalManaged", "Assembly-CSharp", "CitiesHarmony.Harmony" | ForEach-Object { "/r:$dir\$_.dll" }
    & $csc /nologo /nowarn:1701,1702 "/out:$dir\Test.exe" $refs "$dir\Test.cs"
    if ($LASTEXITCODE) { Write-Host "FAIL  the test did not compile"; exit 1 }
    $said = @(& $Mono "$dir\Test.exe")
    $code = $LASTEXITCODE
    if (Test-Path "$dir\log.txt") { Get-Content "$dir\log.txt" | ForEach-Object { Write-Host "      log: $_" } }
    # Its verdict last: tools\release.ps1 reads the last line.
    $said | ForEach-Object { Write-Host $_ }
} finally { Remove-Item $dir -Recurse -Force -ErrorAction SilentlyContinue }
exit $code
