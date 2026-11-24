# Graphics and smoothness upgrade

Same blocky look, smoother motion and nicer lighting. Every old Inspector field is still there, so the saved scene values still load. New fields all have defaults that work as they are.

## Unity steps

None. Copy the .cs files into the project's Scripts folder (including the two new ones) and press Play.

Optional: to change the fog, sun or post-processing values for good, add the RenderSettingsSetup component to the GameManager object yourself and edit it there. If you don't, GameManager adds one when the game starts, and changes made to it in Play mode are lost when you stop.

## PlayerController.cs
- Lane changes ease in and out (SmoothDamp) instead of sliding at a fixed speed. New field: laneSmoothTime.
- The car leans into turns, tips its nose up and down during a jump, squashes a little on takeoff and landing, and squashes smoothly when ducking.
- The hit box still changes size instantly, so the gameplay is exactly as fair as before. Ducking makes it 0.5 tall, and the high barrier starts at 0.65.
- The simple car is nicer but still made of cubes: lower body, cabin, glass windows, glowing head and tail lights, bumpers, and wheels that spin with the road speed.
- Materials use the URP Lit shader. If that shader is missing, the old default material is used.
- When you crash, the camera shakes (fields crashShake and crashShakeTime).
- The script adds CameraFollow to the main camera by itself, but only when GameManager's "Place Camera" is on.

## CameraFollow.cs (new)
- A smooth chase camera. It starts from the same spot as before (0, 5, -8, tilted down 20 degrees), follows the car sideways with a little lag, looks slightly ahead toward the next lane, rises a little during jumps, and tilts gently.
- It shakes on a crash, freezes when paused, and jumps straight back to its start spot when a new run starts.

## RoadBuilder.cs
- All pieces share a few URP materials instead of making one material per cube.
- Red and white curbs and lighter grass stripes now scroll along with the lane dashes, which makes the speed easier to feel. New fields: buildCurbs, buildGrassStripes.
- The roadside now has trees with two layers of leaves, plus bushes and rocks, in 4 shades of green and different sizes and turns. Each time one wraps back to the far end, it gets a new random look and position, so the pattern does not repeat. Nothing is created or destroyed during play.
- Things reappear far away (around z = 129), past where the fog ends, so you never see them pop in.

## ObstacleSpawner.cs and Obstacle.cs
- Box obstacles are reused from a pool instead of being created and destroyed, which avoids stutters. Obstacles made from your own models still work the old way.
- They look nicer but are still blocky: a yellow bump with stripes, a barrier on two posts, and a red block with a white band.
- The trigger hit boxes are exactly the same size and place as the old cubes, so the difficulty has not changed.
- New obstacles grow in quickly (scaleInTime = 0.25 s) instead of popping in.
- Starting a new run still clears every obstacle. Obstacles taken from the pool get their position, scale and active state reset each time they are used.

## GameManager.cs
- Adds RenderSettingsSetup to its own object when the game starts.
- New HUD: a big score with a shadow on a see-through panel, the best score under it, a large GAME OVER or PAUSED title, and a softly pulsing "Press START" hint. Text size follows the window size. The score text is only rebuilt when the number changes, so there is no garbage every frame.
- New event GameManager.OnGameOver, fired once per run.
- The ground made when "Build Ground" is on now uses a URP material too.

## RenderSettingsSetup.cs (new)
- Turns on vSync for smooth frames. If you switch vSync off, the game runs at 60 FPS instead.
- Anti-aliasing: raises URP MSAA to 4x, but only if the project's setting is lower. If MSAA is not available, it uses SMAA on the camera. Note: in the Editor the MSAA change stays saved on the URP asset after Play mode ends.
- Turns on post-processing for the camera, which was off in the scene. It then tweaks the existing "Postprocessing" Volume: low bloom (the car lights glow a little), a light vignette, a bit more color and contrast, and soft tonemapping if none is set. The profile file on disk is not changed.
- Light blue linear fog from 40 to 110. The far edge of the road fades into the horizon color.
- The sky is not touched: your blue sky with clouds stays as it is. The fields matchBackgroundToFog and tintSkybox are both off by default.
- Soft three-color ambient light. The sun is set to a nicer angle, warm white, with soft shadows.

## WheelInput.cs
- One small bug fix: the serial reading thread keeps its own copy of the port, so it cannot crash if the port is closed while it is reading.
- Nothing else changed: the serial port settings, the commands, the '#' lines being ignored, the keyboard keys and OnCommand all work as before.

## Opus polish pass

