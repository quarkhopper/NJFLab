---
name: break-a-building
description: How to set up a scene with buildings or characters so they stand, break and burn believably, and how to get from an idea to the final film without wasting hours. Use when a building collapses too easily or not at all, when neighbors should survive, when a scene is only black smoke, or before starting a long run with imported models.
---

# Break a building

What a building does has to follow from what it's made of. So don't give it a rule, and don't turn strengths up until it looks right: find out what a real one has that this one hasn't.

## First: does it stand by itself?
Run it with 0.02 kg of fuel, `--burning 0`, 1.5 s, in coarse cells. Nothing may come down. In a street with 30 cm cells, 97% of the wood of an empty house was gone without a real bomb, and 0% with floors and shear walls in it. Look at "gone from its place" for each material, and never only at the total.

## What holds a building up
| What | Does |
|---|---|
| Floors | Tie the outside walls together |
| Shear walls | Keep it from folding sideways. One along the middle with doors, one across it without |
| Steel in the concrete | Makes the difference between snapping and holding on. Plain concrete takes 100 J/m2 to crack through, and with steel about 40,000 |
| Stronger seams | Only for panels, and where walls or materials meet. Six times stronger seams changed nothing for a brick wall that breaks in the middle |

`Rooms.cs` adds the first three at import, as parts of the model. The same numbers in two runs that should differ mean that something else decides, so look for that.

## How much damage
8 kg in a wooden house, 30 cm cells, seed 1, after 2.5 s without and with plain concrete, and 4 s with steel in it:

| Inside | Brick gone | Plaster gone | Concrete gone |
|---|---|---|---|
| Nothing | 83% | 84% | |
| Plain concrete | 90% | 84% | 100% |
| With steel | 51% | 80% | 11% |
| With steel, 4 kg | 16% | 32% | 0% |

One seed. So first get the structure right, then choose the bomb.

## Fire and smoke
- Only wood, pork, hair and cloth burn. A concrete building needs wooden inner walls to have a fire in it.
- Turn down `soot` before `burning`. At 800% burning with 4% soot the whole scene is a black wall from 3.5 s on. With 2% there's sky, fire and wreckage in the picture.

## From idea to film
1. Coarse cells (30 to 45 cm) and a few frames per second, two mixes next to each other on the card. A few minutes.
2. Look at it from the camera of the film, at the start, the middle and the end. Is the end what the film is about? Debris that flies in to the lens shows up here too.
3. Then the camera, on frames that are already there. That needs no new simulation.
4. Only then the final cells. Colors, light, camera and the film itself can all change afterwards.

- No frames after a minute? Look at the memory of the process. A dense model in coarse cells once took 50 GB before its first frame.
- "Bomb is in a wall" means that it hangs in a floor or a shear wall now.
- Colors: if only those change, import again and render again. Check that the shape and the materials are the same.
