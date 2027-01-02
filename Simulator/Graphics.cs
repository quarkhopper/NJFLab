using System.Runtime.InteropServices;
using System.Text;

namespace NJFLab.Simulator;

/// <summary>
/// Runs sums on the graphics card, with the DirectX 11 that's a part of Windows. So there's nothing to install, and the sums are
/// in HLSL, that Unity can run too. This is only the thin layer in between: lists on the card, and programs that run on them.
/// </summary>
public sealed unsafe class Graphics : IDisposable
{
    [DllImport("dxgi.dll")] static extern int CreateDXGIFactory1(in Guid id, out nint factory);
    [DllImport("d3d11.dll")] static extern int D3D11CreateDevice(nint adapter, int kind, nint software, uint flags, int[] levels, uint count, uint version, out nint device, out int level, out nint context);
    [DllImport("d3dcompiler_47.dll")] static extern int D3DCompile(byte[] source, nint length, nint name, nint defines, nint include, [MarshalAs(UnmanagedType.LPStr)] string entry, [MarshalAs(UnmanagedType.LPStr)] string target, uint flags, uint flags2, out nint code, out nint errors);

    /// <summary>A list of values on the card.</summary>
    public sealed class List : IDisposable
    {
        internal nint Buffer, Read, Write, Staging;
        public int Bytes { get; internal init; }
        public void Dispose() { foreach (nint p in new[] { Read, Write, Staging, Buffer }) Release(p); (Buffer, Read, Write, Staging) = (0, 0, 0, 0); }
    }

    nint device, context, constants;
    readonly Dictionary<string, nint> programs = [];
    readonly List<List> lists = [];
    readonly byte[] source;
    const int ConstantBytes = 512;
    /// <summary>What the card is called.</summary>
    public string Name { get; private set; } = "";

    [StructLayout(LayoutKind.Sequential)] struct BufferInfo { public uint Bytes, Usage, Bind, Access, Kind, Stride; }
    [StructLayout(LayoutKind.Sequential)] struct Mapped { public void* Data; public uint Row, Depth; }

    static void* Method(nint thing, int n) => (*(void***)thing)[n];
    static void Release(nint thing) { if (thing != 0) ((delegate* unmanaged<nint, uint>)Method(thing, 2))(thing); }
    static void Check(int result, string what) { if (result < 0) throw new InvalidOperationException($"The graphics card can't {what} (0x{result:X8})"); }

    /// <param name="hlsl">All programs, that are found by name.</param>
    public Graphics(string hlsl)
    {
        source = Encoding.ASCII.GetBytes(hlsl);
        Check(CreateDXGIFactory1(new Guid("770aae78-f26f-4dba-a829-253c83d1b387"), out nint factory), "be found");
        nint best = 0;
        ulong most = 0;
        byte* about = stackalloc byte[320];
        for (uint n = 0; ((delegate* unmanaged<nint, uint, out nint, int>)Method(factory, 7))(factory, n, out nint adapter) >= 0; n++)
        {
            ((delegate* unmanaged<nint, byte*, int>)Method(adapter, 8))(adapter, about);
            ulong memory = *(ulong*)(about + 272);
            if (memory <= most) { Release(adapter); continue; }
            Release(best);
            (best, most, Name) = (adapter, memory, new string((char*)about).Trim());
        }
        Release(factory);
        if (best == 0) throw new InvalidOperationException("There's no graphics card");
        int made = D3D11CreateDevice(best, 0, 0, 0, [0xb100, 0xb000], 2, 7, out device, out _, out context);
        Release(best);
        Check(made, "be used");
        constants = Make(new() { Bytes = ConstantBytes, Bind = 4 }, null);
    }

    nint Make(BufferInfo info, void* data)
    {
        void** start = stackalloc void*[2];
        start[0] = data;
        start[1] = null;
        nint buffer;
        Check(((delegate* unmanaged<nint, BufferInfo*, void*, nint*, int>)Method(device, 3))(device, &info, data == null ? null : start, &buffer), $"keep {info.Bytes / 1e6:0} MB");
        return buffer;
    }

    /// <summary>A list that starts at 0.</summary>
    public List Make<T>(int count) where T : unmanaged
    {
        count = Math.Max(1, count);
        var list = new List { Bytes = checked(count * sizeof(T)) };
        list.Buffer = Make(new() { Bytes = (uint)list.Bytes, Bind = 8 | 128, Kind = 64, Stride = (uint)sizeof(T) }, null);
        nint view;
        Check(((delegate* unmanaged<nint, nint, void*, nint*, int>)Method(device, 7))(device, list.Buffer, null, &view), "read a list");
        list.Read = view;
        Check(((delegate* unmanaged<nint, nint, void*, nint*, int>)Method(device, 8))(device, list.Buffer, null, &view), "write a list");
        list.Write = view;
        Clear(list);
        lists.Add(list);
        return list;
    }

    public void Clear(List list)
    {
        uint* zero = stackalloc uint[4];
        ((delegate* unmanaged<nint, nint, uint*, void>)Method(context, 51))(context, list.Write, zero);
        GC.KeepAlive(this);
    }

    /// <summary>Brings values to the card.</summary>
    public void Send<T>(List list, ReadOnlySpan<T> values) where T : unmanaged
    {
        if (values.Length * sizeof(T) != list.Bytes) throw new ArgumentException($"That list has {list.Bytes} bytes, and not {values.Length} x {sizeof(T)}");
        fixed (T* data = values) ((delegate* unmanaged<nint, nint, uint, void*, void*, uint, uint, void>)Method(context, 48))(context, list.Buffer, 0, null, data, 0, 0);
        GC.KeepAlive(this);
    }

