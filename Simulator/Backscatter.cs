namespace NJFLab.Simulator;

/// <summary>
/// Eddies that are too small for the cells don't only slow the air down. A part of their energy comes back as larger
/// swirls, and those make a smooth jet or flame break up (Leith, and Mason and Thomson, call it backscatter). Without it
/// the flow starts perfectly smooth, and has nothing that can grow.
///
/// So each step gives the air a small random push that only turns and doesn't press. In a second those bring back a part of
/// the energy that the small eddies lose in that time. It's taken from them, so none appears. The pushes are 4 and 8
/// cells wide, the smallest that the cells can carry, and different each step. What they grow in to is up to the air.
/// </summary>
public sealed partial class Air
{
    /// <summary>How much of what the small eddies lose comes back. 0 is nothing.</summary>
    public double Backscatter { get; init; }
    /// <summary>The same seed gives the same pushes.</summary>
    public int Seed { get; init; } = 1;
    Random? pushes;
    float[] swirls = [];

    void PushBack(double step, Random random, float[] swirls)
    {
        const int Tile = 64;
        int a = random.Next(Tile), b = random.Next(Tile), c = random.Next(Tile), e = random.Next(Tile), f = random.Next(Tile), g = random.Next(Tile);
        // Along another axis each time, and mirrored or not, so it never adds up in one direction
        int turn = random.Next(3), sign = random.Next(2) * 2 - 1;
        Parallel.For(0, Deep * High, row =>
        {
            if (Idle(row)) return;
            int y = row % High, z = row / High;
            for (int x = On(row).From, i = row * Wide + x; x < On(row).To; x++, i++)
            {
                double d = now[0][i], has = now[7][i] / d;
                if (has < 1e-3 || Skip(i)) continue;
                // Energy for each kg that they lose in this step, and the speed that it makes
                double speed = sign * Math.Sqrt(2 * Backscatter * Fades * has * Math.Sqrt(has) / Cell * step * 0.5);
                int wide = Place(x + a, y + b, z + c), narrow = Place(2 * x + e, 2 * y + f, 2 * z + g);
                // A push that's f times as strong adds f * along + f * f * self. It gets weaker where the eddies can't pay for it
                double along = 0, self = 0;
                for (int axis = 0; axis < 3; axis++)
                {
                    double push = speed * (swirls[wide + axis] + swirls[narrow + axis]);
                    along += now[1 + (axis + turn) % 3][i] * push;
                    self += d * push * push / 2;
                }
                if (self <= 0) continue;
                double most = now[7][i], part = along + self <= most ? 1 : 2 * most / (along + Math.Sqrt(along * along + 4 * self * most));
                for (int axis = 0; axis < 3; axis++)
                    now[1 + (axis + turn) % 3][i] += d * part * speed * (swirls[wide + axis] + swirls[narrow + axis]);
                double pays = Math.Min(most, part * along + part * part * self);
                now[4][i] += pays;
                now[7][i] -= pays;
            }
        });

        // The axes of the pattern turn along with its speeds, or it would press
        int Place(int x, int y, int z)
        {
            (x, y, z) = turn == 0 ? (x, y, z) : turn == 1 ? (y, z, x) : (z, x, y);
            return 3 * ((x & Tile - 1) + Tile * ((y & Tile - 1) + Tile * (z & Tile - 1)));
        }
    }
}