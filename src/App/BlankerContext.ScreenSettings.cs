// BlankerContext: looking up and changing per-screen settings.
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
    // ---------- per-screen settings ----------
    internal ScreenConfig ConfigOf(MonitorInfo m) { return settings.Screens.Find(c => m.Matches(c.Key)); }

    internal bool IsTarget(MonitorInfo m)
    {
        var c = ConfigOf(m);
        return c != null && c.Enabled;
    }

    // The screen's settings, created from the defaults (not yet switched on) if it has none.
    internal ScreenConfig EnsureConfig(MonitorInfo m)
    {
        var c = ConfigOf(m);
        if (c == null)
        {
            c = settings.Defaults.Copy(m.Key);
            c.Enabled = false;
            settings.Screens.Add(c);
        }
        return c;
    }

    internal void SetEnabled(MonitorInfo m, bool on)
    {
        var c = EnsureConfig(m);
        if (c.Enabled == on) return;
        c.Enabled = on;
        if (on) lastUsed[m.Key] = Native.Now();
        else Unblank(m.Key, "switched off for this screen");
        settings.Save();
        UpdateTooltip();
        Log.Write((on ? "Added " : "Removed ") + m.Label);
    }

    void ToggleTarget(MonitorInfo m) { SetEnabled(m, !IsTarget(m)); }
}
