// PlayerController.cs  (car version)
// Put this on a Cube named "Player". The cube is only the invisible hit box.
// What you SEE is a car:
//   - drag a car model into "Car Model Prefab" to use it, or
//   - leave it empty and the script builds a simple car out of boxes.
// The car moves between 3 lanes, hops (JUMP) and squashes down (DUCK).
// The hit box (this object's scale and position) changes at once, so the
// game stays fair. Only the car you SEE is eased and squashed smoothly.
// After a crash only the car you see bounces back (and small bits fly off);
// the hit box stays exactly where it hit.

using UnityEngine;

public class PlayerController : MonoBehaviour
{
    [Header("Car look")]
    public GameObject carModelPrefab;             // optional: a car model from the Asset Store
    public float carModelScale = 1f;              // make the model bigger or smaller
    public float carModelYRotation = 0f;          // use 180 if the model faces the camera
    public Color simpleCarColor = new Color(0.9f, 0.2f, 0.2f);
    public float turnAngle = 15f;                 // how much the car turns when changing lane

    [Header("Lanes")]
    public float laneWidth = 2f;          // distance between lane centers
    public float laneChangeSpeed = 12f;   // the original slide speed; the eased slide may go up to 2x this
    public float laneSmoothTime = 0.1f;   // smaller = snappier. 0.1 leaves the old lane as fast as the original game (0.117 s)

    [Header("Jump")]
    public float jumpHeight = 1.6f;
    public float jumpTime = 0.6f;         // seconds in the air

    [Header("Duck")]
    public float duckTime = 0.6f;         // seconds staying low
    public float duckScale = 0.5f;        // 0.5 = half height

    [Header("Feel")]
    public float leanPerSpeed = 0.8f;     // degrees of roll per unit of sideways speed
    public float maxLean = 8f;            // most roll in degrees
    public float jumpPitch = 0.8f;        // nose up/down degrees per unit of vertical speed
    public float tiltSmooth = 14f;        // how fast the tilt follows (higher = faster)
    public float squashTime = 0.08f;      // how fast the car squash eases
    public float wheelSpin = 12f;         // wheel degrees per second for each unit of road speed
    public float crashShake = 0.3f;       // camera shake size when you crash
    public float crashShakeTime = 0.25f;  // camera shake length in seconds
    public bool crashBits = true;         // small pieces fly off in a crash
    public float brakeLightBoost = 2.5f;  // the tail lights glow brighter while ducking, like brake lights

    private int lane = 1;                 // 0 = left, 1 = middle, 2 = right
    private float jumpTimer = -1f;        // below 0 means "not jumping"
    private float duckTimer = -1f;        // below 0 means "not ducking"
    private const float standingHeight = 1f;
    private Transform carVisual;          // the part you see
    private static readonly Vector3 visualHome = new Vector3(0f, -0.5f, 0f);   // bottom of the hit box = road level

    // smoothing state
    private float xVelocity;              // used by SmoothDamp
    private float squash = 1f;            // height of the car you see (1 = normal)
    private float squashVelocity;
    private float yawNow, rollNow, pitchNow;
    private float wheelAngle;
    private readonly Transform[] wheels = new Transform[4];
    private int wheelCount;

    // shared materials, made once (and destroyed in OnDestroy)
    private readonly System.Collections.Generic.List<Material> madeMaterials = new System.Collections.Generic.List<Material>();
    private Shader litShader;
    private Material bodyMat, glassMat, darkMat, headMat, tailMat, stripeMat, chromeMat, plateMat;
    private static readonly Color tailColor = new Color(1f, 0.1f, 0.1f);
    private float brakeGlow;              // 0 = normal tail lights, 1 = full brake glow
    private float brakeShown = -1f;       // the glow last sent to the material

    // crash animation (only the car you see moves)
    private float crashTimer = -1f;       // below 0 means "no crash animation"
    private float crashTurn;              // which way the car twists (-1 or +1)
    private float crashDrop;              // how high the car was when it crashed (it falls back down)
    private float crashYaw, crashRoll, crashPitch;

    // flying bits after a crash (made once, reused)
    private const int BitCount = 10;
    private const float BitLife = 1.1f;   // seconds
    private readonly Transform[] bits = new Transform[BitCount];
    private readonly Vector3[] bitVelocity = new Vector3[BitCount];
    private readonly Vector3[] bitSpin = new Vector3[BitCount];
    private readonly Vector3[] bitSize = new Vector3[BitCount];
    private float bitTimer = -1f;         // below 0 means "bits hidden"

