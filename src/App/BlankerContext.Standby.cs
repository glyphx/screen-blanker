// BlankerContext: putting monitors in standby once black (DDC/CI off, empty input, or disconnect).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

partial class BlankerContext
{
    // ---------- standby ----------
    // Once a screen is fully black its monitor can also go into standby, one of three ways.
    public const int StandbyNone = 0, StandbyPower = 1, StandbyInput = 2, StandbyDisconnect = 3;

    public static string StandbyName(int method, int value)
    {
        switch (method)
        {
            case StandbyPower:
                if (value == 0 || value == 4) return "switch the monitor off (DDC/CI power mode 4, standard off)";
                return "DDC/CI power mode " + value + (value == 2 ? " (standby)" : value == 3 ? " (suspend)" : value == 5 ? " (hard power-off)" : "");
            case StandbyInput: return "switch it to an empty input, " + Ddc.InputName(value);
            case StandbyDisconnect: return "disconnect it in Windows";
            default: return "none";
        }
    }

    // DDC/CI work runs on its own thread, one job at a time and in order, so "switch away" can
    // never land after "switch back". While exiting it runs right away instead.
    internal void QueueDdc(Action work)
    {
        if (exiting) { try { work(); } catch { } }
        else ddcWork.Add(work);
    }

    // What a monitor supports over DDC/CI (call on the DDC thread). Only a real answer is
    // remembered, so a monitor that was asleep or busy gets asked again next time.
    internal DdcInfo DdcInfoFor(MonitorInfo m)
    {
        DdcInfo info;
        lock (ddcInfos) if (ddcInfos.TryGetValue(m.Key, out info)) return info;
        info = DdcInfo.Ask(m.DeviceName, m.Name);
        // Remember only a trustworthy answer: a mismatched one means the monitor is on another input.
        if (info.Answers && !info.Mismatch) lock (ddcInfos) ddcInfos[m.Key] = info;
        return info;
    }

    void EnterStandby(BlankScreen b, ScreenConfig c)
    {
        if (c.Standby == StandbyPower) PowerOff(b, c.StandbyValue == 0 ? 4 : c.StandbyValue);
        else if (c.Standby == StandbyInput) SwitchInputAway(b, c.StandbyValue);
        else if (c.Standby == StandbyDisconnect)
        {
            // A disconnected screen can't be "used", so it reconnects on input anywhere. With
            // per-screen timing it would go dark again moments later, moving windows each time.
            if (c.PerScreen) Log.Throttled("disc:" + b.Mon.Key, 600000, "Not disconnecting " + b.Mon.Label + ": that needs 'no input anywhere on the PC' timing");
            else { string key = b.Mon.Key; ui.Post(delegate { Disconnect(key); }, null); } // not while the caller loops over the screens
        }
    }

    void LeaveStandby(BlankScreen b)
    {
        if (b.Standby == StandbyPower) PowerOn(b);
        else if (b.Standby == StandbyInput) SwitchInputBack(b);
    }

    // Crash/restart safety: remember what's in standby ("method:input:key") and undo it on start.
    void Remember(int method, int inputValue, string key)
    {
        settings.StandbyActive.RemoveAll(e => e.EndsWith(":" + key));
        settings.StandbyActive.Add(method + ":" + inputValue + ":" + key);
        settings.Save();
    }

    void Forget(string key)
    {
        if (settings.StandbyActive.RemoveAll(e => e.EndsWith(":" + key)) > 0) settings.Save();
    }

    static bool ParseRecord(string e, out int method, out int inputValue, out string key)
    {
        method = 0; inputValue = 0; key = null;
        var p = e.Split(new[] { ':' }, 3);
        if (p.Length < 3 || !int.TryParse(p[0], out method) || !int.TryParse(p[1], out inputValue)) return false;
        key = p[2];
        return key.Length > 0;
    }

    void PowerOff(BlankScreen b, int mode)
    {
        b.Standby = StandbyPower;
        Remember(StandbyPower, mode, b.Mon.Key);
        string dev = b.Mon.DeviceName;
        string label = b.Mon.Label, key = b.Mon.Key;
        // A mode tested to come back with "on" is always allowed. Otherwise only the standard off
        // (mode 4), and only on a monitor that lists it: a monitor's own power reading can't be
        // trusted (the XG32UCWG reports "on" while off), so go by what it lists.
        bool testedOk = TestedWorks(b.Mon, StandbyPower, mode);
        QueueDdc(delegate
        {
            var info = DdcInfoFor(b.Mon);
            if (!testedOk && !(mode == 4 && info.CanSwitchOff))
            {
                Log.Write("Not switching off " + label + " with power mode " + mode + ": it isn't listed or tested to work (it " + info.Describe() + ")");
                return;
            }
            b.SentOff = Ddc.Set(dev, Ddc.PowerMode, (uint)mode);
            Log.Write((b.SentOff ? "Switched off " : "Couldn't switch off ") + label + " (power mode " + mode + ")");
        });
    }

    void PowerOn(BlankScreen b)
    {
        Forget(b.Mon.Key);
        string dev = b.Mon.DeviceName;
        string label = b.Mon.Label;
        QueueDdc(delegate
        {
            if (!b.SentOff) return; // it was never switched off
            Log.Write((Ddc.PowerOnVerified(dev) ? "Switched on " : "Couldn't confirm switching on ") + label);
        });
    }

