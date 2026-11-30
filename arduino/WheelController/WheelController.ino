/*
  WheelController.ino  --  EE 105 steering wheel, sketch (b): calibration + events

  Board:   Arduino Nano 33 BLE Sense (LSM9DS1 accel + gyro), the one on the
           EE 105 demo board. (A Rev2 board has a BMI270 instead: change
           the #include below to "Arduino_BMI270_BMM150.h".)
  Library: Arduino_LSM9DS1  (install it from the Library Manager)

  What it sends to the PC (USB Serial, 115200 baud), one line per event:
      LEFT   RIGHT   JUMP   DUCK        (later also START, PAUSE, END)
  Every other line starts with '#'. Those are messages for a human.
  The Unity script should ignore any line that is not an event word.

  Serial commands you can type (Serial Monitor, line ending = "Newline"):
      c        start the guided calibration
      s        skip the calibration: keep the last good calibration (or the
               SAVED_CALIBRATION below if there is none yet) and run
      h        hello: the board answers "# Wheel controller ready. Mode: ..."
      d        turn debug angle printing on / off (for the Serial Plotter)
      p        print the current calibration values again
      L,....   load calibration values (paste the "L," line printed earlier)
      x        crash feedback: flash the red LED (the game sends this)
      r        re-center: ignore a turn/tilt that is already held (the game
               sends this when a run starts)

  Buttons are sent as "BTN <word>" (for example "BTN SELECT"), so the game can
  tell them apart from wheel moves. The game uses wheel moves only while you
  are driving; the menu is buttons and keyboard only.

  HOW THE GAME AND THE BOARD AGREE ON CALIBRATION (the "handshake")
    1. The game opens the port and sends "h" right away. Any command
       stops the board from starting a calibration by itself.
    2. The game sends "c" once per game launch. The board calibrates and
       prints the steps ("# Step 1 of 5: ...") that the game shows.
    3. To skip, the game sends "s" (or you hold S3 on the board for about
       a second while it calibrates). The board prints "# ===== CALIBRATION SKIPPED ... ====="
       and runs with the last good (or saved) calibration.
    4. If nobody sends anything within AUTO_CALIBRATE_DELAY_MS after the
       port opens (for example the Serial Monitor), the board starts the
       calibration by itself, like before. Typing c always works too.

  NO HARD-CODED AXES
    The sketch does not assume which board axis points where. During
    calibration it looks at where gravity points in each pose and works
    out the wheel's axes from that. See finishCalibration().
*/

#include <Arduino_LSM9DS1.h>

// =====================================================================
//  SETTINGS  (everything you may want to tune is here)
// =====================================================================

// ---- Feature switches (1 = on, 0 = off) ----
#define USE_TILT_FOR_JUMP_DUCK 1   // 0 = tilt is ignored (buttons do JUMP/DUCK)
#define USE_USB_KEYBOARD       0   // 1 = also press A/D/W/S as a USB keyboard
// USE_SAVED_CALIBRATION:
//   0 = calibrate after every power-up. The board waits for the port to open,
//       then waits for a command: the game sends "c" (calibrate) or "s" (skip).
//       If no command comes within AUTO_CALIBRATE_DELAY_MS (Serial Monitor),
//       the calibration starts by itself. Until then SAVED_CALIBRATION is used.
//   1 = do not calibrate at power-up; use SAVED_CALIBRATION below right away.
//       (Typing c, or the game sending c, still calibrates.)
#define USE_SAVED_CALIBRATION  0
#define DEBUG_ON_AT_BOOT       0   // 1 = start with debug angle printing on

const unsigned long SERIAL_BAUD = 115200;

// ---- Thresholds (as a fraction of the calibrated pose) ----
// Example: if "turned right" was 40 degrees, the RIGHT event fires at
// 0.55 * 40 = 22 degrees, and the wheel must come back under
// 0.25 * 40 = 10 degrees before another steering event is allowed.
const float TRIGGER_FRACTION = 0.55f;
const float RELEASE_FRACTION = 0.25f;

// ---- One motion = one event ----
const unsigned long EVENT_COOLDOWN_MS = 250;  // min time between two events

// ---- Filters ----
// Complementary filter time constant. Bigger = trust the gyro for longer
// (smoother, but slower to correct drift). Smaller = trust accel more.
const float COMP_FILTER_TAU_S = 0.5f;
// Extra low-pass on the final angle. Bigger = smoother but more lag.
const float SMOOTH_TAU_S = 0.05f;
// Only use the accelerometer when its total reading is close to 1 g.
// If it is far from 1 g the player is shaking the wheel, so accel is
// not pointing along gravity and we use the gyro alone for that sample.
const float ACCEL_TRUST_MIN_G = 0.85f;
const float ACCEL_TRUST_MAX_G = 1.15f;

// ---- Sample timing ----
// The LSM9DS1 makes about 119 samples per second. The code measures the
// real time between samples (dt). This is only a safety limit on dt.
const float MAX_SAMPLE_DT_S = 0.05f;

// ---- Calibration ----
const unsigned long CAL_GET_READY_MS = 1500;   // time to read the prompt
const unsigned long CAL_STILL_MS     = 600;    // must be still this long first
const unsigned long CAL_AVERAGE_MS   = 1500;   // then average for this long
const float CAL_STILL_GYRO_DPS       = 25.0f;  // "still" = slower than this
const float CAL_STILL_ACCEL_G        = 0.2f;   // "still" = within this of 1 g
const float CAL_MIN_POSE_CHANGE_DEG  = 12.0f;  // new pose must differ this much
const float CAL_MIN_RANGE_DEG        = 10.0f;  // each pose must be this far from neutral
// With USE_SAVED_CALIBRATION 0: start calibrating by itself this long after
// the port opens, unless a command came first (the game always sends one).
const unsigned long AUTO_CALIBRATE_DELAY_MS = 4000;
// The Module 1 button that skips the calibration while it is running. It must
// be HELD for CAL_SKIP_HOLD_WINDOWS x 20 ms, so a finger that brushes the touch
// panel while you hold the board like a wheel does not skip by accident.
const int CAL_SKIP_BUTTON = 3;                 // S3 (BACK, bottom left)
const int CAL_SKIP_HOLD_WINDOWS = 40;          // 40 x 20 ms = 0.8 s

// ---- Debug printing ----
const unsigned long DEBUG_PRINT_MS = 20;       // 20 ms = 50 lines per second

// ---- Crash feedback (the game sends 'x' when the player crashes) ----
// The red part of the board's RGB LED flashes for this long.
const unsigned long CRASH_FEEDBACK_MS = 400;

// ---- Keys for the optional USB keyboard mode ----
const char KEY_FOR_LEFT  = 'a';
const char KEY_FOR_RIGHT = 'd';
const char KEY_FOR_JUMP  = 'w';
const char KEY_FOR_DUCK  = 's';

// =====================================================================
//  TYPES
// =====================================================================

struct Vec3 {
  float x;
  float y;
  float z;
};

