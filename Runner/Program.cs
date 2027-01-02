using System.Globalization;
using System.Text.Json;
using NJFLab.Runner;
using NJFLab.Simulator;

const string Help = """
    run <scene> [--dial value ...]      calculates a scene once, and saves the frames if it moves
        --out folder  puts the frames there, and what it says in run.txt. The app uses this
        --things file what the scene `placed` has in it, as JSON
        --models folder  where the models are that are in it
    import <file.fbx> <folder>          makes a model of it that can go in a scene, and says what it's made of
    ladder <scene> [--dial value ...]   calculates it finer and finer, and makes a page of that
        --rungs 3     how many resolutions, each half the size of the one before. The dials you give are the coarsest
        --keep        if it's good, keep these numbers in Baselines to compare the next ladder with
    film <folder>                       makes the film again from the frames that a run saved
    detail <folder> [--dial value ...]  the second pass: adds small billows to the frames of a fire, and saves them in a folder next to it
        --finer 4     small cells along each side of a cell of the first pass
        --strength 10 how hard the added swirls blow. 1 is what the first pass says, 0 adds none, and 10 is for the look
        --billows 0   how wide the largest ones are (m). 0 is 4 cells of the first pass
        --follows 3   how fast detail fades back to the first pass (s)
        --unmixed 0   how much flame and clean air stay apart at sharp edges, so the fire doesn't get a cold skin. 2 is a good start
        --between 0   how wide the swirls are of a pass in between, that breaks up large smooth shapes (m)
        --seed 1
    dials                               lists all dials
    scenes                              lists all scenes
    describe                            scenes and dials as JSON, for the app
    mcp                                 lets an agent like Claude use the app that's open
    """;

try
{
    return args.FirstOrDefault() switch
    {
        "run" => Run(args),
        "ladder" => Climb(args),
        "import" => Import(args),
        "film" => MakeFilm(args),
        "detail" => AddDetail(args),
        "dials" => Print(Dials.All.Select(d => $"{d.Name,-16} {Dials.Text(d.Default) + " " + d.Unit,-10} {d.What}")),
        "scenes" => Print(Scenes.All.Select(s => $"{s.Name,-10} {s.What}. Uses {string.Join(", ", s.Uses)}")),
        "mcp" => Mcp.Serve().GetAwaiter().GetResult(),
        "describe" => Print([JsonSerializer.Serialize(new
        {
            scenes = Scenes.All.Select(s => new
            {
                name = s.Name, what = s.What,
                dials = Dials.All.Where(d => s.Uses.Contains(d.Name)).Select(d => new { name = d.Name, unit = d.Unit, value = s.Standard[d.Name], what = d.What }),
            }),
        })]),
        _ => Print([Help]),
    };
}
catch (Exception e) when (e is ArgumentException or InvalidOperationException or IOException or InvalidDataException)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}

static int Print(IEnumerable<string> lines)
{
    foreach (string line in lines) Console.WriteLine(line);
    return 0;
}

