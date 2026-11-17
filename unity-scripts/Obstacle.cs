// Obstacle.cs
// Added by ObstacleSpawner to every obstacle. Moves it toward the player
// and removes it once it is behind the camera.

using UnityEngine;

public class Obstacle : MonoBehaviour
{
    public float removeAtZ = -10f;

    void Update()
    {
        if (GameManager.Instance == null || !GameManager.Instance.IsPlaying) return;

        transform.position += Vector3.back * GameManager.Instance.CurrentSpeed * Time.deltaTime;

        if (transform.position.z < removeAtZ)
        {
            Destroy(gameObject);
        }
    }
}