// Everything the calibration produces. 16 numbers in total.
struct Calibration {
  Vec3 gyroBias;          // gyro reading when still (deg/s). Subtracted later.
  Vec3 axisWheel;         // the steering axis (points out of the wheel face)
  Vec3 axisUp;            // direction the accel reads in the NEUTRAL pose
  float steerLeftDeg;     // steering angle in the TURNED LEFT pose (negative)
  float steerRightDeg;    // steering angle in the TURNED RIGHT pose (positive)
  float tiltNeutralDeg;   // raw tilt angle in the NEUTRAL pose
  float tiltUpDeg;        // raw tilt angle in the TILTED UP pose
  float tiltDownDeg;      // raw tilt angle in the TILTED DOWN pose
  float steerGyroSign;    // +1 or -1: makes the gyro agree with the accel angle
  float tiltGyroSign;     // +1 or -1: same thing for tilt
};
const int CAL_VALUE_COUNT = 16;

// One trigger with hysteresis that works in two directions
// (right/left for steering, up/down for tilt).
struct TwoWayTrigger {
  float positiveTrigger;      // go above this -> event in the + direction
  float positiveRelease;      // come back below this to re-arm
  float negativeTrigger;      // go below this -> event in the - direction
  float negativeRelease;      // come back above this to re-arm
  int heldDirection;          // 0 = centered, +1 or -1 = waiting for return
  unsigned long lastEventMs;  // for the cooldown
};

enum Mode { MODE_RUNNING, MODE_CALIBRATING };
enum CalPhase { PHASE_WAIT_FOR_STILL, PHASE_AVERAGING };
enum Pose { POSE_NEUTRAL, POSE_LEFT, POSE_RIGHT, POSE_UP, POSE_DOWN, POSE_COUNT };

// =====================================================================
//  SAVED CALIBRATION
//  After a calibration, the sketch prints a block like this one.
//  Paste it here and set USE_SAVED_CALIBRATION to 1 to skip calibrating.
//  (The nRF52840 has no EEPROM, so the values live in the code instead.)
// =====================================================================
// Measured on our demo board (Nov 22, 2026). Recalibrate (type c) if the
// board is mounted differently, for example inside the 3D printed wheel.
// (The two tilt values were swapped on Nov 29 when JUMP changed to "top toward
// you" and DUCK to "top away"; the gyro sign stays the same.)
const Calibration SAVED_CALIBRATION = {
  { 0.2448f, 0.6810f, 1.7294f },     // gyroBias
  { 0.0293f, 0.0379f, -0.9989f },    // axisWheel
  { -0.9995f, -0.0082f, -0.0296f },  // axisUp
  -90.9126f,                         // steerLeftDeg
  93.2326f,                          // steerRightDeg
  -0.0000f,                          // tiltNeutralDeg
  -83.7232f,                         // tiltUpDeg   (JUMP = top toward you)
  40.9819f,                          // tiltDownDeg (DUCK = top away from you)
  1.0000f,                           // steerGyroSign
  -1.0000f                           // tiltGyroSign
};

// =====================================================================
//  OPTIONAL USB KEYBOARD  (off by default, see the notes in the chat)
// =====================================================================
#if USE_USB_KEYBOARD
#include "PluggableUSBHID.h"
#include "USBKeyboard.h"
USBKeyboard Keyboard;
#endif

// =====================================================================
//  GLOBAL STATE
// =====================================================================

Mode mode = MODE_RUNNING;
bool debugOn = (DEBUG_ON_AT_BOOT == 1);

Calibration cal = SAVED_CALIBRATION;
// The last calibration that finished well (or was loaded). A failed try
// changes 'cal' on the way, so skipping goes back to this copy.
Calibration lastGoodCal = SAVED_CALIBRATION;
bool haveGoodCal = false;              // true after a calibration finished or was loaded
// Start calibrating by itself after AUTO_CALIBRATE_DELAY_MS (see setup()).
bool autoCalibratePending = false;
unsigned long autoCalibrateFromMs = 0;
Vec3 axisSide = { 1.0f, 0.0f, 0.0f };  // third wheel axis, made from the other two
float tiltDirection = 1.0f;            // +1 or -1 so that "tilt up" is positive

TwoWayTrigger steerTrigger = { 0, 0, 0, 0, 0, 0 };
TwoWayTrigger tiltTrigger  = { 0, 0, 0, 0, 0, 0 };

// Angles (degrees). Steering: right is positive. Tilt: up is positive.
bool filterStarted = false;
float steerAccelDeg = 0;   // from the accelerometer only (noisy)
float tiltAccelDeg = 0;
float steerFusedDeg = 0;   // after the complementary filter
float tiltFusedDeg = 0;
float steerDeg = 0;        // after the extra low-pass (used for events)
float tiltDeg = 0;

unsigned long lastSampleMicros = 0;
unsigned long lastDebugPrintMs = 0;

bool crashFeedbackOn = false;
unsigned long crashFeedbackStartMs = 0;

// Calibration working data
Pose calPose = POSE_NEUTRAL;
CalPhase calPhase = PHASE_WAIT_FOR_STILL;
unsigned long calPhaseStartMs = 0;
unsigned long calStillSinceMs = 0;
Vec3 calAccelSum = { 0, 0, 0 };
Vec3 calGyroSum = { 0, 0, 0 };
long calSampleCount = 0;
Vec3 calBias = { 0, 0, 0 };            // gyro bias found in the NEUTRAL pose
Vec3 calGyroTravel = { 0, 0, 0 };      // gyro added up since the last pose
Vec3 poseAccel[POSE_COUNT];            // average accel in each pose
Vec3 poseGyroTravel[POSE_COUNT];       // gyro travel on the way to each pose

// Serial command buffer
char inputLine[260];
int inputLength = 0;

// =====================================================================
//  SMALL VECTOR MATH HELPERS
// =====================================================================

Vec3 vecAdd(Vec3 a, Vec3 b)      { return { a.x + b.x, a.y + b.y, a.z + b.z }; }
Vec3 vecSub(Vec3 a, Vec3 b)      { return { a.x - b.x, a.y - b.y, a.z - b.z }; }
Vec3 vecScale(Vec3 a, float k)   { return { a.x * k, a.y * k, a.z * k }; }
float vecDot(Vec3 a, Vec3 b)     { return a.x * b.x + a.y * b.y + a.z * b.z; }
float vecLength(Vec3 a)          { return sqrtf(vecDot(a, a)); }

Vec3 vecCross(Vec3 a, Vec3 b) {
  return { a.y * b.z - a.z * b.y,
           a.z * b.x - a.x * b.z,
           a.x * b.y - a.y * b.x };
}

// Same direction, length 1. (Returns the input if it is almost zero.)
Vec3 vecUnit(Vec3 a) {
  float len = vecLength(a);
  if (len < 0.000001f) {
    return a;
  }
  return vecScale(a, 1.0f / len);
}

float toDegrees(float rad) { return rad * 57.29578f; }
float toRadians(float deg) { return deg / 57.29578f; }

// Angle between two directions, in degrees.
float angleBetweenDeg(Vec3 a, Vec3 b) {
  float c = vecDot(vecUnit(a), vecUnit(b));
  c = constrain(c, -1.0f, 1.0f);
  return toDegrees(acosf(c));
}

