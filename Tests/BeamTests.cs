using NJFLab.Simulator;

namespace NJFLab.Tests;

public class BeamTests
{
    static readonly IScene Beam = Scenes.Find("beam");
    static Number Bend(Dials dials) => Beam.Run(dials).Numbers[0];

    [Fact]
    public void Gets_closer_to_the_exact_answer_at_each_resolution()
    {
        var (climbs, _) = Ladder.Run(Beam, new Dials(), 3, _ => { });
        var climb = Assert.Single(climbs);
        Assert.All(Ladder.Judge(climb), v => Assert.True(v.Good, v.Text));
        var finest = climb.Values("Bend of the end")[^1];
        Assert.InRange(finest.Value / finest.Exact!.Value, 0.998, 1.002);
    }

    [Fact]
    public void The_same_seed_gives_exactly_the_same_run()
    {
        Assert.Equal(Bend(new Dials()).Value, Bend(new Dials()).Value);
        Assert.NotEqual(Bend(new Dials()).Value, Bend(new Dials().With("seed", 2)).Value);
    }
}

/// <summary>In a class of its own, because classes are tested at the same time.</summary>
public class SliceTests
{
    [Fact]
    public void A_slice_bends_like_the_whole_beam()
    {
        var beam = Scenes.Find("beam");
        var dials = new Dials().With("solidSize", 0.05);
        double slice = beam.Run(dials.With("slice", 0.02)).Numbers[0].Value;
        Assert.InRange(slice / beam.Run(dials).Numbers[0].Value, 0.99, 1.01);
    }
}

public class SolidTests
{
    static readonly TetMesh Block = TetMesh.Block(new(1, 0.6, 0.4), 0.2, 3);

    [Fact]
    public void Tetrahedra_fill_the_block() =>
        Assert.Equal(0.24, Enumerable.Range(0, Block.Count).Sum(Block.Volume), 12);

    [Fact]
    public void Moving_and_turning_takes_no_force()
    {
        // A small turn around z, and a move
        var (force, energy) = Hold(p => new(1e-3 - 1e-4 * p.Y, 2e-3 + 1e-4 * p.X, 3e-3));
        Assert.All(force, f => Assert.InRange(f, -0.01, 0.01)); // stretching it as much takes about 1e5 N
        Assert.InRange(energy, -1e-6, 1e-6);
    }

    [Fact]
    public void Even_stretching_has_the_exact_energy()
    {
        // Stretched along x, and not allowed to get thinner: the stress is (lambda + 2 mu) x strain
        const double strain = 1e-4;
        var (_, energy) = Hold(p => new(strain * p.X, 0, 0));
        double exact = 0.5 * (Material.Concrete.Lambda + 2 * Material.Concrete.Shear) * strain * strain * 0.24;
        Assert.Equal(1, energy / exact, 10);
    }

    static (double[] Forces, double Energy) Hold(Func<Vec3, Vec3> move)
    {
        var solid = new ElasticSolid(Block, Material.Concrete);
        var forces = new double[solid.Size];
        double energy = solid.Forces([.. Block.Points.Select(move).SelectMany(v => new[] { v.X, v.Y, v.Z })], forces);
        return (forces, energy);
    }
}

/// <summary>The scenes that move, each in a class of its own so they're tested at the same time.</summary>
public class KnockTests
{
    [Fact]
    public void Travels_at_the_speed_of_sound()
    {
        var scene = Scenes.Find("knock");
        var result = scene.Run(scene.Standard.With("solidSize", 0.025).With("slice", 0.025));
        Assert.InRange(result.Numbers[0].Value / result.Numbers[0].Exact!.Value, 0.995, 1.005);
        Assert.Equal(1, result.EnergyOut.Sum(e => e.Joule) / result.EnergyIn, 6);
    }
}

public class PullTests
{
    [Theory]
    [InlineData(0.05, 0.1), InlineData(0.05, 0.05)]
    public void Breaks_at_its_strength_with_the_right_energy(double stronger, double size) => Check(stronger, size);

