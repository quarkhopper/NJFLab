using System.Numerics;

namespace NJFLab.Simulator;

/// <summary>
/// The outside of something that was made in another program: triangles in meters, in parts of one material each. The middle is at 0 in x and z,
/// and the underside at 0. It doesn't have to be closed, because walls come from the surface itself (Mark).
/// </summary>
public sealed class Model
{
    /// <param name="Name">What the material is called in the file.</param>
    /// <param name="Stuff">The guess of what it's made of, the name of a Stuff.</param>
    public sealed record Part(string Name, float R, float G, float B, string Stuff, float Area, int Pieces);

    public Vector3[] Points = [];
    /// <summary>Three for each triangle.</summary>
    public int[] Corners = [];
    /// <summary>Which part each triangle belongs to.</summary>
    public int[] Of = [];
    public Part[] Parts = [];
    /// <summary>A bone that can bend at its start, from the skeleton of a character. Up is the one that it hangs on, or -1.</summary>
    public sealed record Bone(string Name, int Up, Vector3 At);
    public Bone[] Bones = [];
    /// <summary>Which bone each triangle goes along with, or -1. Empty without bones.</summary>
    public int[] BoneOf = [];
    public Vector3 Size;
    /// <summary>How high it probably is in reality (m), or 0 if nothing in it says so.</summary>
    public float RealHeight;

