namespace NJFLab.Simulator;

/// <summary>
/// Loose chunks that fly on. Once a solid has broken, its chunks hardly bend anymore, so each one is stiff from here on. That
/// makes steps possible that are hundreds of times longer. They fly, tumble, fall, bump in to each other and come to rest on the ground,
/// at y = 0. What was still held stays where it is.
///
/// For bumping in to each other, each tetrahedron is the largest ball that fits in it. Those don't overlap when chunks still lie
/// against each other along a jagged crack. The ground feels the real corners.
/// </summary>
public sealed class Chunks
{
    const double Gravity = 9.81, Bounce = 0.2, Rubs = 0.6; // for concrete on concrete. Both are assumptions
    const double Calm = 0.5;     // m/s, slower than this nothing bounces
    const double Longest = 1e-3; // s
    const int Rounds = 6;

    sealed class Body
    {
        public double Mass, Room, Far; // kg, m3, and how far its furthest corner is from the middle
        public double PerMass;         // 1 / mass, or 0 for what's held
        public Vec3 At, Speed, Spin;   // Spin is the angular momentum
        public double W = 1, X, Y, Z;  // how it turned since the start
        public double[] Still = [];    // the inverse of its inertia, as it was at the start
        public readonly List<Vec3> Corners = [];

        public Vec3 Turn(Vec3 v)
        {
            Vec3 q = new(X, Y, Z), t = Vec3.Cross(q, v) * 2;
            return v + t * W + Vec3.Cross(q, t);
        }
        public Vec3 Back(Vec3 v)
        {
            Vec3 q = new(-X, -Y, -Z), t = Vec3.Cross(q, v) * 2;
            return v + t * W + Vec3.Cross(q, t);
        }
        /// <summary>How fast it turns (rad/s), from angular momentum.</summary>
        public Vec3 Turning(Vec3 spin)
        {
            Vec3 b = Back(spin);
            return Turn(new(Still[0] * b.X + Still[1] * b.Y + Still[2] * b.Z, Still[1] * b.X + Still[3] * b.Y + Still[4] * b.Z, Still[2] * b.X + Still[4] * b.Y + Still[5] * b.Z));
        }
        public Vec3 SpeedAt(Vec3 arm) => Speed + Vec3.Cross(Turning(Spin), arm);
        /// <summary>How easily a push in this direction moves the place at the end of this arm, in 1/kg.</summary>
        public double Gives(Vec3 arm, Vec3 way)
        {
            if (PerMass == 0) return 0;
            Vec3 c = Vec3.Cross(arm, way);
            return PerMass + Vec3.Dot(c, Turning(c));
        }
        public void Push(Vec3 arm, Vec3 push)
        {
            if (PerMass == 0) return;
            Speed += push * PerMass;
            Spin += Vec3.Cross(arm, push);
        }
        public void Roll(double step)
        {
            var (w, x, y, z) = (W, X, Y, Z);
            By(Turning(Spin) * (step / 2));
            Vec3 middle = Turning(Spin) * step; // from halfway, or a tumbling chunk gains energy
            (W, X, Y, Z) = (w, x, y, z);
            By(middle);
        }
        void By(Vec3 angle)
        {
            double far = Math.Sqrt(Vec3.Dot(angle, angle)), c = Math.Cos(far / 2), part = far > 1e-12 ? Math.Sin(far / 2) / far : 0.5;
            double x = angle.X * part, y = angle.Y * part, z = angle.Z * part;
            (W, X, Y, Z) = (c * W - x * X - y * Y - z * Z, c * X + x * W + y * Z - z * Y, c * Y - x * Z + y * W + z * X, c * Z + x * Y - y * X + z * W);
            double size = 1 / Math.Sqrt(W * W + X * X + Y * Y + Z * Z);
            (W, X, Y, Z) = (W * size, X * size, Y * size, Z * size);
        }
    }
    readonly record struct Ball(int Body, Vec3 Place, double Radius);
    readonly record struct Touch(int A, int B, Vec3 ArmA, Vec3 ArmB, Vec3 Way, double Deep); // B is -1 for the ground, and Way points to A

