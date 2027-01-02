using System.Buffers.Binary;
using System.IO.Compression;
using System.Numerics;

namespace NJFLab.Simulator;

/// <summary>A PNG picture, only to know which color it is somewhere. So nothing has to be installed for it.</summary>
public sealed class Png
{
    readonly byte[] dots, colors = new byte[768];
    readonly int wide, high, kind, each, row;

    /// <summary>Null if it can't be read, because a model is fine without it.</summary>
    public static Png? Open(string file)
    {
        try { return new Png(File.ReadAllBytes(file)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or IndexOutOfRangeException or OverflowException) { return null; }
    }

    public Png(byte[] file)
    {
        if (file.Length < 33 || file[1] != 'P' || file[2] != 'N' || file[3] != 'G') throw new InvalidDataException("This isn't a PNG");
        var packed = new MemoryStream();
        for (int at = 8; at + 12 <= file.Length;)
        {
            int size = BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(at));
            if (size < 0 || size > file.Length - at - 12) throw new InvalidDataException("This PNG is cut off");
            var name = file.AsSpan(at + 4, 4);
            if (name.SequenceEqual("PLTE"u8)) file.AsSpan(at + 8, Math.Min(size, 768)).CopyTo(colors);
            if (name.SequenceEqual("IDAT"u8)) packed.Write(file, at + 8, size);
            at += size + 12;
        }
        (wide, high) = (BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(16)), BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(20)));
        int bits = file[24];
        kind = file[25];
        int parts = kind switch { 0 or 3 => 1, 2 => 3, 4 => 2, 6 => 4, _ => throw new InvalidDataException("Unknown kind of PNG") };
        if (bits is not (8 or 16) || file[28] != 0 || wide is < 1 or > 16384 || high is < 1 or > 16384) throw new InvalidDataException("This kind of PNG can't be read");
        each = parts * bits / 8;
        row = wide * each;
        dots = new byte[checked(row * high)];
        packed.Position = 0;
        using var from = new ZLibStream(packed, CompressionMode.Decompress);
        for (int y = 0; y < high; y++)
        {
            int how = from.ReadByte();
            var now = dots.AsSpan(y * row, row);
            from.ReadExactly(now);
            // Each row only has the differences with what's left of it and above it
            for (int x = 0; x < row; x++)
            {
                int left = x >= each ? now[x - each] : 0, up = y > 0 ? dots[(y - 1) * row + x] : 0, both = x >= each && y > 0 ? dots[(y - 1) * row + x - each] : 0;
                now[x] += (byte)(how switch { 1 => left, 2 => up, 3 => (left + up) / 2, 4 => Nearest(left, up, both), _ => 0 });
            }
        }
    }

    static int Nearest(int left, int up, int both)
    {
        int l = Math.Abs(up - both), u = Math.Abs(left - both), b = Math.Abs(left + up - 2 * both);
        return l <= u && l <= b ? left : u <= b ? up : both;
    }

    /// <summary>The color at a place, as strong as light is (linear), and in W how solid it is. Pictures repeat, and v goes up.</summary>
    public Vector4 At(double u, double v)
    {
        int x = Math.Clamp((int)((u - Math.Floor(u)) * wide), 0, wide - 1), y = Math.Clamp((int)((1 - (v - Math.Floor(v))) * high), 0, high - 1), at = y * row + x * each;
        int next = kind is 0 or 3 ? each : each / (kind == 2 ? 3 : kind == 4 ? 2 : 4);
        float Light(byte b) { float c = b / 255f; return c < 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f); }
        if (kind == 3) return new(Light(colors[3 * dots[at]]), Light(colors[3 * dots[at] + 1]), Light(colors[3 * dots[at] + 2]), 1);
        bool gray = kind is 0 or 4;
        return new(Light(dots[at]), Light(dots[at + (gray ? 0 : next)]), Light(dots[at + (gray ? 0 : 2 * next)]), kind is 4 or 6 ? dots[at + each - next] / 255f : 1);
    }
}
