// ObstacleSpawner.cs  (car version)
// Makes obstacles in random lanes. Three kinds:
//   Low  -> JUMP over it        (for example a pothole or spike strip)
//   High -> DUCK under it       (for example a barrier arm)
//   Wall -> change lane         (for example another car or a road block)
//
// Each kind has a list of prefabs. Drag models into the lists to use them.
// If a list is empty, a plain colored box is used for that kind.
//
// Prefab tips: the model's pivot should be at road level (its bottom),
// and it should be about 1.6 wide so it fills one lane.
//
// Pictures on walls: drag images into "Wall Images" (import them with
// Texture Type = Default). Each plain wall box then shows one of them,
// for example a funny face. Tall pictures (about 2:3) fit the box best.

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

    [Header("Pictures on plain wall boxes (optional)")]
    public Texture2D[] wallImages;        // one is picked at random for each wall box

    private float distanceSinceSpawn = 0f;
    private Transform container;          // all obstacles are kept under this object

    void Awake()
    {
        container = new GameObject("Obstacles").transform;
    }

    void OnEnable()  { GameManager.OnGameStarted += ClearObstacles; }
    void OnDisable() { GameManager.OnGameStarted -= ClearObstacles; }

    void ClearObstacles()
    {
        // Every obstacle is a child of the container, so this removes them all.
        foreach (Transform child in container)
        {
            Destroy(child.gameObject);
        }
        distanceSinceSpawn = 0f;
    }

    void Update()
    {
        if (GameManager.Instance == null || !GameManager.Instance.IsPlaying) return;

        // Spawn by distance, not by time, so the gaps stay fair as speed goes up.
        distanceSinceSpawn += GameManager.Instance.CurrentSpeed * Time.deltaTime;
        if (distanceSinceSpawn >= gapDistance)
        {
            distanceSinceSpawn = 0f;
            SpawnOne();
        }
    }

    void SpawnOne()
    {
        int lane = Random.Range(0, 3);                               // 0, 1 or 2
        int kind = spawnJumpAndDuckObstacles ? Random.Range(0, 3) : 2;
        float x = (lane - 1) * laneWidth;

        GameObject[] prefabs = (kind == 0) ? lowPrefabs : (kind == 1) ? highPrefabs : wallPrefabs;

        GameObject obstacle;
        if (prefabs != null && prefabs.Length > 0)
        {
            obstacle = SpawnPrefab(prefabs[Random.Range(0, prefabs.Length)], x);
        }
        else
        {
            obstacle = SpawnBox(kind, x);
        }
        obstacle.name = "Obstacle";
        obstacle.AddComponent<Obstacle>();
    }

    // A model from one of the prefab lists.
    GameObject SpawnPrefab(GameObject prefab, float x)
    {
        GameObject model = Instantiate(prefab, container);
        model.transform.position = new Vector3(x, 0f, spawnZ);
        model.transform.rotation = Quaternion.Euler(0f, prefabYRotation, 0f);
        MakeHittable(model);
        return model;
    }

    // The plain box used when no prefab is given.
    // Sizes are picked for a player that is 1 tall (0.5 when ducking).
    GameObject SpawnBox(int kind, float x)
    {
        Vector3 size;
        float centerY;
        Color color;
        if (kind == 0)      { size = new Vector3(1.6f, 0.5f, 1f); centerY = 0.25f; color = Color.yellow; }   // low
        else if (kind == 1) { size = new Vector3(1.6f, 1.0f, 1f); centerY = 1.15f; color = Color.cyan; }     // high
        else                { size = new Vector3(1.6f, 2.5f, 1f); centerY = 1.25f; color = Color.red; }      // wall

        GameObject block = GameObject.CreatePrimitive(PrimitiveType.Cube);
        block.transform.SetParent(container);
        block.transform.position = new Vector3(x, centerY, spawnZ);
        block.transform.localScale = size;
        Material material = block.GetComponent<Renderer>().material;
        material.color = color;
        if (kind == 2 && wallImages != null && wallImages.Length > 0)
        {
            material.mainTexture = wallImages[Random.Range(0, wallImages.Length)];
            material.color = Color.white;                  // show the picture's real colors
        }
        block.GetComponent<Collider>().isTrigger = true;   // so it calls OnTriggerEnter on the player
        return block;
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
