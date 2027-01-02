using System.Runtime.InteropServices;

namespace NJFLab.Simulator;

/// <summary>What a material does when it gets hot, and how much dust it gives when it cracks.</summary>
/// <param name="Carries">How well it conducts heat, in W/mK.</param>
/// <param name="Holds">What it takes to heat it up, in J/m3K.</param>
/// <param name="Dust">Fine dust from each m2 of crack, in kg. There's twice as much coarse dust.</param>
/// <param name="Boils">The temperature (K) where it turns to gas that burns, or 0 if it only gets hot.</param>
/// <param name="Takes">What that takes, in J for each kg of gas.</param>
/// <param name="Gives">What that gas gives when it burns, in J/kg.</param>
/// <param name="Smokes">The part of it that's smoke right away, whether it burns or not.</param>
public sealed record Hot(double Carries, double Holds, double Dust = 0, double Boils = 0, double Takes = 1, double Gives = 0, double Smokes = 0)
{
    // Wood: it conducts and holds what fits the ignition times of Tran and White (1992), table 3: 0.14 kJ2/K2m4s, 320 C, and 14 MJ/kg from their table 4. The rest of
    // the numbers, and those of the other materials, are round ones from memory. All of the dust and the part that's smoke are assumptions. Wood has none of that:
    // burning it as our fuel already turns up to 2.6% of it to soot, and real oak gives about 1.5% (from memory)
    static readonly Dictionary<string, Hot> all = new()
    {
        ["Brick"] = new(0.7, 1.5e6, 0.05), ["Concrete"] = new(1.4, 2.1e6, 0.05), ["Stone"] = new(2, 2e6, 0.05), ["Plaster"] = new(0.5, 1.2e6, 0.1),
        ["Wood"] = new(0.17, 0.82e6, 0.002, 593, 2.3e6, 14e6), ["Roof tiles"] = new(0.7, 1.5e6, 0.03), ["Metal"] = new(45, 3.7e6), ["Glass"] = new(1, 2.1e6),
        // All assumptions. Pork is mostly water, so it takes a lot of heat. Hair and cloth are thin and light, and go at once
        ["Pork"] = new(0.45, 3.6e6, 0, 573, 4e6, 15e6, 0.02), ["Hair"] = new(0.05, 0.4e6, 0, 503, 2e6, 20e6, 0.03), ["Cloth"] = new(0.06, 0.7e6, 0, 623, 1.5e6, 16e6, 0.01),
    };
    static readonly Hot other = new(0.7, 1.5e6);
    public static Hot Of(Stuff of) => all.GetValueOrDefault(of.Name, other);
}

/// <summary>
/// Pieces that get hot. Each side of a piece has four layers, and so do the edges where it broke off, and the thinnest is as thick as heat gets in 10 ms. The light of the fire and the wind heat
/// it, and it glows itself. What can burn stays at the temperature where it turns to gas, and the rest of the heat makes gas. That gas goes to the air next to it, as
/// much of our fuel as gives the same heat, and burns there by the same laws as the rest of the fire. What's left is char, and that keeps heat out. So a
/// wall only goes on burning as long as the fire next to it is hot enough, and nothing says when that is.
/// That fire can be its own. A flame along a wall is a few cm thick, so the cells of the air don't see how it heats the wall. So 15% of the heat of the gas goes
/// right back in to the surface, and at most 25 kW/m2, if there's oxygen. Those two are round numbers from memory, and with them the wood gives about as much fire as what Tran and White measured.
/// Given up: a piece doesn't get lighter or weaker when it burns, all of its edges are equally hot, and pieces don't shade or warm each other.
/// </summary>
public sealed partial class Pieces
{
    const double CharCarries = 0.15, CharLeft = 0.25, WoodWeighs = 500; // W/mK, the part of wood that stays as char (measured by Tran and White), and kg/m3

    [StructLayout(LayoutKind.Sequential)] struct Burns { public float Carries, Holds, First, Boils, Takes, Fuels, Smokes, Chars; }
    [StructLayout(LayoutKind.Sequential)]
    struct Warm { public Four Front, Back, Edge; public float SkinA, SkinB, GoneA, GoneB, Took, TookAir, Gas, Smoke, Fine, Coarse, SkinE, GoneE, Bare, Unused; public Four Near; }