static int Run(string[] args)
{
    int at = Array.IndexOf(args, "--out");
    string? to = at > 0 && at + 1 < args.Length ? Path.GetFullPath(args[at + 1]) : null;
    if (to != null)
    {
        args = [.. args[..at], .. args[(at + 2)..]];
        Directory.CreateDirectory(to);
        var said = new StreamWriter(Path.Combine(to, "run.txt")) { AutoFlush = true };
        Console.SetOut(said);
        Console.SetError(said);
        Console.WriteLine(string.Join(' ', args));
    }
    at = Array.IndexOf(args, "--things");
    string? things = at > 0 && at + 1 < args.Length ? args[at + 1] : null;
    if (things != null) args = [.. args[..at], .. args[(at + 2)..]];
    at = Array.IndexOf(args, "--models");
    string? models = at > 0 && at + 1 < args.Length ? args[at + 1] : null;
    if (models != null) args = [.. args[..at], .. args[(at + 2)..]];
    var (scene, dials, _, _) = Read(args, ladder: false);
    if (things != null) scene = scene is PlacedScene ? PlacedScene.Load(things, models) : throw new ArgumentException($"--things only goes with the scene placed, and not {scene.Name}");
    var clock = System.Diagnostics.Stopwatch.StartNew();
    string frames = to ?? Path.Combine(Root(), "Runs", scene.Name, "run-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Environment.ProcessId);
    int saved = 0;
    bool solid = false, fire = false;
    var result = scene.Run(dials, frame =>
    {
        Directory.CreateDirectory(frames);
        (solid, fire) = (solid || frame.Tets.Length > 0, fire || frame.Fire != null);
        // Somebody may be watching, so a frame only gets its name once all of it is there
        string file = Path.Combine(frames, $"{saved++:00000}.njf");
        frame.Save(file + ".part");
        File.Move(file + ".part", file, overwrite: true);
    });
    foreach (var n in result.Numbers)
        Console.WriteLine($"{n.Name}: {Dials.Text(n.Value)} {n.Unit}{(n.Exact is { } exact ? $" (exact: {Dials.Text(exact)})" : "")}");
    Console.WriteLine($"Energy: {Dials.Text(result.EnergyIn)} J went in. {string.Join(", ", result.EnergyOut.Select(e => $"{e.Where}: {Dials.Text(e.Joule)} J"))}");
    foreach (string note in result.Notes) Console.WriteLine($"Note: {note}");
    if (saved > 0) Console.WriteLine($"{saved} frames in {frames}");
    if (saved > 1 && solid && !fire) // Unity draws fire
        MakeFilm(["film", frames]);
    Console.WriteLine($"Took {clock.Elapsed.TotalSeconds:0.0} s");
    return 0;
}

static int Import(string[] args)
{
    if (args.Length < 3 || !File.Exists(args[1])) throw new ArgumentException("Which file, and in which folder should the model go?");
    var model = Model.Import(args[1]);
    Directory.CreateDirectory(args[2]);
    string to = Path.Combine(args[2], Path.GetFileNameWithoutExtension(args[1]) + ".njm");
    model.Save(to);
    Console.WriteLine($"{to}: {model.Size.X:0.0} x {model.Size.Y:0.0} x {model.Size.Z:0.0} m, {model.Of.Length} triangles{(model.RealHeight > 0 ? $", and probably {model.RealHeight} m high in reality" : "")}");
    foreach (var p in model.Parts) Console.WriteLine($"{p.Name,-16} {p.Stuff,-12} {p.Area,8:0.0} m2");
    return 0;
}

static int MakeFilm(string[] args)
{
    if (args.Length < 2 || !Directory.Exists(args[1])) throw new ArgumentException("Which folder with frames? A run says where it puts them");
    string folder = Path.GetFullPath(args[1]), film = Path.Combine(folder, "film.html");
    string[] files = [.. Directory.GetFiles(folder, "*.njf").Order()];
    if (files.Length < 2) throw new ArgumentException($"There are no frames to film in {folder}");
    Film.Make($"NJFLab: {Path.GetFileName(Path.GetDirectoryName(folder))}", files, film);
    Console.WriteLine($"Film: {film}");
    return 0;
}

static int AddDetail(string[] args)
{
    if (args.Length < 2 || !Directory.Exists(args[1])) throw new ArgumentException("Which folder with frames? A run says where it puts them");
    var dials = new DetailDials();
    for (int i = 2; i < args.Length; i += 2)
    {
        if (i + 1 >= args.Length || !double.TryParse(args[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out double value) || value < 0)
            throw new ArgumentException($"{args[i]} needs a number, like 0.5");
        dials = args[i] switch
        {
            "--finer" when value is >= 1 and <= 16 => dials with { Finer = (int)value },
            "--strength" => dials with { Strength = value },
            "--billows" => dials with { Billows = value },
            "--follows" when value > 0 => dials with { Follows = value },
            "--unmixed" when value >= 0 => dials with { Unmixed = value },
            "--between" => dials with { Between = value },
            "--seed" => dials with { Seed = (int)value },
            _ => throw new ArgumentException($"The second pass has no {args[i]} {args[i + 1]}"),
        };
    }
    string from = Path.GetFullPath(args[1]).TrimEnd(Path.DirectorySeparatorChar), to = from + "-detail-" + DateTime.Now.ToString("HHmmss", CultureInfo.InvariantCulture);
    string[] files = [.. Directory.GetFiles(from, "*.njf").Order()];
    if (files.Length == 0) throw new ArgumentException($"There are no frames in {from}");
    Directory.CreateDirectory(to);
    var detail = new Detail(dials);
    var work = new System.Diagnostics.Stopwatch();
    double length = 0;
    foreach (string file in files)
    {
        var frame = Frame.Load(file);
        work.Start();
        var finer = detail.Next(frame);
        work.Stop();
        finer.Save(Path.Combine(to, Path.GetFileName(file)));
        length = frame.Time;
    }
    Console.WriteLine($"{files.Length} frames in {to}");
    Console.WriteLine($"Took {work.Elapsed.TotalSeconds:0.0} s for {length:0.0} s of fire, without reading and writing");
    return 0;
}

static int Climb(string[] args)
{
    var (scene, dials, rungs, keep) = Read(args, ladder: true);
    var (climbs, skipped) = Ladder.Run(scene, dials, rungs, Console.WriteLine);

    string root = Root(), baseline = Path.Combine(root, "Baselines", scene.Name + ".json");
    var before = File.Exists(baseline) ? JsonSerializer.Deserialize<Baseline>(File.ReadAllText(baseline)) : null;
    var now = Baseline.Of(climbs);
    string folder = Path.Combine(root, "Runs", scene.Name, "ladder-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Environment.ProcessId);
    Directory.CreateDirectory(folder);
    string page = Path.Combine(folder, "index.html"), numbers = JsonSerializer.Serialize(now, new JsonSerializerOptions { WriteIndented = true });
    File.WriteAllText(page, LadderPage.Make(scene, dials, climbs, skipped, before));
    File.WriteAllText(Path.Combine(folder, "numbers.json"), numbers);

    var verdicts = climbs.SelectMany(Ladder.Judge).ToList();
    foreach (var v in verdicts) Console.WriteLine($"{(v.Good ? "GOOD" : "WRONG")}  {v.Text}");
    if (skipped.Count > 0) Console.WriteLine($"Not on this ladder, because this scene does nothing with it: {string.Join(", ", skipped)}");
    Console.WriteLine(page);

    bool good = verdicts.All(v => v.Good);
    if (keep && good)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(baseline)!);
        File.WriteAllText(baseline, numbers + "\n");
        Console.WriteLine($"Kept in {baseline}");
    }
    else if (keep) Console.WriteLine("Not kept, because something is wrong");
    return good ? 0 : 2;
}

static (IScene Scene, Dials Dials, int Rungs, bool Keep) Read(string[] args, bool ladder)
{
    if (args.Length < 2) throw new ArgumentException("Which scene? 'scenes' lists them");
    var scene = Scenes.Find(args[1]);
    var dials = scene.Standard;
    int rungs = 3;
    bool keep = false;
    for (int i = 2; i < args.Length; i++)
    {
        if (!args[i].StartsWith("--")) throw new ArgumentException($"Expected --dial and not '{args[i]}'");
        string name = args[i][2..];
        if (ladder && name == "keep") { keep = true; continue; }
        if (++i >= args.Length || !double.TryParse(args[i], NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
            throw new ArgumentException($"--{name} needs a number, like 0.05");
        if (ladder && name == "rungs") rungs = (int)value;
        else dials = dials.With(name, value);
    }
    foreach (string unused in Scenes.Unused(scene, dials))
        Console.WriteLine($"NOTE: {unused} doesn't do anything in the scene '{scene.Name}'");
    return (scene, dials, rungs, keep);
}

/// The folder of the repository, wherever in it this is started from
static string Root()
{
    foreach (string start in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
        for (var folder = new DirectoryInfo(start); folder != null; folder = folder.Parent)
            if (File.Exists(Path.Combine(folder.FullName, "NJFLab.slnx"))) return folder.FullName;
    throw new InvalidOperationException("Can't find the folder of NJFLab. Start this from somewhere inside of it");
}
