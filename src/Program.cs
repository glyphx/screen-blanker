// Entry point: single-instance check, DPI awareness, crash safety, then the tray app.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

static class Program
{
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int processId);

    static void StopRunningCopy(System.Threading.Mutex mutex)
    {
        try { using (var ev = System.Threading.EventWaitHandle.OpenExisting(BlankerContext.ExitSignalName)) ev.Set(); }
        catch { return; } // an older copy without --exit support
        try { if (mutex.WaitOne(30000)) mutex.ReleaseMutex(); }        // it released the mutex: it's gone
        catch (System.Threading.AbandonedMutexException) { }           // it ended without releasing it
    }

    [STAThread]
    static void Main(string[] args)
    {
        var opts = Options.Parse(args);

        if (opts.AfterPid > 0)
        {
            // Restarted by the watchdog: let the frozen copy finish exiting first.
            try { Process.GetProcessById(opts.AfterPid).WaitForExit(15000); } catch { }
        }

        // Per-monitor DPI awareness, so window and screen rectangles are in real pixels.
        try { if (!SetProcessDpiAwarenessContext(new IntPtr(-4))) SetProcessDPIAware(); }
        catch { try { SetProcessDPIAware(); } catch { } }

        if (opts.Diag) { DiagReport.Write(opts); return; }

        bool created;
        var mutex = new System.Threading.Mutex(true, "ScreenBlanker_SingleInstance", out created);
        if (opts.Exit)
        {
            // --exit: ask the running copy to undo any standby, wake its screens and quit, then wait
            // (up to 30 s) until it has. Never starts a copy of its own.
            if (!created) StopRunningCopy(mutex);
            return;
        }
        if (!created)
        {
            // Already running: ask that copy to show its settings window, and let it take focus.
            try
            {
                AllowSetForegroundWindow(-1);
                using (var ev = System.Threading.EventWaitHandle.OpenExisting(BlankerContext.OpenSignalName)) ev.Set();
            }
            catch { }
            return;
        }

        // Never leave the pointer invisible: put it back on start, exit, errors and sign-out.
        CursorHider.Restore();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (s, e) => { CursorHider.Restore(); Log.Throttled("error", 60000, "Error: " + e.Exception); };
        // ...and never leave a screen disconnected: put Windows' saved layout back.
        AppDomain.CurrentDomain.UnhandledException += (s, e) =>
        {
            CursorHider.Restore();
            if (BlankerContext.AnyDisconnected) DisplayLayout.RestoreSaved();
            Log.Write("Fatal: " + e.ExceptionObject);
        };
        Application.ApplicationExit += delegate { CursorHider.Restore(); if (BlankerContext.AnyDisconnected) DisplayLayout.RestoreSaved(); };
        SystemEvents.SessionEnding += delegate { CursorHider.Restore(); };

        Application.EnableVisualStyles();
        Application.Run(new BlankerContext(opts));
        GC.KeepAlive(mutex);
    }
}

class Options
{
    public bool Diag, LogFlag, Restarted, Open, Exit;
    public int AfterPid;
    public string SettingsPath;

    public static Options Parse(string[] args)
    {
        var o = new Options();
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i].ToLowerInvariant();
            if (a == "--diag") o.Diag = true;
            else if (a == "--log") o.LogFlag = true;
            else if (a == "--restarted") o.Restarted = true;
            else if (a == "--open") o.Open = true;
            else if (a == "--exit") o.Exit = true;
            else if (a == "--after" && i + 1 < args.Length) int.TryParse(args[++i], out o.AfterPid);
            else if (a == "--settings" && i + 1 < args.Length) o.SettingsPath = Path.GetFullPath(args[++i]);
        }
        return o;
    }

    public string SettingsFile
    {
        get { return SettingsPath ?? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ScreenBlanker.ini"); }
    }

    // The flags a watchdog restart carries over.
    public string RestartArgs()
    {
        string s = "";
        if (LogFlag) s += "--log ";
        if (SettingsPath != null) s += "--settings \"" + SettingsPath + "\" ";
        return s;
    }
}