    internal static void Check(double stronger, double size)
    {
        var scene = new PullScene(stronger);
        var result = scene.Run(scene.Standard.With("solidSize", size).With("slice", 0.05).With("duration", 0.01));
        var by = result.Numbers.ToDictionary(n => n.Name);
        Assert.InRange(by["Strength"].Value, 2.95, 3.1);
        Assert.InRange(by["Energy of the crack"].Value, 95, 106);
        Assert.Equal(2, by["Pieces"].Value);
        Assert.Equal(1, result.EnergyOut.Sum(e => e.Joule) / result.EnergyIn, 6);
    }
}

public class EvenPullTests
{
    /// <summary>It lets go nearly everywhere at once, and still only the one real crack may cost anything.</summary>
    [Fact]
    public void Evenly_strong_block_takes_the_same_energy() => PullTests.Check(0, 0.05);
}

public class ExchangeTests
{
    [Fact]
    public void Shock_drives_a_plate_away()
    {
        // The plate is half as thick as a cell, and goes further than one
        var result = new PushScene().Run(new PushScene().Standard.With("airCell", 0.1));
        Assert.InRange(result.Numbers[0].Value / result.Numbers[0].Exact!.Value, 0.99, 1.01);
        Assert.InRange(result.Numbers[1].Value / result.Numbers[1].Exact!.Value, 0.99, 1.01);
        Assert.InRange(result.Numbers[2].Value, 0, 1);
        Assert.InRange(result.Numbers[3].Value, 0, 0.1);
        Assert.Equal(1, result.EnergyOut.Sum(e => e.Joule) / result.EnergyIn, 7);
    }

    [Fact]
    public void Cracks_take_energy_and_never_give_it()
    {
        var scene = new WallScene();
        var result = scene.Run(scene.Standard.With("slice", 0.1).With("duration", 0.015));
        double Of(string where) => result.EnergyOut.Single(e => e.Where == where).Joule;
        Assert.Equal(1, result.EnergyOut.Sum(e => e.Joule) / result.EnergyIn, 7);
        Assert.InRange(Of("Cracks") / 1000 / result.Numbers.Single(n => n.Name.StartsWith("That the cracks")).Value, 0.97, 1.4);
        Assert.InRange(Math.Abs(Of("Lost in the exchange")) / Of("Movement of the wall"), 0, 0.01);
    }
}

public class FoldingTests
{
    /// <summary>A block breaks in the middle, and one half folds over by more than half a turn around the edge.</summary>
    [Fact]
    public void Folding_open_makes_no_energy() => Parallel.For(1, 41, seed =>
    {
        const double Turns = 500; // rad/s
        var solid = new MovingSolid(TetMesh.Block(new(0.1, 0.05, 0.05), seed % 2 == 0 ? 0.05 : 0.025, seed), Material.Concrete, 0.5, p => Math.Abs(p.X - 0.05) < 0.01 ? 0.1 : 3);
        solid.Push(p => p.X > 0.05 ? new Vec3(p.Y, 0.05 - p.X, 0) * Turns : default);
        solid.Advance();
        double start = solid.Moving + solid.Stretched;
        while (solid.Time < 1.2 * Math.PI / Turns)
        {
            solid.Advance();
            // What's stretched when it breaks can come back once, and that's all
            Assert.InRange(solid.Cracked, solid.CracksExpected - 0.03 * start, solid.CracksExpected + 0.1 * start);
        }
    });
}
public class CrushTests
{
    /// <summary>A block that's pressed together can't take more than the strength it has for that, and all energy is accounted for.</summary>
    [Fact]
    public void Gets_crushed_at_its_strength()
    {
        const double Length = 0.1, Speed = 0.1;
        var solid = new MovingSolid(TetMesh.Block(new(Length, 0.05, 0.05), 0.05, 1), Material.Concrete, 0.5);
        var press = new Grip(0, _ => -Speed);
        solid.Hold(new(0, _ => 0), p => p.X == 0);
        solid.Hold(press, p => p.X == Length);
        solid.Push(p => new(-Speed * p.X / Length, 0, 0));
        solid.Advance();
        double start = solid.Moving + solid.Stretched, sum = 0;
        int steps = 0;
        while (solid.Time < 0.002) // twice as far as where it gives way
        {
            solid.Advance();
            if (solid.Time > 0.0015) { sum += press.Force; steps++; }
        }
        Assert.InRange(-sum / steps / (0.05 * 0.05) / 30e6, 0.99, 1.01);
        Assert.Equal(1, (solid.Moving + solid.Stretched + solid.Crushed - start) / solid.Work, 4);
        Assert.True(solid.Crushed > 0.3 * solid.Work);
    }
}

