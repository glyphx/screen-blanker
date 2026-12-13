// The tray app itself: state, startup, and the main loop (4 times a second).
// The rest of this class is split by topic into BlankerContext.*.cs files.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

partial class BlankerContext : ApplicationContext
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string AppName = "ScreenBlanker";
    internal const string HotkeyText = "Ctrl+Alt+Shift+B";
    public const string OpenSignalName = "ScreenBlanker_OpenSettings";
    public const string ExitSignalName = "ScreenBlanker_Exit"; // set by `ScreenBlanker.exe --exit`
    static readonly int[] PauseChoices = { 15, 30, 60, 120, 240, 480 }; // minutes

    readonly Options opts;
    internal readonly Settings settings;
    internal readonly InputWatcher input;
    readonly WakeKeyCatcher keyCatcher = new WakeKeyCatcher();
    internal readonly NotifyIcon tray;
    readonly System.Windows.Forms.Timer timer, fadeTimer;
    internal readonly Dictionary<string, BlankScreen> blanks = new Dictionary<string, BlankScreen>(); // by monitor key
    internal readonly Dictionary<string, uint> lastUsed = new Dictionary<string, uint>();
    readonly Dictionary<string, int> useCount = new Dictionary<string, int>();
    internal readonly Dictionary<string, DdcInfo> ddcInfos = new Dictionary<string, DdcInfo>(); // by monitor key (lock it)
    readonly System.Collections.Concurrent.BlockingCollection<Action> ddcWork = new System.Collections.Concurrent.BlockingCollection<Action>();
    readonly Dictionary<string, MonitorInfo> disconnected = new Dictionary<string, MonitorInfo>(); // in standby by disconnecting
    DisplayLayout savedLayout;   // the full layout from before the first disconnect
    public static volatile bool AnyDisconnected; // read by crash handlers and the watchdog
    int disconnectWakeCount;     // input after this wakes (reconnects) disconnected monitors
    System.Threading.SynchronizationContext ui;
    internal List<MonitorInfo> monitors = new List<MonitorInfo>();
    SettingsWindow window;
    System.Threading.EventWaitHandle openSignal, exitSignal;
    System.Threading.Thread ddcThread;
    bool hotkeyOk, exiting;

    // Input counters at the last tick, and where the pointer was.
    int seenMove, seenClick, seenKey, seenPad, seenOther;
    string lastCursorKey;

    // Windows' own last-input time, to catch input raw input can't see.
    uint lastSysInput;
    bool sysPending;
    int sysPendingRaw, rawAtLastTick;

    public BlankerContext(Options opts)
    {
        this.opts = opts;
        settings = new Settings(opts.SettingsFile);
        settings.Load();
        ApplyLogSetting();
        Log.Write("Started" + (opts.Restarted ? " (restarted by the watchdog)" : ""));

        input = new InputWatcher();
        input.MoveThreshold = settings.MoveThreshold;
        input.HotkeyPressed += OnHotkey;
        input.Moved += UpdateMouseTracking;
        hotkeyOk = input.RegisterHotkey();
        if (!input.RawOk) Log.Write("Raw input unavailable: relying on Windows' idle timer");
        if (!hotkeyOk) Log.Write(HotkeyText + " is taken by another app");
        keyCatcher.FocusOnBlackScreen = FocusOnBlackScreen;
        keyCatcher.Swallowed = delegate { input.Mark(Kind.Key, "keyboard (wake key swallowed)"); };
        lastSysInput = SystemLastInput();

        RefreshMonitors();

        tray = new NotifyIcon();
        tray.Icon = MakeIcon();
        tray.ContextMenuStrip = new ContextMenuStrip();
        tray.ContextMenuStrip.Opening += delegate { BuildMenu(); };
        tray.DoubleClick += delegate { BlankNow(); };
        tray.BalloonTipClicked += delegate { OpenSettings(); };
        tray.Visible = true;
        BuildMenu();
        UpdateTooltip();

        timer = new System.Windows.Forms.Timer();
        timer.Interval = 250;
        timer.Tick += delegate { Tick(); };
        timer.Start();
        fadeTimer = new System.Windows.Forms.Timer();
        fadeTimer.Interval = 30;
        fadeTimer.Tick += delegate { FadeStep(); };

        SystemEvents.DisplaySettingsChanged += delegate { OnDisplayChanged(); };
        SystemEvents.PowerModeChanged += (s, e) => { if (e.Mode == PowerModes.Resume) input.Mark(Kind.Other, "resume from sleep"); };
        SystemEvents.SessionSwitch += (s, e) => input.Mark(Kind.Other, "session " + e.Reason);

        Watchdog.Start(opts.RestartArgs());

        // Launching the exe again (while this copy runs) opens the settings window here.
        ui = System.Threading.SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        openSignal = new System.Threading.EventWaitHandle(false, System.Threading.EventResetMode.AutoReset, OpenSignalName);
        System.Threading.ThreadPool.RegisterWaitForSingleObject(openSignal,
            delegate { ui.Post(delegate { OpenSettings(); }, null); }, null, -1, false);
        // `ScreenBlanker.exe --exit` asks this copy to exit cleanly.
        exitSignal = new System.Threading.EventWaitHandle(false, System.Threading.EventResetMode.AutoReset, ExitSignalName);
        System.Threading.ThreadPool.RegisterWaitForSingleObject(exitSignal,
            delegate { ui.Post(delegate { ExitApp("asked to exit"); }, null); }, null, -1, true);

        // DDC/CI commands run one at a time, in order, on their own thread.
        ddcThread = new System.Threading.Thread(delegate ()
        {
            foreach (var work in ddcWork.GetConsumingEnumerable())
            {
                try { work(); } catch (Exception ex) { Log.Write("DDC/CI error: " + ex.Message); }
            }
        });
        ddcThread.IsBackground = true;
        ddcThread.Name = "DDC/CI";
        ddcThread.Start();
        RestoreStandby(true); // anything a crash or restart left in standby

        if (opts.Restarted)
            tray.ShowBalloonTip(5000, "ScreenBlanker", "Restarted after it stopped responding.", ToolTipIcon.Warning);
        if (opts.Open || (!opts.Restarted && settings.Screens.Count == 0)) OpenSettings(); // first run: show where to choose screens
    }

    // ---------- main loop (4x a second) ----------
    void Tick()
    {
        Watchdog.Beat();
        if (Controllers.Poll()) input.Mark(Kind.Pad, "game controller");
        CheckSystemInput();
        TrackUse();

        if (settings.PausedUntil != DateTime.MinValue && !IsPaused)
        {
            settings.PausedUntil = DateTime.MinValue;
            settings.Save();
            UpdateTooltip();
            Log.Write("Pause ended");
        }

        if (blanks.Count > 0 || disconnected.Count > 0) { CheckWake(); KeepOnTop(); }
        if (CursorHider.Hidden && !CursorOnBlack()) CursorHider.Restore();
        UpdateKeyCatcher();
        UpdateMouseTracking();

        if (IsPaused || Testing) return; // no automatic blackouts while the standby tester runs
        uint now = Native.Now();
        foreach (var m in monitors)
        {
            if (blanks.ContainsKey(m.Key)) continue;
            var c = ConfigOf(m);
            if (c == null || !c.Enabled) continue;
            uint idle = now - (c.PerScreen ? LastUsedOf(m.Key) : input.LastActivity);
            if (idle >= (uint)c.TimeoutSec * 1000) Blank(m, false);
        }
    }
}
