# User test

Started on 2027-01-02, with version 0.1.5. **Robin** is made up: someone who makes short films, edits them on a PC, and has never heard of a cell, soot or a seam. Robin only knows what the window and the Help menu say.

How it's tested: through the window's own buttons, with test clicks (`POST click`). Those can't type, so typed values go through the API, and that's in the notes where it happened. So how typing feels isn't tested.

## Baseline
What an app like this should be able to do, if you ask Robin. Result: **yes**, **partly**, **no**, or **not tested**.

| # | Robin wants to | Good enough when | Result |
|---|---|---|---|
| | **Start** | | |
| 1 | Begin something new | An empty project within a minute, without Help | **yes**. A bomb and a camera are there right away |
| 2 | See an explosion soon | Something moves within a minute of starting | **yes**. 3 s to a preview, and 21 s from Run to a finished film |
| 3 | Know what a button does | A plain line of help for everything | **partly**. Every control has a line of help, but there are about 50 at once and nothing says where to start |
| | **Build the scene** | | |
| 4 | Bring in a building or a character | It stands there in the right size, and looks like the original | **partly**. Right size and place by itself, but in plain colors |
| 5 | Put things in their place | Drag, type, copy, undo | **partly**. Worked for clicking and importing. Typing, dragging and undo weren't tried this time |
| 6 | See what the shot will look like before calculating | Solid buildings, light and camera | **yes** with Preview on, after about 10 s. Without it only lines, and names that overlap |
| 7 | Frame the shot | Look through the camera, choose a lens, fit the cloud | **not tested** as Robin |
| | **Steer what happens** | | |
| 8 | Say how big the bomb is, and see how far it reaches | Fire and damage are shown before the run | **partly**. A circle for the fire, and nothing for the damage |
| 9 | Decide what falls and what stays up | One clear setting for each building | **partly**. Help explains it well, but it takes 9 material lists and seams instead of one setting |
| 10 | Try something quickly, and then make it fine | A rough run that predicts the fine one | **no** for buildings, see note 7 |
| 11 | Know how long it takes | An honest time before and during the run | **partly**. 147 s said and about 150 s taken with the house, but 413 s said for a film of 21 s |
| 12 | Go back to an earlier version | Runs next to each other, to compare and to pick | **no**. Old runs can be kept, but not opened again from the window |
| | **Make it look right** | | |
| 13 | Change the mood | Ready-made looks, and sliders after that | **no**. About 35 sliders and no ready-made looks |
| 14 | See a change of the look right away | Within a few seconds | **yes**. 1.6 s in the Explosion tab |
| 15 | See real surfaces | The model's own textures, also on broken pieces | **no**. Texture coordinates are read for one color, and then thrown away |
| 16 | Use own textures for what's inside a wall | A picture for broken brick, wood or concrete | **no** |
| 17 | Use own shaders or looks | Load one without the source code of the app | **no** |
| 18 | Put it in real footage | A photo or video behind it, or a film with a see-through background | **partly**. A photo, but no video and nothing see-through |
| | **Finish the film** | | |
| 19 | Move the camera during the film | At least from one place to another | **no** |
| 20 | Get the film out | An mp4 that plays anywhere | **yes** |
| 21 | Finish it in another program | Separate layers and depth, or an export to Blender | **no** |
| 22 | Hear it | Sound that goes with the blast | **no** |
| | **Trust it** | | |
| 23 | Not lose work | Saved by itself, also after a crash | **partly**. It saves by itself. A crash wasn't tried this time |
| 24 | Know what went wrong | A message that says what to do | **partly**. Clear lines, but one of them was wrong, see note 2 |
| 25 | Ask for help | Help that answers in Robin's words | **yes**. "Make buildings stand and fall the way you want" is just what Robin looked for |

## Notes
In the order in which it happened.

1. **The first minute is the best part.** A new project shows a fireball after 3 seconds, and pressing the only orange button gives a finished film. Run goes to the right tab by itself, and watching walls crack while it calculates is fun.
2. **Stop says something that isn't true.** After pressing Stop, the line over the picture says "the scene changed since this run". Nothing changed, it only isn't finished.
3. **The first film goes dark halfway.** With the standard look, the smoke after 1.5 s is black in front of a nearly black sky and ground. The owner approved that look for the fire itself. So keep it, but as one of a few ready-made looks.
4. **The time of the film is guessed from the last project.** After a 4K street, a small Full HD film was said to take 7 minutes, and took 21 s with everything.
5. **Delete is the orange button.** When the scene changed, Run asks what to do with the last run, and the button that stands out deletes it. Robin nearly lost the first film.
6. **Two speeds.** The film was made at real speed, but plays at 0.5x, because the player remembers that.
7. **A rough run doesn't predict the fine one.** The biggest problem, and it's in the simulation. The same wooden house with 10 kg of fuel in front of it, one seed:

   | Cells | Wood that's gone | After |
   |---|---|---|
   | 0.5 m | 4% | 2 s |
   | 0.35 m | 2% | 2 s |
   | 0.21 m (Draft) | nearly 100% | 3 s |
   | 0.21 m, hardly any fuel | 0% | 2 s |

   With 0.21 m the whole house sinks down at once, as if the ground floor gives way. The first two were only followed for 2 s, so they may still sink later. Cause not found yet.
8. **Draft only looks at the bomb.** It says "looks and breaks right", but with 1 ton it takes cells of 97 cm. That's far too large for a wooden house or a character.
9. **Distance hardly mattered for a row of seven buildings** (1 ton, cells of 0.5 m, 2.5 s, one seed). At 15 m and at 20 m, 79 to 80% of the brick and 77 to 81% of the plaster was gone, and only 11 to 12% of the wood. Without a bomb nothing moved. So the brick buildings gave way long before the wooden house. Measured blasts say it's the other way around, so look at this together with note 7.

## What to build first
1. **Find out why the cell size decides if a house falls** (notes 7 and 9). Until then, every shot with buildings is trial and error.
2. **Textures and looks you bring yourself** (15, 16, 17 and 13). Keep the texture coordinates at import, cut them along with the shards, give broken edges a texture of their own, and let a look be a file that can be shared.
3. **Small fixes:** notes 2, 4, 5, 6 and 8.
4. **Runs next to each other** (12), and a camera that moves (19).
