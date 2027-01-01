using NJFLab.Simulator;
using Xunit;

namespace NJFLab.Tests;

/// <summary>The second pass may add detail, and has to leave the large shape alone.</summary>
public class DetailTests
{
    /// <summary>A hot ball with soot, in wind that blows steadily to one side.</summary>
    static Frame Ball(int n, double eddies)
    {
        const int Size = 24;
        double time = n / 30.0, wind = 5;
        var values = new Half[2 * Size * Size * Size];
        var flow = new Half[4 * Size * Size * Size];
        for (int z = 0, i = 0; z < Size; z++) for (int y = 0; y < Size; y++) for (int x = 0; x < Size; x++, i++)
        {
            double dx = x - 8.5 - wind * time, dy = y - 11.5, dz = z - 11.5, far = Math.Sqrt(dx * dx + dy * dy + dz * dz), part = 1 / (1 + Math.Exp(2 * (far - 5)));
            (values[2 * i], values[2 * i + 1]) = ((Half)(288.15 + 1500 * part), (Half)(2 * part));
            (flow[4 * i], flow[4 * i + 3]) = ((Half)wind, (Half)(eddies * part));
        }
        return new(time, [], [], new(default, 1, Size, Size, Size, values, flow));
    }

    static (Frame First, Frame Second) Run(double strength, int frames = 15, int seed = 1, double unmixed = 0, double between = 0)
    {
        var detail = new Detail(new(Finer: 2, Strength: strength, Seed: seed, Unmixed: unmixed, Between: between));
        Frame first = Ball(0, 3), second = detail.Next(first);
        for (int n = 1; n <= frames; n++) second = detail.Next(first = Ball(n, 3));
        return (first, second);
    }

    static double Soot(Volume v) => Enumerable.Range(0, v.Values.Length / 2).Sum(i => (double)v.Values[2 * i + 1]) * Math.Pow(v.Cell, 3);
    static double Hottest(Volume v) => Enumerable.Range(0, v.Values.Length / 2).Max(i => (double)v.Values[2 * i]);

    /// <summary>How different the soot is in two fires with the same cells, as a part of all there is.</summary>
    static double Apart(Volume one, Volume two) =>
        Enumerable.Range(0, one.Values.Length / 2).Sum(i => Math.Abs((double)one.Values[2 * i + 1] - (double)two.Values[2 * i + 1])) * Math.Pow(one.Cell, 3) / Soot(one);

    [Fact]
    public void SwirlsAddDetailAndKeepTheSootAndTheHeat()
    {
        var (first, still) = Run(0);
        var (_, rough) = Run(1);
        Assert.InRange(Soot(still.Fire!) / Soot(first.Fire!), 0.97, 1.03);
        Assert.InRange(Soot(rough.Fire!) / Soot(first.Fire!), 0.95, 1.05);
        Assert.True(Hottest(rough.Fire!) <= Hottest(first.Fire!) + 2, $"It got {Hottest(rough.Fire!)} K, and the first pass {Hottest(first.Fire!)} K");
        // Harder swirls move more of it
        double half = Apart(still.Fire!, Run(0.5).Second.Fire!), full = Apart(still.Fire!, rough.Fire!);
        Assert.True(half > 0.02 && full > 1.3 * half, $"{half} of the soot moved with half the strength, and {full} with all of it");
    }

    /// <summary>It changes the large shape, and even then nothing may get lost. Nothing goes below the ground either.</summary>
    [Fact]
    public void ThePassInBetweenKeepsTheSootAndTheHeat()
    {
        Volume without = Run(1).Second.Fire!, with = Run(1, between: 6).Second.Fire!;
        Assert.InRange(Soot(with) / Soot(without), 0.95, 1.05);
        Assert.InRange(Heat(with) / Heat(without), 0.95, 1.05);
        Assert.True(Hottest(with) <= Hottest(without) + 30, $"It got {Hottest(with)} K, and without it {Hottest(without)} K");
        Assert.Equal(0, with.Low.Y);
        Assert.True(with.Wide > without.Wide);
    }

    /// <summary>Soot once got below zero, and that grew until the whole picture was black. This is only a guard: it also passes without that fix. What showed it was one ton in <c>room</c>, 1.6 s at 120 frames per second with <c>--between 7</c>.</summary>
    [Fact]
    public void ThinSmokeNeverGetsBelowNothing()
    {
        var detail = new Detail(new(Finer: 1, Between: 6));
        for (int n = 0; n <= 150; n++)
        {
            // Two puffs of smoke that come and go in strong eddies, next to a wall
            var puff = Ball(n % 40, 40);
            var f = puff.Fire!;
            for (int i = 0; i < f.Values.Length / 2; i++)
            {
                double thin = Math.Pow(Math.Sin(n * 0.08 + (i / f.Wide % f.High > 11 ? 1.5 : 0)), 8);
                f.Values[2 * i + 1] = (Half)((double)f.Values[2 * i + 1] * thin);
                if (i % f.Wide == 14 && i / f.Wide % f.High < 10) f.Values[2 * i] = f.Values[2 * i + 1] = Half.Zero;
            }
            var now = detail.Next(puff with { Time = n / 120.0 }).Fire!;
            Assert.All(now.Values, v => Assert.True(v >= Half.Zero && Half.IsFinite(v), $"{v} in frame {n}"));
        }
    }
    static double Heat(Volume v) => Enumerable.Range(0, v.Values.Length / 2).Sum(i => (double)v.Values[2 * i] - 288.15) * Math.Pow(v.Cell, 3);

    /// <summary>Lukewarm soot at a sharp edge turns in to flame and clean air, with as much heat and soot together.</summary>
    [Fact]
    public void AnEdgeThatsNotMixedKeepsItsSootAndHeat()
    {
        Volume mixed = Run(1).Second.Fire!, apart = Run(1, unmixed: 2).Second.Fire!;
        Assert.InRange(Soot(apart) / Soot(mixed), 0.95, 1.05);
        Assert.InRange(Heat(apart) / Heat(mixed), 0.95, 1.05);
        Assert.True(Hottest(apart) <= Hottest(mixed) + 30, $"It got {Hottest(apart)} K, from {Hottest(mixed)} K");
        Assert.True(Lukewarm(apart) < 0.6 * Lukewarm(mixed), $"{Lukewarm(apart)} g of the soot is still lukewarm, of {Lukewarm(mixed)} g");

        static double Lukewarm(Volume v) => Enumerable.Range(0, v.Values.Length / 2).Where(i => (double)v.Values[2 * i] is > 400 and < 1300).Sum(i => (double)v.Values[2 * i + 1]) * Math.Pow(v.Cell, 3);
    }

    [Fact]
    public void TheSameSeedGivesTheSameDetail()
    {
        Assert.Equal(Run(1, 4).Second.Fire!.Values, Run(1, 4).Second.Fire!.Values);
        Assert.NotEqual(Run(1, 4).Second.Fire!.Values, Run(1, 4, seed: 2).Second.Fire!.Values);
    }

    [Fact]
    public void TheWindIsSavedWithTheFire()
    {
        string file = Path.GetTempFileName();
        try
        {
            var ball = Ball(0, 3);
            ball.Save(file);
            var back = Frame.Load(file).Fire!;
            Assert.Equal(ball.Fire!.Values, back.Values);
            Assert.Equal(ball.Fire.Flow, back.Flow);
        }
        finally { File.Delete(file); }
    }
}