public class TurningTests
{
    /// <summary>A block that spins freely keeps its energy and gets no stress to speak of, also with a crack that's hardly open.</summary>
    [Fact]
    public void Spinning_makes_no_stress()
    {
        const double Turns = 200; // rad/s
        var solid = new MovingSolid(TetMesh.Block(new(0.2, 0.1, 0.1), 0.05, 1), Material.Concrete, 0.5, _ => 0.5);
        solid.Push(p => new Vec3(-(p.Y - 0.05), p.X - 0.1, 0) * Turns);
        solid.Advance();
        double start = solid.Moving + solid.Stretched;
        while (solid.Time < Math.PI / Turns) solid.Advance(); // half a turn
        Assert.Equal(1, (solid.Moving + solid.Stretched) / start, 6);
        Assert.InRange(solid.Stretched / start, 0, 1e-3);
        Assert.Equal(0, solid.Opened); // it swings up to about 1 MPa, and holds 1.5
    }
}

public class AirTests
{
    static RunResult Run(string scene, params (string, double)[] set)
    {
        var found = Scenes.Find(scene);
        return found.Run(set.Aggregate(found.Standard, (d, s) => d.With(s.Item1, s.Item2)));
    }

    static void Close(Number n, double part) => Assert.True(Math.Abs(n.Value / n.Exact!.Value - 1) < part, $"{n.Name} is {n.Value} and should be {n.Exact}");

    static void KeepsEnergy(RunResult r) => Assert.Equal(1, r.EnergyOut.Sum(e => e.Joule) / r.EnergyIn, 9);

    [Fact]
    public void Shock_tube_is_like_the_exact_answer()
    {
        var result = Run("tube", ("airCell", 0.0025));
        Close(result.Numbers[0], 0.003);
        Close(result.Numbers[1], 0.001);
        Assert.InRange(result.Numbers[2].Value, 0, 0.2);
        KeepsEnergy(result);
    }

    [Fact]
    public void Shock_bounces_off_a_wall()
    {
        var result = Run("bounce", ("airCell", 0.005));
        Close(result.Numbers[0], 0.005);
        Close(result.Numbers[1], 0.01);
        KeepsEnergy(result);
    }

    [Fact]
    public void Blast_is_like_the_measured_ones()
    {
        var result = Run("blast", ("airCell", 0.1), ("slice", 1));
        foreach (var n in result.Numbers.Where(n => n.Exact > 0)) Close(n, n.Unit == "ms" ? 0.1 : 0.3); // the top is cut off with cells this large, and the TNT mixes too easily
        KeepsEnergy(result);
    }

    [Fact]
    public void The_curves_are_those_of_Kingery_and_Bulmash()
    {
        // The curve they're a version of, for 1 m/kg^(1/3): U = -0.2144, and that in the polynomial of figure 4 in the paper
        double u = -0.214362789151;
        double[] c = [2.611368669, -1.69012801396, 0.00804973591951, 0.336743114941, -0.00516226351334, -0.0809228619858, -0.00478507266747, 0.00793030472242, 0.0007684469735];
        double kilopascal = Math.Pow(10, c.Reverse().Aggregate(0.0, (sum, x) => sum * u + x));
        Assert.InRange(Run("blast", ("airCell", 0.8), ("slice", 1)).Numbers[0].Exact!.Value / kilopascal, 0.99, 1.01);
    }

