// State of one screen while it is black (or fading to black).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

class BlankScreen
{
    public MonitorInfo Mon;
    public BlackForm Form;
    public uint Since;
    public bool Manual;
    public bool PerScreen; // wakes only when this screen is used (otherwise any input wakes it)
    public int FadeMs;
    public int WakeCount;  // whole-PC mode: activity count when blanked
    public int UseCount;   // per-screen mode: this screen's use count when blanked
    public bool Black;     // fade finished
    public int Standby;          // standby method in use (BlankerContext.Standby*), 0 = none
    public bool SentOff;         // power method: the off command was sent (DDC thread only)
    public int ReturnInput = -1; // empty-input method: the input to switch back to (DDC thread only)
}
