// --diag: writes ScreenBlanker-diag.txt describing what the app sees.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

// --diag: a snapshot of what ScreenBlanker sees, for troubleshooting.
static class DiagReport
{
    public static void Write(Options opts)
    {
        var sb = new StringBuilder();
        var settings = new Settings(opts.SettingsFile);
        settings.Load();
        sb.AppendLine("ScreenBlanker diagnostics  " + DateTime.Now);
        sb.AppendLine("Settings file : " + settings.FilePath);
        sb.AppendLine();
        foreach (var m in Monitors.GetAll())
        {
            var mm = m;
            var c = settings.Screens.Find(x => mm.Matches(x.Key) || x.Key == mm.DeviceName);
            sb.AppendLine(m.Label);
            sb.AppendLine("  Windows name : " + m.DeviceName + "   at " + m.Screen.Bounds.X + "," + m.Screen.Bounds.Y);
            sb.AppendLine("  Monitor ID   : " + (m.EdidKey ?? "(none: no unique serial, will match by port)"));
            sb.AppendLine("  Port path    : " + (m.Path ?? "(none)"));
            sb.AppendLine("  Blackout     : " + (c == null || !c.Enabled ? "off"
                : "after " + BlankerContext.FormatSecs(c.TimeoutSec) + (c.PerScreen ? " unused" : " of PC idle")
                  + ", fade " + (c.FadeSec == 0 ? "none" : BlankerContext.FormatSecs(c.FadeSec))
                  + ", standby: " + BlankerContext.StandbyName(c.Standby, c.StandbyValue)));
            sb.AppendLine("  DDC/CI       : " + DdcInfo.Ask(m.DeviceName, m.Name).Describe());
            sb.AppendLine();
        }
        sb.AppendLine("Controllers : " + Controllers.Describe());
        var w = new InputWatcher();
        sb.AppendLine("Raw input : " + (w.RawOk ? "ok" : "FAILED (falls back to Windows' idle timer)"));
        sb.AppendLine("Hotkey    : Ctrl+Alt+Shift+B " + (w.RegisterHotkey() ? "available" : "taken (another app, or ScreenBlanker is running)"));
        w.DestroyHandle();
        var l = new Native.LASTINPUTINFO();
        l.cbSize = (uint)Marshal.SizeOf(l);
        sb.AppendLine("Idle      : " + (Native.GetLastInputInfo(ref l) ? ((Native.Now() - l.dwTime) / 1000) + " s" : "GetLastInputInfo FAILED"));
        File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ScreenBlanker-diag.txt"), sb.ToString());
    }
}
