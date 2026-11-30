// GameManager.cs
// Keeps the game state (Menu, Playing, Paused, GameOver), the score, the
// speed and the difficulty. It also draws everything on screen: the start
// menu, the score panel and the messages. No Canvas setup needed.
//
// MENU CONTROLS (keyboard / Module 1 buttons). Moving the wheel does NOT
// work in the menu, on the pause screen or after a crash, only while driving
// (WheelInput filters that). Buttons arrive as "BTN <word>" from the board.
//   W, Up arrow, S4 (JUMP)                       = move up
//   S, Down arrow, S6 (DUCK)                     = move down
//   A / D, arrows, S2 / S8 (LEFT / RIGHT)        = change a value (Level, Difficulty, a Settings switch)
//   RIGHT on Play / Settings / How to Play       = open it
//   RIGHT or LEFT on the "Back" row of Settings  = back
//   Enter or S5 (SELECT)                         = pick
//   Esc, Backspace or holding S3 (BACK)          = back (on Settings and How to Play)
//   (S1 and S9 are off on the board: a floating pin looks like them.)
//   How to Play page: up / down scrolls when the page does not fit;
//                     any other button or key goes back
//
// WHEEL CALIBRATION: WheelInput calibrates the wheel once per game launch.
// This script draws the steps (DrawCalibration) and blocks the menu while
// they are on screen. Esc / Backspace, or holding S3 on the board, skips it.
//
// HOW IT IS DRAWN: everything uses OnGUI. Panels get rounded corners from a
// tiny texture made by code. Every fade and slide is eased in Update with
// unscaled time, so the menus keep moving even while the game is paused.
// Text is only rebuilt when it changes, so OnGUI makes no garbage each frame.

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

public class GameManager : MonoBehaviour
{
    public enum State { Menu, Ready, Playing, Paused, GameOver }   // Ready is kept for older scripts; the menu replaces it
    public enum Difficulty { Easy, Normal, Hard }   // Normal is shown as "Medium"
    public enum Level { Forest, City, USC }

    public static GameManager Instance;          // so other scripts can find it
    public static event Action OnGameStarted;    // fired every time a new run starts
    public static event Action OnGameOver;       // fired when the run ends (camera shake can use it)
    public static event Action<int> OnLevelChanged;   // RoadBuilder rebuilds the scenery
    public static event Action OnMenuOpened;     // fired when the game goes back to the menu (the car and obstacles reset behind it)

    // Settings from the menu (saved between games).
    public static bool CameraShakeOn = true;
    // The "Effects" setting: post-processing, speed lines, the speed zoom and the crash flash.
    public static bool EffectsOn { get { return Instance == null || Instance.effectsOn; } }

    [Header("Speed (these are the NORMAL values; Easy and Hard scale them)")]
    public float startSpeed = 10f;        // obstacle speed at the start (units per second)
    public float speedGainPerSecond = 0.2f;
    public float maxSpeed = 25f;

    [Header("Wheel reminder (from the current calibration, 0.55 x each pose)")]
    public float laneTurnDegrees = 50f;   // turn this far to change lanes
    public float jumpTiltDegrees = 23f;   // tilt toward you this far to jump
    public float duckTiltDegrees = 46f;   // tilt away from you this far to duck
    public float reminderSeconds = 4f;    // how long the reminder stays at the start of a run

    [Header("Menu")]
    public string gameTitle = "LANE RUNNER";
    public string gameSubtitle = "Steer, jump and duck with the wheel";   // small line under the title
    public float gameOverInputDelay = 0.8f;   // ignore input right after a crash (the wheel may still be turned)
    public float menuScrollSpeed = 6f;        // the road keeps rolling slowly behind the menu (0 = stand still)
    public float fadeSpeed = 8f;              // how fast menus and messages fade in and out (higher = faster)

    [Header("Simple scene (made by code so there is less to set up)")]
    public bool buildGround = true;
    public bool placeCamera = true;

    public State CurrentState { get; private set; }
    public float CurrentSpeed { get; private set; }
    public float Score { get; private set; }
    public bool IsPlaying { get { return CurrentState == State.Playing; } }
    public Difficulty CurrentDifficulty { get; private set; }
    public Level CurrentLevel { get; private set; }
    // The frame a run started (or was un-paused) on. The player ignores commands
    // from that frame, so the turn that picked "Play" does not also change lane.
    public int StartFrame { get; private set; }

    // How fast the road and scenery roll on screen. While playing this is exactly
    // CurrentSpeed. Behind the menu it is a slow roll, and 0 when paused or after a crash.
    public float ScrollSpeed
    {
        get
        {
            if (IsPlaying) return CurrentSpeed;
            if (CurrentState == State.Menu || CurrentState == State.Ready) return menuRoll;
            return 0f;
        }
    }

    // 0 at the start speed of this difficulty, 1 at its top speed (used by the speed effects).
    public float SpeedFraction
    {
        get
        {
            float range = MaxSpeedNow - StartSpeedNow;
            if (range <= 0.01f) return 0f;
            return Mathf.Clamp01((CurrentSpeed - StartSpeedNow) / range);
        }
    }

    // Difficulty numbers. Index = (int)Difficulty.
    static readonly float[] startSpeedScale = { 0.8f, 1f, 1.2f };
    static readonly float[] gainScale       = { 0.6f, 1f, 1.6f };
    static readonly float[] maxSpeedScale   = { 0.8f, 1f, 1.15f };
    static readonly float[] gapScale        = { 1.3f, 1f, 0.85f };
    static readonly string[] difficultyNames = { "Easy", "Medium", "Hard" };
    static readonly string[] levelNames = { "Forest", "City", "USC" };
    static readonly string[] levelInfo = { "Trees, pines and misty air", "Buildings and street lamps", "Brick halls, palm trees, cardinal and gold" };
    static readonly string[] difficultyInfo =
    {
        "Slower, more space, mostly single obstacles",
        "Lane patterns, long trains, full-width bars",
        "Fast, tight gaps, combos that need a lane change AND a jump or duck"
    };
    static readonly Color[] difficultyColors =
    {
        new Color(0.45f, 0.95f, 0.5f), new Color(1f, 0.85f, 0.3f), new Color(1f, 0.45f, 0.4f)
    };
    // Badge colors in the menu. Darker, so white text on them is easy to read.
    static readonly Color[] difficultyBadgeColors =
    {
        new Color(0.20f, 0.58f, 0.30f), new Color(0.80f, 0.55f, 0.10f), new Color(0.78f, 0.22f, 0.22f)
    };
    static readonly Color[] levelBadgeColors =
    {
        new Color(0.20f, 0.52f, 0.25f),   // Forest green
        new Color(0.30f, 0.45f, 0.62f),   // City steel blue
        new Color(0.62f, 0.10f, 0.13f)    // USC cardinal
    };
    static readonly Color[] levelEdgeColors =   // thin line along the bottom of the level badge
    {
        new Color(0.55f, 0.85f, 0.45f), new Color(0.65f, 0.80f, 0.95f), new Color(1f, 0.78f, 0.2f)
    };

    // Read by ObstacleSpawner.
    public float GapMultiplier { get { return gapScale[(int)CurrentDifficulty]; } }

    // ---- menu ----
    enum Page { Main, Settings, HowToPlay }
    private Page page = Page.Main;
    private Page prevPage = Page.Main;        // the page that fades out right after a page change
    private int selected = 0;
    static readonly string[] mainItems = { "Play", "Level", "Difficulty", "Settings", "How to Play" };
    const int ItemPlay = 0, ItemLevel = 1, ItemDifficulty = 2, ItemSettings = 3, ItemHowTo = 4;
    static readonly string[] settingsItems = { "Camera shake", "Effects", "Fullscreen", "Back" };
    private bool effectsOn = true;

    // Footer: the keys as little chips, each with what it does.
    static readonly string[] footerKeys = { "W S / S4 S6", "A D / S2 S8", "Enter / S5", "Esc / hold S3" };
    static readonly string[] footerActions = { "move", "change / pick", "pick", "back" };
    static readonly string[] howToKeys = { "Any button or key" };
    static readonly string[] howToActions = { "go back" };
    static readonly string[] howToScrollKeys = { "S4 S6 / W S / mouse wheel", "Any other button or key" };
    static readonly string[] howToScrollActions = { "scroll", "go back" };
    const string ControlsText = "W / S or S4 / S6 = move     A / D or S2 / S8 = change / pick     Enter or S5 = pick     Esc or hold S3 = back";
    const string HowToControlsText = "Any button or key to go back";
    const string HowToScrollText = "S4 / S6 (W / S, mouse wheel) = scroll     Any other button or key = back";

    // How to Play: the 9 Module 1 buttons in the order they sit on the board held upright
    // (left to right, top to bottom). The panel is numbered down the columns: S1 S4 S7 / S2 S5 S8 / S3 S6 S9.
    static readonly string[] buttonNames = { "OFF", "JUMP", "PAUSE", "LEFT", "SELECT", "RIGHT", "BACK", "DUCK", "OFF" };   // same words as the board sends
    static readonly string[] buttonChips = { "S1", "S4", "S7", "S2", "S5", "S8", "S3", "S6", "S9" };   // the panel is numbered down the columns
    static readonly string[] stepNumbers = { "1", "2", "3", "4", "5" };
    static readonly string[] stepLabels = { "", "Step 1 of 5", "Step 2 of 5", "Step 3 of 5", "Step 4 of 5", "Step 5 of 5" };
    static readonly string[] waitingDots = { "Waiting for the wheel to answer.", "Waiting for the wheel to answer..", "Waiting for the wheel to answer..." };
    static readonly string[] noAnswerDots = { "Is WheelController.ino uploaded to the board?", "Is WheelController.ino uploaded to the board? .", "Is WheelController.ino uploaded to the board? .." };
    static readonly string[] buttonMenu = { "not used", "move up", "-", "change", "pick", "change / open", "back (hold)", "move down", "not used" };
    static readonly string[] buttonGame = { "not used", "jump", "pause / go on (hold)", "lane left", "go on / play again", "lane right", "end the run (hold)", "duck", "not used" };
    private float howToScroll, howToScrollTarget;   // pixels scrolled on the How to Play page
    private float howToMaxScroll;                    // 0 = the page fits, no scrolling
    private float howToScrollStep = 60f;
    // How to Play is measured only when something changes (OnGUI runs several times a frame).
    private int howToTextVersion;                    // goes up when the How to Play text is rebuilt
    private float measureW0 = -1f, measureH0, measureW1 = -1f, measureH1;
    private bool measureTwo0, measureTwo1;
    private int measureFont0, measureFont1, measureVer0 = -1, measureVer1 = -1;
    private float gridTextW = -1f, gridLinesH;
    private int gridFont = -1;
    // Mouse hover (Unity sends no "mouse moved" event to a game, so we compare positions).
    private Vector2 lastMouse;
    private bool mouseSeen;
    private string failReasonShown, failText = "";   // the failure message, rebuilt only when the reason changes
    private GUIStyle howToStyle;                     // text on the How to Play page (a little smaller, so more fits)

    private float bestScore = 0f;
    private float runStartTime = -100f;
    private float gameOverTime = -100f;

    // ---- animation (eased in Update with unscaled time, so it also runs while paused) ----
    private float menuAlpha, hudAlpha, overlayAlpha;   // 0 = hidden, 1 = fully shown
    private State overlayState = State.Paused;         // which message the overlay shows while it fades out
    private float highlight;                            // the menu highlight glides to the selected row
    private float pageTime, menuOpenTime;               // when the page / the whole menu was opened
    private float bumpTime = -100f;                     // when Level or Difficulty last changed
    private int bumpRow = -1, bumpDir = 1;              // which row changed, and which way (-1 left, +1 right)
    private readonly float[] toggleAnim = new float[3]; // the On/Off switches slide
    private float flash;               // red flash after a crash
    private float transitionFade;      // dark fade after a restart or when going back to the menu
    private float levelDip;            // short dark dip when the level changes (hides the scenery swap)
    private float scorePulse;          // the score glows every 100 points
    private int lastHundreds;
    private float menuRoll;            // slow road roll behind the menu
    private bool newBest, newBestShown;
    private float drawAlpha = 1f;      // every panel and label is multiplied by this (used for fades)

