namespace NJFLab.Simulator;

/// <summary>
/// Anything that the air only takes along: up to four things in each cell, in kg/m3, that each fall at their own speed. The wind carries
/// them, small eddies mix them, and they can weigh on the air. They only live on the graphics card. Dust uses the first two.
/// What lies on the ground is kept too, for each m2, and wind can pick it up again.
/// </summary>
public sealed partial class Air
{
    /// <summary>What the ground is made of, or nothing if it gives no dust.</summary>
    public Ground? Ground { get; init; }
    /// <summary>How much dust there is and how easily it comes loose, against what's real.</summary>
    public double DustTimes { get; init; } = 1;

    /// <summary>Something else than the ground gives dust too, like walls that break.</summary>
    public bool Dusty { get; init; }
    Ground Grains => Ground ?? Ground.Soil;

    sealed class Carried(Graphics graphics, int cells, int floor)
    {
        public Graphics.List Now = graphics.Make<Four>(cells), Next = graphics.Make<Four>(cells);
        public readonly Graphics.List Lies = graphics.Make<Four>(floor);
    }
    Carried? carried;

    void StartCarrying(Card c)
    {
        if (Ground == null && !Dusty) return;
        var ground = Grains;
        if (low[1] != Edge.Wall) throw new InvalidOperationException("Dust needs a ground");
        carried = new(c.Graphics, count, Wide * Deep);
        var lies = new Four[Wide * Deep];
        if (Ground != null) Array.Fill(lies, new() { A = (float)(ground.Fine * DustTimes), B = (float)(ground.Coarse * DustTimes) });
        c.Graphics.Send<Four>(carried.Lies, lies);
        ref var v = ref c.Values;
        (v.Falls0, v.Falls1, v.Weighs0, v.Weighs1) = ((float)ground.Falls(ground.FineSize), (float)ground.Falls(ground.CoarseSize), 1, 1);
        if (Ground != null) (v.Rough, v.Starts, v.Gives) = ((float)ground.Rough, (float)ground.Starts, (float)(ground.Gives * DustTimes));
    }

    void CarryOnCard()
    {
        if (carried == null) return;
        var c = card!;
        c.All("Waft", [.. c.Now, c.Covered, c.Stirs, carried.Now], [null, null, null, carried.Next]);
        (carried.Now, carried.Next) = (carried.Next, carried.Now);
        c.Graphics.Run("Raise", [.. c.Next, c.Covered], [c.Now[0], c.Now[1], carried.Lies, carried.Now], (Wide + 7) / 8, (Deep + 7) / 8);
    }

    /// <summary>The dust in each cell, in kg/m3, as if all of it was fine: coarse grains hide far less. Null if there's none.</summary>
    float[]? Dust()
    {
        if (carried == null) return null;
        var all = new Four[count];
        card!.Graphics.Fetch<Four>(carried.Now, all);
        float less = (float)(Grains.FineSize / Grains.CoarseSize);
        return Array.ConvertAll(all, a => a.A + less * a.B);
    }

    /// <summary>How much dust is in the air and how much lies on the ground, in kg.</summary>
    public (double Flies, double Lies) DustMass()
    {
        if (carried == null) return default;
        Four[] air = new Four[count], floor = new Four[Wide * Deep];
        card!.Graphics.Fetch<Four>(carried.Now, air);
        card.Graphics.Fetch<Four>(carried.Lies, floor);
        return (air.Sum(a => (double)a.A + a.B) * Cell * Cell * Cell, floor.Sum(a => (double)a.A + a.B) * Cell * Cell);
    }
}
