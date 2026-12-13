// What a monitor supports over DDC/CI, and how to describe it.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

// What DDC/CI can do for a monitor. Asking takes a second or two, so the answer is remembered.
class DdcInfo
{
    public bool Answers;                           // responds to DDC/CI at all
    public bool HasCaps;                           // sent a capabilities list
    public List<int> PowerModes = new List<int>(); // VCP D6 values it lists
    public List<int> Inputs = new List<int>();     // VCP 60 values it lists
    public int CurrentInput = -1;                  // VCP 60 right now, -1 if unknown
    public string CapsModel;                       // the model name in its capabilities list
    public string ExpectedModel;                   // the model name from its EDID (what it really is)

    // A monitor that isn't showing the input the PC uses can answer with a generic list for
    // another model (the XG32UCWG on HDMI 1 answered as "FALCON", with inputs it doesn't have).
    // Then nothing it says can be trusted.
    public bool Mismatch
    {
        get
        {
            if (string.IsNullOrEmpty(CapsModel) || string.IsNullOrEmpty(ExpectedModel)) return false;
            string a = CapsModel.Replace(" ", "").ToUpperInvariant(), b = ExpectedModel.Replace(" ", "").ToUpperInvariant();
            return !a.Contains(b) && !b.Contains(a);
        }
    }

    public static DdcInfo Ask(string device, string expectedModel)
    {
        var info = new DdcInfo();
        info.ExpectedModel = expectedModel;
        string caps = Ddc.Capabilities(device);
        uint v;
        info.HasCaps = caps != null;
        info.Answers = info.HasCaps || Ddc.Get(device, Ddc.Brightness, out v) || Ddc.Get(device, Ddc.PowerMode, out v);
        if (info.HasCaps)
        {
            var model = System.Text.RegularExpressions.Regex.Match(caps, @"model\(([^)]*)\)");
            if (model.Success) info.CapsModel = model.Groups[1].Value.Trim();
            info.PowerModes = Ddc.Listed(caps, "D6");
            info.Inputs = Ddc.Listed(caps, "60");
        }
        if (info.Inputs.Count > 0 && Ddc.Get(device, Ddc.InputSource, out v)) info.CurrentInput = (int)(v & 0xFF);
        return info;
    }

    // Only the standard off (mode 4) is ever used, because "on" undoes it. Mode 5 is a hard
    // power-off on some monitors (the XG32UCWG needs its power button), and modes 2-3 were ignored
    // there. A monitor that sends no capabilities list gets mode 4 tried (if unsupported, ignored).
    public bool CanSwitchOff { get { return Answers && !Mismatch && (!HasCaps || PowerModes.Contains(4)); } }

    // Inputs it could be switched to for standby: listed, and not the one in use now.
    public List<int> OtherInputs
    {
        get { return Answers && !Mismatch && CurrentInput >= 0 ? Inputs.FindAll(i => i != CurrentInput) : new List<int>(); }
    }

    public string Describe()
    {
        if (!Answers) return "doesn't answer DDC/CI (it may be turned off in the monitor's own menu)";
        if (Mismatch) return "answered as a different model (\"" + CapsModel + "\" instead of \"" + ExpectedModel + "\"). That usually means it's showing another input right now, so its answers can't be trusted: switch it back to the input your PC uses and look again";
        string power = !HasCaps ? "not listed (standard off will be tried)"
                     : PowerModes.Count == 0 ? "no power control"
                     : string.Join(" ", PowerModes.ConvertAll(x => x.ToString("X2")).ToArray()) + (CanSwitchOff ? " (standard off available)" : " (no standard off)");
        string inputs = Inputs.Count == 0 ? "no input switching"
                      : string.Join(", ", Inputs.ConvertAll(x => Ddc.InputName(x) + (x == CurrentInput ? " (in use)" : "")).ToArray());
        return "answers; power modes: " + power + "; inputs: " + inputs;
    }
}
