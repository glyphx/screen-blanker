// BlankerContext: tracking connected monitors and layout changes.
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
    // ---------- monitors ----------
    void RefreshMonitors()
    {
        monitors = Monitors.GetAll();
        foreach (var m in monitors)
            if (!lastUsed.ContainsKey(m.Key)) lastUsed[m.Key] = Native.Now();
        ReconcileTargets();
    }

    void OnDisplayChanged()
    {
        Relayout();
        // Layout changes often arrive in bursts: settle once more shortly after.
        var t = new System.Windows.Forms.Timer();
        t.Interval = 1500;
        t.Tick += delegate { t.Stop(); t.Dispose(); Relayout(); };
        t.Start();
    }

    // Follow the black windows to their monitors' new positions; drop ones that went away.
    void Relayout()
    {
        RefreshMonitors();
        foreach (var key in new List<string>(blanks.Keys))
        {
            var b = blanks[key];
            var m = monitors.Find(x => x.Key == key);
            if (m == null)
            {
                blanks.Remove(key);
                b.Form.Close();
                b.Form.Dispose();
                Log.Write(b.Mon.Label + " went away while black");
                continue;
            }
            b.Mon = m;
            if (b.Form.Bounds != m.Screen.Bounds) b.Form.Bounds = m.Screen.Bounds;
        }
        if (CursorHider.Hidden && !CursorOnBlack()) CursorHider.Restore();
        RestoreStandby(false);
    }

    // Keep saved entries pointing at the same physical monitors: upgrade old \\.\DISPLAYn
    // entries, and follow a monitor that moved to another port or GPU.
    void ReconcileTargets()
    {
        bool changed = false;
        var result = new List<ScreenConfig>();
        foreach (var c in settings.Screens)
        {
            string entry = c.Key;
            if (entry.IndexOf('>') < 0) // old format: a Windows display name
            {
                var old = monitors.Find(x => x.DeviceName == entry);
                changed = true;
                if (old == null) { Log.Write("Dropped old entry " + entry + " (not connected)"); continue; }
                c.Key = old.Key;
                Log.Write("Upgraded " + entry + " to " + c.Key);
            }
            else
            {
                var m = monitors.Find(x => x.Matches(entry));
                if (m != null)
                {
                    int i = entry.IndexOf('>');
                    string key = (m.EdidKey ?? entry.Substring(0, i)) + ">" + (m.Path ?? entry.Substring(i + 1)); // keep a known ID even while it's ambiguous
                    if (key != entry) { c.Key = key; changed = true; Log.Write(m.Label + " moved; updated its entry"); }
                }
            }
            if (result.Exists(x => x.Key == c.Key)) { changed = true; continue; }
            result.Add(c);
        }
        if (changed) { settings.Screens = result; settings.Save(); }
    }
}
