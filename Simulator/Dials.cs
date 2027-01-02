using System.Globalization;

namespace NJFLab.Simulator;

public sealed record DialInfo(string Name, string Unit, double Default, string What);

/// <summary>Every resolution that can be changed, and what steers the look. All values are physical, in SI units.</summary>
public sealed class Dials
{
    public static readonly DialInfo[] All =
    [
        new("airCell", "m", 0.1, "size of the cells of air"),
        new("sizes", "", 1, "how many sizes of cells the air has. Cells split in eight where a lot happens, and go back together when it calms down. The smallest are airCell, and each size more has cells that are twice as large"),
        new("solidSize", "m", 0.1, "size of the tetrahedra"),
        new("stepSafety", "", 0.5, "part of the longest stable time step that's used"),
        new("fuel", "kg", 10, "how much fuel the fireball has. The scene, the charge and the height grow along, so choose larger cells and a longer time for more fuel"),
        new("fuelBits", "", 4000, "how many bits the fuel is divided into. Each one gives its fuel to one cell, so with too few a fire burns out too soon. Half the cells needs 8 times as many"),
        new("fingers", "m", 0.08, "how wide the widest fingers are that the fuel is thrown out in. They grow along with the fire, so narrow ones give small billows and wide ones a few large lobes"),
        new("soot", "", 0.08, "part of the fuel that turns to soot where it burns without air to spare. More makes more smoke, and a fire that cools faster"),
        new("sootBurns", "", 0, "how fast hot soot burns away where it gets air: 1 is like measured soot, and at 0 it stays. Burning takes away the black smoke"),
        new("flight", "s", 0, "how long loose chunks fly on after duration, as stiff pieces that fall, tumble and bump in to each other. Only when frames are saved"),
        new("humidity", "%", 0, "how damp the air is. 0 is dry, and 100 is as much water as it can hold. Above about 80 white fog can show where the air gets cold, like behind the shock. Above 100 is for the look: the air stays as damp as it can be, and 200 gives twice as much fog everywhere"),
        new("dust", "%", 0, "how much dust the wind takes from the ground. 0 is none, 100 is like dry soil, and above that is for the look. Only on the graphics card"),
        new("height", "", 1, "how high above the ground it goes off. 1 is normal, and 0.3 is close to the ground, so the fire sucks up dust"),
        new("backscatter", "", 0, "how much of the energy that small eddies lose comes back as swirls. Those make smooth jets and flames break up. 0 is nothing, 1 is a start, and 4 tears them up"),
        new("slowSound", "", 0, "once the shock wave is gone, sound slows down until the wind goes at this part of its speed, so steps get longer. 0 is real sound, and 0.3 is a lot faster"),
        new("graphics", "", 0, "1 works it out on the graphics card, and 0 on the processor. The card is a lot faster, and gives nearly the same. It only does one size of cells for now, so with more sizes it's always the processor"),
        new("breaks", "", 0, "1 lets imported buildings break: walls, roofs and windows come apart where the blast is stronger than their material, and fire gets in through the holes. 0 makes them unbreakable. Only on the graphics card"),
        new("burning", "%", 0, "how strongly the walls of imported buildings burn. Wood that gets hot enough gives off gas, and that burns with flames and smoke. 0 is off, 100 is like real wood, and above that is for the look. Only where buildings break"),
        new("wallDust", "%", 0, "how much dust comes off where walls crack. 0 is none, 100 is normal, and above that is for the look. Only where buildings break"),
        new("dustBits", "", 10000, "how many light particles of debris"),
        new("couplingEvery", "", 1, "steps of the solid between exchanges with the air"),
        new("duration", "s", 1, "how much time is calculated"),
        new("framesPerSecond", "1/s", 30, "how many frames of each second are saved"),
        new("slice", "m", 0, "thickness of a thin slice of the scene, 0 for all of it"),
        new("space", "times", 1, "how much air there is around the building in `room`, in each direction, or to the sides of `fireball` and of placed bombs. What gets to the edge of it leaves the scene, so give a long run more"),
        new("seed", "", 1, "the same seed gives the same run"),
    ];

