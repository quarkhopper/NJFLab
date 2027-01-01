using NJFLab.Simulator;
using Xunit;

namespace NJFLab.Tests;

/// <summary>A fire in a room without windows has to stay in there, and nothing may get lost.</summary>
public class RoomTests
{
    const double Cell = 0.5;
    static bool Solid(Vec3 at) => Far(at) is > 3 and < 3.5;
    static double Far(Vec3 at) => Math.Max(Math.Max(Math.Abs(at.X - 5), Math.Abs(at.Y - 5)), Math.Abs(at.Z - 5));

    [Theory]
    [InlineData(1)]
    [InlineData(2)] // the walls are half a large cell thick then
    [InlineData(4)] // three sizes
    public void NothingGetsOutOfAClosedRoom(int coarser)
    {
        int cells = 20 / coarser;
        var air = new Air(cells, cells, cells, Cell * coarser, [Edge.Still, Edge.Wall, Edge.Still], [Edge.Still, Edge.Still, Edge.Still], fuel: Fuel.Kerosene) { SlowSound = 0.3, Coarser = coarser };
        air.Block(Solid);
        var (points, tets) = air.Blocks(default);
        double room = 0;
        for (int t = 0; t < tets.Length; t += 4)
        {
            Vec3 P(int n) => new(points[3 * tets[t + n]], points[3 * tets[t + n] + 1], points[3 * tets[t + n] + 2]);
            Vec3 a = P(1) - P(0), b = P(2) - P(0), c = P(3) - P(0);
            room += Math.Abs(a.X * (b.Y * c.Z - b.Z * c.Y) - a.Y * (b.X * c.Z - b.Z * c.X) + a.Z * (b.X * c.Y - b.Y * c.X)) / 6;
        }
        Assert.Equal(Math.Pow(7, 3) - Math.Pow(6, 3), room, 2);

        Vec3 middle = new(5, 5, 5);
        var (moving0, heat0) = air.Energy();
        air.AddBall(middle, 0.6, 0.02, 4e4);
        var bits = new FuelBits(air, 2000, 2, 0.001, 1, (a, b, c) =>
        {
            Vec3 way = new(2 * a - 1, 2 * b - 1, 2 * c - 1);
            return (middle + way * 0.3, way * 100);
        });
        double thrown = bits.Moving + 4e4;
        var detail = new Detail(new(Finer: 2));
        Frame? last = null;
        for (int n = 0; n < 12; n++)
        {
            double until = (n + 1) * 0.03;
            while (air.Time < until)
            {
                double before = air.Time;
                air.Advance(0.5, until);
                bits.Advance(air.Time - before);
            }
            last = detail.Next(new(air.Time, [], [], air.Picture(default)));
        }

        Assert.True(air.Burned > 0.5, $"Only {air.Burned} kg burned");
        Assert.Equal(2, air.FuelLeft() + air.Burned + bits.Mass + bits.Gone, 6);
        for (int z = 0; z < cells; z++) for (int y = 0; y < cells; y++) for (int x = 0; x < cells; x++)
            if (Far(air.Middle(x, y, z)) > 3.5 + Cell * (coarser - 1) / 2)
            {
                Assert.Equal(0, air.FromBombAt(x, y, z));
                Assert.Equal(Gas.Still.Pressure, air[x, y, z].Pressure, 1e-3);
            }
        var (moving, heat) = air.Energy();
        double went = thrown + air.BurnedHeat + air.Lifted + bits.Fell, found = moving - moving0 + heat - heat0 + bits.Moving + bits.MovingGone + air.Glowed + air.Left;
        Assert.InRange(found / went, 0.999, 1.001);

        var v = last!.Fire!;
        double inside = 0;
        for (int i = 0; i < v.Values.Length / 2; i++)
        {
            Vec3 at = v.Low + new Vec3(i % v.Wide + 0.5, i / v.Wide % v.High + 0.5, i / v.Wide / v.High + 0.5) * v.Cell;
            double soot = (double)v.Values[2 * i + 1];
            if (Far(at) < 3) inside += soot;
            else Assert.True(soot == 0, $"The second pass has {soot} g/m3 of soot at {Far(at)} m from the middle");
        }
        Assert.True(inside > 0);
    }

