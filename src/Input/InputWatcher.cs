// Real-input detection (Raw Input) and the global hotkey.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

enum Kind { Move, Click, Key, Pad, Other }


// Watches real mouse/keyboard/touch input through Raw Input, so small mouse twitches can be
// told apart from real use. Also receives the global hotkey.
class InputWatcher : NativeWindow
{
    public uint LastActivity = Native.Now();
    public int ActivityCount, MoveCount, ClickCount, KeyCount, PadCount, OtherCount;
    public string LastSource = "startup";
    public int RawCount;            // every raw event, counted as activity or not
    public bool RawOk;
    public int MoveThreshold = 30;  // mouse counts within one second
    public event Action HotkeyPressed;

    readonly uint headerSize = (uint)Marshal.SizeOf(typeof(Native.RAWINPUTHEADER));
    IntPtr buffer = Marshal.AllocHGlobal(1024);
    uint bufferSize = 1024;
    int moveSum;
    uint moveStart, lastMoveMark;
    bool haveAbs;
    int absX, absY;

    public InputWatcher()
    {
        var cp = new CreateParams();
        cp.Parent = new IntPtr(-3); // HWND_MESSAGE: an invisible, message-only window
        CreateHandle(cp);
        const uint INPUTSINK = 0x100; // deliver input even while another app is active
        RawOk = Register(Dev(0x01, 0x02, INPUTSINK), Dev(0x01, 0x06, INPUTSINK)); // mouse, keyboard
        // Touch screens, pens and precision touchpads report as HID digitizers.
        Register(Dev(0x0D, 0x04, INPUTSINK), Dev(0x0D, 0x02, INPUTSINK), Dev(0x0D, 0x05, INPUTSINK));
    }

    Native.RAWINPUTDEVICE Dev(ushort page, ushort usage, uint flags)
    {
        var d = new Native.RAWINPUTDEVICE();
        d.UsagePage = page; d.Usage = usage; d.Flags = flags; d.Target = Handle;
        return d;
    }

    static bool Register(params Native.RAWINPUTDEVICE[] devs)
    {
        return Native.RegisterRawInputDevices(devs, (uint)devs.Length, (uint)Marshal.SizeOf(typeof(Native.RAWINPUTDEVICE)));
    }

    // Raised right after real mouse movement is counted.
    public event Action Moved;
    public uint LastMoveMark { get { return lastMoveMark; } }
    bool mouseOn = true;
    public bool MouseOn { get { return mouseOn; } }

    // Each mouse report wakes this thread (a gaming mouse sends 1000-8000 a second), and the
    // reports only matter when judging idleness or a wake. The app turns them off while you're
    // clearly using the mouse; Windows' own idle timer covers the gap.
    public void SetMouseTracking(bool on)
    {
        if (on == mouseOn || !RawOk) return;
        var d = new Native.RAWINPUTDEVICE();
        d.UsagePage = 0x01; d.Usage = 0x02;
        d.Flags = on ? 0x100u /*INPUTSINK*/ : 0x1u /*REMOVE*/;
        d.Target = on ? Handle : IntPtr.Zero;
        if (!Register(d)) return;
        mouseOn = on;
        if (Log.FilePath != null) Log.Throttled(on ? "mouse-on" : "mouse-off", Log.ActivityEvery, on ? "Mouse tracking on" : "Mouse tracking paused (you're active)");
    }

    // Ctrl+Alt+Shift+B, no auto-repeat.
    public bool RegisterHotkey() { return Native.RegisterHotKey(Handle, 1, 0x1 | 0x2 | 0x4 | 0x4000, (uint)Keys.B); }

    public void Mark(Kind kind, string source)
    {
        LastActivity = Native.Now();
        ActivityCount++;
        switch (kind)
        {
            case Kind.Move: MoveCount++; break;
            case Kind.Click: ClickCount++; break;
            case Kind.Key: KeyCount++; break;
            case Kind.Pad: PadCount++; break;
            default: OtherCount++; break;
        }
        LastSource = source;
        if (Log.FilePath != null) Log.Throttled("act:" + source, Log.ActivityEvery, "Activity: " + source);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x00FF) OnRawInput(m.LParam);                                                    // WM_INPUT
        else if (m.Msg == 0x0312 && m.WParam == (IntPtr)1 && HotkeyPressed != null) HotkeyPressed();  // WM_HOTKEY
        base.WndProc(ref m);
    }

    void OnRawInput(IntPtr h)
    {
        // One call for mouse/keyboard events (they always fit); only big touch reports need the size check.
        uint size = bufferSize;
        if (Native.GetRawInputData(h, 0x10000003 /*RID_INPUT*/, buffer, ref size, headerSize) == uint.MaxValue)
        {
            size = 0;
            Native.GetRawInputData(h, 0x10000003, IntPtr.Zero, ref size, headerSize);
            if (size <= bufferSize) return;
            Marshal.FreeHGlobal(buffer);
            buffer = Marshal.AllocHGlobal((int)size);
            bufferSize = size;
            if (Native.GetRawInputData(h, 0x10000003, buffer, ref size, headerSize) == uint.MaxValue) return;
        }
        RawCount++;

        uint type = (uint)Marshal.ReadInt32(buffer, 0);
        int d = (int)headerSize;
        if (type == 0) // mouse
        {
            int flags = (ushort)Marshal.ReadInt16(buffer, d);
            int buttons = (ushort)Marshal.ReadInt16(buffer, d + 4);
            if (buttons != 0) { Mark(Kind.Click, "mouse button/wheel"); return; }
            OnMove(flags, Marshal.ReadInt32(buffer, d + 12), Marshal.ReadInt32(buffer, d + 16));
        }
        else if (type == 1) // keyboard
        {
            int vkey = (ushort)Marshal.ReadInt16(buffer, d + 6);
            if (vkey == 0xFF) return; // "no key" codes some keyboards send on their own
            Mark(Kind.Key, "keyboard");
        }
        else Mark(Kind.Other, "touch/pen");
    }

    // Mouse movement only counts once it adds up to MoveThreshold within a second,
    // so sensor jitter and desk bumps don't wake a screen or keep it awake.
    void OnMove(int flags, int x, int y)
    {
        long dist;
        if ((flags & 0x01) != 0) // absolute (tablets, VMs, remote sessions): 0..65535 across the screen
        {
            bool had = haveAbs;
            long dx = Math.Abs((long)x - absX), dy = Math.Abs((long)y - absY);
            absX = x; absY = y; haveAbs = true;
            if (!had) return;
            var vs = SystemInformation.VirtualScreen;
            dist = dx * vs.Width / 65536 + dy * vs.Height / 65536;
        }
        else dist = Math.Abs((long)x) + Math.Abs((long)y);
        if (dist == 0) return;

        uint now = Native.Now();
        if (now - lastMoveMark < 100) return; // already counted moments ago: skip the bookkeeping
        if (now - moveStart > 1000) { moveStart = now; moveSum = 0; }
        moveSum += (int)Math.Min(dist, 100000);
        if (moveSum >= MoveThreshold)
        {
            moveSum = 0; moveStart = now; lastMoveMark = now;
            Mark(Kind.Move, "mouse movement");
            if (Moved != null) Moved();
        }
        else if (Log.FilePath != null) Log.Throttled("jitter", 10000, "Ignored a small mouse movement");
    }
}
