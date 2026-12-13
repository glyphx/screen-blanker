// A connected monitor and the IDs used to recognize it again.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

// One connected monitor, with IDs that survive Windows renumbering its displays.
class MonitorInfo
{
    public Screen Screen;
    public int Number;        // 1-based, in Windows' order (matches "Identify screens")
    public string DeviceName; // \\.\DISPLAY3: Windows renumbers these after driver/GPU changes
    public string Path;       // \\?\DISPLAY#AUS32F6#5&29ba8db2&0&UID4352#{...}: changes with port/GPU
    public string EdidKey;    // AUS:W3LMQV021631: maker + serial from the monitor itself (null if unknown or not unique)
    public string Name;       // model name reported by the monitor

    // Saved form: "<edid id>><port path>". Either half can find the monitor again.
    public string Key { get { return (EdidKey ?? "") + ">" + (Path ?? DeviceName); } }

    public bool Matches(string entry)
    {
        int i = entry.IndexOf('>');
        if (i < 0) return false;
        string e = entry.Substring(0, i), p = entry.Substring(i + 1);
        if (e.Length > 0 && EdidKey != null) return e == EdidKey; // same physical monitor, on any port
        return p.Length > 0 && p == (Path ?? DeviceName);
    }

    public string Label
    {
        get
        {
            var b = Screen.Bounds;
            return "Display " + Number + (string.IsNullOrEmpty(Name) ? "" : "  —  " + Name)
                 + "  —  " + b.Width + "x" + b.Height + (Screen.Primary ? "  (primary)" : "");
        }
    }
}