    /// <summary>The same in every direction, and still air stays exactly still.</summary>
    [Fact]
    public void Does_not_care_about_directions()
    {
        Edge[] walls = [Edge.Wall, Edge.Wall, Edge.Wall];
        var air = new Air(12, 12, 12, 0.1, walls, walls);
        air.Add(3, 3, 3, 1, 1e6);
        for (int i = 0; i < 6; i++) air.Advance(0.5, 1);
        for (int a = 0; a < 12; a++)
            for (int b = 0; b < 12; b++)
            {
                Assert.Equal(1, air[a, b, 5].Pressure / air[b, 5, a].Pressure, 9);
                Assert.Equal(1, air[a, b, 5].Pressure / air[5, a, b].Pressure, 9);
            }
        var calm = new Air(12, 12, 1, 0.1, walls, walls, round: true);
        for (int i = 0; i < 6; i++) calm.Advance(0.5, 1);
        Assert.Equal(Gas.Still.Pressure, calm[0, 5, 0].Pressure, 6);
        Assert.Equal(default, calm[0, 5, 0].Speed);
    }
}

public class FrameTests
{
    [Fact]
    public void Comes_back_from_a_file_the_same()
    {
        string file = Path.GetTempFileName();
        try
        {
            var frame = new Frame(0.25, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12], [0, 1, 2, 3]);
            frame.Save(file);
            var back = Frame.Load(file);
            Assert.Equal(frame.Time, back.Time);
            Assert.Equal(frame.Points, back.Points);
            Assert.Equal(frame.Tets, back.Tets);
        }
        finally { File.Delete(file); }
    }
}

public class DialTests
{
    [Fact]
    public void Dials_that_do_nothing_are_reported() =>
        Assert.Equal(["airCell"], Scenes.Unused(Scenes.Find("beam"), new Dials().With("airCell", 0.2).With("solidSize", 0.2)));

    [Theory]
    [InlineData("nothing", 1), InlineData("solidSize", 0), InlineData("solidSize", -1), InlineData("stepSafety", 1.5), InlineData("seed", 1.5)]
    public void Impossible_values_are_refused(string name, double value) =>
        Assert.Throws<ArgumentException>(() => new Dials().With(name, value));

    [Fact]
    public void Scenes_only_use_dials_that_exist() =>
        Assert.Empty(Scenes.All.SelectMany(s => s.Uses).Except(Dials.All.Select(d => d.Name)));
}

public class FireTests
{
    static readonly Edge[] Closed = [Edge.Wall, Edge.Wall, Edge.Wall];
    /// <summary>Energy of cold air, for each kg.</summary>
    static readonly double Cold = Gas.Still.Pressure / (Gas.Gamma - 1) / Gas.Still.Density;

    /// <summary>In a closed room everything burns until the fuel or the oxygen is gone, and the heat has to be in the pressure.</summary>
    [Theory]
    [InlineData(0.03, 0.03)]
    [InlineData(0.2, 0.232 * 1.225 / 3.4)]
    public void A_closed_room_gets_the_pressure_of_what_can_burn(double fuel, double burns)
    {
        const int N = 8;
        var air = new Air(N, N, N, 1.0 / N, Closed, Closed, fuel: Fuel.Kerosene with { SootAfter = 0 }) { Lifts = false };
        air.Fill((x, y, z) => Gas.Still with { Speed = new(300 * Math.Cos(Math.PI * (y + 0.5) / N), 300 * Math.Cos(Math.PI * (x + 0.5) / N), 0) });
        for (int i = 0; i < N * N * N; i++) air.AddFuel(i % N, i / N % N, i / N / N, fuel / (N * N * N), fuel / (N * N * N) * Cold);
        var (moving, heat) = air.Energy();
        while (air.Time < 0.2) air.Advance(0.5, 0.2);
        var (movingAfter, heatAfter) = air.Energy();
        Assert.Equal(burns, air.Burned, 0.01 * burns);
        Assert.Equal(1, (movingAfter + heatAfter) / (moving + heat + burns * Fuel.Kerosene.Heat), 0.01);
        Assert.Equal(moving + heat + air.BurnedHeat, movingAfter + heatAfter, 1e-6 * heatAfter);
        Assert.Equal(fuel, air.Burned + air.FuelLeft(), 1e-9);
    }

