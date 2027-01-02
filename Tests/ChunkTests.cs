using NJFLab.Simulator;
namespace NJFLab.Tests;

public class ChunkTests
{
    static readonly Material Stuff = Material.Concrete;
    static MovingSolid Block(Vec3 size, Vec3 at, Vec3 speed, Vec3 turning = default)
    {
        var solid = new MovingSolid(TetMesh.Block(size, 0.1, 1, at: at), Stuff, 0.5);
        Vec3 middle = at + size * 0.5;
        solid.Push(p => speed + Vec3.Cross(turning, p - middle));
        return solid;
    }

    [Fact]
    public void FlyingAndTumblingKeepsItsEnergy()
    {
        var chunks = new Chunks([Block(new(0.2, 0.3, 0.6), new(0, 50, 0), new(3, 4, 0), new(5, 1, 8))], air: false);
        double before = chunks.Energy;
        Vec3 from = chunks.Loose.Single().At;
        chunks.Advance(2);
        Vec3 to = chunks.Loose.Single().At;
        Assert.InRange(to.X - from.X, 5.999, 6.001);
        Assert.InRange(to.Y - from.Y, 8 - 9.81 * 2 - 0.001, 8 - 9.81 * 2 + 0.001);
        Assert.InRange(chunks.Energy / before, 0.9999, 1.0001);
    }

    [Fact]
    public void WhatFallsComesToRestOnTheGround()
    {
        var chunks = new Chunks([Block(new(0.3, 0.3, 0.3), new(0, 2, 0), new(1, 0, 0), new(2, 0, 3))]);
        double before = chunks.Energy;
        chunks.Advance(4);
        Assert.InRange(chunks.Fastest, 0, 0.05);
        Assert.InRange(chunks.Lowest, -0.005, 0.005);
        // Nothing gets lost from the books
        Assert.InRange((chunks.Energy + chunks.Bumped + chunks.Dragged - chunks.PushedOut) / before, 0.999, 1.001);
        Assert.InRange(chunks.PushedOut / before, 0, 0.02);
    }

    [Fact]
    public void ChunksBounceOffEachOther()
    {
        var chunks = new Chunks([Block(new(0.3, 0.3, 0.3), new(0, 50, 0), new(5, 0, 0)), Block(new(0.3, 0.3, 0.3), new(0.6, 50.05, 0.02), new(-5, 0, 0))], air: false);
        double before = chunks.Energy;
        Vec3 push = chunks.Momentum;
        chunks.Advance(0.3);
        var all = chunks.Loose.ToArray();
        Assert.True(all[0].At.X < all[1].At.X, "They went through each other");
        Assert.InRange(chunks.Momentum.X - push.X, -1e-6, 1e-6);
        Assert.InRange((chunks.Energy + chunks.Bumped - chunks.PushedOut) / before, 0.9999, 1.0001);
        Assert.True(chunks.Bumped > 0);
    }
}