    /// <summary>The way out goes around four corners, in to a closed room that only opens later on, when a part of the wall is gone. Something also moves through the fire.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void FireGoesAroundCornersAndOutOfAHoleThatComesLater(int coarser)
    {
        // Three lanes of 10 m, one after the other. From above:  start ->  then back <-  then -> to the hole
        bool open = false;
        double moved = 0;
        bool Wall(Vec3 at)
        {
            if (at.X < 1 || at.X > 11.5 || at.Z < 1 || at.Z > 11.5 || at.Y > 3) return at.X is > 0.5 and < 12 && at.Z is > 0.5 and < 12 && at.Y < 3.5 && !(open && at.X > 11.5 && at.Z > 8.5 && at.Z < 11 && at.Y < 2.5);
            if (at.Z is > 4 and < 4.5 && at.X < 9 || at.Z is > 7.5 and < 8 && at.X > 3.5) return true;
            return moved > 0 && Math.Abs(at.X - 4 - moved) < 0.5 && at.Y < 1 && Math.Abs(at.Z - 2.5) < 0.5;
        }
        var air = new Air(52 / coarser, 12 / coarser, 26 / coarser, Cell * coarser, [Edge.Still, Edge.Wall, Edge.Still], [Edge.Still, Edge.Still, Edge.Still], fuel: Fuel.Kerosene) { SlowSound = 0.3, Coarser = coarser };
        air.Block(Wall);
        Vec3 bomb = new(2.25, 1.5, 2.25);
        var (moving0, heat0) = air.Energy();
        air.AddBall(bomb, 0.6, 0.06, 1e5);
        var bits = new FuelBits(air, 2000, 6, 0.001, 1, (a, b, c) =>
        {
            Vec3 way = new(2 * a - 1, 2 * b - 1, 2 * c - 1);
            return (bomb + way * 0.3, way * 60);
        });
        double thrown = bits.Moving + 1e5, between = 0, before = 0, outside = 0;
        int checkedAt = 0;
        for (int n = 1; n <= 32; n++)
        {
            double until = n * 0.02;
            while (air.Time < until)
            {
                double was = air.Time;
                air.Advance(0.6, until);
                bits.Advance(air.Time - was);
            }
            if (n == 20) before = Out();
            if (n <= 20)
            {
                moved = n * 0.1;
                air.Block(Wall, new(3, 0, 1.5), new(7, 1.5, 3.5));
            }
            if (n == 20)
            {
                open = true;
                air.Block(Wall, new(11, 0, 8), new(12.5, 3, 11.5));
            }
            // Before the fire gets to the edge of the scene, all fuel has to be somewhere
            if (Sum(at => at.X > 23) < 1e-7) { Assert.Equal(6, air.FuelLeft() + air.StoredFuel + air.Burned + bits.Mass + bits.Gone, 6); checkedAt = n; }
            between = Math.Max(between, Sum(at => at.X < 3.5 && at.Z > 8 && at.Z < 11));
        }
        outside = Out();

        Assert.Equal(0, before);
        Assert.True(between > 1e-3, $"Only {between} kg got to the last corner");
        Assert.True(outside > 1e-3, $"Only {outside} kg got out");
        Assert.True(checkedAt > 20, "The fuel has to be checked after the hole opens too");
        var (moving, heat) = air.Energy();
        double went = thrown + air.BurnedHeat + air.Lifted + bits.Fell, found = moving - moving0 + heat - heat0 + air.Stored + bits.Moving + bits.MovingGone + air.Glowed + air.Left;
        Assert.InRange(found / went, 0.99, 1.01);

        double Out() => Sum(at => at.X > 12.5);
        double Sum(Func<Vec3, bool> where)
        {
            double sum = 0;
            for (int z = 0; z < air.Deep; z++) for (int y = 0; y < air.High; y++) for (int x = 0; x < air.Wide; x++)
                if (where(air.Middle(x, y, z))) sum += air.FromBombAt(x, y, z);
            return sum;
        }
    }
}