// =====================================================================
//  ANGLES FROM THE ACCELEROMETER
//
//  When the wheel is not accelerating, the accelerometer measures gravity.
//  We look at that gravity direction in the wheel's own axes:
//    axisUp    = where gravity reading pointed in NEUTRAL (in the wheel plane)
//    axisSide  = sideways in the wheel plane
//    axisWheel = out of the wheel face (the axis you steer around)
// =====================================================================

// Steering angle: how far gravity has rotated inside the wheel plane.
// 0 in NEUTRAL, positive when turned right.
float steerFromAccel(Vec3 accel) {
  return toDegrees(atan2f(vecDot(accel, axisSide), vecDot(accel, cal.axisUp)));
}

// Raw tilt angle: how much gravity leans out of the wheel plane.
float rawTiltFromAccel(Vec3 accel) {
  float len = vecLength(accel);
  if (len < 0.01f) {
    return 0;
  }
  float ratio = constrain(vecDot(accel, cal.axisWheel) / len, -1.0f, 1.0f);
  return toDegrees(asinf(ratio));
}

// Tilt as the game uses it: 0 in NEUTRAL, positive = the JUMP direction,
// negative = the DUCK direction. Which way is which comes from the
// calibration poses: JUMP = top toward the player, DUCK = top away.
float tiltFromAccel(Vec3 accel) {
  return tiltDirection * (rawTiltFromAccel(accel) - cal.tiltNeutralDeg);
}

// =====================================================================
//  THRESHOLDS  (computed from the calibration, not typed by hand)
// =====================================================================

void setupTrigger(TwoWayTrigger &t, float positiveFull, float negativeFull) {
  t.positiveTrigger = TRIGGER_FRACTION * positiveFull;
  t.positiveRelease = RELEASE_FRACTION * positiveFull;
  t.negativeTrigger = TRIGGER_FRACTION * negativeFull;
  t.negativeRelease = RELEASE_FRACTION * negativeFull;
  t.heldDirection = 0;
}

// Call this every time 'cal' changes.
void applyCalibration() {
  cal.axisWheel = vecUnit(cal.axisWheel);
  cal.axisUp = vecUnit(cal.axisUp);
  axisSide = vecCross(cal.axisWheel, cal.axisUp);

  tiltDirection = (cal.tiltUpDeg >= cal.tiltNeutralDeg) ? 1.0f : -1.0f;
  float tiltUpRange = fabsf(cal.tiltUpDeg - cal.tiltNeutralDeg);
  float tiltDownRange = fabsf(cal.tiltDownDeg - cal.tiltNeutralDeg);

  setupTrigger(steerTrigger, cal.steerRightDeg, cal.steerLeftDeg);
  setupTrigger(tiltTrigger, tiltUpRange, -tiltDownRange);

  filterStarted = false;   // restart the filters with the new axes
}

// If the angle is already outside the release band, mark the trigger as
// "held" so it waits for a return to center before it can fire.
void holdUntilCentered(TwoWayTrigger &t, float angle) {
  t.heldDirection = 0;
  if (angle > t.positiveRelease) t.heldDirection = 1;
  if (angle < t.negativeRelease) t.heldDirection = -1;
}

// =====================================================================
//  PRINTING THE CALIBRATION
// =====================================================================

void calibrationToArray(float values[]) {
  values[0] = cal.gyroBias.x;   values[1] = cal.gyroBias.y;   values[2] = cal.gyroBias.z;
  values[3] = cal.axisWheel.x;  values[4] = cal.axisWheel.y;  values[5] = cal.axisWheel.z;
  values[6] = cal.axisUp.x;     values[7] = cal.axisUp.y;     values[8] = cal.axisUp.z;
  values[9] = cal.steerLeftDeg;
  values[10] = cal.steerRightDeg;
  values[11] = cal.tiltNeutralDeg;
  values[12] = cal.tiltUpDeg;
  values[13] = cal.tiltDownDeg;
  values[14] = cal.steerGyroSign;
  values[15] = cal.tiltGyroSign;
}

void calibrationFromArray(const float values[]) {
  cal.gyroBias  = { values[0], values[1], values[2] };
  cal.axisWheel = { values[3], values[4], values[5] };
  cal.axisUp    = { values[6], values[7], values[8] };
  cal.steerLeftDeg = values[9];
  cal.steerRightDeg = values[10];
  cal.tiltNeutralDeg = values[11];
  cal.tiltUpDeg = values[12];
  cal.tiltDownDeg = values[13];
  cal.steerGyroSign = (values[14] >= 0) ? 1.0f : -1.0f;
  cal.tiltGyroSign = (values[15] >= 0) ? 1.0f : -1.0f;
}

void printLabelValue(const char *label, float value) {
  Serial.print("#   ");
  Serial.print(label);
  Serial.println(value, 2);
}

void printVecForCode(Vec3 v, const char *comment) {
  Serial.print("#   { ");
  Serial.print(v.x, 4); Serial.print("f, ");
  Serial.print(v.y, 4); Serial.print("f, ");
  Serial.print(v.z, 4); Serial.print("f },   // ");
  Serial.println(comment);
}

void printFloatForCode(float value, const char *comment, bool isLast) {
  Serial.print("#   ");
  Serial.print(value, 4);
  Serial.print(isLast ? "f    // " : "f,   // ");
  Serial.println(comment);
}

void printCalibration() {
  float values[CAL_VALUE_COUNT];
  calibrationToArray(values);

  Serial.println("# ---------------- CALIBRATION VALUES ----------------");
  Serial.println("# Angles for the report (degrees):");
  printLabelValue("steer left pose      = ", cal.steerLeftDeg);
  printLabelValue("steer right pose     = ", cal.steerRightDeg);
  printLabelValue("tilt up pose         = ", tiltDirection * (cal.tiltUpDeg - cal.tiltNeutralDeg));
  printLabelValue("tilt down pose       = ", tiltDirection * (cal.tiltDownDeg - cal.tiltNeutralDeg));
  Serial.println("# Thresholds computed from them (degrees):");
  printLabelValue("RIGHT trigger        = ", steerTrigger.positiveTrigger);
  printLabelValue("RIGHT release        = ", steerTrigger.positiveRelease);
  printLabelValue("LEFT trigger         = ", steerTrigger.negativeTrigger);
  printLabelValue("LEFT release         = ", steerTrigger.negativeRelease);
  printLabelValue("JUMP trigger         = ", tiltTrigger.positiveTrigger);
  printLabelValue("JUMP release         = ", tiltTrigger.positiveRelease);
  printLabelValue("DUCK trigger         = ", tiltTrigger.negativeTrigger);
  printLabelValue("DUCK release         = ", tiltTrigger.negativeRelease);

  Serial.println("# To load these later, paste this line into the Serial Monitor:");
  Serial.print("# L");
  for (int i = 0; i < CAL_VALUE_COUNT; i++) {
    Serial.print(",");
    Serial.print(values[i], 4);
  }
  Serial.println();

  Serial.println("# Or paste this into the sketch (without the '#') and set");
  Serial.println("# USE_SAVED_CALIBRATION to 1:");
  Serial.println("# const Calibration SAVED_CALIBRATION = {");
  printVecForCode(cal.gyroBias, "gyroBias");
  printVecForCode(cal.axisWheel, "axisWheel");
  printVecForCode(cal.axisUp, "axisUp");
  printFloatForCode(cal.steerLeftDeg, "steerLeftDeg", false);
  printFloatForCode(cal.steerRightDeg, "steerRightDeg", false);
  printFloatForCode(cal.tiltNeutralDeg, "tiltNeutralDeg", false);
  printFloatForCode(cal.tiltUpDeg, "tiltUpDeg", false);
  printFloatForCode(cal.tiltDownDeg, "tiltDownDeg", false);
  printFloatForCode(cal.steerGyroSign, "steerGyroSign", false);
  printFloatForCode(cal.tiltGyroSign, "tiltGyroSign", true);
  Serial.println("# };");
  Serial.println("# ----------------------------------------------------");
}

