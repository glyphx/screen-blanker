// Per-screen blackout settings, as saved in the settings file.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

// How one monitor blacks out.
class ScreenConfig
{
    public string Key = "";      // "<edid id>><port path>", see MonitorInfo.Key
    public bool Enabled = true;
    public int TimeoutSec = 60;
    public int FadeSec = 10;     // 0 = no fade
    public bool PerScreen;       // count only use of this screen, not input anywhere
    public int Standby;          // put the monitor in standby when black: BlankerContext.Standby*
    public int StandbyValue;     // empty-input method: the input to switch to (VCP 60 value);
                                 // power method: the DDC/CI power mode to send (0 means 4, the standard off)

    public ScreenConfig Copy(string key)
    {
        var c = (ScreenConfig)MemberwiseClone();
        c.Key = key;
        return c;
    }

    public string Serialize()
    {
        return Key + "|" + (Enabled ? "1" : "0") + "|" + TimeoutSec + "|" + FadeSec + "|" + (PerScreen ? "screen" : "pc") + "|" + Standby + "|" + StandbyValue;
    }

    public static ScreenConfig Parse(string v, ScreenConfig defaults)
    {
        var p = v.Split('|');
        var c = defaults.Copy(p[0]);
        int n;
        if (p.Length > 1) c.Enabled = p[1] != "0";
        if (p.Length > 2 && int.TryParse(p[2], out n) && n > 0) c.TimeoutSec = n;
        if (p.Length > 3 && int.TryParse(p[3], out n) && n >= 0) c.FadeSec = n;
        if (p.Length > 4) c.PerScreen = p[4] == "screen";
        if (p.Length > 5 && int.TryParse(p[5], out n) && n >= 0 && n <= 3) c.Standby = n; // older versions: 1 = DDC/CI off, same meaning
        if (p.Length > 6 && int.TryParse(p[6], out n) && n >= 0) c.StandbyValue = n;
        return c;
    }
}
