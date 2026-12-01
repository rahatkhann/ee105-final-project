#include <Arduino_LSM9DS1.h>

// Feature switches (1 = on, 0 = off)
#define USE_TILT_FOR_JUMP_DUCK 1   // 0 = tilt is ignored (buttons do JUMP/DUCK)
#define USE_USB_KEYBOARD       0   // 1 = also press A/D/W/S as a USB keyboard
#define USE_SAVED_CALIBRATION  0
#define DEBUG_ON_AT_BOOT       0   // 1 = start with debug angle printing on

const unsigned long SERIAL_BAUD = 115200;

const float TRIGGER_FRACTION = 0.55f;
const float RELEASE_FRACTION = 0.25f;

// One motion = one event
const unsigned long EVENT_COOLDOWN_MS = 250;  // min time between two events

const float COMP_FILTER_TAU_S = 0.5f;
const float SMOOTH_TAU_S = 0.05f;
const float ACCEL_TRUST_MIN_G = 0.85f;
const float ACCEL_TRUST_MAX_G = 1.15f;

const float MAX_SAMPLE_DT_S = 0.05f;

// Calibration
const unsigned long CAL_GET_READY_MS = 1500;   // time to read the prompt
const unsigned long CAL_STILL_MS     = 600;    // must be still this long first
const unsigned long CAL_AVERAGE_MS   = 1500;   // then average for this long
const float CAL_STILL_GYRO_DPS       = 25.0f;  // "still" = slower than this
const float CAL_STILL_ACCEL_G        = 0.2f;   // "still" = within this of 1 g
const float CAL_MIN_POSE_CHANGE_DEG  = 12.0f;  // new pose must differ this much
const float CAL_MIN_RANGE_DEG        = 10.0f;  // each pose must be this far from neutral
const unsigned long AUTO_CALIBRATE_DELAY_MS = 4000;
const int CAL_SKIP_BUTTON = 3;                 // S3 (BACK, bottom left)
const int CAL_SKIP_HOLD_WINDOWS = 40;          // 40 x 20 ms = 0.8 s

// Debug printing
const unsigned long DEBUG_PRINT_MS = 20;       // 20 ms = 50 lines per second

const unsigned long CRASH_FEEDBACK_MS = 400;

// Keys for the optional USB keyboard mode
const char KEY_FOR_LEFT  = 'a';
const char KEY_FOR_RIGHT = 'd';
const char KEY_FOR_JUMP  = 'w';
const char KEY_FOR_DUCK  = 's';

struct Vec3 {
  float x;
  float y;
  float z;
};

// Everything the calibration produces. 16 numbers in total.
struct Calibration {
  Vec3 gyroBias;
  Vec3 axisWheel;
  Vec3 axisUp;            // direction the accel reads in the NEUTRAL pose
  float steerLeftDeg;
  float steerRightDeg;
  float tiltNeutralDeg;   // raw tilt angle in the NEUTRAL pose
  float tiltUpDeg;        // raw tilt angle in the TILTED UP pose
  float tiltDownDeg;      // raw tilt angle in the TILTED DOWN pose
  float steerGyroSign;
  float tiltGyroSign;     // +1 or -1: same thing for tilt
};
const int CAL_VALUE_COUNT = 16;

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

#if USE_USB_KEYBOARD
#include "PluggableUSBHID.h"
#include "USBKeyboard.h"
USBKeyboard Keyboard;
#endif

Mode mode = MODE_RUNNING;
bool debugOn = (DEBUG_ON_AT_BOOT == 1);

Calibration cal = SAVED_CALIBRATION;
Calibration lastGoodCal = SAVED_CALIBRATION;
bool haveGoodCal = false;
bool autoCalibratePending = false;
unsigned long autoCalibrateFromMs = 0;
Vec3 axisSide = { 1.0f, 0.0f, 0.0f };  // third wheel axis, made from the other two
float tiltDirection = 1.0f;            // +1 or -1 so that "tilt up" is positive

TwoWayTrigger steerTrigger = { 0, 0, 0, 0, 0, 0 };
TwoWayTrigger tiltTrigger  = { 0, 0, 0, 0, 0, 0 };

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

float steerFromAccel(Vec3 accel) {
  return toDegrees(atan2f(vecDot(accel, axisSide), vecDot(accel, cal.axisUp)));
}