Same blocky, bright look, but smoother and more polished, with a new start menu. Gameplay is untouched: hit boxes, colliders, obstacle patterns and weights, speeds, gap math, jump and duck timing, lane width and all command names are the same (the methods that handle them are byte-for-byte the same as before). LEFT/RIGHT still work in the air, and every command is still handled on its own, so two moves in the same frame work. All old Inspector fields and public APIs are kept; new fields have working defaults. WheelInput.cs and Obstacle.cs were not changed. No new script files.

### GameManager.cs (start menu and HUD, all still OnGUI)
- **Title:** big title with a deep shadow, a gold underline that grows in when the menu opens, a gentle float, and a small subtitle (new field `gameSubtitle`).
- **Cards:** panels have rounded corners, made from a tiny texture built in code (9-slice). Very small panels get trimmed corners instead.
- **Highlight:** it glides between items, with a soft gold glow and a gold marker. Text near it blends to gold.
- **Rows:** Play is a gold button. Level and Difficulty show `[<] badge [>]`. The badge is colored (Forest green, City blue, USC cardinal with a gold line, and green/yellow/red for difficulty). The arrow on the side you turned flashes gold, and the new value slides in from that side. Settings and How to Play rows have a `>` chip.
- **Best score card** under the list: BEST plus the number on the left, and what the level and difficulty mean on the right, with colored dots. It is left out when the window is too small.
- **Settings page:** On/Off switches whose knob slides. Back has a `<` chip.
- **How to Play:** a card with a gold header strip. The text is the same.
- **Footer band:** the controls as key chips (`[Tilt up / down] move  [Turn] change / pick  [Enter] pick  [Esc] back`), then the calibration reminder. On narrow windows it falls back to plain text.
- **Fades:** rows slide in one after another. Changing pages crossfades: the old page slides out while the new one slides in. The menu, HUD, pause and game over screens all fade in and out, using unscaled time so they also work while paused.
- **Behind the menu:** the road keeps rolling slowly (new field `menuScrollSpeed`, 0 = still). Opening the menu clears the obstacles and puts the car back in the middle lane (new event `OnMenuOpened`). Changing the level briefly dips to dark, which hides the scenery swap.
- **Game over card:** final score, then a gold "NEW BEST!" (or your best), and the hints fade in after the input delay. Pause gets a matching card.
- **Feedback:** a short red flash on a crash (`FlashScreen()`, only when Effects is on). A quick fade from dark when the game opens, on restart, and when going back to the menu, so the jump back to the start is not seen.
- **HUD:** a rounded score card with a speed meter along the bottom. The top bar glows every 100 points.
- **Sizes:** text and panels follow the smaller of the window height and width x 0.62, so narrow windows stay readable.
- **Performance:** text is rebuilt only when it changes, so OnGUI makes no garbage every frame. `useGUILayout = false` skips the extra layout pass.
- **New for other scripts:** `EffectsOn`, `ScrollSpeed`, `SpeedFraction`, `OnMenuOpened`, `FlashScreen()`. Menu input is exactly the same: same commands and same item order.

### RoadBuilder.cs
- **Per-level mood:** each level now also has its own sun angle, sky tint and color mood. City has a high sun, a cool look and a slightly grey sky. USC has a low golden-hour sun with long shadows, a warm look and a warm sky. Forest uses the old sun and leaves the sky unchanged. When the level changes, fog, ambient light, sun and sky blend smoothly (`atmosphereBlendTime`).
- **Sky:** the tint works on a copy of the sky material, so the asset is never changed. It can be turned off with `tintSky`.
- **Glow:** street lamp heads glow and get a little bloom. City windows have a soft glow, and some rows of windows have their lights on (City and USC).
- **Buildings:** columns split the window rows into single windows (building colored in City, cream stone in USC). Every building gets a roof. City has roof boxes. USC has a stepped tile roof and small brick towers on some halls. No text or logos.
- **Road detail:** darker and lighter asphalt patches in random lanes that change each time they wrap (`buildRoadPatches`).
- **No pop-in:** new roadside things grow up out of the ground while still inside the fog at the far end (`riseDistance`).
- **Speed lines:** thin white streaks at the sides from about a third of top speed, only while playing with Effects on (`speedLines`). They grow thicker as they come out of the distance instead of popping in.
- **Menu:** the road scrolls behind the menu (it uses `GameManager.ScrollSpeed`, which is exactly the game speed while playing).
- **Performance:** flat pieces (road, ground, lines, curbs, stripes, patches) no longer cast shadows. Materials from the old level are destroyed when the level changes (they used to pile up).

