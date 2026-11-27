// WheelInput.cs
// Reads the steering wheel (Arduino) over USB serial and turns each line
// into a game command: LEFT, RIGHT, JUMP, DUCK, START, PAUSE, END
// (and UP, DOWN, SELECT, BACK from the Module 1 buttons).
// The keyboard always works too, so the game can be tested without the wheel.
//
// Other scripts listen like this:
//     WheelInput.OnCommand += MyFunction;     // void MyFunction(string command)
//
// CALIBRATION: ONCE PER GAME LAUNCH
//   Each time the game runs (each Play press in the Editor, or starting a
//   built game), the wheel is calibrated once, the first time it connects.
//   GameManager shows the steps on screen, so the Serial Monitor is not needed.
//   After that there are no more calibrations until the game is started again:
//   the menu, game over, restarting and changing the level never calibrate.
//
//   The "handshake" with the board (see the top of WheelController.ino):
//     1. The port opens. We send "h" (hello). Any command stops a freshly
//        started board from calibrating by itself, so it never starts twice.
//     2. A moment later we send "c" once. The board answers
//        "# ===== CALIBRATION START =====" and then the steps.
//        No answer after answerTimeout seconds? We ask once more, then give up
//        (the menu shows, the keyboard works, and we try again if the wheel
//        connects again).
//     3. "# ===== CALIBRATION DONE ..." or "# ===== CALIBRATION SKIPPED ..."
//        ends it. A short summary card shows the angles, then the menu.
//   SKIP: Esc or Backspace on the keyboard (we send "s"), or hold S7 on the board
//   for about a second.
//   The board then runs with its last good (or saved) calibration, and the
//   Module 1 buttons work for everything.
//   If the wheel is not plugged in when the game starts, the menu shows and
//   the keyboard works. We try to open the port again every few seconds; when
//   the wheel connects, it is calibrated then (still only once). If a run is
//   going on at that moment, we wait until the menu or game over screen.
//   If the wheel connects again later (cable wiggle), we send back the same
//   calibration ("L,..." line) instead of calibrating again.
//
// SETUP NEEDED IN UNITY (once):
//   Edit > Project Settings > Player > Other Settings >
//     Api Compatibility Level = .NET Framework   (needed for System.IO.Ports)
//     Active Input Handling   = Both             (needed for Input.GetKeyDown)

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO.Ports;
using System.Threading;
using UnityEngine;

public class WheelInput : MonoBehaviour
{
    [Header("Serial port")]
    public bool useSerial = true;
    public string portName = "COM3";      // Windows: COM3, COM4... Mac: /dev/cu.usbmodemXXXX
    public int baudRate = 115200;         // must match SERIAL_BAUD in the Arduino sketch
    public bool logSerialLines = false;   // print every line from the wheel in the Console

    [Header("Wheel moves")]
    public bool buttonsOffWhileDrivingWithWheel = true;   // calibrated wheel: board buttons only work in the menus
    public bool wheelMotionOnlyInGame = true;   // turning / tilting only works during a run (menu = buttons and keyboard)
    public float runStartIgnoreSeconds = 0.4f;  // ignore wheel moves for this long when a run starts
    private float ignoreWheelMotionUntil = 0f;
    public float reconnectSeconds = 1.5f; // while the wheel is not connected, try to open the port this often

    [Header("Calibration (once per game launch)")]
    public bool calibrateOnConnect = true;     // calibrate once when the wheel first connects (off = use the board's own values)
    public float calibrateDelay = 0.5f;        // seconds after connecting before asking the wheel to calibrate
    public float answerTimeout = 4f;           // seconds to wait for the wheel to start calibrating before asking again
    public float summarySeconds = 2.5f;        // how long the "Calibrated!" card stays (any button closes it sooner)
    [HideInInspector]
    public KeyCode calibrateKey = KeyCode.C;   // not used any more: the wheel is calibrated once per launch (kept so old scenes load)

