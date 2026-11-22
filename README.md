# ee105-final-project
EE 105 final project: demo board steering wheel controller for a Unity lane runner game

## Folders
- `arduino/WheelAxisTest` - prints raw accelerometer and gyro values to check the sensor
- `arduino/WheelController` - calibration, steering events (LEFT, RIGHT, JUMP, DUCK), crash feedback
- `unity-scripts` - the C# scripts for the Unity game
- `python-test-game` - a quick pygame version for testing the wheel without Unity

## Playing with the wheel
1. Upload `WheelController.ino`, then close the Arduino Serial Monitor (Unity needs the port).
2. Press Play in Unity. It finds the wheel by itself, even if the port name in WheelInput is wrong.
3. The calibration prompts show up on the game screen. Follow them. Press **C** any time to recalibrate.
4. Tilt the wheel up to start. After a crash, tilt up again to play again.

| Wheel | Keyboard | In the game |
| --- | --- | --- |
| Turn left / right | A / D or arrows | Change lane |
| Tilt up | W or Up | Jump (also starts the game) |
| Tilt down | S or Down | Duck (in the air: fall fast, then duck) |
| | Enter / P / Esc | Start / pause / end |
| | C | Calibrate the wheel |

The bottom-left corner of the game says whether the wheel is connected.

## Crash feedback
When the car crashes, Unity sends `x` to the Arduino. The red LED on the Arduino flashes.
To buzz the vibration motor too, set `VIBRATION_PIN` in `WheelController.ino` to the pin
that drives the MOSFET gate. You can test it by typing `x` in the Serial Monitor.

## Pictures on obstacles
Drag images into **Wall Images** on the ObstacleSpawner. Each plain wall box shows one of them.
