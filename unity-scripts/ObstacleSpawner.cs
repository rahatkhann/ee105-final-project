// ObstacleSpawner.cs  (car version)
// Makes obstacles in random lanes. Three kinds:
//   Low  -> JUMP over it        (for example a pothole or spike strip)
//   High -> DUCK under it       (for example a barrier arm)
//   Wall -> change lane         (for example another car or a road block)
//
// Each kind has a list of prefabs. Drag models into the lists to use them.
// If a list is empty, a simple blocky obstacle is built for that kind.
// Those box obstacles are reused from a pool, so nothing is created while playing.
// The box obstacles also get small glowing lamps (blinking amber warning lamps,
// red tail lamps on the walls). The lamps are only for looks: the hit boxes are
// exactly the same as before.
//
// Prefab tips: the model's pivot should be at road level (its bottom),
// and it should be about 1.6 wide so it fills one lane.

using System.Collections.Generic;
using UnityEngine;

public class ObstacleSpawner : MonoBehaviour
{
    [Header("Placement")]
    public float laneWidth = 2f;          // keep the same as PlayerController.laneWidth
    public float spawnZ = 60f;            // how far ahead obstacles appear
    public float gapDistance = 14f;       // distance between obstacles (world units)
    public bool spawnJumpAndDuckObstacles = true;   // turn off for a lanes-only game

    [Header("Models (optional). Empty list = colored box")]
    public GameObject[] lowPrefabs;       // jump over these
    public GameObject[] highPrefabs;      // duck under these
    public GameObject[] wallPrefabs;      // drive around these (other cars, cones...)
    public float prefabYRotation = 0f;    // use 180 if models face the wrong way

    private float distanceSinceSpawn = 0f;
    private Transform container;          // all obstacles are kept under this object

    // Hidden box obstacles waiting to be reused, one stack per kind (0 low, 1 high, 2 wall).
    private Stack<Obstacle>[] pools;
    private const int PrewarmPerKind = 6;

    // Shared materials for the box obstacles.
    private Material yellowMat, cyanMat, redMat, darkMat, whiteMat, greyMat;
    private Material lampMat, tailLampMat;           // glowing lamps (lampMat blinks)
    private static readonly Color lampColor = new Color(1f, 0.6f, 0.1f);       // amber
    private static readonly Color tailLampColor = new Color(1f, 0.12f, 0.08f);   // red

    void Awake()
    {
        container = new GameObject("Obstacles").transform;
        BuildMaterials();

        pools = new Stack<Obstacle>[3];
        for (int k = 0; k < 3; k++)
        {
            pools[k] = new Stack<Obstacle>();
            for (int i = 0; i < PrewarmPerKind; i++)
            {
                Obstacle o = BuildBoxObstacle(k);
                o.inPool = true;
                pools[k].Push(o);
            }
        }
    }

    void BuildMaterials()
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Universal Render Pipeline/Simple Lit");
        if (shader == null) return;       // boxes will keep their default material

        yellowMat = MakeMaterial(shader, new Color(1f, 0.85f, 0.1f));
        cyanMat = MakeMaterial(shader, new Color(0.15f, 0.85f, 0.95f));
        redMat = MakeMaterial(shader, new Color(0.85f, 0.15f, 0.15f));
        darkMat = MakeMaterial(shader, new Color(0.12f, 0.12f, 0.14f));
        whiteMat = MakeMaterial(shader, new Color(0.93f, 0.93f, 0.93f));
        greyMat = MakeMaterial(shader, new Color(0.35f, 0.37f, 0.42f));

