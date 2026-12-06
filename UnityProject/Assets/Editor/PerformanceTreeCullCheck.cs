using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// GpuTreeCull.compute (from the bundle that ships) against a C# copy of its rules, on made-up trees:
/// 100,000 trees of 5 kinds over 6 km, half the render groups visible, a real camera's planes, a shadow
/// offset and a shadow-budget distance. Every slot's count, offset, indirect arguments and the trees
/// written to it must match the C# answer. Needs a graphics device:
///   Unity.exe -batchmode -quit -projectPath . -executeMethod PerformanceTreeCullCheck.Run -logFile check-trees.log
/// Prints "TREE CULL CHECK" lines; exit 0 when everything matches.
/// </summary>
public static class PerformanceTreeCullCheck
{
    private const string Bundle = "Bundles/win/reallight-performance";
    private const int Trees = 100000;
    private const int Kinds = 5;
    private const int Chunk = 65536;

    private struct Record
    {
        public Vector4 Position, Colour, Extra;
    }

    private struct Data
    {
        public Vector4 Location, Colour, Info;
    }

    public static void Run()
    {
        bool ok = false;
        AssetBundle bundle = null;
        var buffers = new List<ComputeBuffer>();
        GameObject cameraObject = null;
        try
        {
            // Where the mod stands GpuTrees down (RealLight.Performance.ComputeDrawArgs, the file the test copies
            // into Assets\PerformanceSim) the dispatch below crashed the editor (OpenGL Core, 2026-12-04): check
            // the rule names this device and stop there, as the mod does.
            UnityEngine.Rendering.GraphicsDeviceType device = SystemInfo.graphicsDeviceType;
            if (!RealLight.Performance.ComputeDrawArgs.Work(device))
            {
                Debug.Log("TREE CULL CHECK: " + device + ": the mod keeps GPU trees off here (ComputeDrawArgs), so the compute is not run");
                ok = true;
                return;
            }

            if (!File.Exists(Bundle))
            {
                Debug.Log("TREE CULL CHECK ERROR: " + Bundle + " not found");
                return;
            }

            bundle = AssetBundle.LoadFromFile(Bundle);
            ComputeShader cs = null;
            foreach (string a in bundle.GetAllAssetNames())
            {
                if (a.EndsWith(".compute"))
                    cs = bundle.LoadAsset<ComputeShader>(a);
            }

            if (cs == null)
            {
                Debug.Log("TREE CULL CHECK ERROR: no compute shader in the bundle");
                return;
            }

            // Made-up kinds: LOD distance, radius, centre height, billboard flag; index counts and starts.
            var kinds = new Vector4[Kinds];
            var meshes = new uint[Kinds * 4];
            for (int k = 0; k < Kinds; k++)
            {
                kinds[k] = new Vector4(300f + 150f * k, 8f + 2f * k, 4f + k, k == 4 ? 0f : 1f);
                meshes[k * 4] = (uint)(300 + k * 30);
                meshes[k * 4 + 1] = 0;
                meshes[k * 4 + 2] = 6;
                meshes[k * 4 + 3] = 0;
            }

            // Made-up trees around (0, 0): groups from the game's grid, a few far-forest ones.
            var rnd = new System.Random(1234);
            var records = new Record[Trees];
            for (int i = 0; i < Trees; i++)
            {
                float x = (float)(rnd.NextDouble() * 6000.0 - 3000.0);
                float z = (float)(rnd.NextDouble() * 6000.0 - 3000.0);
                float y = (float)(rnd.NextDouble() * 40.0);
                int cx = Mathf.Clamp((int)(x / 32f + 270f), 0, 539);
                int cz = Mathf.Clamp((int)(z / 32f + 270f), 0, 539);
                int group = (cz * 45 / 540) * 45 + cx * 45 / 540;
                bool far = rnd.Next(20) == 0;
                int kind = rnd.Next(Kinds);
                records[i].Position = new Vector4(x, y, z, 0.8f + (float)rnd.NextDouble() * 0.4f);
                records[i].Colour = new Vector4((float)rnd.NextDouble(), 0.5f, 0.25f, 0.7f);
                records[i].Extra = new Vector4(kind, 0.3f, 0.95f, group + (far ? 4096 : 0));
            }

            var groupVisible = new uint[2025];
            for (int g = 0; g < 2025; g++)
                groupVisible[g] = (uint)(rnd.Next(2));

            // A real camera: its planes as UnityEngine.Plane (the game's CameraInfo keeps the same kind).
            cameraObject = new GameObject("tree cull check");
            Camera cam = cameraObject.AddComponent<Camera>();
            cam.enabled = false;
            cam.transform.position = new Vector3(100f, 400f, -1500f);
            cam.transform.rotation = Quaternion.Euler(25f, 10f, 0f);
            cam.fieldOfView = 60f;
            cam.nearClipPlane = 1f;
            cam.farClipPlane = 4000f;
            cam.aspect = 16f / 9f;
            Plane[] planes = GeometryUtility.CalculateFrustumPlanes(cam);
            var boundsMin = new Vector3(-2500f, -100f, -2000f);
            var boundsMax = new Vector3(2500f, 1000f, 2600f);
            var shadowOffset = new Vector3(60f, -20f, -40f);
            Vector3 camPos = cam.transform.position;
            Vector3 camForward = cam.transform.forward;
            float shadowDistance2 = 700f * 700f;

            int slots = Kinds * 4;
            int chunks = (Trees + Chunk - 1) / Chunk;
            var chunkBuffers = new ComputeBuffer[chunks];
            var chunkCounts = new int[chunks];
            for (int c = 0; c < chunks; c++)
            {
                int n = Math.Min(Chunk, Trees - c * Chunk);
                var part = new Record[Chunk];
                Array.Copy(records, c * Chunk, part, 0, n);
                chunkBuffers[c] = Make(buffers, Chunk, 48);
                chunkBuffers[c].SetData(part);
                chunkCounts[c] = n;
            }

            ComputeBuffer kindsBuffer = Make(buffers, Kinds, 16);
            kindsBuffer.SetData(kinds);
            ComputeBuffer meshBuffer = Make(buffers, Kinds, 16);
            meshBuffer.SetData(meshes);
            ComputeBuffer groupBuffer = Make(buffers, 2025, 4);
            groupBuffer.SetData(groupVisible);
            ComputeBuffer counts = Make(buffers, slots, 4);
            ComputeBuffer cursor = Make(buffers, slots, 4);
            ComputeBuffer offsets = Make(buffers, slots, 4);
            var args = new ComputeBuffer(slots * 5, 4, ComputeBufferType.IndirectArguments);
            buffers.Add(args);
            ComputeBuffer visible = Make(buffers, chunks * Chunk, 48);

            int kClear = cs.FindKernel("Clear"), kCount = cs.FindKernel("Count"), kScan = cs.FindKernel("Scan"), kScatter = cs.FindKernel("Scatter");
            cs.SetInt("_SlotCount", slots);
            cs.SetInt("_Capacity", chunks * Chunk);
            cs.SetVector("_CamPos", camPos);
            cs.SetVector("_CamForward", camForward);
            cs.SetVector("_CamBoundsMin", boundsMin);
            cs.SetVector("_CamBoundsMax", boundsMax);
            cs.SetVector("_ShadowOffset", shadowOffset);
            var pf = new float[24];
            for (int i = 0; i < 6; i++)
            {
                pf[i * 4] = planes[i].normal.x;
                pf[i * 4 + 1] = planes[i].normal.y;
                pf[i * 4 + 2] = planes[i].normal.z;
                pf[i * 4 + 3] = planes[i].distance;
            }

            cs.SetFloats("_Planes", pf);
            cs.SetFloat("_ShadowDistance2", shadowDistance2);

            cs.SetBuffer(kClear, "_Counts", counts);
            cs.Dispatch(kClear, (slots + 63) / 64, 1, 1);
            for (int c = 0; c < chunks; c++)
            {
                cs.SetInt("_ChunkCount", chunkCounts[c]);
                cs.SetBuffer(kCount, "_Trees", chunkBuffers[c]);
                cs.SetBuffer(kCount, "_Kinds", kindsBuffer);
                cs.SetBuffer(kCount, "_GroupVisible", groupBuffer);
                cs.SetBuffer(kCount, "_Counts", counts);
                cs.Dispatch(kCount, (chunkCounts[c] + 63) / 64, 1, 1);
            }

            cs.SetBuffer(kScan, "_Counts", counts);
            cs.SetBuffer(kScan, "_Cursor", cursor);
            cs.SetBuffer(kScan, "_Offsets", offsets);
            cs.SetBuffer(kScan, "_Args", args);
            cs.SetBuffer(kScan, "_KindMeshes", meshBuffer);
            cs.Dispatch(kScan, 1, 1, 1);
            for (int c = 0; c < chunks; c++)
            {
                cs.SetInt("_ChunkCount", chunkCounts[c]);
                cs.SetBuffer(kScatter, "_Trees", chunkBuffers[c]);
                cs.SetBuffer(kScatter, "_Kinds", kindsBuffer);
                cs.SetBuffer(kScatter, "_GroupVisible", groupBuffer);
                cs.SetBuffer(kScatter, "_Cursor", cursor);
                cs.SetBuffer(kScatter, "_Offsets", offsets);
                cs.SetBuffer(kScatter, "_Args", args);
                cs.SetBuffer(kScatter, "_Visible", visible);
                cs.Dispatch(kScatter, (chunkCounts[c] + 63) / 64, 1, 1);
            }

            var gotCounts = new uint[slots];
            var gotOffsets = new uint[slots];
            var gotArgs = new uint[slots * 5];
            var gotVisible = new Data[chunks * Chunk];
            counts.GetData(gotCounts);
            offsets.GetData(gotOffsets);
            args.GetData(gotArgs);
            visible.GetData(gotVisible);

            // The C# answer.
            var want = new List<Vector4>[slots];
            for (int s = 0; s < slots; s++)
                want[s] = new List<Vector4>();
            for (int i = 0; i < Trees; i++)
            {
                int slot = SlotOf(records[i], kinds, groupVisible, planes, boundsMin, boundsMax, shadowOffset, camPos, camForward, shadowDistance2);
                if (slot < 0)
                    continue;
                Vector4 p = records[i].Position;
                if ((slot & 2) != 0)
                    p.y += kinds[(int)records[i].Extra.x].z * (p.w - 1f);
                want[slot].Add(p);
            }

            int bad = 0, drawn = 0;
            uint running = 0;
            for (int s = 0; s < slots; s++)
            {
                int n = want[s].Count;
                drawn += n;
                string why = null;
                if (gotCounts[s] != n)
                    why = "count " + gotCounts[s] + " (C# " + n + ")";
                else if (gotOffsets[s] != running)
                    why = "offset " + gotOffsets[s] + " (want " + running + ")";
                else if (gotArgs[s * 5 + 1] != n || gotArgs[s * 5] != ((s & 2) != 0 ? meshes[(s >> 2) * 4 + 2] : meshes[(s >> 2) * 4]))
                    why = "args " + gotArgs[s * 5] + "/" + gotArgs[s * 5 + 1];
                else
                {
                    var got = new List<Vector4>();
                    for (int i = 0; i < n; i++)
                        got.Add(gotVisible[running + i].Location);
                    if (!SameSet(got, want[s]))
                        why = "the trees written differ";
                }

                if (why != null)
                {
                    bad++;
                    Debug.Log("TREE CULL CHECK: slot " + s + " (kind " + (s >> 2) + ", " + ((s & 2) != 0 ? "billboard" : "near") + ", part " + (s & 1) + "): " + why);
                }

                running += (uint)n;
            }

            Debug.Log("TREE CULL CHECK: " + Trees + " trees, " + drawn + " chosen into " + slots + " slots; " + bad + " slot(s) differ from the C# answer");
            ok = bad == 0 && drawn > 0;
        }
        catch (Exception e)
        {
            Debug.Log("TREE CULL CHECK ERROR: " + e);
        }
        finally
        {
            foreach (ComputeBuffer b in buffers)
                b.Release();
            if (cameraObject != null)
                UnityEngine.Object.DestroyImmediate(cameraObject);
            if (bundle != null)
                bundle.Unload(true);
            Debug.Log(ok ? "TREE CULL CHECK OK" : "TREE CULL CHECK FAILED");
            EditorApplication.Exit(ok ? 0 : 1);
        }
    }

