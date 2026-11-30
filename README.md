# EE 105 Final Project: Steering Wheel Controller for a Unity Game
Team 9. The EE 105 demo board (Arduino Nano 33 BLE Sense) is used as a steering wheel for a
Subway Surfers-style lane runner made in Unity. Turning the board changes lanes, tilting it jumps or
ducks, and the Module 1 touch-panel buttons work the menus.

## Folders
- `arduino/WheelController/WheelController.ino` - the wheel: reads the LSM9DS1 motion sensor, runs the
  5-pose calibration, and sends LEFT, RIGHT, JUMP, DUCK (and button presses as `BTN <word>`) over USB
- `arduino/WheelAxisTest/WheelAxisTest.ino` - prints raw sensor values, for checking the board
- `unity-scripts/` - all C# scripts of the Unity game (they go in `Assets/New` of the Unity project).
  `CHANGES.md` lists what changed in each version. The full Unity project is shared through Unity Version Control.
- `python-test-game/wheel_game.py` - a quick pygame version for testing the wheel without Unity

## The game
- Start menu: Play, Level (Forest, City, USC), Difficulty (Easy, Medium, Hard), Settings, How to Play
- Obstacle patterns: low bars (jump), high bars (duck), walls and long trains (change lane),
  full-width bars, and on Hard, combos that need a lane change and a jump or duck
- The wheel calibrates once when the game starts, with the steps shown on screen
- Everything is built from code (no imported assets): road, scenery, car, obstacles, menu (OnGUI)

| Script | What it does |
| --- | --- |
| `WheelInput.cs` | Serial connection to the wheel (background thread), calibration handshake, keyboard input |
| `GameManager.cs` | Game states, score, speed, difficulty, levels, menu, How to Play, calibration screen, HUD |
| `PlayerController.cs` | The car: lanes, jump, duck, crash; sends `x` to flash the board's LED on a crash |
| `ObstacleSpawner.cs` / `Obstacle.cs` | Obstacle patterns and moving / removing obstacles |
| `RoadBuilder.cs` | Endless road and the Forest / City / USC scenery |
| `CameraFollow.cs` | Smooth camera, shake on crash |
| `RenderSettingsSetup.cs` | Frame rate, anti-aliasing, shadows, fog, post-processing per level |

## Unity setup (Unity 6, URP)
- Edit > Project Settings > Player > Other Settings: **Api Compatibility Level = .NET Framework**
  (needed for `System.IO.Ports`) and **Active Input Handling = Both**
- Scene objects: Player (cube with PlayerController), GameManager, RoadBuilder, ObstacleSpawner,
  WheelInput, Main Camera, and a Global Volume for post-processing
- If obstacles are created but not visible, turn off **GPU Resident Drawer** in the URP asset

## Playing with the wheel
1. In the Arduino IDE, install the **Arduino_LSM9DS1** library. The demo board's Arduino is a
   Nano 33 BLE Sense with an LSM9DS1 sensor (not the BMI270 library).
2. Upload `WheelController.ino`, then close the Serial Monitor (Unity needs the port).
3. In Unity, on the **WheelInput** object: tick **Use Serial** and set **Port Name** (ours is COM4).
4. Press Play. The wheel calibrates **once, when the game starts** (the steps show on the game
   screen; hold each pose still until it says "captured"). To skip it and play with the buttons,
   press Esc/Backspace or hold **S3** for about a second.
5. The menu opens when calibration is done. The game's reminder angles update from the calibration.

| Wheel | Keyboard | In the game |
| --- | --- | --- |
| Turn left / right | A / D or arrows | Change lane |
| Tilt top toward you | W or Up | Jump |
| Tilt top away from you | S or Down | Duck |
| | Enter / Backspace / P / Esc | Select / back / pause / end |

Come back to center between moves: each turn or tilt is one move. A turn and a tilt can happen together.
The wheel only works while driving. The menu, pause and game over screens use the board buttons or the keyboard.

To skip calibrating (for example at a demo with the board mounted), paste the numbers the board
prints after a calibration into `SAVED_CALIBRATION`, set `USE_SAVED_CALIBRATION` to 1, and untick
**Calibrate On Connect** on WheelInput.

## Module 1 buttons
Put selector S10 on **Module 1** (J7/J8 caps on the Module 1 end). Turning and tilting still work on any module.

Hold the board upright. The panel is numbered **down the columns** (the top row is S1, S4, S7),
so the buttons are laid out like arrows:

| | | |
| --- | --- | --- |
| S1 (off) | S4 Up / Jump | S7 Pause (hold) |
| S2 Left | S5 Select | S8 Right |
| S3 Back (hold) | S6 Down / Duck | S9 (off) |

S1 and S9 are off: with no button pressed A0 floats, and a moving board makes it drift to 0 V or 3.3 V,
which are S9's and S1's voltages. Back and Pause must be held for 0.4 s. If you calibrated the wheel,
the board buttons only work in the menus; if you skipped calibration (hold S3), they drive the car.

Each press prints `# button S5 -> SELECT` in the Serial Monitor. Change `BUTTON_ACTION` in
`WheelController.ino` to swap them.
