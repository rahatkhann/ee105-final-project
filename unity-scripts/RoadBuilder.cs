// RoadBuilder.cs
// Builds a road by code and makes it look like the car is driving:
//   - a dark road with grass on both sides
//   - white dashed lane lines that slide toward the camera
//   - things beside the road (trees, or your own models) that slide past
//
// The car never really moves forward. The lines and the roadside objects
// move backward at the game speed and jump back to the front when they
// pass the camera. That gives an endless road.
//
// Add this to the "Game" object. Then untick "Build Ground" on GameManager.

using System.Collections.Generic;
using UnityEngine;

public class RoadBuilder : MonoBehaviour
{
    [Header("Road")]
    public float laneWidth = 2f;          // keep the same as PlayerController.laneWidth
    public float roadLength = 120f;       // how far the road reaches ahead
    public float backZ = -15f;            // things behind this jump back to the front
    public Color roadColor = new Color(0.2f, 0.2f, 0.22f);
    public Color grassColor = new Color(0.25f, 0.55f, 0.25f);

    [Header("Lane lines")]
    public float dashLength = 2f;
    public float dashSpacing = 6f;        // distance from one dash to the next

    [Header("Roadside")]
    public GameObject[] sidePrefabs;      // optional: trees, buildings, signs...
    public float sideSpacing = 12f;       // distance between roadside objects
    public float sideDistance = 6f;       // how far from the road center
    public float sidePrefabScale = 1f;

    // Everything in this list slides backward during play.
    private readonly List<Transform> movingThings = new List<Transform>();
    private float wrapLength;             // how far a thing jumps forward when it wraps
    private Transform roadRoot;           // all road pieces are kept under this object

    void Start()
    {
        roadRoot = new GameObject("Road").transform;

        // Use a length that is a whole number of dashes AND a whole number of
        // roadside objects, so nothing overlaps after wrapping around.
        wrapLength = Mathf.Ceil(roadLength / (dashSpacing * sideSpacing)) * dashSpacing * sideSpacing;

        BuildFlatParts();
        BuildLaneLines();
        BuildRoadside();
    }

    void BuildFlatParts()
    {
        float roadWidth = laneWidth * 3f + 1f;
        float middleZ = backZ + wrapLength / 2f;

        MakeBox("Road", new Vector3(0f, -0.05f, middleZ), new Vector3(roadWidth, 0.1f, wrapLength), roadColor);
        MakeBox("Grass", new Vector3(0f, -0.1f, middleZ), new Vector3(80f, 0.1f, wrapLength), grassColor);

        // solid white edge lines
        float edgeX = roadWidth / 2f - 0.15f;
        MakeBox("EdgeLeft",  new Vector3(-edgeX, 0.01f, middleZ), new Vector3(0.15f, 0.02f, wrapLength), Color.white);
        MakeBox("EdgeRight", new Vector3(edgeX, 0.01f, middleZ),  new Vector3(0.15f, 0.02f, wrapLength), Color.white);
    }

    void BuildLaneLines()
    {
        int dashCount = Mathf.RoundToInt(wrapLength / dashSpacing);
        for (int i = 0; i < dashCount; i++)
        {
            float z = backZ + i * dashSpacing;
            // two dashed lines: between lanes 0-1 and between lanes 1-2
            movingThings.Add(MakeBox("Dash", new Vector3(-laneWidth / 2f, 0.01f, z), new Vector3(0.15f, 0.02f, dashLength), Color.white));
            movingThings.Add(MakeBox("Dash", new Vector3(laneWidth / 2f, 0.01f, z),  new Vector3(0.15f, 0.02f, dashLength), Color.white));
        }
    }

    void BuildRoadside()
    {
        int count = Mathf.RoundToInt(wrapLength / sideSpacing);
        for (int i = 0; i < count; i++)
        {
            float z = backZ + i * sideSpacing;
            movingThings.Add(MakeSideObject(new Vector3(-sideDistance - Random.Range(0f, 3f), 0f, z)));
            movingThings.Add(MakeSideObject(new Vector3(sideDistance + Random.Range(0f, 3f), 0f, z + sideSpacing / 2f)));
        }
    }

    Transform MakeSideObject(Vector3 position)
    {
        GameObject thing;
        if (sidePrefabs != null && sidePrefabs.Length > 0)
        {
            thing = Instantiate(sidePrefabs[Random.Range(0, sidePrefabs.Length)], roadRoot);
            thing.transform.localScale = thing.transform.localScale * sidePrefabScale;
        }
        else
        {
            thing = MakeSimpleTree();
        }
        thing.transform.position = position;
        return thing.transform;
    }

    // A tree made of two boxes, used when no roadside models are given.
    GameObject MakeSimpleTree()
    {
        GameObject tree = new GameObject("Tree");
        tree.transform.SetParent(roadRoot);
        float height = Random.Range(2.5f, 4f);

        Transform trunk = MakeBox("Trunk", new Vector3(0f, height * 0.25f, 0f), new Vector3(0.4f, height * 0.5f, 0.4f), new Color(0.4f, 0.26f, 0.13f));
        Transform leaves = MakeBox("Leaves", new Vector3(0f, height * 0.75f, 0f), new Vector3(1.8f, height * 0.6f, 1.8f), new Color(0.13f, 0.4f, 0.16f));
        trunk.SetParent(tree.transform, false);
        leaves.SetParent(tree.transform, false);
        return tree;
    }

    // Makes a colored box with no collider (it is only for looks).
    Transform MakeBox(string boxName, Vector3 position, Vector3 size, Color color)
    {
        GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        box.name = boxName;
        box.transform.SetParent(roadRoot);
        box.transform.position = position;
        box.transform.localScale = size;
        box.GetComponent<Renderer>().material.color = color;
        Destroy(box.GetComponent<Collider>());
        return box.transform;
    }

    void Update()
    {
        if (GameManager.Instance == null || !GameManager.Instance.IsPlaying) return;

        float move = GameManager.Instance.CurrentSpeed * Time.deltaTime;
        foreach (Transform thing in movingThings)
        {
            Vector3 p = thing.position;
            p.z -= move;
            if (p.z < backZ)
            {
                p.z += wrapLength;        // jump back to the far end of the road
            }
            thing.position = p;
        }
    }
}