// =====================================================================
//  GUIDED CALIBRATION  (a small state machine, no delay() calls)
//
//  For each pose:  print a prompt -> wait until the wheel is in a new
//  pose and still -> average the sensor for CAL_AVERAGE_MS -> next pose.
// =====================================================================

const char *posePrompt(Pose pose) {
  switch (pose) {
    case POSE_NEUTRAL: return "Hold the wheel in the NEUTRAL position (centered, as you play)";
    case POSE_LEFT:    return "Turn the wheel LEFT as far as you would in the game, and hold";
    case POSE_RIGHT:   return "Turn the wheel RIGHT as far as you would in the game, and hold";
    case POSE_UP:      return "Center the wheel, then tilt the TOP TOWARD you (jump), and hold";
    case POSE_DOWN:    return "Now tilt the TOP AWAY from you (duck), and hold";
    default:           return "";
  }
}

void beginPose() {
  Serial.print("# Step ");
  Serial.print((int)calPose + 1);
  Serial.print(" of ");
  Serial.print((int)POSE_COUNT);
  Serial.print(": ");
  Serial.println(posePrompt(calPose));

  calPhase = PHASE_WAIT_FOR_STILL;
  calPhaseStartMs = millis();
  calStillSinceMs = millis();
  calGyroTravel = { 0, 0, 0 };
}

void startCalibration() {
  autoCalibratePending = false;          // it is starting now
  Serial.println("# ===== CALIBRATION START =====");
  Serial.println("# Keep each pose still until you see 'captured'.");
  mode = MODE_CALIBRATING;
  calPose = POSE_NEUTRAL;
  calBias = { 0, 0, 0 };
  beginPose();
}

// Still = not rotating, and the accelerometer reads close to 1 g.
bool isStill(Vec3 accel, Vec3 gyro) {
  bool notRotating = vecLength(gyro) < CAL_STILL_GYRO_DPS;
  bool onlyGravity = fabsf(vecLength(accel) - 1.0f) < CAL_STILL_ACCEL_G;
  return notRotating && onlyGravity;
}

void calibrationFailed(const char *reason) {
  Serial.print("# CALIBRATION FAILED: ");
  Serial.println(reason);
  Serial.println("# Starting again.");
  startCalibration();
}

// Stop calibrating (or skip it before it starts) and run with the last good
// calibration. If there is none since power-up, use SAVED_CALIBRATION.
// Called by the 's' command and by holding the S3 button during a calibration.
// The game reads the "CALIBRATION SKIPPED" line as "calibration finished".
void skipCalibration() {
  autoCalibratePending = false;
  bool hadGood = haveGoodCal;
  cal = hadGood ? lastGoodCal : SAVED_CALIBRATION;
  applyCalibration();
  mode = MODE_RUNNING;
  printCalibration();                    // the game reads the trigger angles from this
  if (hadGood) {
    Serial.println("# ===== CALIBRATION SKIPPED. Using the last calibration. Running. =====");
  } else {
    Serial.println("# ===== CALIBRATION SKIPPED. Using SAVED_CALIBRATION. Running. =====");
  }
}

// Decide if the gyro counts in the same direction as the accel angle.
// travelDeg  = how far the gyro says we rotated between two poses
// changeDeg  = how far the accel angle changed between the same poses
float chooseGyroSign(float travelDeg, float changeDeg, const char *name) {
  if (fabsf(travelDeg) < 0.3f * fabsf(changeDeg)) {
    Serial.print("# WARNING: gyro saw too little rotation for ");
    Serial.print(name);
    Serial.println(". Sign may be wrong. Check with debug mode.");
  }
  return (travelDeg * changeDeg >= 0) ? 1.0f : -1.0f;
}

// All five poses are captured. Turn them into axes, angles and signs.
void finishCalibration() {
  Vec3 gNeutral = vecUnit(poseAccel[POSE_NEUTRAL]);
  Vec3 gLeft = vecUnit(poseAccel[POSE_LEFT]);
  Vec3 gRight = vecUnit(poseAccel[POSE_RIGHT]);

  // 1) Steering axis. Turning the wheel rotates gravity around the wheel
  //    axis, so the wheel axis is at 90 degrees to the gravity readings.
  //    The cross product gives exactly that direction. We use two of them,
  //    LEFT x NEUTRAL and NEUTRAL x RIGHT, and add them. (LEFT x RIGHT alone
  //    fails when the wheel is turned about 90 degrees each way, because
  //    LEFT and RIGHT then point in opposite directions.)
  //    Because of this order, "right" comes out positive.
  Vec3 wheelAxis = vecAdd(vecCross(gLeft, gNeutral), vecCross(gNeutral, gRight));
  if (vecLength(wheelAxis) < 0.3f) {
    calibrationFailed("LEFT/RIGHT turns were too small.");
    return;
  }
  wheelAxis = vecUnit(wheelAxis);

  // 2) "Up" axis = the NEUTRAL gravity reading, with any part along the
  //    wheel axis removed so it lies exactly in the wheel plane.
  Vec3 upAxis = vecSub(gNeutral, vecScale(wheelAxis, vecDot(gNeutral, wheelAxis)));
  if (vecLength(upAxis) < 0.3f) {
    calibrationFailed("Wheel looked like it was lying flat in NEUTRAL.");
    return;
  }

  cal.gyroBias = calBias;
  cal.axisWheel = wheelAxis;
  cal.axisUp = vecUnit(upAxis);
  axisSide = vecCross(cal.axisWheel, cal.axisUp);

  // 3) Angles of each pose, using the axes we just found.
  cal.steerLeftDeg = steerFromAccel(poseAccel[POSE_LEFT]);
  cal.steerRightDeg = steerFromAccel(poseAccel[POSE_RIGHT]);
  cal.tiltNeutralDeg = rawTiltFromAccel(poseAccel[POSE_NEUTRAL]);
  cal.tiltUpDeg = rawTiltFromAccel(poseAccel[POSE_UP]);
  cal.tiltDownDeg = rawTiltFromAccel(poseAccel[POSE_DOWN]);

  // 4) Check the poses are usable.
  float upChange = cal.tiltUpDeg - cal.tiltNeutralDeg;
  float downChange = cal.tiltDownDeg - cal.tiltNeutralDeg;
  if (cal.steerRightDeg < CAL_MIN_RANGE_DEG || cal.steerLeftDeg > -CAL_MIN_RANGE_DEG) {
    calibrationFailed("LEFT/RIGHT turn was too small, or NEUTRAL was not centered.");
    return;
  }
  if (upChange * downChange >= 0) {
    calibrationFailed("TILT UP and TILT DOWN were on the same side of NEUTRAL.");
    return;
  }
  if (fabsf(upChange) < CAL_MIN_RANGE_DEG || fabsf(downChange) < CAL_MIN_RANGE_DEG) {
    calibrationFailed("TILT UP or TILT DOWN was too small.");
    return;
  }

  // 5) Gyro direction. We added up the gyro while you moved LEFT -> RIGHT
  //    and UP -> DOWN. Compare that with how the accel angle changed.
  //    If they disagree, the sign is -1 and we flip the gyro later.
  float steerTravel = vecDot(poseGyroTravel[POSE_RIGHT], cal.axisWheel);
  float tiltTravel = vecDot(poseGyroTravel[POSE_DOWN], axisSide);
  cal.steerGyroSign = chooseGyroSign(steerTravel, cal.steerRightDeg - cal.steerLeftDeg, "steering");
  cal.tiltGyroSign = chooseGyroSign(tiltTravel, cal.tiltDownDeg - cal.tiltUpDeg, "tilt");

  applyCalibration();
  lastGoodCal = cal;                     // keep a copy (skipping later goes back to it)
  haveGoodCal = true;
  printCalibration();
  Serial.println("# ===== CALIBRATION DONE. Running. =====");
  mode = MODE_RUNNING;
}