float rawTiltFromAccel(Vec3 accel) {
  float len = vecLength(accel);
  if (len < 0.01f) {
    return 0;
  }
  float ratio = constrain(vecDot(accel, cal.axisWheel) / len, -1.0f, 1.0f);
  return toDegrees(asinf(ratio));
}

float tiltFromAccel(Vec3 accel) {
  return tiltDirection * (rawTiltFromAccel(accel) - cal.tiltNeutralDeg);
}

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

void holdUntilCentered(TwoWayTrigger &t, float angle) {
  t.heldDirection = 0;
  if (angle > t.positiveRelease) t.heldDirection = 1;
  if (angle < t.negativeRelease) t.heldDirection = -1;
}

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

float chooseGyroSign(float travelDeg, float changeDeg, const char *name) {
  if (fabsf(travelDeg) < 0.3f * fabsf(changeDeg)) {
    Serial.print("# WARNING: gyro saw too little rotation for ");
    Serial.print(name);
    Serial.println(". Sign may be wrong. Check with debug mode.");
  }
  return (travelDeg * changeDeg >= 0) ? 1.0f : -1.0f;
}

void finishCalibration() {
  Vec3 gNeutral = vecUnit(poseAccel[POSE_NEUTRAL]);
  Vec3 gLeft = vecUnit(poseAccel[POSE_LEFT]);
  Vec3 gRight = vecUnit(poseAccel[POSE_RIGHT]);

  // Steering axis from cross products of the gravity readings.
  Vec3 wheelAxis = vecAdd(vecCross(gLeft, gNeutral), vecCross(gNeutral, gRight));
  if (vecLength(wheelAxis) < 0.3f) {
    calibrationFailed("LEFT/RIGHT turns were too small.");
    return;
  }
  wheelAxis = vecUnit(wheelAxis);

  Vec3 upAxis = vecSub(gNeutral, vecScale(wheelAxis, vecDot(gNeutral, wheelAxis)));
  if (vecLength(upAxis) < 0.3f) {
    calibrationFailed("Wheel looked like it was lying flat in NEUTRAL.");
    return;
  }

  cal.gyroBias = calBias;
  cal.axisWheel = wheelAxis;
  cal.axisUp = vecUnit(upAxis);
  axisSide = vecCross(cal.axisWheel, cal.axisUp);

  // Angles of each pose, using the new axes.
  cal.steerLeftDeg = steerFromAccel(poseAccel[POSE_LEFT]);
  cal.steerRightDeg = steerFromAccel(poseAccel[POSE_RIGHT]);
  cal.tiltNeutralDeg = rawTiltFromAccel(poseAccel[POSE_NEUTRAL]);
  cal.tiltUpDeg = rawTiltFromAccel(poseAccel[POSE_UP]);
  cal.tiltDownDeg = rawTiltFromAccel(poseAccel[POSE_DOWN]);

  // Check the poses are usable.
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

  calGyroTravel = vecAdd(calGyroTravel, vecScale(gyroNoBias, dt));

  bool still = isStill(accel, gyroNoBias);
  if (!still) {
    calStillSinceMs = now;
  }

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
    holdUntilCentered(steerTrigger, steerDeg);
    holdUntilCentered(tiltTrigger, tiltDeg);
    filterStarted = true;
    return;
  }

  // Turning speed around the steering axis.
  float steerRate = cal.steerGyroSign * vecDot(gyroNoBias, cal.axisWheel);

  float steerRad = toRadians(steerFusedDeg);
  Vec3 tiltAxis = vecSub(vecScale(axisSide, cosf(steerRad)),
                         vecScale(cal.axisUp, sinf(steerRad)));
  float tiltRate = tiltDirection * cal.tiltGyroSign * vecDot(gyroNoBias, tiltAxis);

  // Predict the new angle with the gyro.
  float steerPredicted = steerFusedDeg + steerRate * dt;
  float tiltPredicted = tiltFusedDeg + tiltRate * dt;

  // Blend in the accelerometer (complementary filter).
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

  // Low-pass filter to remove small jitter.
  float beta = dt / (SMOOTH_TAU_S + dt);
  steerDeg += beta * (steerFusedDeg - steerDeg);
  tiltDeg += beta * (tiltFusedDeg - tiltDeg);
}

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