    /// <summary>Gets values back. It waits until everything that was asked before is done.</summary>
    public void Fetch<T>(List list, Span<T> values) where T : unmanaged
    {
        if (values.Length * sizeof(T) != list.Bytes) throw new ArgumentException($"That list has {list.Bytes} bytes, and not {values.Length} x {sizeof(T)}");
        if (list.Staging == 0) list.Staging = Make(new() { Bytes = (uint)list.Bytes, Usage = 3, Access = 0x20000 }, null);
        ((delegate* unmanaged<nint, nint, nint, void>)Method(context, 47))(context, list.Staging, list.Buffer);
        Mapped map;
        Check(((delegate* unmanaged<nint, nint, uint, uint, uint, Mapped*, int>)Method(context, 14))(context, list.Staging, 0, 1, 0, &map), "give back its results");
        new ReadOnlySpan<T>(map.Data, values.Length).CopyTo(values);
        ((delegate* unmanaged<nint, nint, uint, void>)Method(context, 15))(context, list.Staging, 0);
        GC.KeepAlive(this);
    }

    /// <summary>The values that all programs can see. They have to be as many bytes as the list in the HLSL, at most.</summary>
    public void Set<T>(in T values) where T : unmanaged
    {
        if (sizeof(T) > ConstantBytes) throw new ArgumentException("Too many constants");
        byte* data = stackalloc byte[ConstantBytes];
        *(T*)data = values;
        ((delegate* unmanaged<nint, nint, uint, void*, void*, uint, uint, void>)Method(context, 48))(context, constants, 0, null, data, 0, 0);
        GC.KeepAlive(this);
    }

    /// <summary>Runs a program in x times y times z groups. A list can be read or written, and not both.</summary>
    public void Run(string program, ReadOnlySpan<List> read, ReadOnlySpan<List?> write, int x, int y = 1, int z = 1)
    {
        if (!programs.TryGetValue(program, out nint code)) programs[program] = code = Compile(program);
        nint* reads = stackalloc nint[8], writes = stackalloc nint[8], none = stackalloc nint[8];
        for (int n = 0; n < 8; n++) (reads[n], writes[n], none[n]) = (n < read.Length ? read[n]?.Read ?? 0 : 0, n < write.Length ? write[n]?.Write ?? 0 : 0, 0);
        var setReads = (delegate* unmanaged<nint, uint, uint, nint*, void>)Method(context, 67);
        var setWrites = (delegate* unmanaged<nint, uint, uint, nint*, uint*, void>)Method(context, 68);
        nint values = constants;
        ((delegate* unmanaged<nint, nint, nint*, uint, void>)Method(context, 69))(context, code, null, 0);
        ((delegate* unmanaged<nint, uint, uint, nint*, void>)Method(context, 71))(context, 0, 1, &values);
        setWrites(context, 0, 8, writes, null);
        setReads(context, 0, 8, reads);
        ((delegate* unmanaged<nint, uint, uint, uint, void>)Method(context, 41))(context, (uint)x, (uint)y, (uint)z);
        setReads(context, 0, 8, none);
        setWrites(context, 0, 8, none, null);
        GC.KeepAlive(this);
    }

    /// <summary>Compiling all programs takes 2 s, and they hardly ever change. So they're kept with the other files that Windows may throw away.</summary>
    nint Compile(string program)
    {
        string kept = Path.Combine(Path.GetTempPath(), "Porkshop programs", Convert.ToHexString(System.Security.Cryptography.SHA256.HashData([.. source, .. Encoding.ASCII.GetBytes(program)])) + ".cso");
        nint known = 0;
        try
        {
            if (File.Exists(kept))
                fixed (byte* had = File.ReadAllBytes(kept))
                    if (((delegate* unmanaged<nint, void*, nint, nint, nint*, int>)Method(device, 18))(device, had, (nint)new FileInfo(kept).Length, 0, &known) >= 0) return known;
        }
        catch (IOException) { } // another run is writing it
        const uint Strict = 1 << 11, Fastest = 1 << 15;
        int result = D3DCompile(source, source.Length, 0, 0, 0, program, "cs_5_0", Strict | Fastest, 0, out nint code, out nint errors);
        if (result < 0)
        {
            string why = errors == 0 ? $"0x{result:X8}" : Marshal.PtrToStringAnsi(((delegate* unmanaged<nint, nint>)Method(errors, 3))(errors)) ?? "";
            throw new InvalidOperationException($"{program} for the graphics card has a mistake in it: {why}");
        }
        Release(errors);
        nint made;
        nint data = ((delegate* unmanaged<nint, nint>)Method(code, 3))(code), length = ((delegate* unmanaged<nint, nint>)Method(code, 4))(code);
        Check(((delegate* unmanaged<nint, nint, nint, nint, nint*, int>)Method(device, 18))(device, data, length, 0, &made), $"run {program}");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(kept)!);
            string half = $"{kept}.{Environment.ProcessId}-{Environment.CurrentManagedThreadId}";
            File.WriteAllBytes(half, new ReadOnlySpan<byte>((void*)data, (int)length).ToArray());
            File.Move(half, kept, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // then it compiles again the next time
        Release(code);
        return made;
    }

    // Nobody has to remember to give the memory of the card back. Each call above keeps this object alive until it's done, or else
    // the memory can be gone in the middle of it
    ~Graphics() => Dispose();

    public void Dispose()
    {
        GC.SuppressFinalize(this);
        foreach (var list in lists) list.Dispose();
        lists.Clear();
        foreach (nint p in programs.Values) Release(p);
        programs.Clear();
        Release(constants);
        Release(context);
        Release(device);
        (constants, context, device) = (0, 0, 0);
    }
}