void finishPose() {
  float scale = 1.0f / (float)calSampleCount;
  poseAccel[calPose] = vecScale(calAccelSum, scale);
  poseGyroTravel[calPose] = calGyroTravel;

  // Gyro bias: the average gyro reading while the wheel is still.
  // A perfect gyro would read 0 here. We measure it once, in NEUTRAL.
  if (calPose == POSE_NEUTRAL) {
    calBias = vecScale(calGyroSum, scale);
  }

  Serial.print("#   captured (");
  Serial.print(calSampleCount);
  Serial.print(" samples). accel avg = ");
  Serial.print(poseAccel[calPose].x, 3); Serial.print(", ");
  Serial.print(poseAccel[calPose].y, 3); Serial.print(", ");
  Serial.println(poseAccel[calPose].z, 3);

  if (calPose == POSE_DOWN) {
    finishCalibration();
    return;
  }
  calPose = (Pose)((int)calPose + 1);
  beginPose();
}

// Called once per IMU sample while calibrating.
void updateCalibration(Vec3 accel, Vec3 gyro, float dt) {
  unsigned long now = millis();
  Vec3 gyroNoBias = vecSub(gyro, calBias);

  // Keep adding up rotation so we can find the gyro direction later.
  calGyroTravel = vecAdd(calGyroTravel, vecScale(gyroNoBias, dt));

  bool still = isStill(accel, gyroNoBias);
  if (!still) {
    calStillSinceMs = now;
  }

  // Once a second, show what the sensor sees, so you can tell why a pose
  // is not being captured (too much shaking, or the sensor not reading).
  static unsigned long lastStatusMs = 0;
  if (calPhase == PHASE_WAIT_FOR_STILL && now - lastStatusMs >= 1000) {
    lastStatusMs = now;
    Serial.print("#   gyro = ");  Serial.print(vecLength(gyroNoBias), 1);
    Serial.print(" dps, accel = "); Serial.print(vecLength(accel), 2);
    Serial.println(" g");
  }

  if (calPhase == PHASE_WAIT_FOR_STILL) {
    if (now - calPhaseStartMs < CAL_GET_READY_MS) {
      return;                               // give the user time to read
    }
    bool isNewPose = true;
    if (calPose != POSE_NEUTRAL) {
      Vec3 previous = poseAccel[(int)calPose - 1];
      isNewPose = angleBetweenDeg(accel, previous) > CAL_MIN_POSE_CHANGE_DEG;
    }
    if (!isNewPose) {
      calStillSinceMs = now;                // still in the old pose: keep waiting
      return;
    }
    if (now - calStillSinceMs < CAL_STILL_MS) {
      return;                               // not still for long enough yet
    }
    Serial.println("#   hold still... measuring");
    calAccelSum = { 0, 0, 0 };
    calGyroSum = { 0, 0, 0 };
    calSampleCount = 0;
    calPhase = PHASE_AVERAGING;
    calPhaseStartMs = now;
    return;
  }

  // PHASE_AVERAGING
  if (!still) {
    Serial.println("#   moved - measuring this pose again");
    calPhase = PHASE_WAIT_FOR_STILL;
    calPhaseStartMs = now;
    return;
  }
  calAccelSum = vecAdd(calAccelSum, accel);
  calGyroSum = vecAdd(calGyroSum, gyro);
  calSampleCount++;
  if (now - calPhaseStartMs >= CAL_AVERAGE_MS) {
    finishPose();
  }
}

// =====================================================================
//  ANGLE ESTIMATION  (complementary filter + low-pass)
//
//  WHY NOT THE ACCELEROMETER ALONE?
//    The accelerometer only shows the gravity direction when the wheel
//    is not being moved. When the player swings or shakes the wheel, the
//    sensor also feels that movement, so the angle from accel jumps
//    around and can cross a threshold by mistake (a false event).
//
//  WHY NOT THE GYRO ALONE?
//    The gyro measures how fast the wheel turns. Adding it up gives a
//    smooth angle, even in fast moves. But small errors add up too, so
//    the angle slowly drifts away from the truth.
//
//  THE COMPLEMENTARY FILTER uses both:
//      angle = alpha * (old angle + gyro rate * dt)  +  (1 - alpha) * accel angle
//    Short term it follows the gyro (smooth, fast).
//    Long term it is pulled back to the accel angle (no drift).
// =====================================================================