    readonly List<Body> bodies = [];
    readonly List<Ball> balls = [];
    readonly List<(int Body, Vec3 Place)> points = []; // of the solids, to draw them
    readonly int[] tets;
    readonly bool inAir;
    readonly double widest, thin;
    readonly Vec3[] now;
    readonly int[] next;
    readonly Dictionary<(int, int, int), int> cells = [];
    readonly List<Touch> touches = [];

    public double Time { get; private set; }
    public int Count => bodies.Count(b => b.PerMass > 0);
    /// <summary>In J: what bumps and rubbing took, what the air took, and what it cost to push chunks out of each other.</summary>
    public double Bumped { get; private set; }
    public double Dragged { get; private set; }
    public double PushedOut { get; private set; }
    /// <summary>In J. What was held counts for nothing.</summary>
    public double Energy => bodies.Where(b => b.PerMass > 0).Sum(b => b.Mass * (Vec3.Dot(b.Speed, b.Speed) / 2 + Gravity * b.At.Y) + Vec3.Dot(b.Spin, b.Turning(b.Spin)) / 2);
    public Vec3 Momentum => bodies.Where(b => b.PerMass > 0).Aggregate(new Vec3(), (sum, b) => sum + b.Speed * b.Mass);
    public double Fastest => bodies.Max(b => b.PerMass > 0 ? Math.Sqrt(Vec3.Dot(b.Speed, b.Speed)) : 0);
    public double Lowest => bodies.Min(b => b.Corners.Min(c => (b.At + b.Turn(c)).Y));
    public IEnumerable<(double Mass, Vec3 At)> Loose => bodies.Where(b => b.PerMass > 0).Select(b => (b.Mass, b.At));

    /// <param name="air">Off to fly without any drag.</param>
    public Chunks(IReadOnlyList<MovingSolid> solids, bool air = true)
    {
        inAir = air;
        Time = solids.Max(s => s.Time);
        var all = new List<int>();
        foreach (var solid in solids)
        {
            int first = points.Count;
            var (mass, at, speed, held, corners, piece) = solid.Broken();
            var bodyOf = new Dictionary<int, int>();
            var owner = new int[mass.Length];
            Array.Fill(owner, -1);
            for (int t = 0; t < piece.Length; t++)
            {
                if (!bodyOf.TryGetValue(piece[t], out int b)) { bodyOf[piece[t]] = b = bodies.Count; bodies.Add(new() { PerMass = 1 }); }
                for (int n = 0; n < 10; n++)
                {
                    int p = corners[t * 10 + n];
                    owner[p] = b;
                    if (held[p]) bodies[b].PerMass = 0;
                    if (n < 4) all.Add(first + p);
                }
            }
            for (int p = 0; p < mass.Length; p++)
            {
                if (owner[p] < 0) continue;
                var b = bodies[owner[p]];
                b.Mass += mass[p];
                b.At += at[p] * mass[p];
                b.Speed += speed[p] * mass[p];
            }
            foreach (int n in bodyOf.Values)
            {
                var b = bodies[n];
                b.At *= 1 / b.Mass;
                b.Speed *= b.PerMass / b.Mass;
                b.PerMass /= b.Mass;
            }
            var heavy = bodyOf.Values.ToDictionary(b => b, _ => new double[6]); // xx, xy, xz, yy, yz, zz
            for (int p = 0; p < mass.Length; p++)
            {
                if (owner[p] < 0) { points.Add((0, default)); continue; }
                var b = bodies[owner[p]];
                Vec3 arm = at[p] - b.At;
                points.Add((owner[p], arm));
                b.Spin += Vec3.Cross(arm, speed[p]) * mass[p];
                var i = heavy[owner[p]];
                i[0] += mass[p] * (arm.Y * arm.Y + arm.Z * arm.Z); i[3] += mass[p] * (arm.X * arm.X + arm.Z * arm.Z); i[5] += mass[p] * (arm.X * arm.X + arm.Y * arm.Y);
                i[1] -= mass[p] * arm.X * arm.Y; i[2] -= mass[p] * arm.X * arm.Z; i[4] -= mass[p] * arm.Y * arm.Z;
            }
            foreach (var (n, i) in heavy)
            {
                var b = bodies[n];
                if (b.PerMass == 0) { b.Spin = default; b.Still = new double[6]; continue; }
                double det = i[0] * (i[3] * i[5] - i[4] * i[4]) - i[1] * (i[1] * i[5] - i[4] * i[2]) + i[2] * (i[1] * i[4] - i[3] * i[2]);
                b.Still = [(i[3] * i[5] - i[4] * i[4]) / det, (i[2] * i[4] - i[1] * i[5]) / det, (i[1] * i[4] - i[2] * i[3]) / det, (i[0] * i[5] - i[2] * i[2]) / det, (i[1] * i[2] - i[0] * i[4]) / det, (i[0] * i[3] - i[1] * i[1]) / det];
            }
            var seen = new HashSet<int>();
            for (int t = 0; t < piece.Length; t++)
            {
                int n = bodyOf[piece[t]];
                var b = bodies[n];
                Vec3[] c = [.. Enumerable.Range(0, 4).Select(k => at[corners[t * 10 + k]] - b.At)];
                for (int k = 0; k < 4; k++)
                    if (seen.Add(corners[t * 10 + k])) { b.Corners.Add(c[k]); b.Far = Math.Max(b.Far, Length(c[k])); }
                double room = Math.Abs(Vec3.Dot(Vec3.Cross(c[1] - c[0], c[2] - c[0]), c[3] - c[0])) / 6;
                b.Room += room;
                double[] sides = [Side(c[1], c[2], c[3]), Side(c[0], c[2], c[3]), Side(c[0], c[1], c[3]), Side(c[0], c[1], c[2])];
                double skin = sides.Sum();
                balls.Add(new(n, (c[0] * sides[0] + c[1] * sides[1] + c[2] * sides[2] + c[3] * sides[3]) * (1 / skin), 3 * room / skin));
            }
        }
        tets = [.. all];
        now = new Vec3[balls.Count];
        next = new int[balls.Count];
        widest = balls.Max(b => b.Radius);
        thin = balls.Select(b => b.Radius).Order().ElementAt(balls.Count / 10);

        static double Side(Vec3 a, Vec3 b, Vec3 c) => Length(Vec3.Cross(b - a, c - a)) / 2;
    }