    // ---- HUD pieces. They are made once, so OnGUI makes little garbage each frame ----
    private GUIStyle scoreStyle, bestStyle, titleStyle, subtitleStyle, hintStyle, itemStyle, rowStyle, valueStyle;
    private GUIStyle chipStyle, footStyle, stateStyle, captionStyle, smallStyle, infoStyle, bodyStyle, panelStyle;
    private int styleSize = -1;              // the UI size the font sizes were made for
    private Texture2D whiteTex;              // 1x1 white pixel for plain rectangles
    private Texture2D roundTex;              // small white square with rounded corners (for cards)
    private Texture2D shadeTex;              // dark gradient behind the menu
    private const int Corner = 10;           // rounded corner size in pixels
    private readonly GUIContent content = new GUIContent();
    private int lastScore = -1, lastBest = -1;
    private string scoreText = "";
    private static readonly Color shadowColor = new Color(0f, 0f, 0f, 0.7f);
    private static readonly Color accent = new Color(1f, 0.82f, 0.25f);
    private static readonly Color darkText = new Color(0.08f, 0.07f, 0.12f);

    // Text that only changes when a setting changes. Joining strings makes
    // garbage, so these are built again only when needed (see RefreshText).
    private string bestLine = "", bestNumberText = "0", levelInfoLine = "", difficultyInfoLine = "";
    private string reminderText = "", finalScoreText = "0", bestAfterText = "";
    private string howToWheelText = "", howToKeysText = "", howToObstacleText = "", howToCalText = "", howToAfterGridText = "";
    private string calDoneText = "", calSkipText = "", calSkipWheelText = "";
    private bool textDirty = true;
    private int remLane = int.MinValue, remJump = int.MinValue, remDuck = int.MinValue;
    private GUIStyle promptStyle, cellStyle, cellTitleStyle;   // big calibration instruction, text in the button grid

    // Same timing as WheelController.ino (CAL_GET_READY_MS, CAL_AVERAGE_MS, CAL_STILL_GYRO_DPS).
    const float CalGetReadySeconds = 1.5f;
    const float CalMeasureSeconds = 1.5f;
    const float CalStillGyro = 25f;