### PlayerController.cs
- **Car detail:** a slightly smaller top layer on the body and cabin (looks beveled), a dark skirt, racing stripes, a spoiler, a red light bar, a blank number plate, exhaust pipes, a grille, side mirrors, and light hubcaps so you can see the wheels turn.
- **Brake lights:** the tail lights glow brighter while ducking (`brakeLightBoost`).
- **Crash:** only the car you see bounces back, its nose pops up and settles, it twists a little, and it drops to the road if it crashed in the air. Small pieces (paint, dark and glowing sparks) fly off and bounce (`crashBits`, made once and reused). The hit box stays exactly where it hit.
- **Menu and reset:** the wheels keep turning behind the menu, and the car resets when the menu opens.
- The lane, jump and duck code and the command handling are unchanged.

### CameraFollow.cs
- **Menu drift:** slow sway behind the menu (`menuSway`). It fades out in about a third of a second when Play starts, so every run starts from the same view.
- **Speed zoom:** the view widens a little at high speed (`speedFov`, default 5 degrees, only with Effects on).
- **Crash:** the camera slowly pushes in toward the car (`crashPushIn`).
- The field of view is put back when the camera script is turned off.

### ObstacleSpawner.cs
- **Lamps (looks only):** blinking amber lamps on the bump and on the bar posts, and red tail lamps on the walls. The blink is one shared material, so it costs one call per frame.
- **Cyan bar:** a soft glow, so it reads well through the fog.
- **Menu:** obstacles are cleared when the menu opens.
- Colliders, patterns, weights and spawning are unchanged.

### RenderSettingsSetup.cs
- **Shadows:** shadow distance raised to 90, at least 2 cascades, and a soft fade at the far end (`setShadows`, `shadowDistance`, `shadowCascades`, `shadowFadeOut`). Shadows now fade out inside the fog instead of popping in halfway down the road.
- **URP asset:** the MSAA and shadow settings are put back when the game stops, so the Editor no longer leaves the URP asset changed.
- **Color mood:** adds White Balance to the Volume profile copy, and `SetLevelGrading()` for the per-level color mood. If the profile already has White Balance, its values are kept and the level look is added on top.

### UnityStubs.cs
- Added only real Unity 6 / URP 17 APIs used above. Examples: `Time.unscaledDeltaTime`, `Color.Lerp`, `Mathf.Lerp/Abs/Round`, the full `TextAnchor` enum, `GUIStyle()`, `GUIStyle.border/CalcSize/CalcHeight`, `RectOffset`, `Texture2D(w, h, format, mips)`, `Texture.wrapMode`, `Camera.fieldOfView`, `Renderer.shadowCastingMode`, `Material.GetColor`, `Quaternion.Euler(Vector3)`, `MonoBehaviour.useGUILayout`, `VolumeParameter.value`, URP `shadowDistance/shadowCascadeCount/cascadeBorder`, and `WhiteBalance`.

### Check in Unity
- **Not run yet:** Unity was not available here. Everything compiles against the stubs, but nothing has been run. Play through the menu (every page, mouse and wheel), one run on each level, pause, crash and restart.
- **Glow in a built game:** glow uses the URP `_EMISSION` keyword. It works in the Editor, but a built game can strip that shader variant, because no material asset in the project uses emission. If the glow is missing in a build, make one material in the project with Emission turned on (or add the variant to a shader variant collection).
- **Sky:** the tint uses the sky material's `_Tint` (or `_SkyTint`). If City or USC sky colors look wrong, untick RoadBuilder > Tint Sky.
- **Sun angle:** with Set Level Fog on, each level sets the sun angle, so RenderSettingsSetup's Sun Angle only shows until the level look is applied.
- **USC shadows:** the low sun casts long shadows across the road. If that hurts readability, raise `sunAngle.x` for USC in `MakeTheme`.
- **Performance:** City and USC buildings now use more boxes, and the shadow distance is longer. If the demo laptop drops frames, lower RenderSettingsSetup > Shadow Distance (for example to 60), or untick Speed Lines.
- **Tuning:** if any effect feels too strong, adjust `speedFov`, `menuSway`, `crashPushIn` (CameraFollow), `menuScrollSpeed` (GameManager) or `crashBits` (PlayerController).
- **Text:** the controls text in the menu and How to Play still lists the keyboard and wheel only. Update it if the new wheel buttons (WheelInput is being changed separately) need to be shown.