    /// <summary>Hot soot with enough air burns up, and then all heat of the fuel has come out. When it can't burn, its heat and oxygen stay behind.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(0)]
    public void Soot_burns_up_in_hot_air_and_gives_its_heat(double burns)
    {
        const int N = 8;
        const double Kilos = 0.045, Cube = N * N * N;
        var air = new Air(N, N, N, 1.0 / N, Closed, Closed, fuel: Fuel.Kerosene with { SootAfter = 0.3 }) { Lifts = false, SootBurns = burns };
        air.Fill((x, y, z) => Gas.Still with { Speed = new(300 * Math.Cos(Math.PI * (y + 0.5) / N), 300 * Math.Cos(Math.PI * (x + 0.5) / N), 0) });
        for (int i = 0; i < N * N * N; i++) air.AddFuel(i % N, i / N % N, i / N / N, Kilos / Cube, Kilos / Cube * Cold);
        var (moving, heat) = air.Energy();
        while (air.Time < 0.2) air.Advance(0.5, 0.2);
        var (movingAfter, heatAfter) = air.Energy();
        double soot = 0;
        for (int i = 0; i < N * N * N; i++) soot += air.FireAt(i % N, i / N % N, i / N / N).Soot / Cube;
        Assert.Equal(moving + heat + air.BurnedHeat, movingAfter + heatAfter + air.Glowed, 1e-6 * heatAfter);
        Assert.Equal(air.Burned * 43e6 - soot * 32.8e6, air.BurnedHeat, 1e-6 * air.BurnedHeat);
        if (burns > 0) Assert.InRange(soot / Kilos, 0, 0.003); else Assert.InRange(soot / Kilos, 0.05, 0.3);
    }
    /// <summary>A lot of soot glows like something black: by its outside. A little soot glows by how much there is.</summary>
    [Theory]
    [InlineData(1.0, true)]
    [InlineData(1e-5, false)]
    public void Soot_glows_as_much_as_it_should(double soot, bool black)
    {
        const int N = 20;
        const double Cell = 0.1, Side = 1;
        Edge[] open = [Edge.Open, Edge.Open, Edge.Open];
        var air = new Air(N, N, N, Cell, open, open, fuel: new Fuel(0, 1, 1, 0)) { Lifts = false };
        bool In(int n) => n is >= 5 and < 15;
        air.Fill((x, y, z) => In(x) && In(y) && In(z) ? Gas.Still with { Density = 0.2 } : Gas.Still);
        for (int i = 0; i < N * N * N; i++)
            if (In(i % N) && In(i / N % N) && In(i / N / N)) air.AddFuel(i % N, i / N % N, i / N / N, soot * Cell * Cell * Cell, soot * Cell * Cell * Cell * 2e6);
        double hot = air.FireAt(10, 10, 10).Temperature, rays = 5.670e-8 * (Math.Pow(hot, 4) - Math.Pow(288.15, 4));
        double exact = rays * (black ? 6 * Side * Side : 4 * 1331 * soot / 1800 * hot * Side * Side * Side);
        air.Advance(0.01, 1);
        Assert.Equal(1, air.Glowed / air.Time / exact, 0.05);
    }

    /// <summary>A light ball in heavy air goes up like it also has to take along half of the air it moves through.</summary>
    [Fact]
    public void Hot_air_rises_as_fast_as_it_should()
    {
        double coarse = Math.Abs(1 - Rising(0.05)), fine = Math.Abs(1 - Rising(0.025));
        Assert.InRange(fine, 0, 0.03);
        Assert.InRange(fine / coarse, 0, 0.65); // what's left is the edge of the ball, that gets smeared over a cell or two
    }

