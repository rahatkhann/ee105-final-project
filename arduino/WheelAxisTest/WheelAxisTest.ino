/*
  WheelAxisTest.ino  --  EE 105 steering wheel, sketch (a): sensor check

  What it does:
    Prints raw accelerometer (g) and gyroscope (deg/s) values so you can
    1) check the BMI270 works, and
    2) see which board axis points where inside the wheel.

  Board:   Arduino Nano 33 BLE Sense Rev2
  Library: Arduino_BMI270_BMM150  (install it from the Library Manager)

  How to read the numbers:
    - Accelerometer: when the board is still, the axis that points UP
      (away from the floor) reads about +1.0. The axis that points DOWN
      reads about -1.0. Axes that are level read about 0.
    - Gyroscope: the axis you rotate AROUND shows a big number while you
      are turning. It goes back to about 0 when you stop.

  Open Tools > Serial Plotter (115200 baud) to see the lines move,
  or Tools > Serial Monitor to read the numbers.
*/

#include "Arduino_BMI270_BMM150.h"

// ---------------- Settings ----------------
const unsigned long SERIAL_BAUD = 115200;
const unsigned long PRINT_INTERVAL_MS = 50;   // 50 ms = 20 lines per second
#define PRINT_GYRO 1                          // set to 0 to plot accel only

// ---------------- Variables ----------------
float accelX = 0, accelY = 0, accelZ = 0;     // in g
float gyroX = 0, gyroY = 0, gyroZ = 0;        // in degrees per second
unsigned long lastPrintMs = 0;

void setup() {
  Serial.begin(SERIAL_BAUD);
  while (!Serial) {
    // Wait until the Serial Monitor / Plotter is open.
  }

  if (!IMU.begin()) {
    // If you see this, check that the board is really a Rev2 and that the
    // Arduino_BMI270_BMM150 library is installed.
    while (true) {
      Serial.println("# ERROR: IMU.begin() failed");
      delay(1000);
    }
  }

  // These lines start with '#' so they are easy to tell apart from data.
  Serial.print("# Accel sample rate (Hz): ");
  Serial.println(IMU.accelerationSampleRate());
  Serial.print("# Gyro sample rate (Hz): ");
  Serial.println(IMU.gyroscopeSampleRate());
}

void loop() {
  // Read new samples whenever the sensor has them.
  if (IMU.accelerationAvailable()) {
    IMU.readAcceleration(accelX, accelY, accelZ);
  }
  if (IMU.gyroscopeAvailable()) {
    IMU.readGyroscope(gyroX, gyroY, gyroZ);
  }

  // Print at a steady, slower rate so the text is readable.
  unsigned long now = millis();
  if (now - lastPrintMs < PRINT_INTERVAL_MS) {
    return;
  }
  lastPrintMs = now;

  // "name:value" pairs give each line a label in the Serial Plotter.
  Serial.print("ax:");  Serial.print(accelX, 3);
  Serial.print(",ay:"); Serial.print(accelY, 3);
  Serial.print(",az:"); Serial.print(accelZ, 3);
#if PRINT_GYRO
  // Gyro is divided by 100 only so it fits on the same plot as accel.
  // Example: 0.90 on the plot means 90 deg/s.
  Serial.print(",gx_div100:"); Serial.print(gyroX / 100.0f, 3);
  Serial.print(",gy_div100:"); Serial.print(gyroY / 100.0f, 3);
  Serial.print(",gz_div100:"); Serial.print(gyroZ / 100.0f, 3);
#endif
  Serial.println();
}
