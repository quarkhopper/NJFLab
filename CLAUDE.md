# NJFLab

A Windows program in C# that calculates how things blow up, saves every frame, and films the result. Models are imported, a bomb goes off, and stress decides what breaks. Dan makes cinematic videos with it.

It is named after Nuclear Jet Fuel (NJF), the Teardown mod that came before it, with an air simulation in Lua (github.com/quarkhopper/Nuclear-Jet-Fuel, private). Its `DEVELOPERS.md` says how that works and what went wrong before it worked. Read it before you design the air here.

## Principles
- **Calculated, not staged.** No pre-cut models, no "make a hole here", no rule for one shape, room or material. When something looks wrong, find the mistake in the principle.
- **It's rendered first and gets fast later.** A frame may take as long as it needs. Keep the simulator so separate that a real-time one can take its place.
- **No visible voxels.** Grids and elements are for calculating. What you see is the smooth model.
- **Every resolution can be changed.** See below. This isn't a feature for later, it's how we find out if something is right.
- **The look:** strong black contrast, menacing, fire that reads as one burning mass, a rain of small debris. No flames that pulse or turn. Tune the look in the renderer and not in the physics.

## Decisions so far
- Unity 6.7 LTS with URP. HDRP is being phased out.
- The simulator is plain C# without any reference to Unity. It writes frames to disk, and can be started from the command line. Unity sets up the scene, plays back, and renders.
- Air: one compressible simulation for the shock wave, the pressure and the fire together. The mod had a separate shock wave, here that isn't needed.
- Solids: finite elements, small irregular tetrahedra. They split where the material can't take more. Chunks that fly freely become rigid bodies.
- First a version on the processor that's easy to check. The one on the graphics card has to give the same results.
- Models come in as GLB (glTFast).
- The tetrahedra have 10 points. The ones with 4 are far too stiff when they bend.
- Cracks run between the tetrahedra, and what holds a crack together starts with the force that was there when it let go. So a jagged crack costs as much as the flat one it stands for, without any correction for the elements. `Cracks.cs` says how.
- Solids can turn as far as they want, and concrete gets crushed above 30 MPa. Without the crushing, a cracked wall that's stuck between stiff edges springs back like an arch.
- The air is mass, momentum and energy in cells (`Air.cs`). A shock is about two cells thick, so large cells cut off the top of the pressure.
- Air and solids meet along lines in x, y and z, several for each cell of air (`Exchange.cs`). Where a line hits the solid, the air gets the exact answer for something that moves that fast, and the solid gets that pressure. So a wall can be thinner than a cell, and a gap smaller than one. What the solid takes is settled with the same cells.
- Two sides of a crack let go of each other for good once they're half a side apart in any place. A chunk that folds open around an edge otherwise makes energy from nothing (`FoldingTests`).

## Known limits
- Far from a bomb, the pressure settles about 12% below the measured one. TNT keeps burning after it goes off, and that isn't in there yet. Look at `blast` again after step 5, and don't raise the energy of the bomb to hide it.
- Air is still slow: 4 million cells take almost 3 minutes for the 22 ms of `blast`.
- Chunks only feel the side they broke off from, until they've slid half a side away from it. After that they go through each other. That's for step 6.
- Crushed concrete stays solid instead of turning to powder, and a fast load doesn't make concrete stronger. Real concrete does both.
- The tetrahedra come from a grid with moved points, so chunks tend to lie in rows.

## Resolution
### The dials
Each one can be changed alone, from the command line and in Unity:

| Dial | |
|---|---|
| `airCell` | Size of the cells of air, in meters |
| `solidSize` | Size of the tetrahedra, in meters |
| `stepSafety` | Part of the longest stable time step that's used. The step itself always follows from the sizes, nobody sets it by hand |
| `fuelBits` | How many bits the fuel is divided into |
| `dustBits` | How many light particles of debris |
| `couplingEvery` | How many steps of the solid go by between exchanges with the air |
| `duration`, `framesPerSecond` | How much is calculated, and how much of it is saved |
| `slice` | A thin slice instead of the whole scene, for quick tests |
| `seed` | The same seed gives the same run |

### Rules that keep them honest
- **All values are physical, in SI units.** Nothing is per cell, per element or per step. A constant that has to be tuned again for another resolution is a bug.
- **Breaking takes energy.** If an element just breaks above a certain stress, a finer model breaks with less energy, and the result never settles. Use the strength and the fracture energy (J/m2) of the material, and spread that over the size of the element.
- **Weak spots belong to the place, not to the element.** Random strength comes from a noise field in meters, so the same wall has the same weak spots at each resolution.
- **Know what can't be resolved.** The zone where a crack forms is about E x Gf / ft2 long: roughly 0.3 m in concrete, but less than a millimeter in glass. Elements have to be a good deal smaller than that. Where they can't be, say so in the output and don't pretend.

