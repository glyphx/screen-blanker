// BlankerContext: opening the settings window and live status text for it.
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
    // ---------- settings window ----------
    // Run something on the UI thread later. Background work uses this to report back to a window
    // (unlike Control.BeginInvoke, it works even before the window has been shown).
    internal void OnUi(Action action) { ui.Post(delegate { action(); }, null); }

    internal void OpenSettings()
    {
        if (window == null || window.IsDisposed)
        {
            window = new SettingsWindow(this);
            window.Show();
        }
        else
        {
            if (window.WindowState == FormWindowState.Minimized) window.WindowState = FormWindowState.Normal;
            window.Activate();
        }
    }

    // Live text for a monitor: what it's doing, or when it will black out.
    internal string StatusOf(MonitorInfo m)
    {
        BlankScreen b;
        if (blanks.TryGetValue(m.Key, out b))
            return !b.Black ? "Fading to black" : b.Standby == StandbyPower ? "Black, monitor switched off"
                 : b.Standby == StandbyInput ? "Black, monitor on an empty input" : "Black";
        var c = ConfigOf(m);
        if (c == null || !c.Enabled) return "Never blacks out";
        if (IsPaused) return "Paused";
        uint idle = Native.Now() - (c.PerScreen ? LastUsedOf(m.Key) : input.LastActivity);
        long left = Math.Max(0, (long)c.TimeoutSec * 1000 - idle) / 1000;
        return "Blacks out in " + (left >= 3600 ? (left / 3600) + ":" + (left / 60 % 60).ToString("00") : (left / 60).ToString())
             + ":" + (left % 60).ToString("00");
    }

    // A map of the monitors, laid out like Windows arranges them. Click one to select it.
}
