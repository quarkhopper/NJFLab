namespace NJFLab.Simulator;

/// <summary>
/// Cracks, between the tetrahedra. Where the stress reaches the strength, two of them let go of each
/// other. What still holds them together gets weaker while the crack opens, and is gone at
/// <see cref="Material.CrackOpening"/>. That costs exactly the crack energy of the material for each m2.
///
/// It starts with the force that was there when it let go. A side that's at an angle to the crack carries
/// less of that force, and so takes less energy: a jagged path through the tetrahedra costs as much as the
/// flat crack it stands for. No correction for the size or the shape of the elements is needed.
/// </summary>
sealed class Cracks
{
    /// <summary>A side between two tetrahedra. A and B are its 6 points in each of them, in the same order.</summary>
    sealed class Side
    {
        public int TetA, TetB, AwayA, AwayB;
        public readonly int[] A = new int[6], B = new int[6];
        public Vec3 Normal; // from A to B
        public double Area, Strength;
        public double[]? Start; // for each of 3 places: the force per m2 when it let go. Null as long as it's whole
        public double[] Widest = [0, 0, 0];
        public double Spring;   // how stiff what holds it is, in Pa per m
        public double Crossing; // how long sound takes to cross the thinnest of both tetrahedra, in s
        public readonly double[] Rest = new double[9], Apart = new double[9], Force = new double[9]; // see Hold
    }

    readonly ElasticSolid solid;
    readonly HashSet<int> torn = []; // the edges of sides that let go, by the number their middle had at the start

    readonly double opening;
    readonly List<Side> sides = [], open = [];
    readonly Side?[] sideOf; // for each tetrahedron, the side across from each corner

    /// <summary>
    /// Energy that the cracks took so far, in J. It's added up from how far they moved and how hard they
    /// held, and not from what they should take, so a mistake in <see cref="Hold"/> shows.
    /// </summary>
    public double Energy { get; private set; }
    /// <summary>How many sides let go. Most of them hardly open.</summary>
    public int Opened => open.Count;

    /// <param name="strength">How strong the material is at a place, as a part of its normal strength. It
    /// belongs to the place in meters and not to the element, so it's the same at each resolution.</param>
    public Cracks(ElasticSolid solid, Material material, Func<Vec3, double> strength)
    {
        this.solid = solid;
        opening = material.CrackOpening;
        var tets = solid.Tets;
        var points = solid.Mesh.Points;
        int count = tets.Length / 10;
        sideOf = new Side?[count * 4];
        var waiting = new Dictionary<(int, int, int), (int Tet, int Away)>();
        for (int t = 0; t < count; t++)
            for (int away = 0; away < 4; away++)
            {
                int[] c = [.. Enumerable.Range(0, 4).Where(n => n != away).Select(n => tets[t * 10 + n]).Order()];
                if (!waiting.Remove((c[0], c[1], c[2]), out var other)) { waiting.Add((c[0], c[1], c[2]), (t, away)); continue; }

                var side = new Side { TetA = other.Tet, AwayA = other.Away, TetB = t, AwayB = away };
                int[] corners = [.. Enumerable.Range(0, 4).Where(n => n != other.Away)];
                for (int n = 0; n < 3; n++)
                {
                    side.A[n] = corners[n];
                    side.A[n + 3] = Middle(corners[n], corners[(n + 1) % 3]);
                }
                for (int n = 0; n < 6; n++) side.B[n] = Array.IndexOf(tets, tets[other.Tet * 10 + side.A[n]], t * 10, 10) - t * 10;

                Vec3 a = points[c[0]], cross = Vec3.Cross(points[c[1]] - a, points[c[2]] - a);
                double length = Math.Sqrt(Vec3.Dot(cross, cross));
                side.Area = length / 2;
                side.Normal = cross * (1 / length);
                if (Vec3.Dot(side.Normal, points[tets[t * 10 + away]] - a) < 0) side.Normal *= -1;
                side.Strength = material.Strength * strength((a + points[c[1]] + points[c[2]]) * (1.0 / 3));
                // As stiff as half the thinnest of both tetrahedra, so the time step can stay the same
                double thin = 3 * Math.Min(solid.Volume(t), solid.Volume(other.Tet)) / side.Area;
                side.Spring = 2 * material.Stiffness / thin;
                side.Crossing = thin / Math.Sqrt(material.Stiffness / material.Density);
                sideOf[side.TetA * 4 + side.AwayA] = sideOf[side.TetB * 4 + side.AwayB] = side;
                sides.Add(side);
            }

        static int Middle(int a, int b) => 4 + Array.IndexOf(TetMesh.Edges, a < b ? (a, b) : (b, a));
    }

