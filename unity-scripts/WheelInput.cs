// WheelInput.cs
// Reads the steering wheel (Arduino) over USB serial and turns each line
// into a game command: LEFT, RIGHT, JUMP, DUCK, START, PAUSE, END.
// The keyboard always works too, so the game can be tested without the wheel.
//
// Other scripts listen like this:
//     WheelInput.OnCommand += MyFunction;     // void MyFunction(string command)
//
// SETUP NEEDED IN UNITY (once):
//   Edit > Project Settings > Player > Other Settings >
//     Api Compatibility Level = .NET Framework   (needed for System.IO.Ports)
//     Active Input Handling   = Both             (needed for Input.GetKeyDown)

using System;
using System.Collections.Concurrent;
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

    // Fired on the main thread, once per command.
    public static event Action<string> OnCommand;

    private SerialPort port;
    private Thread readThread;
    private volatile bool keepReading = false;

    // The serial thread puts lines here. Update() takes them out.
    // (Unity objects may only be touched from the main thread.)
    private readonly ConcurrentQueue<string> lines = new ConcurrentQueue<string>();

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
            port.Open();

            keepReading = true;
            readThread = new Thread(ReadLoop);
            readThread.IsBackground = true;
            readThread.Start();
            Debug.Log("WheelInput: opened " + portName);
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
    }

    void HandleSerialLine(string line)
    {
        line = line.Trim();              // removes the '\r' and spaces
        if (logSerialLines)
        {
            Debug.Log("Wheel: " + line);
        }
        if (line.Length == 0 || line.StartsWith("#"))
        {
            return;                      // '#' lines are messages for humans
        }
        if (IsKnownCommand(line))
        {
            Send(line);
        }
        // Anything else (for example debug angle numbers) is ignored.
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
