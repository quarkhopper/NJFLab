# Porkshop (the code still says NJFLab)

A Windows program in C# that calculates how things blow up, saves every frame, and films the result. Models are imported, a bomb goes off, and stress decides what breaks. The owner makes cinematic videos with it.

**Porkshop** is the name of the whole project (the owner, 2027-01-01): a typo of pork chop that stuck. The window and the guide have it. The repo, this folder, the .exe and the code still say NJFLab, and the extension .njf stays. Jokes go in the name, and controls say exactly what they do.

NJFLab was named after Nuclear Jet Fuel (NJF), the Teardown mod that came before it, with an air simulation in Lua (github.com/quarkhopper/Nuclear-Jet-Fuel, private). Its `DEVELOPERS.md` says how that works and what went wrong before it worked. Read it before you design the air here.

The mod isn't called that because it simulates fuel for a nuclear jet engine, but because it looks so damn cool. That's the point of this one too. When accuracy and looks compete for computing time, looks win.

## Principles
- **Calculated, not staged.** No pre-cut models, no "make a hole here", no rule for one shape, room or material. When something looks wrong, find the mistake in the principle.
- **Nice looks come from the right conditions.** When a feature of real explosions is missing, like rolling folds, find out what causes it in reality, and put that condition in: how the fuel is thrown out, how rough it starts, the eddies, the wind. Don't paint the feature on, as long as the strict simulation can still get better.
- **Accurate where it shows.** Put the hard simulation in what makes those features, and keep the rest simple. This isn't a tool for engineers: a temperature that's a bit off is fine if nobody can see it. The tests are there to find mistakes, and not to win decimals.
- **Fine cells go in the fire.** Turbulence makes the folds, and a swirl needs roughly 4 to 8 cells to survive. So the fire and its edge get fine cells, and the air around it coarse ones that only carry pressure and wind. Built as `sizes` (`Blocks.cs`), also for walls that stand still. That finer cells bring out the folds shows on the ladder of a quarter `fireball`: smooth with 67 and 33 cm, rolled up with 17 cm.
- **The system decides where fine cells go.** That's a part of its own, and it looks at what the flow does and not at which scene it is. Fine: interfaces, like the edge of the fire and of the smoke, strong shear, steep changes in heat, and later walls and cracks. Coarse: where the flow is uniform, where it isn't important, and what can't be seen from any side. That last one counts least, because hidden flow pushes the edge around and comes out a moment later. The principles are the same everywhere, only how exact they're worked out differs. So nothing may get lost where two sizes meet. It needs two ways of looking, and either one can ask for fine cells. Geometry: where is the edge now? Dynamics: where is the flow about to become turbulent, because shear is strong or growing? When things change fast it leans to the fine side, and a block goes back to large cells late.
- **Test runs stay short.** Try ideas on small, short fireballs that take a few minutes at most. Long runs are for films and for proof. The skill `improve-the-look` says how to work like that.
- **One real simulation comes first, and passes second** (the owner, 2027-01-01, after seeing the passes). With added passes the fire kept the shape of the first pass, with something swirling inside it: "a fancy inflatable lava lamp". Texture has to grow out of the surface, so the real simulation has to make it. First one version that looks really good, and then faster. The number of cell sizes is a dial (`sizes`), and the cells are a tree that splits and goes back together while it runs. Measured in `room`: the passes hardly change the surface, and lumps that push the surface out only gave larger smooth blobs, so those were taken out again. The passes below stay as tools.
- **Passes, not everything at once** (the owner, 2027-01-01, see the one above). A coarse pass calculates the bones: the large shape, and all that touches the world, like pressure, heat and wind. After that it's known what's going to happen, so finer passes only have to add detail, without pressure or sound and only where the fire is. The detail may be steered: where it goes, how large the billows are and how rough. Chance is only there so it doesn't repeat. The wind of the coarse pass carries it, so it moves like a part of the explosion, and it can be switched off. The detailed simulation (17 cm for 10 kg) stays the reference for what detail should look like, and the video of the mod is the look to get to.
- **A shell on top of the bones**, or the breading (the owner, 2027-01-01: "like a pork chop rolled in breading"). The simulation gives the bones, and a field of its own, with finer cells, lives at the edge of the explosion and gives it more definition. **Built** in the renderer, see [The breading](#the-breading).
- **Patches go back in to the coarse data** (the owner's idea, 2027-01-01, not built). A coarse pass doesn't see small things around it, like a doorway, a crack or a thin wall. So a later pass looks for where those matter, works out just that patch in fine cells, and puts the result back in the coarse data. From the moment that it changes something, like a wall that breaks, the coarse pass goes on again from there. Fire can't run backward, because mixing and burning can't be undone. So going back is jumping to a saved state, patching it, and running forward again. For films that can be done as often as needed. In real time the patch has to be there before the coarse pass is, so doorways and thin walls are looked up when the scene loads. Nothing may get lost at the edges of a patch. For when the fire meets walls. The second pass for the fire (`Detail.cs`) only adds detail and changes nothing in the coarse data.
- **The simulation never knows about rooms and windows** (the owner, 2027-01-01). It only sees cells that are blocked or open, and what happens has to emerge. So no jets that are aimed through an opening. The building in `room` is only a test scene.
- **Bones that are missing have to come from the first pass.** The second pass can only roughen what's there, so a jet that the first pass loses never shows up. A pass 0, or mixed cell sizes again, may look for where the surroundings shape the flow: open cells squeezed between blocked ones, whatever shape that is, and where the air speeds up or the pressure drops steeply. Those places get fine cells, and the jet comes by itself. **Built** for where it's tight, with more than one of `sizes`: large cells that are partly a wall, and places with at most 4 large cells between two walls, always have fine cells (`LookAround` in `Blocks.cs`). There's no rule yet for where the pressure drops steeply outside of the fire.
- **The geometry is looked at again whenever it changes** (the owner, 2027-01-01), and not only when the scene loads, because debris flies around. `Air.Block` can be called at any moment for a part of the scene, and only looks at that part and what's tight around it. Walls in there appear and disappear, but don't push the air yet. What still has to come: the moving pieces of `Exchange.cs`, which do push, in two cell sizes. Nothing in the flow uses line of sight from the bomb, so fire goes around as many corners as there are (`RoomTests`). Only light goes straight, and it doesn't bounce off walls yet.
- **What real time doesn't see** (the owner): there the coarse pass gets a fixed cell size that still looks right, as a dial, and smaller things are missed unless they're marked when the scene loads. The finer passes may overlap walls a bit, because the wall hides it. Only where a wall is thinner than the overlap the detail has to be cut off, or fire shows on the other side. Films can go finer.
- **Everything heavy ends up on the graphics card** (the owner, 2027-01-01): air, fire, drops, the detail, and later cracks and debris too. The processor is for the application itself: the UI, loading scenes, saving frames and running it all. The old air code on the processor goes once the card does what it does: blasts without fuel, walls that move, several `sizes`. Until then it's the reference for the tests, and it doesn't get faster anymore.
- **Real time is where the passes should lead.** So time each pass by itself, against the seconds of fire it makes. Both passes go to the graphics card in the end, the second one first, because each of its cells stands alone and it only changes the look.
- **Go through every dial again once the layers are in** (the owner). One that doesn't change what you see anymore goes to its cheapest value.
- **Mixed cell sizes stay** for the first pass, so all the bones are there, and the later passes add turbulence above a certain cell size (the owner, 2027-01-01). One ton in the open with 1.55 m: the same fire in 28 s, and 61 s with one size. One ton in `room`, first 0.4 s, one seed:

  | Cells | Time | Flames come out | Burned | Outside |
  |---|---|---|---|---|
  | 1.2 m | 18 s | 30 m | 44% | 60% |
  | 0.8 m | 94 s | 30 m | 37% | 53% |
  | 0.8 m, and 1.6 m elsewhere | 46 s | 30 m | 35% | 48% |
  | 0.6 m, and 1.2 m elsewhere | 141 s | 29 m | 35% | 60% |

  The scene ended 30 m from the walls. With 40 m of room they come out to 39 m, so that may still be too little: 2.5 s with 0.8 and 1.6 m took 313 s, and the second pass with `--finer 2` 21 s. Jets come out of the windows at each size. How much is outside hasn't settled.
- **It's rendered first and gets fast later.** A frame may take as long as it needs. Keep the simulator so separate that a real-time one can take its place.
- **No visible voxels.** Grids and elements are for calculating. What you see is the smooth model.
- **Every resolution can be changed.** See below. This isn't a feature for later, it's how we find out if something is right.
- **The look:** strong black contrast, menacing, fire that reads as one burning mass, a rain of small debris. No flames that pulse or turn. Tune the look in the renderer and not in the physics.

## Decisions so far
- **It becomes one Windows app.** Everything can be done in its UI: set up the scene, turn the dials, run the simulation, watch it and export the film. The command line stays, for tests and ladders. So the simulator never needs a console, and each dial explains itself.
- Unity 6.7 LTS with URP. HDRP is being phased out.
- The simulator is plain C# without any reference to Unity. It writes frames to disk, and can be started from the command line. Unity sets up the scene, plays back, and renders.
- Air: one compressible simulation for the shock wave, the pressure and the fire together. The mod had a separate shock wave, here that isn't needed.
- Solids: finite elements, small irregular tetrahedra. They split where the material can't take more. Chunks that fly freely become rigid bodies.
- First a version on the processor that's easy to check. The one on the graphics card has to give the same results.
- The graphics card runs the same laws in `Air.hlsl`, through the DirectX 11 that's a part of Windows (`Graphics.cs`, `OnGraphics.cs`). So nothing has to be installed, the simulator still works without Unity, and Unity can run the same HLSL. A change to the laws of the air or the fire goes in both, and `GraphicsTests` checks that they still agree.
- Models come in as GLB (glTFast).
- The tetrahedra have 10 points. The ones with 4 are far too stiff when they bend.
- Cracks run between the tetrahedra, and what holds a crack together starts with the force that was there when it let go. So a jagged crack costs as much as the flat one it stands for, without any correction for the elements. `Cracks.cs` says how.
- Solids can turn as far as they want, and concrete gets crushed above 30 MPa. Without the crushing, a cracked wall that's stuck between stiff edges springs back like an arch.
- The air is mass, momentum and energy in cells (`Air.cs`). A shock is about two cells thick, so large cells cut off the top of the pressure. Where the air is much slower than sound, the jumps in speed between cells count for less (`Meet`). Without that it smooths as if everything goes as fast as sound, and the small folds of a fire are gone. A quarter fireball with cells of 0.33 m has 28 to 34% more edge at 0.5 s, with five different seeds, and a light ball that rises is 1.8% off instead of 4.9%. It takes a third more steps, because the wind gets faster.
- Air and solids meet along lines in x, y and z, several for each cell of air (`Exchange.cs`). Where a line hits the solid, the air gets the exact answer for something that moves that fast, and the solid gets that pressure. So a wall can be thinner than a cell, and a gap smaller than one. What the solid takes is settled with the same cells.
- The fire is two more things that flow along with the air: what came out of the bomb, and how much of that can still burn (`Fire.cs`). Oxygen and soot follow from those. Fuel burns as fast as eddies mix it with air. Eddies smaller than a cell have their own store of energy: it comes from shear and from the wakes of drops, and fades to heat. Without it the fire burned on far too long. Hot soot glows and cools the fire.
- Liquid fuel flies as drops (`FuelBits.cs`) that turn to vapor at the rate of real burning drops. Fuel that starts as a gas hardly mixes: it stays one cloud and only burns on its outside.
- The fuel is thrown out in fingers (`fingers`), and they grow about 17 times along with the fire. So their width sets how large the lumps are. Whole fireballs with cells of 0.25 m and five seeds have lumps of 1.5 m at 0.5 s with fingers of 8 cm (1.3 to 1.8), and 2.4 m with 30 cm (1.8 to 2.6).
- The charge starts in the small cells (`AddBall`). In the large ones the grid left a cross-shaped seam through the fire. With cells of 0.33 m an even ball got 18% out of round after 0.2 s, and now 5%.
- What the camera sees of the fire is only soot, its temperature and the laws for glow and shade (`Fire.shader`). The look is tuned with the exposure: `_WhiteHot` is the temperature that fills the picture. The owner approved the color and brightness at 1350 K with `soot` at 8%: a white flash, then yellow and orange that darken to black at the edges. Compare later changes with that.
- Waves leave through the edges of the scene. They used to bounce back, because `Meet` also counted less for the jump in speed with the still air outside. That made fire swell and shrink a few times (the owner: "boing boing boing"). The time of it went along with the width of the scene, so it came from the edges. In `EdgeTests` 85% of a wave came back, and now 7%. The cloud of one ton doesn't shrink anymore. Films and numbers from before this fix have the bouncing in them.
- Two sides of a crack let go of each other for good once they're half a side apart in any place. A chunk that folds open around an edge otherwise makes energy from nothing (`FoldingTests`).

## Known limits
- Far from a bomb the pressure is still 8 to 11% below the measured one (`blast` with cells of 5 cm, 91 s on the card). Near the bomb it's 3% off there, and was 10% with cells of 10 cm. The shock arrives up to 6% too early. Don't raise the energy of the bomb to hide it.
- Fire burns out sooner with finer cells, and it hasn't settled. With 6 cm it lasts 23% shorter than the formula says. Half of that gap was too few `fuelBits`. See the ladder under [Sources](#sources).
- While a wall breaks, chunks only feel the side they broke off from, until they've slid half a side away from it. After that they go through each other, until they fly on as stiff pieces (see [Loose chunks](#loose-chunks)).
- Fuel burns as soon as it's mixed with air. It needs no spark and can't go out. Hot air also has the same 'springiness' (1.4) as cold air, so it gets a bit too large for its heat.
- Drops of fuel stay whole. Real ones are torn to mist by wind this strong (Weber number above 12), so ours fly too far and leave soot around the fire. Tearing them was tried, also with the energy of small eddies: the mist stays in one dense cloud, and only 27% of the fuel burns with cells of 0.5 m and 15% with 0.33 m.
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
| `fuel` | Kilos of fuel in `fireball`. The scene grows along, so give it larger cells, wider `fingers` and a longer `duration` too |
| `fuelBits` | How many bits the fuel is divided into. Each one gives its fuel to one cell, so with too few a fire burns out too soon. Half the cells needs 8 times as many. 1 million is the standard, and hardly takes time on the card |
| `fingers` | How wide the widest fingers are that the fuel is thrown out in, in meters. Also for the look: 0.08 is an assumption, and no measurement was found |
| `soot` | Part of the fuel that turns to soot where it burns without air to spare. All smoke is soot. This one is for the look, and isn't a resolution |
| `sootBurns` | How fast hot soot burns away where it gets air. 1 is like measured soot, and 0 (the standard) keeps it all. Also for the look |
| `sizes` | How many sizes of cells the air has. The smallest are `airCell`, and each size more is twice as large. `Blocks.cs` decides where which one goes: a cell splits in eight, and goes back together when it calms down. At 1 all cells are the same. This was `coarser`, where 2 is now `--sizes 2` |
| `backscatter` | How much of the energy that small eddies lose comes back as swirls (`Backscatter.cs`). 0 is nothing (the standard), and 4 tears the fire up. For the look too: which strength is real isn't known |
| `flight` | How long the loose chunks of `wall` fly on after `duration`, in seconds. Only when frames are saved, so not on the ladder |
| `humidity` | How damp the air is in %: 0 (the standard) is dry and 100 is as much water as it can hold. Above 100 is overdrive, for the look: 300 gives 3 times as much fog, by the same amount everywhere. Before it was 0 to 1. See [Condensation](#condensation) |
| `dust` | How much dust the wind takes from the ground in %: 0 (the standard) is none, 100 is like dry soil, and above that is for the look. Only on the graphics card. See [Dust](#dust) |
| `height` | How high above the ground `fireball` goes off. 1 is normal (7 m for 10 kg), and 0.35 is close enough that the fire sucks up dust |
| `slowSound` | An optimization, off at 0. Once the shock wave is gone, sound slows down until the wind goes at this part of its speed (`SlowSound.cs`). 0.3 works well |
| `calm` | An optimization, off at 0. Air that's slower than this (m/s) sleeps until something next to it moves. Only on the graphics card. See [Optimizations](#optimizations) |
| `graphics` | 1 works it out on the graphics card, and 0 on the processor. 1 is the standard for `fireball`, `room` and `blast`. On the card there's one size of cells, and walls stand still. So with more `sizes`, and for a round slice (`blast --slice 1`), it's always the processor |
| `breaks` | 1 lets imported buildings break, and 0 doesn't. See [Buildings that break](#buildings-that-break) |
| `burning` | How strongly the walls of imported buildings burn in %: 0 is off, 100 (the standard in `placed`) is like real wood, and above that is for the look. See [Walls that burn](#walls-that-burn) |
| `wallDust` | How much dust comes off where walls crack in %, the same way |
| `dustBits` | How many light particles of debris |
| `couplingEvery` | How many steps of the solid go by between exchanges with the air |
| `duration`, `framesPerSecond` | How much is calculated, and how much of it is saved |
| `slice` | A thin slice instead of the whole scene, for quick tests |
| `space` | How much air there is around the building in `room`, around and above placed bombs, or to the sides of `fireball`. 1 is normal. What gets to the edge of it leaves the scene, and a ton does that within 1.6 s. 1.75 for 4 s |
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

### The levels
In the app, one choice sets the cells, the fuel particles and the time steps together (the owner, 2027-01-02): `Levels` and `KeepExact` in the viewer. They go by how many cells fit across the fire of the largest bomb, so a level means the same for 10 kg and for a ton, and they stop at 45 million cells. 100 kg at 9 m next to the wooden house, 0.5 s, seed 1, on the card:

| Level | Cells across the fire | Cells | Time | Burned | Wall out of its place | Energy of the cracks |
|---|---|---|---|---|---|---|
| Sketch | 30 | 0.9 m | 3.7 s | 53% | 65% | 57 kJ |
| Draft | 60 | 0.45 m | 11 s | 58% | 78% | 90 kJ |
| Proof | 120 | 0.225 m | 75 s | 63% | 76% | 91 kJ |
| Final | 180 | 0.15 m | 346 s | 61% | 87% | 119 kJ |

- The fire hardly changes after Proof. The damage hasn't settled: Draft and Proof agree, and at Final more of the wall comes loose. It's one seed, and a build ran next to Final, so its time may be a bit long.
- **All four take the long steps**: `stepSafety` 0.8 and `slowSound` 0.3 need half as many steps as 0.5 and real sound. With three seeds each, at 0.6 m, none of the 15 numbers moved by more than another seed moves it, but the time only went from 6.3 to 5.0 s in a scene this small.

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
| `dotnet run --project Runner -c Release -- run fireball --airCell 0.25 --fuelBits 16000` | A whole fireball. With `--slice 1` it's a quarter between two mirrors, for the ladder |
| `Viewer/Build/NJFLab.exe` | [The app](#the-app). `FilmMaker.cs` says how to make films without it, from the command line |
| `dotnet run --project Runner -c Release -- run room --fuel 1000 --fingers 0.3 --airCell 0.4 --backscatter 4` | A fire in a closed building with ten windows, that can't break |
| `dotnet run --project Runner -c Release -- detail Runs/fireball/run-...` | The second pass: adds small billows to a fire |
| `dotnet run --project Runner -c Release -- dials` | Lists the dials. `scenes` lists the scenes |

- **One seed is one roll of the dice.** Use the same seed on both sides to see what a change does. But before calling something an effect or a bias, like one side that burns longer, repeat it with about five seeds. In the owner's earlier project a seed that never changed looked like biases that didn't exist.

## The app
`Viewer/Build/NJFLab.exe` (not in git). Build it with Unity: `-batchmode -quit -projectPath Viewer -executeMethod NJFLab.Viewer.AppMaker.All`. It's an editor: you place bombs and boxes, see a preview while you do, render a film, and export it.

- **A project** is a folder in `Runs/` with a `project.json` (`Project.cs`): what's in the scene, the dials, the look, the camera, and how long the film is. Its runs are next to it. Older runs and test scenes open without one, and then only their look can change.
- **Four tabs.** Scene is where things are placed (`Schematic.cs` draws the lines from the same camera as the picture), Simulation is only the structure and the forces, Explosion is the real picture, and Film is the finished mp4.
- **The Simulation tab** (the owner, 2027-01-02: "I want to just see forces and no other frills"): `Forces.cs`, and `-pure 1` of `FilmMaker`. Use it for physical tests, and don't render fire for those. Colors are how hard the joints of a piece are pulled now, as a part of what they can take. Arrows are the push of the air on a piece (above 100 N) and the wind (above 3 m/s). The simulator saves those forces in a `.njl` next to each frame.
- **Steps** (the owner: "workflow steps can build off of previous ones"): Run simulates, renders and exports, as chosen in the project (`renders`, `exports`). What still fits is used again: the simulation by `UpToDate`, and the film by `FilmOf`.
- **Nobody may take old content for new** (the owner, 2027-01-02). When the scene or the look changed, a line over the picture says so (`Outdated`). And when Run has to calculate again, it first asks what to do with the files of the last run, and takes that out of all tabs (`Clear`).
- **The film comes first and export after it** (the owner). Render film only calculates when something in the scene changed since the last run (`UpToDate`), and then makes the mp4. Export only copies it.
- **The preview** calculates the scene again in at most 200,000 cells, half a second after a change, and shows it behind the lines. About 6 s for 10 kg and for a ton with dust. It has no fine detail. Its frames are in `Runs/.preview`.
- **Time left** (`Doing` in `App.cs`, the bar at the lower right) goes by the last 8 frames and not by the average, because the first moments of an explosion take far longer. It adds how long the last film took to render. `work` in `GET state` has the same numbers.
- **Layers** (the owner, 2027-01-02: to analyse a film without the explosion). Those in the View menu are only for looking, and work in every tab. In the Film tab it then draws the saved frames with the same camera (`Redrawn`), because a video has no layers. What goes in to the film is chosen under Steps (`bakesFire` and so on in `Project.cs`, `POST steps`).

**Work on the explosion with the app open**, so the owner can watch. What a change needs:

| Changed | To see it |
|---|---|
| The simulator | `dotnet build`, and start a run. Each run gets a copy of the newest one (`Simulation.cs`). For new scenes or dials also `POST refresh` |
| Shaders, compute shaders, materials, `App.uxml`, `App.uss` | `-executeMethod NJFLab.Viewer.AppMaker.Look`, and `POST refresh`. About 10 s |
| The C# of the app | `POST quit`, `AppMaker.All`, and start it again. It comes back with the same explosion and frame, and a run goes on in the meantime |

**The API** (`Api.cs`) is on `http://127.0.0.1:17017`, only for this PC, and web pages are refused. Bodies are JSON, and only what's in them changes. Every POST answers with the whole state.

| | |
|---|---|
| `GET state`, `scenes`, `runs` | What's open and what went wrong, the scenes with their dials, and the saved explosions |
| `GET picture`, `view` | The window as a PNG, and only the explosion. `view` needs `ready` to be true in the state |
| `POST project` | `{"name":"mushroom-cloud"}` opens it, or makes it |
| `POST things` | `{"things":[{"kind":"bomb","name":"Bomb","x":0,"y":11,"z":0,"fuel":1000,"delay":0},{"kind":"light","x":5,"y":6,"z":0,"reach":10,"hue":30,"tint":0.3},{"kind":"box","x":-5,"y":0,"z":0,"wide":1,"high":5,"deep":8,"turn":0}]}` |
| `POST tab`, `preview` | `{"tab":0}` is the scene, 1 the explosion and 2 the film. `{"on":true}` |
| `POST simulate`, `render` | `render` takes `seconds`, `filmSpeed` and `size` (places in the lists of `Project.cs`), and makes the whole film |
| `POST steps`, `runsteps` | `{"renders":false,"exports":false,"again":false}` chooses what Run does, and `runsteps` presses it. With `{"old":"keep"}` or `"delete"` it doesn't ask what to do with the last run. Tab 3 is the Simulation tab |
| `POST still`, `export` | A picture of this moment, and `{"file":"film.mp4"}`, that can only go in the folder of the project |
| `POST report` | `{"file":"report.zip"}`, the crash report of the Help menu, also only in the folder of the project |
| `POST details`, `free`, `through` | `{"name":"another name","notes":""}`. `free` takes the fields of `View`, for your own view of the scene, and `through` takes `{"on":true}` to look through the camera of the film |
| `POST import`, `photo`, `drop` | `{"file":"C:/.../house.fbx"}`, puts a model in the open project, or a photo behind it. `drop` takes a folder too, and then asks in the window |
| `POST seed` | Another random seed |
| `POST open` | `{"run":"room/run-..."}` |
| `POST play` | `{"playing":0,"frame":20,"speed":0.5}` |
| `POST look`, `view` | The fields of `Look` and `View` in `Stage.cs`, like `{"breading":1,"white":1500}`. Each explosion remembers its own, in `app.json` in its folder |
| `POST dials`, `run` | `{"scene":"fireball","dials":[{"name":"airCell","value":0.3}]}`. `dials` only turns them, and `run` starts it too |
| `POST stop`, `film`, `refresh`, `quit` | `film` takes `width`, `height` and `speed` (1 is real, 0.5 half), and puts an mp4 with the frames |

- What a button does and what the API does is the same function. `App.cs` starts, draws and remembers. The rest of that class is in parts: `Projects.cs` (the scene and undo), `Workflow.cs` (calculate, render, export), `Previews.cs`, `Imports.cs`, `Incoming.cs` (dropped files), and `Commands.cs`, a table with everything the API can do. The window itself is `AppScreen.cs`.
- `Stage.cs` is the camera, sky, ground and lights. `FilmMaker` uses the same one, so the app and the command line make the same pictures.
- **How it works** is a document (made in Claude Docs, without an author), for people who ask. In `Viewer/Assets/StreamingAssets/How it works` are its text as Markdown, its pictures, and the PDF. The Help menu shows the Markdown, and has a button for the PDF. When the document changes, replace all three.
- **`Reading.cs`** shows any Markdown as a page with its sections on the left. The guide and the document both use it. It knows headings, paragraphs, lists, tables, links and pictures, and nothing else.
- `Guide.md` explains the app, and the app shows it with F1. Keep it up to date when a button or dial changes. Everything in the window needs a line of help too (`Explain` in `AppScreen.cs`).
- Each frame is drawn once and kept, until the look, the camera or the size of the window changes. So the first time it plays slowly, and after that at its real speed.
- Breading needs all frames in order. After a jump it has to catch up first, and says so at the bottom.
- Solid things without a fire get daylight (`sun`). For fires the sun is off, so the look that the owner approved is the same.
- `POST click` with `x` and `y` clicks in the window without the real mouse, `toX` and `toY` drag, `scroll` scrolls, and `right` and `shift` hold those. It goes straight to the layout, so it also works while the owner does something else on the PC. In pixels of `GET picture`, to test the buttons.
- `-port 17018` on the command line gives the app another port, to test next to a Porkshop that's open.
- **Crash reports** (the owner, 2027-01-02, for the testers of the alpha): `Report.cs`, Help > Export crash report. A zip with the logs, the crash and the scene, and never a key, model, photo or film. Porkshop sends nothing by itself. **Help > Report a problem** has a field for their own words, also about an agent that doesn't help.
- **`Code guide.md`** is a tour of the code, for the owner and for who wants to change it. Keep it right when files move or get another job.
- `Mp4.cs` writes films with what's in Windows, without the Unity editor.

### The agent
`Tools.cs` is the whole list of what an agent can do, and it checks each value itself. The agent window (`Agent.cs`) and the MCP server (`Runner/Mcp.cs`, `NJFLab.Runner mcp`) both use it, so there's one list to keep safe.
- **It doesn't give advice by itself** (the owner: no wasted tokens). What it could say is in the guide, and `read_help` looks up one section when the user asks.
- **No tool takes a file or a path**, and there's none for `export`, `click` or `quit` (the owner: no changes outside the app). Nothing can change while a film is made. `simulate` and `render_film` wait until the user presses Allow.
- The sliders of the look come from `AppScreen.cs` by themselves, with their names and limits. So a new slider is a new setting for the agent too.
- **The API needs a key** in the header `X-Porkshop-Key`, that's new at each start and is in `Runs/.key`. It stops web pages and casual use, but not a program that can read your files.
- The user's own key for the server is in the Credential Manager of Windows (`Secret.cs`), one for each server. Never in `app.json`, a project or a log.
- It's the Messages API over plain HTTP, because the SDK would be one more thing to install. The conversation only gets longer, and what the model says goes back exactly as it came, or its thoughts don't count anymore.
- `Measured.cs` answers how large the cloud gets and when, from about 30 frames. The cloud is what you can hardly see through from the side.
- Tested with a server on this PC that plays the model. **Not tested with the real one**, because that needs a key.

### Models
`Add > Import model (FBX)`, `NJFLab.Runner import <file.fbx> <folder>`, or `POST import` with `file`. The agent can't import, because that takes a file, but it can change what the parts are made of (`set_material`).
- `Fbx.cs` reads the binary file, and `Model.cs` makes triangles in meters of it, in parts of one material. The result is a `.njm` in the folder `models` of the project. The simulator and the app (`ModelFile.cs`) both read that. Unity can't read FBX while the app runs, and this way nothing had to be installed.
- **The air gets cells that are blocked** (`Mark`): where the surface crosses the line between the middles of two neighbors. So a wall has no holes however thin it is, it never gets thicker than a cell, and the model doesn't have to be closed. Most of the models that the owner has aren't. The frames only have those cells, and the app draws the model itself, so there are no voxels.
- **Drops used to slip through walls that aren't straight**, where two blocked cells only touch with an edge. The fire in a closed room that was turned 30 degrees came out. `Reaches` in `Fire.cs` and `Air.hlsl` stops that, and `FireOnlyComesOutOfTheWindow` tests it.
- **Boards:** long, low strips of wall on top of each other, at least six and about as high, are wood, and so is the wall behind them (`Boards` in `Profile.cs`). Before that, a white wooden house was plaster on a core of stone. Of the nine buildings only the two wooden ones have them.
- **Characters** are recognized without a key (the owner, 2027-01-02): a skeleton in the file, or at least two parts named like those of a body (`Alive`). Then parts are pork, hair, cloth or metal by their names, and with a skeleton the name of the shape counts too. The numbers of those materials are all assumptions. It works on the owner's first avatar. `FBX` of VRChat avatars can be imported as is.
- **Ragdoll** (the owner, 2027-01-02: "OH HELL YES"). The FBX says where the bones are, and which point goes along with which. `Bends` in `Model.cs` keeps the spine, neck, arms and legs, by the usual names, and fingers and hair go along with what they hang on. Where two limbs meet, `Hang` in `Pieces.cs` makes two joints: muscles that hold the pose, and a bone that they then hang on and can turn around in any direction. Once some of the muscles give way, all of that body goes limp. Tested as an arm that swings (`ALimbSwingsOnItsJoint`).
  - A body always hangs together, and clothes have a body in them, also where the maker left it out. Two limbs that don't hang on each other, like both legs, aren't joined.
  - **Assumptions:** muscles are 0.1 times as strong as tearing off, limbs 6 times, the body is 5 cm of pork everywhere, and how stiff joints are. Joints have no limits, so a knee can bend forward too, and limbs next to each other don't bump.
  - She stands by herself in calm air. A bomb of 1.5 kg at 2 m doesn't knock her over, because it's mostly fire and hardly a blast. The shock of 60 kg at 19 m does.
  - **Not in it yet:** hair and fingers that swing. Shards stay stiff, so elbows open up in cracks instead of stretching.
- **The profiler** (`Profile.cs`) goes by the name of the material, its color, and the size, slope and place of each loose piece. So one gray material becomes a stone part and a roof part. It's only a guess, and the Inspector shows it before anything is calculated. The height comes from the door, that it takes as 2.3 m (an assumption). The colors and sizes it goes by are made up, and were only tried on nine buildings of one maker.
- **Not in it yet:** drawing textures (each part has one color from them), and other formats like GLB. With `breaks` at 0 only glass and what's left out let the air through, from the start.
- The owner's buildings are from Quaternius. The [license](https://quaternius.com/license.html) (QAL 1.0, read on 2027-01-01) allows films and screenshots, also commercially and without credit, but the models can't be passed on. So never in the repo or the installer.

### Buildings that break
The dial `breaks`, 1 in `placed` and only on the graphics card. `Breaking.cs` connects a building with the air, `Pieces.cs` and `Pieces.hlsl` are the walls. Boxes still can't break.
- **The wall of `wall` was far too slow for a building**: 9 m2 of it takes 50 s for 0.01 s. So here each blocked cell is one stiff piece, and where two of them touch, four springs hold them together. Those crack by the same law as `Cracks.cs`: they let go at the strength of the material, and opening takes its crack energy. Which ones go follows from the forces.
- **The air pushes on both sides of each piece**, with the pressure of the open cells next to it. A piece that's 0.4 cell out of its place opens its cell (`Fill` and `Free` in `Air.hlsl`), and from then on the wind drags it along. So fire gets in through the holes, and nothing knows what a window is.
- **On the card**, one step of 10,000 pieces takes 0.033 ms, and 0.56 ms on the processor. Until pieces hit the ground both gave the same numbers, so the processor version is gone (the owner). The card keeps how far a piece is from its place and not where it is, because a wall cracks after about 0.02 mm and 7 digits can't hold that at 20 m.
- **The energy adds up** within 2% in `PiecesTests`, and within 0.2% for a whole house that comes down. Bumping is counted as the work that its pushes do, because counted from the speed before each push it seemed like 6% came from nowhere. Two mistakes showed up there: a wall that folds open like a hinge has to let go (like in `Cracks.cs`), and pieces may not start to bump when they're already in each other.
- **The building first sinks in to its own weight.** Joints that carry more than they can are made strong enough for 1.5 times that, so it stands until something hits it.
- **Fixed or loose** (the owner, 2027-01-02: "a very weak joint to the ground"): `grip` of a model, "Fixed to ground (%)" in the Inspector. 100 never lets go, like a foundation. Below that, a piece on the ground lets go once it's pulled or pushed harder than `grip` x 10 kPa on its own area (`Loosen`, the scale is an assumption). Characters start at 1 and the rest at 100. Tested in `AWeakGripLetsGo`.
- **What you see** is the model itself, cut in shards with straight sides at any angle (`Cut`). Until a piece moves it's exactly the original surface (`CuttingChangesNothing`), and only then its shard shows how thick the wall is. At first the thickness was always there, and the porch looked jagged before anything happened (the owner). Broken pieces are closed all around (the owner saw right through them), also glass and trim. What has its own thickness in the model is filled up to halfway to the face across from it (`Across`), a wall is as thick as its material, and a small thing on it as thick as fits its size. Which side is out comes from the model (`room` in `Cut`). A piece can have shards that don't touch, like a window frame and the wall behind it, and loose on the ground those moved as one with air in between (the owner). `Fill` in `Breaking.cs` puts something between them: 12% of the debris of the street had such gaps, and now none. Only the outer edge of a piece gets sides (`Shared`), or a dense model takes several times the memory: two programs drawing one street at once crashed on that. What fills trim shows once it's 30 cm from its place (`Shards.Late`), because on a building that only cracks it stuck out in front of the window frames. Walls show it in every crack, and a face narrower than 1.5 times the thickness of a wall isn't a wall. Check this at 15 cm: a draft has too few small bits to show it. Counting the bits that are only a surface finds it at once: 22% before, and now 0.
- **Floors and shear walls** (the owner's idea): `Rooms.cs` guesses them at import and adds them to the model as three parts more, so the simulation still knows nothing about rooms, and "Left out" takes them away. It finds what's inside by letting air in from all sides, so models that are open get none. A story is 2.7 to 3.8 m, where floors cross the least glass. Before this, an empty wooden house fell down almost by itself: with 0.02 kg of fuel 97% of its wood was gone after 1.5 s, and now 0% (30 cm cells, one seed).
  - **Steel matters most.** Plain concrete snaps, so floors of that fell just like the rest. `Reinforced concrete` takes 40,000 J/m2 to tear instead of 100 (worked out from 0.5% of steel in round numbers, from memory). With 8 kg next door, 51% of the brick was gone instead of 90%. Six times stronger seams changed nothing, because brick breaks in the middle of a wall.
  - The light inner walls are always wood, so there's something in there that burns. The skill `break-a-building` has the numbers and how to get from an idea to a film.
  - **Assumptions:** all of it. Real buildings aren't looked up.
- **Filling the gaps of a dense model** used to compare each shard of a piece with all others. Belle in 45 cm cells took 50 GB and never got to its first frame. Now at most 600 of each piece are compared (`Compared` in `Breaking.cs`).
- **Colors** (the owner saw many gray faces). Three causes: some files only have a gray, while the name of the material says `LightBlue` (`Tinted` in `Profile.cs`, as light as the gray was), the color is only in a texture (`Png.cs`: the average of the places that a part uses, if the picture is next to the model; otherwise a gray head gets the color of the skin), and broken walls were painted inside too. Now broken wood and plaster have a color of their own (`Inside` in `ModelFile.cs`). How strong all of these colors are is an assumption.
- **The corners of the shards only live on the graphics card** (`Shards.compute`; the owner: watch the memory without giving up quality). They're sent once, and after that only where the pieces are. Before, the app had them in its memory twice and sent them all again for each frame: the street with 15 cm cells took 22.8 GB, and now at most 13.9 GB. In the Simulation view the picture is the same. Unity needs the empty mesh to have zeros in it, or it sometimes drops it.
- **Panels** (after the owner saw a house turn in to "a pile of legos"). Each joint was equally weak, so everything fell apart in bits of one cell. Real frame houses let go where whole panels are fixed to each other. So wood, roofs and metal have a `Panel` size in `Stuff`, laid like bricks along the building: inside one it's 4 times as strong and a crack takes 10 times the energy, and where walls meet at an angle or change material it's only as strong as the material. It's the same for each building, and only says where it's fixed and not where it breaks. Brick and stone have none, but weak spots 2 m wide.
- **Loose pieces split during the run** (`Shatter` in `Pieces.cs`, `Divide` in `Breaking.cs`; the owner's idea). Every 4 ms each loose piece is looked at: how fast it was torn off, or how hard it hit something. The size of the bits follows from that by one rule for all materials: size^3 = 12 x crack energy / (density x rate^2). Torn apart at 100 per second, brick gets 3 cm, glass 2 cm and wood 17 cm. The cracks take their energy from the motion, and with too little of that there are fewer. Wood splits in splinters 5 times longer than wide (`Grain`, an assumption). The model is cut at that moment, and the new shards are in a `.njs` next to the frame.
- **Loose pieces push the air** (`Crowd`, `Blow` and `GiveBack` in `Pieces.hlsl`): it gets exactly what they lose, within 0.1% of the momentum. How hard follows from the area that faces the wind, and from how much of a cell all of them close off together: 1 / (open part)^2, like a screen, at most 100 times (an assumption). A flat roof of 6 x 6 m that falls at 8 m/s blows 60 to 95% of the air under it out of the sides, up to 13 m/s at the ground (`AFallingRoofBlowsTheAirOut`, cells of 0.5 and 0.25 m). In the wooden house with 3 kg inside there's no puff: the roof breaks up first, and the walls hold back the wind. That wind gets to 13 m/s at the ground at 0.4 s, and was 34 when pieces didn't push (cells of 0.5 m, one seed).
- **Limits of splitting:** nothing smaller than 4 cm, 16 bits at once, and about 100,000 in total. A run says so when it's full. One house with 40 cm cells and 100 kg outside got 44,000 bits in 1.2 s.
- **What was measured** (Glasstone and Dolan, see [Sources](#sources)), with the pressure beside the blast: windows go at 0.5 to 1 psi, wood panels at their connections at 1 to 2, brick at 3 to 10, and concrete without steel at 1.5 to 5.5. Ours were 14 for a window and 9 to 11 for concrete, and now all of them fit (`GivesWayAtMeasuredPressures`). In the test houses of 1953 and 1955, 1.7 psi took windows, doors and some rafters, and 5 psi brought wooden and brick houses down: side walls fell outward, and roofs came off in sections. A whole house of ours hasn't been compared with those yet.
- **Glass over a wall counts as a window**, because models often have a pane on a wall that goes on behind it.
- **Assumptions:** everything in `Stuff`: how thick a wall of each material is, and its strength and crack energy, in round numbers from memory, except the strength of brick, concrete and glass. And how much stronger a panel is inside. Also sliding two pieces apart is twice as hard as pulling them, rubbing 0.6, bouncing 0.2, and the drag of a loose piece.
- **Given up, or not in it yet:** no piece is smaller than a cell, and glass takes more energy to break than in reality. What walls that still stand take from the air stays in the air, and a cell that opened stays open. Walls have no inside, and there is no furniture, only the guessed floors and inner walls. Dust comes only from cracks.
- **A small ladder:** one wooden house with 3 kg of fuel inside, 0.6 s, with cells of 0.5, 0.4 and 0.3 m. 85, 84 and 84% of the wall leaves its place, and the cracks take 187, 142 and 132 kJ. What the air does to the walls hasn't settled: 2171, 1157 and 834 kJ. With another seed at 0.4 m it's 85%, 147 and 1257 kJ.

### Walls that burn
The dials `burning` and `wallDust`, 100 in `placed`, for what can break. `Burning.cs` and `Burning.hlsl`.
- **Each side of a piece has four layers** that heat goes through. The light of the fire heats them (`ToLit` in `Air.hlsl` keeps what shines in to each cell), and so does the hot wind. They glow too. No rule says what burns or when.
- **Wood that gets to 320 C turns to gas and char.** The gas goes to the air next to it, counted as the fuel that gives the same heat, and burns there by the same laws as the rest of the fire. 5% of it is smoke right away. Char keeps the heat out, so wood stops burning soon after the fire next to it is gone.
- **Its own flame heats it** (the owner, 2027-01-02, wanted to see flames and there were none). A flame along a wall is a few cm thick, and our cells don't see that. So 15% of the heat of the gas goes right back in to the surface, at most 25 kW/m2, and only if there's oxygen (`Lick`). Without that, wood went dark as soon as the bomb's fire was gone.
- **Overdrive:** a flash of one second doesn't set real thick wood on fire, and ours doesn't either at 100%. Above that, wood also gets hot sooner. The owner approved the flames at **800%**: a house held together by strong seams, 1.5 kg in front of it, cells of 20 cm. Flames lick up its front for seconds after the bomb is out. With 60 kg at 800% the whole scene burns up (212 kg of gas), so use a small bomb.
- **Soot:** wood gave off several times too much and hid its own flames. Now only what burning it as our fuel makes.
- **Against measured wood** (Tran and White, see [Sources](#sources)): it catches fire after about as long, and with 54 kW/m2 it gives 150 to 260 kW/m2 of fire at first and 80 to 150 after two minutes (the limits of `CharKeepsTheHeatOut`). Red oak gave about 200 and 110. Only heat up to 54 kW/m2 was measured there, and a fireball gives far more.
- **Against a nuclear flash it's too easy:** ours starts to char at about 3 cal/cm2, and Glasstone and Dolan say 10 to 15. Part of that is that wood reflects light from something that hot, and a fire of soot glows in infrared.
- **The books:** in a closed room the air loses exactly the heat that the walls take, and gets exactly the gas that they give (`NothingGetsLostBetweenWallsAndAir`). In `placed`, "Fuel that got lost" also counts unburned gas that leaves through the edges of the scene: 2.9% with `space` 1.5 and 0.4% with 2.2, for the same street (one seed, and cells of 15 and 30 cm).
- **Dust** comes from each crack, by its area, and goes up once the piece has air next to it. It's carried like the dust of the ground.
- **One wooden house** with 100 kg at 9 m, cells of 0.6 m, one seed: 416 pieces caught fire, the hottest was 756 C, about 5 kg of wood turned to gas, and 83 kg of dust came off. With 5 kg inside hardly anything chars, because that gives the walls only about 23 kJ/m2.
- **A small ladder** of that house, 0.6 s, one seed, with cells of 0.7, 0.5 and 0.4 m: gas as 1.8, 1.9 and 1.5 kg of fuel, 6.5, 9.6 and 6.1 kg of dust, and the hottest wall at 880, 1050 and 750 C. So it jumps, but in no direction.
- **Air in a cell that opens** is now without the fuel and soot of its neighbors. Before, a house with a bomb inside got up to 4% more fuel than there was.
- **Broken edges burn too** (the owner). Once what was next to an edge is half a thickness out of the way, the light and the wind get to it (`Bare`), and it has four layers of its own. One set for all edges of a piece, so they're all equally hot, and light comes in to them as the average of all directions along the wall. Bits that split off are open all around.
- **What you see** is in `Scorch.cs`: brown, then black, and it glows red while it's hot.
- **Assumptions:** how much dust a crack gives, the 5% smoke, how dark char is at which depth, and most of the numbers in `Hot` except those for wood.
- **Given up, or not in it yet:** burning makes nothing lighter or weaker, pieces don't shade or heat each other, and there's only one kind of fuel in the air. Boxes don't burn.

### The installer
`Setup\Make.ps1` makes `Setup\Out\Porkshop Setup.exe` (not in git) from what's built. `Setup.cs` is both the installer and the uninstaller, in C# 5, because the compiler for it is the one in Windows.
- It installs for one user, in `%LOCALAPPDATA%\Programs\Porkshop`, without administrator rights. It only ever deletes files that it put there itself.
- Installed, projects are in `Documents\Porkshop` instead of `Runs`. The app knows by looking for `NJFLab.slnx`.
- The simulator brings its own .NET, in `Simulator\dotnet` (`AppHostRelativeDotNet`).
- Only one Porkshop can be open (`OnlyOne.cs`), also if it's in two folders. So close the installed one before starting the one from `Viewer/Build`.
- A new installer gets a new number, in `Setup.cs` and `AppMaker.cs`.
- The publisher is Laceranima. It isn't signed, so Windows warns when somebody runs it.
- The letters in the window are made while building (`Letters` in `AppMaker.cs`). When Unity made them at the start, 3 of 16 starts had no text at all, and after that none of 24.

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
9. Fire: a closed room gets the pressure of what can burn in it, soot glows as much as it should, hot air rises as fast as it should, a drop burns as fast as a real one, and drops and air together lose nothing
10. A fireball against the size and time of real ones

## Steps
1. The project, the dials, the runner and the ladder, with test 1 as the first thing on it
2. Solids: tests 1 to 3, first as a slice (the scenes `beam`, `knock` and `pull`)
3. Air: tests 4 to 6, first as a slice (the scenes `tube`, `blast` and `bounce`)
4. **One concrete wall, fixed at the edges, and one bomb.** On the ladder. This is where the owner judges if it's going somewhere (the scenes `push`, for the exchange alone, and `wall`)
5. Fuel and fire, and drawing them as a volume in Unity (the scene `fireball`)
6. Loose chunks, dust and small debris
7. Imported models: closing them, filling them with tetrahedra, choosing materials
8. More materials: steel that bends and tears, wood, glass

Don't start a step before the one before it holds on the ladder.

### After the prototype
The owner's plans for when the steps above work and are dialed in, in this order:
- Check in the Claude skills that are crucial to the design
- The app with its UI, and an API in it. **Built**, see [The app](#the-app). From now on the work on the explosion goes on inside it (the owner, 2027-01-01): the app stays open while Claude changes things, and Claude calls the API to load a scene, turn dials and refresh the viewport. Still missing in it: ladders, the second pass, and comparing two looks next to each other
- **The next stage of the app: built** (the editor, see [The app](#the-app)). Bombs can go off later than others. Still missing of what the owner asked: boxes that can break or have a material
- **An installer: built**, see [The installer](#the-installer)
- **The camera as an object in the Scene tab: built**, with a free view next to it. Moving the camera during the film (a dolly) comes later
- **Light sources in the scene: built**. They only change the picture. At `reach` meters a light makes something white completely white (so its intensity is the square of that)
- **A toolbox for post-processing** (the owner, 2027-01-01, for later): effects on the finished picture, in a place of their own in the app. Dust needs some of it. The first one is built, see [Grit](#grit). Which other effects isn't decided yet. The rules under [Effects in the renderer](#effects-in-the-renderer) go for these too
- **An agent in the app: built**, see [The agent](#the-agent)
- **Materials that are guessed from a mesh: built**, without the agent, see [Models](#models). What the owner asked for (2027-01-01): a part of the agent looks at the names, textures, shapes and thickness of the parts of an imported model, and suggests a material for each. It shows its guesses before anything is simulated, so they can be corrected
- **Shards that are cut on the fly** (the owner, 2027-01-02): **built** for loose pieces, see [Buildings that break](#buildings-that-break). What's left of it: the first cracks still run between pieces that are as large as a cell, and those are laid out before the bomb goes off
- **Debris that moves the air: built** (the owner, 2027-01-02), see [Buildings that break](#buildings-that-break). The puff of dust under a whole house still doesn't show. Dust from the walls themselves is probably most of it, and that isn't built
- **A promo** (the owner, 2027-01-02), after the installer: a document and a short video of the app, called an alpha. By Laceranima or nobody, and with the credits if Belle is in it
- **The film to show off** (the owner, 2027-01-02): one house that explodes between two other buildings, once all of this looks right
- **Materials that burn: built** (the owner, 2027-01-02), see [Walls that burn](#walls-that-burn). What he asked for: each gets its own heat to catch fire, how fast it burns, its heat and its soot, so wood burns and smokes while brick only gets hot. Now only the fuel of the bomb burns. The owner wants this before any film to show off: dust and soot that come off things, and flames where they belong
- **How exact it is as one choice** (the owner, 2027-01-02): profiles like Sketch, Draft, Proof and Final that set cells, steps and fuel together, after some research on making this faster without losing quality. Cite what was read
- Your own picture or video behind the explosion (the owner, 2027-01-01, for later): load it in the app, render the explosion in front of it, and export it together as one mp4. So nothing has to be see-through. The hard part is matching the camera and the ground, so the light of the fire falls on what's in the picture
- **The perfect still** (the owner, 2027-01-02), a use case for that: somebody loads a background picture, the agent places the things in the scene and the camera so they fit its perspective, they pick a moment of the simulation, and that one frame gets rendered. Stills of any moment and an agent that moves things and the camera are there. Each of those is one clear step that has to be easy: the agent makes the first guess, and the user can correct it at every stage. Still missing: the background, and finding its horizon, lens and light
  - The tests for it, in this order (the owner): a house that explodes in front of a photo, and then the owner's own avatar as a casualty. That needs the avatar as an FBX file, and for now it's stiff, without textures, and breaks like a building. Then the profiler needs soft materials that each tear and burn in their own way: pork for the body (the owner: "classy, hairy pork that has clothes"), hair that singes fast, and cloth. The clothes stay on. The agent should see by itself that something is a character (names like Body, Hair and Head, the proportions, a skeleton) and suggest those materials, and the plain profiler should catch the clear cases without a key (the owner)
- **Correcting the profiler** (the owner, 2027-01-02), for the user and the agent alike. There is: a material for each part, in the Inspector and as `set_material`. Missing: a view that colors the model by material, clicking a part in the picture to change it, splitting a part that was lumped together, a switch between character and building that guesses everything again, and pictures of the model for the agent
- **Joints that can be set** (the owner, 2027-01-02): **built** for each model: `grip`, `seams` for all of it, and `links` between two parts of your choice (the owner: "a roof with hurricane straps is going to act different than a roof in california", but no setting for roofs: "a general tool for setting seams"). They're in % of normal, and the energy of a crack goes along. The agent has `set_seam`. How many % real straps are wasn't looked up. Missing: joining two separate models with a strength of your choice
- **Code cleanup** (the owner, 2027-01-02), a first round is done. His rules stay: classes with one clear job that can be used elsewhere too, no tangles of dependencies, and lists that declare things instead of one-off code. No long chains of if and else, and no strings as keys where a type can do it ("too much if-else will definitely bother me along with excessive string keys"). Strings stay in saved files and the API. Now a material is one line in `Stuff.cs`, a dial says its own limits in `Dials.cs`, and things go by `Kind`. Still large: `AppScreen.cs` (the whole window) and `Air.cs`
- **A color for gray faces: built** (the owner, 2027-01-02), see [Buildings that break](#buildings-that-break). Each part has one color, and textures themselves aren't drawn
- **Posing a character before the blast** (the owner's idea of using the rig, 2027-01-02): the skeleton is read, so it could stand in another pose than the T
- **Dropping files and folders on the window, and a safe folder for the agent: built** (the owner, 2027-01-02). `Dropped.cs` is the bit of Windows code, because a built Unity app doesn't hear of dropped files. `Incoming.cs` lists what can be used, and what somebody ticks is copied to `files` in the project. With more than 10 files there's a search and "Tick all models". The agent has `list_files` and `add_file`, that only take a name from that folder. `POST drop` does the same as dropping, for tests
- **Keep the window quick during a run:** the processor is nearly idle then (about 1 of 16 threads), but the card is 45 to 90% busy, and the window is drawn by the same card. So let the simulation leave short gaps
- **Hair that swings**: its bones are in the FBX too, but it needs cells finer than a strand
- **Real textures, and export to other 3D programs** (the owner asked, 2027-01-02, if others could work on the result). Saved are the shapes, where each shard is, and the heat, soot, dust and wind. Not saved are texture coordinates: `Model.cs` only uses those to find one color for each part. So first keep them in the `.njm`, and then cut them along with the shards. An export for Blender or the like would need a format of its own
- **Finer detail in the foreground** (the owner, 2027-01-02): smaller cells and pieces close to the camera, where you see them most, like on a character. Several `sizes` of air cells only work on the processor so far, and wall pieces are all one size
- **More detail should cost time and not memory** (the owner, 2027-01-02: "manage the memory situation by doing things more staggered"): work through things in turns, and only keep in memory what is needed right then. **Rendering first**, because the simulation is on disk by then: the folds block by block, and the picture tile by tile. After that the air, the wall pieces, the saved frames in the app and the folds alike. The air is the hard one, because each cell needs its neighbors at every step. The folds are a good start: `finer` 3 needs 27 small cells for each cell instead of 8, and that doesn't fit on the card with 7.6 million cells. The folds only matter at the edge of the fire and the smoke, so work them out in blocks, only there, and keep the rest in normal memory. They carry over from frame to frame, and have to match where blocks meet
- **Benchmarking** (somebody who's interested asked the owner, 2027-01-02; to talk about first). There are the times of the four levels, and the comparisons with measured blasts, fireballs and wood. Missing: other PCs, and other simulators next to it
- Compress the frames. They're binary already (`Frame.cs`), one file for each, so they can be shown while the rest is calculated. Most of it is still air
- Air at rest that can be set: its temperature and pressure, and so its density. They can change gradually, like with height, and there can be zones, like a cold cellar or a room under pressure. Two things to solve: air that gets thinner with height has to carry itself and stay at rest (test that first), and a zone with another pressure needs walls around it. `Gas.Still` is that air now, the same everywhere. Lift, the edges of the scene and covered cells count on it. The temperature and the glow in `Fire.cs` have their own fixed 288.15 K
  - In the full version the air settles by itself before the bomb goes off. Constant sources (heat, cold, pressure, wind, a fan) keep pumping at the edges and at surfaces, and go on during the explosion. What's set by hand is then only where it starts from
  - It's settled when the averages don't change anymore. Warm air keeps swirling, so it never stands completely still. Say in the output how far it got
  - Save the settled air, so many bombs can go off in the same one
  - It needs what isn't there yet: edges that hold a temperature, pressure or flow, heat that goes between air and walls, and small eddies everywhere instead of only near the fire
  - Settling takes minutes and not seconds. With a step that follows the speed of sound that's millions of steps, so it needs the first one of the [optimizations](#optimizations)
- Real time: the optimizations, each with its own switch and strength. See [Optimizations](#optimizations)
- **Locked and unlocked dials in real time** (the owner, 2027-01-01): each dial can be locked, and the ones that aren't get adjusted by themselves to keep the frame rate. Each needs a lowest and highest value, and changes slowly, so it doesn't show. Cell size can't simply change halfway, so that one is chosen when an explosion starts
- **A module for games** (the owner's idea, 2027-01-01), once it runs in real time. Unity first, because the viewer is already there. So keep the simulation free of the app, and let the game say what's blocked and get back the pressure, heat and wind
- Export videos. Both the app and `FilmMaker` make an mp4 with what's in Windows, so ffmpeg is only needed for other formats
- For fun: import parts of VRChat avatars as models in a scene, and put textures on objects

## Sources
What the numbers and methods in the code come from. New ones go in here too. 'Read' means the numbers were checked in the paper itself. 'Traced' means only that the paper exists as written here, and that its numbers come from others who cite it. 'Not checked' means from memory.

| For | Source | |
|---|---|---|
| Blast in the open (`BlastScene.cs`) | Jeon, Lee and Han (2016), [doi.org/10.9712/KASS.2016.16.4.117](https://doi.org/10.9712/KASS.2016.16.4.117), tables 1 and 5. Their curves stay within 1% of those of Kingery and Bulmash | Read |
| Size and time of fireballs (`FireballScene.cs`) | T. Roberts, A. Gosse and S. Hawksworth, *Thermal radiation from fireballs on failure of liquefied petroleum gas storage vessels*, IChemE Symposium Series 147, p. 251, [PDF](https://www.icheme.org/media/10224/xv-paper-09.pdf). Gives both formulas, and four fireballs of 279 to 1,708 kg of propane, measured from two sides | Read |
| The formulas in there | A. F. Roberts, *Thermal radiation hazards from releases of LPG from pressurised storage*, Fire Safety Journal 4(3), 197-212 (1981/82), [doi.org/10.1016/0379-7112(81)90018-7](https://doi.org/10.1016/0379-7112%2881%2990018-7), and the CCPS guidelines | Traced |
| Energy of small eddies (`Fire.cs`) | A. Yoshizawa and K. Horiuti, *A statistically-derived subgrid-scale kinetic energy model for the large-eddy simulation of turbulent flows*, J. Phys. Soc. Japan 54(8), 2834-2839 (1985), [doi.org/10.1143/JPSJ.54.2834](https://doi.org/10.1143/JPSJ.54.2834) | Traced |
| How fast eddies mix fuel and air (`Fire.cs`) | B. F. Magnussen and B. H. Hjertager, *On mathematical modeling of turbulent combustion with special emphasis on soot formation and combustion*, Symposium (International) on Combustion 16(1), 719-729 (1977), [doi.org/10.1016/S0082-0784(77)80366-4](https://doi.org/10.1016/S0082-0784%2877%2980366-4). Their 4 isn't confirmed: others use 0.35 to 4 | Traced |
| Small eddies that push back (`Backscatter.cs`) | C. E. Leith, *Stochastic backscatter in a subgrid-scale model: plane shear mixing layer*, Physics of Fluids A 2, 297-299 (1990), and P. J. Mason and D. J. Thomson, *Stochastic backscatter in large-eddy simulations of boundary layers*, J. Fluid Mechanics 242, 51-78 (1992). Only the idea: how strong our pushes are, and their shape, is our own | Traced |
| Drops that burn (`FuelBits.cs`) | D. B. Spalding, *The combustion of liquid fuels*, Symposium (International) on Combustion 4(1), 847-864 (1953) | Traced |
| Soot that burns (`Fire.cs`) | J. Nagle and R. F. Strickland-Constable, *Oxidation of carbon between 1000-2000 C*, Proc. Fifth Carbon Conference (1962). Three of the four numbers in the exponents were found in a NASA report that quotes them, and the rest is from memory | Traced |
| Drops in wind (`FuelBits.cs`) | W. E. Ranz and W. R. Marshall, *Evaporation from drops*, Chemical Engineering Progress 48, from p. 141 (1952) | Traced |
| What flows between cells of air (`Air.cs`) | E. F. Toro, M. Spruce and W. Speares, *Restoration of the contact surface in the HLL-Riemann solver*, Shock Waves 4, 25-34 (1994), [doi.org/10.1007/BF01414629](https://doi.org/10.1007/BF01414629) | Traced |
| Less smoothing in slow air (`Air.cs`) | B. Thornber, A. Mosedale, D. Drikakis, D. Youngs and R. Williams, *An improved reconstruction method for compressible flows with low Mach number features*, J. Computational Physics 227(10), 4873-4894 (2008). Later papers of Thornber ([arXiv:1911.01617](https://arxiv.org/abs/1911.01617), [arXiv:1803.10502](https://arxiv.org/abs/1803.10502)) say that it's used like this, with the same kind of method. The formula itself is from memory and not checked in the paper, but ours is tested: shocks stay the same, and the rising ball gets better at each size | Traced |
| The second pass (`Detail.cs`) | T. Kim, N. Thuerey, D. James and M. Gross, *Wavelet turbulence for fluid simulation*, ACM Transactions on Graphics 27(3), article 50 (2008), [doi.org/10.1145/1360612.1360649](https://doi.org/10.1145/1360612.1360649). Only the idea: swirls without pressure, that go along with a coarse simulation. Ours takes their strength from `Fire.cs`, and not from wavelets | Traced |
| Sand driven by wind (`Raise` in `Air.hlsl`) | B. R. White, *Soil transport by winds on Mars*, J. Geophysical Research 84(B9), 4643-4651 (1979). The formula is from memory and not checked | Not checked |
| Drag of falling grains (`Ground.cs`) | L. Schiller and A. Naumann (1933). The formula is from memory and not checked. A grain of 0.2 mm falls 0.7 to 1.7 m/s in the test | Not checked |
| At which pressure windows and walls give way (`Stuff` in `Pieces.cs`) | S. Glasstone and P. J. Dolan, *The Effects of Nuclear Weapons*, 3rd edition (1977), chapter V, table 5.145 and sections 5.52 to 5.84, read in [a copy on the web](https://bkardell.com/effects-of-nuclear-math/html/chapter5.html) | Read |
| How fine something breaks (`Shatter` in `Pieces.cs`) | D. E. Grady, *Local inertial effects in dynamic fragmentation*, J. Applied Physics 53, 322-325 (1982), [doi.org/10.1063/1.329934](https://doi.org/10.1063/1.329934). Only the idea, the energy of new cracks against the motion inside a bit. The formula was worked out here for a flat wall, and not compared with the one in the paper | Traced |
| Wood that burns (`Burning.cs`) | H. C. Tran and R. H. White, *Burning rate of solid wood measured in a heat release rate calorimeter*, Fire and Materials 16, 197-206 (1992), [research.fs.usda.gov/treesearch/5952](https://research.fs.usda.gov/treesearch/5952). Tables 2 to 4 and figure 6: how soon it catches fire, at which temperature, and how much heat it gives | Read |
| Thick wood chars but doesn't go on burning | Glasstone and Dolan (1977), chapter VII, sections 7.27 to 7.40, read in [a copy on the web](https://bkardell.com/effects-of-nuclear-math/html/chapter7.html). Only to compare with | Read |
| Explosions inside a building | G. B. Tomlin, D. M. Johnson, P. Cronin, H. N. Phylaktou and G. E. Andrews, *The effect of vent size and congestion in large-scale vented natural gas/air explosions*, J. Loss Prevention in the Process Industries 35, 169-181 (2015), [doi.org/10.1016/j.jlp.2015.04.014](https://doi.org/10.1016/j.jlp.2015.04.014). Only the summary was read: how large the windows are and how soon they give way decides if a building gets damaged. None of its numbers are used | Traced |
| Lists of who's close (`Near` in `Pieces.hlsl`) | L. Verlet, *Computer "experiments" on classical fluids. I. Thermodynamical properties of Lennard-Jones molecules*, Physical Review 159, 98-103 (1967), [doi.org/10.1103/PhysRev.159.98](https://doi.org/10.1103/PhysRev.159.98). Only the idea | Not checked |
| Numbers of 16 bits, that we don't use | B. Siklósi, P. K. Sharma, D. J. Lusher, I. Z. Reguly and N. D. Sandham, *Reduced and mixed precision turbulent flow simulations using explicit finite difference schemes* (2025), [arXiv:2505.20911](https://arxiv.org/abs/2505.20911): only 16 bits loses too much, and mixing them works. And B. Wilfong and others, *Simulating many-engine spacecraft: Exceeding 1 quadrillion degrees of freedom via information geometric regularization* (2025), [arXiv:2505.07392](https://arxiv.org/abs/2505.07392): a solver like ours isn't suited to it. The summaries and parts of the text were read | Traced |
| The shock tube (`TubeScene.cs`) | G. A. Sod, *A survey of several finite difference methods for systems of nonlinear hyperbolic conservation laws*, J. Computational Physics 27, 1-31 (1978) | Traced |

A fireball is measured from the side, as a circle with the same area. It used to be a flat cut through the fire, and that made it look 29% too narrow. Seen from the side, the one with cells of 17 cm is 12.5 m, and the formula says 12.5 m. It hasn't settled yet: 9.7 m with cells of 67 cm, about 12 m with 25 cm, 12.5 m with 17 cm. The formula comes from far larger fires, so a match isn't proof.

**Too few bits of fuel made fire burn out too soon.** Each bit gives its fuel to one cell. With 4,000 bits finer cells stayed empty in between, so the ladder refined the cells and not the fuel. Whole fireballs, 1.5 s, seed 1, how long they last (the formula says 0.97 s, and 12.5 m wide):

| Cells | 4,000 bits | 64,000 bits | 1 million bits | Width with 1 million |
|---|---|---|---|---|
| 50 cm | 1.21 s | | 1.24 s (128,000) | 10.4 m |
| 25 cm | 0.88 s | 1.07 s | 1.10 s | 11.6 m |
| 17 cm | 0.72 s | 0.91 s | 0.98 s | 12.3 m |
| 12.5 cm | | 0.80 s | 0.89 s | 12.6 m |

With 1 million bits and five seeds it's 1.08 to 1.13 s at 25 cm, and 0.93 to 1.02 s at 17 cm.

The ladder of a quarter, `ladder fireball --slice 1 --slowSound 0.3 --stepSafety 0.8`, gives 1.22, 1.12 and 0.88 s with 50, 25 and 12.5 cm, and one size finer (6.25 cm, 8 million bits, seed 1) 0.74 s and 11.9 m. A quarter burns out sooner than a whole one. Everything on that ladder settles, except how long it lasts: each finer size still makes it shorter. So step 5 isn't proven yet. The next suspect is how fast the small eddies mix fuel and air: that goes with their speed divided by the size of a cell, and the 4 of Magnussen isn't confirmed (others use 0.35 to 4). The formula comes from far larger fires, so it may not hold for 10 kg, and the 4 may not be tuned to hit it. The blast ladder is good everywhere.

One ton of fuel (`--fuel 1000 --fingers 0.3 --duration 5`, same seed), to see how coarse the bones can be. The formula says 58 m and 4.5 s:

| Cells | Time | Width | Lasts | Burned | Look |
|---|---|---|---|---|---|
| 1.16 m | 125 s | 52 m | 4.4 s | 86% | A round ball of lumps. The owner: "the bones of a huge explosion" |
| 1.55 m | 44 s | 54 m | 4.4 s | 89% | The same bones, softer |
| 2.32 m | 14 s | 47 m | 4.5 s | 80% | One smooth blob, the lumps are gone |

### Light in a film with walls
One light goes straight through walls. So with solids in the frames there are eight, each in the middle of a bright part of the fire, with real shadows, and the haze only lights up around what can be seen from outside (`FilmPlayer.cs`). `-sees` of `FilmMaker` is how far you can see through the haze. At the standard 1,500 m one ton whites out its own jets, and 8,000 m shows them. Fires in the open still have the one light, that the owner approved. The ground next to a ton in `room` looks dark because it's soil, that gives back 15% of the light. The light itself was worked out again by hand and is right. `-ground 0.4` is pale dry ground, for wide shots.

### The flash
The owner missed a flash in the first moments. The light for it was there already: after 30 to 70 ms the brightest parts of one ton are over 1,000 times brighter than white. It only ended up as plain white, with nothing that spills over.
- **Glare** (`glare` in `Look`, `-glare` of `FilmMaker`) is how much bright light scatters in the lens, by the same rule in each frame. 4 floods the picture for a moment from close by, and clears again by itself. From 175 m, up to 0.2 hardly shows. 0 (the standard) is the small glow of before, so the look that the owner approved stays the same. How strong it is in a real lens wasn't looked up, so the number is for the look.
- Smaller cells make the start brighter: with 0.45 m instead of 0.75 m the ball is nearly all white after 50 ms. At the edge, cells average flame with cold air, and that makes a dark skin. At the very start the ball is black for about 15 ms.
- **Tried and taken out again:** soot in the gas of the charge (20%, like TNT), also with the cold air pushed out of that ball. It starts at 2,800 K, but it's one bright moment at 0 s, and after 1 ms it's a black ball in front of the fire. 10 kg, one seed.
- `lens` in `View` is how many degrees the camera sees from top to bottom (`-lens`). 40 is the standard. One ton from the edge of the dust: `-distance 48 -from 12 -aim 28 -lens 85 -white 1400 -glare 4`. From lower than about 10 m, dust hides the fire.

### Grit
Small variations with contrast in dust, smoke, fire and fog (the owner, 2027-01-01), each with a strength, a size and patches (`gritDust` and so on in `Look`, `-gritDust 1 -gritDustSize 0.8 -gritDustPatches 0.5` of `FilmMaker`). It's made up, only changes the picture, and is off at 0. `Grit.hlsl` draws it, and it needs frames with the wind in them.
- It belongs to the air and not to the screen. `Trace` in `Shell.compute` keeps for each place where the air there came from, and that says which grain it is. So the wind carries and turns the grains.
- **Grit that keeps turning in to other grit looks alive** (the owner), and a still doesn't show that. With one pair of trails of 0.35 s calm dust pulsed, and with a slow and a quick pair the stem still did, because everything swapped on the same clock.
- Now twelve trails of 4.5 s start one after the other. Each place leans to the ones that are stretched least there, and some patches like one trail more than another, so old grit fades where it's torn and never everywhere at once. Grains that are pulled out far look like dog hair (the owner).
- **How strong the grit is follows from how fast the wind tears there, over all trails** (`tears` in `PlaceOf`), and never from the newest trail alone. That made dust jump from hazy to crisp each time one started (the owner): in the dust skirt it swelled and dropped by almost half, every 0.75 s. The gritty patches have trails of their own weight too, so they outlive the grains. It's one rule for everything: grit knows nothing about skirts or stems (the owner).
- Measure it on frames in a row: follow each block of 24 pixels to where it fits best 3 frames later, and see what's gone, and how much the texture wobbles. Frames 70 to 82 of the dust ring:

  | Grit | Gone in the ring | Gone in the stem | Wobble in the stem |
  |---|---|---|---|
  | None | 14% | 25% | 0.016 |
  | One pair, 0.35 s | 45% | 56% | 0.067 |
  | A slow and a quick pair | 30% | 49% | 0.071 |
  | Eight of 6 s | 23% | 45% | 0.022 |
  | Twelve of 4.5 s, steady strength | 22% | 47% | 0.028 |

  13 frames in a row are too short to see something that takes a second. So also compare the strength of the grit over 2 s or more, every third frame, with a run without grit.
- What's smaller than a pixel or a step through the smoke fades too, or it would flicker.
- Clumps have a limit. Without it they looked like cut-out flakes, and smoke got bright worms from the light on them.
- The dust ring has dust 1.1, smoke 0.5 and fire 0.8. The film took 158 s to draw.
- The edges of things are smoothed now (SMAA). The horizon had steps.
### Light in the smoke
`Smoke.compute` works out how much light gets to each place in the smoke: from the fire, the sky and the ground, in 48 directions, with smoke and walls in the way. So folds are dark and smoke next to fire lights up. Soot gives back a part of it (`-gives` of `FilmMaker`, 0.2 is an assumption). That light is only followed once, and doesn't go on from soot to soot.

Late smoke still looks black against the standard sky, and that's because the sky is so dark: brightened, the folds are there. `-sky 8` makes the sky and its light 8 times as bright, and then they show. Open fires keep 1, that the owner approved.

### The breading
`Shell.cs` and `Shell.compute` give the edge of the fire and the smoke fine folds, on the card, while the film is made. It's a fine wind of its own, in cells 2 times smaller, and it only changes the picture. It needs frames with the wind in them.

**Its swirls come from the forces in the simulation** (the owner: a swirl that was made before and gets tacked on is NOT ok, a random nudge to start one is). The first version laid a ready-made pattern of swirls over the fire. Don't go back to that: it goes wrong in strange conditions. Now:
- **What drives it:** shear in the wind, the pull of the earth and how hard the air speeds up (hot air gives way more easily than cold), the energy of the small eddies, and walls. The air can't pile up, so that's what turns motion in to swirls.
- **Nudges** are plain random numbers, too weak to see. Where nothing feeds them they fade.
- **Small swirls have to survive.** The first version with forces hardly showed (the owner: "that looks like pure pork"): the outline was the same as without. Three causes. Each step blurred the small swirls away, so now they're read sharply (`Sharp`). Nudges came in one size, now in several. And at the outside of the smoke the small eddies are weak, so now the ones just inside it count, as far as a swirl reaches.
- **It can't run away.** How much energy a swirl gets in one step is solved exactly, and nothing moves further than `loose` allows. Without that, `-crisp 8` gave a black picture or holes in the fire.
- **Always compare with `-breading 0`** in the same shot before calling it better.
- **One way:** it feels the simulation and never pushes back. A swirl lives for a few turns, and less away from the edge.
- **Nothing gets added.** It keeps for each place how far away the fire there comes from, and not heat or soot, which would blur. A cubic meter of fire has to stay one, or the breading makes light from nothing: without that rule there was 10% more soot and 36% more glow after 1.5 s. With `-crisp 4 -crumbs 12 -uneven 1`, the ton in `room` has 6% less to 4% more soot, 5% less to 6% more heat, and 2 to 16% less glow. One ton in the open (`damp-ton-fine`) has 5 to 10% more soot, 2% less to 5% more heat, and 6% less to 6% more glow. So **that soot isn't solved**: it was within 3% before the small swirls survived. Measure this again after each change.

The dials:
- `-breading` is the level (the owner): which part of the edge gets it. The places where the small eddies are strongest come first. 0 is off, 0.15 is only the most violent places, and 1 is every edge. Places are ranked for each frame by itself, with the same rule for every scene. In the ton in `room` 0.15 already has nearly all of the fire, so the difference is in the smoke. It doesn't make it faster.
- `-crisp 4` is how hard the explosion drives it. 1 is as hard as in the simulation, and 8 breaks large lumps up in small folds. `-loose 2` is how far the surface can be pushed before it goes back. `-crumbs 8` is how wide the widest folds are, in cells, and wider ones drag more dark soot in to the fire. `-finer 2` is how fine its cells are.
- `-uneven` gives the swirls more energy in some places and less in others, for a mottled look (the owner). The patches go along with the wind and slowly turn in to other ones, so they don't flicker. 0 (the standard) is even. The owner liked `-crisp 4 -loose 2`, and 1 with `-crumbs 12` is the mottled version of that. Above 1.5 bright patches go smooth. Scaling it so the average energy stays the same made nearly everything smoother, so now the typical place stays the same.
- `-from` is the height of the camera.

The twitching that the owner saw came from the old pattern: after a jump it started with other swirls, so pictures of two different runs got mixed. Now it gives exactly the same picture each time. All 121 frames of the wide ton take 31 to 35 s to draw in the app (15 s before the small swirls survived), and 8 s without breading. It was 52 s, and most of that was light worked out on one core and making large textures again for each frame.
### Bits
Flecks that move along inside the fire (the owner: "moving crisp streaks and bits to indicate the swirling", and cooler ones too, for contrast). **It has to stay subtle** (the owner), and they only show inside the fire. What flies out of it comes with the dust and debris of step 6. They're a part of the shell (`Carry` in `Shell.compute`, `Bits.shader`), need frames with the wind in them, and only change the picture.
- Each belongs to one spot in the fire. The wind of the simulation carries that spot, and the bit is where the breading has moved it to. So it goes exactly where the flames around it go. The first version let the wind of the breading push bits without the limit that the fire has: they shot out everywhere, and it looked like a sparkler (the owner).
- Half are 6% hotter than the fire around them, and half are 35% cooler. With 12% the hot ones looked like sparks shooting around (the owner), because the fire moves so fast. They fade in and out, and are gone where it's colder than 600 K or there's no soot.
- A streak is as long as the way a bit goes while the shutter is open. So fast ones are fainter, like in a photo. Without that it looks like confetti. Smoke in front hides them.
- `-bits` is how many there are per m3 of the edge (0 is the standard), `-fleck` how wide the smallest are in cm (4), and `-shutter` is in ms (10). One ton in `room` uses 60, 4 and 10. At 33 ms the streaks look like hairs. Small fires need smaller ones, and that isn't tried yet.
- **Assumptions:** how many, how large (up to 5 times the smallest), how much hotter and cooler, and that they live 0.6 to 2 s. There are at most 524,288.
- A bit has to stop as soon as it's in the ground. Seen from below there's no smoke in front of it, so those shone through the fire as a neat row of dashes.
### Smooth balloons out of the windows
One ton in `room` came out as smooth balloons, also with cells of 40 cm and no passes. Three causes:
- **Nothing disturbed the flow.** The jets leave the windows perfectly smooth, so turbulence has nothing to grow from. `backscatter` lets the small eddies push back, and the balloons break up. A push never takes more energy than the eddies have: when it could, a run with 40 cm and strength 4 crashed. One seed so far.
- **The film was far too bright.** The core is hundreds of times brighter than what 1350 K fills the picture with, so all folds were washed out to white. `-white 1700` of `FilmMaker` is a shorter exposure, and shows a solid fire with folds. `-exposure` only makes the finished picture darker, so white turns gray. Open fires keep the 1350 K that the owner approved.
- **Size of the cells** matters too, but smaller ones alone didn't fix it.

With 3 `sizes` and 0.8 m the building takes 66,000 cells instead of 151,000 with 2, and 2 give exactly the numbers of before. All sizes still take the same time step, that of the smallest. Giving each its own hardly helps: in one ton with 0.4 m and 4 `sizes`, 94% of the cells are the smallest, and the larger ones take about 10% of the time.

**The whole ton as one simulation**, 1.6 s: `run room --fuel 1000 --fingers 0.3 --airCell 0.4 --sizes 4 --backscatter 4 --fuelBits 64000 --framesPerSecond 60 --duration 1.6` took 45 minutes, with at most 1.3 million cells. Filmed with `-white 1500 -aim 15 -distance 78 -sees 16000`. Small round billows grow from the surface, and the outline of the smoke is lumpy all around. At the same exposure the version with passes has finer grit and larger, looser shapes. Still wrong: it's soft up close, dark seams run between the billows like the cells of a net, and late smoke is flat black. One seed. The owner still has to judge it.

A quarter `fireball` with 25 cm, `backscatter` 1, 0.5 s, one seed:

| `sizes` | Cells | Time | Width | Burned |
|---|---|---|---|---|
| 1 | 153,600 | 45.8 s | 11.4 m | 91.8% |
| 2 | 50,584 | 25.4 s | 10.9 m | 93.2% |
| 3 | 40,404 | 24.4 s | 11.8 m | 94.2% |
| 4 | 40,307 | 25.1 s | 11.5 m | 92.5% |

So more than 2 hardly helps in a small scene where the fire fills most of it. How many folds are kept wasn't measured here.
### The second pass
`detail <folder of a run>` adds small billows to the saved frames (`Detail.cs`). It carries the heat and soot along in cells 4 times smaller, with the wind of the first pass and added swirls that only turn. Their speed is that of the small eddies, times `--strength`. What's wider than `--billows` is pulled back to the first pass, and it never gets hotter or blacker than that is around there. Burning isn't worked out again. Where the first pass had large cells the added swirls start twice as wide, and where it had small ones only the narrow ones are added. It doesn't go through walls. Needs runs from 2027-01-01 or later, because older ones didn't save the wind.

One ton with cells of 1.55 m, 3 s of fire, seed 1: 27 s for the bones and 16 s for the second pass, so 9 and 5 times slower than real time, on the processor. The fire breaks up in small flames that move along and don't flicker. Strength 1 is what the physics says, and 2.5 with `--follows 1` is rougher. What's still wrong: the flash and the late fire are brighter than without it.

The outline of the smoke was smooth because the pull back to the first pass was too strict: it undid bumps and dents from about 3 m, and filled dents as soon as they were made. Now it only holds what's larger than a billow. The underside gets ragged and the sides lumpier, and the top stays round. The owner: some really large explosions look like that too, so don't force it.

`--strength` is a slider for the look (the owner), and belongs in the UI. Tried at 2.5, 5 and 10 with `--follows 3`: the large shape holds at each. At 5 the folds get smaller, and at 10 the smoke breaks in to the fire and its outline gets ragged all around, also at the top. Above 1 it's more than the physics says. The owner chose 10, so that's the standard, with `--follows 3`.

`--finer 8` adds a third size of swirls, in cells of 19 cm, and that gives the grit: small curls on the larger flames. With `--strength 2.5 --follows 3` it takes 137 s and 10.5 GB for 3 s of fire, because all cells are small. A third pass of its own should only work along the edge that shows. That isn't built.

**Opaque fire.** A ton that came out of the building looked like jelly. Two causes, and the fixes are the same in every frame:
- The lit haze was added on top of everything, as if smoke couldn't block it. Now it's drawn behind the fire, and `Fire.shader` adds only what's in front of and in the smoke (`Haze.hlsl`).
- Cells at the edge average flame and cold air, so the fire gets a skin of soot of about 600 K that hides 2000 K behind it. It's about 3 cells thick with cells of 0.6, 0.8 and 1.2 m, so it comes from the cells and not from the fire. `--unmixed 2` takes flame and air apart again where the heat changes within a few cells. Heat and soot stay the same together. It's off at 0, the standard.

Don't solve something like this with a rule for the first moments (the owner): rules go by what the flow does there, and never by the clock.

**The pass in between** (the owner's idea). `--between 7` first adds swirls of 7 m, in the cells of the first pass, and the small detail comes on top of that. It breaks up smooth balls that are left from the first pass, also in their outline. 5 m keeps more of the large shape, and 10 m less. The first pass already made swirls that wide, so these are extra, for the look. It's off at 0, the standard. In the first 0.02 to 0.08 s it makes the flash brighter. One ton in `room`, 1.6 s at 120 frames per second with `--finer 3`: 300 s for the first pass and 236 s for these two. Still wrong: in the first 0.05 s the fire outside is a flat tan cloud that you can partly see through.

`-exposure` of `FilmMaker` makes a film darker or lighter: -1 is half as bright. Very bright fire is fine, because that can be set afterwards.
### Sharper pictures
A picture higher than 1,200 pixels is drawn in passes (`Stage.Draw`, `Weave.shader`; the owner: "think in passes"): four drawings in Full HD that are half a pixel apart, woven together to a real 4K picture. That takes no extra memory, and the card never works on one drawing for so long that Windows stops it. Most of the time goes to the light and the folds, and those are worked out once for each frame. Two frames of a small scene took 26 s instead of 25.
- Steps through the smoke are four times as small right at the camera as on average, and larger far away (`First` in `Fire.shader`), with the same number of them. So grit has two finer sizes that only show up close.
- Shadow maps are twice as large.
- **Not sharper:** the shards and the cells of the simulation.
### A photo behind it
`Photo.cs` and `Photo.shader` (the owner's "perfect still"). **Add > Photo behind the explosion**, or `POST photo` with `file`. It's copied to `pictures` in the project.
- The photo fills the picture as the camera of the film sees it. From anywhere else only its light is left.
- The tone curve of the camera goes over everything, so it's first taken out of the photo (`Undo`).
- The ground shows the photo too, and gets lighter and darker by as much as the light there changes. So fire lights up the street in the photo, and things throw shadows on it.
- The light of the sky and the horizon comes from the photo. `sunTurn` and `sunHigh` put the sun where it is in the photo.
- The lens comes from the file if the camera wrote it down. The horizon starts in the middle, and the user or the agent moves it ("Horizon (%)") until the grid lies on the ground.
- **Not in it yet:** things in the photo that stand in front of the explosion, photos that aren't level, finding the horizon, and HEIC files of iPhones.

## Effects in the renderer
For later, once the strict simulation is as good as we can practically get it. Then the renderer may get rules of its own, that add what the simulation can't give. Nothing of this is built.
- The owner's split: the 'bones' are simulated, and do everything that touches the world: pressure, heat, wind, breaking things. The 'fluff' on top may be made up. Consider it when the large shape of a film is right and only the small detail is missing. Until then it stays pure, and the owner decides when that is.
- An effect stays out of the way of what the simulation makes. Where the simulated feature looks better, the effect gives way.
- It's off by default, and only comes on where the conditions say it's safe. In conditions that nobody planned for it stays off, so it never distracts.
- Each one is a dial of its own, that can be off and has a strength. Show films with and without it next to each other, also of an unusual scene, and let the owner judge.
- It only changes the picture, and never the simulation or its numbers.

## Optimizations
An optimization gets a similar look in a simpler way, and gives up realism for it. That it's faster follows from that. They're for later, when it has to run in real time. Until then they aren't built, except one that makes finer fire possible now, like `slowSound`. But each one that turns up during the work goes on this list, with what was measured.

Rules:
- Each one is a dial of its own, that can be off. Where it makes sense it has a strength, and 0 is the full simulation.
- The look decides. Put films of the same scene next to each other, with it off and at a few strengths, and let the owner judge. Numbers may change, as long as it still looks right.
- The full simulation stays the reference for the look. Write down what realism was given up and how much time it saved. Energy from nowhere is still a bug, because that shows.
- So also look for what makes the look, and not only for what takes long.
- One that changes nothing in the results doesn't need a dial. Just put it in.
- Don't write new code so that it closes one of these off.

| Optimization | Strength | What's known |
|---|---|---|
| **Slower sound**, or finding the pressure for the whole air at once, when the shock wave is gone | How fast something has to be to count as a shock | **Built**, as `slowSound`. A quarter fireball with cells of 0.33 m and 0.3: 3.4 times fewer steps, no energy lost, the same width and brightness, 2% more burned. The look is the same, with small differences in the late curls. Given up: sound in the late fire, and it doesn't work with walls yet. Most steps are now in the first 0.1 s. The step follows from the speed of sound, while the fire moves much slower. A quarter fireball with cells of 0.25 m takes 30,000 steps for 1.5 s. Measured with 0.33 m: after 0.1 s the wind is at most 17 m/s and sound in the fire goes 800 to 1000 m/s, and the pressure is less than 2% off (0.1% after 0.3 s). The mod did it: a fixed step of 1/30 s, and a separate shock wave |
| **Only work out the air that's busy** | How fast or hot air has to be | The mod's most important one in the first second (`BUSY`). Too high and the wind stops close to the fire. Keep calm air that still has pressure, and let the part shrink by one cell each step, or there are gusts out of nothing. Here only rows that are completely at rest are skipped, which changes nothing |
| **Edges that do something** (the owner, for later) | – | The edges of the scene let energy out, or feed it in, as the dials of the simulation say. Letting it out is in there already (`Edge.Still`). Feeding in belongs with the constant sources under [After the prototype](#after-the-prototype). With the busy air above it, a wide scene could cost far less, because most of it is still air |
| **Coarser cells away from the action** | Largest cell | Needed for the full simulation too, see the principles. How coarse is the dial. Measured on a fireball of 20 x 24 x 20 m: what glows is in 9 to 14% of the blocks of 1 m, and 10 to 22% of those of 2 m. One box around it is 11 to 46%, 30% on average. **Built** with any number of sizes, as `sizes`. A matrix of strategies on a quarter fireball with cells of 0.25 m, at 0.5 s, against fine cells everywhere (edge is how much edge the fire has, so how many folds) is below. In the mod, larger cells missed doors and thin walls |
| **Larger cells for larger bombs** | Cells across the fire | The mod did it, so a large explosion took about as long as a small one |
| **Less exact pressure** | Rounds of the solver | The mod's `ROUNDS`. Only when the pressure is found for the whole air at once |
| **Fewer bits of fuel** | `fuelBits` | It's a dial already. At 0.33 m, 4,000 and 16,000 burned the same amount within 0.3% |
| **Light less often** | How much a cell may cool in between | In there already, fixed at 2% of the heat or 1 ms. It needs a dial |
| **Eddies only near the fire** | How far from it | In there already, fixed at one cell. It needs a dial |
| **Exchange between air and solids less often** | `couplingEvery` | It's a dial already |
| **Chunks that fly freely become stiff** | How little they still bend | Comes with step 6 |
| **Cool faster at the end** | After how long | The mod's `LATE_COOLING`. That's for fire that stays trapped |
| **Fewer steps through the fire when drawing** | `_Steps` in `Fire.shader` | 160 showed a hatch pattern and 500 doesn't |
| **Pushes that stand for swirls too small to calculate** | How much of the energy of the small eddies goes back in to the flow | Only an idea to play with, if the pure simulation disappoints and real optimizations don't get us there. Those come first. Nothing is drawn: the air gets small swirling pushes, and the simulation turns them in to folds by itself. Only pushes that a far more exact simulation would make by itself. The size follows from the energy of the small eddies that `Fire.cs` already keeps (`now[7]`), and comes out of it, so no energy appears. They have to swirl and not press, go along with the air, and follow from `seed`. Test: coarse cells with pushes against fine cells without, with the matrix for `coarser` (edge of the fire) and films next to each other. Not tried |
| **Probes and seeds** | How many probes, and how strong the seeds are | Also only an idea, for the same case. It's how the pushes above could know what to do. Not tried. A **probe** asks: a small patch with finer cells, or a tiny push, that travels with the air, to see if anything grows there and how fast, at which size. It may not change the look. A **seed** makes: a push with a useful shape (rolls where air slides past air, fingers where heavy air is above light air, rings where a puff shoots out), at a place where a probe says that shape would grow. Shape, size and strength come from the flow there, and never from what we'd like to see. A seed that the flow doesn't feed has to fade by itself. First test: some random fine blocks against the rules in `Blocks.cs`, with as many cells. If random wins, the rules miss something |
| **Small folds that are drawn and not calculated**, on a coarser fire | How much detail is added | Only for real time, never in the full simulation. Not tried. They have to go along with the air, or they shimmer. The mod did it with patches of a different shade, that the air rolls up into folds |
| **On the graphics card** | – | **Built**, as `graphics`. It gives up nothing that shows: it counts with 7 digits instead of 16, and a small fire next to a wall is less than 0.1% off after 0.15 s. Times are below |

The matrix for two `sizes`:

| Strategy | Cells | Time | Edge |
|---|---|---|---|
| Fine everywhere | 154,000 | 23.9 s | 100% |
| Large everywhere | 19,000 | 1.6 s | 56% |
| Blocks of 4, loose rules | 87,000 | 21.0 s | 97% |
| **Blocks of 2, strict rules** (the standard) | 47,000 | 13.4 s | 97% |
| Blocks of 2, stricter | 37,000 | 10.9 s | 95% |
| Blocks of 2, only shear | 35,000 | 10.7 s | 83% |

**The film to compare with** is the ton with 30 cm cells (the owner: "an excellent looking pork chop"): `run room --fuel 1000 --fingers 0.3 --airCell 0.3 --backscatter 4 --fuelBits 64000 --framesPerSecond 60 --duration 1.6`, filmed with `-white 1500 -aim 15 -distance 78 -turn 0 -sees 16000 -sky 8`. It has 16 million cells and took 425 s on the card, next to some tests. It has more and smaller folds than the one with 40 cm. One seed.

**The wide film**, from flash to black cloud: `run room --fuel 1000 --fingers 0.3 --airCell 0.4 --backscatter 4 --fuelBits 2000000 --space 1.75 --framesPerSecond 30 --duration 4`, filmed with `-breading 1 -crumbs 6 -aim 21 -distance 122 -turn 0.6 -from 6 -ground 0.4 -white 1500 -sees 16000 -sky 8`. It has 29 million cells, and took 651 s on the card and 84 s to film. Flames come out to 54 m, 64% burned, and the fire is out after about 2.5 s. One seed. With 30 cm cells and 1.6 s, 4 million bits burn as much as 64,000 (49%), and the fire has fewer random folds without breading.

**What limits the processor is memory, and not the sums.** `Lanes.cs` works out eight cells at once, with the same results (`LanesTests`). One ton in `room` with 0.4 m, 4 `sizes` and 0.1 s took 84 s before and 41 s after, with the same steps, cells and numbers. With all cores busy the flow is hardly faster than with one, because it waits for memory. Small beams that fetch each cell only once were slower in the real scene. Fewer steps don't help much here either: the wind is still 140 m/s after 0.4 s and 50 m/s after 1.5 s, so `slowSound` can't slow down much. What's left is the graphics card, with far faster memory.

**On the graphics card**, one ton in `room` for 0.1 s, `backscatter` 4, one seed (RTX 5070 Ti, against all 8 cores of a 9800X3D):

| Cells | Processor | Graphics card |
|---|---|---|
| 0.8 m everywhere, 878,000 cells | 24.9 s | 4.0 s, and the numbers are at most 0.02% off |
| 0.4 m everywhere, 6.8 million cells | not tried | 26.6 s |

The whole ton for 1.6 s, like the film under "Smooth balloons out of the windows" but with `--sizes 1 --graphics 1`, takes **146 s instead of 45 minutes** (that was before `Lanes.cs`). With 0.4 m everywhere it burns 55% instead of 52%, and has a few more small folds. Filmed with the same camera it has the same look. One seed. On the card the cells are so cheap that one size is enough here, so `sizes` only comes back when the scenes get too large for its memory (16 GB). The second pass (`Detail.cs`) still runs on the processor.

In the mod these weren't worth it: skipping cells at rest within a row, remembering how far walls are, and not drawing what's deep inside the fire. That was in Lua, so it can be different here.
**Where the time goes** in a house that breaks (0.6 m, 352,000 cells, 1,720 pieces that become 9,500 bits). Measured by waiting for the card after each program:
- Bumping was more than half of it: 4.1 of 7.5 s, and all of the air took less. Piles of small bits are crowded, and each bit looked through all of them at each step. Now each piece keeps a list of who can get to it in the next few steps (`Near` in `Pieces.hlsl`, the idea is Verlet's). It gives the same files, byte for byte, as looking through everything.
- Preparing the programs of the card took 2 s at each start. Now they're kept in the temp folder of Windows (`Compile` in `Graphics.cs`).
- Together 10.2 s became 5.2 s.
- **Letting calm air sleep: built, and it saves nothing here** (the owner, 2027-01-02: "kill air that is sufficiently calm gracefully until it's perturbed again"). The dial `calm`, off at 0. A group of 8 x 8 x 4 cells sleeps when its wind and pressure are both below those of a sound that strong, and wakes up along with its neighbors. Nothing visible changes up to 0.1 m/s. But the shock goes through all of the scene, and the wind stays: of the street with 15 cm cells, 83% still had to be worked out in the first 0.4 s, at 0.1 and at 1 m/s alike, and it took as long as without. It may still help with bombs that go off late, or scenes that are far wider.
- **Not tried, on purpose:** storing numbers in 16 bits instead of 32. Papers get far with that, but one of them says that it works because of their kind of solver, and that ours (approximate Riemann) isn't suited to it. Walls already need more than 32 bits.

## Smoke and dust
It's for the look, so what makes soot and dust can be an assumption. Write each one down here, and give it a dial.
- Where fuel burns with no air to spare, a part of it turns to soot (`soot`, 8% is a guess). With more air it makes less, and a drop that burns alone in the open hardly makes any. With a fixed part everywhere, stray drops hid the fire in a black ball.
- Soot that's hot and gets air burns up in reality. It's in there as `sootBurns`, but off: with cells of 0.25 m it took away the black smoke and the contrast, left a white blob, and cut the light from 18% of the heat to 9%, also with twice as much soot formed (12%). All soot and air in a cell count as mixed, so it probably burns too easily here. Soot always keeps the heat and the oxygen that it would need, so those add up either way.
- Soot goes along with the air, and never falls or sticks to something.
- The owner saw that the soot looks like a closed membrane over the fire, where fire should peek through now and then. Sharper turbulence (see the air, above) already breaks it open. Burning it away looked worse. What's left to try is soot that sticks together. Clumps stay around a thousandth of a millimeter in two seconds, so they'd still float along, but large flakes could look good as debris that falls.
- Fog from damp air is in there, see [Condensation](#condensation). Haze in the air that the flash lights up is only a simple one in the renderer, and doesn't follow `humidity` yet.
- Dust from the ground is in there, see [Dust](#dust). Dust from walls isn't yet.

### Dust
Wind picks it up from the ground, and the air carries it (`Ground.cs`, `Carried.cs`, `Waft` and `Raise` in `Air.hlsl`). Nothing says where dust should be.
- `Carried` is for anything that the air only takes along: four slots, each with its own falling speed and weight. Dust uses two: fine grains (0.02 mm) that hang in the air, and coarse ones (0.2 mm) that soon fall back.
- All for each m2 of ground, so the size of the cells doesn't change how much there is. It runs out, and what falls back can go up again. `DustTests` checks that none gets lost and that the energy adds up.
- The wind right at the ground follows from the cell above it. It rubs, loses speed, and that energy goes to the small eddies, which throw the dust up. Dust also makes the air heavier, and takes speed from it.
- **Assumptions:** how much lies loose (0.3 and 1 kg/m2), and how much goes up for the sand that's driven along (`Gives`, 0.1). With 0.01 there were 30 kg under one ton and nothing to see.
- One ton at `--height 0.35 --dust 400` sucks up a stem, with 435 kg above 5 m after 3.9 s. At 0.8 the fire rises without one. Cells of 1 m, one seed.
- **Not in it yet:** a color for each material (everything has the one `Grain` in `Smoke.hlsl`, and under this blue sky it looks gray), materials as files, several `sizes`, dust that takes heat from the fire, and dust from walls. The ground is the only thing that gives dust, and covered cells that stand on it don't.
- Dust and fog go on past the edges of the scene, and we don't know how. So `FrameFile.cs` lets both get thinner on the way there, in the outer quarter of the way from the middle. Only in the picture, and only where things can leave. For that, each frame ends with where the scene ends, and older ones don't have it.
- The stem was nearly black because light only counted once, while each grain gives most of it back (`Grain` in `Smoke.hlsl`, an assumption). Dry soil only looks darker because light goes from grain to grain and loses a bit each time. Now `Bounce` in `Smoke.compute` follows it six times, in cells 4 times as wide. Don't use the color of soil for a single grain.

### Loose chunks
The first part of step 6. After `duration` the broken wall goes over to `Chunks.cs`: each chunk is stiff from then on, keeps its speed and spin, and falls, tumbles, bumps in to others, rubs and comes to rest. What was still held stays. The steps are hundreds of times longer than for bending, so 2.5 s of flight is short work next to the 0.03 s of breaking.
- At 0.03 s the cracks of `wall` have 93% of the energy they have at 0.06 s, and 65% of the wall is loose instead of 68%. So that's a good moment to take over.
- For bumping, a tetrahedron is the largest ball that fits in it. So two chunks can go in to each other a few cm at their corners. The ground feels the real corners.
- A push can only take energy. `ChunkTests` checks the books, and a run of `wall` says how much is missing.
- **Assumptions:** bouncing (0.2), rubbing (0.6) and the drag of the air (1).
- **Not in it yet:** wind that goes on pushing the chunks (from 0.03 to 0.06 s their energy still doubled), chunks that break further when they land, chunks that push the air, dust, and small debris. Chunks are still single tetrahedra where the wall broke up most, and look like shards.
### Condensation
The owner's idea, after the fog in the mod. The mod carried parcels of damp air around with made-up amounts. Here it's calculated (`Fog.cs`): the heat, the pressure and where the air came from say how much water there is and how much the air can hold, and the rest is drops. Nothing flows along for it, and it changes nothing in the air. Only `humidity` has to be set, and nothing says where fog should be.

- **Condensation works the same everywhere** (the owner). No part of it may ask if there's a vacuum, or where it is. An extra dial that made only low pressure count more was taken out again: at 8 times it buried the fire in fog, and the stem still got none.
- **What's missing is lift.** Air that goes up gets about 1 C colder for each 100 m, and here it doesn't, because the air doesn't get thinner with height. In the mod (`Vapor.lua`) height was the main cause of the fog in and under the cloud, next to low pressure, with made-up strengths and made-up damp layers. Suction alone is too weak in one ton: after 1 s the cool air goes at most 20 m/s, and that cools it by 0.2 C. At 95% it takes about 0.8 C. So the next step is to keep for all air how high it came from. Not built.
- **Lines through the fog** that pointed away from the fire came from the light, and not from the fog. Each place looked in the same 48 directions, and from far away the fire only fills about one of those. Clear fog now looks in 768, in cells 4 times as wide (`Far` in `Smoke.compute`), and soot still in 48. In all cells it was so much work that Windows stopped the graphics card, and the app crashed. So keep each job for the card far below two seconds, and play a run all the way through in the app before calling a change like that done.
- At 300% the fog of one ton gets to the edges of the scene at 0.3 s, and is cut off there. `fireball` has no `space` yet.
- One ton in the open at 95% makes a white dome behind the shock and a skirt over the ground. It's there from 0.1 to 0.5 s, and gets about 90 m wide with at most 66 kg of drops (cells of 0.8 m, 1 seed). At 85% there's hardly any.
- It's in the frames as `NJF4`, and only when there is some. The box of the frame grows along with the dome for that moment, so those frames are large.
- Drops turn light aside and take none away, so fog has the color of the light on it. It uses drops of about 0.01 mm wide, an assumption: smaller ones make thicker fog. `Smoke.compute` lets 85% of what they turn aside go straight on.
- **Given up:** the heat that drops give back counts for the fog and not for the air, drops form and dry at once, and the air doesn't get thinner with height. So there are no caps from air that's lifted far, like on a nuclear cloud. Water from burned fuel is in it, but that air is still too hot to show any.
- The formula for how much water air can hold is the one of Magnus, from memory. `FogTests` checks it against the numbers in weather tables.
## Not decided yet
- How glass breaks, since its crack zone is far too small to calculate
- Which models to import first

## Working with the owner
- He judges the look, and wants to test quickly. Give him something to look at early, and say what's proven and what isn't.
- Keep his effort low: make good decisions and say which.
- Watch the lines of code and the time it takes. No shortcut that's only right in some places.
- Push only when he says so.

<!-- pathfinder:begin — managed by Pathfinder; rewritten when its MCP integration is enabled, removed when disabled -->
## Pathfinder (code structure graph)

This project has a Pathfinder MCP server (`pathfinder`) with a pre-built graph of its files, imports, calls, routes, IPC, config and planned modules. Use it **before** grep/find or opening many files whenever the question is about how code relates:

- Unfamiliar area, or a change spanning several files → pathfinder_brief (once per session), then pathfinder_working_set on the files you will touch.
- "What uses / imports / calls X?" → pathfinder_callers — instead of grepping for X's name across the repo.
- "What is X connected to?" → pathfinder_context.
- "What could break if I change X?" → pathfinder_impact.
- Which functions call which inside one file, and across its boundary → pathfinder_deep_dive on the file (a large file returns an overview), then on one symbol's key to focus it. Why A links to B → pathfinder_edge_evidence.
- Coming back to a project you have seen before → pathfinder_delta_since.

- Use Grep for literal strings (an error message, a config key) and Read once you know which lines to work on.
- Edges are scanner evidence, not runtime guarantees — confirm symbol-level calls in source before stating them as fact.
- If results look stale against recent edits, run pathfinder_scan; a large scan finishes in the background, so poll pathfinder_status.
<!-- pathfinder:end -->
