// CameraFollow.cs
// Smooth chase camera. PlayerController adds this to the main camera at
// runtime, so there is nothing to set up in the Editor.
// It lags a little behind the car, looks ahead toward the lane the car is
// moving to, leans slightly in turns, and can shake (used when you crash).
// It also drifts slowly behind the start menu (and settles back quickly when
// Play starts), widens the view a little at high speed (only when Effects is
// on), and creeps toward the car after a crash.

using UnityEngine;

public class CameraFollow : MonoBehaviour
{
    [Header("Pose (same as GameManager's camera placement)")]
    public Vector3 offset = new Vector3(0f, 5f, -8f);
    public float pitch = 20f;                // looking down, in degrees

    [Header("Follow")]
    public float followX = 0.6f;             // 1 = camera copies the car's x, 0 = never moves sideways
    public float lookAhead = 0.5f;           // moves toward the lane the car is heading to
    public float lagSpeedX = 6f;             // higher = tighter follow
    public float lagSpeedY = 5f;
    public float jumpFollow = 0.4f;          // how much the camera rises with a jump

    [Header("Tilt")]
    public float yawAmount = 0.6f;           // turn toward the car (0 = off)
    public float rollAmount = 0.15f;         // degrees of roll per unit of sideways speed
    public float maxRoll = 1.5f;
    public float tiltSpeed = 8f;

    [Header("Speed and mood")]
    public float speedFov = 5f;              // extra field of view (degrees) at top speed, so speed feels faster (0 = off)
    public float fovSmooth = 2f;             // how fast the field of view follows
    public float menuSway = 1f;              // slow drifting behind the start menu (0 = still)
    public float crashPushIn = 1.2f;         // how far the camera creeps toward the car after a crash

    public Transform target;                 // set by PlayerController
    public PlayerController player;          // used for the lane the car is heading to

    private static CameraFollow instance;    // so Shake() can be called from anywhere

    private float camX, camUp;               // smoothed values
    private float yaw, roll;
    private float shakeTime, shakeDuration, shakeAmount, shakeClock;
    private bool snapNext = true;            // jump straight to the target next frame

    private Camera cam;
    private float baseFov = -1f;             // the camera's own field of view (read once at the start)
    private float sway;                      // 0..1: how much of the menu drift is used
    private float push;                      // 0..1: how far the crash push-in has gone