    /// <summary>
    /// Lets go where the stress is too high. <paramref name="copy"/> makes a new point just like the
    /// given one, and gives back its number.
    /// </summary>
    public bool Spread(Func<int, int> copy)
    {
        var over = new double[sides.Count];
        ElasticSolid.SumChunks(sides.Count, (from, to) =>
        {
            for (int s = from; s < to; s++) over[s] = Overload(sides[s]);
            return 0;
        }, 512);

        List<int>? letGo = null;
        for (int s = 0; s < over.Length; s++)
            if (over[s] > 0) (letGo ??= []).Add(s);
        if (letGo == null) return false;

        // The one with the highest load goes first, and a tetrahedron lets go of one neighbor at a time.
        // The others get their turn in the next step, if there's still too much stress by then
        var busy = new HashSet<int>();
        bool any = false;
        Span<double> stress = stackalloc double[6];
        foreach (int s in letGo.OrderByDescending(s => over[s]).ThenBy(s => s))
        {
            var side = sides[s];
            if (busy.Contains(side.TetA) || busy.Contains(side.TetB)) continue;
            busy.Add(side.TetA);
            busy.Add(side.TetB);
            side.Start = new double[9];
            for (int j = 0; j < 3; j++)
            {
                StressOn(side, j, stress);
                Vec3 pull = Pull(stress, side.Normal);
                Put(side.Start, j, pull);
                Put(side.Force, j, pull);
                Put(side.Rest, j, pull * (1 / side.Spring));
                side.Widest[j] = Math.Sqrt(Vec3.Dot(pull, pull)) / side.Spring;
            }
            open.Add(side);
            for (int n = 3; n < 6; n++) torn.Add(Edge(side, n));
            Split(side, copy);
            any = true;
        }
        return any;
    }

    /// <summary>The load on a side compared to its strength, or 0 if it holds.</summary>
    double Overload(Side side)
    {
        if (side.Start != null) return 0;
        Span<double> stress = stackalloc double[6];
        StressOn(side, -1, stress);
        double rough = Math.Max(Math.Max(Math.Abs(stress[0]) + Math.Abs(stress[3]) + Math.Abs(stress[5]),
            Math.Abs(stress[1]) + Math.Abs(stress[3]) + Math.Abs(stress[4])), Math.Abs(stress[2]) + Math.Abs(stress[4]) + Math.Abs(stress[5]));
        if (rough < side.Strength) return 0; // the highest pull is never more than this
        double most = HighestPull(stress);
        if (most < side.Strength) return 0;
        // A crack starts on a side that faces the pull. Next to a crack any side may let go, also a steep one:
        // that costs next to nothing, and without it the parts of a crack can't join up
        Vec3 pull = Pull(stress, side.Normal);
        double part = Math.Sqrt(Vec3.Dot(pull, pull)) / most;
        return Vec3.Dot(pull, side.Normal) > 0 && (part >= 0.5 || Torn(side)) ? part * most / side.Strength : 0;
    }

    bool Torn(Side side) => torn.Contains(Edge(side, 3)) || torn.Contains(Edge(side, 4)) || torn.Contains(Edge(side, 5));
    int Edge(Side side, int n) => solid.Mesh.Tets[side.TetA * 10 + side.A[n]];

