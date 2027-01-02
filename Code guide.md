# A guide to the code

This is a tour for somebody who wants to find their way in the code of Porkshop. How the explosion itself works is in the document in the Help menu. The code still says NJFLab, the old name.

## The idea in one minute

There are two programs, and a folder between them.

1. **The simulator** calculates an explosion and writes what it looks like at each moment to files. It knows nothing about windows, cameras or films.
2. **The app** is where you build the scene. It starts the simulator, reads those files and draws them. It calculates nothing about the explosion.

Think of a kitchen and a dining room with a hatch in between. The kitchen puts plates in the hatch, and the dining room serves them. You can rebuild one without touching the other, as long as the plates stay the same.

| Folder | What it is |
|---|---|
| `Simulator` | The explosion itself, in C# (`.cs`) and in programs for the graphics card (`.hlsl`) |
| `Runner` | The command line around it: starts a run, imports a model, climbs a ladder of resolutions |
| `Viewer` | The app, made with Unity. Its code is in `Viewer/Assets/NJFLab` |
| `Tests` | Checks with a known answer |
| `Setup` | The installer |
| `Runs` | Your projects and what was calculated. Not in git |

## Follow one explosion

The best way in is to follow one explosion from the button to the film.

**1. You press Run.** `Workflow.cs` in the app looks at what still fits (`UpToDate`). If the scene changed, it has to be calculated again.

**2. The app starts the simulator.** `Simulation.cs` writes what you placed to `things.json`, and starts `NJFLab.Runner.exe` with your dials.

**3. The scene is set up.** `PlacedScene.cs` makes the air, puts the buildings in it, and holds the bombs until it's their time. If you only read one file, read this one: its `Run` is the whole explosion in order.

**4. Time goes by in small steps.** The loop at the end of `Run` is the heart of the program:

```csharp
while (air.Time < dials.Duration)
{
    // a bomb goes off, if it's time
    frames.Tick(air.Time, Look);   // save a frame, if one is due
    air.Advance(...);              // the air and the fire
    foreach (var bits in flying) bits.Advance(...);  // drops of fuel
    breaking?.Advance();           // the walls
}
```

**5. Each frame is saved.** `Frame.cs` writes the files. The comments at the top say exactly what's in them.

**6. The app draws them.** `FrameFile.cs` and `Shards.cs` read the files, and `FilmPlayer.cs` puts one moment on the screen.

**7. It becomes a film.** `Workflow.cs` goes through all frames, and `Mp4.cs` writes the video.

## The simulator

### The air and the fire

| File | What it does |
|---|---|
| `Air.cs` | The air in cells: how mass, momentum and energy flow from one to the next |
| `Air.hlsl` | The same laws for the graphics card. This is what normally runs |
| `OnGraphics.cs` | Says what the card does, and in which order |
| `Graphics.cs` | The thin layer between C# and the card |
| `Fire.cs` | Burning, soot, glow and small eddies |
| `FuelBits.cs` | Drops of fuel that fly and turn to vapor |
| `Carried.cs`, `Ground.cs` | What the wind takes along, like dust, and where it comes from |
| `Fog.cs` | Fog, from the heat and the pressure |
| `Backscatter.cs`, `SlowSound.cs` | Small eddies that push back, and sound that's slowed down to save time |

On the card, each small program has a verb for a name. One step of the air is `Go` (twice), then `Stir` (eddies mix things) and `Burn`. Now and then `Shine` and `Ray` send light through the smoke. `Fly` moves the drops, and `Waft` and `Raise` move the dust.

`Air.cs` and `Air.hlsl` say the same thing twice. A change to the laws has to go in both, and `GraphicsTests` checks that they still agree.

### Buildings

| File | What it does |
|---|---|
| `Fbx.cs`, `Model.cs` | Read a model, and find which cells its walls go through |
| `Png.cs`, `Rooms.cs` | Which color a picture gives to a part, and the guessed floors and inner walls |
| `Profile.cs` | Guesses what each part is made of |
| `Stuff.cs` | The list of materials, one line for each |
| `Breaking.cs` | Connects a building with the air, and cuts the model in shards |
| `Pieces.cs`, `Pieces.hlsl` | The pieces of wall: how they pull, crack, bump and split |
| `Burning.cs`, `Burning.hlsl` | How walls get hot, burn and give off gas |

