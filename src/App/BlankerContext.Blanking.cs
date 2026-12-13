// BlankerContext: blacking screens out (with fade), waking them, keeping them on top.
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
    // ---------- blanking ----------
    void BlankNow()
    {
        foreach (var m in monitors) if (IsTarget(m)) Blank(m, true);
    }

    internal void Blank(MonitorInfo m, bool manual)
    {
        if (blanks.ContainsKey(m.Key)) return;
        var c = ConfigOf(m) ?? settings.Defaults;
        bool fade = c.FadeSec > 0 && !manual;
        var b = new BlankScreen();
        b.Mon = m;
        b.Manual = manual;
        b.PerScreen = c.PerScreen;
        b.FadeMs = c.FadeSec * 1000;
        b.Since = Native.Now();
        b.WakeCount = input.ActivityCount;
        b.UseCount = UseCountOf(m.Key);
        b.Form = new BlackForm(m.Screen.Bounds, fade ? 0.0 : 1.0);
        b.Form.Show();
        b.Form.Bounds = m.Screen.Bounds; // again once the window exists (DPI)
        blanks[m.Key] = b;
        Log.Write((fade ? "Fading out " : "Blacked out ") + m.Label + (manual ? " (by hand)" : ""));
        if (fade) fadeTimer.Start(); else Finish(b);
        KeepOnTop();
    }

    void FadeStep()
    {
        bool fading = false;
        foreach (var b in blanks.Values)
        {
            if (b.Black) continue;
            double t = (Native.Now() - b.Since) / Math.Max(1.0, b.FadeMs);
            if (t >= 1) Finish(b);
            else { b.Form.Opacity = t; fading = true; }
        }
        if (!fading) fadeTimer.Stop();
    }

    // Fully black: hide the pointer if it's resting here, and switch the monitor off if asked.
    void Finish(BlankScreen b)
    {
        b.Black = true;
        b.Form.Opacity = 1.0;
        Log.Write("Fully black: " + b.Mon.Label);
        if (b.Form.Bounds.Contains(Cursor.Position)) CursorHider.Hide();
        var c = ConfigOf(b.Mon);
        if (c != null && c.Enabled && c.Standby != StandbyNone) EnterStandby(b, c);
    }

    void CheckWake()
    {
        if (disconnected.Count > 0 && input.ActivityCount != disconnectWakeCount) ReconnectAll(input.LastSource);
        var woke = new List<string>();
        foreach (var kv in blanks)
        {
            var b = kv.Value;
            bool used = b.PerScreen ? UseCountOf(kv.Key) != b.UseCount : input.ActivityCount != b.WakeCount;
            if (!used) continue;
            uint when = b.PerScreen ? LastUsedOf(kv.Key) : input.LastActivity;
            if (b.Manual && when - b.Since < 600)
            {
                // The click or double-click that blanked it by hand: ignore.
                b.UseCount = UseCountOf(kv.Key);
                b.WakeCount = input.ActivityCount;
                continue;
            }
            woke.Add(kv.Key);
        }
        foreach (var k in woke) Unblank(k, input.LastSource);
    }

    void Unblank(string key, string why)
    {
        BlankScreen b;
        if (!blanks.TryGetValue(key, out b)) return;
        blanks.Remove(key);
        b.Form.Close();
        b.Form.Dispose();
        LeaveStandby(b);
        if (CursorHider.Hidden && !CursorOnBlack()) CursorHider.Restore();
        Log.Write("Woke " + b.Mon.Label + " (" + why + ")");
    }

    void UnblankAll(string why)
    {
        foreach (var k in new List<string>(blanks.Keys)) Unblank(k, why);
        ReconnectAll(why);
    }

    bool CursorOnBlack()
    {
        var p = Cursor.Position;
        foreach (var b in blanks.Values) if (b.Black && b.Form.Bounds.Contains(p)) return true;
        return false;
    }

    bool FocusOnBlackScreen()
    {
        string key = KeyOfForeground();
        BlankScreen b;
        return key != null && blanks.TryGetValue(key, out b) && b.Black;
    }

    // Per-report mouse tracking is needed to tell jitter from real use when you might be idle,
    // and to judge a wake. Right after real movement on a visible screen it isn't, so pause it
    // for 3 seconds at a time.
    void UpdateMouseTracking()
    {
        bool needed = Native.Now() - input.LastMoveMark >= 3000 || CursorOnBlank();
        foreach (var b in blanks.Values) if (!b.PerScreen) needed = true; // any input wakes it: judge carefully
        if (disconnected.Count > 0) needed = true;
        input.SetMouseTracking(needed);
    }

    bool CursorOnBlank()
    {
        var p = Cursor.Position;
        foreach (var b in blanks.Values) if (b.Form.Bounds.Contains(p)) return true;
        return false;
    }

    void UpdateKeyCatcher()
    {
        bool want = settings.SwallowWakeKey && blanks.Count > 0;
        if (want) keyCatcher.Install();
        else if (keyCatcher.Active && !keyCatcher.Busy) keyCatcher.Remove();
    }

    void KeepOnTop()
    {
        foreach (var b in blanks.Values)
        {
            if (!b.Form.Visible) b.Form.Show();
            // Back to the top of the always-on-top layer, above other always-on-top windows.
            Native.SetWindowPos(b.Form.Handle, new IntPtr(-1) /*HWND_TOPMOST*/, 0, 0, 0, 0,
                0x0001 /*NOSIZE*/ | 0x0002 /*NOMOVE*/ | 0x0010 /*NOACTIVATE*/ | 0x0200 /*NOOWNERZORDER*/);
        }
        // An active taskbar floats above all topmost windows (e.g. right after you click the
        // tray icon). If that's happening on a black screen, take focus away from it.
        IntPtr fg = Native.GetForegroundWindow();
        string cls = Native.ClassOf(fg);
        if (cls == "Shell_TrayWnd" || cls == "Shell_SecondaryTrayWnd" || cls == "NotifyIconOverflowWindow" || cls == "TopLevelWindowForOverflowXamlIsland")
        {
            string dev = Screen.FromHandle(fg).DeviceName;
            foreach (var b in blanks.Values)
                if (b.Mon.DeviceName == dev) { Native.SetForegroundWindow(b.Form.Handle); break; }
        }
    }
}
