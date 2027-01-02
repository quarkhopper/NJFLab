---
name: improve-the-look
description: How to get a feature of real explosions in to the simulation, like rolling folds, smoke, dust or the shape of the fire. Use when something looks wrong, smooth, fake or missing in a film, before changing the physics or the resolution for the look, and before starting a long run.
---

# Improve the look

NJFLab exists because explosions look so damn cool. The look has to come out of the simulation. Put in the conditions that make a feature in reality, and don't paint the feature on while the simulation can still get better. Put the work where it shows: this isn't a tool for engineers.

## Steps
1. **Name the feature.** Say what's missing compared to real explosions, in words you can check in a picture: "the edge of the smoke rolls up in to folds of about 1 m".
2. **Find out what makes it in reality.** Folds come from turbulence: hot gas goes up through cold air, and the edge between them rolls up. A rough start only triggers that.
3. **Find what stops it here.** Usually one of these:
   - The cells are too large. A swirl needs roughly 4 to 8 cells to survive
   - Something smooths it, like the small eddies in `Fire.cs`
   - The condition isn't there, like fuel that starts rough at only one size
   - It's there, but the renderer hides it. Look at a cut through the heat on the ladder page
4. **Prove it small.** Change one thing, in the smallest scene that can show the feature. See below.
5. **Scale up only when it shows.** First a whole scene that's coarse or short, then the film. If it doesn't show, go back to step 3 and don't try it larger.
6. **Check that it's still right.** Run the tests and a small ladder. Energy from nowhere stops everything.
7. **Show the owner** as soon as there's something to see, also when it's still rough: open the `film.html` in the browser pane, and say what's rough about it. Put it next to the version before. He judges the look. Say what's proven and what isn't.
8. **Write it down** in `CLAUDE.md`: what was decided, what was tried and didn't work, and what it costs.

## Prove it small
- Aim for a minute, and a few minutes at most. Long runs are for films and for proof.
- Look first if a run that's already there has the answer. The pictures on a ladder page often do.
- Make it cheaper in this order: shorter (`--duration`), fewer frames, a quarter (`--slice 1`), a smaller piece. Coarser cells come last, because they're often the cause.
- Half the size of the cells is 16 times the work. Work out how long it takes before you start it.
- Don't test turbulence in a flat slice of one cell thick. Swirls only break up in to smaller ones in three directions.
- Choosing between strategies? Make a matrix: the same small scene for each one, scored on how much of the look is left against cells and time. Count the edge of the fire (how steep the heat is, added up) for the folds.
- Run one calculation at a time. Each one uses all processors, and two together take 5 to 8 times as long.
- Compare with the same seed, and change one thing at a time. Then repeat the comparison with about five seeds, before calling it a real effect. What shows with only one seed can be chance.
- Turning something off to find the cause is fine. Leaving it off to get the look isn't.

## Where the accuracy goes
| Fine | Simple |
|---|---|
| The fire, its edge, and the smoke that rolls | The air around it. It only has to carry pressure and wind |
| What gives the fire its shape: lift, shear, eddies, how the fuel is thrown out | Temperatures that are a bit off where nobody can see it |
| Cracks and chunks that are in the picture | Numbers only an engineer needs |

Choose this by what the flow does (interfaces, shear, steep changes), never by hand for one scene. Uniform, unimportant and unseen parts can be coarse. Only how exact it's worked out may differ, and not the principles: the same physics everywhere, and nothing gets lost where two sizes meet.

The tests with a known answer stay. They find mistakes.

## What to compare with
- Real explosions, and the promo video of the mod, that people like the look of: a dusk sky behind black smoke, a flash that lights up the haze, and smoke with many sharp, rolling folds.
- The fireball film with the approved color: `FilmMaker.Render` with `-aim 9.5 -distance 28`. Use the same camera to compare.

## Does it look as large as it is?
The owner about the whole fireball with cells of 17 cm: it looks like a believable small fire in a lab hood. Large fires have folds of every size, down to far smaller than you can see. Ours stop at about a meter, and what's smaller is smooth, like in a small flame. So 'it looks small' means that the smallest folds are missing, and not that the fire isn't wide enough. Ask it about every film.
- Look at the smallest folds first: the size of the cells, what smooths them, and how rough the fuel starts.
- The speed of the film counts too. Large things move slowly for their size. Judge it at real speed as well as at half speed.
- So does what's around it: something of a known size, sparks, debris and haze.
- With sharper air (less smoothing where the air is slow) the owner said that the same fire at 17 cm has the 'bone structure' of a large flame. So the shape is right now, and the rest of 'big' comes from other cues, as it did in the mod: the shock wave you can see, vapor, and light from around that makes the soot look gritty. Those are next. Calculate the cause where we can: the pressure behind the shock is already there, and moisture isn't (see the smoke notes in `CLAUDE.md`).
- Next to dig in to, from the owner about that film: it looks like a big explosion, but blurry, and the edge isn't a big lumpy ball yet. It has spikes and trails where a real one has round lumps on lumps. 'Small billows' is what the owner calls the target. What was found, with whole fireballs at 25 cm: lumps come from how wide the fingers of fuel start, because those grow along (`fingers`). Narrow ones gave smaller lumps with each of five seeds. Half as much smearing of heat, or no wakes of drops, hardly changed the shape (at 25 cm, one seed). The thin burning streaks at the bottom stay with four times as many bits, so they aren't made by too few bits. The owner thinks they may be fine, real explosions have them. The shape without light still looked to the owner like ink under water: smooth and stringy, without the smallest swirls.
- Judge shapes on a whole fireball. The mirrors of a quarter make spikes of their own. An even ball that has to stay round is a good test for what the grid does.
- The film to compare with is that one: 17 cm, `sizes` 2, `slowSound` 0.3, 16,000 bits, 2 s, seed 1, from `-aim 11.5 -distance 36`.

## The renderer
- Color and brightness are approved: `_WhiteHot` 1350 and `soot` 8%. Don't change those to hide a problem with the shape.
- The exposure, the camera and the sky may be tuned. Folds or flames that are only drawn may not, as long as the strict simulation can still get better.
- After that, effects in the renderer are allowed. They give way to what the simulation does better, and stay off unless the conditions are known to be safe. `CLAUDE.md` has the rules, under 'Effects in the renderer'.

## Example: why the fire had no folds
The films with cells of 25 cm had a few large lobes and a smooth edge. The ladder of a quarter `fireball` showed the cause without a new run: at 67 and 33 cm it's a smooth blob, and at 17 cm the edge rolls up. So it was the size of the cells. The finest one took almost half an hour next to another run, and a whole fireball would be 4 times that, so the fine cells should only be in and around the fire.

## With the app open
The owner watches in the app (see 'The app' in CLAUDE.md). Keep it running: change the simulator or a shader, refresh, and call the API to open the run and set the look and the camera. Look at it yourself first with `GET view`. Only restart the app when its own C# changed.
