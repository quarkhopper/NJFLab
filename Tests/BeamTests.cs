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
}
