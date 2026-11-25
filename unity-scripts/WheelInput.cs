// WheelInput.cs
// Reads the steering wheel (Arduino) over USB serial and turns each line
// into a game command: LEFT, RIGHT, JUMP, DUCK, START, PAUSE, END.
// The keyboard always works too, so the game can be tested without the wheel.
//
// Other scripts listen like this:
//     WheelInput.OnCommand += MyFunction;     // void MyFunction(string command)
//
// CALIBRATION: every time the game connects to the wheel, it asks the wheel
// to calibrate ('c') and the steps are shown on screen (GameManager draws them).
// Press C, or the CAL button on the board (S7), to calibrate again.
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

    [Header("Calibration")]
    public bool calibrateOnConnect = true;     // calibrate every time the game starts
    public float calibrateDelay = 1.5f;        // seconds after connecting before asking (the wheel may start on its own)
    public KeyCode calibrateKey = KeyCode.C;   // calibrate again at any time

    public static WheelInput Instance { get; private set; }

    // ---- Info for the on-screen calibration (GameManager reads these) ----
    public bool IsConnected { get { return port != null && keepReading; } }
    public bool IsCalibrating { get; private set; }
    public IList<string> RecentMessages { get { return recentMessages.AsReadOnly(); } }
    // Trigger angles from the last calibration (degrees, always positive). 0 = not known yet.
    public float LaneTurnDegrees { get; private set; }
    public float JumpTiltDegrees { get; private set; }
    public float DuckTiltDegrees { get; private set; }
    public static event Action OnCalibrationDone;

    private const int MessagesToKeep = 5;
    private readonly List<string> recentMessages = new List<string>();
    private float askToCalibrateAt = -1f;     // when to send 'c' (below 0 = not waiting)
    private float rightTrigger, leftTrigger;

    // Fired on the main thread, once per command.
    public static event Action<string> OnCommand;

    private SerialPort port;
    private Thread readThread;
    private volatile bool keepReading = false;

    // The serial thread puts lines here. Update() takes them out.
    // (Unity objects may only be touched from the main thread.)
    private readonly ConcurrentQueue<string> lines = new ConcurrentQueue<string>();

    void Awake()
    {
        Instance = this;
    }

    void Start()
    {
        if (useSerial)
        {
            OpenPort();
        }
    }

    void OpenPort()
    {
        try
        {
            port = new SerialPort(portName, baudRate);
            port.NewLine = "\n";
            port.ReadTimeout = 100;      // ms. ReadLine gives up after this, so the thread can stop.
            port.DtrEnable = true;       // the Arduino may not send anything without this
            port.RtsEnable = true;
            port.WriteTimeout = 100;
            port.Open();

            keepReading = true;
            readThread = new Thread(ReadLoop);
            readThread.IsBackground = true;
            readThread.Start();
            Debug.Log("WheelInput: opened " + portName);
            if (calibrateOnConnect)
            {
                // Show the calibration screen right away, and ask the wheel to start
                // if it has not started by itself after a moment.
                IsCalibrating = true;
                recentMessages.Clear();
                AddMessage("Connecting to the wheel...");
                askToCalibrateAt = Time.unscaledTime + calibrateDelay;
            }
        }
        catch (Exception e)
        {
            // Wrong port name, wheel unplugged, or Serial Monitor still open.
            Debug.LogWarning("WheelInput: could not open " + portName +
                             " (" + e.Message + "). Keyboard still works.");
            port = null;
        }
    }

    // Runs on a background thread so a slow serial port never freezes the game.
    void ReadLoop()
    {
        SerialPort p = port;             // own copy, because OnDisable sets 'port' to null
        while (keepReading && p != null)
        {
            try
            {
                string line = p.ReadLine();
                lines.Enqueue(line);
            }
            catch (TimeoutException)
            {
                // No line arrived in time. That is normal. Try again.
            }
            catch (Exception)
            {
                // Port closed or wheel unplugged. Stop reading.
                keepReading = false;
            }
        }
    }

    void Update()
    {
        ReadKeyboard();

        string line;
        while (lines.TryDequeue(out line))
        {
            HandleSerialLine(line);
        }

        if (askToCalibrateAt >= 0f && Time.unscaledTime >= askToCalibrateAt)
        {
            askToCalibrateAt = -1f;
            SendToWheel("c");
        }

        // Lost the wheel in the middle of a calibration: let the game go on with the keyboard.
        if (IsCalibrating && port != null && !keepReading)
        {
            IsCalibrating = false;
            AddMessage("Wheel disconnected");
        }
    }

    void HandleSerialLine(string line)
    {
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
        if (IsKnownCommand(line))
        {
            Send(line);
        }
        // Anything else (for example debug angle numbers) is ignored.
    }

    // '#' lines: keep the calibration prompts for the screen, read the trigger
    // angles, and watch for the start and end of a calibration.
    void HandleWheelMessage(string message)
    {
        if (message.Length == 0) return;

        if (message.Contains("CALIBRATION START"))
        {
            askToCalibrateAt = -1f;               // it started by itself, no need to ask
            if (!IsCalibrating) recentMessages.Clear();
            IsCalibrating = true;
        }
        ReadTrigger(message);
        if (message.Contains("CALIBRATION DONE") || message.Contains("Calibration loaded"))
        {
            IsCalibrating = false;
            if (rightTrigger > 0f || leftTrigger > 0f)
                LaneTurnDegrees = (rightTrigger + leftTrigger) / ((rightTrigger > 0f && leftTrigger > 0f) ? 2f : 1f);
            if (OnCalibrationDone != null) OnCalibrationDone();
        }

        if (message.StartsWith("=====")) return;                    // only changes the state above
        if (message.StartsWith("captured")) { AddMessage("captured"); return; }
        if (IsCalibrationPrintout(message)) return;                  // the block of numbers is for the Serial Monitor
        if (message.StartsWith("button S")) return;                  // button presses are not calibration steps
        AddMessage(message);
    }

    // Lines like "RIGHT trigger        = 51.28" (the numbers can be negative).
    void ReadTrigger(string message)
    {
        int eq = message.IndexOf('=');
        if (eq < 0 || !message.Contains(" trigger")) return;
        float value;
        if (!float.TryParse(message.Substring(eq + 1).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return;
        value = Mathf.Abs(value);
        if (message.StartsWith("RIGHT")) rightTrigger = value;
        else if (message.StartsWith("LEFT")) leftTrigger = value;
        else if (message.StartsWith("JUMP")) JumpTiltDegrees = value;
        else if (message.StartsWith("DUCK")) DuckTiltDegrees = value;
    }

    bool IsCalibrationPrintout(string message)
    {
        char first = message[0];
        if (char.IsDigit(first) || first == '-' || first == '{' || first == '}') return true;
        if (first == 'L' && message.Contains(",")) return true;   // the "L,..." line
        if (message.Contains(" = ")) return true;                 // "RIGHT trigger = 22.0", "gyro = ..."
        string[] printoutStarts = { "const", "To load", "Or paste", "USE_SAVED", "Angles for", "Thresholds", "----", "Wheel controller ready", "Using SAVED" };
        foreach (string start in printoutStarts)
        {
            if (message.StartsWith(start)) return true;
        }
        return false;
    }

    void AddMessage(string message)
    {
        recentMessages.Add(message);
        while (recentMessages.Count > MessagesToKeep) recentMessages.RemoveAt(0);
    }

    // Sends one text line to the Arduino (it reads up to the newline).
    public void SendToWheel(string text)
    {
        if (port == null) return;
        try
        {
            port.Write(text + "\n");
        }
        catch (Exception e)
        {
            Debug.LogWarning("WheelInput: could not send '" + text + "' (" + e.Message + ")");
        }
    }

    // Same as typing 'c' in the Serial Monitor.
    public void StartCalibration()
    {
        if (port == null) return;
        IsCalibrating = true;
        recentMessages.Clear();
        AddMessage("Starting calibration...");
        SendToWheel("c");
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
        if (Input.GetKeyDown(KeyCode.A) || Input.GetKeyDown(KeyCode.LeftArrow))  Send("LEFT");
        if (Input.GetKeyDown(KeyCode.D) || Input.GetKeyDown(KeyCode.RightArrow)) Send("RIGHT");
        if (Input.GetKeyDown(KeyCode.W) || Input.GetKeyDown(KeyCode.UpArrow))    Send("JUMP");
        if (Input.GetKeyDown(KeyCode.S) || Input.GetKeyDown(KeyCode.DownArrow))  Send("DUCK");
        if (Input.GetKeyDown(KeyCode.Return)) Send("START");
        if (Input.GetKeyDown(KeyCode.P))      Send("PAUSE");
        if (Input.GetKeyDown(KeyCode.Escape)) Send("END");
        if (Input.GetKeyDown(KeyCode.Backspace)) Send("BACK");
        if (Input.GetKeyDown(calibrateKey)) StartCalibration();
    }

    void Send(string command)
    {
        if (OnCommand != null)
        {
            OnCommand(command);
        }
    }

    // Close the port when the game stops, or it stays locked.
    void OnDisable()
    {
        keepReading = false;
        if (readThread != null)
        {
            readThread.Join(500);
            readThread = null;
        }
        if (port != null)
        {
            try { port.Close(); } catch (Exception) { }
            port = null;
        }
    }
}