    static double Rising(double Cell)
    {
        const double Radius = 0.5, Light = 0.3, Time = 0.01;
        int N = (int)Math.Round(3 / Cell);
        var air = new Air(N, 2 * N, 1, Cell, [Edge.Wall, Edge.Open, Edge.Wall], [Edge.Open, Edge.Open, Edge.Wall], round: true, fuel: new Fuel(0, 1, 0, 0));
        bool In(int x, int y) => Math.Pow((x + 0.5) * Cell, 2) + Math.Pow((y + 0.5 - N) * Cell, 2) < Radius * Radius;
        air.Fill((x, y, _) => In(x, y) ? Gas.Still with { Density = Light * 1e-3 } : Gas.Still);
        for (int y = 0; y < 2 * N; y++)
            for (int x = 0; x < N; x++)
                if (In(x, y)) air.AddFuel(x, y, 0, Light * 0.999 * air.Room(x), 0);
        while (air.Time < Time) air.Advance(0.5, Time);
        double speed = 0, mass = 0;
        for (int y = 0; y < 2 * N; y++)
            for (int x = 0; x < N; x++)
            {
                double here = air.FromBombAt(x, y, 0) * air.Room(x);
                speed += here * air[x, y, 0].Speed.Y;
                mass += here;
            }
        double exact = 9.81 * (1.225 - Light) / (Light + 1.225 / 2) * Time;
        return speed / mass / exact;
    }

    /// <summary>Large cells where nothing happens may change the fire a little, but nothing can get lost between the sizes.</summary>
    [Theory]
    [InlineData(0, 2)]
    [InlineData(0.3, 2)]
    [InlineData(0.3, 3)]
    public void More_sizes_of_cells_lose_nothing(double slowSound, int sizes)
    {
        var scene = Scenes.Find("fireball");
        var dials = scene.Standard.With("graphics", 0).With("fuelBits", 4000).With("slice", 1).With("airCell", 0.3333333).With("duration", 0.3).With("stepSafety", 0.8).With("slowSound", slowSound);
        RunResult one = null!, two = null!;
        Parallel.Invoke(() => one = scene.Run(dials), () => two = scene.Run(dials.With("sizes", sizes)));
        double Of(RunResult r, string name) => r.Numbers.Single(n => n.Name == name).Value;
        Assert.Equal(1, two.EnergyOut.Sum(e => e.Joule) / two.EnergyIn, 8);
        foreach (string name in new[] { "How wide it gets", "Burned", "Brightest" }) Assert.InRange(Of(two, name) / Of(one, name), 0.9, 1.1);
        Assert.InRange(Of(two, "Cells") / Of(one, "Cells"), 0, 0.8);
    }

    /// <summary>What small eddies give back is taken from them, so no energy appears. It has to stir the fire, and not blow it away.</summary>
    [Theory]
    [InlineData(1, 1)]
    [InlineData(3, 1)]
    [InlineData(3, 4)]
    public void Small_eddies_that_push_back_make_no_energy(int sizes, double strength)
    {
        var scene = Scenes.Find("fireball");
        var dials = scene.Standard.With("graphics", 0).With("fuelBits", 4000).With("slice", 1).With("airCell", 0.5).With("sizes", sizes).With("duration", 0.3).With("stepSafety", 0.8).With("slowSound", 0.3);
        RunResult without = null!, with = null!;
        Parallel.Invoke(() => without = scene.Run(dials), () => with = scene.Run(dials.With("backscatter", strength)));
        double Of(RunResult r, string name) => r.Numbers.Single(n => n.Name == name).Value;
        Assert.Equal(1, with.EnergyOut.Sum(e => e.Joule) / with.EnergyIn, 8);
        Assert.NotEqual(Of(without, "Burned"), Of(with, "Burned"));
        Assert.InRange(Of(with, "How wide it gets") / Of(without, "How wide it gets"), 0.8, 1.25);
    }
    /// <summary>Slower sound may change the fire a little, but it can't lose energy. And it has to be worth it.</summary>
    [Fact]
    public void Slower_sound_gives_nearly_the_same_fire()
    {
        var scene = Scenes.Find("fireball");
        var dials = scene.Standard.With("graphics", 0).With("fuelBits", 4000).With("slice", 1).With("airCell", 0.6666667).With("duration", 0.6).With("stepSafety", 0.8);
        RunResult real = null!, slower = null!;
        Parallel.Invoke(() => real = scene.Run(dials), () => slower = scene.Run(dials.With("slowSound", 0.3)));
        double Of(RunResult r, string name) => r.Numbers.Single(n => n.Name == name).Value;
        Assert.Equal(1, slower.EnergyOut.Sum(e => e.Joule) / slower.EnergyIn, 8);
        foreach (string name in new[] { "How wide it gets", "Burned", "Brightest" }) Assert.InRange(Of(slower, name) / Of(real, name), 0.95, 1.05);
        Assert.InRange(Of(slower, "Steps") / Of(real, "Steps"), 0, 0.6);
    }