    // Enter Play Mode Options are on in this project (no domain reload), so static
    // fields and events keep their values from the last Play session. Clear them
    // here, before any scene object wakes up, so every Play starts fresh.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        Instance = null;
        OnGameStarted = null;
        OnGameOver = null;
        OnLevelChanged = null;
        OnMenuOpened = null;
        CameraShakeOn = true;
    }

    void Awake()
    {
        Instance = this;
        CurrentState = State.Menu;
        StartFrame = -1;
        Score = 0f;
        Time.timeScale = 1f;
        page = Page.Main;
        prevPage = Page.Main;
        selected = 0;
        howToScroll = howToScrollTarget = howToMaxScroll = 0f;
        textDirty = true;
        remLane = remJump = remDuck = int.MinValue;
        // The rest of the screen state (Enter Play Mode Options: the scene is not reloaded).
        menuAlpha = hudAlpha = overlayAlpha = 0f;
        overlayState = State.Paused;
        highlight = 0f;
        bumpTime = -100f;
        bumpRow = -1;
        bumpDir = 1;
        flash = levelDip = scorePulse = menuRoll = 0f;
        lastHundreds = 0;
        newBest = newBestShown = false;
        runStartTime = gameOverTime = -100f;
        lastScore = lastBest = -1;
        styleSize = -1;
        cellTexts = null;
        measureW0 = measureW1 = gridTextW = -1f;
        measureVer0 = measureVer1 = gridFont = -1;
        mouseSeen = false;
        failReasonShown = null;
        // We only use GUI (not GUILayout), so Unity can skip the extra "layout" call of OnGUI each frame.
        useGUILayout = false;

        // Saved choices from last time.
        CurrentDifficulty = (Difficulty)Mathf.Clamp(PlayerPrefs.GetInt("difficulty", 1), 0, 2);
        CameraShakeOn = PlayerPrefs.GetInt("cameraShake", 1) == 1;
        effectsOn = PlayerPrefs.GetInt("effects", 1) == 1;
        CurrentLevel = (Level)Mathf.Clamp(PlayerPrefs.GetInt("level", 0), 0, 2);
        bestScore = PlayerPrefs.GetFloat(BestKey, 0f);
        ApplyDifficultySpeeds();

        // When the game opens, the screen fades in from dark and the menu rows slide in.
        menuOpenTime = Time.unscaledTime;
        pageTime = Time.unscaledTime;
        transitionFade = 1f;
        toggleAnim[0] = CameraShakeOn ? 1f : 0f;
        toggleAnim[1] = effectsOn ? 1f : 0f;
        toggleAnim[2] = Screen.fullScreen ? 1f : 0f;

        // Sets frame rate, anti-aliasing, shadows, post-processing, fog and light (see that file).
        if (GetComponent<RenderSettingsSetup>() == null) gameObject.AddComponent<RenderSettingsSetup>();
    }

    void Start()
    {
        if (buildGround) BuildGround();
        if (placeCamera && Camera.main != null)
        {
            Camera.main.transform.position = new Vector3(0f, 5f, -8f);
            Camera.main.transform.rotation = Quaternion.Euler(20f, 0f, 0f);
        }
        ApplyEffects();
    }

    void OnEnable()  { WheelInput.OnCommand += HandleCommand; WheelInput.OnCalibrationDone += UseCalibratedAngles; }
    void OnDisable() { WheelInput.OnCommand -= HandleCommand; WheelInput.OnCalibrationDone -= UseCalibratedAngles; Time.timeScale = 1f; }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        // The GUI textures were made by code, so remove them too.
        if (whiteTex != null) Destroy(whiteTex);
        if (roundTex != null) Destroy(roundTex);
        if (shadeTex != null) Destroy(shadeTex);
    }

    void BuildGround()
    {
        GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
        ground.name = "Ground";
        ground.transform.position = new Vector3(0f, -0.05f, 20f);
        ground.transform.localScale = new Vector3(7f, 0.1f, 60f);
        Destroy(ground.GetComponent<Collider>());   // only for looks

        Color groundColor = new Color(0.25f, 0.25f, 0.3f);
        Renderer groundRenderer = ground.GetComponent<Renderer>();
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader != null)
        {
            Material mat = new Material(shader);
            mat.color = groundColor;
            mat.SetColor("_BaseColor", groundColor);
            mat.SetFloat("_Smoothness", 0.1f);
            groundRenderer.sharedMaterial = mat;
        }
        else
        {
            groundRenderer.material.color = groundColor;   // keep the default material
        }
    }

    // ---------------- difficulty and settings ----------------

    float StartSpeedNow { get { return startSpeed * startSpeedScale[(int)CurrentDifficulty]; } }
    float GainNow       { get { return speedGainPerSecond * gainScale[(int)CurrentDifficulty]; } }
    float MaxSpeedNow   { get { return maxSpeed * maxSpeedScale[(int)CurrentDifficulty]; } }

    void ApplyDifficultySpeeds()
    {
        CurrentSpeed = StartSpeedNow;
    }

    void ChangeDifficulty(int step)
    {
        int d = ((int)CurrentDifficulty + step + 3) % 3;
        CurrentDifficulty = (Difficulty)d;
        PlayerPrefs.SetInt("difficulty", d);
        bestScore = PlayerPrefs.GetFloat(BestKey, 0f);   // each level + difficulty has its own best
        ApplyDifficultySpeeds();
        StartBump(ItemDifficulty, step);
    }

    // Each level + difficulty pair keeps its own best score.
    string BestKey { get { return "best" + (int)CurrentLevel + "_" + (int)CurrentDifficulty; } }

    void ChangeLevel(int step)
    {
        int l = ((int)CurrentLevel + step + 3) % 3;
        CurrentLevel = (Level)l;
        PlayerPrefs.SetInt("level", l);
        bestScore = PlayerPrefs.GetFloat(BestKey, 0f);
        StartBump(ItemLevel, step);
        levelDip = 0.8f;                                  // a short dark dip hides the scenery being swapped
        if (OnLevelChanged != null) OnLevelChanged(l);   // the scenery changes right away, behind the menu
    }

    // The arrow chip on that side flashes and the new value slides in from there.
    void StartBump(int row, int step)
    {
        bumpRow = row;
        bumpDir = step < 0 ? -1 : 1;
        bumpTime = Time.unscaledTime;
        textDirty = true;
    }

    void ApplyEffects()
    {
        // Turns the post-processing Volume (bloom, color, vignette) on or off.
        Volume volume = FindAnyObjectByType<Volume>();
        if (volume != null) volume.enabled = effectsOn;
    }

    void ToggleSetting(int index)
    {
        if (index == 0)
        {
            CameraShakeOn = !CameraShakeOn;
            PlayerPrefs.SetInt("cameraShake", CameraShakeOn ? 1 : 0);
        }
        else if (index == 1)
        {
            effectsOn = !effectsOn;
            PlayerPrefs.SetInt("effects", effectsOn ? 1 : 0);
            ApplyEffects();
        }
        else if (index == 2)
        {
            Screen.fullScreen = !Screen.fullScreen;     // only does something in a built game, not the Editor
        }
    }

    // ---------------- commands ----------------

    bool WheelIsCalibrating { get { return WheelInput.Instance != null && WheelInput.Instance.IsCalibrating; } }
    // The calibration steps or the "Calibrated!" card are on screen.
    bool WheelScreenShowing { get { return WheelInput.Instance != null && WheelInput.Instance.IsShowingCalibration; } }

    // WheelInput asks this before it starts the calibration: only in the menu
    // or on the game over screen, never in the middle of a run.
    public bool CanShowWheelCalibration
    {
        get { return CurrentState == State.Menu || CurrentState == State.Ready || CurrentState == State.GameOver; }
    }

    // After a calibration: use the wheel's real trigger angles for the reminder.
    void UseCalibratedAngles()
    {
        SyncWheelAngles();
        if (CurrentState == State.Playing) runStartTime = Time.unscaledTime;   // show the reminder again
    }

    // Copies the trigger angles the wheel printed (they can arrive a little after
    // "done", for example after a reconnect), so the reminder and How to Play match.
    void SyncWheelAngles()
    {
        WheelInput wheel = WheelInput.Instance;
        if (wheel == null) return;
        if (wheel.LaneTurnDegrees > 0f) laneTurnDegrees = wheel.LaneTurnDegrees;
        if (wheel.JumpTiltDegrees > 0f) jumpTiltDegrees = wheel.JumpTiltDegrees;
        if (wheel.DuckTiltDegrees > 0f) duckTiltDegrees = wheel.DuckTiltDegrees;
    }

    void HandleCommand(string command)
    {
        if (WheelScreenShowing) return;      // the wheel is busy; the screen shows the steps
        switch (CurrentState)
        {
            case State.Menu:
            case State.Ready:    HandleMenuCommand(command); break;
            case State.Playing:  HandlePlayingCommand(command); break;
            case State.Paused:   HandlePausedCommand(command); break;
            case State.GameOver: HandleGameOverCommand(command); break;
        }
    }

    static bool IsUp(string c)     { return c == "UP" || c == "JUMP"; }
    static bool IsDown(string c)   { return c == "DOWN" || c == "DUCK"; }
    static bool IsSelect(string c) { return c == "SELECT" || c == "START"; }
    static bool IsBack(string c)   { return c == "BACK" || c == "END"; }

    void HandleMenuCommand(string c)
    {
        if (page == Page.HowToPlay)
        {
            // Tilt up / down scrolls when the page does not fit. Any other button
            // (or tilt when it fits) goes back, so the footer hint is always true.
            if ((IsUp(c) || IsDown(c)) && howToMaxScroll > 0.5f)
            {
                float step = IsUp(c) ? -howToScrollStep : howToScrollStep;
                howToScrollTarget = Mathf.Clamp(howToScrollTarget + step, 0f, howToMaxScroll);
                return;
            }
            OpenPage(Page.Main, ItemHowTo);
            return;
        }

        int count = page == Page.Main ? mainItems.Length : settingsItems.Length;

        if (IsUp(c))   { selected = (selected - 1 + count) % count; return; }
        if (IsDown(c)) { selected = (selected + 1) % count; return; }

        if (page == Page.Main)
        {
            int step = c == "LEFT" ? -1 : 1;
            bool changes = c == "LEFT" || c == "RIGHT" || IsSelect(c);
            if (selected == ItemDifficulty && changes) { ChangeDifficulty(step); return; }
            if (selected == ItemLevel && changes)      { ChangeLevel(step); return; }
            if (IsSelect(c) || c == "RIGHT") ActivateMain(selected);
        }
        else if (page == Page.Settings)
        {
            bool onBack = selected == settingsItems.Length - 1;
            if (IsBack(c) || (c == "LEFT" && onBack)) { OpenPage(Page.Main, ItemSettings); return; }
            if (onBack && (IsSelect(c) || c == "RIGHT")) { OpenPage(Page.Main, ItemSettings); return; }
            if (IsSelect(c) || c == "LEFT" || c == "RIGHT") ToggleSetting(selected);
        }
    }

    void ActivateMain(int index)
    {
        if (index == ItemPlay) StartGame();
        else if (index == ItemSettings) OpenPage(Page.Settings, 0);
        else if (index == ItemHowTo) OpenPage(Page.HowToPlay, 0);
    }

    void OpenPage(Page p, int select)
    {
        prevPage = page;              // the old page fades out while the new one slides in
        page = p;
        selected = select;
        highlight = select;           // the highlight jumps here; it only glides within a page
        pageTime = Time.unscaledTime;
        if (p == Page.HowToPlay) howToScroll = howToScrollTarget = 0f;   // start at the top
    }

    void HandlePlayingCommand(string c)
    {
        if (c == "PAUSE") SetPaused(true);
        else if (c == "END" || c == "BACK") GameOver();
    }

    void HandlePausedCommand(string c)
    {
        if (c == "PAUSE" || IsSelect(c)) SetPaused(false);
        else if (IsBack(c)) GoToMenu();
    }

    void HandleGameOverCommand(string c)
    {
        if (Time.unscaledTime - gameOverTime < gameOverInputDelay) return;
        if (IsSelect(c) || c == "JUMP" || c == "UP") StartGame();          // S4 / S5 / Enter = play again
        else if (IsBack(c) || c == "DUCK" || c == "DOWN") GoToMenu();      // S6 / hold S3 / Esc = menu
    }

    void StartGame()
    {
        if (WheelInput.Instance != null) WheelInput.Instance.OnRunStarted();   // wheel re-centers, no surprise moves
        bool restart = CurrentState == State.GameOver;   // from the menu, the scene is already reset
        Score = 0f;
        ApplyDifficultySpeeds();
        Time.timeScale = 1f;
        CurrentState = State.Playing;
        StartFrame = Time.frameCount;
        runStartTime = Time.unscaledTime;
        lastHundreds = 0;
        scorePulse = 0f;
        newBest = false;
        newBestShown = false;
        if (restart) transitionFade = 0.9f;           // a quick fade from dark hides the jump back to the start
        if (OnGameStarted != null) OnGameStarted();   // player and spawner reset themselves
        // One line per run, so the Console shows the run really started (and with what numbers).
        Debug.Log("GameManager: run started. Level " + levelNames[(int)CurrentLevel] + ", difficulty " + difficultyNames[(int)CurrentDifficulty] +
                  ", speed " + CurrentSpeed.ToString("0.0") + " (max " + MaxSpeedNow.ToString("0.0") + "), gap x" + GapMultiplier.ToString("0.00") +
                  ", timeScale " + Time.timeScale + ", listeners " + (OnGameStarted != null ? OnGameStarted.GetInvocationList().Length : 0));
    }

    void GoToMenu()
    {
        Time.timeScale = 1f;
        if (CurrentState == State.Paused && Score > bestScore) SaveBest();
        bool fromGame = CurrentState != State.Menu && CurrentState != State.Ready;
        CurrentState = State.Menu;
        OpenPage(Page.Main, 0);
        menuOpenTime = Time.unscaledTime;
        menuRoll = 0f;                                // the road starts rolling again, slowly
        if (fromGame) transitionFade = 0.9f;
        textDirty = true;
        if (OnMenuOpened != null) OnMenuOpened();     // the car and the obstacles reset behind the menu
    }

    void SetPaused(bool paused)
    {
        // timeScale 0 stops everything that uses Time.deltaTime.
        Time.timeScale = paused ? 0f : 1f;
        CurrentState = paused ? State.Paused : State.Playing;
        if (!paused) StartFrame = Time.frameCount;
    }

    void SaveBest()
    {
        bestScore = Score;
        PlayerPrefs.SetFloat(BestKey, bestScore);
        PlayerPrefs.Save();
    }

    // Called by the player when it hits an obstacle (or by the END command).
    public void GameOver()
    {
        if (CurrentState == State.GameOver) return;
        Time.timeScale = 1f;
        CurrentState = State.GameOver;
        gameOverTime = Time.unscaledTime;
        newBest = Score > bestScore;
        if (newBest) SaveBest();

        // Text for the game over card, made once here instead of every frame.
        int s = Mathf.FloorToInt(Score);
        newBestShown = newBest && s > 0;
        finalScoreText = s.ToString();
        bestAfterText = newBestShown ? "NEW BEST!" : "Best  " + Mathf.FloorToInt(bestScore);
        if (OnGameOver != null) OnGameOver();
    }

    // Called by the player when it crashes: a quick red flash (only when Effects is on).
    public void FlashScreen()
    {
        if (effectsOn) flash = 1f;
    }

    void Update()
    {
        UpdateAnimations();
        SyncWheelAngles();
        // WheelInput waits for the menu before it calibrates. If the wheel still
        // starts calibrating during a run (for example an old sketch that restarted),
        // pause so the player does not crash.
        if (IsPlaying && WheelIsCalibrating) SetPaused(true);
        if (!IsPlaying) return;
        Score += Time.deltaTime * 10f;     // 10 points per second survived
        CurrentSpeed = Mathf.Min(MaxSpeedNow, CurrentSpeed + GainNow * Time.deltaTime);

        // The score glows a little every 100 points.
        int hundreds = Mathf.FloorToInt(Score / 100f);
        if (hundreds > lastHundreds) { lastHundreds = hundreds; scorePulse = 1f; }
    }

    // Eases every fade and slide toward where it should be.
    // "1 - Exp(-speed * dt)" gives the same smoothness at any frame rate.
    void UpdateAnimations()
    {
        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);    // after a hitch, do not jump ahead
        float k = 1f - Mathf.Exp(-fadeSpeed * dt);
        bool inMenu = CurrentState == State.Menu || CurrentState == State.Ready;
        bool overlay = CurrentState == State.Paused || CurrentState == State.GameOver;
        if (overlay) overlayState = CurrentState;

        menuAlpha += ((inMenu ? 1f : 0f) - menuAlpha) * k;
        hudAlpha += ((inMenu ? 0f : 1f) - hudAlpha) * k;
        overlayAlpha += ((overlay ? 1f : 0f) - overlayAlpha) * k;
        highlight += (selected - highlight) * (1f - Mathf.Exp(-16f * dt));

        float kt = 1f - Mathf.Exp(-14f * dt);
        toggleAnim[0] += ((CameraShakeOn ? 1f : 0f) - toggleAnim[0]) * kt;
        toggleAnim[1] += ((effectsOn ? 1f : 0f) - toggleAnim[1]) * kt;
        toggleAnim[2] += ((Screen.fullScreen ? 1f : 0f) - toggleAnim[2]) * kt;

        flash = Mathf.Max(0f, flash - dt * 2.5f);
        transitionFade = Mathf.Max(0f, transitionFade - dt * 2.6f);
        levelDip = Mathf.Max(0f, levelDip - dt * 3f);
        scorePulse = Mathf.Max(0f, scorePulse - dt * 1.6f);
        if (inMenu) menuRoll = Mathf.MoveTowards(menuRoll, menuScrollSpeed, dt * 3f);
        howToScroll += (howToScrollTarget - howToScroll) * (1f - Mathf.Exp(-14f * dt));   // smooth scrolling
    }

    // ---------------- styles and text ----------------

    // Base size for all text and panels: the screen height, but smaller on
    // narrow windows so nothing runs off the sides.
    float UiSize { get { return Mathf.Max(240f, Mathf.Min(Screen.height, Screen.width * 0.62f)); } }

    void MakeStyles()
    {
        if (whiteTex == null)
        {
            whiteTex = new Texture2D(1, 1);
            whiteTex.SetPixel(0, 0, Color.white);
            whiteTex.Apply();
        }
        if (roundTex == null) roundTex = MakeRoundTexture(Corner);
        if (shadeTex == null) shadeTex = MakeShadeTexture();

        if (scoreStyle == null)
        {
            scoreStyle = NewStyle(TextAnchor.UpperCenter, true);
            bestStyle = NewStyle(TextAnchor.UpperCenter, false);
            titleStyle = NewStyle(TextAnchor.UpperCenter, true);
            subtitleStyle = NewStyle(TextAnchor.UpperCenter, false);
            hintStyle = NewStyle(TextAnchor.UpperCenter, true);
            itemStyle = NewStyle(TextAnchor.MiddleCenter, true);
            rowStyle = NewStyle(TextAnchor.MiddleLeft, true);
            valueStyle = NewStyle(TextAnchor.MiddleCenter, true);
            chipStyle = NewStyle(TextAnchor.MiddleCenter, true);
            footStyle = NewStyle(TextAnchor.MiddleLeft, false);
            stateStyle = NewStyle(TextAnchor.MiddleRight, true);
            captionStyle = NewStyle(TextAnchor.UpperLeft, true);
            smallStyle = NewStyle(TextAnchor.UpperCenter, false);
            infoStyle = NewStyle(TextAnchor.UpperLeft, false);
            bodyStyle = NewStyle(TextAnchor.UpperLeft, false);
            smallStyle.wordWrap = true;
            infoStyle.wordWrap = true;
            infoStyle.richText = true;
            bodyStyle.wordWrap = true;
            bodyStyle.richText = true;
            promptStyle = NewStyle(TextAnchor.UpperCenter, true);
            promptStyle.wordWrap = true;
            cellStyle = NewStyle(TextAnchor.UpperLeft, false);
            cellStyle.wordWrap = true;
            cellStyle.richText = true;
            cellTitleStyle = NewStyle(TextAnchor.MiddleLeft, true);
            cellTitleStyle.clipping = TextClipping.Clip;     // never spill out of a small card
            howToStyle = NewStyle(TextAnchor.UpperLeft, false);
            howToStyle.wordWrap = true;
            howToStyle.richText = true;

            // Cards: the rounded texture is drawn "9-slice", so the corners
            // keep their shape at any size.
            panelStyle = new GUIStyle();
            panelStyle.normal.background = roundTex;
            panelStyle.border = new RectOffset(Corner, Corner, Corner, Corner);
        }

        int size = Mathf.RoundToInt(UiSize);
        if (styleSize != size)
        {
            // Font sizes follow the window size so the text reads well on any window.
            styleSize = size;
            float u = size;
            scoreStyle.fontSize = Mathf.Max(20, (int)(u / 15f));
            bestStyle.fontSize = Mathf.Max(12, (int)(u / 34f));
            titleStyle.fontSize = Mathf.Max(28, (int)(u / 9f));
            subtitleStyle.fontSize = Mathf.Max(12, (int)(u / 36f));
            hintStyle.fontSize = Mathf.Max(16, (int)(u / 28f));
            itemStyle.fontSize = Mathf.Max(16, (int)(u / 22f));
            rowStyle.fontSize = Mathf.Max(15, (int)(u / 27f));
            valueStyle.fontSize = Mathf.Max(13, (int)(u / 34f));
            chipStyle.fontSize = Mathf.Max(11, (int)(u / 46f));
            footStyle.fontSize = chipStyle.fontSize;
            stateStyle.fontSize = chipStyle.fontSize;
            captionStyle.fontSize = Mathf.Max(10, (int)(u / 52f));
            smallStyle.fontSize = Mathf.Max(12, (int)(u / 40f));
            infoStyle.fontSize = Mathf.Max(12, (int)(u / 42f));
            bodyStyle.fontSize = Mathf.Max(12, (int)(u / 39f));
            promptStyle.fontSize = Mathf.Max(18, (int)(u / 21f));
            cellStyle.fontSize = Mathf.Max(10, (int)(u / 50f));
            cellTitleStyle.fontSize = chipStyle.fontSize;
            howToStyle.fontSize = Mathf.Max(11, (int)(u / 46f));
        }
    }

    GUIStyle NewStyle(TextAnchor anchor, bool bold)
    {
        GUIStyle s = new GUIStyle(GUI.skin.label);
        s.alignment = anchor;
        s.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
        s.wordWrap = false;
        s.richText = false;
        return s;
    }

    // A small white square with soft rounded corners.
    static Texture2D MakeRoundTexture(int radius)
    {
        int size = radius * 2 + 2;
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                // How far this pixel is outside the rounded shape (anti-aliased edge).
                float cx = Mathf.Clamp(x + 0.5f, radius, size - radius);
                float cy = Mathf.Clamp(y + 0.5f, radius, size - radius);
                float dx = x + 0.5f - cx, dy = y + 0.5f - cy;
                float a = Mathf.Clamp01(radius - Mathf.Sqrt(dx * dx + dy * dy) + 0.5f);
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
            }
        }
        tex.Apply();
        return tex;
    }

    // A tall, one pixel wide gradient: dark at the top and bottom of the menu, lighter in the middle.
    static Texture2D MakeShadeTexture()
    {
        const int n = 64;
        Texture2D tex = new Texture2D(1, n, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;
        for (int y = 0; y < n; y++)
        {
            float t = y / (float)(n - 1);                  // 0 = bottom row, 1 = top row
            float edge = Mathf.Abs(t - 0.55f) / 0.45f;     // 0 in the middle, 1 at the edges
            float a = Mathf.Lerp(0.38f, 0.86f, Mathf.Clamp01(edge * edge));
            tex.SetPixel(0, y, new Color(0.02f, 0.04f, 0.10f, a));
        }
        tex.Apply();
        return tex;
    }

    // Builds the menu and HUD text again, but only when something in it changed.
    void RefreshText()
    {
        int lane = Mathf.RoundToInt(laneTurnDegrees);
        int jump = Mathf.RoundToInt(jumpTiltDegrees);
        int duck = Mathf.RoundToInt(duckTiltDegrees);
        if (lane != remLane || jump != remJump || duck != remDuck)
        {
            remLane = lane; remJump = jump; remDuck = duck;
            reminderText = "Move the wheel as far as you did in calibration:  turn ~" + lane +
                           "° to change lanes,  tilt toward you ~" + jump + "° to jump,  tilt away ~" + duck + "° to duck";

            // How to Play page (the button grid is drawn separately, see DrawButtonGrid).
            howToAfterGridText =
                "After a crash:  S4 or S5 = play again,  S6 or hold S3 = menu.\n" +
                "While paused:  S5 or hold S7 = go on,  hold S3 = menu.\n" +
                "While the wheel calibrates:  hold S3 to skip.\n" +
                "If you calibrated the wheel, the board buttons only work in the menus. " +
                "If you skipped it, the buttons drive the car.";
            howToWheelText =
                "Turn left / right  =  change lane  (about " + lane + "°)\n" +
                "Tilt toward you (top toward you)  =  jump  (about " + jump + "°)\n" +
                "Tilt away (top away from you)  =  duck  (about " + duck + "°)\n" +
                "Bring the wheel back to the middle between moves.\n" +
                "The wheel only works while you are driving. In the menu, after a crash and when paused, " +
                "use the board buttons or the keyboard.";
            howToKeysText =
                "A / D  or  Left / Right  =  change lane  (menu: change, open)\n" +
                "W / S  or  Up / Down  =  jump / duck  (menu: move)\n" +
                "Enter  =  pick, go on, play again\n" +
                "P  =  pause / go on\n" +
                "Esc  or  Backspace  =  end the run, back  (skip while calibrating)";
            howToObstacleText =
                "<color=#FFD84A>Yellow bump</color>  =  jump over it\n" +
                "<color=#4FD8F0>Blue bar</color>  =  duck under it\n" +
                "<color=#E85050>Red wall / long red train</color>  =  change lane\n" +
                "Full-width bars cover every lane: you must jump or duck.";
            howToCalText =
                "The wheel is calibrated once per game launch, when it first connects (follow the steps on screen). " +
                "Restarting or going back to the menu does not calibrate again.\n" +
                "Do not want to use the wheel? Press <b>Esc</b> (or hold <b>S3</b> on the board for a second) during the calibration " +
                "to skip it, then play with the Module 1 buttons or the keyboard.";
            calDoneText =
                "Turn about " + lane + "° to change lanes\n" +
                "Tilt toward you about " + jump + "° to jump\n" +
                "Tilt away about " + duck + "° to duck";
            calSkipText =
                "Play with the Module 1 buttons (turn the selector to Module 1):\n" +
                "S2 / S8 = change lane,  S4 = jump,  S6 = duck,  S7 = pause,  S5 = pick";
            calSkipWheelText = calSkipText + "\n" +
                "The wheel still works too: turn about " + lane + "°, tilt toward you " + jump + "°, tilt away " + duck + "°.";
            howToTextVersion++;                       // the How to Play page is measured again
        }

        int b = Mathf.FloorToInt(bestScore);
        if (b != lastBest) { lastBest = b; textDirty = true; }
        if (!textDirty) return;
        textDirty = false;

        string level = levelNames[(int)CurrentLevel];
        string diff = difficultyNames[(int)CurrentDifficulty];
        bestLine = "Best: " + b + "  ·  " + level + " " + diff;
        bestNumberText = b.ToString();
        levelInfoLine = "<b>" + level + "</b>   " + levelInfo[(int)CurrentLevel];
        difficultyInfoLine = "<b>" + diff + "</b>   " + difficultyInfo[(int)CurrentDifficulty];
    }

    // ---------------- drawing helpers ----------------

    // A plain rectangle. Its alpha is multiplied by the current fade (drawAlpha).
    void DrawPanel(Rect r, Color color)
    {
        color.a *= drawAlpha;
        if (color.a <= 0.003f || r.width <= 0f || r.height <= 0f) return;
        Color old = GUI.color;
        GUI.color = color;
        GUI.DrawTexture(r, whiteTex);
        GUI.color = old;
    }

    // A card with rounded corners. Very small cards get trimmed corners instead
    // (three rectangles that do not overlap).
    void DrawCard(Rect r, Color color)
    {
        color.a *= drawAlpha;
        if (color.a <= 0.003f || r.width <= 0f || r.height <= 0f) return;
        Color old = GUI.color;
        GUI.color = color;
        if (r.width >= Corner * 2f + 2f && r.height >= Corner * 2f + 2f)
        {
            GUI.Box(r, GUIContent.none, panelStyle);
        }
        else
        {
            float c = Mathf.Min(2f, Mathf.Min(r.width, r.height) * 0.25f);
            GUI.DrawTexture(new Rect(r.x + c, r.y, r.width - 2f * c, r.height), whiteTex);
            GUI.DrawTexture(new Rect(r.x, r.y + c, c, r.height - 2f * c), whiteTex);
            GUI.DrawTexture(new Rect(r.xMax - c, r.y + c, c, r.height - 2f * c), whiteTex);
        }
        GUI.color = old;
    }

    // Text with no shadow.
    void PlainLabel(Rect r, string text, GUIStyle style, Color color)
    {
        color.a *= drawAlpha;
        if (color.a <= 0.003f) return;
        content.text = text;
        style.normal.textColor = color;
        GUI.Label(r, content, style);
    }

    // Draws a dark copy first, then the colored text on top.
    // The shadow fades together with the text.
    void ShadowLabel(Rect r, string text, GUIStyle style, Color color)
    {
        color.a *= drawAlpha;
        if (color.a <= 0.003f) return;
        content.text = text;
        float d = Mathf.Max(1f, style.fontSize * 0.06f);
        style.normal.textColor = new Color(0f, 0f, 0f, shadowColor.a * color.a);
        GUI.Label(new Rect(r.x + d, r.y + d, r.width, r.height), content, style);
        style.normal.textColor = color;
        GUI.Label(r, content, style);
    }

    // Big title text: a soft wide shadow, a sharp shadow, then the text.
    void TitleLabel(Rect r, string text, GUIStyle style, Color color)
    {
        color.a *= drawAlpha;
        if (color.a <= 0.003f) return;
        content.text = text;
        float d = Mathf.Max(1f, style.fontSize * 0.045f);
        style.normal.textColor = new Color(0f, 0f, 0f, 0.25f * color.a);
        GUI.Label(new Rect(r.x + d * 2.2f, r.y + d * 2.6f, r.width, r.height), content, style);
        style.normal.textColor = new Color(0f, 0f, 0f, 0.7f * color.a);
        GUI.Label(new Rect(r.x + d, r.y + d, r.width, r.height), content, style);
        style.normal.textColor = color;
        GUI.Label(r, content, style);
    }

    float TextWidth(string text, GUIStyle style)
    {
        content.text = text;
        return style.CalcSize(content).x;
    }

    static float EaseOut(float t) { float inv = 1f - t; return 1f - inv * inv * inv; }   // fast start, soft finish

    float Pulse { get { return 0.65f + 0.35f * Mathf.Sin(Time.unscaledTime * 3f); } }   // soft pulse, 0.3 to 1

    // ---------------- OnGUI: everything on screen ----------------

    void OnGUI()
    {
        MakeStyles();
        RefreshText();
        float w = Screen.width, h = Screen.height;
        drawAlpha = 1f;

        // A quick red flash after a crash (under everything else).
        if (flash > 0.004f) DrawPanel(new Rect(0f, 0f, w, h), new Color(1f, 0.3f, 0.2f, 0.4f * flash * flash));

        // The start menu fades in and out.
        if (menuAlpha > 0.004f)
        {
            drawAlpha = menuAlpha;
            DrawMenu();
        }

        // The score panel, and the reminder at the start of a run.
        if (hudAlpha > 0.004f)
        {
            drawAlpha = hudAlpha;
            DrawScorePanel();
            if (CurrentState == State.Playing) DrawReminder();
        }

        // PAUSED / GAME OVER card.
        if (overlayAlpha > 0.004f)
        {
            drawAlpha = overlayAlpha;
            DrawOverlay();
        }

        // A short fade from dark after a restart or when going back to the menu,
        // so the jump back to the start is not seen.
        if (transitionFade > 0.004f)
        {
            drawAlpha = 1f;
            float a = transitionFade * transitionFade * (3f - 2f * transitionFade);
            DrawPanel(new Rect(0f, 0f, w, h), new Color(0.02f, 0.03f, 0.07f, a));
        }
        // Short wheel messages ("Wheel connected", "Wheel disconnected").
        DrawWheelNotice();

        // The wheel's calibration steps, on top of everything.
        if (WheelScreenShowing)
        {
            drawAlpha = 1f;
            DrawCalibration();
        }
        drawAlpha = 1f;
    }

    // A small card for a few seconds when the wheel connects, disconnects or does not answer.
    void DrawWheelNotice()
    {
        WheelInput wheel = WheelInput.Instance;
        if (wheel == null || string.IsNullOrEmpty(wheel.Notice) || wheel.IsShowingCalibration) return;
        float age = Time.unscaledTime - wheel.NoticeTime;
        const float showFor = 4f;
        if (age < 0f || age >= showFor) return;
        drawAlpha = Mathf.Clamp01((showFor - age) / 0.5f) * Mathf.Clamp01(age / 0.2f);
        float w = Screen.width, h = Screen.height;
        float textW = Mathf.Min(w * 0.9f, TextWidth(wheel.Notice, smallStyle) + smallStyle.fontSize * 2f);
        float cardH = smallStyle.fontSize * 2.2f;
        Rect card = new Rect((w - textW) * 0.5f, h * 0.70f, textW, cardH);
        DrawCard(card, new Color(0.02f, 0.03f, 0.08f, 0.8f));
        DrawPanel(new Rect(card.x + Corner, card.y, card.width - 2f * Corner, 2f), accent);
        PlainLabel(new Rect(card.x, card.y + (cardH - smallStyle.fontSize * 1.3f) * 0.5f, card.width, cardH), wheel.Notice, smallStyle, Color.white);
        drawAlpha = 1f;
    }

    // ---------------- calibration screen ----------------

    // Shows the wheel's calibration on screen, so the Serial Monitor is not needed:
    //   a row of 5 steps (a check mark on each captured pose), the current
    //   instruction in big letters, what the wheel is doing right now
    //   ("hold still... measuring" with a bar), a clear message if a try failed,
    //   and at the end a "Calibrated!" card with the angles to use.
    void DrawCalibration()
    {
        WheelInput wheel = WheelInput.Instance;
        float w = Screen.width, h = Screen.height, ui = UiSize;
        float now = Time.unscaledTime;
        DrawPanel(new Rect(0f, 0f, w, h), new Color(0.02f, 0.03f, 0.07f, 0.86f));

        bool finished = wheel.Stage == WheelInput.CalibrationStage.Finished;
        bool asking = wheel.Stage == WheelInput.CalibrationStage.Asking;
        float pad = Mathf.Round(ui * 0.035f);
        float cardW = Mathf.Min(w * 0.94f, Mathf.Max(420f, ui * 1.15f));
        float innerW = cardW - pad * 2f;
        float cardH = Mathf.Min(h * 0.94f, Mathf.Max(360f, ui * 0.82f));
        Rect card = new Rect((w - cardW) * 0.5f, (h - cardH) * 0.5f, cardW, cardH);
        DrawCard(card, new Color(0.07f, 0.09f, 0.15f, 0.97f));
        Color top = finished ? (wheel.WasSkipped ? accent : new Color(0.45f, 0.9f, 0.5f)) : accent;
        DrawPanel(new Rect(card.x + Corner, card.y, card.width - 2f * Corner, Mathf.Max(3f, ui * 0.005f)), top);

        float x = card.x + pad;
        float y = card.y + pad * 0.7f;
        PlainLabel(new Rect(card.x, y, card.width, chipStyle.fontSize * 1.5f), "WHEEL CALIBRATION", chipStyle, accent);
        y += chipStyle.fontSize * 2.0f;

        // ---- 5 steps in a row: check mark = captured, gold = now ----
        y = DrawStepRow(wheel, x, y, innerW, finished && !wheel.WasSkipped) + pad * 0.5f;   // skipped: no check marks

        // ---- the main text ----
        string big;
        Color bigColor = Color.white;
        if (finished)
        {
            big = wheel.WasSkipped ? "Calibration skipped" : "Calibrated!";
            bigColor = wheel.WasSkipped ? accent : new Color(0.55f, 0.95f, 0.6f);
        }
        else if (asking)
        {
            big = wheel.AskAttempts > 1 ? "Still waiting for the wheel..." : "Connecting to the wheel...";   // fixed strings, no garbage
        }
        else if (wheel.CalibrationStep <= 0)
        {
            big = "Get ready...";
        }
        else
        {
            big = wheel.StepPrompt;
        }

        if (!finished && !asking && wheel.CalibrationStep > 0)
        {
            PlainLabel(new Rect(card.x, y, card.width, hintStyle.fontSize * 1.5f),
                       stepLabels[Mathf.Clamp(wheel.CalibrationStep, 0, stepLabels.Length - 1)], hintStyle, new Color(accent.r, accent.g, accent.b, 0.95f));
            y += hintStyle.fontSize * 1.6f;
        }
        content.text = big;
        float bigH = promptStyle.CalcHeight(content, innerW);
        ShadowLabel(new Rect(x, y, innerW, bigH + 4f), big, promptStyle, bigColor);
        y += bigH + pad * 0.5f;

        // ---- below it: status, failure, summary ----
        if (finished)
        {
            string text = !wheel.WasSkipped ? calDoneText : (wheel.SkipWheelWorks ? calSkipWheelText : calSkipText);
            content.text = text;
            float th = smallStyle.CalcHeight(content, innerW);
            PlainLabel(new Rect(x, y, innerW, th + 4f), text, smallStyle, new Color(1f, 1f, 1f, 0.92f));
            y += th + pad * 0.5f;
            if (wheel.WasSkipped && wheel.SkipWheelWorks && wheel.SkipUsedSaved)
            {
                PlainLabel(new Rect(x, y, innerW, smallStyle.fontSize * 1.5f), "(the wheel uses the saved calibration from the sketch)", smallStyle, new Color(1f, 1f, 1f, 0.55f));
                y += smallStyle.fontSize * 1.6f;
            }
            // The card closes by itself: a bar shows how long is left.
            float left = Mathf.Clamp01(1f - (now - wheel.FinishedTime) / Mathf.Max(0.1f, wheel.summarySeconds));
            float barW = innerW * 0.5f, barH = Mathf.Max(3f, ui * 0.006f);
            float by = card.yMax - pad - smallStyle.fontSize * 1.6f - barH * 3f;
            DrawPanel(new Rect(card.x + (card.width - barW) * 0.5f, by, barW, barH), new Color(1f, 1f, 1f, 0.15f));
            DrawPanel(new Rect(card.x + (card.width - barW) * 0.5f, by, barW * left, barH), top);
            PlainLabel(new Rect(card.x, card.yMax - pad - smallStyle.fontSize * 1.4f, card.width, smallStyle.fontSize * 1.5f),
                       "Press any button to go on", smallStyle, new Color(1f, 1f, 1f, 0.6f));
            return;
        }

        DrawCalibrationStatus(wheel, x, y, innerW, asking, now);

        // A try that failed: say why, and that it starts again (the board restarts by itself).
        float failAge = now - wheel.FailureTime;
        if (failAge >= 0f && failAge < 6f && !string.IsNullOrEmpty(wheel.FailureReason))
        {
            if (!ReferenceEquals(failReasonShown, wheel.FailureReason))
            {
                failReasonShown = wheel.FailureReason;      // build the text only when the reason changes
                failText = "That did not work: " + wheel.FailureReason + "\nStarting again from step 1.";
            }
            string fail = failText;
            content.text = fail;
            float fh = smallStyle.CalcHeight(content, innerW - pad);
            float fy = card.yMax - pad * 1.2f - smallStyle.fontSize * 1.6f - fh - pad * 0.6f;
            float a = Mathf.Clamp01((6f - failAge) / 0.6f);
            float oldAlpha = drawAlpha;
            drawAlpha = a;
            DrawCard(new Rect(x, fy - pad * 0.3f, innerW, fh + pad * 0.6f), new Color(0.55f, 0.12f, 0.12f, 0.85f));
            PlainLabel(new Rect(x + pad * 0.5f, fy, innerW - pad, fh + 4f), fail, smallStyle, Color.white);
            drawAlpha = oldAlpha;
        }

        // How to skip, always at the bottom of the card.
        PlainLabel(new Rect(card.x, card.yMax - pad - smallStyle.fontSize * 1.4f, card.width, smallStyle.fontSize * 1.5f),
                   "Esc or Backspace (or hold S3 on the board) = skip, and play with the buttons", smallStyle, new Color(1f, 1f, 1f, 0.6f));
    }

    // The 5 poses as rounded boxes joined by a line. Returns the y under the row.
    float DrawStepRow(WheelInput wheel, float x, float y, float width, bool allDone)
    {
        int n = WheelInput.CalibrationSteps;
        float node = Mathf.Round(Mathf.Min(width / (n * 1.9f), UiSize * 0.07f));
        float gap = (width - node * n) / (n - 1);
        float lineH = Mathf.Max(2f, node * 0.06f);
        // The line behind the boxes, gold up to the current step.
        int doneCount = 0;
        for (int i = 0; i < n; i++) if (allDone || wheel.IsStepCaptured(i)) doneCount++;
        DrawPanel(new Rect(x + node * 0.5f, y + (node - lineH) * 0.5f, width - node, lineH), new Color(1f, 1f, 1f, 0.15f));
        if (doneCount > 0)
        {
            // From the first box to the last captured one, and half way on to the next.
            float doneW = Mathf.Min(width - node, (doneCount - 1) * (node + gap) + (allDone ? 0f : (node + gap) * 0.5f));
            DrawPanel(new Rect(x + node * 0.5f, y + (node - lineH) * 0.5f, doneW, lineH), new Color(0.45f, 0.9f, 0.5f, 0.8f));
        }

        float pulse = 0.6f + 0.4f * Mathf.Sin(Time.unscaledTime * 5f);
        for (int i = 0; i < n; i++)
        {
            Rect r = new Rect(x + i * (node + gap), y, node, node);
            bool done = allDone || wheel.IsStepCaptured(i);
            bool current = !allDone && !done && wheel.CalibrationStep == i + 1;
            if (done)
            {
                DrawCard(r, new Color(0.30f, 0.78f, 0.40f, 1f));
                DrawCheck(r, Color.white);
            }
            else if (current)
            {
                DrawCard(new Rect(r.x - 3f, r.y - 3f, r.width + 6f, r.height + 6f), new Color(accent.r, accent.g, accent.b, 0.35f * pulse));
                DrawCard(r, accent);
                PlainLabel(r, stepNumbers[i], valueStyle, darkText);
            }
            else
            {
                DrawCard(r, new Color(1f, 1f, 1f, 0.12f));
                PlainLabel(r, stepNumbers[i], valueStyle, new Color(1f, 1f, 1f, 0.55f));
            }
            Color labelColor = current ? accent : new Color(1f, 1f, 1f, done ? 0.85f : 0.5f);
            PlainLabel(new Rect(r.x - gap * 0.5f, r.yMax + node * 0.12f, node + gap, chipStyle.fontSize * 1.5f), WheelInput.StepName(i), chipStyle, labelColor);
        }
        return y + node + node * 0.12f + chipStyle.fontSize * 1.6f;
    }

    // A check mark made of small squares (no special font character needed).
    void DrawCheck(Rect r, Color color)
    {
        float t = Mathf.Max(2f, r.width * 0.11f);           // line thickness
        // Short leg (0.24, 0.52) -> (0.42, 0.70), long leg -> (0.78, 0.30), in parts of the box.
        DrawDots(r, 0.24f, 0.52f, 0.42f, 0.70f, t, color);
        DrawDots(r, 0.42f, 0.70f, 0.78f, 0.30f, t, color);
    }

    void DrawDots(Rect r, float x0, float y0, float x1, float y1, float t, Color color)
    {
        float ax = r.x + x0 * r.width, ay = r.y + y0 * r.height;
        float bx = r.x + x1 * r.width, by = r.y + y1 * r.height;
        float len = Mathf.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay));
        int count = Mathf.Max(2, Mathf.CeilToInt(len / (t * 0.35f)));
        for (int i = 0; i <= count; i++)
        {
            float k = i / (float)count;
            float px = ax + (bx - ax) * k, py = ay + (by - ay) * k;
            DrawPanel(new Rect(px - t * 0.5f, py - t * 0.5f, t, t), color);
        }
    }

    // One line about what the wheel is doing right now, and a bar while it measures.
    void DrawCalibrationStatus(WheelInput wheel, float x, float y, float width, bool asking, float now)
    {
        string status;
        Color color = new Color(1f, 1f, 1f, 0.8f);
        float bar = -1f;
        if (asking)
        {
            int dots = (int)(now * 2f) % 3;
            status = wheel.AskAttempts > 1 ? noAnswerDots[dots] : waitingDots[dots];
            color = new Color(1f, 1f, 1f, 0.6f);
        }
        else if (wheel.CalibrationStep <= 0)
        {
            status = "The steps start in a moment.";
        }
        else if (wheel.IsMeasuring)
        {
            status = "Hold still... measuring";
            color = new Color(0.55f, 0.95f, 0.6f);
            bar = Mathf.Clamp01((now - wheel.MeasureStartTime) / CalMeasureSeconds);
        }
        else if (now - wheel.MovedTime < 2.5f)
        {
            status = "You moved. Hold still, it measures again.";
            color = new Color(1f, 0.65f, 0.35f);
        }
        else if (now - wheel.StepStartTime < CalGetReadySeconds)
        {
            status = "Get ready...";
        }
        else if (now - wheel.WheelMotionTime < 1.5f && wheel.WheelMotion >= CalStillGyro)
        {
            status = "The wheel is moving. Hold it still in this position.";
            color = new Color(1f, 0.85f, 0.4f);
        }
        else
        {
            status = wheel.CalibrationStep == 1 ? "Hold the wheel still" : "Move into position, then hold still";
        }

        // hintStyle does not wrap elsewhere; let it wrap just for this line (narrow windows).
        hintStyle.wordWrap = true;
        content.text = status;
        float sh = hintStyle.CalcHeight(content, width);
        ShadowLabel(new Rect(x, y, width, sh + 4f), status, hintStyle, color);
        hintStyle.wordWrap = false;
        y += sh + hintStyle.fontSize * 0.5f;

        if (bar >= 0f)
        {
            float barW = width * 0.6f, barH = Mathf.Max(4f, UiSize * 0.008f);
            float bx = x + (width - barW) * 0.5f;
            DrawPanel(new Rect(bx, y, barW, barH), new Color(1f, 1f, 1f, 0.15f));
            DrawPanel(new Rect(bx, y, barW * bar, barH), new Color(0.45f, 0.9f, 0.5f));
        }
    }

    // ---------------- HUD while playing ----------------

    void DrawScorePanel()
    {
        // Rebuild the score text only when the whole-number score changes.
        int s = Mathf.FloorToInt(Score);
        if (s != lastScore) { lastScore = s; scoreText = s.ToString(); }

        float h = Screen.height, ui = UiSize;
        float panelW = Mathf.Min(Screen.width * 0.9f, Mathf.Max(200f, ui * 0.48f));
        float panelH = scoreStyle.fontSize * 1.15f + bestStyle.fontSize * 1.5f + ui * 0.02f;
        Rect panel = new Rect((Screen.width - panelW) * 0.5f, h * 0.02f, panelW, panelH);
        DrawCard(panel, new Color(0f, 0f, 0f, 0.38f));

        // Colored bar on top (the difficulty color). It glows every 100 points.
        Color dc = difficultyColors[(int)CurrentDifficulty];
        float barH = Mathf.Max(2f, ui * 0.004f) * (1f + 1.5f * scorePulse);
        DrawPanel(new Rect(panel.x + Corner, panel.y, panel.width - 2f * Corner, barH), dc);

        // Speed meter along the bottom: it fills up as the run speeds up.
        float meterH = Mathf.Max(2f, ui * 0.0035f);
        Rect meter = new Rect(panel.x + Corner, panel.yMax - meterH - Mathf.Max(3f, ui * 0.006f), panel.width - 2f * Corner, meterH);
        DrawPanel(meter, new Color(1f, 1f, 1f, 0.12f));
        DrawPanel(new Rect(meter.x, meter.y, meter.width * SpeedFraction, meterH), new Color(dc.r, dc.g, dc.b, 0.9f));

        Rect scoreRect = new Rect(panel.x, panel.y + ui * 0.004f, panel.width, scoreStyle.fontSize * 1.3f);
        Rect bestRect = new Rect(panel.x, scoreRect.y + scoreStyle.fontSize * 1.12f, panel.width, bestStyle.fontSize * 1.5f);
        ShadowLabel(scoreRect, scoreText, scoreStyle, Color.Lerp(Color.white, accent, scorePulse));
        ShadowLabel(bestRect, bestLine, bestStyle, new Color(1f, 1f, 1f, 0.85f));
    }

    // The calibration reminder at the start of every run. Fades in, then out.
    void DrawReminder()
    {
        float age = Time.unscaledTime - runStartTime;
        if (age >= reminderSeconds) return;
        float a = Mathf.Clamp01((reminderSeconds - age) / 0.6f) * Mathf.Clamp01(age / 0.3f);
        float w = Screen.width, h = Screen.height;
        float textW = w * 0.84f;
        content.text = reminderText;
        float textH = smallStyle.CalcHeight(content, textW);
        float padY = smallStyle.fontSize * 0.5f;
        Rect r = new Rect(w * 0.06f, h * 0.80f, w * 0.88f, textH + padY * 2f);

        float baseAlpha = drawAlpha;
        drawAlpha = baseAlpha * a;
        DrawCard(r, new Color(0f, 0f, 0f, 0.45f));
        ShadowLabel(new Rect((w - textW) * 0.5f, r.y + padY, textW, textH + 4f), reminderText, smallStyle, Color.white);
        drawAlpha = baseAlpha;
    }

    // PAUSED or GAME OVER in a card. The card drops in a little while it fades in.
    void DrawOverlay()
    {
        float w = Screen.width, h = Screen.height, ui = UiSize;
        DrawPanel(new Rect(0f, 0f, w, h), new Color(0f, 0f, 0f, 0.3f));

        bool paused = overlayState == State.Paused;
        float titleH = titleStyle.fontSize * 1.3f;
        float lineH = hintStyle.fontSize * 1.5f;
        float scoreH = scoreStyle.fontSize * 1.25f;
        float titleW = TextWidth(paused ? "PAUSED" : "GAME OVER", titleStyle);
        float cardW = Mathf.Min(w * 0.92f, Mathf.Max(ui * 0.9f, titleW + ui * 0.12f));
        float cardH = paused ? titleH + lineH * 2f + ui * 0.05f
                             : titleH + scoreH + lineH * 3.2f + ui * 0.05f;
        float drop = (1f - drawAlpha) * ui * 0.05f;
        Rect card = new Rect((w - cardW) * 0.5f, h * 0.24f - drop, cardW, cardH);
        DrawCard(card, new Color(0.02f, 0.03f, 0.08f, 0.62f));
        Color top = paused ? accent : new Color(1f, 0.45f, 0.4f);
        DrawPanel(new Rect(card.x + Corner, card.y, card.width - 2f * Corner, Mathf.Max(3f, ui * 0.005f)), top);

        float y = card.y + ui * 0.02f;
        if (paused)
        {
            TitleLabel(new Rect(card.x, y, card.width, titleH), "PAUSED", titleStyle, Color.white);
            y += titleH;
            ShadowLabel(new Rect(card.x, y, card.width, lineH), "PAUSE or Enter to continue", hintStyle, new Color(1f, 1f, 1f, Pulse));
            y += lineH;
            ShadowLabel(new Rect(card.x, y, card.width, lineH), "BACK or Esc for the menu", hintStyle, new Color(1f, 1f, 1f, 0.8f));
            return;
        }

        TitleLabel(new Rect(card.x, y, card.width, titleH), "GAME OVER", titleStyle, top);
        y += titleH;
        ShadowLabel(new Rect(card.x, y, card.width, scoreStyle.fontSize * 1.3f), finalScoreText, scoreStyle, Color.white);
        y += scoreH;
        Color bestColor = newBestShown ? new Color(accent.r, accent.g, accent.b, Pulse) : new Color(1f, 1f, 1f, 0.75f);
        ShadowLabel(new Rect(card.x, y, card.width, lineH), bestAfterText, hintStyle, bestColor);
        y += lineH * 1.1f;

        // The hints fade in once input is accepted again.
        float hintA = Mathf.Clamp01((Time.unscaledTime - gameOverTime - gameOverInputDelay) / 0.25f);
        ShadowLabel(new Rect(card.x, y, card.width, lineH), "S4 / S5 (or Enter) to play again", hintStyle, new Color(1f, 1f, 1f, Pulse * hintA));
        y += lineH;
        ShadowLabel(new Rect(card.x, y, card.width, lineH), "S6 / hold S3 (or Esc) for the menu", hintStyle, new Color(1f, 1f, 1f, 0.8f * hintA));
    }

    // ---------------- the start menu ----------------

    float RowHeight { get { return Mathf.Round(itemStyle.fontSize * 1.6f); } }
    float RowGap    { get { return Mathf.Round(RowHeight * 0.16f); } }

    void DrawMenu()
    {
        float w = Screen.width, h = Screen.height, ui = UiSize;
        float now = Time.unscaledTime;
        float baseAlpha = drawAlpha;

        // Dark gradient over the moving scene: darker behind the title and the footer.
        Color oldColor = GUI.color;
        GUI.color = new Color(1f, 1f, 1f, baseAlpha);
        GUI.DrawTexture(new Rect(0f, 0f, w, h), shadeTex);
        GUI.color = oldColor;
        // A short dip when the level changes hides the scenery being swapped.
        if (levelDip > 0.004f) DrawPanel(new Rect(0f, 0f, w, h), new Color(0.02f, 0.04f, 0.10f, 0.75f * levelDip));

        // ---- Title: big text with a deep shadow, an underline that grows in, and a subtitle ----
        float titleTop = h * 0.055f;
        float titleH = titleStyle.fontSize * 1.25f;
        float bob = Mathf.Sin(now * 1.3f) * ui * 0.004f;          // the title floats gently
        TitleLabel(new Rect(0f, titleTop + bob, w, titleH), gameTitle, titleStyle, Color.white);

        float barH = Mathf.Max(3f, ui * 0.006f);
        float grow = EaseOut(Mathf.Clamp01((now - menuOpenTime - 0.1f) / 0.55f));
        float barW = Mathf.Min(w * 0.6f, titleStyle.fontSize * 5.5f) * grow;
        float barY = titleTop + titleH + bob;
        DrawPanel(new Rect((w - barW) * 0.5f, barY, barW, barH), accent);
        DrawPanel(new Rect((w - barW) * 0.5f, barY, barW, Mathf.Max(1f, barH * 0.35f)), new Color(1f, 1f, 1f, 0.35f));

        float subTop = titleTop + titleH + barH + ui * 0.012f;
        float subH = subtitleStyle.fontSize * 1.5f;
        float subA = Mathf.Clamp01((now - menuOpenTime - 0.25f) / 0.4f);
        ShadowLabel(new Rect(0f, subTop + bob, w, subH), gameSubtitle, subtitleStyle, new Color(1f, 1f, 1f, 0.72f * subA));

        // ---- Footer (drawn first, because it tells the page how much room is left) ----
        float footerTop = DrawFooter();

        // ---- The page. Right after a page change the old page fades out to the
        // left while the new one slides in. ----
        float panelW = Mathf.Min(w * 0.9f, Mathf.Max(340f, ui * 0.78f));
        float top = subTop + subH + ui * 0.025f;
        float bottom = footerTop - ui * 0.015f;
        float pageT = Mathf.Clamp01((now - pageTime) / 0.18f);
        if (pageT < 1f && prevPage != page)
        {
            drawAlpha = baseAlpha * (1f - pageT);
            DrawPage(prevPage, panelW, top, bottom, -pageT * ui * 0.05f, false);
        }
        drawAlpha = baseAlpha;
        DrawPage(page, panelW, top, bottom, 0f, true);
        drawAlpha = baseAlpha;
    }

    // live = the page you are on (it animates and takes the mouse).
    // The page that is fading out is drawn with live = false.
    void DrawPage(Page p, float panelW, float top, float bottom, float shiftX, bool live)
    {
        if (p == Page.Main) DrawMainPage(panelW, top, bottom, shiftX, live);
        else if (p == Page.Settings) DrawSettingsPage(panelW, top, shiftX, live);
        else DrawHowToPlay(panelW, top, bottom, shiftX, live);
    }

    // 0 -> 1 as row i slides in after its page opens (each row starts a little later).
    float RowAppear(int i)
    {
        float t = Mathf.Clamp01((Time.unscaledTime - pageTime - i * 0.04f) / 0.28f);
        return EaseOut(t);
    }

    // Where row i is drawn. While the page opens, rows slide in from the right and
    // fade in. This also sets drawAlpha for that row.
    Rect RowRect(int i, float x, float top, float width, float rowH, float step, bool live, float baseAlpha)
    {
        float appear = live ? RowAppear(i) : 1f;
        drawAlpha = baseAlpha * appear;
        return new Rect(x + (1f - appear) * rowH * 0.8f, top + i * step, width, rowH);
    }

    // 1 on the highlighted row, fading to 0 one row away (follows the gliding highlight).
    float Near(int i) { return Mathf.Clamp01(1f - Mathf.Abs(highlight - i)); }

    Color RowTextColor(float near) { return Color.Lerp(new Color(1f, 1f, 1f, 0.9f), accent, near); }

    // Mouse works too: hover selects, click picks (same as the SELECT command).
    void HandleMouse(int count, float x, float top, float width, float rowH, float step)
    {
        if (CurrentState != State.Menu && CurrentState != State.Ready) return;   // not while fading out
        if (WheelScreenShowing) return;                                          // the calibration screen is on top
        Event e = Event.current;
        // A game gets no "mouse moved" events, so compare the mouse position at each
        // repaint. Only a real move selects a row (a mouse resting on a row does not
        // fight the wheel or the keyboard).
        bool moved = false;
        if (e.type == EventType.Repaint || e.type == EventType.MouseMove)
        {
            moved = mouseSeen && (e.mousePosition.x != lastMouse.x || e.mousePosition.y != lastMouse.y);
            lastMouse = e.mousePosition;
            mouseSeen = true;
        }
        for (int i = 0; i < count; i++)
        {
            Rect row = new Rect(x, top + i * step, width, rowH);
            if (!row.Contains(e.mousePosition)) continue;
            if (moved && i != selected) selected = i;
            if (e.type == EventType.MouseDown)
            {
                selected = i;
                HandleMenuCommand("SELECT");
                e.Use();
            }
            return;
        }
    }

    // The highlight: a soft gold glow and a light fill, gliding between rows.
    void DrawHighlight(float x, float top, float width, float rowH, float step)
    {
        float baseAlpha = drawAlpha;
        drawAlpha = baseAlpha * RowAppear(selected);
        Rect hl = new Rect(x, top + highlight * step, width, rowH);
        DrawCard(new Rect(hl.x - 3f, hl.y - 3f, hl.width + 6f, hl.height + 6f), new Color(accent.r, accent.g, accent.b, 0.28f));
        DrawCard(hl, new Color(1f, 1f, 1f, 0.09f));
        float bar = Mathf.Max(4f, rowH * 0.08f);
        DrawPanel(new Rect(hl.x + bar, hl.y + rowH * 0.25f, bar, rowH * 0.5f), accent);
        drawAlpha = baseAlpha;
    }

    // Small rounded chip with an arrow. flashAmt 1 = lit up gold (just changed).
    void DrawArrowChip(Rect r, string arrow, float flashAmt, float near)
    {
        Color back = Color.Lerp(new Color(1f, 1f, 1f, 0.08f + 0.12f * near), accent, flashAmt);
        Color text = Color.Lerp(new Color(1f, 1f, 1f, 0.5f + 0.5f * near), darkText, flashAmt);
        DrawCard(r, back);
        PlainLabel(r, arrow, chipStyle, text);
    }

    // ---- main page: Play, Level, Difficulty, Settings, How to Play ----

    void DrawMainPage(float panelW, float top, float bottom, float shiftX, bool live)
    {
        float rowH = RowHeight, step = rowH + RowGap;
        float x = (Screen.width - panelW) * 0.5f + shiftX;
        if (live) HandleMouse(mainItems.Length, x, top, panelW, rowH, step);
        float baseAlpha = drawAlpha;
        float now = Time.unscaledTime;

        // 1. Row cards. Play is a gold button, the rest are dark cards.
        for (int i = 0; i < mainItems.Length; i++)
        {
            Rect row = RowRect(i, x, top, panelW, rowH, step, live, baseAlpha);
            if (i == ItemPlay)
            {
                float near = live ? Near(i) : 0f;
                float glow = 0.62f + 0.28f * near + 0.08f * near * Mathf.Sin(now * 3f);
                DrawCard(row, new Color(accent.r, accent.g, accent.b, glow));
            }
            else
            {
                DrawCard(row, new Color(0f, 0f, 0f, 0.42f));
            }
        }
        drawAlpha = baseAlpha;

        // 2. The highlight, gliding between rows.
        if (live) DrawHighlight(x, top, panelW, rowH, step);

        // 3. What is on each row.
        for (int i = 0; i < mainItems.Length; i++)
        {
            Rect row = RowRect(i, x, top, panelW, rowH, step, live, baseAlpha);
            float near = live ? Near(i) : 0f;
            if (i == ItemPlay)
            {
                PlainLabel(row, "PLAY", itemStyle, darkText);
            }
            else if (i == ItemLevel)
            {
                int l = (int)CurrentLevel;
                DrawValueRow(row, near, mainItems[i], levelNames[l], levelBadgeColors[l], levelEdgeColors[l], ItemLevel);
            }
            else if (i == ItemDifficulty)
            {
                int d = (int)CurrentDifficulty;
                DrawValueRow(row, near, mainItems[i], difficultyNames[d], difficultyBadgeColors[d], difficultyColors[d], ItemDifficulty);
            }
            else
            {
                DrawLinkRow(row, near, mainItems[i]);
            }
        }

        // 4. The best score card under the list (slides in last).
        Rect below = RowRect(mainItems.Length, x, top, panelW, rowH, step, live, baseAlpha);
        DrawBestCard(below.x, below.y, panelW, bottom);
        drawAlpha = baseAlpha;
    }

    // A row with a value you change by turning:   Level        [<]  Forest  [>]
    // The arrow on the side you turned flashes, and the new value slides in from there.
    void DrawValueRow(Rect row, float near, string label, string value, Color badge, Color edge, int rowIndex)
    {
        float pad = row.height * 0.38f;
        ShadowLabel(new Rect(row.x + pad, row.y, row.width * 0.45f, row.height), label, rowStyle, RowTextColor(near));

        float chip = Mathf.Round(row.height * 0.56f);
        float cy = row.y + (row.height - chip) * 0.5f;
        float badgeW = Mathf.Max(row.height * 2.2f, TextWidth(value, valueStyle) + row.height * 0.7f);
        Rect right = new Rect(row.xMax - pad - chip, cy, chip, chip);
        Rect badgeRect = new Rect(right.x - chip * 0.3f - badgeW, cy, badgeW, chip);
        Rect left = new Rect(badgeRect.x - chip * 0.3f - chip, cy, chip, chip);

        float since = Time.unscaledTime - bumpTime;
        bool bumped = bumpRow == rowIndex && since < 0.4f;
        float flashAmt = bumped ? 1f - since / 0.4f : 0f;
        DrawArrowChip(left, "<", bumpDir < 0 ? flashAmt : 0f, near);
        DrawArrowChip(right, ">", bumpDir > 0 ? flashAmt : 0f, near);

        // The value on a colored badge, with a thin lighter line along its bottom.
        DrawCard(badgeRect, new Color(badge.r, badge.g, badge.b, 0.95f));
        float lineH = Mathf.Max(2f, chip * 0.08f);
        DrawPanel(new Rect(badgeRect.x + Corner * 0.6f, badgeRect.yMax - lineH - 2f, badgeRect.width - Corner * 1.2f, lineH), edge);
        float slide = bumped ? (1f - EaseOut(Mathf.Clamp01(since / 0.25f))) * bumpDir * chip * 0.35f : 0f;
        float textA = bumped ? 0.3f + 0.7f * Mathf.Clamp01(since / 0.15f) : 1f;
        PlainLabel(new Rect(badgeRect.x + slide, badgeRect.y, badgeRect.width, badgeRect.height), value, valueStyle, new Color(1f, 1f, 1f, textA));
    }

    // A row that opens a page: the name, and a small ">" chip on the right.
    void DrawLinkRow(Rect row, float near, string label)
    {
        float pad = row.height * 0.38f;
        ShadowLabel(new Rect(row.x + pad, row.y, row.width - pad * 3f, row.height), label, rowStyle, RowTextColor(near));
        float chip = Mathf.Round(row.height * 0.56f);
        DrawArrowChip(new Rect(row.xMax - pad - chip, row.y + (row.height - chip) * 0.5f, chip, chip), ">", 0f, near);
    }

    // Card under the main list: the best score for this level and difficulty on the
    // left, and what the level and the difficulty mean on the right (with their colors).
    // On a small window with no room left, it is skipped.
    void DrawBestCard(float x, float y, float width, float bottom)
    {
        float pad = Mathf.Round(infoStyle.fontSize * 0.8f);
        float leftW = Mathf.Max(TextWidth(bestNumberText, rowStyle), TextWidth("BEST", captionStyle));
        leftW = Mathf.Max(leftW, width * 0.16f);
        float dot = Mathf.Round(infoStyle.fontSize * 0.55f);
        float dotX = x + pad + leftW + pad;
        float textX = dotX + dot * 1.8f;
        float textW = x + width - pad - textX;
        if (textW < 40f) return;

        content.text = levelInfoLine;
        float h1 = infoStyle.CalcHeight(content, textW);
        content.text = difficultyInfoLine;
        float h2 = infoStyle.CalcHeight(content, textW);
        float leftH = captionStyle.fontSize * 1.4f + rowStyle.fontSize * 1.35f;
        float rightH = h1 + h2 + pad * 0.3f;
        float cardH = Mathf.Max(leftH, rightH) + pad * 1.4f;
        if (y + cardH > bottom) return;

        Rect card = new Rect(x, y, width, cardH);
        DrawCard(card, new Color(0f, 0f, 0f, 0.45f));

        // Left: BEST and the number.
        float ly = card.y + (cardH - leftH) * 0.5f;
        PlainLabel(new Rect(card.x + pad, ly, leftW + pad, captionStyle.fontSize * 1.4f), "BEST", captionStyle, accent);
        ShadowLabel(new Rect(card.x + pad, ly + captionStyle.fontSize * 1.3f, leftW + pad, rowStyle.fontSize * 1.4f), bestNumberText, rowStyle, Color.white);
        DrawPanel(new Rect(card.x + pad + leftW + pad * 0.5f, card.y + pad * 0.7f, 1f, cardH - pad * 1.4f), new Color(1f, 1f, 1f, 0.15f));

        // Right: the level line and the difficulty line, each with a colored dot.
        float ty = card.y + (cardH - rightH) * 0.5f;
        DrawCard(new Rect(dotX, ty + infoStyle.fontSize * 0.35f, dot, dot), levelBadgeColors[(int)CurrentLevel]);
        PlainLabel(new Rect(textX, ty, textW, h1 + 2f), levelInfoLine, infoStyle, new Color(1f, 1f, 1f, 0.88f));
        ty += h1 + pad * 0.3f;
        DrawCard(new Rect(dotX, ty + infoStyle.fontSize * 0.35f, dot, dot), difficultyColors[(int)CurrentDifficulty]);
        PlainLabel(new Rect(textX, ty, textW, h2 + 2f), difficultyInfoLine, infoStyle, new Color(1f, 1f, 1f, 0.88f));
    }

    // ---- settings page: switches that slide ----

    void DrawSettingsPage(float panelW, float top, float shiftX, bool live)
    {
        float rowH = RowHeight, step = rowH + RowGap;
        float x = (Screen.width - panelW) * 0.5f + shiftX;
        if (live) HandleMouse(settingsItems.Length, x, top, panelW, rowH, step);
        float baseAlpha = drawAlpha;

        for (int i = 0; i < settingsItems.Length; i++)
        {
            Rect row = RowRect(i, x, top, panelW, rowH, step, live, baseAlpha);
            DrawCard(row, new Color(0f, 0f, 0f, 0.42f));
        }
        drawAlpha = baseAlpha;

        if (live) DrawHighlight(x, top, panelW, rowH, step);

        int backRow = settingsItems.Length - 1;
        for (int i = 0; i < settingsItems.Length; i++)
        {
            Rect row = RowRect(i, x, top, panelW, rowH, step, live, baseAlpha);
            float near = live ? Near(i) : 0f;
            float pad = row.height * 0.38f;
            if (i == backRow)
            {
                // "Back": a "<" chip, then the word.
                float chip = Mathf.Round(row.height * 0.56f);
                DrawArrowChip(new Rect(row.x + pad, row.y + (row.height - chip) * 0.5f, chip, chip), "<", 0f, near);
                ShadowLabel(new Rect(row.x + pad + chip * 1.4f, row.y, row.width * 0.5f, row.height), settingsItems[i], rowStyle, RowTextColor(near));
                continue;
            }

            ShadowLabel(new Rect(row.x + pad, row.y, row.width * 0.6f, row.height), settingsItems[i], rowStyle, RowTextColor(near));
            float trackH = Mathf.Round(row.height * 0.48f);
            float trackW = Mathf.Round(trackH * 2.1f);
            Rect track = new Rect(row.xMax - pad - trackW, row.y + (row.height - trackH) * 0.5f, trackW, trackH);
            PlainLabel(new Rect(track.x - row.height * 1.6f, row.y, row.height * 1.4f, row.height), SettingOn(i) ? "On" : "Off",
                       stateStyle, new Color(1f, 1f, 1f, 0.55f + 0.45f * near));
            DrawSwitch(track, toggleAnim[i]);
        }
        drawAlpha = baseAlpha;
    }

    bool SettingOn(int i)
    {
        if (i == 0) return CameraShakeOn;
        if (i == 1) return effectsOn;
        return Screen.fullScreen;
    }

    // An On/Off switch: the knob slides across and the track turns gold when on.
    void DrawSwitch(Rect track, float on)
    {
        DrawCard(track, Color.Lerp(new Color(1f, 1f, 1f, 0.16f), new Color(accent.r, accent.g, accent.b, 0.95f), on));
        float inset = Mathf.Max(2f, Mathf.Round(track.height * 0.12f));
        float knob = track.height - inset * 2f;
        float kx = Mathf.Lerp(track.x + inset, track.xMax - inset - knob, on);
        DrawCard(new Rect(kx, track.y + inset, knob, knob), Color.white);
    }

    // ---- how to play page ----

    // Every control on one page: the 9 Module 1 buttons as a 3 x 3 grid (what each
    // does in the menu and in the game), the wheel moves, the keyboard keys, the
    // obstacles and the calibration. Wide windows get two columns. If it still does
    // not fit, the page scrolls (tilt up / down, W / S, or the mouse wheel).
    void DrawHowToPlay(float panelW, float top, float bottom, float shiftX, bool live)
    {
        float baseAlpha = drawAlpha;
        float appear = live ? RowAppear(0) : 1f;
        drawAlpha = baseAlpha * appear;
        float w = Screen.width;
        float boxW = Mathf.Min(w * 0.94f, Mathf.Max(panelW, UiSize * 1.5f));   // wider than the menu, so two columns fit
        float x = (w - boxW) * 0.5f + shiftX + (1f - appear) * RowHeight * 0.8f;
        float boxH = Mathf.Max(bodyStyle.fontSize * 6f, bottom - top);
        Rect box = new Rect(x, top, boxW, boxH);
        DrawCard(box, new Color(0f, 0f, 0f, 0.55f));

        // Gold header strip with the page name.
        float headH = Mathf.Round(valueStyle.fontSize * 1.9f);
        Rect head = new Rect(box.x, box.y, box.width, headH);
        DrawCard(head, new Color(accent.r, accent.g, accent.b, 0.9f));
        PlainLabel(head, "HOW TO PLAY", valueStyle, darkText);

        // The area the page content is drawn in (it is clipped to this area).
        float m = howToStyle.fontSize;
        Rect view = new Rect(box.x + m, head.yMax + m * 0.6f, box.width - m * 2f, box.yMax - head.yMax - m * 1.1f);
        if (view.height < 10f || view.width < 40f) { drawAlpha = baseAlpha; return; }
        float colGap = m * 1.5f;
        bool twoCols = (view.width - colGap) * 0.5f >= howToStyle.fontSize * 20f;

        // Measure first. If it does not fit, leave room for the scroll bar and measure again.
        float contentW = view.width;
        float contentH = MeasureHowTo(contentW, colGap, twoCols);
        float barRoom = Mathf.Max(6f, m * 0.6f);
        if (contentH > view.height)
        {
            contentW = view.width - barRoom;
            contentH = MeasureHowTo(contentW, colGap, twoCols);
        }
        float maxScroll = Mathf.Max(0f, contentH - view.height);

        if (live)
        {
            howToMaxScroll = maxScroll;
            howToScrollStep = Mathf.Max(40f, view.height * 0.35f);
            // Mouse wheel scrolls too.
            Event e = Event.current;
            if (maxScroll > 0f && e != null && e.type == EventType.ScrollWheel && box.Contains(e.mousePosition))
            {
                howToScrollTarget += e.delta.y * m * 1.5f;
                e.Use();
            }
            howToScrollTarget = Mathf.Clamp(howToScrollTarget, 0f, maxScroll);
        }
        float scroll = Mathf.Clamp(howToScroll, 0f, maxScroll);

        // Scroll bar on the right, only when needed.
        if (maxScroll > 0f)
        {
            float trackW = Mathf.Max(3f, barRoom * 0.45f);
            Rect track = new Rect(view.xMax - trackW, view.y, trackW, view.height);
            DrawPanel(track, new Color(1f, 1f, 1f, 0.1f));
            float thumbH = Mathf.Max(m * 2f, view.height * view.height / contentH);
            float thumbY = view.y + (view.height - thumbH) * (scroll / maxScroll);
            DrawPanel(new Rect(track.x, thumbY, trackW, thumbH), new Color(accent.r, accent.g, accent.b, 0.8f));
        }

        GUI.BeginGroup(view);                    // inside the group (0, 0) is the top left of 'view', and nothing draws outside it
        LayoutHowTo(contentW, colGap, twoCols, true, -scroll);
        GUI.EndGroup();
        drawAlpha = baseAlpha;
    }

    // The height of the How to Play content. OnGUI runs several times per frame,
    // so the last two answers are kept and only measured again when the width,
    // the font size or the text changed.
    float MeasureHowTo(float width, float colGap, bool twoCols)
    {
        int font = howToStyle.fontSize;
        if (width == measureW0 && twoCols == measureTwo0 && font == measureFont0 && howToTextVersion == measureVer0) return measureH0;
        if (width == measureW1 && twoCols == measureTwo1 && font == measureFont1 && howToTextVersion == measureVer1) return measureH1;
        float h = LayoutHowTo(width, colGap, twoCols, false, 0f);
        // Keep this one, and move the older one down.
        measureW1 = measureW0; measureH1 = measureH0; measureTwo1 = measureTwo0; measureFont1 = measureFont0; measureVer1 = measureVer0;
        measureW0 = width; measureH0 = h; measureTwo0 = twoCols; measureFont0 = font; measureVer0 = howToTextVersion;
        return h;
    }

    // Lays out (and draws when draw is true) the How to Play content inside the
    // clipped area, starting at y = yStart. Returns the height of the content.
    float LayoutHowTo(float width, float colGap, bool twoCols, bool draw, float yStart)
    {
        float colW = twoCols ? (width - colGap) * 0.5f : width;
        float rightX = twoCols ? colW + colGap : 0f;
        float sectionGap = Mathf.Round(howToStyle.fontSize * 0.9f);

        // Left column (or the top): the buttons, then the calibration note.
        float yl = yStart;
        yl = HowToHeader(0f, yl, colW, "BOARD BUTTONS   (turn the selector to Module 1)", draw);
        yl = DrawButtonGrid(0f, yl, colW, draw);
        yl = HowToText(0f, yl, colW, howToAfterGridText, cellStyle, draw) + sectionGap;
        if (twoCols)
        {
            yl = HowToHeader(0f, yl, colW, "CALIBRATION", draw);
            yl = HowToText(0f, yl, colW, howToCalText, howToStyle, draw) + sectionGap;
        }

        // Right column (or below the buttons): the wheel, the keyboard and the obstacles.
        float yr = twoCols ? yStart : yl;
        yr = HowToHeader(rightX, yr, colW, "STEERING WHEEL", draw);
        yr = HowToText(rightX, yr, colW, howToWheelText, howToStyle, draw) + sectionGap;
        yr = HowToHeader(rightX, yr, colW, "KEYBOARD", draw);
        yr = HowToText(rightX, yr, colW, howToKeysText, howToStyle, draw) + sectionGap;
        yr = HowToHeader(rightX, yr, colW, "OBSTACLES", draw);
        yr = HowToText(rightX, yr, colW, howToObstacleText, howToStyle, draw) + sectionGap;
        if (!twoCols)
        {
            yr = HowToHeader(rightX, yr, colW, "CALIBRATION", draw);
            yr = HowToText(rightX, yr, colW, howToCalText, howToStyle, draw) + sectionGap;
        }
        return Mathf.Max(yl, yr) - sectionGap - yStart;
    }

    // A small gold section title with a thin line under it. Returns the y below it.
    float HowToHeader(float x, float y, float width, string title, bool draw)
    {
        float h = Mathf.Round(captionStyle.fontSize * 1.7f);
        if (draw)
        {
            PlainLabel(new Rect(x, y, width, h), title, captionStyle, accent);
            DrawPanel(new Rect(x, y + h - 2f, width, 1f), new Color(accent.r, accent.g, accent.b, 0.35f));
        }
        return y + h + Mathf.Round(captionStyle.fontSize * 0.4f);
    }

    // Wrapped rich text (for the colored words). GUI.color fades the colored words too.
    float HowToText(float x, float y, float width, string text, GUIStyle style, bool draw)
    {
        content.text = text;
        float h = style.CalcHeight(content, width);
        if (draw) RichLabel(new Rect(x, y, width, h + 4f), text, style, new Color(1f, 1f, 1f, 0.9f));
        return y + h;
    }

    // Rich text label with no shadow (colored words would get a colored shadow too).
    void RichLabel(Rect r, string text, GUIStyle style, Color color)
    {
        if (drawAlpha * color.a <= 0.003f) return;
        content.text = text;
        style.normal.textColor = color;
        Color old = GUI.color;
        GUI.color = new Color(1f, 1f, 1f, drawAlpha);
        GUI.Label(r, content, style);
        GUI.color = old;
    }

    // The Module 1 buttons, laid out like the panel: S1 S4 S7 / S2 S5 S8 / S3 S6 S9.
    // Each card: the S number, the action, and what it does in the menu and in the game.
    private string[] cellTexts;

    float DrawButtonGrid(float x, float y, float width, bool draw)
    {
        if (cellTexts == null)
        {
            cellTexts = new string[9];
            for (int i = 0; i < 9; i++)
            {
                cellTexts[i] = "<color=#FFD84A>Menu</color>  " + buttonMenu[i] + "\n<color=#8FD8FF>Game</color>  " + buttonGame[i];
            }
        }
        float gap = Mathf.Max(3f, Mathf.Round(cellStyle.fontSize * 0.5f));
        float cellW = (width - gap * 2f) / 3f;
        float p = Mathf.Round(cellStyle.fontSize * 0.55f);
        float chipH = Mathf.Round(chipStyle.fontSize * 1.6f);
        float chipW = Mathf.Round(chipStyle.fontSize * 2.4f);
        float textW = Mathf.Max(10f, cellW - p * 2f);

        // Every card is as tall as the tallest one, so the grid stays even.
        // (Measured again only when the width or the font size changes.)
        if (textW != gridTextW || cellStyle.fontSize != gridFont)
        {
            gridTextW = textW;
            gridFont = cellStyle.fontSize;
            gridLinesH = 0f;
            for (int i = 0; i < 9; i++)
            {
                content.text = cellTexts[i];
                gridLinesH = Mathf.Max(gridLinesH, cellStyle.CalcHeight(content, textW));
            }
        }
        float linesH = gridLinesH;
        float cellH = p + chipH + p * 0.4f + linesH + p;

        if (draw)
        {
            for (int i = 0; i < 9; i++)
            {
                int col = i % 3, row = i / 3;
                Rect r = new Rect(x + col * (cellW + gap), y + row * (cellH + gap), cellW, cellH);
                DrawCard(r, new Color(1f, 1f, 1f, 0.08f));
                Rect chip = new Rect(r.x + p, r.y + p, chipW, chipH);
                DrawCard(chip, accent);
                PlainLabel(chip, buttonChips[i], chipStyle, darkText);
                PlainLabel(new Rect(chip.xMax + p * 0.6f, chip.y, r.xMax - chip.xMax - p * 1.4f, chipH), buttonNames[i], cellTitleStyle, Color.white);
                RichLabel(new Rect(r.x + p, chip.yMax + p * 0.4f, textW, linesH + 4f), cellTexts[i], cellStyle, new Color(1f, 1f, 1f, 0.85f));
            }
        }
        return y + cellH * 3f + gap * 2f + gap;
    }

    // ---- footer ----

    // A band along the bottom: the controls as small key chips, then the
    // calibration reminder. Returns the top of the band, so the page knows where to stop.
    float DrawFooter()
    {
        float w = Screen.width, h = Screen.height, ui = UiSize;
        bool howTo = page == Page.HowToPlay;
        float pad = Mathf.Round(ui * 0.014f);
        float chipH = Mathf.Round(chipStyle.fontSize * 1.75f);
        float textW = w * 0.9f;
        float remH = 0f;
        if (!howTo)
        {
            content.text = reminderText;
            remH = smallStyle.CalcHeight(content, textW);
        }
        float footerH = pad + chipH + (remH > 0f ? pad * 0.6f + remH : 0f) + pad;
        float footerTop = h - footerH;

        DrawPanel(new Rect(0f, footerTop, w, footerH), new Color(0f, 0f, 0f, 0.3f));
        DrawPanel(new Rect(0f, footerTop, w, 1f), new Color(1f, 1f, 1f, 0.1f));

        float y = footerTop + pad;
        if (howTo && howToMaxScroll > 0.5f) DrawKeyRow(howToScrollKeys, howToScrollActions, HowToScrollText, y, chipH);
        else if (howTo) DrawKeyRow(howToKeys, howToActions, HowToControlsText, y, chipH);
        else DrawKeyRow(footerKeys, footerActions, ControlsText, y, chipH);

        if (remH > 0f)
        {
            ShadowLabel(new Rect((w - textW) * 0.5f, y + chipH + pad * 0.6f, textW, remH + 4f), reminderText, smallStyle,
                        new Color(accent.r, accent.g, accent.b, 0.9f));
        }
        return footerTop;
    }

    // One centered row of  [key] what it does   [key] what it does ...
    // If the window is too narrow for the chips, plain text is used instead.
    void DrawKeyRow(string[] keys, string[] actions, string plainText, float y, float chipH)
    {
        float w = Screen.width;
        float chipPad = chipStyle.fontSize * 0.6f;
        float space = chipStyle.fontSize * 0.45f;      // between a chip and its word
        float groupGap = chipStyle.fontSize * 1.4f;    // between one pair and the next

        float total = 0f;
        for (int i = 0; i < keys.Length; i++)
        {
            if (i > 0) total += groupGap;
            total += TextWidth(keys[i], chipStyle) + chipPad * 2f + space + TextWidth(actions[i], footStyle);
        }
        if (total > w * 0.96f)
        {
            ShadowLabel(new Rect(w * 0.03f, y, w * 0.94f, chipH * 2f), plainText, smallStyle, new Color(1f, 1f, 1f, 0.75f));
            return;
        }

        float x = (w - total) * 0.5f;
        for (int i = 0; i < keys.Length; i++)
        {
            if (i > 0) x += groupGap;
            float kw = TextWidth(keys[i], chipStyle) + chipPad * 2f;
            Rect chip = new Rect(x, y, kw, chipH);
            DrawCard(chip, new Color(1f, 1f, 1f, 0.14f));
            PlainLabel(chip, keys[i], chipStyle, Color.white);
            x += kw + space;
            float aw = TextWidth(actions[i], footStyle);
            PlainLabel(new Rect(x, y, aw + 4f, chipH), actions[i], footStyle, new Color(1f, 1f, 1f, 0.7f));
            x += aw;
        }
    }
}
