# How Porkshop makes an explosion

Porkshop calculates an explosion instead of animating it. You place a bomb, the program works out what the air, fire, smoke and dust do, and a virtual camera films the result.

## From bomb to film

The simulation and the picture are two separate jobs. The first decides what happens, and the second decides how it looks on camera.

![From bomb to film · 6 stages](film.png)

Except where things break, the pictures in this document show one explosion: a ton of fuel, 11 m above dusty ground, in damp air. Its 5 seconds took about 11 minutes to simulate and under 3 minutes to film, on one gaming PC with an RTX 5070 Ti graphics card.

![](moments.jpg)

## The air

Everything starts with air. The scene is divided into 8.2 million cubes of 60 cm, called cells. Each cell keeps track of how much air it holds, how fast that moves, and how much energy it has.

Then time moves forward in steps of about a ten-thousandth of a second. This explosion took 48,260 of them. In each step:

1. Every cell compares itself with its six neighbors.
2. Where pressure or speed differs, air flows through the side they share. What leaves one cell enters the next, so nothing gets lost.
3. Fuel burns, soot cools down, drops of fuel fly on, and the wind picks up dust.
4. The new pressure is the starting point for the next step.

The shock wave, the hot wind and the rising mushroom all come out of this one calculation. Nobody tells the cloud to become a mushroom: hot air is light, so it rises and rolls over at the edges.

Walls are simply cells that are blocked. The simulation doesn’t know what a room or a window is, so fire finds its own way around corners and out of openings.

### How two cells push each other

No cell ever looks further than its neighbors. All the forces in the air are worked out at the sides between cells, millions of times in each step.

![Two neighboring cells, and what happens between them](sides.png)

For each side, the program does this:

1. **It estimates the air right at the side.** Inside a cell, pressure, density and speed may slope toward the neighbors. So the two cells each have their own value at the side they share.
2. **It lets the two meet.** Where they differ, waves start: one runs ahead, one runs back, and in between is the line where the two airs touch. Their speeds follow from the speed of sound and the wind on both sides. A strong wave like this is a shock.
3. **It reads what flows through.** The side lies somewhere between those waves. The air that’s there decides how much mass, momentum and energy goes through each second.
4. **It settles the books.** What one cell loses, the other gains. Pressure pushes on both, and that changes their momentum, which is how a force shows up here.

The forces are large. A difference of one bar on a side of 60 by 60 cm is 36,000 newtons, about the weight of 3.7 tonnes.

The method is called HLLC, after the people who made it. No wave may cross a whole cell in one step, so smaller cells also need shorter steps. Half the size means 8 times as many cells and twice as many steps, which is 16 times the work.

Slow air gets one correction. This kind of method blurs everything as if it moved at the speed of sound, and that would wipe out the small swirls in a fire. So where the air is slow, jumps in speed between two cells count for less.

At a wall, nothing flows through the side. Only the pressure is left, and that’s what pushes on the wall.

### How exact it has to be

A photo with few pixels still shows a face, but not the eyelashes. Cells work the same way: a coarse run shows where the cloud goes, and a fine one shows its folds. So you choose a level by how many cells fit across the fire. This is 100 kg next to a wooden house, and the first half second of it:

| Level | Cells across the fire | Size of a cell | Time to simulate | Fuel burned | Wall out of its place |
| --- | --- | --- | --- | --- | --- |
| Sketch | 30 | 90 cm | 4 s | 53% | 65% |
| Draft | 60 | 45 cm | 11 s | 58% | 78% |
| Proof | 120 | 22.5 cm | 75 s | 63% | 76% |
| Final | 180 | 15 cm | 346 s | 61% | 87% |

From Proof on, the fire hardly changes. The house still does: at the finest level more of it came loose, and with smaller pieces it can also crack in more places. So the large picture holds at every level, but the exact damage isn’t settled. Each row is a single run.

## Fire and smoke

Fuel only burns where it meets oxygen, so the fire burns as fast as the air can be stirred into it. That’s why an explosion boils and folds instead of growing as a smooth ball.

![How the fire keeps itself going](fire.png)

Flame and smoke are the same thing here: soot. At 2,000 °C it glows yellow-white, and as it cools it goes from orange to red to black. The colors aren’t picked by hand. They follow from the temperature, by the same law that makes heated iron glow.

## Dust and fog

Dust comes off the ground wherever the wind is strong enough. Each square meter holds only so much loose dust, so the blast can sweep a place clean. Fine dust hangs in the air, and coarse dust soon falls back.

Dust also has weight and slows the wind that carries it. That helps to keep the ring low. Close to the ground, the rising fire sucks dust up into the stem of the mushroom.

Fog appears where damp air gets too cold to hold its water. Right behind the shock wave the air expands and cools, and that makes the white dome that flashes up for a moment. The same rule applies everywhere in the scene, and nothing says where fog should be.