    /// <summary>The surface of a burning drop gets smaller at a steady rate. For kerosene that's about 1 mm2 each second.</summary>
    [Fact]
    public void A_drop_burns_as_fast_as_a_real_one()
    {
        const int N = 4;
        const double Size = 1e-3, Time = 0.3;
        var air = new Air(N, N, N, 1, Closed, Closed, fuel: Fuel.Kerosene) { Lifts = false };
        air.Fill((_, _, _) => Gas.Still);
        const int Count = 2000;
        // Drops from half to twice the size, and so little of them that the air stays the same
        var bits = new FuelBits(air, Count, 1e-6, Size, 1, (a, b, c) => (new(N * a, N * b, N * c), default));
        for (int n = 0; n < 300; n++) bits.Advance(Time / 300);
        double lost = 1e-6 - bits.Mass, rate = 1e-6 * Time, exact = 0;
        for (int n = 0; n < 1000; n++)
        {
            double size = Size * Math.Pow(2, 2 * (n + 0.5) / 1000 - 1);
            exact += (1 - Math.Pow(Math.Max(0, 1 - rate / (size * size)), 1.5)) / 1000;
        }
        Assert.InRange(lost / 1e-6 / exact, 0.8, 1.25);
    }

    /// <summary>Drops that fly through air lose push, energy and mass, and the air has to get exactly that.</summary>
    [Fact]
    public void Drops_and_air_together_lose_nothing()
    {
        const int N = 10;
        const double Kilos = 0.05;
        var air = new Air(N, N, N, 0.2, Closed, Closed, fuel: Fuel.Kerosene) { Lifts = false };
        air.Fill((_, _, _) => Gas.Still);
        var bits = new FuelBits(air, 500, Kilos, 1e-3, 1, (a, b, c) => (new(0.9 + 0.2 * a, 0.9 + 0.2 * b, 0.9 + 0.2 * c), new(100, 20, 0)));
        var (moving, heat) = air.Energy();
        double before = moving + heat + bits.Moving;
        Vec3 push = bits.Push;
        for (int n = 0; n < 20; n++) bits.Advance(1e-4);
        Vec3 got = default;
        for (int i = 0; i < N * N * N; i++)
        {
            var gas = air[i % N, i / N % N, i / N / N];
            got += gas.Speed * (gas.Density * 0.008);
        }
        Assert.True(got.X > 0.01 * push.X);
        Assert.Equal(push.X, got.X + bits.Push.X, 1e-9);
        Assert.Equal(push.Y, got.Y + bits.Push.Y, 1e-9);
        double last = air.Time;
        while (air.Time < 0.01) { air.Advance(0.5, 0.01); bits.Advance(air.Time - last); last = air.Time; }
        (moving, heat) = air.Energy();
        double after = moving + heat + bits.Moving + bits.MovingGone + air.Glowed;
        Assert.Equal(before + air.BurnedHeat, after, 1e-9 * after);
        Assert.Equal(Kilos, bits.Mass + bits.Gone + air.Burned + air.FuelLeft(), 1e-9);
    }
}