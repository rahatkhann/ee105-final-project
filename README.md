# ee105-final-project
EE 105 final project: demo board steering wheel controller for a Unity lane runner game

## Folders
- `arduino/WheelController` - the wheel: reads the motion sensor and sends LEFT, RIGHT, JUMP, DUCK over USB
- `arduino/WheelAxisTest` - prints raw sensor values, for checking the board
- `unity-scripts` - the C# scripts in the Unity game (the full project is shared through Unity Version Control)
- `python-test-game` - a quick pygame version for testing the wheel without Unity

## Playing with the wheel
1. In the Arduino IDE, install the **Arduino_LSM9DS1** library. The demo board's Arduino is a
   Nano 33 BLE Sense with an LSM9DS1 sensor (not the BMI270 library).
2. Upload `WheelController.ino`, then close the Serial Monitor (Unity needs the port).
3. In Unity, on the **WheelInput** object: tick **Use Serial** and set **Port Name** (ours is COM4).
4. Press Play. The wheel calibrates **once, when the game starts** (the steps show on the game
   screen; hold each pose still until it says "captured"). To skip it and play with the buttons,
   press Esc/Backspace or hold **S7** for about a second.
5. The menu opens when calibration is done. The game's reminder angles update from the calibration.

| Wheel | Keyboard | In the game |
| --- | --- | --- |
| Turn left / right | A / D or arrows | Change lane (also menu left/right) |
| Tilt top away | W or Up | Jump (also menu up) |
| Tilt top toward you | S or Down | Duck (also menu down) |
| | Enter / Backspace / P / Esc | Select / back / pause / end |

Come back to center between moves: each turn or tilt is one move. A turn and a tilt can happen together.
The wheel only works while driving. The menu, pause and game over screens use the board buttons or the keyboard.

To skip calibrating (for example at a demo with the board mounted), paste the numbers the board
prints after a calibration into `SAVED_CALIBRATION`, set `USE_SAVED_CALIBRATION` to 1, and untick
**Calibrate On Connect** on WheelInput.

## Module 1 buttons
Put selector S10 on **Module 1** (J7/J8 caps on the Module 1 end). Turning and tilting still work on any module.

| | | |
| --- | --- | --- |
| S1 (off) | S2 Up / Jump | S3 Pause (hold) |
| S4 Left | S5 Select | S6 Right |
| S7 Back (hold) | S8 Down / Duck | S9 (off) |

S1 and S9 are off: with no button pressed A0 floats, and a moving board makes it drift to 0 V or 3.3 V,
which are S9's and S1's voltages. Back and Pause must be held for 0.4 s. If you calibrated the wheel,
the board buttons only work in the menus; if you skipped calibration (hold S7), they drive the car.

Each press prints `# button S5 -> SELECT` in the Serial Monitor. Change `BUTTON_ACTION` in
`WheelController.ino` to swap them.