## Breaking things

A building or a character is made of thousands of stiff pieces, with joints that hold them together. When the blast hits, each piece feels the pressure of the air on both sides and the pull of its neighbors.

Where the pull gets stronger than the material, a joint lets go and a crack starts. Opening a crack costs energy, as it does in reality, so a wall can’t simply fall to dust. Nothing says in advance where it will break: that follows from the blast, from how the building is fastened and from random weak spots.

Loose pieces fly, tumble and bump into each other until they come to rest. The concrete wall below is a separate test that also works out how the concrete bends. That’s more exact, but far too slow for a whole house. Boxes that you place in the app block the blast, but can’t break yet.

![](concrete.jpg)

### Bringing in a building

You can import a building as an FBX file, which is a common format for 3D models. Such a model is only a surface, like a building made of paper. It doesn’t say what anything is made of or how thick the walls are.

- **What it’s made of:** the program guesses that from the names and colors of the parts, and from their size, slope and place. You see the guesses before anything is calculated, and you can change them.
- **How thick it is:** each material has a usual thickness, such as 25 cm for brick and 6 mm for glass.
- **Where the walls are:** the air gets blocked cells along the surface. They always form a closed row, however thin the wall is, so nothing leaks through.

![From a model to walls that the air can feel](cells.png)

Those blocks never show in the film. What you see is always the model itself.

An empty shell folds like a cardboard box, and in our first tests such a house fell down almost by itself. So the program also guesses what’s inside:

- **Floors**, about 3 m apart, at heights where they cross as little window as possible.
- **Shear walls**, two heavy walls that cross in the middle. They keep a building from folding sideways.
- **Light inner walls** of wood, which also give a fire inside something to burn.

Floors and shear walls in stone and brick buildings are concrete with steel in it. The concrete cracks first, and then the steel still has to be torn apart. That takes about 400 times as much energy, so these parts often stay up while the outside is blown off. You can change or leave out each of them.

### How a building breaks

Each blocked cell becomes one piece of wall. Four springs hold it to each of its neighbors, and together those are a joint.

![How air and walls push each other, and what holds a wall together](springs.png)

In each step, every piece adds up what pushes and pulls it: the air on both sides, its joints, its weight, and whatever it bumps into. That gives its new speed and spin, and so its next place.

A joint acts like a stiff spring until it’s pulled as hard as the material can take. Then it weakens while it opens, and lets go when it has used up the crack energy of the material. Brick has little of that, and wood has a lot.

![What one spring does when it’s pulled apart](crack.png)

Real walls don’t come apart in even crumbs. Think of a flat-pack cupboard that falls down the stairs: the boards mostly survive, and the screws between them tear out. Houses are like that too, so wood, roofs and metal are laid out in panels of 2.5 to 3 m. Inside a panel the joints are 4 times as strong and take 10 times the energy to crack. Where panels meet, a joint is only as strong as the plain material.

That says where a building is fastened, and not where it will break. Brick and stone have no panels, but random weak spots about 2 m wide.

### Why a house collapses

Nothing in the program says that a house should collapse. It follows from four things:

1. **Pressure:** the blast arrives, and the air outside suddenly pushes much harder than the air inside. Glass is thin and breaks easily, so windows usually go first.
2. **Cracks:** where a joint lets go, the ones around it have to carry more. Some of those fail too, and the crack runs on.
3. **Openings:** once a piece is out of its place, its cell opens. Air and fire flow in, and the wind drags loose pieces along.
4. **Weight:** when too few joints are left to hold what’s above them, gravity brings it down.

A weaker bomb stops this halfway: the windows are gone, and the house still stands.

### From pieces to shards

A film with square blocks would look wrong. So the surface of the model is cut in irregular shards with straight sides, and each shard follows the piece that’s closest to it. Until something breaks, that’s exactly the original model. Once a shard moves, you also see how thick the wall is.

### Why some things shatter and others splinter

Drop a plate and it breaks in to a few large pieces. Throw it at a wall and you get crumbs. Breaking faster gives smaller pieces, because every crack costs energy, and a violent hit has more of that to spend.

So each loose piece is checked 250 times per second: how fast was it torn off, and how hard did it hit something? One rule for all materials gives the size of the bits:

**size³ = 12 × crack energy / (density × rate²)**

Here the rate is how fast the piece gets stretched. At 100 per second, glass ends up as bits of 2 cm, brick 3 cm and wood 17 cm. The energy for the new cracks comes out of the motion of the piece, and when there’s too little of it, there are fewer cracks. Nothing gets smaller than 4 cm.

### Debris pushes back