        // A soft glow on the cyan bar, so the "duck" bar reads well through the fog.
        Glow(cyanMat, new Color(0.15f, 0.85f, 0.95f) * 0.25f);
        // Lamps: amber warning lamps (they blink, see Update) and red tail lamps on the walls.
        lampMat = MakeMaterial(shader, lampColor);
        Glow(lampMat, lampColor);
        tailLampMat = MakeMaterial(shader, tailLampColor);
        Glow(tailLampMat, tailLampColor * 2f);
    }

    Material MakeMaterial(Shader shader, Color color)
    {
        Material m = new Material(shader);
        m.color = color;
        m.SetColor("_BaseColor", color);
        m.SetFloat("_Smoothness", 0.25f);
        m.SetFloat("_Metallic", 0f);
        return m;
    }

    // Makes a material glow (URP emission). Colors brighter than 1 also get a little bloom.
    void Glow(Material m, Color emission)
    {
        if (m == null) return;
        m.EnableKeyword("_EMISSION");
        m.SetColor("_EmissionColor", emission);
    }

    void OnEnable()
    {
        GameManager.OnGameStarted += ClearObstacles;
        GameManager.OnMenuOpened += ClearObstacles;     // the road behind the menu stays empty
    }

    void OnDisable()
    {
        GameManager.OnGameStarted -= ClearObstacles;
        GameManager.OnMenuOpened -= ClearObstacles;
    }

    void ClearObstacles()
    {
        // Every obstacle is a child of the container, so this removes them all.
        // Count backwards because models are destroyed while we loop.
        for (int i = container.childCount - 1; i >= 0; i--)
        {
            GameObject child = container.GetChild(i).gameObject;
            Obstacle o = child.GetComponent<Obstacle>();
            if (o != null && o.owner != null)
            {
                Release(o);               // box: hide it and keep it for later
            }
            else
            {
                child.SetActive(false);   // model: gone right now, destroyed at end of frame
                Destroy(child);
            }
        }
        distanceSinceSpawn = 0f;
    }

    void Update()
    {
        // The warning lamps blink. They all share one material, so this is one call per frame.
        // Time.time stops while paused, so the blinking pauses too.
        if (lampMat != null)
        {
            float on = 0.5f + 0.5f * Mathf.Sin(Time.time * 7f);
            lampMat.SetColor("_EmissionColor", lampColor * (0.3f + 2.2f * on * on));
        }

        if (GameManager.Instance == null || !GameManager.Instance.IsPlaying) return;

        // Spawn by distance, not by time, so the gaps stay fair as speed goes up.
        // After a long train, distanceSinceSpawn starts below 0 so the next row waits for its end.
        distanceSinceSpawn += GameManager.Instance.CurrentSpeed * Time.deltaTime;
        float gap = gapDistance * GameManager.Instance.GapMultiplier;
        if (distanceSinceSpawn >= gap)
        {
            distanceSinceSpawn = 0f;
            SpawnRow();
        }
    }

    // ---------------- patterns (Subway Surfers style) ----------------
    //  Single    one obstacle in one lane
    //  Pair      two lanes blocked, one lane open
    //  FullJump  a low bar across all three lanes (must jump)
    //  FullDuck  a high bar across all three lanes (must duck)
    //  Train     a long red wall in one lane (stay out of that lane)
    //  TrainPlus a train plus a low/high obstacle in another lane
    //  Squeeze   walls in two lanes and a low/high in the open lane (change lane AND jump/duck)
    // There is always a way through: no row blocks all three lanes with walls.
    enum Pattern { Single, Pair, FullJump, FullDuck, Train, TrainPlus, Squeeze }

    // Chance of each pattern (same order as the enum) for Easy, Normal and Hard.
    static readonly int[][] patternWeights =
    {
        new[] { 70, 15,  4,  4,  7,  0,  0 },    // Easy
        new[] { 30, 25, 10, 10, 15, 10,  0 },    // Normal
        new[] { 10, 18, 12, 12, 14, 17, 17 },    // Hard
    };

    [Header("Patterns")]
    public float trainLengthMin = 6f;     // long red walls (world units)
    public float trainLengthMax = 12f;

    Pattern PickPattern()
    {
        int d = GameManager.Instance != null ? (int)GameManager.Instance.CurrentDifficulty : 1;
        int[] weights = patternWeights[d];
        int total = 0;
        foreach (int wgt in weights) total += wgt;
        int roll = Random.Range(0, total);
        for (int i = 0; i < weights.Length; i++)
        {
            if (roll < weights[i]) return (Pattern)i;
            roll -= weights[i];
        }
        return Pattern.Single;
    }

    float LaneX(int lane) { return (lane - 1) * laneWidth; }
    int RandomJumpOrDuck() { return Random.Range(0, 2); }      // 0 low (jump) or 1 high (duck)
    int RandomKind() { return spawnJumpAndDuckObstacles ? Random.Range(0, 3) : 2; }

    void SpawnRow()
    {
        Pattern p = PickPattern();
        if (!spawnJumpAndDuckObstacles)
        {
            // Lanes-only game: keep the patterns that need only walls.
            if (p == Pattern.FullJump || p == Pattern.FullDuck || p == Pattern.Squeeze) p = Pattern.Pair;
            if (p == Pattern.TrainPlus) p = Pattern.Train;
        }

        int open = Random.Range(0, 3);                 // the lane that stays free (where it matters)
        int a = (open + 1) % 3, b = (open + 2) % 3;    // the other two lanes
        float fullWidth = (laneWidth * 3f) / 1.6f;     // scale that makes a 1.6-wide box cover all lanes

        switch (p)
        {
            case Pattern.Single:
                Spawn(RandomKind(), LaneX(open), 1f, 1f);
                break;

            case Pattern.Pair:
                Spawn(RandomKind(), LaneX(a), 1f, 1f);
                Spawn(RandomKind(), LaneX(b), 1f, 1f);
                break;

            case Pattern.FullJump:
                Spawn(0, 0f, fullWidth, 1f);
                break;

            case Pattern.FullDuck:
                Spawn(1, 0f, fullWidth, 1f);
                break;

            case Pattern.Train:
            case Pattern.TrainPlus:
            {
                float length = Random.Range(trainLengthMin, trainLengthMax);
                Spawn(2, LaneX(a), 1f, length);
                if (p == Pattern.TrainPlus) Spawn(RandomJumpOrDuck(), LaneX(b), 1f, 1f);
                // Wait until the train has passed the spawn line before the next row.
                distanceSinceSpawn = -(length - 1f);
                break;
            }

            case Pattern.Squeeze:
                Spawn(2, LaneX(a), 1f, 1f);
                Spawn(2, LaneX(b), 1f, 1f);
                Spawn(RandomJumpOrDuck(), LaneX(open), 1f, 1f);
                break;
        }
    }

    // One obstacle. widthScale stretches it sideways (full-width bars),
    // lengthScale stretches it forward (trains). Its front edge is at spawnZ.
    void Spawn(int kind, float x, float widthScale, float lengthScale)
    {
        Vector3 scale = new Vector3(widthScale, 1f, lengthScale);
        Vector3 position = new Vector3(x, 0f, spawnZ + (lengthScale - 1f) * 0.5f);
        GameObject[] prefabs = (kind == 0) ? lowPrefabs : (kind == 1) ? highPrefabs : wallPrefabs;

        if (prefabs != null && prefabs.Length > 0)
        {
            GameObject model = Instantiate(prefabs[Random.Range(0, prefabs.Length)], container);
            model.name = "Obstacle";
            model.transform.position = position;
            model.transform.rotation = Quaternion.Euler(0f, prefabYRotation, 0f);
            Vector3 s = model.transform.localScale;
            model.transform.localScale = new Vector3(s.x * widthScale, s.y, s.z * lengthScale);
            MakeHittable(model);
            Obstacle o = model.AddComponent<Obstacle>();
            o.Begin(null, kind, model.transform.localScale);         // null owner = destroy when done
        }
        else
        {
            Obstacle o;
            if (pools[kind].Count > 0) o = pools[kind].Pop();
            else o = BuildBoxObstacle(kind);                // pool was empty, make one more

            o.inPool = false;
            o.transform.position = position;
            o.gameObject.SetActive(true);
            o.Begin(this, kind, scale);
        }
    }

    // Called by Obstacle when it passes the camera, and when a new run starts.
    public void Release(Obstacle o)
    {
        if (o.inPool) return;
        o.inPool = true;
        o.gameObject.SetActive(false);
        pools[o.kind].Push(o);
    }

    // Builds one box obstacle. The root holds the trigger collider (same size and
    // place as the old plain box, so the difficulty is the same). The extra pieces
    // are only for looks and have no collider. The root pivot is at road level.
    // Sizes are picked for a player that is 1 tall (0.5 when ducking).
    Obstacle BuildBoxObstacle(int kind)
    {
        Vector3 size;
        float centerY;
        if (kind == 0)      { size = new Vector3(1.6f, 0.5f, 1f); centerY = 0.25f; }   // low
        else if (kind == 1) { size = new Vector3(1.6f, 1.0f, 1f); centerY = 1.15f; }   // high
        else                { size = new Vector3(1.6f, 2.5f, 1f); centerY = 1.25f; }   // wall

        GameObject root = new GameObject("Obstacle");
        root.transform.SetParent(container);
        BoxCollider box = root.AddComponent<BoxCollider>();
        box.center = new Vector3(0f, centerY, 0f);
        box.size = size;
        box.isTrigger = true;                           // so it calls OnTriggerEnter on the player
        Obstacle o = root.AddComponent<Obstacle>();
        o.owner = this;
        o.kind = kind;
        Transform t = root.transform;

        if (kind == 0)
        {
            // low: yellow bump with dark stripes
            AddPiece(t, "Body", new Vector3(0f, 0.25f, 0f), new Vector3(1.6f, 0.5f, 1f), yellowMat, Color.yellow);
            AddPiece(t, "Stripe", new Vector3(-0.55f, 0.25f, 0f), new Vector3(0.25f, 0.52f, 1.02f), darkMat, Color.black);
            AddPiece(t, "Stripe", new Vector3(0f, 0.25f, 0f), new Vector3(0.25f, 0.52f, 1.02f), darkMat, Color.black);
            AddPiece(t, "Stripe", new Vector3(0.55f, 0.25f, 0f), new Vector3(0.25f, 0.52f, 1.02f), darkMat, Color.black);
            // two blinking lamps set into the top (they stick out only 0.025)
            AddPiece(t, "Lamp", new Vector3(-0.7f, 0.5f, -0.3f), new Vector3(0.16f, 0.05f, 0.16f), lampMat, lampColor);
            AddPiece(t, "Lamp", new Vector3(0.7f, 0.5f, -0.3f), new Vector3(0.16f, 0.05f, 0.16f), lampMat, lampColor);
        }
        else if (kind == 1)
        {
            // high: two posts with a top rail and a bottom rail (duck between the posts)
            AddPiece(t, "PostL", new Vector3(-0.74f, 0.825f, 0f), new Vector3(0.12f, 1.65f, 0.3f), greyMat, Color.gray);
            AddPiece(t, "PostR", new Vector3(0.74f, 0.825f, 0f), new Vector3(0.12f, 1.65f, 0.3f), greyMat, Color.gray);
            AddPiece(t, "RailTop", new Vector3(0f, 1.525f, 0f), new Vector3(1.6f, 0.25f, 0.34f), cyanMat, Color.cyan);
            AddPiece(t, "RailMid", new Vector3(0f, 1.15f, 0f), new Vector3(1.4f, 0.2f, 0.3f), whiteMat, Color.white);
            AddPiece(t, "RailLow", new Vector3(0f, 0.775f, 0f), new Vector3(1.6f, 0.25f, 0.34f), cyanMat, Color.cyan);
            // blinking lamps on top of the posts
            AddPiece(t, "Lamp", new Vector3(-0.74f, 1.72f, 0f), new Vector3(0.16f, 0.14f, 0.16f), lampMat, lampColor);
            AddPiece(t, "Lamp", new Vector3(0.74f, 1.72f, 0f), new Vector3(0.16f, 0.14f, 0.16f), lampMat, lampColor);
        }
        else
        {
            // wall: red block with a white band and a dark base
            AddPiece(t, "Body", new Vector3(0f, 1.25f, 0f), new Vector3(1.6f, 2.5f, 1f), redMat, Color.red);
            AddPiece(t, "Band", new Vector3(0f, 1.7f, 0f), new Vector3(1.62f, 0.35f, 1.02f), whiteMat, Color.white);
            AddPiece(t, "Base", new Vector3(0f, 0.15f, 0f), new Vector3(1.62f, 0.3f, 1.02f), darkMat, Color.black);
            // red tail lamps on the side that faces the player (like the back of a truck)
            AddPiece(t, "TailLamp", new Vector3(-0.55f, 0.55f, -0.505f), new Vector3(0.32f, 0.18f, 0.01f), tailLampMat, Color.red);
            AddPiece(t, "TailLamp", new Vector3(0.55f, 0.55f, -0.505f), new Vector3(0.32f, 0.18f, 0.01f), tailLampMat, Color.red);
        }

        root.SetActive(false);
        return o;
    }

    // A colored cube with no collider (only for looks).
    void AddPiece(Transform parent, string pieceName, Vector3 position, Vector3 size, Material mat, Color fallbackColor)
    {
        GameObject piece = GameObject.CreatePrimitive(PrimitiveType.Cube);
        piece.name = pieceName;
        piece.transform.SetParent(parent, false);
        piece.transform.localPosition = position;
        piece.transform.localScale = size;
        Renderer r = piece.GetComponent<Renderer>();
        if (mat != null) r.sharedMaterial = mat;
        else r.material.color = fallbackColor;
        Destroy(piece.GetComponent<Collider>());
    }

    // Make sure the model can hit the player: it needs a trigger collider.
    void MakeHittable(GameObject model)
    {
        Collider[] colliders = model.GetComponentsInChildren<Collider>();
        if (colliders.Length > 0)
        {
            foreach (Collider c in colliders)
            {
                MeshCollider mesh = c as MeshCollider;
                if (mesh != null) mesh.convex = true;      // mesh colliders must be convex to be triggers
                c.isTrigger = true;
            }
            return;
        }

        // No collider on the model: add a box that covers everything you can see.
        Renderer[] renderers = model.GetComponentsInChildren<Renderer>();
        if (renderers.Length == 0) return;
        Bounds bounds = renderers[0].bounds;
        foreach (Renderer r in renderers)
        {
            bounds.Encapsulate(r.bounds);
        }
        BoxCollider box = model.AddComponent<BoxCollider>();
        Vector3 scale = model.transform.lossyScale;
        box.center = model.transform.InverseTransformPoint(bounds.center);
        box.size = new Vector3(bounds.size.x / scale.x, bounds.size.y / scale.y, bounds.size.z / scale.z);
        box.isTrigger = true;
    }
}