### What it costs
Half the size is 8 times as many cells and half the time step, so **16 times the work**. In a slice it's 8 times. That's why ideas are proven small:

| Level | For | Should take |
|---|---|---|
| Sketch | Does the idea work at all? Mostly slices | Seconds |
| Draft | Does it look and act right? | A few minutes |
| Proof | Does it hold when it's finer? | Up to an hour |
| Final | The video | As long as it needs |

The times are goals. Measure, and choose the sizes for each level from that. Save the state now and then, so a run can go on from there.

### The ladder
`ladder` runs one scene at three or more resolutions, for one dial at a time, and then for air and solids together. It makes one page with:
- the same moments next to each other
- these numbers against the resolution: highest pressure and total push at fixed places, how far the wall bends, energy that went into cracks, size of the hole, sizes of the pieces, speed of the debris, and the time it took
- the energy: what the bomb put in, and where it went

How to read it:
- The numbers have to settle: each step finer changes them less than the one before.
- The exact place of each crack doesn't settle, and it doesn't in reality either. The number and sizes of the pieces should.
- A number that has to disappear, like a difference between directions, has to keep getting smaller itself.
- Numbers that hang on a single crack jump, like how much of the wall is loose: one thread that still holds makes a whole chunk count as fixed. Judge how much of it moved instead.
- If only a smaller `stepSafety` changes the result, the time step is wrong and not the resolution.
- If it gets worse with only finer air or only finer solids, the exchange between them is the first suspect.
- If energy appears from nowhere, stop and fix that first.

Every change to the physics runs a small ladder. Keep the numbers of the last good one in the repo to compare with.

### Commands
From this folder. Ladder pages go in `Runs/` (not in git), the kept numbers in `Baselines/`.

| Command | |
|---|---|
| `dotnet test Tests -c Release` | The tests with a known answer |
| `dotnet run --project Runner -c Release -- ladder beam` | A ladder. `--rungs 4` climbs higher, `--keep` keeps the numbers if they're good |
| `dotnet run --project Runner -c Release -- run beam --solidSize 0.05` | One run, that saves its frames in `Runs/`, with a `film.html` to watch them in 3D. Any dial can be set like that |
| `dotnet run --project Runner -c Release -- film Runs/wall/run-...` | Makes the film again from saved frames |
| `dotnet run --project Runner -c Release -- dials` | Lists the dials. `scenes` lists the scenes |

## Tests with a known answer
Before anything gets blown up:
1. A beam that's fixed on one side bends by P x L^3 / (3 x E x I)
2. A knock travels through a bar at the speed of sound of the material
3. A block breaks at its strength when it's pulled, and uses the right energy, at each resolution
4. The shock tube (Sod) for the air
5. A blast in the open against measured blast tables: pressure and arrival time at several distances
6. A shock that bounces off a stiff wall
7. A shock drives a loose plate away, that's thinner than a cell of air
8. A block that's pressed together gives way at its crushing strength

## Steps
1. The project, the dials, the runner and the ladder, with test 1 as the first thing on it
2. Solids: tests 1 to 3, first as a slice (the scenes `beam`, `knock` and `pull`)
3. Air: tests 4 to 6, first as a slice (the scenes `tube`, `blast` and `bounce`)
4. **One concrete wall, fixed at the edges, and one bomb.** On the ladder. This is where Dan judges if it's going somewhere (the scenes `push`, for the exchange alone, and `wall`)
5. Fuel and fire, and drawing them as a volume in Unity
6. Loose chunks, dust and small debris
7. Imported models: closing them, filling them with tetrahedra, choosing materials
8. More materials: steel that bends and tears, wood, glass

Don't start a step before the one before it holds on the ladder.

### After the prototype
Dan's plans for when the steps above work and are dialed in, in this order:
- Check in the Claude skills that are crucial to the design
- Export videos with ffmpeg
- For fun: import parts of VRChat avatars as models in a scene, and put textures on objects

## Not decided yet
- How the simulator gets on the graphics card: compute shaders in Unity, or a C# library that works without it. Decide that when the version on the processor is right
- How glass breaks, since its crack zone is far too small to calculate
- Which models to import first

## Working with Dan
- He judges the look, and wants to test quickly. Give him something to look at early, and say what's proven and what isn't.
- Keep his effort low: make good decisions and say which.
- Watch the lines of code and the time it takes. No shortcut that's only right in some places.
- Push only when he says so.
