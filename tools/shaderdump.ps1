param(
    [Parameter(Mandatory = $true)][string]$Name,
    [string]$AssetFile = "C:\Program Files (x86)\Steam\steamapps\common\Cities_Skylines\Cities_Data\resources.assets",
    [string]$OutDir = (Join-Path $env:TEMP "rg_shaderdump"),
    # Also write each program's compiled bytes beside its listing (<name>.NN.ps.dxbc), for tools
    # that take the shipped bytecode itself -- test-amd.ps1 feeds them to AMD's compiler.
    [switch]$Raw
)

# Disassembles one of the game's compiled shaders, so its maths can be read instead of
# guessed at.
#
#   .\shaderdump.ps1 -Name "Custom/Lights/GroupVolume"
#
# A Unity 5.6 Shader object stores, after its name: two empty strings, a dependency count,
# a bool, then four uint32 arrays (platforms, offsets, compressedLengths, decompressedLengths)
# and one LZ4-compressed blob per platform. Platform 4 is Direct3D 11. Inside the
# decompressed blob are ordinary DXBC containers, which d3dcompiler_47.dll (ships with
# Windows) disassembles. A player build strips the DXBC's own names (no RDEF), but Unity keeps
# them next to each program: before it the keywords, after it every constant buffer with its
# parameters' names and byte offsets, then which buffer, texture and sampler sits in which slot.
# Each .asm starts with those, as cb<slot>[register].component and t<slot>, so the disassembly
# reads with the original names; index.txt lists every program with its keywords.

$src = @'
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

public static class ShaderDump
{
    [DllImport("d3dcompiler_47.dll")]
    static extern int D3DDisassemble(IntPtr data, UIntPtr size, uint flags, string comments, out IntPtr blob);

    delegate IntPtr GetPointerFn(IntPtr self);
    delegate UIntPtr GetSizeFn(IntPtr self);
    delegate uint ReleaseFn(IntPtr self);