    // Enter Play Mode Options are on in this project (no domain reload), so static
    // fields keep their values from the last Play session. Clear them first.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        instance = null;
    }

    // Call this from anywhere: CameraFollow.Shake(0.3f, 0.25f)
    public static void Shake(float amount, float duration)
    {
        if (instance == null || duration <= 0f) return;
        instance.shakeAmount = amount;
        instance.shakeDuration = duration;
        instance.shakeTime = duration;
    }

    void Awake()
    {
        // Start clean (Enter Play Mode Options: fields can keep values from before).
        camX = camUp = yaw = roll = 0f;
        shakeTime = shakeDuration = shakeAmount = shakeClock = 0f;
        snapNext = true;
        cam = null;
        baseFov = -1f;
        sway = push = 0f;
    }

    void OnEnable()
    {
        instance = this;
        GameManager.OnGameStarted += RequestSnap;
    }

    void OnDisable()
    {
        if (instance == this) instance = null;
        GameManager.OnGameStarted -= RequestSnap;
        if (cam != null && baseFov > 0f) cam.fieldOfView = baseFov;   // leave the camera as we found it
    }

    void Start()
    {
        cam = GetComponent<Camera>();
        if (cam != null) baseFov = cam.fieldOfView;
    }

    void RequestSnap()
    {
        snapNext = true;
        shakeTime = 0f;
    }

    // Where the camera wants to be, from the car's current position.
    float WantedX()
    {
        float x = target.position.x;
        float laneX = (player != null) ? player.TargetX : x;
        return x * followX + (laneX - x) * lookAhead;
    }

    float WantedUp()
    {
        return Mathf.Max(0f, target.position.y - 0.5f) * jumpFollow;   // 0.5 = car resting height
    }

    void LateUpdate()
    {
        if (target == null) return;
        float dt = Time.deltaTime;
        GameManager gm = GameManager.Instance;
        bool inMenu = gm != null && (gm.CurrentState == GameManager.State.Menu || gm.CurrentState == GameManager.State.Ready);
        bool crashed = gm != null && gm.CurrentState == GameManager.State.GameOver;

        if (snapNext)
        {
            snapNext = false;
            camX = WantedX();
            camUp = WantedUp();
            yaw = 0f;
            roll = 0f;
            push = 0f;
            if (cam != null && baseFov > 0f) cam.fieldOfView = baseFov;
        }
        else if (dt > 0f)       // dt is 0 while paused, so the camera freezes too
        {
            float oldX = camX;
            camX += (WantedX() - camX) * (1f - Mathf.Exp(-lagSpeedX * dt));
            camUp += (WantedUp() - camUp) * (1f - Mathf.Exp(-lagSpeedY * dt));

            float sideSpeed = (camX - oldX) / dt;
            float wantedRoll = Mathf.Clamp(-sideSpeed * rollAmount, -maxRoll, maxRoll);
            float dist = Mathf.Max(1f, -offset.z);
            float wantedYaw = Mathf.Atan2(target.position.x - camX, dist) * Mathf.Rad2Deg * yawAmount;
            float t = 1f - Mathf.Exp(-tiltSpeed * dt);
            roll += (wantedRoll - roll) * t;
            yaw += (wantedYaw - yaw) * t;

            // After a crash the camera creeps toward the car (slowly), and goes back faster.
            push = Mathf.MoveTowards(push, crashed ? 1f : 0f, dt * (crashed ? 0.8f : 2.5f));

            UpdateFov(gm, dt);

            if (shakeTime > 0f)
            {
                shakeTime -= dt;
                shakeClock += dt;
            }
        }

        // Menu drift: fades in slowly when the menu opens and out quickly (about a
        // third of a second) when Play starts, so the run always starts from the same view.
        float udt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
        sway = Mathf.MoveTowards(sway, inMenu ? 1f : 0f, udt * (inMenu ? 0.6f : 3f));
        float s = sway * sway * (3f - 2f * sway) * menuSway;     // smooth start and end
        float clock = Time.unscaledTime;
        float swayX = s * 0.35f * Mathf.Sin(clock * 0.37f);
        float swayY = s * 0.12f * Mathf.Sin(clock * 0.29f + 1f);
        float swayYaw = s * 1.2f * Mathf.Sin(clock * 0.23f + 2f);

        // Shake gets weaker as it runs out.
        float sx = 0f, sy = 0f, sr = 0f;
        if (shakeTime > 0f && shakeDuration > 0f)
        {
            float k = Mathf.Clamp(shakeTime / shakeDuration, 0f, 1f);
            float a = shakeAmount * k * k;
            sx = a * Mathf.Sin(shakeClock * 61f);
            sy = a * Mathf.Sin(shakeClock * 47f + 1.3f);
            sr = a * 4f * Mathf.Sin(shakeClock * 39f + 2.1f);
        }

        float p = push * push * (3f - 2f * push);
        float pushZ = p * crashPushIn;
        float pushY = p * crashPushIn * 0.35f;

        transform.position = new Vector3(camX + offset.x + sx + swayX,
                                         offset.y + camUp + sy + swayY - pushY,
                                         target.position.z + offset.z + pushZ);
        transform.rotation = Quaternion.Euler(pitch + p * 1.5f, yaw + swayYaw, roll + sr);
    }

    // The view gets a little wider as the run speeds up (only while playing, with Effects on).
    void UpdateFov(GameManager gm, float dt)
    {
        if (cam == null || baseFov <= 0f) return;
        float want = baseFov;
        if (gm != null && gm.IsPlaying && GameManager.EffectsOn) want += speedFov * gm.SpeedFraction;
        cam.fieldOfView += (want - cam.fieldOfView) * (1f - Mathf.Exp(-fovSmooth * dt));
    }
}