    /// <param name="file">A binary FBX.</param>
    public static Model Import(string file)
    {
        if (!Path.GetExtension(file).Equals(".fbx", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Only FBX files can be imported for now");
        var root = FbxNode.Read(File.ReadAllBytes(file));
        var objects = root["Objects"] ?? throw new InvalidDataException("There's nothing in this FBX file");
        var byId = objects.Inside.Where(n => n.Id() != 0).GroupBy(n => n.Id()).ToDictionary(g => g.Key, g => g.First());
        // In the order of the file, because faces count the materials of their model in that order
        var links = (root["Connections"]?.All("C") ?? []).Where(c => c.Text(0) == "OO").Select(c => (Child: c.Id(1), Parent: c.Id(2))).ToList();
        var settings = Settings(root["GlobalSettings"]);
        float unit = settings.TryGetValue("UnitScaleFactor", out var u) && u[0] > 0 ? (float)u[0] / 100 : 0.01f;
        bool zUp = settings.TryGetValue("UpAxis", out var up) && up[0] == 2;

        var points = new List<Vector3>();
        var corners = new List<int>();
        var of = new List<int>();
        var slots = new List<(string Name, Vector3 Color)>();
        // The picture on each of them, and the color of the places in it that were used: summed up, with how much in W
        var pictures = new List<Png?>();
        var used = new List<Vector4>();
        var opened = new Dictionary<string, Png?>();
        var paints = (root["Connections"]?.All("C") ?? []).Where(c => c.Text(0) == "OP" && c.Text(3) == "DiffuseColor" && byId.TryGetValue(c.Id(1), out var t) && t.Name == "Texture").GroupBy(c => c.Id(2)).ToDictionary(g => g.Key, g => byId[g.First().Id(1)]["RelativeFilename"]?.Text(0) ?? "");
        var beside = new Lazy<Dictionary<string, string>>(() => Beside(file));
        // A character has bones. Then the clothes are often shapes of their own, so their names say more than those of the materials
        bool bones = objects.All("Model").Any(m => m.Text(2) == "LimbNode");
        var children = links.ToLookup(l => l.Parent, l => l.Child);
        var ups = links.Where(l => byId.TryGetValue(l.Child, out var c) && c.Name == "Model" && byId.TryGetValue(l.Parent, out var p) && p.Name == "Model").GroupBy(l => l.Child).ToDictionary(g => g.Key, g => g.First().Parent);
        long[] bends = [.. objects.All("Model").Where(m => m.Text(2) == "LimbNode" && Bends(m.Text(1).Split('\0')[0])).Select(m => m.Id())];
        int BoneAt(long id) { for (int n = 0; n < 1000; n++) { int b = Array.IndexOf(bends, id); if (b >= 0 || !ups.TryGetValue(id, out id)) return b; } return -1; }
        var boneOfPoint = new List<int>();
        foreach (var shape in objects.All("Geometry").Where(g => g.Text(2) == "Mesh"))
            foreach (long id in links.Where(l => l.Child == shape.Id() && byId.TryGetValue(l.Parent, out var p) && p.Name == "Model").Select(l => l.Parent))
            {
                Matrix4x4 place = Place(byId[id], true);
                for (long at = id; links.FirstOrDefault(l => l.Child == at && byId.TryGetValue(l.Parent, out var p) && p.Name == "Model") is { Parent: not 0 } link && at != link.Parent; at = link.Parent) place *= Place(byId[link.Parent], false);
                int[] mine = [.. links.Where(l => l.Parent == id && byId.TryGetValue(l.Child, out var m) && m.Name == "Material").Select(l => Slot(byId[l.Child], id))];
                double[] v = shape["Vertices"]?.Doubles ?? [];
                int[] faces = shape["PolygonVertexIndex"]?.Ints ?? [], which = shape["LayerElementMaterial"]?["Materials"]?.Ints ?? [];
                double[] uv = shape["LayerElementUV"]?["UV"]?.Doubles ?? [];
                int[] uvOf = shape["LayerElementUV"]?["UVIndex"]?.Ints ?? [];
                int first = points.Count, many = v.Length / 3, start = 0, face = 0;
                for (int i = 0; i < many; i++)
                {
                    var p = Vector3.Transform(new((float)v[3 * i], (float)v[3 * i + 1], (float)v[3 * i + 2]), place) * unit;
                    // Unity counts z the other way around, and without this the model would be a mirror image
                    points.Add(zUp ? new(p.X, p.Z, p.Y) : new(p.X, p.Y, -p.Z));
                }
                boneOfPoint.AddRange(Skinned(shape.Id(), many));
                for (int i = 0; i < faces.Length; i++)
                {
                    if (faces[i] >= 0) continue;
                    int[] around = [.. faces[start..i], ~faces[i]];
                    if (around.Any(n => n < 0 || n >= many)) throw new InvalidDataException("This FBX file is damaged");
                    int slot = which.Length == 0 ? 0 : which[Math.Min(face, which.Length - 1)];
                    slot = mine.Length == 0 ? Slot(null, id) : mine[Math.Clamp(slot, 0, mine.Length - 1)];
                    if (pictures[slot] is { } picture)
                        for (int k = start; k <= i; k++)
                        {
                            int n = uvOf.Length > 0 ? k < uvOf.Length ? uvOf[k] : -1 : k;
                            if (n < 0 || 2 * n + 1 >= uv.Length) continue;
                            var c = picture.At(uv[2 * n], uv[2 * n + 1]);
                            used[slot] += new Vector4(c.X * c.W, c.Y * c.W, c.Z * c.W, c.W);
                        }
                    foreach (int n in Triangles(around, n => points[first + n])) corners.Add(first + n);
                    while (of.Count < corners.Count / 3) of.Add(slot);
                    (start, face) = (i + 1, face + 1);
                }
            }
        for (int n = 0; n < slots.Count; n++) if (used[n].W > 0) slots[n] = (slots[n].Name, new(used[n].X / used[n].W, used[n].Y / used[n].W, used[n].Z / used[n].W));
        if (corners.Count == 0) throw new InvalidDataException("There's no shape in this FBX file");
        if (corners.Count > 3 * 2_000_000) throw new InvalidDataException("This model has more than 2 million triangles. Make it simpler first");

        Vector3 low = new(float.MaxValue), high = new(float.MinValue);
        foreach (int c in corners) (low, high) = (Vector3.Min(low, points[c]), Vector3.Max(high, points[c]));
        if (!float.IsFinite((high - low).LengthSquared()) || (high - low).Length() == 0) throw new InvalidDataException("This model has no size");
        Vector3 zero = new((low.X + high.X) / 2, low.Y, (low.Z + high.Z) / 2);
        var model = new Model { Points = [.. points.Select(p => p - zero)], Corners = [.. corners], Of = [.. of], Size = high - low };
        if (bends.Length > 0 && boneOfPoint.Any(b => b >= 0))
        {
            model.Bones = [.. bends.Select(b => new Bone(byId[b].Text(1).Split('\0')[0], ups.TryGetValue(b, out long over) ? BoneAt(over) : -1, Start(b) - zero))];
            model.BoneOf = [.. Enumerable.Range(0, of.Count).Select(t => { int a = boneOfPoint[corners[3 * t]], b = boneOfPoint[corners[3 * t + 1]], c = boneOfPoint[corners[3 * t + 2]]; return b == c ? b : a; })];
        }
        Profile.Fill(model, slots, bones);
        Rooms.Add(model);
        return model;

        // Which bone each point goes along with most. What doesn't bend by itself, like a finger, counts for the one it hangs on
        int[] Skinned(long shape, int many)
        {
            var best = new int[many];
            Array.Fill(best, -1);
            if (bends.Length == 0) return best;
            var all = new Dictionary<(int Point, int Bone), double>();
            foreach (long cluster in children[shape].Where(c => byId.TryGetValue(c, out var s) && s.Name == "Deformer").SelectMany(c => children[c]).Where(c => byId.TryGetValue(c, out var s) && s.Name == "Deformer"))
            {
                int bone = children[cluster].Where(c => byId.TryGetValue(c, out var b) && b.Name == "Model").Select(BoneAt).DefaultIfEmpty(-1).First();
                int[] which = byId[cluster]["Indexes"]?.Ints ?? [];
                double[] weights = byId[cluster]["Weights"]?.Doubles ?? [];
                if (bone >= 0) for (int n = 0; n < Math.Min(which.Length, weights.Length); n++) all[(which[n], bone)] = all.GetValueOrDefault((which[n], bone)) + weights[n];
            }
            var most = new double[many];
            foreach (var ((point, bone), weight) in all) if (point >= 0 && point < many && weight > most[point]) (most[point], best[point]) = (weight, bone);
            return best;
        }
        Vector3 Start(long bone)
        {
            Matrix4x4 place = Place(byId[bone], false);
            for (int n = 0; n < 1000 && ups.TryGetValue(bone, out bone); n++) place *= Place(byId[bone], false);
            var p = Vector3.Transform(Vector3.Zero, place) * unit;
            return zUp ? new(p.X, p.Z, p.Y) : new(p.X, p.Y, -p.Z);
        }
        int Slot(FbxNode? material, long shape)
        {
            var has = Settings(material);
            var c = has.TryGetValue("DiffuseColor", out var d) && d.Length > 2 ? new Vector3((float)d[0], (float)d[1], (float)d[2]) : new(0.5f);
            string name = material?.Text(1).Split('\0')[0] ?? "";
            var slot = (bones ? $"{byId[shape].Text(1).Split('\0')[0]} ({name})" : name, c);
            if (slots.Contains(slot)) return slots.IndexOf(slot);
            slots.Add(slot);
            used.Add(default);
            pictures.Add(material != null && paints.TryGetValue(material.Id(), out string? paint) ? Painted(paint) : null);
            return slots.Count - 1;
        }
        // The path in the file is that of the PC that made it, so only the name counts
        Png? Painted(string path)
        {
            string name = path.Replace('\\', '/').Split('/')[^1].ToLowerInvariant();
            if (!opened.TryGetValue(name, out var picture)) opened[name] = picture = name.EndsWith(".png") && beside.Value.TryGetValue(name, out string? at) ? Png.Open(at) : null;
            return picture;
        }
    }

    /// <summary>The pictures in the folder of the model and in the folders in there.</summary>
    static Dictionary<string, string> Beside(string file) =>
        Directory.EnumerateFiles(Path.GetDirectoryName(Path.GetFullPath(file))!, "*.png", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2, IgnoreInaccessible = true })
            .Take(5000).GroupBy(f => Path.GetFileName(f).ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First());

    // By the usual names of a skeleton. The rest of it, like fingers, hair and bones that only help with the shape, goes along with what it hangs on
    static readonly string[] bending = ["hip", "hips", "pelvis", "spine", "chest", "neck", "head", "elbow", "wrist", "thigh", "knee", "shin", "calf", "ankle"], ends = ["arm", "leg", "hand", "foot"];
    static readonly string[] helping = ["twist", "roll", "finger", "thumb", "index", "middle", "ring", "little", "pinky", "toe", "toes", "hair", "ear", "ears", "end", "ik", "target", "pole", "jiggle", "helper", "tip", "preserve"];
    static bool Bends(string name)
    {
        string[] words = [.. System.Text.RegularExpressions.Regex.Matches(name, "[A-Z]?[a-z]+|[A-Z]+(?![a-z])").Select(m => m.Value.ToLowerInvariant())];
        return !words.Any(helping.Contains) && words.Any(w => bending.Contains(w) || ends.Any(w.EndsWith));
    }

    static Dictionary<string, double[]> Settings(FbxNode? of) =>
        (of?["Properties70"]?.All("P") ?? []).GroupBy(p => p.Text(0)).ToDictionary(g => g.Key, g => Enumerable.Range(4, Math.Max(0, g.First().Values.Count - 4)).Select(g.First().Number).DefaultIfEmpty(0).ToArray());

    /// <summary>How a model stands in the one around it, by the rules of FBX.</summary>
    static Matrix4x4 Place(FbxNode model, bool shape)
    {
        var has = Settings(model);
        Vector3 Of(string name, float without = 0) => has.TryGetValue(name, out var v) && v.Length > 2 ? new((float)v[0], (float)v[1], (float)v[2]) : new(without);
        static Matrix4x4 Turn(Vector3 d) => Matrix4x4.CreateRotationX(d.X * MathF.PI / 180) * Matrix4x4.CreateRotationY(d.Y * MathF.PI / 180) * Matrix4x4.CreateRotationZ(d.Z * MathF.PI / 180);
        static Matrix4x4 Move(Vector3 by) => Matrix4x4.CreateTranslation(by);
        Vector3 turns = Of("RotationPivot"), grows = Of("ScalingPivot");
        Matrix4x4.Invert(Turn(Of("PostRotation")), out var after);
        var own = shape ? Matrix4x4.CreateScale(Of("GeometricScaling", 1)) * Turn(Of("GeometricRotation")) * Move(Of("GeometricTranslation")) : Matrix4x4.Identity;
        return own * Move(-grows) * Matrix4x4.CreateScale(Of("Lcl Scaling", 1)) * Move(grows + Of("ScalingOffset"))
            * Move(-turns) * after * Turn(Of("Lcl Rotation")) * Turn(Of("PreRotation")) * Move(turns + Of("RotationOffset")) * Move(Of("Lcl Translation"));
    }

    /// <summary>Cuts a face in triangles. Each time a corner goes that sticks out and has no other corner inside of it, so faces with dents work too.</summary>
    static IEnumerable<int> Triangles(int[] around, Func<int, Vector3> at)
    {
        var left = around.ToList();
        Vector3 normal = default;
        for (int n = 0; n < left.Count; n++) normal += Vector3.Cross(at(left[n]) - at(left[0]), at(left[(n + 1) % left.Count]) - at(left[0]));
        while (left.Count > 3)
        {
            int best = 0;
            for (int n = 0; n < left.Count; n++)
            {
                int i = left[(n + left.Count - 1) % left.Count], j = left[n], k = left[(n + 1) % left.Count];
                Vector3 a = at(i), b = at(j), c = at(k);
                bool Inside(Vector3 p) => Vector3.Dot(Vector3.Cross(b - a, p - a), normal) > 0 && Vector3.Dot(Vector3.Cross(c - b, p - b), normal) > 0 && Vector3.Dot(Vector3.Cross(a - c, p - c), normal) > 0;
                if (Vector3.Dot(Vector3.Cross(b - a, c - b), normal) <= 0 || left.Any(o => o != i && o != j && o != k && Inside(at(o)))) continue;
                best = n;
                break;
            }
            yield return left[(best + left.Count - 1) % left.Count];
            yield return left[best];
            yield return left[(best + 1) % left.Count];
            left.RemoveAt(best);
        }
        if (left.Count < 3) yield break;
        foreach (int n in left) yield return n;
    }

    /// <summary>
    /// Marks the cells that the surface goes through: those where it crosses the line from the middle of one cell to the middle of the next, in x, y
    /// or z. So air can't get through it however thin it is, and it never gets thicker than a cell.
    /// </summary>
    /// <param name="place">Where a point of the model is, in meters from the corner of the cells.</param>
    /// <param name="has">Which parts are there.</param>
    /// <param name="found">Hears of each place where it crosses a line: the cell, the triangle, how much of the surface that stands for (m2), which way it
    /// faces, and where it is. All of them together are the whole surface, at any angle.</param>
    public void Mark(bool[] cells, int wide, int high, int deep, double cell, Func<Vector3, Vec3> place, Func<int, bool> has, Action<int, int, double, Vec3, Vec3>? found = null)
    {
        int[] size = [wide, high, deep], stride = [1, wide, wide * high];
        double[][] at = [.. Points.Select(p => { var q = place(p); return new[] { q.X / cell, q.Y / cell, q.Z / cell }; })];
        for (int t = 0; t < Of.Length; t++)
        {
            if (!has(Of[t])) continue;
            double[] a = at[Corners[3 * t]], b = at[Corners[3 * t + 1]], c = at[Corners[3 * t + 2]];
            for (int axis = 0; axis < 3; axis++)
            {
                int u = (axis + 1) % 3, v = (axis + 2) % 3;
                double area = (b[u] - a[u]) * (c[v] - a[v]) - (b[v] - a[v]) * (c[u] - a[u]);
                if (Math.Abs(area) < 1e-12) continue;
                Vec3 e = new(b[0] - a[0], b[1] - a[1], b[2] - a[2]), f = new(c[0] - a[0], c[1] - a[1], c[2] - a[2]), normal = Vec3.Cross(e, f);
                normal *= 1 / Math.Sqrt(Vec3.Dot(normal, normal));
                double faces = Math.Abs(axis == 0 ? normal.X : axis == 1 ? normal.Y : normal.Z);
                // A bit next to the middle, so an edge of two triangles is never exactly on the line and missed by both
                const double Mid = 0.5 + 1.3e-7;
                int From(int k) => Math.Max(0, (int)Math.Ceiling(Math.Min(a[k], Math.Min(b[k], c[k])) - Mid));
                int To(int k) => Math.Min(size[k] - 1, (int)Math.Floor(Math.Max(a[k], Math.Max(b[k], c[k])) - Mid));
                for (int j = From(v); j <= To(v); j++)
                    for (int i = From(u); i <= To(u); i++)
                    {
                        double x = i + Mid - a[u], y = j + Mid - a[v];
                        double p = (x * (c[v] - a[v]) - y * (c[u] - a[u])) / area, q = ((b[u] - a[u]) * y - (b[v] - a[v]) * x) / area;
                        if (p < 0 || q < 0 || p + q > 1) continue;
                        int n = (int)Math.Floor(a[axis] + p * (b[axis] - a[axis]) + q * (c[axis] - a[axis]));
                        if (n < 0 || n >= size[axis]) continue;
                        int at1 = n * stride[axis] + i * stride[u] + j * stride[v];
                        cells[at1] = true;
                        found?.Invoke(at1, t, faces * cell * cell, normal, (new Vec3(a[0], a[1], a[2]) + e * p + f * q) * cell);
                    }
            }
        }
    }

    // ---------------------------------------------------------------- the file that the app reads too (ModelFile.cs)

    public void Save(string file)
    {
        using var to = new BinaryWriter(File.Create(file));
        to.Write("NJM1"u8);
        foreach (int n in new[] { Points.Length, Of.Length, Parts.Length }) to.Write(n);
        foreach (float x in new[] { Size.X, Size.Y, Size.Z, RealHeight }) to.Write(x);
        foreach (var p in Points) { to.Write(p.X); to.Write(p.Y); to.Write(p.Z); }
        foreach (int c in Corners) to.Write(c);
        foreach (int o in Of) to.Write(o);
        foreach (var p in Parts) { to.Write(p.Name); to.Write(p.R); to.Write(p.G); to.Write(p.B); to.Write(p.Stuff); to.Write(p.Area); to.Write(p.Pieces); }
        // Only the simulator needs this, and older files don't have it
        to.Write(Bones.Length);
        foreach (var b in Bones) { to.Write(b.Name); to.Write(b.Up); to.Write(b.At.X); to.Write(b.At.Y); to.Write(b.At.Z); }
        foreach (int b in BoneOf) to.Write(b);
    }

    public static Model Load(string file)
    {
        using var from = new BinaryReader(new MemoryStream(File.ReadAllBytes(file)));
        if (!from.ReadBytes(4).AsSpan().SequenceEqual("NJM1"u8)) throw new InvalidDataException($"{file} isn't a model of Porkshop");
        int points = from.ReadInt32(), triangles = from.ReadInt32(), parts = from.ReadInt32();
        var m = new Model { Size = new(from.ReadSingle(), from.ReadSingle(), from.ReadSingle()), RealHeight = from.ReadSingle(), Points = new Vector3[points], Corners = new int[3 * triangles], Of = new int[triangles], Parts = new Part[parts] };
        for (int n = 0; n < points; n++) m.Points[n] = new(from.ReadSingle(), from.ReadSingle(), from.ReadSingle());
        for (int n = 0; n < m.Corners.Length; n++) m.Corners[n] = from.ReadInt32();
        for (int n = 0; n < triangles; n++) m.Of[n] = from.ReadInt32();
        for (int n = 0; n < parts; n++) m.Parts[n] = new(from.ReadString(), from.ReadSingle(), from.ReadSingle(), from.ReadSingle(), from.ReadString(), from.ReadSingle(), from.ReadInt32());
        if (from.BaseStream.Position == from.BaseStream.Length) return m;
        m.Bones = new Bone[from.ReadInt32()];
        for (int n = 0; n < m.Bones.Length; n++) m.Bones[n] = new(from.ReadString(), from.ReadInt32(), new(from.ReadSingle(), from.ReadSingle(), from.ReadSingle()));
        m.BoneOf = new int[m.Bones.Length == 0 ? 0 : triangles];
        for (int n = 0; n < m.BoneOf.Length; n++) m.BoneOf[n] = from.ReadInt32();
        return m;
    }
}