    Graphics.List? warmList, burnList, meals;
    Warm[] warm = [];
    bool[] powdered = []; // the dust of these joints is counted
    double dustTimes;

    /// <summary>How much dust came off, in kg.</summary>
    public double Dust { get; private set; }

    /// <summary>After Stand. From then on the pieces get hot.</summary>
    /// <param name="burning">How much gas comes off, against what's real.</param>
    /// <param name="dust">The same for dust.</param>
    /// <param name="fuel">What the fuel in the air gives, in J/kg.</param>
    /// <param name="needs">The oxygen that needs, in kg for each kg.</param>
    public void Kindle(double burning, double dust, double fuel, double needs = 3.4)
    {
        (values.FuelHeat, values.FuelNeeds) = ((float)fuel, (float)needs);
        if (Count == 0) return;
        (values.Burning, fuelHeat, dustTimes) = ((float)burning, fuel, dust);
        warm = new Warm[room];
        powdered = new bool[joints.Count];
        warmList = g.Make<Warm>(room);
        burnList = g.Make<Burns>(room);
        SendBurns();
    }
    double fuelHeat;

    void SendBurns()
    {
        var each = stuff.Distinct().ToDictionary(s => s, s =>
        {
            var h = Hot.Of(s);
            bool burns = h.Boils > 0;
            // Above 100% is for the look. Then what can burn also gets hot sooner, or a short flash would still only make it black
            if (burns && values.Burning > 1) h = h with { Holds = h.Holds / values.Burning };
            return new Burns
            {
                Carries = (float)h.Carries, Holds = (float)h.Holds, First = (float)Math.Min(Math.Sqrt(h.Carries / h.Holds * 0.01), s.Thick / 2 / 85), Boils = burns ? (float)(h.Boils - 288.15) : 0,
                Takes = (float)h.Takes, Fuels = (float)(h.Gives / fuelHeat), Smokes = (float)h.Smokes, Chars = burns ? (float)(1 / ((1 - CharLeft) * WoodWeighs * CharCarries)) : 0,
            };
        });
        var all = new Burns[room];
        for (int n = 0; n < Count; n++) all[n] = each[stuff[n]];
        g.Send<Burns>(burnList!, all);
    }

    /// <summary>Right after Blow. The lists are what's in the air now.</summary>
    /// <param name="light">What comes in to each cell (Lit in Air.hlsl).</param>
    internal void Heat(Graphics.List a, Graphics.List b, Graphics.List soot, Graphics.List blocked, Graphics.List light, Graphics.List? dust)
    {
        if (Count == 0 || warmList == null || values.Lasts <= 0) return;
        meals ??= g.Make<int>(7 * values.AirWide * values.AirHigh * values.AirDeep);
        g.Run("Cook", [now, info, a, b, sides, blocked, light, burnList!], [warmList, meals], Groups(Count));
        g.Run("Serve", [now, info, null!, null!, sides, blocked], [null, meals, a, b, soot, dust], Groups(Count));
    }

    /// <summary>Light from nowhere on the front side (W/m2), for tests.</summary>
    public double Lamp { set => values.Lamp = (float)value; }

    /// <summary>For tests: only light on the front side (W/m2), without any air.</summary>
    public void Shine(double light, double step, int times)
    {
        var none = g.Make<int>(7);
        (values.Lamp, values.Lasts, values.AirSlow) = ((float)light, (float)step, 1);
        g.Set(values);
        for (int n = 0; n < times; n++) g.Run("Cook", [now, info, null!, null!, sides, null!, null!, burnList!], [warmList!, none], Groups(Count));
        g.Fetch<Warm>(warmList!, warm);
    }

    /// <summary>More of the edge of a piece is open to the air (m2). The new part is still cold.</summary>
    static void Bare(ref Warm w, double area)
    {
        if (area <= w.Bare) return;
        float had = w.Bare / (float)area;
        w.Edge = new() { X = w.Edge.X * had, Y = w.Edge.Y * had, Z = w.Edge.Z * had, W = w.Edge.W * had };
        (w.SkinE, w.GoneE, w.Bare) = (w.SkinE * had, w.GoneE * had, (float)area);
    }
    /// <summary>For tests: opens this much edge (m2) of each piece.</summary>
    public void Bare(double area) { for (int n = 0; n < Count; n++) Bare(ref warm[n], area); g.Send<Warm>(warmList!, warm); }

