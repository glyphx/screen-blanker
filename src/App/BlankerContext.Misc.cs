// BlankerContext: logging switch, start-with-Windows, tray tooltip and icon, formatting.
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
    // ---------- misc ----------
    internal void ApplyLogSetting()
    {
        if (!settings.Logging && !opts.LogFlag) { Log.FilePath = null; return; }
        string p = Path.ChangeExtension(settings.FilePath, ".log");
        try { var fi = new FileInfo(p); if (fi.Exists && fi.Length > 2 * 1024 * 1024) fi.Delete(); } catch { }
        Log.FilePath = p;
    }

    internal bool IsStartupEnabled()
    {
        using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
            return k != null && k.GetValue(AppName) != null;
    }

    internal void SetStartup(bool on)
    {
        using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
        {
            if (on) k.SetValue(AppName, "\"" + Application.ExecutablePath + "\"");
            else k.DeleteValue(AppName, false);
        }
    }

    void UpdateTooltip()
    {
        int n = monitors.FindAll(IsTarget).Count;
        string t = "ScreenBlanker — " + (IsPaused ? PauseText() : n + (n == 1 ? " screen" : " screens") + " set to black out");
        tray.Text = t.Length > 63 ? t.Substring(0, 63) : t;
    }

    public static string FormatSecs(int s)
    {
        if (s < 60) return s + " seconds";
        if (s == 60) return "1 minute";
        if (s < 3600) return (s / 60) + " minutes";
        if (s == 3600) return "1 hour";
        return (s / 3600) + " hours";
    }

    static Icon MakeIcon()
    {
        var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Transparent);
            g.FillRectangle(Brushes.White, 2, 5, 28, 19);
            g.FillRectangle(Brushes.Black, 4, 7, 24, 15);
            g.FillRectangle(Brushes.White, 13, 24, 6, 3);
            g.FillRectangle(Brushes.White, 9, 27, 14, 2);
        }
        return Icon.FromHandle(bmp.GetHicon());
    }
}