    void SwitchInputAway(BlankScreen b, int target)
    {
        b.Standby = StandbyInput;
        string dev = b.Mon.DeviceName;
        string label = b.Mon.Label, key = b.Mon.Key;
        QueueDdc(delegate
        {
            // Only switch a monitor that answers as itself and reports an input it really has:
            // otherwise "back" could be wrong, and it would be left on the wrong input.
            var info = DdcInfoFor(b.Mon);
            if (info.Mismatch) { Log.Write("Not switching input on " + label + ": it " + info.Describe()); return; }
            uint now;
            if (!Ddc.Get(dev, Ddc.InputSource, out now)) { Log.Write("Not switching input on " + label + ": it didn't say which input it's on"); return; }
            int back = (int)(now & 0xFF);
            if (info.Inputs.Count > 0 && !info.Inputs.Contains(back)) { Log.Write("Not switching input on " + label + ": it reports " + Ddc.InputName(back) + ", which it doesn't list"); return; }
            if (back == target) { Log.Write("Not switching input on " + label + ": it's already on " + Ddc.InputName(target)); return; }
            b.ReturnInput = back; // read only by SwitchInputBack, which runs later on this same thread
            ui.Post(delegate { if (blanks.ContainsKey(key)) Remember(StandbyInput, back, key); }, null);
            bool ok = Ddc.SwitchInput(dev, target);
            Log.Write((ok ? "Switched " : "Couldn't confirm switching ") + label + " to " + Ddc.InputName(target) + " (back to " + Ddc.InputName(back) + " when used)");
        });
    }

    void SwitchInputBack(BlankScreen b)
    {
        Forget(b.Mon.Key);
        string dev = b.Mon.DeviceName;
        string label = b.Mon.Label;
        QueueDdc(delegate
        {
            int back = b.ReturnInput;
            if (back < 0) return; // it never switched away
            Log.Write(Ddc.SwitchInput(dev, back) ? "Switched " + label + " back to " + Ddc.InputName(back)
                                                    : "Couldn't confirm switching " + label + " back to " + Ddc.InputName(back) + " (use the monitor's input button)");
        });
    }

    // Take the monitor out of the Windows layout: with no signal it goes into its own standby.
    void Disconnect(string key)
    {
        BlankScreen b;
        if (!blanks.TryGetValue(key, out b) || !b.Black) return; // woke meanwhile
        if (monitors.Count < 2) return;
        var layout = DisplayLayout.Capture();
        string err = layout == null ? "couldn't read the display layout" : layout.PrepareWithout(b.Mon.DeviceName);
        if (err != null) { Log.Write("Not disconnecting " + b.Mon.Label + ": " + err); return; }
        // Close its black window first, or Windows would move it onto another screen.
        blanks.Remove(key);
        b.Form.Close();
        b.Form.Dispose();
        if (disconnected.Count == 0) { savedLayout = layout; disconnectWakeCount = b.WakeCount; }
        Remember(StandbyDisconnect, 0, key);
        int r = layout.ApplyWithout();
        if (r != 0)
        {
            Log.Write("Couldn't disconnect " + b.Mon.Label + " (error " + r + ")");
            Forget(key);
            if (disconnected.Count == 0) savedLayout = null;
            return;
        }
        disconnected[key] = b.Mon;
        AnyDisconnected = true;
        Log.Write("Disconnected " + b.Mon.Label + " for standby");
    }

    void ReconnectAll(string why)
    {
        if (disconnected.Count == 0) return;
        string result = savedLayout != null ? savedLayout.Restore() : DisplayLayout.RestoreSaved();
        foreach (var m in disconnected.Values)
        {
            Log.Write("Reconnected " + m.Label + " (" + why + "): " + result);
            lastUsed[m.Key] = Native.Now();
        }
        disconnected.Clear();
        AnyDisconnected = false;
        savedLayout = null;
        if (settings.StandbyActive.RemoveAll(e => e.StartsWith(StandbyDisconnect + ":")) > 0) settings.Save();
    }

    // Undo standby that a crash, restart or vanished monitor left behind. At startup a leftover
    // disconnect is undone by applying Windows' saved layout (the disconnect was never saved).
    void RestoreStandby(bool startup)
    {
        bool reconnect = false, changed = false;
        foreach (var entry in new List<string>(settings.StandbyActive))
        {
            int method, inputValue;
            string key;
            if (!ParseRecord(entry, out method, out inputValue, out key)) { settings.StandbyActive.Remove(entry); changed = true; continue; }
            if (method == StandbyDisconnect)
            {
                if (startup) { reconnect = true; settings.StandbyActive.Remove(entry); changed = true; }
                continue;
            }
            var m = monitors.Find(x => x.Matches(key));
            if (m == null || blanks.ContainsKey(m.Key)) continue;
            if (test != null && test.Mon.Key == m.Key) continue; // the standby tester is using it
            settings.StandbyActive.Remove(entry);
            changed = true;
            string dev = m.DeviceName;
            string label = m.Label;
            if (method == StandbyPower)
                QueueDdc(delegate { Log.Write((Ddc.PowerOnVerified(dev) ? "Switched on " : "Couldn't confirm switching on ") + label + " (left off earlier)"); });
            else if (method == StandbyInput)
                QueueDdc(delegate { Log.Write((Ddc.SwitchInput(dev, inputValue) ? "Switched back " : "Couldn't switch back ") + label + " to " + Ddc.InputName(inputValue) + " (left switched earlier)"); });
        }
        if (changed) settings.Save();
        if (reconnect) Log.Write("Reconnecting a display left disconnected: " + DisplayLayout.RestoreSaved());
    }
}