    static double Length(Vec3 v) => Math.Sqrt(Vec3.Dot(v, v));

    public void Advance(double until)
    {
        while (Time < until - 1e-12)
        {
            // Nothing goes further than half a small ball in one step
            double fastest = bodies.Max(b => b.PerMass > 0 ? Length(b.Speed) + Length(b.Turning(b.Spin)) * b.Far : 0);
            Move(Math.Min(Math.Min(Longest, thin / 2 / Math.Max(fastest, 1e-9)), until - Time));
        }
    }

    void Move(double step)
    {
        foreach (var b in bodies)
        {
            if (b.PerMass == 0) continue;
            if (inAir)
            {
                // Like a ball with as much room in it, but rough: a drag of 1, also an assumption
                double area = Math.PI * Math.Pow(3 * b.Room / (4 * Math.PI), 2.0 / 3), before = Vec3.Dot(b.Speed, b.Speed);
                b.Speed *= 1 / (1 + step * Gas.Still.Density / 2 * area * Math.Sqrt(before) * b.PerMass);
                Dragged += b.Mass / 2 * (before - Vec3.Dot(b.Speed, b.Speed));
            }
            // Half before it moves and half after, so falling keeps its energy exactly
            b.At += b.Speed * step + new Vec3(0, -Gravity / 2 * step * step, 0);
            b.Speed += new Vec3(0, -Gravity * step, 0);
            b.Roll(step);
        }
        Time += step;
        Find();
        for (int round = 0; round < Rounds; round++)
            foreach (var t in touches) Bump(t, round == 0);
        // What's still in each other goes apart a bit, without getting any speed from it
        foreach (var t in touches)
        {
            Body a = bodies[t.A];
            Body? b = t.B < 0 ? null : bodies[t.B];
            double gives = a.PerMass + (b?.PerMass ?? 0), far = 0.2 * Math.Max(t.Deep - 0.05 * thin, 0) / gives;
            a.At += t.Way * (far * a.PerMass);
            PushedOut += far * a.PerMass * a.Mass * Gravity * t.Way.Y;
            if (b == null) continue;
            b.At -= t.Way * (far * b.PerMass);
            PushedOut -= far * b.PerMass * b.Mass * Gravity * t.Way.Y;
        }
    }