Wave a sheet of cardboard and you feel the air push against it, and the air feels the cardboard just as much. It’s the same here: whatever speed a loose piece loses to the air, the air gains. In the tests, that adds up to within 0.1%.

A flat roof of 6 by 6 m that falls at 8 m/s shows it best. Most of the air under it has to get out at the sides, and it blows along the ground at up to 13 m/s.

### Walls that burn

Hold a match to a thick log and only the surface turns black. Hold it to a wood shaving and it’s gone. Heat needs time to get in to a thing, so what matters is how hot the outermost millimeters get.

![One side of a wooden wall of 10 cm, cut open. The layers aren’t drawn to scale](heat.png)

- **Heating:** each side of every piece has four layers, thin at the surface and thicker inside. The light of the fire and the hot wind warm the first one, and the heat then creeps inward.
- **Burning:** wood that reaches 320 °C turns in to gas. That gas goes in to the air and burns there by the same rules as the fuel of the bomb. So the flames are always next to the wall, and never painted on it.
- **Charring:** what’s left is char, and char keeps heat out. That’s why thick wood stops burning soon after the fire next to it is gone.
- **Keeping going:** a flame along a wall heats that wall too, so wood can go on burning by itself for a while. Real thick wood hardly catches fire from a flash of a second, and neither does ours. For a film you can turn burning up.
- **Dust:** every crack lets go of some dust, and the wind takes it along.

Edges where something broke off burn too, as soon as the piece next to them is out of the way. Brick, stone and metal only get hot. What you see, from brown to black to glowing red, follows from the temperature and from how much wood has turned to gas.

### Characters

A character stands in the scene like a building does, but it has a skeleton. Think of a puppet: as long as somebody holds the strings it stands, and when they let go it folds up at its joints.

- **The strings** are muscles. They hold the pose until something is stronger, such as a shock wave. Once some of them give way, the whole body goes limp.
- **The joints** come from the skeleton in the file: spine, neck, shoulders, elbows, wrists, hips, knees and ankles. A limb hangs on its joint and can turn around it in any direction.
- **The ground** only holds a character weakly. So the blast can knock it over or carry it off, while a building has a foundation that never lets go.

![8 kg of fuel in a wooden house between two other buildings, after 0.13 and 2.2 seconds, with cells of 15 cm. Walls burn 8 times as strongly as real ones here. The buildings are by Quaternius. The character is Belle by Bubblegumz. Head: Mogo-tol. Base: ElizaByteVR. Hair: Velvet. Outfit: Vinushka. Hair textures: Cicieaaa. GoLoco: Franada.](street.jpg)

## From numbers to a picture

A saved frame has no surfaces or textures, only numbers for heat, soot, dust and fog in every cell. To draw it, the graphics card follows a line from the camera through each pixel of the picture.

![One line of sight through the explosion](sight.png)

Before that, the program works out how much light reaches each place inside the smoke. That’s why folds are dark and smoke next to the fire lights up. Cells never show as blocks, because the picture blends smoothly between them.

The virtual camera does the rest. Exposure decides how hot something has to be to look white, and the lens can zoom in or see very wide.

## Fine detail, grit and glare

Cells of 60 cm are good for the large shape, but too coarse for small flames and grains of dust. Three layers add what’s missing, without simulating again.

**Fine detail** breaks smooth edges up into small folds. It’s a second, finer wind, driven by the forces that the simulation saved. Random nudges only start a swirl, and it fades where nothing feeds it. The project calls it the breading, as on a pork chop.

**Grit** gives dust, smoke and fire small variations with contrast. Each grain belongs to a bit of air, so the wind carries it along. Otherwise it would look like a dirty lens.

![](detail.jpg)

**Glare** is bright light that scatters in the lens. In the first moments the fire is far brighter than white, so it floods the picture. That’s the flash.

## What’s calculated, and what’s for the look

Porkshop is made for films and not for engineers. The large shape and the motion are calculated, and the rest is a choice that can be changed or switched off.

| Part | Calculated | Chosen |
| --- | --- | --- |
| Blast, wind and rising cloud | All of it | Size of the cells |
| Fire | Mixing, burning, heat and light | How the fuel is thrown out |
| Smoke | Where soot forms and goes | Part of the fuel that turns to soot (8%) |
| Dust | Pick-up, weight and settling | How much lies loose, and how easily it goes up |
| Fog | Where and how much | Humidity, and more than 100% for effect |
| Fine detail | Where it’s driven and how hard | Strength and size of the folds |
| Grit | Only how it moves | The grains themselves |
| Glare | Which parts are bright | How strongly the lens scatters |

## How it’s all stored

The simulator and the app never talk to each other directly. The simulator writes files, like a camera that puts one photo after another in a folder, and the app looks in that folder and draws what’s there. So you can watch the first moments while the rest is still being calculated, and change the light or the camera later without calculating anything again.