void updateAngles(Vec3 accel, Vec3 gyro, float dt) {
  Vec3 gyroNoBias = vecSub(gyro, cal.gyroBias);

  steerAccelDeg = steerFromAccel(accel);
  tiltAccelDeg = tiltFromAccel(accel);

  if (!filterStarted) {
    // First sample: start everything at the accel angle.
    steerFusedDeg = steerAccelDeg;
    tiltFusedDeg = tiltAccelDeg;
    steerDeg = steerAccelDeg;
    tiltDeg = tiltAccelDeg;
    // If the wheel is already turned or tilted right now (for example it
    // is still in the last calibration pose), do not fire an event for it.
    holdUntilCentered(steerTrigger, steerDeg);
    holdUntilCentered(tiltTrigger, tiltDeg);
    filterStarted = true;
    return;
  }

  // Turning speed around the steering axis.
  float steerRate = cal.steerGyroSign * vecDot(gyroNoBias, cal.axisWheel);

  // Turning speed around the tilt axis. The tilt axis is the level line
  // across the wheel face. In the board's view it rotates as you steer,
  // so we build it from the current steering angle.
  float steerRad = toRadians(steerFusedDeg);
  Vec3 tiltAxis = vecSub(vecScale(axisSide, cosf(steerRad)),
                         vecScale(cal.axisUp, sinf(steerRad)));
  float tiltRate = tiltDirection * cal.tiltGyroSign * vecDot(gyroNoBias, tiltAxis);

  // Step 1: predict the new angle with the gyro.
  float steerPredicted = steerFusedDeg + steerRate * dt;
  float tiltPredicted = tiltFusedDeg + tiltRate * dt;

  // Step 2: pull it gently toward the accel angle (only if accel looks
  // like plain gravity, about 1 g).
  float accelSize = vecLength(accel);
  bool accelLooksGood = (accelSize > ACCEL_TRUST_MIN_G) && (accelSize < ACCEL_TRUST_MAX_G);
  if (accelLooksGood) {
    float alpha = COMP_FILTER_TAU_S / (COMP_FILTER_TAU_S + dt);
    steerFusedDeg = alpha * steerPredicted + (1.0f - alpha) * steerAccelDeg;
    tiltFusedDeg = alpha * tiltPredicted + (1.0f - alpha) * tiltAccelDeg;
  } else {
    steerFusedDeg = steerPredicted;
    tiltFusedDeg = tiltPredicted;
  }

  // Step 3: extra low-pass filter to remove small jitter.
  float beta = dt / (SMOOTH_TAU_S + dt);
  steerDeg += beta * (steerFusedDeg - steerDeg);
  tiltDeg += beta * (tiltFusedDeg - tiltDeg);
}

// =====================================================================
//  EVENTS
// =====================================================================

// Send one event to the PC. 'key' is only used in USB keyboard mode
// (use 0 for events that have no key, like START/PAUSE/END).
void sendEvent(const char *name, char key) {
  Serial.println(name);
#if USE_USB_KEYBOARD
  if (key != 0) {
    Keyboard.key_code(key);   // one quick press and release
  }
#else
  (void)key;
#endif
}

// Returns +1 or -1 at the moment an event should fire, otherwise 0.
// After an event, the angle must come back inside the release point
// before a new event can fire (hysteresis). There is also a cooldown.
int updateTrigger(TwoWayTrigger &t, float angle, unsigned long now) {
  if (t.heldDirection == 1) {
    if (angle < t.positiveRelease) t.heldDirection = 0;
    return 0;
  }
  if (t.heldDirection == -1) {
    if (angle > t.negativeRelease) t.heldDirection = 0;
    return 0;
  }
  if (now - t.lastEventMs < EVENT_COOLDOWN_MS) {
    return 0;
  }
  if (angle > t.positiveTrigger) {
    t.heldDirection = 1;
    t.lastEventMs = now;
    return 1;
  }
  if (angle < t.negativeTrigger) {
    t.heldDirection = -1;
    t.lastEventMs = now;
    return -1;
  }
  return 0;
}

void detectEvents() {
  unsigned long now = millis();

  int steerEvent = updateTrigger(steerTrigger, steerDeg, now);
  if (steerEvent == 1)  sendEvent("RIGHT", KEY_FOR_RIGHT);
  if (steerEvent == -1) sendEvent("LEFT", KEY_FOR_LEFT);

#if USE_TILT_FOR_JUMP_DUCK
  int tiltEvent = updateTrigger(tiltTrigger, tiltDeg, now);
  if (tiltEvent == 1)  sendEvent("JUMP", KEY_FOR_JUMP);
  if (tiltEvent == -1) sendEvent("DUCK", KEY_FOR_DUCK);
#endif
}

// =====================================================================
//  BUTTONS  (Module 1 touch panel, S1 to S9)
//
//  The 9 touch-panel buttons are one resistor network that feeds A0.
//  Each button pulls A0 to a different voltage (numbers from the class
//  firmware ee105_board.ino, "circuits" command). With no button pressed,
//  A0 is floating and the readings jump around, so a press is a reading
//  that stays steady.
//
//  The selector S10 must be on Module 1 (and the J7/J8 caps on the
//  Module 1 end). The selector is read on A7; if it is not on Module 1
//  the buttons are ignored, so a dead A0 never looks like a press.
//
//  Change what each button does in BUTTON_ACTION below. Every press also
//  prints "# button S5 -> SELECT" so you can check which one is which
//  (the game ignores '#' lines).
//
//  Layout with the board held upright. The panel is numbered DOWN THE
//  COLUMNS (top row is S1 S4 S7), so the arrows are:
//      S1 (off)         S4 UP/JUMP     S7 PAUSE (hold)
//      S2 LEFT          S5 SELECT      S8 RIGHT
//      S3 BACK (hold)   S6 DOWN/DUCK   S9 (off)
//  JUMP/DUCK move up/down in the game menu and jump/duck while playing.
//
//  WHY S1 AND S9 ARE OFF: with no button pressed, A0 is floating. When the
//  board is moved, a floating pin often drifts to 0 V or 3.3 V and stays
//  there, and those are exactly the voltages of S9 and S1. That made "END"
//  and "BACK" fire by themselves. The middle buttons sit at in-between
//  voltages that a floating pin does not hold for long.
//  WHY BACK AND PAUSE ARE HELD: they end or stop a run, so they must be held
//  for HOLD_WINDOWS (0.4 s). A short blip can never end or pause a run.
//
//  While the board is calibrating, the buttons send nothing. Holding S3
//  (CAL_SKIP_BUTTON) for about a second skips the calibration (skipCalibration()).
//  The game calibrates once when it starts, so there is no "calibrate" button.
// =====================================================================
#define USE_BUTTONS 1

const char *BUTTON_ACTION[9] = {     // by S number (S1 first)
  "",      "LEFT",   "BACK",     // S1 (off) S2 S3    = left column
  "JUMP",  "SELECT", "DUCK",     // S4 S5 S6          = middle column
  "PAUSE", "RIGHT",  ""          // S7 S8 S9 (off)    = right column
};
// A real press sits right on its node voltage. Readings further than this
// from every node are "no button" (a floating A0 passing through).
const int NODE_TOLERANCE = 12;                  // about 40 mV
const int HOLD_WINDOWS = 20;                    // BACK and PAUSE: held 20 x 20 ms = 0.4 s

// Node voltages as 10-bit codes, sorted low to high (from ee105_board.ino).
const int  BUTTON_CODE[9] = {   0,  249,  368,  420,  512,  604,  656,  775, 1023 };
const int  BUTTON_NUM[9]  = {   9,    6,    3,    8,    5,    2,    7,    4,    1 };   // S number for each code

