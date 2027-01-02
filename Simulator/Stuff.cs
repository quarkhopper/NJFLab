namespace NJFLab.Simulator;

/// <summary>What a material does when it gets hot, and how much dust it gives when it cracks.</summary>
/// <param name="Carries">How well it conducts heat, in W/mK.</param>
/// <param name="Holds">What it takes to heat it up, in J/m3K.</param>
/// <param name="Dust">Fine dust from each m2 of crack, in kg. There's twice as much coarse dust.</param>
/// <param name="Boils">The temperature (K) where it turns to gas that burns, or 0 if it only gets hot.</param>
/// <param name="Takes">What that takes, in J for each kg of gas.</param>
/// <param name="Gives">What that gas gives when it burns, in J/kg.</param>
/// <param name="Smokes">The part of it that's smoke right away, whether it burns or not.</param>
public sealed record Hot(double Carries, double Holds, double Dust = 0, double Boils = 0, double Takes = 1, double Gives = 0, double Smokes = 0);

/// <summary>What a wall is made of, for walls that break. Strength is for pulling (Pa), and the crack energy is in J for each m2 of crack.</summary>
/// <param name="Name">What it's called in the app and in saved files.</param>
/// <param name="Thick">How thick a wall of it usually is (m). Imported models are hollow, so nothing in them says it.</param>
/// <param name="Panel">What's built from panels or frames holds together in parts about this large (m), and lets go where those are fixed to each other. 0 for what isn't.</param>
/// <param name="Grain">How many times longer than wide its splinters are, along a level line. 1 for what has no grain.</param>
/// <param name="Stops">If it stops the air when nothing can break. Glass breaks at the first push, so it doesn't.</param>
public sealed record Stuff(string Name, double Stiffness, double Density, double Strength, double CrackEnergy, double Thick, Hot Heat, double Panel = 0, double Grain = 1, bool Stops = true)
{
    // How strong: from memory, in round numbers, for ordinary walls and not for the pure material. So brick is as weak as its mortar, a roof weighs as
    // much as its tiles and beams together, and wood is a frame with boards, that lets go at the nails. Brick, concrete and glass are set so that a
    // wall of 4 x 2.5 m and a pane of 1 x 1.25 m give way at the pressures in table 5.145 of Glasstone and Dolan (1977). Glass itself is far stronger,
    // but a real pane starts to crack at a scratch on its edge.
    // Heat: wood conducts and holds what fits the ignition times of Tran and White (1992), table 3: 0.14 kJ2/K2m4s, 320 C, and 14 MJ/kg from their table 4. The rest of
    // the numbers, and those of the other materials, are round ones from memory. All of the dust and the part that's smoke are assumptions. Wood has none of that:
    // burning it as our fuel already turns up to 2.6% of it to soot, and real oak gives about 1.5% (from memory)
    public static readonly Stuff
        Brick = new("Brick", 6e9, 1800, 0.6e6, 40, 0.25, new(0.7, 1.5e6, 0.05)),
        Concrete = new("Concrete", 30e9, 2400, 1e6, 100, 0.2, new(1.4, 2.1e6, 0.05)),
        // Concrete cracks as easily as that, and then the steel in it still has to be torn apart. With 0.5% of steel that gives way at 500 MPa, and a crack that opens 2 to 4 cm before
        // it's gone, that's 2.5 MPa and 25 to 50 kJ for each m2. Round numbers from memory. Bending it takes more than that, because the steel sits at the outside
        Reinforced = new("Reinforced concrete", 30e9, 2400, 3e6, 4e4, 0.2, new(1.4, 2.1e6, 0.05)),
        Stone = new("Stone", 10e9, 2200, 0.6e6, 60, 0.35, new(2, 2e6, 0.05)),
        Plaster = new("Plaster", 6e9, 1700, 0.4e6, 40, 0.22, new(0.5, 1.2e6, 0.1)),
        Wood = new("Wood", 3e9, 450, 1.5e6, 2000, 0.1, new(0.17, 0.82e6, 0.002, 593, 2.3e6, 14e6), Panel: 2.5, Grain: 5),
        RoofTiles = new("Roof tiles", 2e9, 900, 0.5e6, 200, 0.1, new(0.7, 1.5e6, 0.03), Panel: 2.5),
        Metal = new("Metal", 200e9, 7800, 200e6, 1e5, 0.005, new(45, 3.7e6), Panel: 3),
        Glass = new("Glass", 70e9, 2500, 3e6, 8, 0.006, new(1, 2.1e6), Stops: false);

    // For characters. All assumptions: the pieces don't bend, so these are as stiff as if there's a skeleton in there that holds it up. Pork is mostly
    // water, so it takes a lot of heat. Hair and cloth are thin and light, and go at once
    public static readonly Stuff
        Pork = new("Pork", 1e8, 1050, 0.5e6, 5000, 0.05, new(0.45, 3.6e6, 0, 573, 4e6, 15e6, 0.02)),
        Hair = new("Hair", 1e8, 300, 0.3e6, 500, 0.02, new(0.05, 0.4e6, 0, 503, 2e6, 20e6, 0.03), Grain: 5),
        Cloth = new("Cloth", 1e8, 500, 2e6, 3000, 0.004, new(0.06, 0.7e6, 0, 623, 1.5e6, 16e6, 0.01));

    /// <summary>A part of a model that isn't there for the simulation.</summary>
    public static readonly Stuff LeftOut = new("Left out", 1, 1, 1, 1, 1, new(1, 1), Stops: false);

    public static readonly Stuff[] All = [Brick, Concrete, Reinforced, Stone, Plaster, Wood, RoofTiles, Metal, Glass, Pork, Hair, Cloth, LeftOut];

    /// <summary>The one with this name, or brick for a name from somewhere else.</summary>
    public static Stuff Of(string name) => All.FirstOrDefault(s => s.Name == name) ?? Brick;
}
