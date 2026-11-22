// WheelInput.cs
// Reads the steering wheel (Arduino) over USB serial and turns each line
// into a game command: LEFT, RIGHT, JUMP, DUCK, START, PAUSE, END.
// The keyboard always works too, so the game can be tested without the wheel.
//
// Other scripts listen like this:
//     WheelInput.OnCommand += MyFunction;     // void MyFunction(string command)
//
// Extra features:
//   - Finds the wheel by itself if portName is wrong (tries the other ports).
//   - Reconnects by itself if the USB cable is pulled out and plugged back in.
//   - Keeps the wheel's '#' messages, so the game can show the calibration
//     prompts on screen. No Serial Monitor needed during the demo.
//   - Can send commands back to the wheel (C key = recalibrate, crash buzz).
//
// SETUP NEEDED IN UNITY (once):
//   Edit > Project Settings > Player > Other Settings >
//     Api Compatibility Level = .NET Framework   (needed for System.IO.Ports)
//     Active Input Handling   = Both             (needed for Input.GetKeyDown)

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO.Ports;
using System.Threading;
using UnityEngine;

public class WheelInput : MonoBehaviour
{
    [Header("Serial port")]
    public bool useSerial = true;
    public string portName = "COM3";      // Windows: COM3, COM4... Mac: /dev/cu.usbmodemXXXX
    public int baudRate = 115200;         // must match SERIAL_BAUD in the Arduino sketch
    public bool tryOtherPorts = true;     // if portName fails, try the other ports
    public float reconnectSeconds = 2f;   // how often to try again when not connected
    public bool logSerialLines = false;   // print every line from the wheel in the Console

    [Header("Keyboard")]
    public KeyCode calibrateKey = KeyCode.C;   // starts the guided calibration on the wheel

    // Fired on the main thread, once per command.
    public static event Action<string> OnCommand;

    public static WheelInput Instance { get; private set; }

    // ---- Info for the on-screen text (GameManager reads these) ----
    public bool IsConnected { get { return port != null && keepReading; } }
    public string ConnectedPort { get; private set; }
    public bool IsCalibrating { get; private set; }
    // The last few '#' messages from the wheel, oldest first.
    public IList<string> RecentMessages { get { return recentMessages.AsReadOnly(); } }

    private const int MessagesToKeep = 5;
    private readonly List<string> recentMessages = new List<string>();

    private volatile SerialPort port;
    private Thread readThread;
    private volatile bool keepReading = false;
    private volatile bool connecting = false;   // a connect attempt is running
    private volatile bool shuttingDown = false;
    private float nextConnectTime = 0f;
    private bool warnedAboutPort = false;       // only print the "could not open" warning once

    // The serial thread puts lines here. Update() takes them out.
    // (Unity objects may only be touched from the main thread.)
    private readonly ConcurrentQueue<string> lines = new ConcurrentQueue<string>();

    void Awake()
    {
        Instance = this;
        shuttingDown = false;
    }

    // ---------------- connecting ----------------

    // Runs on its own thread: some ports (Bluetooth ones on Windows) can take
    // seconds to open, and the game must not freeze while that happens.
    void TryConnect()
    {
        try
        {
            TryAllPorts();
        }
        finally
        {
            connecting = false;
        }
    }

    void TryAllPorts()
    {
        // The port name from the Inspector first, then every other port.
        List<string> candidates = new List<string> { portName };
        if (tryOtherPorts)
        {
            string[] available = new string[0];
            try { available = SerialPort.GetPortNames(); } catch (Exception) { }
            foreach (string name in available)
            {
                // COM1 is almost always a built-in port, not the Arduino.
                if (name != portName && name != "COM1") candidates.Add(name);
            }
        }

        foreach (string name in candidates)
        {
            if (OpenPort(name)) return;
        }
    }

    bool OpenPort(string name)
    {
        try
        {
            SerialPort newPort = new SerialPort(name, baudRate);
            newPort.NewLine = "\n";
            newPort.ReadTimeout = 100;      // ms. ReadLine gives up after this, so the thread can stop.
            newPort.WriteTimeout = 100;
            newPort.DtrEnable = true;       // the Arduino may not send anything without this
            newPort.RtsEnable = true;
            newPort.Open();

            if (shuttingDown)
            {
                newPort.Close();     // the game stopped while we were connecting
                return true;
            }
            port = newPort;
            ConnectedPort = name;
            keepReading = true;
            readThread = new Thread(ReadLoop);
            readThread.IsBackground = true;
            readThread.Start();
            Debug.Log("WheelInput: opened " + name);
            return true;
        }
        catch (Exception e)
        {
            // Wrong port name, wheel unplugged, or Serial Monitor still open.
            if (name == portName && !warnedAboutPort)
            {
                warnedAboutPort = true;
                Debug.LogWarning("WheelInput: could not open " + name + " (" + e.Message +
                                 "). Trying other ports. Keyboard still works.");
            }
            return false;
        }
    }

