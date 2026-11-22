// PlayerController.cs  (car version)
// Put this on a Cube named "Player". The cube is only the invisible hit box.
// What you SEE is a car:
//   - drag a car model into "Car Model Prefab" to use it, or
//   - leave it empty and the script builds a simple car out of boxes.
// The car moves between 3 lanes, hops (JUMP) and squashes down (DUCK).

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
    public float laneChangeSpeed = 12f;   // how fast the car slides sideways

    [Header("Jump")]
    public float jumpHeight = 1.6f;
    public float jumpTime = 0.6f;         // seconds in the air

    [Header("Duck")]
    public float duckTime = 0.6f;         // seconds staying low
    public float duckScale = 0.5f;        // 0.5 = half height
    public float fastFallSpeed = 3f;      // DUCK in the air: come down this many times faster

    private int lane = 1;                 // 0 = left, 1 = middle, 2 = right
    private float jumpTimer = -1f;        // below 0 means "not jumping"
    private float duckTimer = -1f;        // below 0 means "not ducking"
    private bool duckAfterLanding = false; // DUCK was pressed in the air
    private const float standingHeight = 1f;
    private Transform carVisual;          // the part you see

    void Awake()
    {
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
        ResetPlayer();
    }

    // ---------------- building the car you see ----------------

    void BuildCarVisual()
    {
        GameObject visual = new GameObject("CarVisual");
        carVisual = visual.transform;
        carVisual.SetParent(transform, false);
        carVisual.localPosition = new Vector3(0f, -0.5f, 0f);   // bottom of the hit box = road level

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

    void BuildSimpleCar()
    {
        Color dark = new Color(0.1f, 0.1f, 0.1f);
        Color glass = new Color(0.6f, 0.8f, 0.95f);

        AddCarPart("Body",  new Vector3(0f, 0.32f, 0f),      new Vector3(1.1f, 0.35f, 2.0f), simpleCarColor);
        AddCarPart("Cabin", new Vector3(0f, 0.62f, -0.15f),  new Vector3(0.9f, 0.3f, 1.0f),  glass);
        AddCarPart("WheelFL", new Vector3(-0.55f, 0.17f, 0.65f),  new Vector3(0.2f, 0.34f, 0.45f), dark);
        AddCarPart("WheelFR", new Vector3(0.55f, 0.17f, 0.65f),   new Vector3(0.2f, 0.34f, 0.45f), dark);
        AddCarPart("WheelBL", new Vector3(-0.55f, 0.17f, -0.65f), new Vector3(0.2f, 0.34f, 0.45f), dark);
        AddCarPart("WheelBR", new Vector3(0.55f, 0.17f, -0.65f),  new Vector3(0.2f, 0.34f, 0.45f), dark);
    }

    void AddCarPart(string partName, Vector3 localPosition, Vector3 size, Color color)
    {
        GameObject part = GameObject.CreatePrimitive(PrimitiveType.Cube);
        part.name = partName;
        part.transform.SetParent(carVisual, false);
        part.transform.localPosition = localPosition;
        part.transform.localScale = size;
        part.GetComponent<Renderer>().material.color = color;
    }

    // ---------------- game logic ----------------

    void OnEnable()
    {
        WheelInput.OnCommand += HandleCommand;
        GameManager.OnGameStarted += ResetPlayer;
    }

    void OnDisable()
    {
        WheelInput.OnCommand -= HandleCommand;
        GameManager.OnGameStarted -= ResetPlayer;
    }

    void ResetPlayer()
    {
        lane = 1;
        jumpTimer = -1f;
        duckTimer = -1f;
        duckAfterLanding = false;
        transform.localScale = new Vector3(1f, standingHeight, 1f);
        transform.position = new Vector3(0f, standingHeight / 2f, 0f);
        if (carVisual != null) carVisual.localRotation = Quaternion.identity;
    }

    void HandleCommand(string command)
    {
        if (GameManager.Instance == null || !GameManager.Instance.IsPlaying) return;
        // The tilt that started (or un-paused) the run should not also jump.
        if (Time.frameCount == GameManager.Instance.StartFrame) return;

        bool onGround = jumpTimer < 0f;

        if (command == "LEFT")  lane = Mathf.Max(0, lane - 1);
        if (command == "RIGHT") lane = Mathf.Min(2, lane + 1);

        if (command == "JUMP" && onGround)
        {
            duckTimer = -1f;              // stand up right away and jump
            jumpTimer = 0f;
        }

        if (command == "DUCK")
        {
            if (onGround) duckTimer = 0f;          // duck now (or keep ducking longer)
            else duckAfterLanding = true;          // in the air: fall fast, then duck
        }
    }

    void Update()
    {
        if (GameManager.Instance == null || !GameManager.Instance.IsPlaying) return;

        // --- Jump: a smooth arc that goes up and comes back down ---
        float jumpOffset = 0f;
        if (jumpTimer >= 0f)
        {
            // After DUCK in the air, the way down goes faster.
            bool goingDown = jumpTimer > jumpTime * 0.5f;
            float rate = (duckAfterLanding && goingDown) ? fastFallSpeed : 1f;
            // Still going up? Flip to the same height on the way down (no jump in height).
            if (duckAfterLanding && !goingDown) jumpTimer = jumpTime - jumpTimer;
            jumpTimer += Time.deltaTime * rate;

            float t = jumpTimer / jumpTime;            // goes from 0 to 1 during the jump
            if (t >= 1f)
            {
                jumpTimer = -1f;                       // landed
                if (duckAfterLanding)
                {
                    duckAfterLanding = false;
                    duckTimer = 0f;
                }
            }
            else jumpOffset = 4f * jumpHeight * t * (1f - t);
        }

        // --- Duck: get shorter for a moment ---
        float height = standingHeight;
        if (duckTimer >= 0f)
        {
            duckTimer += Time.deltaTime;
            if (duckTimer >= duckTime) duckTimer = -1f;   // back to normal
            else height = standingHeight * duckScale;
        }

        // --- Lane: slide toward the center of the current lane ---
        float targetX = (lane - 1) * laneWidth;
        float x = Mathf.MoveTowards(transform.position.x, targetX, laneChangeSpeed * Time.deltaTime);

        transform.localScale = new Vector3(1f, height, 1f);
        transform.position = new Vector3(x, height / 2f + jumpOffset, 0f);

        // --- Turn the car a little toward the lane it is moving to ---
        float steer = Mathf.Clamp(targetX - x, -1f, 1f);       // -1 = going left, +1 = going right
        Quaternion wanted = Quaternion.Euler(0f, steer * turnAngle, 0f);
        carVisual.localRotation = Quaternion.Slerp(carVisual.localRotation, wanted, 15f * Time.deltaTime);
    }

    // Obstacles have trigger colliders. Touching one ends the run.
    void OnTriggerEnter(Collider other)
    {
        if (other.GetComponentInParent<Obstacle>() != null && GameManager.Instance != null)
        {
            GameManager.Instance.GameOver();
        }
    }
}
