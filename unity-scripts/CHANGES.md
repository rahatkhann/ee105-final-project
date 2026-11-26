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

## Calibration once + buttons + obstacle fix

Gameplay is unchanged: patterns, weights, gaps, speeds, hit boxes, lane/jump/duck code and command names are the same. LEFT/RIGHT still work in the air and two moves in one frame still work. Every old Inspector field and public API is still there (WheelInput.calibrateKey is kept but hidden and unused). No new script files.

### Upload the new sketch
`WheelController.ino` changed (new `s` and `h` commands, S7 is now START, S1 hold-to-skip). Upload it before testing; the game still works with the old sketch, but then the board can calibrate twice at power-up.

### 1. Calibration happens once per game launch (WheelInput.cs, GameManager.cs, WheelController.ino)
- **Once:** each Play press in the Editor (or starting a build) calibrates the wheel once, the first time it connects. Going back to the menu, game over, restarting and changing level never calibrate. The C key and the S7 "CAL" button are gone (S7 is now START).
- **Handshake (decided here):** the game opens the port and sends `h` (hello) right away. Any command stops a freshly powered board from calibrating by itself. A moment later (`calibrateDelay`, now 0.5 s) the game sends `c` once. The board answers `# ===== CALIBRATION START =====` and the steps. If no answer in `answerTimeout` (4 s) the game asks once more, then gives up (menu + keyboard; it tries again if the wheel reconnects).
- **Board side:** with `USE_SAVED_CALIBRATION 0` the board no longer starts calibrating the moment the port opens. It loads SAVED_CALIBRATION (so it never runs with empty thresholds), waits for a command, and only starts by itself after `AUTO_CALIBRATE_DELAY_MS` (4 s) if nobody sent anything. So the Serial Monitor flow still works (it starts by itself, or type `c`). `USE_SAVED_CALIBRATION 1` is unchanged: saved values at power-up.
- **Board already running from an earlier Play:** the game's `c` simply starts a new calibration. Board just powered up: the `h` stops its auto-start, then the `c` starts it once. Old sketch that auto-starts: the game sees CALIBRATION START before it sends `c` and does not send it.
- **Wheel not plugged in:** no calibration screen, the menu and keyboard work. A background thread tries to open the port every `reconnectSeconds` (1.5 s, no frame hitches). When the wheel connects it is calibrated then (still once). During a run it waits for the menu or game over screen (it never pops up mid-run).
- **Wheel unplugged and plugged back in the same launch:** the game sends back the same calibration (the `L,...` line it read earlier) instead of calibrating again.
- **New calibration screen:** a row of 5 steps (Center, Left, Right, Up, Down) with check marks for captured poses and the current one in gold, "Step 2 of 5" and the instruction in big letters, a live status line ("Get ready...", "Move into position, then hold still", "The wheel is moving...", "Hold still... measuring" with a progress bar, "You moved. Hold still, it measures again."), a red box when a try fails ("That did not work: ... Starting again from step 1."), and at the end a "Calibrated!" card: "Turn about X° to change lanes, tilt up about Y° to jump, tilt down about Z° to duck" for 2.5 s (`summarySeconds`, any button closes it). The angles come from the trigger lines the board prints, and the reminder in GameManager updates from them.
- **Skip:** Esc or Backspace during the calibration (the game sends `s`), or hold S1 on the board for about 0.8 s (a hold, so a finger brushing the touch panel while holding the board does not skip). The board stops, keeps its last good calibration (or SAVED_CALIBRATION if it has none since power-up) and prints `# ===== CALIBRATION SKIPPED ... =====`. The game shows a "Calibration skipped" card with the button layout, then the menu. The wheel still works with those values, and every Module 1 button works.
- **Buttons after calibration:** the board sends button events whenever it is running (checked); while it calibrates they send nothing (except the S1 hold). The game does not get any commands while the calibration screen is up.
- **Static reset:** WheelInput, GameManager, CameraFollow and RenderSettingsSetup clear their static fields and events in `[RuntimeInitializeOnLoadMethod(SubsystemRegistration)]`, because Enter Play Mode Options are on (no domain reload). A serial thread left from an earlier Play stops and frees the port.

### 2. Obstacles not showing (ObstacleSpawner.cs, GameManager.cs)
- The spawn logic itself is fine: a copy of it run outside Unity (sim/Sim.cs) shows the first obstacle 1.4 s after Play at z = 60, about one row every 1.4 s after that.
- What changed: there is no pool any more. Every obstacle is made new when it spawns, right in its start spot (never at the origin), and destroyed once its back end is behind the camera, like the first version of the game that did show obstacles. Obstacles are never switched off and on again (`SetActive` is not used on them at all). It is only a few small objects per second. The "Obstacles" container is rebuilt if it is ever missing, and the spawner can not subscribe to the GameManager events twice.
- Static events and `GameManager.Instance` are cleared at the start of every Play (see above), so a handler from an earlier Play session can never run.
- More logging (with `logSpawns` on): "GameManager: run started. Level ..., difficulty ..., speed ..., gap ..., timeScale ..., listeners N" once per run; the first 5 rows as before; a warning if no row came after 6 s of playing (with speed, gap, timeScale); and a moment after the first row, where the first obstacle is, how many of its renderers are on and inside the main camera's view (`GeometryUtility.TestPlanesAABB`), whether its layer is in the camera's culling mask, and its shader.