    public static WheelInput Instance { get; private set; }

    // Fired on the main thread, once per command.
    public static event Action<string> OnCommand;
    // Fired when a calibration finished or was skipped (the trigger angles are read by then).
    public static event Action OnCalibrationDone;

    // ---- What GameManager reads to draw the calibration screen ----
    public enum CalibrationStage
    {
        Off,        // nothing to show
        Waiting,    // connected, calibration not done yet, but waiting (for a moment, or for the run to end)
        Asking,     // sent "c", waiting for the wheel to start
        Running,    // the wheel is calibrating: show the steps
        Finished    // done or skipped: show the summary card for a moment
    }
    public const int CalibrationSteps = 5;
    static readonly string[] stepNames = { "Center", "Left", "Right", "Up", "Down" };

    public CalibrationStage Stage { get; private set; }
    public bool IsConnected { get { return connected; } }
    // True while the wheel is busy calibrating (or we are asking it to). Commands are not sent then.
    public bool IsCalibrating { get { return Stage == CalibrationStage.Asking || Stage == CalibrationStage.Running; } }
    // True while the calibration screen or its summary card is on screen.
    public bool IsShowingCalibration { get { return IsCalibrating || Stage == CalibrationStage.Finished; } }
    public bool CalibratedThisLaunch { get; private set; }   // done or skipped: never calibrate again this launch
    public IList<string> RecentMessages { get { return recentMessages.AsReadOnly(); } }

    public int CalibrationStep { get; private set; }           // 1 to 5 (0 = not started yet)
    public string StepPrompt { get; private set; }             // "Turn the wheel LEFT as far as you would in the game, and hold"
    public float StepStartTime { get; private set; }           // when this step began (unscaled time)
    public bool IsMeasuring { get; private set; }              // "hold still... measuring" seen, not captured yet
    public float MeasureStartTime { get; private set; }
    public float MovedTime { get; private set; }               // when the wheel last moved while measuring
    public string FailureReason { get; private set; }          // the last "CALIBRATION FAILED" reason
    public float FailureTime { get; private set; }
    public float WheelMotion { get; private set; }             // gyro speed (deg/s) from the last status line
    public float WheelMotionTime { get; private set; }
    public float AskStartTime { get; private set; }            // when we first asked the wheel to calibrate
    public int AskAttempts { get; private set; }
    public bool WasSkipped { get; private set; }               // the last calibration was skipped
    public bool SkipUsedSaved { get; private set; }            // skipped, and the board fell back to SAVED_CALIBRATION
    public bool SkipWheelWorks { get; private set; }           // skipped while the wheel was answering (so turning and tilting still work)
    public float FinishedTime { get; private set; }
    public string Notice { get; private set; }                 // short message for the menu ("Wheel connected")
    public float NoticeTime { get; private set; }
    public static string StepName(int index) { return index >= 0 && index < stepNames.Length ? stepNames[index] : ""; }
    public bool IsStepCaptured(int index) { return index >= 0 && index < captured.Length && captured[index]; }

    // Trigger angles from the last calibration (degrees, always positive). 0 = not known yet.
    public float LaneTurnDegrees { get; private set; }
    public float JumpTiltDegrees { get; private set; }
    public float DuckTiltDegrees { get; private set; }

    private const int MessagesToKeep = 5;
    private readonly List<string> recentMessages = new List<string>();
    private readonly bool[] captured = new bool[CalibrationSteps];
    private float rightTrigger, leftTrigger;
    private float connectTime, askTime;
    private bool connected;
    private bool askSent;                 // "c" was sent for this request (it goes out calibrateDelay after connecting)
    private bool awaitingSkipReply;       // we sent "s": ignore the board's steps until its "SKIPPED" line
    private float skipSentTime;
    private float lastWheelLineTime;      // when the last line came from the wheel
    private const float WheelSilentSeconds = 15f;   // calibrating and no line for this long = the wheel is stuck
    private string loadLine;              // our calibration as an "L,..." line, to put it back after a reconnect
    private bool warnedOpenFailed;