    /// <summary>Fire gets to an edge once what was there is half a thickness out of the way. Says if anything changed.</summary>
    bool Bare()
    {
        if (warmList == null) return false;
        var areas = new Dictionary<int, double>();
        for (int j = 0; j < joints.Count; j++)
        {
            var (a, b) = (joints[j].A, joints[j].B);
            if (cracks[j].Gone == 0) continue;
            bool Open(int p, int other) => !split[p] && (split[other] || Length(pieces[p].Far.Vec - pieces[other].Far.Vec) > Thick(p) / 2);
            if (Open(a, b)) areas[a] = areas.GetValueOrDefault(a) + 4 * joints[j].Area;
            if (Open(b, a)) areas[b] = areas.GetValueOrDefault(b) + 4 * joints[j].Area;
        }
        bool any = false;
        foreach (var (n, area) in areas) if (area > 1.001 * warm[n].Bare) { Bare(ref warm[n], area); any = true; }
        return any;
    }

    public void FetchHeat() { if (warmList != null && Count > 0) g.Fetch<Warm>(warmList, warm); }

    // What follows is as it was at the last FetchHeat
    /// <summary>The temperature of the surface (K) and how much gas came off (kg/m2), at the front.</summary>
    public (double Hot, double Gone) Front(int n) => (warm[n].SkinA + 288.15, warm[n].GoneA);
    /// <summary>The heat in the layers at the front, in J/m2.</summary>
    public double HeatIn(int n) { var h = Hot.Of(stuff[n]); double first = Math.Min(Math.Sqrt(h.Carries / h.Holds * 0.01), Thick(n) / 2 / 85); var t = warm[n].Front; return h.Holds * first * (t.X + 4.0 * t.Y + 16.0 * t.Z + 64.0 * t.W); }
    /// <summary>Heat from the wind in J, and the part of it that's missing in the air as that's counted now.</summary>
    public (double All, double Counted) FromWind => (warm.Sum(w => (double)w.Took), warm.Sum(w => (double)w.TookAir));
    /// <summary>What came off, in kg: as fuel that gives the same heat, and as smoke.</summary>
    public (double Fuel, double Smoke) GaveOff => (warm.Sum(w => (double)w.Gas + w.Near.W), warm.Sum(w => (double)w.Smoke));
    /// <summary>The part of all pieces that gave off gas.</summary>
    public double CaughtFire => Count == 0 || warm.Length == 0 ? 0 : (double)Enumerable.Range(0, Count).Count(n => !split[n] && warm[n].GoneA + warm[n].GoneB + warm[n].GoneE > 0) / split.Count(s => !s);
    public double Hottest => warm.Length == 0 ? 288.15 : 288.15 + warm.Max(w => Math.Max(w.SkinE, Math.Max(w.SkinA, w.SkinB)));

    /// <summary>For the picture: how hot each piece is (K) and how much gas came off (kg/m2), at its hottest side, and then the same for its broken edges.</summary>
    public float[]? Burnt()
    {
        if (warmList == null) return null;
        FetchHeat();
        var all = new float[4 * Count];
        for (int n = 0; n < Count; n++)
            (all[4 * n], all[4 * n + 1], all[4 * n + 2], all[4 * n + 3]) = (288.15f + Math.Max(warm[n].SkinA, warm[n].SkinB), Math.Max(warm[n].GoneA, warm[n].GoneB), 288.15f + warm[n].SkinE, warm[n].GoneE);
        return all;
    }

    /// <summary>Puts the dust of new cracks on both pieces next to them. Says if there was any.</summary>
    bool Powder()
    {
        if (warmList == null || dustTimes == 0) return false;
        bool any = false;
        for (int j = 0; j < joints.Count; j++)
        {
            if (powdered[j] || cracks[j].Gone == 0) continue;
            powdered[j] = true;
            foreach (int n in new[] { joints[j].A, joints[j].B }) any |= Powder(n, 2 * joints[j].Area);
        }
        return any;
    }
    bool Powder(int n, double area)
    {
        double fine = Hot.Of(stuff[n]).Dust * area * dustTimes;
        if (fine == 0) return false;
        warm[n].Fine += (float)fine;
        warm[n].Coarse += (float)(2 * fine);
        Dust += 3 * fine;
        return true;
    }
}
