// Obstacle.cs
// Added by ObstacleSpawner to every obstacle. Moves it toward the player,
// grows it in when it appears, and removes it once it is behind the camera
// (box obstacles through ObstacleSpawner.Release, models destroy themselves).

using UnityEngine;

public class Obstacle : MonoBehaviour
{
    public float removeAtZ = -10f;
    public float scaleInTime = 0.25f;     // seconds to grow from tiny to full size

    // Set by ObstacleSpawner.
    [System.NonSerialized] public ObstacleSpawner owner;   // null for models (they are destroyed)
    [System.NonSerialized] public int kind;
    [System.NonSerialized] public bool inPool;   // true once it was removed (the name is from when there was a pool)

    private Vector3 fullScale = Vector3.one;
    private float halfLength = 0.5f;      // half its length along the road (trains are long)
    private float age;
    private bool growing;

    // Called each time the obstacle is placed in the world.
    public void Begin(ObstacleSpawner spawner, int obstacleKind, Vector3 scaleWhenGrown)
    {
        Begin(spawner, obstacleKind, scaleWhenGrown, scaleWhenGrown.z * 0.5f);
    }

    // halfLengthOnRoad: half its length along the road, so long trains are only
    // removed once their back end has passed.
    public void Begin(ObstacleSpawner spawner, int obstacleKind, Vector3 scaleWhenGrown, float halfLengthOnRoad)
    {
        inPool = false;
        halfLength = halfLengthOnRoad;
        owner = spawner;
        kind = obstacleKind;
        fullScale = scaleWhenGrown;
        age = 0f;
        growing = scaleInTime > 0f;
        transform.localScale = growing ? fullScale * 0.05f : fullScale;
    }

    void Update()
    {
        if (GameManager.Instance == null || !GameManager.Instance.IsPlaying) return;

        float dt = Time.deltaTime;
        transform.position += Vector3.back * GameManager.Instance.CurrentSpeed * dt;

        if (growing)
        {
            age += dt;
            float t = Mathf.Clamp(age / scaleInTime, 0f, 1f);
            float inv = 1f - t;
            float eased = 1f - inv * inv * inv;               // fast start, soft finish
            float s = 0.05f + 0.95f * eased;
            if (t >= 1f)
            {
                growing = false;
                transform.localScale = fullScale;            // exact size when finished
            }
            else
            {
                transform.localScale = fullScale * s;
            }
        }

        // Long obstacles (trains) are removed only when their back end has passed.
        float backEnd = transform.position.z + halfLength;
        if (backEnd < removeAtZ)
        {
            if (owner != null) owner.Release(this);
            else if (!inPool) { inPool = true; Destroy(gameObject); }
        }
    }
}