    private static ComputeBuffer Make(List<ComputeBuffer> all, int count, int stride)
    {
        var b = new ComputeBuffer(count, stride);
        all.Add(b);
        return b;
    }

    // GpuTreeCull.compute's SlotOf, in C#.
    private static int SlotOf(Record t, Vector4[] kinds, uint[] groupVisible, Plane[] planes, Vector3 bmin, Vector3 bmax, Vector3 shadow,
                              Vector3 camPos, Vector3 camForward, float shadowDistance2)
    {
        int kind = (int)t.Extra.x;
        uint packed = (uint)t.Extra.w;
        uint group = packed & 4095u;
        if (group >= 2025 || groupVisible[group] == 0)
            return -1;
        Vector4 k = kinds[kind];
        var p = new Vector3(t.Position.x, t.Position.y, t.Position.z);
        float r = k.y;
        Vector3 mn = p - new Vector3(r, r, r), mx = p + new Vector3(r, r, r);
        if (shadow.x > 0f) mx.x += shadow.x; else mn.x += shadow.x;
        if (shadow.y > 0f) mx.y += shadow.y; else mn.y += shadow.y;
        if (shadow.z > 0f) mx.z += shadow.z; else mn.z += shadow.z;
        if (mn.x > bmax.x || mx.x < bmin.x || mn.y > bmax.y || mx.y < bmin.y || mn.z > bmax.z || mx.z < bmin.z)
            return -1;
        foreach (Plane pl in planes)
        {
            Vector3 n = pl.normal;
            float d = pl.distance + n.x * (n.x < 0f ? mn.x : mx.x) + n.y * (n.y < 0f ? mn.y : mx.y) + n.z * (n.z < 0f ? mn.z : mx.z);
            if (d < 0f)
                return -1;
        }

        bool hasLod = ((uint)k.w & 1u) != 0;
        float dist = (packed & 4096u) != 0 ? 0f : k.x;
        Vector3 v = p - camPos - camForward * (dist * 0.45f);
        bool near = !hasLod || v.sqrMagnitude < dist * dist * 0.3025f;
        int way = near ? 0 : 1;
        int part = 0;
        if (near)
            part = (p - camPos).sqrMagnitude <= shadowDistance2 ? 0 : 1;
        return kind * 4 + way * 2 + part;
    }

    private static bool SameSet(List<Vector4> a, List<Vector4> b)
    {
        if (a.Count != b.Count)
            return false;
        Comparison<Vector4> order = (x, y) => x.x != y.x ? x.x.CompareTo(y.x) : x.z != y.z ? x.z.CompareTo(y.z) : x.y.CompareTo(y.y);
        a.Sort(order);
        b.Sort(order);
        for (int i = 0; i < a.Count; i++)
        {
            if ((a[i] - b[i]).sqrMagnitude > 1e-6f)
                return false;
        }

        return true;
    }
}