    readonly Dictionary<string, double> values = All.ToDictionary(d => d.Name, d => d.Default);
    readonly HashSet<string> changed = [];

    /// <summary>The dials somebody set, instead of leaving them at the default.</summary>
    public IReadOnlySet<string> Changed => changed;

    public Dials() { }

    /// <summary>Other values to start from, for one scene. These don't count as changed.</summary>
    public Dials(params (string Name, double Value)[] start)
    {
        foreach (var (name, value) in start) { _ = this[name]; values[name] = value; }
    }

    public double AirCell => values["airCell"];
    public int Coarser => 1 << (int)values["sizes"] - 1;
    public double SolidSize => values["solidSize"];
    public double Kilos => values["fuel"];
    public int FuelBits => (int)values["fuelBits"];
    public double Fingers => values["fingers"];
    public double Soot => values["soot"];
    public double SootBurns => values["sootBurns"];
    public double Backscatter => values["backscatter"];
    public double Flight => values["flight"];
    /// <summary>Full air would turn to fog at the smallest breath of wind.</summary>
    public double Humidity => Math.Min(values["humidity"] / 100, 0.99);
    /// <summary>Above 100% there is more fog than in reality, by the same amount everywhere.</summary>
    public double FogTimes => Math.Max(values["humidity"] / 100, 1);
    public double Dust => values["dust"] / 100;
    public double Burning => values["burning"] / 100;
    public double WallDust => values["wallDust"] / 100;
    public double Height => values["height"];
    public bool OnGraphics => values["graphics"] > 0 && Coarser == 1;
    public bool Breaks => values["breaks"] > 0;
    public double SlowSound => values["slowSound"];
    public double StepSafety => values["stepSafety"];
    public double Duration => values["duration"];
    public double FramesPerSecond => values["framesPerSecond"];
    public double Slice => values["slice"];
    public double Space => values["space"];
    public int Seed => (int)values["seed"];

    public double this[string name] =>
        values.TryGetValue(name, out var value) ? value : throw new ArgumentException($"There's no dial called '{name}'");

    public Dials With(string name, double value)
    {
        _ = this[name];
        bool zeroAllowed = name is "slice" or "seed" or "fuelBits" or "dustBits" or "soot" or "sootBurns" or "humidity" or "dust" or "burning" or "wallDust" or "flight" or "slowSound" or "backscatter" or "graphics" or "breaks";
        if (!double.IsFinite(value) || value < 0 || (value == 0 && !zeroAllowed))
            throw new ArgumentException($"{name} can't be {Text(value)}");
        if (name == "soot" && value > 0.5)
            throw new ArgumentException("soot can't be more than 0.5");
        if (name == "sizes" && value is not (1 or 2 or 3 or 4 or 5 or 6))
            throw new ArgumentException("sizes can only be a whole number from 1 to 6");
        if (name is "graphics" or "breaks" && value is not (0 or 1))
            throw new ArgumentException($"{name} can only be 0 or 1");
        if (name == "slowSound" && value > 0.5)
            throw new ArgumentException("slowSound can't be more than 0.5, or the wind itself presses the air together");
        if (name == "stepSafety" && value > 1)
            throw new ArgumentException("stepSafety can't be more than 1, that isn't stable");
        if (name is "seed" or "fuelBits" or "dustBits" or "couplingEvery" && (value != Math.Floor(value) || value > int.MaxValue))
            throw new ArgumentException($"{name} has to be a whole number");

        var copy = new Dials();
        foreach (var (key, old) in values) copy.values[key] = old;
        copy.changed.UnionWith(changed);
        copy.values[name] = value;
        copy.changed.Add(name);
        return copy;
    }

    public Dictionary<string, double> ToDictionary() => new(values);

    public static string Text(double value) => value.ToString("G6", CultureInfo.InvariantCulture);
}
