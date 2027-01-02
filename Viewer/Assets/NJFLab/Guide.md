# What Porkshop does
Porkshop calculates how things blow up, and makes a film of it. You place bombs, boxes, buildings, lights and the camera, choose how long the film is, and press Run. Point at anything in the window to see at the bottom what it does.

# Make a film
- Choose **File > New or open project** and give it a name. It starts with one bomb.
- Place things in the **Scene** tab, and put the camera where you want it.
- With **Preview** on, the Scene tab shows a quick version of the explosion behind the lines, at the moment you choose at the bottom. It follows every change after a few seconds. It shows the shape, the dust and the fog, but not the fine folds.
- Choose the length, the speed and the size of the film at the top right, and press **Run**.
- **Steps** says what Run does: only simulate, also render the film, and also export it. What was already made and still fits is used again. So you can simulate first and add the film later, and a new look only needs a new film.
- The **Simulation** tab shows only the structure and the forces, without fire, smoke or effects. It's there right away. Gray to yellow to red is how hard a wall is pulled, and red is cracking. Orange arrows are how hard the air pushes on it, light blue ones are the wind, and blue-gray pieces are loose.
- The bar at the bottom right shows how far it is, and about how long it still takes. That gets more exact along the way.
- The finished film plays in the **Film** tab. Now **File > Export mp4** saves it where you want it.

# Place things
- **Click** something to select it, and **drag** it to move it. Hold **Shift** to move it up or down.
- **Right-click** it for more, like duplicating and deleting it. Its settings are in the **Inspector** on the right.
- The circle around a bomb is about how wide its fire gets in the open. The blue lines are the air that's calculated. What gets there leaves the scene.
- Boxes can't move or break. Make them flat for walls and roofs. Leave space between them for windows and doors.
- **Goes off after** makes a bomb wait, so bombs can go off one after the other.
- A **light** lights up the ground, walls, smoke, dust and haze. **Reach** is how bright it is, and it can have a color. You can change lights after the explosion is calculated. A scene can have 8 of them.
- **Ctrl+Z** undoes, **Ctrl+D** duplicates, and **Delete** deletes.

# Get another explosion, or the same one again
- **Random seed**, in the simulation settings, gives the same scene other folds and cracks. You see the number next to it, and it's saved with the project.
- The same seed gives exactly the same explosion again, as long as the scene and the settings stay the same. So write down the number of one you love. Another choice at **How exact** changes the details too.

# Drop files on the window
- Drop a model (FBX), a photo or a whole folder on the window. It shows what it can use in there, and you tick what you want.
- What you tick is copied to the folder **files** of the project. The agent can use those too, and no other files on your PC.

# A photo behind it
- **Add > Photo behind the explosion** puts your own photo (JPG or PNG) behind everything. The fire lights up the ground in it, and what you place throws shadows on it.
- First set **Camera height** to how high the camera was. Usually that's about 1.6 m. Then move **Horizon** until the green line lies on the horizon of the photo. The grid should lie flat on the ground now.
- If the photo doesn't say which lens it had, try **Lens angle**. A phone sees about 50 degrees from top to bottom when you hold it sideways.
- **Sun direction** and **Sun height** make your shadows fall like those in the photo. Keep **Sky brightness** at 1, and your things get the same light.
- For one perfect picture, run it, stop at the moment you like in the Explosion tab, and press **Save still**. It gets the shape of the photo.