const int BUTTON_PIN = A0;
const int SELECTOR_PIN = A7;
const float SELECTOR_MODULE1_MIN_V = 1.4f;     // Module 1 measured 1.8 to 1.9 V; varies by board
const float SELECTOR_MODULE1_MAX_V = 2.4f;
const int STEADY_COUNTS = 14;                   // max spread of a held button in one window (about 45 mV)
const unsigned long BUTTON_SAMPLE_US = 2000;    // one reading every 2 ms
const int SAMPLES_PER_WINDOW = 10;              // 10 x 2 ms = 20 ms (longer than one 60 Hz period)
const int WINDOWS_TO_PRESS = 4;                 // same button in 4 windows in a row (80 ms) = pressed
const int WINDOWS_TO_RELEASE = 3;               // no button in 3 windows in a row = released

// Window state (no delay(): the IMU keeps running while we read buttons).
unsigned long lastButtonSampleUs = 0;
int windowCount = 0, windowMin = 1023, windowMax = 0;
long windowSum = 0;
int candidateButton = 0, candidateWindows = 0;   // 0 = none, 1..9 = S number
int heldButton = 0;                              // button already sent, waiting for release
bool holdActionSent = false;                     // BACK / PAUSE: already sent for this hold
bool selectorOnModule1 = false;
unsigned long lastSelectorCheckMs = 0;

// Which S button a steady reading belongs to: the nearest node voltage, but
// only if the reading is really close to it. Otherwise 0 (no button).
// Buttons with no action (S1, S9) also count as "no button".
int buttonFromCode(float code) {
  int k = 0;
  while (k < 8 && code > (BUTTON_CODE[k] + BUTTON_CODE[k + 1]) / 2.0f) k++;
  if (fabsf(code - BUTTON_CODE[k]) > NODE_TOLERANCE) return 0;
  int s = BUTTON_NUM[k];
  if (BUTTON_ACTION[s - 1][0] == 0) return 0;
  return s;
}

bool needsHold(const char *action) {
  return strcmp(action, "BACK") == 0 || strcmp(action, "PAUSE") == 0;
}

void sendButton(const char *action) {
  // "BTN " tells the game this came from a button, not from moving the wheel.
  Serial.print("# button -> ");
  Serial.println(action);
  Serial.print("BTN ");
  Serial.println(action);
}

void checkSelector() {
  unsigned long now = millis();
  if (now - lastSelectorCheckMs < 500 && lastSelectorCheckMs != 0) return;   // twice a second is plenty
  lastSelectorCheckMs = now;
  float volts = analogRead(SELECTOR_PIN) * (3.3f / 1023.0f);
  bool onModule1 = volts > SELECTOR_MODULE1_MIN_V && volts < SELECTOR_MODULE1_MAX_V;
  // Reading another pin can leave the next A0 reading a little off, which would
  // spoil this 20 ms window (and restart the S3 hold-to-skip count). So read A0
  // once and throw it away, and start a fresh window. A dropped window does not
  // count as "pressed" or "released".
  analogRead(BUTTON_PIN);
  windowCount = 0;
  if (onModule1 != selectorOnModule1) {
    selectorOnModule1 = onModule1;
    Serial.println(onModule1 ? "# buttons on (selector on Module 1)" : "# buttons off (selector not on Module 1)");
  }
}

void finishWindow() {
  bool steady = (windowMax - windowMin) <= STEADY_COUNTS;
  int seen = steady ? buttonFromCode(windowSum / (float)SAMPLES_PER_WINDOW) : 0;

  if (seen == candidateButton) {
    if (candidateWindows < 100) candidateWindows++;
  } else {
    candidateButton = seen;
    candidateWindows = 1;
  }

  // Released: no button for a few windows in a row.
  if (heldButton != 0 && candidateButton == 0 && candidateWindows >= WINDOWS_TO_RELEASE) {
    heldButton = 0;
  }
  // Calibrating, and the skip button has been held long enough: skip (once per hold).
  if (mode == MODE_CALIBRATING && heldButton == CAL_SKIP_BUTTON &&
      candidateButton == CAL_SKIP_BUTTON && candidateWindows == CAL_SKIP_HOLD_WINDOWS) {
    Serial.println("# button S3 held -> skip calibration");
    skipCalibration();                       // the button stays "held", so no BACK is sent after
    return;
  }
  // Pressed: the same button for a few windows, and nothing held right now.
  if (heldButton == 0 && candidateButton != 0 && candidateWindows >= WINDOWS_TO_PRESS) {
    heldButton = candidateButton;
    holdActionSent = false;
    const char *action = BUTTON_ACTION[heldButton - 1];
    Serial.print("# button S");
    Serial.print(heldButton);
    if (mode == MODE_CALIBRATING) {
      // While calibrating the buttons send nothing. Holding S3 skips (see above).
      if (heldButton == CAL_SKIP_BUTTON) {
        Serial.println(" (keep holding to skip the calibration)");
      } else {
        Serial.println(" (ignored while calibrating)");
      }
      holdActionSent = true;                   // nothing more for this press
      return;
    }
    if (needsHold(action)) {
      Serial.println(" (hold to send it)");    // sent below once it is held long enough
    } else {
      Serial.println("");
      sendButton(action);
      holdActionSent = true;
    }
  }
  // BACK / PAUSE: still held after HOLD_WINDOWS -> send it once.
  if (heldButton != 0 && !holdActionSent && mode == MODE_RUNNING &&
      candidateButton == heldButton && candidateWindows >= HOLD_WINDOWS) {
    sendButton(BUTTON_ACTION[heldButton - 1]);
    holdActionSent = true;
  }
}

void readButtons() {
#if USE_BUTTONS
  checkSelector();
  if (!selectorOnModule1) {
    heldButton = 0;
    candidateButton = 0;
    windowCount = 0;
    return;
  }

  unsigned long nowUs = micros();
  if (nowUs - lastButtonSampleUs < BUTTON_SAMPLE_US) return;
  lastButtonSampleUs = nowUs;

  int v = analogRead(BUTTON_PIN);
  if (windowCount == 0) { windowMin = 1023; windowMax = 0; windowSum = 0; }
  if (v < windowMin) windowMin = v;
  if (v > windowMax) windowMax = v;
  windowSum += v;
  windowCount++;

  if (windowCount >= SAMPLES_PER_WINDOW) {
    finishWindow();
    windowCount = 0;
  }
#endif
}

// =====================================================================
//  CRASH FEEDBACK  (non-blocking: turned on, then off after a while)
// =====================================================================

// The RGB LED on the Nano 33 BLE is "active low": LOW = on, HIGH = off.
void setCrashOutputs(bool on) {
#ifdef LEDR
  digitalWrite(LEDR, on ? LOW : HIGH);
#endif
}

void setupCrashOutputs() {
#ifdef LEDR
  pinMode(LEDR, OUTPUT);
#endif
  setCrashOutputs(false);
}

void startCrashFeedback() {
  crashFeedbackOn = true;
  crashFeedbackStartMs = millis();
  setCrashOutputs(true);
}

void updateCrashFeedback() {
  if (crashFeedbackOn && millis() - crashFeedbackStartMs >= CRASH_FEEDBACK_MS) {
    crashFeedbackOn = false;
    setCrashOutputs(false);
  }
}

