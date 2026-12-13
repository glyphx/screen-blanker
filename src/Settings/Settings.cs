// The settings file (ScreenBlanker.ini): loading, saving, and upgrading older formats.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

class Settings
{
    public readonly string FilePath;
    public ScreenConfig Defaults = new ScreenConfig();  // starting point for a newly chosen screen
    public List<ScreenConfig> Screens = new List<ScreenConfig>();
    public DateTime PausedUntil = DateTime.MinValue;
    public bool SwallowWakeKey = true;
    public int MoveThreshold = 30;
    public bool Logging;
    public bool DarkMode = true;
    public List<string> Tested = new List<string>(); // standby tester results: "key|method|value|result"
    public List<string> StandbyActive = new List<string>(); // "method:input:key" for monitors in standby, so a crash can't leave them there

    public Settings(string path) { FilePath = path; }

    public void Load()
    {
        var oldScreens = new List<string>();
        var screenLines = new List<string>();
        try
        {
            if (!File.Exists(FilePath)) return;
            foreach (var raw in File.ReadAllLines(FilePath))
            {
                int eq = raw.IndexOf('=');
                if (eq < 0) continue;
                string k = raw.Substring(0, eq).Trim(), v = raw.Substring(eq + 1).Trim();
                int n; long t;
                switch (k)
                {
                    // Defaults for new screens. Older versions used these for every screen.
                    case "timeout": if (int.TryParse(v, out n) && n > 0) Defaults.TimeoutSec = n; break;
                    case "fadeSec": if (int.TryParse(v, out n) && n >= 0) Defaults.FadeSec = n; break;
                    case "fade": if (v == "0") Defaults.FadeSec = 0; break;
                    case "perScreen": Defaults.PerScreen = v == "1"; break;
                    case "ddcPowerOff": if (v == "1") Defaults.Standby = 1; break; // older versions
                    case "standby": if (int.TryParse(v, out n) && n >= 0 && n <= 3) Defaults.Standby = n; break;

                    case "pausedUntil":
                        if (long.TryParse(v, out t) && t >= DateTime.MinValue.Ticks && t <= DateTime.MaxValue.Ticks) PausedUntil = new DateTime(t);
                        break;
                    case "swallowWakeKey": SwallowWakeKey = v != "0"; break;
                    case "moveThreshold": if (int.TryParse(v, out n) && n > 0) MoveThreshold = n; break;
                    case "log": Logging = v == "1"; break;
                    case "darkMode": DarkMode = v != "0"; break;
                    case "ddcOff": foreach (var entry in Split(v)) StandbyActive.Add("1:0:" + entry); break; // older versions
                    case "standbyActive": StandbyActive.AddRange(Split(v)); break;
                    case "screens": oldScreens = Split(v); break; // older versions
                    case "screen": screenLines.Add(v); break;
                    case "tested": Tested.Add(v); break;
                }
            }
        }
        catch { }
        foreach (var v in screenLines) Screens.Add(ScreenConfig.Parse(v, Defaults));
        // Older versions kept one list of chosen screens that all shared the global settings.
        if (screenLines.Count == 0) foreach (var key in oldScreens) Screens.Add(Defaults.Copy(key));
    }

    static List<string> Split(string v) { return new List<string>(v.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries)); }
    static string B(bool b) { return b ? "1" : "0"; }

    public void Save()
    {
        var lines = new List<string> {
            "timeout=" + Defaults.TimeoutSec,
            "fadeSec=" + Defaults.FadeSec,
            "perScreen=" + B(Defaults.PerScreen),
            "standby=" + Defaults.Standby,
            "pausedUntil=" + PausedUntil.Ticks,
            "swallowWakeKey=" + B(SwallowWakeKey),
            "moveThreshold=" + MoveThreshold,
            "log=" + B(Logging),
            "darkMode=" + B(DarkMode),
            "standbyActive=" + string.Join("|", StandbyActive),
        };
        foreach (var c in Screens) lines.Add("screen=" + c.Serialize());
        foreach (var t in Tested) lines.Add("tested=" + t);
        try
        {
            // Write a temp file and swap it in, so a crash mid-write can't wipe the settings.
            string tmp = FilePath + ".tmp";
            File.WriteAllLines(tmp, lines);
            if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
            else File.Move(tmp, FilePath);
        }
        catch
        {
            try { File.WriteAllLines(FilePath, lines); } catch { }
        }
    }
}
