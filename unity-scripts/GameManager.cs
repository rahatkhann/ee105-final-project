// GameManager.cs
// Keeps the game state (Ready, Playing, Paused, GameOver), the score and
// the speed. It also draws the simple on-screen text.
//
// The whole game can be played with just the wheel:
//   - tilt UP (JUMP) starts a run, and starts a new one after a crash
//   - the calibration prompts from the wheel are shown on screen
//   - a crash tells the wheel to flash its LED and buzz
// Keyboard: Enter = start, P = pause, Esc = end, C = calibrate the wheel.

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

    [Header("Wheel")]
    public bool tiltUpToStart = true;     // JUMP starts the game, so no button is needed
    public float restartDelay = 1.5f;     // seconds after a crash before JUMP can restart

    [Header("Crash")]
    public float shakeTime = 0.35f;       // camera shake after a crash (0 = off)
    public float shakeAmount = 0.25f;

    [Header("Simple scene (made by code so there is less to set up)")]
    public bool buildGround = true;       // untick this if RoadBuilder is used
    public bool placeCamera = true;

    public State CurrentState { get; private set; }
    public float CurrentSpeed { get; private set; }
    public float Score { get; private set; }
    public bool IsPlaying { get { return CurrentState == State.Playing; } }
    // The frame the run started (or was un-paused) on. The player ignores the
    // command from that frame, so the starting tilt does not also make it jump.
    public int StartFrame { get; private set; }

    private float bestScore = 0f;
    private float gameOverTime = -100f;
    private Vector3 cameraHome;
    private GUIStyle textStyle;
    private GUIStyle smallStyle;
    private GUIStyle boxStyle;
    private GUIStyle calibrationStyle;

    void Awake()
    {
        Instance = this;
        CurrentState = State.Ready;
        CurrentSpeed = startSpeed;
        StartFrame = -1;
    }

    void Start()
    {
        if (buildGround && GetComponent<RoadBuilder>() == null) BuildGround();
        if (placeCamera && Camera.main != null)
        {
            Camera.main.transform.position = new Vector3(0f, 5f, -8f);
            Camera.main.transform.rotation = Quaternion.Euler(20f, 0f, 0f);
        }
        if (Camera.main != null) cameraHome = Camera.main.transform.position;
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

    bool WheelIsCalibrating()
    {
        return WheelInput.Instance != null && WheelInput.Instance.IsCalibrating;
    }

    void HandleCommand(string command)
    {
        if (WheelIsCalibrating()) return;    // the wheel sends nothing useful while calibrating

        bool canStart = CurrentState == State.Ready ||
                        (CurrentState == State.GameOver && Time.unscaledTime - gameOverTime >= restartDelay);

        if (command == "START")
        {
            if (canStart) StartGame();
            else if (CurrentState == State.Paused) SetPaused(false);
        }
        else if (command == "JUMP" && tiltUpToStart)
        {
            if (canStart) StartGame();
            else if (CurrentState == State.Paused) SetPaused(false);
        }
        else if (command == "PAUSE")
        {
            if (CurrentState == State.Playing) SetPaused(true);
            else if (CurrentState == State.Paused) SetPaused(false);
        }
        else if (command == "END")
        {
            if (CurrentState == State.Playing || CurrentState == State.Paused) EndRun(false);
        }
    }

    void StartGame()
    {
        Score = 0f;
        CurrentSpeed = startSpeed;
        Time.timeScale = 1f;
        CurrentState = State.Playing;
        StartFrame = Time.frameCount;
        if (OnGameStarted != null) OnGameStarted();   // player and spawner reset themselves
    }

    void SetPaused(bool paused)
    {
        // timeScale 0 stops everything that uses Time.deltaTime.
        Time.timeScale = paused ? 0f : 1f;
        CurrentState = paused ? State.Paused : State.Playing;
        if (!paused) StartFrame = Time.frameCount;
    }

    // Called by the player when it hits an obstacle.
    public void GameOver()
    {
        EndRun(true);
    }

    void EndRun(bool crashed)
    {
        if (CurrentState == State.GameOver) return;
        Time.timeScale = 1f;
        CurrentState = State.GameOver;
        gameOverTime = Time.unscaledTime;
        if (Score > bestScore) bestScore = Score;

        if (crashed && WheelInput.Instance != null)
        {
            WheelInput.Instance.SendCrash();   // red LED + vibration motor on the wheel
        }
        if (!crashed) gameOverTime -= restartDelay;   // ended on purpose: no wait needed
    }

    void Update()
    {
        UpdateCameraShake();

        // Calibrating in the middle of a run? Pause so the player does not crash.
        if (IsPlaying && WheelIsCalibrating()) SetPaused(true);

        if (!IsPlaying) return;
        Score += Time.deltaTime * 10f;     // 10 points per second survived
        CurrentSpeed = Mathf.Min(maxSpeed, CurrentSpeed + speedGainPerSecond * Time.deltaTime);
    }

    void UpdateCameraShake()
    {
        if (Camera.main == null || shakeTime <= 0f) return;
        float sinceCrash = Time.unscaledTime - gameOverTime;
        if (CurrentState == State.GameOver && sinceCrash >= 0f && sinceCrash < shakeTime)
        {
            float strength = shakeAmount * (1f - sinceCrash / shakeTime);   // fades out
            Camera.main.transform.position = cameraHome + UnityEngine.Random.insideUnitSphere * strength;
        }
        else
        {
            Camera.main.transform.position = cameraHome;
        }
    }

    // ---------------- on-screen text (no Canvas setup needed) ----------------

    void MakeStyles()
    {
        textStyle = new GUIStyle(GUI.skin.label);
        textStyle.fontSize = 28;
        textStyle.alignment = TextAnchor.UpperCenter;
        textStyle.normal.textColor = Color.white;

        smallStyle = new GUIStyle(textStyle);
        smallStyle.fontSize = 18;
        smallStyle.alignment = TextAnchor.LowerLeft;

        boxStyle = new GUIStyle(GUI.skin.box);
        Texture2D dark = new Texture2D(1, 1);
        dark.SetPixel(0, 0, new Color(0f, 0f, 0f, 0.6f));
        dark.Apply();
        boxStyle.normal.background = dark;

        calibrationStyle = new GUIStyle(textStyle);
        calibrationStyle.fontSize = 22;
        calibrationStyle.wordWrap = true;
    }

    void OnGUI()
    {
        if (textStyle == null) MakeStyles();

        Rect top = new Rect(0, 10, Screen.width, 40);
        GUI.Label(top, "Score: " + Mathf.FloorToInt(Score) + "    Best: " + Mathf.FloorToInt(bestScore), textStyle);

        DrawWheelStatus();

        if (WheelIsCalibrating())
        {
            DrawCalibration();
            return;
        }

        string start = tiltUpToStart ? "Tilt UP (or press Enter) to " : "Press START (or Enter) to ";
        string message = null;
        if (CurrentState == State.Ready)
        {
            message = start + "play\n\nTurn = change lane   Tilt up = jump   Tilt down = duck";
        }
        else if (CurrentState == State.Paused)
        {
            message = "PAUSED\n" + start + "keep going";
        }
        else if (CurrentState == State.GameOver)
        {
            bool waiting = Time.unscaledTime - gameOverTime < restartDelay;
            message = "GAME OVER\nScore: " + Mathf.FloorToInt(Score) + (waiting ? "" : "\n" + start + "play again");
        }

        if (message != null)
        {
            Rect middle = new Rect(Screen.width * 0.1f, Screen.height * 0.3f, Screen.width * 0.8f, 170);
            GUI.Box(middle, GUIContent.none, boxStyle);
            GUI.Label(new Rect(middle.x, middle.y + 15, middle.width, middle.height - 15), message, textStyle);
        }
    }

    // Bottom-left: is the wheel plugged in?
    void DrawWheelStatus()
    {
        string status;
        WheelInput wheel = WheelInput.Instance;
        if (wheel == null || !wheel.useSerial) status = "Keyboard only";
        else if (wheel.IsConnected) status = "Wheel connected (" + wheel.ConnectedPort + ")   C = calibrate";
        else status = "Wheel not found, looking...   (keyboard works)";

        GUI.Label(new Rect(12, Screen.height - 40, Screen.width, 30), status, smallStyle);
    }

    // Shows the wheel's calibration prompts, so the Serial Monitor is not needed.
    void DrawCalibration()
    {
        Rect area = new Rect(Screen.width * 0.08f, Screen.height * 0.2f, Screen.width * 0.84f, 290);
        GUI.Box(area, GUIContent.none, boxStyle);

        string text = "CALIBRATING THE WHEEL\n";
        foreach (string line in WheelInput.Instance.RecentMessages)
        {
            text += "\n" + line;
        }
        GUI.Label(new Rect(area.x + 15, area.y + 15, area.width - 30, area.height - 30), text, calibrationStyle);
    }
}