// =====================================================================
//  DEBUG OUTPUT  (for the Arduino Serial Plotter)
// =====================================================================

void printDebugIfDue() {
  if (!debugOn) {
    return;
  }
  unsigned long now = millis();
  if (now - lastDebugPrintMs < DEBUG_PRINT_MS) {
    return;
  }
  lastDebugPrintMs = now;

  // Raw (accel only) and filtered angles, comma separated, in degrees.
  Serial.print("steerRaw:");  Serial.print(steerAccelDeg, 1);
  Serial.print(",steer:");    Serial.print(steerDeg, 1);
  Serial.print(",tiltRaw:");  Serial.print(tiltAccelDeg, 1);
  Serial.print(",tilt:");     Serial.println(tiltDeg, 1);
}

// =====================================================================
//  SERIAL COMMANDS
// =====================================================================

// Handles a line like:  L,0.1,0.2,...   (16 numbers after the L)
void loadCalibrationLine(char *line) {
  float values[CAL_VALUE_COUNT];
  int count = 0;

  char *token = strtok(line, ",");          // first token is the "L"
  token = strtok(NULL, ",");
  while (token != NULL && count < CAL_VALUE_COUNT) {
    values[count] = (float)atof(token);
    count++;
    token = strtok(NULL, ",");
  }

  if (count != CAL_VALUE_COUNT) {
    Serial.println("# Load failed: expected 16 numbers after L");
    return;
  }
  calibrationFromArray(values);
  applyCalibration();
  lastGoodCal = cal;
  haveGoodCal = true;
  mode = MODE_RUNNING;
  Serial.println("# Calibration loaded.");
  printCalibration();
}

// Answer to 'h' (the game says hello when it opens the port).
void printHello() {
  Serial.print("# Wheel controller ready. Mode: ");
  Serial.println(mode == MODE_CALIBRATING ? "calibrating" : "running");
}

void handleCommandLine(char *line) {
  // Skip a leading '#' or spaces so a copied "# L,..." line also works.
  while (*line == '#' || *line == ' ') {
    line++;
  }
  char command = line[0];
  if (command == 0) {
    return;
  }
  // Someone is talking to the board (the game or a person), so do not
  // start a calibration by itself. 'c' below still starts one.
  autoCalibratePending = false;

  if (command == 'c' || command == 'C') {
    startCalibration();
  } else if (command == 's' || command == 'S') {
    skipCalibration();
  } else if (command == 'h' || command == 'H') {
    printHello();
  } else if (command == 'd' || command == 'D') {
    debugOn = !debugOn;
    Serial.println(debugOn ? "# Debug ON" : "# Debug OFF");
  } else if (command == 'p' || command == 'P') {
    printCalibration();
  } else if (command == 'L' || command == 'l') {
    loadCalibrationLine(line);
  } else if (command == 'x' || command == 'X') {
    startCrashFeedback();
  } else if (command == 'r' || command == 'R') {
    // Re-center: the game sends this when a run starts. A turn or tilt that is
    // already held does not count until the wheel comes back to the middle.
    holdUntilCentered(steerTrigger, steerDeg);
    holdUntilCentered(tiltTrigger, tiltDeg);
  }
}

// Collect characters until the end of a line, then run the command.
// Reads only what is already waiting, so it never blocks.
void handleSerialInput() {
  while (Serial.available() > 0) {
    char c = (char)Serial.read();
    if (c == '\n' || c == '\r') {
      if (inputLength > 0) {
        inputLine[inputLength] = '\0';
        handleCommandLine(inputLine);
        inputLength = 0;
      }
    } else if (inputLength < (int)sizeof(inputLine) - 1) {
      inputLine[inputLength] = c;
      inputLength++;
    }
  }
}

// =====================================================================
//  IMU READING
// =====================================================================

// Returns true when a new accelerometer sample was read. The gyro is read
// whenever it has new data, and its latest value is used with each sample.
Vec3 latestGyro = { 0, 0, 0 };

bool readImu(Vec3 &accel, Vec3 &gyro) {
  if (IMU.gyroscopeAvailable()) {
    IMU.readGyroscope(latestGyro.x, latestGyro.y, latestGyro.z);   // degrees per second
  }
  if (!IMU.accelerationAvailable()) {
    return false;
  }
  IMU.readAcceleration(accel.x, accel.y, accel.z);   // in g
  gyro = latestGyro;
  return true;
}

// Time since the previous sample, in seconds.
float secondsSinceLastSample() {
  unsigned long nowMicros = micros();
  float dt = (float)(nowMicros - lastSampleMicros) / 1000000.0f;
  lastSampleMicros = nowMicros;
  if (dt > MAX_SAMPLE_DT_S) {
    dt = MAX_SAMPLE_DT_S;
  }
  return dt;
}

// =====================================================================
//  SETUP AND LOOP
// =====================================================================

void setup() {
  Serial.begin(SERIAL_BAUD);
  setupCrashOutputs();
  analogReadResolution(10);       // 0 to 1023, the same scale as the button voltages

#if USE_SAVED_CALIBRATION
  // Saved values: do not wait long, the game may open the port later.
  while (!Serial && millis() < 3000) { }
#else
  // Calibration needs a person reading the prompts, so wait until the
  // game (or the Serial Monitor) opens the port. The game shows the steps.
  while (!Serial) { }
#endif

  if (!IMU.begin()) {
    while (true) {
      Serial.println("# ERROR: IMU.begin() failed");
      delay(1000);
    }
  }
  Serial.println("# Wheel controller ready. Commands: c = calibrate, s = skip, d = debug, p = print, x = crash test");

  lastSampleMicros = micros();

  // Always start with the saved values, so the wheel and the buttons work
  // right away (and never with empty thresholds).
  cal = SAVED_CALIBRATION;
  applyCalibration();
  mode = MODE_RUNNING;
#if USE_SAVED_CALIBRATION
  lastGoodCal = cal;
  haveGoodCal = true;
  Serial.println("# Using SAVED_CALIBRATION.");
#else
  // Do not calibrate yet: the game sends "c" (or "s") as soon as it opens the
  // port. If nobody sends anything (Serial Monitor), start by itself soon.
  autoCalibratePending = true;
  autoCalibrateFromMs = millis();
  Serial.println("# Waiting for c (calibrate) or s (skip). Calibration starts by itself in a few seconds.");
#endif
}

void loop() {
  handleSerialInput();
  readButtons();
  updateCrashFeedback();

  // USE_SAVED_CALIBRATION 0 and nobody sent a command yet: calibrate now.
  if (autoCalibratePending && millis() - autoCalibrateFromMs >= AUTO_CALIBRATE_DELAY_MS) {
    startCalibration();                 // also clears autoCalibratePending
  }

  Vec3 accel;
  Vec3 gyro;
  if (!readImu(accel, gyro)) {
    return;                       // no new sample yet, nothing else to do
  }
  float dt = secondsSinceLastSample();

  if (mode == MODE_CALIBRATING) {
    updateCalibration(accel, gyro, dt);
    return;
  }

  updateAngles(accel, gyro, dt);
  detectEvents();
  printDebugIfDue();
}
