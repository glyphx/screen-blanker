// Optional troubleshooting log (ScreenBlanker.log next to the settings file).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

static class Log
{
#if VERBOSE
    public const int ActivityEvery = 1000;  // test builds: log each kind of activity once a second
#else
    public const int ActivityEvery = 30000;
#endif
    public static string FilePath; // null = logging off
    static readonly Dictionary<string, uint> last = new Dictionary<string, uint>();

    public static void Write(string msg)
    {
        string p = FilePath;
        if (p == null) return;
        try { File.AppendAllText(p, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + msg + Environment.NewLine); } catch { }
    }

    // At most one line per key per interval, so noisy events can't flood the log.
    public static void Throttled(string key, int intervalMs, string msg)
    {
        if (FilePath == null) return;
        uint now = Native.Now(), t;
        lock (last)
        {
            if (last.TryGetValue(key, out t) && now - t < (uint)intervalMs) return;
            last[key] = now;
        }
        Write(msg);
    }
}
