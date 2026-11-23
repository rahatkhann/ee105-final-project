# ee105-final-project
EE 105 final project: demo board steering wheel controller for a Unity lane runner game

## Folders
- `arduino/WheelController` - the wheel: reads the motion sensor and sends LEFT, RIGHT, JUMP, DUCK over USB
- `arduino/WheelAxisTest` - prints raw sensor values, for checking the board
- `unity-scripts` - the C# scripts in the Unity game (the full project is shared through Unity Version Control)
- `python-test-game` - a quick pygame version for testing the wheel without Unity

## Playing with the wheel (tested Nov 22)
1. In the Arduino IDE, install the **Arduino_LSM9DS1** library. The demo board's Arduino is a
   Nano 33 BLE Sense with an LSM9DS1 sensor (not the BMI270 library).
2. Upload `WheelController.ino`. Our board's calibration is saved in the sketch, so it is ready at power-up.
   If the board is mounted differently (for example in the 3D printed wheel), type `c` in the
   Serial Monitor to recalibrate, then save the printed numbers into `SAVED_CALIBRATION`.
3. Close the Serial Monitor (Unity needs the port).
4. In Unity, on the **WheelInput** object: tick **Use Serial** and set **Port Name** (ours is COM4).
5. Press Play, then Enter to start.

| Wheel | Keyboard | In the game |
| --- | --- | --- |
| Turn left / right (about 50 degrees) | A / D or arrows | Change lane |
| Tilt top away | W or Up | Jump |
| Tilt top toward you | S or Down | Duck |
| | Enter / P / Esc | Start / pause / end |

Come back to center between moves: each turn or tilt is one move.