### The project

A project is a folder. Everything you choose is in `project.json`, which is plain text: what’s in the scene, the dials, the look, the camera and the length of the film. Next to it are:

- **models:** each imported model as an `.njm` file, with its triangles, the material of each part, and the bones of a character. The original FBX isn’t needed anymore.
- **pictures and files:** the photo behind the scene, and what you dropped on the window.
- **run-…:** one folder for each simulation, with the date and time in its name. It also keeps a copy of the scene and the dials it was made with.

### One moment of an explosion

A run has up to five files for each saved moment, numbered from `00000`:

| File | What’s in it |
|---|---|
| `.njf` | The air: for each cell its temperature, soot, wind in three directions, small eddies, fog and dust |
| `.njp` | Where each piece of a building is, and how it’s turned |
| `.njl` | How hard the air pushes on each piece, and how close its joints are to cracking |
| `.njh` | How hot each piece is, and how far it burned |
| `.njs` | The shape of new bits, only when something split |

The shape of a whole building is saved once, in `shards.njs`. After that only the places of its pieces change. It’s like a puppet: you describe the puppet once, and then only how it moves.

These files are binary, which means that they hold the bare numbers and not text. A number in the air takes 2 bytes, which is exact to about 3 digits, and that’s plenty for a picture. With 8 numbers, a cell takes 16 bytes. Only the box around what’s happening is saved, and the still air outside of it isn’t.

### How large it gets

The street on these pages, with cells of 15 cm, takes about 20 GB for 3 seconds of explosion at 60 frames per second. About 90% of that is air. The files aren’t compressed yet. You can delete the folder of a run once you have your film, and as long as you keep the project, the same seed calculates the same explosion again.

### When you close the app

A simulation is a program of its own, so it goes on when you close Porkshop, and the app finds it again the next time. A film that’s being rendered stops, and has to be rendered again from the saved files. A frame only gets its name once it’s complete, so the app never reads half of one.

## How we know it’s right

145 automatic tests compare the simulation with known answers: a beam that bends, a shock in a tube, a block that breaks, heat that may not get lost. In the explosion of a ton of fuel on these pages, the energy that went in and came out differs by less than 0.01%.

| Check | Porkshop | Should be |
| --- | --- | --- |
| Blast pressure near a bomb, with cells of 5 cm | 3% off | Measured tables |
| Blast pressure far from it | 8 to 11% too low | Measured tables |
| Width of a 10 kg fireball, with cells of 17 cm | 12.3 m | 12.5 m |
| How long that fireball lasts | 0.98 s | 0.97 s |

The fireball is a good sign, but no proof. The formula comes from far larger fires, and with even finer cells ours still burns out sooner.

What isn’t right yet:

- Fuel burns as soon as it’s mixed with air. It needs no spark and can’t go out.
- Dust takes no heat from the fire, so it never glows. And burning doesn’t make a wall weaker or lighter.
- Air doesn’t get thinner with height, so there are no caps of fog on top of a cloud.
- All dust has the same color.
- It’s far from real time: one second of this explosion took over two minutes to simulate.

## Sources

Measurements that the results are compared with:

- Blast tables: Jeon, Lee and Han (2016), [doi.org/10.9712/KASS.2016.16.4.117](https://doi.org/10.9712/KASS.2016.16.4.117)
- Size and time of fireballs: Roberts, Gosse and Hawksworth, [Thermal radiation from fireballs on failure of liquefied petroleum gas storage vessels](https://www.icheme.org/media/10224/xv-paper-09.pdf)
- At which pressure windows and walls give way: Glasstone and Dolan (1977), [The Effects of Nuclear Weapons, chapter V](https://bkardell.com/effects-of-nuclear-math/html/chapter5.html)
- How wood catches fire and burns: Tran and White (1992), [Burning rate of solid wood measured in a heat release rate calorimeter](https://research.fs.usda.gov/treesearch/5952)

Methods that it builds on:

- Flow between cells: Toro, Spruce and Speares (1994), [doi.org/10.1007/BF01414629](https://doi.org/10.1007/BF01414629)
- How fine things break: Grady (1982), [doi.org/10.1063/1.329934](https://doi.org/10.1063/1.329934)
- How fast swirls mix fuel and air: Magnussen and Hjertager (1977), [doi.org/10.1016/S0082-0784(77)80366-4](https://doi.org/10.1016/S0082-0784%2877%2980366-4)
- Energy of small swirls: Yoshizawa and Horiuti (1985), [doi.org/10.1143/JPSJ.54.2834](https://doi.org/10.1143/JPSJ.54.2834)

The numbers in the measurements were checked in the sources themselves. The methods follow how others describe these papers, and the rule for how fine things break was worked out again for a flat wall.