    // ---- Serial thread ----
    // One background thread opens the port (and opens it again after the wheel is
    // unplugged), and reads lines. It never touches Unity objects: it puts the
    // lines in a queue and Update() handles them on the main thread.
    private volatile SerialPort port;     // the open port, or null
    private volatile bool running;        // the thread runs while this is true
    private Thread serialThread;
    private readonly ConcurrentQueue<string> lines = new ConcurrentQueue<string>();
    private const string ConnectedToken = "\u0001connected";
    private const string DisconnectedToken = "\u0001disconnected";
    private const string OpenFailedToken = "\u0001failed:";
    // Changes every time Play starts (see ResetStatics). A thread left over from an
    // earlier Play session sees the change, closes its port and stops.
    private static volatile int sessionNumber;

    // Enter Play Mode Options are on in this project (no domain reload), so static
    // fields and events keep their values from the last Play session. Clear them
    // here, before any scene object wakes up.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        Instance = null;
        OnCommand = null;
        OnCalibrationDone = null;
        sessionNumber++;
    }

    void Awake()
    {
        Instance = this;
        // Start clean (scene objects may keep values from before when the scene is not reloaded).
        Stage = CalibrationStage.Off;
        CalibratedThisLaunch = false;
        connected = false;
        loadLine = null;
        warnedOpenFailed = false;
        recentMessages.Clear();
        ResetSteps();
        FailureReason = "";
        FailureTime = -100f;
        Notice = "";
        NoticeTime = -100f;
        LaneTurnDegrees = JumpTiltDegrees = DuckTiltDegrees = 0f;
        rightTrigger = leftTrigger = 0f;
        WasSkipped = SkipUsedSaved = SkipWheelWorks = false;
        AskAttempts = 0;
        askSent = false;
        awaitingSkipReply = false;
        lastWheelLineTime = 0f;
        serialThread = null;          // a thread from before (if any) stops by itself (see sessionNumber)
        port = null;
        string old;
        while (lines.TryDequeue(out old)) { }
        // In a built game, keep reading the wheel when the window loses focus, so
        // old moves do not pile up and all fire at once when you click back in.
        Application.runInBackground = true;
    }

    void OnApplicationQuit()
    {
        OnDisable();                  // close the port for sure when the game quits
    }

    void OnEnable()
    {
        if (useSerial) StartSerialThread();
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    // ---------------- serial thread ----------------

    void StartSerialThread()
    {
        if (serialThread != null && serialThread.IsAlive) return;
        running = true;
        serialThread = new Thread(SerialLoop);
        serialThread.IsBackground = true;
        serialThread.Start(new object[] { portName, baudRate, Mathf.Max(0.2f, reconnectSeconds), sessionNumber });
    }

    // Runs on the background thread: open, read until unplugged, close, try again.
    void SerialLoop(object settings)
    {
        object[] s = (object[])settings;
        string name = (string)s[0];
        int baud = (int)s[1];
        int retryMs = (int)((float)s[2] * 1000f);
        int session = (int)s[3];

        while (running && session == sessionNumber)
        {
            SerialPort p = null;
            try
            {
                p = new SerialPort(name, baud);
                p.NewLine = "\n";
                p.ReadTimeout = 100;      // ms. ReadLine gives up after this, so the thread can stop.
                p.WriteTimeout = 100;
                p.DtrEnable = true;       // the Arduino may not send anything without this
                p.RtsEnable = true;
                p.Open();
            }
            catch (Exception e)
            {
                // Wrong port name, wheel unplugged, or Serial Monitor still open.
                if (p != null) { try { p.Dispose(); } catch (Exception) { } }
                lines.Enqueue(OpenFailedToken + e.Message);
                SleepWhileRunning(retryMs, session);
                continue;
            }

            port = p;
            lines.Enqueue(ConnectedToken);
            while (running && session == sessionNumber)
            {
                try
                {
                    lines.Enqueue(p.ReadLine());
                }
                catch (TimeoutException)
                {
                    // No line arrived in time. That is normal. But on some systems an
                    // unplugged wheel only gives timeouts, so check the port is still there.
                    try
                    {
                        if (!p.IsOpen || p.BytesToRead < 0) break;
                    }
                    catch (Exception)
                    {
                        break;
                    }
                }
                catch (Exception)
                {
                    break;                // port closed or wheel unplugged
                }
            }
            port = null;
            try { p.Close(); } catch (Exception) { }
            lines.Enqueue(DisconnectedToken);
            SleepWhileRunning(retryMs, session);
        }
    }

    void SleepWhileRunning(int ms, int session)
    {
        for (int waited = 0; waited < ms && running && session == sessionNumber; waited += 100)
        {
            Thread.Sleep(100);
        }
    }

    // Close the port when the game stops, or it stays locked.
    void OnDisable()
    {
        running = false;
        sessionNumber++;              // the thread stops even if it misses 'running'
        if (serialThread != null)
        {
            serialThread.Join(600);
            serialThread = null;
        }
        SerialPort p = port;
        port = null;
        if (p != null)
        {
            try { p.Close(); } catch (Exception) { }
        }
        connected = false;
        if (IsShowingCalibration || Stage == CalibrationStage.Waiting) Stage = CalibrationStage.Off;
    }

    // ---------------- every frame ----------------

    void Update()
    {
        ReadKeyboard();

        string line;
        while (lines.TryDequeue(out line))
        {
            HandleSerialLine(line);
        }

        UpdateCalibrationFlow();
    }

    void UpdateCalibrationFlow()
    {
        float now = Time.unscaledTime;

        // Connected and not calibrated yet: show the screen as soon as we are not in
        // the middle of a run (so nobody can start a run before the calibration).
        if (Stage == CalibrationStage.Waiting && connected && CanShowCalibrationNow())
        {
            BeginAsking();
        }

        // Send "c" a moment after connecting (the board may still be starting up).
        if (Stage == CalibrationStage.Asking && !askSent && now - connectTime >= calibrateDelay)
        {
            askSent = true;
            askTime = now;
            SendToWheel("c");
        }

        // We asked, but the wheel did not start: ask once more, then give up.
        if (Stage == CalibrationStage.Asking && askSent && now - askTime >= answerTimeout)
        {
            if (AskAttempts < 2)
            {
                AskAttempts++;
                askTime = now;
                SendToWheel("c");
            }
            else
            {
                Stage = CalibrationStage.Off;   // not "used up": the next connection tries again
                SetNotice("The wheel did not answer. The keyboard still works.");
                Debug.LogWarning("WheelInput: the wheel did not start calibrating. Is WheelController.ino uploaded? Playing without calibration.");
            }
        }

        // Calibrating, but the wheel has said nothing for a long time (it prints a
        // status line every second while it waits): treat it as stuck and skip.
        if (Stage == CalibrationStage.Running && now - lastWheelLineTime > WheelSilentSeconds)
        {
            Debug.LogWarning("WheelInput: the wheel stopped answering during the calibration. Skipping it.");
            SkipCalibration(true);
            SetNotice("The wheel stopped answering. The keyboard still works.");
        }

        // We skipped but the board never answered: stop waiting for its reply.
        if (awaitingSkipReply && now - skipSentTime > 5f) awaitingSkipReply = false;

        // The summary card closes by itself.
        if (Stage == CalibrationStage.Finished && now - FinishedTime >= summarySeconds)
        {
            Stage = CalibrationStage.Off;
        }
    }

    // Calibrate in the menu or on the game over screen, never in the middle of a run.
    bool CanShowCalibrationNow()
    {
        GameManager gm = GameManager.Instance;
        return gm == null || gm.CanShowWheelCalibration;
    }

    // Shows the "Connecting to the wheel..." screen. UpdateCalibrationFlow sends
    // the "c" (calibrate) a moment after connecting.
    void BeginAsking()
    {
        Stage = CalibrationStage.Asking;
        AskStartTime = Time.unscaledTime;
        askTime = AskStartTime;
        askSent = false;
        AskAttempts = 1;
        ResetSteps();
        recentMessages.Clear();
        AddMessage("Connecting to the wheel...");
    }

    void ResetSteps()
    {
        CalibrationStep = 0;
        StepPrompt = "";
        StepStartTime = Time.unscaledTime;
        IsMeasuring = false;
        MovedTime = -100f;
        WheelMotion = 0f;
        WheelMotionTime = -100f;
        for (int i = 0; i < captured.Length; i++) captured[i] = false;
    }

    void SetNotice(string text)
    {
        Notice = text;
        NoticeTime = Time.unscaledTime;
    }

    // ---------------- lines from the wheel ----------------

    void HandleSerialLine(string line)
    {
        if (line.StartsWith(ConnectedToken, StringComparison.Ordinal)) { OnConnected(); return; }
        if (line.StartsWith(DisconnectedToken, StringComparison.Ordinal)) { OnDisconnected(); return; }
        if (line.StartsWith(OpenFailedToken, StringComparison.Ordinal))
        {
            if (!warnedOpenFailed)
            {
                warnedOpenFailed = true;   // say it once, not every few seconds
                Debug.LogWarning("WheelInput: could not open " + portName + " (" + line.Substring(OpenFailedToken.Length) +
                                 "). Keyboard still works. Trying again every " + reconnectSeconds + " s.");
            }
            return;
        }

        lastWheelLineTime = Time.unscaledTime;
        line = line.Trim();              // removes the '\r' and spaces
        if (logSerialLines)
        {
            Debug.Log("Wheel: " + line);
        }
        if (line.Length == 0) return;
        if (line.StartsWith("#"))
        {
            HandleWheelMessage(line.TrimStart('#', ' '));   // messages for humans
            return;
        }
        // Board buttons arrive as "BTN SELECT", "BTN JUMP"... They work everywhere
        // (menu and game).
        if (line.StartsWith("BTN ", StringComparison.Ordinal))
        {
            string word = line.Substring(4).Trim();
            // Driving with the calibrated wheel: the board buttons are off during a
            // run, so a finger on the touch panel (or a floating pin) can never end
            // or pause it. They still work in the menus. If the calibration was
            // skipped, the buttons drive the car.
            if (buttonsOffWhileDrivingWithWheel && IsRunBeingPlayed() && CalibratedThisLaunch && !WasSkipped) return;
            if (IsKnownCommand(word)) Send(word);
            return;
        }
        // Plain words come from moving the wheel (turn / tilt). They only count
        // while a run is being played, so holding or putting down the wheel can
        // never move around the menu or start a run by itself.
        if (IsKnownCommand(line))
        {
            if (wheelMotionOnlyInGame && !IsRunBeingPlayed()) return;
            if (Time.unscaledTime < ignoreWheelMotionUntil) return;
            Send(line);
        }
        // Anything else (for example debug angle numbers) is ignored.
    }

    void OnConnected()
    {
        connected = true;
        connectTime = Time.unscaledTime;
        warnedOpenFailed = false;
        Debug.Log("WheelInput: opened " + portName);
        SendToWheel("h");                // hello. It also stops a fresh board from calibrating by itself.

        if (CalibratedThisLaunch)
        {
            // Connected again in the same launch: put the same calibration back, do not calibrate again.
            SendToWheel(loadLine != null ? loadLine : "s");
            SetNotice("Wheel connected again");
        }
        else if (!calibrateOnConnect)
        {
            SendToWheel("s");            // use the board's own values (no calibration screen)
            CalibratedThisLaunch = true;
            SetNotice("Wheel connected");
        }
        else
        {
            Stage = CalibrationStage.Waiting;   // UpdateCalibrationFlow asks when the time is right
        }
    }

    void OnDisconnected()
    {
        bool wasConnected = connected;
        connected = false;
        if (IsCalibrating || Stage == CalibrationStage.Waiting)
        {
            // Lost the wheel before the calibration finished: the next connection tries again.
            Stage = CalibrationStage.Off;
        }
        if (wasConnected)
        {
            SetNotice("Wheel disconnected. The keyboard still works.");
            Debug.LogWarning("WheelInput: lost the wheel on " + portName + ". Trying to connect again.");
        }
    }

    // '#' lines: follow the calibration steps for the screen, read the trigger
    // angles, and keep the "L,..." line.
    void HandleWheelMessage(string message)
    {
        if (message.Length == 0) return;
        float now = Time.unscaledTime;

        if (message.Contains("CALIBRATION SKIPPED"))
        {
            bool ourSkip = awaitingSkipReply;
            awaitingSkipReply = false;
            // Only an answer to something we did counts. Otherwise it is left over
            // from before (for example the board finishing an older calibration).
            if (ourSkip || IsOurCalibration()) FinishCalibration(true, message.Contains("SAVED"));
            return;
        }
        // We already skipped: the board may still start (our "c" went out before the "s").
        // Ignore its steps until its "SKIPPED" line comes, but keep the numbers.
        if (awaitingSkipReply)
        {
            ReadTrigger(message);
            if (message.StartsWith("L,")) loadLine = message;
            return;
        }
        if (message.Contains("CALIBRATION START"))
        {
            // Normally because we asked. It can also start by itself (Serial Monitor
            // style, or an older sketch): show the steps anyway, the wheel is busy.
            Stage = CalibrationStage.Running;
            ResetSteps();
            AddMessage("Calibration started");
            return;
        }
        if (message.Contains("CALIBRATION DONE"))
        {
            // A "done" while we still wait for our own calibration to start can only be
            // left over from before (the board was finishing an older calibration).
            if (IsOurCalibration()) FinishCalibration(false, false);
            return;
        }

        ReadTrigger(message);
        if (message.StartsWith("L,"))
        {
            loadLine = message;          // our copy of the calibration ("L,0.24,0.68,...")
            return;
        }
        // The step lines only matter while our calibration runs (not left-over ones).
        if (Stage != CalibrationStage.Running) return;

        if (message.StartsWith("Step "))
        {
            ReadStep(message);
            AddMessage(message);
            return;
        }
        if (message.StartsWith("hold still"))
        {
            IsMeasuring = true;
            MeasureStartTime = now;
            return;
        }
        if (message.StartsWith("moved"))
        {
            IsMeasuring = false;
            MovedTime = now;
            return;
        }
        if (message.StartsWith("captured"))
        {
            if (CalibrationStep >= 1 && CalibrationStep <= CalibrationSteps) captured[CalibrationStep - 1] = true;
            IsMeasuring = false;
            AddMessage("captured");
            return;
        }
        if (message.StartsWith("CALIBRATION FAILED"))
        {
            int colon = message.IndexOf(':');
            FailureReason = colon >= 0 ? message.Substring(colon + 1).Trim() : message;
            FailureTime = now;
            IsMeasuring = false;
            AddMessage(message);
            return;                      // the board starts again by itself ("CALIBRATION START" follows)
        }
        if (message.StartsWith("gyro ="))
        {
            ReadMotion(message);
            return;
        }
        // Everything else (the block of numbers, "button S5 -> SELECT", hello...) is for the Serial Monitor.
    }

    // "Step 2 of 5: Turn the wheel LEFT as far as you would in the game, and hold"
    void ReadStep(string message)
    {
        int step;
        int ofAt = message.IndexOf(" of ");
        if (ofAt > 5 && int.TryParse(message.Substring(5, ofAt - 5).Trim(), out step))
        {
            CalibrationStep = Mathf.Clamp(step, 1, CalibrationSteps);
            // Every step before this one is done.
            for (int i = 0; i < CalibrationStep - 1; i++) captured[i] = true;
            for (int i = CalibrationStep - 1; i < captured.Length; i++) captured[i] = false;
        }
        int colon = message.IndexOf(':');
        StepPrompt = colon >= 0 ? message.Substring(colon + 1).Trim() : message;
        StepStartTime = Time.unscaledTime;
        IsMeasuring = false;
        MovedTime = -100f;
    }

    // "gyro = 12.3 dps, accel = 1.01 g"  (once a second while waiting for the wheel to be still)
    void ReadMotion(string message)
    {
        int eq = message.IndexOf('=');
        int unit = message.IndexOf("dps");
        if (eq < 0 || unit <= eq) return;
        float value;
        if (float.TryParse(message.Substring(eq + 1, unit - eq - 1).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value))
        {
            WheelMotion = value;
            WheelMotionTime = Time.unscaledTime;
        }
    }

    // True when a DONE / SKIPPED line belongs to this launch: our calibration is on
    // screen, or we already calibrated and this is the answer to our own "s" after
    // a reconnect (or with calibrateOnConnect off).
    bool IsOurCalibration()
    {
        return Stage == CalibrationStage.Running || Stage == CalibrationStage.Finished || CalibratedThisLaunch;
    }

    void FinishCalibration(bool skipped, bool usedSaved)
    {
        UpdateLaneAngle();
        CalibratedThisLaunch = true;
        if (Stage == CalibrationStage.Finished)
        {
            // We already closed the steps (the player skipped on the keyboard).
            // This is the board's answer: only note which values it uses.
            if (skipped) SkipUsedSaved = usedSaved;
        }
        else if (IsCalibrating)
        {
            WasSkipped = skipped;
            SkipUsedSaved = skipped && usedSaved;
            SkipWheelWorks = skipped;    // the board skipped by itself (S7 held), so it is answering
            Stage = CalibrationStage.Finished;
            FinishedTime = Time.unscaledTime;
        }
        else
        {
            Stage = CalibrationStage.Off;   // not on screen (for example our own "s" after reconnecting)
        }
        if (OnCalibrationDone != null) OnCalibrationDone();
    }

    // Skip the calibration (Esc / Backspace, or GameManager). The board keeps its
    // last good calibration (or the saved one), and the buttons work.
    public void SkipCalibration()
    {
        SkipCalibration(false);
    }

    // wheelStuck: the wheel stopped answering (then we do not say it still works).
    void SkipCalibration(bool wheelStuck)
    {
        if (!IsCalibrating) return;
        SkipWheelWorks = Stage == CalibrationStage.Running && !wheelStuck;   // in "Asking" it never answered
        SendToWheel("s");
        awaitingSkipReply = true;
        skipSentTime = Time.unscaledTime;
        CalibratedThisLaunch = true;
        WasSkipped = true;
        SkipUsedSaved = false;           // the board's answer tells us (FinishCalibration)
        Stage = CalibrationStage.Finished;
        FinishedTime = Time.unscaledTime;
        if (OnCalibrationDone != null) OnCalibrationDone();
    }

    // Lines like "RIGHT trigger        = 51.28" (the numbers can be negative).
    void ReadTrigger(string message)
    {
        int eq = message.IndexOf('=');
        if (eq < 0 || !message.Contains(" trigger")) return;
        float value;
        if (!float.TryParse(message.Substring(eq + 1).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return;
        value = Mathf.Abs(value);
        if (message.StartsWith("RIGHT")) { rightTrigger = value; UpdateLaneAngle(); }
        else if (message.StartsWith("LEFT")) { leftTrigger = value; UpdateLaneAngle(); }
        else if (message.StartsWith("JUMP")) JumpTiltDegrees = value;
        else if (message.StartsWith("DUCK")) DuckTiltDegrees = value;
    }

    // The lane angle is the average of the left and right triggers.
    void UpdateLaneAngle()
    {
        if (rightTrigger > 0f && leftTrigger > 0f) LaneTurnDegrees = (rightTrigger + leftTrigger) * 0.5f;
        else if (rightTrigger > 0f || leftTrigger > 0f) LaneTurnDegrees = rightTrigger + leftTrigger;
    }

    void AddMessage(string message)
    {
        recentMessages.Add(message);
        while (recentMessages.Count > MessagesToKeep) recentMessages.RemoveAt(0);
    }

    // Sends one text line to the Arduino (it reads up to the newline).
    public void SendToWheel(string text)
    {
        SerialPort p = port;
        if (p == null) return;
        try
        {
            p.Write(text + "\n");
        }
        catch (Exception e)
        {
            Debug.LogWarning("WheelInput: could not send '" + text + "' (" + e.Message + ")");
        }
    }

    // Asks the wheel to calibrate. Only works once per game launch (the first
    // calibration starts by itself when the wheel connects).
    public void StartCalibration()
    {
        if (CalibratedThisLaunch)
        {
            Debug.Log("WheelInput: the wheel is calibrated once per game launch. Start the game again to calibrate again.");
            return;
        }
        if (!connected || IsCalibrating) return;
        BeginAsking();
    }

    // True while a run is going (not in the menu, paused or after a crash).
    bool IsRunBeingPlayed()
    {
        return GameManager.Instance != null && GameManager.Instance.IsPlaying;
    }

    // Called by GameManager when a run starts: the board forgets any turn or tilt
    // that is already held ("r" = re-center), and moves from the first moment
    // are ignored, so the car does not jump or change lane by itself.
    public void OnRunStarted()
    {
        ignoreWheelMotionUntil = Time.unscaledTime + runStartIgnoreSeconds;
        SendToWheel("r");
    }

    bool IsKnownCommand(string word)
    {
        return word == "LEFT" || word == "RIGHT" || word == "JUMP" || word == "DUCK" ||
               word == "START" || word == "PAUSE" || word == "END" ||
               word == "UP" || word == "DOWN" || word == "SELECT" || word == "BACK";   // menu buttons (Module 1)
    }

    // Keyboard keys do the same thing as the wheel.
    void ReadKeyboard()
    {
        // During the calibration, Esc or Backspace skips it. Other keys do nothing.
        if (IsCalibrating)
        {
            if (Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.Backspace)) SkipCalibration();
            return;
        }

        if (Input.GetKeyDown(KeyCode.A) || Input.GetKeyDown(KeyCode.LeftArrow))  Send("LEFT");
        if (Input.GetKeyDown(KeyCode.D) || Input.GetKeyDown(KeyCode.RightArrow)) Send("RIGHT");
        if (Input.GetKeyDown(KeyCode.W) || Input.GetKeyDown(KeyCode.UpArrow))    Send("JUMP");
        if (Input.GetKeyDown(KeyCode.S) || Input.GetKeyDown(KeyCode.DownArrow))  Send("DUCK");
        if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) Send("START");
        if (Input.GetKeyDown(KeyCode.P))      Send("PAUSE");
        if (Input.GetKeyDown(KeyCode.Escape)) Send("END");
        if (Input.GetKeyDown(KeyCode.Backspace)) Send("BACK");
    }

    void Send(string command)
    {
        // The calibration screen is up: the game does not get commands.
        if (IsCalibrating) return;
        if (Stage == CalibrationStage.Finished)
        {
            Stage = CalibrationStage.Off;   // any button closes the summary card (and does nothing else)
            return;
        }
        if (OnCommand != null)
        {
            OnCommand(command);
        }
    }
}
