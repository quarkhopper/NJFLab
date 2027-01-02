using System.IO.Compression;
using System.Text;

namespace NJFLab.Simulator;

/// <summary>
/// Reads the tree of nodes of a binary FBX file, the kind that nearly every program writes. What the nodes mean is up to the reader (Model.cs).
/// The format isn't published. This follows how Blender and others describe it. Files come from strangers, so every size is checked.
/// </summary>
public sealed class FbxNode
{
    public string Name = "";
    /// <summary>Each one is a bool, short, int, long, float, double, string, byte[], or an array of numbers.</summary>
    public readonly List<object> Values = [];
    public readonly List<FbxNode> Inside = [];

    public FbxNode? this[string name] => Inside.Find(n => n.Name == name);
    public IEnumerable<FbxNode> All(string name) => Inside.Where(n => n.Name == name);
    public string Text(int n) => n < Values.Count && Values[n] is string s ? s : "";
    public long Id(int n = 0) => n < Values.Count ? Values[n] switch { long l => l, int i => i, _ => 0 } : 0;
    public double Number(int n = 0) => n < Values.Count ? Values[n] switch { double d => d, float f => f, long l => l, int i => i, short s => s, bool b => b ? 1 : 0, _ => 0 } : 0;
    public double[] Doubles => Values.Count == 0 ? [] : Values[0] switch { double[] d => d, float[] f => Array.ConvertAll(f, v => (double)v), _ => [] };
    public int[] Ints => Values.Count > 0 && Values[0] is int[] i ? i : [];

    public static FbxNode Read(byte[] file)
    {
        if (file.Length < 40 || Encoding.ASCII.GetString(file, 0, 18) != "Kaydara FBX Binary")
            throw new InvalidDataException(Encoding.ASCII.GetString(file, 0, Math.Min(file.Length, 2000)).Contains("FBXHeaderExtension")
                ? "This is an FBX file in text form. Save it as binary FBX" : "This isn't an FBX file");
        using var from = new BinaryReader(new MemoryStream(file));
        from.BaseStream.Position = 23;
        bool large = from.ReadUInt32() >= 7500;
        var root = new FbxNode { Name = "FBX" };
        try { while (One(from, large, 0) is { } node) root.Inside.Add(node); }
        catch (Exception e) when (e is EndOfStreamException or ArgumentException or OverflowException or IOException) { throw new InvalidDataException("This FBX file is damaged or cut off"); }
        return root;
    }

    static FbxNode? One(BinaryReader from, bool large, int deep)
    {
        long Size() => large ? from.ReadInt64() : from.ReadUInt32();
        var stream = from.BaseStream;
        long end = Size(), many = Size(), length = Size();
        int letters = from.ReadByte();
        if (end == 0) return null;
        if (end > stream.Length || end < stream.Position || deep > 50) throw new InvalidDataException("This FBX file is damaged");
        var node = new FbxNode { Name = Encoding.UTF8.GetString(from.ReadBytes(letters)) };
        long after = stream.Position + length;
        if (length < 0 || after > end) throw new InvalidDataException("This FBX file is damaged");
        for (long n = 0; n < many; n++) node.Values.Add(Value(from));
        stream.Position = after;
        while (stream.Position < end && One(from, large, deep + 1) is { } inside) node.Inside.Add(inside);
        stream.Position = end;
        return node;
    }

    static object Value(BinaryReader from)
    {
        char kind = (char)from.ReadByte();
        switch (kind)
        {
            case 'C': return from.ReadByte() != 0;
            case 'Y': return from.ReadInt16();
            case 'I': return from.ReadInt32();
            case 'L': return from.ReadInt64();
            case 'F': return from.ReadSingle();
            case 'D': return from.ReadDouble();
            case 'S': return Encoding.UTF8.GetString(Bytes(from, from.ReadUInt32()));
            case 'R': return Bytes(from, from.ReadUInt32());
        }
        int size = kind switch { 'f' or 'i' => 4, 'd' or 'l' => 8, 'b' => 1, _ => throw new InvalidDataException($"This FBX file has an unknown kind of value ({kind})") };
        long count = from.ReadUInt32();
        bool packed = from.ReadUInt32() != 0;
        byte[] raw = Bytes(from, from.ReadUInt32());
        if (count * size > 1L << 30) throw new InvalidDataException("This model is too large");
        if (packed)
        {
            var open = new byte[count * size];
            using var unpack = new ZLibStream(new MemoryStream(raw), CompressionMode.Decompress);
            unpack.ReadExactly(open);
            raw = open;
        }
        else if (raw.Length < count * size) throw new InvalidDataException("This FBX file is damaged");
        Array to = kind switch { 'f' => new float[count], 'i' => new int[count], 'd' => new double[count], 'l' => new long[count], _ => new byte[count] };
        Buffer.BlockCopy(raw, 0, to, 0, (int)count * size);
        return to;
    }

    static byte[] Bytes(BinaryReader from, long count) =>
        count <= from.BaseStream.Length - from.BaseStream.Position ? from.ReadBytes((int)count) : throw new InvalidDataException("This FBX file is damaged");
}