# Import a building
- **Add > Import model (FBX)** puts a model from another program in the scene, like a house. Programs like Blender can save those. It has to be a binary FBX, and it's drawn in plain colors, without the pictures on its surface.
- It looks for a door to guess how high the building is in reality. Check **Height** in the Inspector, because many models are made small.
- Under that is what each part is made of. Those are guesses from its name, its color, its shape and where it is. Change what's wrong.
- A part has one color. If the PNG pictures of a model (its textures) are in the same folder, that color comes from them. Otherwise it's the color of the material, and a gray part gets a color if its name says one, like `LightBlue`. Broken wood and plaster have the color of the material, and not of the paint.
- **Buildings break** where the blast is stronger than their walls. The material decides how heavy, thick and strong a wall is. Windows usually go first, and then the fire gets in through the holes. **Left out** takes a part away.
- **Characters** can be imported too. With a skeleton in the file they have joints: they stand until something is stronger than their muscles, and then they go limp.
- **How things are fixed** is in the Inspector of a model. **Fixed to ground** is 100 for a building with a foundation, and 1 for what only stands there. **All seams** is how strong it is where panels, walls and materials meet. Under the materials you can choose two parts and give the seam between them a strength of its own: a roof at several times 100 is like one with hurricane straps.
- A wall first cracks in pieces as large as a **cell**. Those split in smaller bits where they're hit hard. Brick and glass shatter, and wood stays in large panels and splinters.
- **When the scene changed**, a line over the other tabs says that they're out of date. Run first asks what to do with the last explosion and its film, because those don't fit anymore. They go out of all tabs right away, and you choose if their files are deleted too.
- **Walls burn and give dust.** Wood near a large fire chars, smokes and burns, and everything else only gets hot. Thick wood stops burning soon after the fire next to it is gone, like in reality. Where walls crack, dust comes off. In the simulation settings, **Walls burn** and **Dust from walls** set how strong that is: 0 is off, 100 is normal, and above that is for the look.
- To see the damage, take **Layer: fire, smoke, dust and fog** out in the **View** menu.
- To make buildings unbreakable, set **Buildings break** to 0 in the simulation settings. Then they don't burn either.
- The explosion sees a wall as at least one cell thick, and it's drawn smooth. With large **cells**, small openings can be closed.

# Make buildings stand and fall the way you want
Most models are empty shells, and an empty house folds like a cardboard box. What keeps a real one up is inside.
- **Floors, shear walls and inner walls** are added when you import a building. They're a guess: a floor every 3 m or so, two heavy walls that cross in the middle, and light wooden walls between the rooms. You find them under the materials as **Floors (guess)**, **Shear walls (guess)** and **Inner walls (guess)**, and **Left out** takes them away.
- **It falls too easily?** Give the floors and the shear walls **Reinforced concrete**. Ordinary concrete snaps, and the steel in this has to be torn apart. It keeps a part of the building up while the outside gets blown off. Stronger seams help a roof or panels, but not a brick wall that breaks in the middle.
- **It doesn't fall?** Take out the shear walls first, then the floors. Or put the bomb inside: walls hold far less from the inside.
- **You want it to burn?** Only wood burns. Leave the inner walls wood, also in a concrete building, and turn up **Walls burn**.
- **Is there only black smoke?** Turn down **Soot amount**, and not **Walls burn**. Half the soot already shows much more of the fire and the wreckage.
- **The bomb is in a wall?** Then it says so before it starts. Put it in the middle of a room: about 1.5 m above a floor, and next to the walls in the middle.
- **Try it first.** With hardly any fuel in the bomb, like 0.02 kg, a building has to stay up. Then try your bomb as a **Sketch** or **Draft**, and only then as **Final**.

# Look around and place the camera
- In the **Scene** tab you look around freely, and the camera of the film is the green one. **Drag** it, and hold **Shift** for its height. Drag the green **cross** to choose what it looks at.
- **Look through camera** shows what the film will show. Then looking around moves the camera itself. The Explosion tab always looks through it.
- **Drag** where there's nothing to go around the scene, and **scroll** to get closer.
- Hold the **right button** and move the mouse to look around. Keep holding it and use **W, A, S and D** to fly, and **E** and **Q** to go up and down. **Shift** is faster.
- Did you find a good place? Select the camera and press **Move the camera to where you look from now**.
- For a fire that towers over you, go close and turn up **Lens angle**.
- **Fit the whole cloud in the picture**, in the Inspector of the camera, aims it and moves it back until all of the calculated explosion stays in view.

# Ask the agent
- **Agent** at the top opens a window where you ask for things in words, like "keep the whole cloud in the picture", "how high does it get?" or "put a blue light behind the wall". Drag it by its top, and make it larger at its corner.
- It uses your own key for the Claude API. You make one at platform.claude.com and paste it in the settings of that window. Your account there pays for what you use. Windows keeps the key, and it's never in a project.
- What you type goes to that server, and what the agent looks up in this project too. You can turn pictures off.
- It can only do what's in its list: change the scene, the camera, the look and the settings, and answer questions. It can't get to other files on your PC. Before it calculates or renders something, you have to press **Allow**.
- **Edit > Undo** takes back what it changed.
- Other agents, like Claude Desktop and Claude Code, can use the same list while Porkshop is open. **Copy the setup for other agents** gives you what to paste in their settings.

