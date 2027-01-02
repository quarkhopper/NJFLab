using System.IO.Compression;
using System.Numerics;
using System.Text;
using NJFLab.Simulator;
using Xunit;

namespace NJFLab.Tests;

public class ModelTests
{
    /// <summary>A binary FBX with a room of 2 x 1 x 3 (in units of 1 cm, times 100) without a front wall if it's open, and a pane of glass in front of it.</summary>
    static byte[] File(bool open, bool packed, string? picture = null)
    {
        double[] v = [-1, 0, -1.5, 1, 0, -1.5, 1, 1, -1.5, -1, 1, -1.5, -1, 0, 1.5, 1, 0, 1.5, 1, 1, 1.5, -1, 1, 1.5];
        var faces = new List<int[]> { new[] { 0, 1, 5, 4 }, new[] { 3, 7, 6, 2 }, new[] { 0, 4, 7, 3 }, new[] { 1, 2, 6, 5 }, new[] { 0, 3, 2, 1 } };
        var which = new List<int> { 0, 0, 0, 0, 0 };
        if (!open) { faces.Add([4, 5, 6, 7]); which.Add(1); }
        int[] corners = [.. faces.SelectMany(f => f[..^1].Append(~f[^1]))];
        static byte[] Value(object of, bool packed)
        {
            var to = new MemoryStream();
            var w = new BinaryWriter(to);
            void Array<T>(char kind, T[] a, int size) where T : struct
            {
                byte[] raw = new byte[a.Length * size];
                Buffer.BlockCopy(a, 0, raw, 0, raw.Length);
                if (packed) { var z = new MemoryStream(); using (var p = new ZLibStream(z, CompressionLevel.Optimal)) p.Write(raw); raw = z.ToArray(); }
                w.Write((byte)kind); w.Write(a.Length); w.Write(packed ? 1 : 0); w.Write(raw.Length); w.Write(raw);
            }
            switch (of)
            {
                case string s: byte[] text = Encoding.UTF8.GetBytes(s); w.Write((byte)'S'); w.Write(text.Length); w.Write(text); break;
                case long l: w.Write((byte)'L'); w.Write(l); break;
                case int i: w.Write((byte)'I'); w.Write(i); break;
                case double d: w.Write((byte)'D'); w.Write(d); break;
                case double[] d: Array('d', d, 8); break;
                case int[] i: Array('i', i, 4); break;
            }
            return to.ToArray();
        }
        var file = new MemoryStream();
        var to = new BinaryWriter(file);
        void Node(string name, object[] values, params Action[] inside)
        {
            long start = file.Position;
            byte[][] all = [.. values.Select(x => Value(x, packed))];
            to.Write(0); to.Write(all.Length); to.Write(all.Sum(a => a.Length)); to.Write((byte)name.Length); to.Write(Encoding.ASCII.GetBytes(name));
            foreach (var a in all) to.Write(a);
            foreach (var each in inside) each();
            if (inside.Length > 0) to.Write(new byte[13]);
            long end = file.Position;
            file.Position = start; to.Write((int)end); file.Position = end;
        }
        Action P(string name, params object[] values) => () => Node("P", [name, "", "", "", .. values]);
        Action Color(long id, string name, double r, double g, double b) => () => Node("Material", [id, name + "\0\u0001Material", ""], () => Node("Properties70", [], P("DiffuseColor", r, g, b)));
        Action Link(long child, long parent) => () => Node("C", ["OO", child, parent]);
        to.Write(Encoding.ASCII.GetBytes("Kaydara FBX Binary  \0\u001a\0")); to.Write(7400);
        Node("GlobalSettings", [], () => Node("Properties70", [], P("UpAxis", 1), P("UnitScaleFactor", 1.0)));
        Node("Objects", [],
            () => Node("Geometry", [1L, "\0\u0001Geometry", "Mesh"], () => Node("Vertices", [v]), () => Node("PolygonVertexIndex", [corners]), () => Node("LayerElementMaterial", [0], () => Node("Materials", [which.ToArray()])), () => Node("LayerElementUV", [0], () => Node("UV", [new[] { 0.25, 0.5, 0.75, 0.5 }]), () => Node("UVIndex", [corners.Select(_ => 1).ToArray()]))),
            () => Node("Model", [2L, "Room\0\u0001Model", "Mesh"], () => Node("Properties70", [], P("Lcl Scaling", 100.0, 100.0, 100.0), P("Lcl Translation", 500.0, 0.0, 0.0))),
            Color(3, "Bricks", 0.5, 0.1, 0.1), Color(4, "WindowGlass", 0, 0, 0),
            () => Node("Texture", [5L, "Paint\0\u0001Texture", ""], () => Node("RelativeFilename", [picture is null ? "" : @"D:\elsewhere\" + picture])));
        Node("Connections", [], Link(2, 0), Link(1, 2), Link(3, 2), Link(4, 2), () => Node("C", ["OP", 5L, 3L, "DiffuseColor"]));
        to.Write(new byte[13]);
        return file.ToArray();
    }

    static Model Room(bool open, bool packed = true)
    {
        string file = Path.Combine(Path.GetTempPath(), $"porkshop-{Guid.NewGuid():N}.fbx");
        System.IO.File.WriteAllBytes(file, File(open, packed));
        try { return Model.Import(file); } finally { System.IO.File.Delete(file); }
    }

    /// <summary>Somebody isn't made of plaster and roof tiles, and a house isn't somebody.</summary>
    [Theory, InlineData("Body", "Hair_Front", "Pork", "Hair"), InlineData("Hoodie", "Skin", "Cloth", "Pork", true), InlineData("Headstone", "WoodBody", "Stone", "Wood")]
    public void KnowsACharacter(string a, string b, string first, string second, bool bones = false)
    {
        var m = Room(false);
        Profile.Fill(m, [(a, new(0.5f)), (b, new(0.5f))], bones);
        Assert.Equal([first, second], new[] { a, b }.Select(n => m.Parts.First(p => p.Name == n).Stuff));
    }

    // A building of 10 x 9 x 8 m, with its walls and roof, and without what's on this side if it's open
    static Model House(bool open)
    {
        Vector3[] at = [.. Enumerable.Range(0, 8).Select(n => new Vector3((n & 1) * 10 - 5, (n >> 1 & 1) * 9, (n >> 2) * 8 - 4))];
        int[][] sides = [[0, 1, 3, 2], [4, 6, 7, 5], [0, 2, 6, 4], [1, 5, 7, 3], [2, 3, 7, 6]];
        var model = new Model { Points = at, Size = new(10, 9, 8), Corners = [.. sides.Skip(open ? 1 : 0).SelectMany(s => new[] { s[0], s[1], s[2], s[0], s[2], s[3] })], Parts = [new("Wall", 1, 1, 1, "Plaster", 1, 1)] };
        model.Of = new int[model.Corners.Length / 3];
        return model;
    }

    /// <summary>A closed building gets floors and walls inside, that stay inside. What's open gets none, and neither does something small.</summary>
    [Fact]
    public void ABuildingGetsFloors()
    {
        var m = House(false);
        int had = m.Of.Length;
        Rooms.Add(m);
        float Area(string name) => m.Parts.First(p => p.Name.StartsWith(name)).Area;
        Assert.InRange(Area("Floors"), 2 * 80 * 0.9f, 2 * 80 * 1.1f); // at 3 and 6 m
        Assert.InRange(Area("Shear walls"), 9 * 18 * 0.8f, 9 * 18 * 1.1f); // without the doors
        Assert.True(Area("Inner walls") > 0);
        Assert.All(m.Corners.Skip(3 * had), c => Assert.True(MathF.Abs(m.Points[c].X) < 5.15f && MathF.Abs(m.Points[c].Z) < 4.15f && m.Points[c].Y is >= 0 and < 9.15f));
        Assert.Equal(m.Corners.Length, 3 * m.Of.Length);

        var open = House(true);
        Rooms.Add(open);
        Assert.Single(open.Parts);
        var small = Room(false);
        Assert.Equal(2, small.Parts.Length);
    }

    /// <summary>A PNG of two dots next to each other, red and blue.</summary>
    static byte[] RedAndBlue(bool seeThrough)
    {
        var to = new MemoryStream();
        void Chunk(string name, byte[] data) { to.Write([0, 0, 0, (byte)data.Length]); to.Write(Encoding.ASCII.GetBytes(name)); to.Write(data); to.Write(new byte[4]); }
        var z = new MemoryStream();
        // The second dot says how it differs from the first
        using (var p = new ZLibStream(z, CompressionLevel.Optimal)) p.Write(seeThrough ? [1, 255, 0, 0, 255, 1, 0, 255, 0] : [1, 255, 0, 0, 1, 0, 255]);
        to.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        Chunk("IHDR", [0, 0, 0, 2, 0, 0, 0, 1, 8, (byte)(seeThrough ? 6 : 2), 0, 0, 0]);
        Chunk("IDAT", z.ToArray());
        Chunk("IEND", []);
        return to.ToArray();
    }

    /// <summary>A part gets the color of the places in its picture that it uses, wherever the picture was on the PC that made it. Without the picture it keeps the color of its material.</summary>
    [Theory, InlineData(true, false), InlineData(true, true), InlineData(false, false)]
    public void TakesTheColorFromAPicture(bool there, bool seeThrough)
    {
        string folder = Directory.CreateTempSubdirectory("porkshop-").FullName;
        try
        {
            System.IO.File.WriteAllBytes(Path.Combine(folder, "room.fbx"), File(false, true, "Paint.png"));
            Directory.CreateDirectory(Path.Combine(folder, "Textures"));
            if (there) System.IO.File.WriteAllBytes(Path.Combine(folder, "Textures", "paint.PNG"), RedAndBlue(seeThrough));
            var bricks = Model.Import(Path.Combine(folder, "room.fbx")).Parts.First(p => p.Name == "Bricks");
            Assert.Equal(there ? new Vector3(0, 0, 1) : new(0.5f, 0.1f, 0.1f), new(bricks.R, bricks.G, bricks.B));
        }
        finally { Directory.Delete(folder, true); }
    }

    /// <summary>A file can have only grays, while the names of its materials say which color it was. What has a color keeps it, and a face gets the color of the skin.</summary>
    [Fact]
    public void GrayGetsTheColorOfItsName()
    {
        Vector3 Color(string name, Vector3 color, string other = "Wall", Vector3? had = null, bool bones = false)
        {
            var m = Room(false);
            Profile.Fill(m, [(name, color), (other, had ?? new(0.5f))], bones);
            var part = m.Parts.First(p => p.Name == name);
            return new(part.R, part.G, part.B);
        }
        Vector3 blue = Color("LightBlue", new(0.48f)), pale = Color("WhiteBlue", new(0.48f));
        Assert.True(blue.Z > 1.5f * blue.X);
        Assert.InRange(pale.Z / pale.X, 1.1f, 0.9f * blue.Z / blue.X);
        Assert.Equal(new(0.5f), Color("Grey", new(0.5f)));
        Assert.Equal(new(0.5f), Color("Shredded", new(0.5f))); // there's no red in it
        Assert.Equal(new(0.1f, 0.4f, 0.1f), Color("BlueDoor", new(0.1f, 0.4f, 0.1f)));
        Assert.Equal(new(0.8f, 0.6f, 0.5f), Color("Head", new(0.8f), "Body", new(0.8f, 0.6f, 0.5f), true));
    }

    [Theory, InlineData(true), InlineData(false)]
    public void ReadsAnFbx(bool packed)
    {
        var m = Room(false, packed);
        Assert.Equal(new Vector3(2, 1, 3), m.Size); // moved back to the middle, and in meters
        Assert.Equal(12, m.Of.Length);
        Assert.Equal([("Bricks", "Brick"), ("WindowGlass", Stuff.Glass.Name)], m.Parts.Select(p => (p.Name, p.Stuff)));
        Assert.Equal(20, m.Parts[0].Area, 1e-3);
        Assert.Equal(2, m.Parts[1].Area, 1e-3);
        // The glass was at the front (+z), and that's the other side in the app
        Assert.All(Enumerable.Range(0, 12).Where(t => m.Of[t] == 1), t => Assert.Equal(-1.5f, m.Points[m.Corners[3 * t]].Z, 1e-4f));

        string file = Path.GetTempFileName();
        m.Save(file);
        var same = Model.Load(file);
        System.IO.File.Delete(file);
        Assert.Equal((m.Size, m.Points.Length, m.Corners.Length), (same.Size, same.Points.Length, same.Corners.Length));
        Assert.Equal(m.Parts, same.Parts);
    }

    [Fact]
    public void DamagedFilesSaySo()
    {
        byte[] good = File(false, true);
        var dice = new Random(1);
        Assert.Throws<InvalidDataException>(() => FbxNode.Read(new byte[100]));
        for (int n = 0; n < 300; n++)
        {
            byte[] bad = n % 2 == 0 ? good[..dice.Next(40, good.Length)] : [.. good];
            if (n % 2 == 1) for (int k = 0; k < 5; k++) bad[dice.Next(27, bad.Length)] = (byte)dice.Next(256);
            string file = Path.Combine(Path.GetTempPath(), $"porkshop-{Guid.NewGuid():N}.fbx");
            System.IO.File.WriteAllBytes(file, bad);
            try { Model.Import(file); } catch (InvalidDataException) { } finally { System.IO.File.Delete(file); }
        }
    }

    /// <summary>However it's turned, air gets nowhere through the surface, and a wall is at most a cell thick.</summary>
    [Theory, InlineData(0, 0.1), InlineData(17, 0.1), InlineData(45, 0.13), InlineData(80, 0.31)]
    public void WallsHaveNoHoles(double degrees, double cell)
    {
        var m = Room(false);
        int n = (int)(5 / cell);
        double cos = Math.Cos(degrees * Math.PI / 180), sin = Math.Sin(degrees * Math.PI / 180);
        bool[] Cells(bool glass)
        {
            var cells = new bool[n * n * n];
            m.Mark(cells, n, n, n, cell, p => new(2.5 + cos * p.X - sin * p.Z, 2 + 0.7 * p.Y + 0.4 * p.X, 2.5 + sin * p.X + cos * p.Z), part => glass || Stuff.Of(m.Parts[part].Stuff).Stops);
            return cells;
        }
        bool Inside(bool[] walls)
        {
            var seen = new bool[walls.Length];
            var todo = new Stack<int>([0]);
            while (todo.TryPop(out int i))
            {
                if (seen[i] || walls[i]) continue;
                seen[i] = true;
                int x = i % n, y = i / n % n, z = i / n / n;
                if (x > 0) todo.Push(i - 1); if (x < n - 1) todo.Push(i + 1);
                if (y > 0) todo.Push(i - n); if (y < n - 1) todo.Push(i + n);
                if (z > 0) todo.Push(i - n * n); if (z < n - 1) todo.Push(i + n * n);
            }
            return seen[(int)(2.5 / cell) + n * ((int)(2.35 / cell) + n * (int)(2.5 / cell))];
        }
        bool[] closed = Cells(true);
        Assert.False(Inside(closed));
        Assert.True(Inside(Cells(false))); // through the window, once the glass is gone
        Assert.InRange(closed.Count(c => c) * cell * cell, 22 * 0.7, 22 * 1.8);
    }

    /// <summary>A bomb in a closed room keeps its fire inside, and without the window the fire comes out of that side.</summary>
    [Theory, InlineData(0), InlineData(30)]
    public void FireOnlyComesOutOfTheWindow(double turn)
    {
        var model = Room(false);
        var house = new Thing(Kind.Model, "House", Wide: 4, High: 3, Deep: 5, Turn: turn, Model: "room");
        var dials = new PlacedScene().Standard.With("airCell", 0.25).With("duration", 0.1).With("fuelBits", 5000).With("graphics", 0);
        double cos = Math.Cos(turn * Math.PI / 180), sin = Math.Sin(turn * Math.PI / 180);
        // How far the soot gets, out of the front (-z) and to any other side
        (double Front, double Other) Far(string window)
        {
            Frame? last = null;
            new PlacedScene([new(Kind.Bomb, "Bomb", Y: 1.5, Fuel: 1), house with { Stuffs = ["Brick", window] }], _ => model).Run(dials, f => last = f);
            Assert.Empty(last!.Tets); // the app draws the model itself
            var fire = last.Fire!;
            double front = -9, other = -9;
            for (int i = 0; i < fire.Values.Length / 2; i++)
            {
                if ((double)fire.Values[2 * i + 1] < 1e-3) continue;
                double x = fire.Low.X + (i % fire.Wide + 0.5) * fire.Cell, y = (i / fire.Wide % fire.High + 0.5) * fire.Cell, z = fire.Low.Z + (i / fire.Wide / fire.High + 0.5) * fire.Cell;
                (x, z) = (cos * x + sin * z, cos * z - sin * x); // the way the house sees it
                front = Math.Max(front, -z - 2.5);
                if (-z < 2.5) other = Math.Max(other, Math.Max(Math.Abs(x) - 2, Math.Max(z - 2.5, y - 3)));
            }
            return (front, other);
        }
        var (shut, around) = Far("Brick");
        Assert.InRange(shut, -2, 0.2);
        Assert.InRange(around, -2, 0.2);
        Assert.True(Far(Stuff.Glass.Name).Front > 1);
    }

    /// <summary>A building is cut in shards, and until it breaks that's exactly the model: as much surface in each part, in the same places.</summary>
    [Theory, InlineData(0, 0.25), InlineData(25, 0.2)]
    public void CuttingChangesNothing(double turn, double cell)
    {
        var m = Room(false);
        int n = (int)(6 / cell);
        var air = new Air(n, n, n, cell, [Edge.Still, Edge.Wall, Edge.Still], [Edge.Still, Edge.Still, Edge.Still], fuel: Fuel.Kerosene) { OnGraphics = true };
        double cos = Math.Cos(turn * Math.PI / 180), sin = Math.Sin(turn * Math.PI / 180);
        Vec3 zero = new(3, 0, 3);
        Vec3 Place(Vector3 p) => zero + new Vec3(cos * p.X - sin * p.Z, 0.05 + p.Y, sin * p.X + cos * p.Z);
        var breaking = new Breaking(air, zero);
        breaking.Add(m, Place, part => Stuff.Of(m.Parts[part].Stuff));
        var walls = breaking.Cells.ToHashSet();
        air.Block(at => walls.Contains((int)(at.X / cell) + n * ((int)(at.Y / cell) + n * (int)(at.Z / cell))));
        breaking.Stand(_ => 1);
        var shards = breaking.Cut(1);
        Assert.Equal(7 * shards.Pieces.Length / 3, breaking.Moved().Length);
        // Nobody can look in to a loose piece: where its surface ends, there's a side. A piece can have faces of more than one part, that close each other off
        List<((int, int, int, int), (int, int, int, int))> outer = [], inner = [];
        foreach (var (_, _, surface, points, piece) in shards.Lists)
        {
            (int, int, int, int) Key(int i) => (piece[i] & ~Shards.Late, (int)MathF.Round(points[i].X * 2000), (int)MathF.Round(points[i].Y * 2000), (int)MathF.Round(points[i].Z * 2000));
            for (int i = 0; i < points.Count; i++)
            {
                var (a, b) = (Key(i), Key(i % 3 == 2 ? i - 2 : i + 1));
                (i < surface ? outer : inner).Add(a.CompareTo(b) < 0 ? (a, b) : (b, a));
            }
        }
        var there = inner.ToHashSet();
        // The surface is there from both sides, so where it ends a side of it is there twice, and else four times
        var ends = outer.GroupBy(s => s).Where(s => s.Count() == 2).Select(s => s.Key).ToList();
        Assert.True(ends.Count > 100);
        Assert.InRange(ends.Count(s => !there.Contains(s)), 0, ends.Count / 200);
        foreach (var (_, part, surface, points, piece) in shards.Lists)
        {
            double area = 0;
            for (int i = 0; i < surface; i += 3) area += Vector3.Cross(points[i + 1] - points[i], points[i + 2] - points[i]).Length() / 2;
            Assert.Equal(2 * m.Parts[part].Area, area, 2e-3 * area); // from both sides
            Assert.True(piece.Distinct().Count() > 5);
            Assert.All(points.Take(surface), p =>
            {
                double x = cos * p.X + sin * p.Z, z = cos * p.Z - sin * p.X;
                Assert.InRange(Math.Max(Math.Abs(x) - 1, Math.Max(Math.Abs(z) - 1.5, Math.Abs(p.Y - 0.55) - 0.5)), -1e-3, 1e-3);
            });
        }
    }

    /// <summary>What splits is cut in bits that together are as much surface as before.</summary>
    [Fact]
    public void BitsAreCutFromTheModel()
    {
        var model = Room(false);
        double first = 0, all = 0;
        var seen = new List<Shards>();
        Frame? last = null;
        new PlacedScene([new(Kind.Bomb, "Bomb", Y: 1.5, Fuel: 5), new(Kind.Model, "House", Wide: 2, High: 1, Deep: 3, Model: "room")], _ => model).Run(
            new PlacedScene().Standard.With("airCell", 0.2).With("duration", 0.1).With("fuelBits", 5000).With("framesPerSecond", 100), f => { if (f.Shards != null) seen.Add(f.Shards); last = f; });
        Assert.True(seen.Count > 1);
        // All zeros means that it split
        bool Gone(int p) => p >= 0 && Enumerable.Range(0, 7).All(k => last!.Moved![7 * p + k] == 0);
        foreach (var shards in seen)
            foreach (var (_, _, surface, points, piece) in shards.Lists)
                for (int i = 0; i < surface; i += 3)
                {
                    double area = Vector3.Cross(points[i + 1] - points[i], points[i + 2] - points[i]).Length() / 4;
                    if (shards.First == 0) first += area;
                    if (!Gone(piece[i])) all += area;
                }
        Assert.Equal(first, all, 1e-2 * first);
    }

    /// <summary>A bomb in a closed brick room blows out the window first, and the fire follows. A weak one leaves the walls standing, and a strong one doesn't.</summary>
    [Fact]
    public void WindowsGoFirst()
    {
        var model = Room(false);
        var dials = new PlacedScene().Standard.With("airCell", 0.25).With("duration", 0.15).With("fuelBits", 5000).With("framesPerSecond", 100);
        // How much of the glass and of the walls has moved half a meter, and how far soot gets in front of the window
        (double Glass, double Brick, double Soot) After(double fuel)
        {
            Frame? last = null;
            Shards? cut = null;
            new PlacedScene([new(Kind.Bomb, "Bomb", Y: 1.5, Fuel: fuel), new(Kind.Model, "House", Wide: 4, High: 3, Deep: 5, Model: "room")], _ => model).Run(dials, f => (last, cut) = (f, cut ?? f.Shards));
            double[] gone = new double[2];
            foreach (var (_, part, _, _, piece) in cut!.Lists)
            {
                int[] mine = [.. piece.Where(p => p >= 0).Distinct()];
                gone[part] = mine.Count(p => Enumerable.Range(0, 3).Sum(a => Math.Pow(last!.Moved![7 * p + a] - cut.Pieces[3 * p + a], 2)) > 0.25) / (double)mine.Length;
            }
            var fire = last!.Fire!;
            double far = Enumerable.Range(0, fire.Values.Length / 2).Where(i => (double)fire.Values[2 * i + 1] > 1e-3).Max(i => -(fire.Low.Z + (i / fire.Wide / fire.High + 0.5) * fire.Cell) - 2.5);
            return (gone[1], gone[0], far);
        }
        var weak = After(0.3);
        Assert.InRange(weak.Glass, 0.5, 1);
        Assert.InRange(weak.Brick, 0, 0.4);
        Assert.True(weak.Soot > 0.5);
        Assert.True(After(5).Brick > weak.Brick);
    }

    /// <summary>The app can't share code with the simulator, so it has a list of its own.</summary>
    [Fact]
    public void TheAppKnowsTheSameMaterials()
    {
        string folder = AppContext.BaseDirectory;
        while (!System.IO.File.Exists(Path.Combine(folder, "NJFLab.slnx"))) folder = Path.GetDirectoryName(folder)!;
        string app = System.IO.File.ReadAllText(Path.Combine(folder, "Viewer", "Assets", "NJFLab", "ModelFile.cs")), list = app[app.IndexOf("Stuffs = {")..];
        list = list[..list.IndexOf('}')].Replace("Glass", "\"Glass\"").Replace("Open", "\"Left out\"");
        Assert.Equal(Stuff.All.Select(s => s.Name), list.Split('"').Where((_, n) => n % 2 == 1));
    }
}