### 3. How to Play lists every control (GameManager.cs)
- The page is wider than the menu and uses two columns on most windows: a 3 x 3 card grid for S1..S9 (S number, action, what it does in the menu and in the game), the after-crash / paused / calibrating button notes, the calibration note (once per launch, how to skip), the wheel moves with the current angles, the keyboard keys and the obstacles.
- If it does not fit (small or tall windows), it scrolls: tilt up / down, W / S, arrows, or the mouse wheel. A gold scroll bar shows on the right and the footer shows how to scroll. Any other button or a turn goes back.
- Menu footer: `Enter / S5 = pick`, `Esc / S1 = back`. Nothing mentions C or recalibrating any more.

### What to test
1. Upload the sketch. Press Play with the wheel plugged in: one calibration, the 5-step row fills with check marks, "Calibrated!" card, then the menu. Play, crash, restart, go to the menu, change the level: no calibration again.
2. Stop and press Play again (board keeps running): exactly one calibration again. Unplug the board, plug it in, press Play: exactly one calibration (not two).
3. During the calibration press Esc: "Calibration skipped", then the menu. Try again holding S1 on the board (selector on Module 1). Then every button S1..S9 does what How to Play says, in the menu and in a run.
4. Start with the wheel unplugged: menu and keyboard work, no calibration screen. Plug it in while in the menu: one calibration. Plug it in during a run: nothing until the run ends.
5. Fail a step on purpose (do not turn far enough): red "That did not work" box, starts again from step 1.
6. Obstacles: start a run and read the Console. Expect "GameManager: run started ...", then "ObstacleSpawner: row 1 ... active obstacles 1 ..." about 1.4 s later, and "first obstacle at ... seen by a camera: YES". If it is inside the camera view but you still see nothing, try turning off the GPU Resident Drawer in the URP asset; if the layer is "NOT in the camera culling mask", fix the camera's Culling Mask. If no rows come, the warning line says why (speed, gap, timeScale).
7. How to Play at a small window size (for example 800 x 600) and a tall narrow one: everything readable, scrolling works.
8. Serial Monitor (game closed): power the board, open the monitor, the calibration starts by itself after about 4 s; `c`, `s`, `h`, `p` work.

### Review fixes (after three code reviews)
**WheelInput.cs**
- A "CALIBRATION DONE" or "SKIPPED" left over from an older calibration (the board was finishing one when the game connected) no longer counts as this launch's calibration. Step lines only count while our calibration runs.
- Skipping on the keyboard right after the game sent `c`: the board's late START and steps are ignored until its SKIPPED answer, so the card does not flash and the "done" event fires once.
- If the wheel says nothing for 15 s during a calibration (stuck), the calibration is skipped and a notice says so.
- Unplugging is detected even if the port only gives timeouts (checks the port in the timeout case).
- Every runtime field is reset in Awake (angles, triggers, skip flags, thread, port). The thread is restarted only if it is not alive; `OnApplicationQuit` closes the port; `Application.runInBackground = true` (a built game keeps reading the wheel when it loses focus, so moves do not pile up).
- Keypad Enter works like Enter. Internal tokens use ordinal string compares.
- The skipped card only says "the wheel still works too" when the wheel was really answering.

**GameManager.cs**
- How to Play: tilt up / down scrolls only when the page does not fit; every other button (including PAUSE), or tilt when it fits, goes back, so the footer hints are true. Footer chip says "mouse wheel". Every sentence was checked against the code (menu turn text, Esc and Backspace also end a run, P also un-pauses, calibration "when it first connects").
- Grid card titles are the board's own words (BACK, JUMP, PAUSE, LEFT, SELECT, RIGHT, START, DUCK, END) and are clipped to the card, so they fit on small windows. The page text is a little smaller (u/46), so more fits without scrolling.
- Mouse hover works in a game (Unity sends no "mouse moved" event there; the position is compared at each repaint).
- Skipped calibration: the step row no longer shows five check marks.
- Less garbage in OnGUI: fixed strings for the step labels, numbers, dots and S1..S9 chips; the failure text is built once per reason; the How to Play page and the button grid are measured only when the width, font or text changes.
- Every screen field is reset in Awake.

**ObstacleSpawner.cs / Obstacle.cs**
- No pooling and no `SetActive` on obstacles (see section 2). Materials and the container are destroyed in `OnDestroy`.
- The camera check uses `GeometryUtility.TestPlanesAABB` with `Camera.main` (Renderer.isVisible also counts the Scene view).
- Model (prefab) obstacles are now removed when their back end passes, like the boxes (prefab trains no longer vanish early). Box obstacles are removed exactly as before.

**PlayerController.cs**
- `wheelCount` (and the wheel list, materials and brake glow) is reset in Awake, so the wheels spin and no destroyed wheel is touched on a second Play.
- Lane change feel restored: `laneSmoothTime` 0.1 (was 0.08) and the top speed 2 x `laneChangeSpeed`, so the hit box leaves the old lane after 0.117 s at 60 fps, the same as the original fixed-speed slide (it was 0.150 s). If your scene saved Lane Smooth Time as 0.08, set it to 0.1 in the Inspector.
- On a crash (not when the run is ended on purpose), the game sends `x`, so the board's red LED flashes.
- Code-made materials are destroyed in OnDestroy.

**CameraFollow.cs, RenderSettingsSetup.cs, RoadBuilder.cs**
- Every private runtime field is reset in Awake (the scene is not reloaded on Play).
- RoadBuilder: picking a roadside kind can never return a kind the level has no parts for (the float random can hit the very end of the range, which could crash on City or USC).

**WheelController.ino**
- After each selector (A7) read, one A0 reading is thrown away and the 20 ms window starts again, so the S1 hold-to-skip count is not broken every half second.

Not changed on purpose: restoring the URP asset in OnApplicationQuit (OnDestroy already runs when Play stops or the game quits), a maximum hold time for buttons (it would turn one long press into repeated presses).