# Choose how fine it is
- **How exact** is the list above the settings: **Sketch** is for placing things, **Draft** already looks and breaks right, **Proof** has fine folds and takes minutes, and **Final** is for the film. It chooses the cells, the fuel particles and the time steps for your largest bomb. Change one of those yourself, and it says **Your own settings**.
- **Cell size** decides how much detail the explosion has and how long it takes. Cells half as large need about 16 times as much work.
- **Fit detail to the largest bomb** chooses it for you. Do that again after you change the fuel.
- An orange border means that something isn't at its standard value anymore.

# Ideas
- For a mushroom cloud, use 1000 kg of fuel at a **height** of 11 m, set **Dust** to 300 and **Extra air** to 1.5, and make the film 5 seconds long.
- **Extra air** makes the scene wider and higher. Fire and smoke are cut off straight where it ends. From close by you don't see that, but from far away you do. So give a shot from far away 3 or more, with larger cells.
- **4K** films are drawn in four passes that are put together, so they're really sharper. Most of the time goes to the light and the folds, and those are worked out once for each frame, so 4K often takes only a bit longer than Full HD.
- **Humidity** makes fog behind the shock wave. Above 90% it starts to show.
- **Soot amount** and **Walls burn (%)** work together. More soot gives black smoke with the fire breaking through it. Too much of both hides everything, so turn one of them down.
- **Let calm air sleep (m/s)** skips air that hardly moves, until something next to it does. 0 is off. In most scenes it saves hardly any time, because the blast stirs up all of the air.
- Percentages above 100 are for the look, and go further than reality.

# Change the look
- Everything under **Look** only changes the picture, so nothing has to be calculated again.
- **Grit** gives dust, smoke, fire and fog small variations with contrast, each with its own sliders. They move along with the wind. Start with a strength of about 0.5 to 1.
- Is the fire all white? Turn up **Exposure**. Do you want a flash that floods the picture? Turn up **Glare**. Is the smoke a flat black shape? Turn up **Sky brightness**.
- **Fine detail** gives the edge of the fire and smoke small folds. **Detail strength** makes them smaller and wilder.
- **Steps** also has a list of what goes in to the film: fire and smoke, dust, fog, walls and fine detail. So you can render a version with only the damage.
- The **View** menu hides layers like the fire or the dust in all tabs, only to look at, and never changes the film. In the Film tab it then draws the same moment from the saved frames. It also lays the grid or the outlines of the scene over the explosion.

# Play it and save stills
- **Space** plays and pauses, and the **left and right arrows** go one frame back or forward. While a film is being made, most of the window is off. Press **Stop** if you want to change something.
- The explosion plays slowly the first time, because every frame has to be drawn.
- **File > Project details** is where you change the name of a project, keep notes, or make a copy to try something else.
- Only one Porkshop can be open. If you start it again, you get the window that's already there.
- Your project saves automatically, and so does each finished film. Export only puts a copy somewhere else.
- **File > Save still** saves the moment you're looking at as a picture, as large as the film. **File > Show in folder** opens the folder where it is.

# When something goes wrong
- **Help > Report a problem** is for anything you want to tell: something that's broken, a button you don't understand, or an agent that isn't helpful. Write it in your own words, and it saves one zip file that you can send however you like.
- **Help > Export crash report** makes the same file without words that you can send however you like. Porkshop never sends anything by itself.
- In it are the logs, your PC's processor and graphics card, the settings of the open scene, and what Windows saved of the last crash. Your models, photos, films, notes and the key of the agent stay out of it.
- Your user folder and the name of your PC are taken out of all the text. What Windows saved of a crash (`crash.dmp`) is a bit of memory and can't be cleaned like that, so only send it to somebody you trust.
- Did it crash? Start Porkshop again and open the same project before you export, so its settings go along.
