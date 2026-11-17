// GameManager.cs
// Keeps the game state (Ready, Playing, Paused, GameOver), the score and
// the speed. It also draws the simple on-screen text.

using System;
using UnityEngine;

public class GameManager : MonoBehaviour
{
    public enum State { Ready, Playing, Paused, GameOver }

    public static GameManager Instance;          // so other scripts can find it
    public static event Action OnGameStarted;    // fired every time a new run starts

    [Header("Speed")]
    public float startSpeed = 10f;        // obstacle speed at the start (units per second)
    public float speedGainPerSecond = 0.2f;
    public float maxSpeed = 25f;

    [Header("Simple scene (made by code so there is less to set up)")]
    public bool buildGround = true;
    public bool placeCamera = true;

    public State CurrentState { get; private set; }
    public float CurrentSpeed { get; private set; }
    public float Score { get; private set; }
    public bool IsPlaying { get { return CurrentState == State.Playing; } }

    private float bestScore = 0f;
    private GUIStyle textStyle;

    void Awake()
    {
        Instance = this;
        CurrentState = State.Ready;
        CurrentSpeed = startSpeed;
    }

    void Start()
    {
        if (buildGround) BuildGround();
        if (placeCamera && Camera.main != null)
        {
            Camera.main.transform.position = new Vector3(0f, 5f, -8f);
            Camera.main.transform.rotation = Quaternion.Euler(20f, 0f, 0f);
        }
    }

    void OnEnable()  { WheelInput.OnCommand += HandleCommand; }
    void OnDisable() { WheelInput.OnCommand -= HandleCommand; Time.timeScale = 1f; }

    void BuildGround()
    {
        GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
        ground.name = "Ground";
        ground.transform.position = new Vector3(0f, -0.05f, 20f);
        ground.transform.localScale = new Vector3(7f, 0.1f, 60f);
        Destroy(ground.GetComponent<Collider>());   // only for looks
        ground.GetComponent<Renderer>().material.color = new Color(0.25f, 0.25f, 0.3f);
    }

    void HandleCommand(string command)
    {
        if (command == "START")
        {
            if (CurrentState == State.Ready || CurrentState == State.GameOver) StartGame();
            else if (CurrentState == State.Paused) SetPaused(false);
        }
        else if (command == "PAUSE")
        {
            if (CurrentState == State.Playing) SetPaused(true);
            else if (CurrentState == State.Paused) SetPaused(false);
        }
        else if (command == "END")
        {
            if (CurrentState == State.Playing || CurrentState == State.Paused) GameOver();
        }
    }

    void StartGame()
    {
        Score = 0f;
        CurrentSpeed = startSpeed;
        Time.timeScale = 1f;
        CurrentState = State.Playing;
        if (OnGameStarted != null) OnGameStarted();   // player and spawner reset themselves
    }

    void SetPaused(bool paused)
    {
        // timeScale 0 stops everything that uses Time.deltaTime.
        Time.timeScale = paused ? 0f : 1f;
        CurrentState = paused ? State.Paused : State.Playing;
    }

    // Called by the player when it hits an obstacle (or by the END command).
    public void GameOver()
    {
        if (CurrentState == State.GameOver) return;
        Time.timeScale = 1f;
        CurrentState = State.GameOver;
        if (Score > bestScore) bestScore = Score;
    }

    void Update()
    {
        if (!IsPlaying) return;
        Score += Time.deltaTime * 10f;     // 10 points per second survived
        CurrentSpeed = Mathf.Min(maxSpeed, CurrentSpeed + speedGainPerSecond * Time.deltaTime);
    }

    // Very simple text on screen. No Canvas setup needed.
    void OnGUI()
    {
        if (textStyle == null)
        {
            textStyle = new GUIStyle(GUI.skin.label);
            textStyle.fontSize = 28;
            textStyle.alignment = TextAnchor.UpperCenter;
            textStyle.normal.textColor = Color.white;
        }

        Rect top = new Rect(0, 10, Screen.width, 40);
        Rect middle = new Rect(0, Screen.height * 0.35f, Screen.width, 120);

        GUI.Label(top, "Score: " + Mathf.FloorToInt(Score) + "    Best: " + Mathf.FloorToInt(bestScore), textStyle);

        if (CurrentState == State.Ready)    GUI.Label(middle, "Press START (or Enter) to play", textStyle);
        if (CurrentState == State.Paused)   GUI.Label(middle, "PAUSED", textStyle);
        if (CurrentState == State.GameOver) GUI.Label(middle, "GAME OVER\nPress START (or Enter) to play again", textStyle);
    }
}
