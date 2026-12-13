// Restarts the app if its UI thread freezes.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

// If the UI thread stops ticking (it ticks 4x a second) for 15 s, put the pointer back,
// start a fresh copy and end this one, which also removes its black windows.
static class Watchdog
{
    static int beat;

    public static void Beat() { System.Threading.Interlocked.Increment(ref beat); }

    public static void Start(string restartArgs)
    {
        var t = new System.Threading.Thread(delegate ()
        {
            // Counting missed checks (not clock time) means sleep/hibernate can't trigger it.
            int seen = System.Threading.Thread.VolatileRead(ref beat), misses = 0;
            while (true)
            {
                System.Threading.Thread.Sleep(1000);
                int now = System.Threading.Thread.VolatileRead(ref beat);
                if (now != seen) { seen = now; misses = 0; continue; }
                if (++misses < 15) continue;
                Log.Write("Watchdog: no response for 15 s, restarting");
                try { CursorHider.Restore(); } catch { }
                try { if (BlankerContext.AnyDisconnected) DisplayLayout.RestoreSaved(); } catch { }
                try { Process.Start(Application.ExecutablePath, restartArgs + "--restarted --after " + Process.GetCurrentProcess().Id); } catch { }
                Process.GetCurrentProcess().Kill();
            }
        });
        t.IsBackground = true;
        t.Name = "Watchdog";
        t.Start();
    }
}