    void ClosePort()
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
        IsCalibrating = false;
    }

    // Runs on a background thread so a slow serial port never freezes the game.
    void ReadLoop()
    {
        while (keepReading)
        {
            try
            {
                string line = port.ReadLine();
                lines.Enqueue(line);
            }
            catch (TimeoutException)
            {
                // No line arrived in time. That is normal. Try again.
            }
            catch (Exception)
            {
                // Port closed or wheel unplugged. Stop reading.
                // Update() sees this and reconnects later.
                keepReading = false;
            }
        }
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

        // Lost the wheel (cable pulled)? Clean up so we can reconnect.
        if (port != null && !keepReading)
        {
            Debug.LogWarning("WheelInput: wheel disconnected. Keyboard still works.");
            ClosePort();
            AddMessage("Wheel disconnected");
        }

        // Not connected: try again every few seconds, on a background thread.
        // unscaledTime keeps working while the game is paused.
        if (useSerial && port == null && !connecting && Time.unscaledTime >= nextConnectTime)
        {
            nextConnectTime = Time.unscaledTime + reconnectSeconds;
            connecting = true;
            Thread connectThread = new Thread(TryConnect);
            connectThread.IsBackground = true;
            connectThread.Start();
        }
    }

    void HandleSerialLine(string line)
    {
        line = line.Trim();              // removes the '\r' and spaces
        if (logSerialLines)
        {
            Debug.Log("Wheel: " + line);
        }
        if (line.Length == 0)
        {
            return;
        }
        if (line.StartsWith("#"))
        {
            HandleWheelMessage(line.TrimStart('#', ' '));
            return;
        }
        if (IsKnownCommand(line))
        {
            Send(line);
        }
        // Anything else (for example debug angle numbers) is ignored.
    }

    // '#' lines are messages for humans. Keep the useful ones for the screen
    // and watch for the start and end of a calibration.
    void HandleWheelMessage(string message)
    {
        if (message.Length == 0) return;

        if (message.Contains("CALIBRATION START"))
        {
            // Keep old messages after a failed try, so the reason stays on screen.
            if (!IsCalibrating) recentMessages.Clear();
            IsCalibrating = true;
        }
        if (message.Contains("CALIBRATION DONE") || message.Contains("Calibration loaded") ||
            message.Contains("Using SAVED_CALIBRATION"))
        {
            IsCalibrating = false;
        }

        // "===== CALIBRATION START =====" lines only change the state above.
        if (message.StartsWith("=====")) return;

        // "captured (150 samples). accel avg = ..." -> just show "captured".
        if (message.StartsWith("captured"))
        {
            AddMessage("captured");
            return;
        }

        // The block of calibration numbers is for the Serial Monitor, not the screen.
        if (IsCalibrationPrintout(message)) return;

        AddMessage(message);
    }

    bool IsCalibrationPrintout(string message)
    {
        char first = message[0];
        if (char.IsDigit(first) || first == '-' || first == '{' || first == '}') return true;
        if (first == 'L' && message.Contains(",")) return true;   // the "L,..." line
        if (message.Contains(" = ")) return true;                 // "RIGHT trigger = 22.0"
        string[] printoutStarts = { "const", "To load", "Or paste", "USE_SAVED", "Angles for", "Thresholds" };
        foreach (string start in printoutStarts)
        {
            if (message.StartsWith(start)) return true;
        }
        return false;
    }

    void AddMessage(string message)
    {
        recentMessages.Add(message);
        while (recentMessages.Count > MessagesToKeep)
        {
            recentMessages.RemoveAt(0);
        }
    }

    bool IsKnownCommand(string word)
    {
        return word == "LEFT" || word == "RIGHT" || word == "JUMP" || word == "DUCK" ||
               word == "START" || word == "PAUSE" || word == "END";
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
        if (Input.GetKeyDown(calibrateKey))   StartCalibration();
    }

    void Send(string command)
    {
        if (OnCommand != null)
        {
            OnCommand(command);
        }
    }

    // ---------------- talking to the wheel ----------------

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
        if (port == null)
        {
            Debug.LogWarning("WheelInput: no wheel connected, cannot calibrate.");
            return;
        }
        SendToWheel("c");
    }

    // Tells the wheel to flash its red LED and buzz the vibration motor.
    public void SendCrash()
    {
        SendToWheel("x");
    }

    // Close the port when the game stops, or it stays locked.
    void OnDisable()
    {
        shuttingDown = true;
        ClosePort();
    }
}