    // The x position of the lane the car is heading to (the camera uses this).
    public float TargetX { get { return (lane - 1) * laneWidth; } }

    void Awake()
    {
        // Start clean: with Enter Play Mode Options on, the scene is not reloaded,
        // so private fields could keep values from before.
        wheelCount = 0;
        System.Array.Clear(wheels, 0, wheels.Length);
        wheelAngle = 0f;
        brakeShown = -1f;
        litShader = null;
        bodyMat = glassMat = darkMat = headMat = tailMat = stripeMat = chromeMat = plateMat = null;
        madeMaterials.Clear();

        // OnTriggerEnter only fires if one of the two objects has a Rigidbody.
        // Kinematic = physics does not move it, our code does.
        Rigidbody body = GetComponent<Rigidbody>();
        if (body == null) body = gameObject.AddComponent<Rigidbody>();
        body.isKinematic = true;
        body.useGravity = false;

        // Hide the cube itself. It stays as the hit box.
        MeshRenderer cubeRenderer = GetComponent<MeshRenderer>();
        if (cubeRenderer != null) cubeRenderer.enabled = false;

        BuildCarVisual();
        BuildBits();
        ResetPlayer();
    }

    void Start()
    {
        // Add the follow camera by code so nothing needs setting up in the Editor.
        // If "Place Camera" is off on GameManager, leave the camera where the team put it.
        bool wantFollow = GameManager.Instance == null || GameManager.Instance.placeCamera;
        Camera cam = Camera.main;
        if (cam != null && wantFollow)
        {
            CameraFollow follow = cam.GetComponent<CameraFollow>();
            if (follow == null) follow = cam.gameObject.AddComponent<CameraFollow>();
            follow.target = transform;
            follow.player = this;
        }
    }

    // ---------------- building the car you see ----------------

    void BuildCarVisual()
    {
        GameObject visual = new GameObject("CarVisual");
        carVisual = visual.transform;
        carVisual.SetParent(transform, false);
        carVisual.localPosition = visualHome;

        if (carModelPrefab != null)
        {
            GameObject model = Instantiate(carModelPrefab, carVisual);
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.Euler(0f, carModelYRotation, 0f);
            model.transform.localScale = Vector3.one * carModelScale;
        }
        else
        {
            BuildSimpleCar();
        }

        // Only the Player cube should be the hit box, so remove any other colliders.
        foreach (Collider extra in carVisual.GetComponentsInChildren<Collider>())
        {
            Destroy(extra);
        }
    }

