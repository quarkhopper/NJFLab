# Handoff: set up NJFLab and do step 1

From the chat with Dan where this was planned, 31 December 2026. `CLAUDE.md` has the design and the rules, and stays. This file is only for the start: delete it when everything in it is done.

## Where things stand
- Nothing is built yet. There's only `CLAUDE.md` and this file.
- The project is called NJFLab, in honor of the mod. The folder is `C:\Dev\NJFLab`.
- Dan's Teardown mod Nuclear Jet Fuel is finished at version 8.1 (commit `842c14f`). It's the reference for how the fire should look and behave, not code to copy: its air can't be compressed and has a separate shock wave, here one simulation does both.

## Dan's PC
From his system report and a look at the folder names, so check what matters:
- Windows 11 Home, Ryzen 7 9800X3D (8 cores), 32 GB of memory, RTX 5070 Ti, 1.17 TB free
- Unity Hub with Unity 6.6 (6000.6.4f1) and 2022.3.22f1. He says Unity is installed now, probably 6.7 LTS: check that. Leave 2022.3 alone, it may be for VRChat
- VS Code and Visual Studio 2022
- `C:\Program Files\dotnet` is there, but maybe only the runtime
- Git wasn't found in the usual places or in the system path. Dan thought he had it
- The Unity command line tool may be in `C:\Users\quark\AppData\Local\Unity\bin`
- His Documents folder is in OneDrive. Keep this project out of it

## Set up
Ask Dan before you install anything.
1. Check for Git, the GitHub CLI and the .NET SDK. Install what's missing with winget. If a new program isn't found right after that, use its full path, or ask Dan to restart the Claude app.
2. `git init` here, with a `.gitignore` for Unity and C#. Also ignore the folder with calculated frames, those get huge.
3. Dan signs in to GitHub himself in the browser (`gh auth login`). Then make a **private** repo `NJFLab` under `quarkhopper` and connect it. He asked for this first push as part of the setup. After that, push only when he says so.
4. Clone `quarkhopper/Nuclear-Jet-Fuel` to `C:\Dev\Nuclear-Jet-Fuel`, as a reference only. Read its `DEVELOPERS.md`.
5. Make a URP project in `Viewer` with Unity 6.7 LTS, from the command line if that works. If not, tell Dan what to click in Unity Hub. Connecting to the Unity editor can wait until there's something to play back.

Suggested folders:

| Folder | |
|---|---|
| `Simulator/` | The simulation as a C# library, without Unity |
| `Runner/` | The command line program: one run, or a ladder |
| `Tests/` | The tests with a known answer |
| `Viewer/` | The Unity project |
| `Runs/` | Calculated frames and ladder pages, not in git |

## Step 1: the beam on the ladder
Build the dials, the runner and the ladder, with the beam test as the first thing on it.
- The beam is fixed on one side with a load on the other. The answer to compare with is P x L^3 / (3 x E x I), for a beam that's long compared to its height. Small bends only, and Poisson's ratio changes it a little.
- The simplest tetrahedra are too stiff when they bend. That can look like slow progress toward the answer, or like none. If it happens, use better elements and not a correction factor.
- Dials that don't do anything yet, like the ones for the air, should say so and not be silently ignored.
- The ladder makes one HTML page that opens without internet.

It's done when the ladder has at least three sizes, the difference with the exact answer gets smaller at each one, and Dan has seen the page.

## Not decided yet
- How the simulator gets on the graphics card: compute shaders in Unity, or a C# library that works without it. Decide that when the version on the processor is right
- How the air and thin walls meet: the walls can be thinner than a cell
- How glass breaks, since its crack zone is far too small to calculate
- Which models to import first
