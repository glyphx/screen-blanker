// BlankerContext: the standby tester's engine. It tries one standby method on one monitor for a
// few seconds and undoes it; the user reports what the screen did, and the answer is saved.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

// One test in progress.
class StandbyTestRun
{
    public MonitorInfo Mon;
    public int Method, Value;
    public int ReturnInput = -1;  // empty-input test: the input to go back to (DDC thread only)
    public DisplayLayout Layout;  // disconnect test: the layout to put back
    public bool Undone;
}

partial class BlankerContext
{
    // Test results, as saved: the screen went dark and came back by itself / nothing happened /
    // it went dark but needed a button press to come back.
    internal const string Works = "works", StayedOn = "stayed-on", NoWake = "no-wake";

    StandbyTestRun test; // the test in progress, if any

    // While a test runs, automatic blackouts pause (see Tick).
    internal bool Testing { get { return test != null; } }

    // Apply the method, keep it for `seconds`, undo it, then call done. progress gets short
    // status messages. Everything calls back on the UI thread. The run is recorded like real
    // standby, so a crash or restart still undoes it.
    internal void RunStandbyTest(MonitorInfo m, int method, int value, int seconds, Action<string> progress, Action done)
    {
        if (test != null) return;
        UnblankAll("testing standby");
        var run = new StandbyTestRun();
        run.Mon = m; run.Method = method; run.Value = value;
        test = run;
        string dev = m.DeviceName, key = m.Key;
        Action<string> say = text => ui.Post(delegate { progress(text); }, null);
        Action startWaiting = delegate
        {
            var wait = new System.Windows.Forms.Timer();
            wait.Interval = Math.Max(1, seconds) * 1000;
            wait.Tick += delegate { wait.Stop(); wait.Dispose(); UndoTest(run, progress, done); };
            wait.Start();
        };
        Log.Write("Testing " + StandbyName(method, value) + " on " + m.Label + " for " + seconds + " s");

        if (method == StandbyPower)
        {
            Remember(StandbyPower, value, key);
            progress("Sending power mode " + value + "...");
            QueueDdc(delegate
            {
                say(Ddc.Set(dev, Ddc.PowerMode, (uint)value) ? "Sent power mode " + value + ". Watch the screen." : "The monitor refused the command.");
                ui.Post(delegate { startWaiting(); }, null);
            });
        }
        else if (method == StandbyInput)
        {
            progress("Switching to " + Ddc.InputName(value) + "...");
            QueueDdc(delegate
            {
                uint now;
                if (Ddc.Get(dev, Ddc.InputSource, out now))
                {
                    run.ReturnInput = (int)(now & 0xFF);
                    int back = run.ReturnInput;
                    ui.Post(delegate { Remember(StandbyInput, back, key); }, null);
                    say(Ddc.SwitchInput(dev, value) ? "Switched to " + Ddc.InputName(value) + ". Watch the screen."
                                                    : "Sent the switch to " + Ddc.InputName(value) + ", but the monitor didn't confirm it. Watch the screen.");
                }
                else say("The monitor didn't say which input it's on, so it wasn't switched.");
                ui.Post(delegate { startWaiting(); }, null);
            });
        }
        else if (method == StandbyDisconnect)
        {
            var layout = DisplayLayout.Capture();
            string err = layout == null ? "couldn't read the display layout" : layout.PrepareWithout(dev);
            if (err == null)
            {
                Remember(StandbyDisconnect, 0, key);
                run.Layout = layout;
                int r = layout.ApplyWithout();
                if (r == 0) AnyDisconnected = true;
                progress(r == 0 ? "Disconnected. Watch the screen." : "Windows refused to disconnect it (error " + r + ").");
            }
            else progress("Can't disconnect it: " + err + ".");
            startWaiting();
        }
    }

    // Undo a test: power on, switch back, or reconnect. Also used on exit if a test is running.
    void UndoTest(StandbyTestRun run, Action<string> progress, Action done)
    {
        if (run.Undone) return;
        run.Undone = true;
        string dev = run.Mon.DeviceName, key = run.Mon.Key;
        Action finish = delegate
        {
            Forget(key);
            test = null;
            Log.Write("Test of " + StandbyName(run.Method, run.Value) + " on " + run.Mon.Label + " undone");
            done();
        };
        if (run.Method == StandbyDisconnect)
        {
            if (run.Layout != null) progress("Reconnecting: " + run.Layout.Restore() + ".");
            AnyDisconnected = disconnected.Count > 0;
            finish();
            return;
        }
        progress(run.Method == StandbyPower ? "Sending power on..." : "Switching back...");
        QueueDdc(delegate
        {
            if (run.Method == StandbyPower) Ddc.PowerOnVerified(dev);
            else if (run.ReturnInput >= 0) Ddc.SwitchInput(dev, run.ReturnInput);
            ui.Post(delegate { finish(); }, null);
        });
    }

    // ----- saved results ("key|method|value|result" lines in the settings file) -----
    internal string TestResultOf(MonitorInfo m, int method, int value)
    {
        foreach (var t in settings.Tested)
        {
            var p = t.Split('|');
            if (p.Length == 4 && m.Matches(p[0]) && p[1] == method.ToString() && p[2] == value.ToString()) return p[3];
        }
        return null;
    }

    internal bool TestedWorks(MonitorInfo m, int method, int value) { return TestResultOf(m, method, value) == Works; }

    internal void SaveTestResult(MonitorInfo m, int method, int value, string result)
    {
        settings.Tested.RemoveAll(t =>
        {
            var p = t.Split('|');
            return p.Length == 4 && m.Matches(p[0]) && p[1] == method.ToString() && p[2] == value.ToString();
        });
        settings.Tested.Add(m.Key + "|" + method + "|" + value + "|" + result);
        settings.Save();
        Log.Write("Test result for " + StandbyName(method, value) + " on " + m.Label + ": " + result);
    }
}