    /// <summary>The average stress of both tetrahedra, at one of the 3 places on the side or in the middle of it (-1).</summary>
    void StressOn(Side side, int place, Span<double> stress)
    {
        Span<double> shares = stackalloc double[4], other = stackalloc double[6];
        for (int n = 0; n < 3; n++) shares[side.A[n]] = Share(n, place);
        solid.StressAt(side.TetA, shares, stress);
        shares.Clear();
        for (int n = 0; n < 3; n++) shares[side.B[n]] = Share(n, place);
        solid.StressAt(side.TetB, shares, other);
        for (int x = 0; x < 6; x++) stress[x] = (stress[x] + other[x]) / 2;

        static double Share(int n, int place) => place < 0 ? 1.0 / 3 : n == place ? 2.0 / 3 : 1.0 / 6;
    }

    static Vec3 Pull(ReadOnlySpan<double> s, Vec3 n) =>
        new(s[0] * n.X + s[3] * n.Y + s[5] * n.Z, s[3] * n.X + s[1] * n.Y + s[4] * n.Z, s[5] * n.X + s[4] * n.Y + s[2] * n.Z);

    /// <summary>The largest eigenvalue of the stress: how hard it pulls in the direction where that's the most.</summary>
    static double HighestPull(ReadOnlySpan<double> s)
    {
        double mean = (s[0] + s[1] + s[2]) / 3, x = s[0] - mean, y = s[1] - mean, z = s[2] - mean;
        double p = Math.Sqrt((x * x + y * y + z * z + 2 * (s[3] * s[3] + s[4] * s[4] + s[5] * s[5])) / 6);
        if (p == 0) return mean;
        double det = x * (y * z - s[4] * s[4]) - s[3] * (s[3] * z - s[4] * s[5]) + s[5] * (s[3] * s[4] - y * s[5]);
        return mean + 2 * p * Math.Cos(Math.Acos(Math.Clamp(det / (2 * p * p * p), -1, 1)) / 3);
    }

    /// <summary>
    /// Gives both tetrahedra points of their own, but only where nothing around that point holds them
    /// together anymore. At the tip of a crack they stay together.
    /// </summary>
    void Split(Side side, Func<int, int> copy)
    {
        var tets = solid.Tets;
        for (int n = 0; n < 6; n++)
        {
            int point = tets[side.TetA * 10 + side.A[n]];
            if (tets[side.TetB * 10 + side.B[n]] != point) continue;

            // Everything that can be reached from tetrahedron A, going around this point through whole sides
            var reached = new List<(int Tet, int Place)> { (side.TetA, side.A[n]) };
            bool whole = false;
            for (int i = 0; i < reached.Count && !whole; i++)
            {
                var (tet, place) = reached[i];
                for (int away = 0; away < 4; away++)
                {
                    if (place < 4 ? place == away : TetMesh.Edges[place - 4].A == away || TetMesh.Edges[place - 4].B == away) continue;
                    if (sideOf[tet * 4 + away] is not { Start: null } next) continue;
                    int to = next.TetA == tet ? next.TetB : next.TetA;
                    if (reached.Any(r => r.Tet == to)) continue;
                    if (to == side.TetB) { whole = true; break; }
                    reached.Add((to, Array.IndexOf(tets, point, to * 10, 10) - to * 10));
                }
            }
            if (whole) continue;
            int made = copy(point);
            foreach (var (tet, place) in reached) tets[tet * 10 + place] = made;
        }
    }

    bool Gone(Side side, int j) => side.Widest[j] - Size(side, j) / side.Spring >= opening;

    static Vec3 Get(double[] list, int j) => new(list[j * 3], list[j * 3 + 1], list[j * 3 + 2]);
    static void Put(double[] list, int j, Vec3 v) => (list[j * 3], list[j * 3 + 1], list[j * 3 + 2]) = (v.X, v.Y, v.Z);

