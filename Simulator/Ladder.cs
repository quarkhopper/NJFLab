using System.Diagnostics;

namespace NJFLab.Simulator;

/// <summary>One run on the ladder: the resolution it had, and what came out.</summary>
public sealed record Rung(Dials Dials, RunResult Result, double Seconds);

/// <summary>The same scene, finer each time, for one dial or for a few together.</summary>
public sealed record Climb(string[] Turned, IReadOnlyList<Rung> Rungs)
{
    public string Title => string.Join(" and ", Turned);
    public string Label(Rung rung) => string.Join(" / ", Turned.Select(d =>
        $"{Dials.Text(rung.Dials[d])} {Dials.All.First(i => i.Name == d).Unit}".Trim()));

    public Number[] Values(string name) => [.. Rungs.Select(r => r.Result.Numbers.First(n => n.Name == name))];
}

public sealed record Verdict(bool Good, string Text);

public static class Ladder
{
    /// <summary>What gets finer: one dial at a time, and then air and solids together.</summary>
    static readonly string[][] Climbs = [["airCell"], ["solidSize"], ["stepSafety"], ["couplingEvery"], ["airCell", "solidSize"]];

    /// <summary>A shorter time between steps doesn't make up for large cells and tetrahedra, so those only have to stop making a difference.</summary>
    static bool OnlyTime(Climb climb) => climb.Title is "stepSafety" or "couplingEvery";

    /// <summary>Every step up halves the dial, starting from the values in <paramref name="coarsest"/>.</summary>
    public static (List<Climb> Climbs, List<string> Skipped) Run(IScene scene, Dials coarsest, int rungs, Action<string> log)
    {
        if (rungs < 3) throw new ArgumentException("A ladder needs at least 3 rungs, or you can't see if it settles");
        var climbs = new List<Climb>();
        var skipped = new List<string>();
        foreach (var turned in Climbs)
        {
            if (turned.Any(d => !scene.Uses.Contains(d)))
            {
                skipped.Add(string.Join(" and ", turned));
                continue;
            }
            var done = new List<Rung>();
            var climb = new Climb(turned, done);
            for (int n = 0; n < rungs; n++)
            {
                var dials = turned.Aggregate(coarsest, (d, name) => d.With(name, coarsest[name] / Math.Pow(2, n)));
                var clock = Stopwatch.StartNew();
                var rung = new Rung(dials, scene.Run(dials), clock.Elapsed.TotalSeconds);
                done.Add(rung);
                log($"  {climb.Title} {climb.Label(rung)}: {string.Join(", ", rung.Result.Numbers.Select(v => $"{v.Name.ToLowerInvariant()} {Dials.Text(v.Value)} {v.Unit}".Trim()))}, {rung.Seconds:0.0} s");
            }
            climbs.Add(climb);
        }
        return (climbs, skipped);
    }

    /// <summary>Does what has to settle settle, does it get closer to the known answer, and is all energy accounted for?</summary>
    public static List<Verdict> Judge(Climb climb)
    {
        var verdicts = new List<Verdict>();
        foreach (var first in climb.Rungs[0].Result.Numbers.Where(n => n.Settles))
        {
            var values = climb.Values(first.Name);
            if (first.Exact == 0 && !OnlyTime(climb))
            {
                // How much it changes says nothing about a number that has to disappear, only how much is left of it
                verdicts.Add(new(Shrinks([.. values.Select(v => Math.Abs(v.Value))], first.Enough),
                    $"{first.Name}: has to go to zero, and is {string.Join(", then ", values.Select(v => $"{Dials.Text(v.Value)} {v.Unit}"))}"));
                continue;
            }
            double size = values.Max(v => Math.Abs(v.Value));
            var steps = values.Zip(values.Skip(1), (a, b) => Math.Abs(b.Value - a.Value)).ToArray();
            verdicts.Add(new(Shrinks(steps, size * first.Enough),
                $"{first.Name}: each step finer changes it by {string.Join(", then ", steps.Select(s => Percent(s / size)))}"));
            if (first.Exact == null || OnlyTime(climb)) continue;
            var off = values.Select(v => Math.Abs(v.Value / v.Exact!.Value - 1)).ToArray();
            verdicts.Add(new(Shrinks(off, first.Enough),
                $"{first.Name}: the difference with the exact answer is {string.Join(", then ", off.Select(Percent))} (below {Percent(first.Enough)} is close enough)"));
        }
        double lost = climb.Rungs.Max(EnergyOff);
        // The graphics card counts with 7 digits, and that adds up over thousands of steps
        double enough = climb.Rungs.Any(r => r.Dials.OnGraphics) ? 1e-4 : 1e-6;
        verdicts.Add(new(lost < enough, $"Energy: at most {Percent(lost)} of what went in is missing or came from nowhere"));
        return verdicts;
    }

    public static double EnergyOff(Rung rung) =>
        Math.Abs(rung.Result.EnergyOut.Sum(e => e.Joule) / rung.Result.EnergyIn - 1);

    static bool Shrinks(double[] values, double enough) =>
        values.Zip(values.Skip(1), (a, b) => b < a || b <= enough).All(x => x);

    static string Percent(double part) =>
        (part * 100).ToString(part < 1e-5 ? "0.0e0" : "0.####", System.Globalization.CultureInfo.InvariantCulture) + "%";
}