#define USE_BUTTONS 1

const char *BUTTON_ACTION[9] = {     // by S number (S1 first)
  "",      "LEFT",   "BACK",     // S1 (off) S2 S3    = left column
  "JUMP",  "SELECT", "DUCK",     // S4 S5 S6          = middle column
  "PAUSE", "RIGHT",  ""          // S7 S8 S9 (off)    = right column
};
const int NODE_TOLERANCE = 12;                  // about 40 mV
const int HOLD_WINDOWS = 20;                    // BACK and PAUSE: held 20 x 20 ms = 0.4 s

const int  BUTTON_CODE[9] = {   0,  249,  368,  420,  512,  604,  656,  775, 1023 };
const int  BUTTON_NUM[9]  = {   9,    6,    3,    8,    5,    2,    7,    4,    1 };   // S number for each code

const int BUTTON_PIN = A0;
const int SELECTOR_PIN = A7;
const float SELECTOR_MODULE1_MIN_V = 1.4f;
const float SELECTOR_MODULE1_MAX_V = 2.4f;
const int STEADY_COUNTS = 14;
const unsigned long BUTTON_SAMPLE_US = 2000;    // one reading every 2 ms
const int SAMPLES_PER_WINDOW = 10;
const int WINDOWS_TO_PRESS = 4;
const int WINDOWS_TO_RELEASE = 3;               // no button in 3 windows in a row = released

unsigned long lastButtonSampleUs = 0;
int windowCount = 0, windowMin = 1023, windowMax = 0;
long windowSum = 0;
int candidateButton = 0, candidateWindows = 0;   // 0 = none, 1..9 = S number
int heldButton = 0;                              // button already sent, waiting for release
bool holdActionSent = false;                     // BACK / PAUSE: already sent for this hold
bool selectorOnModule1 = false;
unsigned long lastSelectorCheckMs = 0;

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
  if (mode == MODE_CALIBRATING && heldButton == CAL_SKIP_BUTTON &&
      candidateButton == CAL_SKIP_BUTTON && candidateWindows == CAL_SKIP_HOLD_WINDOWS) {
    Serial.println("# button S3 held -> skip calibration");
    skipCalibration();
    return;
  }
  if (heldButton == 0 && candidateButton != 0 && candidateWindows >= WINDOWS_TO_PRESS) {
    heldButton = candidateButton;
    holdActionSent = false;
    const char *action = BUTTON_ACTION[heldButton - 1];
    Serial.print("# button S");
    Serial.print(heldButton);
    if (mode == MODE_CALIBRATING) {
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

void printDebugIfDue() {
  if (!debugOn) {
    return;
  }
  unsigned long now = millis();
  if (now - lastDebugPrintMs < DEBUG_PRINT_MS) {
    return;
  }
  lastDebugPrintMs = now;

  Serial.print("steerRaw:");  Serial.print(steerAccelDeg, 1);
  Serial.print(",steer:");    Serial.print(steerDeg, 1);
  Serial.print(",tiltRaw:");  Serial.print(tiltAccelDeg, 1);
  Serial.print(",tilt:");     Serial.println(tiltDeg, 1);
}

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
  while (*line == '#' || *line == ' ') {
    line++;
  }
  char command = line[0];
  if (command == 0) {
    return;
  }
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
    holdUntilCentered(steerTrigger, steerDeg);
    holdUntilCentered(tiltTrigger, tiltDeg);
  }
}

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

void setup() {
  Serial.begin(SERIAL_BAUD);
  setupCrashOutputs();
  analogReadResolution(10);

#if USE_SAVED_CALIBRATION
  while (!Serial && millis() < 3000) { }
#else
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

  cal = SAVED_CALIBRATION;
  applyCalibration();
  mode = MODE_RUNNING;
#if USE_SAVED_CALIBRATION
  lastGoodCal = cal;
  haveGoodCal = true;
  Serial.println("# Using SAVED_CALIBRATION.");
#else
  autoCalibratePending = true;
  autoCalibrateFromMs = millis();
  Serial.println("# Waiting for c (calibrate) or s (skip). Calibration starts by itself in a few seconds.");
#endif
}

void loop() {
  handleSerialInput();
  readButtons();
  updateCrashFeedback();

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