    static string Disassemble(byte[] dxbc)
    {
        IntPtr mem = Marshal.AllocHGlobal(dxbc.Length);
        try
        {
            Marshal.Copy(dxbc, 0, mem, dxbc.Length);
            IntPtr blob;
            int hr = D3DDisassemble(mem, (UIntPtr)dxbc.Length, 0, null, out blob);
            if (hr != 0 || blob == IntPtr.Zero) return "; D3DDisassemble failed hr=0x" + hr.ToString("X8");

            // ID3DBlob vtable: QueryInterface, AddRef, Release, GetBufferPointer, GetBufferSize
            IntPtr vtable = Marshal.ReadIntPtr(blob);
            var getPointer = (GetPointerFn)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(vtable, 3 * IntPtr.Size), typeof(GetPointerFn));
            var getSize = (GetSizeFn)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(vtable, 4 * IntPtr.Size), typeof(GetSizeFn));
            var release = (ReleaseFn)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(vtable, 2 * IntPtr.Size), typeof(ReleaseFn));

            string text = Marshal.PtrToStringAnsi(getPointer(blob), (int)getSize(blob));
            release(blob);
            return text;
        }
        finally { Marshal.FreeHGlobal(mem); }
    }

    static byte[] Lz4(byte[] src, int start, int length, int outLength)
    {
        byte[] dst = new byte[outLength];
        int ip = start, end = start + length, op = 0;

        while (ip < end)
        {
            int token = src[ip++];
            int lit = token >> 4;
            if (lit == 15) { int b; do { b = src[ip++]; lit += b; } while (b == 255); }
            Buffer.BlockCopy(src, ip, dst, op, lit);
            ip += lit; op += lit;
            if (ip >= end) break;

            int offset = src[ip] | (src[ip + 1] << 8);
            ip += 2;
            int match = token & 15;
            if (match == 15) { int b; do { b = src[ip++]; match += b; } while (b == 255); }
            match += 4;

            // Overlapping copies are the point of LZ4, so this must go byte by byte.
            for (int i = 0; i < match; i++, op++) dst[op] = dst[op - offset];
        }

        return dst;
    }

    static int Find(byte[] hay, byte[] needle, int from)
    {
        for (int i = from; i <= hay.Length - needle.Length; i++)
        {
            int j = 0;
            while (j < needle.Length && hay[i + j] == needle[j]) j++;
            if (j == needle.Length) return i;
        }
        return -1;
    }

    static uint U32(byte[] b, int o) { return BitConverter.ToUInt32(b, o); }
    static int AlignFrom(int v, int origin) { return origin + ((v - origin + 3) & ~3); }

    // ---- Unity's names beside each program (5.6 subprogram layout, 4-aligned from the blob's
    // start): version (2015xxxxx-2016xxxxx), program type, four stats, the keywords, the program
    // data (a 6-byte header, then the DXBC), the bind channels, then the parameter groups (each
    // constant buffer: name, size, its parameters: name, type, rows, columns, is-matrix, array
    // size, byte offset) and the slots (name, kind 0 texture / 1 buffer / 4 sampler, slot, extra).

    static bool IsIdent(byte[] b, int at, int len)
    {
        if (len <= 0 || len > 128 || at < 0 || at + len > b.Length) return false;
        for (int i = 0; i < len; i++)
        {
            byte c = b[at + i];
            if (!(c == '_' || c == '$' || (c >= '0' && c <= '9') || (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z'))) return false;
        }
        return true;
    }

    static string Str(byte[] b, ref int p)
    {
        if (p < 0 || p + 4 > b.Length) return null;
        int len = (int)U32(b, p);
        if (!IsIdent(b, p + 4, len)) return null;
        string s = Encoding.ASCII.GetString(b, p + 4, len);
        p = (p + 4 + len + 3) & ~3;
        return s;
    }

    static string[] Keywords(byte[] b, int dxbc, int dxbcSize, out int type)
    {
        type = -1;
        int lenAt = dxbc - 10;
        if (lenAt < 0 || (lenAt & 3) != 0 || U32(b, lenAt) != dxbcSize + 6) return new string[0];
        for (int v = lenAt - 28; v >= Math.Max(0, lenAt - 8192); v -= 4)
        {
            uint ver = U32(b, v);
            if (ver < 201500000 || ver > 201799999) continue;
            int p = v + 24, n = (int)U32(b, p);
            if (n < 0 || n > 64) continue;
            p += 4;
            var list = new List<string>();
            for (int i = 0; i < n; i++)
            {
                string s = Str(b, ref p);
                if (s == null) { list = null; break; }
                list.Add(s);
            }
            if (list != null && p == lenAt) { type = (int)U32(b, v + 4); return list.ToArray(); }
        }
        return new string[0];
    }

    class Buffer1 { public string Name; public int Size; public List<string> Params = new List<string>(); }

    static bool TryBuffer(byte[] b, ref int p, Buffer1 into)
    {
        int q = p;
        string name = Str(b, ref q);
        if (name == null || q + 8 > b.Length) return false;
        int size = (int)U32(b, q), count = (int)U32(b, q + 4);
        q += 8;
        if (size <= 0 || (size & 15) != 0 || size > 65536 || count <= 0 || count > 512) return false;
        var list = new List<string>();
        for (int i = 0; i < count; i++)
        {
            string pn = Str(b, ref q);
            if (pn == null || q + 24 > b.Length) return false;
            int kind = (int)U32(b, q), rows = (int)U32(b, q + 4), cols = (int)U32(b, q + 8);
            int matrix = (int)U32(b, q + 12), array = (int)U32(b, q + 16), offset = (int)U32(b, q + 20);
            q += 24;
            if (kind < 0 || kind > 3 || rows < 1 || rows > 4 || cols < 1 || cols > 4 || matrix < 0 || matrix > 1
                || array < 0 || array > 4096 || offset < 0 || offset >= size) return false;
            string at = "[" + (offset / 16) + "]" + (cols < 4 || (offset & 15) != 0 ? "." + "xyzw".Substring((offset & 15) / 4, Math.Min(cols, 4 - (offset & 15) / 4)) : "");
            list.Add(pn + (array > 0 ? "[" + array + "]" : "") + (matrix == 1 ? " (" + rows + "x" + cols + ")" : "") + " " + at);
        }
        if (into != null) { into.Name = name; into.Size = size; into.Params = list; }
        p = q;
        return true;
    }

    static string Names(byte[] b, int dxbc, int dxbcSize, int limit, out string keywordLine)
    {
        int type;
        string[] kws = Keywords(b, dxbc, dxbcSize, out type);
        keywordLine = string.Join(" ", kws);
        var sb = new StringBuilder();
        sb.AppendLine("// unity program type " + type + ", keywords: " + (kws.Length > 0 ? keywordLine : "(none)"));

        int p = (dxbc + dxbcSize + 3) & ~3, start = -1;
        for (int q = p; q < Math.Min(limit, p + 2048) && start < 0; q += 4)
        {
            int t = q;
            if (TryBuffer(b, ref t, null)) start = q;
        }
        if (start < 0) return sb.ToString();

        var buffers = new List<Buffer1>();
        p = start;
        for (;;)
        {
            var cb = new Buffer1();
            int t = p;
            if (!TryBuffer(b, ref t, cb)) break;
            buffers.Add(cb);
            p = t;
        }

        var slots = new Dictionary<string, string>();
        var lines = new List<string>();
        int n = (int)U32(b, p);
        p += 4;
        for (int i = 0; i < n && n < 256 && p < limit; i++)
        {
            string name = Str(b, ref p);
            if (name == null || p + 12 > b.Length) break;
            int kind = (int)U32(b, p), slot = (int)U32(b, p + 4), extra = (int)U32(b, p + 8);
            p += 12;
            // A texture carries one more int (its dimension) unless a name follows at once.
            if (kind == 0) { int t = p; if (Str(b, ref t) == null && i < n - 1) p += 4; }
            if (kind == 1) slots[name] = "cb" + slot;
            // A texture's extra is its sampler slot x 256 + its dimension (2 = 2D, 3 = 3D, 4 = cube).
            else lines.Add("// " + (kind == 0 ? "t" : kind == 4 ? "s" : "u" + kind + "_") + slot + " " + name
                + (kind == 0 ? " (s" + (extra >> 8) + (new[] { "", "", "", ", 3D", ", cube" })[Math.Min(4, Math.Max(0, extra & 255))] + ")" : ""));
        }
        foreach (var cb in buffers)
        {
            string slot;
            if (!slots.TryGetValue(cb.Name, out slot)) slot = "cb?";
            sb.AppendLine("// " + slot + " " + cb.Name + " (" + cb.Size + " bytes): " + string.Join(", ", cb.Params.ToArray()));
        }
        foreach (string l in lines) sb.AppendLine(l);
        return sb.ToString();
    }

    public static string Run(string assetFile, string shaderName, string outDir, bool raw)
    {
        var log = new StringBuilder();
        byte[] data = File.ReadAllBytes(assetFile);
        byte[] nameBytes = Encoding.ASCII.GetBytes(shaderName);

        // The name can occur several times as a length-prefixed string: a bundle keeps the
        // object's own m_Name up front (a stripped player build does not), ahead of the copy
        // inside m_ParsedForm that the platform arrays follow. Take the first occurrence whose
        // trailing layout is self-consistent.
        int at = -1, blobStart = 0, blobLength = 0;
        uint[][] arrays = null;
        string lastProblem = "shader name not found as a length-prefixed string";

        for (int from = 0; at < 0; )
        {
            int hit = Find(data, nameBytes, from);
            if (hit < 0) break;
            from = hit + 1;
            if (hit < 4 || U32(data, hit - 4) != nameBytes.Length) continue;

            // Alignment is relative to the serialized file, which inside a bundle container
            // does not start on a 4-byte boundary of the file on disk. The length prefix of
            // this string IS aligned, so measure from there.
            int origin = (hit - 4) & 3;
            int p = AlignFrom(hit + nameBytes.Length, origin);
            bool ok = true;
            for (int i = 0; i < 2 && ok; i++)                                   // editor, fallback names
            {
                int len = (int)U32(data, p);
                if (len < 0 || len > 256) { ok = false; break; }
                p = AlignFrom(p + 4 + len, origin);
            }
            if (!ok) { lastProblem = "implausible string after the name at 0x" + hit.ToString("X"); continue; }

            int deps = (int)U32(data, p); p += 4;
            if (deps != 0) { lastProblem = "candidate at 0x" + hit.ToString("X") + " has dependencies"; continue; }
            p += 4;                                                             // m_DisableNoSubshadersMessage

            uint[][] candidate = new uint[4][];
            for (int a = 0; a < 4 && ok; a++)
            {
                int n = (int)U32(data, p); p += 4;
                if (n <= 0 || n > 16 || (a > 0 && n != candidate[0].Length)) { ok = false; break; }
                candidate[a] = new uint[n];
                for (int i = 0; i < n; i++, p += 4) candidate[a][i] = U32(data, p);
            }
            if (!ok) { lastProblem = "candidate at 0x" + hit.ToString("X") + " is not followed by the platform arrays"; continue; }

            long total = 0;
            foreach (uint c in candidate[2]) total += c;
            int length = (int)U32(data, p); p += 4;
            if (length != total) { lastProblem = "candidate at 0x" + hit.ToString("X") + ": blob length does not match"; continue; }

            at = hit; arrays = candidate; blobLength = length; blobStart = p;
        }

        if (at < 0) return lastProblem;

        log.AppendLine("shader '" + shaderName + "' at 0x" + at.ToString("X") + ", blob " + blobLength + " bytes");
        log.AppendLine("platforms: " + string.Join(", ", Array.ConvertAll(arrays[0], x => x.ToString())));

        int index = Array.IndexOf(arrays[0], 4u);
        if (index < 0) return log + "no Direct3D 11 platform (4) in this shader";

        byte[] blob = Lz4(data, blobStart + (int)arrays[1][index], (int)arrays[2][index], (int)arrays[3][index]);
        Directory.CreateDirectory(outDir);

        string safe = shaderName.Replace('/', '_');
        byte[] magic = Encoding.ASCII.GetBytes("DXBC");
        int count = 0;
        var listing = new StringBuilder();

        for (int from = 0; ; )
        {
            int hit = Find(blob, magic, from);
            if (hit < 0) break;

            int size = (int)U32(blob, hit + 24);
            if (size <= 0 || hit + size > blob.Length) { from = hit + 4; continue; }

            byte[] dxbc = new byte[size];
            Buffer.BlockCopy(blob, hit, dxbc, 0, size);

            int next = Find(blob, magic, hit + size);
            string keywords;
            string names = Names(blob, hit, size, next < 0 ? blob.Length : next, out keywords);
            string text = Disassemble(dxbc);
            string kind = text.Contains("ps_") ? "ps" : (text.Contains("vs_") ? "vs" : "xx");
            string path = Path.Combine(outDir, safe + "." + count.ToString("00") + "." + kind + ".asm");
            File.WriteAllText(path, names + text);
            if (raw) File.WriteAllBytes(Path.ChangeExtension(path, ".dxbc"), dxbc);
            log.AppendLine("  [" + count + "] " + kind + "  " + size + " bytes -> " + path);
            listing.AppendLine(count.ToString("00") + "\t" + kind + "\t" + size + "\t" + keywords);

            count++;
            from = hit + size;
        }

        File.WriteAllText(Path.Combine(outDir, safe + ".index.txt"), listing.ToString());
        log.AppendLine(count + " DXBC program(s) disassembled");
        return log.ToString();
    }
}
'@

Add-Type -TypeDefinition $src -Language CSharp
[ShaderDump]::Run($AssetFile, $Name, $OutDir, [bool]$Raw)