    // Makes one shared material. Returns null if the shader is missing.
    Material MakeMaterial(Color color, float smoothness, bool glows)
    {
        if (litShader == null) litShader = Shader.Find("Universal Render Pipeline/Lit");
        if (litShader == null) return null;

        Material m = new Material(litShader);
        madeMaterials.Add(m);
        m.color = color;
        m.SetColor("_BaseColor", color);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
        if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0f);
        if (glows)
        {
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", color * 1.5f);
        }
        return m;
    }

    void BuildSimpleCar()
    {
        Color dark = new Color(0.1f, 0.1f, 0.1f);
        Color glass = new Color(0.55f, 0.78f, 0.95f);
        Color lamp = new Color(1f, 0.95f, 0.6f);
        Color stripe = new Color(0.95f, 0.95f, 0.92f);
        Color chrome = new Color(0.78f, 0.8f, 0.84f);
        Color plate = new Color(0.95f, 0.93f, 0.8f);

        bodyMat = MakeMaterial(simpleCarColor, 0.65f, false);
        glassMat = MakeMaterial(glass, 0.9f, false);
        darkMat = MakeMaterial(dark, 0.2f, false);
        headMat = MakeMaterial(lamp, 0.8f, true);
        tailMat = MakeMaterial(tailColor, 0.8f, true);
        stripeMat = MakeMaterial(stripe, 0.6f, false);
        chromeMat = MakeMaterial(chrome, 0.85f, false);
        if (chromeMat != null && chromeMat.HasProperty("_Metallic")) chromeMat.SetFloat("_Metallic", 0.6f);
        plateMat = MakeMaterial(plate, 0.3f, false);

        // Lower body and a slightly narrower cabin.
        AddCarPart("Body",  carVisual, new Vector3(0f, 0.30f, 0f),     new Vector3(1.1f, 0.30f, 2.0f),  simpleCarColor, bodyMat);
        AddCarPart("Cabin", carVisual, new Vector3(0f, 0.58f, -0.12f), new Vector3(0.86f, 0.26f, 0.95f), simpleCarColor, bodyMat);

        // Bevel-like trim: a slightly smaller layer on top of the body and the cabin
        // makes the top edges look rounded off. A dark skirt runs along the bottom.
        AddCarPart("BodyTop",  carVisual, new Vector3(0f, 0.475f, 0f),    new Vector3(1.0f, 0.05f, 1.86f), simpleCarColor, bodyMat);
        AddCarPart("CabinTop", carVisual, new Vector3(0f, 0.73f, -0.12f),  new Vector3(0.76f, 0.04f, 0.85f), simpleCarColor, bodyMat);
        AddCarPart("Skirt",    carVisual, new Vector3(0f, 0.185f, 0f),     new Vector3(1.12f, 0.07f, 1.8f), dark, darkMat);

        // Windows (thin glass boxes on the cabin).
        AddCarPart("WindowFront", carVisual, new Vector3(0f, 0.57f, 0.37f),   new Vector3(0.78f, 0.20f, 0.05f), glass, glassMat);
        AddCarPart("WindowBack",  carVisual, new Vector3(0f, 0.57f, -0.62f),  new Vector3(0.78f, 0.20f, 0.05f), glass, glassMat);
        AddCarPart("WindowL",     carVisual, new Vector3(-0.44f, 0.58f, -0.12f), new Vector3(0.04f, 0.18f, 0.70f), glass, glassMat);
        AddCarPart("WindowR",     carVisual, new Vector3(0.44f, 0.58f, -0.12f),  new Vector3(0.04f, 0.18f, 0.70f), glass, glassMat);

        // Lights and bumpers. The car faces +z (away from the camera).
        AddCarPart("HeadlightL", carVisual, new Vector3(-0.38f, 0.33f, 1.01f), new Vector3(0.22f, 0.10f, 0.04f), lamp, headMat);
        AddCarPart("HeadlightR", carVisual, new Vector3(0.38f, 0.33f, 1.01f),  new Vector3(0.22f, 0.10f, 0.04f), lamp, headMat);
        AddCarPart("TaillightL", carVisual, new Vector3(-0.38f, 0.33f, -1.01f), new Vector3(0.22f, 0.10f, 0.04f), tailColor, tailMat);
        AddCarPart("TaillightR", carVisual, new Vector3(0.38f, 0.33f, -1.01f),  new Vector3(0.22f, 0.10f, 0.04f), tailColor, tailMat);
        AddCarPart("BumperFront", carVisual, new Vector3(0f, 0.17f, 1.0f),  new Vector3(1.1f, 0.08f, 0.06f), dark, darkMat);
        AddCarPart("BumperBack",  carVisual, new Vector3(0f, 0.17f, -1.0f), new Vector3(1.1f, 0.08f, 0.06f), dark, darkMat);

        // Two racing stripes over the hood, roof and trunk.
        for (int s = -1; s <= 1; s += 2)
        {
            float sx = s * 0.11f;
            AddCarPart("StripeHood",  carVisual, new Vector3(sx, 0.505f, 0.64f),   new Vector3(0.1f, 0.01f, 0.56f), stripe, stripeMat);
            AddCarPart("StripeRoof",  carVisual, new Vector3(sx, 0.755f, -0.12f),  new Vector3(0.1f, 0.01f, 0.8f),  stripe, stripeMat);
            AddCarPart("StripeTrunk", carVisual, new Vector3(sx, 0.505f, -0.765f), new Vector3(0.1f, 0.01f, 0.32f), stripe, stripeMat);
        }

        // The back is what the camera sees most: spoiler, light bar, a blank
        // number plate and two exhaust pipes.
        AddCarPart("SpoilerPostL", carVisual, new Vector3(-0.36f, 0.55f, -0.86f), new Vector3(0.05f, 0.1f, 0.06f), dark, darkMat);
        AddCarPart("SpoilerPostR", carVisual, new Vector3(0.36f, 0.55f, -0.86f),  new Vector3(0.05f, 0.1f, 0.06f), dark, darkMat);
        AddCarPart("Spoiler",      carVisual, new Vector3(0f, 0.615f, -0.88f),    new Vector3(1.04f, 0.035f, 0.2f), simpleCarColor, bodyMat);
        AddCarPart("LightBar",     carVisual, new Vector3(0f, 0.405f, -1.011f),   new Vector3(0.5f, 0.025f, 0.02f), tailColor, tailMat);
        AddCarPart("Plate",        carVisual, new Vector3(0f, 0.27f, -1.012f),    new Vector3(0.3f, 0.09f, 0.02f), plate, plateMat);
        AddCarPart("ExhaustL",     carVisual, new Vector3(-0.3f, 0.16f, -1.03f),  new Vector3(0.08f, 0.06f, 0.08f), chrome, chromeMat);
        AddCarPart("ExhaustR",     carVisual, new Vector3(0.3f, 0.16f, -1.03f),   new Vector3(0.08f, 0.06f, 0.08f), chrome, chromeMat);

        // Front grille and side mirrors.
        AddCarPart("Grille",  carVisual, new Vector3(0f, 0.3f, 1.005f),   new Vector3(0.42f, 0.09f, 0.03f), dark, darkMat);
        AddCarPart("MirrorL", carVisual, new Vector3(-0.49f, 0.53f, 0.3f), new Vector3(0.1f, 0.06f, 0.08f), simpleCarColor, bodyMat);
        AddCarPart("MirrorR", carVisual, new Vector3(0.49f, 0.53f, 0.3f),  new Vector3(0.1f, 0.06f, 0.08f), simpleCarColor, bodyMat);

        // Wheels: an empty pivot that spins, with a dark cube and a light hubcap inside.
        AddWheel("WheelFL", new Vector3(-0.55f, 0.17f, 0.65f),  dark);
        AddWheel("WheelFR", new Vector3(0.55f, 0.17f, 0.65f),   dark);
        AddWheel("WheelBL", new Vector3(-0.55f, 0.17f, -0.65f), dark);
        AddWheel("WheelBR", new Vector3(0.55f, 0.17f, -0.65f),  dark);
    }

    void AddWheel(string wheelName, Vector3 localPosition, Color color)
    {
        GameObject pivot = new GameObject(wheelName);
        pivot.transform.SetParent(carVisual, false);
        pivot.transform.localPosition = localPosition;
        AddCarPart("Tire", pivot.transform, Vector3.zero, new Vector3(0.2f, 0.34f, 0.34f), color, darkMat);
        // A light square on the outside of the tire, so you can see the wheel turn.
        float outside = localPosition.x < 0f ? -1f : 1f;
        AddCarPart("Hubcap", pivot.transform, new Vector3(outside * 0.105f, 0f, 0f), new Vector3(0.02f, 0.16f, 0.16f),
                   new Color(0.78f, 0.8f, 0.84f), chromeMat);
        if (wheelCount < wheels.Length) wheels[wheelCount++] = pivot.transform;
    }

    void AddCarPart(string partName, Transform parent, Vector3 localPosition, Vector3 size, Color color, Material shared)
    {
        GameObject part = GameObject.CreatePrimitive(PrimitiveType.Cube);
        part.name = partName;
        part.transform.SetParent(parent, false);
        part.transform.localPosition = localPosition;
        part.transform.localScale = size;
        Destroy(part.GetComponent<Collider>());            // only for looks

        Renderer r = part.GetComponent<Renderer>();
        if (shared != null) r.sharedMaterial = shared;
        else r.material.color = color;                     // fallback: keep the default shader
    }

    // Small cubes that fly off in a crash. Made once, hidden until needed.
    void BuildBits()
    {
        GameObject holder = new GameObject("CrashBits");
        Color sparkColor = new Color(1f, 0.75f, 0.3f);
        Color darkColor = new Color(0.12f, 0.12f, 0.12f);
        Material spark = MakeMaterial(sparkColor, 0.5f, true);
        Material paint = bodyMat != null ? bodyMat : MakeMaterial(simpleCarColor, 0.6f, false);
        Material dark = darkMat != null ? darkMat : MakeMaterial(darkColor, 0.2f, false);

        for (int i = 0; i < BitCount; i++)
        {
            int kind = i % 3;
            Material m = kind == 0 ? spark : (kind == 1 ? paint : dark);
            Color fallback = kind == 0 ? sparkColor : (kind == 1 ? simpleCarColor : darkColor);

            GameObject bit = GameObject.CreatePrimitive(PrimitiveType.Cube);
            bit.name = "Bit";
            bit.transform.SetParent(holder.transform, false);
            Destroy(bit.GetComponent<Collider>());         // only for looks
            Renderer r = bit.GetComponent<Renderer>();
            if (m != null) r.sharedMaterial = m;
            else r.material.color = fallback;

            float s = Random.Range(0.07f, 0.16f);
            bitSize[i] = new Vector3(s, s * Random.Range(0.6f, 1f), s);
            bit.SetActive(false);
            bits[i] = bit.transform;
        }
    }

    // ---------------- game logic ----------------

    // Materials made by code are not part of the scene, so remove them too.
    void OnDestroy()
    {
        for (int i = 0; i < madeMaterials.Count; i++)
        {
            if (madeMaterials[i] != null) Destroy(madeMaterials[i]);
        }
        madeMaterials.Clear();
    }

    void OnEnable()
    {
        WheelInput.OnCommand += HandleCommand;
        GameManager.OnGameStarted += ResetPlayer;
        GameManager.OnMenuOpened += ResetPlayer;     // back to the middle lane behind the menu
    }

    void OnDisable()
    {
        WheelInput.OnCommand -= HandleCommand;
        GameManager.OnGameStarted -= ResetPlayer;
        GameManager.OnMenuOpened -= ResetPlayer;
    }

    void ResetPlayer()
    {
        lane = 1;
        jumpTimer = -1f;
        duckTimer = -1f;
        xVelocity = 0f;
        squash = 1f;
        squashVelocity = 0f;
        yawNow = 0f;
        rollNow = 0f;
        pitchNow = 0f;
        crashTimer = -1f;
        brakeGlow = 0f;
        HideBits();
        transform.localScale = new Vector3(1f, standingHeight, 1f);
        transform.position = new Vector3(0f, standingHeight / 2f, 0f);
        if (carVisual != null)
        {
            carVisual.localPosition = visualHome;
            carVisual.localRotation = Quaternion.identity;
            carVisual.localScale = Vector3.one;
        }
    }

    void HandleCommand(string command)
    {
        if (GameManager.Instance == null || !GameManager.Instance.IsPlaying) return;
        // The turn or tilt that picked "Play" (or un-paused) should not also move the car.
        if (Time.frameCount == GameManager.Instance.StartFrame) return;

        bool onGround = jumpTimer < 0f;
        bool ducking = duckTimer >= 0f;

        if (command == "LEFT")  lane = Mathf.Max(0, lane - 1);
        if (command == "RIGHT") lane = Mathf.Min(2, lane + 1);
        if (command == "JUMP" && onGround && !ducking) { jumpTimer = 0f; squash = 0.85f; }   // small crouch before takeoff
        if (command == "DUCK" && onGround && !ducking) duckTimer = 0f;
    }

    void Update()
    {
        GameManager gm = GameManager.Instance;
        if (gm == null) return;
        float dt = Time.deltaTime;
        if (dt <= 0f) return;                          // paused
        if (!gm.IsPlaying)
        {
            UpdateWhileStopped(gm, dt);
            return;
        }

        // --- Jump: a smooth arc that goes up and comes back down ---
        float jumpOffset = 0f;
        float jumpSpeed = 0f;                          // vertical speed, used for the nose tilt
        bool airborne = false;
        if (jumpTimer >= 0f)
        {
            jumpTimer += dt;
            float t = jumpTimer / jumpTime;            // goes from 0 to 1 during the jump
            if (t >= 1f)
            {
                jumpTimer = -1f;                       // landed
                squash = 0.8f;                         // landing squash, eases back below
                squashVelocity = 0f;
            }
            else
            {
                jumpOffset = 4f * jumpHeight * t * (1f - t);
                jumpSpeed = 4f * jumpHeight * (1f - 2f * t) / jumpTime;
                airborne = true;
            }
        }

        // --- Duck: the hit box gets short at once (fair), the car squashes smoothly ---
        float height = standingHeight;
        if (duckTimer >= 0f)
        {
            duckTimer += dt;
            if (duckTimer >= duckTime) duckTimer = -1f;   // back to normal
            else height = standingHeight * duckScale;
        }

        // --- Lane: ease toward the center of the current lane ---
        float targetX = TargetX;
        float oldX = transform.position.x;
        // Eased slide. Its top speed is 2x laneChangeSpeed, so it never limits the
        // ease: with laneSmoothTime 0.1 the hit box leaves the old lane after
        // 0.117 s, the same as the original fixed-speed slide.
        float x = Mathf.SmoothDamp(oldX, targetX, ref xVelocity, laneSmoothTime, laneChangeSpeed * 2f, dt);

        transform.localScale = new Vector3(1f, height, 1f);
        transform.position = new Vector3(x, height / 2f + jumpOffset, 0f);

        // --- Car squash and stretch (visual only) ---
        float squashTarget = (height < standingHeight) ? duckScale : (airborne ? 1.08f : 1f);
        squash = Mathf.SmoothDamp(squash, squashTarget, ref squashVelocity, squashTime, Mathf.Infinity, dt);
        // A little wider when squashed (capped so the car stays inside its lane).
        float widen = Mathf.Min(1.1f, 1f / Mathf.Sqrt(Mathf.Max(0.3f, squash)));
        // The parent is already scaled by "height", so divide it out.
        carVisual.localScale = new Vector3(widen, squash / height, widen);

        // --- Turn, lean and nose tilt, all eased ---
        float sideSpeed = xVelocity;
        float steer = Mathf.Clamp((targetX - x) / laneWidth, -1f, 1f);   // -1 = going left, +1 = going right
        float wantedYaw = steer * turnAngle;
        float wantedRoll = Mathf.Clamp(sideSpeed * leanPerSpeed, -maxLean, maxLean);   // body rolls outward
        float wantedPitch = Mathf.Clamp(-jumpSpeed * jumpPitch, -10f, 10f);            // nose up going up
        float k = 1f - Mathf.Exp(-tiltSmooth * dt);
        yawNow += (wantedYaw - yawNow) * k;
        rollNow += (wantedRoll - rollNow) * k;
        pitchNow += (wantedPitch - pitchNow) * k;
        carVisual.localRotation = Quaternion.Euler(pitchNow, yawNow, rollNow);

        // --- Wheels spin faster as the road speeds up ---
        SpinWheels(gm.CurrentSpeed, dt);

        // --- Brake lights glow while ducking ---
        UpdateBrakeLights(duckTimer >= 0f ? 1f : 0f, dt);
    }

    // Menu and game over. (While paused dt is 0, so this does not run.)
    void UpdateWhileStopped(GameManager gm, float dt)
    {
        // Behind the menu the road rolls slowly, so the wheels keep turning with it.
        SpinWheels(gm.ScrollSpeed, dt);
        UpdateBrakeLights(0f, dt);
        if (crashTimer >= 0f) UpdateCrash(dt);
        if (bitTimer >= 0f) UpdateBits(dt);
    }

    void SpinWheels(float roadSpeed, float dt)
    {
        if (wheelCount == 0) return;
        wheelAngle += roadSpeed * wheelSpin * dt;
        if (wheelAngle > 360f) wheelAngle -= 360f;
        Quaternion spin = Quaternion.Euler(wheelAngle, 0f, 0f);
        for (int i = 0; i < wheelCount; i++) wheels[i].localRotation = spin;
    }

    // Eases the tail light glow and only touches the material when the glow changed.
    void UpdateBrakeLights(float target, float dt)
    {
        if (tailMat == null) return;
        brakeGlow += (target - brakeGlow) * (1f - Mathf.Exp(-12f * dt));
        if (Mathf.Abs(brakeGlow - brakeShown) < 0.01f) return;
        brakeShown = brakeGlow;
        tailMat.SetColor("_EmissionColor", tailColor * (1.5f + brakeLightBoost * brakeGlow));
    }

    // ---------------- crash ----------------

    // Obstacles have trigger colliders. Touching one ends the run.
    void OnTriggerEnter(Collider other)
    {
        if (other.GetComponentInParent<Obstacle>() != null && GameManager.Instance != null)
        {
            bool wasPlaying = GameManager.Instance.IsPlaying;
            GameManager.Instance.GameOver();
            if (wasPlaying && GameManager.CameraShakeOn) CameraFollow.Shake(crashShake, crashShakeTime);
            if (wasPlaying)
            {
                GameManager.Instance.FlashScreen();
                StartCrash();
                // Crash feedback on the board: the red LED flashes (only for a real crash,
                // not when the run is ended on purpose with END / BACK).
                if (WheelInput.Instance != null) WheelInput.Instance.SendToWheel("x");
            }
        }
    }

    void StartCrash()
    {
        if (carVisual == null) return;
        crashTimer = 0f;
        // Twist the way the car was already moving (or a random way).
        if (xVelocity > 0.5f) crashTurn = 1f;
        else if (xVelocity < -0.5f) crashTurn = -1f;
        else crashTurn = Random.Range(0, 2) == 0 ? -1f : 1f;
        crashDrop = Mathf.Max(0f, transform.position.y - transform.localScale.y * 0.5f);   // height in the air
        crashYaw = yawNow;
        crashRoll = rollNow;
        crashPitch = pitchNow;
        if (crashBits) LaunchBits();
    }

    // The car you see bounces back off the obstacle, its nose pops up and
    // settles, it twists a little, and if it was in the air it drops to the road.
    void UpdateCrash(float dt)
    {
        crashTimer += dt;
        float t = crashTimer;
        float back = 0.45f * (1f - Mathf.Exp(-12f * t));            // knocked back a little
        float wobble = Mathf.Exp(-5f * t) * Mathf.Sin(t * 17f);     // a spring that dies down
        float pitch = crashPitch * Mathf.Exp(-8f * t) - 16f * wobble;
        float yaw = crashYaw + crashTurn * 20f * (1f - Mathf.Exp(-8f * t));
        float roll = crashRoll * Mathf.Exp(-6f * t) + crashTurn * 5f * wobble;
        float fall = Mathf.Clamp01(t / 0.35f);
        float drop = crashDrop * fall * fall;                       // falls faster and faster

        float h = Mathf.Max(0.1f, transform.localScale.y);          // the car is inside the (scaled) hit box
        carVisual.localPosition = new Vector3(visualHome.x, visualHome.y - drop / h, visualHome.z - back);
        carVisual.localRotation = Quaternion.Euler(pitch, yaw, roll);
    }

    void LaunchBits()
    {
        // From the front of the car, where it hit.
        Vector3 origin = transform.position + new Vector3(0f, -transform.localScale.y * 0.5f + 0.35f, 0.6f);
        for (int i = 0; i < BitCount; i++)
        {
            if (bits[i] == null) continue;
            bits[i].position = origin + new Vector3(Random.Range(-0.4f, 0.4f), Random.Range(-0.1f, 0.15f), 0f);
            bits[i].localScale = bitSize[i];
            bitVelocity[i] = new Vector3(Random.Range(-3.5f, 3.5f), Random.Range(2.5f, 5.5f), Random.Range(-4.5f, -0.5f));
            bitSpin[i] = new Vector3(Random.Range(-720f, 720f), Random.Range(-720f, 720f), Random.Range(-720f, 720f));
            bits[i].gameObject.SetActive(true);
        }
        bitTimer = 0f;
    }

    // Simple falling and bouncing, then the bits shrink away.
    void UpdateBits(float dt)
    {
        bitTimer += dt;
        if (bitTimer >= BitLife) { HideBits(); return; }
        float shrink = Mathf.Clamp01((BitLife - bitTimer) / 0.35f);
        float turned = (1f - Mathf.Exp(-2.5f * bitTimer)) / 2.5f;   // spin slows down over time
        for (int i = 0; i < BitCount; i++)
        {
            if (bits[i] == null) continue;
            Vector3 v = bitVelocity[i];
            v.y -= 16f * dt;                                         // gravity
            Vector3 p = bits[i].position + v * dt;
            float half = bitSize[i].y * 0.5f;
            if (p.y < half)                                          // bounce on the road
            {
                p.y = half;
                v.y = -v.y * 0.35f;
                v.x *= 0.6f;
                v.z *= 0.6f;
            }
            bitVelocity[i] = v;
            bits[i].position = p;
            bits[i].rotation = Quaternion.Euler(bitSpin[i] * turned);
            bits[i].localScale = bitSize[i] * shrink;
        }
    }

    void HideBits()
    {
        bitTimer = -1f;
        for (int i = 0; i < BitCount; i++)
        {
            if (bits[i] != null) bits[i].gameObject.SetActive(false);
        }
    }
}