    void Find()
    {
        touches.Clear();
        cells.Clear();
        double size = 2 * widest;
        for (int n = 0; n < balls.Count; n++)
        {
            var (body, place, radius) = balls[n];
            now[n] = bodies[body].At + bodies[body].Turn(place);
            var (x, y, z) = Cell(now[n]);
            for (int i = x - 1; i <= x + 1; i++)
                for (int j = y - 1; j <= y + 1; j++)
                    for (int k = z - 1; k <= z + 1; k++)
                        if (cells.TryGetValue((i, j, k), out int other))
                            for (; other >= 0; other = next[other])
                            {
                                int o = balls[other].Body;
                                if (o == body || bodies[o].PerMass + bodies[body].PerMass == 0) continue;
                                Vec3 way = now[n] - now[other];
                                double far = Vec3.Dot(way, way), near = radius + balls[other].Radius;
                                if (far >= near * near || far == 0) continue;
                                far = Math.Sqrt(far);
                                way *= 1 / far;
                                Vec3 at = now[other] + way * (balls[other].Radius - (near - far) / 2);
                                touches.Add(new(body, o, at - bodies[body].At, at - bodies[o].At, way, near - far));
                            }
            next[n] = cells.TryGetValue((x, y, z), out int first) ? first : -1;
            cells[(x, y, z)] = n;
        }
        for (int n = 0; n < bodies.Count; n++)
        {
            var b = bodies[n];
            if (b.PerMass == 0 || b.At.Y > b.Far) continue;
            foreach (Vec3 c in b.Corners)
            {
                Vec3 arm = b.Turn(c);
                if (b.At.Y + arm.Y < 0) touches.Add(new(n, -1, arm, default, new(0, 1, 0), -b.At.Y - arm.Y));
            }
        }
        (int, int, int) Cell(Vec3 at) => ((int)Math.Floor(at.X / size), (int)Math.Floor(at.Y / size), (int)Math.Floor(at.Z / size));
    }

    /// <summary>Stops two chunks from going in to each other. Each push can only take energy, and never gives any.</summary>
    void Bump(Touch t, bool first)
    {
        Body a = bodies[t.A];
        Body? b = t.B < 0 ? null : bodies[t.B];
        Vec3 speed = Between(), way = t.Way;
        double into = -Vec3.Dot(speed, way);
        if (into <= 0) return;
        double push = into * (first && into > Calm ? 1 + Bounce : 1) / Gives(way);
        Push(way * push);
        // Rubbing can stop the sliding, but no harder than a part of how hard they press
        Vec3 slides = Between();
        slides -= way * Vec3.Dot(slides, way);
        double fast = Length(slides);
        if (fast < 1e-9) return;
        slides *= 1 / fast;
        Push(slides * -Math.Min(fast / Gives(slides), Rubs * push));

        Vec3 Between() => a.SpeedAt(t.ArmA) - (b?.SpeedAt(t.ArmB) ?? default);
        double Gives(Vec3 w) => a.Gives(t.ArmA, w) + (b?.Gives(t.ArmB, w) ?? 0);
        void Push(Vec3 p)
        {
            Vec3 before = Between();
            a.Push(t.ArmA, p);
            b?.Push(t.ArmB, p * -1);
            Bumped -= Vec3.Dot(p, before + Between()) / 2;
        }
    }

    public Frame Frame() => new(Time, [.. points.SelectMany(p => { Vec3 at = bodies[p.Body].At + bodies[p.Body].Turn(p.Place); return new[] { (float)at.X, (float)at.Y, (float)at.Z }; })], tets);
}