In `Pieces.hlsl`, `Pull` works out the joints and the cracks, `Near` and `Hit` the bumping, `Blow` and `GiveBack` the push between air and debris, and `Move` puts it all together.

### The older concrete wall

The first thing that broke here was one concrete wall, worked out much more exactly and far more slowly. It's in `TetMesh.cs`, `ElasticSolid.cs`, `MovingSolid.cs`, `Cracks.cs`, `Exchange.cs` and `Chunks.cs`. Buildings don't use it. It's still there for the tests and the scene `wall`.

## The app

| File | What it does |
|---|---|
| `App.cs` | The middle of it all: starts up, draws and remembers |
| `Projects.cs`, `Project.cs` | The scene, with undo, and what's saved of it |
| `Workflow.cs` | Calculate, render and export, and use again what still fits |
| `Previews.cs` | The quick picture while you change things |
| `Imports.cs`, `Incoming.cs` | Models and photos that come in |
| `AppScreen.cs` | The window: buttons, sliders and the Inspector |
| `Schematic.cs` | The lines in the Scene tab |
| `Stage.cs`, `Weave.shader` | The camera, the lights and the settings of the look. `Draw` makes large pictures in four passes, and the shader weaves those together |
| `FilmPlayer.cs` | Draws one frame |
| `Shell.cs`, `Shell.compute` | The fine detail at the edge of the fire (the breading) |
| `Fire.shader`, `Smoke.compute` | The glow and shade of fire and smoke, and the light in them |
| `Shards.cs`, `Shards.compute` | The broken buildings. Their corners are sent to the graphics card once, and for each frame only the places of the pieces |
| `Scorch.cs`, `Grit.hlsl`, `Photo.cs` | Burned walls, grit, and a photo behind the scene |
| `Commands.cs`, `Api.cs` | What other programs on this PC can ask |
| `Tools.cs`, `Agent.cs` | What an agent can do, and the window to talk to it |

A button and the API call the same function. So if something can be clicked, it can nearly always be tested without a mouse too.

## Where to change what

| You want to | Look in |
|---|---|
| Add a material, or make brick stronger | `Stuff.cs`, where each material is one line. A new one also needs its name in `ModelFile.cs`, for the list in the Inspector |
| Add a dial | `Dials.cs`, and then the place that uses it |
| Change how the profiler guesses | `Profile.cs` |
| Change how fire looks | `Fire.shader` and `Smoke.compute`. That never changes the simulation |
| Change how fire behaves | `Fire.cs` and `Air.hlsl`, in both |
| Add a slider for the look | `Look` in `Stage.cs`, and `AppScreen.cs`. The agent gets it by itself |
| Give the agent something new to do | `Tools.cs` |
| Change the help | `Guide.md`, and the line of help (`Explain`) at the button |

## Rules the code sticks to

- **Nothing is staged.** No code says where something should break or which way fire should go. When it looks wrong, the mistake is in a law.
- **Real units everywhere.** Meters, kilos, seconds. Nothing is "per cell" or "per step", or it would change with the resolution.
- **Energy has to add up.** Each run says at the end how much got lost. Energy from nowhere is a bug.
- **Assumptions are written down** where they're made, and in `CLAUDE.md`, with the sources.

## Trying a change

These are the steps, from this folder:

1. `dotnet build NJFLab.slnx -c Release` builds the simulator.
2. `dotnet test Tests -c Release` runs the tests. It takes a few minutes.
3. `dotnet run --project Runner -c Release -- run fireball` makes a small explosion, in `Runs/fireball`.
4. `dotnet run --project Runner -c Release -- dials` lists every dial.

A new simulator is used by the app at the next run. Changing the app itself needs Unity, and `CLAUDE.md` says how.
