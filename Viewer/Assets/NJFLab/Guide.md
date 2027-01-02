# What NJFLab does
NJFLab calculates how things blow up and saves every frame. After that you can play the explosion, change how it looks, move the camera, and export a video. Point at anything in the window to see at the bottom what it does.

# Make an explosion
- Choose a scene under **New explosion**. A **fireball** is burning fuel in the open, a **room** is the same inside a building with windows, and a **wall** is concrete that a bomb breaks.
- Change the dials you want. An orange border means it's not at its standard value anymore.
- Press **Start**. The frames show up while they're calculated. You can keep using the app, and the calculation goes on if you close it.
- **Air cell** decides how fine it is, and how long it takes. Cells half as large need about 16 times as much work, so try ideas with large cells first.

# For a larger explosion
- Turn up **Fuel**, and give it larger **air cells**, wider **fingers** and a longer **duration** too. One ton works well with 1000 kg, cells of 0.75 m, fingers of 0.3 m and 5 s. That takes a few minutes.
- For a mushroom cloud, set **Height** to 0.35 and **Dust** to 300. The fire then sucks dust up from the ground.
- **Humidity** makes fog behind the shock wave. Above 90% it starts to show.
- Percentages above 100 are for the look, and go further than reality.

# Play it
- **Space** plays and pauses, and the **left and right arrows** go one frame back or forward. Click in the picture first.
- The first time it plays slowly, because every frame has to be drawn. After that it plays at its real speed.

# Move the camera
- **Drag** to go around it, and up and down. **Scroll** to get closer. Drag with the **right button** to look higher or lower.

# Change the look
- These sliders only change the picture, so nothing has to be calculated again. Each explosion remembers its own look and camera.
- **Breading** gives the edge of the fire and smoke fine folds. Start with 1, and then try **Crispness**.
- Is the fire all white? Turn up **Exposure**. Is the smoke a flat black shape? Turn up **Sky**.

# Export a video
- Choose a size and a speed under **Export video**, and press **Export mp4**. It films the whole explosion with the look and camera you have now.
- Slow motion shows the same frames for longer. If that looks choppy, calculate the explosion again with more **frames per second**.
- The mp4 goes in the folder of that explosion, and the folder opens when it's done.