    static double Size(Side side, int j) => Math.Sqrt(Vec3.Dot(Get(side.Start!, j), Get(side.Start!, j)));

    /// <summary>Adds what still holds the cracks together, and what keeps them from closing too far, to the forces.</summary>
    public void Hold(double[] moved, double step)
    {
        var tets = solid.Tets;
        var forces = solid.TetForceList;
        Span<double> shape = stackalloc double[6];
        foreach (var side in open)
            for (int j = 0; j < 3; j++)
            {
                for (int n = 0; n < 3; n++)
                {
                    double l = n == j ? 2.0 / 3 : 1.0 / 6, next = (n + 1) % 3 == j ? 2.0 / 3 : 1.0 / 6;
                    shape[n] = l * (2 * l - 1);
                    shape[n + 3] = 4 * l * next;
                }
                Vec3 apart = default;
                for (int n = 0; n < 6; n++)
                {
                    int a = tets[side.TetA * 10 + side.A[n]] * 3, b = tets[side.TetB * 10 + side.B[n]] * 3;
                    apart += new Vec3(moved[b] - moved[a], moved[b + 1] - moved[a + 1], moved[b + 2] - moved[a + 2]) * shape[n];
                }

                // It acts like a spring that was already stretched when the crack began, and gets weaker the wider it opens
                double start = Size(side, j), first = start / side.Spring, weight = side.Area / 3;
                Vec3 stretch = apart + Get(side.Rest, j);
                double across = Vec3.Dot(stretch, side.Normal), closed = Math.Min(across, 0);
                Vec3 pulled = stretch - side.Normal * closed;
                double size = Math.Sqrt(Vec3.Dot(pulled, pulled));
                double widest = side.Widest[j] = Math.Max(side.Widest[j], size);
                double opened = Math.Min(widest - first, opening);
                double left = start * (1 - opened / opening); // the force it can still hold at its widest
                Vec3 force = pulled * (left / widest) + side.Normal * (closed * side.Spring);

                // When the load drops, that spring would pull both sides into each other. Nothing real gets shorter
                // like that, so it gives way until they just touch. A bit of friction keeps that calm
                Vec3 before = Get(side.Apart, j);
                double along = size > 0 && left > 0 ? Vec3.Dot(apart, pulled) / size : 0;
                if (along < 0)
                {
                    Put(side.Rest, j, Get(side.Rest, j) + pulled * (along / size * step / (5 * side.Crossing)));
                    force += (apart - before) * (left / widest * 0.02 * side.Crossing / step);
                }

                Energy += weight / 2 * Vec3.Dot(force + Get(side.Force, j), apart - before);
                Put(side.Apart, j, apart);
                Put(side.Force, j, force);
                for (int n = 0; n < 6; n++)
                {
                    double part = weight * shape[n];
                    int a = (side.TetA * 10 + side.A[n]) * 3, b = (side.TetB * 10 + side.B[n]) * 3;
                    forces[a] -= part * force.X; forces[a + 1] -= part * force.Y; forces[a + 2] -= part * force.Z;
                    forces[b] += part * force.X; forces[b + 1] += part * force.Y; forces[b + 2] += part * force.Z;
                }
            }
    }

    /// <summary>In how many pieces the solid is: tetrahedra that hold on to each other in any way are one.</summary>
    public int Pieces()
    {
        int[] piece = [.. Enumerable.Range(0, sideOf.Length / 4)];
        foreach (var side in sides)
            if (side.Start == null || Enumerable.Range(0, 3).Any(j => !Gone(side, j))) piece[Find(side.TetA)] = Find(side.TetB);
        return Enumerable.Range(0, piece.Length).Count(t => piece[t] == t);

        int Find(int t)
        {
            while (piece[t] != t) t = piece[t] = piece[piece[t]];
            return t;
        }
    }
}
